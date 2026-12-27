#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The commit phase for a function-component fiber: applies the rendered
    // VNode tree to the host (UI-Toolkit) tree and reconciles the prior committed tree's lifecycle. For
    // wrapper-less (inline-mounted) fibers it also owns the inline-slot geometry: several fibers share one
    // MountPoint, so each commits only its own [MountSlotStart, MountSlotStart + MountSlotCount) sub-range
    // and moves the recorded starts behind it by its child-count delta. Pure functions of the fiber + the
    // trees the orchestrator (FiberRenderer.RenderAndReconcile) hands in after FiberBeginWork produced them.
    internal static class FiberCommitWork
    {
        // The slotLimit of this fiber's own reconcile: the nearest start beyond its own among the co-located
        // fibers of its parent's chain, or int.MaxValue. The chain is the parent's alone, so a fiber that is
        // its holder's last child gets int.MaxValue even where the holder's next sibling's rows follow.
        // A fiber no walk has placed yet (MountSlotCount still -1) is passed over: its start is where a walk
        // still in progress means to put it, and a boundary catching in that walk would be bounded short of
        // its own rows.
        // The chain lists the placed fibers of one mount point in the order of their starts, so the first
        // later one met is the nearest, and a placed fiber's earlier siblings start no later than it does.
        // InlineSlotChainOrderTests pins that order; an unplaced fiber has no place in it, so its walk starts
        // from the head.
        private static int NextInlineSiblingSlotStart(ComponentFiber fiber)
        {
            // MUTANT_SURVIVES(equivalent): a placed fiber holding no rows reading from the head returns the same limit, since the head's walk meets the same first later start; only the walk is longer.
            var first = fiber.MountSlotCount >= 0 ? fiber.Sibling : fiber.Parent?.Child ?? fiber.Sibling;
            for (var sibling = first; sibling != null; sibling = sibling.Sibling)
            {
                if (!ReferenceEquals(sibling, fiber)
                    && sibling.IsInlineMounted
                    // MUTANT_SURVIVES(unreachable, boundary): passing over a placed empty sibling too only lifts
                    // the limit further past this fiber's old rows, and the reconcile reads the limit against
                    // those rows alone unless the container holds fewer of them than the old tree, the desync
                    // ReconcilerInlineSlotDesyncTests pins as never produced by a component.
                    && sibling.MountSlotCount >= 0
                    && sibling.MountPoint == fiber.MountPoint
                    && sibling.MountSlotStart > fiber.MountSlotStart)
                {
                    return sibling.MountSlotStart;
                }
            }
            return int.MaxValue;
        }

        // The mount point's rendered child count, in LOGICAL slots — the basis every stored slotStart
        // shares, so an invisible child appearing or disappearing anywhere in the list cancels out of a
        // before/after delta instead of being read as a rendered child arriving or leaving.
        internal static int LogicalMountPointChildCount(VisualElement? mountPoint)
            => mountPoint != null ? LogicalChildSlots.Count(mountPoint) : 0;

        // Commits an inline-mount fiber's child-count change: its own count and the counts of the fibers
        // whose rows hold its rows, then the recorded starts the change moves — each fiber on the same
        // MountPoint whose rows come after this fiber's, and, where this fiber's rows are a Portal's, that
        // Portal's range and the ranges after it. Reached through HostCommitQueue.CloseRows from ReconcileRows,
        // from each ContinueReconcile resume slice and from the force-drain, since a delta can be committed
        // incrementally across slices. No-op when actualDelta is zero.
        //
        // The fibers moved are read off the registry's index of the MountPoint rather than off the sibling
        // chain: a fiber's rows come after this one's whether it is a sibling, a sibling's own inline child,
        // a sibling of a fiber whose rows hold this one's, or a child a neighbouring Portal mounted onto the
        // same target, and the chain reaches only the first.
        internal static void PropagateInlineSlotShift(
            ComponentFiber fiber, int actualDelta, PortalRangeDrift drift = default)
        {
            if (actualDelta == 0) return;
            var mountPoint = fiber.MountPoint;

            var heldNoRows = fiber.MountSlotCount <= 0;
            for (var holder = fiber; IsTenantOf(holder, mountPoint); holder = holder!.Parent)
            {
                holder!.MountSlotCount = Math.Max(holder.MountSlotCount, 0) + actualDelta;
            }

            var tenancy = TenancyOf(fiber);
            if (tenancy != null)
            {
                tenancy.ShiftedRows += actualDelta;
                foreach (var tenant in tenancy.Fibers)
                {
                    if (IsPlacedAfter(tenant, fiber, heldNoRows)) MoveTenant(tenant, actualDelta);
                }
            }
            ShiftPortalRangesAround(fiber, mountPoint, actualDelta, drift);
        }

        // A Portal's range on target, changed before this, changed length by delta. The fibers whose rows lie
        // behind it move with it (PortalSlotTracker.IsBehind decides, as it does for the other Portals' ranges);
        // the range's own fibers were placed by the reconcile that changed it, or are leaving with it. Called
        // beside PortalSlotTracker.ShiftRangesBehind.
        internal static void ShiftTenantsAfterPortalRange(
            ComponentRegistry registry, VisualElement target, VisualElement placeholder, PortalSlotInfo changed, int delta)
        {
            // MUTANT_SURVIVES(equivalent): a zero delta moves no start and adds nothing to the total, so the
            // loop it skips changes nothing.
            if (delta == 0) return;
            var tenancy = registry.TenancyOf(target);
            if (tenancy == null) return;
            tenancy.ShiftedRows += delta;
            MoveTenantsBehind(tenancy, target, placeholder, changed, delta);
        }

        // As ShiftTenantsAfterPortalRange for ranges that leave target together, each given as it was recorded before
        // any of them left, so the fibers on target are read once rather than once per range. A range's own fibers leave
        // with it, so they are not told apart here.
        internal static void ShiftTenantsAfterLeavingRanges(
            ComponentRegistry registry, VisualElement target, List<(int End, int Length)> leaving)
        {
            var tenancy = registry.TenancyOf(target);
            if (tenancy == null) return;
            leaving.Sort(static (a, b) => a.End.CompareTo(b.End));
            var rowsUpTo = new int[leaving.Count + 1];
            for (var i = 0; i < leaving.Count; i++) rowsUpTo[i + 1] = rowsUpTo[i] + leaving[i].Length;
            tenancy.ShiftedRows -= rowsUpTo[leaving.Count];
            foreach (var tenant in tenancy.Fibers)
            {
                var rows = rowsUpTo[EndingAtOrBefore(leaving, tenant.MountSlotStart)];
                // MUTANT_SURVIVES(equivalent, boundary): a move by no rows writes the start it reads.
                if (rows > 0) MoveTenant(tenant, -rows);
            }
        }

        private static int EndingAtOrBefore(List<(int End, int Length)> byEnd, int start)
        {
            var low = 0;
            var high = byEnd.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (byEnd[middle].End <= start) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        private static void MoveTenantsBehind(
            InlineTenancy tenancy, VisualElement target, VisualElement placeholder, PortalSlotInfo changed, int delta)
        {
            foreach (var tenant in tenancy.Fibers)
            {
                var owning = OwningPortalOf(tenant, target);
                if (ReferenceEquals(owning, placeholder)) continue;
                if (!PortalSlotTracker.IsBehind(tenant.MountSlotStart, tenant.MountSlotCount > 0, owning, placeholder, changed))
                {
                    continue;
                }
                MoveTenant(tenant, delta);
            }
        }

        // Brings a Portal's range and what lies behind it up to the rows ahead that other code added to or took
        // from the target, so a render of a component inside the range starts at the component's own rows. The
        // range's length is left as recorded: rows a render still open around this one has put inside it read as
        // length too.
        internal static void CatchUpWithTarget(ReconcilerContext ctx, ComponentFiber fiber)
        {
            var target = fiber.MountPoint;
            var owning = OwningPortalOf(fiber, target);
            if (owning == null) return;
            // The target comparison is ShiftPortalRangesAround's.
            if (!ctx.PortalState.Stored.TryGetValue(owning, out var range) || !ReferenceEquals(range.Target, target)) return;
            var start = PortalRangeTable.DriftOf(range).Start;
            // MUTANT_SURVIVES(equivalent): a zero delta moves no start; the return spares the walk of the ranges.
            if (start == 0) return;
            MoveRangeAndBehind(ctx, owning, range, new PortalRangeDrift(start, 0));
        }

        // As CatchUpWithTarget, for a Portal about to be patched, which also takes the rows other code put inside
        // its range, so the ranges behind move by those too.
        internal static void CatchUpBeforePatch(ReconcilerContext ctx, VisualElement placeholder, VisualElement target)
        {
            if (!ctx.PortalState.Stored.TryGetValue(placeholder, out var range) || !ReferenceEquals(range.Target, target)) return;
            var drift = PortalRangeTable.DriftOf(range);
            if (drift == default) return;
            MoveRangeAndBehind(ctx, placeholder, range, drift);
        }

        // Each range behind moves by as far as its own rows still stand from its record, up to what this one moves
        // them by, so one an earlier catch-up moved stays; a range with no rows to read moves with the range ahead
        // of it. The tenancy's ShiftedRows is left alone: a RowCountWindow subtracts it from a change in the row
        // count, and these starts move with no change in that count.
        private static void MoveRangeAndBehind(
            ReconcilerContext ctx, VisualElement owning, PortalSlotInfo range, PortalRangeDrift drift)
        {
            var stored = ctx.PortalState.Stored;
            var target = range.Target!;
            var behind = new List<KeyValuePair<VisualElement, PortalSlotInfo>>();
            foreach (var pair in stored)
            {
                var other = pair.Value;
                if (ReferenceEquals(pair.Key, owning) || !ReferenceEquals(other.Target, target)) continue;
                if (PortalSlotTracker.IsBehind(other.SlotStart, other.SlotLength > 0, pair.Key, owning, range))
                {
                    behind.Add(pair);
                }
            }
            behind.Sort(static (a, b) =>
            {
                var byStart = a.Value.SlotStart.CompareTo(b.Value.SlotStart);
                if (byStart != 0) return byStart;
                if (ReferenceEquals(a.Key, b.Key)) return 0;
                return PortalSlotTracker.PrecedesInTree(a.Key, b.Key) ? -1 : 1;
            });

            var moves = new Dictionary<VisualElement, int> { [owning] = drift.Start };
            var most = drift.Start + drift.Length;
            var carried = most;
            foreach (var pair in behind)
            {
                if (!PortalRangeTable.TryDriftOf(pair.Value, out var own))
                {
                    moves[pair.Key] = carried;
                    continue;
                }
                moves[pair.Key] = Toward(own.Start, most);
                carried = Toward(own.Start + own.Length, most);
            }

            stored[owning] = range with { SlotStart = range.SlotStart + drift.Start, SlotLength = range.SlotLength + drift.Length };
            foreach (var pair in behind)
            {
                stored[pair.Key] = pair.Value with { SlotStart = pair.Value.SlotStart + moves[pair.Key] };
            }
            var tenancy = ctx.ComponentRegistry.TenancyOf(target);
            if (tenancy == null) return;
            foreach (var tenant in tenancy.Fibers)
            {
                var portal = OwningPortalOf(tenant, target);
                if (portal == null) continue;
                if (moves.TryGetValue(portal, out var by)) MoveTenant(tenant, by);
            }
        }

        // value, held between zero and limit.
        private static int Toward(int value, int limit)
            => limit >= 0 ? Math.Clamp(value, 0, limit) : Math.Clamp(value, limit, 0);

        private static void MoveTenant(ComponentFiber tenant, int delta)
        {
            tenant.MountSlotStart += delta;
            // A tenant whose own time-sliced reconcile is parked captured its slotStart as an absolute offset
            // into the shared parent. This shift moved its already-committed rows within that parent, so
            // re-base the suspended state by the same delta; otherwise its resume writes the remaining rows at
            // stale absolute indices.
            if (tenant.Reconciler?.HasPendingWork == true)
            {
                tenant.Reconciler.RebasePendingSlotStart(delta);
            }
        }

        private static InlineTenancy? TenancyOf(ComponentFiber fiber)
            => fiber.MountPoint == null ? null : fiber.Reconciler?.Context.ComponentRegistry.TenancyOf(fiber.MountPoint);

        // A MountPoint's child-count change across a span of work, less the rows a reconcile nested inside
        // the span already moved the recorded starts for. The span's before/after count includes what a
        // boundary's fallback swap inside the fiber's own walk, or a parked fiber drained inside it, changed,
        // and each of those has propagated its own change: counted again here, the starts behind it would
        // move twice.
        internal readonly struct RowCountWindow
        {
            private readonly VisualElement? _mountPoint;
            private readonly InlineTenancy? _tenancy;
            private readonly int _rowsBefore;
            private readonly int _shiftedBefore;
            // The Portal whose range the fiber's rows are in, where the range named its ends when the span began.
            private readonly VisualElement? _portal;

            // PortalRangeTable.DriftOf that range when the span began: read after it, the rows the span added between
            // the ends, or took from between them, would count as drift.
            internal readonly PortalRangeDrift PortalDrift;

            internal RowCountWindow(ComponentFiber fiber)
            {
                _mountPoint = fiber.MountPoint;
                _tenancy = TenancyOf(fiber);
                _rowsBefore = LogicalMountPointChildCount(_mountPoint);
                _shiftedBefore = _tenancy?.ShiftedRows ?? 0;
                _portal = null;
                PortalDrift = default;
                var portals = fiber.Reconciler?.Context.PortalState;
                // MUTANT_SURVIVES(equivalent, boundary): with no Portal recorded the lookup below finds no range.
                if (portals is not { Count: > 0 }) return;
                var owning = OwningPortalOf(fiber, _mountPoint);
                if (owning == null || !portals.Stored.TryGetValue(owning, out var range)) return;
                if (range.First == null || !ReferenceEquals(range.Target, _mountPoint)) return;
                _portal = owning;
                PortalDrift = PortalRangeTable.DriftOf(range);
            }

            // Where the span replaced rows without changing their number, PropagateInlineSlotShift records no range
            // again, so the ends are named here from the rows that stand there now: a row they named can be back in its
            // pool, and in another Portal's range from there.
            internal void KeepPortalEnds(ComponentFiber fiber)
            {
                if (_portal != null) fiber.Reconciler?.Context.PortalState.Anchor(_portal, PortalDrift);
            }

            internal int UnshiftedChange
                => LogicalMountPointChildCount(_mountPoint) - _rowsBefore
                   - ((_tenancy?.ShiftedRows ?? 0) - _shiftedBefore);
        }

        private static bool IsTenantOf(ComponentFiber? fiber, VisualElement? mountPoint)
        {
            // MUTANT_SURVIVES(equivalent, clause removed): a non-inline fiber on a tenant's MountPoint is a root or wrapper.
            // Such a fiber never propagates, is in no tenancy, is never the holder HoldsRowsOf looks for, and
            // carries no Portal placeholder, so walking through it changes nothing any of those read.
            return fiber != null && fiber.IsInlineMounted && ReferenceEquals(fiber.MountPoint, mountPoint);
        }

        private static bool HoldsRowsOf(ComponentFiber outer, ComponentFiber inner)
        {
            for (var holder = inner.Parent; IsTenantOf(holder, inner.MountPoint!); holder = holder!.Parent)
            {
                if (ReferenceEquals(holder, outer)) return true;
            }
            return false;
        }

        // Ranges are nested or disjoint, so a start beyond fiber's own is after it unless fiber holds it. At
        // fiber's own start the answer turns on emptiness. A fiber that held rows starts at its first row, and
        // a tenant starting there either holds that row or holds none and sits before it. One that held none
        // sits before any tenant's first row there; between two that hold none this takes the committed
        // sibling order, or the order of their Portals where they belong to two.
        private static bool IsPlacedAfter(ComponentFiber tenant, ComponentFiber fiber, bool fiberHeldNoRows)
        {
            if (ReferenceEquals(tenant, fiber)) return false;
            if (tenant.MountSlotStart < fiber.MountSlotStart || HoldsRowsOf(fiber, tenant)) return false;
            if (tenant.MountSlotStart > fiber.MountSlotStart) return true;
            if (!fiberHeldNoRows || HoldsRowsOf(tenant, fiber)) return false;
            if (tenant.MountSlotCount > 0) return true;
            // Two components of different Portals take the order those Portals' ranges take, which
            // PortalSlotTracker.IsBehind reads off the placeholders: the fiber chain need not agree with it once
            // the two were placed by different walks.
            var tenantPortal = OwningPortalOf(tenant, fiber.MountPoint);
            var fiberPortal = OwningPortalOf(fiber, fiber.MountPoint);
            if (tenantPortal != null && fiberPortal != null && !ReferenceEquals(tenantPortal, fiberPortal))
            {
                return PortalSlotTracker.PrecedesInTree(fiberPortal, tenantPortal);
            }
            return FollowsInSiblingChain(tenant, fiber);
        }

        private static bool FollowsInSiblingChain(ComponentFiber tenant, ComponentFiber fiber)
        {
            var later = tenant;
            var earlier = fiber;
            var laterDepth = Depth(later);
            var earlierDepth = Depth(earlier);
            for (; laterDepth > earlierDepth; laterDepth--) later = later.Parent!;
            for (; earlierDepth > laterDepth; earlierDepth--) earlier = earlier.Parent!;
            while (!ReferenceEquals(later.Parent, earlier.Parent))
            {
                later = later.Parent!;
                earlier = earlier.Parent!;
            }
            for (var sibling = earlier.Sibling; sibling != null; sibling = sibling.Sibling)
            {
                if (ReferenceEquals(sibling, later)) return true;
            }
            return false;
        }

        private static int Depth(ComponentFiber fiber)
        {
            var depth = 0;
            for (var ancestor = fiber.Parent; ancestor != null; ancestor = ancestor.Parent) depth++;
            return depth;
        }

        // Read off the nearest fiber of the chain that carries a placeholder, since a fiber below a Portal's
        // own child can have lost its own — ComponentFiber.OwningPortalPlaceholder owns when.
        private static VisualElement? OwningPortalOf(ComponentFiber fiber, VisualElement? mountPoint)
        {
            for (var holder = fiber; IsTenantOf(holder, mountPoint); holder = holder!.Parent)
            {
                if (holder!.OwningPortalPlaceholder != null) return holder.OwningPortalPlaceholder;
            }
            return null;
        }

        // A Portal's recorded range on mountPoint is a start of its own, read by that Portal's patch and its
        // teardown: the range holding fiber takes the change as length, and the ranges after it as start. A
        // fiber below a Portal's child but inside an element of its own carries that Portal's placeholder
        // too, and its rows are not the range's, which is what the target comparison separates.
        private static void ShiftPortalRangesAround(
            ComponentFiber fiber, VisualElement? mountPoint, int delta, PortalRangeDrift drift)
        {
            var table = fiber.Reconciler?.Context.PortalState;
            if (table == null)
            {
                return;
            }
            var owning = OwningPortalOf(fiber, mountPoint);
            var range = default(PortalSlotInfo);
            // As recorded, not as its rows place it: the rows have changed already, so the change would count twice.
            if (owning != null && !table.Stored.TryGetValue(owning, out range))
            {
                return;
            }
            if (ReferenceEquals(range.Target, mountPoint))
            {
                table.Stored[owning!] = range with { SlotLength = range.SlotLength + delta };
                // The rows the component added or removed are not the ones the range was read from.
                table.Anchor(owning!, drift);
                PortalSlotTracker.ShiftRangesBehind(table.Stored, mountPoint, owning!, range, delta);
                table.Stored.AddShiftedBehind(owning!, delta);
                return;
            }
            // Rows of mountPoint's own, which every range on it follows. Only an inline fiber propagates, and
            // one has a MountPoint.
            PortalSlotTracker.ShiftRangesOn(table.Stored, mountPoint!, delta);
        }

        // Follows a reconcile of a Portal target's own children, whose rows sit ahead of every range on the
        // target, so the change in their count moves every range on it and the fibers mounted in those ranges
        // here. rowsBehindBefore is PortalSlotTracker.RowsBehindRanges read before that reconcile:
        // measured behind the ranges rather than as a count, so that a Portal patch or a propagation nested
        // in that reconcile, which moves the ranges itself, is not counted a second time.
        internal static void FollowOwnRows(ReconcilerContext ctx, VisualElement target, int rowsBehindBefore)
        {
            // No range left on target (the reconcile unmounted the last Portal on it) moves nothing.
            var rowsBehindAfter = PortalSlotTracker.RowsBehindRanges(ctx.PortalState.Stored, target);
            var delta = rowsBehindAfter.GetValueOrDefault(rowsBehindBefore) - rowsBehindBefore;
            PortalSlotTracker.ShiftRangesOn(ctx.PortalState.Stored, target, delta);
            var tenancy = ctx.ComponentRegistry.TenancyOf(target);
            if (tenancy == null)
            {
                return;
            }
            foreach (var tenant in tenancy.Fibers)
            {
                // A fiber of the target's own rows can carry the placeholder of a Portal whose range is
                // elsewhere; the reconcile that changed the rows placed it already.
                var owner = OwningPortalOf(tenant, target);
                var range = default(PortalSlotInfo);
                if (owner != null && ctx.PortalState.TryGetValue(owner, out range) && ReferenceEquals(range.Target, target))
                {
                    MoveTenant(tenant, delta);
                }
            }
        }

        // A reconcile of target's own children opens a frame holding PortalSlotTracker.RowsBehindRanges as it
        // stood, and closing it follows the rows that reconcile placed (FollowOwnRows). A Portal on target
        // patched from inside it — one declared among target's own children — rebases the frame after, so a
        // range the patch opens on target, which a frame opened before any range holds as null, is followed
        // too. Opens nothing where no Portal is mounted in the tree.
        internal static void OpenOwnRows(ReconcilerContext ctx, VisualElement target)
        {
            // MUTANT_SURVIVES(equivalent): with no Portal mounted the frame would hold null, which closing passes
            // over and removes.
            if (ctx.PortalState.Count > 0)
            {
                ctx.OwnRowFrames[target] = PortalSlotTracker.RowsBehindRanges(ctx.PortalState.Stored, target);
            }
        }

        // Closes target's frame and returns what it held; null where none was open.
        internal static int? PopOwnRows(ReconcilerContext ctx, VisualElement target)
            => ctx.OwnRowFrames.Remove(target, out var rowsBehind) ? rowsBehind : null;

        internal static void RebaseOwnRows(ReconcilerContext ctx, VisualElement target)
        {
            if (ctx.OwnRowFrames.ContainsKey(target))
            {
                ctx.OwnRowFrames[target] = PortalSlotTracker.RowsBehindRanges(ctx.PortalState.Stored, target);
            }
        }

        // Drains parked time-sliced work before the new reconcile measures childCount. Force-draining
        // commits the remaining child-count delta (e.g. the atomic keyed reorder inserting created
        // elements). For an inline-mount fiber that delta must propagate exactly as the scheduled resume
        // (ContinueReconcile) and the initial pass do — the new reconcile measures childCount AFTER this
        // drain, so it would otherwise absorb the drain's delta and leave the starts behind it stale.
        internal static void DrainPendingWork(ComponentFiber fiber)
        {
            using var portal = new PortalScope(fiber.Reconciler!.Context, fiber);
            if (fiber.IsInlineMounted)
            {
                var drain = new RowCountWindow(fiber);
                var host = fiber.Reconciler!.Context.HostCommit;
                fiber.Reconciler.ContinueReconcileWork(frameBudgetMs: 0);
                host.CloseRows(fiber, drain);
            }
            else
            {
                fiber.Reconciler!.ContinueReconcileWork(frameBudgetMs: 0);
            }
            if (fiber.Reconciler != null)
            {
                foreach (var open in fiber.Reconciler.Context.OpenOldInstances) open.ResolveAgain();
            }
            fiber.PendingOldTree = null;
        }

        internal static void ReconcileOwnRows(
            ComponentFiber fiber, VNode?[] oldTree, VNode?[] newTree, double frameBudgetMs)
            => ReconcileRows(fiber, oldTree, newTree, frameBudgetMs, catchingBoundary: null);

        // An error boundary's own render: a render error below it comes back caught (Reconciler.ReconcileCatching)
        // after the rows the failed render left are propagated like any others, and the records kept against the
        // boundary go through ReconcilerContext.RestoreRecordsOf before the fallback renders. The fallback's own
        // reconcile reads those records for the rows it replaces, and without them leaves those rows on screen
        // (BoundaryCatchScopeTests' own-update cases).
        private static BoundaryCaughtSignal? ReconcileOwnRowsCatching(
            ComponentFiber boundary, VNode?[] oldTree, VNode?[] newTree, double frameBudgetMs)
        {
            var context = boundary.Reconciler!.Context;
            var recordsBefore = context.RecordsOf(boundary);
            var caught = ReconcileRows(boundary, oldTree, newTree, frameBudgetMs, boundary);
            if (caught != null) context.RestoreRecordsOf(boundary, recordsBefore);
            return caught;
        }

        // A fiber's own render, an error boundary's own render, a boundary's fallback swap and an unmount all
        // rewrite the fiber's rows through here, so they are bounded and propagate alike. For inline-mounted
        // fibers the slot footprint is the *expanded* DOM count — newTree may include a top-level Fragment /
        // ContextProvider whose expansion produces a different number of leaves, or descendant ComponentNodes
        // whose own subtrees contribute additional VEs — so the delta is measured as the MountPoint's child count
        // before and after the Reconcile, through RowCountWindow. Wrapper-mounted fibers own their entire
        // MountPoint and don't participate in the shift.
        private static BoundaryCaughtSignal? ReconcileRows(ComponentFiber fiber, VNode?[] oldTree, VNode?[] newTree,
            double frameBudgetMs, ComponentFiber? catchingBoundary)
        {
            fiber.ReconcilingTree = newTree;
            try
            {
                return ReconcileAndPropagateRows(fiber, oldTree, newTree, frameBudgetMs, catchingBoundary);
            }
            finally
            {
                // Cleared rather than put back: a fallback swapped in during the fiber's own render supersedes the
                // output that render was reconciling.
                fiber.ReconcilingTree = null;
            }
        }

        private static BoundaryCaughtSignal? ReconcileAndPropagateRows(ComponentFiber fiber, VNode?[] oldTree,
            VNode?[] newTree, double frameBudgetMs, ComponentFiber? catchingBoundary)
        {
            var reconciler = fiber.Reconciler!;
            using var portal = new PortalScope(reconciler.Context, fiber);
            if (!fiber.IsInlineMounted)
            {
                return reconciler.ReconcileCatching(
                    fiber.MountPoint, oldTree, newTree, frameBudgetMs, 0, int.MaxValue, catchingBoundary);
            }
            reconciler.Context.HostCommit.CatchUpWithTarget(fiber);
            var rows = new RowCountWindow(fiber);
            var slotLimit = NextInlineSiblingSlotStart(fiber);
            var caught = reconciler.ReconcileCatching(
                fiber.MountPoint, oldTree, newTree, frameBudgetMs, fiber.MountSlotStart, slotLimit, catchingBoundary);
            reconciler.Context.HostCommit.CloseRows(fiber, rows);
            return caught;
        }

        // Names the Portal a fiber's rows sit in while those rows are reconciled, by ReconcileRows or by a resumed
        // slice of them, so the fibers they hold are stamped with it as the Portal's own reconcile stamped them; the
        // enclosing value goes back once the rows are done.
        internal readonly struct PortalScope : IDisposable
        {
            private readonly ReconcilerContext _context;
            private readonly VisualElement? _enclosing;

            internal PortalScope(ReconcilerContext context, ComponentFiber fiber)
            {
                _context = context;
                _enclosing = context.CurrentPortalPlaceholder;
                context.CurrentPortalPlaceholder = EnclosingPortalOf(fiber);
            }

            public void Dispose()
            {
                _context.CurrentPortalPlaceholder = _enclosing;
            }
        }

        internal static BoundaryCaughtSignal? ReconcileIntoSlotRange(
            ComponentFiber fiber, VNode?[] oldTree, VNode?[] newTree, double frameBudgetMs, bool deferReconcile)
        {
            // The array this reconcile is expanding, for the children it stamps on the way through.
            var treeContext = fiber.Reconciler?.Context;
            var enclosingFiberTree = treeContext?.CurrentFiberTree;
            if (treeContext != null) treeContext.CurrentFiberTree = newTree;
            try
            {
                if (deferReconcile) return null;
                if (fiber.CatchesErrors) return ReconcileOwnRowsCatching(fiber, oldTree, newTree, frameBudgetMs);
                ReconcileOwnRows(fiber, oldTree, newTree, frameBudgetMs);
                return null;
            }
            finally
            {
                if (treeContext != null) treeContext.CurrentFiberTree = enclosingFiberTree;
            }
        }

        // The Portal whose children the fiber's rows are among: the fiber's stamp, or the nearest one up its chain.
        private static VisualElement? EnclosingPortalOf(ComponentFiber fiber)
        {
            for (var holder = fiber; holder != null; holder = holder.Parent)
            {
                if (holder.OwningPortalPlaceholder != null) return holder.OwningPortalPlaceholder;
            }
            return null;
        }

        // Parks the prior committed tree as the baseline a time-sliced reconcile that is still pending resumes
        // against.
        internal static void ParkOldTreeIfPending(
            ComponentFiber fiber, Reconciler? reconciler, VNode?[] oldTree, bool deferReconcile)
        {
            if (deferReconcile || reconciler == null || !reconciler.HasPendingWork) return;
            fiber.PendingOldTree = oldTree;
            ScheduleParkedPassResume(fiber);
        }

        // Kept out of ParkOldTreeIfPending, whose every call would otherwise build this closure
        // (RenderCommitAllocationTests).
        private static void ScheduleParkedPassResume(ComponentFiber fiber)
        {
            if (fiber.MountPoint == null) return;
            fiber.Reconciler?.Context.BatchScheduler.NoteParkedPass(fiber);
            var host = HostSchedulers.For(fiber);
            host.Schedule(fiber.MountPoint, () => host.Run(fiber.MountPoint, fiber, FiberWorkLoop.ContinueReconcile));
        }
    }
}
