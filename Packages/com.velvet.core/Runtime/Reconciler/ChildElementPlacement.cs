#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Element placement for the keyed/general child-diff commit: given the committed new-element list,
    // computes the Longest Increasing Subsequence of their post-removal DOM positions (the anchors that
    // stay put) and has the non-anchor elements re-placed into new order with the minimum number of moves.
    // Pulled out of ChildReconciler as its own collaborator — placement is a self-contained algorithm
    // distinct from the diff that decides WHICH elements move.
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

        // Synchronous-path wrapper: rents the anchor set, computes the LIS anchors, re-places the
        // non-anchor elements, then returns the set. Shared by the synchronous keyed and general
        // commit paths. The time-sliced path cannot use this — it must keep lisIndices alive in
        // KeyedReconcileState.LisIndices across a yield boundary between ComputeLis and Pass2Reorder —
        // so it rents the set itself and calls ComputeLisAnchors directly. The reorder region begins where
        // the LIS scan does, so PlacementRange.ScanStart serves both. Returns what ReorderToNewElementOrder does.
        internal bool ComputeAnchorsAndReorder(
            VisualElement? parent,
            List<(VisualElement? element, bool isExisting)> newElements,
            in PlacementRange range,
            List<GeneralPathReconciler.CommittedLeaf>? rows = null,
            PlacementUnit? lastUnit = null)
        {
            var pool = _pool;
            var lisIndices = pool.RentIntSet();
            try
            {
                ComputeLisAnchors(parent, newElements, in range, lisIndices);
                NoteMovedUnits(newElements, lisIndices, lastUnit);
                return ReorderToNewElementOrder(parent, newElements, lisIndices, range.ScanStart, rows);
            }
            finally
            {
                pool.ReturnIntSet(lisIndices);
            }
        }

        // A unit whose kept rows all move is one React moves whole; where one of them stays, the unit stays and what moves
        // is inside it: whatever else stays lies wholly ahead of the unit's rows or behind them on both sides, so a longest
        // subsequence that takes one of its rows can take every one still in order.
        private static void NoteMovedUnits(
            List<(VisualElement? element, bool isExisting)> newElements, HashSet<int> stays, PlacementUnit? lastUnit)
        {
            // Every row stays, as in ReorderToNewElementOrder.
            if (stays.Count == newElements.Count) return;
            for (var unit = lastUnit; unit != null; unit = unit.Earlier)
            {
                if (unit.IsNew) continue;
                var end = Math.Min(unit.FirstRow + unit.Rows, newElements.Count);
                for (var i = unit.FirstRow; i < end; i++)
                {
                    if (!newElements[i].isExisting) continue;
                    unit.IsMoved = !stays.Contains(i);
                    if (!unit.IsMoved) break;
                }
            }
        }

        // Shared patience-sort LIS over the post-removal DOM positions of the committed new elements,
        // used by all three keyed-diff commit paths (synchronous keyed, time-sliced keyed, general
        // live-context). Builds a slot-local DOM-position map over the scanned range,
        // maps each isExisting new element to its current slot-local index (or -1 for a created /
        // replaced orphan), then computes the LIS of that index sequence in O(N log N). LIS members
        // are the anchors that stay put during ReorderToNewElementOrder, yielding the minimum number
        // of DOM moves.
        //
        // The anchor set is written into the caller-owned lisIndices; the caller controls its
        // lifetime (the time-sliced path keeps it in KeyedReconcileState.LisIndices across a yield
        // boundary, the synchronous paths return it in their own try/finally). Every other scratch
        // buffer is rented and returned within the call — domPosMap / domIndices / lisResult here,
        // lisAncestors / pileTop in AccumulateLisAnchors — so the call allocates nothing in steady state.
        //
        // The scan's upper bound is derived here rather than by each caller, so the childCount clamp lives
        // in one place (PlacementRange documents what the coordinates mean).
        internal void ComputeLisAnchors(
            VisualElement? parent,
            List<(VisualElement? element, bool isExisting)> newElements,
            in PlacementRange range,
            HashSet<int> lisIndices)
        {
            var slotStart = range.SlotStart;
            var pool = _pool;
            var domPosMap = pool.RentElementIndexMap();
            var domIndices = pool.RentIntList();
            // lisResult holds the minimum tail value of each patience-sort pile.
            var lisResult = pool.RentIntList();
            try
            {
                // Slot-local position of each rendered child in the range, read from the row model: one read
                // for the whole range rather than parent.IndexOf per element, which would be O(N^2). A child that holds no
                // slot (a spacer, an overlay, a relocated element) is not among the rows, so it is never an anchor
                // and never takes a position.
                var rows = pool.RentRowRead();
                try
                {
                    ChildListWrites.Rows(parent!, range.ScanStart, slotStart + Math.Max(range.OldLen, range.LogicalNewLen), rows);
                    // MUTANT_SURVIVES(equivalent, arithmetic): each of the three callers sets ScanStart to SlotStart plus a count of zero or more, so the positions stay at or above zero either way; the sum moves every one of them by the same 2 * SlotStart, and what reads them afterwards compares their order and tests them against the -1 that marks an absent element.
                    var logicalPos = range.ScanStart - slotStart;
                    foreach (var child in rows)
                    {
                        domPosMap[child!] = logicalPos;
                        logicalPos++;
                    }
                }
                finally
                {
                    pool.ReturnRowRead(rows);
                }

                // Current position of each committed element, in new order.
                //   isExisting=true  retained element → its post-removal slot-local index.
                //   isExisting=false created/replaced orphan (parent == null) → -1 (always moved).
                for (var i = 0; i < newElements.Count; i++)
                {
                    var (element, isExisting) = newElements[i];
                    domIndices.Add(isExisting && element != null && domPosMap.TryGetValue(element, out var pos) ? pos : -1);
                }

                AccumulateLisAnchors(domIndices, lisResult, newElements.Count, lisIndices);
            }
            finally
            {
                pool.ReturnElementIndexMap(domPosMap);
                pool.ReturnIntList(domIndices);
                pool.ReturnIntList(lisResult);
            }
        }

        // Patience sort over domIndices, adding the LIS members to lisIndices. lisResult arrives empty and
        // leaves holding the minimum tail value of each pile; the caller owns it because it also owns the
        // rent/return of the buffers the position mapping needed.
        //
        // pileTop[k] is the index (into the new-element order) of the most recently placed element on pile
        // k, which is what gives each element its predecessor in O(1) for the reverse reconstruction.
        private void AccumulateLisAnchors(
            List<int> domIndices, List<int> lisResult, int count, HashSet<int> lisIndices)
        {
            var pool = _pool;
            var lisAncestors = pool.RentIntList();
            var pileTop = pool.RentIntList();
            try
            {
                for (var i = 0; i < count; i++)
                {
                    lisAncestors.Add(-1);
                    pileTop.Add(-1);
                }

                for (var i = 0; i < count; i++)
                {
                    var v = domIndices[i];
                    if (v < 0) continue; // Created/replaced orphan: never an anchor.

                    // Binary search for the first pile tail strictly greater than v.
                    var lo = 0;
                    var hi = lisResult.Count;
                    while (lo < hi)
                    {
                        var mid = (lo + hi) >> 1;
                        if (lisResult[mid] < v) lo = mid + 1; else hi = mid;
                    }

                    if (lo < lisResult.Count) lisResult[lo] = v; else lisResult.Add(v);
                    lisAncestors[i] = lo > 0 ? pileTop[lo - 1] : -1;
                    pileTop[lo] = i;
                }

                // Reconstruct the LIS in reverse from the tail to fix the anchor set.
                if (lisResult.Count > 0)
                {
                    var cur = pileTop[lisResult.Count - 1];
                    while (cur >= 0)
                    {
                        lisIndices.Add(cur);
                        cur = lisAncestors[cur];
                    }
                }
            }
            finally
            {
                pool.ReturnIntList(lisAncestors);
                pool.ReturnIntList(pileTop);
            }
        }

        // Re-places the non-LIS elements so the slot range from slotStart ends up in newElements order
        // (HostCommitQueue.Reorder). Shared by the synchronous paths (the general/presence FinalizeGeneralCommit and
        // the sync keyed reconcile) and by the time-sliced keyed Pass2Reorder, which runs it as one slice once its
        // linear/remove passes have time-sliced through the create/patch work.
        // Returns whether it placed the elements out of the order the components in them were created in, which
        // ComponentRegistry.CommitChildOrderToRows then gives their fibers.
        internal bool ReorderToNewElementOrder(
            VisualElement? parent,
            System.Collections.Generic.List<(VisualElement? element, bool isExisting)> newElements,
            System.Collections.Generic.HashSet<int>? lisIndices,
            int slotStart,
            System.Collections.Generic.List<GeneralPathReconciler.CommittedLeaf>? rows = null)
        {
            if (parent == null || lisIndices == null) return false;
            // Every element is an anchor only when each was retained and already stands in new order, which is
            // also what PlacesOutOfCreationOrder answers false for; nothing is moved below either.
            if (lisIndices.Count == newElements.Count) return false;
            var outOfCreationOrder = PlacesOutOfCreationOrder(parent, newElements);
            _host.Reorder(parent, newElements, lisIndices, slotStart, rows);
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
