#nullable enable
using System;
using Unity.Profiling;
using UnityEngine.UIElements;

namespace Velvet
{
    // Static reconciler / renderer for Velvet function components.
    // A set of static methods taking a fiber as argument drives render / commit and fiber lifecycle.
    // Holds no per-component class instance; all state is aggregated on ComponentFiber.
    // Public entry points: CreateRoot (V.Mount path), CreateChild (ComponentRegistry path),
    // Mount, Unmount, Dispose.
    // RenderAndReconcile orchestrates the per-render work-state machine but delegates the two phases:
    // the render phase (body invocation, render-phase loop) lives in FiberBeginWork, with the hook-count
    // check in HookCountSentinel, and the commit phase (host-tree application + inline-slot geometry) in
    // FiberCommitWork.
    // Re-render-request intake and lane scheduling (the work-loop driver) live in FiberWorkLoop;
    // context value changes route through RequestRenderForContext here, and async resolves through
    // NotifyAsyncResourceCompleted.
    internal static class FiberRenderer
    {
        // Profiler marker that encompasses Render + Reconcile.
        // In the profiler, the parent/child structure is Velvet.Render > Velvet.Reconcile.
        private static readonly ProfilerMarker s_renderMarker = new("Velvet.Render");

        // Cached static method-group delegate to eliminate per-fiber delegate allocation.
        // Assigned to ComponentFiber.RequestRenderForContextHandler during Fiber initialization in
        // CreateRoot / CreateChild.
        private static readonly Action<ComponentFiber> s_requestRenderForContextHandler = RequestRenderForContext;

        #region Factory

        // Creates a root fiber on the V.Mount path. MountedTree retains this return value.
        // body: Function-component body that produces the VNode tree on each render.
        // isErrorBoundary: When true, marks this fiber as eligible to catch child render exceptions.
        // The created root ComponentFiber, not yet mounted.
        public static ComponentFiber CreateRoot(Func<VNode> body, bool isErrorBoundary = false)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            return new ComponentFiber
            {
                Body = body,
                IsErrorBoundary = isErrorBoundary,
                RequestRenderForContextHandler = s_requestRenderForContextHandler,
            };
        }

        // Creates a child fiber on the ComponentRegistry path. The created fiber is not yet attached to a tree.
        // The caller should attach it to a tree (e.g. via ComponentFiber.AppendChild) before calling
        // Mount.
        // body: Function-component body that produces the VNode tree on each render.
        // isErrorBoundary: When true, marks this fiber as eligible to catch child render exceptions.
        // The created child ComponentFiber, not yet attached or mounted.
        public static ComponentFiber CreateChild(Func<VNode> body, bool isErrorBoundary = false)
            => CreateRoot(body, isErrorBoundary);

        #endregion

        #region Lifecycle

        // Attaches the fiber to mountPoint and runs the initial render + layout effects.
        // fiber: Fiber to mount. Must not already be mounted.
        // mountPoint: VisualElement that hosts the rendered tree. Must not be null.
        // sharedContext: see SetupMount.
        // onCaughtError, onUncaughtError, motionClock: read only where this mount makes the context.
        public static void Mount(
            ComponentFiber fiber, VisualElement mountPoint, ReconcilerContext? sharedContext = null,
            Action<Exception, ErrorInfo>? onCaughtError = null, MotionClock? motionClock = null,
            Action<Exception, ErrorInfo>? onUncaughtError = null)
        {
            if (mountPoint == null) throw new ArgumentNullException(nameof(mountPoint));
            var context = sharedContext ?? fiber.Parent?.Reconciler?.Context;
            if (context != null) SetupMount(fiber, mountPoint.AsInstance(), context);
            else
            {
                SetupRoot(fiber, callbacks => new UIToolkitHost((Reconciler)callbacks, mountPoint, motionClock),
                    onCaughtError, onUncaughtError);
            }
            RenderMounted(fiber);
        }

        internal static void MountWork(ComponentFiber fiber, HostInstance mountPoint, ReconcilerContext sharedContext)
        {
            SetupMount(fiber, mountPoint, sharedContext);
            RenderMountedWork(fiber, opensWave: false);
        }

        private static void RenderMounted(ComponentFiber fiber)
        {
            if (FiberExecutionContext.IsSet)
            {
                HoldFirstRender(fiber);
                return;
            }
            FiberExecutionContext.Enter(fiber.Reconciler!.Context.BatchScheduler, fiber,
                static mounted => RenderMountedWork(mounted, opensWave: true));
        }

        // As React's root.render() only schedules while a root renders or commits.
        internal static void HoldFirstRender(ComponentFiber fiber)
            => FiberExecutionContext.Hold(FiberExecutionContext.Request.Mount, fiber, fiber.Reconciler!.Context.BatchScheduler,
                fiber, static held =>
                {
                    if (!held.IsDisposed && held.Reconciler != null) RenderMounted(held);
                });

        // opensWave: a door runs this, so the mount is a wave of its own (FiberWave); the sub-work of an entry on the
        // stack, a wrapper-mounted child or a VirtualList row, renders into whatever encloses it.
        internal static void RenderMountedWork(ComponentFiber fiber, bool opensWave)
        {
            var context = fiber.Reconciler!.Context;
            if (opensWave)
            {
                FiberWave.Open(context, fiber);
                context.Pass.Journal.RecordFirstRender(fiber);
            }
            try
            {
                try
                {
                    RenderAndReconcile(fiber);
                    // As a flush refreshes its region (FiberWorkLoop.CommitFlushedFiber). Sub-work renders into what
                    // encloses it, whose own end refreshes.
                    if (opensWave) FiberWave.RefreshHasVariants(context, fiber.MountHost);
                }
                finally
                {
                    if (opensWave) FiberWave.End(context);
                }
                FiberEffects.CommitSubtreeEffects(fiber);
            }
            finally
            {
                if (opensWave) FiberWave.Commit(context);
            }
            FiberEffects.CommitStrandedLayoutWork(context);
            // The setState-in-commit guarantee is entry-point-agnostic: a callback ref or layout
            // effect that writes state during THIS mount (the measure-in-ref pattern) must commit
            // before the caller regains control, exactly as a drain-driven flush loops until quiet —
            // otherwise the first painted frame shows the pre-write state. A mount inside a VirtualList
            // range render has no write to flush, its layout work being held for the range
            // (IReconcilerBridge.HoldRowLayoutEffects), and what the queue holds there — the updates the passive
            // flush its entry started with scheduled among them — is the scheduler's to drain, not this row's.
            if (context.HeldRowLayoutEffects.Count == 0) fiber.Reconciler?.Context.BatchScheduler.FlushImmediateWork();
        }

        // Inline-mount variant for wrapper-less fibers. The fiber's render output is held on the
        // fiber's ComponentFiber.PreviousTree for the caller (typically
        // GeneralPathReconciler.ExpandInlineRecursive) to incorporate into the parent expansion;
        // no Reconcile is issued from the fiber itself. The caller is responsible for placing the
        // output VEs into parent.children at slotStart.
        // sharedContext: see SetupMount.
        public static void MountInline(ComponentFiber fiber, HostInstance parent, int slotStart, ReconcilerContext sharedContext)
        {
            SetupMount(fiber, parent, sharedContext);
            fiber.IsInlineMounted = true;
            fiber.MountSlotStart = slotStart;
            RenderAndReconcile(fiber, deferReconcile: true);
            // Layout effects setup runs AFTER the DOM mutations are committed for
            // the entire subtree. Inline-mount
            // defers child CreateElement to the parent expansion, which happens AFTER MountInline
            // returns, and the ref setups it queues attach in the layout commit
            // (FiberRefPlacement), so running LayoutEffects here would observe
            // stale (null) refs. Push the fiber onto the deferred stack and let the top-level
            // reconcile entry drain it (LIFO = bottom-up) before its own layout-effect commit so the
            // root commits last.
            var mountContext = fiber.Reconciler!.Context;
            mountContext.DeferredInlineLayoutEffectFibers.Push((fiber, mountContext.CurrentPass));
            FiberEffects.ScheduleRunEffects(fiber);
        }

