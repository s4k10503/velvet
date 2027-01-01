#nullable enable
using System.Collections.Generic;

namespace Velvet
{
    // Ops for the writes a reconcile makes into a container: its child list, the rows each fiber is
    // recorded at, a Suspense's hide and reveal, and the fibers it drops. ChildReconciler, GeneralPathReconciler,
    // ChildElementPlacement and NodePatchWalk call no child-list writer of their own (HostCommitRoutingTests), though a
    // method they call can. The inserts, the moves and the removals among them are recorded into a container the pass
    // did not create and applied where FinishPass starts (ChildListWrites owns which, and the reads that answer
    // meanwhile), and a presence write (WritePresence) is recorded among them; every other op applies where it is
    // called.
    internal sealed class HostCommitQueue
    {
        private readonly ReconcilerContext _ctx;
        private readonly FiberElementCleaner _cleaner;

        internal HostCommitQueue(ReconcilerContext ctx)
        {
            _ctx = ctx;
            _cleaner = new FiberElementCleaner(ctx);
        }

        internal ChildListWrites ChildLists => _ctx.ChildLists;

        internal void Insert(HostInstance parent, int physical, HostInstance child)
        {
            using var queued = ChildListWrites.QueueWrite();
            _ctx.ChildLists.Insert(parent, physical, child);
        }

        // Where ChildListWrites.ToPhysical puts a child at the slot.
        internal void InsertAtSlot(HostInstance parent, int slot, HostInstance child)
        {
            using var queued = ChildListWrites.QueueWrite();
            _ctx.ChildLists.InsertAtSlot(parent, slot, child);
        }

        // Where the walk placed the rows of a container: which new or moved unit each stands in. The units of a walk are
        // chained from the last it opened, so the outermost is written last.
        internal void NoteUnits(List<(HostInstance element, bool isExisting)> newElements, PlacementUnit? lastUnit)
        {
            if (_ctx.PortalState.Count == 0) return;
            for (var unit = lastUnit; unit != null; unit = unit.Earlier)
            {
                if (!unit.IsNew && !unit.IsMoved) continue;
                for (var i = unit.FirstRow; i < unit.FirstRow + unit.Rows; i++)
                {
                    if (newElements[i].element is { IsNone: false } row) _ctx.Pass.PlaceIn(row, unit);
                }
            }
        }

        // Whether nothing can tell which of parent's rows a reorder moves from the order it leaves them in: no row of a Portal
        // or of other code stands among them, and nothing the walk recorded from firstOp on runs with some of them placed
        // and others not.
        internal bool ShowsOnlyTheFinalOrder(HostInstance parent, int firstOp)
            => !_ctx.ChildLists.HoldsRowsOfOthers(parent) && !ChildListWrites.PlacesRowsAhead(_ctx.Pass, firstOp);

        // Where the reorder departs from React's placements, for PortalRowOrder to go by those should a Portal bring a row
        // later in the pass: a row React places that stays, or one it leaves that moves.
        internal void DepartFromReact(HostInstance row, bool stays)
        {
            if (!_ctx.Pass.Recording) return;
            if (stays) _ctx.Pass.LeaveInPlace(row);
            else _ctx.Pass.MoveForFewer(row);
        }

        // Takes element out of parent with everything it holds released (FiberElementCleaner). Nothing is done
        // where element is no longer parent's to remove. owner is the component whose output held element (OwnerOfARemoval),
        // and turn where the walk that lets it go began (OldSlotOccupants.TurnPlace).
        internal void Remove(HostInstance parent, HostInstance element, DeletionPlan? plan = null,
            ComponentFiber? owner = null, long turn = ReconcilePass.NoPlace)
        {
            if (!_ctx.ChildLists.HoldsOrLost(parent, element)) return;
            using var removing = new ChildListWrites.RemovalOwnerScope(OwnerOfARemoval(owner));
            _cleaner.RemoveElement(parent, element, plan, turn);
        }

        // The child-list write of a row FiberElementCleaner has taken down. The element's return to its pool waits for
        // the end of the pass as well (FiberElementCleaner.ReleasePendingPoolReturns).
        internal void RemoveRow(HostInstance parent, HostInstance element, ComponentFiber? owner = null)
        {
            using var queued = ChildListWrites.QueueWrite();
            using var removing = new ChildListWrites.RemovalOwnerScope(OwnerOfARemoval(owner));
            _ctx.ChildLists.RemoveRow(parent, element);
        }

