namespace Velvet
{
    // React bails an element it is handed again, and skips a subtree it was handed again, only where no fiber in it
    // has work pending: its lanes and childLanes. ComponentFiber.PendingWorkBelow stands for childLanes here: an
    // identity skip reads it, and where it is set, whether the node can hold a fiber at all (MayHoldFiber). Below,
    // which a render calls before it reconciles, clears it once nothing marked is pending.
    internal static class FiberPendingWork
    {
        // Work of the fiber's own that a pass reaching it must render it for, beside IsDirty and RenderOwed: a reconcile
        // parked partway and a read still waiting.
        internal static bool HasOwn(ComponentFiber fiber)
            => fiber.Reconciler?.HasPendingWork == true
                || ComponentBoundarySearch.HasPendingAsyncSlot(fiber);

        internal static bool MayHoldFiber(VNode? node) => node switch
        {
            null or TextNode => false,
            ElementNode element => element.MayHoldFiber,
            _ => true,
        };

        // A mounted fiber with no render behind it has no output to skip to.
        internal static bool IsPendingItself(ComponentFiber fiber)
            => fiber.IsDirty || fiber.RenderOwed || (fiber.IsMounted && fiber.RenderCount == 0) || HasOwn(fiber);

        // Called wherever a fiber takes work of its own: IsDirty and RenderOwed on their writes, a
        // parked reconcile from Reconciler, a pending read from Hooks.Use, and a fiber appended under a new parent.
        // Stops at the first ancestor already marked, which holds because a marked fiber's ancestors are marked.
        internal static void MarkAncestors(ComponentFiber fiber)
        {
            for (var ancestor = fiber.Parent; ancestor is { PendingWorkBelow: false }; ancestor = ancestor.Parent)
            {
                ancestor.PendingWorkBelow = true;
            }
        }

        // Whether a fiber below root, root excluded, has work pending. Clears the marks it finds stale.
        internal static bool Below(ComponentFiber root)
        {
            if (!root.PendingWorkBelow) return false;
            for (var child = root.Child; child != null; child = child.Sibling)
            {
                if (PendingAtOrBelow(child)) return true;
            }
            root.PendingWorkBelow = false;
            return false;
        }

        // The Transition and DeferredValue lanes that the hidden fibers below root which have been shown hold and no render of
        // them in rendered took up. An update that waits for the async actions in flight is left to them, whose end asks
        // for this render.
        internal static FiberLaneSet TakeHiddenLanesBelow(ComponentFiber root, HiddenLanes rendered)
        {
            var held = default(FiberLaneSet);
            // What a hidden V.Activity below root holds is the hidden tier's.
            var hiddenBy = HiddenActivities.InnermostHiding(root);
            var node = root.PendingWorkBelow ? root.Child : null;
            while (node != null)
            {
                if (node.IsOffscreen && node.HasCommitted && ReferenceEquals(HiddenActivities.InnermostHiding(node), hiddenBy))
                {
                    var queued = node.LaneQueue;
                    if (queued.Contains(FiberUpdatePriority.DeferredValue) && !rendered.DeferredWork) held.Add(FiberUpdatePriority.DeferredValue);
                    if (queued.Contains(FiberUpdatePriority.Transition)
                        && (rendered.Transitions == 0 || node.QueuedTransitions().Last > rendered.Transitions))
                    {
                        if (FiberWorkLoop.TransitionsWaitForActions) FiberWorkLoop.LeaveTheTransitionToTheActions(node);
                        else held.Add(FiberUpdatePriority.Transition);
                    }
                }
                node = node.PendingWorkBelow && node.Child != null ? node.Child : NextOutside(node, root);
            }
            return held;
        }

        internal static void LeaveTheTransitionsBelowToTheActions(ComponentFiber root)
        {
            var hiddenBy = HiddenActivities.InnermostHiding(root);
            var node = root.PendingWorkBelow ? root.Child : null;
            while (node != null)
            {
                if (node.HasCommitted && ReferenceEquals(HiddenActivities.InnermostHiding(node), hiddenBy))
                {
                    FiberWorkLoop.LeaveTheTransitionToTheActions(node);
                }
                node = node.PendingWorkBelow && node.Child != null ? node.Child : NextOutside(node, root);
            }
        }

        // Descends only through marked fibers, so a clean subtree costs one read. When nothing is found, the marks
        // walked are stale and cleared.
        private static bool PendingAtOrBelow(ComponentFiber top)
        {
            if (IsPendingItself(top)) return true;
            if (!top.PendingWorkBelow) return false;
            if (FindPendingBelow(top)) return true;
            ClearMarks(top);
            return false;
        }

        private static bool FindPendingBelow(ComponentFiber top)
        {
            var node = top.Child;
            while (node != null)
            {
                if (IsPendingItself(node)) return true;
                if (node.PendingWorkBelow && node.Child != null)
                {
                    node = node.Child;
                    continue;
                }
                node = NextOutside(node, top);
            }
            return false;
        }

        private static void ClearMarks(ComponentFiber top)
        {
            top.PendingWorkBelow = false;
            var node = top.Child;
            while (node != null)
            {
                if (node.PendingWorkBelow)
                {
                    node.PendingWorkBelow = false;
                    if (node.Child != null)
                    {
                        node = node.Child;
                        continue;
                    }
                }
                node = NextOutside(node, top);
            }
        }

        // The next sibling of node or of its nearest ancestor below top, or null once the walk returns to top.
        private static ComponentFiber? NextOutside(ComponentFiber node, ComponentFiber top)
        {
            while (node.Sibling == null)
            {
                var parent = node.Parent;
                if (parent == null || ReferenceEquals(parent, top)) return null;
                node = parent;
            }
            return node.Sibling;
        }
    }
}
