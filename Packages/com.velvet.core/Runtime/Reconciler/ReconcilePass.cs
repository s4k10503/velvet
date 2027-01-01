using System;
#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // What one context's pass owns while it runs: the child-list writes it has recorded and not applied, the model
    // state those writes leave pending, and the journal of the renders it makes tentative. A context holds one
    // (ReconcilerContext.Pass) and reuses it for every top-level pass it runs.
    //
    // ChildListWrites owns what the recorded writes mean and how they apply; the fields here are its state.
    // FiberRenderer owns the journal's ends: the render that opens it completes the pass, or drops it when a suspend
    // that nothing in the pass catches abandons it. A wave holds the journal open across the renders it records into
    // the pass (FiberWave), and a render that would have opened it completes or drops a segment of it instead.
    internal sealed class ReconcilePass
    {
        internal enum OpKind : byte { Insert, RemoveAt, RemoveChild, PatchPre, PatchPost, PatchTail, PatchRows, Teardown, FiberBegin, FiberEnd, RefDetach, Swap, Held, Realign, Presence, Write, PortalEnd }

        internal static bool IsPatch(OpKind kind) => kind is OpKind.PatchPre or OpKind.PatchPost or OpKind.PatchTail or OpKind.PatchRows;

        internal struct Op
        {
            internal HostInstance Container;
            internal HostInstance Caller;
            internal HostInstance Child;
            // The element a Swap exchanges Child with, in the same container.
            internal HostInstance Partner;
            // The turn a FiberBegin marks, where the teardowns of the deletions that run at it are attached.
            internal TurnAnchor? Anchor;
            // The teardowns that run ahead of the op, whatever its kind: those of what a flat child list lets go, whose
            // walk records no begin (ChildListWrites.RecordTeardownAt), one anchor a list.
            internal TurnAnchor? Ahead;
            // The fiber whose turn a FiberBegin begins, null for a construct's or a container's, or a FiberEnd ends; for a
            // PortalEnd, the component that renders the Portal; for a RefDetach, the component whose walk queued the ref
            // that replaces Child's; for a RemoveAt or a RemoveChild, the component whose output held Child
            // (ChildListWrites.RemovalOwner); for a patch, the component whose output the patched element is part of; for
            // a Presence, the component that renders the presence.
            internal ComponentFiber? Fiber;
            // The index into Patches of a patch, or into Teardowns of a Teardown.
            internal int Index;
            internal OpKind Kind;
            internal bool ViaHierarchy;
            // What a Presence or a Write runs.
            internal System.Action? Write;
            // Where a FiberBegin, a FiberEnd or a RefDetach stands among what the commit places (TurnPlacements).
            internal PlacementUnit? Unit;
        }

        // The child lists of the host the pass renders into.
        internal ChildListWrites Lists = LiveRows.Instance.Writes;

        internal readonly List<Op> Ops = new();
        internal readonly List<RecordedUpdate> Patches = new();
        internal readonly List<TurnTeardown> Teardowns = new();
        // What runs ahead of every op and held patch: the start and the end of a presence child's exit as its layoutIds
        // see it, which Framer runs in getSnapshotBeforeUpdate, and the enters an exit cancels.
        internal readonly List<Action> BeforeOps = new();
        // The held patches HeldPatches.Exchange handed this pass, in the order recorded, with the component whose render
        // they waited for and the one whose output the element is part of. They apply ahead of Ops.
        internal readonly List<(OpKind Kind, RecordedUpdate Update, ComponentFiber? Holder, ComponentFiber? Owner)> Released
            = new();
        // Where the model holds each child a recorded write touched; null where the write took it out.
        internal readonly Dictionary<HostInstance, HostInstance> PendingParent = new();
        // Each container a recorded write touched, with the count this pass added to its model's Pending, which is
        // what the pass takes off again where it applies.
        internal readonly Dictionary<HostInstance, int> PendingContainers = new();
        internal readonly HashSet<HostInstance> Created = new();
        // The rows the pass has put into a container it did not create, and the new or moved unit each stands in where it is
        // in one, the outermost among those of its container (PortalRowOrder).
        internal readonly HashSet<HostInstance> Placed = new();
        internal readonly Dictionary<HostInstance, PlacementUnit> PlacedIn = new();
        // Those of Placed that the pass has written nowhere, since the order needed no write of them.
        internal readonly HashSet<HostInstance> LeftInPlace = new();
        // The rows whose next write is none of React's placements.
        private readonly HashSet<HostInstance> _movedForFewer = new();
        // The rows a reorder leaves where React places them, or moves where React leaves them.
        private readonly HashSet<HostInstance> _departed = new();

        internal bool DepartsFromReact(HostInstance row) => _departed.Contains(row);

        // False where the pass has written it there already.
        internal bool Place(HostInstance row)
        {
            if (_movedForFewer.Remove(row)) return true;
            if (Placed.Add(row))
            {
                Span?.KeepPlaced(row);
                return true;
            }
            if (!LeftInPlace.Remove(row)) return false;
            Span?.KeepLeftInPlace(row);
            return true;
        }

        internal void LeaveInPlace(HostInstance row)
        {
            _departed.Add(row);
            if (!Placed.Add(row)) return;
            Span?.KeepPlaced(row);
            LeftInPlace.Add(row);
        }

        internal void MoveForFewer(HostInstance row)
        {
            _departed.Add(row);
            if (!Placed.Contains(row)) _movedForFewer.Add(row);
        }

        internal void PlaceIn(HostInstance row, PlacementUnit unit)
        {
            PlacedIn.TryGetValue(row, out var before);
            Span?.KeepUnit(row, before);
            PlacedIn[row] = unit;
        }

        internal void ForgetPlaced()
        {
            Placed.Clear();
            PlacedIn.Clear();
            LeftInPlace.Clear();
            _movedForFewer.Clear();
            _departed.Clear();
        }

        // Raised once a render of the pass can park, from when what the walk writes outside the ops is recorded in
        // Undo so that discarding the pass can take it back.
        internal bool Discardable;
        internal readonly List<UndoStep> Undo = new();
        // What the walk writes for each component it mounts, hides, puts back, marks as leaving or gives an effect run.
        private UndoLog<ComponentRegistry.MountedInline>? _mountedInline;
        private UndoLog<ComponentRegistry.HiddenFiber>? _hiddenFibers;
        private UndoLog<ComponentRegistry.ReturnedFiber>? _returnedFibers;
        private UndoLog<ComponentFiber.DeletionMark>? _deletionMarks;
        private UndoLog<FiberEffects.PassiveEnrolment>? _passiveEnrolments;

        internal void UndoMount(in ComponentRegistry.MountedInline mounted)
            => (_mountedInline ??= new(static made => made.Undo())).Record(this, mounted);

        internal void UndoHide(in ComponentRegistry.HiddenFiber hidden)
            => (_hiddenFibers ??= new(static made => made.Undo())).Record(this, hidden);

        internal void UndoReturn(in ComponentRegistry.ReturnedFiber returned)
            => (_returnedFibers ??= new(static made => made.Undo())).Record(this, returned);

        internal void UndoDeletionMark(in ComponentFiber.DeletionMark before)
            => (_deletionMarks ??= new(static made => made.Undo())).Record(this, before);

        internal void UndoPassiveEnrolment(in FiberEffects.PassiveEnrolment enrolled)
            => (_passiveEnrolments ??= new(static made => made.Undo())).Record(this, enrolled);

        // Newest first, so a place written twice ends at what it held before the first. Each step is out of the list as it
        // runs, since a log's cannot run again: a step that throws leaves the ones ahead of it to a later call.
        internal void TakeBackDownTo(int count)
        {
            while (Undo.Count > count)
            {
                var step = Undo[^1];
                Undo.RemoveAt(Undo.Count - 1);
                step.Run();
            }
        }

        internal void ForgetUndo()
        {
            Undo.Clear();
            _mountedInline?.Forget();
            _hiddenFibers?.Forget();
            _returnedFibers?.Forget();
            _deletionMarks?.Forget();
            _passiveEnrolments?.Forget();
        }

        // The elements a Suspense of the pass has decided to hide (true) or reveal (false), which its walks read ahead of
        // the write (HiddenInstances.IsHiddenInTheWalk).
        internal readonly Dictionary<HostInstance, bool> HidesDecided = new();
        // What KeepForDiscard has asked for a checkpoint, since the open span began where there is one.
        internal HashSet<object> Kept = new();
        // The innermost part of the pass that can be taken back on its own.
        internal PassSpan? Span;
        // The logs the walk has written through (IWalkLog), and whether a discard of the pass is running, whose own
        // writes no log takes in.
        internal readonly List<IWalkLog> Logs = new();
        internal bool Discarding;

        internal void ForgetLogs()
        {
            if (Discarding) return;
            foreach (var log in Logs) log.Forget();
            Logs.Clear();
        }

        internal void RestoreLogs()
        {
            foreach (var log in Logs) log.Restore();
            Logs.Clear();
        }
        // What came due while the pass was parked and changes an object it holds a checkpoint of; it runs once the pass has
        // been committed or discarded (ReconcilerContext.WaitsForTheParkedPass).
        internal readonly List<Action> BehindThePass = new();
        // The components the pass mounted, and the elements whose children a suspend left unfinished, which no op inserts.
        internal readonly List<MountedInPass> Mounted = new();
        internal readonly List<HostInstance> Unfinished = new();
        // The containers whose live list is not the one the recorded indices counted (ChildListWrites.LiveIndex): a removal
        // threw out of it with its row still in place, other code changed it while the pass was parked, or it is one of
        // PlacedAhead.
        internal readonly HashSet<HostInstance> Shifted = new();
        // How far the last removal by a recorded index was from it, where the next one's search starts: a list reversed
        // row by row is off by one more each time.
        internal int RemovalSkew;
        // The containers an op was applied to ahead of its recorded place (ChildListWrites.WriteOutOfOrder), or whose ops
        // WaveOrder.Arrange reordered (ChildListWrites.NoteWriter), or that other code changed while the pass was parked.
        internal readonly HashSet<HostInstance> PlacedAhead = new();
        // The live children of each container the pass had recorded a write into, from the first park behind that write.
        internal readonly Dictionary<HostInstance, HostInstance[]> LiveAtThePark = new();
        internal TurnPlacements Turns { get; }

        internal ReconcilePass() => Turns = new TurnPlacements(this);

        // Read off the ops at an apply's first placement turn (ChildListWrites.LastObserver).
        internal int? LastObserver;
        internal readonly Dictionary<HostInstance, PlacementAnchors> Anchors = new();
        // The index of each removed row's removal, read off the ops where the first follows its teardown
        // (ChildListWrites.RemoveTornDown).
        internal Dictionary<HostInstance, int>? Removals;
        // The containers a Realign is recorded for.
        internal readonly HashSet<HostInstance> Realigned = new();
        // The index of the op Apply is applying.
        internal int ApplyingAt;

        // Where a wave records several roots' renders into the pass: the index of the first op each run belongs to, and
        // the fiber whose render recorded it, with whether that render ended with its diff parked. Apply files a failed op
        // under the root of its run where Owners names no component for it, and clears it with the ops.
        internal readonly List<(int FirstOp, ComponentFiber? Root, bool Parked)> Segments = new();

        // Raised where a run is recorded behind one the tree has after it: a resumed render's, and one a settle owes.
        // WaveOrder.Arrange puts the runs in the tree's order ahead of the apply.
        internal bool SegmentsOutOfOrder;

        // The root of the op Apply is applying, whose run an op recorded behind it belongs to.
        internal ComponentFiber? ApplyingRoot;

        // The fiber whose unmount reconciles its rows away through the pass, while it does (FiberRenderer.UnmountWork):
        // ChildListWrites.FileUnderTheRun hands it a failure of a pass no wave owns.
        internal ComponentFiber? UnmountingFiber;

        // The component that rendered each element created while a wave records into the pass, with the Portal whose
        // children it was created among, which a failed insert of the element is filed under in place of the root of its
        // run, and the place the element's walk ended at (PlaceBehindRecorded), which the failure takes. Apply clears it
        // with the ops.
        internal readonly Dictionary<HostInstance, (ComponentFiber Owner, HostInstance Portal, long Place)> Owners
            = new();

        // What the ops, z-layer mounts and Portal mounts of a wave's pass threw, for the wave to route (FiberWave): where
        // the search for its boundary starts, the component it belongs to, the element whose panel decides whether it
        // is reported, kept only where that element was on a panel as it threw, and the place the wave's captures take
        // it at.
        internal readonly List<(ComponentFiber? Start, ComponentFiber Owner, System.Exception Error, VisualElement? OnPanel,
            long Place)> Failures = new();

        // The places a wave makes its captures in the order of (CommitErrors.TakeHeld), g counting the ops of its passes
        // ahead of a point. An op the apply runs is at 2g + 1, and what its turn end, ref detach or teardown throws takes
        // that place. An element the walk creates is at 2g where its walk ends, behind the ops of what it holds and ahead
        // of the turns of the rows after it, since the general walk records its insert where the container's walk ends
        // (NodeCreateWalk.CreateElement), behind those turns. Applied counts the ops the pass
        // has applied, over every wave, since only their order within a wave is read. Meets is the place of the op Apply
        // runs or of the failure the wave routes, and NoPlace otherwise, where what is thrown takes the place behind
        // every op applied.
        internal const long NoPlace = -1;
        internal long Applied;
        internal long Meets = NoPlace;

        internal long PlaceBehindRecorded => 2 * (Applied + Ops.Count);

        internal long PlaceNow => Meets != NoPlace ? Meets : 2 * Applied;

        // The captures a wave takes from its opening until its failures are routed, which it then makes in the order of
        // their places (CommitErrors.TakeHeld).
        internal bool HoldsCaptures;
        internal readonly List<(ComponentFiber Boundary, System.Exception Error, ErrorInfo Info, long Place)> HeldCaptures
            = new();

        internal void BeginSegment(ComponentFiber? root) => Segments.Add((Ops.Count, root, false));

        // Marks the latest run root rendered as having ended with its diff parked.
        internal void NoteSegmentParked(ComponentFiber? root)
        {
            for (var i = Segments.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(Segments[i].Root, root)) continue;
                Segments[i] = Segments[i] with { Parked = true };
                return;
            }
        }

        // Whether Apply runs the FiberEnd and RefDetach ops. Outside a wave, which alone records runs, the layout commit
        // runs that work.
        internal bool RunsTurnEnds => Segments.Count > 0;

        internal void Fail(ComponentFiber? start, ComponentFiber owner, System.Exception error, HostInstance instance,
            long place)
            => Failures.Add((start, owner, error, instance.ElementOrNull() is { panel: not null } element ? element : null, place));

        // The renders of the pass on the stack, which a suspend nothing catches takes back.
        internal FiberPassJournal Journal { get; } = new();

        private readonly Stack<TurnAnchor> _freeAnchors = new();
        private readonly List<TurnAnchor> _anchorsInUse = new();

        internal TurnAnchor RentAnchor()
        {
            var anchor = _freeAnchors.Count > 0 ? _freeAnchors.Pop() : new TurnAnchor();
            _anchorsInUse.Add(anchor);
            return anchor;
        }

        private readonly Stack<PlacementUnit> _freeUnits = new();
        private readonly List<PlacementUnit> _unitsInUse = new();

        // The unit the walk is in, null where it is in none the pass has met.
        internal PlacementUnit? Around;

        internal PlacementUnit RentUnit()
        {
            var unit = _freeUnits.Count > 0 ? _freeUnits.Pop() : new PlacementUnit();
            _unitsInUse.Add(unit);
            return unit;
        }

        internal List<PlacementUnit> Units => _unitsInUse;

        // Marks a component rendered on its own, for its ops to find what stands around it.
        internal void EnterRun(ComponentFiber fiber)
        {
            Around = null;
            if (!Recording) return;
            Around = RentUnit();
            Around.Fiber = fiber;
            Around.IsRun = true;
        }

        // Marks where a Portal's children begin, and returns the unit to put back where they end.
        internal PlacementUnit? EnterPortal(HostInstance placeholder)
        {
            var around = Around;
            if (!Recording) return around;
            Around = RentUnit();
            Around.Outer = around;
            Around.Portal = placeholder;
            return around;
        }

        internal int AnchorsRented => _anchorsInUse.Count;

        internal HashSet<TurnAnchor> AnchorsRentedSince(int from) => new(_anchorsInUse.GetRange(from, _anchorsInUse.Count - from));

        // Where the pass ends: nothing holds an anchor any longer, since the walks that kept them in a table have returned.
        internal void ReleaseAnchors()
        {
            foreach (var anchor in _anchorsInUse)
            {
                anchor.Reset();
                _freeAnchors.Push(anchor);
            }
            _anchorsInUse.Clear();
            foreach (var unit in _unitsInUse)
            {
                unit.Reset();
                _freeUnits.Push(unit);
            }
            _unitsInUse.Clear();
            Around = null;
        }

        internal bool Recording;
        internal bool Applying;
        internal bool TearingDown;
        // Raised by HostCommitQueue around the writes it makes, which are the ones recorded.
        internal int ViaQueue;

        // Returns whether this call opened the journal, which makes the caller the render that completes or drops the pass.
        internal bool TryOwn(ComponentFiber owner) => Journal.TryOpen(owner);

        internal void Complete()
        {
            if (Journal.IsHeld) Journal.EndSegment();
            else Journal.Close();
        }

        internal void Drop() => Journal.Abandon();
    }

    // Where the model has each row of a container written out of the recorded order, and which of those rows are in
    // place, so that an insert finds the one it goes ahead of without searching the model, and, while a list fills,
    // without searching the live list.
    internal sealed class PlacementAnchors
    {
        private readonly StagedRows _host;
        private readonly HostInstance _container;
        private readonly HostInstance[] _rows;
        private readonly Dictionary<HostInstance, int> _at;
        // A Fenwick tree over the model positions, counting the rows in place.
        private readonly int[] _tree;
        private readonly bool[] _marked;
        private int _inPlace;
        // How far the last search landed from its count.
        private int _skew;
        // The rows put at the end of the model since it was read.
        private readonly List<HostInstance> _tail = new();

        internal PlacementAnchors(StagedRows host, HostInstance container, ContainerRows rows, HashSet<HostInstance> waiting)
        {
            _host = host;
            _container = container;
            _rows = new HostInstance[rows.TotalCount];
            rows.CopyTo(_rows);
            _at = new Dictionary<HostInstance, int>(_rows.Length);
            _tree = new int[_rows.Length + 1];
            _marked = new bool[_rows.Length];
            for (var i = 0; i < _rows.Length; i++)
            {
                var row = _rows[i];
                _at[row] = i;
                if (host.ParentOf(row) == container && !waiting.Contains(row)) Mark(i, true);
            }
        }

        // The live index of the first row in place behind the child in the model, or the end where none is.
        internal int IndexFor(HostInstance child)
        {
            var end = _host.Count(_container);
            if (!_at.TryGetValue(child, out var position)) return end;
            var ahead = 0;
            for (var i = position + 1; i > 0; i -= i & -i) ahead += _tree[i];
            if (ahead < _inPlace) return LiveIndexOf(_rows[PlaceOfRank(ahead + 1)], ahead);
            return _tail.Count == 0 ? end : _host.IndexOf(_container, _tail[0]);
        }

        internal void Appended(HostInstance child) => _tail.Add(child);

        internal void Placed(HostInstance child)
        {
            if (_at.TryGetValue(child, out var position)) Mark(position, true);
        }

        internal void Left(HostInstance child)
        {
            if (_at.TryGetValue(child, out var position)) Mark(position, false);
        }

        internal int PositionOf(HostInstance child) => _at.TryGetValue(child, out var position) ? position : -1;

        private void Mark(int position, bool inPlace)
        {
            if (_marked[position] == inPlace) return;
            _marked[position] = inPlace;
            var by = inPlace ? 1 : -1;
            _inPlace += by;
            for (var i = position + 1; i < _tree.Length; i += i & -i) _tree[i] += by;
        }

        // The model position of the rank-th row in place.
        private int PlaceOfRank(int rank)
        {
            var at = 0;
            var step = 1;
            while (step * 2 < _tree.Length) step *= 2;
            for (; step > 0; step /= 2)
            {
                if (at + step >= _tree.Length || _tree[at + step] >= rank) continue;
                at += step;
                rank -= _tree[at];
            }
            return at;
        }

        // The rows in place ahead of this one are its index, short of the live rows not counted (a move or a teardown
        // still to come), so the search starts there, corrected by what the last one was off by, and widens.
        private int LiveIndexOf(HostInstance row, int counted)
        {
            var index = IndexNear(_host, _container, counted + _skew, row);
            if (index < 0) return _host.Count(_container);
            _skew = index - counted;
            return index;
        }

        // Below zero for a row that is not among them.
        internal static int IndexNear(StagedRows host, HostInstance container, int near, HostInstance row)
        {
            var from = Math.Clamp(near, 0, Math.Max(0, host.Count(container) - 1));
            for (var away = 0; away < host.Count(container); away++)
            {
                var index = from + away;
                if (index >= host.Count(container) || host.At(container, index) != row) index = from - away;
                if (index >= 0 && index < host.Count(container) && host.At(container, index) == row) return index;
            }
            return -1;
        }
    }
}
