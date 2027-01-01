using System;
using System.Collections.Generic;

using Unity.Profiling;

namespace Velvet
{
    /// <summary>
    /// VNode diffing engine.
    /// Compares the old and new VNode arrays and updates the VisualElement tree with minimal mutations.
    /// </summary>
    internal sealed class Reconciler : IDisposable, IReconcilerBridge, IReconcilerHost, IHostCallbacks
    {
        private static readonly ProfilerMarker s_reconcileMarker = new("Velvet.Reconcile");
        private static readonly ProfilerMarker s_continueReconcileMarker = new("Velvet.ContinueReconcile");

        private readonly ReconcilerContext _ctx;
        // Built by the first member that needs them (BuildParts) for a Reconciler that does not own its context:
        // a component mounted inline, whose render its parent's pass reconciles, reaches none of them
        // (ReconcilerLazyPartsTests).
        private ChildReconciler? _childReconciler;
        private NodeCreateWalk? _createWalk;
        private NodePatchWalk? _patchWalk;
        private FiberElementCleaner? _cleaner;

        private ChildReconciler ChildPass
        {
            get
            {
                if (_childReconciler == null) BuildParts();
                return _childReconciler!;
            }
        }

        private NodeCreateWalk CreateWalk
        {
            get
            {
                if (_createWalk == null) BuildParts();
                return _createWalk!;
            }
        }

        private NodePatchWalk PatchWalk
        {
            get
            {
                if (_patchWalk == null) BuildParts();
                return _patchWalk!;
            }
        }

        private FiberElementCleaner ElementCleaner
        {
            get
            {
                if (_cleaner == null) BuildParts();
                return _cleaner!;
            }
        }

        /// <summary>
        /// True when this Reconciler created the <see cref="_ctx"/> itself (root Reconciler).
        /// False when the ctx was inherited from a parent fiber's Reconciler (inline-mounted
        /// descendants share the root's registries / stacks so cross-fiber lookups in
        /// <see cref="ComponentRegistry"/> resolve to the same fiber instance across renders).
        /// Only the owner disposes the ctx; non-owners only dispose their own Reconciler-local
        /// resources (e.g. pending time-sliced state).
        /// </summary>
        private readonly bool _ownsContext;

        /// <summary>
        /// Whether the most recent top-level Reconcile was aborted by an Error Boundary fallback.
        /// The caller (the render path of <c>FiberRenderer</c>) reads this immediately after Reconcile
        /// completes to decide whether <c>_previousTree</c> may be overwritten with the new tree.
        /// On abort, <c>TryShowFallback</c> has already updated <c>_previousTree</c> to the fallback tree,
        /// so overwriting it with newTree would diverge the fallback from the DOM.
        /// </summary>
        internal bool LastTopLevelWasAborted { get; private set; }

        internal void ForgetAbortReading() => LastTopLevelWasAborted = false;

        internal ReconcilerContext Context => _ctx;

        internal bool OwnsContext => _ownsContext;

        public Reconciler()
            : this(static callbacks => new UIToolkitHost((Reconciler)callbacks))
        {
        }

        internal Reconciler(Func<IHostCallbacks, HostConfig> makeHost)
            : this(new ReconcilerContext(), makeHost)
        {
        }

        /// <summary>
        /// Inline-mounted descendants share the root Reconciler's <see cref="ReconcilerContext"/>
        /// so that <see cref="ComponentRegistry"/> lookups resolve to the same fiber instance
        /// regardless of which fiber's Reconciler is currently
        /// running. Each fiber still has its own Reconciler (and ChildReconciler) so per-fiber
        /// time-sliced pause/resume state is independent, but the registries / stacks
        /// (ComponentRegistry / FiberStack / ComponentContextStack / BufferPool / element-keyed
        /// side maps) are unified at the root.
        /// </summary>
        internal Reconciler(ReconcilerContext sharedContext)
            : this(sharedContext ?? throw new ArgumentNullException(nameof(sharedContext)), makeHost: null)
        {
        }

        // makeHost: null where the context is another Reconciler's.
        private Reconciler(ReconcilerContext ctx, Func<IHostCallbacks, HostConfig>? makeHost)
        {
            _ctx = ctx;
            _ownsContext = makeHost != null;
            if (makeHost != null)
            {
                _ctx.HostConfig = makeHost(this);
                _ctx.BatchScheduler.Host = _ctx.HostConfig.Scheduler;
                BuildParts();
            }
            // The root Reconciler owns the bridge so internal elements (FiberVirtualListController etc.)
            // can re-enter the reconciler via _ctx.ReconcilerBridge. Inherited contexts already have a
            // bridge assigned; skipping the set avoids the fail-fast double-call check.
            if (_ownsContext)
            {
                _ctx.Root = this;
                _ctx.SetReconcilerBridge(this);
                // Lets the batch scheduler block a synchronous discrete-event flush while any reconcile
                // pass (including a time-sliced resume that runs outside the batch Drain) is on the stack.
                _ctx.BatchScheduler.SetReconcileActiveProbe(() => _ctx.SharedReconcileDepth > 0);
                _ctx.BatchScheduler.SetIntakeDropCallback(_ctx.DropAllCaptures);
                _ctx.BatchScheduler.SetPassiveEffectFlush(() => FiberEffects.FlushPendingPassiveEffectsWork(_ctx));
                _ctx.BatchScheduler.SetParkedPassInterrupt(
                    (fiber, urgent) => FiberWorkLoop.InterruptParkedPass(_ctx, fiber, urgent));
                // Brackets each drain to drive (1) the UseStore tearing guard — pinning is active only inside a
                // drain, and each drain pass is a wave of its own — and (2) the drain's FiberWave: its renders
                // record into one pass, which applies once they are done, and their effects commit at drain end
                // (before the snapshot wave ends, so a layout effect still reads the pinned snapshot).
                _ctx.BatchScheduler.SetStoreSnapshotWaveCallbacks(
                    () =>
                    {
                        _ctx.BeginStoreSnapshotWave();
                        FiberWave.Open(_ctx, owner: null);
                    },
                    () =>
                    {
                        // End the snapshot wave even if a deferred layout effect throws, so the tearing guard is
                        // not left permanently active.
                        try
                        {
                            try
                            {
                                FiberWave.End(_ctx);
                            }
                            finally
                            {
                                FiberWave.CommitDeferred(_ctx);
                            }
                        }
                        finally
                        {
                            _ctx.EndStoreSnapshotWave();
                            if (!_ctx.PassSuspended) _ctx.HostConfig.At(HostStep.RenderCommitted);
                        }
                    });
            }
        }

