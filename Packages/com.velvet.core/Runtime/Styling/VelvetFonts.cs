#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.TextCore.Text;

namespace Velvet
{
    /// <summary>
    /// Outcome of resolving a (<c>family</c>, <c>weight</c>, <c>italic</c>) request against the
    /// <see cref="VelvetFonts"/> registry. <see cref="HasAsset"/> tells the caller whether a Font Asset
    /// was found; <see cref="ResidualBold"/> / <see cref="ResidualItalic"/> are the parts of the request
    /// that the chosen asset does NOT already satisfy and therefore must be emulated through
    /// <c>-unity-font-style</c> (faux bold / faux italic).
    /// </summary>
    public readonly struct ResolvedFont
    {
        public readonly FontAsset? Asset;
        public readonly bool HasAsset;
        public readonly bool ResidualBold;
        public readonly bool ResidualItalic;

        public ResolvedFont(FontAsset? asset, bool residualBold, bool residualItalic)
        {
            Asset = asset;
            HasAsset = asset != null;
            ResidualBold = residualBold;
            ResidualItalic = residualItalic;
        }
    }

    /// <summary>
    /// Application-wide font registry backing the <c>font-&lt;name&gt;</c> / <c>font-&lt;weight&gt;</c>
    /// utilities. Mirrors <see cref="VelvetTheme"/>'s "global state + change event" shape: register
    /// families once at startup and swap the active set at runtime (e.g. on a locale change). What a swap reaches is
    /// Documentation~/fonts.md's "Swapping fonts at runtime".
    /// <para/>
    /// The registry is independent of how the master data is stored. It only consumes
    /// <see cref="VelvetFontFamily"/> values via <see cref="Register(VelvetFontFamily)"/> /
    /// <see cref="Register(IEnumerable{VelvetFontFamily}, string)"/>; producing those from CSV,
    /// MasterMemory, a ScriptableObject, or plain code is an adapter concern that lives outside this
    /// class.
    /// <para/>
    /// Font Assets may be supplied directly or by Addressables key; keyed assets are loaded
    /// synchronously and cached on first use, the same mechanism <see cref="StyleBackgroundImageResolver"/>
    /// uses for <c>bg-[addr:…]</c>.
    /// </summary>
    public static class VelvetFonts
    {
        // Ordinal-keyed: utility class names are lowercase ASCII, so a registered family should use the
        // same casing as the class suffix (font-sans → "sans").
        private static readonly Dictionary<string, VelvetFontFamily> _families = new(StringComparer.Ordinal);

        // Addressable key → FontAsset. Pins resolved assets for the registry's lifetime so repeated
        // reconciles do not re-issue (and re-refcount) the load, matching StyleBackgroundImageResolver.
        private static readonly Dictionary<string, FontAsset?> _addrCache = new(StringComparer.Ordinal);

        private static string? _defaultFamily;

        /// <summary>Raised whenever the registry changes (register / unregister / config swap / default).</summary>
        public static event Action? FontsChanged;

        /// <summary>
        /// The family the elements Velvet renders start from, as the <c>font-family</c> Tailwind's preflight
        /// gives <c>html</c>: Velvet writes it on the element a tree is mounted on, on what a portal renders and on
        /// a layer or world-space panel's root, for what is under them to inherit, unless one sits inside another or
        /// an author's font is what would show there; and resolves it for a weight, italic or width class where
        /// neither the element nor an ancestor Velvet rendered names a family (Documentation~/fonts.md, "What
        /// DefaultFamily reaches").
        /// A name that is null, empty or not registered writes no font, leaving each element on the one its
        /// stylesheets and ancestors give it.
        /// </summary>
        public static string? DefaultFamily
        {
            get => _defaultFamily;
            set
            {
                if (_defaultFamily == value)
                {
                    return;
                }

                _defaultFamily = value;
                FontsChanged?.Invoke();
            }
        }

        /// <summary>Registers (or replaces) a single family by its <see cref="VelvetFontFamily.name"/>.</summary>
        public static void Register(VelvetFontFamily? family)
        {
            if (family == null || string.IsNullOrEmpty(family.name))
            {
                return;
            }

            NameKeyedRegistry.Set(family.name, family, _families);
            FontsChanged?.Invoke();
        }

