#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    internal sealed class UIToolkitHost : HostConfig
    {
        private readonly ReconcilerContext _ctx;
        private readonly FiberNodeFactory _factory;
        private readonly FiberNodePatcher _patcher;
        private readonly FiberElementCleaner _cleaner;
        private readonly PanelPortals _portals;
        private readonly ElementTeardown _teardown;
        private readonly TreeRelease _release;
        private readonly Stack<StyleThemeTokens.Restore> _themes = new();
        private readonly Stack<(bool Entered, int EnclosingLayoutIds)> _newPortals = new();

        // A Reconciler built on its own has no container: it is handed one with each reconcile.
        internal UIToolkitHost(Reconciler core, ReconcilerContext context, VisualElement? container = null,
            MotionClock? motionClock = null)
        {
            _ctx = context;
            _patcher = new FiberNodePatcher(_ctx);
            _ctx.Host.Motion.Motions = new ActivityMotions(_ctx, _patcher);
            _factory = new FiberNodeFactory(_ctx, _patcher, core);
            _cleaner = new FiberElementCleaner(_ctx);
            _portals = new PanelPortals(_ctx);
            _teardown = new ElementTeardown(_ctx);
            _release = new TreeRelease(_ctx);
            Motion = new PresenceMotions(_ctx, _patcher);
            Container = container.AsInstance();
            FrameClock = new PanelFrameClock(_ctx.Host.Motion.StyleAnimationScheduler);
            if (container != null)
            {
                ReadThemeFrom(container);
                SharedRowContainers.NotePlacer(this, _ctx, Container);
            }
            if (motionClock != null) _ctx.Host.Motion.StyleAnimationScheduler.MountOn(motionClock);
            FiberPortalRegistry.TargetRegistered += TargetRegistered;
        }

        private void TargetRegistered(string id, VisualElement target)
            => _ctx.PortalTargetRegistered(id, FiberNodePatcher.GetChildContainer(target).AsInstance());

        internal override HostInstance Container { get; }

        internal override IHostScheduler Scheduler => PanelHostScheduler.Instance;

        internal override IFrameClock FrameClock { get; }

        internal override IMotionHost Motion { get; }

        // A Reconciler built on its own has no container to read the theme from.
        internal override void MountsAt(HostInstance near)
        {
            if (_ctx.Host.Panels.ThemeRoot == null) ReadThemeFrom(near.Element());
        }

        private void ReadThemeFrom(VisualElement root)
        {
            _ctx.Host.Panels.ThemeRoot = root;
            StyleThemeTokens.RegisterMount(root, _ctx);
        }

        public override void Dispose()
        {
            FiberPortalRegistry.TargetRegistered -= TargetRegistered;
            // Released with the tree already, but for one whose first render threw.
            _ctx.Host.Motion.StyleAnimationScheduler.ReleaseClock();
            StyleThemeTokens.Release(_ctx);
            // After the unmount, which releases what the tree itself holds.
            DefaultFamilyRoots.StopSheetWatchesWithoutRoots();
        }

        internal override void BeginRelease() => _release.Begin();

        internal override void ReleaseInstances() => _release.ReleaseInstances();

        internal override void ReleaseSurfaces() => _release.ReleaseSurfaces();

        internal override void BeforePass(HostInstance into)
            => _ctx.Host.Styling.RelationalTreeWatch.Watch(into.ElementOrNull()?.panel);

        internal override void RangePlaced()
            => _ctx.Host.Styling.FontScope.Drain(_ctx.BatchScheduler.Anchor.ElementOrNull());

        internal override void RangeEnded() => PointerEventsScope.RequestSyncAll(_ctx);

        internal override HostRows Rows => LiveRows.Instance;

        internal override HostInstance SlotHolderOf(HostInstance instance)
            => KeepsInstancesElsewhere
                ? FiberZLayerCoordinator.PlaceholderOf(_ctx, instance.Element()).AsInstance().Or(instance)
                : instance;

        internal override HostInstance SlotOwnerOf(HostInstance row)
            => _ctx.Host.Occupants.ZLayerPlaceholders.TryGetValue(row.Element(), out var real) ? real.AsInstance() : row;

        internal override bool KeepsInstancesElsewhere => _ctx.Host.Occupants.ZLayerPlaceholders.Count > 0;

        internal override HostInstance WrappedIn(HostInstance row)
            => WrapperInfrastructure.InnerOf(_ctx, row.Element()).AsInstance();

        internal override HostInstance NodeInstanceOf(HostInstance row)
        {
            var element = SlotOwnerOf(row).Element();
            while (_ctx.Host.Occupants.WrapperToInnerMap.TryGetValue(element, out var inner)) element = inner;
            return element.AsInstance();
        }

        internal override HostInstance RowOf(HostInstance instance)
        {
            var element = instance.Element();
            var outer = WrapperInfrastructure.OuterOf(_ctx, element);
            while (!ReferenceEquals(outer, element))
            {
                element = outer;
                outer = WrapperInfrastructure.OuterOf(_ctx, element);
            }
            return SlotHolderOf(element.AsInstance());
        }

        // Read before the walk so a stylesheet attached since the last one declares its tokens to this one.
        internal override void EnterRender() => _themes.Push(StyleThemeTokens.Pass(_ctx));

        internal override void ExitRender() => _themes.Pop().Dispose();

        internal override HostInstance ContainerOf(HostInstance instance)
            => FiberNodePatcher.GetChildContainer(instance.Element()).AsInstance();

        internal override bool HoldsRows(HostInstance instance) => instance.Element().contentContainer != null;

        internal override HostUpdate CreateInstance(VNode node, ComponentFiber? owner) => _factory.Create(node, owner);

        internal override HostInstance FinishCreate(in HostUpdate made) => _factory.FinishCreate(made);

        internal override HostUpdate PrepareUpdate(HostInstance instance, VNode oldNode, VNode newNode)
            => PanelPortals.IsPortal(newNode)
                ? _portals.PrepareUpdate(instance, oldNode, newNode)
                : _patcher.PrepareUpdate(instance, oldNode, newNode);

        internal override void EnterChildren(in HostUpdate update)
        {
            if (update.OldNode == null) _factory.EnterChildren(update);
            else _patcher.EnterChildren(update);
        }

        internal override void ExitChildren(in HostUpdate update)
        {
            if (update.OldNode == null) _factory.ExitChildren(update);
            else _patcher.ExitChildren(update);
        }

        internal override void ChildrenReconciled(in HostUpdate update) => _patcher.ChildrenReconciled(update);

        internal override void RenderOwnRows(in HostUpdate update, OwnRows which)
        {
            var list = _ctx.Host.Elements.VirtualListControllers[update.Instance.Element()];
            // Ahead of the rows, which render under it, and for the same node too, whose next rows a scroll renders.
            list.DetachedHost?.Capture(_ctx, null);
            if (which == OwnRows.Render) list.Update((VirtualListNode)update.NewNode!);
            else if (which == OwnRows.Revisit) list.Revisit();
        }

        internal override HostInstance FindPortalTarget(HostInstance anchor, VNode portal)
            => _portals.Find(anchor.Element(), portal).AsInstance();

        internal override HostInstance OpenPortal(HostInstance anchor, VNode portal, HostInstance found, HostInstance near)
            => _portals.Open(anchor.Element(), portal, found.ElementOrNull(), near.ElementOrNull()?.panel).AsInstance();

        internal override void ClosePortal(HostInstance anchor) => _portals.Close(anchor.Element());

        internal override void ReleaseTarget(HostInstance target) => _portals.ReleaseTarget(target.Element());

        internal override void RowsTakenOut(HostInstance container)
            => FiberNodePatcher.RestyleTreeAround(_ctx, container.Element());

        internal override void EnterRemoval(HostInstance root, HostInstance at, bool discarded)
            => _teardown.Enter(root.Element(), at.Element(), discarded);

        internal override void ExitRemoval(HostInstance root) => _teardown.Exit(root.Element());

        internal override void TearDown(HostInstance instance) => _teardown.TearDown(instance.Element());

        internal override HostInstance TakeKept(HostInstance row, out bool stillPlaced)
            => FiberZLayerCoordinator.TakeReal(_ctx, row.Element(), out stillPlaced).AsInstance();

        internal override bool RemovesKept(HostInstance instance, bool removalThrewAbove)
        {
            var real = instance.Element();
            FiberZLayerCoordinator.ForgetRetired(real);
            // Taken off the panel with a container whose removal threw after the real's own detach went out: removing
            // it again would send that detach a second time. One the throw stopped short of still names the panel
            // (DisposeDetachErrorTests' engine case pins that), and is removed again, which sends it once.
            return !removalThrewAbove || !ElementTeardown.DetachBegan(real);
        }

        // A relocated element is reached through its placeholder, which stands in the same child list. A retired one was
        // cleaned when it was retired, and an anchor is internal.
        internal override bool IsCleanedElsewhere(HostInstance child)
            => FiberZLayerCoordinator.HoldsNoLogicalSlot(child.Element());

        internal override bool Reuses(HostInstance instance, bool unplaced = false)
            => ElementTeardown.Reuses(instance.Element(), unplaced);

        internal override void Release(HostInstance instance) => _teardown.Release(instance.Element());

        // A Portal's update is all ahead of its rows.
        internal override void CommitUpdate(in HostUpdate update, HostUpdateStep step)
        {
            if (PanelPortals.IsPortal(update.NewNode)) _portals.CommitUpdate(update);
            else _patcher.CommitUpdate(update, step);
        }

        internal override bool UpdatesForTheSameNode(HostInstance instance)
            => _ctx.Host.ZLayers.StackingFacts.Count > 0 && _ctx.Host.ZLayers.StackingFacts.ContainsKey(instance.Element());

        internal override void BeforeRows(HostInstance container)
            => FiberZLayerCoordinator.NoteChildrenReconciled(_ctx, container.ElementOrNull());

        internal override bool EnterRows(HostInstance container)
        {
            var styling = _ctx.Host.Styling;
            if (!styling.HostsChildVariant(container.ElementOrNull())) return false;
            styling.ChildVariantHostDepth++;
            return true;
        }

        internal override void ExitRows() => _ctx.Host.Styling.ChildVariantHostDepth--;

        internal override void EnterNewPortal(HostInstance target)
        {
            var layoutIds = _ctx.Host.LayoutId;
            _newPortals.Push((EnterRows(target), layoutIds.LayoutIdMotionDepth));
            // A layoutId Motion around the Portal is no ancestor of the children on their target.
            layoutIds.LayoutIdMotionDepth = 0;
        }

        internal override void ExitNewPortal()
        {
            var (entered, enclosingLayoutIds) = _newPortals.Pop();
            _ctx.Host.LayoutId.LayoutIdMotionDepth = enclosingLayoutIds;
            if (entered) ExitRows();
        }

        internal override void BeforeFirstPortalRow(HostInstance target)
        {
            if (!target.IsNone) SharedRowContainers.NotePlacer(this, _ctx, target);
        }

        internal override void RowsReconciled(HostInstance container)
        {
            if (container.ElementOrNull() is { } element) PointerEventsScope.NoteReconciledInto(_ctx, element);
        }

        internal override void PlaceKept(HostInstance row, HostInstance kept)
            => FiberZLayerCoordinator.ResolveQueuedMount(_ctx, row.Element(), kept.Element());

        internal override int Mark() => _ctx.Host.ZLayers.PendingSettles.Count;

        internal override void CutTo(int mark, HashSet<HostInstance> created)
        {
            var settles = _ctx.Host.ZLayers.PendingSettles;
            if (settles.Count > mark) settles.RemoveRange(mark, settles.Count - mark);
            foreach (var instance in created)
            {
                if (instance.ElementOrNull() is not { } element) continue;
                _ctx.Host.ZLayers.PendingZLayerResorts.Remove(element);
                _ctx.Host.Styling.TreeRestyleSeeds.Remove(element);
            }
        }

        internal override void DropQueued()
        {
            _ctx.Host.ZLayers.PendingZLayerResorts.Clear();
            _ctx.Host.Styling.TreeRestyleSeeds.Clear();
            _ctx.Host.ZLayers.PendingSettles.Clear();
            _ctx.Host.Panels.DeclaringResolveMisses.Clear();
        }

        internal override void CommitChildren(HostInstance parent) => _patcher.ApplyStructuralVariants(parent.Element());

        // A root without a rule of its own still moves the rows of another root that has one, where the two share a container.
        internal override bool FollowsRows => _ctx.Host.Styling.StructuralVariants.Count > 0 || _ctx.SharesRowContainers;

        internal override void SetHidden(HostInstance instance, bool hidden)
        {
            var element = instance.Element();
            if (hidden)
            {
                SuspenseHiddenElements.Keep(element);
                element.style.display = DisplayStyle.None;
            }
            else if (SuspenseHiddenElements.Take(element) is { } before)
            {
                element.style.display = before;
            }
        }

        internal override void Disappear(HostInstance instance)
        {
            ActivityMotions.Hold(_ctx, instance.Element());
            DndActivityDriver.Hide(instance.Element(), _ctx);
        }

        internal override void Reappear(List<HostInstance> roots) => ActivityMotions.Show(_ctx, roots);

        internal override Action? AttachRef(HostInstance instance, Delegate callback)
            => ((Func<VisualElement, Action?>)callback)(instance.Element());

        internal override void PrepareLayoutRead(HostInstance instance)
            => FiberLayoutReflow.LayOutFor(_ctx, instance.ElementOrNull());

        internal override void At(HostStep step, HostInstance at = default)
        {
            switch (step)
            {
                case HostStep.BeforeWrites:
                    _ctx.Host.Styling.PointerEventsWalkHeld++;
                    break;
                case HostStep.RevealsDone:
                    FocusScopeDriver.FireDeferredAutoFocus(_ctx);
                    break;
                case HostStep.WritesApplied:
                    FiberZLayerCoordinator.SettlePatched(_ctx);
                    break;
                case HostStep.PortalsPlaced:
                    RestyleSeeds();
                    break;
                case HostStep.PlacementEnded:
                    _cleaner.ReleaseRetiredZLayerReals();
                    break;
                case HostStep.DisposalsDone:
                    FiberZLayerCoordinator.DrainTeardowns(_ctx);
                    FiberZLayerCoordinator.ResortLayers(_ctx);
                    break;
                case HostStep.DisposalsEnded:
                    // Behind the z-* release, which removes a relocated element a host's root still holds.
                    PanelPortals.ReleaseRetired(_ctx);
                    break;
                case HostStep.PassEnding:
                    EndPass(at);
                    break;
                case HostStep.PassEnded:
                    PlaceWhatWaited(at);
                    break;
                case HostStep.FlushApplied:
                    FiberNodePatcher.RefreshHasVariants(_ctx, at.ElementOrNull());
                    break;
                case HostStep.LayoutEffectsNext:
                    // Ahead of the layout effects, which read the tree the wave committed.
                    PointerEventsScope.OnDrainEnd(_ctx);
                    break;
                case HostStep.LayoutEffectsDone:
                    _ctx.Host.DragAndDrop.ActiveDrag?.JoinOverlaysAfterCommit();
                    break;
                case HostStep.RenderCommitted:
                    MotionLayoutIdDriver.EndRender(_ctx);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(step), step, null);
            }
        }

        // After the Portals' children joined their targets, whose matches they can change.
        private void RestyleSeeds()
        {
            foreach (var seed in _ctx.Host.Styling.TreeRestyleSeeds)
            {
                _patcher.ApplyStructuralVariants(seed);
            }
            FiberNodePatcher.RefreshHasVariantsAbove(_ctx.Host.Styling.TreeRestyleSeeds);
        }

        private void EndPass(HostInstance reconciledInto)
        {
            // MUTANT_SURVIVES(equivalent, line removed): a seed left behind is re-derived again at the end of
            // the next pass, which reads the tree as it stands then.
            _ctx.Host.Styling.TreeRestyleSeeds.Clear();
            _ctx.Host.ZLayers.PendingSettles.Clear();
            // Declaring-resolution misses are scoped to one top-level pass: retrying the
            // scan next pass is what lets a late-arriving declaring panel resolve.
            _ctx.Host.Panels.DeclaringResolveMisses.Clear();
            // After the placement of the Portals' children, which stand in their targets only then.
            StyleRelationalVariantManipulator.RetargetAll(_ctx);
            // For the same reason: a Portal's target can sit inside a scope. Every walk
            // requested since the pass started was held for this one.
            _ctx.Host.Styling.PointerEventsWalkHeld--;
            PointerEventsScope.OnPassEnd(_ctx, reconciledInto.ElementOrNull());
        }

        private void PlaceWhatWaited(HostInstance reconciledInto)
        {
            // A ring overlay is hosted beside the element it rings, so it can only be placed once that
            // element is in its final parent. At create time it is not — the factory builds the element
            // and the caller inserts it afterwards, and a z-* element is relocated again by the portal
            // drain. Draining here, at the top-level boundary, is the first point where every
            // element created in this pass has its final parent.
            RingOverlay.DrainPendingPlacements(_ctx);
            BackdropFilterLayer.DrainPendingPlacements(_ctx);
            // Same reason: an inherited family is read off the final parent chain (FiberFontScope).
            _ctx.Host.Styling.FontScope.Drain(_ctx.BatchScheduler.Anchor.ElementOrNull());
            _ctx.Host.Panels.SyncPortalRowFamilies();
            // After the placement of the Portals' rows, which puts them onto other panels.
            _ctx.Host.Styling.RelationalTreeWatch.SyncPanels(reconciledInto.ElementOrNull());
        }
    }
}
