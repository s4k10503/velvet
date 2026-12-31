using System.Collections.Generic;

namespace Velvet
{
    // React's commitDeletionEffectsOnFiber over what one container's reconcile deletes, or over what leaves outside
    // one: the pre-order walk of PreOrderTeardown, which records a component's cleanups
    // (FiberEffects.CleanUpDeleted) and an element's ref detach where it reaches them, and RunPlan runs them in that
    // order. It runs ahead of the removals, which find neither left to run, or, where the pass records its writes, at its
    // owner's turn among them (Teardown).
    internal sealed class DeletionCommit : PreOrderTeardown
    {
        // An instance per walk on the stack, so a cleanup that commits another walk takes an instance of its own.
        private static readonly Stack<DeletionCommit> s_pool = new();

        private FiberElementCleaner _cleaner = null!;
        private HostInstance _container;
        // The placeholder of the Portal whose children the reconcile that began the deletion is of, if it is one's.
        private HostInstance _portal;
        private int _slotStart;
        private OldSlotOccupants? _occupants;
        // Each with the component whose output held it (ChildListWrites.RemovalOwner).
        private readonly List<(int Index, HostInstance Row, ComponentFiber? Owner)> _removedRows = new();
        // The old leaves an orphan's output starts at, each with the element the walk takes the orphan down at.
        private readonly List<(int Index, HostInstance Start)> _orphanRows = new();
        // What the walk decides, which the removals after it read (FiberElementCleaner.CleanupElement).
        private DeletionPlan _deletion = null!;
        private readonly HashSet<HostInstance> _portalsUnderRoots = new();
        // The roots in the order they were added, which CollectHeldFibers walks, the Portals it met in the order it met
        // them, the range of those that sit under each root holding any, and the rows it read of one of them.
        private readonly List<HostInstance> _rootsInOrder = new();
        private readonly List<HostInstance> _metPortals = new();
        private readonly Dictionary<HostInstance, (int First, int End)> _metUnder = new();
        private readonly List<HostInstance> _portalRowsRead = new();
        // The rows of each Portal DetachPortals detached, from its first to its last, with the target they are rows of and
        // the component whose output held the removed row the Portal sat in.
        private readonly Dictionary<HostInstance, (HostInstance Target, List<HostInstance> Rows, ComponentFiber? Owner)>
            _portalRows = new();
        // Where DetachPortals detaches a Portal, the owner of each removed row and of each row it detached, the first named
        // for a row kept, so that finding a Portal's owner costs the elements above its placeholder rather than every row
        // named before it.
        private readonly Dictionary<HostInstance, ComponentFiber?> _rowOwners = new();
        // The ranges DetachPortals takes out, under their target.
        private readonly Dictionary<HostInstance, LeavingRanges> _leavingRanges = new();
        private readonly HashSet<ComponentFiber> _orphans = new();
        private readonly HashSet<ComponentFiber> _collected = new();
        private readonly List<ComponentFiber> _fibers = new();
        private bool _startsInsideARow;
        // The removed rows registered for Teardown before their removals are recorded, in the order registered.
        private readonly List<(HostInstance Parent, HostInstance Element, HostInstance Poolable, HostInstance DiscardedRoot,
            ComponentFiber? Owner)> _cleanups = new();
        // Where the deletion's teardown runs among the pass's recorded writes: the turn of the fiber or construct that owns it.
        private TurnAnchor? _anchor;
        // The Portal ReleasePortalRows empties, whose placeholder no row's cleanup reaches.
        private HostInstance _releasedPortal;
        private bool _deferred;
        private bool _queued;
        private bool _executed;
        // How many of _cleanups have been cleaned up, and the first exception that threw.
        private int _cleaned;
        private System.Runtime.ExceptionServices.ExceptionDispatchInfo? _failedRow;
        private bool _walkOver;
        private bool _recorded;
        private bool _inPool;