        // Synchronously re-renders an already-mounted fiber into the caller's batch pass and settles
        // it there — the caller (parent expansion) sees the fresh ComponentFiber.PreviousTree, and the lanes
        // that render satisfied are un-enrolled. An inline fiber leaves its output to the caller's expansion; a
        // VirtualList's component row reconciles its own into the element the list mounted it in. One entry point
        // rather than two, because the render opens the window the settle reads and a settle reached without one
        // retains against whatever was requested since the last window closed.
        //
        // Like MountInline it skips nothing but SetupMount (already initialized) on the render side; unlike
        // MountInline it settles, since a fiber that was already mounted can have lanes pending that this
        // render just satisfied. Effects are pushed onto the shared deferred drain so the top-level
        // reconcile entry runs them bottom-up with the rest of the subtree: a deps-changed effect must run
        // its prior cleanup + new setup during the layout-effect commit; staged effects would otherwise be
        // cleared by the next RenderAndReconcile without running.
        internal static void SubsumeFiberIntoThisPass(ComponentFiber fiber)
        {
            if (!fiber.IsMounted)
            {
                throw new InvalidOperationException(
                    "FiberRenderer.SubsumeFiberIntoThisPass: fiber must already be mounted.");
            }
            fiber.Reconciler?.Context.Pass.Journal.RecordLanes(fiber);
            fiber.OpenSubsumedRenderWindow();
            RenderAndReconcile(fiber, deferReconcile: fiber.IsInlineMounted);
            // The render above can dispose this fiber, which nulls Reconciler — RenderAndReconcile's own
            // post-render arm reads the field for that same reason and names the cascade that does it.
            // There is then no pass left to subsume into: the two effect queues below would stage a layout
            // effect and a paint-tick effect against a disposed fiber.
            var subsumedReconciler = fiber.Reconciler;
            if (subsumedReconciler == null) return;
            var subsumedContext = subsumedReconciler.Context;
            subsumedContext.DeferredInlineLayoutEffectFibers.Push((fiber, subsumedContext.CurrentPass));
            FiberEffects.ScheduleRunEffects(fiber);
            SettleSubsumedFiber(fiber);
        }

        // Settles a fiber that the render above just subsumed into the ancestor's batch pass. Every update
        // pending BEFORE that render coalesces into it, except the state updates of lanes the pass does not
        // render, which the hook that skipped each asks for again: the render ran with the state of the lanes it
        // renders, so those lanes are satisfied at once. It un-enrolls every lane the render did not itself ask for
        // again, and when that empties the queue it
        // also clears the dirty flag and the transition-pending slots and drops the fiber from BOTH
        // batch-scheduler tiers, so a later drain does not independently re-process it — without which a
        // higher-priority lane queued on the child (e.g. Transition on the delayed tier) would be stranded
        // and silently dropped by FlushState's not-dirty early-return.
        //
        // A lane the render itself requested is not one that render satisfied, and survives. What it requested
        // has to be recorded as the render runs rather than derived from a before-image of the queue, because
        // a request that coalesces onto an already-pending lane leaves no trace in the mask — see
        // FiberLaneSet.RetainAll. A body scheduling during its own render is the reachable case
        // (UseDeferredValue re-queues its Transition lane on every render that is not the deferred commit),
        // and losing it left a deferred value fed from a prop never committing at all.
        private static void SettleSubsumedFiber(ComponentFiber fiber)
        {
            // Direct field access through Lanes (not the fiber.LaneQueue read accessor): EnsureLanes would
            // allocate a LaneState for the lane-less majority of subsumed fibers (every non-memoized child
            // re-render lands here), defeating the documented lazy-allocation invariant, and a FiberLaneSet
            // handed back by a property getter is a copy — RetainAll() through it would mutate a throwaway
            // value instead of the backing queue.
            if (fiber.Lanes != null)
            {
                // A retry asked for in a lane this render does not include is still to be made.
                var kept = fiber.RetryLanes;
                kept.ExceptWith(FiberWorkLoop.RenderedLanes);
                kept.UnionWith(fiber.Lanes.LanesRequestedSinceReset);
                fiber.Lanes.Queue.RetainAll(kept);
                fiber.Lanes.LanesRequestedSinceReset.Clear();
                fiber.RetryLanes.RetainAll(fiber.LaneQueue);
                fiber.RetryBodyLanes.RetainAll(fiber.LaneQueue);
            }

            if (fiber.LaneQueue.Count > 0)
            {
                // Re-enrol, for two reasons the surviving lane cannot tell apart here. A drain empties its
                // tier's pending set before flushing any fiber, so when the settle runs inside one, an
                // enrolment predating that pass is already gone. And a fiber that was dirty carrying only
                // Normal was enrolled on the immediate tier alone: a Transition request satisfies neither
                // term of ScheduleRerender's escalation check, so it scheduled nothing, and RetainAll has
                // just dropped the Normal that was holding the only enrolment it had.
                // ScheduleFlush dedups, so asking unconditionally costs nothing when the lane has a tier.
                // Set only where it is not: the setter has a retry kept above render the body.
                if (!fiber.IsDirty) fiber.IsDirty = true;
                FiberWorkLoop.ScheduleFlush(fiber, fiber.LaneQueue.Min);
                // A surviving Transition lane keeps isPending lit only for the slot that queued it. The
                // lane is what the render asked for again, so it may equally be a UseDeferredValue's, and
                // reading the lane alone held the flag up until that unrelated deferral drained.
                fiber.ClearSettledTransitionPending();
                return;
            }

            fiber.IsDirty = false;
            fiber.SettleTransitionPending();
            fiber.Reconciler?.Context.BatchScheduler.Remove(fiber);
        }

        // sharedContext: the ReconcilerContext this fiber must join, when its creator already knows
        // one authoritatively — ComponentRegistry passes its own _ctx here (both its inline and
        // wrapper-mounted GetOrCreate paths), since a fiber it creates always belongs to that
        // context regardless of tree position. Deriving the context from fiber.Parent?.Reconciler?.Context
        // instead is unreliable: fiber.Parent is only set when _ctx.FiberStack.Current was non-null at
        // AppendChild time, which requires an ancestor fiber's render to already be in progress
        // (RenderAndReconcile / TryCatch push it). A bare Reconciler.Reconcile() call — not driven
        // through V.Mount, e.g. a hand-authored tree in a test — has nothing on FiberStack, so a nested
        // ComponentNode's fiber.Parent stays null even though ComponentRegistry itself is unambiguously
        // running inside a real, non-orphaned context. Falling back to bootstrapping a fresh, unrelated
        // Reconciler+ReconcilerContext there silently detaches the fiber from the caller's registries /
        // FiberStack / IsAborted flag.
        private static void SetupMount(ComponentFiber fiber, HostInstance mountPoint, ReconcilerContext sharedContext)
        {
            RefuseMounted(fiber);
            if (mountPoint.IsNone) throw new ArgumentNullException(nameof(mountPoint));
            Join(fiber, new Reconciler(sharedContext), mountPoint);
            // A Reconciler built on its own has no container to read the theme from.
            if (sharedContext.ThemeRoot == null && sharedContext.HostConfig is UIToolkitHost host)
            {
                var inTheTree = mountPoint.Value is PortalContainer portal ? portal.Placeholder : mountPoint;
                host.ReadThemeFrom(inTheTree.Element());
            }
        }

        // Mounts fiber as the root of a tree of its own, on the host makeHost builds.
        // onCaughtError, onUncaughtError: written before the render that follows, since that first render can already
        // throw into a boundary.
        internal static void SetupRoot(ComponentFiber fiber, Func<IHostCallbacks, HostConfig> makeHost,
            Action<Exception, ErrorInfo>? onCaughtError, Action<Exception, ErrorInfo>? onUncaughtError)
        {
            RefuseMounted(fiber);
            var reconciler = new Reconciler(makeHost);
            var context = reconciler.Context;
            var container = context.HostConfig.Container;
            Join(fiber, reconciler, container);
            // The batch scheduler registers its single drain callback on a tree-stable anchor: the
            // host's container. A descendant's MountPoint may detach from the panel (route change /
            // conditional render) before the next frame, which would stop a scheduled item registered
            // on it and strand still-mounted fibers that joined the same batch. The container
            // outlives every descendant in the tree, so a callback registered on it always fires.
            context.BatchScheduler.SetAnchor(container);
            if (onCaughtError != null) context.OnCaughtError = onCaughtError;
            if (onUncaughtError != null) context.OnUncaughtError = onUncaughtError;
        }

