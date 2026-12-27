using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Configures the element's StyleGestureClassManipulator from the whileHover/whileTap/whileFocus class
    // strings — the discrete-state variant layer, distinct from the paint/wrapper effect layers above.
    internal sealed class FiberGestureApplier
    {
        private readonly ReconcilerContext _ctx;

        public FiberGestureApplier(ReconcilerContext ctx)
        {
            _ctx = ctx;
        }

        // Configures (creates / updates / removes) the element's StyleGestureClassManipulator from the
        // whileHover/whileTap/whileFocus class strings. Creates one when gesture classes are present and none
        // exists, updates the existing one's classes when present, and removes it (clearing the tracking entry)
        // once all three class strings are empty.
        internal void ApplyGestureManipulator(VisualElement element, string? whileHoverClass, string? whileTapClass, string? whileFocusClass)
        {
            Apply(element, (whileHoverClass, whileTapClass, whileFocusClass), null);
        }

        // Brings every gesture's classes from the scope they were written under to the one the mount reads now.
        internal void FollowTheme(StyleThemeTokens.Scope before)
        {
            if (!before.DecidesClasses && _ctx.ThemeScope?.DecidesClasses != true)
            {
                return;
            }
            foreach (var (element, manipulator) in new List<KeyValuePair<VisualElement, StyleGestureClassManipulator>>(
                _ctx.GestureManipulators))
            {
                if (manipulator.Declared is { } declared)
                {
                    using var batch = StyleTransitionBehavior.Batch();
                    using var themeScope = StyleThemeTokens.Use(_ctx, element);
                    Apply(element, declared, before);
                }
            }
        }

        private void Apply(VisualElement element, (string? Hover, string? Tap, string? Focus) declared,
            StyleThemeTokens.Scope? before)
        {
            var hoverClasses = V.ParseClassNames(declared.Hover);
            var tapClasses = V.ParseClassNames(declared.Tap);
            var focusClasses = V.ParseClassNames(declared.Focus);
            // Not asked of the split: a class the theme gives another meaning can move from the control to its box, whose
            // manipulator then has to be there with the state it holds.
            var hasGesture = hoverClasses.Length > 0 || tapClasses.Length > 0 || focusClasses.Length > 0;
            // A field's surface classes follow its hover, press and focus on the box, as hover: and focus: do
            // (StyleInputBoxSurface); the rest stay on the control, and the transition classes go to both.
            if (StyleInputBoxSurface.IsControl(element) && StyleInputBoxSurface.TryGetBox(element, out var box))
            {
                Configure(box, StyleInputBoxSurface.Surface(hoverClasses), StyleInputBoxSurface.Surface(tapClasses),
                    StyleInputBoxSurface.Surface(focusClasses), hasGesture, before);
                hoverClasses = StyleInputBoxSurface.NotSurface(hoverClasses);
                tapClasses = StyleInputBoxSurface.NotSurface(tapClasses);
                focusClasses = StyleInputBoxSurface.NotSurface(focusClasses);
            }
            Configure(element, hoverClasses, tapClasses, focusClasses, hasGesture, before);
            if (_ctx.GestureManipulators.TryGetValue(element, out var manipulator))
            {
                manipulator.Declared = declared;
            }
        }

        private void Configure(VisualElement element, string[] hoverClasses, string[] tapClasses, string[] focusClasses,
            bool hasGesture, StyleThemeTokens.Scope? before)
        {
            _ctx.ExpectGatePayload(element, hoverClasses);
            _ctx.ExpectGatePayload(element, tapClasses);
            _ctx.ExpectGatePayload(element, focusClasses);

            if (_ctx.GestureManipulators.TryGetValue(element, out var existing))
            {
                if (hasGesture)
                {
                    existing.UpdateClasses(hoverClasses, tapClasses, focusClasses, before);
                }
                else
                {
                    element.RemoveManipulator(existing);
                    _ctx.GestureManipulators.Remove(element);
                }
            }
            else if (hasGesture)
            {
                var manipulator = new StyleGestureClassManipulator(hoverClasses, tapClasses, focusClasses, _ctx);
                element.AddManipulator(manipulator);
                _ctx.GestureManipulators[element] = manipulator;
            }
        }
    }
}
