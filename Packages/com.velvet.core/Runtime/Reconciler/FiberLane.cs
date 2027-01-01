namespace Velvet
{
    // What the renders of a tree a Suspense hides took up beside the urgent updates, which the one that would show it takes
    // up too, as React adds a hidden tree's baseLanes to the lanes rendering it: the transitions' updates made up to
    // Transitions (HookUpdate.Order, 0 where no transition rendered it), and whether a deferred render did.
    internal readonly record struct HiddenLanes(int Transitions, bool DeferredWork)
    {
        internal HiddenLanes Joined(HiddenLanes other)
            => new(System.Math.Max(Transitions, other.Transitions), DeferredWork || other.DeferredWork);
    }

    // Lane priority + frame-budget math. Pure functions of FiberUpdatePriority
    // (and a fiber's pending lane queue): the highest pending lane, whether a lane flushes on the
    // immediate vs delayed tier, and the per-lane time-slice budget. The scheduling that consumes these
    // (enqueue / flush / continue) lives in FiberWorkLoop, keeping the work-loop driver
    // separate from this lane math.
    internal static class FiberLane
    {
        // Synchronous frame budget (milliseconds). 0 disables time-slicing: the reconcile runs to completion in
        // one pass. Used for the Urgent / Normal lanes (user-input-driven updates are never
        // interrupted), initial mount, and nested host reconciles.
        internal const double FrameBudgetMs = 0;

        // Frame budget (milliseconds) for time-sliced reconciliation on the Transition and DeferredValue lanes. Only
        // the fast path (a flat list of host leaves in ReconcileIndexed / ReconcileKeyed) honors a
        // non-zero budget and can pause/resume; a tree containing components / Providers / Fragments / Suspense
        // / Memo takes the general path, which is a single synchronous live-context walk (yielding mid-walk
        // would strand pushed Provider scopes) and ignores the budget. Layout effects are deferred until the
        // reconcile has no pending work (see FlushState / ContinueReconcile), so a
        // paused commit never runs UseLayoutEffect against a not-yet-attached UseRef.
        internal const double TimeSlicedBudgetMs = 5;

        // React's transitionLaneExpirationMs: a transition, or a deferred value, pending this long renders without time
        // slicing. Its priority does not change.
        internal const int TransitionExpirationMs = 5000;

        // Taken by the renders of the hidden tier (HiddenTierQueue), which take up every lane. It is queued on no fiber, so
        // FiberUpdatePriority leaves it out.
        internal const FiberUpdatePriority Hidden = (FiberUpdatePriority)4;

        // Whether a render of the lane is one of React's transition lanes.
        internal static bool IsOfATransition(FiberUpdatePriority lane)
            => lane is FiberUpdatePriority.Transition or FiberUpdatePriority.DeferredValue;

        // The lanes of React's transition lanes that a render of the lane commits the work of.
        internal static FiberLaneSet BackgroundLanesOf(FiberUpdatePriority lane)
        {
            var lanes = default(FiberLaneSet);
            if (lane is FiberUpdatePriority.Transition or Hidden) lanes.Add(FiberUpdatePriority.Transition);
            if (lane is FiberUpdatePriority.DeferredValue or Hidden) lanes.Add(FiberUpdatePriority.DeferredValue);
            return lanes;
        }

        internal static bool IsExpired(ComponentFiber fiber, FiberUpdatePriority lane)
        {
            var pendingSince = lane switch
            {
                FiberUpdatePriority.Transition => fiber.Lanes?.TransitionPendingSince,
                FiberUpdatePriority.DeferredValue => fiber.Lanes?.DeferredPendingSince,
                FiberUpdatePriority.Urgent or FiberUpdatePriority.Normal or Hidden => null,
                _ => throw new System.ArgumentOutOfRangeException(nameof(lane), lane, null),
            };
            return fiber.Reconciler is { } reconciler && HasExpired(reconciler.Context.HostScheduler, pendingSince);
        }

        // since: the host's time the work has been pending from, null for none.
        internal static bool HasExpired(IHostScheduler host, double? since) => host.Now - since >= TransitionExpirationMs;

        // The highest-priority pending lane on the fiber (lowest enum value wins); DeferredValue when the
        // lane queue is empty. Shared by ScheduleRerender's escalation check.
        internal static FiberUpdatePriority GetHighestPendingPriority(ComponentFiber fiber)
        {
            if (fiber.LaneQueue.Count == 0)
            {
                return FiberUpdatePriority.DeferredValue;
            }
            return fiber.LaneQueue.Min;
        }

        // Whether priority flushes on the next-frame (immediate) tier rather than the
        // delayed tier. Urgent and Normal flush on the immediate tier; Transition and DeferredValue on the delayed tier,
        // behind them. Single source of truth for tier membership, shared by the
        // already-dirty escalation in ScheduleRerender and the routing in ScheduleFlush.
        internal static bool SchedulesOnImmediateTier(FiberUpdatePriority priority)
            => priority is FiberUpdatePriority.Urgent or FiberUpdatePriority.Normal;

        // Whether a render of renderLane folds in a state update written on updateLane. React renders its sync,
        // input-continuous and default lanes together (SyncUpdateLanes), which are Urgent and Normal here, so
        // only a Transition update waits for a Transition render. A deferred value's render is no transition's and a
        // transition's no deferred value's, as React gives the two lanes of their own.
        internal static bool Renders(FiberUpdatePriority renderLane, FiberUpdatePriority updateLane)
            => updateLane < FiberUpdatePriority.Transition || renderLane == updateLane || renderLane == Hidden;

        internal static FiberLaneSet RenderedBy(FiberUpdatePriority renderLane)
        {
            var rendered = default(FiberLaneSet);
            for (var lane = FiberUpdatePriority.Urgent; lane <= FiberUpdatePriority.DeferredValue; lane++)
            {
                if (Renders(renderLane, lane)) rendered.Add(lane);
            }
            return rendered;
        }

        // Frame budget for a flush of priority. Transition and DeferredValue slice against timeSlicedBudgetMs so a
        // large flat-list diff can pause/resume across frames; Urgent and Normal run synchronously
        // (user-input-driven updates are never interrupted). Only the reconciler fast path acts on
        // a non-zero budget — see TimeSlicedBudgetMs.
        internal static double BudgetForLane(FiberUpdatePriority priority, double timeSlicedBudgetMs)
            => priority >= FiberUpdatePriority.Transition
                ? timeSlicedBudgetMs
                : FrameBudgetMs;
    }
}
