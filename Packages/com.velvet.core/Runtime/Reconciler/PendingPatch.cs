#nullable enable
using UnityEngine.UIElements;

namespace Velvet
{
    // What one half of a node's patch needs to write the element once the pass applies its recorded ops: the patcher
    // that commits it, the nodes the diff ran between, and the cleanup count when it was recorded, which an op reads to
    // tell the element was cleaned since. A tail carries what CommitTail reads instead of the nodes: the class arrays and
    // the clip verdict of the post-children passes, the layout id and timing of the layoutId driver's call, or neither
    // for the structural variants of a container's rows. Kept in
    // ChildListWrites' list beside the op it belongs to, so recording one allocates nothing.
    internal readonly struct PendingPatch
    {
        internal PendingPatch(FiberNodePatcher patcher, VisualElement element, VNode? oldNode, VNode? newNode, int serial)
        {
            Patcher = patcher;
            Element = element;
            OldNode = oldNode;
            NewNode = newNode;
            Serial = serial;
            OldClasses = null;
            NewClasses = null;
            // MUTANT_SURVIVES(equivalent, literal): only a tail reads the clip verdict, and a tail is built by the other constructors.
            ClipActive = false;
            LayoutId = null;
            Timing = default;
            Motion = default;
        }

        internal PendingPatch(FiberNodePatcher patcher, VisualElement element, VNode? oldNode, VNode? newNode, int serial,
            FiberNodePatcher.MotionSelfPatch motion)
            : this(patcher, element, oldNode, newNode, serial)
        {
            Motion = motion;
        }

        internal PendingPatch(FiberNodePatcher patcher, VisualElement element, string[] oldClasses, string[] newClasses,
            bool clipActive, int serial)
        {
            Patcher = patcher;
            Element = element;
            OldNode = null;
            NewNode = null;
            Serial = serial;
            OldClasses = oldClasses;
            NewClasses = newClasses;
            ClipActive = clipActive;
            LayoutId = null;
            Timing = default;
            Motion = default;
        }

        // A tail that re-derives the structural variants of element's rows.
        internal PendingPatch(FiberNodePatcher patcher, VisualElement element, int serial)
            : this(patcher, element, (VNode?)null, null, serial)
        {
        }

        internal PendingPatch(FiberNodePatcher patcher, VisualElement element, string layoutId, LayoutIdTiming timing, int serial)
        {
            Patcher = patcher;
            Element = element;
            OldNode = null;
            NewNode = null;
            Serial = serial;
            OldClasses = null;
            NewClasses = null;
            // MUTANT_SURVIVES(equivalent, literal): CommitTail returns in its LayoutId branch, ahead of the one read of the
            // clip verdict.
            ClipActive = false;
            LayoutId = layoutId;
            Timing = timing;
            Motion = default;
        }

        internal FiberNodePatcher Patcher { get; }
        internal VisualElement Element { get; }
        internal VNode? OldNode { get; }
        internal VNode? NewNode { get; }
        internal int Serial { get; }
        internal string[]? OldClasses { get; }
        internal string[]? NewClasses { get; }
        internal bool ClipActive { get; }
        internal string? LayoutId { get; }
        internal LayoutIdTiming Timing { get; }
        // The Motion half's recorded state, carried only by a Motion patch's two ops: the sync class arrays its
        // first half diffs and the play its second half starts, which neither node carries.
        internal FiberNodePatcher.MotionSelfPatch Motion { get; }

        internal void Commit(ReconcilePass.OpKind kind)
        {
            if (kind == ReconcilePass.OpKind.PatchPre) Patcher.CommitPre(this);
            else if (kind == ReconcilePass.OpKind.PatchPost) Patcher.CommitPost(this);
            else Patcher.CommitTail(this);
        }
    }
}
