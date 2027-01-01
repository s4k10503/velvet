using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

namespace Velvet
{
    // The work-loop + lane scheduling driver for Velvet function components.
    // Owns re-render-request intake (from hooks / contexts / transitions), lane-priority
    // classification + queue enrollment, the flush / continue driver loop that turns pending
    // lanes into RenderAndReconcile passes, and the
    // discrete-event Urgent gate. The render core (RenderAndReconcile) lives in FiberRenderer, with
    // hook-slot commit in FiberHookCommit; this class drives it.
    internal static class FiberWorkLoop
    {
        // Set while a discrete user-input event handler (click, change, pointer down/up, key down/up, focus/blur)
        // is executing. A hook-triggered render requested during a discrete event takes the Urgent lane and the
        // originating context's immediate batch is flushed synchronously when the handler returns, so the
        // UI updates before the next frame. Process-global because Unity dispatches one input event at a time on the main
        // thread; FiberEventBindingManager brackets each discrete handler to set and clear it.
        // An update the handler makes on another root outside a transition takes the sync lane too, as React gives it,
        // and renders where the handler's flush ends (FiberExecutionContext's release).
        internal static bool IsInDiscreteEvent
        {
            get => s_isInDiscreteEvent;
            set
            {
                s_isInDiscreteEvent = value;
                // A handler bracketed by FiberDiscreteEventScope has drained the queue already; one that sets
                // the flag itself would otherwise leave what it deferred to the next discrete event.
                ScheduleDeferredAwaitContinuations();
            }
        }

        private static bool s_isInDiscreteEvent;

        // The transition calls whose callback is running synchronously right now, less those the commit or passive
        // flush running inside them has set aside (SetTransitionsAside). A Transition-lane enrolment
        // made while these are open is credited to each of them that still owns its slot (see
        // MarkTransitionWorkQueued), so a nested or joined call credits the calls it sits inside as well.
        // Ambient rather than per-fiber, because the fiber owning the state a callback writes need not be the
        // one the transition was started on — a setter received as a prop is the case the per-fiber form
        // missed.
        // Nothing re-opens the scope for an async action's continuation: inferring one from the fiber's
        // in-flight transitions instead gave the Transition lane to unrelated writes in that window.
        // Unsynchronised, so it holds only while one caller pushes and pops at a time.
        private static List<HookTransitionSlot> OpenTransitionScopes = new();

        // Raised by a layout commit of any root (ReconcilerContext.SetCommitDepths) and by the mutation-phase
        // callbacks run through RunAsMutationOrLayoutWork. React runs both phases at the discrete event priority
        // with no transition current, so an update made inside them takes the sync lane whichever root it targets
        // (FiberBatchScheduler.ScheduleImmediate), unless a StartTransition called inside them makes it a
        // transition's.
        private static int s_mutationOrLayoutDepth;

        // Raised by that mutation or layout work, by a passive drain (FiberEffects.DrainPassiveEffects) and by a
        // deleted component's passive cleanups (FiberEffects.RunStagedDeletion), the last two giving no sync lane:
        // React clears the current transition for its passive flush as for its commit.
        private static int s_transitionsSetAsideDepth;

        // Swapped with OpenTransitionScopes where the outermost of that work begins and again where it ends, which
        // sets the scopes open around that work aside for its span. A scope opened inside the work closes before the
        // work ends, so the list swapped out at the end is empty. The swap leaves AwaitContinuationGate.OpenScopes
        // alone (TransitionCallbacksRunning).
        private static List<HookTransitionSlot> s_scopesSetAside = new();

        // What RunInTransitionScope sets AwaitContinuationGate.OpenScopes to. The scopes set aside are callbacks still
        // running, so a scope that opens and closes inside the work must not let an await of a completed VelvetTask
        // later in one of them continue inline.
        private static int TransitionCallbacksRunning => OpenTransitionScopes.Count + s_scopesSetAside.Count;

        internal static bool IsInMutationOrLayoutWork => s_mutationOrLayoutDepth > 0;

        // An enter left without its exit would give later updates the sync lane, so where code runs between the
        // two the exit is in a finally.
        internal static void EnterMutationOrLayoutWork()
        {
            s_mutationOrLayoutDepth++;
            SetTransitionsAside();
        }

        internal static void ExitMutationOrLayoutWork()
        {
            s_mutationOrLayoutDepth--;
            HandTransitionsBack();
        }

        // Paired with HandTransitionsBack, in a finally where code runs between the two.
        internal static void SetTransitionsAside()
        {
            if (s_transitionsSetAsideDepth++ > 0) return;
            (OpenTransitionScopes, s_scopesSetAside) = (s_scopesSetAside, OpenTransitionScopes);
        }

        internal static void HandTransitionsBack()
        {
            if (--s_transitionsSetAsideDepth > 0) return;
            (OpenTransitionScopes, s_scopesSetAside) = (s_scopesSetAside, OpenTransitionScopes);
        }

        internal static void RunAsMutationOrLayoutWork<TState>(TState state, Action<TState> work)
        {
            EnterMutationOrLayoutWork();
            try
            {
                work(state);
            }
            finally
            {
                ExitMutationOrLayoutWork();
            }
        }

        // UseDeferredValue has to tell the deferred commit from an ordinary render it must keep withholding
        // from, and with no lane visible to it the pending value promotes on whatever renders next, urgent or
        // not. Covers one RenderAndReconcile call or one resumed slice — not the drain that contains it, which
        // flushes many fibers at their own lanes.
        // Ambient rather than per-fiber: a flush's render reaches descendant component bodies through the
        // reconcile, and a deferred value one of those holds belongs to this pass just as much.
        // Saved and restored, so a flush nested inside a render leaves the enclosing answer intact.
        internal static bool IsRenderingTransitionLane;

        // The fiber whose drain of Transition work the render in progress belongs to, null wherever
        // IsRenderingTransitionLane is false. A descendant its pass renders commits with it, which is how a
        // component holding optimistic entries learns the commit it is in lands its transition's work
        // (HookTransitionSlot.SettlesWithCommitOf). Saved and restored beside the flag.
        internal static ComponentFiber? TransitionDrainFiber;

        // The lane the render in progress renders: a hook folds in the queued updates that lane renders
        // (FiberLane.Renders) and leaves the rest queued. Transition exactly where IsRenderingTransitionLane is
        // true, so a render outside a flush, such as the retry of a resolved resource, is not a transition's.
        // Ambient for the reason IsRenderingTransitionLane is, and saved and restored beside it.
        internal static FiberUpdatePriority RenderLane = FiberUpdatePriority.Normal;

        // Whether the render in progress is an update's. A transition's is not where UseDeferredValue alone asked for it, or
        // where the async actions in flight hold its updates back. Saved and restored beside IsRenderingTransitionLane.
        internal static bool IsRenderingAnUpdate;

        // What the render in progress takes up beside its own lane, for the children of a Suspense that shows its fallback
        // (GeneralPathReconciler.ExpandSuspensePrimary). A flush inside that render starts from none.
        internal static HiddenLanes HiddenLanes;

        // How many state updates transitions have made; HookUpdate.Order is this count as one is queued. From 1, so that
        // HiddenLanes.Transitions is never 0 where a transition has rendered.
        internal static int TransitionUpdates = 1;

        internal static bool TakesUpATransition => RenderLane == FiberUpdatePriority.Transition || HiddenLanes.Transitions > 0;

        // Whether a render at renderLane takes up a state update of updateLane, order being its HookUpdate.Order.
        internal static bool TakesUp(FiberUpdatePriority renderLane, FiberUpdatePriority updateLane, int order)
            => TakesUp(renderLane, updateLane)
                ? updateLane != FiberUpdatePriority.Transition || order > TransitionsLeftBehind
                : updateLane == FiberUpdatePriority.Transition && order <= HiddenLanes.Transitions;

        // A render of what a V.Activity hides skips the transitions' updates made up to this one (HookUpdate.Order), 0 in
        // any other render (HiddenTierPass).
        internal static int TransitionsLeftBehind;

        internal static bool IsLeftBehind(ComponentFiber fiber)
            => TransitionsLeftBehind > 0
                && fiber.LaneQueue.Count > 0 && fiber.LaneQueue.Min == FiberUpdatePriority.Transition
                && fiber.QueuedTransitions().Last <= TransitionsLeftBehind;

        private static bool LeavesATransitionBehind(ComponentFiber fiber)
        {
            if (TransitionsLeftBehind == 0) return false;
            var first = fiber.QueuedTransitions().First;
            return first > 0 && first <= TransitionsLeftBehind || fiber.HoldsAClearLeftBehind();
        }

        // Whether this attempt at a Suspense's hidden children follows one that rendered the transitions' update numbered
        // order.
        internal static bool HiddenChildrenTookUp(int order) => order <= HiddenLanes.Transitions;

        internal static FiberLaneSet RenderedLanes
            => FiberLane.RenderedBy(TakesUpATransition ? FiberUpdatePriority.Transition : RenderLane);

        // How many deferred renders UseDeferredValue has asked for. A difference between two readings is what means anything.
        internal static int DeferredRendersAsked;

        private static FiberUpdatePriority RenderLaneOf(FiberUpdatePriority flushingLane, bool drainsTransitionWork)
            => drainsTransitionWork ? FiberUpdatePriority.Transition : flushingLane;

        internal static bool RendersItsBodyNow(ComponentFiber fiber)
            => fiber.IsInRenderPhase && ReferenceEquals(FiberAmbientStack.Current, fiber);

        // The lane a state update written now is queued on: the one RequestRenderFromHook schedules its render on.
        internal static FiberUpdatePriority HookUpdateLane()
            => OpenTransitionScopes.Count > 0 ? FiberUpdatePriority.Transition
                : IsInDiscreteEvent ? FiberUpdatePriority.Urgent
                : FiberUpdatePriority.Normal;

        // Internal API that requests a render via a Hook (UseState / UseReducer setter, UseStore subscription).
        // Takes the Transition lane while a StartTransition callback is running synchronously; otherwise the
        // Urgent lane while a discrete event handler is running (IsInDiscreteEvent), and the Normal lane elsewhere.
        // setState calls that land on the Normal lane are coalesced by the frame-boundary FiberBatchScheduler into
        // one drain, so several post-await setters commit in a single render — async auto-batching, with no opt-in.
        // The request is silently ignored if the fiber is disposed or not mounted.
        // fiber: Fiber whose state changed.
        public static void RequestRenderFromHook(ComponentFiber fiber)
            => RequestRenderFromHook(fiber, joinsTransition: true);

        // React schedules a Suspense's retry on the Suspense itself, so the component that returned it does not render:
        // what it committed is walked again (FiberRenderer.RenderAndReconcile). An update of the boundary fiber's own,
        // queued before or after this, renders it.
        internal static void RequestSuspenseRetry(ComponentFiber boundary, SuspendedPrimary onSuspend)
            => RequestSuspenseRetry(
                boundary, onSuspend, IsInDiscreteEvent ? FiberUpdatePriority.Urgent : FiberUpdatePriority.Normal);

        private static void RequestSuspenseRetry(
            ComponentFiber boundary, SuspendedPrimary onSuspend, FiberUpdatePriority priority)
        {
            if (boundary.IsDisposed || !boundary.IsMounted) return;
            RetryWhatASuspendHolds(boundary, priority, onSuspend);
            EnrolRetry(boundary, onSuspend, priority);
        }

