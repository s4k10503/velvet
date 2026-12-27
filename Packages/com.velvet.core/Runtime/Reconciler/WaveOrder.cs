#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Puts the runs of a wave's pass (ReconcilePass.Segments) in the order React's commit reaches them in one walk of the
    // tree, where some were recorded out of it (ReconcilePass.SegmentsOutOfOrder). The runs of one root stay in the order
    // recorded. A run below another's root goes in among that run's ops, where the walk of the tree reaches its component.
    internal static class WaveOrder
    {
        private struct Placed
        {
            internal ReconcilePass.Op Op;
            // The index the op was recorded at, or that of the op it ran ahead of.
            internal int Recorded;
            internal ComponentFiber Root;
        }

        private sealed class Run
        {
            internal readonly ComponentFiber Root;
            internal readonly List<Placed> Ops = new();
            internal int FirstRecorded = int.MaxValue;
            internal Run? Above;

            internal Run(ComponentFiber root) => Root = root;
        }

        // Runs while the pass still records, so the tree read is the one its writes lead to.
        internal static void Arrange(ReconcilerContext ctx)
        {
            var pass = ctx.Pass;
            if (!pass.SegmentsOutOfOrder || pass.Ops.Count == 0) return;
            var runs = ReadRuns(pass);
            if (runs == null || runs.Count < 2) return;
            var tree = LogicalElementTree.Rent(ctx);
            try
            {
                SortByTree(runs, tree);
                foreach (var run in NestedDeepestFirst(runs))
                {
                    run.Above!.Ops.InsertRange(PlaceIn(pass, tree, run.Above, run), run.Ops);
                }
            }
            finally
            {
                tree.Return();
            }
            var arranged = new List<Placed>(pass.Ops.Count);
            foreach (var run in runs)
            {
                if (run.Above == null) arranged.AddRange(run.Ops);
            }
            KeepLastTurnEnds(arranged);
            Rewrite(ctx, pass, arranged);
        }

        // Deepest first, so a run is whole by the time it goes into the one above it. Kept out of Arrange, whose every
        // call would otherwise build the comparison's closure (FlatListReconcileAllocationTests).
        private static List<Run> NestedDeepestFirst(List<Run> runs)
        {
            var nested = runs.FindAll(static run => run.Above != null);
            nested.Sort((a, b) => DepthOf(a.Root) != DepthOf(b.Root)
                ? DepthOf(b.Root).CompareTo(DepthOf(a.Root))
                : runs.IndexOf(a).CompareTo(runs.IndexOf(b)));
            return nested;
        }

        // Null where a run has no root to be placed by.
        private static List<Run>? ReadRuns(ReconcilePass pass)
        {
            var runs = new List<Run>();
            var of = new Dictionary<ComponentFiber, Run>();
            for (var s = 0; s < pass.Segments.Count; s++)
            {
                if (pass.Segments[s].Root is not { } root) return null;
                if (!of.TryGetValue(root, out var run))
                {
                    of[root] = run = new Run(root);
                    runs.Add(run);
                }
                var from = s == 0 ? 0 : pass.Segments[s].FirstOp;
                var to = s + 1 < pass.Segments.Count ? pass.Segments[s + 1].FirstOp : pass.Ops.Count;
                for (var i = from; i < to; i++) Read(pass, run, i);
            }
            foreach (var run in runs)
            {
                for (var above = run.Root.Parent; above != null && run.Above == null; above = above.Parent)
                {
                    if (of.TryGetValue(above, out var enclosing)) run.Above = enclosing;
                }
            }
            return runs;
        }

        // What runs ahead of an op becomes a begin of its own, which a run going in between the two then follows.
        private static void Read(ReconcilePass pass, Run run, int i)
        {
            if (run.FirstRecorded == int.MaxValue) run.FirstRecorded = i;
            var op = pass.Ops[i];
            for (var ahead = op.Ahead; ahead != null; ahead = ahead.Next)
            {
                var begin = new ReconcilePass.Op
                {
                    Container = ahead.Container!, Anchor = ahead, Kind = ReconcilePass.OpKind.FiberBegin,
                };
                run.Ops.Add(new Placed { Op = begin, Recorded = i, Root = run.Root });
            }
            op.Ahead = null;
            run.Ops.Add(new Placed { Op = op, Recorded = i, Root = run.Root });
        }

        // An insertion sort, as FiberBatchScheduler sorts a drain's walk: a component with no place in the tree compares
        // with nothing and stays where it was.
        private static void SortByTree(List<Run> runs, LogicalElementTree tree)
        {
            for (var i = 1; i < runs.Count; i++)
            {
                var run = runs[i];
                var j = i - 1;
                while (j >= 0 && FiberBatchScheduler.OutputStartsAfter(tree, runs[j].Root, run.Root))
                {
                    runs[j + 1] = runs[j];
                    j--;
                }
                runs[j + 1] = run;
            }
        }

        private static int DepthOf(ComponentFiber fiber)
        {
            var depth = 0;
            for (var above = fiber.Parent; above != null; above = above.Parent) depth++;
            return depth;
        }

        // Behind the last op of the run above that the walk of the tree reaches ahead of the component.
        private static int PlaceIn(ReconcilePass pass, LogicalElementTree tree, Run above, Run run)
        {
            for (var i = above.Ops.Count - 1; i >= 0; i--)
            {
                if (IsBehind(pass, tree, above.Ops[i], run) == false) return i + 1;
            }
            return 0;
        }

        // Null for an op nothing places.
        private static bool? IsBehind(ReconcilePass pass, LogicalElementTree tree, in Placed placed, Run run)
        {
            var op = placed.Op;
            var component = ComponentOf(pass, op);
            if (component != null && IsAtOrBelow(component, run.Root)) return placed.Recorded > run.FirstRecorded;
            if (component != null && op.Kind is ReconcilePass.OpKind.FiberBegin or ReconcilePass.OpKind.FiberEnd
                && IsAtOrBelow(run.Root, op.Fiber!)) return op.Kind == ReconcilePass.OpKind.FiberEnd;
            if (PlaceOf(pass, tree, op, out var atEnd) is not { } place) return null;
            return tree.PlaceOf(run.Root, out var behindLast) is { } start
                ? tree.PlaceComesAfterWhereJoined(place, atEnd, start, behindLast)
                : null;
        }

        // Where the walk of the tree reaches what the op does: in front of the element, or with atEnd behind its last child.
        private static VisualElement? PlaceOf(
            ReconcilePass pass, LogicalElementTree tree, in ReconcilePass.Op op, out bool atEnd)
        {
            atEnd = false;
            switch (op.Kind)
            {
                case ReconcilePass.OpKind.FiberBegin when op.Fiber != null:
                case ReconcilePass.OpKind.FiberEnd:
                    return tree.PlaceOf(op.Fiber!, out atEnd);
                case ReconcilePass.OpKind.FiberBegin:
                case ReconcilePass.OpKind.Realign:
                    return op.Container;
                case ReconcilePass.OpKind.PatchPre:
                    return pass.Patches[op.Index].Element;
            }
            atEnd = true;
            switch (op.Kind)
            {
                case ReconcilePass.OpKind.PatchPost:
                case ReconcilePass.OpKind.PatchTail:
                    return pass.Patches[op.Index].Element;
                case ReconcilePass.OpKind.RefDetach:
                case ReconcilePass.OpKind.PortalEnd:
                    return op.Child;
                case ReconcilePass.OpKind.Insert:
                case ReconcilePass.OpKind.Swap:
                    return tree.ParentOf(op.Child) ?? op.Container;
                case ReconcilePass.OpKind.RemoveAt:
                case ReconcilePass.OpKind.RemoveChild:
                    return op.Container;
                default:
                    return null;
            }
        }

        private static ComponentFiber? ComponentOf(ReconcilePass pass, in ReconcilePass.Op op)
        {
            if (op.Fiber != null) return op.Fiber;
            return op.Kind == ReconcilePass.OpKind.Insert && pass.Owners.TryGetValue(op.Child, out var rendered)
                ? rendered.Owner
                : null;
        }

        private static bool IsAtOrBelow(ComponentFiber fiber, ComponentFiber ancestor)
        {
            for (ComponentFiber? at = fiber; at != null; at = at.Parent)
            {
                if (ReferenceEquals(at, ancestor)) return true;
            }
            return false;
        }

        // A component rendered more than once in the wave ends its turn where the last of its renders does.
        private static void KeepLastTurnEnds(List<Placed> arranged)
        {
            var ended = new Dictionary<ComponentFiber, int>();
            for (var i = arranged.Count - 1; i >= 0; i--)
            {
                var placed = arranged[i];
                if (placed.Op.Kind != ReconcilePass.OpKind.FiberEnd) continue;
                if (!ended.TryGetValue(placed.Op.Fiber!, out var last))
                {
                    ended[placed.Op.Fiber!] = i;
                    continue;
                }
                if (placed.Op.Placement)
                {
                    var kept = arranged[last];
                    kept.Op.Placement = true;
                    arranged[last] = kept;
                }
                placed.Op = new ReconcilePass.Op { Kind = ReconcilePass.OpKind.Held };
                arranged[i] = placed;
            }
        }

        private static void Rewrite(ReconcilerContext ctx, ReconcilePass pass, List<Placed> arranged)
        {
            var places = new Places(pass, arranged);
            foreach (var element in new List<VisualElement>(pass.Owners.Keys))
            {
                var rendered = pass.Owners[element];
                pass.Owners[element] = rendered with { Place = places.Of(rendered.Place, rendered.Owner) };
            }
            foreach (var (_, relocated) in ctx.PendingPortalMounts)
            {
                if (relocated != null) relocated.Place = places.Of(relocated.Place, relocated.Owner);
            }
            var parked = new HashSet<ComponentFiber>();
            foreach (var (_, root, isParked) in pass.Segments)
            {
                if (isParked) parked.Add(root!);
            }
            var writer = new Dictionary<VisualElement, ComponentFiber>();
            pass.Ops.Clear();
            pass.Segments.Clear();
            foreach (var placed in arranged)
            {
                if (pass.Segments.Count == 0 || !ReferenceEquals(pass.Segments[^1].Root, placed.Root))
                {
                    pass.Segments.Add((pass.Ops.Count, placed.Root, parked.Contains(placed.Root)));
                }
                pass.Ops.Add(placed.Op);
                if (placed.Op.Kind is ReconcilePass.OpKind.Insert or ReconcilePass.OpKind.RemoveAt
                    or ReconcilePass.OpKind.RemoveChild)
                {
                    ChildListWrites.NoteWriter(pass, writer, placed.Op.Container, placed.Root);
                }
            }
        }

        // Where the place of an element (ReconcilePass.PlaceBehindRecorded) has moved to.
        private readonly struct Places
        {
            private readonly ReconcilePass _pass;
            private readonly int[] _movedTo;
            private readonly Dictionary<int, ComponentFiber> _begins;

            internal Places(ReconcilePass pass, List<Placed> arranged)
            {
                _pass = pass;
                _movedTo = new int[pass.Ops.Count];
                // The last write for an index is the op's own, behind the begins read from its Ahead.
                for (var i = 0; i < arranged.Count; i++) _movedTo[arranged[i].Recorded] = i;
                _begins = new Dictionary<int, ComponentFiber>();
                foreach (var (firstOp, root, _) in pass.Segments) _begins[firstOp] = root!;
            }

            // Behind the op recorded last ahead of it, or ahead of the first of its own run where it was recorded before any.
            internal long Of(long place, ComponentFiber? owner)
            {
                if (place == ReconcilePass.NoPlace) return place;
                var count = (int)(place / 2 - _pass.Applied);
                if (count < 0 || count > _movedTo.Length) return place;
                var startsRun = count < _movedTo.Length && owner != null
                    && _begins.TryGetValue(count, out var root) && IsAtOrBelow(owner, root);
                var at = startsRun ? _movedTo[count] : count == 0 ? 0 : _movedTo[count - 1] + 1;
                return 2 * (_pass.Applied + at);
            }
        }
    }
}
