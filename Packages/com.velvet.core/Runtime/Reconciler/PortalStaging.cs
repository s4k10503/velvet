#nullable enable
using UnityEngine.UIElements;

namespace Velvet
{
    // The container a render puts the children of a Portal or a WorldSpace it mounts into, until ChildReconciler moves
    // them to the target, as the pass applies its writes or once it has (ReconcilerContext.PendingPortalMounts). The target cannot take them in the walk: a
    // layer's or a world-space panel's host is made from the panel the placeholder joins, and a range on an element the
    // walk is still reconciling would shift the slots that walk addresses. It has no parent, so that a child joins one
    // panel, once; ChildListWrites.ParentOf answers the placeholder for it.
    internal sealed class PortalStaging : VisualElement
    {
        internal PortalStaging(VisualElement placeholder, VNode node, VisualElement? target)
        {
            Placeholder = placeholder;
            Node = node;
            Target = target;
        }

        internal VisualElement Placeholder { get; }

        // The node the render last reached the placeholder with.
        internal VNode Node { get; set; }

        // Null for a layer portal and a WorldSpace, whose host PlacePortalMounts makes or finds.
        internal VisualElement? Target { get; }

        // The target, once its host is made or found.
        internal VisualElement? Destination { get; set; }

        // The slot of Destination the first row took, once one has moved, and how many have.
        internal int? SlotStart { get; set; }
        internal int Placed { get; set; }
    }
}
