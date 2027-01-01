using System;
using System.Collections.Generic;

namespace Velvet
{
    internal enum SuspenseRetry
    {
        None,
        WalkOnly,
        WithRender,
    }

    /// <summary>
    /// What a render does where the children of a Suspense suspend, in the order one request outranks another waiting on
    /// the same component.
    /// </summary>
    internal enum SuspendedPrimary
    {
        /// <summary>Renders the siblings after the component that suspended as well.</summary>
        RendersOn,

        /// <summary>Stops at the first component that suspends.</summary>
        Stops,

        /// <summary>Stops, and asks for a <see cref="RendersOn"/> render once the fallback has committed.</summary>
        StopsThenRendersOn,
    }

    /// <summary>
    /// Bitmask over the four <see cref="FiberUpdatePriority"/> values, used as the per-fiber pending-lane
    /// set. The priority space is fixed at exactly 4 members (Urgent=0 .. DeferredValue=3), and this type sits
    /// on the scheduler's hottest path (<see cref="FiberWorkLoop.ScheduleRerender"/> /
    /// <see cref="FiberWorkLoop.FlushState"/> run on every hook-driven update), so membership is tracked with
    /// a single byte rather than a general-purpose ordered-set container: no per-enrollment node allocation,
    /// no comparer indirection.
    /// </summary>
    internal struct FiberLaneSet
    {
        private byte _mask;

        /// <summary>Number of lanes currently enrolled (0-4).</summary>
        internal readonly int Count
        {
            get
            {
                var count = 0;
                // MUTANT_SURVIVES(equivalent): no lane maps to bit 4, so a scan one bit wider counts a
                // bit Add never sets.
                for (var bit = 0; bit < 4; bit++)
                {
                    if ((_mask & (1 << bit)) != 0)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        /// <summary>
        /// The numerically-lowest (highest-priority) enrolled lane. Undefined on an empty set by contract —
        /// every call site guards with <see cref="Count"/> or <see cref="Contains"/> before reading Min — but
        /// resolves to <c>default</c> (Urgent) rather than throwing, so a caller that skips the guard fails
        /// open into a plausible-looking value instead of an exception on the render hot path.
        /// </summary>
        internal readonly FiberUpdatePriority Min
        {
            get
            {
                // MUTANT_SURVIVES(equivalent): reaching bit 4 means bits 0-3 were all clear, and only a
                // lane is ever added, so the mask is empty and a wider scan still falls through to default.
                for (var bit = 0; bit < 4; bit++)
                {
                    if ((_mask & (1 << bit)) != 0)
                    {
                        return (FiberUpdatePriority)bit;
                    }
                }
                return default;
            }
        }

        internal static FiberLaneSet Of(FiberUpdatePriority priority)
        {
            var lanes = default(FiberLaneSet);
            lanes.Add(priority);
            return lanes;
        }

        internal void UnionWith(FiberLaneSet other) => _mask |= other._mask;

        internal readonly bool Contains(FiberUpdatePriority priority) => (_mask & (1 << (int)priority)) != 0;

        /// <summary>
        /// Enrolls <paramref name="priority"/>. Returns true iff it was not already enrolled — callers key
        /// first-enrollment-vs-coalesced-re-add decisions (e.g. where a transition's expiry starts, in
        /// <see cref="FiberWorkLoop.ScheduleRerender"/>) off this return value.
        /// </summary>
        internal bool Add(FiberUpdatePriority priority)
        {
            var bit = (byte)(1 << (int)priority);
            if ((_mask & bit) != 0)
            {
                return false;
            }
            _mask |= bit;
            return true;
        }

        /// <summary>Un-enrolls <paramref name="priority"/>. Returns true iff it had been enrolled.</summary>
        internal bool Remove(FiberUpdatePriority priority)
        {
            var bit = (byte)(1 << (int)priority);
            if ((_mask & bit) == 0)
            {
                return false;
            }
            _mask &= (byte)~bit;
            return true;
        }

        /// <summary>
        /// Un-enrolls everything outside <paramref name="lanes"/>. A caller that satisfied what was pending
        /// cannot express that as a set difference against a before-image, because <see cref="Add"/> is
        /// idempotent: a re-enrolment of an already-pending lane leaves the mask identical, so subtracting
        /// the before-image would discard it. It states the survivors instead — see
        /// <c>FiberRenderer.SubsumeFiberIntoThisPass</c>.
        /// </summary>
        internal void RetainAll(FiberLaneSet lanes) => _mask &= lanes._mask;

        internal void ExceptWith(FiberLaneSet other) => _mask &= (byte)~other._mask;

        internal readonly bool Overlaps(FiberLaneSet other) => (_mask & other._mask) != 0;

        internal void Clear() => _mask = 0;
    }

    /// <summary>
    /// Lazily allocated via <see cref="ComponentFiber.EnsureLanes"/> so a fiber that never enrolls in a
    /// lane pays no allocation for it. Holds only this fiber's own pending-lane queue
    /// (<see cref="FiberLaneSet"/>) and transition state — never a per-subtree aggregate.
    /// </summary>
    internal sealed class LaneState
    {
        public FiberLaneSet Queue;
        // Which lanes an enrolment request named since the last reset, as opposed to which the queue gained.
        // The two differ exactly when a request coalesces onto a lane already pending, and that is the case a
        // subsuming render's settle has to keep — see FiberRenderer.SubsumeFiberIntoThisPass.
        public FiberLaneSet LanesRequestedSinceReset;
        // The IHostScheduler.Now the expiry of the pending transition, and of the pending deferred value, counts from,
        // null before one is queued.
        public double? TransitionPendingSince;
        public double? DeferredPendingSince;
        // Whether the fiber waits in FiberWorkLoop for the async actions in flight.
        public bool WaitsForActions;
        // Whether the retry of the children it hides is all it waits for.
        public bool WaitsToRetry;
        // Whether the retry of a settled read is all the queued Urgent and Normal lanes are for.
        public bool ImmediateLaneIsARead;

        public void Clear()
        {
            Queue.Clear();
            LanesRequestedSinceReset.Clear();
            TransitionPendingSince = null;
            DeferredPendingSince = null;
            WaitsForActions = false;
            WaitsToRetry = false;
            ImmediateLaneIsARead = false;
        }
    }

    /// <summary>
    /// Identity that persists across re-renders for one component instance.
    /// Forms a parent/child linked-list tree via Parent / Child / Sibling pointers, and
    /// holds hook slots / context dependencies / refs / error boundary / suspense boundary.
    /// </summary>
    /// <remarks>
    /// Hook slots are aggregated on the Fiber. Render / commit / lane scheduling is driven by static method groups
    /// on <see cref="FiberRenderer"/> that take a fiber as argument (module-level functions operating on a
    /// fiber rather than instance methods).
    /// </remarks>
    public sealed class ComponentFiber
    {
        public ComponentFiber? Parent { get; private set; }
        public ComponentFiber? Child { get; private set; }
        public ComponentFiber? Sibling { get; private set; }

        /// <summary>
        /// Dispatch slot for re-render scheduling triggered by context value changes.
        /// Used by <see cref="FiberTreeTraversal.NotifyContextChanged"/> to notify consumers; the production
        /// handler queues the work on the Lane queue (<c>FiberUpdatePriority.Normal</c>) so context propagation
        /// commits at the next schedule cycle alongside other hook updates.
        /// </summary>
        /// <remarks>
        /// A cached static delegate is assigned via <see cref="FiberRenderer.CreateRoot"/>, eliminating per-fiber
        /// delegate allocation (zero-allocation design). Tests assign a mock delegate directly to verify dispatch behavior.
        /// </remarks>
        public Action<ComponentFiber>? RequestRenderForContextHandler;

        /// <summary>
        /// The propagation generation in which <see cref="RequestRenderForContextHandler"/> was last dispatched
        /// via <see cref="FiberTreeTraversal.NotifyContextChanged"/>.
        /// Sentinel for deduping double render-request of a consumer that depends on multiple keys within the same
        /// reconcile pass. The production path passes a positive generation from
        /// <see cref="ReconcilerContext.ContextPropagationGeneration"/>, so the comparison with the initial value -1
        /// (never fired) guarantees dispatch on the first invocation.
        /// Tests that do not require dedup pass through the <see cref="int.MinValue"/> sentinel without updating this field.
        /// </summary>
        internal int LastForceRenderGeneration { get; set; } = -1;

        /// <summary>
        /// Render delegate for a function component (the function reference that produces this fiber's tree).
        /// The wrapped tree from V.Mount or ComponentNode.Body via ComponentRegistry is stored here.
        /// </summary>
        internal Func<VNode>? Body { get; set; }

        /// <summary>
        /// Props value supplied by <c>V.Component&lt;TProps&gt;</c>. Re-assigned on each parent render
        /// so the closure-captured props seen by <see cref="Body"/> stay current.
        /// </summary>
        internal object? Props { get; set; }

        public bool IsErrorBoundary { get; internal set; }
        public bool IsSuspenseBoundary { get; internal set; }

        // Set on a fiber a suspended mount abandoned
        // (ComponentRegistry.DiscardSuspendedMountUnder); it waits for its reader's resolve to ask for the retry,
        // where FiberRenderer.NotifyAsyncResourceCompleted disposes it.
        internal bool MountDiscarded
        {
            get => _mountDiscarded;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _mountDiscarded = value;
            }
        }

        private bool _mountDiscarded;

        /// <summary>
        /// Set where an abandoned pass discarded this fiber's render, until a render of it is kept: the next walk
        /// that reaches the fiber renders it, as for a dirty one, though no flush does. Left off <c>IsDirty</c>
        /// because a flush that visits dirty fibers would render a component the pass mounted before the parent
        /// that places it has.
        /// </summary>
        internal bool RenderOwed
        {
            get => _renderOwed;
            set
            {
                _renderOwed = value;
                if (value) FiberPendingWork.MarkAncestors(this);
            }
        }

        private bool _renderOwed;

        // Set on each ancestor of a fiber that takes work of its own (FiberPendingWork.MarkAncestors), and cleared
        // only by FiberPendingWork when it finds nothing pending below, as React clears childLanes. A set bit
        // may be stale; a clear one is not: every ancestor of a fiber with pending work carries it.
        internal bool PendingWorkBelow
        {
            get => _pendingWorkBelow;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _pendingWorkBelow = value;
            }
        }

        private bool _pendingWorkBelow;

        /// <summary>
        /// True while this fiber is a primary (hidden) child of a wrapper-less Suspense that is currently
        /// showing its fallback. Written by <c>GeneralPathReconciler.ExpandSuspenseInline</c> over the
        /// fibers that expansion created, less the ones a nested Suspense that suspended created: that
        /// boundary owns its own primary subtree, so an enclosing one resolving leaves it
        /// hidden. Where the Suspense keeps its committed primary hidden, the fibers mounted inside that
        /// primary's elements are written too (<see cref="HiddenUnder"/>). <see cref="FiberWorkLoop.FlushState"/>'s
        /// offscreen guard defers a lane flush for offscreen fibers until the render that reveals them. It is
        /// per-fiber rather than per-boundary because one component fiber can render
        /// several Suspense nodes: that Suspense's own visible fallback subtree, and a sibling Suspense's
        /// children, sit under the same boundary and must still flush.
        /// </summary>
        internal bool IsOffscreen
        {
            get => _isOffscreen;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _isOffscreen = value;
            }
        }

