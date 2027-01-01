// Hook slot storage keeps committed vs staged fields separate, with a null deps array meaning
// "always re-run" (UseEffect with no deps array).
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;

namespace Velvet
{
    // The slot UseBlocker keeps on a fiber. What it registers, and with what, is its subclass's: the core
    // commits it and disposes it and names nothing of what it holds.
    internal abstract class HookBlockerSlot : IDisposable
    {
        public object?[]? LastDeps { get; set; }
        public object?[]? NextDeps { get; set; }

        // Applies what the render staged; reached at the commit, once per slot.
        public abstract void Commit();

        // React Router registers in a passive effect: the one a V.Activity takes down where it hides the component and
        // makes again at the show.
        public abstract HookEffectSlot Registering { get; }

        public abstract void Dispose();
    }

    internal sealed class HookErrorBoundaryKeysSlot
    {
        private readonly ComponentFiber _boundary;
        private object?[]? _renderedKeys;
        private Action<ErrorBoundaryResetDetails>? _renderedOnReset;
        private bool _renderedAfterACatch;
        private int _renderedAt;
        private object?[]? _committedKeys;
        private Action<ErrorBoundaryResetDetails>? _committedOnReset;

        public HookErrorBoundaryKeysSlot(ComponentFiber boundary)
        {
            _boundary = boundary;
            Commit = CommitRender;
        }

        // Cached so that registering the layout effect builds no delegate per render.
        public Func<Action?> Commit { get; }

        // Each attempt overwrites the last. FiberRenderer.RenderAndReconcile counts a render once it has run to the
        // end, so the count this one would reach tells the commit whether what was recorded is that render's.
        public void Record(object?[]? keys, Action<ErrorBoundaryResetDetails>? onReset, bool afterACatch)
        {
            _renderedKeys = keys;
            _renderedOnReset = onReset;
            _renderedAfterACatch = afterACatch;
            _renderedAt = _boundary.RenderCount + 1;
        }

        // react-error-boundary's componentDidUpdate: the keys and onReset of the render this commit lands become
        // the committed ones, and prevProps' keys are the ones the commit before it landed. An attempt that threw
        // is not counted, so a replay of this effect after it — a Suspense reveal that does not render the
        // boundary — puts back the committed onReset and resets nothing.
        private Action? CommitRender()
        {
            var prev = _committedKeys;
            var landed = _renderedAt == _boundary.RenderCount;
            if (landed)
            {
                _committedKeys = _renderedKeys;
                _committedOnReset = _renderedOnReset;
            }
            _boundary.OnErrorBoundaryReset = _committedOnReset;
            if (!landed || !_renderedAfterACatch || _boundary.CaughtError == null) return null;
            var next = _committedKeys;
            if (ObjectIs.AreEqualDeps(prev ?? Array.Empty<object?>(), next ?? Array.Empty<object?>())) return null;
            _boundary.OnErrorBoundaryReset?.Invoke(new ErrorBoundaryResetDetails(
                ErrorBoundaryResetReason.Keys, Array.Empty<object?>(), prev, next));
            FiberErrorBoundary.QueueReset(_boundary);
            return null;
        }
    }

    internal sealed class HookCallbackSlot
    {
        public Delegate? Callback { get; set; }
        public object?[]? LastDeps { get; set; }
        public Delegate? NextCallback { get; set; }
        public object?[]? NextDeps { get; set; }

        private (Delegate?, object?[]?) _kept;

        internal void Keep() => _kept = (Callback, LastDeps);

        internal void Restore() => (Callback, LastDeps) = _kept;
    }

    internal abstract class HookMemoValueSlot
    {
        public object?[]? LastDeps { get; set; }
        public object?[]? NextDeps { get; set; }
        public bool Committed { get; set; }
        public abstract void Commit();

        // Takes what Commit overwrites, which Restore puts back.
        internal abstract void Keep();

        internal abstract void Restore();
    }

    internal sealed class HookMemoValueSlot<T> : HookMemoValueSlot
    {
        public T Value = default!;
        public T NextValue = default!;

        public override void Commit()
        {
            Value = NextValue;
            LastDeps = NextDeps;
            Committed = true;
        }

        private (T, object?[]?, bool) _kept;

        internal override void Keep() => _kept = (Value, LastDeps, Committed);

        internal override void Restore() => (Value, LastDeps, Committed) = _kept;
    }

    internal abstract class HookDeferredValueSlot
    {
        // Takes what a render writes here, which Restore puts back.
        internal abstract void Keep();

        internal abstract void Restore();
    }

    internal sealed class HookDeferredValueSlot<T> : HookDeferredValueSlot
    {
        public T Current = default!;
        public T? Pending;
        public bool HasPending;

        private (T, T?, bool) _kept;

        internal override void Keep() => _kept = (Current, Pending, HasPending);

        internal override void Restore() => (Current, Pending, HasPending) = _kept;
    }

    internal abstract class HookOptimisticSlot
    {
        public ComponentFiber Fiber = null!;

        // A settle renders nobody on its own, so a retirement asks for the render that drops the entries.
        // Reached only from a transition this slot enrolled on, which leaves it holding an entry of that
        // transition's until this removes or disowns them all.
        internal void RetireEntriesOwnedBy(HookTransitionSlot owner)
        {
            Retire(owner);
            ComponentFiber.RequestRenderForSettledTransition(Fiber);
            FiberWorkLoop.OweSettleRender(Fiber);
        }

        internal abstract void Retire(HookTransitionSlot owner);

        // Puts back, where the returned call runs, the entries and their owners. An entry added since stays.
        internal abstract Action Checkpoint();

        // As Checkpoint, for what a render writes here.
        internal abstract void Keep();

        internal abstract void Restore();

        internal abstract void Reown(HookTransitionSlot from, HookTransitionSlot? to);

        // For a fiber whose slot list is being dropped: a transition settling afterwards would otherwise ask
        // that fiber, reused or not, for a render on behalf of a slot it no longer holds.
        internal abstract void DetachFromOwners();
    }