        private static void RefuseMounted(ComponentFiber fiber)
        {
            if (fiber.IsMounted)
            {
                throw new InvalidOperationException(
                    "FiberRenderer: Fiber is already mounted. Call Unmount() first.");
            }
        }

        private static void Join(ComponentFiber fiber, Reconciler reconciler, HostInstance mountPoint)
        {
            fiber.MountPoint = mountPoint;
            fiber.Reconciler = reconciler;
            reconciler.Owner = fiber;
            fiber.IsMounted = true;
            if (HiddenActivities.Hide(fiber)) (fiber.LayoutEffectsHidden, fiber.PassiveEffectsHidden) = (true, true);
            // On the Unmount → Mount path that reuses the same fiber, clear IsDisposed so that setter closures
            // become active again (Mount after Dispose is unsupported: state such as LaneQueue is not restored).
            fiber.IsDisposed = false;
        }

        // Unmounts the fiber and runs child VisualElement removal and effect cleanup.
        // Returns immediately if the fiber is not mounted.
        // fiber: Fiber to unmount.
        public static void Unmount(ComponentFiber fiber)
        {
            var scheduler = fiber.Reconciler?.Context.BatchScheduler;
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Unmount, null, scheduler, fiber,
                    static unmounted => Unmount(unmounted));
                return;
            }
            FiberExecutionContext.Enter(scheduler, fiber, static unmounted =>
            {
                FiberWorkLoop.InterruptParkedPass(unmounted.Reconciler?.Context, urgent: true);
                UnmountWork(unmounted);
            });
        }

        private static void UnmountWork(ComponentFiber fiber)
        {
            if (!fiber.IsMounted)
            {
                return;
            }

            fiber.IsMounted = false;
            fiber.IsDirty = false;
            // Drop this fiber from any pending batch drain so a still-scheduled flush callback does not
            // run RenderAndReconcile on a torn-down fiber. FlushState also early-returns on !IsMounted,
            // but removing here keeps the pending set from retaining a dead fiber reference until drain.
            fiber.Reconciler?.Context.BatchScheduler.Remove(fiber);
            // For components whose LaneState has not been allocated (Lane never used), do not call Clear() to
            // preserve zero-allocation.
            FiberWorkLoop.ForgetWaitForActions(fiber);
            fiber.Lanes?.Clear();
            // The lane queue cleared above is where another component's transition was waiting for its work
            // to commit, so the slots enrolled here settle now: nothing is left to commit it.
            fiber.DischargeTransitionEnrolments();
            fiber.ReleaseTransitionSlotOwnership();
            // Ahead of the reconcile of its rows below, whose end would release what its parked diff held.
            if (fiber.Reconciler is { } reconciler) reconciler.Context.HeldPatches.Drop(reconciler);

            // React's deletion reaches a component ahead of what it rendered: this fiber's cleanups run before its
            // rows are reconciled away below, whose components are taken down the same way. The rest of what this
            // fiber holds — DI scopes, subscriptions, CTS — is released after them.
            FiberEffects.CleanUpDeleted(fiber);

            // While a time-sliced reconcile is pending, PreviousTree diverges
            // from the actual DOM contents; HostCommitQueue.Remove passes over a row that is not
            // the container's to remove. Any pending
            // PendingIndexedState is cleared at the top of this Reconcile call.
            // Terminal teardown (Dispose sets the flag before calling here): state slots never serve a remount.
            if (fiber.IsDisposed) fiber.StateSlots?.Clear();
            if (!fiber.MountPoint.IsNone && fiber.PreviousTree != null)
            {
                // Push this fiber while reconciling its tree to empty so the old-side walk looks up its
                // inline child fibers under the same parent fiber they were registered with (tree-position
                // keying). RenderAndReconcile pushes the fiber for the same reason; Unmount drives the
                // reconcile directly, so it must push here too — otherwise the child fibers are not found
                // and their emitted VEs are not removed.
                var unmountPushedOnto = PushFiber(fiber);
                var pass = fiber.Reconciler!.Context.Pass;
                var enclosingUnmount = pass.UnmountingFiber;
                pass.UnmountingFiber = fiber;
                try
                {
                    FiberCommitWork.ReconcileOwnRows(fiber, fiber.PreviousTree, Array.Empty<VNode>(), frameBudgetMs: 0);
                }
                finally
                {
                    pass.UnmountingFiber = enclosingUnmount;
                    PopFiber(unmountPushedOnto);
                }
                // The other half of the mount's refresh (RenderMountedWork): the element a root was mounted into can sit
                // under another root's has- element, which no walk of that root re-derives as these rows leave.
                if (fiber.Parent == null)
                {
                    var context = fiber.Reconciler!.Context;
                    if (fiber.MountPoint.ElementOrNull() is { } container) FiberNodePatcher.RestyleTreeAround(context, container);
                    // No commit follows the pass that takes a root down.
                    context.RunPendingCompletions();
                }
            }

            FiberOutletScope.Release(fiber);
            fiber.DisposeBlockerSlots();
            fiber.DisposeStoreSlots();
            fiber.DisposeMemoSlots();
            fiber.DisposeMutationSlots();
            fiber.CallbackSlots?.Clear();
            fiber.MemoValueSlots?.Clear();
            fiber.ClearImperativeHandleSlots();
            fiber.RefSlots?.Clear();
            // A remount is a first render, and every hook decides that by finding its index past the end of
            // its slot list. A surviving deferred-value slot puts the index inside the list, so the
            // initialValue overload skips the branch that returns initialValue and schedules the transition,
            // and commits the previous mount's deferred-toward value instead.
            //
            // TransitionSlots deliberately survives alongside it: ReleaseTransitionSlotOwnership above
            // scrubs what an unmount must not carry over, and UseTransitionTests distinguishes an unowned
            // reused slot from a fresh one by identity — which a clear would make unaskable.
            fiber.DeferredValueSlots?.Clear();
            // Optimistic slots go for the same reason, since a remount must not fold the entries a previous
            // mount added.
            fiber.ClearOptimisticSlots();
            // ExternalRef is re-injected by the parent on re-mount, mirroring how an imperative handle
            // is cleared on unmount and re-established on the next mount.
            // The ComponentRegistry path idempotently re-invokes SetExternalRef, so this is safe.
            fiber.ExternalRef = null;
            fiber.HasCommittedHookCounts = false;

            // Scrub the detached-mount marker so a fiber re-mounted (pooled) for a normal position does not
            // inherit a prior consumer's enclosing-context snapshot. Re-set on the next detached mount
            // (Portal child / VirtualList item render) if it is again a detached-top fiber.
            fiber.DetachedMountContext = null;

            if (fiber.IsDisposed) fiber.Reconciler?.Context.CarriedReads.Drop(fiber);
            fiber.PreviousTree = null;
            fiber.SourceNode = null;
            fiber.SourceTree = null;
            fiber.PendingOldTree = null;
            fiber.Reconciler?.Context.HeldUpdates.Forget(fiber);
            fiber.Reconciler?.Context.CarriedReads.DisposeBelow(fiber);
            fiber.Reconciler?.Dispose();
            fiber.Reconciler = null;

            fiber.DisposeAsyncSlots();
            fiber.Detach();
            // The fiber itself is retained so re-mount can reuse its state slots rather than re-initialize them.
        }

        // Completely disposes the fiber. Cannot be re-mounted (state slots are not restored).
        // Idempotent: subsequent calls are no-ops.
        // fiber: Fiber to dispose.
        public static void Dispose(ComponentFiber fiber)
        {
            var scheduler = fiber.Reconciler?.Context.BatchScheduler;
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Unmount, null, scheduler, fiber,
                    static disposed => Dispose(disposed));
                return;
            }
            FiberExecutionContext.Enter(scheduler, fiber, static disposed =>
            {
                FiberWorkLoop.InterruptParkedPass(disposed.Reconciler?.Context, urgent: true);
                DisposeWork(disposed);
            });
        }

        internal static void DisposeWork(ComponentFiber fiber)
        {
            if (fiber.IsDisposed)
            {
                return;
            }

            // Make remaining setters / store subscriptions / async OnCompleted into no-ops.
            // Closures captured by Hooks.UseXxx are gated through this flag.
            fiber.IsDisposed = true;

            UnmountWork(fiber);
#if UNITY_EDITOR
            DevTools.VelvetDevToolsRegistry.Unregister(fiber);
#endif
            // Defensively force false against the early-return path of Unmount() (when !IsMounted).
            fiber.IsDirty = false;
            // Drop the reference entirely and leave it to GC (avoids unnecessary allocation by EnsureLanes()
            // through proxy setters).
            fiber.Lanes = null;
            fiber.MountPoint = default;
        }

        #endregion

        #region Render

        // Schedules a re-render for context value changes via the Lane queue (FiberUpdatePriority.Normal).
        // Invoked from FiberTreeTraversal.NotifyContextChanged via
        // ComponentFiber.RequestRenderForContextHandler.
        // Commit timing is unified with other hook-driven updates (UseState / UseStore / Suspense boundary swap),
        // so the affected fiber re-renders in the next schedule cycle rather than synchronously.
        // Returns immediately if the fiber is unmounted.
        // fiber: Fiber whose subscribed context value changed.
        public static void RequestRenderForContext(ComponentFiber fiber)
        {
            FiberWorkLoop.RequestRenderFromHook(fiber);
        }

        // A boundary reconciling its own output catches a render error below it inside that reconcile, as the walk
        // catches one below a boundary it expands, and shows its fallback once the reconcile has returned
        // (FiberErrorBoundary.ShowCaughtFallback). Where it catches on the aborting path instead — an error that is
        // not a render error, such as a removed ref's cleanup — inside another component's pass, a VirtualList row
        // mounting during that pass, the abort it raises belongs to this reconcile alone: the enclosing pass goes
        // on, as it does around a boundary caught in the walk. The flag is what tells that
        // abort from one an ancestor raised, which must stand: RenderAndReconcile clears it ahead of the body, so
        // only a fallback this render swapped in has set it. A deferred render keeps its abort even so: it swaps
        // one in only in the drain of a parked pass ahead of this call, into rows the walk around it is diffing,
        // and that walk must stop.
        private static void ReconcileRenderedTree(
            ComponentFiber fiber, VNode?[] oldTree, VNode?[] newTree, double frameBudgetMs, bool deferReconcile,
            bool retriesSuspense)
        {
            var passContext = fiber.Reconciler?.Context;
            // A disposed fiber has nothing to reconcile into. The drain of a parked pass ahead of this call can dispose
            // it: a boundary above swaps in its fallback for an error that drain rendered. Inside a wave that fallback's
            // deletion can mark the fiber and leave its disposal to where the wave applies the teardown it recorded
            // (FiberWave).
            if (passContext == null || fiber.IsBeingDeleted) return;
            // A mark left from work that has since rendered would keep every identity skip of this reconcile off.
            FiberPendingWork.Below(fiber);
            // The retried Suspense, or the presence that has a child to drop, can sit in an element handed back by
            // instance, which an unmarked fiber's reconcile skips. A deferred render leaves the mark for the walk around
            // it.
            if (retriesSuspense || passContext.HasAnEndedExitToDrop(fiber))
            {
                fiber.PendingWorkBelow = true;
                FiberPendingWork.MarkAncestors(fiber);
            }
            var caught = FiberCommitWork.ReconcileIntoSlotRange(fiber, oldTree, newTree, frameBudgetMs, deferReconcile);
            if (caught != null) FiberErrorBoundary.ShowCaughtFallback(fiber, caught);
            if (!deferReconcile && fiber.FallbackReplacedPreviousTree) passContext!.IsAborted = false;
        }

        private static bool RebuildsContextSpine(ComponentFiber fiber)
            => fiber.Parent != null && fiber.Reconciler?.Context.SharedReconcileDepth == 0;

        // Patches what a wrapper-mounted fiber last rendered, in the walk under way, without running its body.
        internal static void WalkCommittedOutput(ComponentFiber fiber)
        {
            if (fiber.PreviousTree == null) return;
            var context = fiber.Reconciler!.Context;
            try
            {
                RenderAndReconcile(fiber, walksCommittedOutput: true);
            }
            // As ComponentRegistry.ReconcileExistingFiber's for a row that renders.
            catch (FiberSuspendSignal) when (context.HoldSuspendInPrimary())
            {
            }
        }

        // Returns whether this render's output became the fiber's PreviousTree.
        internal static bool RenderAndReconcile(
            ComponentFiber fiber, double frameBudgetMs = 0, bool deferReconcile = false, bool walksCommittedOutput = false)
        {
            UnityEngine.Debug.Assert(FiberExecutionContext.IsSet, "A render ran with no entry on the stack.");
            if (fiber.IsRendering)
            {
                throw new InvalidOperationException(
                    "FiberRenderer: Do not invoke UseState setters etc. from within Render().");
            }

            using var bracket = new RenderBracket(fiber.Reconciler?.Context.HostConfig);
            // Hooks.cs (the function-component path) resolves the fiber from FiberAmbientStack.Current and uses
            // Fiber.IsRendering to determine the Render() context, so set it here.
            fiber.IsRendering = true;
            FiberAmbientStack.Push(fiber);
            var retainedOutput = false;
            var retry = TakeSuspenseRetry(fiber);
            walksCommittedOutput |= WalksForTheRetry(fiber, retry);
            ForgetTheRenderBefore(fiber, walksCommittedOutput);
            var counted = RendersToCount(fiber, walksCommittedOutput);
            fiber.WalkedCommittedOutput = walksCommittedOutput && deferReconcile;
#if UNITY_EDITOR
            // Body output committed by this render, captured for the post-commit double-invoke diagnostic pass.
            // Set only on the success path where the reconciler retained the tree, so the diagnostic never
            // runs against an aborted / discarded output.
            VNode?[]? diagnosticCommittedTree = null;
#endif
            // Committed baseline of the passive-effect list: entries staged by EARLIER renders and
            // not yet flushed (the flush is deferred to the frame boundary) must survive an
            // exception thrown by THIS render — see the catch block.
            var committedPendingEffectCount = fiber.PendingEffects?.Count ?? 0;
            // The insertion list is not cleared as the layout list is: it keeps what an earlier render queued whose
            // commit has not run it (a fiber a Suspense hides, where clearing would lose an effect whose deps that
            // render already promoted), so the cuts a throw out of this render and a Suspense giving it up make return to this length.
            var committedPendingInsertionCount = fiber.PendingInsertionEffects?.Count ?? 0;
            var committedPendingLayoutCount = LayoutEffectsToKeep(fiber, walksCommittedOutput);
            var pushedOnto = PushFiber(fiber);
            // Spine-rewalk-with-bailout: an isolated re-render (a standalone entry, not a
            // nested expansion render) starts with an empty live context cursor, so reconstruct the
            // enclosing Providers from the spine before Render() reads them via UseContext. A
            // nested expansion render (SharedReconcileDepth > 0) already has the cursor populated by the
            // ongoing walk, and a root fiber (Parent == null) pushes its own Providers during its reconcile.
            var contextSpine = RebuildsContextSpine(fiber) ? FiberContextSpine.Push(fiber) : default;
            var frameStack = fiber.Reconciler?.Context.ComponentContextStack;
            var enclosingFrame = frameStack?.EnterFrame(null) ?? default;
            var ownedPass = OpenPass(fiber);
            var enclosingPrimary = EnterSuspendedPrimary(fiber, retry, ownedPass != null);
            RecordRenderForDiscard(fiber, frameBudgetMs);
            try
            {
                using var _ = s_renderMarker.Auto();

                // Here rather than in the render-phase loop, for the reason at FiberBeginWork.ResetHookIndex.
                FiberHookCommit.TruncateTo(fiber.PendingLayoutEffects, committedPendingLayoutCount);
                // Cleared here rather than where it is read, so a fallback swapped over this fiber's tree
                // before this render began is not read as this one's.
                fiber.FallbackReplacedPreviousTree = false;
                // Likewise: a deferred render reconciles nothing, so the reading an earlier reconcile of this fiber
                // left would discard it.
                fiber.Reconciler?.ForgetAbortReading();

                var newTree = OutputToReconcile(fiber, walksCommittedOutput, committedPendingInsertionCount,
                    committedPendingEffectCount, deferReconcile, ownedPass != null);
                if (!deferReconcile) FiberErrorBoundary.UnmountForTheFallback(fiber);
                var oldTree = fiber.PreviousTree ?? Array.Empty<VNode>();

                if (fiber.Reconciler?.HasPendingWork == true)
                {
                    // This resume runs outside the bracket FiberWorkLoop.ContinueReconcile puts around its
                    // own, so it stamps the children it reaches against whatever array the caller left
                    // current rather than against this fiber's. The ReconcileIntoSlotRange below supersedes
                    // those stamps for every child its own diff reaches, and the two must stay in this
                    // order — ComponentFiber.SourceTree owns what a stamp left from the wrong pass costs.
                    FiberCommitWork.DrainPendingWork(fiber);
                }

                fiber.PendingOldTree = null;

                ReconcileRenderedTree(
                    fiber, oldTree, newTree, frameBudgetMs, deferReconcile, retriesSuspense: retry != SuspenseRetry.None);
                if (!deferReconcile && !fiber.IsDisposed) FiberErrorBoundary.ReportCarriedCatch(fiber);

                // Reconciler can be nulled mid-render when a descendant disposes this fiber
                // (e.g. an ErrorBoundary unmount cascade that re-enters this fiber's owner).
                // A deleted fiber is treated as a no-op for post-render bookkeeping
                // rather than continuing to schedule work on it.
                var reconciler = fiber.Reconciler;
                // FinishTopLevelPass samples the abort flag before the ref-setup drain it ends with, so a
                // boundary catching inside that drain is not in the sample — this fiber's own included.
                // A disposed fiber must not retain its newly rendered tree (post-commit would no longer see
                // it). Aborted reconciles are likewise discarded so the next render starts from the pre-throw
                // PreviousTree.
                if (reconciler != null && !reconciler.LastTopLevelWasAborted && !fiber.FallbackReplacedPreviousTree)
                {
                    fiber.PreviousTree = newTree;
                    DetachedHost.CommitCapturesOf(fiber, newTree);
                    retainedOutput = true;
                    fiber.RenderOwed = false;
                    FiberCommitWork.ParkOldTreeIfPending(fiber, reconciler, oldTree, deferReconcile);
#if UNITY_EDITOR
                    // The double-invoke diagnostic compares this fiber's own body output against a re-render of
                    // the same body, so it is independent of reconcile / commit timing, and a deferred render runs it
                    // too.
                    diagnosticCommittedTree = BodyOutput(walksCommittedOutput, newTree);
#endif
                }
                fiber.RenderCount += counted;
                if (!deferReconcile) RecordOwnTurnEnd(fiber);
            }
            catch (Exception ex)
            {
                fiber.PendingOldTree = null;
                FiberHookCommit.TruncateTo(fiber.PendingLayoutEffects, committedPendingLayoutCount);
                FiberHookCommit.TruncateTo(fiber.PendingInsertionEffects, committedPendingInsertionCount);
                // Unlike the layout list above (rebuilt every render and flushed synchronously),
                // PendingEffects intentionally persists across renders until the deferred flush
                // runs it — and the settled deps of an already-committed entry were promoted at its
                // commit, so no later successful render would ever re-stage a wiped stable-deps
                // mount effect. Truncate this render's additions only, mirroring the render-phase
                // retry discipline, instead of discarding earlier commits' still-pending work.
                FiberHookCommit.TruncateTo(fiber.PendingEffects, committedPendingEffectCount);
                // A boundary above caught a render below this one, inside a walk this render encloses: a drain
                // of this fiber's parked work, or a VirtualList item mounting.
                if (ex is BoundaryCaughtSignal) throw;
                if (ex is FiberSuspendSignal)
                {
                    ownedPass?.Drop();
                    if (fiber.Parent != null)
                    {
                        // Delegate to the parent reconcile's SuspenseNode handling. The finally's PopFiber runs.
                        throw;
                    }
                    SuspendWithoutBoundary(fiber, FiberWorkLoop.IsRenderingTransitionLane);
                    // MUTANT_SURVIVES(equivalent): the one caller reading the result never renders a parentless fiber.
                    // That caller is NotifyAsyncResourceCompleted, which renders only below a boundary found from the parent.
                    return false;
                }
                FiberErrorBoundary.OnRenderError(fiber, ex);
            }
            finally
            {
                // Pop the spine Providers re-pushed for this isolated render, restoring the cursor.
                // Runs after Render + Reconcile (descendants re-rendered during the expansion needed the
                // spine as their base) and is a no-op for nested / root renders (default handle).
                contextSpine.Unwind();
                frameStack?.ExitFrame(enclosingFrame);
                // A throw/suspend exits with this render's context reads still staged; drop them so
                // the committed dependency list stays exactly as the last successful render left it
                // (no-op on the success path, where CommitSettledHookDeps already swapped).
                fiber.DiscardStagedDependencies();
                PopFiber(pushedOnto);
                fiber.IsRendering = false;
                // Any setState arriving after IsRendering clears belongs to the regular next-frame
                // schedule, so the render-phase flag must not leak into the next render loop. The
                // counter is reset here (not only on the settle / limit paths) so that exiting the
                // loop via an exception or suspend signal cannot carry a stale count into the next
                // render of a surviving fiber, which would otherwise trip the limit spuriously.
                fiber.HasRenderPhaseUpdate = false;
                fiber.RenderPhaseSetStateCounter = 0;
                FiberAmbientStack.Pop();
                LeaveSuspendedPrimary(enclosingPrimary);
                // Last, so a commit that throws leaves the stacks above popped.
                ownedPass?.Complete();
            }

#if UNITY_EDITOR
            // Editor-only double-invoke check: runs strictly AFTER the commit above
            // completes, so an impure render that throws on its second invocation cannot abort the
            // valid first commit. The committed tree is captured only on the success path; a null tree
            // means the render threw / aborted / deferred and no diagnostic is owed.
            if (diagnosticCommittedTree != null)
            {
                DoubleInvokeRenderForStrictMode(fiber, diagnosticCommittedTree);
            }
#endif
            return retainedOutput;
        }

        private static SuspenseRetry TakeSuspenseRetry(ComponentFiber fiber)
        {
            var rendered = FiberWorkLoop.RenderedLanes;
            if (!fiber.RetryLanes.Overlaps(rendered)) return SuspenseRetry.None;
            fiber.SuspenseAskedAt = fiber.Reconciler!.Context.CountSuspenseWork();
            var updates = fiber.LaneQueue;
            updates.ExceptWith(fiber.RetryLanes);
            var rendersBody = fiber.RetryBodyLanes.Overlaps(rendered) || updates.Overlaps(rendered);
            // One whose lane is still queued is still to be made, unless this render is an ancestor's (SettleSubsumedFiber).
            fiber.RetryLanes.RetainAll(fiber.LaneQueue);
            fiber.RetryBodyLanes.RetainAll(fiber.LaneQueue);
            return rendersBody ? SuspenseRetry.WithRender : SuspenseRetry.WalkOnly;
        }

        // Takes the context rather than the fiber, whose own a render can clear by disposing it.
        private static void LeaveSuspendedPrimary((ReconcilerContext? Context, SuspendedPrimary Primary) enclosing)
        {
            if (enclosing.Context != null) enclosing.Context.SuspendedPrimary = enclosing.Primary;
        }

        // The outermost render decides how every Suspense its walk reaches takes a suspend. Returns what to put back.
        private static (ReconcilerContext? Context, SuspendedPrimary Primary) EnterSuspendedPrimary(
            ComponentFiber fiber, SuspenseRetry retry, bool outermost)
        {
            if (fiber.Reconciler?.Context is not { } context) return default;
            var enclosing = context.SuspendedPrimary;
            if (outermost)
            {
                context.SuspendedPrimary = context.BatchScheduler.RendersHiddenTier ? SuspendedPrimary.RendersOn
                    : FiberWorkLoop.IsRenderingTransitionLane
                    ? FiberWorkLoop.IsRenderingAnUpdate ? SuspendedPrimary.StopsThenRendersOn : SuspendedPrimary.Stops
                    : retry == SuspenseRetry.WalkOnly ? fiber.RetriedPrimary : SuspendedPrimary.StopsThenRendersOn;
            }
            return (context, enclosing);
        }

        // Taken before the body runs, for a pass that can still be discarded, which a time-sliced render marks its
        // own pass as ahead of the walk doing so.
        private static void RecordRenderForDiscard(ComponentFiber fiber, double frameBudgetMs)
        {
            var pass = fiber.Reconciler?.Context.Pass;
            if (pass == null) return;
            if (frameBudgetMs > 0 || fiber.Reconciler!.Context.WaveCanBeGivenUp) pass.Discardable = true;
            if (!pass.Discardable) return;
            pass.Journal.RecordRender(fiber);
            if (fiber.CatchesErrors) pass.Journal.RecordCatch(fiber);
        }

        // The pass of the context, when this render is the outermost on it and so completes or drops it, or completes or
        // drops its own renders of a pass a wave holds (FiberPassJournal).
        private static ReconcilePass? OpenPass(ComponentFiber fiber)
        {
            var pass = fiber.Reconciler?.Context.Pass;
            return pass != null && pass.TryOwn(fiber) ? pass : null;
        }

        // A fiber a retry alone asked to render has its committed output walked in place of its body, unless it has
        // other work of its own or no committed output.
        private static bool WalksCommittedOutput(ComponentFiber fiber, SuspenseRetry retry)
            => retry == SuspenseRetry.WalkOnly && fiber.PreviousTree != null
                && !fiber.RenderOwed && !FiberPendingWork.HasOwn(fiber);

        // A walk runs no body whose hooks would ask again for the updates this render leaves out (SettleSubsumedFiber), so
        // it asks for their lanes here.
        private static bool WalksForTheRetry(ComponentFiber fiber, SuspenseRetry retry)
        {
            if (!WalksCommittedOutput(fiber, retry)) return false;
            if (fiber.Lanes is { } lanes)
            {
                var left = lanes.Queue;
                left.ExceptWith(FiberWorkLoop.RenderedLanes);
                lanes.LanesRequestedSinceReset.UnionWith(left);
            }
            return true;
        }

        // A boundary holding a catch whose fallback suspended has yet to show that fallback, so a walk of it renders the
        // fallback.
        private static bool ShowsItsCommittedOutput(ComponentFiber fiber, bool walksCommittedOutput)
            => walksCommittedOutput && !fiber.CatchUnreported;

        private static int RendersToCount(ComponentFiber fiber, bool walksCommittedOutput)
            => ShowsItsCommittedOutput(fiber, walksCommittedOutput) ? 0 : 1;

        // An earlier render's captures still waiting name output this render replaces, so they are dropped, and a
        // decision on this one reaches only its own.
        private static void ForgetTheRenderBefore(ComponentFiber fiber, bool walksCommittedOutput)
        {
            if (walksCommittedOutput) return;
            fiber.CapturesAwaitingCommit?.Clear();
            fiber.RenderUndecided = false;
        }

        // How many of the layout effects queued stay so. A walk runs no body to queue again what a render earlier in the
        // wave queued.
        private static int LayoutEffectsToKeep(ComponentFiber fiber, bool walksCommittedOutput)
            => walksCommittedOutput ? fiber.PendingLayoutEffects?.Count ?? 0 : 0;

        // The tree the body returned, for the double-invoke diagnostic to compare against; a walk ran no body.
        private static VNode?[]? BodyOutput(bool walksCommittedOutput, VNode?[] tree)
            => walksCommittedOutput ? null : tree;

        private static VNode?[] OutputToReconcile(ComponentFiber fiber, bool walksCommittedOutput,
            int insertionBefore, int passiveBefore, bool deferReconcile, bool ownsJournal)
        {
            if (ShowsItsCommittedOutput(fiber, walksCommittedOutput)) return fiber.PreviousTree!;
            return FiberErrorBoundary.OutputOf(fiber, walksCommittedOutput
                ? fiber.PreviousTree!
                : BodysOutput(fiber, insertionBefore, passiveBefore, deferReconcile, ownsJournal));
        }

        private static VNode?[] BodysOutput(
            ComponentFiber fiber, int insertionBefore, int passiveBefore, bool deferReconcile, bool ownsJournal)
        {
            var rendered = FiberBeginWork.RunRenderPhaseLoop(fiber);

            // Before the settle promotes any staged deps: a render refused for fewer hooks must leave
            // every slot's committed deps where the last committed render left them.
            HookCountSentinel.ValidateAndCommit(fiber);

            SettleHooks(fiber, insertionBefore, passiveBefore, deferReconcile, ownsJournal);
            return FiberBeginWork.NormalizeToArray(rendered);
        }

        // One whose diff parked ends its turn with the slice that completes it (Reconciler.ContinueReconcileWork).
        private static void RecordOwnTurnEnd(ComponentFiber fiber)
        {
            if (fiber.Reconciler is { HasPendingWork: true }) return;
            ChildListWrites.RecordTurnEnd(fiber);
        }

        // Commits the hook state a settled render staged, except where the render may be one nothing shows: in a pass
        // that a suspend can abandon, or give up a part of (PassSpan), every inline render, a first one included, and
        // the render of the fiber the pass started from. The commit of their effect deps and state is held back until
        // the pass ends (FiberPassJournal), so a render nothing commits queues no effect, leaves the deps the next
        // render compares its effects against as they were, and leaves the updates it folded queued for the render
        // that retries. A render that is neither inline nor the pass's own commits as it settles.
        private static void SettleHooks(
            ComponentFiber fiber, int insertionBefore, int passiveBefore, bool deferReconcile, bool ownsJournal)
        {
            var context = fiber.Reconciler?.Context;
            if (context == null)
            {
                FiberBeginWork.CommitSettledHookDeps(fiber);
                return;
            }
            if ((deferReconcile || ownsJournal || context.Pass.Discardable) && context.Pass.Journal.Records)
            {
                FiberBeginWork.CommitSettledValues(fiber);
                context.Pass.Journal.RecordHooks(new SuspenseRender(
                    fiber, insertionBefore, passiveBefore, FiberWorkLoop.TakesUpATransition));
                fiber.RenderUndecided = true;
            }
            else
            {
                FiberBeginWork.CommitSettledHookDeps(fiber);
            }
        }

        // Pushes this fiber onto the Reconciler-side FiberStack. When a new Component is created during
        // Reconcile, ComponentRegistry uses FiberStack.Current as the parent to AppendChild.
        // Returns the stack pushed onto, or null when there was none; PopFiber takes it back. The stack is
        // handed back rather than re-read from the fiber at the pop because a boundary catching the fiber's
        // own failure disposes it in between, which nulls its Reconciler, and the push would then outlive it.
        internal static FiberStack? PushFiber(ComponentFiber fiber)
        {
            var stack = fiber.Reconciler?.Context.FiberStack;
            stack?.Push(fiber);
            return stack;
        }

        internal static void PopFiber(FiberStack? pushedOnto) => pushedOnto?.Pop();

