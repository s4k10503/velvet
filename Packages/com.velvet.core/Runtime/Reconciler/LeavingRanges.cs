#nullable enable
using System.Collections.Generic;

namespace Velvet
{
    // The Portal ranges one deletion takes off a target, and how many rows they take from ahead of a component there: what
    // taking them one after another, each moving the ranges and the components behind it, comes to.
    internal sealed class LeavingRanges
    {
        // Where each range ended with the ranges removed before it gone, in the order removed.
        private readonly List<(int End, int Length)> _asRemoved = new();
        // Where each ended before any of them left, by that end, and the rows of the ranges up to each.
        private readonly List<(int End, int Length)> _asRecorded = new();
        private readonly List<int> _rowsUpTo = new() { 0 };
        private bool _overlap;

        internal int Rows => _rowsUpTo[^1];

        internal void Record(int end, int length) => _asRecorded.Add((end, length));

        internal void Remove(int end, int length) => _asRemoved.Add((end, length));

        // Behind the last Record and ahead of the first RowsAhead.
        internal void Close()
        {
            _asRecorded.Sort(static (a, b) => a.End.CompareTo(b.End));
            for (var i = 0; i < _asRecorded.Count; i++)
            {
                var (end, length) = _asRecorded[i];
                _rowsUpTo.Add(_rowsUpTo[i] + length);
                _overlap |= i > 0 && end - length < _asRecorded[i - 1].End;
            }
        }

        // Ranges other code's rows were caught up with one at a time can overlap (FiberCommitWork.CatchUpWithTarget), and
        // there the total of the ranges ending at or ahead of start can differ from what each removal in turn takes. A
        // start inside a range can lose rows to a range behind that one, which has moved up by the time it leaves.
        internal int RowsAhead(int start)
        {
            var ahead = EndingAtOrBefore(start);
            var insideTheNext = ahead < _asRecorded.Count && start > _asRecorded[ahead].End - _asRecorded[ahead].Length;
            return _overlap || insideTheNext ? RowsAheadInTurn(start) : _rowsUpTo[ahead];
        }

        private int RowsAheadInTurn(int start)
        {
            var at = start;
            foreach (var (end, length) in _asRemoved)
            {
                if (at >= end) at -= length;
            }
            return start - at;
        }

        private int EndingAtOrBefore(int start)
        {
            var low = 0;
            var high = _asRecorded.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (_asRecorded[middle].End <= start) low = middle + 1;
                else high = middle;
            }
            return low;
        }
    }
}