    internal sealed class OptimisticEntry<TAction>
    {
        public TAction Action = default!;
        // Null for an entry no transition owns (FiberWorkLoop.CurrentOptimisticOwner read null), which the
        // component's next render that takes up the updates of transitions drops.
        public HookTransitionSlot? Owner;
        // For one disowned, where the update that clears its transition's flag stands (HookTransitionSlot.LeaveOwner).
        public int ClearOrder = int.MaxValue;
        // An entry its transition settles before any render folded it is disowned rather than dropped, so the
        // render addOptimistic requested still shows it once.
        public bool Rendered;
    }

    internal sealed class HookOptimisticSlot<TState, TAction> : HookOptimisticSlot
    {
        // The actions rather than the state they produced, in the order addOptimistic received them, so a
        // render folds them over the pass-through state it is handed and an entry still pending lands on
        // whatever the authoritative state has become.
        public readonly List<OptimisticEntry<TAction>> Entries = new();
        public Func<TState, TAction, TState> Apply = null!;
        public Action<TAction> Add = null!;

        // drainingFiber: FiberWorkLoop.TransitionDrainFiber, null outside a Transition-lane drain. An entry whose
        // owner settles with that fiber's commit is left out of this render, so the commit that lands the
        // transition's work shows it already gone. Nothing is removed here, since the render may never commit:
        // Retire does that at the settle.
        internal TState Fold(TState passthroughState, ComponentFiber? drainingFiber)
        {
            var state = passthroughState;
            foreach (var entry in Entries)
            {
                entry.Rendered = true;
                if (entry.Owner?.ClearsIn(drainingFiber) == true)
                {
                    continue;
                }
                state = Apply(state, entry.Action);
            }
            return state;
        }

        // Static lambdas, since both run during renders and a capturing one would allocate at each.
        internal bool HasUnownedEntry => Entries.Exists(static entry => entry.Owner == null);

        internal void DropUnownedEntries() => Entries.RemoveAll(static entry => entry.Owner == null);

        internal void DropEntriesClearedWhileHidden()
            => Entries.RemoveAll(static entry => entry.Owner == null && FiberWorkLoop.HiddenChildrenTookUp(entry.ClearOrder));

        internal override void Retire(HookTransitionSlot owner)
        {
            for (var i = Entries.Count - 1; i >= 0; i--)
            {
                var entry = Entries[i];
                if (!ReferenceEquals(entry.Owner, owner))
                {
                    continue;
                }
                if (entry.Rendered)
                {
                    Entries.RemoveAt(i);
                }
                else
                {
                    (entry.Owner, entry.ClearOrder) = (null, owner.ClearOrder);
                }
            }
        }

        internal override Action Checkpoint()
        {
            var kept = new List<(OptimisticEntry<TAction>, HookTransitionSlot?, bool)>();
            Keep(kept);
            return () => Restore(kept);
        }

        private readonly List<(OptimisticEntry<TAction>, HookTransitionSlot?, bool)> _kept = new();

        internal override void Keep() => Keep(_kept);

        internal override void Restore() => Restore(_kept);

        private void Keep(List<(OptimisticEntry<TAction>, HookTransitionSlot?, bool)> kept)
        {
            kept.Clear();
            foreach (var entry in Entries) kept.Add((entry, entry.Owner, entry.Rendered));
        }

        private void Restore(List<(OptimisticEntry<TAction>, HookTransitionSlot?, bool)> kept)
        {
            for (var i = 0; i < kept.Count; i++)
            {
                var (entry, owner, rendered) = kept[i];
                (entry.Owner, entry.Rendered) = (owner, rendered);
                Entries.Remove(entry);
                Entries.Insert(i, entry);
            }
        }

        internal override void Reown(HookTransitionSlot from, HookTransitionSlot? to)
        {
            foreach (var entry in Entries)
            {
                if (ReferenceEquals(entry.Owner, from))
                {
                    entry.Owner = to;
                }
            }
        }

        internal override void DetachFromOwners()
        {
            foreach (var entry in Entries)
            {
                entry.Owner?.OptimisticDependents?.Remove(this);
            }
        }
    }

    internal sealed class HookEffectSlot
    {
        public Func<Action?>? EffectFactory { get; set; }

        // The factory of the render that last registered the effect, which becomes EffectFactory when that render
        // settles: a slot still pending from an earlier commit runs that commit's closure, not a discarded render's.
        public Func<Action?>? NextFactory { get; set; }

        // null LastDeps => re-run every render (no dependency array was supplied).
        public object?[]? LastDeps { get; set; }
        public object?[]? NextDeps { get; set; }
        public Action? Cleanup { get; set; }

        // Orders the slots of a component as it declares its hooks: its first render makes them in that order.
        public long MadeAt { get; } = ++s_made;
        private static long s_made;
    }

    internal sealed class HookIdSlot
    {
        public string Id = null!;
    }

    internal sealed class HookTransitionSlot
    {
        // Every clear retires the optimistic entries this transition owns, the release an unmount forces
        // included: the task that would have settled it no longer can, so nothing else would retire them.
        public bool IsPending
        {
            get => _isPending;
            set
            {
                var settled = _isPending && !value;
                _isPending = value;
                ShownCleared = false;
                if (settled)
                {
                    RetireOptimisticEntries();
                }
            }
        }
        private bool _isPending;
        // The optimistic slots holding an entry made while FiberWorkLoop.CurrentOptimisticOwner named this slot.
        public List<HookOptimisticSlot>? OptimisticDependents;

        internal void EnrolOptimisticDependent(HookOptimisticSlot slot)
        {
            OptimisticDependents ??= new List<HookOptimisticSlot>();
            if (!OptimisticDependents.Contains(slot))
            {
                OptimisticDependents.Add(slot);
            }
        }

