#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // What host code alone reads for one mounted tree, a section to each feature.
    internal sealed class UIToolkitHostContext
    {
        internal DragAndDropState DragAndDrop { get; } = new();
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
