using System;
using System.Collections.Generic;

namespace Velvet
{
    // What a render is handed by the walk that reaches the fiber, kept as a unit so that what a render nothing
    // commits wrote can be written back whole.
    internal readonly struct FiberInputs
    {
        internal IHookRefSetter? ExternalRef { get; init; }
        internal Func<VNode>? Body { get; init; }
        internal ComponentNode? SourceNode { get; init; }
        internal VNode?[]? SourceTree { get; init; }
        internal object? Props { get; init; }

        internal static FiberInputs Of(ComponentFiber fiber) => new()
        {
            ExternalRef = fiber.ExternalRef,
            Body = fiber.Body,
            SourceNode = fiber.SourceNode,
            SourceTree = fiber.SourceTree,
            Props = fiber.Props,
        };

        internal void WriteTo(ComponentFiber fiber)
        {
            fiber.ExternalRef = ExternalRef;
            fiber.Body = Body;
            fiber.SourceNode = SourceNode;
            fiber.SourceTree = SourceTree;
            fiber.Props = Props;
        }
    }

    // What a fiber held in its previous and pending old trees.
    internal readonly record struct FiberTrees(VNode?[]? Previous, VNode?[]? PendingOld);

    // What a fiber held in the Suspense and offscreen marks, the fallback flags, the output a reconcile is writing,
    // the presence it sits in, the discarded-mount flag and the marks of work waiting. Kept as a unit, as FiberInputs
    // is, so that a write to any one of them records all.
    internal readonly record struct FiberBoundaryState
    {
        internal bool IsOffscreen { get; init; }
        internal UnityEngine.UIElements.VisualElement? HiddenUnder { get; init; }
        internal ComponentFiber? OffscreenUnder { get; init; }
        internal ComponentFiber? SuspenseFallbackOf { get; init; }
        internal bool LayoutEffectsHidden { get; init; }
        internal bool IsShowingFallback { get; init; }
        internal bool FallbackReplacedPreviousTree { get; init; }
        internal VNode?[]? ReconcilingTree { get; init; }
        internal ReconcilerContext.PresenceBoundaryState? EnclosingPresence { get; init; }
        internal string? EnclosingPresenceKey { get; init; }
        internal bool MountDiscarded { get; init; }
        internal bool PendingWorkBelow { get; init; }

        internal static FiberBoundaryState Of(ComponentFiber fiber) => new()
        {
            IsOffscreen = fiber.IsOffscreen,
            HiddenUnder = fiber.HiddenUnder,
            OffscreenUnder = fiber.OffscreenUnder,
            SuspenseFallbackOf = fiber.SuspenseFallbackOf,
            LayoutEffectsHidden = fiber.LayoutEffectsHidden,
            IsShowingFallback = fiber.IsShowingFallback,
            FallbackReplacedPreviousTree = fiber.FallbackReplacedPreviousTree,
            ReconcilingTree = fiber.ReconcilingTree,
            EnclosingPresence = fiber.EnclosingPresence,
            EnclosingPresenceKey = fiber.EnclosingPresenceKey,
            MountDiscarded = fiber.MountDiscarded,
            PendingWorkBelow = fiber.PendingWorkBelow,
        };

        internal void WriteTo(ComponentFiber fiber)
        {
            fiber.IsOffscreen = IsOffscreen;
            fiber.HiddenUnder = HiddenUnder;
            fiber.OffscreenUnder = OffscreenUnder;
            fiber.SuspenseFallbackOf = SuspenseFallbackOf;
            fiber.LayoutEffectsHidden = LayoutEffectsHidden;
            fiber.IsShowingFallback = IsShowingFallback;
            fiber.FallbackReplacedPreviousTree = FallbackReplacedPreviousTree;
            fiber.ReconcilingTree = ReconcilingTree;
            fiber.EnclosingPresence = EnclosingPresence;
            fiber.EnclosingPresenceKey = EnclosingPresenceKey;
            fiber.MountDiscarded = MountDiscarded;
            fiber.PendingWorkBelow = PendingWorkBelow;
        }
    }

    // The work a fiber had waiting before a pass took it.
    internal readonly record struct FiberLanesBefore(
        FiberLaneSet Queue, bool IsDirty, long TransitionPendingSince, SuspenseRetry SuspenseRetry)
    {
        internal static FiberLanesBefore Of(ComponentFiber fiber) => new(
            fiber.LaneQueue, fiber.IsDirty, fiber.Lanes?.TransitionPendingSince ?? 0, fiber.SuspenseRetry);
    }

    // An inline fiber a pass rendered in place, with what it held before the render.
    internal readonly record struct SubsumedRender(ComponentFiber Fiber, FiberInputs Before);