        // The retry a settled read asks for.
        internal static void RetryForASettledRead(ComponentFiber boundary)
        {
            if (boundary.IsDisposed || !boundary.IsMounted) return;
            var priority = IsInDiscreteEvent ? FiberUpdatePriority.Urgent : FiberUpdatePriority.Normal;
            RetryWhatASuspendHolds(boundary, priority, SuspendedPrimary.Stops);
            EnrolTheRead(boundary, priority);
        }

        private static void EnrolTheRead(ComponentFiber boundary, FiberUpdatePriority priority)
        {
            var lanes = boundary.EnsureLanes();
            var holdsOnlyATransition = lanes.Queue is { Count: > 0, Min: FiberUpdatePriority.Transition };
            var alone = !boundary.IsDirty || holdsOnlyATransition || lanes.ImmediateLaneIsARead;
            EnrolRetry(boundary, SuspendedPrimary.Stops, priority);
            lanes.ImmediateLaneIsARead = alone;
        }

        // React's retry lanes rank below its transition lanes: a transition queued anywhere in the tree renders first, and
        // reads what settled where it reaches the Suspense.
        private static bool LeavesTheReadToTheTransition(ComponentFiber boundary)
        {
            if (boundary.Lanes is not { ImmediateLaneIsARead: true } lanes) return false;
            lanes.ImmediateLaneIsARead = false;
            var scheduler = boundary.Reconciler?.Context.BatchScheduler;
            var transitionIsItsOwn = HasATransitionToRender(boundary);
            if (scheduler == null || !transitionIsItsOwn && !scheduler.HasATransitionToRender) return false;
            for (var lane = FiberUpdatePriority.Urgent; lane < FiberUpdatePriority.Transition; lane++)
            {
                lanes.Queue.Remove(lane);
                boundary.RetryLanes.Remove(lane);
            }
            if (lanes.Queue.Count > 0) ScheduleFlush(boundary, FiberUpdatePriority.Transition);
            else boundary.IsDirty = false;
            if (!scheduler.ReadsBehindTheTransitions.Contains(boundary)) scheduler.ReadsBehindTheTransitions.Add(boundary);
            return true;
        }

        internal static bool HasATransitionToRender(ComponentFiber fiber)
            => fiber is { IsDirty: true, Lanes: { TransitionIsAnUpdate: true } lanes }
                && lanes.Queue.Contains(FiberUpdatePriority.Transition)
                && !(TransitionsWaitForActions && lanes.TransitionHoldsOnlyUpdates)
                && SuspenseHiding(fiber) == null;

        // The reads no render of the transitions took up.
        internal static void RetryTheReadsBehind(FiberBatchScheduler scheduler)
        {
            if (scheduler.ReadsBehindTheTransitions.Count == 0) return;
            var boundaries = scheduler.ReadsBehindTheTransitions.ToArray();
            scheduler.ReadsBehindTheTransitions.Clear();
            foreach (var boundary in boundaries)
            {
                if (boundary.IsDisposed || boundary.Reconciler?.Context.IsBoundaryShowingFallback(boundary) != true) continue;
                EnrolTheRead(boundary, FiberUpdatePriority.Normal);
            }
        }

        // As in React, where an attempt at the children leaves none of the lanes the Suspense was to be rendered in.
        internal static void TakeTheReadBehindTheTransitions(ComponentFiber boundary)
        {
            var context = boundary.Reconciler!.Context;
            var reads = context.BatchScheduler.ReadsBehindTheTransitions;
            if (reads.Remove(boundary)) context.Pass.Journal.RecordBodyWrite(kept: null, givenUp: () => reads.Add(boundary));
        }

        private static void EnrolRetry(ComponentFiber boundary, SuspendedPrimary onSuspend, FiberUpdatePriority priority)
        {
            // Dirty with no lane, the boundary has a context change to render for in whichever lane renders it next.
            var rendersBody = boundary.IsDirty && boundary.LaneQueue.Count == 0
                || boundary.LaneQueue.Contains(priority) && !boundary.RetryLanes.Contains(priority)
                || boundary.RetryBodyLanes.Contains(priority);
            NoteTransitionWork(boundary, priority, isAnUpdate: onSuspend == SuspendedPrimary.StopsThenRendersOn);
            if (boundary.RetryLanes.Count > 0 && boundary.RetriedPrimary > onSuspend) onSuspend = boundary.RetriedPrimary;
            Enrol(boundary, priority);
            boundary.RetryLanes.Add(priority);
            if (rendersBody) boundary.RetryBodyLanes.Add(priority);
            boundary.RetriedPrimary = onSuspend;
        }

        // The render a boundary's children are owed as the commit that shows the fallback ends: the one of the transition
        // they hold, or one that goes on past the child that suspended. It is no update, so it leaves what waits for a
        // read waiting (ScheduleRerender).
        internal static void RequestOwedRetry(ComponentFiber boundary, OwedRetry owed)
        {
            if (boundary.IsDisposed || !boundary.IsMounted) return;
            if (owed != OwedRetry.RendersOn)
            {
                var onSuspend = owed == OwedRetry.Transition ? SuspendedPrimary.StopsThenRendersOn : SuspendedPrimary.Stops;
                EnrolRetry(boundary, onSuspend, FiberUpdatePriority.Transition);
                return;
            }
            if (boundary.IsDirty) return;
            Enrol(boundary, FiberUpdatePriority.Normal);
            boundary.RetryLanes.Add(FiberUpdatePriority.Normal);
            boundary.RetriedPrimary = SuspendedPrimary.RendersOn;
        }

        // An update below a Suspense showing its fallback has it render its children again in the update's own lane. A
        // component no commit has shown is left to the render that mounts it.
        private static void RetryTheSuspenseHiding(
            ComponentFiber fiber, FiberUpdatePriority priority, SuspendedPrimary onSuspend)
        {
            if (!fiber.HasCommitted) return;
            if (SuspenseHiding(fiber) is { } boundary) RequestSuspenseRetry(boundary, onSuspend, priority);
        }

        // The component whose Suspense shows its fallback in place of fiber, null where fiber is on screen or in a fallback.
        //
        // Every enclosing boundary, not the nearest: a Suspense is marked a boundary whenever it is
        // expanded, whether or not it suspended, so a resolved one between the fiber and the
        // boundary that did suspend is what a nearest-only reading stops at — and the mark it
        // stops short of is the one an outer expansion wrote.
        //
        // No IsSuspenseBoundary test beside the lookup: only a fiber ExpandSuspenseInline marked
        // as one is ever recorded as showing a fallback, in the same branch that marks it.
        internal static ComponentFiber? SuspenseHiding(ComponentFiber fiber)
        {
            if (fiber.Reconciler?.Context is not { AnyBoundaryShowingFallback: true } context) return null;
            var offscreen = fiber.IsOffscreen;
            for (var f = fiber.Parent; f != null; f = f.Parent)
            {
                if (offscreen && context.IsBoundaryShowingFallback(f)) return f;
                if (f.IsOffscreen) offscreen = true;
            }
            return null;
        }

        // addOptimistic's own render is never a transition's: on the Transition lane it would wait out the
        // delayed tier, and enrol the optimistic component on the transition whose pending lifetime the value
        // exists to cover.
        internal static void RequestOptimisticRender(ComponentFiber fiber)
            => RequestRenderFromHook(fiber, joinsTransition: false);

        // The transition an addOptimistic call belongs to, whose settle retires the entry: the innermost open
        // scope whose slot still has an owner, on the rule MarkTransitionWorkQueued skips a released slot by;
        // failing that, every async action in flight together. Null where neither is there.
        internal static HookTransitionSlot? CurrentOptimisticOwner
        {
            get
            {
                for (var i = OpenTransitionScopes.Count - 1; i >= 0; i--)
                {
                    if (OpenTransitionScopes[i].HasActiveOwner)
                    {
                        return OpenTransitionScopes[i];
                    }
                }
                return s_asyncActionsInFlight > 0 ? AsyncActionsInFlight : null;
            }
        }

        internal static bool IsInTransitionScope => OpenTransitionScopes.Count > 0;

        // Stands for no single slot: its isPending is lit while the count holds an action that has not completed,
        // and the render that takes up the work of the transitions leaves out the entries it owned once the last of
        // those does. Outside every scope nothing says which in-flight action's code made the call, so the entry waits
        // for all of them. A transition an unmount releases while any action is in flight hands its entries to this slot
        // as well (see HookTransitionSlot.RetireOptimisticEntries).
        internal static readonly HookTransitionSlot AsyncActionsInFlight = new();
        private static int s_asyncActionsInFlight;

        // React gives every transition update made while an async action is in flight the lane of that action, and a
        // render that meets one waits for the actions to end. So no render takes up a transition's update meanwhile, nor
        // its isPending going false, and the components they are for wait here, to render in one commit.
        internal static bool TransitionsWaitForActions => s_asyncActionsInFlight > 0;
        private static readonly List<ComponentFiber> s_waitingForActions = new();

        // How often TransitionsWaitForActions has changed.
        internal static int TransitionHoldChanges { get; private set; }

        // Whether a render at renderLane takes up a state update made on updateLane.
        internal static bool TakesUp(FiberUpdatePriority renderLane, FiberUpdatePriority updateLane)
            => FiberLane.Renders(renderLane, updateLane)
                && !(TransitionsWaitForActions && updateLane == FiberUpdatePriority.Transition);

        // Whether this render shows what a transition's updates come to.
        internal static bool IsRenderingTransitionUpdates => IsRenderingTransitionLane && !TransitionsWaitForActions;

        // For a transition's own work, unlike RequestTransitionRerender: a value UseDeferredValue defers waits for no
        // action.
        internal static void RequestRenderOfTransition(ComponentFiber fiber)
        {
            if (fiber.IsDisposed || !fiber.IsMounted) return;
            var lanes = fiber.EnsureLanes();
            if (!TransitionsWaitForActions)
            {
                var alone = lanes.TransitionHoldsOnlyUpdates || !lanes.Queue.Contains(FiberUpdatePriority.Transition);
                ScheduleRerender(fiber, FiberUpdatePriority.Transition);
                lanes.TransitionHoldsOnlyUpdates = alone;
                return;
            }
            WaitForActions(fiber, lanes);
        }

        private static void WaitForActions(ComponentFiber fiber, LaneState lanes)
        {
            if (lanes.WaitsForActions) return;
            lanes.WaitsForActions = true;
            s_waitingForActions.Add(fiber);
        }

        internal static bool AnyHiddenByWaitsForActions(ComponentFiber? boundary)
        {
            if (boundary == null) return false;
            foreach (var fiber in s_waitingForActions)
            {
                if (ReferenceEquals(SuspenseHiding(fiber), boundary)) return true;
            }
            return false;
        }

        // An action that never ends would otherwise keep every component that waited for it.
        internal static void ForgetWaitForActions(ComponentFiber unmounted)
        {
            if (unmounted.Lanes is { WaitsForActions: true }) s_waitingForActions.Remove(unmounted);
        }

        // A transition queued before the first of the actions began waits with those queued after it.
        internal static bool LeavesTheTransitionToTheActions(ComponentFiber fiber)
        {
            if (!TransitionsWaitForActions || fiber.Lanes is not { TransitionHoldsOnlyUpdates: true } lanes) return false;
            if (lanes.Queue.Count == 0 || lanes.Queue.Min != FiberUpdatePriority.Transition) return false;
            lanes.Queue.Remove(FiberUpdatePriority.Transition);
            fiber.IsDirty = false;
            WaitForActions(fiber, lanes);
            return true;
        }