        // A container reconcile's deletion: Begin, each old leaf it removes in order, Run, and End after the removals,
        // or where an abort skipped them. Occupants are the container's old leaves, the first at slotStart.
        //
        // A deletion that a pass records its writes for runs at its owner's turn (Queue): the nearest fiber or construct of
        // the walk that kept what it deleted, or the container's own where there is none. A container whose deletions that
        // wait for the apply have several owners holds one DeletionCommit for each, chained through NextGroup.
        internal static DeletionCommit Begin(ReconcilerContext ctx, FiberElementCleaner cleaner, HostInstance container,
            int slotStart, OldSlotOccupants? occupants, TurnAnchor? anchor = null)
        {
            var commit = s_pool.Count > 0 ? s_pool.Pop() : new DeletionCommit();
            commit._inPool = false;
            commit.Ctx = ctx;
            commit._cleaner = cleaner;
            commit._container = container;
            commit._portal = ctx.CurrentPortalPlaceholder;
            commit._slotStart = slotStart;
            commit._occupants = occupants;
            commit._anchor = anchor;
            commit._deletion = DeletionPlan.Rent();
            return commit;
        }

        // The deletion of the same container that runs at another owner's turn, if the container has one.
        internal DeletionCommit? NextGroup;
        // Where this deletion's turn begins among the pass's recorded ops, which orders the groups of one
        // container outer turn before inner (GeneralPathReconciler.SplitByTurn).
        internal int TurnBeginIndex => _anchor?.BeginIndex ?? int.MaxValue;
        // The orphans of the container that this deletion takes down where it is one of several (GeneralPathReconciler.TakeDownTheDeletion).
        internal readonly List<ComponentFiber> OwnOldFibers = new();
        // The fibers Run was given, which hold the orphans this deletion takes down.
        internal List<ComponentFiber>? OldFibers => _oldFibers;
        private List<ComponentFiber>? _oldFibers;
        internal DeletionPlan Plan => _deletion;

        internal void AddRemovedRow(int index, HostInstance row, ComponentFiber? owner) => _removedRows.Add((index, row, owner));

        // The old leaves AddRemovedRow named, in the order it named them.
        internal List<(int Index, HostInstance Row, ComponentFiber? Owner)> RemovedRows => _removedRows;

        // React deletes a parent's children in the order it reconciled them, so the rows are taken in theirs, each
        // removed row as a subtree, and an orphan whose row stays where that row is. The plan is built by BuildPlan, and
        // executed as soon as Settle says it does not wait, or queued for Teardown, and the removals read what it holds
        // of each root.
        internal void Settle(bool deferred)
        {
            _deferred = deferred;
            if (_deferred) DetachPortals();
            else Execute();
        }

        // What CleanupPortal does to the model for each mounted Portal under a root, done where the deletion decides so a
        // later row of the walk reads the slots the removal leaves: the entry leaves PortalState, the ranges and tenants
        // behind its range move up, and its rows, which the plan holds for the cleanup of its placeholder, are recorded
        // as removed by Queue behind the Teardown. The rows are read before any range moves.
        private void DetachPortals()
        {
            foreach (var placeholder in _portalsUnderRoots)
            {
                if (!Ctx.PortalState.TryGetValue(placeholder, out var portal)) continue;
                var target = portal.Target;
                if (target.IsNone) continue;
                var rows = new List<HostInstance>(portal.SlotLength);
                ChildListWrites.Rows(target, portal.SlotStart, portal.SlotStart + portal.SlotLength, rows!);
                var recorded = Ctx.PortalState.Stored[placeholder];
                // MUTANT_SURVIVES(equivalent, boundary): a range of no rows moves nothing.
                if (recorded.SlotLength > 0)
                {
                    if (!_leavingRanges.TryGetValue(target, out var leaving)) _leavingRanges[target] = leaving = new();
                    leaving.Record(recorded.SlotStart + recorded.SlotLength, recorded.SlotLength);
                }
                _deletion.Portals[placeholder] = new DeletionPlan.DetachedPortal(target, rows);
            }
            // MUTANT_SURVIVES(equivalent, guard removed): with no Portal detached nothing looks an owner up in the table.
            if (_deletion.Portals.Count > 0)
            {
                foreach (var (_, row, owner) in _removedRows) _rowOwners.TryAdd(row, owner);
            }
            foreach (var (placeholder, detached) in _deletion.Portals)
            {
                // The range as recorded, not as its rows place it (PortalRangeTable): the rows of the ranges removed before
                // this one are still in the model, and the shifts for them have moved the ranges behind.
                var portal = Ctx.PortalState.Stored[placeholder];
                Ctx.PortalState.Remove(placeholder);
                if (_leavingRanges.TryGetValue(detached.Target, out var ranges))
                {
                    ranges.Remove(portal.SlotStart + portal.SlotLength, portal.SlotLength);
                }
                // MUTANT_SURVIVES(equivalent, boundary): a range of no rows leaves its target as it was, and
                // re-deriving a tree no write changed leaves every match in it as it was.
                if (portal.SlotLength > 0) FiberNodePatcher.RestyleTreeAround(Ctx, detached.Target.Element());
                PortalSlotTracker.ShiftRangesBehind(Ctx.PortalState.Stored, detached.Target, placeholder, portal, -portal.SlotLength);
                var owner = OwnerOfTheRemovedRowHolding(placeholder);
                _portalRows[placeholder] = (detached.Target, detached.Rows, owner);
                foreach (var row in detached.Rows) _rowOwners.TryAdd(row, owner);
            }
            foreach (var (target, leaving) in _leavingRanges)
            {
                FiberCommitWork.ShiftTenantsAfterLeavingRanges(Ctx.ComponentRegistry, target, leaving);
            }
        }

