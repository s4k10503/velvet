#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // Element placement for the keyed/general child-diff commit: which of the committed elements stay where they are, and
    // the re-placing of the rest. Its own collaborator, distinct from the diff that decides what is committed.
    internal sealed class ChildElementPlacement
    {
        private readonly ReconcilerBufferPool _pool;
        private readonly HostCommitQueue _host;

        public ChildElementPlacement(ReconcilerBufferPool pool, HostCommitQueue host)
        {
            _pool = pool;
            _host = host;
        }

        // The four coordinates one placement pass works in. SlotStart anchors the slot-local conversion;
        // ScanStart is the first DOM index to map, which is SlotStart + linearEnd for the keyed paths and
        // SlotStart for the general path, whose walk performs no linear prefix. OldLen and LogicalNewLen only
        // bound the scan: no more elements can be retained than existed, so the OldLen term alone already
        // covers every retained element, and LogicalNewLen is a conservative upper bound each path spells its
        // own way (newNodes.Length for the keyed paths, newElements.Count for the general one).
        internal readonly struct PlacementRange
        {
            internal int SlotStart { get; init; }
            internal int ScanStart { get; init; }
            internal int OldLen { get; init; }
            internal int LogicalNewLen { get; init; }
            // The ops the pass held as the walk of the range began.
            internal int FirstOp { get; init; }
        }

        // The synchronous keyed and general commits. The time-sliced one keeps the set across the boundary between two of its
        // phases (KeyedReconcileState.StayingIndices), so it calls the two steps itself. Returns what
        // ReorderToNewElementOrder does.
        internal bool Reorder(
            HostInstance parent,
            List<(HostInstance element, bool isExisting)> newElements,
            in PlacementRange range,
            List<GeneralPathReconciler.CommittedLeaf>? rows = null,
            PlacementUnit? lastUnit = null)
        {
            var staying = _pool.RentIntSet();
            try
            {
                FindStaying(parent, newElements, in range, staying, rows, lastUnit);
                _host.NoteUnits(newElements, lastUnit);
                return ReorderToNewElementOrder(parent, newElements, staying, range.ScanStart, rows);
            }
            finally
            {
                _pool.ReturnIntSet(staying);
            }
        }

        // Adds to staying the index of each element that stays where it is. Every scratch buffer is rented and returned
        // within the call.
        internal void FindStaying(
            HostInstance parent,
            List<(HostInstance element, bool isExisting)> newElements,
            in PlacementRange range,
            HashSet<int> staying,
            List<GeneralPathReconciler.CommittedLeaf>? rows = null,
            PlacementUnit? lastUnit = null)
        {
            var places = _pool.RentIntList();
            var starts = _pool.RentIntList();
            try
            {
                ReadPlaces(parent, newElements, in range, places);
                if (lastUnit != null) ReadPlacesByOldIndex(places, rows!, range.OldLen, starts);
                StayInOrder(places, starts, staying, lastUnit);
                if (MovesARow(places, staying) && _host.ShowsOnlyTheFinalOrder(parent, range.FirstOp))
                {
                    MoveTheFewest(newElements, places, staying);
                }
            }
            finally
            {
                _pool.ReturnIntList(starts);
                _pool.ReturnIntList(places);
            }
        }

        // The place each element holds in the container now that the removals are out, counted among the rows of the range
        // and in new order; -1 for a created or replaced one.
        private void ReadPlaces(HostInstance parent, List<(HostInstance element, bool isExisting)> newElements,
            in PlacementRange range, List<int> places)
        {
            var placeOf = _pool.RentElementIndexMap();
            // One read for the whole range rather than an index lookup per element, which would be O(N^2). A child that holds
            // no slot (a spacer, an overlay, a relocated element) is not among the rows, so it never takes a place.
            var rows = _pool.RentRowRead();
            try
            {
                ChildListWrites.Rows(parent, range.ScanStart, range.SlotStart + Math.Max(range.OldLen, range.LogicalNewLen), rows);
                for (var i = 0; i < rows.Count; i++) placeOf[rows[i]] = i;
                foreach (var (element, isExisting) in newElements)
                {
                    places.Add(isExisting && !element.IsNone && placeOf.TryGetValue(element, out var place) ? place : -1);
                }
            }
            finally
            {
                _pool.ReturnRowRead(rows);
                _pool.ReturnElementIndexMap(placeOf);
            }
        }

        // The place of the first row left at or behind each index of the old side; past every place where none is.
        private static void ReadPlacesByOldIndex(
            List<int> places, List<GeneralPathReconciler.CommittedLeaf> rows, int oldLen, List<int> starts)
        {
            for (var i = 0; i <= oldLen; i++) starts.Add(int.MaxValue);
            for (var i = 0; i < places.Count; i++)
            {
                if (places[i] >= 0 && rows[i].OldIndex >= 0) starts[rows[i].OldIndex] = places[i];
            }
            for (var i = oldLen - 1; i >= 0; i--) starts[i] = Math.Min(starts[i], starts[i + 1]);
        }

        // React's placeChild: a kept child stays unless one ahead of it that stayed was behind it. A unit is one of its
        // children whether or not it has rows, so a row can move past one that has none; and what a moved unit holds all
        // stood ahead of the child that has it move, so asking it of every unit and row in turn moves that too. Units that
        // start at one place, as those with no rows do, stand in the order the old side held them in.
        private void StayInOrder(List<int> places, List<int> starts, HashSet<int> staying, PlacementUnit? lastUnit)
        {
            for (var unit = lastUnit; unit != null; unit = unit.Earlier) _units.Add(unit);
            var next = _units.Count - 1;
            var last = 0;
            var lastOrder = -1;
            for (var i = 0; i <= places.Count; i++)
            {
                for (; next >= 0 && _units[next].FirstRow <= i; next--)
                {
                    var unit = _units[next];
                    var start = unit.IsNew ? -1 : StartOf(unit, places, starts);
                    if (start < 0) continue;
                    unit.IsMoved = start < last || (start == last && unit.OldOrder < lastOrder);
                    if (unit.IsMoved) continue;
                    last = start;
                    lastOrder = unit.OldOrder;
                }
                if (i == places.Count || places[i] < last) continue;
                staying.Add(i);
                last = places[i] + 1;
            }
            _units.Clear();
        }

        // React moves every child that a child from behind it goes ahead of: in a swap, each one between the two. Where that
        // is more than the order takes, this moves the ones outside a longest run in order instead.
        private void MoveTheFewest(List<(HostInstance element, bool isExisting)> newElements, List<int> places,
            HashSet<int> staying)
        {
            var longest = _pool.RentIntSet();
            try
            {
                AddLongestInOrder(places, longest);
                if (longest.Count <= staying.Count) return;
                for (var i = 0; i < places.Count; i++)
                {
                    var stays = longest.Contains(i);
                    if (stays != staying.Contains(i)) _host.DepartFromReact(newElements[i].element, stays);
                }
                staying.Clear();
                staying.UnionWith(longest);
            }
            finally
            {
                _pool.ReturnIntSet(longest);
            }
        }

        private static bool MovesARow(List<int> places, HashSet<int> staying)
        {
            var kept = 0;
            foreach (var place in places)
            {
                if (place >= 0) kept++;
            }
            return staying.Count < kept;
        }

        // tails holds the index whose place is the lowest a run of each length can end at.
        private void AddLongestInOrder(List<int> places, HashSet<int> longest)
        {
            var tails = _pool.RentIntList();
            var aheadOf = _pool.RentIntList();
            try
            {
                for (var i = 0; i < places.Count; i++)
                {
                    aheadOf.Add(-1);
                    if (places[i] < 0) continue;
                    var low = 0;
                    var high = tails.Count;
                    while (low < high)
                    {
                        var middle = (low + high) / 2;
                        if (places[tails[middle]] < places[i]) low = middle + 1;
                        else high = middle;
                    }
                    if (low > 0) aheadOf[i] = tails[low - 1];
                    if (low < tails.Count) tails[low] = i;
                    else tails.Add(i);
                }
                for (var i = tails.Count > 0 ? tails[^1] : -1; i >= 0; i = aheadOf[i]) longest.Add(i);
            }
            finally
            {
                _pool.ReturnIntList(tails);
                _pool.ReturnIntList(aheadOf);
            }
        }

        private static int StartOf(PlacementUnit unit, List<int> places, List<int> starts)
        {
            var start = int.MaxValue;
            var end = Math.Min(unit.FirstRow + unit.Rows, places.Count);
            for (var i = unit.FirstRow; i < end; i++)
            {
                if (places[i] >= 0) start = Math.Min(start, places[i]);
            }
            if (start != int.MaxValue) return start;
            return unit.OldFirstRow >= 0 && unit.OldFirstRow < starts.Count ? starts[unit.OldFirstRow] : -1;
        }

        private readonly List<PlacementUnit> _units = new();

        // Re-places the elements that do not stay so the slot range from slotStart ends up in newElements order
        // (HostCommitQueue.Reorder). Shared by the synchronous paths (the general/presence FinalizeGeneralCommit and
        // the sync keyed reconcile) and by the time-sliced keyed Pass2Reorder, which runs it as one slice once its
        // linear/remove passes have time-sliced through the create/patch work.
        // Returns whether it placed the elements out of the order the components in them were created in, which
        // ComponentRegistry.CommitChildOrderToRows then gives their fibers.
        internal bool ReorderToNewElementOrder(
            HostInstance parent,
            System.Collections.Generic.List<(HostInstance element, bool isExisting)> newElements,
            System.Collections.Generic.HashSet<int>? staying,
            int slotStart,
            System.Collections.Generic.List<GeneralPathReconciler.CommittedLeaf>? rows = null)
        {
            if (parent.IsNone || staying == null) return false;
            // Every element stays only when each was retained and already stands in new order, which is
            // also what PlacesOutOfCreationOrder answers false for; nothing is moved below either.
            if (staying.Count == newElements.Count) return false;
            var outOfCreationOrder = PlacesOutOfCreationOrder(parent, newElements);
            _host.Reorder(parent, newElements, staying, slotStart, rows);
            return outOfCreationOrder;
        }

        // A kept element whose new place is ahead of one kept before it, or a created one ahead of a kept one: the
        // components inside a created element are created after those inside every kept one.
        private static bool PlacesOutOfCreationOrder(
            HostInstance parent, System.Collections.Generic.List<(HostInstance element, bool isExisting)> newElements)
        {
            var lastKept = -1;
            var createdSeen = false;
            foreach (var (element, isExisting) in newElements)
            {
                if (element.IsNone) continue;
                var position = isExisting ? ChildListWrites.PhysicalIndexOf(parent.Element(), element.Element()) : -1;
                if (position < 0)
                {
                    createdSeen = true;
                    continue;
                }
                if (createdSeen || position < lastKept) return true;
                lastKept = position;
            }
            return false;
        }
    }
}
