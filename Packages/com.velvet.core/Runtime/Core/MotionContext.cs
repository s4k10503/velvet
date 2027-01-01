using System;
using System.Collections.Generic;

namespace Velvet
{
    // MotionContext: the active variant label propagated down the tree so a descendant Motion
    // that supplies variants but no explicit animate inherits the nearest ancestor Motion's label
    // and resolves it against its OWN variants. Carried on the same ComponentContextStack that
    // Router/Outlet use for their ambient values — Velvet's ambient-context mechanism — so propagation flows
    // through intervening components, including memoized ones.
    // Context propagation across a memo boundary holds WITHOUT a UseContext-style subscription, because the
    // label is consumed at the ELEMENT level (a Motion reads it during its own patch), not in a component body.
    // A memoized component that bails skips re-running its body, but Velvet's inline expansion still re-patches
    // its committed output against the live tree — and the ancestor Motion's label is on the cursor throughout
    // that walk — so a descendant Motion is re-resolved with the new label even though the memoized body did
    // not re-run (guarded by MotionVariantPropagationTests' memoized-boundary case). A descendant's OWN isolated
    // re-render reconstructs the ancestor label via FiberContextSpine.
    internal static class MotionContext
    {
        public static readonly ComponentContext<string> ActiveLabel = ComponentContext<string>.Create(null);

        // The initial label a descendant Motion inheriting ActiveLabel mounts from, pushed and popped with it.
        public static readonly ComponentContext<string> InitialLabel = ComponentContext<string>.Create(null);

        // Whether the presence child being emitted withholds mount enters (GeneralPathReconciler.LiveEntrySite).
        // Pushed around each presence-child emission, so an inner presence answers for its own children, and
        // carried by the snapshots a portal or a virtual list mounts under. Where neither pushed it, it is null
        // and ComponentFiber.BlocksInitialEnters answers instead.
        public static readonly ComponentContext<bool?> EntersBlocked = ComponentContext<bool?>.Create(null);

        // Whether a Motion above plays no mount enter (MotionNode.EnterOnMount), which the Motions below it follow. Unlike
        // EntersBlocked it crosses a presence, since the Motion's choice is not the presence's.
        public static readonly ComponentContext<bool> EntersWithheld = ComponentContext<bool>.Create(false);

        // The staggerChildren/delayChildren orchestration a Motion's inheriting children claim their slots from,
        // while that Motion's label changes this render or its mount enter plays. Pushed alongside ActiveLabel by
        // FiberNodePatcher.EnterMotionChildren; null (the default) means no
        // orchestration is active. FiberNodePatcher.ResolveChildOrchestration owns which frame each Motion hands
        // its children.
        public static readonly ComponentContext<MotionOrchestrationFrame> Orchestration =
            ComponentContext<MotionOrchestrationFrame>.Create(null);

        // The playback the Motion pushing ActiveLabel hands the descendants that take that label
        // (MotionVariantResolver.PlaybackForChildren). Kept in a snapshot that outlives its pass, unlike the
        // orchestration: a playback is the sequence's own for as long as it plays, not one pass's.
        public static readonly ComponentContext<MotionPlayback> Playback = ComponentContext<MotionPlayback>.Create(null);

        // What a Motion establishes for the subtree it reconciles, pushed together and popped together by
        // FiberNodePatcher.EnterMotionChildren and ExitMotionChildren. FiberContextSpine rebuilds the
        // two labels and the playback, and not the orchestration, for an isolated render.
        public static void PushForChildren(ComponentContextStack stack, string label, string? initialLabel,
            MotionOrchestrationFrame? orchestration, MotionPlayback? playback)
        {
            stack.Push(ActiveLabel, label);
            stack.Push(InitialLabel, initialLabel);
            stack.Push(Orchestration, orchestration);
            stack.Push(Playback, playback);
        }

        public static void PopForChildren(ComponentContextStack stack)
        {
            stack.Pop(Playback);
            stack.Pop(Orchestration);
            stack.Pop(InitialLabel);
            stack.Pop(ActiveLabel);
        }

        // A context snapshot kept past the pass that took it, less the orchestration: a Motion mounting from it
        // mounts under a parent already mounted, which Framer staggers no further.
        public static List<KeyValuePair<object, object>>? OutlivingPass(List<KeyValuePair<object, object>>? snapshot)
        {
            snapshot?.RemoveAll(IsOrchestration);
            return snapshot;
        }

        private static bool IsOrchestration(KeyValuePair<object, object> entry)
            => ReferenceEquals(entry.Key, Orchestration);