        // Nothing flushes a hidden fiber, so one that keeps its lanes, having an ordinary update or a deferred value beside the
        // transition, has the actions' end ask for the render as well.
        internal static void LeaveAHiddenTransitionToTheActions(ComponentFiber fiber)
        {
            if (!LeavesTheTransitionToTheActions(fiber)) WaitForActions(fiber, fiber.EnsureLanes());
        }

        private static void ReleaseTransitions()
        {
            TransitionHoldChanges++;
            AsyncActionsInFlight.LeaveEntriesToTheTransitionRender();
            AsyncActionsInFlight.IsPending = false;
            var waiting = s_waitingForActions.ToArray();
            s_waitingForActions.Clear();
            foreach (var fiber in waiting)
            {
                if (fiber.Lanes != null) fiber.Lanes.WaitsForActions = false;
                RequestRenderOfTransition(fiber);
            }
        }

        // Bumped by the reset below, so an action counted in before it cannot count itself out of the new count.
        private static int s_asyncActionsEpoch;

        // Returns the epoch the action was counted in, which its completion hands back to CountAsyncActionOut.
        internal static int CountAsyncActionIn()
        {
            if (s_asyncActionsInFlight++ == 0) TransitionHoldChanges++;
            AsyncActionsInFlight.IsPending = true;
            return s_asyncActionsEpoch;
        }

        // Called once per counted action when its task completes, whether or not the component that started
        // it is still mounted: the count follows the task.
        internal static void CountAsyncActionOut(int epoch)
        {
            if (epoch != s_asyncActionsEpoch)
            {
                return;
            }
            s_asyncActionsInFlight--;
            if (s_asyncActionsInFlight == 0) ReleaseTransitions();
        }

        // Without a domain reload between play sessions the count would carry an action the previous session
        // never completed, and every later transition would wait for it. A render requested for a fiber that is no
        // longer mounted is ignored.
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetAsyncActionsInFlight()
        {
            s_asyncActionsEpoch++;
            s_asyncActionsInFlight = 0;
            ReleaseTransitions();
        }

        // A UseSyncExternalStore change notification never takes the Transition lane and always takes the
        // Urgent one, as React gives an external store's update its sync lane even when the store is mutated
        // inside startTransition. The scheduler is then asked to flush the immediate tier without waiting for
        // its frame-boundary callback (FiberBatchScheduler.OweExternalStoreFlush).
        public static void RequestExternalStoreRender(ComponentFiber fiber)
        {
            RequestRenderFromHook(fiber, joinsTransition: false, forceUrgent: true);
            if (fiber.IsDirty) fiber.Reconciler?.Context.BatchScheduler.OweExternalStoreFlush();
            ThrowIfNestedUpdateLimitPassed(fiber, syncLane: true);
        }

        // An update a hook's state or a library hook makes, checked against the nested-update limit. The reconciler's
        // own requests (a boundary's catch, a resolved read) go through RequestRenderFromHook unchecked.
        internal static void RequestUpdateRender(ComponentFiber fiber)
        {
            RequestRenderFromHook(fiber);
            ThrowIfNestedUpdateLimitPassed(fiber, syncLane: false);
        }

        // After the request, as React merges the update's lane into the fiber before the check throws, so a fiber outside
        // the boundary that takes the error still renders it. Exempt: an update a passive effect makes off the sync lane,
        // which React's limit only warns of, and a render-phase update of the component rendering, which React does not
        // schedule. A store re-render a passive effect asks for takes the sync lane, and is checked.
        private static void ThrowIfNestedUpdateLimitPassed(ComponentFiber fiber, bool syncLane)
        {
            if (fiber.IsDisposed || !fiber.IsMounted) return;
            if (RendersItsBodyNow(fiber)) return;
            var context = fiber.Reconciler?.Context;
            if (context == null || (!syncLane && context.PassiveDrainDepth > 0)) return;
            context.BatchScheduler.ThrowIfNestedUpdateLimitPassed();
        }

        private static void RequestRenderFromHook(ComponentFiber fiber, bool joinsTransition, bool forceUrgent = false)
        {
            if (fiber.IsDisposed || !fiber.IsMounted)
            {
                return;
            }

            // Render-phase setState: the setter updates this fiber's own state while this same
            // fiber's BODY is on the stack. Such updates are processed synchronously (discard the
            // in-progress output and re-run Render() before committing) instead of scheduling a
            // next-frame re-render. Flag the fiber and let the render loop in RenderAndReconcile
            // re-run, which folds the update over what this attempt showed. The
            // gate is the render-phase window, NOT IsRendering: a write landing later in the same
            // flush (a callback ref invoked during the patch, an event dispatched from a detach) is
            // a commit-phase update that falls through to the regular schedule below (a state update
            // issued during commit schedules a follow-up pass) — where the flag would be consumed
            // by nobody and cleared, silently dropping the write. A setter for a *different* fiber
            // that fires during this fiber's render also falls through.
            if (RendersItsBodyNow(fiber))
            {
                fiber.HasRenderPhaseUpdate = true;
                return;
            }

            // Tested ahead of the discrete-event gate below, because a discrete handler calling
            // startTransition is the ordinary way to start one and its updates are still the transition's.
            if (joinsTransition && OpenTransitionScopes.Count > 0)
            {
                // Attributed on this branch rather than inside ScheduleRerender, which would also charge
                // UseDeferredValue's own Transition-lane request (RequestTransitionRerender) to a
                // transition slot that did not ask for it.
                // The commit of a transition does not wait for what a hidden V.Activity holds.
                if (!HiddenActivities.Hide(fiber)) MarkTransitionWorkQueued(fiber);
                RequestRenderOfTransition(fiber);
                return;
            }

            ScheduleRerender(fiber, forceUrgent || IsInDiscreteEvent ? FiberUpdatePriority.Urgent : FiberUpdatePriority.Normal);
        }

        // Reached as each scope closes. Inside a discrete handler FiberDiscreteEventScope drains the queue once
        // the handler returns, so the handler's own later writes land first; elsewhere the drain waits for the
        // main thread's next tick.
        private static void ScheduleDeferredAwaitContinuations()
        {
            // MUTANT_SURVIVES(equivalent): a drain posted with nothing queued, or one posted beside the discrete
            // handler's own, finds the queue empty and runs nothing.
            if (IsInDiscreteEvent || AwaitContinuationGate.Queued.Count == 0)
            {
                return;
            }
            VelvetMainThread.Post(static _ => DrainDeferredAwaitContinuations(), null);
        }

        // One continuation that throws must not keep the rest from running, nor end the discrete event whose
        // flush follows the drain.
        internal static void DrainDeferredAwaitContinuations()
        {
            while (AwaitContinuationGate.Queued.TryDequeue(out var continuation))
            {
                RunContained(continuation);
            }
        }

        private static void RunContained(Action continuation)
        {
            try
            {
                continuation();
            }
            catch (Exception thrown)
            {
                VelvetTaskScheduler.PublishUnobservedException(thrown);
            }
        }

        // The render that commits a value UseDeferredValue put off: a transition lane's, but no update's.
        internal static void RequestDeferredRender(ComponentFiber fiber)
        {
            if (fiber.IsDisposed || !fiber.IsMounted) return;
            RetryWhatASuspendHolds(fiber, FiberUpdatePriority.Transition, SuspendedPrimary.Stops);
            EnrolWithItsBody(fiber, FiberUpdatePriority.Transition, isAnUpdate: false);
        }

        // Transition-lane re-render request dedicated to UseDeferredValue.
        // Achieves value-level deferral by scheduling directly into the Transition lane without going through
        // urgent (Normal): RequestRenderFromHook classifies by the surrounding scheduling scope, which for a
        // deferred value is whatever render happened to observe the changed input.
        // The request is silently ignored if the fiber is disposed or not mounted.
        // fiber: Fiber to schedule a Transition-lane render on.
        public static void RequestTransitionRerender(ComponentFiber fiber)
        {
            if (fiber.IsDisposed || !fiber.IsMounted)
            {
                return;
            }
            ScheduleRerender(fiber, FiberUpdatePriority.Transition);
        }

        internal static void ScheduleRerender(ComponentFiber fiber, FiberUpdatePriority priority)
        {
            RetryWhatASuspendHolds(fiber, priority, SuspendedPrimary.StopsThenRendersOn);
            EnrolWithItsBody(fiber, priority, isAnUpdate: true);
        }

        private static void EnrolWithItsBody(ComponentFiber fiber, FiberUpdatePriority priority, bool isAnUpdate)
        {
            NoteTransitionWork(fiber, priority, isAnUpdate);
            Enrol(fiber, priority);
            fiber.RenderBodyBesideRetry(FiberLaneSet.Of(priority));
        }

        private static void NoteTransitionWork(ComponentFiber fiber, FiberUpdatePriority priority, bool isAnUpdate)
        {
            if (priority != FiberUpdatePriority.Transition) return;
            var lanes = fiber.EnsureLanes();
            lanes.TransitionIsAnUpdate = isAnUpdate || (lanes.TransitionIsAnUpdate && lanes.Queue.Contains(priority));
        }

        // React's markRootUpdated: an update no render made has every suspended lane render again.
        private static void RetryWhatASuspendHolds(
            ComponentFiber fiber, FiberUpdatePriority priority, SuspendedPrimary onSuspend)
        {
            if (fiber.Reconciler?.Context is not { } context) return;
            if (context.WaveOpen)
            {
                AskTheSuspensesHiding(fiber, context);
                return;
            }
            context.HeldUpdates.Release();
            for (var at = HiddenActivities.InnermostHiding(fiber); at != null; at = HiddenActivities.InnermostHiding(at.Parent))
            {
                context.HeldUpdates.ReleaseHidden(at);
            }
            RetryTheSuspenseHiding(fiber, priority, onSuspend);
        }

        // No retry is requested while a wave renders, so the next walk to reach one of them tries its children again.
        private static void AskTheSuspensesHiding(ComponentFiber fiber, ReconcilerContext context)
        {
            for (var boundary = SuspenseHiding(fiber); boundary != null; boundary = SuspenseHiding(boundary))
            {
                boundary.SuspenseAskedAt = context.CountSuspenseWork();
            }
        }