        // The owner a caller names, else the one an enclosing removal names, else the component whose walk is on the
        // stack, which the flat path's rows all belong to (ChildReconciler names none). Where a fiber's own unmount removes
        // its rows (ReconcilePass.UnmountingFiber), everything it holds goes with it, so its parent stands for whichever
        // was named, read here while the fiber still names it. The root MountedTree.Dispose unmounts has none, which
        // leaves what its rows throw to ChildListWrites.FileUnderTheRun.
        internal ComponentFiber? OwnerOfARemoval(ComponentFiber? owner)
        {
            var pass = _ctx.Pass;
            if (pass.UnmountingFiber is { } unmounting) return unmounting.Parent;
            return owner ?? ChildListWrites.RemovalOwner ?? _ctx.FiberStack.Current;
        }

        // Re-places the elements that do not stay so the slot range [slotStart, slotStart + count) ends up in
        // newElements order, walking RIGHT→LEFT and inserting each moved element immediately BEFORE the element
        // that newElements says is its right neighbour (newElements[i + 1], already placed by this point;
        // for the right-most element, the first sibling after the range). An absolute-index insert
        // (parent.Insert(slotStart + i, e)) is only correct when the elements that stay already sit at their
        // target slots; for a rotated list — where one occupies the WRONG absolute slot — it drops a
        // moved element at the wrong place and swaps a neighbouring pair. Anchoring on the actual neighbour
        // element is order-faithful regardless of where those physically are, so the element backing each
        // key stays stable across renders — which a keyed AnimatePresence relies on (an exit animation is armed
        // against one element instance; churning the element under a ghost key strands its exit and leaks the
        // ghost).
        //
        // Both lookups are by ELEMENT and are answered by the container's row model rather than by a scan of its
        // children (KeyedReorderRowReadScalingTests).
        //
        // What a move throws is captured from the component that rendered the moved row, as React
        // captures a placement's error from above the fiber it places: rows names it where the walk expanded components
        // into one container, and the component on the stack otherwise.
        internal void Reorder(
            HostInstance parent,
            List<(HostInstance element, bool isExisting)> newElements,
            HashSet<int> staying,
            int slotStart,
            List<GeneralPathReconciler.CommittedLeaf>? rows = null)
        {
            using var queued = ChildListWrites.QueueWrite();
            ReorderRecorded(parent, newElements, staying, slotStart, rows);
        }

        private void ReorderRecorded(
            HostInstance parent,
            List<(HostInstance element, bool isExisting)> newElements,
            HashSet<int> staying,
            int slotStart,
            List<GeneralPathReconciler.CommittedLeaf>? rows)
        {
            // The element that follows this whole range in the LIVE tree — the anchor for the range's right-most
            // element. The range currently occupies a contiguous block of its still-parented elements starting at
            // slotStart (Pass 2 Remove compacted out the dropped ones; freshly created elements are NOT yet
            // inserted), so the next sibling sits just past those. Deriving the boundary from the LIVE count, not
            // newElements.Count, is what keeps the walk correct whether the reordered elements are already parented
            // (the synchronous paths, where the count equals newElements.Count) or freshly created and still
            // detached (the time-sliced keyed path, where they are not in the parent yet, so using the full count
            // would overshoot past a following sibling's rows and append the range to the very end). Captured once
            // before any insertion — it is only ever the right-most element's anchor, and inserting before it never
            // moves it out of the range's tail.
            var liveCount = 0;
            foreach (var (element, _) in newElements)
            {
                if (!element.IsNone && _ctx.ChildLists.ContainerOf(element) == parent) liveCount++;
            }
            // The first element PAST this range, by logical slot: the anchor everything in the range is
            // inserted before. Converted, because a leading z-container or an invisible child inside the
            // range shifts the physical position of that slot — reading it physically picked the range's own
            // last element as its anchor and inserted the tail before it, inverting the declared order.
            var afterLogical = slotStart + liveCount;
            var afterIndex = _ctx.ChildLists.ToPhysical(parent, afterLogical);
            var afterRangeAnchor = afterLogical < _ctx.ChildLists.RenderedCount(parent)
                ? _ctx.ChildLists.ElementAtPhysical(parent, afterIndex)
                : default;

            for (var i = newElements.Count - 1; i >= 0; i--)
            {
                if (staying.Contains(i)) continue;

                var (element, isExisting) = newElements[i];
                if (element.IsNone) continue;
                using var moving = MoveScope(element, isExisting, rows, i);
                RowKind? kind = null;
                if (isExisting && _ctx.ChildLists.ContainerOf(element) == parent)
                {
                    var removeAt = _ctx.ChildLists.PhysicalIndexOf(parent, element);
                    if (removeAt >= 0)
                    {
                        kind = _ctx.ChildLists.RemoveAtForMove(parent, removeAt);
                    }
                    else
                    {
                        // MUTANT_SURVIVES(equivalent, line removed): PhysicalIndexOf misses only an element outside the content list the insertion below indexes, and InsertCore takes the child out of wherever it stands.
                        _ctx.ChildLists.RemoveFromHierarchy(element);
                    }
                }

                var nextSibling = i + 1 < newElements.Count ? newElements[i + 1].element : afterRangeAnchor;
                // A non-right-most element whose declared right neighbour is not in the parent is only reachable
                // on malformed input (e.g. a duplicate key orphaned the neighbour). Appending to the absolute end
                // would drop it past a following tenant's rows; fall back to the range's right boundary so it
                // stays within this fiber's slot range.
                if (!nextSibling.IsNone && _ctx.ChildLists.ContainerOf(nextSibling) != parent)
                {
                    nextSibling = !afterRangeAnchor.IsNone && _ctx.ChildLists.ContainerOf(afterRangeAnchor) == parent
                        ? afterRangeAnchor : default;
                }

                if (!nextSibling.IsNone)
                {
                    _ctx.ChildLists.Insert(parent, _ctx.ChildLists.PhysicalIndexOf(parent, nextSibling), element, kind);
                }
                else
                {
                    // The physical position after the last rendered child and the nodes hosted after it, so a
                    // trailing invisible child (a filter bounds spacer) stays last through the reorder — parent.Add
                    // would append past it.
                    var end = _ctx.ChildLists.ToPhysical(parent, _ctx.ChildLists.RenderedCount(parent));
                    _ctx.ChildLists.Insert(parent, end, element, kind);
                }
            }
        }

