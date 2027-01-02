#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// CSS's interpolation of the font longhands (<see cref="StyleFontTransition"/>), of <c>visibility</c>, which shows <c>visible</c> wherever a transition with a visible end has
    /// an eased progress strictly between 0 and 1, and of <c>background-position-x</c> / <c>-y</c>, which slide: longhands
    /// UI Toolkit only switches partway through a transition, where CSS transitions them under
    /// <c>transition-behavior: normal</c> (<see cref="StyleTransitionBehavior.LandedAtOnce"/> says what becomes of the
    /// others). From a transition's run event (<see cref="StyleTransitionBehavior"/>), UI Toolkit eases it along a curve
    /// that wraps the one it would otherwise ease on.
    /// </summary>
    /// <remarks>
    /// The curve returns a progress on the side of a half that shows CSS's value, and for a slide writes CSS's position
    /// over the start UI Toolkit shows below a half. A reversal of a transition gets the shortening factor
    /// clamp01(|1 - (1 - eased progress) * factor|) from it, so where the progress returned is not the curve's own, the
    /// factor is rewritten to keep (1 - eased progress) * factor what the curve's own progress gives.
    /// TransitionInterpolationPanelTests fails when the side stops showing CSS's value, and its reversal cases when that
    /// product stops being kept.
    /// </remarks>
    internal static class StyleTransitionInterpolation
    {
        private static readonly StylePropertyName s_visibility = new("visibility");
        private static readonly StylePropertyName s_positionX = new("background-position-x");
        private static readonly StylePropertyName s_positionY = new("background-position-y");

        // A progress below a half, which shows a transition's start where its own progress is at or past a half.
        private const float BelowHalf = 0.49999997f;

        private static readonly PropertyInfo? s_system = EngineMember.PanelStyleAnimationSystem.ResolveProperty();
        private static readonly FieldInfo? s_systemTime = EngineMember.AnimationSystemTime.ResolveField();
        private static readonly FieldInfo? s_valuesByProperty = EngineMember.AnimationSystemValues.ResolveField();
        private static readonly PropertyInfo? s_propertyId = EngineMember.StylePropertyNameId.ResolveProperty();
        private static readonly MethodInfo? s_updateValues = EngineMember.AnimationValuesUpdateValues.ResolveMethod();
        private static readonly MethodInfo? s_updateComputedStyleAt =
            EngineMember.AnimationValuesUpdateComputedStyleAt.ResolveMethod();

        // What reading an engine member that is not the one expected throws.
        private static bool IsUnresolved(Exception exception)
            => exception is TargetInvocationException or TargetException or ArgumentException or InvalidCastException
                or MemberAccessException or NotSupportedException;

        internal static bool Interpolates(StylePropertyName property)
            => property == s_visibility || property == s_positionX || property == s_positionY;

        /// <summary>
        /// The start time, start value and end value of the transition UI Toolkit runs of the element's property, and
        /// UI Toolkit's time for the update it was started after; null where none runs or a member does not resolve.
        /// </summary>
        internal static (double Start, object? From, object? End, double Since)? Running(VisualElement element, StylePropertyName property)
        {
            try
            {
                if (Locate(element, property) is not { } entry || !entry.TryLocate(out var running, out var index))
                {
                    return null;
                }
                var set = entry.Set;
                var timing = ((Array)set.Timings.GetValue(running)!).GetValue(index)!;
                var style = ((Array)set.Styles.GetValue(running)!).GetValue(index)!;
                var start = (double)set.StartTime.GetValue(timing)!;
                var delay = set.Delay?.GetValue(timing) is float listed ? listed : 0f;
                return (start, set.Start.GetValue(style), set.End.GetValue(style),
                    start - Lag(delay, (float)set.Shortening.GetValue(timing)!));
            }
            catch (Exception exception) when (IsUnresolved(exception))
            {
                return null;
            }
        }

        /// <summary>The seconds that transition takes from its start time, null where <see cref="Running"/> gives null.</summary>
        internal static float? DurationOf(VisualElement element, StylePropertyName property)
        {
            try
            {
                return Locate(element, property) is { } entry && entry.TryLocate(out var running, out var index)
                    ? (float)entry.Set.Duration.GetValue(((Array)entry.Set.Timings.GetValue(running)!).GetValue(index)!)!
                    : null;
            }
            catch (Exception exception) when (IsUnresolved(exception))
            {
                return null;
            }
        }

        /// <summary>
        /// Has the transition UI Toolkit runs of the element's property, one <see cref="Interpolates"/> or
        /// <see cref="StyleFontTransition.Handles"/> names, show CSS's value from the frame on screen on. A transition a member that does not resolve keeps from being read runs as it
        /// started.
        /// </summary>
        internal static void Take(VisualElement element, StylePropertyName property)
        {
            if (s_updateValues == null || s_updateComputedStyleAt == null)
            {
                return;
            }
            try
            {
                if (Locate(element, property) is not { } entry || !entry.TryLocate(out var running, out var index))
                {
                    return;
                }
                var set = entry.Set;
                var timings = (Array)set.Timings.GetValue(running)!;
                var timing = timings.GetValue(index)!;
                var style = ((Array)set.Styles.GetValue(running)!).GetValue(index)!;
                // A run event can reach more than one hold on the element's way up: a portal row's and a mount root's
                // above the row's target. The first takes the run, and a later one returns before writing over what the
                // first dated.
                if (set.Curve.GetValue(timing) is not Func<float, float> current || current.Target is Run)
                {
                    return;
                }
                var startTime = (double)set.StartTime.GetValue(timing)!;
                // The curve StyleEaseCurve gives such a run, which it leaves to this class to give.
                var duration = (float)set.Duration.GetValue(timing)!;
                var curve = StyleEaseCurve.TakenOver(element, property.ToString(), entry.Id, startTime, duration, current);
                var shortening = (float)set.Shortening.GetValue(timing)!;
                var from = set.Start.GetValue(style)!;
                var to = set.End.GetValue(style)!;
                var run = Shape(property, new Run.Parts(entry, curve, shortening, startTime, duration), from, to);
                var eases = run?.Curve ?? curve;
                if (ReferenceEquals(eases, current))
                {
                    return;
                }
                set.Curve.SetValue(timing, eases);
                timings.SetValue(timing, index);
                var elapsed = (double)s_systemTime!.GetValue(entry.AnimationSystem)! - startTime;
                // A delayed run is not eased until it starts, and shows the start written here meanwhile.
                (run as FontRun)?.Seed();
                if (elapsed >= 0.0)
                {
                    // Eased once the slot holds the curve and read again after: Run.Write writes the factor into it. A
                    // start dated back can leave the run past its end, which UI Toolkit ends on its next update.
                    var eased = eases(Math.Min(Progress(elapsed, duration), 1f));
                    timing = timings.GetValue(index)!;
                    set.Eased.SetValue(timing, eased);
                    timings.SetValue(timing, index);
                }
                s_updateValues.Invoke(entry.Values, null);
                s_updateComputedStyleAt.Invoke(entry.Values, new object[] { index });
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// Dates the transition UI Toolkit runs of the element's property as one the style change at
        /// <paramref name="since"/> started.
        /// </summary>
        internal static void StartFrom(VisualElement element, StylePropertyName property, double since)
        {
            try
            {
                if (Locate(element, property) is not { } entry || !entry.TryLocate(out var running, out var index))
                {
                    return;
                }
                var set = entry.Set;
                var timings = (Array)set.Timings.GetValue(running)!;
                var timing = timings.GetValue(index)!;
                var delay = set.Delay?.GetValue(timing) is float listed ? listed : 0f;
                set.StartTime.SetValue(timing, since + Lag(delay, (float)set.Shortening.GetValue(timing)!));
                timings.SetValue(timing, index);
            }
            catch (Exception exception) when (IsUnresolved(exception))
            {
            }
        }

        /// <summary>
        /// Has the font run of the element's property go to its plan's new end, weight and width over
        /// <paramref name="duration"/> seconds from <paramref name="start"/>. Returns when the run then starts, or
        /// null where none could be rewritten.
        /// </summary>
        internal static double? Restart(VisualElement element, StylePropertyName property, double start,
            float duration, bool discretePending)
        {
            if (s_updateValues == null || s_updateComputedStyleAt == null)
            {
                return null;
            }
            try
            {
                if (Locate(element, property) is not { } entry || !entry.TryLocate(out var running, out var index))
                {
                    return null;
                }
                var set = entry.Set;
                var timings = (Array)set.Timings.GetValue(running)!;
                var timing = timings.GetValue(index)!;
                if (set.Curve.GetValue(timing) is not Func<float, float> { Target: FontRun run })
                {
                    return null;
                }
                var now = Now(element);
                var (runStart, runDuration) = run.Retime(now, start, duration, discretePending);
                set.StartTime.SetValue(timing, runStart);
                set.Duration.SetValue(timing, runDuration);
                set.Delay?.SetValue(timing, (float)(runStart - now));
                set.Eased.SetValue(timing, 0f);
                timings.SetValue(timing, index);
                // No later change is the reversal of a run that has not been to the end it now has.
                var styles = (Array)set.Styles.GetValue(running)!;
                var style = styles.GetValue(index)!;
                set.ReversingStart.SetValue(style, set.End.GetValue(style));
                styles.SetValue(style, index);
                run.Seed();
                s_updateValues.Invoke(entry.Values, null);
                s_updateComputedStyleAt.Invoke(entry.Values, new object[] { index });
                return runStart;
            }
            catch (Exception exception) when (IsUnresolved(exception))
            {
                return null;
            }
        }

        // How far through a run of duration the time elapsed is, a duration of 0 read as the smallest above it: UI
        // Toolkit runs a run of no duration where a delay comes before it, and dividing by 0 gives NaN at its start.
        private static float Progress(double elapsed, float duration) => (float)(elapsed / Math.Max(duration, float.Epsilon));

        // The set UI Toolkit keeps the element's transitions of the property in, or null where a member does not resolve,
        // the element is on no panel or the panel has run none of them.
        private static Entry? Locate(VisualElement element, StylePropertyName property)
        {
            if (s_system == null || s_systemTime == null || s_valuesByProperty == null || s_propertyId == null
                || element.panel == null)
            {
                return null;
            }
            var system = s_system.GetValue(element.panel);
            return system != null && s_systemTime.DeclaringType!.IsInstanceOfType(system)
                && s_valuesByProperty.GetValue(system) is IDictionary byProperty
                && s_propertyId.GetValue(property) is { } id && byProperty[id] is { } values
                && Set.Of(values) is { } set
                    ? new Entry(element, system, values, id, set)
                    : null;
        }

        private static Run? Shape(StylePropertyName property, Run.Parts parts, object from, object to)
        {
            if (property == s_visibility)
            {
                return (int)to == (int)from ? null : new VisibilityRun(parts, (int)from, (int)to);
            }
            if (StyleFontTransition.Handles(property))
            {
                return StyleFontTransition.PlanOf(parts.Entry.Element, property) is { } plan
                    ? new FontRun(parts, plan, StyleFontTransition.IsDefinition(property))
                    : null;
            }
            return new SlideRun(parts, new Slide((BackgroundPosition)from, (BackgroundPosition)to, property == s_positionY));
        }

        private abstract class Run
        {
            private Parts _parts;
            // The factor last written into the slot; NaN until one is.
            private float _shortening = float.NaN;
            public readonly Func<float, float> Curve;

            protected Run(Parts parts)
            {
                _parts = parts;
                Curve = Ease;
            }

            // The transition, the curve it would otherwise ease on, the shortening factor it started with, and when it
            // starts and for how long it runs.
            public readonly struct Parts
            {
                public readonly Entry Entry;
                public readonly Func<float, float> Inner;
                public readonly float Shortening;
                public readonly double Start;
                public readonly float Duration;

                public Parts(Entry entry, Func<float, float> inner, float shortening, double start, float duration)
                {
                    Entry = entry;
                    Inner = inner;
                    Shortening = shortening;
                    Start = start;
                    Duration = duration;
                }
            }

            protected Parts Taken => _parts;

            // The run starts over, unshortened.
            protected void StartOver(double start, float duration)
            {
                _parts = new Parts(_parts.Entry, _parts.Inner, 1f, start, duration);
                _shortening = float.NaN;
            }

            // The run starts at start, and what it has dated from its start moves with it.
            internal void Redate(double start)
            {
                Postpone(start - _parts.Start);
                _parts = new Parts(_parts.Entry, _parts.Inner, _parts.Shortening, start, _parts.Duration);
            }

            protected virtual void Postpone(double seconds)
            {
            }

            protected VisualElement Element => _parts.Entry.Element;

            // UI Toolkit's time for the update the curve is eased in.
            protected double Now => (double)s_systemTime!.GetValue(_parts.Entry.AnimationSystem)!;

            protected abstract float Select(float progress);

            // The progress a reversal of the run is shortened from.
            protected virtual float Reversed(float progress) => progress;

            // The start UI Toolkit is to show at the progress, or null for the transition's own.
            protected virtual object? StartAt(float progress) => null;

            protected void Write(float shortening, object? start)
            {
                if (!_parts.Entry.TryLocate(out var running, out var index))
                {
                    return;
                }
                var set = _parts.Entry.Set;
                var timings = (Array)set.Timings.GetValue(running)!;
                var timing = timings.GetValue(index)!;
                set.Shortening.SetValue(timing, shortening);
                timings.SetValue(timing, index);
                // MUTANT_SURVIVES(equivalent, line removed): left at NaN, every ease writes the factor again, the one it
                // would otherwise skip as already written.
                _shortening = shortening;
                if (start == null)
                {
                    return;
                }
                var styles = (Array)set.Styles.GetValue(running)!;
                var style = styles.GetValue(index)!;
                set.Start.SetValue(style, start);
                styles.SetValue(style, index);
            }

            // Called inside UI Toolkit's animation update, so a failure in what this adds to the wrapped curve eases on
            // that curve rather than escaping.
            private float Ease(float t)
            {
                var progress = _parts.Inner(t);
                try
                {
                    var selected = Select(progress);
                    var start = StartAt(progress);
                    var reversed = Reversed(progress);
                    var shortening = selected == reversed
                        ? _parts.Shortening
                        : _parts.Shortening * (1f - reversed) / (1f - selected);
                    if (start != null || shortening != _shortening)
                    {
                        Write(shortening, start);
                    }
                    return selected;
                }
                catch (Exception)
                {
                    return progress;
                }
            }
        }

        private sealed class VisibilityRun : Run
        {
            private readonly int _from;
            private readonly int _to;
            public VisibilityRun(Parts parts, int from, int to) : base(parts)
            {
                _from = from;
                _to = to;
            }

            // Visible strictly between the ends, the nearer end outside them.
            protected override float Select(float progress)
                => progress <= 0f || progress >= 1f ? progress
                    : _to == (int)Visibility.Visible ? Math.Max(progress, 0.5f) : Math.Min(progress, BelowHalf);
        }

        // How far a run starts after the style change it came from.
        private static float Lag(float delay, float shortening) => Math.Min(delay, 0f) * shortening + Math.Max(delay, 0f);

        // UI Toolkit's time for the panel's last animation update; NaN off a panel or where a member does not resolve.
        internal static double Now(VisualElement element)
            => element.panel != null && s_systemTime != null && s_system?.GetValue(element.panel) is { } system
                ? (double)s_systemTime.GetValue(system)!
                : double.NaN;

        private static readonly PropertyInfo? s_timeFunction = EngineMember.PanelTimeFunction.ResolveProperty();
        private static readonly MethodInfo? s_defaultTime = EngineMember.PanelDefaultTime.ResolveMethod();

        // Within the scope an inline write starts its transition at the time the panel is on, as a class's starts, and not
        // at the last animation update's.
        internal static FrameTime AtFrameTime(VisualElement element)
        {
            if (element.panel == null || s_systemTime == null || s_timeFunction == null || s_defaultTime == null
                || s_system?.GetValue(element.panel) is not { } system)
            {
                return default;
            }
            var time = s_timeFunction.GetValue(element.panel) is Delegate function
                ? function.DynamicInvoke() : s_defaultTime.Invoke(element.panel, null);
            var updated = s_systemTime.GetValue(system);
            s_systemTime.SetValue(system, time);
            return new FrameTime(system, updated);
        }

        internal readonly struct FrameTime : IDisposable
        {
            private readonly object? _system, _updated;

            public FrameTime(object system, object? updated) => (_system, _updated) = (system, updated);

            public void Dispose()
            {
                if (_system != null) s_systemTime!.SetValue(_system, _updated);
            }
        }

        private sealed class SlideRun : Run
        {
            private readonly Slide _slide;

            public SlideRun(Parts parts, Slide slide) : base(parts) => _slide = slide;

            protected override float Select(float progress) => Math.Min(progress, BelowHalf);

            protected override object? StartAt(float progress) => _slide.At(progress, Element);
        }

        // The face CSS shows at each time, written as the start UI Toolkit shows below a half. The weight and the
        // discrete facets each keep their own timing, which a retarget of the weight parts.
        private sealed class FontRun : Run
        {
            private readonly StyleFontTransition.Plan _plan;
            private readonly bool _definition;
            private (double Start, float Duration) _weight;
            private (double Start, float Duration) _discrete;

            public FontRun(Parts parts, StyleFontTransition.Plan plan, bool definition) : base(parts)
            {
                _plan = plan;
                _definition = definition;
                _weight = _discrete = (parts.Start, parts.Duration);
            }

            protected override float Select(float progress) => Math.Min(progress, BelowHalf);

            protected override float Reversed(float progress) => At(_weight);

            protected override object? StartAt(float progress)
            {
                _plan.Advance(At(_weight), At(_discrete));
                return _definition ? _plan.Definition() : _plan.Style();
            }

            public void Seed() => Write(Taken.Shortening, StartAt(0f));

            protected override void Postpone(double seconds)
            {
                _weight.Start += seconds;
                _discrete.Start += seconds;
            }

            // The run's own timing for a weight going from start for duration, lasting to the end of the discrete
            // facets' where one still waits.
            public (double Start, float Duration) Retime(double now, double start, float duration, bool discretePending)
            {
                _weight = (start, duration);
                var from = start;
                var to = start + duration;
                if (discretePending)
                {
                    from = Math.Min(now, start);
                    to = Math.Max(to, _discrete.Start + _discrete.Duration);
                }
                StartOver(from, (float)(to - from));
                return (from, (float)(to - from));
            }

            private float At((double Start, float Duration) timing)
                => Taken.Inner(Mathf.Clamp01(Progress(Now - timing.Start, timing.Duration)));
        }

        // Both ends of a slide as CSS interpolates a position: a percentage of the room the image leaves plus a length,
        // both from the left or top edge.
        private readonly struct Slide
        {
            private readonly float _fromPercent;
            private readonly float _fromPixels;
            private readonly float _toPercent;
            private readonly float _toPixels;
            private readonly bool _vertical;

            public Slide(BackgroundPosition from, BackgroundPosition to, bool vertical)
            {
                EdgeTerms(from, out _fromPercent, out _fromPixels);
                EdgeTerms(to, out _toPercent, out _toPixels);
                _vertical = vertical;
            }

            // In the unit both ends share where they share one, which follows the element's size as it changes; a value
            // holding both terms goes in pixels from the left or top edge, against the room on the frame it is written for.
            public BackgroundPosition At(float progress, VisualElement element)
            {
                var percent = Mathf.LerpUnclamped(_fromPercent, _toPercent, progress);
                var pixels = Mathf.LerpUnclamped(_fromPixels, _toPixels, progress);
                if (_fromPixels == 0f && _toPixels == 0f)
                {
                    return new BackgroundPosition(_vertical ? BackgroundPositionKeyword.Top : BackgroundPositionKeyword.Left,
                        new Length(percent, LengthUnit.Percent));
                }
                if (_fromPercent == 100f && _toPercent == 100f)
                {
                    return new BackgroundPosition(_vertical ? BackgroundPositionKeyword.Bottom : BackgroundPositionKeyword.Right,
                        new Length(-pixels));
                }
                return new BackgroundPosition(_vertical ? BackgroundPositionKeyword.Top : BackgroundPositionKeyword.Left,
                    new Length(BackgroundTile.Room(element, _vertical) * percent / 100f + pixels));
            }

            private static void EdgeTerms(BackgroundPosition position, out float percent, out float pixels)
            {
                if (position.keyword == BackgroundPositionKeyword.Center)
                {
                    (percent, pixels) = (50f, 0f);
                    return;
                }
                var farEdge = position.keyword == BackgroundPositionKeyword.Right
                    || position.keyword == BackgroundPositionKeyword.Bottom;
                var offset = position.offset;
                if (offset.unit == LengthUnit.Percent)
                {
                    (percent, pixels) = (farEdge ? 100f - offset.value : offset.value, 0f);
                    return;
                }
                var length = offset.unit == LengthUnit.Pixel ? offset.value : 0f;
                (percent, pixels) = farEdge ? (100f, -length) : (0f, length);
            }
        }

        // Where UI Toolkit keeps one element's transition of one property.
        private sealed class Entry
        {
            private readonly object?[] _arguments = new object?[3];
            public readonly VisualElement Element;
            public readonly object AnimationSystem;
            public readonly object Values;
            public readonly object Id;
            public readonly Set Set;

            public Entry(VisualElement element, object system, object values, object id, Set set)
            {
                Element = element;
                AnimationSystem = system;
                Values = values;
                Id = id;
                Set = set;
            }

            public bool TryLocate(out object running, out int index)
            {
                running = Set.Running.GetValue(Values)!;
                (_arguments[0], _arguments[1], _arguments[2]) = (Element, Id, null);
                var found = Set.IndexOf.Invoke(running, _arguments) is true;
                index = found ? (int)_arguments[2]! : -1;
                return found;
            }
        }

        // The members of the set one value type's transitions are kept in, closed over that type.
        private sealed class Set
        {
            private static readonly FieldInfo? s_running = EngineMember.AnimationValuesRunning.ResolveField();
            private static readonly Dictionary<Type, Set?> s_closed = new();

            public readonly FieldInfo Running;
            public readonly MethodInfo IndexOf;
            public readonly FieldInfo Timings;
            public readonly FieldInfo Styles;
            public readonly FieldInfo StartTime;
            public readonly FieldInfo Duration;
            public readonly FieldInfo Curve;
            public readonly FieldInfo Eased;
            public readonly FieldInfo Shortening;
            public readonly FieldInfo? Delay;
            public readonly FieldInfo Start;
            public readonly FieldInfo End;
            public readonly FieldInfo ReversingStart;
            public readonly FieldInfo? Current;
            public readonly MethodInfo? StartTransition;

            // Throws where a member does not resolve or is not one of values', the Values<T> they are closed over.
            private Set(FieldInfo running, Type values)
            {
                Running = NativeTransitionVelocity.Closed(running, values);
                var set = Running.FieldType;
                IndexOf = NativeTransitionVelocity.Closed(Resolved(EngineMember.AnimationDataSetIndexOf.ResolveMethod()),
                    set);
                Timings = Closed(EngineMember.AnimationDataSetTiming, set);
                Styles = Closed(EngineMember.AnimationDataSetStyle, set);
                var timing = Timings.FieldType.GetElementType()!;
                var style = Styles.FieldType.GetElementType()!;
                StartTime = Closed(EngineMember.AnimationTimingStart, timing);
                Duration = Closed(EngineMember.AnimationTimingDuration, timing);
                Curve = Closed(EngineMember.AnimationTimingEasing, timing);
                Eased = Closed(EngineMember.AnimationTimingEased, timing);
                Shortening = Closed(EngineMember.AnimationTimingReversingShortening, timing);
                // Where it does not resolve, the rest of the set still runs and a delay reads as none.
                Delay = ClosedIfResolved(EngineMember.AnimationTimingDelay, timing);
                Start = Closed(EngineMember.AnimationStyleStart, style);
                End = Closed(EngineMember.AnimationStyleEnd, style);
                ReversingStart = Closed(EngineMember.AnimationStyleReversingStart, style);
                // Where it does not resolve, no transition is held.
                Current = ClosedIfResolved(EngineMember.AnimationCurrentValue, style);
                // Where it does not resolve, a transition the element's leaving the panel ended stays ended.
                StartTransition = EngineMember.AnimationValuesStartTransition.ResolveMethod() is { } start
                    ? NativeTransitionVelocity.Closed(start, values)
                    : null;
            }

            private static FieldInfo Closed(EngineMember member, Type type)
                => NativeTransitionVelocity.Closed(Resolved(member.ResolveField()), type);

            private static FieldInfo? ClosedIfResolved(EngineMember member, Type type)
            {
                try
                {
                    return Closed(member, type);
                }
                catch (Exception exception) when (exception is ArgumentException or MissingMemberException)
                {
                    return null;
                }
            }

            private static T Resolved<T>(T? member) where T : MemberInfo
                => member ?? throw new MissingMemberException(nameof(StyleTransitionInterpolation));

            public static Set? Of(object values)
            {
                var type = values.GetType();
                if (!s_closed.TryGetValue(type, out var set))
                {
                    s_closed[type] = set = Close(type);
                }
                return set;
            }

            private static Set? Close(Type type)
            {
                for (var values = type; s_running != null && values != null; values = values.BaseType)
                {
                    if (!values.IsGenericType || values.GetGenericTypeDefinition() != s_running.DeclaringType)
                    {
                        continue;
                    }
                    try
                    {
                        return new Set(s_running, values);
                    }
                    catch (Exception exception) when (exception is ArgumentException or MissingMemberException)
                    {
                        break;
                    }
                }
                return null;
            }
        }

        /// <summary>
        /// The transitions UI Toolkit runs of one element, each kept inside a delay at the value it has reached. UI
        /// Toolkit shows a transition's start through its delay, so each has its start put there and dated ahead, and the
        /// factor a reversal is shortened by takes the progress made so far.
        /// </summary>
        internal sealed class Held
        {
            private const double AheadSec = 1e9;

            private readonly VisualElement _element;
            private readonly HashSet<object> _ids = new();
            private readonly Dictionary<object, Record> _records = new();
            private readonly HashSet<object> _fromTheStart = new();
            private bool _seeded;

            // What a transition had before it was held, with the time its elapsed part ends at, and what it was given.
            private sealed class Record
            {
                public Record(Entry entry) => Entry = entry;

                public readonly Entry Entry;
                public object Start = null!;
                public double StartTime;
                public double Since;
                public float Shortening;
                public float Eased;
                public double Pinned;
                public object Timing = null!;
                public object Style = null!;
            }

            public Held(VisualElement element, IEnumerable<StylePropertyName> properties)
            {
                _element = element;
                if (s_propertyId == null)
                {
                    return;
                }
                foreach (var property in properties)
                {
                    if (s_propertyId.GetValue(property) is { } id) _ids.Add(id);
                }
            }

            /// <summary>
            /// Holds the transitions running now: on the first call where they have got to, and on a later one, which
            /// finds only those started since, at the value they started from.
            /// </summary>
            public void Hold()
            {
                var seeded = _seeded;
                _seeded = true;
                if (s_updateValues == null || s_updateComputedStyleAt == null || s_propertyId == null
                    || _element.panel == null || RunningStyleAnimations.Any(_element) == false)
                {
                    return;
                }
                Reading(() =>
                {
                    foreach (var (entry, running, index) in RunningNow())
                    {
                        Pin(entry, running, index, seeded, (double)s_systemTime!.GetValue(entry.AnimationSystem)!);
                    }
                });
            }

            private IEnumerable<(Entry Entry, object Running, int Index)> RunningNow()
            {
                var system = SystemOf(_element);
                if (system == null)
                {
                    yield break;
                }
                var byProperty = (IDictionary)s_valuesByProperty!.GetValue(system)!;
                foreach (DictionaryEntry pair in byProperty)
                {
                    var set = !_ids.Contains(pair.Key) || pair.Value == null ? null : Set.Of(pair.Value);
                    if (set?.Current == null)
                    {
                        continue;
                    }
                    var entry = new Entry(_element, system, pair.Value, pair.Key, set);
                    if (entry.TryLocate(out var running, out var index))
                    {
                        yield return (entry, running, index);
                    }
                }
            }

            /// <summary>
            /// Has a change back to where a transition running now started run for its whole duration, as motion.dev plays
            /// a value back, in place of the part of it CSS gives a reversal.
            /// </summary>
            public void EndReversals()
                => Reading(() =>
                {
                    foreach (var (entry, running, index) in RunningNow())
                    {
                        EndReversal(entry.Set, running, index);
                    }
                });

            private static void EndReversal(Set set, object running, int index)
            {
                var styles = (Array)set.Styles.GetValue(running)!;
                var style = styles.GetValue(index)!;
                set.ReversingStart.SetValue(style, set.End.GetValue(style));
                styles.SetValue(style, index);
            }

            private void Pin(Entry entry, object running, int index, bool started, double now)
            {
                var set = entry.Set;
                var timings = (Array)set.Timings.GetValue(running)!;
                var styles = (Array)set.Styles.GetValue(running)!;
                var timing = timings.GetValue(index)!;
                var style = styles.GetValue(index)!;
                var startTime = (double)set.StartTime.GetValue(timing)!;
                if (_records.TryGetValue(entry.Id, out var held) && held.Pinned == startTime)
                {
                    return;
                }
                var shortening = (float)set.Shortening.GetValue(timing)!;
                var delay = set.Delay?.GetValue(timing) is float listed ? listed : 0f;
                var record = new Record(entry)
                {
                    Start = set.Start.GetValue(style)!,
                    StartTime = startTime,
                    Since = started ? startTime - Lag(delay, shortening) : now,
                    Shortening = shortening,
                    Eased = started ? 0f : (float)set.Eased.GetValue(timing)!,
                    Pinned = now + AheadSec,
                };
                var shown = Copied(started ? record.Start : set.Current!.GetValue(style)!);
                set.Start.SetValue(style, shown);
                set.Shortening.SetValue(timing, (1f - record.Eased) * shortening);
                set.Eased.SetValue(timing, 0f);
                set.StartTime.SetValue(timing, record.Pinned);
                Write(entry, timings, styles, index, timing, style);
                record.Timing = timing;
                record.Style = style;
                _records[entry.Id] = record;
                if (!started) _fromTheStart.Add(entry.Id);
            }

            /// <summary>Whether a transition of the property was running as the first call to <see cref="Hold"/> held it.</summary>
            public bool HoldsFromTheStart(StylePropertyName property)
            {
                var id = s_propertyId?.GetValue(property);
                return id != null && _fromTheStart.Contains(id);
            }

            /// <summary>
            /// Puts back the held transitions the element's leaving the panel ended, now that it is on it again, and
            /// says whether there was one.
            /// </summary>
            public bool Restore()
            {
                var restored = false;
                Reading(() =>
                {
                    if (SystemOf(_element) is not { } system)
                    {
                        return;
                    }
                    var now = (double)s_systemTime!.GetValue(system)!;
                    foreach (var record in _records.Values)
                    {
                        var entry = record.Entry;
                        if (!ReferenceEquals(entry.AnimationSystem, system) || entry.TryLocate(out _, out _))
                        {
                            continue;
                        }
                        var set = entry.Set;
                        if (set.StartTransition == null)
                        {
                            return;
                        }
                        set.StartTransition.Invoke(entry.Values, new[]
                        {
                            _element, entry.Id, set.Start.GetValue(record.Style), set.End.GetValue(record.Style),
                            1f, 0f, set.Curve.GetValue(record.Timing), now,
                        });
                        if (entry.TryLocate(out var running, out var index))
                        {
                            Write(entry, (Array)set.Timings.GetValue(running)!, (Array)set.Styles.GetValue(running)!, index,
                                record.Timing, record.Style);
                            restored = true;
                        }
                    }
                });
                return restored;
            }

            /// <summary>
            /// Has the held transition of the property start over from the value it is held at, on the duration, delay and
            /// curve the element's transitions now give the property; one they do not name stays held.
            /// </summary>
            public void Restart(StylePropertyName property)
            {
                Reading(() =>
                {
                    var now = Now(_element);
                    if (double.IsNaN(now)) return;
                    if (s_propertyId?.GetValue(property) is not { } id) return;
                    if (!_records.TryGetValue(id, out var record)) return;
                    if (!record.Entry.TryLocate(out var running, out var index)) return;
                    if (!StyleFilterTransitionDriver.TryFindTransition(_element, property.ToString(),
                        MotionNativeTransitionGuard.ShorthandNamed(_element, property), out var durationMs, out var delayMs, out var easing))
                    {
                        return;
                    }
                    var set = record.Entry.Set;
                    var timings = (Array)set.Timings.GetValue(running)!;
                    var timing = timings.GetValue(index)!;
                    if ((double)set.StartTime.GetValue(timing)! != record.Pinned)
                    {
                        return;
                    }
                    var function = StyleEaseCurve.CurveFor(_element, easing, property.ToString());
                    Func<float, float> curve = function is { } given ? given.Evaluate : t => UssEasing.Evaluate(easing, t);
                    set.Curve.SetValue(timing, curve);
                    set.Shortening.SetValue(timing, 1f);
                    set.Duration.SetValue(timing, Math.Max(0, durationMs) / 1000f);
                    set.Delay?.SetValue(timing, delayMs / 1000f);
                    set.StartTime.SetValue(timing, now + delayMs / 1000.0);
                    timings.SetValue(timing, index);
                    // No later change is the reversal of a run that has not been to the end it now has.
                    EndReversal(set, running, index);
                    _records.Remove(id);
                    if (Interpolates(property) || StyleFontTransition.Handles(property)) Take(_element, property);
                });
            }

            /// <summary>
            /// Has each transition still held run on from where it was, and returns the seconds the last of them has
            /// left.
            /// </summary>
            public float Resume()
            {
                var left = 0.0;
                Reading(() =>
                {
                    var now = Now(_element);
                    if (double.IsNaN(now))
                    {
                        return;
                    }
                    foreach (var record in _records.Values)
                    {
                        var entry = record.Entry;
                        if (!entry.TryLocate(out var running, out var index))
                        {
                            continue;
                        }
                        var set = entry.Set;
                        var timings = (Array)set.Timings.GetValue(running)!;
                        var timing = timings.GetValue(index)!;
                        if ((double)set.StartTime.GetValue(timing)! != record.Pinned)
                        {
                            continue;
                        }
                        var styles = (Array)set.Styles.GetValue(running)!;
                        var style = styles.GetValue(index)!;
                        var waited = now - record.Since;
                        ((set.Curve.GetValue(timing) as Func<float, float>)?.Target as Run)?.Redate(record.StartTime + waited);
                        set.Start.SetValue(style, record.Start);
                        set.Shortening.SetValue(timing, record.Shortening);
                        set.Eased.SetValue(timing, record.Eased);
                        set.StartTime.SetValue(timing, record.StartTime + waited);
                        timings.SetValue(timing, index);
                        styles.SetValue(style, index);
                        left = Math.Max(left, record.StartTime + waited + (float)set.Duration.GetValue(timing)! - now);
                    }
                });
                _records.Clear();
                return (float)left;
            }

            private static void Write(Entry entry, Array timings, Array styles, int index, object timing, object style)
            {
                timings.SetValue(timing, index);
                styles.SetValue(style, index);
                s_updateValues!.Invoke(entry.Values, null);
                s_updateComputedStyleAt!.Invoke(entry.Values, new object[] { index });
            }

            // UI Toolkit writes a filter transition's current list in place, from its start.
            private static object Copied(object value)
                => value is List<FilterFunction> filters ? new List<FilterFunction>(filters) : value;

            // A member that does not resolve leaves the transitions running.
            private static void Reading(Action read)
            {
                try
                {
                    read();
                }
                catch (Exception exception) when (IsUnresolved(exception))
                {
                }
            }
        }

        // The panel's animation system, or null where a member does not resolve or the element is on no panel.
        private static object? SystemOf(VisualElement element)
        {
            if (s_system == null || s_systemTime == null || s_valuesByProperty == null || element.panel == null)
            {
                return null;
            }
            var system = s_system.GetValue(element.panel);
            return s_systemTime.DeclaringType!.IsInstanceOfType(system) ? system : null;
        }
    }
}
