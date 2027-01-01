#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // What times the entries of a play with values that follow it: its overrides, the slot it was given, and where its elapsed
    // time counts from, from the end of that slot.
    internal readonly record struct FollowedTiming(IReadOnlyList<StylePropertyTransition>? Overrides, float OrchestrationSec,
        float StartSec);

    // How the transition of one value of a driven play goes: along with the play, until a gesture state holds the value. A
    // transition of it that is not the play's, as a gesture's or an important class's, runs on the element's own timing
    // (StyleEaseCurve.OwnTiming).
    internal sealed class FollowedRun
    {
        // The frames of the driver a change of classes has started its transition within.
        private const int StartsWithinFrames = 2;

        private sealed class Pace
        {
            public Func<float> Progress = static () => 0f;
        }

        private Pace _pace = new();
        // Of the transition that is the play's: null until it starts, and NaN where none is to.
        private double? _startSec;
        private int _frames;
        private double _frameSec;

        // What the play's transition eases by.
        public Func<float, float> Curve { get; private set; } = static _ => 0f;

        // Has the transition the next change of classes starts be the play's.
        public void Expect(Func<float> progress)
        {
            var pace = new Pace { Progress = progress };
            (_pace, Curve, _startSec) = (pace, _ => pace.Progress(), null);
            (_frames, _frameSec) = (0, double.NegativeInfinity);
        }

        // frameSec: StyleTransitionInterpolation.Now, as a play writes its values more than once in the frame it starts in.
        public void Tick(double frameSec)
        {
            if (_frameSec.Equals(frameSec)) return;
            _frameSec = frameSec;
            if (++_frames > StartsWithinFrames) ExpectNone();
        }

        // Has the play's transition, where no other takes its place, go on to its end over durationSec instead.
        public void Finish(Func<float, float> curve, float durationSec, Func<double> elapsedSec)
        {
            ExpectNone();
            var (from, startSec) = (_pace.Progress(), elapsedSec());
            _pace.Progress = () =>
            {
                var way = durationSec > 0f ? curve((float)Math.Min((elapsedSec() - startSec) / durationSec, 1.0)) : 1f;
                return from + (1f - from) * way;
            };
        }

        private void ExpectNone() => _startSec ??= double.NaN;

        // Whether the transition started at startSec is the play's.
        public bool Takes(double startSec) => (_startSec ??= startSec) == startSec;
    }

    // The values of a driven play no driver reads. UI Toolkit's transitions move them, on a curve that gives how far the
    // driver has the play, so that they repeat, stop and turn with it. It stands in the plan as the paint does, whose
    // progress is the one Framer Motion moves a value on that it cannot count.
    internal sealed class MotionFollowedValues : IMotionPaintLease
    {
        // Longer than a play, and within the milliseconds an int holds.
        internal const float OutlastsSec = 2_000_000f;

        private static readonly ConditionalWeakTable<VisualElement, List<MotionFollowedValues>> s_following = new();

        // Stands for any in a plan that only measures a play.
        internal static readonly MotionFollowedValues Measured = new(new VisualElement(), null);

        private readonly VisualElement _element;
        private readonly IMotionPaintLease? _drawn;
        private readonly EaseFunction _curve;
        // Entry: the timing of an entry that names the value.
        private readonly List<(StylePropertyName Name, FollowedRun Run, (float DurationSec, EaseFunction Curve)? Entry)> _followed = new();
        private EaseFunction _filter;
        // One pass of what the filter follows, and of the play.
        private (float DurationSec, EaseFunction Curve) _filterPass, _pass;
        private Func<double> _elapsedSec;
        private BackdropFilterLayer? _backdrop;
        private MotionTweenTiming.Play? _timing;
        private float _progress;
        private bool _released;
        // Whether the change of classes had a filter, and may have had a backdrop, that nothing has taken over since.
        private bool _keepsFilter, _keepsBackdrop;

        internal MotionFollowedValues(VisualElement element, IMotionPaintLease? drawn)
        {
            (_element, _drawn) = (element, drawn);
            _curve = EaseFunction.OfRun(_ => _progress);
            (_filter, _elapsedSec) = (_curve, static () => 0.0);
        }

        // What times the change of a filter and of a backdrop the swap makes.
        internal (WaitingTiming Filter, WaitingTiming Backdrop) Timing()
        {
            var (filter, backdrop) = (On(_filter, _filterPass), On(_curve, _pass));
            return (filter, backdrop);
        }

        private static WaitingTiming On(EaseFunction curve, (float DurationSec, EaseFunction Curve) pass)
            => new(OutlastsSec, 0f, EasingMode.Linear, curve) { Pass = pass };

        // Has what the swap about to land changes of longhands follow the play, from what the element shows by then. A value
        // an entry names follows that entry. pass: one of the play. Returns when the last of those ends.
        internal double Begin(StyleLonghandSet longhands, BackdropFilterLayer? backdrop, FollowedTiming timed,
            (float DurationSec, EaseFunction Curve) pass, Func<double> elapsedSec)
        {
            (_backdrop, _elapsedSec, _keepsBackdrop) = (backdrop, elapsedSec, backdrop != null);
            (_pass, _filterPass) = (pass, pass);
            FiberLayoutReflow.TryApplyStyles(_element.panel);
            var endSec = 0.0;
            for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
            {
                var longhand = (StyleLonghand)i;
                if (!longhands.Contains(longhand)) continue;
                var entry = DrivenTweenTiming.LastNaming(timed.Overrides, StyleLonghandSet.Of(longhand));
                var curve = CurveOf(entry, timed, ref endSec);
                if (longhand == StyleLonghand.Filter)
                {
                    (_filter, _keepsFilter) = (curve, true);
                    if (entry is { } named) _filterPass = (named.DurationOrDefaultSec, Eased(named.EasingOrDefault));
                    continue;
                }
                var run = new FollowedRun();
                run.Expect(() => curve.Evaluate(0f));
                _followed.Add((new StylePropertyName(StyleUtilityProperties.UssName(longhand)), run,
                    entry is { } own ? (own.DurationOrDefaultSec, Eased(own.EasingOrDefault)) : null));
            }
            if (_followed.Count == 0) return endSec;
            foreach (var (name, run, _) in _followed) StyleEaseCurve.Follow(_element, name.ToString(), run);
            _timing = MotionTweenTiming.Begin(_element);
            s_following.GetOrCreateValue(_element).Add(this);
            Write();
            return endSec;
        }

        private EaseFunction CurveOf(StylePropertyTransition? entry, FollowedTiming timed, ref double endSec)
        {
            if (entry is not { } own) return _curve;
            var (easing, durationSec) = (own.EasingOrDefault, own.DurationOrDefaultSec);
            var delaySec = own.OwnDelaySec(timed.OrchestrationSec) - timed.StartSec;
            endSec = Math.Max(endSec, delaySec + durationSec);
            return EaseFunction.OfRun(_ =>
            {
                var activeSec = _elapsedSec() - delaySec;
                if (activeSec < 0.0) return 0f;
                return activeSec >= durationSec ? 1f : MotionEasing.Evaluate(easing, (float)(activeSec / durationSec));
            });
        }

        internal static EaseFunction Eased(EasingMode easing) => EaseFunction.OfRun(t => MotionEasing.Evaluate(easing, t));

        // For a gesture state that took those of longhands: each goes where the state has it, on the element's own timing, and
        // stays.
        internal void YieldTo(StyleLonghandSet longhands, bool backdrop)
        {
            if (longhands.Contains(StyleLonghand.Filter)) StyleFilterTransitionDriver.StopFollowing(_element, _filter);
            if (backdrop) _backdrop?.StopFollowing(_curve);
            foreach (var (name, run, _) in _followed)
            {
                if (!Names(name, longhands)) continue;
                var (curve, durationSec) = StyleEaseCurve.OwnTiming(_element, name.ToString(), OutlastsSec);
                run.Finish(curve, durationSec, _elapsedSec);
            }
        }

        // For one that let go of longhands: each that no other state holds goes back to the pose once, from what the element
        // shows, over an entry's time or a pass of the play. Returns when the last of them is there.
        internal double Return(StyleLonghandSet longhands)
        {
            var (nowSec, endSec) = (_elapsedSec(), 0.0);
            foreach (var (name, run, entry) in _followed)
            {
                if (!Names(name, longhands)) continue;
                if (StyleArbitraryValueResolver.HoldsGesture(_element, MotionNativeTransitionGuard.LonghandsNamed(name.ToString()))) continue;
                var (durationSec, curve) = entry ?? _pass;
                run.Expect(() => durationSec > 0f
                    ? curve.Evaluate((float)Math.Clamp((_elapsedSec() - nowSec) / durationSec, 0.0, 1.0)) : 1f);
                endSec = Math.Max(endSec, nowSec + durationSec);
            }
            return endSec;
        }

        private static bool Names(StylePropertyName name, StyleLonghandSet longhands)
            => MotionNativeTransitionGuard.LonghandsNamed(name.ToString()).Overlaps(longhands);

        // After the entries the element's other transitions run on, whose curves stay in their places.
        private void Write()
        {
            var style = _element.resolvedStyle;
            var (durations, delays) = (style.transitionDuration.ToList(), style.transitionDelay.ToList());
            var (names, duration, delay) = (new List<StylePropertyName>(), new List<TimeValue>(), new List<TimeValue>());
            foreach (var name in style.transitionProperty.ToList())
            {
                if (name.ToString() is null or "none") continue;
                if (IsOwn(name)) continue;
                duration.Add(durations.Count == 0 ? new TimeValue(0f) : durations[names.Count % durations.Count]);
                delay.Add(delays.Count == 0 ? new TimeValue(0f) : delays[names.Count % delays.Count]);
                names.Add(name);
            }
            foreach (var (name, _, _) in _followed)
            {
                names.Add(name);
                duration.Add(new TimeValue(OutlastsSec * 1000f, TimeUnit.Millisecond));
                delay.Add(new TimeValue(0f));
            }
            _element.style.transitionProperty = names;
            MotionTweenTiming.Write(_element, duration, curve: null, delay);
        }

        private bool IsOwn(StylePropertyName name) => _followed.Exists(followed => followed.Name == name);

        // Whether values of element follow a play, which a new one may leave running, or are about to.
        internal static bool FollowOn(VisualElement element, bool or = false)
        {
            if (or) return true;
            return s_following.TryGetValue(element, out var following) ? following.Exists(static values => values.FollowsAny) : false;
        }

        // For a play whose end gave transition-property back to the element's rules.
        internal static void Rewrite(VisualElement element)
        {
            if (!s_following.TryGetValue(element, out var following) || following.Count == 0) return;
            // The style pass, which reads the lists of those rules, ends what runs on a name they do not hold.
            var running = new StyleTransitionInterpolation.Held(element,
                following.SelectMany(static values => values._followed).Select(static followed => followed.Name));
            running.Hold();
            FiberLayoutReflow.TryApplyStyles(element.panel);
            foreach (var values in following) values.Write();
            running.Restore();
            running.Resume();
        }

        public bool DrawsAny => _drawn?.DrawsAny == true || FollowsAny;

        private bool FollowsAny => !_released && (_followed.Count > 0 || _keepsFilter || _keepsBackdrop);

        // Leaves those of longhands to the play that names them.
        internal void GiveUp(StyleLonghandSet longhands)
        {
            if (longhands.Contains(StyleLonghand.Filter)) _keepsFilter = false;
            for (var i = _followed.Count - 1; i >= 0; i--)
            {
                var (name, run, _) = _followed[i];
                if (!Names(name, longhands)) continue;
                StyleEaseCurve.Unfollow(_element, name.ToString(), run);
                _followed.RemoveAt(i);
            }
        }

        public bool Draws(string[] classNames) => _drawn?.Draws(classNames) == true;

        public void RunOn() => _drawn?.RunOn();

        public void Yield(string[] classNames)
        {
            _drawn?.Yield(classNames);
            if (StyleBackdropClass.HasBackdropClass(classNames)) _keepsBackdrop = false;
        }

        public void Apply(float progress)
        {
            _progress = progress;
            if (_followed.Count > 0)
            {
                var frameSec = StyleTransitionInterpolation.Now(_element);
                foreach (var (_, run, _) in _followed) run.Tick(frameSec);
            }
            _drawn?.Apply(progress);
            // The filter's own tick runs ahead of the driver's.
            StyleFilterTransitionDriver.StepFollowing(_element, _filter);
        }

        public void Release()
        {
            _drawn?.Release();
            if (_released) return;
            _released = true;
            var landed = UnityEngine.Mathf.Approximately(_progress, 1f);
            StyleFilterTransitionDriver.EndFollowing(_element, _filter, landed);
            _backdrop?.EndFollowing(_curve, landed);
            if (_timing == null) return;
            s_following.GetOrCreateValue(_element).Remove(this);
            foreach (var (name, run, _) in _followed) StyleEaseCurve.Unfollow(_element, name.ToString(), run);
            // The lists of a play that began since stand, and name transition-property too.
            var latest = MotionTweenTiming.IsLatest(_element, _timing);
            MotionTweenTiming.End(_element, _timing);
            if (!latest) return;
            MotionNativeTransitionGuard.RestoreAfterForeignWrite(_element);
            Rewrite(_element);
        }
    }
}
