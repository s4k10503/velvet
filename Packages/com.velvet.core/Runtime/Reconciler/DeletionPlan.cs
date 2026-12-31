using System.Collections.Generic;

namespace Velvet
{
    // What a container's deletion decided when its walk reached it, kept for the removals that follow: the take-downs in
    // the order the walk reached them (DeletionCommit.Execute runs them), and for each root the fibers mounted under it
    // and the occupant its removal hands to the pool, where its type is one the pool takes (FiberElementCleaner.ReturnToPool).
    // A removal takes its root's entry, which is how it knows the walk has been over the row already. A Portal the
    // deletion detached from the model where it decided (DeletionCommit.DetachPortals) is kept the same way, until the
    // cleanup of its placeholder takes it.
    internal sealed class DeletionPlan
    {
        // A plan per deletion on the stack, so a cleanup that commits another deletion takes a plan of its own.
        private static readonly Stack<DeletionPlan> s_pool = new();

        internal readonly List<PreOrderTeardown.Step> Steps = new();
        internal readonly Dictionary<HostInstance, PlannedRoot> Roots = new();
        internal readonly Dictionary<HostInstance, DetachedPortal> Portals = new();

        // The rows of those Portals cleaned up ahead of the cleanup of their placeholder (DeletionCommit.Leave).
        internal readonly HashSet<HostInstance> CleanedRows = new();

        // The Portal's target and the rows it held there, from the first to the last.
        internal readonly struct DetachedPortal
        {
            internal readonly HostInstance Target;
            internal readonly List<HostInstance> Rows;

            internal DetachedPortal(HostInstance target, List<HostInstance> rows)
            {
                Target = target;
                Rows = rows;
            }
        }

        internal readonly struct PlannedRoot
        {
            internal readonly List<ComponentFiber>? Mounted;
            internal readonly HostInstance Poolable;

            internal PlannedRoot(List<ComponentFiber>? mounted, HostInstance poolable)
            {
                Mounted = mounted;
                Poolable = poolable;
            }
        }

        internal HostInstance PoolableOf(HostInstance root) => Roots.TryGetValue(root, out var planned) ? planned.Poolable : default;

        // A removal takes its root's entry: the walk is not repeated for a root a plan holds, and a root taken is gone.
        internal PlannedRoot? Take(HostInstance root) => Roots.Remove(root, out var planned) ? planned : null;

        internal DetachedPortal? TakePortal(HostInstance placeholder)
            => Portals.Remove(placeholder, out var detached) ? detached : null;

        // Whether a Portal the deletion detached has its rows inside root, which the cleanup of its placeholder hands to
        // the pools.
        internal bool EmptiesAPortalBelow(HostInstance root)
        {
            foreach (var portal in Portals.Values)
            {
                for (HostInstance at = portal.Target; !at.IsNone; at = ChildListWrites.ParentOf(at.Element()).AsInstance())
                {
                    if (at == root) return true;
                }
            }
            return false;
        }

        internal static DeletionPlan Rent() => s_pool.Count > 0 ? s_pool.Pop() : new DeletionPlan();

        internal void Release()
        {
            PreOrderTeardown.ClearAndTrim(Steps);
            PreOrderTeardown.ClearAndTrim(Roots);
            PreOrderTeardown.ClearAndTrim(Portals);
            PreOrderTeardown.ClearAndTrim(CleanedRows);
            s_pool.Push(this);
        }
    }
}