        // True where this transition's last outstanding work is the commit of drainingFiber's Transition-lane
        // drain, which is when the settle clears this slot, or where that commit shows the flag cleared over a write
        // still to be made. The conditions are the ones ComponentFiber.SettleIfNothingOutstanding clears on, plus that
        // no async action is in flight, since RetireOptimisticEntries holds the entries behind one.
        internal bool SettlesWithCommitOf(ComponentFiber drainingFiber)
            => !HasActiveOwner
                && !IsAsyncInFlight
                && !FiberWorkLoop.AsyncActionsInFlight.IsPending
                && (ShownCleared
                    || EnrolledFibers is { Count: 1 } && ReferenceEquals(EnrolledFibers[0], drainingFiber));

        // The entries go with the flag, as React reverts both in the transition's lane: what is still to be written
        // holds neither.
        internal void RetireEntriesShownCleared()
        {
            if (ShownCleared) RetireOptimisticEntries();
        }

        // Puts back, where the returned call runs, what a settle of this transition takes away.
        internal Action Checkpoint()
        {
            var pending = _isPending;
            var shownCleared = ShownCleared;
            var enrolled = EnrolledFibers?.ToArray() ?? Array.Empty<ComponentFiber>();
            var dependents = OptimisticDependents?.ToArray() ?? Array.Empty<HookOptimisticSlot>();
            var entries = Array.ConvertAll(dependents, static dependent => dependent.Checkpoint());
            return () =>
            {
                _isPending = pending;
                ShownCleared = shownCleared;
                foreach (var fiber in enrolled)
                {
                    if (!fiber.IsDisposed && fiber.IsMounted) fiber.EnrolTransitionSlot(this);
                }
                foreach (var dependent in dependents) EnrolOptimisticDependent(dependent);
                foreach (var restore in entries) restore();
            };
        }

        // Leaves the entries to no owner, which the render of each holder that takes up what the transitions wrote drops,
        // and asks for that render.
        internal void LeaveEntriesToTheTransitionRender()
        {
            if (OptimisticDependents == null) return;
            foreach (var slot in OptimisticDependents)
            {
                slot.Reown(this, null);
                FiberWorkLoop.RequestRenderOfTransition(slot.Fiber);
            }
            OptimisticDependents.Clear();
        }

        private void RetireOptimisticEntries()
        {
            if (OptimisticDependents == null)
            {
                return;
            }
            // The in-flight slot's own clear reaches here with its entries handed on already.
            // A transition an unmount releases while any async action is in flight keeps its entries until none is left,
            // so they move to the slot that stands for the actions in flight and no render is asked for here.
            var inFlight = FiberWorkLoop.AsyncActionsInFlight;
            if (inFlight.IsPending)
            {
                foreach (var slot in OptimisticDependents)
                {
                    slot.Reown(this, inFlight);
                    inFlight.EnrolOptimisticDependent(slot);
                }
                OptimisticDependents.Clear();
                return;
            }
            foreach (var slot in OptimisticDependents)
            {
                slot.RetireEntriesOwnedBy(this);
            }
            OptimisticDependents.Clear();
        }

        // An awaiting async StartTransition may hold IsPending=true on a fiber with NO pending lane (its
        // setState calls come after the await), and a drain callback armed earlier can legitimately fire
        // on that clean fiber — the settle-time sweep (SettleTransitionPending) must not read the absence of
        // enrolled work as "the transition settled" and wipe the flag mid-flight. Only the async completion
        // path clears IsPending while this is set.
        public int AsyncOwnerDepth;
        public bool IsAsyncInFlight => AsyncOwnerDepth > 0;
        // Every StartTransition call sharing THIS slot contributes one level until its callback completes.
        // A further call joins the pending lifecycle already open instead of clearing the flag when an outer
        // callback returns first. Scoped to the slot, not the fiber: a call on a different slot is a concurrent
        // transition, not a nested one, and owns its own pending flag.
        public int OwnerDepth;
        public bool HasActiveOwner => OwnerDepth > 0;

        // The place of the update that clears the flag among the transitions' (FiberWorkLoop.TransitionUpdates).
        internal int ClearOrder { get; private set; } = int.MaxValue;

        internal void LeaveOwner()
        {
            OwnerDepth--;
            if (!HasActiveOwner) ClearOrder = ++FiberWorkLoop.TransitionUpdates;
        }

        // Whether this render is an attempt at hidden children behind one that took up the clear.
        internal bool ClearsWithTheHiddenChildren
            => !HasActiveOwner && !IsAsyncInFlight && FiberWorkLoop.HiddenChildrenTookUp(ClearOrder);

        // The hidden tier renders the lanes a transition's work waits in outside a transition.
        private bool ClearsInTheHiddenTier
            => FiberWorkLoop.RenderLane == FiberLane.Hidden
                && !FiberWorkLoop.TransitionsWaitForActions && ClearOrder > FiberWorkLoop.TransitionsLeftBehind;

        // drainingFiber: see SettlesWithCommitOf, null outside a Transition-lane drain.
        internal bool ClearsIn(ComponentFiber? drainingFiber)
            => ClearsWithTheHiddenChildren || (drainingFiber != null && SettlesWithCommitOf(drainingFiber));

        // The fibers a write scheduled under THIS slot's open scope enrolled the Transition lane on, each
        // removed by the drain that commits it. Recorded per fiber rather than as a flag on this slot,
        // because the component owning the state a callback writes need not be the one the hook was
        // declared on, and the flag then has to answer "is the work my callback queued still queued", which
        // no single fiber's lane queue can be read for: a lane is shared, so another slot's transition or a
        // UseDeferredValue re-queue reports as this slot's work, and a write to another component leaves
        // this one's queue empty. ComponentFiber.EnrolledTransitionSlots is the reverse of this list.
        public List<ComponentFiber>? EnrolledFibers;
        public bool HasQueuedWork => EnrolledFibers is { Count: > 0 };
        // The component that declared this UseTransition and reads its isPending. Held because a settle
        // driven by another fiber's drain has to reach it — see ComponentFiber.DischargeTransitionEnrolments.
        public ComponentFiber DeclaringFiber = null!;
        // The isPending the declaring component's last render read, recorded where UseTransition hands it
        // back. An exit that clears this flag has no render behind it, so it owes that component a render
        // exactly when its last render read the flag true; asking on every clear instead would charge a
        // render to every startTransition whose flag no render had seen.
        public bool LastRenderedPending;
        // Set by the render of the transition's own lane that showed the flag cleared (ReadPending), so that a render
        // after it shows the same while a write of the transition is still to be made, one hidden under a Suspense say.
        public bool ShownCleared;
        // Bumped whenever ownership changes hands, including the release an unmount forces on a slot whose
        // async action is still awaiting. An owner compares its own value before touching the flags above,
        // so a task settling after that release cannot clear a pending state a later owner is managing.
        public int OwnerGeneration;
        // The error of the call whose callback returned last, thrown from the declaring component's next
        // Transition-lane render, and the count of those returns that orders them — see FiberWorkLoop.Dispatch.
        public System.Runtime.ExceptionServices.ExceptionDispatchInfo? PendingError;
        public int OutcomeSequence;
        public TransitionStarter Starter = default!;