        private bool _isOffscreen;

        // The hidden primary element whose Suspense made this fiber offscreen because the fiber is mounted inside
        // it, rather than because that Suspense's own walk mounted it; null otherwise. GeneralPathReconciler's
        // SetPrimaryHidden reveals the fiber only with that element, so an enclosing Suspense revealing leaves a
        // nested one's fibers hidden. Recorded as the node's own instance: a clip-path-* class that comes or goes
        // meanwhile changes the row that holds it.
        internal HostInstance HiddenUnder
        {
            get => _hiddenUnder;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _hiddenUnder = value;
            }
        }

        private HostInstance _hiddenUnder;

        // The fiber rendering the Suspense that keeps this fiber offscreen; null while it is shown, and under a
        // Suspense no component renders. FiberRenderer.NotifyAsyncResourceCompleted takes it as the Suspense this
        // fiber is inside, which the nearest boundary fiber above it need not be: that one can render a Suspense
        // this fiber sits beside.
        internal ComponentFiber? OffscreenUnder
        {
            get => _offscreenUnder;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _offscreenUnder = value;
            }
        }

        private ComponentFiber? _offscreenUnder;

        // The position the fiber's component node was last walked at in a container's walk, zero where it sat at the root
        // of a fiber's tree or of the container's children: which construct it sat in, which a deletion of the fiber is
        // attributed to (GeneralPathReconciler.AnchorOf). Positions restart for each container, so it means something
        // only beside the walk that reads it.
        internal long EnclosingTurn;

        // The fiber rendering the Suspense whose fallback this fiber was in when a walk last reached it, or null, as
        // GeneralPathReconciler.ExpandComponentInline writes it. A walk reaches only fibers below the one it renders
        // for, so the topmost fiber of a fallback is written only where a walk expands that Suspense, and keeps the
        // mark. ComponentBoundarySearch.FindSuspenseBoundaryAbove reads the chain of them.
        internal ComponentFiber? SuspenseFallbackOf
        {
            get => _suspenseFallbackOf;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _suspenseFallbackOf = value;
            }
        }

        private ComponentFiber? _suspenseFallbackOf;

        // Set while a Suspense keeps this fiber offscreen with its layout effects cleaned up — see
        // FiberEffects.HideLayoutEffects.
        internal bool LayoutEffectsHidden
        {
            get => _layoutEffectsHidden;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _layoutEffectsHidden = value;
            }
        }

        private bool _layoutEffectsHidden;

        // Set on the fiber of a V.Activity while it is hidden (GeneralPathReconciler.ExpandActivity).
        internal bool ActivityHidden
        {
            get => _activityHidden;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _activityHidden = value;
            }
        }

        private bool _activityHidden;

        // FiberWorkLoop.TransitionUpdates as the commit that hid this V.Activity ended, until the hidden render behind that
        // commit is kept (HiddenTierPass).
        internal int TransitionsAtTheHide { get; set; }

        // Set while a hidden V.Activity keeps this fiber's passive effects cleaned up (FiberEffects.DisconnectPassiveEffects),
        // which a Suspense hiding it does not.
        internal bool PassiveEffectsHidden
        {
            get => _passiveEffectsHidden;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _passiveEffectsHidden = value;
            }
        }

        private bool _passiveEffectsHidden;

        internal List<ContextDependency> Dependencies { get; private set; } = new();

        // Staging list for the render in progress: context reads land here and are swapped into
        // Dependencies only when the render settles, so a render that throws partway cannot leave
        // the committed list empty/partial (which would silently detach the fiber from future
        // Provider-change notifications). Swapped by reference — no per-render allocation.
        private List<ContextDependency> _stagedDependencies = new();
        private bool _isStagingDependencies;

        internal List<IFiberAsyncResource> AsyncSlots { get; } = new();
        private int _asyncSlotCursor;

        internal int AsyncSlotCursor => _asyncSlotCursor;

        internal int NextAsyncSlotIndex() => _asyncSlotCursor++;

        internal void ResetAsyncSlotCursor() => _asyncSlotCursor = 0;

        // Pending resources a transition's or a deferred value's render started, kept by slot index while a render of
        // another lane shows the slot's other key. The next render WaitsForALaterRender does not hold one back from takes
        // it, or disposes it where the slot's key is a different one; an unmount disposes it too.
        private Dictionary<int, IFiberAsyncResource>? _stashedAsync;

        // Resources out of their slot by index: Replaced, where the render that asked for another is yet to be kept or
        // given up, and otherwise asked for by a render that was given up, whose retry takes its own back, or moved from the
        // stash by a resource of another lane.
        private List<(int Index, IFiberAsyncResource Resource, bool Replaced)>? _setAsideAsync;

        // Replaces the slot's resource, which presented another key than the one now asked for. Returns the resource of
        // that key where one is kept out of the slot; otherwise null, and the caller starts a new one. What the render
        // has no more use for is disposed where the render is kept.
        internal FiberAsyncResource<T>? RestoreOrRetireAsync<T>(int index, IFiberAsyncResource? existing, object key)
        {
            var renderLane = FiberWorkLoop.RenderLane;
            var setAsideBefore = _setAsideAsync?.ToArray();
            var stashed = TakeStashedAsync(index);
            var stashedBefore = stashed;
            var restored = TakeSetAsideAsync<T>(index, key);
            if (restored == null && stashed != null)
            {
                restored = WhenKeyed<T>(stashed, key);
                if (restored != null) stashed = null;
            }
            if (existing != null && WaitsForALaterRender(existing, renderLane)
                && existing.Status == FiberAsyncResourceStatus.Pending)
            {
                GiveUpTheStash(index, stashed, existing);
                stashed = existing;
            }
            else
            {
                Replace(index, existing);
            }
            if (stashed != null && !WaitsForALaterRender(stashed, renderLane)) Replace(index, stashed);
            else StashAsync(index, stashed);
            var journal = Reconciler?.Context.Pass.Journal;
            var recorded = journal?.RecordBodyWrite(
                kept: () =>
                {
                    if (IsOffscreen) journal.LetReplacedReadsGoOnceShown(this);
                    else DisposeSetAside(index, renderLane);
                },
                givenUp: () => GiveUpReplacement(index, existing, stashedBefore, setAsideBefore));
            if (recorded != true) DisposeSetAside(index, renderLane);
            return restored;
        }

        // A slot has one stash, so a resource another lane wants makes room for the later one.
        private void GiveUpTheStash(int index, IFiberAsyncResource? stashed, IFiberAsyncResource later)
        {
            if (stashed != null) SetAside(index, stashed, replaced: !stashed.IsWantedBeside(later.WantedIn));
        }

        private void Replace(int index, IFiberAsyncResource? resource)
        {
            if (resource != null) SetAside(index, resource, replaced: true);
        }

        private void SetAside(int index, IFiberAsyncResource resource, bool replaced)
            => (_setAsideAsync ??= new()).Add((index, resource, replaced));

        // Whether the retry of another render is to take the resource back: a transition's or a deferred value's, where this
        // one is not of that lane.
        private static bool WaitsForALaterRender(IFiberAsyncResource resource, FiberUpdatePriority renderLane)
            => resource.IsWantedBeside(FiberLane.BackgroundLanesOf(renderLane));

        private void DisposeSetAside(int index, FiberUpdatePriority renderLane)
        {
            var lanes = FiberLane.BackgroundLanesOf(renderLane);
            _stashedAsync?.GetValueOrDefault(index)?.LetGo(lanes);
            _setAsideAsync?.RemoveAll(aside =>
            {
                if (aside.Index != index || (!aside.Resource.LetGo(lanes) && !aside.Replaced)) return false;
                aside.Resource.Dispose();
                return true;
            });
        }

        internal void DisposeReplacedAsync()
        {
            _setAsideAsync?.RemoveAll(static aside =>
            {
                if (aside.Replaced) aside.Resource.Dispose();
                return aside.Replaced;
            });
        }

        private void GiveUpReplacement(int index, IFiberAsyncResource? existing, IFiberAsyncResource? stashed,
            (int Index, IFiberAsyncResource Resource, bool Replaced)[]? setAside)
        {
            // An unmount disposed the slots, or CarriedReads took them.
            if (index >= AsyncSlots.Count) return;
            var askedFor = AsyncSlots[index];
            AsyncSlots[index] = existing!;
            TakeStashedAsync(index);
            StashAsync(index, stashed);
            _setAsideAsync = setAside == null ? new() : new(setAside);
            if (!HoldsAsync(askedFor)) _setAsideAsync.Add((index, askedFor, Replaced: false));
        }

        private FiberAsyncResource<T>? TakeSetAsideAsync<T>(int index, object key)
        {
            if (_setAsideAsync == null) return null;
            for (var i = 0; i < _setAsideAsync.Count; i++)
            {
                if (_setAsideAsync[i].Index != index || WhenKeyed<T>(_setAsideAsync[i].Resource, key) is not { } keyed) continue;
                _setAsideAsync.RemoveAt(i);
                return keyed;
            }
            return null;
        }

        private IFiberAsyncResource? TakeStashedAsync(int index)
            => _stashedAsync != null && _stashedAsync.Remove(index, out var stashed) ? stashed : null;

        private void StashAsync(int index, IFiberAsyncResource? resource)
        {
            if (resource != null) (_stashedAsync ??= new Dictionary<int, IFiberAsyncResource>())[index] = resource;
        }

        private static FiberAsyncResource<T>? WhenKeyed<T>(IFiberAsyncResource resource, object key)
        {
            var typed = resource as FiberAsyncResource<T>;
            if (typed == null) return null;
            return ObjectIs.AreEqualObjects(typed.ResourceKey, key) ? typed : null;
        }

        internal bool HoldsAsync(IFiberAsyncResource resource)
            => AsyncSlots.Contains(resource) || _stashedAsync?.ContainsValue(resource) == true
                || _setAsideAsync?.Exists(aside => ReferenceEquals(aside.Resource, resource)) == true;

        internal FiberLaneSet LanesOfScheduledUpdates()
        {
            var lanes = default(FiberLaneSet);
            if (StateSlots == null) return lanes;
            foreach (var slot in StateSlots) lanes.UnionWith(slot.LanesOfScheduledUpdates());
            return lanes;
        }

        // Hands the resources over rather than dispose them, onCompleted taking the place of this fiber's callback.
        internal AsyncReads TakeAsync(Action onCompleted)
        {
            var taken = new AsyncReads(
                AsyncSlots.Count == 0 ? null : new List<IFiberAsyncResource>(AsyncSlots), _stashedAsync,
                _setAsideAsync);
            AsyncSlots.Clear();
            _stashedAsync = null;
            _setAsideAsync = null;
            taken.BindTo(onCompleted);
            return taken;
        }

        internal void AdoptAsync(AsyncReads reads)
        {
            reads.BindTo(AsyncResourceCompleted);
            if (reads.Slots != null) AsyncSlots.AddRange(reads.Slots);
            _stashedAsync = reads.Stashed;
            _setAsideAsync = reads.SetAside;
        }

        internal void DisposeAsyncSlots()
        {
            if (_stashedAsync != null)
            {
                foreach (var stashed in _stashedAsync.Values) stashed.Dispose();
                _stashedAsync.Clear();
            }
            if (_setAsideAsync != null)
            {
                foreach (var aside in _setAsideAsync) aside.Resource.Dispose();
                _setAsideAsync.Clear();
            }
            for (var i = 0; i < AsyncSlots.Count; i++)
            {
                AsyncSlots[i]?.Dispose();
            }
            AsyncSlots.Clear();
            _asyncSlotCursor = 0;
        }

        #region Hook Slots

        // Each List is lazily allocated (null treated as empty) since most components use only a subset of hooks.

        internal List<HookStateSlot>? StateSlots;
        internal List<HookStoreSlot>? StoreSlots;
        internal List<HookEffectSlot>? Effects;
        internal List<HookEffectSlot>? PendingEffects;
        // When the mutation phase last reached the fiber (FiberEffects.ReachTurn).
        internal long MutationTurn;
        internal List<HookEffectSlot>? LayoutEffects;
        internal List<HookEffectSlot>? PendingLayoutEffects;
        internal List<HookEffectSlot>? InsertionEffects;
        internal List<HookEffectSlot>? PendingInsertionEffects;
        internal List<HookCallbackSlot>? CallbackSlots;
        internal List<HookImperativeHandleSlot>? ImperativeHandleSlots;
        internal List<HookRefSlot>? RefSlots;
        internal List<HookBlockerSlot>? BlockerSlots;
        internal List<HookMemoSlot>? MemoSlots;
        internal List<HookMemoValueSlot>? MemoValueSlots;
        internal List<HookMutationSlot>? MutationSlots;
        internal List<HookIdSlot>? IdSlots;
        internal List<HookDeferredValueSlot>? DeferredValueSlots;
        internal List<HookOptimisticSlot>? OptimisticSlots;

        // Never reset: only a difference between two readings in one render means anything, and
        // Hooks.StoreMemoizedVNode takes it against the reading Hooks.TryGetMemoizedVNode took at the gate.
        internal int HookCallCount;

        /// <summary>
        /// Cache field for the onCompleted callback of <see cref="Hooks.Use{T}"/> (Suspense) across re-renders,
        /// reducing GC allocations from per-render to once per fiber (zero-allocation design).
        /// </summary>
        private Action? _asyncResourceCompleted;

        internal Action AsyncResourceCompleted => _asyncResourceCompleted ??= OnAsyncResourceCompleted;

        private void OnAsyncResourceCompleted()
        {
            if (!IsDisposed) FiberRenderer.NotifyAsyncResourceCompleted(this);
        }

        /// <summary>
        /// Per-call-position transition slots for <see cref="Hooks.UseTransition"/>. Each call gets its own
        /// pending flag and a reference-stable starter, so two transitions in one component report independent
        /// <c>isPending</c> values. Lazily allocated; null treated as empty.
        /// </summary>
        internal List<HookTransitionSlot>? TransitionSlots;

        /// <summary>
        /// The transition slots — on this fiber or on any other component's — whose callback enrolled the
        /// Transition lane here, so the drain that commits this fiber's work reaches every slot waiting on it
        /// without walking the tree. The reverse of <see cref="HookTransitionSlot.EnrolledFibers"/>. Lazily
        /// allocated; null treated as empty.
        /// </summary>
        internal List<HookTransitionSlot>? EnrolledTransitionSlots;

        /// <summary>Position cursors per hook kind within one render cycle.</summary>
        internal HookIndexTable Indices;

        /// <summary>
        /// Whether the component is currently mounted (between Mount() completion and Unmount() start).
        /// Used to guard effects / state updates against an unmounted fiber.
        /// </summary>
        public bool IsMounted { get; internal set; }

        // Whether a commit's layout pass has reached this fiber shown (FiberEffects.RunLayoutSetup), which is when a
        // render of it first counts as committed, as a React fiber has a current once a commit includes it. A render a
        // Suspense keeps offscreen, or one whose time-sliced pass is still parked, has not reached that pass.
        internal bool HasCommitted;