        private ChildListWrites.RemovalOwnerScope MoveScope(
            HostInstance element, bool isExisting, List<GeneralPathReconciler.CommittedLeaf>? rows, int row)
        {
            var owner = isExisting ? rows?[row].Key.Owner ?? _ctx.FiberStack.Current : null;
            if (owner == null) return new ChildListWrites.RemovalOwnerScope(ChildListWrites.RemovalOwner);
            if (_ctx.WaveRecords)
            {
                _ctx.Pass.Owners[element] = (owner, _ctx.CurrentPortalPlaceholder, _ctx.Pass.PlaceBehindRecorded);
            }
            return new ChildListWrites.RemovalOwnerScope(owner);
        }

        // A VirtualList's writes of its rows, and the layout realign below, are recorded only where row effects wait
        // for a wave's commit (FiberEffects.CommitSubtreeEffects). Elsewhere a row's effects run in the walk that places
        // it, so the row has to be in the live list by then, and a recorded realign would leave the parent pending and
        // record the direct writes behind it.
        private ChildListWrites.QueueWriteScope QueueListWrite()
            => _ctx.DeferDrainLayoutEffects ? ChildListWrites.QueueWrite() : default;

        internal void RemoveListRow(HostInstance container, HostInstance row)
        {
            using var queued = QueueListWrite();
            _ctx.ChildLists.RemoveChild(container, row);
        }

        internal void InsertListRow(HostInstance container, int slot, HostInstance row)
        {
            using var queued = QueueListWrite();
            _ctx.ChildLists.InsertAtSlot(container, slot, row);
        }

        internal void ClearListRows(HostInstance container)
        {
            using var queued = QueueListWrite();
            _ctx.ChildLists.ClearQueued(container);
        }

        // Puts parent's layout list back in its live list's order: recorded behind the pass's writes where the
        // gate above has it recorded, since those writes decide that order, and made at once otherwise.
        internal void Realign(HostInstance parent)
        {
            if (_ctx.DeferDrainLayoutEffects && _ctx.ChildLists.RecordRealign(parent)) return;
            _ctx.HostConfig.Rows.Realign(PortalContainer.HostOf(parent));
        }

        // A presence's host write on element: an exit or enter start, or a PopLayout pin or its restore. Recorded behind
        // the pass's earlier writes and run as the pass applies them, and run at once where no pass is recording. A
        // recorded one is dropped where element is cleaned after it was recorded, as a held patch is, and runs on the
        // render lane it was recorded on. What it throws is captured from owner.
        internal void WritePresence(ComponentFiber? owner, HostInstance element, System.Action write)
        {
            var serial = _ctx.CleanupSerial;
            var lane = FiberWorkLoop.RenderLane;
            void Apply()
            {
                if (_ctx.CleanedSince(element, serial)) return;
                var applying = FiberWorkLoop.RenderLane;
                FiberWorkLoop.RenderLane = lane;
                try
                {
                    write();
                }
                finally
                {
                    FiberWorkLoop.RenderLane = applying;
                }
            }
            if (!ChildListWrites.RecordPresence(owner, Apply)) write();
        }

        // Whether the updates of instance wait for the pass to end. Where they do not, they are written as the walk runs, and
        // what a parked diff holds of it is written here, ahead of them.
        internal bool StagesUpdates(HostInstance instance)
        {
            if (_ctx.ChildLists.StagesPatch(instance)) return true;
            _ctx.HeldPatches.Land(instance);
            return false;
        }

