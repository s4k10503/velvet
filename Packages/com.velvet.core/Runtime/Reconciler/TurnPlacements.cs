#nullable enable
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // The rows a pass inserts or moves, which the walk records where the reconcile of their container ends. React places
    // each at its own turn, so an op that runs an effect, a cleanup or a ref's detach first takes ahead of their places the
    // recorded writes of every row whose turn comes before it: those ahead of it in its own container and in each one above.
    internal sealed class TurnPlacements
    {
        // The pending rows of one container, or of one Portal's children in its target, in the model's order. Next is the
        // first not taken yet.
        private sealed class Pending
        {
            internal readonly List<(int Spot, int Op)> Inserts = new();
            internal bool Ordered;
            internal int Next;

            internal void Reset()
            {
                Inserts.Clear();
                Ordered = false;
                Next = 0;
            }
        }

        private readonly ReconcilePass _pass;
        private bool _planned;
        private readonly Dictionary<(VisualElement Container, VisualElement? Portal), Pending> _pending = new();
        private readonly Stack<Pending> _freePending = new();
        private readonly HashSet<VisualElement> _containers = new();
        private readonly Dictionary<VisualElement, int> _lastInsert = new();
        private readonly Dictionary<VisualElement, int> _staged = new();
        // The recorded writes of a row the pass moves ahead of its last insert, latest first through the second table.
        private readonly Dictionary<VisualElement, int> _earlier = new();
        private readonly Dictionary<int, int> _earlierStill = new();
        private readonly Dictionary<ComponentFiber, PlacementUnit> _walked = new();

        internal TurnPlacements(ReconcilePass pass) => _pass = pass;

        // The rows whose inserts have yet to apply.
        internal HashSet<VisualElement> Unplaced { get; } = new();

        internal void Clear()
        {
            _planned = false;
            foreach (var pending in _pending.Values)
            {
                pending.Reset();
                _freePending.Push(pending);
            }
            _pending.Clear();
            _containers.Clear();
            _lastInsert.Clear();
            _staged.Clear();
            _earlier.Clear();
            _earlierStill.Clear();
            _walked.Clear();
            Unplaced.Clear();
        }

        // Reads the ops once for the whole apply, so that a list of many placed rows stays linear.
        internal void Plan()
        {
            if (_planned) return;
            _planned = true;
            var ops = _pass.Ops;
            for (var i = 0; i < ops.Count; i++)
            {
                var op = ops[i];
                if (op.Child == null) continue;
                if (op.Kind == ReconcilePass.OpKind.Insert)
                {
                    if (i >= _pass.ApplyingAt) Unplaced.Add(op.Child);
                    if (op.Container is PortalStaging) _staged[op.Child] = i;
                    else
                    {
                        if (_lastInsert.TryGetValue(op.Child, out var superseded)) NoteEarlier(op.Child, superseded);
                        _lastInsert[op.Child] = i;
                    }
                }
                else if (op.Kind is ReconcilePass.OpKind.RemoveAt or ReconcilePass.OpKind.RemoveChild) NoteEarlier(op.Child, i);
            }
            foreach (var (row, i) in _lastInsert)
            {
                if (i < _pass.ApplyingAt) continue;
                var key = (ops[i].Container, PortalHolding(row, ops[i].Container));
                if (!_pending.TryGetValue(key, out var pending))
                {
                    _pending[key] = pending = _freePending.Count > 0 ? _freePending.Pop() : new Pending();
                }
                pending.Inserts.Add((0, i));
                _containers.Add(ops[i].Container);
            }
            JoinRuns();
        }

        // Puts each component that rendered on its own inside the unit of the nearest component a walk reached: its own, or
        // the one of the nearest above it.
        private void JoinRuns()
        {
            foreach (var unit in _pass.Units)
            {
                if (unit is { IsRun: false, IsConstruct: false, Fiber: not null }) _walked[unit.Fiber] = unit;
            }
            foreach (var run in _pass.Units)
            {
                if (!run.IsRun) continue;
                for (var fiber = run.Fiber; fiber != null && run.Outer == null; fiber = fiber.Parent)
                {
                    if (_walked.TryGetValue(fiber, out var unit)) run.Outer = unit;
                }
            }
        }

        // The unit an op recorded, past the runs it was recorded in.
        private static PlacementUnit? OutOfRuns(PlacementUnit? unit)
        {
            while (unit is { IsRun: true, Outer: not null }) unit = unit.Outer;
            return unit;
        }

        // The model of container has taken a row in among those it held.
        internal void NoteRenumbered(VisualElement container)
        {
            foreach (var (key, pending) in _pending)
            {
                if (!ReferenceEquals(key.Container, container)) continue;
                pending.Ordered = false;
                pending.Next = 0;
            }
        }

        private void NoteEarlier(VisualElement row, int i)
        {
            if (_earlier.TryGetValue(row, out var before)) _earlierStill[i] = before;
            _earlier[row] = i;
        }

        // The index of the insert that puts a row into its PortalStaging, null where it has applied.
        internal int? StagedInsertOf(VisualElement row)
        {
            Plan();
            return _staged.TryGetValue(row, out var i) && i >= _pass.ApplyingAt
                && _pass.Ops[i].Kind == ReconcilePass.OpKind.Insert ? i : null;
        }

        internal void PlaceAheadOf(in ReconcilePass.Op op, ref ExceptionDispatchInfo? first)
        {
            switch (op.Kind)
            {
                case ReconcilePass.OpKind.FiberEnd:
                    PlaceUpToTheEndOf(op.Fiber!, op.Unit, ref first);
                    break;
                case ReconcilePass.OpKind.RefDetach:
                    PlaceAbove(op.Child, through: true, op.Unit, ref first);
                    break;
                case ReconcilePass.OpKind.FiberBegin when op.Container != null:
                    PlaceAheadOfAWalkOf(op.Container, op.Unit, ref first);
                    break;
                case ReconcilePass.OpKind.FiberBegin when op.Unit is { Container: not null } unit:
                    Plan();
                    Place(unit.Container!, StartOf(unit, unit.Container!), PortalAround(unit), unit, self: null, ref first);
                    break;
            }
        }

        // For what runs where the walk of a container's children begins. The walk of a component that rendered on its own is
        // of its rows alone, which the container's other rows come ahead of; any other comes ahead of every row.
        internal void PlaceAheadOfAWalkOf(VisualElement container, PlacementUnit? unit, ref ExceptionDispatchInfo? first)
        {
            var rows = ChildListWrites.ContentOf(container);
            if (unit is not { IsRun: true, Fiber: { IsInlineMounted: true, MountPoint: { IsNone: false } mount } fiber }
                || !ReferenceEquals(ChildListWrites.ContentOf(mount.Element()), rows))
            {
                PlaceAbove(container, through: false, unit, ref first);
                return;
            }
            Plan();
            Place(rows, SpotOfSlot(rows, fiber.MountSlotStart), PortalAround(unit), unit, self: null, ref first);
        }

        private ReconcilerContext? Context => _pass.ApplyingRoot?.Reconciler?.Context;

        // Where a boundary's catch earlier in the apply has unmounted the component, it has no mount point.
        private void PlaceUpToTheEndOf(ComponentFiber fiber, PlacementUnit? unit, ref ExceptionDispatchInfo? first)
        {
            if (!fiber.IsMounted || fiber.MountPoint.IsNone) return;
            Plan();
            // Null where no walk reached the component, unit then being one around a component above it.
            var walked = OutOfRuns(unit);
            var self = walked is { IsRun: false, IsConstruct: false } && ReferenceEquals(walked.Fiber, fiber) ? walked : null;
            if (!fiber.IsInlineMounted)
            {
                PlaceAbove(fiber.MountPoint.Element(), through: true, unit, ref first);
                return;
            }
            var container = ChildListWrites.ContentOf(fiber.MountPoint.Element());
            var end = fiber.MountSlotCount > 0
                ? SpotOfSlot(container, fiber.MountSlotStart + fiber.MountSlotCount - 1) + 1
                : SpotOfSlot(container, fiber.MountSlotStart);
            Place(container, end, PortalAround(unit), unit, self, ref first);
        }

        private void PlaceAbove(VisualElement row, bool through, PlacementUnit? unit, ref ExceptionDispatchInfo? first)
        {
            Plan();
            if (Context is not { } ctx) return;
            row = FiberZLayerCoordinator.PlaceholderOf(ctx, row) ?? row;
            if (ChildListWrites.ParentOf(row) is not { } container) return;
            Place(container, SpotOf(container, row) + (through ? 1 : 0), PortalAround(unit), unit, self: null, ref first);
        }

        // Places what is due in container ahead of limit, then in each container above, where what is due ends at the row
        // that holds this one. The rows of a Portal are followed by its placeholder rather than by its target.
        private void Place(VisualElement container, int limit, VisualElement? portal, PlacementUnit? unit,
            PlacementUnit? self, ref ExceptionDispatchInfo? first)
        {
            if (Context is not { } ctx) return;
            while (true)
            {
                for (; unit is { Portal: null } && (unit.IsRun || IsOf(unit, container)); unit = unit.Outer)
                {
                    if (!ReferenceEquals(unit, self) && (unit.IsNew || unit.IsMoved))
                    {
                        limit = System.Math.Min(limit, StartOf(unit, container));
                    }
                }
                var inPortal = portal != null && IsTargetOf(ctx, portal, container);
                if (container is PortalStaging staging) ctx.Root!.PlaceStagedAheadOf(staging, limit);
                else if (_pending.TryGetValue((container, inPortal ? portal : null), out var pending))
                {
                    Take(container, pending, limit, ref first);
                }
                var row = container;
                if (inPortal || container is PortalStaging)
                {
                    row = inPortal ? portal! : ((PortalStaging)container).Placeholder;
                    while (unit is { Portal: null }) unit = unit.Outer;
                    portal = unit?.Outer != null ? PortalAround(unit.Outer)
                        : ctx.PortalState.TryGetValue(row.AsInstance(), out var left) ? FiberCommitWork.EnclosingPortalOf(left.DeclaringFiber).Element() : null;
                    unit = unit?.Outer;
                }
                row = FiberZLayerCoordinator.PlaceholderOf(ctx, row) ?? row;
                if (ChildListWrites.ParentOf(row) is not { } above) return;
                container = above;
                limit = SpotOf(container, row);
            }
        }

        private void Take(VisualElement container, Pending pending, int limit, ref ExceptionDispatchInfo? first)
        {
            while (true)
            {
                // Again where a write below has the container take a row in, which numbers its rows afresh.
                if (!pending.Ordered) Order(container, pending);
                if (pending.Next >= pending.Inserts.Count || pending.Inserts[pending.Next].Spot >= limit) return;
                var i = pending.Inserts[pending.Next++].Op;
                if (!IsToCome(i)) continue;
                TakeOutOfItsOldPlace(_pass.Ops[i].Child, ref first);
                ChildListWrites.WriteOutOfOrder(_pass, i, ref first);
            }
        }

        // The first removal still to come is the one that takes the row out of where it stands. The writes between that one
        // and the last insert put it where a later render of the wave moved it on from.
        private void TakeOutOfItsOldPlace(VisualElement row, ref ExceptionDispatchInfo? first)
        {
            if (!_earlier.TryGetValue(row, out var i)) return;
            var removal = -1;
            for (var more = true; more; more = _earlierStill.TryGetValue(i, out i))
            {
                if (!IsToCome(i)) continue;
                if (removal >= 0) ChildListWrites.HoldBack(_pass, removal);
                removal = i;
            }
            if (removal < 0) return;
            if (_pass.Ops[removal].Kind == ReconcilePass.OpKind.Insert) ChildListWrites.HoldBack(_pass, removal);
            else ChildListWrites.WriteOutOfOrder(_pass, removal, ref first);
        }

        private bool IsToCome(int i) => i >= _pass.ApplyingAt && _pass.Ops[i].Kind != ReconcilePass.OpKind.Held;

        // A row a later write of the pass took out again has no place in the model.
        private void Order(VisualElement container, Pending pending)
        {
            pending.Ordered = true;
            var anchors = ChildListWrites.AnchorsFor(_pass, container);
            var inserts = pending.Inserts;
            for (var i = 0; i < inserts.Count; i++)
            {
                inserts[i] = (anchors.PositionOf(_pass.Ops[inserts[i].Op].Child), inserts[i].Op);
            }
            inserts.RemoveAll(static insert => insert.Spot < 0);
            inserts.Sort(static (a, b) => a.Spot.CompareTo(b.Spot));
        }

        private static bool IsOf(PlacementUnit unit, VisualElement container)
            => ReferenceEquals(unit.Container, container)
                || (unit.Container is PortalStaging { Destination: { } target } && ReferenceEquals(ChildListWrites.ContentOf(target), container));

        private static bool IsTargetOf(ReconcilerContext ctx, VisualElement portal, VisualElement container)
        {
            if (!ctx.PortalState.TryGetValue(portal.AsInstance(), out var placed) || placed.Target.IsNone) return false;
            var target = placed.Target.Value is PortalStaging { Destination: { } destination } ? destination.AsInstance() : placed.Target;
            return ReferenceEquals(ChildListWrites.ContentOf(target.Element()), container);
        }

        private VisualElement? PortalAround(PlacementUnit? unit)
        {
            for (; unit != null; unit = unit.Outer)
            {
                if (unit.Portal != null) return unit.Portal;
                if (unit is { IsRun: true, Outer: null }) return FiberCommitWork.EnclosingPortalOf(unit.Fiber).Element();
            }
            return null;
        }

        private VisualElement? PortalHolding(VisualElement row, VisualElement container)
            => _pass.Owners.TryGetValue(row, out var rendered) && rendered.Portal != null
                && rendered.Owner.Reconciler?.Context is { } ctx && IsTargetOf(ctx, rendered.Portal, container) ? rendered.Portal : null;

        // Where the unit's rows begin, whether or not it has any.
        private int StartOf(PlacementUnit unit, VisualElement container)
        {
            var behind = unit.Behind != null ? SpotOf(container, unit.Behind) : -1;
            if (behind >= 0) return behind + 1;
            return unit.Fiber is { MountPoint: { IsNone: false } mount } fiber && ReferenceEquals(ChildListWrites.ContentOf(mount.Element()), container)
                ? SpotOfSlot(container, fiber.MountSlotStart)
                : 0;
        }

        // A row's place in the model: among the rows the walk staged in a PortalStaging, and among the children otherwise.
        // Below zero for a row that is no longer there. Only a container with rows pending is asked for one.
        private int SpotOf(VisualElement container, VisualElement row)
        {
            if (container is PortalStaging staging)
            {
                var rows = ChildListWrites.Synced(container, -1);
                return rows.Contains(row) ? staging.Placed + rows.ToLogical(rows.PhysicalIndexOf(row)) : -1;
            }
            return HasPending(container) ? ChildListWrites.AnchorsFor(_pass, container).PositionOf(row) : -1;
        }

        private int SpotOfSlot(VisualElement container, int slot)
        {
            if (container is PortalStaging) return slot;
            if (!HasPending(container)) return 0;
            var row = ChildListWrites.RowAt(container, slot);
            var spot = row == null ? -1 : ChildListWrites.AnchorsFor(_pass, container).PositionOf(row);
            return spot >= 0 ? spot : ChildListWrites.ChildCount(container);
        }

        private bool HasPending(VisualElement container) => _containers.Contains(container);
    }
}
