using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

namespace Velvet
{
    // Element-exit teardown: every path that removes an element from its parent funnels through here, so that
    // what the core and the host hold of each is released exactly once (CleanupElementResources).
    internal sealed class FiberElementCleaner
    {
        private readonly ReconcilerContext _ctx;

        public FiberElementCleaner(ReconcilerContext ctx)
        {
            _ctx = ctx;
        }

        // `plan` is the deletion that took the element down ahead of its removal, where one did.
        public void RemoveElement(HostInstance parent, HostInstance element, DeletionPlan? plan = null,
            long turn = ReconcilePass.NoPlace)
        {
            var poolable = PoolableOf(element, plan);
            // A walk whose pass can still be discarded takes nothing down: the teardown is recorded ahead of the
            // removal, and a discard drops both.
            if (ChildListWrites.Undoable)
            {
                MarkFibersLeaving(element);
                ChildListWrites.RecordTeardownAt(new TurnTeardown(this, element, poolable, plan), parent, turn);
                RemoveCleaned(parent, element);
                return;
            }
            CleanupElement(element, element, IsDiscardedAfterCleanup(element, poolable), plan);
            RemoveCleaned(parent, element);
            ReturnOccupantToPool(element, poolable);
        }

        internal void TearDownRemovedRow(HostInstance row, HostInstance poolable, DeletionPlan? plan)
        {
            using var tearingDown = ChildListWrites.TearingDown();
            CleanupElement(row, row, IsDiscardedAfterCleanup(row, poolable), plan);
            ReturnOccupantToPool(row, poolable);
            TakeOutTornDown(row, observedWithin: false);
        }

        // The release of a VirtualList's row, whose removal the list makes itself. turn is where the list's own turn
        // begins, for a row its range lets go.
        internal void CleanupListRow(HostInstance row, TurnAnchor? turn)
        {
            if (!ChildListWrites.Undoable || ChildListWrites.IsCreatedByThePass(row))
            {
                CleanupElement(row);
                return;
            }
            MarkFibersLeaving(row);
            ChildListWrites.RecordTeardown(new TurnTeardown(this, row), turn);
        }

        internal void TearDownListRow(HostInstance row)
        {
            using var tearingDown = ChildListWrites.TearingDown();
            CleanupElement(row);
            TakeOutTornDown(row, observedWithin: false);
        }

        // Takes a row a recorded teardown has cleaned up out ahead of the pass's other writes where React's commit would
        // (ChildListWrites.RemoveTornDown), and with it the relocated elements its cleanup retired, which hold no row of
        // their own. Where any element is relocated that is each row at its turn: the relocated ones leave here, and a row
        // whose removal kept its place would leave behind them.
        internal void TakeOutTornDown(HostInstance row, bool observedWithin)
        {
            ExceptionDispatchInfo? first = null;
            var ordered = observedWithin || _ctx.PendingZLayerDeadReals.Count > 0 || _ctx.HostConfig.KeepsInstancesElsewhere;
            if (_ctx.ChildLists.RemoveTornDown(row, ordered, ref first))
            {
                ReleaseRetiredZLayerReals(static (cleaner, real, poolable) => cleaner.ReturnOccupantToPool(real, poolable), ref first);
            }
            first?.Throw();
        }

        // Marked where the deletion is decided, so no render queued behind it runs a fiber that is leaving.
        private void MarkFibersLeaving(HostInstance element)
        {
            var leaving = _leaving;
            _ctx.ComponentRegistry.CollectFibersIn(element, ref leaving);
            ComponentFiber.BeginDeletion(_leaving);
            _leaving.Clear();
        }

        // Emptied before MarkFibersLeaving returns.
        private readonly List<ComponentFiber> _leaving = new();

        // What a removal that a Teardown runs later reads now: the occupant its pool return hands back and
        // whether the subtree is discarded, the second of which consults PortalState, which an earlier cleanup mutates.
        internal (HostInstance Poolable, bool Discarded) PlanRemoval(HostInstance element, DeletionPlan plan)
        {
            var poolable = PoolableOf(element, plan);
            return (poolable, IsDiscardedAfterCleanup(element, poolable) && !plan.EmptiesAPortalBelow(element, _ctx.ChildLists));
        }

        // The cleanup half of RemoveElement, for a row registered for Teardown before its removal is recorded.
        internal void CleanupRemovedRow(HostInstance element, HostInstance poolable, bool discarded, DeletionPlan plan)
        {
            CleanupElement(element, element, discarded, plan);
            ReturnOccupantToPool(element, poolable);
        }