        // The owner of the removed row element sits in, or of the Portal row it sits in, where DetachPortals has met that
        // Portal; null where neither is met. A relocated element stands beside its placeholder rather than under it, and
        // the placeholder is the row, so the walk goes on from there.
        private ComponentFiber? OwnerOfTheRemovedRowHolding(HostInstance element)
        {
            for (HostInstance ve = element; !ve.IsNone; ve = ChildListWrites.ParentOf(ve.Element()).AsInstance())
            {
                ve = FiberZLayerCoordinator.PlaceholderOf(Ctx, ve.Element()).AsInstance().Or(ve);
                if (_rowOwners.TryGetValue(ve, out var owner)) return owner;
            }
            return null;
        }

        // Whether the deletion's cleanups and disposals wait for Teardown, so the walk records the removals of its rows
        // (AddCleanup) instead of making them. They do wherever a pass records.
        internal bool DefersTeardown => _deferred;

        // Registers a removed row of the container for Teardown to clean up, where it is still the container's child, with
        // the component whose output held it.
        internal void AddCleanup(HostInstance parent, HostInstance element, ComponentFiber? owner)
        {
            if (ChildListWrites.PhysicalIndexOf(parent.Element(), element.Element()) < 0) return;
            var (poolable, discardedRoot) = _cleaner.PlanRemoval(element.Element(), _deletion);
            _cleanups.Add((parent, element, poolable.AsInstance(), discardedRoot.AsInstance(), owner));
        }

        // Hides the fibers the deletion disposes and queues Teardown at its owner's turn among the writes recorded so far,
        // ahead of the removals of the rows registered by AddCleanup and of the Portals' rows (DetachPortals), which follow
        // at once. As in React's commitDeletionEffectsOnFiber, the rows of the Portals inside a row leave ahead of the row,
        // which then leaves whole: Teardown cleans up what is inside it through the row's own child list.
        internal void Queue()
        {
            if (!_deferred || _queued) return;
            _queued = true;
            Ctx.ComponentRegistry.HideFibers(_fibers);
            if (ChildListWrites.RecordTeardown(new TurnTeardown(this), _anchor)) _recorded = true;
            else Teardown();
            // MUTANT_SURVIVES(equivalent, boundary): with no Portal detached RemovePortalRowsUnder removes nothing.
            var detachedPortals = _portalRows.Count > 0;
            foreach (var (parent, element, _, _, owner) in _cleanups)
            {
                if (detachedPortals) RemovePortalRowsUnder(element);
                Ctx.HostCommit.RemoveRow(parent, element, owner);
            }
            // The Portals under a removed row AddCleanup did not register.
            for (var i = 0; detachedPortals && i < _removedRows.Count; i++) RemovePortalRowsUnder(_removedRows[i].Row);
        }

