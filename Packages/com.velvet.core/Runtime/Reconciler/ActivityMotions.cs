#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The plays of the Motions inside a V.Activity, taken as Framer Motion 12.31.3 takes them inside React's: one that
    // mounts hidden enters when it is shown, one under way stops where it is hidden with no completion, and at each show a
    // Motion with labels of its own, `initial` among them, enters again, as does one a V.AnimatePresence entered by its
    // preset, where any other goes on from what it showed.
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
            // The Motion that enter is of, which an element around it can play.
            internal VisualElement? PresetOf { get; init; }
            internal bool NeverShown { get; set; }
            internal bool Held { get; set; }
            // The pose a stopped play, or the first swap of a hidden Motion, left.
            internal string[]? Left { get; set; }
            // Where the render that shows the Motion has it start, under a Motion outside the V.Activity.
            internal OrchestrationStart Claimed { get; set; }
            // What draws the paint layers of a stopped play until the next one takes them over.
            internal List<IMotionPaintLease>? Paint { get; set; }

            internal void Taken(in ShownPlay play)
            {
                (NeverShown, Left, Claimed) = (false, null, default);
                if (play.Enters) LetGoOfPaint();
            }

            internal void LetGoOfPaint()
            {
                var paint = Paint;
                Paint = null;
                paint?.ForEach(static lease => lease.Release());
            }
        }

        // What a Motion plays at a show; None where it stays as it is.
        internal readonly record struct ShownPlay(string[] From, string[] To, StyleTransitionConfig? Transition, bool Enters)
        {
            internal static readonly ShownPlay None = new(Array.Empty<string>(), Array.Empty<string>(), null, false);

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
            if (entry.PresetOf is { } motion)
            {
                ForgetPresetEnter(_ctx, motion);
                _ctx.Host.Motion.PresetEnterTargets[motion] = element;
            }
            _ctx.Host.Motion.MotionsInActivities[element] = entry;
            if (!entry.Held) play();
        }

        // As the Motion at motion is torn down, or enters anew. The element around it outlasts it, and would enter again.
        internal static void ForgetPresetEnter(ReconcilerContext ctx, VisualElement motion)
        {
            if (!ctx.Host.Motion.PresetEnterTargets.Remove(motion, out var target)) return;
            var entry = ctx.Host.Motion.MotionsInActivities.GetValueOrDefault(target);
            if (entry == null || entry.PresetOf != motion) return;
            entry.LetGoOfPaint();
            ctx.Host.Motion.MotionsInActivities.Remove(target);
        }

        // Whether element's plays wait for the commit that shows it.
        internal bool Holds(VisualElement element, ComponentFiber? owner)
            => HiddenActivities.Hide(owner) || _ctx.Host.Motion.MotionsInActivities.GetValueOrDefault(element) is { Held: true };

        internal void HoldSwap(VisualElement element, string[] left)
        {
            var entry = EntryOf(element);
            Stop(element, entry);
            entry.Left ??= left;
        }

        // For a Motion the render under way shows, ahead of the commit that plays it.
        internal void ClaimForTheShow(VisualElement element, OrchestrationStart claimed)
        {
            if (ShownByTheRender(element) is { } entry) _ctx.HostCommit.WriteAtCommit(element.AsInstance(), () => entry.Claimed = claimed);
        }

        // old: the pose the render takes the Motion from.
        internal ShownPlay PlayAtTheShow(VisualElement element, MotionNode node, string[] old)
            => ShownByTheRender(element) is { } entry ? PlayOf(element, node, entry, entry.Left ?? old) : ShownPlay.None;

        private Entry? ShownByTheRender(VisualElement element)
        {
            var entry = _ctx.Host.Motion.MotionsInActivities.GetValueOrDefault(element);
            return entry?.Held == true && !HiddenActivities.Hide(OwnerOf(element)) ? entry : null;
        }

        private void Stop(VisualElement element, Entry entry)
        {
            if (entry.Held) return;
            entry.Held = true;
            var exits = _ctx.Host.Motion.StyleAnimationScheduler.IsExiting(element);
            (entry.Left, entry.Paint) = _ctx.Host.Motion.StyleAnimationScheduler.Stop(element);
            _patcher.LandInlineHold(element);
            if (!exits || !_ctx.Host.Motion.PresenceDescendantExitPlans.Remove(element, out var exit)) return;
            _patcher.RestoreInlineAfterExit(element, _ctx.Host.Motion.MotionNodes.GetValueOrDefault(element)?.ClassNames);
            exit.TearDown(element);
        }

        // Ahead of the commit that hides element.
        internal static void Hold(ReconcilerContext ctx, VisualElement element)
        {
            if (!ctx.HoldsAnActivity || !HiddenActivities.Hide(OwnerOf(element))) return;
            MotionLayoutIdDriver.Hide(element, ctx);
            if (!ctx.Host.Motion.MotionNodes.ContainsKey(element) && !ctx.Host.Motion.MotionsInActivities.ContainsKey(element)) return;
            ctx.Host.Motion.Motions!.Stop(element, ctx.Host.Motion.Motions.EntryOf(element));
        }

        // Behind the commit that shows roots and what is below them. The walk of one goes on into the rows of a Portal
        // below it, which are roots of their own, so it takes all of them once all are revealed, and each element once.
        internal static void Show(ReconcilerContext ctx, List<HostInstance> roots)
        {
            if (!ctx.HoldsAnActivity) return;
            var plays = new List<Action>();
            var shown = new HashSet<VisualElement>();
            foreach (var root in roots)
            {
                ctx.Host.Motion.Motions!.ShowUnder(root.Element(), frame: null, ctx.Host.Motion.Motions.PlaybackAbove(root.Element()), plays, shown);
            }
            // Once each Motion has claimed its slot, which a reversed stagger counts back from the last of.
            plays.ForEach(static play => play());
        }

        private void ShowUnder(VisualElement element, MotionOrchestrationFrame? frame, MotionPlayback? playback, List<Action> plays,
            HashSet<VisualElement> shown)
        {
            if (_ctx.Host.Occupants.ZLayerPlaceholders.TryGetValue(element, out var real)) element = real;
            if (SuspenseHiddenElements.IsHidden(element)) return;
            if (HiddenActivities.Hide(OwnerOf(element)) || !shown.Add(element)) return;
            MotionLayoutIdDriver.Show(element, _ctx);
            DndActivityDriver.Show(element, _ctx);
            var entry = _ctx.Host.Motion.MotionsInActivities.GetValueOrDefault(element);
            var held = entry is { Held: true };
            if (held) entry!.Held = false;
            if (!_ctx.Host.Motion.MotionNodes.TryGetValue(element, out var node))
            {
                foreach (var child in GeneralPathReconciler.WalkedBelow(_ctx, element.AsInstance())) ShowUnder((VisualElement)child, frame, playback, plays, shown);
                if (held) entry!.Classic?.Invoke();
                return;
            }
            var claimed = !MotionVariantResolver.IsVariantChild(node) ? default
                : frame != null ? frame.ClaimNextChildDelaySec() : entry?.Claimed ?? default;
            if (entry != null) claimed = claimed with { SlotSec = claimed.SlotSec + OrchestrationSec.Of(entry.PresenceDelaySec) };
            playback = MotionVariantResolver.PlaybackForChildren(node, playback);
            var play = held ? PlayOf(element, node, entry!, entry!.Left) : ShownPlay.None;
            if (held) entry!.Taken(play);
            var own = _ctx.Host.Motion.MotionChildLabel.ContainsKey(element)
                ? FiberNodePatcher.ResolveChildOrchestration(node, play.Transition, childLabelChanged: true, frame, claimed,
                    play.From, play.To, element, _ctx.Host.Motion.StyleAnimationScheduler)
                : null;
            foreach (var child in GeneralPathReconciler.WalkedBelow(_ctx, element.AsInstance())) ShowUnder((VisualElement)child, own, playback, plays, shown);
            var start = MotionOrchestrationWait.PlayStart(own, claimed);
            _patcher.ReportPlayEnd(element, node, frame, own, play.Moves ? play.Transition : null, start.Sec, play.From, play.To);
            if (held) plays.Add(() => PlayShown(element, node, entry!, play, start, playback));
        }

        private ShownPlay PlayOf(VisualElement element, MotionNode node, Entry entry, string[]? left)
        {
            var neverShown = entry.NeverShown;
            using var themeScope = StyleThemeTokens.Use(_ctx, element);
            var label = _ctx.Host.Motion.MotionChildLabel.GetValueOrDefault(element);
            var replays = neverShown || (entry.Enters && node.Initial != null && node.Animate != null);
            if (replays && MotionVariantResolver.TryResolveVariantEnter(node, neverShown ? entry.InitialLabel : node.Initial, label,
                    out var from, out var to, out var transition))
            {
                return new ShownPlay(from!, to!, transition, Enters: true);
            }
            MotionVariantResolver.ResolveAppliedAt(node, label, out var pose, out var swap);
            return new ShownPlay(left ?? pose, pose, swap, Enters: false);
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
            _ctx.Host.Paint.PaintLeases!.PassFollows = true;
            try
            {
                play();
            }
            finally
            {
                _ctx.Host.Paint.PaintLeases.PassFollows = false;
            }
            _ctx.Host.Paint.PaintLeases.Note(element, _patcher.RestingClassSet(element, node.ClassNames).Merged);
        }

        private void Play(VisualElement element, MotionNode node, ShownPlay play, OrchestrationStart start, Action? onComplete,
            MotionPlayback? playback)
        {
            var (from, besideAnAxis) = _ctx.Host.Motion.StyleAnimationScheduler.TakeScopedForShow(element, play.From, play.To,
                goesOn: !play.Enters);
            MotionOrchestrationWait.PlayOnceMeasured(_ctx, element, start, measured =>
            {
                _patcher.LandInlineHold(element);
                var onSwap = _patcher.HoldInlineForEnter(element, node.ClassNames, from, play.Transition!, measured);
                _ctx.Host.Motion.StyleAnimationScheduler.PlayVariantEnter(element, from, play.To, play.Transition!, onComplete,
                    measured.SlotSec, onSwap, playback: playback, waitSec: measured.WaitSec, fromShown: besideAnAxis);
            }, fromShown: besideAnAxis);
        }

        private MotionPlayback? PlaybackAbove(VisualElement element)
        {
            for (var at = ElementLists.Above(element); at != null; at = ElementLists.Above(at))
            {
                if (_ctx.Host.Motion.MotionNodes.TryGetValue(at, out var above))
                {
                    return MotionVariantResolver.PlaybackForChildren(above, PlaybackAbove(at));
                }
            }
            return null;
        }

        private Entry EntryOf(VisualElement element)
        {
            if (!_ctx.Host.Motion.MotionsInActivities.TryGetValue(element, out var entry))
            {
                _ctx.Host.Motion.MotionsInActivities[element] = entry = new Entry { Owner = OwnerOf(element) };
            }
            return entry;
        }

        private static ComponentFiber? OwnerOf(VisualElement element) => element.userData as ComponentFiber;
    }
}
