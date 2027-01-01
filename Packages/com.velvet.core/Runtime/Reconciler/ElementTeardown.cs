using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.UIElements;

namespace Velvet
{
    // UI Toolkit's part of an element's teardown, which FiberElementCleaner walks the removed rows for: the
    // per-element resource categories, and the pool an element goes back to.
    internal sealed class ElementTeardown
    {
        private readonly ReconcilerContext _ctx;
        private readonly Stack<(IPanel? Panel, VisualElement? EnclosingRoot)> _removals = new();

        internal ElementTeardown(ReconcilerContext ctx)
        {
            _ctx = ctx;
        }

        // at shares the panel root is leaving, where root is out of its parent already. The panel is read ahead of the
        // teardown, whose cleanups can take root out.
        internal void Enter(VisualElement root, VisualElement at, bool discarded)
        {
            _removals.Push((at.panel, _ctx.Host.Occupants.DiscardedSubtreeRoot));
            _ctx.Host.Occupants.DiscardedSubtreeRoot = discarded ? root : null;
        }

        internal void Exit(VisualElement root)
        {
            var (panel, enclosingRoot) = _removals.Pop();
            _ctx.Host.Occupants.DiscardedSubtreeRoot = enclosingRoot;
            // After the teardown, whose restore focus reads the focus this would drop.
            PanelFocusMemory.Forget(panel, root);
        }

        // Split into cohesive groups, called in their original sequence — see
        // CleanupEffectAndStyleBindingResources' own note on why MotionLayoutIdDriver must run before
        // SweepElementSideTables. A drag session's classes come off first, through the element's class
        // projection, which the style group drops; the session itself is cancelled with the other drag
        // bindings, once the style group has unbound the element's handlers.
        internal void TearDown(VisualElement element)
        {
            var wrappers = _ctx.Host.Occupants.WrapperToInnerMap;
            if (wrappers.Count > 0) wrappers.Remove(element);
            _ctx.Host.DragAndDrop.ActiveDrag?.ReleaseClassesOf(element);
            CleanupEffectAndStyleBindingResources(element);
            CleanupPaintResources(element);
            CleanupFocusAndNavigationResources(element);
            CleanupDndResources(element);
            CleanupControllerResources(element);
            RescueFocusFromWorldSpaceHost(element);
        }