        // Removes the rows of the Portals under a root, or under the element the root is the z-layer placeholder of, each
        // behind those of the Portals inside it. Taking the root's entry is what removes each row once.
        private void RemovePortalRowsUnder(HostInstance root)
        {
            if (_metUnder.Remove(root, out var met))
            {
                for (var i = met.First; i < met.End; i++)
                {
                    if (!_portalRows.TryGetValue(_metPortals[i], out var portal)) continue;
                    foreach (var row in portal.Rows)
                    {
                        RemovePortalRowsUnder(row);
                        Ctx.HostCommit.RemoveRow(portal.Target, row, portal.Owner);
                    }
                }
            }
            if (Ctx.ZLayerPlaceholders.TryGetValue(root.Element(), out var real)) RemovePortalRowsUnder(real.AsInstance());
        }

        // The rows of a Portal whose children leave its target while the Portal stays (FiberElementCleaner.
        // ReleasePortalRangeForRetarget), deleted as a removed row's are: out of the model here, taken down and removed
        // where the pass applies its recorded writes.
        internal static void ReleasePortalRows(ReconcilerContext ctx, FiberElementCleaner cleaner, HostInstance placeholder)
        {
            var commit = Begin(ctx, cleaner, container: default, slotStart: 0, occupants: null);
            commit._releasedPortal = placeholder;
            commit._rowOwners[placeholder] = ctx.FiberStack.Current;
            commit.PlanLeaving(placeholder);
            commit.Settle(deferred: true);
            commit.Queue();
            commit.RemovePortalRowsUnder(placeholder);
            commit.Complete();
        }

        // Where the deletion's walk is over. One that was never queued is now, so its fibers do not wait for a teardown
        // that is not coming. The walk and Teardown each end the commit if they come last: an apply the walk's own
        // writes reach can run Teardown before the walk is over.
        internal void Complete()
        {
            _walkOver = true;
            if (!_deferred) End();
            else if (!_queued) Queue();
            // A recorded commit is still held by its anchor: only the teardown call that consumes
            // that reference, or a later Complete once it has been consumed, may return it to the pool.
            else if (_executed && !_recorded) End();
        }

        // What the recorded writes up to this one made room for: the plan's take-downs, with the cleanup of each registered
        // row as they leave it (Leave), then the disposal of the fibers those cleanups did not reach, which waits for
        // DrainDeferredDisposals where this runs while the writes apply. A throw out of the take-downs or a row's cleanup leaves what follows to run, and the first exception
        // is rethrown after them. An error a cleanup throws is captured for its boundary (CommitErrors.Capture), as one
        // thrown in the layout commit is, which TeardownDepth selects.
        internal void Teardown()
        {
            if (_inPool) return;
            // This call consumes the recorded reference, if it is the recorded one: afterwards no
            // anchor holds the commit, so returning it to the pool is safe again.
            var recorded = _recorded;
            _recorded = false;
            if (_executed)
            {
                if (recorded && _walkOver) End();
                return;
            }
            _executed = true;
            var ctx = Ctx;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? first = null;
            ctx.TeardownDepth++;
            try
            {
                try
                {
                    Execute();
                }
                catch (System.Exception exception)
                {
                    first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                }
                // The rows an exception out of a take-down left the plan short of.
                while (_cleaned < _cleanups.Count) CleanUpTheNextRow(observed: false);
                if (!_releasedPortal.IsNone)
                {
                    try
                    {
                        _cleaner.ReleaseDetachedPortalRows(_releasedPortal.Element(), _deletion);
                    }
                    catch (System.Exception exception)
                    {
                        first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                    }
                }
                first ??= _failedRow;
                // The fibers the rows' cleanups did not reach are disposed too, orphans first, since a hidden fiber nothing
                // disposes is registered nowhere and leaks its subscriptions.
                DisposeAll(_fibers, ref first);
            }
            finally
            {
                ctx.TeardownDepth--;
                if (_walkOver) End();
            }
            first?.Throw();
        }