        private System.Runtime.ExceptionServices.ExceptionDispatchInfo? _keptError;
        private int _keptSequence;
        private bool _keptRenderedPending;
        private bool _keptShownCleared;

        // Takes what a render writes here, which Restore puts back; the error of a call that has returned since is the
        // one the transition ends with.
        internal void Keep()
            => (_keptError, _keptSequence, _keptRenderedPending, _keptShownCleared)
                = (PendingError, OutcomeSequence, LastRenderedPending, ShownCleared);

        internal void Restore()
        {
            if (OutcomeSequence == _keptSequence) PendingError = _keptError;
            LastRenderedPending = _keptRenderedPending;
            ShownCleared = _keptShownCleared;
        }

        // The isPending the declaring component's render shows. React's startTransition queues the update that clears the
        // flag in the transition's own lane as the callback returns, so the render of that lane shows it cleared beside
        // the writes, and any render before it shows it lit. The declaring component need not hold a write of its own, so
        // a render showing it lit asks for that render.
        internal bool ReadPending()
        {
            if (IsPending && !ShownCleared && !HasActiveOwner && !IsAsyncInFlight)
            {
                if (ClearsWithTheHiddenChildren || ClearsInTheHiddenTier) ShownCleared = true;
                else if (FiberWorkLoop.IsRenderingTransitionUpdates && !HoldsAWriteForALaterRender()) ShownCleared = true;
                else FiberWorkLoop.RequestRenderOfTransition(DeclaringFiber);
            }
            LastRenderedPending = IsPending && !ShownCleared;
            return LastRenderedPending;
        }

        // Another root commits its writes on its own, as in React.
        private bool HoldsAWriteForALaterRender()
        {
            if (EnrolledFibers == null) return false;
            var scheduler = DeclaringFiber.Reconciler?.Context.BatchScheduler;
            foreach (var fiber in EnrolledFibers)
            {
                if (!ReferenceEquals(fiber, DeclaringFiber) && fiber.LaneQueue.Contains(FiberUpdatePriority.Transition)
                    && scheduler?.WaitsOnTheDelayedTier(fiber) == true) return true;
            }
            return false;
        }
    }

    internal sealed class HookImperativeHandleSlot
    {
        public IHookRefSetter? HandleRef;
        public object? Handle;
        public object?[]? LastDeps;
        public object?[]? NextDeps;
        public Func<object>? NextFactory;
        // The factory the last commit consumed, which a reveal the fiber does not render creates the handle from
        // again (FiberEffects.ShowLayoutEffects).
        public Func<object>? Factory;
        public IHookRefSetter? NextHandleRef;
        public bool NextNeedsRecompute;
        // The component's layout effects declared ahead of the handle, after which it sets up among them.
        public int LayoutEffectsBefore;
    }

    internal sealed class HookMemoSlot
    {
        public object?[]? LastDeps { get; set; }
        public VNode? CachedResult { get; set; }
        public object?[]? NextDeps { get; set; }
        public VNode? NextCachedResult { get; set; }
        // What a scope that caches a value rather than a VNode keeps; a slot holds one kind or the other.
        public object? CachedValue { get; set; }
        public object? NextCachedValue { get; set; }
        public int HookCallCountAtGate { get; set; }
        // Set once and never cleared: no hit is served after a hook has run past the gate.
        public bool RunsHooksPastGate { get; set; }

        private (object?[]?, VNode?, object?) _kept;

        internal void Keep() => _kept = (LastDeps, CachedResult, CachedValue);

        internal void Restore() => (LastDeps, CachedResult, CachedValue) = _kept;
    }

    internal abstract class HookMutationSlot
    {
        // Set when the mount that created this slot unmounts. A remount of the same fiber builds new
        // slots, so a call still in flight from the earlier mount matches none of them, which the fiber's
        // IsDisposed cannot say once the remount has cleared it.
        public bool Retired { get; private set; }

        // TanStack's MutationObserver state: the client fixed at the first render, as useMutation keeps the
        // observer it built then; the record the latest render passed, as passed (the effect's key) and with the
        // client's defaults filled in, and its slot-typed form (Invocation); what the last commit applied, which is
        // what a call is built from; and the mutation the handle shows. Current outlives the unmount, as v5's
        // #currentMutation does.
        public QueryClient Client { get; set; } = null!;
        public MutationObserver Observer { get; set; } = null!;
        public MutationOptionsBase Passed { get; set; } = null!;
        public MutationOptionsBase? CommittedPassed { get; set; }
        public MutationOptionsBase Declared { get; set; } = null!;
        public object Invocation { get; set; } = null!;
        public MutationOptionsBase? CommittedDeclared { get; set; }
        public object CommittedInvocation { get; set; } = null!;
        public Mutation? Current { get; set; }
        public HookEffectSlot? OptionsEffect { get; set; }

        // useMutation subscribes in a passive effect, which a V.Activity takes down where it hides the component and makes
        // again at the show.
        public HookEffectSlot Subscribing { get; set; } = null!;
        public bool HasListener { get; private set; } = true;

        // For a slot made while hidden.
        public void StartUnsubscribed() => (HasListener, Subscribing.Cleanup) = (false, null);

