using UnityEngine.UIElements;

namespace Velvet
{
    // The wrapper-less PAINT layer for bg-gradient-* utilities: bakes the gradient to a texture and
    // applies it as the element's own background-image (UI Toolkit clips it to the element's
    // border-radius).
    internal sealed class FiberGradientApplier
    {
        private readonly ReconcilerContext _ctx;

        public FiberGradientApplier(ReconcilerContext ctx)
        {
            _ctx = ctx;
        }

        // Create-time entry point: when classNames resolves to an active gradient (bg-gradient-to-* plus
        // at least one from/to stop), bakes it to a texture and applies it as the element's own
        // background-image (UI Toolkit clips it to the element's border-radius). No structural wrapper.
        internal void ApplyGradientOnCreate(VisualElement element, string[] classNames)
        {
            if (!StyleGradientClass.HasGradientClass(classNames)
                || !StyleGradientClass.TryExtract(classNames, element, out var spec, out var measured))
            {
                return;
            }
            var binding = GradientBackground.Bind(element, spec, KeyOf(element));
            _ctx.Host.Paint.GradientBackgrounds[element] = binding;
            SyncMeasuredPoll(element, binding, classNames, measured);
        }

        // The key of the shape utility a variant applied, which TryExtract takes over the element's own.
        private long KeyOf(VisualElement element)
            => _ctx.Host.VariantGates.VariantGateClasses.TryGetValue(element, out var state)
                ? state.StrongestKey(static cls => StyleGradientClass.IsReadableActivator(cls))
                : StyleLayerPriority.Base;

        // Reads the classes again on the element once a length they hold measures has moved (its font, the
        // panel), and binds what they come to there.
        private static void SyncMeasuredPoll(VisualElement element, GradientBinding binding, string[] classNames, bool measured)
            => StyleRelativeLengths.SyncPoll(ref binding.Poll, element, measured,
                (Element: element, Binding: binding, ClassNames: classNames), static moved =>
                {
                    // Under the element's mount's theme scope, as the pass that bound it read the classes: outside it a
                    // palette stop that scope's sheets clear reads as a colour again.
                    using var themeScope = StyleThemeTokens.Use(null, moved.Element);
                    if (StyleGradientClass.TryExtract(moved.ClassNames, moved.Element, out var spec, out _)
                        && !moved.Binding.Spec.Equals(spec))
                    {
                        GradientBackground.Rebind(moved.Element, moved.Binding, spec);
                    }
                });

        // Patch-time reconciliation of an element's gradient against its new class list: re-apply on a changed spec or rank, attach a newly-gradiented element, clear one
        // whose gradient classes were removed, or the steady state (spec unchanged), which skips the re-bake
        // and only re-syncs the sizing to whether another image shows over the bake (the images are ranked by
        // StyleArbitraryValueResolver, so DiffStyles cannot leave the one showing stale).
        internal void ApplyGradientOnPatch(VisualElement element, string[] classNames)
        {
            var bound = _ctx.Host.Paint.GradientBackgrounds.TryGetValue(element, out var current);
            GradientSpec spec = default;
            var measured = false;
            var want = StyleGradientClass.HasGradientClass(classNames)
                && StyleGradientClass.TryExtract(classNames, element, out spec, out measured);

            if (!want)
            {
                if (bound)
                {
                    GradientBackground.Clear(element);
                    GradientBackground.Detach(element, current!);
                    _ctx.Host.Paint.GradientBackgrounds.Remove(element);
                }
                return;
            }
            var key = KeyOf(element);
            if (!bound)
            {
                current = GradientBackground.Bind(element, spec, key);
                _ctx.Host.Paint.GradientBackgrounds[element] = current;
            }
            else if (!current!.Spec.Equals(spec) || current.Key != key)
            {
                current.Key = key;
                GradientBackground.Rebind(element, current, spec);
            }
            else
            {
                GradientBackground.SyncSize(element, current);
            }
            // A new poll for this pass's classes: the one before held the classes it was started with.
            StyleRelativeLengths.SyncPoll(ref current.Poll, element, false, () => { });
            SyncMeasuredPoll(element, current, classNames, measured);
        }
    }
}