        void IHostCallbacks.RunDiscrete(Action handler) => FiberDiscreteEventScope.Run(handler, _ctx.BatchScheduler);

        void IHostCallbacks.Fail(Exception exception)
            => ComponentBoundarySearch.PropagateFromOwner(_ctx.FiberStack.Current, exception, isRenderError: true);

        // The fiber whose output this instance reconciles; FiberRenderer writes it when the fiber mounts.
        internal ComponentFiber? Owner { get; set; }

        private void MarkOwnerParked()
        {
            if (Owner != null) FiberPendingWork.MarkAncestors(Owner);
        }

        private void BuildParts()
        {
            var cleaner = new FiberElementCleaner(_ctx);
            var portals = new PortalWalk(_ctx, this);
            var createWalk = new NodeCreateWalk(_ctx, portals, cleaner);
            var patchWalk = new NodePatchWalk(_ctx, portals);
            var childReconciler = new ChildReconciler(_ctx, patchWalk, createWalk, cleaner) { Parked = MarkOwnerParked };

            createWalk.SetHost(this);
            patchWalk.SetHost(this);
            _cleaner = cleaner;
            _patchWalk = patchWalk;
            _createWalk = createWalk;
            _childReconciler = childReconciler;
        }

        /// <summary>
        /// Whether frame-budget-controlled work remains pending.
        /// When true, call <see cref="ContinueReconcile"/> to resume.
        /// True when either the Indexed or Keyed path was suspended.
        /// </summary>
        public bool HasPendingWork
            => _childReconciler != null
               && (_childReconciler.PendingIndexedState.HasValue || _childReconciler.PendingKeyedState != null);

        internal bool IsParked => _childReconciler != null && _ctx.ParkedDiffParents.ContainsKey(_childReconciler);

