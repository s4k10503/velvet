#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Where React puts the rows a commit places in an element that Portals' rows share: each ahead of the next row of its
    // own container (ChildListWrites.ContainerOf) that the commit does not place, or at the end of the element, in the
    // order the commit reaches them. That order is the finished tree's, which no walk of the pass has, so a walk puts a row
    // ahead of its container's next one and Settle gives the model React's order once every walk has run.
    internal static class PortalRowOrder
    {
        private static readonly List<HostInstance> s_targets = new();
        private static readonly List<(HostInstance Row, bool HoldsASlot)> s_read = new();
        private static readonly HashSet<HostInstance> s_open = new();
        private static readonly HashSet<HostInstance> s_grouped = new();
        private static readonly Dictionary<HostInstance, HostInstance> s_stays = new();
        private static readonly List<(HostInstance Row, HostInstance Ahead)> s_ahead = new();
        private static readonly List<HostInstance> s_atTheEnd = new();
        private static readonly List<HostInstance> s_chainA = new();
        private static readonly List<HostInstance> s_chainB = new();
        private static readonly System.Comparison<HostInstance> s_byTurn = CompareTurns;
        private static ReconcilePass s_pass = null!;

        internal static void Settle(ReconcilePass pass)
        {
            if (pass.Placed.Count == 0) return;
            foreach (var container in pass.PendingContainers.Keys)
            {
                if (container.Value is not PortalContainer && pass.Lists.HoldsRowsOfOthers(container)) s_targets.Add(container);
            }
            s_pass = pass;
            try
            {
                foreach (var target in s_targets) SettleRowsOf(target);
            }
            finally
            {
                s_pass = null!;
                s_targets.Clear();
                Forget();
            }
        }

        private static void Forget()
        {
            s_read.Clear();
            s_open.Clear();
            s_grouped.Clear();
            s_stays.Clear();
            s_ahead.Clear();
            s_atTheEnd.Clear();
            s_chainA.Clear();
            s_chainB.Clear();
        }

        private static void SettleRowsOf(HostInstance target)
        {
            Forget();
            s_pass.Lists.Synced(target, -1).ShownRows(s_read);
            ReadWhatMoves(target);
            if (s_grouped.Count == 0) return;
            ReadWhereItGoes(target);
            if (!IsInOrder(s_atTheEnd)) s_atTheEnd.Sort(s_byTurn);
            if (StandsAsRead(target)) return;
            for (var i = s_ahead.Count - 1; i >= 0; i--)
            {
                var (row, ahead) = s_ahead[i];
                s_pass.Lists.MoveInModel(s_pass, target, row, s_pass.Lists.PhysicalIndexOf(target, ahead));
            }
            foreach (var row in s_atTheEnd)
            {
                s_pass.Lists.MoveInModel(s_pass, target, row, s_pass.Lists.ToPhysical(target, int.MaxValue));
            }
        }

        // Null for a row other code put there, which is no sibling of a rendered one.
        private static HostInstance ContainerIn(HostInstance target, HostInstance row, bool holdsASlot)
            => holdsASlot ? target : s_pass.Lists.ContainerOf(row) is { Value: PortalContainer } portal ? portal : default;

        // The rows the pass places, and each placeholder that its container has behind one with no row that stays between,
        // which has to stay behind it.
        private static void ReadWhatMoves(HostInstance target)
        {
            foreach (var (row, holdsASlot) in s_read)
            {
                if (ContainerIn(target, row, holdsASlot) is not { IsNone: false } container) continue;
                var isPlaceholder = row.Value is PortalPlaceholder;
                if (!isPlaceholder && !s_pass.Placed.Contains(row)) s_open.Remove(container);
                else if (!isPlaceholder) s_open.Add(container);
                if (s_open.Contains(container)) s_grouped.Add(row);
            }
        }

        // From the last row to the first, so s_ahead ends up with the last ahead.
        private static void ReadWhereItGoes(HostInstance target)
        {
            for (var i = s_read.Count - 1; i >= 0; i--)
            {
                var (row, holdsASlot) = s_read[i];
                if (ContainerIn(target, row, holdsASlot) is not { IsNone: false } container) continue;
                if (!s_grouped.Contains(row))
                {
                    if (row.Value is not PortalPlaceholder) s_stays[container] = row;
                }
                else if (s_stays.TryGetValue(container, out var ahead)) s_ahead.Add((row, ahead));
                else s_atTheEnd.Add(row);
            }
            s_atTheEnd.Reverse();
        }

        private static bool IsInOrder(List<HostInstance> rows)
        {
            for (var i = 1; i < rows.Count; i++)
            {
                if (IsBehind(s_pass, rows[i - 1], rows[i])) return false;
            }
            return true;
        }

        // Whether the model has the rows in that order already.
        private static bool StandsAsRead(HostInstance target)
        {
            var tail = s_read.Count - s_atTheEnd.Count;
            for (var i = 0; i < s_atTheEnd.Count; i++)
            {
                if (s_read[tail + i].Row != s_atTheEnd[i]) return false;
            }
            for (var i = 0; i < s_ahead.Count; i++)
            {
                var (row, ahead) = s_ahead[i];
                var next = i > 0 && s_ahead[i - 1].Ahead == ahead ? s_ahead[i - 1].Row : ahead;
                if (s_pass.Lists.PhysicalIndexOf(target, row) + 1 != s_pass.Lists.PhysicalIndexOf(target, next)) return false;
            }
            return true;
        }

        // The index at the end of a target for a row a Portal's mount staged, ahead of the rows the pass has put there whose
        // turn comes after it.
        internal static int IndexOfAStaged(ReconcilePass pass, HostInstance target, int end, HostInstance row)
        {
            if (pass.Placed.Count == 0) return end;
            var rows = pass.Lists.Synced(target, -1);
            var container = pass.Lists.ContainerOf(row);
            var index = end;
            for (var i = end - 1; i >= 0; i--)
            {
                if (rows.KindAt(i) is not (RowKind.Rendered or RowKind.Outside)) continue;
                var ahead = rows.ElementAt(i);
                if (ahead.Value is PortalPlaceholder) continue;
                // What another root's parked render has yet to put there.
                if (!pass.Placed.Contains(ahead) && pass.Lists.LiveParentOf(ahead) != target) continue;
                if (!pass.Placed.Contains(ahead) || pass.Lists.ContainerOf(ahead) == container
                    || !IsBehind(pass, ahead, row)) break;
                index = i;
            }
            s_chainA.Clear();
            s_chainB.Clear();
            return index;
        }

        private static int CompareTurns(HostInstance a, HostInstance b)
            => a == b ? 0 : IsBehind(s_pass, a, b) ? 1 : -1;

        // Whether React's commit places a behind b: as its walk leaves each, which is what a holds ahead of a itself, but for
        // the rows of a new or moved component, Fragment, Provider or Suspense, which go in as the walk leaves that.
        private static bool IsBehind(ReconcilePass pass, HostInstance a, HostInstance b)
        {
            ReadChain(pass, a, s_chainA);
            ReadChain(pass, b, s_chainB);
            var atA = s_chainA.Count;
            var atB = s_chainB.Count;
            while (atA > 0 && atB > 0 && s_chainA[atA - 1] == s_chainB[atB - 1])
            {
                atA--;
                atB--;
            }
            if (atA == 0) return true;
            if (atB == 0) return false;
            var branchA = s_chainA[atA - 1];
            var branchB = s_chainB[atB - 1];
            // Only one of the two is a row of the container that holds both branches.
            var oneIsHeldHere = atA == 1 != (atB == 1);
            if (oneIsHeldHere && StandInOneUnit(pass, branchA, branchB)) return atA == 1;
            return SlotOf(pass, branchA) > SlotOf(pass, branchB);
        }

        private static bool StandInOneUnit(ReconcilePass pass, HostInstance row, HostInstance other)
        {
            pass.PlacedIn.TryGetValue(row, out var unit);
            pass.PlacedIn.TryGetValue(other, out var otherUnit);
            return unit != null && unit == otherUnit;
        }

        private static void ReadChain(ReconcilePass pass, HostInstance row, List<HostInstance> into)
        {
            into.Clear();
            for (var at = row; !at.IsNone;)
            {
                at = pass.Lists.SlotHolderOf(at);
                into.Add(at);
                var container = pass.Lists.ContainerOf(at);
                at = container.Value is PortalContainer portal ? portal.Placeholder.AsInstance() : container;
            }
        }

        private static int SlotOf(ReconcilePass pass, HostInstance row)
        {
            var container = pass.Lists.ContainerOf(row);
            if (container.Value is not PortalContainer { Staged: true } staging)
            {
                return pass.Lists.ToLogical(container, pass.Lists.PhysicalIndexOf(container, row));
            }
            // The rows that have left the staging for the target come ahead of the ones still in it.
            var moved = staging.Rows.IndexOf(row);
            return moved >= 0 ? moved : staging.Rows.Count + pass.Lists.PhysicalIndexOf(container, row);
        }
    }
}