        // React removes a deleted host child once it has taken down what is in it, ahead of the next one's cleanups. The
        // plan leaves the rows in the order they were registered, passing over one that was not.
        protected override void Leave(HostInstance row, HostInstance portal, bool observed)
        {
            if (!_deferred) return;
            if (!portal.IsNone) CleanUpPortalRow(portal, row, observed);
            else if (_cleaned < _cleanups.Count && _cleanups[_cleaned].Element == row) CleanUpTheNextRow(observed);
        }

        private void CleanUpTheNextRow(bool observed)
        {
            var (_, element, poolable, discardedRoot, owner) = _cleanups[_cleaned++];
            CleanUp(element, poolable, discardedRoot, owner, observed);
        }

        private void CleanUpPortalRow(HostInstance placeholder, HostInstance row, bool observed)
        {
            if (!_portalRows.TryGetValue(placeholder, out var portal) || !_deletion.CleanedRows.Add(row)) return;
            var poolable = _deletion.PoolableOf(row);
            if (poolable.IsNone) poolable = _cleaner.PoolableOccupantOf(row.Element()).AsInstance();
            CleanUp(row, poolable, discardedRoot: default, portal.Owner, observed);
        }

        private void CleanUp(HostInstance row, HostInstance poolable, HostInstance discardedRoot, ComponentFiber? owner,
            bool observed)
        {
            // The owner of what this cleanup removes: the removals it records, as a V.VirtualList inside the row clears its
            // rows, and a relocated element it retires.
            using var removing = new ChildListWrites.RemovalOwnerScope(owner);
            try
            {
                _cleaner.CleanupRemovedRow(row.Element(), poolable.Element(), discardedRoot.ElementOrNull(), _deletion);
            }
            catch (System.Exception exception)
            {
                _failedRow ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
            }
            try
            {
                _cleaner.TakeOutTornDown(row.Element(), observed);
            }
            catch (System.Exception exception)
            {
                _failedRow ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
            }
        }

        private void DisposeAll(List<ComponentFiber> fibers, ref System.Runtime.ExceptionServices.ExceptionDispatchInfo? first)
        {
            foreach (var fiber in fibers)
            {
                // MUTANT_SURVIVES(equivalent, guard removed): FiberRenderer.Dispose returns at a disposed fiber, and what DisposeFiber and Hide do after it remove by the fiber as a key.
                if (fiber.IsDisposed) continue;
                try
                {
                    Ctx.ComponentRegistry.DisposeAndRemove(fiber);
                }
                catch (System.Exception exception)
                {
                    first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                }
            }
        }

        // The walk alone: what it reaches is recorded and nothing is taken down, though the fibers it reaches are marked
        // as being deleted (ComponentFiber.BeginDeletion).
        internal DeletionPlan BuildPlan(List<ComponentFiber> oldFibers, HashSet<ComponentFiber> newFibers, int oldLength)
        {
            Collect(oldFibers, newFibers);
            return Order(oldLength);
        }

        // What the walk reaches: the orphans, the roots of the
        // removed rows and the fibers held under them.
        internal void Collect(List<ComponentFiber> oldFibers, HashSet<ComponentFiber> newFibers)
        {
            _oldFibers = oldFibers;
            foreach (var fiber in oldFibers)
            {
                if (newFibers.Contains(fiber) || !_orphans.Add(fiber)) continue;
                _collected.Add(fiber);
                _fibers.Add(fiber);
            }
            foreach (var (_, row, _) in _removedRows) AddRowAsRoot(row);
            CollectHeldFibers();
        }

        // The walk over what Collect reached, in React's order.
        internal DeletionPlan Order(int oldLength)
        {
            ComponentFiber.BeginDeletion(_fibers);
            foreach (var fiber in _fibers) PlaceDeleted(fiber, oldLength);
            _orphanRows.Sort(static (a, b) => a.Index.CompareTo(b.Index));
            var walksRows = WalksRows();
            var next = 0;
            foreach (var (index, row, _) in _removedRows)
            {
                for (; next < _orphanRows.Count && _orphanRows[next].Index <= index; next++)
                {
                    // MUTANT_SURVIVES(equivalent, boundary): an orphan starting at a removed row goes first either way.
                    // The row's visit takes down what starts at the row ahead of the row's ref, and a z-layer
                    // placeholder visited ahead of it holds no ref (FiberZLayerCoordinator.CreatePlaceholder).
                    if (_orphanRows[next].Index < index) TakeDownStartingAt(_orphanRows[next].Start);
                }
                if (walksRows) VisitRow(row);
                else TakeDownStartingAt(row);
                Steps.Add(new Step { Left = row });
            }
            for (; next < _orphanRows.Count; next++) TakeDownStartingAt(_orphanRows[next].Start);
            TakeDownTheRest();
            return _deletion;
        }

