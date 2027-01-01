#nullable enable
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // What FiberZLayerCoordinator last arranged a parent's children into: whether its positioned children paint in the
    // band after its unpositioned ones, and whether its layout list holds a relocated child's box at another child's
    // index.
    internal sealed class ZLayerHostRecord
    {
        private bool _swapped;

        public bool Lifted;

        public bool Swapped
        {
            get => _swapped;
            set
            {
                if (_swapped && !value) ChildListWrites.KeepForDiscard(this, static record => () => record._swapped = true);
                _swapped = value;
            }
        }
    }

    // Per-relocated-element bookkeeping: the placeholder standing in its declared slot, the parent both share, and
    // the z (null for auto) and flex order it was last arranged at. Keyed by the REAL element in
    // ZLayerState.ZLayerMembers; the reverse index (placeholder -> real) is OccupantState.ZLayerPlaceholders.
    internal readonly record struct ZLayerMember(
        VisualElement Placeholder, VisualElement StackingParent, int? Z, int Order);

    // The z (null for auto) and flex order an element's classes give it, recorded for an element whose classes name
    // either or a position (FiberZLayerCoordinator.Record).
    internal readonly record struct StackingFacts(int? Z, int Order);

    internal readonly struct QueuedSettle
    {
        internal QueuedSettle(VisualElement real, FiberNodePatcher? patcher, string[]? declared, bool anchored, int serial,
            VisualElement? classElement = null)
        {
            Real = real;
            ClassElement = classElement;
            Patcher = patcher;
            Declared = declared;
            Anchored = anchored;
            Serial = serial;
        }

        internal VisualElement Real { get; }
        // The element whose classes Declared names where it is not Real: the Motion or element inside the wrapper
        // Real is.
        internal VisualElement? ClassElement { get; }
        internal FiberNodePatcher? Patcher { get; }
        internal string[]? Declared { get; }
        internal bool Anchored { get; }
        internal int Serial { get; }
    }

    internal sealed class ZLayerState
    {
        // The parents FiberZLayerCoordinator has relocated children of, with how it last arranged them. An entry is
        // dropped once the parent holds no relocated child.
        public ElementSideTable<ZLayerHostRecord> ZLayerHosts { get; } = new();

        // The elements whose class list FiberZLayerCoordinator.TryClassify last classified, keyed by the element
        // carrying the classes, so a z a custom property supplies can stack one that its patch left unstacked.
        internal ConditionalWeakTable<VisualElement, object> ZLayerCandidates { get; } = new();

        // The exiting children a PopLayout presence pinned out of flow, keyed by the ghost element, which paint as
        // positioned children for as long as they exit (FiberZLayerCoordinator.PinnedGhostZ). An entry is taken when
        // the exit is cancelled or the ghost is removed. A pure side-table: an exit's completion removes the ghost
        // without unpinning it.
        internal ElementSideTable<object> PinnedGhosts { get; } = new();

        // Real element -> its relocation bookkeeping.
        public ElementSideTable<ZLayerMember> ZLayerMembers { get; } = new();

        // Slot element -> the z, flex order and position its classes give it, for an element whose classes name
        // any of them.
        public ElementSideTable<StackingFacts> StackingFacts { get; } = new();

        // The elements a pass patched whose stacking FiberZLayerCoordinator.SettlePatched decides once the pass's
        // recorded writes have applied, from the facts held for each then.
        internal List<QueuedSettle> PendingSettles { get; } = new();

        // The elements given stacking facts or pinned since FiberZLayerCoordinator.ResortLayers last recorded the
        // parent each stands in (StackingParents).
        public ElementSideTable<bool> StackingArrivals { get; } = new();

        // The parents FiberZLayerCoordinator.Arrange looks through for a child with stacking facts or a pin: every
        // parent such a child's slot stands in is here by the time the parent is arranged, and a parent leaves when
        // a look finds none.
        public ElementSideTable<bool> StackingParents { get; } = new();

        // Retired placeholders and anchors still standing in their parent, removed by
        // FiberZLayerCoordinator.DrainTeardowns once no diff can be holding a physical index into that parent.
        public HashSet<VisualElement> PendingZLayerRemovals { get; } = new();

        // Parents whose children a pass reconciled or whose stacking facts changed; drained by
        // FiberZLayerCoordinator.ResortLayers at the end of each top-level pass.
        public HashSet<VisualElement> PendingZLayerResorts { get; } = new();

        // FiberZLayerCoordinator.ResortLayers' working copy of PendingZLayerResorts, kept so a drain allocates nothing.
        internal List<VisualElement> ZLayerArrangeQueue { get; } = new();

        internal void Enroll(ElementSideTables pure)
        {
            pure.Enroll(ZLayerHosts);
            pure.Enroll(ZLayerMembers);
            pure.Enroll(StackingFacts);
            pure.Enroll(StackingArrivals);
            pure.Enroll(StackingParents);
            pure.Enroll(PinnedGhosts);
        }
    }
}
