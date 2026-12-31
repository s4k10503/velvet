using System.Collections.Generic;

namespace Velvet
{
    // The pre-order walk React's commit takes over a subtree it takes down — disappearLayoutEffects for a tree a
    // Suspense hides (SuspenseOffscreenCommit), commitDeletionEffectsOnFiber for a deleted one (DeletionCommit): a
    // component is reached ahead of the element its output starts at (Place), enclosing ones
    // ahead of those inside them, then the element itself, then what is inside it. A Portal's children and an element
    // FiberZLayerCoordinator relocated are reached where they are declared.
    internal abstract class PreOrderTeardown
    {
        protected ReconcilerContext Ctx = null!;
        // Each place the walk takes fibers down at maps to the first and last of them, chained through _placed, so a
        // walk placing one fiber at each of many rows takes no list per row.
        private readonly Dictionary<HostInstance, (int Head, int Tail)> _startingAt = new();
        private readonly Dictionary<HostInstance, (int Head, int Tail)> _endingIn = new();
        private readonly Dictionary<HostInstance, (int Head, int Tail)> _endingInPortal = new();
        private readonly List<Placed> _placed = new();
        private readonly RenderedChildrenCache _rendered = new();
        private readonly HashSet<HostInstance> _visited = new();
        private readonly List<List<HostInstance>> _childrenAtDepth = new();
        // Emptied before each goes back, one taken for each Portal whose rows a visit is reading.
        private readonly Stack<List<HostInstance>> _spareRows = new();
        private int _depth;

        private readonly List<Step> _plan = new();

        internal struct Step
        {
            public ComponentFiber? Fiber;
            public HostInstance Element;
            // Set for the end of a deleted row, where the walk leaves it: the row, with its Portal's placeholder as Element
            // where it is a Portal's.
            public HostInstance Left;
        }

        protected abstract void TakeDown(ComponentFiber fiber);

        protected abstract void TakeDown(HostInstance element);

        // A root of the walk is visited as one, so where it is also the child of another root it is passed over there.
        protected abstract bool IsRoot(HostInstance element);

        // Where the walk records its take-downs: the plan a walk that returns one hands out, or the walk's own.
        protected virtual List<Step> Steps => _plan;

        // Whether the walk records its take-downs and RunPlan runs them afterwards. What the walk reaches and in what
        // order is then read from the tree as it stands before the first cleanup runs, as React's deletion walk takes
        // it from the fiber tree: a cleanup that changes the host children changes neither. A walk that reads a hold a
        // cleanup can take (SuspenseOffscreenCommit.WalksOn) runs each take-down as it reaches it.
        protected virtual bool PlansTakeDowns => false;

        // Runs what the walk recorded, in the order it recorded it.
        protected void RunPlan()
        {
            var steps = Steps;
            var last = steps.Count - 1;
            while (last >= 0 && !steps[last].Left.IsNone) last--;
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (!step.Left.IsNone) Leave(step.Left, step.Element, observed: i < last);
                else if (step.Fiber != null) TakeDown(step.Fiber);
                else TakeDown(step.Element);
            }
            ClearAndTrim(steps);
        }

        protected void Take(ComponentFiber fiber)
        {
            if (PlansTakeDowns) Steps.Add(new Step { Fiber = fiber });
            else TakeDown(fiber);
        }

        private void Take(HostInstance element)
        {
            if (PlansTakeDowns) Steps.Add(new Step { Element = element });
            else TakeDown(element);
        }

        // What becomes of a deleted row once everything in it is taken down. portal is the placeholder of the Portal it is
        // a row of, if it is one's, and observed says whether anything is left to take down behind it.
        protected virtual void Leave(HostInstance row, HostInstance portal, bool observed)
        {
        }

        // Whether the walk goes on past what starts at the element it is visiting, into the element and below it.
        protected virtual bool WalksOn() => true;

        protected void Place(ComponentFiber fiber)
        {
            var mount = fiber.MountPoint;
            if (mount.IsNone) return;
            var slot = fiber.MountSlotStart;
            var owning = fiber.OwningPortalPlaceholder;
            var inOwnRange = false;
            // A child of a Portal holding no row at the end of the Portal's rows is taken down where the walk leaves
            // them: the target's next row there belongs to something else, if the target holds one.
            if (!owning.IsNone
                && Ctx.PortalState.TryGetValue(owning, out var portal)
                && portal.Target == mount)
            {
                if (slot >= portal.SlotStart + portal.SlotLength)
                {
                    AddInTreeOrder(_endingInPortal, owning, fiber);
                    return;
                }
                inOwnRange = slot >= portal.SlotStart;
            }
            var start = RowAt(mount, slot);
            // A fiber holding no row in front of another Portal's row in its container sits behind the container's
            // own children, where the walk ends the container: that row is reached at its Portal.
            if (start.IsNone || (fiber.MountSlotCount == 0 && !inOwnRange && IsAnotherPortalsRow(owning, mount, slot)))
            {
                AddInTreeOrder(_endingIn, mount, fiber);
                return;
            }
            // At the element a placeholder stands for, which is what the walk reaches: as a root, as a Portal's row,
            // or right after the placeholder.
            PlaceAt(Ctx.ZLayerPlaceholders.TryGetValue(start.Element(), out var real) ? real.AsInstance() : start, fiber);
        }

