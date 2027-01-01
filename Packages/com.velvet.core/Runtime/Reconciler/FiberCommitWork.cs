#nullable enable
using System;
using System.Collections.Generic;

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
        internal static int LogicalMountPointChildCount(ChildListWrites lists, HostInstance mountPoint)
            => !mountPoint.IsNone ? lists.RenderedCount(mountPoint) : 0;

        // Commits an inline-mount fiber's child-count change: its own count and the counts of the fibers
        // whose rows hold its rows, then the recorded starts the change moves — each fiber on the same
        // MountPoint whose rows come after this fiber's. Reached through HostCommitQueue.CloseRows from ReconcileRows,
        // from each ContinueReconcile resume slice and from the force-drain, since a delta can be committed
        // incrementally across slices. No-op when actualDelta is zero.
        //
        // The fibers moved are read off the registry's index of the MountPoint rather than off the sibling
        // chain: a fiber's rows come after this one's whether it is a sibling, a sibling's own inline child or
        // a sibling of a fiber whose rows hold this one's, and the chain reaches only the first.
        internal static void PropagateInlineSlotShift(
            ComponentFiber fiber, int actualDelta)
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
        }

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
            => fiber.MountPoint.IsNone ? null : fiber.Reconciler?.Context.ComponentRegistry.TenancyOf(fiber.MountPoint);

        // A MountPoint's child-count change across a span of work, less the rows a reconcile nested inside
        // the span already moved the recorded starts for. The span's before/after count includes what a
        // boundary's fallback swap inside the fiber's own walk, or a parked fiber drained inside it, changed,
        // and each of those has propagated its own change: counted again here, the starts behind it would
        // move twice.
        internal readonly struct RowCountWindow
        {
            private readonly ChildListWrites _lists;
            private readonly HostInstance _mountPoint;
            private readonly InlineTenancy? _tenancy;
            private readonly int _rowsBefore;
            private readonly int _shiftedBefore;

            internal RowCountWindow(ComponentFiber fiber)
            {
                _lists = fiber.Reconciler!.Context.ChildLists;
                _mountPoint = fiber.MountPoint;
                _tenancy = TenancyOf(fiber);
                _rowsBefore = LogicalMountPointChildCount(_lists, _mountPoint);
                _shiftedBefore = _tenancy?.ShiftedRows ?? 0;
            }

            internal int UnshiftedChange
                => LogicalMountPointChildCount(_lists, _mountPoint) - _rowsBefore
                   - ((_tenancy?.ShiftedRows ?? 0) - _shiftedBefore);
        }

        private static bool IsTenantOf(ComponentFiber? fiber, HostInstance mountPoint)
        {
            // MUTANT_SURVIVES(equivalent, clause removed): a non-inline fiber on a tenant's MountPoint is a root or wrapper.
            // Such a fiber never propagates, is in no tenancy, is never the holder HoldsRowsOf looks for, and
            // carries no Portal placeholder, so walking through it changes nothing any of those read.
            return fiber != null && fiber.IsInlineMounted && fiber.MountPoint == mountPoint;
        }

        private static bool HoldsRowsOf(ComponentFiber outer, ComponentFiber inner)
        {
            for (var holder = inner.Parent; IsTenantOf(holder, inner.MountPoint); holder = holder!.Parent)
            {
                if (ReferenceEquals(holder, outer)) return true;
            }
            return false;
        }

        // Ranges are nested or disjoint, so a start beyond fiber's own is after it unless fiber holds it. At
        // fiber's own start the answer turns on emptiness. A fiber that held rows starts at its first row, and
        // a tenant starting there either holds that row or holds none and sits before it. One that held none
        // sits before any tenant's first row there; between two that hold none this takes the committed
        // sibling order.
        private static bool IsPlacedAfter(ComponentFiber tenant, ComponentFiber fiber, bool fiberHeldNoRows)
        {
            if (ReferenceEquals(tenant, fiber)) return false;
            if (tenant.MountSlotStart < fiber.MountSlotStart || HoldsRowsOf(fiber, tenant)) return false;
            if (tenant.MountSlotStart > fiber.MountSlotStart) return true;
            if (!fiberHeldNoRows || HoldsRowsOf(tenant, fiber)) return false;
            if (tenant.MountSlotCount > 0) return true;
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
            private readonly HostInstance _enclosing;
            private readonly PlacementUnit? _around;

            internal PortalScope(ReconcilerContext context, ComponentFiber fiber)
            {
                _context = context;
                _enclosing = context.CurrentPortalPlaceholder;
                context.CurrentPortalPlaceholder = EnclosingPortalOf(fiber);
                // A row its list renders in the list's own walk stays in what that walk is in.
                _around = context.Pass.Around;
                if (fiber.IsInlineMounted || _around == null) context.Pass.EnterRun(fiber);
            }

            public void Dispose()
            {
                _context.CurrentPortalPlaceholder = _enclosing;
                _context.Pass.Around = _around;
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
        internal static HostInstance EnclosingPortalOf(ComponentFiber? fiber)
        {
            for (var holder = fiber; holder != null; holder = holder.Parent)
            {
                if (!holder.OwningPortalPlaceholder.IsNone) return holder.OwningPortalPlaceholder;
            }
            return default;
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
            if (fiber.MountPoint.IsNone || fiber.Reconciler?.Context is not { } context) return;
            if (!context.BatchScheduler.RendersHiddenTier) context.BatchScheduler.NoteParkedPass(fiber);
            var host = context.HostScheduler;
            host.Schedule(fiber.MountHost, () => host.Run(fiber.MountHost, fiber, FiberWorkLoop.ContinueReconcile));
        }
    }
}