        internal void Execute() => RunPlan();

        internal void End()
        {
            // An instance already in the pool must not be pushed again: two Begin calls handing out one instance
            // would let one deletion's ending clear another deletion that is still queued.
            if (_inPool) return;
            Clear();
            _inPool = true;
            s_pool.Push(this);
        }

        // An element leaving outside a container reconcile's deletion, or a Portal placeholder whose children leave
        // its target where no pass records (FiberElementCleaner.ReleasePortalRangeForRetarget), for which it returns the fibers mounted under
        // the element.
        internal static List<ComponentFiber>? TakeDownLeaving(ReconcilerContext ctx, FiberElementCleaner cleaner,
            HostInstance element)
        {
            var commit = Begin(ctx, cleaner, ChildListWrites.ParentOf(element.Element()).AsInstance(), slotStart: 0, occupants: null);
            try
            {
                commit.PlanLeaving(element);
                var mounted = commit._deletion.Roots[element].Mounted;
                commit.RunPlan();
                return mounted;
            }
            finally
            {
                commit.End();
            }
        }

        private void PlanLeaving(HostInstance element)
        {
            AddRowAsRoot(element);
            CollectHeldFibers();
            // With no fiber held below the element and no ref in the context, the walk has nothing to take down.
            if (_fibers.Count == 0 && Ctx.RefCallbacks.Count == 0) return;
            ComponentFiber.BeginDeletion(_fibers);
            foreach (var fiber in _fibers) Place(fiber);
            VisitRow(element);
            TakeDownTheRest();
        }

        // A z-layer placeholder is followed by the element it stands for, as a visit of their parent takes them.
        private void VisitRow(HostInstance row)
        {
            Visit(row);
            if (Ctx.ZLayerPlaceholders.TryGetValue(row.Element(), out var real)) Visit(real.AsInstance());
        }

        private void AddRowAsRoot(HostInstance row)
        {
            AddRoot(row);
            if (Ctx.ZLayerPlaceholders.TryGetValue(row.Element(), out var real)) AddRoot(real.AsInstance());
        }

        private void AddRoot(HostInstance element)
        {
            // MUTANT_SURVIVES(equivalent, guard removed): a root collected again collects the same fibers.
            // Nothing is disposed while the roots are collected, and the new list replaces the entry where it stands.
            // Its second walk meets only Portals the first one met, which are taken once.
            if (_deletion.Roots.ContainsKey(element)) return;
            List<ComponentFiber>? mounted = null;
            Ctx.ComponentRegistry.CollectFibersIn(element, ref mounted);
            _deletion.Roots[element] = new DeletionPlan.PlannedRoot(mounted, _cleaner.PoolableOccupantOf(element.Element()).AsInstance());
            _rootsInOrder.Add(element);
        }