        // For a render asked for again rather than for an update: it keeps what a retry among its lanes was to render.
        internal static void Enrol(ComponentFiber fiber, FiberUpdatePriority priority)
        {
            fiber.Reconciler?.Context.Pass.Journal.ForgetContextMark(fiber);
            // Record the current highest priority before adding.
            // If the same Lane already exists, Add returns false (coalesced).
            var prevHighest = FiberLane.GetHighestPendingPriority(fiber);

            // Goes through EnsureLanes()/Lanes directly (not the fiber.LaneQueue read accessor): FiberLaneSet
            // is a struct, so a property getter can only hand back a copy — Add must mutate the backing
            // LaneState.Queue field in place to enroll for real.
            var lanes = fiber.EnsureLanes();
            var enrolled = lanes.Queue.Add(priority);
            if (priority != FiberUpdatePriority.Transition) lanes.ImmediateLaneIsARead = false;
            // Records the request whether or not it changed the queue. Only a caller that resets this first
            // reads it (FiberRenderer.SubsumeFiberIntoThisPass, FiberRenderer.NotifyAsyncResourceCompleted), so it is
            // otherwise inert history.
            lanes.LanesRequestedSinceReset.Add(priority);
            if (priority == FiberUpdatePriority.Transition) lanes.TransitionHoldsOnlyUpdates = false;

            // A coalesced re-add keeps the clock, and so does the lane a parked pass asks for again: the transition
            // has been pending since it was first queued.
            if (priority == FiberUpdatePriority.Transition && enrolled && fiber.Reconciler?.HasPendingWork != true)
            {
                lanes.TransitionPendingSince = System.Diagnostics.Stopwatch.GetTimestamp();
            }

            if (!fiber.IsDirty)
            {
                var retryBodyLanes = fiber.RetryBodyLanes;
                fiber.IsDirty = true;
                fiber.RetryBodyLanes = retryBodyLanes;
                ScheduleFlush(fiber, priority);
            }
            else if (priority < prevHighest && FiberLane.SchedulesOnImmediateTier(priority))
            {
                // The new lane outranks what was already scheduled. When it routes to the immediate tier
                // (Urgent / Normal) but the fiber is currently only enrolled on the delayed tier
                // (prevHighest = Transition), enroll it on the immediate tier too so the next-frame
                // and end-of-discrete-event flush can drain it; the per-fiber lane queue still orders the
                // actual drain. ScheduleImmediate dedups, so re-enrolling a fiber already on the immediate
                // tier is a no-op.
                ScheduleFlush(fiber, priority);
            }
            else if (FiberLane.SchedulesOnImmediateTier(priority))
            {
                // An update folded onto immediate-tier work the fiber already holds enqueues nothing, and takes the
                // sync lane all the same where an enqueued one would (FiberBatchScheduler.ScheduleImmediate). The mark
                // covers the whole tier, as React renders a root's pending sync, input and default lanes together.
                fiber.Reconciler?.Context.BatchScheduler.MarkSyncLaneIfTaken();
            }
        }

        // Routes the fiber's flush through the tree-wide FiberBatchScheduler so concurrent
        // dirty fibers sharing one ReconcilerContext coalesce into a single frame-boundary
        // drain. Normal / Urgent enqueue on the immediate tier; Transition enqueues on the
        // delayed tier. A FlushState takes the lanes its render folds in (FiberLane.Renders).
        internal static void ScheduleFlush(ComponentFiber fiber, FiberUpdatePriority priority)
        {
            var scheduler = fiber.Reconciler?.Context.BatchScheduler;
            if (scheduler == null)
            {
                // MUTANT_SURVIVES(equivalent, line removed): this branch is taken only by a fiber with no Reconciler, which only an unmounted fiber lacks, and the FlushState that ScheduleStandaloneFlush schedules returns at FlushFiber's IsMounted check for such a fiber; Mount runs only on a fiber just created (ComponentRegistry.CreateAndMountFiber, V.Mount), so an unmounted one is never mounted again before the scheduled call runs.
                ScheduleStandaloneFlush(fiber);
                return;
            }

            if (HiddenActivities.Hide(fiber))
            {
                scheduler.ScheduleHidden(fiber);
            }
            else if (FiberLane.SchedulesOnImmediateTier(priority))
            {
                scheduler.ScheduleImmediate(fiber);
            }
            else
            {
                scheduler.ScheduleDelayed(fiber);
            }
        }

        // In the lanes it has queued. A Normal render of one that has the Transition lane alone would take up none of what it
        // was asked for.
        internal static void ScheduleAgain(ComponentFiber fiber)
        {
            var queued = fiber.LaneQueue;
            if (queued.Count == 0)
            {
                fiber.IsDirty = false;
                RequestRenderFromHook(fiber);
                return;
            }
            if (queued.Min != FiberUpdatePriority.Transition) ScheduleFlush(fiber, queued.Min);
            if (queued.Contains(FiberUpdatePriority.Transition)) ScheduleFlush(fiber, FiberUpdatePriority.Transition);
        }

        // Kept out of ScheduleFlush, whose every call would otherwise build this closure
        // (RenderCommitAllocationTests).
        private static void ScheduleStandaloneFlush(ComponentFiber fiber)
        {
            // MUTANT_SURVIVES(equivalent, equality): the only caller is the branch of ScheduleFlush that a fiber with no Reconciler takes, and the FlushState scheduled below returns at FlushFiber's IsMounted check for it (Mount runs only on a fiber just created, so it is never mounted again), so scheduling it or not changes nothing; Schedule also does nothing where MountPoint is none.
            if (fiber.MountPoint.IsNone) return;
            HostSchedulers.For(fiber).Schedule(fiber.MountHost, () => FlushState(fiber));
        }

        // Flushes the dirty state and runs RenderAndReconcile + the layout-effect commit.
        // Normally invoked automatically via schedule.Execute.
        // In test environments (no panel attached), call manually after a hook setter fires to confirm
        // immediate reflection.
        // The layout-effect commit is intentionally outside the OnRenderError guard.
        // An error thrown from an effect is not routed to an Error Boundary; Velvet
        // instead try-catches each effect individually and emits via Debug.LogException.
        // Returns immediately if the fiber is not mounted or not dirty.
        // fiber: Fiber whose pending lane updates should be flushed.
        public static void FlushState(ComponentFiber fiber) => FlushState(fiber, FiberLane.TimeSlicedBudgetMs);

