#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Element placement for the keyed/general child-diff commit: which of the committed elements React's placeChild leaves
    // where they are, and the re-placing of the rest. Its own collaborator, distinct from the diff that decides what is
    // committed.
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
        }

        // The synchronous keyed and general commits. The time-sliced one keeps the set across the boundary between two of its
        // phases (KeyedReconcileState.StayingIndices), so it calls the two steps itself. Returns what
        // ReorderToNewElementOrder does.
        internal bool Reorder(
            VisualElement? parent,
            List<(VisualElement? element, bool isExisting)> newElements,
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
            VisualElement? parent,
            List<(VisualElement? element, bool isExisting)> newElements,
            in PlacementRange range,
            HashSet<int> staying,
            List<GeneralPathReconciler.CommittedLeaf>? rows = null,
            PlacementUnit? lastUnit = null)
        {
            var places = _pool.RentIntList();
            var starts = _pool.RentIntList();
            try
            {
                ReadPlaces(parent!, newElements, in range, places);
                if (lastUnit != null) ReadPlacesByOldIndex(places, rows!, range.OldLen, starts);
                StayInOrder(places, starts, staying, lastUnit);
            }
            finally
            {
                _pool.ReturnIntList(starts);
                _pool.ReturnIntList(places);
            }
        }

        // The place each element holds in the container now that the removals are out, counted among the rows of the range
        // and in new order; -1 for a created or replaced one.
        private void ReadPlaces(VisualElement parent, List<(VisualElement? element, bool isExisting)> newElements,
            in PlacementRange range, List<int> places)
        {
            var placeOf = _pool.RentElementIndexMap();
            // One read for the whole range rather than an index lookup per element, which would be O(N^2). A child that holds
            // no slot (a spacer, an overlay, a relocated element) is not among the rows, so it never takes a place.
            var rows = _pool.RentRowRead();
            try
            {
                ChildListWrites.Rows(parent, range.ScanStart, range.SlotStart + Math.Max(range.OldLen, range.LogicalNewLen), rows);
                for (var i = 0; i < rows.Count; i++) placeOf[rows[i]!] = i;
                foreach (var (element, isExisting) in newElements)
                {
                    places.Add(isExisting && element != null && placeOf.TryGetValue(element, out var place) ? place : -1);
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
            VisualElement? parent,
            System.Collections.Generic.List<(VisualElement? element, bool isExisting)> newElements,
            System.Collections.Generic.HashSet<int>? staying,
            int slotStart,
            System.Collections.Generic.List<GeneralPathReconciler.CommittedLeaf>? rows = null)
        {
            if (parent == null || staying == null) return false;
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
            VisualElement parent, System.Collections.Generic.List<(VisualElement? element, bool isExisting)> newElements)
        {
            var lastKept = -1;
            var createdSeen = false;
            foreach (var (element, isExisting) in newElements)
            {
                if (element == null) continue;
                var position = isExisting ? ChildListWrites.PhysicalIndexOf(parent, element) : -1;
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