#if UNITY_EDITOR
        // Renders fiber's body a second time as a throwaway diagnostic when
        // FiberStrictMode.Enabled is set, reusing the hook state of the committed pass (the
        // positional hook slots persist on the fiber, so a cursor reset re-reads the same values). Compares the
        // structural signature of the committed tree and the diagnostic tree, logging an error on divergence to
        // surface an impure render.
        // Runs strictly after the committed render finishes (commit done, ComponentFiber.IsRendering
        // already false). The diagnostic pass is fully isolated from the commit:
        // ComponentFiber.IsStrictDiagnosticPass makes effect registration and externally
        // visible hook writes (e.g. UseImperativeHandle.Set) no-ops, so the committed effect factory and parent
        // refs are untouched.
        // A throw during the diagnostic render is caught and logged only — the valid commit stands.
        // This pass writes no hook-count baseline; a hook call past one throws into the catch below.
        // A render-phase setState observed during the diagnostic is logged as impure and
        // ComponentFiber.HasRenderPhaseUpdate is cleared so it cannot leak into the next render.
        private static void DoubleInvokeRenderForStrictMode(ComponentFiber fiber, VNode?[] committedTree)
        {
            if (!FiberStrictMode.Enabled || fiber.IsDisposed || fiber.Reconciler == null) return;
            // A boundary showing the fallback it caught committed that fallback rather than its body's output.
            if (fiber.CaughtError != null) return;
            // The mount root's Body is a constant passthrough closure over the caller-built tree
            // (V.Mount wires `() => tree` — the only CreateRoot caller), so a second invocation
            // returns the SAME node graph the commit owns: there is no render purity to validate.
            // Nested component fibers still run the diagnostic individually, which is where the real
            // coverage lives.
            if (fiber.Parent == null) return;

            var committedSignature = FiberStrictMode.ComputeSignature(committedTree);

            fiber.IsStrictDiagnosticPass = true;
            fiber.IsRendering = true;
            FiberAmbientStack.Push(fiber);
            var pushedOnto = PushFiber(fiber);
            // Match the main render's spine reconstruction so the diagnostic reads the same live context.
            // The main render unwound its spine in RenderAndReconcile's finally; without re-pushing it the
            // consumer would read the context default here and report a spurious "impure render" divergence.
            // A nested diagnostic (depth > 0) already has the cursor populated by the enclosing expansion.
            var contextSpine = RebuildsContextSpine(fiber) ? FiberContextSpine.Push(fiber) : default;
            try
            {
                FiberBeginWork.ResetHookIndex(fiber);
                // The diagnostic's context reads are staged and later discarded, so the committed
                // dependency list (matching the real committed render) stays intact.
                fiber.BeginDependencyStaging();
                fiber.HasRenderPhaseUpdate = false;
                // The diagnostic re-runs the BODY through the same render-phase window the real
                // render-phase loop uses — the impure-setState check below reads the flag it sets.
                var diagnosticTree = FiberBeginWork.NormalizeToArray(FiberBeginWork.InvokeBodyInRenderPhase(fiber));

                var diagnosticSignature = FiberStrictMode.ComputeSignature(diagnosticTree);
                if (!string.Equals(committedSignature, diagnosticSignature, StringComparison.Ordinal))
                {
                    FiberLogger.LogError("StrictMode",
                        $"FiberRenderer: {Hooks.ComponentName(fiber)} produced different output across a double render." +
                        " The render body is impure — it must be a pure function of props / state / context." +
                        $" First: {committedSignature} Second: {diagnosticSignature}");
                }
                else if (fiber.HasRenderPhaseUpdate)
                {
                    FiberLogger.LogError("StrictMode",
                        $"FiberRenderer: {Hooks.ComponentName(fiber)} scheduled a render-phase update during the" +
                        " StrictMode double render. A hook setter is being called unconditionally during Render().");
                }
            }
            catch (FiberSuspendSignal)
            {
                // The committed render suspended (showed fallback); re-reading the still-pending resource on
                // the diagnostic render re-raises the signal. This is the normal Suspense protocol, not an
                // impurity — skip the comparison silently.
            }
            catch (Exception ex)
            {
                // A render that succeeded once but throws on its second invocation is non-deterministic.
                // Report it without disturbing the already-committed tree; the diagnostic must never crash
                // a fiber that renders correctly in a player build.
                FiberLogger.LogError("StrictMode",
                    $"FiberRenderer: {Hooks.ComponentName(fiber)} threw on its second (diagnostic) render but" +
                    " succeeded on the first. The render body is non-deterministic.");
                FiberLogger.LogException("StrictMode", ex);
            }
            finally
            {
                contextSpine.Unwind();
                // Discard the diagnostic's staged context reads; the committed list stays as the
                // real render left it.
                fiber.DiscardStagedDependencies();
                PopFiber(pushedOnto);
                FiberAmbientStack.Pop();
                fiber.IsRendering = false;
                fiber.IsStrictDiagnosticPass = false;
                fiber.HasRenderPhaseUpdate = false;
                fiber.RenderPhaseSetStateCounter = 0;
            }
        }