        // Returns whether the component renders again, which TanStack's does wherever the handle shows a call.
        public bool Subscribe()
        {
            HasListener = true;
            Current?.AddObserver(Observer);
            WriteWhatWasMissed();
            return Current != null;
        }

        // Of what the call the handle shows did once the observer had left it.
        protected abstract void WriteWhatWasMissed();

        // TanStack's onUnsubscribe: the observer leaves the mutation it shows and keeps pointing at it.
        public void Unsubscribe()
        {
            if (!HasListener) return;
            HasListener = false;
            Current?.RemoveObserver(Observer);
        }

        public void Retire()
        {
            Retired = true;
            Unsubscribe();
        }
    }

    // TContext is Unit for the options records that carry no context. The callbacks are read through the
    // members below rather than stored as delegates of one shape, so the context-free records reach the
    // slot as the caller built them: adapting them to the context shape would allocate on every render. Each
    // member reads the options record a call was built with (Mutation.Invocation), not the slot's latest.
    internal abstract class HookMutationSlot<TVariables, TData, TContext> : HookMutationSlot
    {
        public MutationResult<TVariables, TData> Result { get; } = new();
        // Who may write the observed Status / Data is Generation's to say: a call writes only while it
        // still holds the current value, and Reset advances that too, so every call then in flight has lost
        // it. The hook options' callbacks are every call's own either way; a call's per-call callbacks are
        // delivered only while it holds the current value.
        public long Generation { get; set; }

        private readonly List<(long Generation, Action<MutationResult<TVariables, TData>> Write)> _missed = new();

        // Writes to the handle, or, once the observer has left the call, at the next subscription. Returns whether a render
        // has to show it.
        public bool Show(Mutation call, long generation, Action<MutationResult<TVariables, TData>> write)
        {
            if (!call.IsObservedBy(Observer))
            {
                _missed.Add((generation, write));
                return false;
            }
            write(Result);
            return HasListener;
        }

        protected override void WriteWhatWasMissed()
        {
            foreach (var (generation, write) in _missed)
            {
                if (generation == Generation) write(Result);
            }
            _missed.Clear();
        }

        public abstract VelvetTask<TData> InvokeMutationFn(object options, TVariables variables, MutationFunctionContext context);
        public abstract VelvetTask<TContext> InvokeOnMutate(object options, TVariables variables, MutationFunctionContext context);
        // Whether OnMutate made the context, which is then the mutation's state as well; without one the state
        // keeps none, as v5's onMutate returning undefined leaves it.
        public abstract bool HasOnMutate(object options);
        // What a per-call callback receives as the context, which the context-free slot declines to box.
        public virtual object? BoxContext(TContext context) => context;
        public abstract VelvetTask InvokeOnSuccess(object options, TData data, TVariables variables, TContext context, MutationFunctionContext functionContext);
        public abstract VelvetTask InvokeOnError(object options, Exception error, TVariables variables, TContext context, MutationFunctionContext functionContext);
        public abstract VelvetTask InvokeOnSettled(object options, TData data, Exception? error, TVariables variables, TContext context, MutationFunctionContext functionContext);

        // v5 rejects a call whose options have no function with this message.
        protected static Exception NoMutationFn() => new InvalidOperationException("No mutationFn found");
    }

    internal sealed class HookMutationSlot<TVariables, TData> : HookMutationSlot<TVariables, TData, Unit>
    {
        public override VelvetTask<TData> InvokeMutationFn(object options, TVariables variables, MutationFunctionContext context) =>
            ((MutationOptions<TVariables, TData>)options).MutationFn is { } mutationFn
                ? mutationFn(variables, context)
                : VelvetTask.FromException<TData>(NoMutationFn());

        public override VelvetTask<Unit> InvokeOnMutate(object options, TVariables variables, MutationFunctionContext context) =>
            VelvetTask.FromResult(Unit.Default);

        public override bool HasOnMutate(object options) => false;

        public override object? BoxContext(Unit context) => null;

        public override VelvetTask InvokeOnSuccess(object options, TData data, TVariables variables, Unit context, MutationFunctionContext functionContext) =>
            ((MutationOptions<TVariables, TData>)options).OnSuccess is { } onSuccess ? onSuccess(data, variables, functionContext) : VelvetTask.CompletedTask;

        public override VelvetTask InvokeOnError(object options, Exception error, TVariables variables, Unit context, MutationFunctionContext functionContext) =>
            ((MutationOptions<TVariables, TData>)options).OnError is { } onError ? onError(error, variables, functionContext) : VelvetTask.CompletedTask;

        public override VelvetTask InvokeOnSettled(object options, TData data, Exception? error, TVariables variables, Unit context, MutationFunctionContext functionContext) =>
            ((MutationOptions<TVariables, TData>)options).OnSettled is { } onSettled ? onSettled(data, error, variables, functionContext) : VelvetTask.CompletedTask;
    }

    internal sealed class HookContextMutationSlot<TVariables, TData, TContext>
        : HookMutationSlot<TVariables, TData, TContext>
    {
        public override VelvetTask<TData> InvokeMutationFn(object options, TVariables variables, MutationFunctionContext context) =>
            ((MutationOptions<TVariables, TData, TContext>)options).MutationFn is { } mutationFn
                ? mutationFn(variables, context)
                : VelvetTask.FromException<TData>(NoMutationFn());

        public override VelvetTask<TContext> InvokeOnMutate(object options, TVariables variables, MutationFunctionContext context) =>
            ((MutationOptions<TVariables, TData, TContext>)options).OnMutate is { } onMutate
                ? onMutate(variables, context)
                : VelvetTask.FromResult(default(TContext)!);

        public override bool HasOnMutate(object options) => ((MutationOptions<TVariables, TData, TContext>)options).OnMutate != null;

        public override VelvetTask InvokeOnSuccess(object options, TData data, TVariables variables, TContext context, MutationFunctionContext functionContext) =>
            ((MutationOptions<TVariables, TData, TContext>)options).OnSuccess is { } onSuccess
                ? onSuccess(data, variables, context, functionContext)
                : VelvetTask.CompletedTask;

        public override VelvetTask InvokeOnError(object options, Exception error, TVariables variables, TContext context, MutationFunctionContext functionContext) =>
            ((MutationOptions<TVariables, TData, TContext>)options).OnError is { } onError
                ? onError(error, variables, context, functionContext)
                : VelvetTask.CompletedTask;

        public override VelvetTask InvokeOnSettled(object options, TData data, Exception? error, TVariables variables, TContext context, MutationFunctionContext functionContext) =>
            ((MutationOptions<TVariables, TData, TContext>)options).OnSettled is { } onSettled
                ? onSettled(data, error, variables, context, functionContext)
                : VelvetTask.CompletedTask;
    }