    // The renders of the pass on the stack, which stay tentative until the pass ends. A suspend that nothing in the
    // pass catches leaves it abandoned, and Abandon takes back what those renders changed on the fibers: the inputs
    // each was handed and the hook state each staged. A pass that ends any other way keeps them, and Close commits
    // the hook state. React discards the work in progress of an abandoned render the same way.
    //
    // The context's ReconcilePass owns the journal: the render that opens it completes the pass, which closes it, or
    // drops the pass, which abandons it. A wave holds it open instead (FiberWave): a render that would open it opens a
    // segment of it, which that render ends or abandons, and the wave closes the journal once its pass has applied.
    internal sealed class FiberPassJournal
    {
        private readonly List<SuspenseRender> _hooks = new();
        // The fibers of the first _indexed renders in _hooks, dropped wherever _hooks loses a render.
        private readonly HashSet<ComponentFiber> _holding = new();
        private int _indexed;
        private readonly List<SubsumedRender> _subsumed = new();
        // What each fiber and tenancy held before the pass first wrote it. The write sites are the setters of
        // ComponentFiber.MountSlotStart, MountSlotCount, PreviousTree, PendingOldTree and
        // the members of FiberBoundaryState, and of InlineTenancy.ShiftedRows, so a new write site of one of those
        // members is journaled with the rest; a new member is not. Rollback reads them, Abandon does not, and Close
        // discards them.
        private readonly Dictionary<ComponentFiber, (int Start, int Count)> _slots = new();
        private readonly Dictionary<InlineTenancy, int> _shiftedRows = new();
        // The two trees of a fiber are kept together: a write to either records both.
        private readonly Dictionary<ComponentFiber, FiberTrees> _trees = new();
        private readonly Dictionary<ComponentFiber, FiberBoundaryState> _boundaries = new();
        private readonly HashSet<ComponentFiber> _renders = new();
        private readonly HashSet<ComponentFiber> _transitionRenders = new();
        private readonly Dictionary<ComponentFiber, FiberLanesBefore> _lanes = new();
        private readonly Dictionary<ComponentFiber, Action> _catches = new();
        private readonly List<(ComponentFiber Boundary, (Exception Error, ErrorInfo Info) Caught)> _suspendedCatches = new();
        // The fibers with nothing pending but what a context value the pass rendered asked of them, which goes with it.
        private readonly HashSet<ComponentFiber> _contextMarks = new();
        // What a component's body did that is neither hook state nor an op: what to run where the pass is kept, and what
        // to run where it is given up.
        private readonly List<(Action? Kept, Action? GivenUp)> _bodyWrites = new();
        // The first report of a catch a held journal can take back (ReconcilerContext.PendingCaughtErrorReports).
        private long _firstCatch;
        private ComponentFiber? _owner;
        private bool _held;
        // Set for a pass that parked: its later slices record with no owner, since discarding the pass takes back
        // every segment of it.
        private bool _parked;
        // Where the open segment's renders start in _hooks and _subsumed, which Abandon takes back to.
        private int _hooksAtSegment;
        private int _subsumedAtSegment;

        internal bool IsOpen => _owner != null;

        internal bool IsHeld => _held;

        internal bool Records => _owner != null || _parked;

        internal void NotePark() => _parked = true;

        // Returns whether this call opened the journal, or a segment of a held one, which makes the caller its owner.
        internal bool TryOpen(ComponentFiber owner)
        {
            if (_owner != null) return false;
            _owner = owner;
            _hooksAtSegment = _hooks.Count;
            _subsumedAtSegment = _subsumed.Count;
            return true;
        }

        // A journal something already owns is left to it.
        internal void Hold(long nextCaughtErrorSequence)
        {
            if (_owner != null || _held) return;
            _held = true;
            _firstCatch = nextCaughtErrorSequence;
        }

        // A held journal keeps what the segment recorded for Close.
        internal void EndSegment() => _owner = null;

        internal void RecordHooks(SuspenseRender render) => _hooks.Add(render);

        internal void RecordHooks(List<SuspenseRender> renders) => _hooks.AddRange(renders);

        // Whether a render of the fiber waits in the journal, whose hook state Close commits.
        internal bool Holds(ComponentFiber fiber)
        {
            // Read as far as _hooks has grown, since a mount asks once for each component it places.
            for (; _indexed < _hooks.Count; _indexed++) _holding.Add(_hooks[_indexed].Fiber);
            return _holding.Contains(fiber);
        }

        // Whether a render of the fiber that waits here took the Transition lane's updates.
        internal bool HoldsTransitionRender(ComponentFiber fiber)
        {
            for (var i = 0; i < _hooks.Count; i++)
            {
                if (_hooks[i].Transition && ReferenceEquals(_hooks[i].Fiber, fiber)) return true;
            }
            return false;
        }

        private void Unindex()
        {
            _holding.Clear();
            _indexed = 0;
        }

