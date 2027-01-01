using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    internal static class MotionTweenTiming
    {
        // One layer of an element's timing: the element's own, which sets all three slots, or one tween's, which
        // sets those the tween wrote and no code has written since. A null slot is one the layer leaves alone.
        internal sealed class Play
        {
            public StyleList<TimeValue>? Duration;
            public StyleList<TimeValue>? Delay;
            public StyleList<EasingFunction>? Curve;
        }

        private sealed class Hold
        {
            public readonly Play Own = new();
            public StyleList<TimeValue> WrittenDuration;
            public StyleList<TimeValue> WrittenDelay;
            public StyleList<EasingFunction> WrittenCurve;
            // The lists a layoutId narrowing derives from the element's own (MotionNativeTransitionGuard.Narrow), which
            // stand over the element's own and under every play; null while nothing narrows.
            public Play? Narrowed;
            // In start order. An enter and an exit can play on one element at once, and a cancelled exit's
            // reversal carries its play on.
            public readonly List<Play> Plays = new();
        }

        private static readonly ConditionalWeakTable<VisualElement, Hold> s_holds = new();
        private static readonly ConditionalWeakTable<VisualElement, Hold>.CreateValueCallback s_save = Save;

        internal static Play Begin(VisualElement element)
        {
            var play = new Play();
            s_holds.GetValue(element, s_save).Plays.Add(play);
            return play;
        }

        private static Hold Save(VisualElement element)
        {
            var style = element.style;
            var hold = new Hold();
            (hold.Own.Duration, hold.Own.Delay, hold.Own.Curve) =
                (Copy(style.transitionDuration), Copy(style.transitionDelay), Copy(style.transitionTimingFunction));
            (hold.WrittenDuration, hold.WrittenDelay, hold.WrittenCurve) =
                (hold.Own.Duration.Value, hold.Own.Delay.Value, hold.Own.Curve.Value);
            return hold;
        }

        // The latest play's layer takes a write whichever play its caller acts for: these lists pair positionally
        // with transition-property, which is not layered, so only the lists on screen can match it.
        internal static void Write(VisualElement element, List<TimeValue>? duration,
            List<EasingFunction>? curve, List<TimeValue>? delay)
        {
            var hold = s_holds.GetValue(element, s_save);
            Adopt(element.style, hold);
            var layer = hold.Plays.Count > 0 ? hold.Plays[hold.Plays.Count - 1] : hold.Own;
            // Copies, so no slot is ever written from a list the scheduler pools or caches, whatever the engine
            // keeps of an assigned list.
            if (duration != null) layer.Duration = new StyleList<TimeValue>(new List<TimeValue>(duration));
            if (curve != null) layer.Curve = new StyleList<EasingFunction>(new List<EasingFunction>(curve));
            if (delay != null) layer.Delay = new StyleList<TimeValue>(new List<TimeValue>(delay));
            Apply(element.style, hold);
            if (duration != null || delay != null) StyleTransitionBehavior.Watch(element);
        }

        internal static void End(VisualElement element, Play? play)
        {
            if (!s_holds.TryGetValue(element, out var hold) || !hold.Plays.Remove(play!)) return;
            Adopt(element.style, hold);
            Apply(element.style, hold);
        }

        // Whether no play that times element began after play.
        internal static bool IsLatest(VisualElement element, Play play)
            => s_holds.TryGetValue(element, out var hold) && hold.Plays.Count > 0 && ReferenceEquals(hold.Plays[^1], play);

        // What gives play the lists it has now, and transition-property names; nothing once it has ended.
        internal static System.Action PutBack(VisualElement element, Play play, StyleList<StylePropertyName> names)
        {
            var (duration, delay, curve) = (play.Duration, play.Delay, play.Curve);
            return () =>
            {
                if (!s_holds.TryGetValue(element, out var hold) || !hold.Plays.Contains(play)) return;
                Adopt(element.style, hold);
                (play.Duration, play.Delay, play.Curve) = (duration, delay, curve);
                element.style.transitionProperty = names;
                Apply(element.style, hold);
            };
        }

        // Copies, as Write takes them. A null list leaves that slot to the element's own.
        internal static void Narrow(VisualElement element, List<TimeValue>? duration, List<EasingFunction>? curve,
            List<TimeValue>? delay)
        {
            var hold = s_holds.GetValue(element, s_save);
            Adopt(element.style, hold);
            hold.Narrowed = new Play
            {
                Duration = duration == null ? null : new StyleList<TimeValue>(new List<TimeValue>(duration)),
                Curve = curve == null ? null : new StyleList<EasingFunction>(new List<EasingFunction>(curve)),
                Delay = delay == null ? null : new StyleList<TimeValue>(new List<TimeValue>(delay)),
            };
            Apply(element.style, hold);
        }

        internal static void Unnarrow(VisualElement element)
        {
            if (!s_holds.TryGetValue(element, out var hold) || hold.Narrowed == null) return;
            Adopt(element.style, hold);
            hold.Narrowed = null;
            Apply(element.style, hold);
        }

        // The element's own lists, a write of code's since this last wrote the slots taken as its own; the slots as they
        // are where this holds nothing for the element.
        internal static (StyleList<TimeValue> Duration, StyleList<TimeValue> Delay, StyleList<EasingFunction> Curve) Own(
            VisualElement element)
        {
            var style = element.style;
            if (!s_holds.TryGetValue(element, out var hold))
            {
                return (style.transitionDuration, style.transitionDelay, style.transitionTimingFunction);
            }
            Adopt(style, hold);
            return (hold.Own.Duration!.Value, hold.Own.Delay!.Value, hold.Own.Curve!.Value);
        }

        internal static bool Playing(VisualElement element) =>
            s_holds.TryGetValue(element, out var hold) && hold.Plays.Count > 0;

        // PlaysCurve and PeekOwn read a slot code has written since this last did as Adopt would take it, without taking
        // it: StyleEaseCurve and MotionNativeTransitionGuard read them while another writer's lists may stand in the slots,
        // and a write its writer puts back, as DndSortable does around a drag, would otherwise stay the element's own
        // (Given_ATransitionUtilityOnATweenedElementWhoseCodeWritesATimingAndPutsItBack_When_AWidthTransitionRunsAQuarterSecond_Then_ItIsWhereTailwindsDefaultCurveStandsThere,
        // Given_ANarrowingOfPairedTimingWhoseListsADragPutsBack_When_AProjectionPassRunsMidDrag_Then_NoTimingIsLeftInlineOnceItEnds).
        internal static bool PlaysCurve(VisualElement element)
            => s_holds.TryGetValue(element, out var hold) && Same(element.style.transitionTimingFunction, hold.WrittenCurve)
                && hold.Plays.Exists(play => play.Curve != null);

        internal static (StyleList<TimeValue> Duration, StyleList<TimeValue> Delay, StyleList<EasingFunction> Curve) PeekOwn(
            VisualElement element)
        {
            var style = element.style;
            if (!s_holds.TryGetValue(element, out var hold))
            {
                return (style.transitionDuration, style.transitionDelay, style.transitionTimingFunction);
            }
            return (Peek(style.transitionDuration, hold.WrittenDuration, hold.Own.Duration!.Value),
                Peek(style.transitionDelay, hold.WrittenDelay, hold.Own.Delay!.Value),
                Peek(style.transitionTimingFunction, hold.WrittenCurve, hold.Own.Curve!.Value));
        }

        private static StyleList<T> Peek<T>(StyleList<T> slot, StyleList<T> written, StyleList<T> own)
            => Same(slot, written) ? own : slot;

        internal static void Forget(VisualElement element) => s_holds.Remove(element);

        // A slot that differs from the value this class last wrote there is code's: it becomes the element's own, and
        // the tweens already playing stop supplying that slot until one of them writes it again.
        private static void Adopt(IStyle style, Hold hold)
        {
            if (!Same(style.transitionDuration, hold.WrittenDuration))
            {
                hold.Own.Duration = Copy(style.transitionDuration);
                if (hold.Narrowed != null) hold.Narrowed.Duration = null;
                foreach (var play in hold.Plays) play.Duration = null;
            }
            if (!Same(style.transitionDelay, hold.WrittenDelay))
            {
                hold.Own.Delay = Copy(style.transitionDelay);
                if (hold.Narrowed != null) hold.Narrowed.Delay = null;
                foreach (var play in hold.Plays) play.Delay = null;
            }
            if (!Same(style.transitionTimingFunction, hold.WrittenCurve))
            {
                hold.Own.Curve = Copy(style.transitionTimingFunction);
                if (hold.Narrowed != null) hold.Narrowed.Curve = null;
                foreach (var play in hold.Plays) play.Curve = null;
            }
        }

        private static void Apply(IStyle style, Hold hold)
        {
            var (duration, delay, curve) = (hold.Own.Duration!.Value, hold.Own.Delay!.Value, hold.Own.Curve!.Value);
            if (hold.Narrowed is { } narrowed)
            {
                duration = narrowed.Duration ?? duration;
                delay = narrowed.Delay ?? delay;
                curve = narrowed.Curve ?? curve;
            }
            foreach (var play in hold.Plays)
            {
                duration = play.Duration ?? duration;
                delay = play.Delay ?? delay;
                curve = play.Curve ?? curve;
            }
            (style.transitionDuration, style.transitionDelay, style.transitionTimingFunction) = (duration, delay, curve);
            // Shares the layers' lists, which nothing changes once made.
            (hold.WrittenDuration, hold.WrittenDelay, hold.WrittenCurve) = (duration, delay, curve);
        }

        internal static StyleList<T> Copy<T>(StyleList<T> list) =>
            list.value is { } value ? new StyleList<T>(new List<T>(value)) : list;

        private static bool Same<T>(StyleList<T> a, StyleList<T> b)
        {
            var (x, y) = (a.value, b.value);
            if (a.keyword != b.keyword || x?.Count != y?.Count) return false;
            for (var i = 0; i < x?.Count; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(x![i], y![i])) return false;
            }
            return true;
        }
    }
}
