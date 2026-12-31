#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // What host code alone reads for one mounted tree, a section to each feature.
    internal sealed class UIToolkitHostContext
    {
        internal DragAndDropState DragAndDrop { get; } = new();
        internal StylingState Styling { get; } = new();
    }

    internal sealed class StylingState
    {
        // Each element's own parsed text-transform, text-decoration, whitespace and leading
        // (StyleTextEffectResolver), which the cascade reads.
        public ElementSideTable<TextEffect> TextEffects { get; } = new();

        // Two of the three per-child claim tables, the third being ReconcilerContext.ChildVariantOwners —
        // StyleChildOwnership owns why they exist and why they are split by property domain rather than by
        // manipulator. Each is enrolled because its value is a claim marker: the manipulators' own lifetimes are
        // held elsewhere, so dropping the entry is the whole of a claim's teardown.
        //
        // The child's own box — the margins StyleGapManipulator writes, and the width plus four margins
        // StyleGridManipulator writes. Shared by those two because a grid container and a gap container
        // write the same margin slots on whichever child they hold.
        public ElementSideTable<Manipulator> ChildBoxOwners { get; } = new();

        // The divider border StyleDivideManipulator writes on a child, along with the dashed-stroke paint
        // binding that rides on the same edge.
        public ElementSideTable<Manipulator> ChildDividerOwners { get; } = new();

        // The RelationalSourceSets hooking each relational source element (see RelationalSourceSet).
        public Dictionary<VisualElement, List<RelationalSourceSet>> RelationalVariantSources { get; } = new();

        // Elements this context put children into, or may have changed a pointer-events utility under, since the
        // pointer-events scopes were last walked: the element each top-level pass reconciled into, each Portal
        // target a mount or patch reconciled into, and the mount target and Portal targets a request outside a pass
        // names (PointerEventsScope.NoteReconciledInto). Every walk (PointerEventsScope.WalkAll) empties it.
        public HashSet<VisualElement> PointerEventsAnchors { get; } = new();

        internal void Enroll(ElementSideTables pure)
        {
            pure.Enroll(TextEffects);
            pure.Enroll(ChildBoxOwners);
            pure.Enroll(ChildDividerOwners);
        }
    }

    internal sealed class DragAndDropState
    {
        // Drag-and-drop registries (V.DndContext / V.Draggable / V.Droppable / V.DragOverlay), keyed by
        // the carrying element. None are pure side-tables: the draggable binding owns a registered
        // pointer-down armer, the overlay owns forced inline picking/position state, and all four are
        // torn down explicitly by FiberElementCleaner and swept by Release.
        public Dictionary<VisualElement, DndScopeBinding> DndScopeBindings { get; } = new();
        public Dictionary<VisualElement, DndDraggableBinding> DraggableBindings { get; } = new();
        public Dictionary<VisualElement, DndDroppableBinding> DroppableBindings { get; } = new();
        // Next DndDroppableBinding.Order; only ever increases.
        public long NextDroppableOrder;
        public Dictionary<VisualElement, DndOverlayBinding> DragOverlayBindings { get; } = new();
        // Elements carrying FiberElementProps.NoDrag. A side-table only: nothing is written to the element.
        public HashSet<VisualElement> NoDragElements { get; } = new();

        internal void Release(ReconcilerContext ctx)
        {
            foreach (var (element, binding) in DraggableBindings)
            {
                DndDraggableDriver.Detach(element, binding, ctx);
            }
            DraggableBindings.Clear();
            foreach (var (element, _) in DragOverlayBindings)
            {
                DndOverlayDriver.Detach(element, ctx);
            }
            DragOverlayBindings.Clear();
            DndScopeBindings.Clear();
            DroppableBindings.Clear();
            // MUTANT_SURVIVES(equivalent, line removed): the set is read only by DndActiveDrag.Offer and the walk
            // it calls, reached only from a draggable's sensor offers; the loop above detaches every offer still registered, and
            // Reconcile returns on the context marked disposed at the top of Dispose, so none attaches
            // again. The clear only drops references to elements the unmount cleaner did not reach.
            NoDragElements.Clear();
        }
    }
}