        // Animation/layout scheduling, the event registry, and every
        // manipulator-backed or pure side-table style binding (variants, gap/divide/grid/balance,
        // arbitrary values).
        private void CleanupEffectAndStyleBindingResources(VisualElement element)
        {
            _ctx.Host.Motion.StyleAnimationScheduler.CancelEnter(element, teardown: true);
            ActivityMotions.ForgetPresetEnter(_ctx, element);
            _ctx.Host.Motion.MotionsInActivities.GetValueOrDefault(element)?.LetGoOfPaint();
            // Teardown-flavored: this element is being released for good (pool return / disposal), not merely
            // interrupted, so an ordinary CancelExit's reversal hand-off (which assumes the element keeps
            // living) must not run even though it can still be attached at this point — DOM detachment is the
            // caller's own job, performed after this cleanup.
            _ctx.Host.Motion.StyleAnimationScheduler.CancelExitForTeardown(element);
            // A descendant Motion leaving before its presence exit completes stops holding the exiting child;
            // the cancel above keeps that exit from completing as well.
            if (_ctx.Host.Motion.PresenceDescendantExitPlans.Remove(element, out var exitPlan))
            {
                exitPlan.TearDown(element);
            }
            // Must run BEFORE SweepElementSideTables below: it reads ElementToLayoutId (one of the
            // pure side-tables that call clears) to find this element's layoutId, if any, and cancels
            // its in-flight tick / drops its LayoutIdRegistry entry so a departing element's tween
            // never keeps ticking against it.
            MotionLayoutIdDriver.CancelForTeardown(element, _ctx);
            var belowDiscardedRoot = _ctx.Host.Occupants.IsBelowDiscardedRoot(element);
            if (belowDiscardedRoot) _ctx.Host.Elements.EventManager.ForgetDiscardedBindings(element);
            else _ctx.Host.Elements.EventManager.UnbindAll(element);
            // A pooled Button is handed out again as the same instance, so the press origin recorded for it must
            // not survive into whatever mounts it next; its gate callbacks stay registered (Park).
            if (element is Button button)
            {
                if (belowDiscardedRoot) _ctx.Host.Elements.EventManager.ForgetDiscarded(button);
                else if (_ctx.Host.Occupants.DiscardedSubtreeRoot == null && PoolKindOf(button) == PoolKind.Button) _ctx.Host.Elements.EventManager.Park(button);
                else _ctx.Host.Elements.EventManager.Forget(button);
            }
            RelationalSourceSet.DropDeparted(_ctx, element);
            _ctx.ReleaseElementSideTables(element.AsInstance(), TeardownStage.Variants);
            // Must run before SweepElementSideTables: that drops the claim, after which the [&>*]: container
            // that applied the payloads can no longer release them from this element.
            if (_ctx.Host.Styling.ChildVariantOwners.TryGetValue(element, out var variantOwner))
            {
                ((StyleChildVariantManipulator)variantOwner).ReleasePayloads(element);
            }
            if (StyleInputBoxSurface.IsControl(element))
            {
                FiberNodePatcher.ReleaseSideTableVariants(_ctx, element);
            }
            // The pure side-tables (structural / has-[.class]: / data-/aria- rules + their attribute store /
            // supports- / Motion applied-classes) carry no manipulator and no disposable resource — their
            // applied payloads die with the element — so dropping the element's entry is the whole teardown.
            // Cleared through one mechanism so a new such side-table is wired by enrolling it in
            // ReconcilerContext, not by adding a line here. Dropping these also prevents a pooled widget from
            // ghosting a prior consumer's attributes / propagated-variant classes into its next mount.
            _ctx.SweepElementSideTables(element.AsInstance());
            // Detaching the element's stacked manipulators releases their inner-variant subscriptions (incl. a
            // stacked dark:'s process-wide VelvetTheme.DarkModeChanged), which would otherwise outlive unmount.
            _ctx.Host.StackedVariants.DetachStackedVariants(element);
            _ctx.ReleaseElementSideTables(element.AsInstance(), TeardownStage.Layout);
            // Before the pool return, which resets a control's own picking mode and not its internals'.
            PointerEventsScope.ReleaseTorn(element);
            // Must run before ClearAll, which drops the holds and the layers the hand-back resolves to.
            StyleArbitraryValueResolver.HandBackAll(element);
            // Ahead of ClearAll, which drops the layer map the watch is recorded in.
            StyleArbitraryValueResolver.ReleaseShownImageWatchOf(element);
            StyleUserClassProperties.ReleaseDeferred(element);
            // Drop the arbitrary-value layer stack so a pooled widget does not inherit a prior consumer's
            // base/variant layers (state ghosting across pool reuse).
            StyleArbitraryValueResolver.ClearAll(element);
            // Same reason for the per-frame drivers' transition suspension: a driver whose release this teardown
            // pre-empted would otherwise stay recorded as an owner, and the reused element's next play would read
            // that stale owner as "another driver is still live" and never hand transitions back to the cascade.
            MotionNativeTransitionGuard.ReleaseAll(element);
            StyleAnimateDriver.ForgetHolds(element);
            ScopedValues.Forget(element);
        }

        // The generateVisualContent-driven paint bindings: shadow/clip/ring/border/divide/overline
        // silhouettes, the baked gradient background, and the animate/filter-transition tick drivers.
        private void CleanupPaintResources(VisualElement element)
        {
            // The colours a ring class named, whether or not a band was drawn: a reused element would hand them to
            // a descendant's -inherit.
            BandColourInheritance.Forget(element);
            _ctx.ReleaseElementSideTables(element.AsInstance(), TeardownStage.Paint);
            _ctx.Host.Styling.FontScope.Forget(element);
            StyleTransitionBehavior.Unwatch(element);
            _ctx.ReleaseElementSideTables(element.AsInstance(), TeardownStage.Drivers);
            if (StyleInputBoxSurface.IsBox(element))
            {
                // The reconciler never binds a field's input box up front, and the pool reset scrubs the
                // control alone, so a tween the write hook bound there would tick onto a pooled field's next
                // consumer.
                StyleFilterTransitionDriver.DetachBound(element);
            }
        }

