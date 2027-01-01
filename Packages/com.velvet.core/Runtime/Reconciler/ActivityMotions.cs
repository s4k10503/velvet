#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The plays of the Motions inside a V.Activity, taken as Framer Motion 12.31.3 takes them inside React's: one that
    // mounts hidden enters when it is shown, one under way stops where it is hidden with no completion, and at each show a
    // Motion with labels of its own, `initial` among them, enters again, where any other goes on from what it showed.
    internal sealed class ActivityMotions
    {
        internal sealed class Entry
        {
            internal ComponentFiber? Owner { get; init; }
            // The Motion has an enter to complete.
            internal bool Enters { get; init; }
            // The label a Motion that has yet to be shown enters from.
            internal string? InitialLabel { get; init; }
            // The slot an AnimatePresence enters the Motion in.
            internal float PresenceDelaySec { get; init; }
            // The enter of a Motion with no variants.
            internal Action? Classic { get; init; }
            internal bool NeverShown { get; set; }
            internal bool Held { get; set; }
            // The pose a stopped play, or the first swap of a hidden Motion, left.
            internal string[]? Left { get; set; }
            // What draws the paint layers of a stopped play until the next one takes them over.
            internal List<IMotionPaintLease>? Paint { get; set; }

            internal void LetGoOfPaint()
            {
                var paint = Paint;
                Paint = null;
                paint?.ForEach(static lease => lease.Release());
            }
        }

        // What a Motion plays at a show; None where it stays as it is.
        private readonly record struct ShownPlay(string[] From, string[] To, StyleTransitionConfig? Transition)
        {
            internal static readonly ShownPlay None = new(Array.Empty<string>(), Array.Empty<string>(), null);

            internal bool Moves => Transition != null && !From.AsSpan().SequenceEqual(To);
        }

        private readonly ReconcilerContext _ctx;
        private readonly FiberNodePatcher _patcher;

        internal ActivityMotions(ReconcilerContext ctx, FiberNodePatcher patcher)
        {
            _ctx = ctx;
            _patcher = patcher;
        }

        // Plays an enter, or leaves it to the commit that shows its Motion.
        internal void Enter(VisualElement element, Entry entry, Action play)
        {
            (entry.Held, entry.NeverShown) = (HiddenActivities.Hide(entry.Owner), HiddenActivities.Hide(entry.Owner));
            _ctx.MotionsInActivities[element] = entry;
            if (!entry.Held) play();
        }

        // Whether element's plays wait for the commit that shows it.
        internal bool Holds(VisualElement element, ComponentFiber? owner)
            => HiddenActivities.Hide(owner) || _ctx.MotionsInActivities.GetValueOrDefault(element) is { Held: true };

        internal void HoldSwap(VisualElement element, string[] left)
        {
            var entry = EntryOf(element);
            Stop(element, entry);
            entry.Left ??= left;
        }

        private void Stop(VisualElement element, Entry entry)
        {
            if (entry.Held) return;
            entry.Held = true;
            var exits = _ctx.StyleAnimationScheduler.IsExiting(element);
            (entry.Left, entry.Paint) = _ctx.StyleAnimationScheduler.Stop(element);
            _patcher.LandInlineHold(element);
            if (!exits || !_ctx.PresenceDescendantExitWaits.Remove(element, out var exit)) return;
            _patcher.RestoreInlineAfterExit(element, _ctx.MotionNodes.GetValueOrDefault(element)?.ClassNames);
            exit.TearDown(element);
        }

        // Ahead of the commit that hides element.
        internal static void Hold(ReconcilerContext ctx, VisualElement element)
        {
            if (!ctx.HoldsAnActivity || !HiddenActivities.Hide(OwnerOf(element))) return;
            MotionLayoutIdDriver.Hide(element, ctx);
            if (!ctx.MotionNodes.ContainsKey(element) && !ctx.MotionsInActivities.ContainsKey(element)) return;
            ctx.Motions!.Stop(element, ctx.Motions.EntryOf(element));
        }

        // Behind the commit that shows root and what is below it.
        internal static void Show(ReconcilerContext ctx, VisualElement root)
        {
            if (!ctx.HoldsAnActivity) return;
            var plays = new List<Action>();
            ctx.Motions!.ShowUnder(root, frame: null, ctx.Motions.PlaybackAbove(root), plays);
            // Once each Motion has claimed its slot, which a reversed stagger counts back from the last of.
            plays.ForEach(static play => play());
        }

        private void ShowUnder(VisualElement element, MotionOrchestrationFrame? frame, MotionPlayback? playback, List<Action> plays)
        {
            if (_ctx.ZLayerPlaceholders.TryGetValue(element, out var real)) element = real;
            if (SuspenseHiddenElements.IsHidden(element)) return;
            if (HiddenActivities.Hide(OwnerOf(element))) return;
            MotionLayoutIdDriver.Show(element, _ctx);
            DndActivityDriver.Show(element, _ctx);
            var entry = _ctx.MotionsInActivities.GetValueOrDefault(element);
            var held = entry is { Held: true };
            if (held) entry!.Held = false;
            if (!_ctx.MotionNodes.TryGetValue(element, out var node))
            {
                foreach (var child in GeneralPathReconciler.WalkedBelow(_ctx, element)) ShowUnder(child, frame, playback, plays);
                if (held) entry!.Classic?.Invoke();
                return;
            }
            var claimed = MotionVariantResolver.IsVariantChild(node) && frame != null ? frame.ClaimNextChildDelaySec() : default;
            if (entry != null) claimed = claimed with { SlotSec = claimed.SlotSec + OrchestrationSec.Of(entry.PresenceDelaySec) };
            playback = MotionVariantResolver.PlaybackForChildren(node, playback);
            var play = held ? PlayOf(element, node, entry!) : ShownPlay.None;
            var own = _ctx.MotionChildLabel.ContainsKey(element)
                ? FiberNodePatcher.ResolveChildOrchestration(node, play.Transition, childLabelChanged: true, frame, claimed,
                    play.From, play.To, element, _ctx.StyleAnimationScheduler)
                : null;
            foreach (var child in GeneralPathReconciler.WalkedBelow(_ctx, element)) ShowUnder(child, own, playback, plays);
            var start = MotionOrchestrationWait.PlayStart(own, claimed);
            _patcher.ReportPlayEnd(element, node, frame, own, play.Moves ? play.Transition : null, start.Sec, play.From, play.To);
            if (held) plays.Add(() => PlayShown(element, node, entry!, play, start, playback));
        }

        private ShownPlay PlayOf(VisualElement element, MotionNode node, Entry entry)
        {
            var neverShown = entry.NeverShown;
            var left = entry.Left;
            (entry.NeverShown, entry.Left) = (false, null);
            using var themeScope = StyleThemeTokens.Use(_ctx, element);
            var label = _ctx.MotionChildLabel.GetValueOrDefault(element);
            var replays = neverShown || (entry.Enters && node.Initial != null && node.Animate != null);
            if (replays && GeneralPathReconciler.TryResolveVariantEnter(node, neverShown ? entry.InitialLabel : node.Initial, label,
                    out var from, out var to, out var transition))
            {
                entry.LetGoOfPaint();
                return new ShownPlay(from!, to!, transition);
            }
            MotionVariantResolver.ResolveAppliedAt(node, label, out var pose, out var swap);
            return new ShownPlay(left ?? pose, pose, swap);
        }

        private void PlayShown(VisualElement element, MotionNode node, Entry entry, ShownPlay play, OrchestrationStart start,
            MotionPlayback? playback)
        {
            var completion = entry.Enters ? _ctx.EnterCompletion(node, entry.Owner) : null;
            if (entry.Classic != null) entry.Classic();
            else if (play.Moves && entry.Paint == null) Play(element, node, play, start, completion, playback);
            else if (play.Moves) GoOnPainting(element, () => Play(element, node, play, start, completion, playback), node);
            else completion?.Invoke();
            entry.LetGoOfPaint();
        }

        // The play takes its paint layers from where the stopped one left them, to those of the classes element rests at.
        private void GoOnPainting(VisualElement element, Action play, MotionNode node)
        {
            _ctx.PaintLeases!.PassFollows = true;
            try
            {
                play();
            }
            finally
            {
                _ctx.PaintLeases.PassFollows = false;
            }
            _ctx.PaintLeases.Note(element, _patcher.RestingClassSet(element, node.ClassNames).Merged);
        }

        private void Play(VisualElement element, MotionNode node, ShownPlay play, OrchestrationStart start, Action? onComplete,
            MotionPlayback? playback)
            => MotionOrchestrationWait.PlayOnceMeasured(_ctx, element, start, measured =>
            {
                _patcher.LandInlineHold(element);
                var onSwap = _patcher.HoldInlineForEnter(element, node.ClassNames, play.From, play.Transition!, measured);
                _ctx.StyleAnimationScheduler.PlayVariantEnter(element, play.From, play.To, play.Transition!, onComplete,
                    measured.SlotSec, onSwap, playback: playback, waitSec: measured.WaitSec);
            });

        private MotionPlayback? PlaybackAbove(VisualElement element)
        {
            for (var at = ChildListWrites.ParentOf(element); at != null; at = ChildListWrites.ParentOf(at))
            {
                if (_ctx.MotionNodes.TryGetValue(at, out var above))
                {
                    return MotionVariantResolver.PlaybackForChildren(above, PlaybackAbove(at));
                }
            }
            return null;
        }

        private Entry EntryOf(VisualElement element)
        {
            if (!_ctx.MotionsInActivities.TryGetValue(element, out var entry))
            {
                _ctx.MotionsInActivities[element] = entry = new Entry { Owner = OwnerOf(element) };
            }
            return entry;
        }

        private static ComponentFiber? OwnerOf(VisualElement element) => element.userData as ComponentFiber;
    }
}