        // Left out of DetachedHostCapture.Local, which goes on over the snapshot and the spine a detached render pushes:
        // the orchestration outlives no pass, and the enter flags are read from a snapshot rather than from where the
        // host is now.
        internal static bool TravelsOnlyInStamps(KeyValuePair<object, object> entry)
            => ReferenceEquals(entry.Key, Orchestration)
               || ReferenceEquals(entry.Key, EntersBlocked)
               || ReferenceEquals(entry.Key, EntersWithheld);
    }

    // Mutable per-subtree stagger state pushed onto MotionContext.Orchestration (see its doc).
    // A reference type (not a struct) so the child-index counter mutates in place as siblings are visited, in
    // document order, during the same reconcile pass — ComponentContextStack.Get unboxes a COPY of a struct on
    // every read, which would reset the counter for each sibling instead of advancing it. MotionContext.OutlivingPass
    // takes it out of every snapshot kept past the pass.
    internal sealed class MotionOrchestrationFrame
    {
        private readonly float _delayChildrenSec;
        private readonly float _staggerChildrenSec;
        // Extra delay (seconds) folded into EVERY claim from this frame, on top of delayChildren +
        // index*staggerChildren — see FiberNodePatcher.ResolveChildOrchestration for its contributions, which
        // measure a claim from render-commit time rather than from when the Motion's own delayed swap begins.
        private readonly OrchestrationStart _base;
        // The count a staggerDirection of -1 numbers the claims back from; null numbers them forward.
        private int? _reversedOver;
        private int _nextChildIndex;
        private OrchestrationSec _childrenEndSec;
        private List<OrchestrationSec>? _lateEnds;

        public MotionOrchestrationFrame(float delayChildrenSec, float staggerChildrenSec, OrchestrationStart baseStart,
            TransitionWhen when, bool tracksEnds, int? reversedOver)
        {
            _delayChildrenSec = delayChildrenSec;
            _staggerChildrenSec = staggerChildrenSec;
            _base = baseStart;
            WaitsForChildren = when == TransitionWhen.AfterChildren;
            TracksEnds = WaitsForChildren || tracksEnds;
            _reversedOver = reversedOver;
        }

        // The Motion this frame belongs to starts its own play once the plays of the children claiming from it have
        // ended (TransitionWhen.AfterChildren).
        public bool WaitsForChildren { get; }

        // Whether the children claiming from this frame report when their plays end: set for a frame whose owner waits
        // for them, and for a frame made below one, since the end of a child includes the ends of its own children.
        public bool TracksEnds { get; }

        // The latest end, in seconds from render-commit time, among the plays that reported to this frame.
        public OrchestrationSec ChildrenEndSec
            => _lateEnds == null ? _childrenEndSec : OrchestrationSec.Late(ReadChildrenEnd);

        public void RecordChildEnd(OrchestrationSec endSec)
        {
            if (endSec.IsKnown) _childrenEndSec = OrchestrationSec.Later(_childrenEndSec, endSec);
            else (_lateEnds ??= new List<OrchestrationSec>()).Add(endSec);
        }

        // The component whose nodes reversedOver was counted from. One below it counts as one child, whatever it renders.
        public ComponentFiber? CountedIn { get; init; }

        // Corrects the count a reversed stagger numbers back from by what shows in place of nodes it was taken from.
        public void Recount(ComponentFiber? within, int difference)
        {
            if (ReferenceEquals(within, CountedIn)) _reversedOver += difference;
        }

        // The slots claimed from this frame, the count they number back from and the ends reported to it so far.
        internal readonly record struct Mark(
            int NextChildIndex, int? ReversedOver, OrchestrationSec ChildrenEndSec, int LateEnds);

        internal Mark Here => new(_nextChildIndex, _reversedOver, _childrenEndSec, _lateEnds?.Count ?? 0);

        internal void BackTo(in Mark mark)
        {
            (_nextChildIndex, _reversedOver, _childrenEndSec) = (mark.NextChildIndex, mark.ReversedOver, mark.ChildrenEndSec);
            _lateEnds?.RemoveRange(mark.LateEnds, _lateEnds.Count - mark.LateEnds);
            if (mark.LateEnds == 0) _lateEnds = null;
        }

        private double ReadChildrenEnd(bool measures)
        {
            var latest = _childrenEndSec.Read(measures);
            foreach (var end in _lateEnds!) latest = Math.Max(latest, end.Read(measures));
            return latest;
        }

        // Claims the next sequential slot (document order) and returns when the claiming descendant
        // starts: delayChildren + slot * staggerChildren, on top of this frame's base (see
        // _base). The slot is the claim's index, or the index counted back from the last child where the
        // frame is reversed.
        public OrchestrationStart ClaimNextChildDelaySec()
        {
            var index = _nextChildIndex++;
            var slot = _reversedOver is { } count ? Math.Max(0, count - 1 - index) : index;
            return _base with { SlotSec = _base.SlotSec + _delayChildrenSec + slot * _staggerChildrenSec };
        }
    }
}
