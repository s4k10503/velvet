#nullable enable
using System.Collections.Generic;

namespace Velvet
{
    // What a V.Activity that is hidden keeps hidden: its own component and every component below it.
    internal static class HiddenActivities
    {
        internal static bool Hide(ComponentFiber? fiber) => InnermostHiding(fiber) != null;

        internal static ComponentFiber? InnermostHiding(ComponentFiber? fiber)
        {
            if (fiber?.Reconciler?.Context is not { MayHideAnActivity: true }) return null;
            for (var at = fiber; at != null; at = at.Parent)
            {
                if (at.ActivityHidden) return at;
            }
            return null;
        }

        // Of those below within, or of all of them where within is null.
        internal static ComponentFiber? OutermostHiding(ComponentFiber fiber, ComponentFiber? within)
        {
            ComponentFiber? outermost = null;
            for (var at = InnermostHiding(fiber); at != null && !ReferenceEquals(at, within); at = InnermostHiding(at.Parent))
            {
                outermost = at;
            }
            return outermost;
        }

        // Parents first, as React's passive disconnect of a hidden tree runs.
        internal static List<ComponentFiber> AtOrBelow(ComponentFiber activity)
        {
            var found = new List<ComponentFiber> { activity };
            var next = new Stack<ComponentFiber>();
            if (activity.Child != null) next.Push(activity.Child);
            while (next.Count > 0)
            {
                var fiber = next.Pop();
                found.Add(fiber);
                if (fiber.Sibling != null) next.Push(fiber.Sibling);
                if (fiber.Child != null) next.Push(fiber.Child);
            }
            return found;
        }
    }
}
