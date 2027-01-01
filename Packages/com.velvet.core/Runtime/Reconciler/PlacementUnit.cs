#nullable enable
using UnityEngine.UIElements;

namespace Velvet
{
    // What React's commit puts into a container with one placement, as the walk that expanded it stood: a component, or a
    // Fragment, a Provider or a Suspense with what it holds. One the pass mounts or moves goes in whole, behind the turns of
    // everything inside it. With Portal set, not a placement but where a Portal's children begin. A pass rents them as it
    // records and takes them all back where it ends (ReconcilePass.ReleaseAnchors).
    internal sealed class PlacementUnit
    {
        internal PlacementUnit? Outer;
        // The one the same walk opened ahead of this one.
        internal PlacementUnit? Earlier;
        internal HostInstance Container;
        // The component, or the one whose output a construct is part of.
        internal ComponentFiber? Fiber;
        // The row the walk reached last ahead of the unit; null where it had reached none.
        internal HostInstance Behind;
        internal bool IsNew;
        // Written where the walk places its rows (ChildElementPlacement).
        internal bool IsMoved;
        internal HostInstance Portal;
        // Whether Fiber rendered on its own, in no walk of its container, which leaves what stands around it to be found
        // once every walk of the wave has run (TurnPlacements.Plan). No unit of its own.
        internal bool IsRun;
        internal bool IsConstruct;
        // Among the rows the walk emitted.
        internal int FirstRow;
        internal int Rows;
        // Among the rows of the container's old side; -1 where the walk does not know it.
        internal int OldFirstRow = -1;
        // Among the components and constructs of the container's old side, each ahead of what it holds; -1 as above.
        internal int OldOrder = -1;

        internal void Reset()
        {
            Outer = null;
            Earlier = null;
            Container = default;
            Fiber = null;
            Behind = default;
            IsNew = false;
            IsMoved = false;
            Portal = default;
            IsRun = false;
            IsConstruct = false;
            FirstRow = 0;
            Rows = 0;
            OldFirstRow = -1;
            OldOrder = -1;
        }
    }
}