        // The focus-scope binding (incl. its restore-focus hand-off), the departing-element scrub
        // across every surviving scope's remembered member/restore target, chained-placeholder
        // ring-edge ownership hand-off, and any still-pending navigator attach hook.
        private void CleanupFocusAndNavigationResources(VisualElement element)
        {
            // A range's end can leave before its start, with its content still in place behind it: the scope is
            // torn down at whichever goes first, while focus can still be read inside it.
            if (element is FocusScopeEnd end && FocusScopeRange.StartOf(end) is { } start)
            {
                TearDownFocusScope(start);
            }
            TearDownFocusScope(element);
            // A departing element must not linger as any scope's remembered member or restore target:
            // pooled primitives get recycled into unrelated roles, and the liveness checks at use time
            // (panel / canGrabFocus / Contains) all pass again for a recycled element mounted elsewhere,
            // so focus would land on a widget in a different logical role. Dropping the reference here
            // makes those paths fall back (ring-first entry / skipped restore) instead.
            if (_ctx.Host.Focus.FocusScopeBindings.Count > 0)
            {
                foreach (var scopeBinding in _ctx.Host.Focus.FocusScopeBindings.Values)
                {
                    if (ReferenceEquals(scopeBinding.LastFocusedMember, element)) scopeBinding.LastFocusedMember = null;
                    if (ReferenceEquals(scopeBinding.RestoreTarget, element)) scopeBinding.RestoreTarget = null;
                }
            }
            // A chained portal placeholder unmounting releases both chained registries; if it owned the
            // host's ring-edge escape, ownership is handed to a surviving chained placeholder of the same
            // host (removal from ChainedPlaceholders first, so the departing one cannot re-elect itself).
            if (_ctx.Host.Focus.ChainedPlaceholders.Remove(element, out var chainedRecord))
            {
                FiberFocusNavigator.ReleaseChainedOwnership(element, chainedRecord.Root, _ctx);
            }
            if (_ctx.Host.Focus.AppendedPlaceholders.Count > 0)
            {
                FiberFocusNavigator.ReleaseAppended(element, _ctx);
            }
            // A deferred navigator attach hook still pending on this element unregisters with it — a
            // pooled element must not carry a live hook into its next role.
            if (_ctx.Host.Focus.NavigatorPendingAttachHooks.Count > 0)
            {
                FiberFocusNavigator.ReleasePendingAttachHooks(element, _ctx);
            }
        }

        private void TearDownFocusScope(VisualElement scope)
        {
            if (!_ctx.Host.Focus.FocusScopeBindings.Remove(scope, out var focusScopeBinding))
            {
                return;
            }
            // The registry entry is dropped BEFORE the restore focus fires: the restore's own FocusIn
            // must not see the dying scope as a live contain scope, or the snap-back would revert the
            // restore straight back into the detaching subtree. RestoreFocus itself must still run
            // BEFORE the scope's content physically leaves the tree (UI Toolkit clears the focused element
            // the moment it detaches — the same ordering RescueFocusFromWorldSpaceHost exists for).
            if (focusScopeBinding.Settings.RestoreFocus && FiberFocusNavigator.OwnsTheFocus(scope, focusScopeBinding, _ctx))
            {
                var restore = focusScopeBinding.RestoreTarget;
                if (restore != null && restore.panel != null && restore.canGrabFocus)
                {
                    restore.Focus();
                }
            }
            FocusScopeDriver.Detach(scope, focusScopeBinding);
        }

        // Drag-and-drop bindings: the draggable's pointer-down armer unregisters, and an element that
        // is the active session's source or scope cancels that session teardown-flavored (synchronous
        // scrub so the element reaches the pool clean, deferred user callback — an ARBITRARY user
        // callback run mid-flush could read a half-mutated tree or re-enter the reconciler, so it
        // waits for the flush like effect callbacks do; see DndActiveDrag. Plain state writes from
        // mid-flush are safe — they schedule a follow-up render.)
        private void CleanupDndResources(VisualElement element)
        {
            _ctx.ReleaseElementSideTables(element.AsInstance(), TeardownStage.DragAndDrop);
            _ctx.Host.DragAndDrop.ActiveDrag?.ForgetPressChainElement(element);
        }

        // The controller-owned bindings: VirtualList, which disposes its own pooled buffer.
        private void CleanupControllerResources(VisualElement element)
        {
            if (_ctx.Host.Elements.VirtualListControllers.TryGetValue(element, out var virtualListController))
            {
                virtualListController.Dispose();
                _ctx.Host.Elements.VirtualListControllers.Remove(element);
            }
        }

        // If element is a world-space placeholder whose host panel currently holds focus, hands focus
        // back to the main panel before that panel's content (and soon its whole GameObject) is torn
        // down — otherwise focus would either dangle on an about-to-be-destroyed FocusController or
        // simply vanish, leaving keyboard input going nowhere until the app author notices.
        private void RescueFocusFromWorldSpaceHost(VisualElement element)
        {
            if (!_ctx.Host.Panels.WorldSpaceBindings.TryGetValue(element, out var record)) return;
            var hostFocusController = record.Document != null ? record.Document.rootVisualElement?.panel?.focusController : null;
            if (hostFocusController?.focusedElement != null)
            {
                _ctx.Host.Panels.MainPanelRoot?.Focus();
            }
        }

        // Whether Release puts element in a pool. unplaced is an element given up before it was placed: a Button or a
        // Label is one the caller can have given children, which its pool takes only from a removed row, where a Toggle,
        // a Slider, a SliderInt and a TextField hold a constructed sub-element of their own, so that no count separates it
        // from a V.Custom child; their reset detaches one by exclusion (FiberElementPoolReset.DetachForeignChildren).
        internal static bool Reuses(VisualElement element, bool unplaced)
            => PoolKindOf(element) switch
            {
                PoolKind.None => false,
                PoolKind.Button or PoolKind.Label => !unplaced || element.childCount == 0,
                PoolKind.TextField or PoolKind.Toggle or PoolKind.Slider or PoolKind.SliderInt => true,
            };