        // Whether fiber is the first placed at start.
        protected bool PlaceAt(HostInstance start, ComponentFiber fiber) => AddInTreeOrder(_startingAt, start, fiber);

        // By slot for a walk that plans its take-downs, for the reason VisitRowsBySlot gives.
        private HostInstance RowAt(HostInstance container, int slot)
        {
            if (PlansTakeDowns) return ChildListWrites.RowAt(container.Element(), slot).AsInstance();
            var rendered = _rendered.Of(container);
            return slot >= 0 && slot < rendered.Count ? rendered[slot] : default;
        }

        private bool IsAnotherPortalsRow(HostInstance owning, HostInstance container, int slot)
        {
            foreach (var (placeholder, portal) in Ctx.PortalState)
            {
                if (portal.Target != container) continue;
                if (slot < portal.SlotStart || slot >= portal.SlotStart + portal.SlotLength) continue;
                return placeholder != owning;
            }
            return false;
        }

        private struct Placed
        {
            public ComponentFiber Fiber;
            public int Next;
        }

        // The fibers taken down at one place, enclosing ones ahead of those inside them and siblings in their order:
        // each goes behind the last one already there that it does not precede. The tail is asked first, so a walk
        // placing many siblings at one place compares each with one fiber rather than with every one before it.
        private bool AddInTreeOrder(Dictionary<HostInstance, (int Head, int Tail)> chains, HostInstance at,
            ComponentFiber fiber)
        {
            var index = _placed.Count;
            var first = !chains.TryGetValue(at, out var chain);
            // MUTANT_SURVIVES(equivalent, clause removed): the scan below puts a fiber that does not precede the tail
            // behind it too, after comparing it with every fiber already there.
            if (first || !PrecedesInPreOrder(fiber, _placed[chain.Tail].Fiber))
            {
                _placed.Add(new Placed { Fiber = fiber, Next = -1 });
                if (first) chain.Head = index;
                else SetNext(chain.Tail, index);
                chains[at] = (chain.Head, index);
                return first;
            }
            var after = -1;
            for (var i = chain.Head; i >= 0; i = _placed[i].Next)
            {
                if (!PrecedesInPreOrder(fiber, _placed[i].Fiber)) after = i;
            }
            _placed.Add(new Placed { Fiber = fiber, Next = after >= 0 ? _placed[after].Next : chain.Head });
            if (after >= 0) SetNext(after, index);
            else chains[at] = (index, chain.Tail);
            // MUTANT_SURVIVES(equivalent, literal): a second entry for a place already listed takes nothing down there.
            // DeletionCommit.PlaceDeleted alone reads it, and the place's fibers were all taken down at the first.
            return false;
        }

        private void SetNext(int at, int next)
        {
            var placed = _placed[at];
            placed.Next = next;
            _placed[at] = placed;
        }

        private static bool PrecedesInPreOrder(ComponentFiber a, ComponentFiber b)
        {
            for (var ancestor = b.Parent; ancestor != null; ancestor = ancestor.Parent)
            {
                if (ReferenceEquals(ancestor, a)) return true;
            }
            return FiberEffects.PrecedesInTreeOrder(a, b);
        }

        protected void Visit(HostInstance element)
        {
            // MUTANT_SURVIVES(equivalent, guard removed): a second visit takes nothing down, since each TakeDown returns
            // for a fiber or an element it has taken down already.
            if (!_visited.Add(element)) return;
            TakeDownStartingAt(element);
            if (!WalksOn()) return;
            Take(element);
            if (_depth == _childrenAtDepth.Count) _childrenAtDepth.Add(new List<HostInstance>());
            var children = _childrenAtDepth[_depth++];
            try
            {
                // Copied first: a cleanup can change the children.
                var host = element.Element();
                var count = ChildListWrites.HierarchyCount(host);
                for (var i = 0; i < count; i++) children.Add(ChildListWrites.HierarchyChild(host, i).AsInstance());
                foreach (var child in children)
                {
                    var childElement = child.Element();
                    // Reached where it is declared instead: a relocated element at its placeholder, and a Portal's row,
                    // which the walk made a root of its own, at its Portal, relocated or not.
                    if (IsRoot(child) || FiberZLayerCoordinator.PlaceholderOf(Ctx, childElement) != null) continue;
                    if (Ctx.ZLayerPlaceholders.TryGetValue(childElement, out var realElement))
                    {
                        var real = realElement.AsInstance();
                        if (IsRoot(real)) continue;
                        // MUTANT_SURVIVES(equivalent): a z-layer placeholder takes nothing down when visited.
                        // It is created empty and holds no ref (FiberZLayerCoordinator.CreatePlaceholder), and a fiber
                        // starting at it is placed at the element it stands for (Place, DeletionCommit.PlaceDeleted).
                        Visit(child);
                        Visit(real);
                        continue;
                    }
                    Visit(child);
                }
            }
            finally
            {
                children.Clear();
                // MUTANT_SURVIVES(equivalent): an unbalanced depth hands each later visit a list of its own.
                // Each is cleared as this one is, so the walk differs only in the lists it holds.
                _depth--;
            }
            VisitPortalRows(element);
            TakeDownEndingIn(element);
        }

