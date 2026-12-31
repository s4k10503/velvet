#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The plays of the Motions inside a V.Activity, taken as Framer Motion takes them inside React's: one that mounts
    // hidden enters when it is shown, one under way stops where it is hidden with no completion, and at each show a Motion
    // that names its own labels enters again, where one that takes them from above goes on from what it showed.
    internal sealed class ActivityMotions
    {
        internal sealed class Entry
        {
            // Enters again at a show; null for a Motion that does not.
            internal Action? Replay { get; init; }
            internal bool Held { get; set; }
            // The enter a Motion that mounted hidden still has to play.
            internal Action? Enter { get; set; }
            // The pose a stopped play, or the first swap of a hidden Motion, left.
            internal string[]? Left { get; set; }
            internal MotionDrawnValues? Shown { get; set; }
        }

        private readonly ReconcilerContext _ctx;
        private readonly FiberNodePatcher _patcher;

        internal ActivityMotions(ReconcilerContext ctx, FiberNodePatcher patcher)
        {
            _ctx = ctx;
            _patcher = patcher;
        }

        // Plays an enter, or leaves it to the commit that shows its Motion.
        internal void Enter(VisualElement element, ComponentFiber? owner, Action play, Action? replay)
        {
            var hidden = HiddenActivities.Hide(owner);
            _ctx.MotionsInActivities[element] = new Entry { Replay = replay, Held = hidden, Enter = hidden ? play : null };
            if (!hidden) play();
        }

        // What Enter takes as the replay of a Motion's own mount enter, to the label it has at that show.
        internal Action? ReplayOf(VisualElement element, MotionNode motion, string? initialLabel, MotionPlayback? playback,
            ComponentFiber? owner)
            => motion.Animate == null
                ? null
                : () =>
                {
                    if (_ctx.MotionNodes.GetValueOrDefault(element) is not { } node
                        || !GeneralPathReconciler.TryResolveVariantEnter(node, initialLabel, node.Animate, out var from, out var to,
                            out var transition)
                        || transition == null) return;
                    Play(element, node, from!, to!, transition, _ctx.EnterCompletion(node, owner), playback);
                };

        internal void HoldSwap(VisualElement element, string[] left)
        {
            var entry = EntryOf(element);
            if (!entry.Held) (entry.Held, entry.Left) = (true, null);
            entry.Left ??= left;
        }

        // Ahead of the commit that hides element.
        internal static void Hold(ReconcilerContext ctx, VisualElement element)
        {
            if (!ctx.MotionNodes.ContainsKey(element) && !ctx.MotionsInActivities.ContainsKey(element)) return;
            if (!HiddenActivities.Hide(OwnerOf(element))) return;
            var entry = ctx.Motions!.EntryOf(element);
            if (entry.Held) return;
            entry.Held = true;
            if (!ctx.StyleAnimationScheduler.IsEntering(element)) return;
            (entry.Left, entry.Shown) = ctx.StyleAnimationScheduler.StopEnter(element);
            ctx.Motions._patcher.LandInlineHold(element);
        }

        // Behind the commit that shows element.
        internal static void Resume(ReconcilerContext ctx, VisualElement element)
        {
            if (ctx.MotionsInActivities.GetValueOrDefault(element) is not { Held: true } entry
                || HiddenActivities.Hide(OwnerOf(element))) return;
            var (enter, left, shown) = (entry.Enter, entry.Left, entry.Shown);
            (entry.Held, entry.Enter, entry.Left, entry.Shown) = (false, null, null, null);
            if (enter != null) enter();
            else if (entry.Replay != null) entry.Replay();
            else if (left != null) ctx.Motions!.GoOnFrom(element, left, shown);
        }

        private void GoOnFrom(VisualElement element, string[] left, MotionDrawnValues? shown)
        {
            if (_ctx.MotionNodes.GetValueOrDefault(element) is not { } node) return;
            string[] pose;
            StyleTransitionConfig? transition;
            using (StyleThemeTokens.Use(_ctx, element))
            {
                MotionVariantResolver.ResolveApplied(node, LabelAbove(element)!, out pose, out transition);
            }
            if (transition == null) return;
            Play(element, node, left, pose, transition, onComplete: null,
                MotionVariantResolver.PlaybackForChildren(node, ambientPlayback: null), shown);
        }

        private void Play(VisualElement element, MotionNode node, string[] from, string[] to, StyleTransitionConfig transition,
            Action? onComplete = null, MotionPlayback? playback = null, MotionDrawnValues? shown = null)
        {
            _patcher.LandInlineHold(element);
            var onSwap = _patcher.HoldInlineForEnter(element, node.ClassNames, from, transition, 0f);
            _ctx.StyleAnimationScheduler.PlayVariantEnter(element, from, to, transition, onComplete, onSwap: onSwap,
                playback: playback, fromShown: shown != null, shown: shown);
        }

        // The label the nearest Motion above hands down.
        private string? LabelAbove(VisualElement element)
        {
            for (var at = ChildListWrites.ParentOf(element); at != null; at = ChildListWrites.ParentOf(at))
            {
                if (_ctx.MotionNodes.ContainsKey(at)) return _ctx.MotionChildLabel.GetValueOrDefault(at);
            }
            return null;
        }

        private Entry EntryOf(VisualElement element)
        {
            if (!_ctx.MotionsInActivities.TryGetValue(element, out var entry))
            {
                _ctx.MotionsInActivities[element] = entry = new Entry();
            }
            return entry;
        }

        private static ComponentFiber? OwnerOf(VisualElement element) => element.userData as ComponentFiber;
    }
}
