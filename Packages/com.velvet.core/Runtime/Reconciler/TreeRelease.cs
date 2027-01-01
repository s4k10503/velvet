#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // What a UI Toolkit tree still holds when its root Reconciler is disposed: the elements the unmount tore down have
    // let go of theirs, so this reaches the ones it skipped.
    internal sealed class TreeRelease
    {
        private readonly ReconcilerContext _ctx;
        private readonly UIToolkitHostContext _host;

        internal TreeRelease(ReconcilerContext ctx)
        {
            _ctx = ctx;
            _host = ctx.Host;
        }

        internal void Begin()
        {
            _host.Motion.StyleAnimationScheduler.CancelAll();
            _host.Motion.StyleAnimationScheduler.ReleaseClock();
            _host.Elements.EventManager.Clear();
        }

        internal void ReleaseInstances()
        {
            _host.Occupants.WrapperToInnerMap.Clear();
            ReleasePaint();
            ReleaseStyling();
            ReleaseDrivers();
            ReleaseDragAndDrop();
            ReleaseManipulators();
        }

        private void ReleasePaint()
        {
            var paint = _host.Paint;
            foreach (var (element, binding) in paint.ShadowBindings) BoxShadowSilhouette.Detach(element, binding);
            paint.ShadowBindings.Clear();
            // The baked shadow textures are cached for the process and stay.
            BoxShadowBaker.DisposeMaterial();
            foreach (var binding in paint.ClipPathBindings.Values) binding.DisposeImage();
            paint.ClipPathBindings.Clear();
            foreach (var (element, binding) in paint.RingBindings) RingOverlay.Detach(element, binding);
            paint.RingBindings.Clear();
            foreach (var (element, binding) in paint.BackdropBindings) BackdropFilterLayer.Detach(element, binding);
            paint.BackdropBindings.Clear();
            foreach (var element in paint.SkewTransformed.Keys) AuthoredTransform.Release(element);
            paint.SkewTransformed.Clear();
            paint.SkewDriven.Clear();
            foreach (var (element, binding) in paint.BorderStyleBindings) BorderStyleSilhouette.Detach(element, binding);
            paint.BorderStyleBindings.Clear();
        }

        private void ReleaseStyling()
        {
            var styling = _host.Styling;
            foreach (var (element, binding) in styling.DivideDashBindings) DivideDashPainter.Detach(element, binding);
            styling.DivideDashBindings.Clear();
            foreach (var (element, binding) in styling.TextOverlineBindings) TextOverlineSilhouette.Detach(element, binding);
            styling.TextOverlineBindings.Clear();
            foreach (var (element, probe) in new List<KeyValuePair<VisualElement, LeadingLengthProbe>>(styling.LeadingLengthProbes))
            {
                LeadingLengthProbe.Detach(_ctx, element, probe);
            }
            foreach (var (element, _) in new List<KeyValuePair<VisualElement, TextShownWatch>>(styling.TextShownWatches))
            {
                TextShownWatch.Detach(_ctx, element);
            }
            styling.FontScope.ForgetAll();
        }

        private void ReleaseDrivers()
        {
            var paint = _host.Paint;
            // The baked textures are shared and outlive the tree.
            foreach (var (element, binding) in paint.GradientBackgrounds)
            {
                GradientBackground.Detach(element, binding);
                GradientBackground.Clear(element);
            }
            paint.GradientBackgrounds.Clear();
            foreach (var (element, binding) in paint.AnimationBindings) StyleAnimateDriver.Detach(element, binding);
            paint.AnimationBindings.Clear();
            // A tween the write hook bound is not among these: it runs to its end and settles on its own target.
            foreach (var (element, binding) in paint.FilterTransitionBindings) StyleFilterTransitionDriver.Detach(element, binding);
            paint.FilterTransitionBindings.Clear();

            var scene = _host.Scene;
            foreach (var (element, binding) in scene.SceneViewBindings) SceneViewDriver.Detach(element, binding);
            scene.SceneViewBindings.Clear();
            foreach (var (element, binding) in scene.ParticlesBindings) ParticlesDriver.Detach(element, binding);
            scene.ParticlesBindings.Clear();
            foreach (var (element, binding) in scene.AnchoredBindings) AnchoredDriver.Detach(element, binding);
            scene.AnchoredBindings.Clear();

            var focus = _host.Focus;
            foreach (var (element, binding) in focus.FocusScopeBindings) FocusScopeDriver.Detach(element, binding);
            focus.FocusScopeBindings.Clear();
            focus.ChainedPlaceholders.Clear();
            focus.ChainedHostRoots.Clear();
            focus.AppendedPlaceholders.Clear();
            focus.AppendedHosts.Clear();
            FiberFocusNavigator.DetachAll(_ctx);
        }

        private void ReleaseDragAndDrop()
        {
            // The session first, which holds pointer capture, inline styles and classes on elements. The user's cancel
            // runs inline: a deferred item would fire against the disposed tree, or never where the panel dies with it.
            _host.DragAndDrop.ActiveDrag?.CancelForTeardown(deferUserCallback: false);
            _host.DragAndDrop.Release(_ctx);
        }

        private void ReleaseManipulators()
        {
            // Ahead of any manipulator that turns a payload off: while this holds state, moving a gate token re-derives
            // an element's passes into the paint and driver tables, which are emptied by now, and nothing would detach
            // what that puts there. A width token still re-derives the layout manipulators, which go last.
            _host.VariantGates.VariantGateClasses.Clear();

            var styling = _host.Styling;
            RemoveAll(styling.GestureManipulators);
            RemoveAll(styling.VariantManipulators);
            RemoveAll(styling.ConditionalVariantManipulators);
            RemoveAll(styling.ContainerVariantManipulators);
            RemoveAll(styling.RelationalVariantManipulators);
            styling.RelationalTreeWatch.UnwatchAll();
            RemoveAll(styling.HasVariantManipulators);
            RemoveAll(styling.ChildVariantManipulators);
            // Over a copy: a detach closes its leaf through GateStackedVariant, which can remove from this table.
            foreach (var stacked in new List<StyleStackedVariantManipulator>(_host.StackedVariants.StackedVariantManipulators.Values))
            {
                stacked.target?.RemoveManipulator(stacked);
            }
            _host.StackedVariants.ClearStackedVariants();
            RemoveAll(styling.GapManipulators);
            RemoveAll(styling.CompositeFlowManipulators);
            RemoveAll(styling.DivideManipulators);
            RemoveAll(styling.GridManipulators);
            RemoveAll(styling.TextBalanceManipulators);
            RemoveAll(styling.FlexMinSizeManipulators);

            foreach (var scope in styling.PointerEventsScopes.Values)
            {
                // MUTANT_SURVIVES(unreachable): no case leaves a scope in the table by now, since the unmount
                // reconcile ahead of Dispose releases the scope of each element it tears down; this loop is for an
                // element that reconcile skipped, a shape no fixture builds.
                scope.Release();
            }
            // MUTANT_SURVIVES(equivalent): a disposed context runs no pass that walks the table, and a second
            // Release of a scope still listed drops nothing.
            styling.PointerEventsScopes.Clear();
        }

        private static void RemoveAll<TManipulator>(ElementSideTable<TManipulator> table) where TManipulator : IManipulator
        {
            foreach (var (element, manipulator) in table) element.RemoveManipulator(manipulator);
            table.Clear();
        }

        internal void ReleaseSurfaces()
        {
            _host.ZLayers.PendingSettles.Clear();
            // MUTANT_SURVIVES(equivalent): as at the pass boundary, an entry outliving its queue is never read.
            _ctx.PendingHostPlaceholders.Clear();
            _host.Occupants.ZLayerPlaceholders.Clear();
            _host.ZLayers.PendingZLayerRemovals.Clear();
            _ctx.PendingZLayerDeadReals.Clear();
            _host.ZLayers.PendingZLayerResorts.Clear();
            var panels = _host.Panels;
            // PanelState.SamePanelPortalBridges owns why these are released rather than left to their panels.
            foreach (var bridge in panels.SamePanelPortalBridges.Values) bridge.Release();
            panels.SamePanelPortalBridges.Clear();
            // MUTANT_SURVIVES(unreachable, line removed): no fixture leaves a row in the table by now, for the reason
            // PanelState.ReleasePortalRowFamilies gives.
            panels.ReleasePortalRowFamilies();
            // A layer's host stays when its last child leaves, so this is where it goes. A world-space host goes with
            // its placeholder, and is here where that was never torn down.
            foreach (var record in panels.LayerHosts.Values) PanelHostFactory.Destroy(record);
            panels.LayerHosts.Clear();
            foreach (var record in panels.WorldSpaceBindings.Values) PanelHostFactory.Destroy(record);
            panels.WorldSpaceBindings.Clear();
            // MUTANT_SURVIVES(unreachable, line removed): no fixture leaves a retired host to the sweep.
            // Each one a fixture retires goes in the FinishPass of the pass it was retired in.
            PanelPortals.ReleaseRetired(_ctx);
            foreach (var controller in _ctx.Host.Elements.VirtualListControllers.Values) controller.Dispose();
            _ctx.Host.Elements.VirtualListControllers.Clear();
        }
    }
}
