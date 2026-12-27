#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // What a pass takes down at a turn: a deletion (DeletionCommit), a row a flat child list removes, or a row a
    // VirtualList lets go.
    internal readonly struct TurnTeardown
    {
        private readonly DeletionCommit? _deletion;
        private readonly FiberElementCleaner? _cleaner;
        private readonly VisualElement? _row;
        // The occupant the removal of a flat list's row hands to its pool, null for a VirtualList's row, and the plan of
        // the deletion that took the row down ahead of its removal, where one did.
        private readonly VisualElement? _poolable;
        private readonly DeletionPlan? _plan;

        internal TurnTeardown(DeletionCommit deletion) : this() => _deletion = deletion;

        internal TurnTeardown(FiberElementCleaner cleaner, VisualElement row) : this() => (_cleaner, _row) = (cleaner, row);

        internal TurnTeardown(FiberElementCleaner cleaner, VisualElement row, VisualElement poolable, DeletionPlan? plan)
            : this(cleaner, row)
            => (_poolable, _plan) = (poolable, plan);

        internal void Run()
        {
            if (_deletion != null) _deletion.Teardown();
            else if (_poolable != null) _cleaner!.TearDownRemovedRow(_row!, _poolable, _plan);
            else _cleaner!.TearDownListRow(_row!);
        }
    }

    // Where a fiber's turn, a construct's, a VirtualList's, or a container's own begins among a pass's recorded ops: the op that carries
    // it applies the teardowns attached to it, in the order they were attached (ChildListWrites.RecordTeardown), so a
    // deletion runs at its owner's turn without any index into the ops being held. A pass rents them as it records
    // them and takes them all back where it ends (ReconcilePass.ReleaseAnchors).
    internal sealed class TurnAnchor
    {
        internal readonly List<TurnTeardown> Teardowns = new();

        // The position of this turn's begin among the pass's recorded ops, which orders the turns of one pass
        // outer before inner (ChildListWrites.RecordTurnBegin stamps it as the begin is recorded).
        internal int BeginIndex = int.MaxValue;

        // For an op's Ahead: the container whose rows the teardowns take, and what runs behind them ahead of the same op.
        internal UnityEngine.UIElements.VisualElement? Container;
        internal TurnAnchor? Next;
        // The unit around that container.
        internal PlacementUnit? Unit;

        internal void Reset()
        {
            Teardowns.Clear();
            Container = null;
            Next = null;
            Unit = null;
            BeginIndex = int.MaxValue;
        }
    }

    // A fiber, or a construct of its tree, within one container's walk: the construct is named by the position its
    // nodes were walked at (FiberKeying.WalkPosition.SlotPath), which restarts at the walk's root for each container,
    // so the key means something only beside the walk that recorded it. Turn is zero for the fiber itself.
    internal readonly struct TurnKey : IEquatable<TurnKey>
    {
        internal readonly ComponentFiber? Fiber;
        internal readonly long Turn;

        internal TurnKey(ComponentFiber? fiber, long turn)
        {
            Fiber = fiber;
            Turn = turn;
        }

        public bool Equals(TurnKey other) => ReferenceEquals(Fiber, other.Fiber) && Turn == other.Turn;

        public override int GetHashCode()
            => (Fiber == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Fiber)) * 31 + Turn.GetHashCode();
    }
}