    internal sealed class HookRefSlot
    {
        public object Ref { get; set; } = null!;
    }

    internal abstract class HookStateSlot
    {
        public abstract void Commit();

        // Whether the render in progress would skip an update still queued here that asked for a render.
        public abstract bool HoldsSkippedUpdate();

        // Widens first and last, 0 where neither is known, to the Order of the transitions' updates still queued here.
        public abstract void ReadQueuedTransitions(ref int first, ref int last);

        // A render that throws or suspends leaves what its last attempt wrote as it rendered, which no later one takes up.
        public abstract void DropRenderPhaseUpdates();

        // Whether an update that asked for a render is still queued here.
        public abstract bool HoldsScheduledUpdate();

        // The lanes of the updates still queued here that asked for a render, less those a rebase replays.
        public abstract FiberLaneSet LanesOfScheduledUpdates();
    }

    // An update a setter queued. Lane is the one the setter ran on. EagerState is the result the setter computed
    // at the call, which a replay uses rather than running the reducer again. An update that bailed out eagerly is
    // queued unscheduled, so a rebase still sees it and no render is asked for.
    internal sealed class HookUpdate<TState, TAction>
    {
        public TAction Action = default!;
        public FiberUpdatePriority Lane;
        // Counts the updates made in transitions (FiberWorkLoop.TransitionUpdates); 0 for one made outside.
        public int Order;
        public bool HasEagerState;
        public TState EagerState = default!;
        public bool Scheduled;
        public bool Replayed;

        // The copy a rebase keeps of an update that was applied after one that was skipped. Urgent is never
        // skipped by a render, so the update is never taken back out of the state.
        internal HookUpdate<TState, TAction> Rebased() => new()
        {
            Action = Action,
            Lane = FiberUpdatePriority.Urgent,
            HasEagerState = HasEagerState,
            EagerState = EagerState,
            Scheduled = Scheduled,
            Replayed = true,
        };
    }

    // The state a UseState or UseReducer hook holds, as React keeps it: Value is the committed state, and a
    // render folds the queued updates over BaseState, skipping those whose lane it does not render. The
    // BaseQueue keeps every update from the first skipped one on, in insertion order, so the render that
    // reaches the skipped lane replays them over the state they were skipped from.
    internal abstract class HookUpdateQueueSlot<TState, TAction> : HookStateSlot
    {
        public TState Value;
        public Func<TState, TAction, TState> Reducer;

        private TState _baseState;
        private List<HookUpdate<TState, TAction>>? _baseQueue;
        private List<HookUpdate<TState, TAction>>? _pending;

        // What the render in progress wrote as it rendered and the hook has yet to fold: this attempt folds what was
        // written ahead of the hook's call, and the next one what came behind it. A render that is given up takes them
        // with it: they stand in neither queue.
        private List<TAction>? _renderPhase;

        // What the last Process computed, adopted by Commit. A render that never commits leaves the committed
        // fields as they were, so the next render folds the same updates again.
        private TState _nextValue;
        private TState _nextBaseState;
        private List<HookUpdate<TState, TAction>>? _nextBaseQueue;

        // React's useState computes an update's result at the call while nothing is scheduled and bails out of
        // rendering on an equal one; its useReducer dispatch never does either.
        private readonly bool _computesAtTheCall;

        protected HookUpdateQueueSlot(TState seed, Func<TState, TAction, TState> reducer, bool computesAtTheCall)
        {
            Value = _baseState = _nextValue = _nextBaseState = seed;
            Reducer = reducer;
            _computesAtTheCall = computesAtTheCall;
        }

        // Queues action at lane and returns whether a render has to run for it.
        internal bool Enqueue(TAction action, FiberUpdatePriority lane)
        {
            var update = new HookUpdate<TState, TAction> { Action = action, Lane = lane, Scheduled = true };
            if (lane == FiberUpdatePriority.Transition) update.Order = ++FiberWorkLoop.TransitionUpdates;
            if (_computesAtTheCall && !HoldsScheduledUpdate())
            {
                update.EagerState = Reducer(Value, action);
                update.HasEagerState = true;
                update.Scheduled = !ObjectIs.AreEqual(Value, update.EagerState);
            }
            // Everything queued is an update that bailed out and left the state as it was, so one more
            // replaces them.
            if (!update.Scheduled) _pending?.Clear();
            (_pending ??= new List<HookUpdate<TState, TAction>>()).Add(update);
            return update.Scheduled;
        }

        public override void DropRenderPhaseUpdates() => _renderPhase?.Clear();

        internal void EnqueueInRenderPhase(TAction action) => (_renderPhase ??= new List<TAction>()).Add(action);

