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
        /// variable resolves to nothing; false for a class whose own rule applies, alone or beside
        /// <paramref name="general"/>. Asked inside
        /// <see cref="StyleThemeTokens.Use(ReconcilerContext, VisualElement)"/>.
        /// </summary>
        internal static bool TryResolveThemeClass(ReconcilerContext? context, VisualElement element, string core,
            out string[] general, out string[] utility)
        {
            general = StyleThemeClass.General(core) is { } second ? ResolveUtility(context, element, second) : Array.Empty<string>();
            utility = Array.Empty<string>();
            if (StyleThemeClass.Normalize(core) is not { } reads)
            {
                return StyleThemeClass.IsClearedBundled(core);
            }
            utility = ResolveUtility(context, element, reads);
            return true;
        }

        /// <summary>
        /// The payloads a bracketed utility gives on <paramref name="element"/>, none where a var() in it resolves to
        /// nothing. An element the cascade has not reached yet holds no variable context, so it reads the theme root's, and
        /// what a rule declares last for a variable the root has not.
        /// </summary>
        internal static string[] ResolveUtility(ReconcilerContext? context, VisualElement element, string utility)
        {
            var consumer = new Consumer(utility, StyleLayerPriority.Base, StyleVariantPayload.NoDeclaration,
                StyleVariantPayload.NoDeclaration, context, themed: true);
            bool resolved;
            var outer = s_readsDeclared;
            s_readsDeclared = !HasStylesheetContext(element);
            try
            {
                resolved = Builds(s_readsDeclared && context?.Host.Panels.ThemeRoot is { } root ? root : element, consumer);
            }
            finally
            {
                s_readsDeclared = outer;
            }
            return (resolved ? Split(consumer, s_built.ToString()) : null) ?? Array.Empty<string>();
        }

        // Set while a utility resolves for an element the cascade has not reached (ResolveUtility).
        private static bool s_readsDeclared;

        private static bool Builds(VisualElement element, Consumer consumer)
        {
            s_built.Clear();
            return BuildResolved(element, consumer);
        }
    }
}