        internal void RecordSubsumed(ComponentFiber fiber, in FiberInputs before)
        {
            if (!Records) return;
            _subsumed.Add(new SubsumedRender(fiber, before));
        }

        // Called by the setters before the first write of a pass, so the entry is the value the pass found.
        internal void RecordSlots(ComponentFiber fiber)
        {
            if (!Records) return;
            if (!_slots.ContainsKey(fiber)) _slots.Add(fiber, (fiber.MountSlotStart, fiber.MountSlotCount));
        }

        internal void RecordTrees(ComponentFiber fiber)
        {
            if (!Records) return;
            if (!_trees.ContainsKey(fiber)) _trees.Add(fiber, new FiberTrees(fiber.PreviousTree, fiber.PendingOldTree));
        }

        internal void RecordBoundary(ComponentFiber fiber)
        {
            if (!Records) return;
            if (!_boundaries.ContainsKey(fiber)) _boundaries.Add(fiber, FiberBoundaryState.Of(fiber));
        }

        internal void RecordShiftedRows(InlineTenancy tenancy)
        {
            if (!Records) return;
            _shiftedRows.TryAdd(tenancy, tenancy.ShiftedRows);
        }

        // Taken ahead of a fiber's first render of a pass that can be discarded.
        internal void RecordRender(ComponentFiber fiber)
        {
            if (!Records) return;
            if (_renders.Add(fiber)) fiber.KeepRender();
            if (FiberWorkLoop.IsRenderingTransitionLane) _transitionRenders.Add(fiber);
        }

        // Whether the write is recorded; the caller makes it at once where it is not.
        internal bool RecordBodyWrite(Action? kept, Action? givenUp)
        {
            if (!_held && !_parked) return false;
            _bodyWrites.Add((kept, givenUp));
            return true;
        }

        // Taken before a wave's render takes the lanes, which is ahead of the segment that render opens.
        internal void RecordLanes(ComponentFiber fiber) => RecordLanes(fiber, FiberLanesBefore.Of(fiber));

        internal void RecordLanes(ComponentFiber fiber, FiberLanesBefore before)
        {
            if (_held) _lanes.TryAdd(fiber, before);
        }

        internal void RecordContextMark(ComponentFiber fiber)
        {
            if (_held) _contextMarks.Add(fiber);
        }

        internal void ForgetContextMark(ComponentFiber fiber) => _contextMarks.Remove(fiber);

        internal bool IsContextMarked(ComponentFiber fiber) => _contextMarks.Contains(fiber);

        // A first render has no lane to take, and one a suspend gives up is asked for again as an update is.
        internal void RecordFirstRender(ComponentFiber fiber)
        {
            var lanes = default(FiberLaneSet);
            lanes.Add(FiberUpdatePriority.Normal);
            _lanes[fiber] = new FiberLanesBefore(lanes, IsDirty: false, TransitionPendingSince: 0, SuspenseRetry.None);
        }

        // Taken ahead of what a render or a catch of a boundary writes of what it caught.
        internal void RecordCatch(ComponentFiber boundary)
        {
            if (!_held || _catches.ContainsKey(boundary)) return;
            _catches.Add(boundary, boundary.CheckpointCatch());
        }

        // A catch whose fallback suspended with no Suspense walk around it to show another fallback.
        internal void RecordSuspendedCatch(ComponentFiber boundary)
        {
            if (_held) _suspendedCatches.Add((boundary, boundary.CaughtError!.Value));
        }

        internal (ComponentFiber Boundary, (Exception Error, ErrorInfo Info) Caught)[] SuspendedCatches()
            => _suspendedCatches.ToArray();

        // Puts back what the pass wrote on the fiber side.
        private void Rollback()
        {
            for (var i = _bodyWrites.Count - 1; i >= 0; i--) _bodyWrites[i].GivenUp?.Invoke();
            _bodyWrites.Clear();
            foreach (var fiber in _renders)
            {
                if (fiber.IsDisposed || !fiber.IsMounted) continue;
                fiber.RestoreRender();
            }
            _renders.Clear();
            _transitionRenders.Clear();
            var slots = new List<KeyValuePair<ComponentFiber, (int Start, int Count)>>(_slots);
            var shifted = new List<KeyValuePair<InlineTenancy, int>>(_shiftedRows);
            var trees = new List<KeyValuePair<ComponentFiber, FiberTrees>>(_trees);
            var boundaries = new List<KeyValuePair<ComponentFiber, FiberBoundaryState>>(_boundaries);
            foreach (var (fiber, before) in slots)
            {
                fiber.MountSlotStart = before.Start;
                fiber.MountSlotCount = before.Count;
            }
            foreach (var (tenancy, before) in shifted) tenancy.ShiftedRows = before;
            foreach (var (fiber, before) in trees)
            {
                fiber.PreviousTree = before.Previous;
                fiber.PendingOldTree = before.PendingOld;
            }
            foreach (var (fiber, before) in boundaries) before.WriteTo(fiber);
            _slots.Clear();
            _shiftedRows.Clear();
            _trees.Clear();
            _boundaries.Clear();
            foreach (var (boundary, restore) in _catches)
            {
                if (!boundary.IsDisposed && boundary.IsMounted) restore();
            }
            _catches.Clear();
            _suspendedCatches.Clear();
        }