        // The state a render at renderLane shows. A skipped update asks the fiber for a render at its own lane,
        // so the render that reaches it is owed whichever path ran this one.
        internal TState Process(ComponentFiber fiber, FiberUpdatePriority renderLane)
        {
            // An attempt after the first of one render, StrictMode's included, folds no queue again.
            if (fiber.RenderPhaseSetStateCounter > 0 || Hooks.IsStrictDiagnosticPass(fiber)) return FoldRenderPhase();
            if (_pending != null)
            {
                (_baseQueue ??= new List<HookUpdate<TState, TAction>>()).AddRange(_pending);
                _pending.Clear();
            }
            if (_baseQueue == null || _baseQueue.Count == 0)
            {
                _nextValue = Value;
                _nextBaseState = _baseState;
                _nextBaseQueue = _baseQueue;
                return FoldRenderPhase();
            }

            var state = _baseState;
            var newBaseState = state;
            var leavesHeld = renderLane >= FiberUpdatePriority.Transition && fiber.HoldsAnUrgentUpdate;
            List<HookUpdate<TState, TAction>>? newBaseQueue = null;
            foreach (var update in _baseQueue)
            {
                // A replayed update is in the state already, whatever its lane.
                if (!FiberWorkLoop.TakesUp(renderLane, update.Lane, update.Order)
                    || leavesHeld && !update.Replayed && update.Lane != FiberUpdatePriority.Transition)
                {
                    if (newBaseQueue == null)
                    {
                        newBaseQueue = new List<HookUpdate<TState, TAction>>();
                        newBaseState = state;
                    }
                    newBaseQueue.Add(update);
                    if (update.Lane == FiberUpdatePriority.Transition) FiberWorkLoop.RequestRenderOfTransition(fiber);
                    else FiberWorkLoop.ScheduleRerender(fiber, update.Lane);
                    continue;
                }
                newBaseQueue?.Add(update.Rebased());
                state = update.HasEagerState ? update.EagerState : Reducer(state, update.Action);
            }
            if (newBaseQueue == null) newBaseState = state;

            _nextValue = state;
            _nextBaseState = newBaseState;
            _nextBaseQueue = newBaseQueue;
            if (newBaseQueue != null) ReplayRenderPhaseIn(newBaseQueue);
            return FoldRenderPhase();
        }

        // As in React, a write made ahead of its hook's first call in a render is one of the hook's updates, and a later
        // attempt's is not.
        private void ReplayRenderPhaseIn(List<HookUpdate<TState, TAction>> baseQueue)
        {
            if (_renderPhase == null) return;
            foreach (var action in _renderPhase)
            {
                baseQueue.Add(new() { Action = action, Lane = FiberUpdatePriority.Urgent, Scheduled = true, Replayed = true });
            }
        }

        // As in React, what the render wrote reaches the base state only where the render skipped no update.
        private TState FoldRenderPhase()
        {
            if (_renderPhase == null || _renderPhase.Count == 0) return _nextValue;
            foreach (var action in _renderPhase) _nextValue = Reducer(_nextValue, action);
            _renderPhase.Clear();
            if (_nextBaseQueue == null || _nextBaseQueue.Count == 0) _nextBaseState = _nextValue;
            return _nextValue;
        }

        public override void Commit()
        {
            Value = _nextValue;
            _baseState = _nextBaseState;
            _baseQueue = _nextBaseQueue;
        }

        public override bool HoldsScheduledUpdate() => AnyScheduled(_baseQueue) || AnyScheduled(_pending);

        public override FiberLaneSet LanesOfScheduledUpdates()
        {
            var lanes = default(FiberLaneSet);
            AddScheduledLanes(_baseQueue, ref lanes);
            AddScheduledLanes(_pending, ref lanes);
            return lanes;
        }

        private static void AddScheduledLanes(List<HookUpdate<TState, TAction>>? updates, ref FiberLaneSet lanes)
        {
            if (updates == null) return;
            foreach (var update in updates)
            {
                if (update.Scheduled && !update.Replayed) lanes.Add(update.Lane);
            }
        }

        private static bool AnyScheduled(List<HookUpdate<TState, TAction>>? updates)
        {
            if (updates == null) return false;
            foreach (var update in updates)
            {
                if (update.Scheduled) return true;
            }
            return false;
        }

        public override bool HoldsSkippedUpdate() => AnySkipped(_baseQueue) || AnySkipped(_pending);

        private static bool AnySkipped(List<HookUpdate<TState, TAction>>? updates)
        {
            if (updates == null) return false;
            foreach (var update in updates)
            {
                if (update.Scheduled && !FiberWorkLoop.TakesUp(FiberWorkLoop.RenderLane, update.Lane, update.Order)) return true;
            }
            return false;
        }

        public override void ReadQueuedTransitions(ref int first, ref int last)
        {
            ReadOrders(_baseQueue, ref first, ref last);
            ReadOrders(_pending, ref first, ref last);
        }

        private static void ReadOrders(List<HookUpdate<TState, TAction>>? updates, ref int first, ref int last)
        {
            if (updates == null) return;
            foreach (var update in updates)
            {
                if (!update.Scheduled || update.Order == 0) continue;
                first = first == 0 ? update.Order : Math.Min(first, update.Order);
                last = Math.Max(last, update.Order);
            }
        }
    }

    // What UseState queues: the replacement value, or the function that computes it from the state before.
    internal readonly struct StateAction<T>
    {
        public readonly T Value;
        public readonly Func<T, T>? Updater;

        public StateAction(T value, Func<T, T>? updater)
        {
            Value = value;
            Updater = updater;
        }
    }

    internal sealed class HookStateSlot<T> : HookUpdateQueueSlot<T, StateAction<T>>
    {
        public StateUpdater<T> Setter = default!;

        private static readonly Func<T, StateAction<T>, T> s_apply
            = static (state, action) => action.Updater != null ? action.Updater(state) : action.Value;

        public HookStateSlot(T seed) : base(seed, s_apply, computesAtTheCall: true)
        {
        }
    }

    internal sealed class ReducerSlot<TState, TAction> : HookUpdateQueueSlot<TState, TAction>
    {
        public Action<TAction> Dispatch = null!;

        public ReducerSlot(TState seed, Func<TState, TAction, TState> reducer)
            : base(seed, reducer, computesAtTheCall: false)
        {
        }
    }

    internal abstract class HookStoreSlot : IDisposable
    {
        public abstract void Dispose();

        // Adopts what the settled render staged, from FiberBeginWork.CommitSettledEffects. A render whose body throws
        // or suspends, an attempt a render-phase update re-runs, and a render a Suspense gives up never reach it, so
        // nothing they read reaches a notification or the passive effects an earlier commit left pending.
        public abstract void Commit();

        // The passive effect whose cleanup unsubscribes.
        public abstract HookEffectSlot Subscribing { get; }
    }