        /// <summary>
        /// Registers (or replaces) a batch of families and, optionally, the <see cref="DefaultFamily"/>,
        /// raising <see cref="FontsChanged"/> once for the whole batch. This is the
        /// representation-agnostic entry point: the families can come from anywhere — built in code, a
        /// CSV importer, MasterMemory, a ScriptableObject, etc. The registry itself has no knowledge of
        /// how the master data is stored.
        /// </summary>
        public static void Register(IEnumerable<VelvetFontFamily>? families, string? defaultFamily = null)
        {
            if (families == null && string.IsNullOrEmpty(defaultFamily))
            {
                return;
            }

            if (families != null)
            {
                foreach (var family in families)
                {
                    if (family != null && !string.IsNullOrEmpty(family.name))
                    {
                        NameKeyedRegistry.Set(family.name, family, _families);
                    }
                }
            }

            if (!string.IsNullOrEmpty(defaultFamily))
            {
                _defaultFamily = defaultFamily;
            }

            FontsChanged?.Invoke();
        }

        /// <summary>Removes a family by name. No-op when it is not registered.</summary>
        public static void Unregister(string? familyName)
        {
            if (!NameKeyedRegistry.Unregister(familyName, _families))
            {
                return;
            }

            FontsChanged?.Invoke();
        }

        /// <summary>Clears every registered family, the addressable cache, and the default family.</summary>
        public static void Clear()
        {
            var hadState = _families.Count > 0 || _defaultFamily != null;
            VelvetFontStack.Release();
            _families.Clear();
            _addrCache.Clear();
            _defaultFamily = null;
            if (hadState)
            {
                FontsChanged?.Invoke();
            }
        }

        private static FontAsset? LoadAddress(string? key)
        {
            TryLoadAddressableFont(key, out var asset);
            return asset;
        }

        // The name of the family that holds asset, the default family first where several do; null where none does.
        internal static string? FamilyOf(FontAsset? asset)
        {
            if (asset == null)
            {
                return null;
            }

            if (_defaultFamily != null && _families.TryGetValue(_defaultFamily, out var preferred) && preferred.Holds(asset, LoadAddress))
            {
                return _defaultFamily;
            }

            foreach (var pair in _families)
            {
                if (pair.Value.Holds(asset, LoadAddress))
                {
                    return pair.Key;
                }
            }

            return null;
        }

        // The family, weight, style and width asset is registered as: in preferred where it holds asset, else in the one
        // FamilyOf picks.
        internal static bool TryDescribe(FontAsset asset, string? preferred, out string family, out float weight,
            out bool italic, out float stretch)
        {
            family = preferred != null && _families.TryGetValue(preferred, out var def) && def.Holds(asset, LoadAddress)
                ? preferred
                : FamilyOf(asset)!;
            weight = 0f;
            italic = false;
            stretch = 0f;
            if (family == null)
            {
                return false;
            }

            foreach (var entry in _families[family].weights)
            {
                if (entry == null)
                {
                    continue;
                }

                var isItalic = TryGetAsset(entry.italic, entry.italicAddress, out var face) && face == asset;
                if (isItalic || (TryGetAsset(entry.upright, entry.uprightAddress, out face) && face == asset))
                {
                    weight = (int)entry.weight;
                    italic = isItalic;
                    stretch = entry.stretch;
                    return true;
                }
            }

            return false;
        }

        // Whether asset is one a family named by family holds, family being one name or a list of them.
        internal static bool NamedHolds(string family, FontAsset asset)
        {
            var names = VelvetFontStack.IsList(family) ? VelvetFontStack.Split(family) : new List<string> { family };
            return names.Exists(name => NameHolds(name, asset));
        }

        private static bool NameHolds(string name, FontAsset asset)
        {
            if (name.StartsWith(VelvetFontStack.AddressPrefix, StringComparison.Ordinal))
            {
                TryLoadAddressableFont(name.Substring(VelvetFontStack.AddressPrefix.Length), out var loaded);
                return loaded == asset;
            }

            return _families.TryGetValue(name, out var def) && def.Holds(asset, LoadAddress);
        }

        /// <summary>True when a family with the given name is registered.</summary>
        public static bool IsRegistered(string? familyName) => NameKeyedRegistry.IsRegistered(familyName, _families);

        /// <summary>
        /// Resolves a font request to a <see cref="ResolvedFont"/>. When <paramref name="family"/> is null
        /// the <see cref="DefaultFamily"/> is used. Returns a result with <see cref="ResolvedFont.HasAsset"/>
        /// false (but meaningful residual flags) when no asset is registered for the request — the caller
        /// then falls back to the binary <c>-unity-font-style</c> threshold.
        /// </summary>
        public static ResolvedFont Resolve(string? family, VelvetFontWeight weight, bool italic)
            => Resolve(family, weight, italic, stretch: 100f);