        // The reports of the catches made since the journal was first held, for a discard to drop.
        internal bool IsCatchOfThisPass(long sequence) => sequence >= _firstCatch;

        internal void Close()
        {
            try
            {
                for (var i = 0; i < _hooks.Count; i++)
                {
                    var fiber = _hooks[i].Fiber;
                    if (!fiber.IsDisposed && fiber.IsMounted) FiberHookCommit.CommitSuspenseRender(_hooks[i]);
                }
                foreach (var fiber in _renders)
                {
                    var transition = _transitionRenders.Contains(fiber);
                    fiber.Reconciler?.Context.CarriedReads.DropUnclaimed(fiber, transition);
                    fiber.Reconciler?.Context.HeldUpdates.Settle(fiber, transition);
                }
                foreach (var (kept, _) in _bodyWrites) kept?.Invoke();
            }
            finally
            {
                _bodyWrites.Clear();
                _hooks.Clear();
                Unindex();
                _subsumed.Clear();
                _slots.Clear();
                _shiftedRows.Clear();
                _trees.Clear();
                _boundaries.Clear();
                _renders.Clear();
                _transitionRenders.Clear();
                _lanes.Clear();
                _catches.Clear();
                _suspendedCatches.Clear();
                _contextMarks.Clear();
                _owner = null;
                _held = false;
                _parked = false;
            }
        }

        // Abandons every segment of a held journal and puts back what they wrote on the fibers. Returns the work each
        // fiber had waiting before the pass took it.
        internal List<(ComponentFiber Fiber, FiberLanesBefore Before, bool ContextMarked)> Discard()
        {
            _owner = null;
            _hooksAtSegment = 0;
            _subsumedAtSegment = 0;
            Abandon();
            Rollback();
            var lanes = new List<(ComponentFiber Fiber, FiberLanesBefore Before, bool ContextMarked)>();
            foreach (var (fiber, before) in _lanes) lanes.Add((fiber, before, _contextMarks.Contains(fiber)));
            _lanes.Clear();
            _contextMarks.Clear();
            _held = false;
            _parked = false;
            return lanes;
        }

        // Takes back the open segment's renders, which outside a held journal are all of them.
        internal void Abandon()
        {
            // Newest first, so a fiber rendered twice in the pass ends at what it held before the first.
            for (var i = _subsumed.Count - 1; i >= _subsumedAtSegment; i--)
            {
                var render = _subsumed[i];
                if (render.Fiber.IsDisposed || !render.Fiber.IsMounted) continue;
                render.Before.WriteTo(render.Fiber);
            }
            // MUTANT_SURVIVES(equivalent, boundary): the first entry of a segment is its owner's own render.
            // It is recorded as the owner's body returns, ahead of every render its walk makes, and the loop passes over
            // the owner's.
            for (var i = _hooks.Count - 1; i >= _hooksAtSegment; i--)
            {
                var render = _hooks[i];
                // MUTANT_SURVIVES(unreachable, clause removed): a journaled render had the Reconciler FiberRenderer.Mount assigns, and FiberRenderer.Unmount's one production caller is Dispose, which sets IsDisposed first, so no entry point leaves a journaled fiber unmounted and undisposed.
                if (render.Fiber.IsDisposed || !render.Fiber.IsMounted) continue;
                // The fiber the pass started from cut its own effects in the catch of its render, and the retry its
                // suspend asks for renders it, so it is not owed a render here.
                if (ReferenceEquals(render.Fiber, _owner)) continue;
                FiberHookCommit.DiscardRenderedWork(render);
                render.Fiber.RenderOwed = true;
                // The stranded layout commit that follows an abandoned pass runs a handle factory the render staged,
                // and the render that retries stages its own.
                DropStagedHandles(render.Fiber);
            }
            _hooks.RemoveRange(_hooksAtSegment, _hooks.Count - _hooksAtSegment);
            Unindex();
            _subsumed.RemoveRange(_subsumedAtSegment, _subsumed.Count - _subsumedAtSegment);
        }

        private static void DropStagedHandles(ComponentFiber fiber)
        {
            var slots = fiber.ImperativeHandleSlots;
            if (slots == null) return;
            for (var i = 0; i < slots.Count; i++) slots[i].NextFactory = null;
        }
    }
}