        internal void UpdateBeforeChildren(in HostUpdate update, bool staged)
        {
            if (staged) ChildListWrites.RecordPatchPre(Recorded(update));
            else _ctx.HostConfig.CommitUpdate(update, HostUpdateStep.BeforeChildren);
        }

        // The tail of an update written as the walk runs reads descendants whose updates can be recorded.
        internal void UpdateAfterChildren(in HostUpdate update, bool staged)
        {
            if (staged && ChildListWrites.IsRecording)
            {
                ChildListWrites.RecordPatchPost(Recorded(update));
                return;
            }
            _ctx.HostConfig.CommitUpdate(update, HostUpdateStep.AfterChildren);
            if (ChildListWrites.IsRecording) ChildListWrites.RecordPatchTail(Recorded(update));
            else _ctx.HostConfig.CommitUpdate(update, HostUpdateStep.Tail);
        }

        internal void UpdateRows(HostInstance parent)
        {
            if (!_ctx.HostConfig.FollowsRows) return;
            if (ChildListWrites.IsRecording) ChildListWrites.RecordPatchRows(Recorded(new HostUpdate(parent, null, null)));
            else CommitRows(_ctx.HostConfig, parent);
        }

        // A staged Portal's rows are followed once they are in their target (ChildReconciler.FinishStaged).
        internal static void CommitRows(HostConfig host, HostInstance parent)
        {
            var shown = PortalContainer.HostOf(parent);
            if (shown.Value is not PortalContainer) host.CommitChildren(shown);
        }

        // target is PortalContainer.HostOf's answer: a Portal given up while staged put no row in a target.
        internal static void RowsTakenOut(HostConfig host, HostInstance target)
        {
            if (target.Value is not PortalContainer) host.RowsTakenOut(target);
        }

        private RecordedUpdate Recorded(in HostUpdate update) => new(_ctx, update, _ctx.CleanupSerial);

        // A walk's write to an element of the live tree waits for the recorded ops, as a React render leaves the DOM
        // alone; one to an element not in it yet is made at once. A write whose element was torn down before it
        // applies is dropped, so it cannot reach a pooled element.
        internal void WriteAtCommit(HostInstance element, System.Action write)
        {
            if (!ChildListWrites.IsRecording || _ctx.HostConfig.ParentOf(element).IsNone)
            {
                write();
                return;
            }
            var serial = _ctx.CleanupSerial;
            ChildListWrites.RecordWrite(() =>
            {
                if (!_ctx.CleanedSince(element, serial)) write();
            });
        }

        // Ends the pass's recording where FinishPass starts: what the pass recorded goes to the live lists, whether its
        // walk returned or threw. A render that parked holds its patch writes until its diff completes (HeldPatches).
        // finishing is the reconciler whose FinishPass this is.
        internal void EndRecordedPass(Reconciler finishing)
        {
            if (_ctx.Pass.Recording)
            {
                _ctx.HeldPatches.Exchange(_ctx.Pass, finishing);
                WaveOrder.Arrange(_ctx);
            }
            ChildListWrites.EndRecording(_ctx.Pass);
        }

        internal void ApplyOffscreenChanges(List<(int Row, HostInstance Element, bool Hidden)>? displayChanges,
            List<(ComponentFiber Fiber, bool Hidden)>? offscreenChanges, OffscreenEnd ends)
            => SuspenseOffscreenCommit.Apply(_ctx, displayChanges, offscreenChanges, ends);

        // Where a walk placed a component's rows.
        internal void PlaceRows(ComponentFiber fiber, int slotStart, int count)
        {
            fiber.MountSlotStart = slotStart;
            fiber.MountSlotCount = count;
        }

        // A change in the number of rows an inline fiber holds, and the slots it moves (FiberCommitWork).
        internal void CloseRows(ComponentFiber fiber, in FiberCommitWork.RowCountWindow rows)
            => FiberCommitWork.PropagateInlineSlotShift(fiber, rows.UnshiftedChange);

        // What one container's reconcile deletes, taken down before its removals (DeletionCommit): the fibers its
        // old side reached and its new side did not, whose disposal comes after them (DisposeOrphans), and the rows
        // it removes.
        internal DeletionCommit BeginDeletion(HostInstance container, int slotStart, OldSlotOccupants occupants,
            TurnAnchor? anchor)
            => DeletionCommit.Begin(_ctx, _cleaner, container, slotStart, occupants, anchor);
        internal void DisposeOrphans(List<ComponentFiber> oldFibers, HashSet<ComponentFiber> newFibers)
        {
            List<ComponentFiber>? orphans = null;
            foreach (var fiber in oldFibers)
            {
                if (!newFibers.Contains(fiber)) (orphans ??= new List<ComponentFiber>()).Add(fiber);
            }
            if (orphans != null) _ctx.ComponentRegistry.DisposeTogether(orphans);
        }
    }
}