        // The type pooling dispatches on: the Button and Label subclasses Velvet itself builds (SkewPickRegion.cs) are
        // the primitives they stand for, where any other subclass keeps its own type and stays out of the pool.
        private static Type PoolingType(VisualElement element)
            => element is SkewPick.Button ? typeof(Button) : element is SkewPick.Label ? typeof(Label) : element.GetType();

        private enum PoolKind { None, TextField, Toggle, Slider, SliderInt, Button, Label }

        // The pool Release puts an element in, None for one it leaves to the collector.
        private static PoolKind PoolKindOf(VisualElement element)
        {
            var type = PoolingType(element);
            if (type == typeof(TextField)) return PoolKind.TextField;
            if (type == typeof(Toggle)) return PoolKind.Toggle;
            if (type == typeof(Slider)) return PoolKind.Slider;
            if (type == typeof(SliderInt)) return PoolKind.SliderInt;
            if (type == typeof(Button)) return PoolKind.Button;
            if (type == typeof(Label)) return PoolKind.Label;
            return PoolKind.None;
        }

        // Returns the element to the VNodePool when the type supports pooling.
        // Called after the element has been detached from the DOM hierarchy and Velvet-managed
        // resources have been released. Dispatches on the EXACT runtime type, mirroring the
        // factory's exact-type rent checks: a user subclass of a poolable primitive (mounted via
        // V.Custom<T>) must never enter the shared pool — its own fields and constructor-registered
        // callbacks survive the base-type reset, so a later plain rent would resurrect them on an
        // unrelated mount.
        internal void Release(VisualElement element)
        {
            FiberPropApplier.ForgetRecordedDefaults(element);
            var kind = PoolKindOf(element);
            if (kind == PoolKind.None) return;
            if (FiberExecutionContext.IsSet) s_returnedInThisEntry.Add((element, kind));
            else if (!FiberEffects.AnyPassiveCleanupPending()) Pool(element, kind);
            MotionLayoutIdDriver.ForgetParent(element, _ctx);
        }

        // The pools are process-wide and a UseEffect cleanup still owed can write into an element its setup captured,
        // which this entry may have removed. So what an entry returns reaches the pool where the entry ends, and only
        // where no context owes such a cleanup then (FiberEffects.AnyPassiveCleanupPending), one held for a hidden tree's
        // reveal or a parked pass's commit included; otherwise it is left to the collector, as React never reuses a host
        // instance. Nothing is held past the entry, so what a long hold costs is pooling rather than memory.
        private static readonly List<(VisualElement Element, PoolKind Kind)> s_returnedInThisEntry = new();

        // FiberExecutionContext.End, ahead of the work it releases.
        internal static void SettleEntryReturns()
        {
            if (s_returnedInThisEntry.Count == 0) return;
            try
            {
                if (FiberEffects.AnyPassiveCleanupPending()) return;
                foreach (var (element, kind) in s_returnedInThisEntry) Pool(element, kind);
            }
            finally
            {
                s_returnedInThisEntry.Clear();
            }
        }

        private static void Pool(VisualElement element, PoolKind kind)
        {
            switch (kind)
            {
                case PoolKind.TextField:
                    VNodePool.ReturnTextField((TextField)element);
                    break;
                case PoolKind.Toggle:
                    VNodePool.ReturnToggle((Toggle)element);
                    break;
                case PoolKind.Slider:
                    VNodePool.ReturnSlider((Slider)element);
                    break;
                case PoolKind.SliderInt:
                    VNodePool.ReturnSliderInt((SliderInt)element);
                    break;
                case PoolKind.Button:
                    VNodePool.ReturnButton((Button)element);
                    break;
                case PoolKind.Label:
                    VNodePool.ReturnLabel((Label)element);
                    break;
            }
        }

        // Read off the flag UI Toolkit sets on an element before it sends the element's DetachFromPanelEvent and clears
        // as the element attaches, rather than off a detach callback of Velvet's own: a callback the element's constructor
        // registers runs ahead of any Velvet adds in the same phase, and one that throws stops the dispatch short of the
        // rest. DisposeDetachErrorTests' case of a z-* element whose trickle-down detach callback throws fails where the
        // reading is a callback's. False where the engine no longer has the flag, which removes the element again.
        internal static bool DetachBegan(VisualElement element)
            => (Convert.ToInt64(s_elementFlags?.GetValue(element)) & s_detachedDataSource) != 0;

        private static readonly FieldInfo? s_elementFlags = EngineMember.ElementFlags.ResolveField();

        private static readonly long s_detachedDataSource =
            EngineMember.DetachedDataSourceFlag.ResolveField()?.GetValue(null) is { } flag ? Convert.ToInt64(flag) : 0;
    }
}