        // Whether nothing outside the subtree keeps element or anything below it once its removal returns: the
        // slot's poolable occupant is left to the collector, and no Portal's rows inside the subtree are torn out
        // through CleanupPortal, which returns the children it holds to the pools after they were cleaned as
        // descendants of this subtree.
        private bool IsDiscardedAfterCleanup(HostInstance element, HostInstance poolable)
            => !_ctx.HostConfig.Reuses(poolable) && !_ctx.PortalState.HasTargetBelow(element, _ctx.ChildLists);

        // Removes element by reference rather than at the index it was found at: its cleanup can take a child
        // hosted before it out of the same parent (BackdropFilterLayer.Detach), which moves it down a slot.
        private void RemoveCleaned(HostInstance parent, HostInstance element)
            => _ctx.HostCommit.RemoveRow(parent, element);

        // The occupant of a slot its removal hands back, which where a wrapper holds the slot is what it is around. Read
        // ahead of the cleanup, which has the host forget the wrapper.
        private HostInstance PoolableOf(HostInstance element, DeletionPlan? plan = null)
            => (plan?.PoolableOf(element) ?? default).Or(_ctx.HostConfig.WrappedIn(element));

        // Reclaims the slot's poolable occupant after cleanup. An open pass keeps the element until FinishPass has
        // applied its recorded writes (ReleasePendingPoolReturns), so it is reset after its removal, as it is where
        // nothing is recorded.
        private void ReturnOccupantToPool(HostInstance removed, HostInstance poolable)
        {
            if (ChildListWrites.PassIsOpen)
            {
                _ctx.PendingPoolReturns.Enqueue((removed, poolable));
                return;
            }
            ReturnOccupantNow(removed, poolable);
        }

        // A wrapped inner is detached from its wrapper first so a pooled widget never carries the dead wrapper as its
        // parent — mirroring the rollback-orphan path, which already unwraps before reclaiming.
        private void ReturnOccupantNow(HostInstance removed, HostInstance poolable)
        {
            // A removal of it threw: it is neither unwrapped, which would remove its inner a second time, nor handed to a
            // pool as that removal left it.
            if (ChildListWrites.RemovalThrew(removed)) return;
            // Other code has put it somewhere of its own.
            if (!_ctx.HostConfig.ParentOf(removed).IsNone) return;
            if (poolable != removed)
            {
                if (_ctx.HostConfig.ParentOf(poolable) != removed) return;
                _ctx.ChildLists.RemoveFromHierarchy(poolable);
            }
            _ctx.HostConfig.Release(poolable);
        }

        // Runs where FinishPass has applied the pass's recorded removals.
        internal void ReleasePendingPoolReturns()
        {
            var pending = _ctx.PendingPoolReturns;
            ExceptionDispatchInfo? first = null;
            while (pending.Count > 0)
            {
                var (removed, poolable) = pending.Dequeue();
                try
                {
                    ReturnOccupantNow(removed, poolable);
                }
                catch (Exception exception)
                {
                    first ??= ExceptionDispatchInfo.Capture(exception);
                }
            }
            first?.Throw();
        }

        // Returns a created-but-never-placed orphan to the host. Used by the speculative
        // Suspense-primary commit rollback: a primary that suspends discards the elements it created
        // before the suspend, and those orphans were never inserted into a parent so
        // RemoveElement / the general-commit finalize never reach them. EVERY orphan — leaf or
        // container — is cleaned up with what is below it, or the ReconcilerContext's side-tables and the host's
        // would retain the discarded element for the context's whole lifetime.
        public void ReturnRolledBackOrphan(HostInstance element)
        {
            if (element.IsNone) return;
            var host = _ctx.HostConfig;
            // An orphan in a wrapper arrives as the wrapper (HostConfig.FinishCreate), on which stacking facts are
            // recorded that the cleanup of what it is around does not reach.
            var inner = host.WrappedIn(element);
            if (inner != element)
            {
                CleanupElementResources(element);
                _ctx.ChildLists.RemoveFromHierarchy(inner);
                ReturnRolledBackOrphan(inner);
                return;
            }
            var reused = host.Reuses(element, unplaced: true);
            CleanupElementCore(element);
            if (reused) host.Release(element);
        }

        // DOM operations (RemoveAt / RemoveFromHierarchy) are performed by the caller.
        public void CleanupElement(HostInstance element)
            => CleanupElement(element, element, discarded: false, plan: null);

