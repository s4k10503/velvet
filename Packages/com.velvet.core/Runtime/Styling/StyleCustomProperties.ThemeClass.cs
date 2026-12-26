using System;
using UnityEngine.UIElements;

namespace Velvet
{
    internal static partial class StyleCustomProperties
    {
        /// <summary>
        /// What a theme class (<see cref="StyleThemeClass"/>) writes on <paramref name="element"/> now, as bracketed
        /// utilities holding values: <paramref name="general"/> for the second utility Tailwind emits for the class,
        /// <paramref name="utility"/> for the first. Both are empty for a class the theme cleared and for one whose
        /// variable resolves to nothing; false for a class no theme variable reads. Asked inside
        /// <see cref="StyleThemeTokens.Use(ReconcilerContext, VisualElement)"/>.
        /// </summary>
        internal static bool TryResolveThemeClass(ReconcilerContext? context, VisualElement element, string core,
            out string[] general, out string[] utility)
        {
            general = utility = Array.Empty<string>();
            if (StyleThemeClass.Normalize(core) is not { } reads)
            {
                return StyleThemeClass.IsClearedBundled(core);
            }
            utility = ResolveUtility(context, element, reads);
            if (StyleThemeClass.General(core) is { } second)
            {
                general = ResolveUtility(context, element, second);
            }
            return true;
        }

        /// <summary>
        /// The payloads a bracketed utility gives on <paramref name="element"/>, none where a var() in it resolves to
        /// nothing. An element not in the tree yet holds no variable context, so it reads the theme root's.
        /// </summary>
        internal static string[] ResolveUtility(ReconcilerContext? context, VisualElement element, string utility)
        {
            var consumer = new Consumer(utility, utility, StyleLayerPriority.Base, StyleVariantPayload.NoDeclaration,
                StyleVariantPayload.NoDeclaration, context, themed: true);
            var resolved = Builds(element, consumer)
                || (element.panel == null && context?.ThemeRoot is { } root && Builds(root, consumer));
            return (resolved ? Split(consumer, s_built.ToString()) : null) ?? Array.Empty<string>();
        }

        private static bool Builds(VisualElement element, Consumer consumer)
        {
            s_built.Clear();
            return BuildResolved(element, consumer);
        }
    }
}
