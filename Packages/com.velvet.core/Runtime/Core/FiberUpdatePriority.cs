namespace Velvet
{
    /// <summary>
    /// Lane priority for a scheduled re-render. The lane is chosen from the scheduling context, not passed
    /// as an argument. A <c>UseDeferredValue</c> derivation asks for the DeferredValue lane directly, and a
    /// <c>StartTransition</c> call asks for the Urgent lane directly for the render that shows its
    /// <c>isPending</c>. A hook-driven state update is classified from its context, tested in this order:
    /// the Transition lane while a <c>StartTransition</c> callback is running and has not yet suspended, short of
    /// the callbacks of a commit or passive effect flush it runs that the migration guide's <c>useTransition</c>
    /// row names; failing that, the Urgent lane while a discrete event handler runs; failing that, the Normal
    /// lane.
    /// Lower numeric values indicate higher priority; a fiber's lane queue drains lowest-value-first. While a
    /// time-sliced transition render is parked, queued Normal work waits for it to complete, unless sync or
    /// Urgent work is queued, which takes it along.
    /// </summary>
    public enum FiberUpdatePriority
    {
        /// <summary>
        /// Highest priority. Drains ahead of every other lane within a fiber's lane queue. Belongs to
        /// <c>FiberBatchScheduler</c>'s Immediate tier (drained by <c>DrainImmediate</c> / registered via
        /// <c>ScheduleImmediate</c>), alongside <see cref="Normal"/>.
        /// </summary>
        Urgent = 0,
        /// <summary>
        /// Default priority for state updates that are not part of a transition. Belongs to
        /// <c>FiberBatchScheduler</c>'s Immediate tier (drained by <c>DrainImmediate</c> / registered via
        /// <c>ScheduleImmediate</c>).
        /// </summary>
        Normal = 1,
        /// <summary>
        /// Taken by the updates a <c>StartTransition</c> callback schedules before it first
        /// suspends, short of those the migration guide's <c>useTransition</c> row leaves unmarked.
        /// Its flush runs in a later panel scheduler pass than the request that queued it, within the bound
        /// <c>FiberBatchScheduler.ScheduleDelayed</c> describes, behind any higher-priority lanes still queued,
        /// which commit first. A transition pending for five seconds expires: its render is no longer time-sliced.
        /// Belongs to <c>FiberBatchScheduler</c>'s Delayed tier (enrolled through <c>ScheduleDelayed</c>, which
        /// registers the drains that commit it).
        /// </summary>
        Transition = 2,
        /// <summary>
        /// Lowest priority. Taken by the render that commits a value <c>UseDeferredValue</c> put off, which runs
        /// apart from the updates of transitions and behind those that can render. Scheduled, time-sliced and
        /// expired as <see cref="Transition"/> is.
        /// </summary>
        DeferredValue = 3,
    }
}