        // `at` and `discarded` are HostConfig.EnterRemoval's. A teardown nested in this one (a portal's children, a
        // relocated element) has its own.
        private void CleanupElement(HostInstance element, HostInstance at, bool discarded, DeletionPlan? plan)
        {
            List<ComponentFiber>? mounted;
            _ctx.HostConfig.EnterRemoval(element, at, discarded);
            try
            {
                // A row a container's deletion took down already has nothing of it left to reach.
                var planned = plan?.Take(element);
                mounted = planned.HasValue ? planned.Value.Mounted : DeletionCommit.TakeDownLeaving(_ctx, this, element);
                // Same wrapper → resources → portal → descendants teardown as the recursive descendant pass.
                CleanupElementCore(element, plan);
            }
            finally
            {
                _ctx.HostConfig.ExitRemoval(element);
            }

            // Wrapper-mounted fibers under this subtree were disposed by the recursive Remove(VE) above, but
            // an inline-mounted fiber nested under a host element anchors on its PARENT FIBER, not a VE: when a
            // host element is torn down out-of-band (type-swap, Portal unmount, VirtualList recycle, presence
            // drop) its owning reconcile never walks into the host (it is an opaque leaf), so the orphan sweep
            // does not reach the fiber and it would survive to be re-paired as a zombie on a same-key re-entry.
            // Dispose by subtree containment here so its effect cleanups fire and a re-entry mounts fresh. This
            // set is disjoint from the orphan sweep's (top-level inline fibers anchor on the parent, outside any
            // removed child), so the disposal does not overlap; FiberRenderer.Dispose is idempotent regardless.
            // The selection is the one DeletionCommit made above.
            if (mounted != null) _ctx.ComponentRegistry.DisposeTogether(mounted);
        }

        // Releases what is held of a single element, by the host and by the core. Writes no child list.
        // Shared logic between CleanupElement and CleanupDescendants.
        private void CleanupElementResources(HostInstance element)
        {
            DetachRef(element);
            _ctx.HostConfig.TearDown(element);
            _ctx.ComponentRegistry.Remove(element);
            // Behind the host's teardown, which reads the tables. Dropping them also prevents a pooled widget from
            // ghosting a prior consumer's attributes / propagated-variant classes into its next mount.
            _ctx.ClearElementSideTables(element);
            _ctx.PrunePresenceParentElementState(element);
            _ctx.PruneSuspenseContainerState(element);
            _ctx.FiberMemoCache.Forget(element);
        }

        // Run ahead of the rest of the teardown in the order a deletion's walk reached the element (DeletionCommit), which
        // leaves nothing for the teardown's own call.
        internal void DetachRef(HostInstance element)
        {
            // An element leaving inside the pass that created it — a row removed after being created, a
            // speculative orphan rolled back — still owes the setup the walk queued for it. Cancelling it
            // is what keeps the drain from installing a ref on an element no tree holds.
            _ctx.DropPendingRefAttach(element);
            _ctx.ForgetRefDetachedWhileHidden(element);
            if (!_ctx.RefCallbacks.TryGetValue(element, out var installedRef)) return;
            _ctx.RefCallbacks.Remove(element);
            // A throw escaping here skips the rest of this element's teardown — including the ring detach whose
            // own note says skipping it strands a live band — and unwinds whichever removal loop called
            // in, so the rows it had not reached yet stay in the tree. One a component's ref throws is captured from that
            // component as what removing a row of its output throws is (ChildListWrites.FileUnderTheOwner), as React's
            // safelyDetachRef captures it; a ref no component rendered has none to start from.
            try
            {
                FiberWorkLoop.RunAsMutationOrLayoutWork(installedRef.Cleanup, static cleanup => cleanup?.Invoke());
            }
            catch (System.Exception exception)
            {
                if (installedRef.Owner != null) ChildListWrites.FileUnderTheOwner(installedRef.Owner, exception);
                else FiberLogger.LogException("FiberElementCleaner", exception);
            }
        }

        private void CleanupPortal(HostInstance element, DeletionPlan? plan)
        {
            _ctx.PendingHostPlaceholders.Remove(element);
            if (plan?.TakePortal(element) is { } detached)
            {
                ForgetPortalPlaceholder(element);
                ReleaseDetachedRows(detached, plan);
            }
            else if (!TakeOutPortalRows(element, plan)) return;
            _ctx.HostConfig.ClosePortal(element);
        }