        /// <summary>
        /// Diff-updates the direct children of <paramref name="parent"/> within the slot range
        /// <c>[slotStart, slotStart + newChildren.Length)</c>. The default <paramref name="slotStart"/>
        /// of 0 reconciles the entire children list and is the canonical entry from V.Mount and
        /// IReconcilerHost.ReconcileChildren.
        /// </summary>
        /// <param name="parent">Parent element to update.</param>
        /// <param name="oldChildren">Previous VNode array.</param>
        /// <param name="newChildren">New VNode array.</param>
        /// <param name="frameBudgetMs">
        /// Frame budget in milliseconds. Zero or below disables budgeting (fully synchronous).
        /// When the budget is exceeded, work is suspended and <see cref="HasPendingWork"/> becomes true.
        /// </param>
        /// <param name="slotStart">
        /// Zero-based offset into <c>parent.children</c> at which this reconciliation operates. The
        /// virtual mount range is <c>[slotStart, slotStart + newChildren.Length)</c>, leaving slots
        /// outside this range untouched. Used by wrapper-less Component / Provider / Outlet fibers
        /// that share a parent VE with sibling slots.
        /// </param>
        public void Reconcile(HostInstance parent, VNode?[] oldChildren, VNode?[] newChildren,
            double frameBudgetMs = 0, int slotStart = 0, int slotLimit = int.MaxValue)
        {
            var request = (Reconciler: this, Parent: parent, Old: oldChildren, New: newChildren, Budget: frameBudgetMs,
                Start: slotStart, Limit: slotLimit);
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Reconcile, null, _ctx.BatchScheduler, request,
                    static s => s.Reconciler.Reconcile(s.Parent, s.Old, s.New, s.Budget, s.Start, s.Limit));
                return;
            }
            FiberExecutionContext.Enter(_ctx.BatchScheduler, request, static s =>
            {
                FiberWorkLoop.InterruptParkedPass(s.Reconciler._ctx, urgent: true, superseding: s.Reconciler);
                s.Reconciler.ReconcileCatching(s.Parent, s.Old, s.New, s.Budget, s.Start, s.Limit);
            });
        }

        // As Reconcile, for an error boundary reconciling its own rows: a render error below it is caught inside
        // this reconcile and handed back, for the boundary to show its fallback once the reconcile has returned.
        // The catch sits in the try whose finally ends a top-level pass, ahead of that finally: it completes the enters
        // the pass queued and places the Portals' children, and neither may run under the catch.
        internal BoundaryCaughtSignal? ReconcileCatching(HostInstance parent, VNode?[] oldChildren,
            VNode?[] newChildren, double frameBudgetMs, int slotStart, int slotLimit,
            ComponentFiber? catchingBoundary = null)
        {
            if (_ctx.IsDisposed) { return null; }

            var isTopLevel = _ctx.SharedReconcileDepth == 0;

            ProfilerMarker.AutoScope profilerScope = default;
            if (isTopLevel)
            {
                UnityEngine.Debug.Assert(FiberExecutionContext.IsSet, "A reconcile pass ran with no entry on the stack.");
                profilerScope = s_reconcileMarker.Auto();
                if (!JoinsTheWavesPass()) ChildListWrites.BeginPass();
                _ctx.HostConfig.BeforePass(parent);
                BeginOrJoinPass();
                if (frameBudgetMs > 0) _ctx.Pass.Discardable = true;
            }

            // Put back rather than cleared, and held across FinishTopLevelPass below: that boundary runs
            // after the depth is decremented, so the setups queued there still have to carry
            // this pass — and a re-render a ref setup commits from the same place opens its own bracket
            // over the top of this one and has to hand it back.
            var enclosingPass = _ctx.CurrentPass;
            _ctx.CurrentPass = this;
            _ctx.SharedReconcileDepth++;
            BoundaryCaughtSignal? caught;
            var walked = false;
            try
            {
                caught = ReconcileChildren(parent, oldChildren, newChildren, frameBudgetMs, slotStart, slotLimit,
                    catchingBoundary);
                // A parent that no CreateElement or PatchNode is running for (the mount host, or one only a
                // wrapper-less component re-renders into) gets no post-children structural pass of its own.
                _ctx.HostCommit.UpdateRows(parent);
                walked = true;
            }
            finally
            {
                _ctx.SharedReconcileDepth--;
                try
                {
                    if (isTopLevel)
                    {
                        try
                        {
                            FinishTopLevelPass(parent.Or(_ctx.HostConfig.Container), walked);
                        }
                        finally
                        {
                            // MUTANT_SURVIVES(equivalent): AutoScope.Dispose ends the profiler sample its
                            // Auto() opened and writes nothing else, so no tree, element or pool this pass
                            // touched reads differently without it.
                            profilerScope.Dispose();
                        }
                    }
                    else
                    {
                        TakeAbortAtTheRangeBracket();
                    }
                }
                finally
                {
                    _ctx.CurrentPass = enclosingPass;
                }
            }
            return caught;
        }

        private BoundaryCaughtSignal? ReconcileChildren(HostInstance parent, VNode?[] oldChildren,
            VNode?[] newChildren, double frameBudgetMs, int slotStart, int slotLimit,
            ComponentFiber? catchingBoundary = null)
        {
            if (catchingBoundary == null)
            {
                ChildPass.Reconcile(parent, oldChildren, newChildren, frameBudgetMs, slotStart, slotLimit);
                return null;
            }
            var completionsBefore = _ctx.PendingCompletions.Count;
            catchingBoundary.CatchesInTheWalk = true;
            try
            {
                ChildPass.Reconcile(parent, oldChildren, newChildren, frameBudgetMs, slotStart, slotLimit);
                return null;
            }
            catch (BoundaryCaughtSignal signal) when (ReferenceEquals(signal.Boundary, catchingBoundary))
            {
                // React runs nothing for work that never committed. Counted rather than read off the parent
                // chain, which the failed walk's disposal of what it mounted has already cut.
                _ctx.PendingCompletions.RemoveRange(
                    completionsBefore, _ctx.PendingCompletions.Count - completionsBefore);
                return signal;
            }
            finally
            {
                catchingBoundary.CatchesInTheWalk = false;
            }
        }

        // Ends a top-level pass's shared bookkeeping: consumes IsAborted, drains pending portal
        // mounts, clears the per-pass registries, and drains deferred inline old-tree returns. Called
        // from both Reconcile's and ContinueReconcile's own top-level finally — a resumed slice IS a
        // pass's genuine top-level boundary just as much as a fresh Reconcile call. Any new per-pass
        // reset belongs here, or it leaks on the shared context until some unrelated fiber's next
        // top-level Reconcile happens to run.
        //
        // Inside a wave the pass is the wave's and ends where the wave does (FiberWave.End).
        private void FinishTopLevelPass(HostInstance reconciledInto, bool walked)
        {
            TakeAbort();
            if (_ctx.WaveRecords && HasPendingWork) _ctx.Pass.NoteSegmentParked(Owner);
            if (walked && HasPendingWork && !_ctx.ParkedRenders.Contains(this)) _ctx.ParkedRenders.Add(this);
            if (!_ctx.WaveRecords)
            {
                if (walked && _ctx.HasParkedRender)
                {
                    _ctx.HostConfig.RowsReconciled(PortalContainer.HostOf(reconciledInto));
                    _ctx.SuspendPass();
                    return;
                }
                FinishPass(reconciledInto);
                ChildListWrites.VerifyPass(_ctx, IsParked);
                return;
            }
            _ctx.HostConfig.RowsReconciled(PortalContainer.HostOf(reconciledInto));
        }

        private bool JoinsTheWavesPass() => _ctx.WaveRecords && _ctx.Pass.Recording;

        // A render inside a wave records into the pass the wave holds, and starts a run of ops of its own in it.
        private void BeginOrJoinPass()
        {
            if (!_ctx.ResumePass() && !JoinsTheWavesPass()) ChildListWrites.BeginRecording(_ctx.Pass);
            if (_ctx.WaveRecords) _ctx.Pass.BeginSegment(Owner);
        }

        // Ends the pass a wave's renders recorded into (FiberWave.End).
        internal void FinishWavePass()
        {
            var parked = WaveParkedAWalk();
            FinishPass(into: default);
            ChildListWrites.VerifyPass(_ctx, parked);
        }

        // Read before the pass applies, which clears its segments.
        private bool WaveParkedAWalk()
        {
            foreach (var segment in _ctx.Pass.Segments)
            {
                if (segment.Parked) return true;
            }
            return false;
        }

        private void TakeAbort()
        {
            LastTopLevelWasAborted = _ctx.IsAborted;
            _ctx.IsAborted = false;
        }

        // Called once a Reconcile or a resume that is not top-level has put its own depth back, which is then the depth
        // it was entered at (ReconcilerContext.RangeBracketDepth).
        private void TakeAbortAtTheRangeBracket()
        {
            if (_ctx.SharedReconcileDepth == _ctx.RangeBracketDepth) TakeAbort();
        }

        // Counted as part of the commit: an error a disposal throws here, a UseSyncExternalStore unsubscribe's among
        // them, waits for its boundary's follow-up commit (CommitErrors.Capture).
        private void DrainDeferredDisposalsInCommit()
        {
            _ctx.TeardownDepth++;
            try
            {
                _ctx.ComponentRegistry.DrainDeferredDisposals();
            }
            finally
            {
                _ctx.TeardownDepth--;
            }
        }

        // FinishTopLevelPass less the aborted-pass reading its callers take of the pass they ran.
        //
        // The pass of a wave keeps what its ops, placements and Portal mounts threw for the wave to route (FiberWave.End).
        private void FinishPass(HostInstance into)
        {
            var wave = _ctx.Pass.Segments.Count > 0 ? _ctx.Pass : null;
            var host = _ctx.HostConfig;
            host.At(HostStep.BeforeWrites);
            _ctx.ParkedRenders.Clear();
            // The flag stops sibling work inside the walk that just ended, and what runs below is commit work.
            _ctx.IsAborted = false;
            try
            {
                // A recorded op that throws has not stopped the rest from applying; the drains below still run, and the
                // exception surfaces once they have.
                System.Runtime.ExceptionServices.ExceptionDispatchInfo? applyFailure = null;
                try
                {
                    _ctx.HostCommit.EndRecordedPass(this);
                }
                catch (Exception exception)
                {
                    applyFailure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    // The settles run inside a short recording of their own: an exchange a settle makes is
                    // recorded as a swap and applied where this recording ends, instead of sorting the live
                    // list while the commit is still settling. A settle that throws still ends the recording; its
                    // exception is the one that surfaces, ahead of one the recording's own apply throws and ahead of
                    // an apply failure above.
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo? settleFailure = null;
                    ChildListWrites.BeginRecording(_ctx.Pass);
                    try
                    {
                        host.At(HostStep.WritesApplied);
                    }
                    catch (Exception exception)
                    {
                        settleFailure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                    }
                    try
                    {
                        ChildListWrites.EndRecording(_ctx.Pass);
                    }
                    catch (Exception exception)
                    {
                        settleFailure ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                    }
                    settleFailure?.Throw();
                }
                try
                {
                    ChildPass.PlacePortalMounts(wave);
                    host.At(HostStep.PortalsPlaced);
                }
                finally
                {
                    // After the drain, which places the relocated elements this pass deferred, and in a finally of
                    // its own so a drain that throws still leaves neither a retired child standing nor a parent
                    // pending into the next pass, and a coordinator call that throws still reaches the resets below.
                    try
                    {
                        ElementCleaner.ReleasePendingPoolReturns();
                    }
                    finally
                    {
                        try
                        {
                            host.At(HostStep.PlacementEnded);
                            // After the apply above: a recorded teardown that reached a wrapper-mounted
                            // fiber's disposal during it deferred the disposal to here, where the
                            // reconcile its unmount runs can begin a pass of its own.
                            DrainDeferredDisposalsInCommit();
                            host.At(HostStep.DisposalsDone);
                        }
                        finally
                        {
                            host.At(HostStep.DisposalsEnded);
                        }
                    }
                }
                applyFailure?.Throw();
            }
            finally
            {
                // Always clear the queue at top-level boundary so an aborted pass does not leak
                // placeholders into the next reconcile.
                _ctx.PendingPortalMounts.Clear();
                // Not where a pass begins: the settles above record one ahead of the placement that reads the set.
                _ctx.Pass.ForgetPlaced();
                _ctx.CleanedElements.Clear();
                _ctx.CarriedReads.DisposeDropped();
                // MUTANT_SURVIVES(equivalent): the set is read only for a placeholder the placement has just dequeued,
                // and each placeholder is queued once, where NodeCreateWalk.StagePortal creates it, so an entry outliving
                // the queue cleared above is never read again; what keeping it costs is holding the element.
                _ctx.PendingHostPlaceholders.Clear();
                _ctx.IsAborted = false;
                // Inside a wave the wave's commit does
                // this instead: its passes are one render.
                if (!_ctx.DeferDrainLayoutEffects) host.At(HostStep.RenderCommitted);
                host.At(HostStep.PassEnding, PortalContainer.HostOf(into));
                // Scoped to one top-level pass because that is the span holding both readings it
                // compares, and placed after every walk of the pass so each wrapper one rendered is marked before
                // the marks are read.
                _ctx.RetireBoundaryStatesNotReRendered();
                host.At(HostStep.PassEnded, PortalContainer.HostOf(into));
                // Last, so a ref setup sees the element where the pass finally put it and every cleanup
                // this pass owed has already run. Attaching where the walk creates the element instead would put an arriving
                // element's setup ahead of a departing element's cleanup, because the general path
                // creates before it removes.
                // A parked pass reaches this boundary as well, and the drain leaves the entries it queued
                // where they are: the keyed machine processes every arrival before Pass2Remove reaches
                // any departure, so a slice yielding between the two would attach into that same
                // create-before-remove order, with Pass2Reorder not having placed anything yet either.
                // Which pass ends last is not this one's to know, so the call is unconditional and
                // DrainRefAttaches asks each entry's own pass instead. A pass whose caller commits layout work
                // leaves the cleanups of the refs it replaces and its setups to that commit.
                _ctx.DrainRefAttaches();
                // The commit's end runs what is left, behind the refs and the layout effects it runs
                // (FiberEffects.CommitStrandedLayoutWork).
                if (!_ctx.HasAttachableRefs()) _ctx.RunPendingCompletions(beforeLayout: _ctx.CommitFollowsThePass);
            }
        }

        /// <summary>
        /// Called when an Error Boundary switches to its fallback.
        /// Signal to abort Reconcile of the remaining sibling nodes in the same batch.
        /// </summary>
        internal void SetAborted() => _ctx.IsAborted = true;

        /// <summary>
        /// Resumes time-sliced reconciliation from a suspended state.
        /// Call this when <see cref="HasPendingWork"/> is true.
        /// </summary>
        /// <remarks>
        /// Returns immediately (no-op) when <see cref="HasPendingWork"/> is false.
        /// Verifying <see cref="HasPendingWork"/> beforehand is recommended.
        /// </remarks>
        /// <param name="frameBudgetMs">
        /// Frame budget in milliseconds. Because <c>ReconcileIndexedFrom</c> internally restarts the
        /// <c>Stopwatch</c>, this acts as a "new budget" rather than "remaining budget."
        /// Zero or below disables budgeting (the remaining work runs synchronously to completion).
        /// </param>
        public void ContinueReconcile(double frameBudgetMs = 0)
        {
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Reconcile, null, _ctx.BatchScheduler,
                    (Reconciler: this, Budget: frameBudgetMs), static s => s.Reconciler.ContinueReconcile(s.Budget));
                return;
            }
            FiberExecutionContext.Enter(_ctx.BatchScheduler, (Reconciler: this, Budget: frameBudgetMs),
                static s => s.Reconciler.ContinueReconcileWork(s.Budget));
        }

        // Drops this instance's parked diff, adding what it created and no live list holds to created.
        internal void DiscardParkedDiff(HashSet<HostInstance> created)
        {
            if (_childReconciler == null) return;
            _childReconciler.CollectParkedCreations(created);
            _childReconciler.DiscardPendingIndexedState();
            _childReconciler.DiscardPendingKeyedState();
            _childReconciler.DropBoundaryReproductionsOwedByThisPark();
        }

        // Releases elements a discarded pass created, with the components mounted under them.
        internal void ReleaseDiscardedCreations(HashSet<HostInstance> created)
        {
            _ctx.ComponentRegistry.DisposeFibersUnder(created);
            foreach (var element in created) ElementCleaner.ReturnRolledBackOrphan(element);
        }

        void IReconcilerBridge.CompleteParkedPassForController() => FiberWorkLoop.InterruptParkedPass(_ctx, urgent: true);

        internal void ContinueReconcileWork(double frameBudgetMs)
        {
            if (_ctx.IsDisposed || !HasPendingWork) { return; }
            using var _ = s_continueReconcileMarker.Auto();

            // A resume continues the same pass an earlier time-slice suspended, so while genuinely
            // nested inside an ancestor's still-unwinding pass (e.g. FiberCommitWork.DrainPendingWork
            // force-completing a parked inline fiber from inside another fiber's live expansion) it must
            // not run the top-level reset (abort / DeclaringResolveMisses / Portal placement)
            // that Reconcile's own isTopLevel finally performs — clearing those mid-pass would discard
            // state sibling subtrees still need, and the ancestor's own eventual top-level finally runs
            // them once already. But a resume driven by the scheduler tick (FiberWorkLoop.ContinueReconcile,
            // on its own frame-boundary callback) is NOT nested in anything, and any Portal / z-layer mount
            // THIS slice enqueued needs the exact same safe post-pass drain a fresh top-level Reconcile call
            // already gets — leaving it queued until some unrelated fiber's next top-level Reconcile happens
            // to run would strand a z-managed element's real content (or a Portal's children) unattached
            // for however long that takes. isTopLevel is the SAME "genuinely outermost" test Reconcile.
            // Reconcile uses (SharedReconcileDepth read before this call's own increment), so the drain
            // below is gated identically: it fires once per genuine completion and never while nested,
            // so DrainPendingWork's own force-drain cannot double-fire it ahead of the ancestor's finally.
            // The bracket around SharedReconcileDepth itself is unconditional regardless (both branches
            // need it): it is what lets the reconcile-active probe (FiberBatchScheduler.FlushImmediate)
            // report SharedReconcileDepth > 0 while a resume is on the stack — a resume is scheduled via
            // schedule.Execute, not through the batch Drain, so _draining is false during it, and without
            // the probe a discrete event dispatched synchronously inside a slice would re-enter the
            // reconciler on the stack.
            var isTopLevel = _ctx.SharedReconcileDepth == 0;
            if (isTopLevel)
            {
                UnityEngine.Debug.Assert(FiberExecutionContext.IsSet, "A resumed pass ran with no entry on the stack.");
                BeginOrJoinPass();
                _ctx.Pass.SegmentsOutOfOrder = true;
                if (frameBudgetMs > 0) _ctx.Pass.Discardable = true;
            }

            // A resume continues the pass an earlier slice suspended, so a setup it queues carries that
            // pass — see Reconcile's own bracket for why the stamp is put back rather than cleared.
            var enclosingPass = _ctx.CurrentPass;
            _ctx.CurrentPass = this;
            _ctx.SharedReconcileDepth++;
            var resumed = false;
            try
            {
                // Indexed and Keyed never become pending simultaneously (the other is cleared when a new
                // Reconcile starts), so resuming whichever path is pending is sufficient.
                if (ChildPass.PendingIndexedState.HasValue)
                {
                    ChildPass.ContinueIndexed(frameBudgetMs);
                }
                else
                {
                    ChildPass.ContinueKeyed(frameBudgetMs);
                }
                resumed = true;
                if (isTopLevel && Owner != null && !HasPendingWork) ChildListWrites.RecordTurnEnd(Owner);
            }
            finally
            {
                _ctx.SharedReconcileDepth--;
                // Mirrors Reconcile's own top-level finally (see FinishTopLevelPass for why IsAborted
                // must be consumed before the drain it runs). Left unset (false) on a nested resume —
                // the ancestor's own eventual top-level finally is what consumes it — except on one entered at a
                // VirtualList range's bracket (ReconcilerContext.RangeBracketDepth).
                try
                {
                    if (isTopLevel)
                    {
                        // A resume keeps no record of the element its pass reconciles into; the tree's own
                        // mount target is above every element the resume can insert outside a Portal.
                        FinishTopLevelPass(_ctx.HostConfig.Container, resumed);
                    }
                    else
                    {
                        TakeAbortAtTheRangeBracket();
                    }
                }
                finally
                {
                    _ctx.CurrentPass = enclosingPass;
                }
            }
        }

        /// <summary>
        /// Re-bases the captured slot offset of an in-flight time-sliced reconcile by <paramref name="delta"/>.
        /// </summary>
        /// <remarks>
        /// Called when the rows ahead of this fiber's on the parent VE they share change count while this
        /// fiber's reconcile is suspended (<see cref="HasPendingWork"/> is true), from
        /// <c>FiberCommitWork</c> as it moves this fiber's recorded start by the same delta. That insert /
        /// remove physically shifts this fiber's already-committed rows within the shared parent, so the
        /// suspended <c>slotStart</c> — a captured absolute offset into the parent's children — must move
        /// by the same delta. Without it the resume would write the remaining rows at stale absolute
        /// indices.
        /// No-op when no work is pending or <paramref name="delta"/> is zero.
        /// </remarks>
        internal void RebasePendingSlotStart(int delta)
        {
            if (_ctx.IsDisposed || !HasPendingWork) { return; }
            ChildPass.RebasePendingSlotStart(delta);
        }

        #region IReconcilerBridge

        // The row is what the controller keeps: the element a placeholder stands for where the creation relocated it.
        HostInstance IReconcilerBridge.CreateElementForController(VNode node)
            => _ctx.HostConfig.SlotOwnerOf(CreateWalk.CreateElement(node));

        void IReconcilerBridge.CleanupElementForController(HostInstance row, TurnAnchor? turn)
            => ElementCleaner.CleanupListRow(_ctx.HostConfig.SlotHolderOf(row), turn);

        // What holds the row's slot now: its placeholder while FiberZLayerCoordinator relocates it, which the settle of
        // a patch at the end of its pass, the arrangement at the end of a range or pass, and a variant toggled outside
        // any pass each decide afresh, so it is asked where the controller acts on the slot rather than kept. A row a
        // patch relocates in the pass still holds its slot itself until that pass applies its recorded writes.
        HostInstance IReconcilerBridge.SlotOccupantForController(HostInstance row) => _ctx.HostConfig.SlotHolderOf(row);

        FiberBatchScheduler IReconcilerBridge.SchedulerForController => _ctx.BatchScheduler;

        void IReconcilerBridge.HoldRowLayoutEffects()
            => _ctx.HeldRowLayoutEffects.Push(new List<ComponentFiber>());

        // The rows are placed, so their commits attach their elements' refs among their layout effects, as a
        // pass's commit does. A setup no held row owns is left to the commit that ends the range render
        // (CommitStrandedLayoutWorkForController).
        void IReconcilerBridge.CommitHeldRowLayoutEffects()
        {
            var held = _ctx.HeldRowLayoutEffects.Pop();
            _ctx.HostConfig.RangePlaced();
            FiberEffects.CommitHeldRowLayoutEffects(_ctx, held);
        }

        // Every range render ends here, ahead of the layout work, which reads the rows it placed.
        void IReconcilerBridge.CommitStrandedLayoutWorkForController()
        {
            _ctx.HostConfig.RangeEnded();
            FiberEffects.CommitStrandedLayoutWork(_ctx);
        }

        HostInstance IReconcilerBridge.PatchNodeForController(HostInstance row, VNode oldNode, VNode newNode)
        {
            // Patched through the slot's occupant, as ChildReconciler patches it: a shadow-*/clip-path-* row's
            // occupant is its structural WRAPPER, and a relocated one's its placeholder, through which a patch that
            // wraps or unwraps it carries the relocation over.
            var host = _ctx.HostConfig;
            var inner = host.WrappedIn(row);
            PatchWalk.PatchNode(host.WrappedIn(host.SlotHolderOf(row)), oldNode, newNode);
            // A class change can wrap or unwrap the row during the patch; return its outermost element now.
            return host.SlotOwnerOf(host.RowOf(inner));
        }

        void IReconcilerBridge.RemoveRowForController(HostInstance container, HostInstance row)
            => _ctx.HostCommit.RemoveListRow(container, row);

        void IReconcilerBridge.InsertRowAtSlotForController(HostInstance container, int slot, HostInstance row)
            => _ctx.HostCommit.InsertListRow(container, slot, row);

        void IReconcilerBridge.ClearRowsForController(HostInstance container) => _ctx.HostCommit.ClearListRows(container);

        void IReconcilerBridge.WriteForController(HostInstance element, System.Action write)
            => _ctx.HostCommit.WriteAtCommit(element, write);

        void IReconcilerBridge.BeginRowPlacementForController(HostInstance container)
            => _ctx.HostConfig.BeforeRows(container);

        void IReconcilerBridge.EndRowPlacementForController(HostInstance container)
        {
            ItemMountPlace.Placements++;
            _ctx.HostCommit.WriteAtCommit(container, () =>
            {
                var host = _ctx.HostConfig;
                if (host.FollowsRows) host.CommitChildren(container);
            });
        }

        // ChildReconciler.PlaceStagedAheadOf, for the pass that is applying (TurnPlacements).
        internal void PlaceStagedAheadOf(PortalContainer staging, int end) => ChildPass.PlaceStagedAheadOf(staging, end);

        internal void PlaceAtTheEndOf(HostInstance placeholder) => ChildPass.PlaceAtTheEndOf(placeholder);

        internal void PlaceRelocatedAheadOf(long place) => ChildPass.PlaceRelocatedAheadOf(place);

        // A range rendered inside a pass is that pass's to end. One rendered outside a pass is a wave of its own
        // (FiberWave), as React renders the list for the scroll that set its state, and is bracketed by
        // SharedReconcileDepth, as an in-pass range already is: a Component row's mount is then no top-level pass of
        // its own. Returns whether this range opened the wave, which EndRangeForController and CommitRangeForController
        // end.
        bool IReconcilerBridge.BeginRangeForController(ComponentFiber? host)
        {
            UnityEngine.Debug.Assert(FiberExecutionContext.IsSet, "A VirtualList range ran with no entry on the stack.");
            if (_ctx.SharedReconcileDepth > 0) return false;
            FiberWave.Open(_ctx, host);
            ChildListWrites.BeginRecording(_ctx.Pass);
            _ctx.Pass.BeginSegment(host);
            _ctx.SharedReconcileDepth++;
            _ctx.RangeBracketDepth = _ctx.SharedReconcileDepth;
            return true;
        }

        bool IReconcilerBridge.EndRangeForController(HostInstance container)
        {
            _ctx.SharedReconcileDepth--;
            _ctx.RangeBracketDepth = 0;
            _ctx.HostConfig.RowsReconciled(container);
            var givenUp = _ctx.SuspendDiscardsWave;
            FiberWave.End(_ctx);
            return givenUp;
        }

        void IReconcilerBridge.CommitRangeForController() => FiberWave.Commit(_ctx);

        void IReconcilerBridge.RefreshHasVariantsForController(HostInstance container)
        {
            if (_ctx.SharedReconcileDepth == 0) FiberWave.RefreshHasVariants(_ctx, container);
        }

        // What a detached item scope hands from Begin to Stamp and End: where in the host's append log the item fibers
        // not yet stamped begin, and what Begin pushed and entered.
        private sealed class DetachedItemScope
        {
            public DetachedHost Host = null!;
            public int Unstamped;
            public FiberContextSpine Spine;
            public List<object>? PushedKeys;
            public ContextFrame EnclosingFrame;
            public HostInstance EnclosingPortal;
        }

        object? IReconcilerBridge.BeginDetachedItemScope(
            ComponentFiber? host, DetachedHost? detachedHost, HostInstance enclosingPortal, bool outsidePass)
        {
            if (detachedHost == null) return null;
            var stack = _ctx.ComponentContextStack;
            var scope = new DetachedItemScope { Host = detachedHost, EnclosingPortal = _ctx.CurrentPortalPlaceholder };
            var resolved = outsidePass ? detachedHost.Resolve() : null;
            if (resolved != null)
            {
                // Under the spine, as FiberContextSpine pushes a stamp's snapshot under its edges.
                scope.PushedKeys = new List<object>();
                if (resolved.Tops != null) DetachedHostCapture.PushSnapshot(stack, resolved.Tops, scope.PushedKeys);
            }
            if (outsidePass)
            {
                if (host != null)
                {
                    // Outside a pass no walk names the Portal the list sits in, which the rows the loop creates or
                    // patches are stamped with (ComponentRegistry.ReconcileExistingFiber); inside one the walk
                    // reconciling the list has.
                    _ctx.CurrentPortalPlaceholder = enclosingPortal;
                    // Outside a pass no walk has pushed the Providers that enclose the host, so their committed values
                    // go on over the capture's snapshot. Inside a pass, including a row's walk in a range rendered
                    // outside one, the walk around the list has pushed them and what the host put around the list,
                    // and a spine read there would give the committed values that walk may be replacing.
                    scope.Spine = FiberContextSpine.Push(host);
                }
                // What the host's own output put around the list, on top of what encloses the host.
                resolved?.PushChain(stack, scope.PushedKeys!);
            }
            scope.EnclosingFrame = stack.EnterFrame(detachedHost);
            if (host == null) return scope;
            // Item fibers created during the scope AppendChild onto FiberStack.Current; making it the host
            // links them under the host (so they share the host's ReconcilerContext / context cursor) and
            // lets the spine's parent-walk reach the host on an isolated re-render.
            _ctx.FiberStack.Push(host);
            // Opened per call so End can identify the item fibers added by this scope, which supports nested
            // VirtualLists (an item that itself renders a VirtualList).
            scope.Unstamped = host.BeginAppendLog();
            return scope;
        }

        void IReconcilerBridge.StampDetachedItemFibers(
            ComponentFiber? host, DetachedRow row, VNode itemVnode, object? scopeToken)
        {
            if (host == null || scopeToken is not DetachedItemScope scope) return;
            // Stamp each fiber newly added under host since the prior call. DescendantNodes is
            // THIS item's rendered vnode so the spine can re-push a Provider the renderer placed above the item's
            // consumer; anchor is the host the item fibers parent under (the registry-lookup parent the walk
            // matches the consumer against). The cursor moves past them so End's fallback does not re-stamp them.
            // PortalWalk.StampNewTopLevelChildren says which hold a stamp of their own.
            DetachedMountContext? detached = null;
            foreach (var f in host.AppendedSince(scope.Unstamped))
            {
                if (f.DetachedMountContext != null) continue;
                detached ??= new DetachedMountContext(
                    scope.Host, row, new[] { itemVnode }, _ctx.ComponentContextStack, host,
                    rootProviderChildrenStartAtWalkRoot: true);
                f.DetachedMountContext = detached;
            }
            scope.Unstamped = host.AppendLogPosition;
        }

        void IReconcilerBridge.EndDetachedItemScope(ComponentFiber? host, object? scopeToken)
        {
            if (scopeToken is not DetachedItemScope scope) return;
            var stack = _ctx.ComponentContextStack;
            if (host != null)
            {
                _ctx.FiberStack.Pop();
                // Fallback for any item fiber not stamped per-item (StampDetachedItemFibers moves the cursor past
                // the ones it handled): its edge walks no item vnode.
                DetachedMountContext? detached = null;
                foreach (var f in host.AppendedSince(scope.Unstamped))
                {
                    if (f.DetachedMountContext != null) continue;
                    detached ??= new DetachedMountContext(scope.Host, row: null, descendantNodes: null, stack, host);
                    f.DetachedMountContext = detached;
                }
                host.EndAppendLog();
            }
            stack.ExitFrame(scope.EnclosingFrame);
            if (scope.PushedKeys != null)
            {
                for (var i = scope.PushedKeys.Count - 1; i >= 0; i--)
                {
                    stack.PopRaw(scope.PushedKeys[i]);
                }
            }
            scope.Spine.Unwind();
            _ctx.CurrentPortalPlaceholder = scope.EnclosingPortal;
        }

        #endregion

        #region IReconcilerHost

        void IReconcilerHost.ReleasePortalRangeForRetarget(HostInstance placeholder)
            => ElementCleaner.ReleasePortalRangeForRetarget(placeholder);

        void IReconcilerHost.ReconcileChildren(HostInstance parent, VNode?[] oldChildren, VNode?[] newChildren, int slotStart)
            => ChildPass.Reconcile(
                parent, FiberKeying.UnwrapLoneFragment(oldChildren), FiberKeying.UnwrapLoneFragment(newChildren),
                slotStart: slotStart);

        void IReconcilerHost.NotifyContextValueChange(ContextProviderNode newProvider)
            => ChildPass.NotifyContextValueChange(newProvider);

        bool IReconcilerHost.NothingOwedBelow() => ChildPass.NothingOwedBelow();

        #endregion

        public void Dispose()
        {
            // A pass still suspended applies before its containers are torn down.
            if (_ownsContext && _ctx.ResumePass()) ChildListWrites.EndRecording(_ctx.Pass);

            // Per-Reconciler pending state always needs releasing — even non-owners may have
            // suspended their own run while sharing the root's registries, and a parked run's old instances stay
            // on the shared pool's rented list until they go back (ReconcilerBufferPool.RentedOldSlotOccupants).
            _childReconciler?.DiscardPendingIndexedState();
            _childReconciler?.DiscardPendingKeyedState();

            // Owner-only teardown: ctx-level state is the root's responsibility. Disposing it from
            // a child Reconciler would invalidate sibling fibers that still share the same ctx.
            if (!_ownsContext) return;

            _ctx.MarkDisposed();
            _ctx.BatchScheduler.Clear();
            _ctx.HostConfig.BeginRelease();
            _ctx.ComponentRegistry.Dispose();
            _ctx.PendingCaughtErrorReports.Clear();
            _ctx.FiberMemoCache.Clear();
            ReleaseRefCallbacks();
            _ctx.HostConfig.ReleaseInstances();
            // Behind the host's own release: a manipulator takes a value off a child only while its claim is in these.
            _ctx.ClearAllSideTables();
            _ctx.ClearSuspenseState();
            _ctx.PortalState.Clear();
            _ctx.PendingPortalMounts.Clear();
            _ctx.HeldPatches.Clear();
            _ctx.PendingPoolReturns.Clear();
            _ctx.ParkedDiffParents.Clear();
            // Last of the host's: a surface goes with what it shows, and each release above reaches instances on one.
            _ctx.HostConfig.ReleaseSurfaces();
            _ctx.RetireAllPresenceStates();
            // After ComponentRegistry.Dispose, whose disposals stage theirs too.
            FiberEffects.RunStagedDeletions(_ctx);
        }

        private void ReleaseRefCallbacks()
        {
            // Detach every still-installed callback ref: an element the unmount reconcile skipped (a
            // parked time-sliced baseline diverged from the DOM, an aborted teardown) never passes
            // through the element cleaner, and the ref contract is that every attached ref detaches
            // when its root goes away — Ref<T>.Current must not keep pointing at a dead element and a
            // user cleanup releasing external resources must run. Best-effort per entry: one throwing
            // cleanup must not strand the rest.
            foreach (var (_, installedRef) in _ctx.RefCallbacks)
            {
                try
                {
                    FiberWorkLoop.RunAsMutationOrLayoutWork(installedRef.Cleanup, static cleanup => cleanup?.Invoke());
                }
                catch (System.Exception ex)
                {
                    FiberLogger.LogException("Reconciler", ex);
                }
            }
            _ctx.RefCallbacks.Clear();
        }
    }
}
