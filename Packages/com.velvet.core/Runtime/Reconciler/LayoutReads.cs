#nullable enable
using System;

namespace Velvet
{
    // Where the core asks the host for a layout its user code can read, and whom a failure of the host's own computation
    // belongs to.
    internal static class LayoutReads
    {
        internal static bool Any(ComponentFiber fiber)
        {
            if (fiber.PendingLayoutEffects is { Count: > 0 }) return true;
            var slots = fiber.ImperativeHandleSlots;
            if (slots == null) return false;
            for (var i = 0; i < slots.Count; i++)
            {
                if (slots[i].NextFactory != null && slots[i].NextNeedsRecompute) return true;
            }
            return false;
        }

        // Ahead of the fiber's own layout effects and handles, whose error starts above it as an effect's does
        // (ComponentBoundarySearch.PropagateException).
        internal static void Prepare(ReconcilerContext ctx, ComponentFiber fiber)
        {
            try
            {
                ctx.HostConfig.PrepareLayoutRead(fiber.MountPoint);
            }
            catch (Exception exception)
            {
                ComponentBoundarySearch.PropagateException(fiber, exception);
            }
        }

        // Ahead of a callback ref on instance, rendered by owner, which ReconcilerContext.ContainUserCallbackFailure gives
        // a failing callback.
        internal static void Prepare(ReconcilerContext ctx, HostInstance instance, ComponentFiber? owner)
        {
            try
            {
                ctx.HostConfig.PrepareLayoutRead(instance);
            }
            catch (Exception exception)
            {
                ReconcilerContext.ContainUserCallbackFailure(owner, exception);
            }
        }
    }
}