    internal sealed class HookStoreSlot<TStore, TSel> : HookStoreSlot
    {
        public Store<TStore> Store = null!;
        // What the last commit rendered, which a notification compares against.
        public Func<TStore, TSel> Selector = null!;
        public IEqualityComparer<TSel> Comparer = null!;
        public TSel LastValue = default!;
        public Func<TStore, TSel> RenderedSelector = null!;
        public IEqualityComparer<TSel> RenderedComparer = null!;
        public TSel RenderedValue = default!;
        public IDisposable? Subscription;
        public HookEffectSlot SubscribeEffect = null!;
        public override HookEffectSlot Subscribing => SubscribeEffect;
        public HookEffectSlot? CatchUpEffect;

        public void Render(Func<TStore, TSel> selector, IEqualityComparer<TSel> comparer, TSel value)
        {
            RenderedSelector = selector;
            RenderedComparer = comparer;
            RenderedValue = value;
        }

        public override void Commit()
        {
            Selector = RenderedSelector;
            Comparer = RenderedComparer;
            LastValue = RenderedValue;
        }

        public override void Dispose()
        {
            Subscription?.Dispose();
            Subscription = null;
        }
    }

    // Value and GetSnapshot are what the passive effects of the last commit promoted, as the store instance of
    // React's useSyncExternalStore holds them: a notification compares them, never what a render that did not
    // commit read. The Rendered* fields are the latest render's, which Commit hands to the Committed* fields the
    // passive effects promote from.
    internal sealed class HookExternalStoreSlot<T> : HookStoreSlot
    {
        public ComponentFiber Fiber = null!;
        public Func<T> GetSnapshot = null!;
        public T Value = default!;
        // The subscribe the live subscription was made with. Null while unsubscribed, so a call that threw is
        // made again by the next render.
        public Func<Action, Action>? Subscribe;
        public Func<T> RenderedGetSnapshot = null!;
        public T RenderedValue = default!;
        public Func<Action, Action> RenderedSubscribe = null!;
        public Func<T> CommittedGetSnapshot = null!;
        public T CommittedValue = default!;
        public Func<Action, Action> CommittedSubscribe = null!;
#if UNITY_EDITOR
        public bool ReportedUncachedSnapshot;
#endif
        public override HookEffectSlot Subscribing { get; }
        private HookEffectSlot? _checkEffect;
        private Action? _unsubscribe;
        private Action? _release;
        private bool _promoted;

        public HookExternalStoreSlot() => Subscribing = new HookEffectSlot { EffectFactory = RunSubscribe };

        // Queued on the fiber's pending passive effects, which a render that fails or is discarded truncates,
        // so such a render subscribes nothing. A commit that subscribes queues no check: the subscription
        // compares the snapshot itself once it is made, which a check an earlier commit queued can run ahead of.
        public void Render(
            List<HookEffectSlot> pendingEffects, Func<Action, Action> subscribe, Func<T> getSnapshot, T value)
        {
            RenderedSubscribe = subscribe;
            RenderedGetSnapshot = getSnapshot;
            RenderedValue = value;

            if (Subscribe == null || !Subscribe.Equals(subscribe))
            {
                if (!pendingEffects.Contains(Subscribing)) pendingEffects.Add(Subscribing);
            }
            else if (!_promoted || !ObjectIs.AreEqual(Value, value) || !GetSnapshot.Equals(getSnapshot))
            {
                _checkEffect ??= new HookEffectSlot { EffectFactory = RunCheck };
                if (!pendingEffects.Contains(_checkEffect)) pendingEffects.Add(_checkEffect);
            }
        }

        // An effect a commit left pending can run after a later render of the fiber that did not commit, so
        // the effects read only what a settle handed over.
        public override void Commit()
        {
            CommittedSubscribe = RenderedSubscribe;
            CommittedGetSnapshot = RenderedGetSnapshot;
            CommittedValue = RenderedValue;
        }

        private void Promote()
        {
            Value = CommittedValue;
            GetSnapshot = CommittedGetSnapshot;
            _promoted = true;
        }

        // The store notified no one between the render and this effect, so the comparison after subscribing is
        // what finds a change made then.
        private Action? RunSubscribe()
        {
            Promote();
            var subscribe = CommittedSubscribe;
            _unsubscribe = subscribe(OnStoreChange);
            Subscribe = subscribe;
            RunCheck();
            return _release ??= Release;
        }

        // Uncontained: a throw from the unsubscribe reaches the error boundary through the effect executor, as
        // a throwing cleanup of UseEffect does.
        private void Release() => Detach()?.Invoke();

        private Action? RunCheck()
        {
            Promote();
            if (SnapshotChanged()) FiberWorkLoop.RequestExternalStoreRender(Fiber);
            return null;
        }

        private void OnStoreChange()
        {
            if (!VelvetMainThread.IsCurrent)
            {
                throw new InvalidOperationException(
                    "UseSyncExternalStore: the store-change callback passed to subscribe was invoked off the Unity" +
                    " main thread. Marshal the notification to the main thread before invoking it.");
            }
            if (SnapshotChanged()) FiberWorkLoop.RequestExternalStoreRender(Fiber);
        }

        // A throwing GetSnapshot counts as a change, so the render repeats the call and its exception reaches
        // the error boundary, as UseStore does for a throwing selector.
        private bool SnapshotChanged()
        {
            try
            {
                return !ObjectIs.AreEqual(Value, GetSnapshot());
            }
            catch
            {
                return true;
            }
        }

        // Contained as HookEffectExecutor.RunCleanups contains a throwing effect cleanup, so an unmount still
        // reaches the fiber's other slots.
        public override void Dispose()
        {
            var unsubscribe = Detach();
            try
            {
                unsubscribe?.Invoke();
            }
            catch (Exception exception)
            {
                ComponentBoundarySearch.PropagateException(Fiber, exception);
            }
        }

        private Action? Detach()
        {
            var unsubscribe = _unsubscribe;
            _unsubscribe = null;
            Subscribe = null;
            return unsubscribe;
        }
    }
}