#if UNITY_EDITOR
        // Set where a V.Activity shows it, until the commit has: StrictMode invokes its effects twice again.
        internal bool IsShownAgain;
#endif

        /// <summary>
        /// Flag indicating that Render() is currently executing. Referenced by HookGuard to validate
        /// the hook invocation context.
        /// </summary>
        public bool IsRendering { get; internal set; }

        /// <summary>
        /// True only while the component BODY is on the stack (a render-phase-loop attempt or the
        /// StrictMode diagnostic invocation) — a strict subset of <see cref="IsRendering"/>, which
        /// spans the whole render-and-commit flush. The distinction decides what a setter for this
        /// fiber's own state means: inside the body it is a render-phase update (discard the
        /// attempt and re-run), while later in the same flush (a callback ref invoked during the
        /// patch, an event dispatched from a detach) it schedules an ordinary follow-up render —
        /// treating commit-phase writes as render-phase ones silently discarded them, desyncing the
        /// slot value from the committed UI and poisoning the setter's equality bail.
        /// </summary>
        internal bool IsInRenderPhase;

#if UNITY_EDITOR
        /// <summary>
        /// Set only while the StrictMode diagnostic (throwaway second) render runs. Hooks consult this to
        /// suppress writes that would otherwise corrupt the already-committed render: effect registration does
        /// not overwrite the committed effect factory or re-queue pending effects, and externally visible writes
        /// such as <c>UseImperativeHandle</c>'s ref set are skipped. Idempotent reads (UseState / UseMemo /
        /// UseCallback with equal deps) are unaffected. Always cleared in the diagnostic pass's finally.
        /// </summary>
        internal bool IsStrictDiagnosticPass { get; set; }