        // The fibers mounted inside the roots, and a Portal's under them: its rows, which mount on its target and
        // become roots too, reached at its placeholder (IsRoot), and its top-level children, which mount on the
        // target among the rows. A Portal inside those rows is found by the next round. The Portals are met by
        // walking the roots, so the cost is what the roots hold rather than every Portal placed. A round meets them in
        // tree order, which is the order DetachPortals lets their rows go in, as React takes the sibling Portals of a
        // deleted subtree.
        private void CollectHeldFibers()
        {
            List<ComponentFiber>? owned = null;
            // MUTANT_SURVIVES(equivalent, boundary): a walk over an empty table meets no placeholder.
            if (Ctx.PortalState.Count > 0)
            {
                var read = 0;
                for (var walked = 0; walked < _rootsInOrder.Count;)
                {
                    for (var end = _rootsInOrder.Count; walked < end; walked++)
                    {
                        var first = _metPortals.Count;
                        MeetPortalsUnder(_rootsInOrder[walked]);
                        // MUTANT_SURVIVES(equivalent, boundary): an entry of no Portal removes no row.
                        if (_metPortals.Count > first) _metUnder[_rootsInOrder[walked]] = (first, _metPortals.Count);
                    }
                    for (; read < _metPortals.Count; read++)
                    {
                        var placeholder = _metPortals[read];
                        Ctx.ComponentRegistry.CollectInlineFibersOwnedByPortal(placeholder, ref owned);
                        if (!Ctx.PortalState.TryGetValue(placeholder, out var portal) || portal.Target.IsNone) continue;
                        // By slot rather than through a list of every row: a removal outside a deletion's plan makes a walk
                        // for each element it takes down (TakeDownLeaving), and building the target's whole list for each
                        // costs every row of every Portal sharing the target.
                        _portalRowsRead.Clear();
                        ChildListWrites.Rows(portal.Target, portal.SlotStart, portal.SlotStart + portal.SlotLength, _portalRowsRead);
                        foreach (var row in _portalRowsRead) AddRowAsRoot(row);
                    }
                }
            }
            foreach (var root in _deletion.Roots.Values) AddHeld(root.Mounted);
            AddHeld(owned);
        }

        // An element FiberZLayerCoordinator relocated sits where it sorted it in its parent's list, so it is met where its
        // placeholder stands instead, as PreOrderTeardown.Visit reaches it.
        private void MeetPortalsUnder(HostInstance element)
        {
            if (Ctx.PortalState.ContainsKey(element) && _portalsUnderRoots.Add(element)) _metPortals.Add(element);
            var host = element.Element();
            var count = ChildListWrites.HierarchyCount(host);
            for (var i = 0; i < count; i++)
            {
                var child = ChildListWrites.HierarchyChild(host, i);
                if (FiberZLayerCoordinator.PlaceholderOf(Ctx, child) != null) continue;
                MeetPortalsUnder(child.AsInstance());
                if (Ctx.ZLayerPlaceholders.TryGetValue(child, out var real)) MeetPortalsUnder(real.AsInstance());
            }
        }

        private void AddHeld(List<ComponentFiber>? held)
        {
            if (held == null) return;
            foreach (var fiber in held)
            {
                // MUTANT_SURVIVES(equivalent, clause removed): a fiber held twice is placed and taken down twice.
                // That happens to a Portal's child when the Portal's target is inside a removed element: its rows are
                // roots inside another root, and its children are held by both. The second CleanUpDeleted finds
                // nothing left (FiberEffects.CleanUpDeleted), and BeginDeletion and the placement keep the first.
                if (!fiber.IsDisposed && _collected.Add(fiber)) _fibers.Add(fiber);
            }
        }

        private bool IsUnderARoot(HostInstance element)
        {
            var ve = element;
            while (!ve.IsNone && !_deletion.Roots.ContainsKey(ve)) ve = ChildListWrites.ParentOf(ve.Element()).AsInstance();
            return !ve.IsNone;
        }

        // An orphan mounted in the container starts at the old leaf at its slot, and one whose slot holds none of the
        // container's old leaves is taken down after the walk. Every other fiber is placed by its mount.
        private void PlaceDeleted(ComponentFiber fiber, int oldLength)
        {
            if (_occupants == null || fiber.MountPoint != _container || !_orphans.Contains(fiber))
            {
                _startsInsideARow = true;
                Place(fiber);
                return;
            }
            var index = fiber.MountSlotStart - _slotStart;
            var row = index >= 0 && index < oldLength ? _occupants.Occupant(index) : default;
            if (row.IsNone) return;
            var start = Ctx.ZLayerPlaceholders.TryGetValue(row.Element(), out var real) ? real.AsInstance() : row;
            if (PlaceAt(start, fiber)) _orphanRows.Add((index, start));
        }