#endif

        #endregion

        #region FiberAsyncResource resolve commit path

        // A suspend that reaches the fiber whose pass it is, with no walk above that pass for a Suspense
        // expansion to catch it in. React has the boundary above show its fallback in the render that suspended, and
        // commits nothing of what this fiber rendered: the wave is given up, and the one that follows renders its
        // updates with the boundary, whose walk renders this fiber, dirty again, where that expansion catches the
        // suspend. Searched from the
        // parent: a boundary this fiber renders has already caught whatever suspended inside it.
        // A transition's pass under a boundary that shows its primary is given up as one with no boundary is, since
        // the boundary rendering again would hide that primary.
        internal static void SuspendPassOwner(ComponentFiber fiber, bool transitionPass)
        {
            var context = fiber.Reconciler!.Context;
            var boundary = ComponentBoundarySearch.FindSuspenseBoundaryAbove(fiber);
            if (boundary != null && KeepsItsPrimary(fiber, boundary, transitionPass))
            {
                context.SuspendDeclinedByRevealedBoundary = true;
            }
            if (boundary == null || context.SuspendDeclinedByRevealedBoundary)
            {
                SuspendWithoutBoundary(fiber, transitionPass);
                return;
            }
            if (context.WaveCanBeGivenUp)
            {
                GiveUpTheWave(context, fiber, transitionPass, boundary);
                return;
            }
            FiberWorkLoop.RequestRenderFromHook(fiber);
            FiberWorkLoop.RequestSuspenseRetry(
                boundary, transitionPass ? SuspendedPrimary.Stops : SuspendedPrimary.StopsThenRendersOn);
        }

        internal static void BeginPass(ComponentFiber fiber)
        {
            var context = fiber.Reconciler?.Context;
            if (context != null) context.SuspendDeclinedByRevealedBoundary = false;
        }

        private static bool KeepsItsPrimary(ComponentFiber owner, ComponentFiber boundary, bool transitionPass)
            => transitionPass && !owner.IsOffscreen
                && !owner.Reconciler!.Context.IsBoundaryShowingFallback(boundary);

        private static void GiveUpTheWave(
            ReconcilerContext context, ComponentFiber owner, bool transitionPass, ComponentFiber? boundary)
        {
            if (context.SuspendDiscardsWave) return;
            context.SuspendDiscardsWave = true;
            context.SuspendedPass = (owner, boundary);
            context.SuspendedInTransition = transitionPass;
        }

        // Whether the wave gives itself up at a suspend that no Suspense shows a fallback for, and renders on. One whose
        // Suspense is above the pass stops instead, since the wave behind it renders the updates again from there.
        internal static bool GoesOnInAPassGivenUp(ReconcilerContext context)
        {
            if (!context.WaveCanBeGivenUp || context.GivenUpWaveStops || !context.EveryOpenPrimaryDeclines) return false;
            var (reader, read) = (context.SuspendingReader, context.SuspendingRead);
            if (reader == null || read == null) return false;
            if (!context.SuspendDiscardsWave && !GivesTheWaveUp(context)) return false;
            context.WaveSuspends.Add((reader, read));
            return true;
        }

        private static bool GivesTheWaveUp(ReconcilerContext context)
        {
            if (context.PassOwner is not { } owner) return false;
            var transitionPass = FiberWorkLoop.IsRenderingTransitionLane;
            var declines = context.SuspensePrimaryDepth > 0;
            var boundary = declines ? null : ComponentBoundarySearch.FindSuspenseBoundaryAbove(owner);
            if (boundary != null)
            {
                if (!KeepsItsPrimary(owner, boundary, transitionPass)) return false;
                declines = true;
            }
            context.SuspendDeclinedByRevealedBoundary = declines;
            SuspendWithoutBoundary(owner, transitionPass);
            return true;
        }

        // A render error met in a wave already given up. A transition's waits with the wave, unless a boundary its own walk
        // renders takes it; an update's is shown at once where the boundary taking it replaces all that suspended.
        internal static void MeetTheGiveUp(ReconcilerContext? context, ComponentFiber? boundary)
        {
            if (context is not { WaveOpen: true, SuspendDiscardsWave: true, SuspendedPass: { } given }) return;
            if (boundary != null && !context.SuspendedInTransition
                && context.WaveSuspends.TrueForAll(suspend => BoundaryRemounts.IsAtOrBelow(suspend.Reader, boundary)))
            {
                context.ForgetTheGiveUp();
                return;
            }
            if (boundary != null && BoundaryRemounts.IsAtOrBelow(boundary, given.Owner)) return;
            context.GivenUpWaveStops = true;
            throw FiberSuspendSignal.Instance;
        }

        private static void SuspendWithoutBoundary(ComponentFiber fiber, bool transitionPass)
        {
            var context = fiber.Reconciler!.Context;
            if (context.SuspendDiscardsWave) return;
            if (context.WaveCanBeGivenUp)
            {
                GiveUpTheWave(context, fiber, transitionPass, boundary: null);
            }
            else if (context.SuspendingRead != null)
            {
                // A fallback shown for an error no wave was rendering (FiberErrorBoundary.TryCatch).
                context.HeldUpdates.WaitFor(context.SuspendingRead, transitionPass);
                context.HeldUpdates.Hold(
                    fiber, transitionPass ? FiberUpdatePriority.Transition : FiberUpdatePriority.Normal);
            }
            if (context.SuspendDeclinedByRevealedBoundary)
            {
                context.SuspendDeclinedByRevealedBoundary = false;
                return;
            }
            // A hidden V.Activity takes a suspend no Suspense inside it does.
            if (HiddenActivities.Hide(fiber)) return;
            FiberLogger.LogWarning("Suspense",
                $"FiberRenderer: {Hooks.ComponentName(fiber)} suspended with no Suspense boundary above it;" +
                " it renders again when the resource resolves. Wrap with V.Suspense().");
        }

        // The topmost of the fibers a suspended mount abandoned, which takes the others below it along.
        private static void DisposeAbandonedMount(ComponentFiber fiber)
        {
            if (!fiber.MountDiscarded || fiber.IsDisposed) return;
            var top = fiber;
            while (top.Parent is { MountDiscarded: true } parent) top = parent;
            fiber.Reconciler!.Context.ComponentRegistry.DisposeAndRemove(top);
        }

        private static bool HasErrorBoundaryBetween(ComponentFiber fiber, ComponentFiber boundary)
        {
            for (var current = fiber.Parent; current != null && !ReferenceEquals(current, boundary); current = current.Parent)
            {
                if (current.IsErrorBoundary) return true;
            }
            return false;
        }

        // Commit path called by Hooks.Use (Suspense in function components) when an FiberAsyncResource resolves.
        // Uses a partial Lane scheme: step 1 (child sync RenderAndReconcile) + step 2 (boundary swap goes
        // through the Lane queue).
        // The notification is silently ignored if the fiber is disposed or not mounted.
        // fiber: Fiber that owns the FiberAsyncResource slot which just resolved.
        public static void NotifyAsyncResourceCompleted(ComponentFiber fiber)
        {
            var scheduler = fiber.Reconciler?.Context.BatchScheduler;
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Resolve, fiber, scheduler, fiber,
                    static resolved => NotifyAsyncResourceCompleted(resolved));
                return;
            }
            FiberExecutionContext.Enter(scheduler, fiber, static resolved =>
            {
                FiberWorkLoop.CompleteParkedPass(resolved.Reconciler?.Context);
                NotifyAsyncResourceCompletedWork(resolved);
            });
        }

        private static void NotifyAsyncResourceCompletedWork(ComponentFiber fiber)
        {
            if (fiber.IsDisposed || !fiber.IsMounted) return;
            // Re-entrancy guard: if async resolves synchronously during render, defer to schedule.
            if (fiber.IsRendering)
            {
                if (fiber.MountPoint.IsNone) return;
                var host = fiber.Reconciler!.Context.HostScheduler;
                host.Schedule(fiber.MountHost, () => host.Run(fiber.MountHost, fiber, NotifyAsyncResourceCompleted));
                return;
            }
            // A fiber a Suspense keeps offscreen records which one. Any other is searched from its parent, as React
            // takes the nearest Suspense above the component that suspended: a boundary this fiber renders itself
            // wraps its output, never its own read, and one whose fallback this fiber is in is passed over.
            var held = fiber.Reconciler!.Context.HeldUpdates;
            var retriesATransition = held.TransitionWaitsForAReadOf(fiber);
            held.ReleaseSettled();
            var boundary = fiber.IsOffscreen
                ? fiber.OffscreenUnder
                : ComponentBoundarySearch.FindSuspenseBoundaryAbove(fiber);
            // The transition renders the value where it commits; a render here would show it ahead of that. A Suspense
            // on its fallback waits for the read whatever the transition does.
            if (retriesATransition
                && (boundary == null || !fiber.Reconciler!.Context.IsBoundaryShowingFallback(boundary))) return;
            if (boundary == null)
            {
                // What React retries is the work that suspended on this read, released above; with none waiting on it,
                // nothing renders, and a pass that suspended on another read takes this value up when it is retried.
                DisposeAbandonedMount(fiber);
                return;
            }
            // A primary the boundary keeps hidden is still in the container, and the boundary's re-render diffs its
            // elements against this fiber's PreviousTree: the render below would move that past what they hold. The
            // boundary renders this fiber instead, as SuspendPassOwner has it. So it does under an error boundary
            // below the Suspense, which React's retry reaches inside the Suspense's render: the render below would
            // have that error boundary catch outside it, leaving the Suspense on its fallback.
            if (HiddenActivities.Hide(fiber)
                || (fiber.IsOffscreen && fiber.Reconciler!.Context.IsBoundaryHidingPrimary(boundary))
                || HasErrorBoundaryBetween(fiber, boundary))
            {
                FiberWorkLoop.Enrol(fiber, FiberUpdatePriority.Normal);
                FiberWorkLoop.RetryForASettledRead(boundary);
                DisposeAbandonedMount(fiber);
                return;
            }
            // Settle the child's subtree to its resolved output. The child's host slot is currently occupied by
            // the fallback, or hidden behind it, so render WITHOUT committing (deferReconcile): the boundary's re-render below commits
            // the fallback→children reveal in one pass: a resolved resource retries the boundary's Suspense, not the
            // child. This single render handles all three resolve outcomes: a resolved child settles its
            // PreviousTree for the boundary to reuse; a faulted child's Use<T> throws a real exception that routes
            // via OnRenderError to an error boundary at or above the Suspense, since one below it took the branch
            // above; a still-pending child re-throws FiberSuspendSignal and keeps the fallback.
            // Read before the render, which can dispose this fiber when an error boundary above it catches.
            var context = fiber.Reconciler!.Context;
            var catchesBeforeTheRender = context.NextCaughtErrorSequence;
            // The render below is settled as a subsuming one is (SubsumeFiberIntoThisPass), or the boundary's re-walk
            // finds the fiber still dirty and renders it a second time for work this render already did. Two fibers
            // keep the unsettled path. A wrapper-mounted one is excluded conservatively. One holding a transition's
            // work would have it discharged ahead of a render that can suspend again, which can clear isPending
            // while the content it waits on is still off screen.
            var settles = fiber.IsInlineMounted && fiber.EnrolledTransitionSlots is not { Count: > 0 };
            if (settles) fiber.OpenSubsumedRenderWindow();
            bool retainedOutput;
            try
            {
                retainedOutput = RenderAndReconcile(fiber, deferReconcile: true);
            }
            catch (FiberSuspendSignal)
            {
                return;
            }
            // An error boundary that caught the render above has shown its fallback for this error already, and a
            // retry that renders the faulted child again has it caught and reported a second time.
            if (context.NextCaughtErrorSequence == catchesBeforeTheRender)
            {
                FiberWorkLoop.RetryForASettledRead(boundary!);
                // A render whose output was not retained satisfied nothing.
                if (settles && retainedOutput) SettleSubsumedFiber(fiber);
            }
            FiberEffects.CommitStrandedLayoutWork(context);
            DisposeAbandonedMount(fiber);
        }

        #endregion
    }
}
