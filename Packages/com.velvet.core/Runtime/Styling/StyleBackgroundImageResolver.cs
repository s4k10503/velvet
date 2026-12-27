using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// Parses utility-style arbitrary-value background-image className syntax and applies the
    /// result as an inline <see cref="IStyle.backgroundImage"/>.
    /// </summary>
    /// <remarks>
    /// Supports the <c>bg-[addr:&lt;key&gt;]</c> syntax, which loads a Texture2D from the
    /// Addressables system synchronously via <see cref="AddressableAssetCache"/>.
    /// This mirrors a CSS <c>background-image: url('./icon.png')</c> expressed as a className — at
    /// runtime in UI Toolkit the equivalent has to go through Unity's asset loading, hence the
    /// <c>addr:</c> prefix to make the lookup mechanism explicit.
    /// </remarks>
    public static class StyleBackgroundImageResolver
    {
        private const string Prefix = "bg-[addr:";
        private const string Suffix = "]";

        // Cache resolved Texture2D by Addressable key. Each LoadAssetAsync call increments an
        // internal refcount; without an explicit Release, repeated calls accumulate refcounts
        // and stall reconcile on every re-render. Caching pins the asset for the panel lifetime
        // (typical for icon-class assets) and amortizes the WaitForCompletion to once per key.
        private static readonly Dictionary<string, Texture2D?> _cache = new();

        /// <summary>
        /// True when any class is a <c>bg-[addr:&lt;key&gt;]</c> background-image utility (a cheap prefix
        /// check, no Addressable load).
        /// </summary>
        public static bool HasBackgroundImageClass(string[] classNames)
        {
            if (classNames == null)
            {
                return false;
            }
            foreach (var cls in classNames)
            {
                if (!string.IsNullOrEmpty(cls) && cls.StartsWith(Prefix, System.StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        // Apart from the key an unprefixed class applies at, so a caller's Clear leaves the class's image.
        private static readonly long s_callersKey = StyleLayerPriority.AfterEveryRule(StyleLayerPriority.Base);

        // Whether core names an image by key, asked without loading it.
        internal static bool IsImageToken(string core)
            => core.Length > Prefix.Length + Suffix.Length
                && core.StartsWith(Prefix, System.StringComparison.Ordinal)
                && core.EndsWith(Suffix, System.StringComparison.Ordinal);

        /// <summary>
        /// Returns true when <paramref name="className"/> matches <c>bg-[addr:&lt;key&gt;]</c> and
        /// the Addressable key successfully resolved to a Texture2D.
        /// </summary>
        public static bool TryParse(string className, out Texture2D? texture)
        {
            texture = null;
            if (className == null) return false;
            if (!className.StartsWith(Prefix)) return false;
            if (!className.EndsWith(Suffix)) return false;

            var keyStart = Prefix.Length;
            var keyLength = className.Length - Prefix.Length - Suffix.Length;
            if (keyLength <= 0) return false;

            var key = className.Substring(keyStart, keyLength);
            return AddressableAssetCache.TryLoad(key, _cache, "StyleBackgroundImageResolver", out texture);
        }

        /// <summary>
        /// Sets the element's inline <c>backgroundImage</c> from the given Texture2D, ranked over the element's own
        /// unprefixed <c>bg-*</c> image or gradient, and below a variant's or an important one and a
        /// <see cref="StyleOverrides.BackgroundImage"/>.
        /// </summary>
        public static void Apply(VisualElement element, Texture2D? texture)
            => Apply(element, texture, s_callersKey);

        // key is the layer's (StyleLayerPriority), which ranks the image against the element's others.
        internal static void Apply(VisualElement element, Texture2D? texture, long key)
            => StyleArbitraryValueResolver.WriteBackgroundImageLayer(element, new StyleBackground(texture), key);

        /// <summary>
        /// Withdraws the image <see cref="Apply(VisualElement, Texture2D?)"/> set: a
        /// <see cref="StyleOverrides.BackgroundImage"/> shows if the element declares one, else another utility's
        /// image or gradient, else the stylesheet's.
        /// </summary>
        public static void Clear(VisualElement element)
            => Clear(element, s_callersKey);

        internal static void Clear(VisualElement element, long key)
            => StyleArbitraryValueResolver.ClearBackgroundImageLayer(element, key);
    }
}