#endif

        /// <summary>
        /// Set when a hook setter for this fiber's own state fires while this fiber is rendering
        /// (a render-phase setState on the currently rendering component). The render loop in
        /// <see cref="FiberRenderer"/> discards the in-progress output and re-runs Render() until
        /// no further render-phase update is requested, so render-phase updates are processed before
        /// the render commits.
        /// </summary>
        internal bool HasRenderPhaseUpdate { get; set; }

        /// <summary>
        /// Number of consecutive render-phase re-runs in the current render loop. Incremented on
        /// each synchronous re-run and reset once Render() settles without requesting another
        /// render-phase update. Exceeding <see cref="FiberBeginWork.RenderPhaseUpdateLimit"/> throws
        /// to surface an unconditional render-phase setState (a "too many re-renders" infinite loop).
        /// </summary>
        internal int RenderPhaseSetStateCounter { get; set; }

        /// <summary>
        /// Whether re-render is needed at the next FlushState (an update was requested via Hook setter / dispatch /
        /// store subscription). Marks the fiber dirty so it is re-rendered on the next flush.
        /// </summary>
        public bool IsDirty
        {
            get => _isDirty;
            internal set
            {
                _isDirty = value;
                if (!value) return;
                RenderBodyBesideRetry();
                FiberPendingWork.MarkAncestors(this);
            }
        }

        private bool _isDirty;

        // The lanes a Suspense's retry asked this fiber for (FiberWorkLoop.RequestSuspenseRetry), and those of them that
        // render its body for work beside the retry.
        internal FiberLaneSet RetryLanes;
        internal FiberLaneSet RetryBodyLanes;

        // ReconcilerContext.CountSuspenseWork as the children of the Suspenses this fiber renders were last asked for.
        internal int SuspenseAskedAt { get; set; }

        // How the render a retry asks for takes a suspend.
        internal SuspendedPrimary RetriedPrimary { get; set; }

        // Whether the render an enclosing walk has just made walked the committed output in place of the body, so its nodes
        // are the committed ones.
        internal bool WalkedCommittedOutput { get; set; }

        // The component whose Suspense renders its children again once a read this fiber took up settles (CarriedReads).
        internal ComponentFiber? RetriedByItsReads { get; set; }

        // Work of the fiber's own, or new inputs: a retry that was to walk the committed output renders the body.
        internal void RenderBodyBesideRetry() => RetryBodyLanes = RetryLanes;

        internal void RenderBodyBesideRetry(FiberLaneSet lanes)
        {
            lanes.RetainAll(RetryLanes);
            RetryBodyLanes.UnionWith(lanes);
        }

        /// <summary>
        /// Whether the component is already disposed. Used as a no-op guard on paths such as calling a setter
        /// from within Render.
        /// </summary>
        public bool IsDisposed { get; internal set; }

        /// <summary>
        /// Scheduling state holding the Lane queue / Transition state.
        /// Allocated only on demand (lazy init preserves zero-allocation for most components).
        /// </summary>
        internal LaneState? Lanes { get; set; }

        internal LaneState EnsureLanes() => Lanes ??= new LaneState();

        /// <summary>
        /// Null-safe read of the pending-lane mask (used by FiberWorkLoop / FiberLane's query paths). An
        /// unallocated <see cref="Lanes"/> (fiber currently clean) reads as an empty <see cref="FiberLaneSet"/>
        /// without allocating, preserving the lazy-init invariant. This is a read-only view: FiberLaneSet's
        /// Add/Remove/Clear mutate the struct in place and a property getter can only hand back a copy of it
        /// (CS1612), so enrollment/removal call sites go through <see cref="EnsureLanes"/> / <see cref="Lanes"/>
        /// directly against the backing <see cref="LaneState.Queue"/> field instead of through this accessor.
        /// </summary>
        internal FiberLaneSet LaneQueue => Lanes?.Queue ?? default;

        /// <summary>
        /// True while any <see cref="Hooks.UseTransition"/> slot on this fiber is pending. Derived from the
        /// per-slot flags (each <c>useTransition()</c> tracks its own pending); this is the aggregate query.
        /// </summary>
        internal bool IsTransitionPending
        {
            get
            {
                if (TransitionSlots == null)
                {
                    return false;
                }
                foreach (var slot in TransitionSlots)
                {
                    if (slot.IsPending)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        /// <summary>
        /// Records that a write made under <paramref name="slot"/>'s open transition scope enrolled the
        /// Transition lane on this fiber, so that slot stays pending past its callback until this fiber
        /// commits the write.
        /// </summary>
        internal void EnrolTransitionSlot(HookTransitionSlot slot)
        {
            // The two lists mirror each other. A transition can write every component of a tree, where few transitions
            // write one component.
            EnrolledTransitionSlots ??= new List<HookTransitionSlot>();
            if (EnrolledTransitionSlots.Contains(slot)) return;
            EnrolledTransitionSlots.Add(slot);
            (slot.EnrolledFibers ??= new List<ComponentFiber>()).Add(this);
            Reconciler?.Context.BatchScheduler.NoteEnrolment(this, slot);
        }

        /// <summary>
        /// Releases every transition slot waiting on this fiber's Transition work and clears the pending flag
        /// on those left with nothing outstanding anywhere. Called where that work is established as
        /// committed, and from the two places it will never commit from: unmount, and the scheduler dropping
        /// its lanes at its update-depth cap.
        /// </summary>
        internal void DischargeTransitionEnrolments()
        {
            if (EnrolledTransitionSlots == null)
            {
                return;
            }
            Discharge(EnrolledTransitionSlots);
            EnrolledTransitionSlots.Clear();
        }

        internal void DischargeEnrolmentsOfTransitionsStartedOutside()
        {
            var outside = EnrolledTransitionSlots?.FindAll(static slot => !HiddenActivities.Hide(slot.DeclaringFiber));
            if (outside is not { Count: > 0 }) return;
            Discharge(outside);
            EnrolledTransitionSlots!.RemoveAll(outside.Contains);
        }

        private void Discharge(List<HookTransitionSlot> slots)
        {
            UnsettleOnDiscard(slots);
            foreach (var slot in slots)
            {
                slot.EnrolledFibers?.Remove(this);
                if (FiberWorkLoop.LeavesTheClearToTheActions(slot, this) || !SettleIfNothingOutstanding(slot))
                {
                    continue;
                }
                // This fiber's own render reads the clear, or has shown it. So has the declaring component's where it came
                // ahead of this one, and where the render it asked for is still to come (HookTransitionSlot.ReadPending)
                // that one shows it.
                if (ReferenceEquals(slot.DeclaringFiber, this) || !slot.LastRenderedPending
                    || slot.DeclaringFiber.LaneQueue.Contains(FiberUpdatePriority.Transition))
                {
                    continue;
                }
                RequestRenderForClearedPending(slot);
            }
        }

        /// <summary>
        /// Asks the component that declared <paramref name="slot"/> for the render that observes its now-false
        /// <c>isPending</c>. Clearing the flag renders nothing by itself, so a clear reached from a path
        /// that renders nobody — a drain of some other component's tree, an async action's completion — leaves
        /// the indicator on screen without this.
        /// </summary>
        internal static void RequestRenderForClearedPending(HookTransitionSlot slot)
            => RequestRenderForSettledTransition(slot.DeclaringFiber);

        /// <summary>
        /// Shared by the two things a transition's settle leaves on screen with no render behind them: the
        /// declaring component's lit <c>isPending</c>, and the optimistic entries the transition owned.
        /// </summary>
        internal static void RequestRenderForSettledTransition(ComponentFiber fiber)
        {
            if (fiber is not { IsMounted: true, IsDisposed: false })
            {
                return;
            }
            // Urgent inside a discrete handler, on the rule an ordinary state update made there follows: the
            // clear belongs to the interaction being serviced and commits with it. Never the Transition lane,
            // though, even where this is reached inside an open transition scope — this render is what takes
            // the indicator down, and the delayed tier would hold it up until a later scheduler pass.
            FiberWorkLoop.ScheduleRerender(
                fiber,
                FiberWorkLoop.IsInDiscreteEvent ? FiberUpdatePriority.Urgent : FiberUpdatePriority.Normal);
            fiber.Reconciler?.Context.BatchScheduler.NoteSettleRender(fiber);
        }

        /// <summary>
        /// Settles this fiber's transition bookkeeping where its Transition work is established as committed:
        /// the slots that enrolled work here are released, and those of them — plus this fiber's own — left
        /// with nothing outstanding anywhere clear their pending flag.
        /// </summary>
        internal void SettleTransitionPending()
        {
            // Work that waits for the async actions in flight is not committed.
            if (Lanes is not { WaitsForActions: true }
                && !(FiberWorkLoop.TransitionsWaitForActions && QueuedTransitions().Last > 0))
            {
                DischargeTransitionEnrolments();
            }
            ClearSettledTransitionPending();
        }

        /// <summary>
        /// Clears the pending flag on this fiber's own transition slots with nothing outstanding, leaving the
        /// rest lit. Used where the pending Transition lane is not evidence either way: see
        /// <c>FiberRenderer.SubsumeFiberIntoThisPass</c>, whose surviving lane may have been requested by a
        /// different hook during the render it settles.
        /// </summary>
        internal void ClearSettledTransitionPending()
        {
            if (TransitionSlots == null)
            {
                return;
            }
            UnsettleOnDiscard(TransitionSlots);
            foreach (var slot in TransitionSlots)
            {
                if (!SettleIfNothingOutstanding(slot)) slot.RetireEntriesShownCleared();
            }
        }

        // A settle ahead of a wave's commit is part of the render, which a suspend can still give up.
        private void UnsettleOnDiscard(List<HookTransitionSlot> slots)
        {
            var context = Reconciler?.Context;
            if (context is not { WaveCanBeGivenUp: true }) return;
            foreach (var slot in slots)
            {
                if (slot.IsPending || slot.HasQueuedWork) context.Pass.Undo.Add(new UndoStep(slot.Checkpoint()));
            }
        }

        // True when this cleared a flag that was lit, which is what a caller owing the declaring component a
        // render keys off.
        // A callback still on the stack settles at its own exit instead: it can enrol further fibers, and
        // nothing would light the flag again after a clear here. An awaiting async action is the same case
        // one await out — its updates have not been scheduled yet, so nothing outstanding does not mean
        // settled, and its completion path is what clears the flag.
        private static bool SettleIfNothingOutstanding(HookTransitionSlot slot)
        {
            if (slot.HasActiveOwner || slot.IsAsyncInFlight || slot.HasQueuedWork)
            {
                return false;
            }
            var wasPending = slot.IsPending;
            slot.IsPending = false;
            return wasPending;
        }

        /// <summary>
        /// Opens the window the settle of <c>FiberRenderer.SubsumeFiberIntoThisPass</c> and of
        /// <c>FiberRenderer.NotifyAsyncResourceCompleted</c> reads, resetting both records it consumes: which lanes
        /// the render asks for again, and which transition slots enrolled work here.
        /// Everything queued before the window is what that render satisfies, except the state updates its lane
        /// skips, so the settle runs ahead of the render — as it does in <c>FiberWorkLoop.FlushState</c>, whose
        /// commit render is likewise the one that observes <c>isPending</c> already false.
        /// </summary>
        /// <remarks>
        /// <see cref="Lanes"/> is left unallocated on purpose — a fiber with no <see cref="LaneState"/> has
        /// nothing pending, and <see cref="EnsureLanes"/> here would allocate one for the lane-less majority
        /// of inline re-renders.
        /// </remarks>
        internal void OpenSubsumedRenderWindow()
        {
            Lanes?.LanesRequestedSinceReset.Clear();
            // The render skips the state updates queued here beyond its lane, and a transition's write and the clear of
            // its flag are among them, so the enrolments are kept for the render that applies them.
            if (HoldsSkippedStateUpdate() || HoldsASkippedClear()) return;
            DischargeTransitionEnrolments();
            // The render that follows shows what the settle leaves (RequestRenderForSettledTransition).
            if (Lanes == null) return;
            Lanes.LanesRequestedSinceReset.Remove(FiberUpdatePriority.Urgent);
            Lanes.LanesRequestedSinceReset.Remove(FiberUpdatePriority.Normal);
        }

        private bool HoldsASkippedClear()
        {
            if (EnrolledTransitionSlots == null || FiberWorkLoop.HiddenLanes.Transitions > 0) return false;
            foreach (var slot in EnrolledTransitionSlots)
            {
                if (ReferenceEquals(slot.DeclaringFiber, this)
                    && !FiberWorkLoop.TakesUp(FiberWorkLoop.RenderLane, FiberUpdatePriority.Transition, slot.ClearOrder)) return true;
            }
            return false;
        }

        internal bool HoldsAClearLeftBehind()
            => FiberWorkLoop.TransitionsLeftBehind > 0
                && EnrolledTransitionSlots?.Exists(slot => ReferenceEquals(slot.DeclaringFiber, this)
                    && slot.ClearOrder <= FiberWorkLoop.TransitionsLeftBehind) == true;

        private bool HoldsSkippedStateUpdate()
        {
            if (StateSlots == null) return false;
            foreach (var slot in StateSlots)
            {
                if (slot.HoldsSkippedUpdate()) return true;
            }
            return false;
        }

        // The Order of the first and of the last of the transitions' updates queued here, 0 where there is none.
        internal (int First, int Last) QueuedTransitions()
        {
            var (first, last) = (0, 0);
            if (StateSlots == null) return (first, last);
            foreach (var slot in StateSlots) slot.ReadQueuedTransitions(ref first, ref last);
            return (first, last);
        }

        /// <summary>
        /// Hands every transition slot back to nobody, called from unmount. The slot list survives an unmount
        /// so a remount reuses it, and an async action that outlives the unmount cannot run its own release —
        /// so without this a remounted component's first <c>startTransition</c> would find the slot still
        /// owned and join a transition that no longer exists.
        /// </summary>
        internal void ReleaseTransitionSlotOwnership()
        {
            if (TransitionSlots == null)
            {
                return;
            }
            foreach (var slot in TransitionSlots)
            {
                slot.OwnerGeneration++;
                slot.OwnerDepth = 0;
                slot.AsyncOwnerDepth = 0;
                ClearTransitionEnrolments(slot);
                slot.IsPending = false;
                slot.PendingError = null;
            }
        }

        internal void ClearOptimisticSlots()
        {
            if (OptimisticSlots == null)
            {
                return;
            }
            foreach (var slot in OptimisticSlots)
            {
                slot.DetachFromOwners();
            }
            OptimisticSlots.Clear();
        }

        // Unwinds both sides of the enrolment record, so no fiber is left holding a slot that has stopped
        // waiting on it.
        private static void ClearTransitionEnrolments(HookTransitionSlot slot)
        {
            if (slot.EnrolledFibers == null)
            {
                return;
            }
            foreach (var fiber in slot.EnrolledFibers)
            {
                fiber.EnrolledTransitionSlots?.Remove(slot);
            }
            slot.EnrolledFibers.Clear();
        }

        // The cursors (and AsyncSlotCursor) as the last render that passed HookCountSentinel.ValidateAndCommit
        // left them, which the sentinel holds the next render to. Unmounting clears HasCommittedHookCounts,
        // so a remount is not compared.
        internal HookIndexTable CommittedHookCounts;
        internal int CommittedAsyncSlotCount;
        internal bool HasCommittedHookCounts;

        /// <summary>Cumulative count of successful renders. Used for debugging / profiling.</summary>
        public int RenderCount;

        /// <summary>
        /// The Reconciler instance responsible for reconciling this Fiber subtree. Currently per-Fiber
        /// (each component has its own Reconciler).
        /// </summary>
        internal Reconciler? Reconciler { get; set; }

        /// <summary>
        /// Set on the top-level child fiber of a detached mount (a Portal's children, or a
        /// VirtualList's controller-rendered items). Those subtrees mount outside the normal parent-walked
        /// reconcile, so an isolated re-render's spine parent-walk cannot reach the host's enclosing
        /// Providers. This names the host whose captures hold the context around the detached mount, so
        /// <see cref="FiberContextSpine"/> can rebuild it directly. Null for every non-detached-top fiber.
        /// </summary>
        internal DetachedMountContext? DetachedMountContext { get; set; }

        /// <summary>
        /// The host instance into which this fiber's rendered output is committed as children.
        /// In wrapper-mounted mode this is a dedicated wrapper owned by the fiber; in
        /// inline-mounted mode (<see cref="IsInlineMounted"/>=true) it is a parent shared with
        /// sibling fibers, with the sub-range
        /// <c>[<see cref="MountSlotStart"/>, <see cref="MountSlotStart"/> + <see cref="MountSlotCount"/>)</c>
        /// owned by this fiber.
        /// </summary>
        internal HostInstance MountPoint { get; set; }

        // The instance on screen the rows are children of, which for a Portal's rows is its target.
        internal HostInstance MountHost
            => MountPoint.ElementOrNull() is { } element ? ChildListWrites.HostOf(element).AsInstance() : MountPoint;

        /// <summary>
        /// Absolute starting index in <see cref="MountPoint"/>.children at which this fiber's
        /// rendered output begins. Always 0 in wrapper-mounted mode; non-zero for inline-mounted
        /// fibers that share <see cref="MountPoint"/> with sibling fibers.
        /// A walk that re-places the fiber writes it where it places the rows,
        /// <c>GeneralPathReconciler.FinalizeGeneralCommit</c>, rather than where it decides to: until then it
        /// names the rows the container still holds, which is what a boundary catching inside that walk
        /// rewrites, and a walk that aborts before placing leaves it naming them.
        /// </summary>
        internal int MountSlotStart
        {
            get => _mountSlotStart;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordSlots(this);
                _mountSlotStart = value;
            }
        }

        private int _mountSlotStart;

        /// <summary>
        /// Number of slots in <see cref="MountPoint"/>.children currently owned by this fiber.
        /// The sentinel <c>-1</c> means "owns the entire children list" (wrapper-mounted default);
        /// non-negative values are used by inline-mounted fibers. Written beside
        /// <see cref="MountSlotStart"/> where a walk places the rows, and changed by
        /// <c>FiberCommitWork.PropagateInlineSlotShift</c> when this fiber's rows change or those of a fiber
        /// they hold do.
        /// </summary>
        internal int MountSlotCount
        {
            get => _mountSlotCount;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordSlots(this);
                _mountSlotCount = value;
            }
        }

        private int _mountSlotCount = -1;

        /// <summary>
        /// True when this fiber's output VEs sit directly in <see cref="MountPoint"/>.children at
        /// the <see cref="MountSlotStart"/> sub-range (shared with sibling fibers). False when a
        /// dedicated wrapper VE is used and the fiber owns the entire MountPoint's children.
        /// </summary>
        internal bool IsInlineMounted { get; set; }

        /// <summary>
        /// The Portal placeholder whose children reconcile last reached this fiber, or null for one
        /// reached outside any Portal. A Portal's top-level Component child mounts inline on the Portal's
        /// container, so it is a sibling of the elements a portal teardown removes rather than a descendant of
        /// any of them.
        /// Rewritten whenever a reconcile reaches the fiber rather than at creation only, so it names the
        /// Portal of the last reconcile to reach it; a fiber the teardown must reach that carries none is
        /// reached instead through the parent index (ComponentRegistry.DisposeInlineFibersOwnedByPortal owns
        /// which is which).
        /// </summary>
        internal HostInstance OwningPortalPlaceholder { get; set; }

        // The presence and key of the AnimatePresence child this fiber was last expanded inside. A presence this
        // fiber, or a fiber below it, first mounts in a render of its own has no emission of that child around
        // it, and reads the child from here (GeneralPathReconciler.ReadEnclosingPresence).
        internal ReconcilerContext.PresenceBoundaryState? EnclosingPresence
        {
            get => _enclosingPresence;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _enclosingPresence = value;
            }
        }

        private ReconcilerContext.PresenceBoundaryState? _enclosingPresence;

        internal string? EnclosingPresenceKey
        {
            get => _enclosingPresenceKey;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _enclosingPresenceKey = value;
            }
        }

        private string? _enclosingPresenceKey;

        // Whether a Motion this fiber mounts outside every presence emission withholds its mount enter: what
        // MotionContext.EntersBlocked said where the fiber was created, else its parent's answer.
        internal bool BlocksInitialEnters { get; set; }

        // The captures a render of this fiber took of the detached hosts in its output ahead of FiberRenderer keeping
        // that output; DetachedHost.CommitCapturesOf owns them.
        internal List<DetachedHostCapture>? CapturesAwaitingCommit { get; set; }

        // Whether this fiber's last render waits for a Suspense or the pass to keep or discard it
        // (FiberRenderer.SettleHooks), until FiberHookCommit hands the decision to DetachedHost.SettleCapturesOf.
        internal bool RenderUndecided { get; set; }

        /// <summary>The VNode array fixed by the previous reconcile. Serves as the "old" side for the next reconcile.</summary>
        internal VNode?[]? PreviousTree
        {
            get => _previousTree;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordTrees(this);
                _previousTree = value;
            }
        }

        private VNode?[]? _previousTree;

        // The last array FiberContextSpine asked whether this fiber's output holds a node that pushes context, and
        // the answer, so a spine walk over an unchanged output reads it rather than scanning the output again.
        internal VNode?[]? ContextFreeOutput { get; set; }
        internal bool ContextFreeOutputAnswer { get; set; }

        // The output a reconcile of this fiber's own rows is writing ahead of PreviousTree, which takes it only once that
        // reconcile has returned, for a FiberContextSpine rebuilt meanwhile to read in its place — the drains that end a
        // pass run inside its reconcile. FiberCommitWork.ReconcileRows owns when it is set and cleared.
        internal VNode?[]? ReconcilingTree
        {
            get => _reconcilingTree;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _reconcilingTree = value;
            }
        }

        private VNode?[]? _reconcilingTree;

        /// <summary>
        /// The <see cref="ComponentNode"/> occurrence this fiber currently answers for: written on every
        /// <c>ComponentRegistry.GetOrCreate</c> that reaches the fiber, beside <see cref="Body"/>, so it
        /// names an occurrence of the most recent render to reach it — which is not always the render that
        /// fixed the ancestor's <see cref="PreviousTree"/>, because a render whose output is discarded has
        /// already written its nodes onto the children it reached. <see cref="SourceTree"/> is what pairs the
        /// two, and <see cref="FiberContextSpine"/> compares nodes only where they pair and only while
        /// descending the ancestor's own output; its <c>SpineWalk</c> owns the second of those conditions.
        /// </summary>
        internal ComponentNode? SourceNode { get; set; }

        /// <summary>Whether <paramref name="method"/> is the method this fiber's node names as its identity.</summary>
        internal bool RendersComponent(RuntimeMethodHandle method)
            => SourceNode?.ResolvedIdentity is System.Reflection.MethodInfo identity
                && identity.MethodHandle.Equals(method);

        /// <summary>
        /// The node array <see cref="SourceNode"/> was read from — the output of the render that was expanding
        /// when this fiber was last reached. It is <see cref="PreviousTree"/> of the fiber above only where
        /// that render's output was committed AND reached this fiber, which is what
        /// <see cref="FiberContextSpine"/> tests before comparing nodes, against the array its OwnOutput picks
        /// for this fiber: a render whose output was discarded
        /// leaves the tree above at the array it kept while this names the discarded one, and a time-sliced
        /// pass that parked before reaching this fiber leaves this naming the array the one above moved off.
        /// </summary>
        internal VNode?[]? SourceTree { get; set; }

        /// <summary>
        /// Set where <c>FiberErrorBoundary.TryShowFallback</c> writes the fallback over
        /// <see cref="PreviousTree"/>, cleared at the top of every <c>FiberRenderer.RenderAndReconcile</c>
        /// for this fiber. What it answers that the reconciler's own abort flag cannot is which fiber the
        /// fallback belongs to: the abort is shared by every Reconciler on one context, so a descendant
        /// boundary catching raises it for an ancestor whose committed tree is still the one in the DOM.
        /// </summary>
        internal bool FallbackReplacedPreviousTree
        {
            get => _fallbackReplacedPreviousTree;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _fallbackReplacedPreviousTree = value;
            }
        }

        private bool _fallbackReplacedPreviousTree;

        /// <summary>Reference to the previous tree retained during a pending time-sliced reconcile.</summary>
        internal VNode?[]? PendingOldTree
        {
            get => _pendingOldTree;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordTrees(this);
                _pendingOldTree = value;
            }
        }

        private VNode?[]? _pendingOldTree;

        /// <summary>
        /// Frame budget (milliseconds) chosen for the in-flight reconcile by the lane that started it. A resume
        /// (<c>FiberWorkLoop.ContinueReconcile</c>) reads it so the continuation runs at the same budget, keeping
        /// a Transition slice time-sliced across frames. 0 for synchronous lanes.
        /// </summary>
        internal double PendingReconcileBudgetMs { get; set; }

        /// <summary>
        /// The lane that started the in-flight reconcile, which a resume restores
        /// <c>FiberWorkLoop.RenderLane</c> to. A parked slice can
        /// still evaluate component bodies: <c>GeneralPathReconciler.NeedsExpansion</c> looks one level
        /// down, so a container of host children whose own descendants are components takes the
        /// time-sliced path and expands them on resume.
        /// </summary>
        internal FiberUpdatePriority PendingReconcileLane { get; set; } = FiberUpdatePriority.Normal;

        /// <summary>What a resume restores <c>FiberWorkLoop.HiddenLanes</c> to, as <see cref="PendingReconcileLane"/>.</summary>
        internal HiddenLanes PendingReconcileHiddenLanes { get; set; }

        /// <summary>Sentinel indicating whether the asynchronous effect flush has been scheduled via schedule.Execute.</summary>
        internal bool EffectFlushScheduled { get; set; }

        /// <summary>
        /// Ref passed by the parent via <c>V.Component&lt;TRef&gt;(componentRef:)</c>. Retrieved via the
        /// <c>ForwardedRef&lt;T&gt;()</c> hook.
        /// </summary>
        internal IHookRefSetter? ExternalRef { get; set; }

        /// <summary>
        /// Fallback factory registered by a function-style Error Boundary via <see cref="Hooks.UseFallback"/>.
        /// Called from the <see cref="FiberErrorBoundary.TryCatch"/> path when a child exception is caught,
        /// returning a fallback VNode. Overwritten on each render (Hook rule: must always be called).
        /// </summary>
        internal Func<Exception, ErrorInfo, VNode>? FallbackFactory { get; set; }

        /// <summary>
        /// True while this boundary is in the middle of rendering/reconciling its own fallback UI. An
        /// exception raised by that fallback content (rather than the original throw it is responding to)
        /// re-enters <see cref="FiberErrorBoundary.TryCatch"/> for this SAME fiber via the normal
        /// per-fiber render catch; the guard makes that re-entrant call decline immediately instead of
        /// attempting to show the (already failing) fallback again, so propagation continues to the next
        /// ancestor boundary instead of recursing without bound.
        /// </summary>
        internal bool IsShowingFallback
        {
            get => _isShowingFallback;
            set
            {
                Reconciler?.Context.Pass.Journal.RecordBoundary(this);
                _isShowingFallback = value;
            }
        }

        private bool _isShowingFallback;

        // Set while a frame that expands or reconciles this boundary's output is on the stack to catch a render
        // error below it: GeneralPathReconciler.ExpandBoundaryInline and Reconciler.ReconcileCatching set it, and
        // FiberErrorBoundary.TryCatch reads it.
        internal bool CatchesInTheWalk { get; set; }

        // What this boundary caught, set where the catch succeeds: React's boundary keeps its error state until it
        // remounts, which here is a new fiber. FiberErrorBoundary.OutputOf reads it. Cleared by RouteErrorBoundary on
        // a new location, as React Router's boundary resets there, by a reset FiberErrorBoundary.QueueReset
        // queued, which is react-error-boundary's, and by a Suspense expansion whose primary
        // suspends, which discards the render that caught, where that expansion's own walk reached the boundary.
        internal (Exception Error, ErrorInfo Info)? CaughtError
        {
            get => _caughtError;
            set
            {
                _caughtError = value;
                if (value != null) return;
                CarriedEarlierCaptures = null;
                CatchUnreported = false;
                CatchReportedFromCarry = false;
                RemountsFallback = false;
            }
        }

        private (Exception Error, ErrorInfo Info)? _caughtError;

        // Set where the boundary caught an error whose fallback suspended: the catch is reported by the first render
        // whose fallback reconciles without suspending (FiberErrorBoundary.ReportCarriedCatch), not at the catch. Clearing
        // CaughtError clears it.
        internal bool CatchUnreported { get; set; }

        // The captures taken with the one CaughtError holds, which FiberErrorBoundary.ReportCarriedCatch reports ahead of it.
        internal List<(Exception Error, ErrorInfo Info)>? CarriedEarlierCaptures { get; set; }

        // Set once ReportCarriedCatch has queued the report, until the commit delivers it: a Suspense whose primary
        // suspends discards the report, and the boundary then owes it again rather than forgetting the catch
        // (GeneralPathReconciler.ForgetCatchesOfTheDiscardedPrimary).
        internal bool CatchReportedFromCarry { get; set; }

        // Set where the rows this boundary shows are not those of the fallback it renders next: a catch whose walk was
        // given up, and a capture or an error of the swap caught since. The render that shows that fallback unmounts
        // them first (BoundaryRemounts.Open, FiberErrorBoundary.UnmountForTheFallback). Clearing CaughtError clears it.
        internal bool RemountsFallback { get; set; }

        // The fibers of a fallback whose walk was given up that its reads resolve through, registered nowhere until
        // the next fallback mounts or the boundary resets (BoundaryRemounts.TakeFallbackDown).
        internal List<ComponentRegistry.InlineEntry>? HeldFallback { get; set; }

        // Errors a commit's effects and refs threw below this boundary, queued by CommitErrors.Capture and taken by
        // the boundary's next render (FiberErrorBoundary.OutputOf), in the order they were captured.
        internal List<(Exception Error, ErrorInfo Info, long Sequence)>? PendingCaptures { get; set; }

        // What made the boundary's swap to its fallback fail, where reconciling the fallback threw rather than a
        // render inside it: the error the boundary above is handed (FiberErrorBoundary.TryCatch).
        internal Exception? FallbackReconcileFailure { get; set; }

        // The onReset the last committed render of Hooks.UseErrorBoundaryReset passed, as the library calls this.props'.
        internal Action<ErrorBoundaryResetDetails>? OnErrorBoundaryReset { get; set; }

        internal QueuedErrorBoundaryReset QueuedReset { get; set; }

        // Where one queued on the Transition lane stands among the transitions' updates (FiberWorkLoop.TransitionUpdates).
        internal int QueuedResetOrder { get; set; }

        // A boundary the framework renders for its own purposes (RouteErrorBoundary, an Await's), which
        // Hooks.UseErrorBoundary passes over as react-error-boundary's context passes over React Router's.
        internal bool IsFrameworkErrorBoundary { get; set; }

        // The fiber V.Mount creates. It takes an error no boundary below it caught by rendering nothing, as React's
        // root renders null, and reports it to MountOptions.OnUncaughtError rather than OnCaughtError. It is not an
        // IsErrorBoundary, which is public and which Hooks.UseErrorBoundary looks for.
        internal bool IsMountRoot { get; set; }

        internal bool CatchesErrors => IsErrorBoundary || IsMountRoot;

        // Set on every fiber of a deletion before the first of their cleanups runs, so an error one of them throws
        // passes over the rest of the deletion in the boundary search (ComponentBoundarySearch.PropagateFrom), to
        // NearestAncestorOutsideTheDeletion. That is recorded for every fiber of the deletion once all of them are
        // marked and before any is disposed: disposing one detaches it from its parent, so a search reaching it
        // through the parent chain afterwards would stop there.
        internal bool IsBeingDeleted { get; private set; }

        internal ComponentFiber? NearestAncestorOutsideTheDeletion { get; private set; }

        // The parent this fiber had where it is one of a deletion's fibers below another, which a passive cleanup's
        // component stack reads once disposal has detached it, and stops at the deletion's root, as React's does
        // (FiberErrorBoundary.BuildComponentStack).
        internal ComponentFiber? ParentInTheDeletion { get; private set; }

        private void MarkBeingDeleted() => IsBeingDeleted = true;

        private void RecordTheNearestAncestorOutsideTheDeletion()
        {
            var ancestor = Parent;
            while (ancestor is { IsMountRoot: false } && (ancestor.IsBeingDeleted || ancestor.IsDisposed))
            {
                ancestor = ancestor.Parent;
            }
            NearestAncestorOutsideTheDeletion = ancestor;
            ParentInTheDeletion = Parent is { IsBeingDeleted: true } ? Parent : null;
        }

        // Every fiber of one deletion, marked and then given its nearest ancestor outside it.
        internal static void BeginDeletion(List<ComponentFiber> fibers)
        {
            if (ChildListWrites.UndoablePass is { } pass)
            {
                foreach (var fiber in fibers) pass.UndoDeletionMark(new DeletionMark(fiber));
            }
            foreach (var fiber in fibers) fiber.MarkBeingDeleted();
            foreach (var fiber in fibers) fiber.RecordTheNearestAncestorOutsideTheDeletion();
        }

        // What a fiber held of an earlier deletion as another marks it.
        internal readonly struct DeletionMark
        {
            private readonly ComponentFiber _fiber;
            private readonly bool _deleted;
            private readonly ComponentFiber? _outside;
            private readonly ComponentFiber? _inside;

            internal DeletionMark(ComponentFiber fiber)
            {
                _fiber = fiber;
                _deleted = fiber.IsBeingDeleted;
                _outside = fiber.NearestAncestorOutsideTheDeletion;
                _inside = fiber.ParentInTheDeletion;
            }

            internal void Undo()
            {
                _fiber.IsBeingDeleted = _deleted;
                _fiber.NearestAncestorOutsideTheDeletion = _outside;
                _fiber.ParentInTheDeletion = _inside;
            }
        }

        private ErrorBoundaryReset? _errorBoundaryReset;

        internal ErrorBoundaryReset ResetHandle => _errorBoundaryReset ??= new ErrorBoundaryReset(this);

        /// <summary>
        /// Set when this boundary's own fallback content throws while <see cref="IsShowingFallback"/> is
        /// true (the re-entrant <see cref="FiberErrorBoundary.TryCatch"/> call this triggers declines and
        /// records it here instead of recursing). Read once, immediately after the fallback's Reconcile
        /// call returns, to tell "the fallback rendered cleanly" apart from "the fallback's own content
        /// failed and was logged or escalated elsewhere" — both leave the Reconcile call itself returning
        /// normally, so nothing else observes the difference. Reset before each fallback attempt.
        /// </summary>
        internal bool FallbackContentFailed { get; set; }

        /// <summary>
        /// Calls <c>Set(null)</c> on every ref registered by <see cref="UseImperativeHandle"/>.
        /// Responsible for resetting the parent-side <c>Ref&lt;T&gt;.Current</c> to null.
        /// </summary>
        internal void ClearImperativeHandleSlots()
        {
            if (ImperativeHandleSlots == null) return;
            foreach (var entry in ImperativeHandleSlots)
            {
                entry.HandleRef?.Set(null);
            }
            ImperativeHandleSlots.Clear();
        }

        private static void DisposeAndClear<T>(List<T>? slots) where T : IDisposable
        {
            if (slots == null) return;
            foreach (var slot in slots)
            {
                slot?.Dispose();
            }
            slots.Clear();
        }

        /// <summary>
        /// Disposes all Store subscription slots. Called on Unmount.
        /// </summary>
        internal void DisposeStoreSlots() => DisposeAndClear(StoreSlots);

        /// <summary>
        /// Disposes all Blocker registration handles. Called on Unmount.
        /// </summary>
        internal void DisposeBlockerSlots() => DisposeAndClear(BlockerSlots);

        /// <summary>
        /// Releases all memoization slots. Called on Unmount; severs references to CachedResult (VNode) and LastDeps.
        /// </summary>
        internal void DisposeMemoSlots()
        {
            if (MemoSlots == null) return;
            MemoSlots.Clear();
        }

        /// <summary>
        /// Marks all memoization slots as stale so the next render takes the cache-miss path and rebuilds
        /// its VNode subtree. The slot list (and per-slot index) is preserved so SG / ILPP emitted code
        /// still maps slot index → slot correctly across the invalidation. The staged values go too: a scope
        /// the next render does not reach stages nothing, and the settle would otherwise promote the stale
        /// pair back over the invalidation.
        /// </summary>
        /// <remarks>
        /// Use when a commit path needs the component's VNode subtree re-walked even though the component's
        /// own hook inputs are unchanged (the caller is responsible for triggering the re-render).
        /// </remarks>
        internal void InvalidateMemoCache()
        {
            if (MemoSlots == null) return;
            foreach (var slot in MemoSlots)
            {
                if (slot == null) continue;
                slot.LastDeps = null;
                slot.CachedResult = null;
                slot.NextDeps = null;
                slot.NextCachedResult = null;
                slot.CachedValue = null;
                slot.NextCachedValue = null;
            }
        }

        /// <summary>
        /// Drops the mutation slots on Unmount. A call in flight keeps running and is not cancelled; its
        /// continuation checks <see cref="HookMutationSlot.Retired"/> before it writes the handle.
        /// </summary>
        internal void DisposeMutationSlots()
        {
            if (MutationSlots == null) return;
            foreach (var slot in MutationSlots) slot.Retire();
            MutationSlots.Clear();
        }

        #endregion

        internal void RegisterContextDependency(object context)
        {
            var target = _isStagingDependencies ? _stagedDependencies : Dependencies;
            for (var i = 0; i < target.Count; i++)
            {
                if (target[i].Context == context) return;
            }
            target.Add(new ContextDependency(context));
        }

        internal bool HasDependencyOn(object context)
        {
            for (var i = 0; i < Dependencies.Count; i++)
            {
                if (Dependencies[i].Context == context) return true;
            }
            return false;
        }

        // Starts collecting this render attempt's context reads into the staging list, leaving the
        // committed Dependencies untouched until the attempt settles.
        internal void BeginDependencyStaging()
        {
            _stagedDependencies.Clear();
            _isStagingDependencies = true;
        }

        private List<ContextDependency>? _keptDependencies;
        private RenderKept _kept;

        // The hook slots are counted, since a render given up can have added some.
        private struct RenderKept
        {
            internal int RenderCount;
            internal bool RenderOwed;
            internal int HookCallCount;
            internal Func<Exception, ErrorInfo, VNode>? FallbackFactory;
            internal int Callbacks;
            internal int Memos;
            internal int MemoValues;
            internal int DeferredValues;
            internal int Optimistics;
            internal int Transitions;
        }

        // Takes what a render of this fiber overwrites as it settles, which RestoreRender puts back.
        internal void KeepRender()
        {
            _kept = new RenderKept
            {
                RenderCount = RenderCount,
                RenderOwed = RenderOwed,
                HookCallCount = HookCallCount,
                FallbackFactory = FallbackFactory,
                Callbacks = CallbackSlots?.Count ?? 0,
                Memos = MemoSlots?.Count ?? 0,
                MemoValues = MemoValueSlots?.Count ?? 0,
                DeferredValues = DeferredValueSlots?.Count ?? 0,
                Optimistics = OptimisticSlots?.Count ?? 0,
                Transitions = TransitionSlots?.Count ?? 0,
            };
            _keptDependencies?.Clear();
            foreach (var read in Dependencies) (_keptDependencies ??= new()).Add(read);
            for (var i = 0; i < _kept.Callbacks; i++) CallbackSlots![i].Keep();
            for (var i = 0; i < _kept.Memos; i++) MemoSlots![i].Keep();
            for (var i = 0; i < _kept.MemoValues; i++) MemoValueSlots![i].Keep();
            for (var i = 0; i < _kept.DeferredValues; i++) DeferredValueSlots![i].Keep();
            for (var i = 0; i < _kept.Optimistics; i++) OptimisticSlots![i].Keep();
            for (var i = 0; i < _kept.Transitions; i++) TransitionSlots![i].Keep();
        }

        internal void RestoreRender()
        {
            RenderCount = _kept.RenderCount;
            RenderOwed = _kept.RenderOwed;
            HookCallCount = _kept.HookCallCount;
            FallbackFactory = _kept.FallbackFactory;
            DetachedHost.SettleCapturesOf(this, kept: false);
            Dependencies.Clear();
            if (_keptDependencies != null) Dependencies.AddRange(_keptDependencies);
            for (var i = 0; i < _kept.Callbacks; i++) CallbackSlots![i].Restore();
            for (var i = 0; i < _kept.Memos; i++) MemoSlots![i].Restore();
            for (var i = 0; i < _kept.MemoValues; i++) MemoValueSlots![i].Restore();
            for (var i = 0; i < _kept.DeferredValues; i++) DeferredValueSlots![i].Restore();
            for (var i = 0; i < _kept.Optimistics; i++) OptimisticSlots![i].Restore();
            for (var i = 0; i < _kept.Transitions; i++) TransitionSlots![i].Restore();
        }

        // Whether an update off the Transition lane that a suspend gave up waits here for its read, which a
        // transition's render leaves out as React's leaves out a suspended lane.
        internal bool HoldsAnUrgentUpdate => Reconciler?.Context.HeldUpdates.HoldsUrgent(this) == true;

        // What this boundary holds of the errors it caught, put back by the returned call.
        internal Action CheckpointCatch()
        {
            var caught = CaughtError;
            var (unreported, reportedFromCarry, remounts) = (CatchUnreported, CatchReportedFromCarry, RemountsFallback);
            var earlier = CarriedEarlierCaptures == null ? null : new List<(Exception, ErrorInfo)>(CarriedEarlierCaptures);
            var captures = PendingCaptures == null ? null : new List<(Exception, ErrorInfo, long)>(PendingCaptures);
            var (held, reset, failure) = (HeldFallback, QueuedReset, FallbackReconcileFailure);
            return () =>
            {
                CaughtError = caught;
                (CatchUnreported, CatchReportedFromCarry, RemountsFallback) = (unreported, reportedFromCarry, remounts);
                CarriedEarlierCaptures = earlier;
                PendingCaptures = captures;
                (HeldFallback, QueuedReset, FallbackReconcileFailure) = (held, reset, failure);
                var owed = Reconciler!.Context.BoundariesOwedCaptures;
                if (captures is not { Count: > 0 }) owed.Remove(this);
                else if (!owed.Contains(this)) owed.Add(this);
            };
        }

        // Promotes the settled attempt's reads to the committed list by swapping the two lists.
        internal void CommitStagedDependencies()
        {
            if (!_isStagingDependencies) return;
            (Dependencies, _stagedDependencies) = (_stagedDependencies, Dependencies);
            _isStagingDependencies = false;
        }

        // Drops an unsettled attempt's reads (throw / suspend / diagnostic pass), keeping the
        // committed list exactly as the last successful render left it.
        internal void DiscardStagedDependencies()
        {
            if (!_isStagingDependencies) return;
            _isStagingDependencies = false;
            _stagedDependencies.Clear();
        }

        public object? Ref { get; set; }

        // The last link of the Child chain, so an append is not a walk of the chain: a parent creating N inline
        // children would otherwise cost N(N-1)/2 links. Null exactly when Child is.
        private ComponentFiber? _lastChild;

        // The link before this one in its parent's Child chain, so a removal is not a walk of the chain: a parent
        // dropping N inline children would otherwise cost N(N-1)/2 links. Null exactly when this is a parent's Child
        // or has no parent.
        private ComponentFiber? _previousSibling;

        // The children appended while a reader holds the log, in append order. A capture of the children before a
        // reconcile and a read of those it added then costs the added ones, not every child, where a parent with N
        // children added one at a time would pay N(N-1)/2.
        private List<ComponentFiber>? _appendLog;
        private int _appendLogReaders;

        // The position a later AppendedSince reads from. Every call is paired with one EndAppendLog.
        internal int BeginAppendLog()
        {
            _appendLog ??= new List<ComponentFiber>();
            _appendLogReaders++;
            return _appendLog.Count;
        }

        internal void EndAppendLog()
        {
            if (--_appendLogReaders == 0) _appendLog = null;
        }

        // Where the next appended child lands in the log, which a reader moves its mark to once it has read up to it.
        internal int AppendLogPosition => _appendLog!.Count;

        // The children appended since mark that are still children of this fiber.
        internal IEnumerable<ComponentFiber> AppendedSince(int mark)
        {
            for (var i = mark; i < _appendLog!.Count; i++)
            {
                if (ReferenceEquals(_appendLog[i].Parent, this)) yield return _appendLog[i];
            }
        }

        public void AppendChild(ComponentFiber child)
        {
            child.Parent?.RemoveChild(child);
            _appendLog?.Add(child);

            child.Parent = this;
            child.Sibling = null;
            child._previousSibling = _lastChild;
            if (child.PendingWorkBelow || FiberPendingWork.IsPendingItself(child)) FiberPendingWork.MarkAncestors(child);

            if (_lastChild == null)
            {
                Child = child;
            }
            else
            {
                _lastChild.Sibling = child;
            }
            _lastChild = child;
        }

        // The caller supplies the complete existing child set after its placement has committed.
        internal void CommitChildOrder(IReadOnlyList<ComponentFiber> children)
        {
            // Every Sibling link is cleared before any is written, so no reordering can leave a sibling chain that
            // loops back on itself.
            Child = null;
            foreach (var child in children)
            {
                child.Sibling = null;
            }
            ComponentFiber? previous = null;
            foreach (var child in children)
            {
                if (previous == null)
                    Child = child;
                else
                    previous.Sibling = child;
                child._previousSibling = previous;
                previous = child;
            }
            _lastChild = previous;
        }

        public void RemoveChild(ComponentFiber child)
        {
            if (Child == null || child.Parent != this)
            {
                return;
            }

            var previous = child._previousSibling;
            var next = child.Sibling;
            if (previous == null) Child = next;
            else previous.Sibling = next;
            if (next == null) _lastChild = previous;
            else next._previousSibling = previous;

            child.Parent = null;
            child.Sibling = null;
            child._previousSibling = null;
        }

        public void Detach()
        {
            Parent?.RemoveChild(this);
        }
    }

    /// <summary>
    /// Subscription entry pushed onto ComponentFiber.Dependencies on a UseContext call.
    /// Used to determine whether the entry matches a given context when propagating Provider value changes to consumers.
    /// </summary>
    internal readonly struct ContextDependency
    {
        internal ContextDependency(object context) => Context = context;

        public object Context { get; }
    }
}