        /// <summary>
        /// <see cref="Resolve(string?, VelvetFontWeight, bool)"/> for a font-stretch of <paramref name="stretch"/>
        /// percent: the entries of the width nearest the request are searched first, as CSS's font matching
        /// settles the width before the style and the weight.
        /// </summary>
        public static ResolvedFont Resolve(string? family, VelvetFontWeight weight, bool italic, float stretch)
        {
            return VelvetFontStack.IsList(family)
                ? ResolveList(family!, weight, italic, stretch)
                : ResolveFamily(family, weight, italic, stretch);
        }

        // A family list: the first name that resolves to an asset is the one assigned, with its own residual
        // bold and italic, and the assets of the names after it are appended to that asset's fallback table.
        // A name no family is registered under (sans-serif, system-ui) resolves to nothing and is skipped.
        private static ResolvedFont ResolveList(string family, VelvetFontWeight weight, bool italic, float stretch)
        {
            ResolvedFont? primary = null;
            var fallbacks = new List<FontAsset>();
            foreach (var name in VelvetFontStack.Split(family))
            {
                var resolved = ResolveListName(name, weight, italic, stretch);
                if (!resolved.HasAsset)
                {
                    continue;
                }
                if (primary == null)
                {
                    primary = resolved;
                }
                else
                {
                    fallbacks.Add(resolved.Asset!);
                }
            }
            if (primary == null)
            {
                return new ResolvedFont(null, residualBold: (int)weight >= 600, residualItalic: italic);
            }
            VelvetFontStack.Append(primary.Value.Asset!, fallbacks);
            return primary.Value;
        }

        private static ResolvedFont ResolveListName(string name, VelvetFontWeight weight, bool italic, float stretch)
        {
            if (!name.StartsWith(VelvetFontStack.AddressPrefix, StringComparison.Ordinal))
            {
                return ResolveFamily(name, weight, italic, stretch);
            }
            // A single asset has no per-variant faces to choose from, so a heavy or italic request is emulated.
            TryLoadAddressableFont(name.Substring(VelvetFontStack.AddressPrefix.Length), out var asset);
            return new ResolvedFont(asset, residualBold: (int)weight >= 600, residualItalic: italic);
        }

        private static ResolvedFont ResolveFamily(string? family, VelvetFontWeight weight, bool italic, float stretch)
        {
            var familyName = string.IsNullOrEmpty(family) ? _defaultFamily : family;

            // Shared fallback: no usable asset, so the whole request is emulated via -unity-font-style.
            var fallback = new ResolvedFont(null, residualBold: (int)weight >= 600, residualItalic: italic);

            if (string.IsNullOrEmpty(familyName) || !_families.TryGetValue(familyName, out var def))
            {
                return fallback;
            }

            var entryOfStyle = def.FindClosestWeightWithFace(weight, italic, stretch);
            var entry = entryOfStyle ?? def.FindClosestWeight(weight, stretch);
            if (entry == null)
            {
                return fallback;
            }

            FontAsset? asset = null;
            var bakedItalic = false;

            if (italic && TryGetAsset(entry.italic, entry.italicAddress, out var italicAsset))
            {
                asset = italicAsset;
                bakedItalic = true;
            }

            if (asset == null && TryGetAsset(entry.upright, entry.uprightAddress, out var uprightAsset))
            {
                asset = uprightAsset;
            }

            // An upright request over a family that holds only italic faces takes the italic one, as CSS
            // does when no face of the requested style exists.
            if (asset == null && !italic && entryOfStyle == null
                && TryGetAsset(entry.italic, entry.italicAddress, out var onlyItalicAsset))
            {
                asset = onlyItalicAsset;
            }

            if (asset == null)
            {
                return fallback;
            }

            // Faux bold only when a heavy weight was asked for but the matched asset is a light one.
            var residualBold = (int)weight >= 600 && (int)entry.weight < 600;
            var residualItalic = italic && !bakedItalic;
            return new ResolvedFont(asset, residualBold, residualItalic);
        }

        /// <summary>
        /// Loads a Font Asset by Addressables key (for the <c>font-[addr:&lt;key&gt;]</c> arbitrary form),
        /// caching the result. Returns false and logs a warning when the key does not resolve.
        /// </summary>
        public static bool TryLoadAddressableFont(string? key, out FontAsset? asset)
        {
            if (string.IsNullOrEmpty(key))
            {
                asset = null;
                return false;
            }

            return AddressableAssetCache.TryLoad(key, _addrCache, "VelvetFonts", out asset);
        }

        // A direct asset reference wins; otherwise fall back to the addressable key.
        private static bool TryGetAsset(FontAsset? direct, string? address, out FontAsset? asset)
        {
            if (direct != null)
            {
                asset = direct;
                return true;
            }

            return TryLoadAddressableFont(address, out asset);
        }
    }
}
