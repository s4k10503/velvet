#nullable enable
using System.Collections.Generic;

namespace Velvet
{
    // The container the children of a Portal or a WorldSpace are rendered into, whose slots are theirs alone, whatever
    // else their target holds. The target holds them among its own children and other Portals' (ChildListWrites.PortalOf),
    // in the order of their slots.
    //
    // Staged, it is their parent (StagedRows): from the render that mounts the Portal until ChildReconciler moves them to
    // the target, as the pass applies its writes or once it has (ReconcilerContext.PendingPortalMounts). The target cannot
    // take them in the walk: a layer's or a world-space panel's host is made from the panel the placeholder joins. The host
    // is handed no PortalContainer. ChildListWrites.ParentOf answers the placeholder for it.
    internal sealed class PortalContainer
    {
        internal PortalContainer(HostInstance placeholder, VNode? node, HostInstance target)
        {
            Placeholder = placeholder;
            Node = node;
            Target = target;
        }

        // For a mounted Portal whose rows go to another target: they are put there as they are rendered.
        internal static PortalContainer On(HostInstance placeholder, HostInstance destination)
            => new(placeholder, node: null, destination) { Destination = destination, Staged = false };

        // For the calls that take a container.
        internal HostInstance AsInstance() => new(this);

        // The instance that shows container's rows, which for a mounted Portal's is its target. A staged one answers itself.
        internal static HostInstance HostOf(HostInstance container)
            => container.Value is PortalContainer { Staged: false } portal ? portal.Destination : container;

        internal HostInstance Placeholder { get; }

        // The node the render last reached the placeholder with, while staged.
        internal VNode? Node { get; set; }

        // As HostConfig.FindPortalTarget answered in the render that mounted the Portal, and none where the host makes the
        // target.
        internal HostInstance Target { get; }

        // The target, once the host has opened it.
        internal HostInstance Destination { get; set; }

        internal bool Staged { get; set; } = true;

        // The rows still staged, in the order of their slots.
        internal List<HostInstance> Waiting { get; } = new();

        // The rows the target holds, in the order of their slots.
        internal List<HostInstance> Rows { get; } = new();

        // The other Portals whose rows stand in the same target (PortalTable).
        internal PortalContainer? PreviousOnTarget { get; set; }

        internal PortalContainer? NextOnTarget { get; set; }
    }
}