        // The time-sliced budget travels on the call rather than being read from FiberLane, so a caller that
        // needs one flush to park deterministically cannot leave that budget set for an unrelated later flush
        // to inherit.
        internal static void FlushState(ComponentFiber fiber, double timeSlicedBudgetMs)
        {
            var scheduler = fiber.Reconciler?.Context.BatchScheduler;
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.FiberFlush, fiber, scheduler,
                    (Fiber: fiber, Budget: timeSlicedBudgetMs), static state => FlushState(state.Fiber, state.Budget));
                return;
            }
            // A flush of one fiber renders queued work without either tier's drain, so it stands down where they do
            // (FiberBatchScheduler.DrainImmediateWork).
            if (scheduler != null && FiberExecutionContext.Threw(scheduler)) return;
            FiberExecutionContext.Enter(scheduler, (Fiber: fiber, Budget: timeSlicedBudgetMs), static state =>
            {
                if (state.Fiber.IsDirty) InterruptParkedPass(state.Fiber.Reconciler?.Context, state.Fiber);
                FlushStateWork(state.Fiber, state.Budget, opensWave: true);
            });
        }

        internal static void FlushStateWork(ComponentFiber fiber)
            => FlushStateWork(fiber, FiberLane.TimeSlicedBudgetMs, opensWave: false);

        // opensWave: the FlushState door runs this, so the flush is a wave of its own (FiberWave); a drain's flushes and
        // the renders a settle owes render into the wave that encloses them.
        internal static void FlushStateWork(
            ComponentFiber fiber, double timeSlicedBudgetMs, bool opensWave, bool rejoinsTransition = false)
        {
            OpenOwedSettleWindow(out var enclosing);
            try
            {
                FlushFiber(fiber, timeSlicedBudgetMs, endsEnclosingCommit: enclosing != null, opensWave, rejoinsTransition);
            }
            finally
            {
                // MUTANT_SURVIVES(equivalent, line removed): FlushOwedSettleRenders is the only reader of a list, and it holds the list it was handed, so a list left installed is appended to by a settle outside every flush, or after the flush's last read, and read by nothing.
                s_owedSettleRenders = enclosing;
            }
        }

        // The components a settle inside the running FlushState or ContinueReconcile asked for a render, in the
        // order it asked; null outside both. Each call makes its own list, so a nested call neither reads nor
        // disturbs its enclosing one's.
        private static List<ComponentFiber>? s_owedSettleRenders;

        private static List<ComponentFiber> OpenOwedSettleWindow(out List<ComponentFiber>? enclosing)
        {
            enclosing = s_owedSettleRenders;
            var owed = new List<ComponentFiber>();
            s_owedSettleRenders = owed;
            return owed;
        }

        // Called by the settle that takes optimistic entries down. A holder owed a render by a settle inside a
        // flush is rendered before that flush returns, ahead of the commit's layout effects, so the commit that
        // lands a transition's last work shows the revert in a holder its pass does not reach and in one it
        // rendered before the settle. A settle outside every flush, an async action completing, has no commit
        // to join and leaves the render it requested to the scheduler.
        internal static void OweSettleRender(ComponentFiber holder) => s_owedSettleRenders?.Add(holder);

        // Only a holder still holding an immediate-tier lane is flushed, so Transition work it holds for itself
        // keeps its tier, and one the flush skips (unmounted, hidden under a fallback, in a detached host, or of a
        // root an exception left in the release running, as the FlushState door skips it) keeps its lane for the
        // scheduler. A holder with a Transition render still waiting for the wave's commit is rendered with that
        // lane again: the state that render folded is uncommitted, so a render without the lane folds it away.
        private static void FlushOwedSettleRenders(List<ComponentFiber> owed)
        {
            for (var i = 0; i < owed.Count; i++)
            {
                var scheduler = owed[i].Reconciler?.Context.BatchScheduler;
                if (scheduler != null && FiberExecutionContext.Threw(scheduler)) continue;
                if (FiberLane.SchedulesOnImmediateTier(FiberLane.GetHighestPendingPriority(owed[i])))
                {
                    var rejoinsTransition = false;
                    if (owed[i].Reconciler?.Context is { } context)
                    {
                        context.Pass.SegmentsOutOfOrder = true;
                        rejoinsTransition = context.Pass.Journal.HoldsTransitionRender(owed[i]);
                    }
                    FlushStateWork(owed[i], FiberLane.TimeSlicedBudgetMs, opensWave: false, rejoinsTransition);
                }
            }
        }

        // endsEnclosingCommit: the flush runs inside an enclosing flush's owed window, ahead of that flush's own
        // effect commit, so the follow-up commit that ends a flush is the enclosing one's to run: it would take the
        // enclosing flush's refs ahead of its insertion effects and layout cleanups.
        private static void FlushFiber(
            ComponentFiber fiber, double timeSlicedBudgetMs, bool endsEnclosingCommit, bool opensWave,
            bool rejoinsTransition)
        {
            if (!fiber.IsMounted) return;
            // A deletion an earlier render of the wave recorded takes the fiber down where the wave applies, and React
            // renders nothing of a fiber its render deletes.
            if (fiber.IsBeingDeleted || WaitsForARead(fiber)) return;
            if (!fiber.IsDirty)
            {
                // The commit that completes a parked render settles what it was rendering.
                if (fiber.Reconciler?.HasPendingWork != true) fiber.SettleTransitionPending();
                return;
            }

            // Offscreen guard: a fiber inside a wrapper-less Suspense boundary that is currently showing its
            // fallback must not flush independently: a discarded primary's host slot is occupied by the fallback, and a
            // primary the boundary keeps hidden is shown by the render of the boundary alone. That one is asked for by an
            // update (RetryTheSuspenseHiding), by the read that resolved, or, for a transition the fiber held as it was
            // hidden, by the commit that hid it (FiberWave.CommitDeferred), and renders this fiber through its expansion,
            // since IsDirty stays set. A visible fallback-subtree fiber carries no offscreen mark and flushes normally.
            if (SuspenseHiding(fiber) != null) return;
            var context = fiber.Reconciler?.Context;
            if (LeavesItToTheHiddenTier(fiber) || LeavesTheTransitionToTheActions(fiber) || LeavesTheReadToTheTransition(fiber)) return;

            // Detached-host guard: an inline-mounted fiber commits its body into a slot RANGE of a MountPoint it
            // shares with sibling fibers (the parent expansion owns the range; PreviousTree is the patch baseline
            // the parent re-reads). While that host is detached from the mounted tree — e.g. an AnimatePresence ghost
            // whose Motion was just removed from the DOM but whose inner fiber is not yet disposed, kept alive by a
            // store subscription — an independent flush would reconcile into the off-tree container and advance
            // PreviousTree past the live DOM. The parent's next re-render then re-expands this fiber against that
            // advanced baseline while the live container still holds the smaller committed set, over-indexing the
            // inner reconcile (parent.ElementAt(slotStart + i) out of range). Defer instead: leave IsDirty set so a
            // later parent re-render (which re-attaches / re-commits this fiber) reconciles it with the baseline and
            // the DOM in agreement. A root / wrapper-mounted fiber owns its whole MountPoint and is exempt. The
            // check is panel-independent (an EditMode test mounts onto a panel-less root), so it compares
            // VE-roots rather than panel attachment: detachment = the host no longer shares the root's VE-tree.
            //
            // The early return is BEFORE the lane-queue bookkeeping below, so the pending lane stays queued and is
            // deliberately NOT removed or rescheduled here. Rescheduling on the same delayed tier would re-flush,
            // find the host still detached, defer again — a busy-loop. The fiber instead waits for the parent
            // re-render that re-attaches (and re-commits) it, which settles every lane that re-render subsumes
            // (FiberRenderer.SubsumeFiberIntoThisPass), or for disposal, which scrubs the queue and dirty flag outright (Unmount).
            // A further update on the same delayed tier coalesces onto the
            // queued lane without rescheduling (IsDirty is already set, and Transition does not re-enrol on
            // the immediate tier). A higher-priority Urgent/Normal update DOES re-enrol and re-flush, but that flush
            // hits this same guard and harmlessly re-defers. Either way a detached fiber never flushes independently.
            if (fiber.IsInlineMounted && IsHostDetachedFromRoot(fiber))
            {
                return;
            }

            // The lane being drained decides this flush's frame budget (Transition may time-slice;
            // Urgent / Normal stay synchronous). Capture it from the lane before removing it. With no pending
            // lane (e.g. a context-driven flush) the reconcile runs synchronously.
            var flushBudget = FiberLane.FrameBudgetMs;
            var drainsTransitionWork = false;
            var renderLane = FiberUpdatePriority.Normal;

            var lanesBefore = FiberLanesBefore.Of(fiber);
            if (fiber.LaneQueue.Count > 0)
            {
                (flushBudget, drainsTransitionWork, renderLane) = HowToFlush(fiber, timeSlicedBudgetMs);
                var rendered = FiberLane.RenderedBy(renderLane);
                if (LeavesATransitionBehind(fiber)) rendered.Remove(FiberUpdatePriority.Transition);
                // An update of one of the lanes renders the body, whatever a retry asked for in one rendered with it.
                var updated = fiber.LaneQueue;
                updated.ExceptWith(fiber.RetryLanes);
                if (updated.Overlaps(rendered)) fiber.RenderBodyBesideRetry(rendered);
                // A non-empty read above means Lanes was already allocated (Queue is only ever populated
                // through EnsureLanes()), so the backing field is safe to mutate directly here — the
                // fiber.LaneQueue accessor itself only ever hands back a read-only copy of the mask.
                fiber.Lanes!.Queue.ExceptWith(rendered);

                if (fiber.LaneQueue.Count > 0)
                {
                    ScheduleFlush(fiber, fiber.LaneQueue.Min);
                }
                else
                {
                    fiber.IsDirty = false;
                }

                if (ShouldSettleBeforeReconcile(fiber, drainsTransitionWork))
                {
                    fiber.SettleTransitionPending();
                }
            }
            else
            {
                fiber.IsDirty = false;
                fiber.SettleTransitionPending();
            }

            if (rejoinsTransition)
            {
                drainsTransitionWork = true;
                renderLane = RenderLaneOf(renderLane, drainsTransitionWork);
            }

            // A resume (ContinueReconcile) reads both of these so it continues at the same budget the starting
            // lane chose, and answers the deferred-commit question the same way this pass does.
            fiber.PendingReconcileBudgetMs = flushBudget;
            fiber.PendingReconcileDrainsTransitionWork = drainsTransitionWork;
            if (!opensWave) FlushInEnclosingWork(fiber, flushBudget, drainsTransitionWork, renderLane, lanesBefore);
            else FlushAsWave(fiber, context!, flushBudget, drainsTransitionWork, renderLane, lanesBefore);
            if (!endsEnclosingCommit) FiberEffects.CommitStrandedLayoutWork(context!);
        }

        // The hidden tier renders in no transition.
        private static (double BudgetMs, bool DrainsTransitionWork, FiberUpdatePriority RenderLane) HowToFlush(
            ComponentFiber fiber, double timeSlicedBudgetMs)
        {
            if (fiber.Reconciler!.Context.BatchScheduler is { RendersHiddenTier: true } scheduler)
            {
                return (scheduler.SlicesHiddenTier ? timeSlicedBudgetMs : FiberLane.FrameBudgetMs, false, FiberUpdatePriority.Transition);
            }
            var flushingLane = fiber.LaneQueue.Min;
            var drainsTransitionWork = flushingLane == FiberUpdatePriority.Transition;
            return (FiberLane.IsTransitionExpired(fiber) ? FiberLane.FrameBudgetMs : FiberLane.BudgetForLane(flushingLane, timeSlicedBudgetMs),
                drainsTransitionWork, RenderLaneOf(flushingLane, drainsTransitionWork));
        }

        // Work queued in another tier ahead of the commit that hid it, which a transition started outside no longer waits for.
        private static bool LeavesItToTheHiddenTier(ComponentFiber fiber)
        {
            var scheduler = fiber.Reconciler!.Context.BatchScheduler;
            if (scheduler.RendersHiddenTier || !HiddenActivities.Hide(fiber)) return false;
            fiber.DischargeEnrolmentsOfTransitionsStartedOutside();
            scheduler.ScheduleHidden(fiber);
            return true;
        }

        // A wave a read has given up renders nothing more, as React's render stops there, and what it had yet to render
        // waits with the rest of it. A fiber whose work all waits has nothing to flush, and the transition that work
        // belongs to is still pending.
        private static bool WaitsForARead(ComponentFiber fiber)
        {
            var context = fiber.Reconciler?.Context;
            if (context == null) return false;
            if (!context.WaveOpen || !context.SuspendDiscardsWave) return !fiber.IsDirty && context.HeldUpdates.Holds(fiber);
            context.Pass.Journal.RecordLanes(fiber);
            return true;
        }

        // The flush is a wave of its own (FiberWave), ended once it and the renders a settle owes have rendered.
        private static void FlushAsWave(ComponentFiber fiber, ReconcilerContext context, double flushBudget,
            bool drainsTransitionWork, FiberUpdatePriority renderLane, FiberLanesBefore lanesBefore)
        {
            FiberWave.Open(context, fiber);
            context.Pass.Journal.RecordLanes(fiber, lanesBefore);
            try
            {
                bool completed;
                try
                {
                    completed = RenderFlushedFiber(fiber, flushBudget, drainsTransitionWork, renderLane);
                }
                finally
                {
                    FiberWave.End(context);
                }
                if (completed) CommitFlushedFiber(fiber);
            }
            finally
            {
                FiberWave.Commit(context);
            }
        }

        // A drain's flush, or one a settle owes, renders into the wave that encloses it, or, where a resume's settle
        // owes it after that wave has ended, commits as a flush outside a wave does.
        private static void FlushInEnclosingWork(ComponentFiber fiber, double flushBudget, bool drainsTransitionWork,
            FiberUpdatePriority renderLane, FiberLanesBefore lanesBefore)
        {
            fiber.Reconciler?.Context.Pass.Journal.RecordLanes(fiber, lanesBefore);
            if (!RenderFlushedFiber(fiber, flushBudget, drainsTransitionWork, renderLane)) return;
            CommitFlushedFiber(fiber);
        }

        // Defer layout / passive effects while a time-sliced reconcile is still paused: a parked commit has only
        // partially mutated the DOM, so a UseLayoutEffect reading a UseRef to a not-yet-attached node would observe
        // null. ContinueReconcile's terminal chunk runs these once the work completes, so only a completed pass
        // reaches this.
        internal static void CommitFlushedFiber(ComponentFiber fiber)
        {
            // Bottom-up commit — descendant effects run before this fiber's so a
            // parent effect that reads a child imperative handle / measured size observes the
            // child's already-applied effect.
            FiberEffects.CommitSubtreeEffects(fiber);
            // This independent flush may have toggled a descendant's class / controlled value without
            // re-rendering an enclosing has- element; re-derive the registered has- elements now that the
            // DOM mutations are committed so a has- ancestor that did not itself reconcile is not left stale.
            // Scoped to this flush's region (the fiber's MountPoint subtree) — see RefreshHasVariants.
            FiberWave.RefreshHasVariants(fiber.Reconciler?.Context, fiber.MountHost);
        }

        // Renders the flushed fiber and, where its pass completed, settles the transition it landed and renders what
        // that settle owes, all of it ahead of the effect commit. Returns whether the pass completed.
        private static bool RenderFlushedFiber(
            ComponentFiber fiber, double flushBudget, bool drainsTransitionWork, FiberUpdatePriority renderLane)
        {
            var wasRenderingTransitionLane = IsRenderingTransitionLane;
            var wasTransitionDrainFiber = TransitionDrainFiber;
            var wasRenderLane = RenderLane;
            var (wasUpdate, wasHiddenLanes) = (IsRenderingAnUpdate, HiddenLanes);
            (IsRenderingAnUpdate, HiddenLanes) = (!drainsTransitionWork || HoldsATransitionUpdateToRender(fiber), default);
            IsRenderingTransitionLane = drainsTransitionWork;
            TransitionDrainFiber = drainsTransitionWork ? fiber : null;
            RenderLane = renderLane;
            var context = fiber.Reconciler?.Context;
            var wasPassOwner = context?.PassOwner;
            if (context != null) context.PassOwner = fiber;
            FiberRenderer.BeginPass(fiber);
            try
            {
                FiberRenderer.RenderAndReconcile(fiber, flushBudget);
            }
            catch (FiberSuspendSignal)
            {
                // A flush of this fiber alone has no ancestor walk on the stack to hand the signal to.
                FiberRenderer.SuspendPassOwner(fiber, drainsTransitionWork);
                return false;
            }
            finally
            {
                IsRenderingTransitionLane = wasRenderingTransitionLane;
                TransitionDrainFiber = wasTransitionDrainFiber;
                RenderLane = wasRenderLane;
                if (context != null) context.PassOwner = wasPassOwner;
                (IsRenderingAnUpdate, HiddenLanes) = (wasUpdate, wasHiddenLanes);
            }
            if (fiber.Reconciler is { HasPendingWork: true } or { Context: { SuspendDiscardsWave: true } }) return false;
            if (fiber.PendingReconcileDrainsTransitionWork) fiber.SettleTransitionPending();
            FlushOwedSettleRenders(s_owedSettleRenders!);
            return true;
        }

        private static bool HoldsATransitionUpdateToRender(ComponentFiber fiber)
            => !TransitionsWaitForActions && fiber.Lanes is not { TransitionIsAnUpdate: false };

        // Whether an ancestor's render of the transition took fiber's own work, and UseDeferredValue put off a value in it:
        // that value is a render behind this one.
        internal static bool HoldsOnlyWhatThisPassDeferred(ComponentFiber fiber)
            => fiber.Lanes is { TransitionIsAnUpdate: false, Queue: { Count: > 0, Min: FiberUpdatePriority.Transition } }
                && fiber.Reconciler?.Context.Pass.Journal.HoldsTransitionRender(fiber) == true;

        private static bool ShouldSettleBeforeReconcile(ComponentFiber fiber, bool drainsTransitionWork)
            => !drainsTransitionWork
                && !fiber.LaneQueue.Contains(FiberUpdatePriority.Transition);

        // True when this inline-mounted fiber's MountPoint no longer shares a VE-root with the tree the root fiber
        // was mounted onto — i.e. the host slot range was removed from the live tree (an AnimatePresence ghost's
        // Motion detached, a route subtree swapped out) but this fiber is not yet disposed. Independent flushes
        // while detached desync PreviousTree from the live DOM (see the FlushState guard). Panel-independent so an
        // EditMode test (mounted onto a panel-less root) is not falsely flagged: a still-attached inline fiber and
        // the root fiber resolve to the same VE-root; a detached host resolves to a different one.
        private static bool IsHostDetachedFromRoot(ComponentFiber fiber)
        {
            var host = fiber.MountHost;
            if (host.IsNone) return false;

            // Walk to the nearest MOUNT ROOT: the app root (Parent == null) or a detached-mount top (a Portal's
            // drained children / a VirtualList's controller items, which legitimately mount into a SEPARATE
            // VE-tree). Comparing against that boundary — not the absolute app root — means a Portal child is judged
            // against the portal target's tree, so its in-place re-render is not falsely flagged as detached.
            var mountRoot = fiber;
            while (mountRoot.Parent != null && mountRoot.DetachedMountContext == null)
            {
                mountRoot = mountRoot.Parent;
            }
            var rootHost = mountRoot.MountHost;
            if (rootHost.IsNone) return false;

            var reads = fiber.Reconciler!.Context.HostConfig;
            return RootOf(reads, host) != RootOf(reads, rootHost);
        }

        private static HostInstance RootOf(HostConfig host, HostInstance instance)
        {
            for (var above = instance; !above.IsNone; above = host.ParentOf(above)) instance = above;
            return instance;
        }

        // Resumes the suspended state of time-sliced reconciliation in the next frame.
        // Invoked automatically via schedule.Execute. Exposed to tests (the UIToolkit scheduler does not
        // advance in EditMode) so a parked slice can be driven to completion manually.
        internal static void ContinueReconcile(ComponentFiber fiber)
        {
            var scheduler = fiber.Reconciler?.Context.BatchScheduler;
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Resume, fiber, scheduler, fiber,
                    static resumed => ContinueReconcile(resumed));
                return;
            }
            // Read before the entry: its start runs the passive effects whose updates render ahead of the resume.
            FiberExecutionContext.Enter(scheduler, (Fiber: fiber, Intake: scheduler?.ImmediateIntake ?? 0),
                static resumed => ContinueReconcileWork(resumed.Fiber, resumed.Intake));
        }

        private static void ContinueReconcileWork(ComponentFiber fiber, int intake)
        {
            // Both ahead of the guards below, since each can unmount the fiber or finish its pass.
            fiber.Reconciler?.Context.BatchScheduler.FlushUpdatesQueuedAheadOfAResume(intake);
            fiber.Reconciler?.Context.BatchScheduler.FlushOwedExternalStoreRendersWork();
            if (!fiber.IsMounted) return;
            if (fiber.Reconciler == null) return;
            var mountPoint = fiber.MountPoint;
            if (mountPoint.IsNone) return;
            if (!fiber.Reconciler.HasPendingWork) return;
            if (fiber.IsOffscreen)
            {
                // Held as FlushFiber holds a flush, and left dirty for the same reveal to render: its walk renders a
                // dirty inline fiber it reaches, GeneralPathReconciler.SetPrimaryHidden asks for the render of a dirty
                // one hidden inside an element it reveals, and that render drains the parked pass before it reconciles
                // its own output.
                fiber.IsDirty = true;
                return;
            }

            var resumeContext = fiber.Reconciler.Context;
            if (DiscardsAStalePass(resumeContext)) return;
            FiberWave.Open(resumeContext, fiber);
            var owed = OpenOwedSettleWindow(out var enclosingOwed);
            var pushedOnto = FiberRenderer.PushFiber(fiber);
            var hidden = resumeContext.BatchScheduler.ParkedHiddenPass;
            try
            {
                bool completed;
                try
                {
                    try
                    {
                        completed = hidden?.Resume(fiber, mountPoint, owed) ?? ResumeSlice(fiber, mountPoint, owed);
                    }
                    catch (FiberSuspendSignal)
                    {
                        FiberRenderer.SuspendPassOwner(fiber, fiber.PendingReconcileDrainsTransitionWork);
                        completed = false;
                    }
                    finally
                    {
                        FiberWave.End(resumeContext);
                    }
                    if (completed && hidden == null)
                    {
                        // The commit is now fully applied — run the insertion / layout / passive effects FlushState
                        // deferred while this reconcile was paused. Runs once, only on the terminal chunk.
                        // Bottom-up — descendant effects before this fiber's.
                        FiberEffects.CommitSubtreeEffects(fiber);
                        // Mirror FlushState's settled-flush pass: re-derive registered has- elements so a
                        // time-sliced flush that toggled a descendant's class / controlled value reflects on a
                        // has- ancestor that did not itself reconcile. Scoped to this flush's region (the fiber's
                        // MountPoint subtree) — see RefreshHasVariants.
                        FiberWave.RefreshHasVariants(resumeContext, fiber.MountHost);
                    }
                }
                finally
                {
                    FiberWave.Commit(resumeContext);
                }
                if (completed)
                {
                    // The setState-in-commit guarantee is entry-point-agnostic: this terminal slice's
                    // commits may have invoked callback refs that wrote state (the measure-in-ref
                    // pattern), and the resume runs outside any batch drain — flush now so the write
                    // commits before the frame yields. Safe here: the pass completed (no pending
                    // work) and the reconcile-active bracket was exited by ContinueReconcile above.
                    fiber.Reconciler?.Context.BatchScheduler.FlushImmediateWork();
                }
                FiberEffects.CommitStrandedLayoutWork(resumeContext);
            }
            catch (Exception ex)
            {
                fiber.PendingOldTree = null;
                if (fiber.PendingReconcileDrainsTransitionWork)
                {
                    fiber.SettleTransitionPending();
                    FlushOwedSettleRenders(owed);
                }
                FiberErrorBoundary.OnRenderError(fiber, ex);
            }
            finally
            {
                // MUTANT_SURVIVES(equivalent, line removed): same reason as the restore in FlushState, whose only reader of a list is FlushOwedSettleRenders over the list it was handed.
                s_owedSettleRenders = enclosingOwed;
                FiberRenderer.PopFiber(pushedOnto);
            }
        }

        // React's getNextLanes: a sync or Urgent update interrupts the render in progress, and the render is thrown
        // away; anything else waits for it to commit. A transition of the component that owns the render counts as such
        // an update: in React the isPending update its start dispatches is one, and StartTransition asks for no render
        // of a slot already pending.
        internal static void InterruptParkedPass(ReconcilerContext? context, ComponentFiber? incoming = null,
            bool urgent = false, Reconciler? superseding = null)
        {
            if (context is not { PassSuspended: true, CompletingParkedPass: false, SharedReconcileDepth: 0 }) return;
            var interrupts = urgent || context.ParkedPassIsStale || context.BatchScheduler.ParkedHiddenPass != null
                || (incoming != null && Interrupts(context, incoming));
            if (interrupts && CanRenderAgain(context, superseding)) DiscardParkedPass(context);
            else CompleteParkedPass(context);
        }

        // A parked render no component owns has nothing to ask for it again, so it is completed instead, unless the
        // render that interrupts it is its own Reconciler's, whose new output replaces it.
        private static bool CanRenderAgain(ReconcilerContext context, Reconciler? superseding)
        {
            foreach (var parked in context.ParkedRenders)
            {
                if (!parked.HasPendingWork || ReferenceEquals(parked, superseding)) continue;
                if (parked.Owner == null) return false;
            }
            return true;
        }

        private static bool Interrupts(ReconcilerContext context, ComponentFiber incoming)
        {
            var lanes = incoming.LaneQueue;
            if (lanes.Count == 0) return false;
            if (lanes.Min == FiberUpdatePriority.Urgent) return true;
            if (!lanes.Contains(FiberUpdatePriority.Transition)) return false;
            foreach (var parked in context.ParkedRenders)
            {
                if (ReferenceEquals(parked.Owner, incoming) && parked.HasPendingWork) return true;
            }
            return false;
        }

        private static bool DiscardsAStalePass(ReconcilerContext context)
        {
            if (!context.ParkedPassIsStale && !context.ParkedPassCanGoFurther) return false;
            if (!CanRenderAgain(context, superseding: null)) return false;
            DiscardParkedPass(context);
            return true;
        }

        // Renders what is left of the parked renders without time slicing and commits their pass, ahead of another
        // render of the context. A render that cannot resume (suspended or hidden) has what it recorded committed
        // as it stands.
        internal static void CompleteParkedPass(ReconcilerContext? context)
        {
            if (context is not { PassSuspended: true, CompletingParkedPass: false, SharedReconcileDepth: 0 }) return;
            if (DiscardsAStalePass(context)) return;
            if (context.BatchScheduler.ParkedHiddenPass != null)
            {
                DiscardParkedPass(context);
                return;
            }
            context.CompletingParkedPass = true;
            try
            {
                foreach (var parked in context.ParkedRenders.ToArray())
                {
                    if (!parked.HasPendingWork) continue;
                    if (parked.Owner is { } fiber)
                    {
                        fiber.PendingReconcileBudgetMs = 0;
                        ContinueReconcileWork(fiber, context.BatchScheduler.ImmediateIntake);
                    }
                    else
                    {
                        parked.ContinueReconcileWork(frameBudgetMs: 0);
                    }
                }
                if (context.PassSuspended)
                {
                    FiberWave.Open(context, owner: null);
                    FiberWave.End(context, force: true);
                    FiberWave.Commit(context);
                }
            }
            finally
            {
                context.CompletingParkedPass = false;
            }
        }

        // React throws away a render an update interrupts: nothing it recorded is applied, what it created is
        // released, the fibers are put back as the last commit left them, and the parked components are asked to
        // render again in the transition lane.
        internal static void DiscardParkedPass(ReconcilerContext context)
        {
            if (!context.ResumePass()) return;
            context.ForgetTheGiveUp();
            var hidden = context.BatchScheduler.ParkedHiddenPass;
            hidden?.Interrupt();
            try
            {
                DiscardRecordedPass(context, suspended: false);
            }
            finally
            {
                hidden?.QueueTheRest();
            }
        }

        // React commits nothing of a render that suspends with no boundary to catch it: the screen keeps what it
        // showed, and every update of that render waits with the one that suspended. With a boundary to show its
        // fallback, the updates render again with it.
        internal static void DiscardSuspendedPass(ReconcilerContext context)
        {
            context.ResumePass();
            var (owner, boundary) = context.SuspendedPass!.Value;
            context.SuspendedPass = null;
            var inTransition = context.SuspendedInTransition;
            if (boundary == null)
            {
                foreach (var read in context.ReadsStoppedAt()) context.HeldUpdates.WaitFor(read, inTransition);
            }
            context.WaveSuspends.Clear();
            DiscardRecordedPass(context, suspended: boundary == null);
            if (owner.IsDisposed || !owner.IsMounted) return;
            if (boundary != null)
            {
                if (owner.LaneQueue.Count == 0) Enrol(owner, FiberUpdatePriority.Normal);
                RequestSuspenseRetry(
                    boundary, inTransition ? SuspendedPrimary.Stops : SuspendedPrimary.StopsThenRendersOn);
            }
            // The host of a VirtualList whose range suspended had no update of its own.
            else if (!context.HeldUpdates.Holds(owner, inTransition) && owner.LaneQueue.Count == 0)
            {
                context.HeldUpdates.Hold(owner, FiberUpdatePriority.Normal);
            }
            // A read can have settled in a slice behind the one that suspended on it.
            context.HeldUpdates.ReleaseSettled();
        }

        private static void DiscardRecordedPass(ReconcilerContext context, bool suspended)
        {
            var pass = context.Pass;
            List<(ComponentFiber Fiber, FiberLanesBefore Before, bool ContextMarked)> lanes;
            pass.Discarding = true;
            try
            {
                lanes = ReleaseRecordedPass(context, pass, suspended);
            }
            finally
            {
                pass.RestoreLogs();
                pass.Discarding = false;
            }
            RestoreLanes(context, lanes, suspended);
            context.RunWhatWaitedForThePass();
        }

        private static List<(ComponentFiber Fiber, FiberLanesBefore Before, bool ContextMarked)> ReleaseRecordedPass(
            ReconcilerContext context, ReconcilePass pass, bool suspended)
        {
            var parked = context.ParkedRenders.ToArray();
            var interrupted = new List<ComponentFiber>();
            foreach (var reconciler in parked)
            {
                if (!reconciler.HasPendingWork) continue;
                if (reconciler.Owner is { } fiber)
                {
                    interrupted.Add(fiber);
                    fiber.PendingReconcileBudgetMs = 0;
                    fiber.PendingReconcileDrainsTransitionWork = false;
                }
            }
            var mounted = new List<MountedInPass>(pass.Mounted);
            context.CarriedReads.Carry(
                mounted, !suspended || context.SuspendedInTransition);
            pass.TakeBackDownTo(0);
            foreach (var fiber in interrupted) context.BatchScheduler.ForgetParkedPass(fiber);
            context.DeferredInlineLayoutEffectFibers.Clear();
            context.PendingDrainLayoutEffects.Clear();
            context.PendingZLayerResorts.Clear();
            var created = new HashSet<HostInstance>();
            foreach (var reconciler in parked) reconciler.DiscardParkedDiff(created);
            created.UnionWith(ChildListWrites.Abandon(pass));
            context.ParkedRenders.Clear();
            var lanes = pass.Journal.Discard();
            context.PendingCaughtErrorReports.RemoveAll(report => pass.Journal.IsCatchOfThisPass(report.Sequence));
            pass.Failures.Clear();
            pass.HeldCaptures.Clear();
            pass.HoldsCaptures = false;
            foreach (var fiber in interrupted)
            {
                if (fiber.PendingOldTree != null) fiber.PreviousTree = fiber.PendingOldTree;
                fiber.PendingOldTree = null;
            }
            context.WaveHasVariantRegions.Clear();
            context.TreeRestyleSeeds.Clear();
            context.PendingPortalMounts.Clear();
            context.PendingSettles.Clear();
            context.RetriesOwed.Clear();
            context.DropBoundaryReproductions();
            context.CleanedElements.Clear();
            // Ahead of the release below, which returns to the pools what the pass created.
            context.PendingPoolReturns.Clear();
            context.PendingHostPlaceholders.Clear();
            context.DeclaringResolveMisses.Clear();
            context.Root!.ReleaseDiscardedCreations(created);
            context.ComponentRegistry.DisposeMounts(mounted);
            FiberEffects.ReleaseHoldsOfDiscardedPass(context);
            return lanes;
        }

        // The work each fiber had as the discarded pass reached it, asked for again, but for the lanes of a pass a
        // suspend gave up, which wait for the read with it.
        internal static void RestoreLanes(
            ReconcilerContext context,
            List<(ComponentFiber Fiber, FiberLanesBefore Before, bool ContextMarked)> lanes, bool suspended)
        {
            foreach (var (fiber, before, contextMarked) in lanes)
            {
                if (fiber.IsDisposed || !fiber.IsMounted) continue;
                var pending = before.Queue;
                fiber.PendingReconcileBudgetMs = 0;
                fiber.PendingReconcileDrainsTransitionWork = false;
                if (!contextMarked) pending.UnionWith(fiber.LaneQueue);
                var updated = fiber.LanesOfScheduledUpdates();
                if (fiber.Lanes is { WaitsForActions: true }) updated.Remove(FiberUpdatePriority.Transition);
                pending.UnionWith(updated);
                var transition = contextMarked ? before.Transition : before.Transition.JoinedBy(TransitionBefore.Of(fiber.Lanes));
                fiber.Lanes?.Queue.Clear();
                var dirty = before.IsDirty || (fiber.IsDirty && !contextMarked);
                fiber.IsDirty = false;
                context.BatchScheduler.Remove(fiber);
                for (var lane = FiberUpdatePriority.Urgent; lane <= FiberUpdatePriority.Transition; lane++)
                {
                    // One that waits already goes on waiting: enrolled, it would stop at its read again, and give up
                    // the wave that gave this one up.
                    if (!pending.Contains(lane) || context.HeldUpdates.Holds(fiber, lane)) continue;
                    if (context.ActivityGivenUp is { } activity)
                    {
                        context.HeldUpdates.HoldHidden(activity, fiber, lane);
                        continue;
                    }
                    if (suspended && (lane == FiberUpdatePriority.Transition) == context.SuspendedInTransition)
                    {
                        context.HeldUpdates.Hold(fiber, lane);
                        continue;
                    }
                    Enrol(fiber, lane);
                    if (lane == FiberUpdatePriority.Transition) transition.WriteTo(fiber.Lanes!);
                }
                // Dirty with no lane, as a context change leaves the consumers its walk reaches.
                if (dirty && pending.Count == 0) fiber.IsDirty = true;
                fiber.RetryLanes = before.RetryLanes;
                fiber.RetryBodyLanes = before.RetryBodyLanes;
                fiber.RetriedPrimary = before.RetriedPrimary;
            }
        }

        private static double ResumeBudget(ComponentFiber fiber)
        {
            var scheduler = fiber.Reconciler!.Context.BatchScheduler;
            var whole = scheduler.RendersHiddenTier ? !scheduler.SlicesHiddenTier : FiberLane.IsTransitionExpired(fiber);
            return whole ? FiberLane.FrameBudgetMs : fiber.PendingReconcileBudgetMs;
        }

        // Resumes the parked slice and, where the pass completes, settles the transition it landed and renders what that
        // settle owes, ahead of the effect commit. Returns whether the pass completed.
        internal static bool ResumeSlice(
            ComponentFiber fiber, HostInstance mountPoint, List<ComponentFiber> owed)
        {
            // Resume at the budget the starting lane chose so a Transition slice keeps time-slicing.
            // An inline-mount fiber commits its child-count delta incrementally across resume slices, so
            // each slice's delta must be propagated here exactly as the initial RenderAndReconcile pass
            // does — otherwise the recorded starts behind this fiber, and the captured slotStart of a
            // fiber parked there, go stale against the rows this slice just inserted / removed.
            // The resumed slice can still expand components, so it answers the deferred-commit question
            // the same way the pass that parked it did — see PendingReconcileDrainsTransitionWork.
            var wasRenderingTransitionLane = IsRenderingTransitionLane;
            var wasTransitionDrainFiber = TransitionDrainFiber;
            var wasRenderLane = RenderLane;
            var (wasUpdate, wasHiddenLanes) = (IsRenderingAnUpdate, HiddenLanes);
            (IsRenderingAnUpdate, HiddenLanes) = (true, default);
            IsRenderingTransitionLane = fiber.PendingReconcileDrainsTransitionWork;
            TransitionDrainFiber = fiber.PendingReconcileDrainsTransitionWork ? fiber : null;
            RenderLane = RenderLaneOf(FiberUpdatePriority.Normal,
                fiber.PendingReconcileDrainsTransitionWork || fiber.Reconciler!.Context.BatchScheduler.RendersHiddenTier);
            // A resume continues the pass whose output is already this fiber's PreviousTree, so the
            // children it reaches are stamped against that array exactly as the slice that parked
            // stamped the ones it reached. Without it they are stamped against nothing, and
            // ComponentFiber.SourceTree owns what that costs them.
            var resumeContext = fiber.Reconciler!.Context;
            var enclosingFiberTree = resumeContext.CurrentFiberTree;
            resumeContext.CurrentFiberTree = fiber.PreviousTree;
            resumeContext.SuspendDeclinedByRevealedBoundary = false;
            // A resume has no walk of this fiber's ancestors on the stack to have pushed the Providers above
            // it, so they go back on the cursor for the rows this slice renders, as RenderAndReconcile puts
            // them there for the slice that parked.
            var contextSpine = FiberContextSpine.Push(fiber);
            var enclosingFrame = resumeContext.ComponentContextStack.EnterFrame(null);
            try
            {
                using var portal = new FiberCommitWork.PortalScope(resumeContext, fiber);
                if (fiber.IsInlineMounted)
                {
                    // Logical (container-blind) count, not raw childCount: this same ContinueReconcile call
                    // now also places any Portal / z-layer mount this slice enqueued (see Reconciler.
                    // ContinueReconcile), and a first-of-its-sign container that creates or removes
                    // would otherwise leak its own +-1 into this fiber's delta exactly like
                    // FiberCommitWork.ReconcileOwnRows's own measurement — see
                    // LogicalMountPointChildCount.
                    var slice = new FiberCommitWork.RowCountWindow(fiber);
                    fiber.Reconciler.ContinueReconcileWork(ResumeBudget(fiber));
                    resumeContext.HostCommit.CloseRows(fiber, slice);
                }
                else
                {
                    fiber.Reconciler.ContinueReconcileWork(ResumeBudget(fiber));
                }
            }
            finally
            {
                contextSpine.Unwind();
                resumeContext.ComponentContextStack.ExitFrame(enclosingFrame);
                resumeContext.CurrentFiberTree = enclosingFiberTree;
                IsRenderingTransitionLane = wasRenderingTransitionLane;
                TransitionDrainFiber = wasTransitionDrainFiber;
                RenderLane = wasRenderLane;
                (IsRenderingAnUpdate, HiddenLanes) = (wasUpdate, wasHiddenLanes);
            }

            // Null once the slice has disposed this fiber, which a boundary above does when it swaps in its
            // fallback for an error a row of the slice threw. That ends the pass, as FlushFiber's own check
            // reads it.
            if (fiber.Reconciler?.HasPendingWork == true)
            {
                ScheduleNextSlice(mountPoint, fiber);
                return false;
            }
            if (resumeContext.SuspendDiscardsWave) return false;
            fiber.PendingOldTree = null;
            if (fiber.PendingReconcileDrainsTransitionWork) fiber.SettleTransitionPending();
            // Ahead of the effect commit, so its layout effects read the holders without the entries the settle
            // took down.
            FlushOwedSettleRenders(owed);
            return true;
        }

        // Kept out of ContinueReconcile, whose every call would otherwise build this closure
        // (RenderCommitAllocationTests).
        private static void ScheduleNextSlice(HostInstance mountPoint, ComponentFiber fiber)
        {
            var host = HostSchedulers.For(fiber);
            host.Schedule(mountPoint, () => host.Run(mountPoint, fiber, ContinueReconcile));
        }


        // Wrapper that runs internal SetState at Transition priority.
        // UseState setters (etc.) called during updates are scheduled on the lowest-priority Lane, whichever
        // fiber owns the state slot they write, short of those called where a commit or passive flush it runs
        // has set the transition aside (SetTransitionsAside).
        // A re-entrant call on the SAME slot joins the call that owns it: the inner call runs its updates at
        // Transition priority but does not start a new transition or independently clear isPending. A call on
        // a different slot is a concurrent transition and owns its own pending flag, whether or not another
        // slot's transition is in flight.
        // fiber: Fiber whose transition slot tracks this call's pending state.
        // updates: Action whose state mutations should run at Transition priority. Must not be null.
        public static void StartTransition(ComponentFiber fiber, HookTransitionSlot slot, Action updates)
        {
            if (updates == null) throw new ArgumentNullException(nameof(updates));

            // The scope opens here too — classification is ambient, so a starter that outlived its component
            // still marks what its callback writes on live ones. Only the pending bookkeeping below is
            // skipped: the flag is read during a render, and a disposed component has none left.
            if (fiber.IsDisposed)
            {
                // React catches the callback's error whatever the fiber, and its dispatch to one that has
                // unmounted does nothing, so the error goes nowhere.
                try
                {
                    RunInTransitionScope(slot, updates);
                }
                catch (Exception)
                {
                }
                return;
            }

            var opensTransition = !slot.HasActiveOwner;
            if (opensTransition)
            {
                slot.IsPending = true;
                slot.OwnerGeneration++;
            }
            var ownerGeneration = slot.OwnerGeneration;
            slot.OwnerDepth++;
            ExceptionDispatchInfo? failure = null;
            try
            {
                RunInTransitionScope(slot, updates);
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                if (slot.OwnerGeneration == ownerGeneration)
                {
                    RecordOutcome(fiber, slot, Dispatch(slot), failure);
                    slot.LeaveOwner();
                    if (!slot.HasActiveOwner && !slot.HasQueuedWork) QueueTheClear(fiber, slot);
                    if (opensTransition) RequestPendingRender(fiber, slot);
                }
            }
        }

        // React renders isPending = true on the sync lane before the transition's own render, through the
        // optimistic update startTransition dispatches ahead of the callback (ReactFiberHooks.js:
        // startTransition, dispatchOptimisticSetState). Asked as the call that opened the transition hands control
        // back. Both callers have checked that the call still owns the slot, which an unmount takes away, so the fiber
        // is mounted here. React bails out of that render where the flag is lit already, so its commit runs no effect
        // of the component: one that starts a transition from an effect without dependencies would otherwise ask again
        // inside each commit.
        private static void RequestPendingRender(ComponentFiber fiber, HookTransitionSlot slot)
        {
            if (!slot.LastRenderedPending) ScheduleRerender(fiber, FiberUpdatePriority.Urgent);
        }

        // React queues the update that clears isPending in the transition's lane whatever the callback did. Beside writes
        // the render of that lane clears the flag with them (HookTransitionSlot.ReadPending); with none, the clear is
        // the transition's work, enrolled as a write of the declaring component is.
        private static void QueueTheClear(ComponentFiber fiber, HookTransitionSlot slot)
        {
            fiber.EnrolTransitionSlot(slot);
            RequestRenderOfTransition(fiber);
        }

        // The last writer of a transition unmounting takes its write, and the flag still waits for the actions.
        internal static bool LeavesTheClearToTheActions(HookTransitionSlot slot, ComponentFiber writer)
        {
            var declaring = slot.DeclaringFiber;
            if (!TransitionsWaitForActions || !slot.IsPending || slot.HasActiveOwner || slot.HasQueuedWork) return false;
            if (ReferenceEquals(declaring, writer) || declaring.IsDisposed || !declaring.IsMounted) return false;
            QueueTheClear(declaring, slot);
            return true;
        }

        // React's startTransition catches the callback's error and dispatches it as the isPending update, so the
        // declaring component throws it from its Transition-lane render to the boundary above it, and the caller
        // never sees it. That update takes its place in the queue where the callback returns, an async action's
        // too, whose settlement only resolves it later, so the outcome rendered is that of the call whose callback
        // returned last: a later return takes down an error not yet rendered, and an action settling behind a
        // later return writes nothing.
        private static int Dispatch(HookTransitionSlot slot)
        {
            slot.PendingError = null;
            return ++slot.OutcomeSequence;
        }

        private static void RecordOutcome(
            ComponentFiber fiber, HookTransitionSlot slot, int sequence, ExceptionDispatchInfo? failure)
        {
            if (failure == null || sequence != slot.OutcomeSequence)
            {
                return;
            }
            slot.PendingError = failure;
            RequestRenderOfTransition(fiber);
        }

        private static void MarkTransitionWorkQueued(ComponentFiber fiber)
        {
            foreach (var slot in OpenTransitionScopes)
            {
                // An unmount driven from inside the callback releases the slots of the fiber it tears down
                // (ComponentFiber.ReleaseTransitionSlotOwnership), and a released slot is one a remount hands
                // to the next transition — which would then wait on an enrolment its own callback never made.
                if (!slot.HasActiveOwner)
                {
                    continue;
                }
                fiber.EnrolTransitionSlot(slot);
            }
        }

        private static void RunInTransitionScope(HookTransitionSlot slot, Action body)
        {
            OpenTransitionScopes.Add(slot);
            AwaitContinuationGate.OpenScopes = TransitionCallbacksRunning;
            try
            {
                body();
            }
            finally
            {
                OpenTransitionScopes.RemoveAt(OpenTransitionScopes.Count - 1);
                AwaitContinuationGate.OpenScopes = TransitionCallbacksRunning;
                ScheduleDeferredAwaitContinuations();
            }
        }

        // The async starter runs its callback through this overload and awaits the returned task outside the
        // scope, so the transition covers everything the callback runs before it first suspends — not
        // everything before its first `await`, which is a different boundary whenever the awaited task had
        // already completed. UseTransitionTests holds both sides of that difference. Awaiting inside would
        // extend the scope across every await the action takes.
        private static T RunInTransitionScope<T>(HookTransitionSlot slot, Func<T> body)
        {
            OpenTransitionScopes.Add(slot);
            AwaitContinuationGate.OpenScopes = TransitionCallbacksRunning;
            try
            {
                return body();
            }
            finally
            {
                OpenTransitionScopes.RemoveAt(OpenTransitionScopes.Count - 1);
                AwaitContinuationGate.OpenScopes = TransitionCallbacksRunning;
                ScheduleDeferredAwaitContinuations();
            }
        }

        // Asynchronous StartTransition (an async callback: StartTransition(async () => ...)).
        // isPending stays true across every await inside asyncUpdates, and until no action is in flight
        // (TransitionsWaitForActions). It is cleared once every fiber its callback enrolled has then discharged that
        // work — by committing it, by unmounting, or by the scheduler dropping its lanes at the update-depth
        // cap. Unmounting the declaring component clears the flag ahead of any of that, the release taking
        // the slot off this call (ReleaseTransitionSlotOwnership). The
        // updates the action makes before it first suspends are scheduled on the Transition lane (see
        // RunInTransitionScope for where that boundary falls), short of those made where a commit or passive flush
        // it runs has set the transition aside; reaching it past a suspension means wrapping
        // those updates in a further StartTransition call, which joins this transition. A call on another
        // slot does not.
        // fiber: Fiber whose transition slot tracks this call's pending state.
        // asyncUpdates: Async action whose run up to its first suspension is at Transition priority. Must not
        // be null.
        // A task that completes when asyncUpdates has fully run.
        public static async VelvetTask StartTransition(
            ComponentFiber fiber, HookTransitionSlot slot, Func<VelvetTask> asyncUpdates)
        {
            if (asyncUpdates == null) throw new ArgumentNullException(nameof(asyncUpdates));

            // Same disposed guard as the sync overload: the scope, without the flag or the error. The action is
            // still counted, since the count follows the task and not the component.
            if (fiber.IsDisposed)
            {
                var disposedEpoch = CountAsyncActionIn();
                try
                {
                    await RunInTransitionScope(slot, asyncUpdates);
                }
                catch (Exception)
                {
                }
                finally
                {
                    CountAsyncActionOut(disposedEpoch);
                }
                return;
            }

            var opensTransition = !slot.HasActiveOwner;
            if (opensTransition)
            {
                slot.IsPending = true;
                slot.OwnerGeneration++;
            }
            // While the action is awaiting (before its setState calls land) the fiber can be entirely
            // clean, and a drain callback armed earlier that fires on that clean fiber must not read the
            // empty lane queue as this transition having settled (see SettleTransitionPending).
            slot.AsyncOwnerDepth++;
            var countEpoch = CountAsyncActionIn();
            slot.OwnerDepth++;
            var ownerGeneration = slot.OwnerGeneration;
            var sequence = 0;
            ExceptionDispatchInfo? failure = null;
            try
            {
                // The call stays inside the try: asyncUpdates need not be an async method, and one that is not
                // can throw before handing a task back, which must still reach the release below.
                VelvetTask action;
                try
                {
                    action = RunInTransitionScope(slot, asyncUpdates);
                }
                finally
                {
                    sequence = Dispatch(slot);
                    if (opensTransition && slot.OwnerGeneration == ownerGeneration) RequestPendingRender(fiber, slot);
                }
                await action;
            }
            catch (Exception ex)
            {
                // React chains the action's rejection into the isPending update; an unmount in the meantime
                // leaves it nowhere to go, which the generation test below drops it for.
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                CountAsyncActionOut(countEpoch);
                // An unmount forces the release this task can no longer perform, so a task settling afterwards
                // must not write over whatever took the slot since — see ReleaseTransitionSlotOwnership.
                if (slot.OwnerGeneration == ownerGeneration)
                {
                    RecordOutcome(fiber, slot, sequence, failure);
                    slot.AsyncOwnerDepth--;
                    slot.LeaveOwner();
                    // A render while the action ran showed the flag lit without asking for the one that clears it.
                    if (slot.LastRenderedPending && !slot.HasActiveOwner && slot.HasQueuedWork) RequestRenderOfTransition(fiber);
                    if (!slot.HasActiveOwner && !slot.HasQueuedWork) QueueTheClear(fiber, slot);
                }
            }
        }
    }
}
