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

    // The values of a driven play no driver reads. UI Toolkit's transitions move them, on a curve that gives how far the
    // driver has the play, so that they repeat, stop and turn with it. It stands in the plan as the paint does, whose
    // progress is the one Framer Motion moves a value on that it cannot count.
    internal sealed class MotionFollowedValues : IMotionPaintLease
    {
        // Longer than a play, and within the milliseconds an int holds.
        private const float OutlastsSec = 2_000_000f;

        private static readonly ConditionalWeakTable<VisualElement, List<MotionFollowedValues>> s_following = new();

        // Stands for any in a plan that only measures a play.
        internal static readonly MotionFollowedValues Measured = new(new VisualElement(), null);

        private readonly VisualElement _element;
        private readonly IMotionPaintLease? _drawn;
        private readonly EaseFunction _curve;
        private readonly List<(StylePropertyName Name, EaseFunction Curve)> _followed = new();
        private EaseFunction _filter;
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
        internal (WaitingTiming Filter, WaitingTiming Backdrop) Timing => (On(_filter), On(_curve));

        private static WaitingTiming On(EaseFunction curve) => new(OutlastsSec, 0f, EasingMode.Linear, curve);

        // Has what the swap about to land changes of longhands follow the play, from what the element shows by then. A value
        // an entry names follows that entry. Returns when the last of those ends.
        internal double Begin(StyleLonghandSet longhands, BackdropFilterLayer? backdrop, FollowedTiming timed,
            Func<double> elapsedSec)
        {
            (_backdrop, _elapsedSec, _keepsBackdrop) = (backdrop, elapsedSec, backdrop != null);
            FiberLayoutReflow.TryApplyStyles(_element.panel);
            var endSec = 0.0;
            for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
            {
                var longhand = (StyleLonghand)i;
                if (!longhands.Contains(longhand)) continue;
                var curve = CurveOf(DrivenTweenTiming.LastNaming(timed.Overrides, StyleLonghandSet.Of(longhand)), timed, ref endSec);
                if (longhand == StyleLonghand.Filter) (_filter, _keepsFilter) = (curve, true);
                else _followed.Add((new StylePropertyName(StyleUtilityProperties.UssName(longhand)), curve));
            }
            if (_followed.Count == 0) return endSec;
            foreach (var (name, curve) in _followed) StyleEaseCurve.Follow(_element, name.ToString(), curve);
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
            foreach (var (name, _) in _followed)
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
            FiberLayoutReflow.TryApplyStyles(element.panel);
            foreach (var values in following) values.Write();
        }

        public bool DrawsAny => _drawn?.DrawsAny == true || FollowsAny;

        private bool FollowsAny => !_released && (_followed.Count > 0 || _keepsFilter || _keepsBackdrop);

        // Leaves those of longhands to the play that names them.
        internal void GiveUp(StyleLonghandSet longhands)
        {
            if (longhands.Contains(StyleLonghand.Filter)) _keepsFilter = false;
            for (var i = _followed.Count - 1; i >= 0; i--)
            {
                var (name, curve) = _followed[i];
                if (!MotionNativeTransitionGuard.LonghandsNamed(name.ToString()).Overlaps(longhands)) continue;
                StyleEaseCurve.Unfollow(_element, name.ToString(), curve);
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
            foreach (var (name, curve) in _followed) StyleEaseCurve.Unfollow(_element, name.ToString(), curve);
            // The lists of a play that began since stand, and name transition-property too.
            var latest = MotionTweenTiming.IsLatest(_element, _timing);
            MotionTweenTiming.End(_element, _timing);
            if (!latest) return;
            MotionNativeTransitionGuard.RestoreAfterForeignWrite(_element);
            Rewrite(_element);
        }
    }
}