        // Entry removal happens before target mutation to prevent double processing via CleanupDescendants recursion.
        // Returns whether element stands for a Portal.
        private bool TakeOutPortalRows(HostInstance element, DeletionPlan? plan)
        {
            if (!_ctx.PortalState.TryGetValue(element, out var portalInfo)) return false;
            _ctx.PortalState.Remove(element);
            if (portalInfo.Container == null) return true;
            var target = _ctx.ChildLists.HostOf(portalInfo.Container.AsInstance());

            ReleaseTargetIfLastPortalOn(target);

            // Before the removals: a Portal's top-level Component child mounts inline ON THE TARGET, so
            // the per-element CleanupElement below never reaches its fiber and its effect cleanups would
            // never run (ComponentRegistry.DisposeInlineFibersOwnedByPortal owns why the selection is by
            // the placeholder rather than by the rows being torn out).
            _ctx.ComponentRegistry.DisposeInlineFibersOwnedByPortal(element);
            ForgetPortalPlaceholder(element);

            // Read before any is cleaned: the cleanup of one row can take the rows of a Portal inside it.
            var rows = _ctx.ChildLists.RowsOf(portalInfo.Container);
            foreach (var child in rows)
            {
                var poolable = PoolableOf(child);
                CleanupElement(child, child, discarded: false, plan);
                if (_ctx.ChildLists.ParentOf(child) is { IsNone: false } parent) RemoveCleaned(parent, child);
                ReturnOccupantToPool(child, poolable);
            }

            // MUTANT_SURVIVES(equivalent, boundary): a Portal of no rows leaves its target as it was, and re-deriving
            // a tree no write changed leaves every match in it as it was.
            if (rows.Count > 0) HostCommitQueue.RowsTakenOut(_ctx.HostConfig, target);
            return true;
        }

        private void ForgetPortalPlaceholder(HostInstance placeholder)
        {
            _ctx.PrunePresencePortalState(placeholder);
            _ctx.PruneSuspenseContainerState(placeholder);
            _ctx.FiberMemoCache.Forget(placeholder);
        }

        // For a Portal its deletion detached from the model where it decided (DeletionCommit.DetachPortals), which disposes
        // the fibers it owned with the deletion's own, and records its rows' removal beside the others.
        internal void ReleaseDetachedPortalRows(HostInstance placeholder, DeletionPlan plan)
        {
            if (plan.TakePortal(placeholder) is { } detached) ReleaseDetachedRows(detached, plan);
        }

        // Those a cleanup that read no plan passed: a Portal in a row of a V.VirtualList, which lets go of its rows itself.
        internal void ReleasePortalsLeftIn(DeletionPlan plan)
        {
            foreach (var placeholder in new List<HostInstance>(plan.Portals.Keys)) CleanupPortal(placeholder, plan);
        }

        private void ReleaseDetachedRows(DeletionPlan.DetachedPortal detached, DeletionPlan plan)
        {
            ReleaseTargetIfLastPortalOn(detached.Target);
            foreach (var row in detached.Rows)
            {
                if (plan.CleanedRows.Contains(row)) continue;
                var poolable = PoolableOf(row, plan);
                CleanupElement(row, row, discarded: false, plan);
                ReturnOccupantToPool(row, poolable);
            }
        }

        // Takes a Portal's rows out of the element it is mounted into and leaves it in exactly the
        // unresolved state a Portal that mounted before its id existed carries, so
        // PortalWalk.ContainerToPatch mounts both the same way. Called before
        // anything creates the replacements, which would otherwise pair with the departing children.
        internal void ReleasePortalRangeForRetarget(HostInstance placeholder)
        {
            if (!_ctx.PortalState.TryGetValue(placeholder, out var info))
            {
                return;
            }
            if (info.Container != null && ChildListWrites.IsRecording)
            {
                _ctx.PendingHostPlaceholders.Remove(placeholder);
                DeletionCommit.ReleasePortalRows(_ctx, this, placeholder);
                ForgetPortalPlaceholder(placeholder);
            }
            else
            {
                // The departing children are a deletion's, taken down in its order before TakeOutPortalRows releases them.
                DeletionCommit.TakeDownLeaving(_ctx, this, placeholder);
                _ctx.PendingHostPlaceholders.Remove(placeholder);
                TakeOutPortalRows(placeholder, plan: null);
            }
            _ctx.PortalState[placeholder] = info with { Container = null, Target = default };
        }

        // The Portals sharing a target are many, and this Portal's own PortalState entry is already removed by the time
        // this runs.
        private void ReleaseTargetIfLastPortalOn(HostInstance target)
        {
            if (target.Value is not PortalContainer && !_ctx.PortalState.HasPortalOn(target)) _ctx.HostConfig.ReleaseTarget(target);
        }

