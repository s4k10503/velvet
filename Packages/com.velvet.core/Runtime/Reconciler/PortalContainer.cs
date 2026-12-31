#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The container the children of a Portal or a WorldSpace are rendered into, whose slots are theirs alone, whatever
    // else their target holds. The target holds them among its own children and other Portals' (ChildListWrites.PortalOf),
    // in the order of their slots.
    //
    // Staged, it is their parent: from the render that mounts the Portal until ChildReconciler moves them to the target, as
    // the pass applies its writes or once it has (ReconcilerContext.PendingPortalMounts). The target cannot take them in the
    // walk: a layer's or a world-space panel's host is made from the panel the placeholder joins. It has no parent of its
    // own, so that a child joins one panel, once; ChildListWrites.ParentOf answers the placeholder for it.
    internal sealed class PortalContainer : VisualElement
    {
        internal PortalContainer(VisualElement placeholder, VNode? node, VisualElement? target)
        {
            Placeholder = placeholder;
            Node = node;
            Target = target;
        }

        // For a mounted Portal whose rows go to another target: they are put there as they are rendered.
        internal static PortalContainer On(VisualElement placeholder, VisualElement destination)
            => new(placeholder, node: null, destination) { Destination = destination, Staged = false };

        internal VisualElement Placeholder { get; }

        // The node the render last reached the placeholder with, while staged.
        internal VNode? Node { get; set; }

        // Null for a layer portal and a WorldSpace, whose host PlacePortalMounts makes or finds.
        internal VisualElement? Target { get; }

        // The target, once its host is made or found.
        internal VisualElement? Destination { get; set; }

        internal bool Staged { get; set; } = true;

        // The rows the target holds, in the order of their slots.
        internal List<VisualElement> Rows { get; } = new();

        // The other Portals whose rows stand in the same target (PortalTable).
        internal PortalContainer? PreviousOnTarget { get; set; }

        internal PortalContainer? NextOnTarget { get; set; }
    }
}