        // A removed row goes unwalked only where nothing in it can be taken down after the fibers that start at the row
        // itself: no fiber is placed inside a row, and the context holds no ref, no relocated element and no Portal.
        private bool WalksRows()
        {
            // MUTANT_SURVIVES(equivalent, boundary): walking a row that needs no walk takes down nothing more.
            // It detaches no ref, and takes down only the fibers that start at the row, as the row's own takedown does.
            if (_startsInsideARow || Ctx.RefCallbacks.Count > 0) return true;
            // MUTANT_SURVIVES(equivalent, boundary): walking a row that needs no walk takes down nothing more.
            return Ctx.ZLayerPlaceholders.Count > 0 || Ctx.PortalState.Count > 0;
        }

        // A fiber the walk reached no element for, an orphan holding no row behind the container's last one among them,
        // taken down after the walk with any of the deletion's fibers above it ahead of it. A fiber taken down already
        // runs nothing.
        private void TakeDownTheRest()
        {
            foreach (var fiber in _fibers) TakeDownAncestorsFirst(fiber);
        }

        private void TakeDownAncestorsFirst(ComponentFiber fiber)
        {
            if (fiber.Parent != null && _collected.Contains(fiber.Parent)) TakeDownAncestorsFirst(fiber.Parent);
            Take(fiber);
        }

        protected override bool PlansTakeDowns => true;

        // The insertion and layout cleanups of a deletion Teardown runs count as a commit, as a layout commit's do. The
        // passive ones wait for the passive drain either way.
        protected override void TakeDown(ComponentFiber fiber)
        {
            if (!_executed)
            {
                FiberEffects.CleanUpDeleted(fiber, _container, _portal);
                return;
            }
            Ctx.EffectCommitDepth++;
            try
            {
                FiberEffects.CleanupAllInsertionEffects(fiber);
                FiberEffects.CleanupAllLayoutEffects(fiber);
            }
            finally
            {
                Ctx.EffectCommitDepth--;
            }
            FiberEffects.StageDeletedPassiveCleanups(fiber, _container, _portal);
        }

        protected override void TakeDown(HostInstance element) => _cleaner.DetachRef(element.Element());

        protected override List<Step> Steps => _deletion.Steps;

        protected override bool IsRoot(HostInstance element) => _deletion.Roots.ContainsKey(element);

        protected override void Clear()
        {
            base.Clear();
            // MUTANT_SURVIVES(equivalent): Begin assigns all three before any read.
            // The resets only let the pooled instance drop what it pointed at.
            _cleaner = null!;
            // MUTANT_SURVIVES(equivalent): Begin assigns the container before any read.
            _container = default;
            // MUTANT_SURVIVES(equivalent, line removed): Begin assigns the placeholder before any read.
            _portal = default;
            // MUTANT_SURVIVES(equivalent): Begin assigns the occupants before any read.
            _occupants = null;
            _anchor = null;
            _releasedPortal = default;
            OwnOldFibers.Clear();
            NextGroup = null;
            _oldFibers = null;
            _removedRows.Clear();
            _orphanRows.Clear();
            _deletion.Release();
            // MUTANT_SURVIVES(equivalent): Begin assigns the plan before any read.
            // The reset only lets the pooled instance drop the plan it pointed at.
            _deletion = null!;
            ClearAndTrim(_portalsUnderRoots);
            ClearAndTrim(_rootsInOrder);
            ClearAndTrim(_metPortals);
            ClearAndTrim(_metUnder);
            ClearAndTrim(_portalRowsRead);
            ClearAndTrim(_portalRows);
            ClearAndTrim(_rowOwners);
            ClearAndTrim(_leavingRanges);
            ClearAndTrim(_orphans);
            ClearAndTrim(_collected);
            _fibers.Clear();
            _cleanups.Clear();
            _cleaned = 0;
            _failedRow = null;
            // MUTANT_SURVIVES(equivalent): Run assigns the flag before anything reads it.
            _deferred = false;
            _queued = false;
            _executed = false;
            _walkOver = false;
            _recorded = false;
            // MUTANT_SURVIVES(equivalent): a walk left flagged walks rows that need no walk (WalksRows).
            _startsInsideARow = false;
        }
    }
}