        // The rows GeneralPathReconciler.AddWithPortalChildren makes roots of. A Portal whose registered target is
        // missing has an entry with no target, and no rows.
        private void VisitPortalRows(HostInstance placeholder)
        {
            if (!Ctx.PortalState.TryGetValue(placeholder, out var portal)) return;
            if (!portal.Target.IsNone && PlansTakeDowns)
            {
                VisitRowsBySlot(placeholder, portal.Target, portal.SlotStart, portal.SlotLength);
            }
            else if (!portal.Target.IsNone)
            {
                var rows = _rendered.Of(portal.Target);
                // The rows are the target as the cache first read it, so the range is located in that list by its ends,
                // where they stand there in order as PortalRangeTable.Resolve asks: a cleanup the walk ran can have
                // shifted the live range, and reading that start against this list would skip the range's first row.
                var first = _rendered.IndexIn(portal.Target, portal.First);
                var inOrder = first >= 0 && _rendered.IndexIn(portal.Target, portal.Last) >= first;
                var start = inOrder ? _rendered.SlotIn(portal.Target, portal.First) : portal.SlotStart;
                for (var slot = start; slot < start + portal.SlotLength && slot < rows.Count; slot++)
                {
                    var row = rows[slot];
                    Visit(Ctx.ZLayerPlaceholders.TryGetValue(row.Element(), out var real) ? real.AsInstance() : row);
                }
            }
            TakeDownFrom(_endingInPortal, placeholder);
        }

        // A walk that plans its take-downs writes no child list while it walks, so it can read a Portal's rows by slot
        // where the target's whole list would cost every row of every Portal sharing the target, in a walk made for each
        // of them (DeletionCommit.TakeDownLeaving).
        private void VisitRowsBySlot(HostInstance placeholder, HostInstance target, int start, int length)
        {
            var rows = _spareRows.Count > 0 ? _spareRows.Pop() : new List<HostInstance>();
            ChildListWrites.Rows(target, start, start + length, rows);
            foreach (var row in rows)
            {
                Visit(Ctx.ZLayerPlaceholders.TryGetValue(row.Element(), out var real) ? real.AsInstance() : row);
                Steps.Add(new Step { Left = row, Element = placeholder });
            }
            rows.Clear();
            _spareRows.Push(rows);
        }

        // What starts at an element the walk does not descend into, a row a deletion keeps among them.
        protected void TakeDownStartingAt(HostInstance element) => TakeDownFrom(_startingAt, element);

        protected void TakeDownEndingIn(HostInstance container) => TakeDownFrom(_endingIn, container);

        private void TakeDownFrom(Dictionary<HostInstance, (int Head, int Tail)> chains, HostInstance at)
        {
            if (!chains.TryGetValue(at, out var chain)) return;
            for (var i = chain.Head; i >= 0; i = _placed[i].Next) Take(_placed[i].Fiber);
        }

        protected virtual void Clear()
        {
            // MUTANT_SURVIVES(equivalent): DeletionCommit.Begin and SuspenseOffscreenCommit.Apply assign it first.
            // The reset only lets the pooled instance drop the context it pointed at.
            Ctx = null!;
            ClearAndTrim(_startingAt);
            ClearAndTrim(_endingIn);
            ClearAndTrim(_endingInPortal);
            ClearAndTrim(_placed);
            ClearAndTrim(_plan);
            _rendered.Clear();
            ClearAndTrim(_visited);
        }

        // An instance is pooled for the rest of the domain, so a table ClearAndTrim clears gives back its capacity
        // once a walk has filled it past this many entries, and keeps it for the next walk otherwise.
        private const int CapacityKept = 4096;

        internal static void ClearAndTrim<T>(List<T> list)
        {
            // MUTANT_SURVIVES(equivalent, boundary): TrimExcess changes the capacity, which no walk reads.
            var trim = list.Count > CapacityKept;
            list.Clear();
            // MUTANT_SURVIVES(equivalent): TrimExcess changes the capacity, which no walk reads.
            if (trim) list.TrimExcess();
        }

        internal static void ClearAndTrim<T>(HashSet<T> set)
        {
            // MUTANT_SURVIVES(equivalent, boundary): TrimExcess changes the capacity, which no walk reads.
            var trim = set.Count > CapacityKept;
            set.Clear();
            // MUTANT_SURVIVES(equivalent): TrimExcess changes the capacity, which no walk reads.
            if (trim) set.TrimExcess();
        }

        internal static void ClearAndTrim<TKey, TValue>(Dictionary<TKey, TValue> table)
        {
            // MUTANT_SURVIVES(equivalent, boundary): TrimExcess changes the capacity, which no walk reads.
            var trim = table.Count > CapacityKept;
            table.Clear();
            // MUTANT_SURVIVES(equivalent): TrimExcess changes the capacity, which no walk reads.
            if (trim) table.TrimExcess();
        }
    }
}