        // Tears down the instance the host keeps somewhere else for the slot element holds: it is no descendant of
        // element, so the CleanupDescendants walk below would never reach it on its own. One still standing in a parent
        // is left there (HostConfig.TakeKept says why) for ReleaseRetiredZLayerReals to remove and pool.
        private void CleanupKeptElsewhere(HostInstance element, DeletionPlan? plan)
        {
            var real = _ctx.HostConfig.TakeKept(element, out var stillPlaced);
            if (real.IsNone)
            {
                return;
            }
            var poolable = PoolableOf(real);
            CleanupElement(real, element, discarded: false, plan);
            if (stillPlaced)
            {
                _ctx.PendingZLayerDeadReals.Add(
                    (real, poolable, ChildListWrites.RunRootOf(_ctx.Pass), ChildListWrites.RemovalOwner));
                return;
            }
            ReturnOccupantToPool(real, poolable);
        }

        // Removes and pools the relocated elements CleanupKeptElsewhere left standing. Runs where the row that held them
        // is taken out ahead of its place (TakeOutTornDown), and for the others from Reconciler.FinishPass, where no diff
        // holds a physical index into their parents. A removal that throws does not stop the ones behind
        // it; its failure is filed under the component whose output held the row that retired the element
        // (ChildListWrites.FileUnderTheOwner), or under the run that retired it where no reconcile named one
        // (ChildListWrites.FileUnderTheRun), and the first one nothing files is rethrown once every removal has run.
        internal void ReleaseRetiredZLayerReals()
        {
            ExceptionDispatchInfo? first = null;
            ReleaseRetiredZLayerReals(static (cleaner, real, poolable) => cleaner.ReturnOccupantNow(real, poolable), ref first);
            first?.Throw();
        }

        private void ReleaseRetiredZLayerReals(
            Action<FiberElementCleaner, HostInstance, HostInstance> release, ref ExceptionDispatchInfo? first)
        {
            if (_ctx.PendingZLayerDeadReals.Count == 0)
            {
                return;
            }
            var retired = _ctx.PendingZLayerDeadReals.ToArray();
            _ctx.PendingZLayerDeadReals.Clear();
            foreach (var (real, poolable, root, owner) in retired)
            {
                if (!_ctx.HostConfig.RemovesKept(real, _ctx.ChildLists.RemovalThrewAbove(real))) continue;
                try
                {
                    _ctx.ChildLists.AtOnce(() => _ctx.ChildLists.RemoveFromHierarchy(real));
                }
                catch (Exception exception)
                {
                    var filed = owner != null
                        ? ChildListWrites.FileUnderTheOwner(owner, exception)
                        : ChildListWrites.FileUnderTheRun(_ctx.Pass, root, default, exception);
                    if (!filed) first ??= ExceptionDispatchInfo.Capture(exception);
                }
                release(this, real, poolable);
            }
        }

        // Recursively cleans up the descendants of an element. Removing them is the caller's
        // responsibility. excluded is the one that CleanupElementCore has cleaned already, none for a walk of all.
        private void CleanupDescendants(HostInstance element, HostInstance excluded, DeletionPlan? plan)
        {
            var host = _ctx.HostConfig;
            if (!host.HoldsRows(element)) return;
            var content = host.ContainerOf(element);
            for (var i = 0; i < _ctx.ChildLists.HierarchyCount(content); i++)
            {
                var child = _ctx.ChildLists.HierarchyChild(content, i);
                if (child == excluded || host.IsCleanedElsewhere(child)) continue;
                CleanupElementCore(child, plan);
            }
        }

        // The single element-teardown core: wrapper → resources → portal → descendants recursion, with no
        // child-list write of its own. Shared by CleanupElement (the public entry, which additionally disposes inline
        // fibers under the subtree) and by CleanupDescendants (the recursive loop body), so the wrapper
        // handling lives in exactly one place — duplicating it into both callers would let their wrapper
        // logic silently diverge.
        //
        // What a wrapper is around is a child of the wrapper: it is fully cleaned here and excluded from the
        // wrapper's CleanupDescendants so it is not processed twice.
        //
        // Descendant elements are NOT handed back for reuse here because they leave with the element that holds them
        // and are not surfaced one by one. That is limited to the top-level element of RemoveElement and CleanupPortal.
        private void CleanupElementCore(HostInstance element, DeletionPlan? plan = null)
        {
            var inner = _ctx.HostConfig.WrappedIn(element);
            if (inner == element) inner = default;
            if (!inner.IsNone)
            {
                CleanupElementResources(inner);
                CleanupDescendants(inner, excluded: default, plan);
            }

            CleanupElementResources(element);
            CleanupPortal(element, plan);
            CleanupKeptElsewhere(element, plan);
            CleanupDescendants(element, inner, plan);
        }
    }
}
