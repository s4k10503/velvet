#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // What a pass takes down at a turn: a deletion (DeletionCommit), or a row a VirtualList lets go.
    internal interface ITurnTeardown
    {
        void Teardown();
    }

    // Where a fiber's turn, a construct's, a VirtualList's, or a container's own begins among a pass's recorded ops: the op that carries
    // it applies the teardowns attached to it, in the order they were attached (ChildListWrites.RecordTeardown), so a
    // deletion runs at its owner's turn without any index into the ops being held. A pass rents them as it records
    // them and takes them all back where it ends (ReconcilePass.ReleaseAnchors).
    internal sealed class TurnAnchor
    {
        internal readonly List<ITurnTeardown> Teardowns = new();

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
