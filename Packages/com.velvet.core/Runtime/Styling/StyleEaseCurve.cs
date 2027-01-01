#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine.UIElements;
using System.Runtime.CompilerServices;

namespace Velvet
{
    // Where a steps() easing function jumps.
    internal enum StepJump
    {
        End,
        Start,
        None,
        Both,
    }

    // A CSS <easing-function> Velvet runs: a cubic-bezier() curve, or steps(n, jump); or a curve mirrored as motion-utils'
    // mirrorEasing mirrors one, which MotionEasing gives backInOut; or a spring's progress (MotionBesideCurve).
    internal readonly struct EaseFunction : IEquatable<EaseFunction>
    {
        public readonly BezierCurve Curve;
        public readonly int Steps;
        public readonly StepJump Jump;
        private readonly Func<float, float>? _run;

        private EaseFunction(BezierCurve curve, int steps, StepJump jump, Func<float, float>? run = null)
        {
            Curve = curve;
            Steps = steps;
            Jump = jump;
            _run = run;
        }

        public static EaseFunction OfRun(Func<float, float> run) => new(default, 0, StepJump.End, run);

        public bool IsSteps => Steps > 0;

        public static EaseFunction OfSteps(int steps, StepJump jump) => new(default, steps, jump);

        public static implicit operator EaseFunction(BezierCurve curve) => new(curve, 0, StepJump.End);

        // Held as a step count of -1, which no steps() has, so Equals and GetHashCode tell it from the curve itself.
        public static EaseFunction MirrorOf(BezierCurve curve) => new(curve, -1, StepJump.End);

        // An ease-[...] layer carries a curve as x1, y1, x2, y2 and steps as the count, the jump and an x2 of -1, which
        // no curve holds (CSS wants x1 and x2 in 0 to 1).
        public static EaseFunction FromLayer(float v1, float v2, float v3, float v4)
            => v3 < 0f ? OfSteps((int)v1, (StepJump)(int)v2) : new BezierCurve(v1, v2, v3, v4);

        public (float, float, float, float) ToLayer()
            => IsSteps ? (Steps, (float)Jump, -1f, 0f) : (Curve.X1, Curve.Y1, Curve.X2, Curve.Y2);

        public float Evaluate(float t)
        {
            if (_run != null) return _run(t);
            if (Steps < 0)
            {
                // MUTANT_SURVIVES(equivalent, boundary): both halves give 0.5 at 0.5.
                if (t <= 0.5f)
                {
                    return OnCurve(2f * t) / 2f;
                }
                return (2f - OnCurve(2f * (1f - t))) / 2f;
            }
            if (!IsSteps)
            {
                return OnCurve(t);
            }
            if (t >= 1f)
            {
                return 1f;
            }
            var step = (float)Math.Floor(Math.Max(t, 0f) * Steps);
            switch (Jump)
            {
                case StepJump.Start:
                    return Math.Min(1f, (step + 1f) / Steps);
                case StepJump.None:
                    return Math.Min(1f, step / (Steps - 1));
                case StepJump.Both:
                    return (step + 1f) / (Steps + 1f);
                default:
                    return step / Steps;
            }
        }

        private float OnCurve(float t) => CubicBezierEvaluator.Evaluate(Curve.X1, Curve.Y1, Curve.X2, Curve.Y2, t);

        public bool Equals(EaseFunction other)
            => _run == other._run && Steps == other.Steps && Jump == other.Jump && Curve.X1 == other.Curve.X1 && Curve.Y1 == other.Curve.Y1
                && Curve.X2 == other.Curve.X2 && Curve.Y2 == other.Curve.Y2;

        public override bool Equals(object? obj) => obj is EaseFunction other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Curve.X1, Curve.Y1, Curve.X2, Curve.Y2, Steps, Jump, _run);
    }

    // The cubic-beziers one source gives the ease-in, ease-out and ease-in-out keywords.
    internal readonly struct KeywordCurves
    {
        private readonly BezierCurve _in;
        private readonly BezierCurve _out;
        private readonly BezierCurve _inOut;

        public KeywordCurves(BezierCurve easeIn, BezierCurve easeOut, BezierCurve easeInOut)
        {
            _in = easeIn;
            _out = easeOut;
            _inOut = easeInOut;
        }

        public EaseFunction? For(EasingMode mode)
        {
            switch (mode)
            {
                case EasingMode.EaseIn:
                    return _in;
                case EasingMode.EaseOut:
                    return _out;
                case EasingMode.EaseInOut:
                    return _inOut;
                default:
                    return null;
            }
        }
    }

    // Runs a USS transition along an easing function transition-timing-function cannot name: it takes only an
    // EasingMode. UI Toolkit still runs the transition, with the duration, delay and reversal the element's transition
    // lists give it, per property; this class replaces the curve it eases by once the engine reports the transition
    // running (RunningStyleTransition.Retime), but for the properties StyleTransitionInterpolation interpolates, which
    // wraps the curve TakenOver gives.
    //
    // Two sources give an element a function: the ease-[...] layer, which StyleArbitraryValueResolver resolves (and a
    // theme class, ease-snappy for --ease-snappy, resolves to), and the keyword the element's rules resolve, read when
    // the transition starts: ease-in, ease-out and ease-in-out, behind a variant or not, and the ease-in-out each
    // transition-* utility but transition-none bundles, take Tailwind v4's curves (--ease-in, --ease-out, --ease-in-out
    // and --default-transition-timing-function). Both also leave a keyword on the element, so an engine that cannot be
    // reached eases by the keyword closest to the function. A timing function a Motion's tween writes (a play
    // MotionTweenTiming holds) takes MotionEasing's curve for each of its keywords that has one, over both sources;
    // one other code writes inline where the classes give the keyword is the keyword it names; the layer's is written
    // inline too, and is told apart by the keyword it left. The lists a narrowing writes in the rules' place
    // (MotionTweenTiming.Narrow) stand for the rules.
    //
    // The layer outranks the keyword source as an inline value outranks a class.
    internal static class StyleEaseCurve
    {
        // Tailwind v4's --ease-in, --ease-out and --ease-in-out; the last is also --default-transition-timing-function.
        private static readonly KeywordCurves s_tailwind =
            new(new BezierCurve(0.4f, 0f, 1f, 1f), new BezierCurve(0f, 0f, 0.2f, 1f), new BezierCurve(0.4f, 0f, 0.2f, 1f));

        // The value of an <easing-function> Velvet runs: cubic-bezier() with both x coordinates in [0, 1], as CSS
        // requires, steps(), or one of CSS's easing keywords. `_` reads as a space, as it does in a Tailwind class.
        internal static bool TryParse(ReadOnlySpan<char> value, out EaseFunction function)
        {
            var text = value.ToString().Replace('_', ' ').Trim();
            if (TryParseSteps(text, out function))
            {
                return true;
            }
            if (KeyframeSet.TryParseTiming(text, out var curve))
            {
                function = curve;
                return true;
            }
            return false;
        }

        // steps(n), steps(n, jump-start | jump-end | jump-none | jump-both | start | end), step-start and step-end.
        private static bool TryParseSteps(string text, out EaseFunction function)
        {
            function = default;
            if (text == "step-start" || text == "step-end")
            {
                function = EaseFunction.OfSteps(1, text == "step-start" ? StepJump.Start : StepJump.End);
                return true;
            }
            const string open = "steps(";
            if (!text.StartsWith(open, StringComparison.Ordinal) || text[text.Length - 1] != ')')
            {
                return false;
            }
            var arguments = text.Substring(open.Length, text.Length - open.Length - 1).Split(',');
            if (arguments.Length > 2
                || !int.TryParse(arguments[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            {
                return false;
            }
            var jump = StepJump.End;
            if (arguments.Length == 2 && !TryParseJump(arguments[1].Trim(), out jump))
            {
                return false;
            }
            if (count < (jump == StepJump.None ? 2 : 1))
            {
                return false;
            }
            function = EaseFunction.OfSteps(count, jump);
            return true;
        }

        private static bool TryParseJump(string text, out StepJump jump)
        {
            jump = StepJump.End;
            switch (text)
            {
                case "jump-start":
                case "start":
                    jump = StepJump.Start;
                    return true;
                case "jump-end":
                case "end":
                    return true;
                case "jump-none":
                    jump = StepJump.None;
                    return true;
                case "jump-both":
                    jump = StepJump.Both;
                    return true;
                default:
                    return false;
            }
        }

        // The function's eased output at progress t.
        internal static float Evaluate(in EaseFunction function, float t) => function.Evaluate(t);

        // A tween Velvet runs itself, at progress t through its run, unclamped: below 0 is inside its delay, where it shows
        // its start whatever the function, as a steps(n, jump-start) asked at 0 would already have jumped.
        internal static float Evaluate(EaseFunction? function, EasingMode mode, float t)
            => t < 0f ? 0f : function is { } given ? Evaluate(given, t) : UssEasing.Evaluate(mode, t);

        private static readonly EasingMode[] s_candidates =
            { EasingMode.Ease, EasingMode.EaseIn, EasingMode.EaseOut, EasingMode.EaseInOut, EasingMode.Linear };

        // The keyword whose curve lies closest to the given function over its length, which is what the transition eases
        // by wherever the function itself cannot be applied.
        internal static EasingMode NearestMode(in EaseFunction function)
        {
            var best = EasingMode.Ease;
            var bestError = float.MaxValue;
            foreach (var mode in s_candidates)
            {
                var error = 0f;
                for (var step = 1; step < 10; step++)
                {
                    var t = step / 10f;
                    error = Math.Max(error, Math.Abs(UssEasing.Evaluate(mode, t) - function.Evaluate(t)));
                }
                if (error < bestError)
                {
                    best = mode;
                    bestError = error;
                }
            }
            return best;
        }

        private sealed class Binding
        {
            public EaseFunction? Layer;
            public EasingMode LayerMode;
            public bool Classed;
            public bool Tweened;
            // The repeat of the latest tween NoteTween saw, and the PropertyOverrides entries it lists.
            public MotionRepeat TweenRepeat;
            public IReadOnlyList<StylePropertyTransition>? TweenOverrides;
            // What each value no entry names eases by in place of the keyword's curve; null for a tween's own.
            public EaseFunction? TweenCurve;
            public WaitingCurves? Waiting;
            // The name and start of each transition a carry can take over that ran as that tween began
            // (RunningStyleTransition.Running).
            public List<(string Name, double StartSec)>? RunningAtTween;
            // The transitions a carry can take over that ran as the element began to be listened to, and the id and start of
            // each OnRun has seen the run event of.
            public List<(string Name, double StartSec)>? RunningAtListen;
            public List<(object Id, double StartSec)>? Run;
            public bool Registered;
            // The run of each property that follows a play (MotionFollowedValues), over every other source of a curve.
            public Dictionary<string, FollowedRun>? Followed;

            public bool HasEntryFor(string property)
                => DrivenTweenTiming.LastNaming(TweenOverrides, DrivenTweenTiming.Named(property)) != null;
            public (EasingMode Mode, EaseFunction Function, Func<float, float> Curve)?[]? Shaped;
            public Func<Func<float, float>, Func<float, float>?>? ToShaped;
        }

        private static readonly ConditionalWeakTable<VisualElement, Binding> s_bindings = new();

        private static readonly EventCallback<TransitionRunEvent> s_onRun = OnRun;

        private static readonly Func<Func<float, float>, Func<float, float>?> s_engineToMotion =
            static current => MotionEasing.InPlaceOfEngineCurve(current, accelerated: false);

        private static readonly Func<Func<float, float>, Func<float, float>?> s_engineToAcceleratedMotion =
            static current => MotionEasing.InPlaceOfEngineCurve(current, accelerated: true);

        // The function the winning ease-[...] layer gives the element, or none; mode is the keyword left on the element
        // beside it.
        internal static void SetLayer(VisualElement element, EaseFunction? function, EasingMode mode)
        {
            if (!function.HasValue && !s_bindings.TryGetValue(element, out _))
            {
                return;
            }
            var binding = s_bindings.GetValue(element, static _ => new Binding());
            binding.Layer = function;
            binding.LayerMode = mode;
            Sync(element, binding);
        }

        internal static void Follow(VisualElement element, string property, FollowedRun run)
        {
            var binding = s_bindings.GetValue(element, static _ => new Binding());
            (binding.Followed ??= new())[property] = run;
            Sync(element, binding);
        }

        internal static void Unfollow(VisualElement element, string property, FollowedRun run)
        {
            if (!ReferenceEquals(FollowedBy(element, property), run)) return;
            var binding = s_bindings.GetOrCreateValue(element);
            binding.Followed!.Remove(property);
            Sync(element, binding);
        }

        private static FollowedRun? FollowedBy(VisualElement element, string property)
        {
            if (!s_bindings.TryGetValue(element, out var binding)) return null;
            if (binding.Followed == null) return null;
            return binding.Followed.TryGetValue(property, out var run) ? run : null;
        }

        // Whether name can give an element a timing keyword that takes a Tailwind curve: ease-in, ease-out,
        // ease-in-out or a transition-* utility, behind a variant or not.
        internal static bool IsTimingToken(string name)
        {
            // A peel leaves a suffix of its class, so a class holding neither word cannot leave one of these.
            // It is passed over before the peel, which allocates its variants (ClassReadAllocationTests).
            if (name == null || (name.IndexOf("ease-", StringComparison.Ordinal) < 0
                    && name.IndexOf("transition", StringComparison.Ordinal) < 0))
            {
                return false;
            }
            var leaf = name;
            while (StyleVariantClass.TryParse(leaf, out _, out var payload))
            {
                leaf = payload;
            }
            return leaf == "ease-in" || leaf == "ease-out" || leaf == "ease-in-out"
                || leaf == "transition" || leaf.StartsWith("transition-", StringComparison.Ordinal);
        }

        internal static void NoteClasses(VisualElement element, string[] classNames)
        {
            var classed = false;
            if (classNames != null)
            {
                foreach (var name in classNames)
                {
                    if (IsTimingToken(name))
                    {
                        classed = true;
                        break;
                    }
                }
            }
            if (!classed && !s_bindings.TryGetValue(element, out _))
            {
                return;
            }
            var binding = s_bindings.GetValue(element, static _ => new Binding());
            binding.Classed = classed;
            Sync(element, binding);
        }

        // The function the element's transitions ease by where they resolve to the given keyword, for a tween Velvet
        // runs itself of the given property.
        internal static EaseFunction? CurveFor(VisualElement element, EasingMode resolved, string? property = null)
        {
            if (MotionTweenTiming.PlaysCurve(element))
            {
                if (TweenCurveOf(element, property) is { } given) return given;
                return MotionEasing.FunctionOf(resolved, OnWebAnimations(element, property));
            }
            if (!s_bindings.TryGetValue(element, out var binding))
            {
                return null;
            }
            if (binding.Layer is { } layer)
            {
                return binding.LayerMode == resolved ? layer : null;
            }
            return binding.Classed && MotionTweenTiming.PeekOwn(element).Curve.keyword == StyleKeyword.Null
                ? s_tailwind.For(resolved)
                : null;
        }

        // Whether Framer runs the property on the Web Animations API under the tween timing the element: opacity and filter
        // are among the values accelerated-values.ts names, and the tween's repeat can keep them off it
        // (MotionRepeat.KeepsWebAnimations), but not off a PropertyOverrides entry, which Framer's getValueTransition
        // hands the value whole, with no repeat of the tween's.
        private static bool OnWebAnimations(VisualElement element, string? property)
            => (property == "opacity" || property == "filter")
                && (!s_bindings.TryGetValue(element, out var binding) || binding.TweenRepeat.KeepsWebAnimations || binding.HasEntryFor(property));

        // The curve a transition UI Toolkit runs for the element, which started at startSec, eases by once a carry takes it
        // over, which can be before its run event reaches OnRun
        // (Given_ATweenEnterEasingInCircThreeTenthsOfASecondIn_When_ACarryTakesItsOpacityOverBeforeItsRunEvent_Then_ItCarriesFramersWebAnimationsCircIn):
        // the one OnRun retimes it to. One OnRun leaves keeps its own: one that was running as the tween began or as the
        // element began to be listened to, and one it has already seen.
        internal static Func<float, float> TakenOver(VisualElement element, string property, object id, double startSec,
            float durationSec, Func<float, float> curve)
        {
            if (FollowedBy(element, property) is { } followed)
            {
                if (followed.Takes(startSec)) return followed.Curve;
                return HasRun(element, id, startSec) ? curve : OverDuration(OwnTiming(element, property, durationSec), durationSec);
            }
            if (MotionTweenTiming.PlaysCurve(element))
            {
                return RanAtTween(element, property, startSec) ? curve
                    : TweenCurveOf(element, property) is { } given ? given.Evaluate
                    : MotionEasing.InPlaceOfEngineCurve(curve, OnWebAnimations(element, property)) ?? curve;
            }
            if (!s_bindings.TryGetValue(element, out var binding) || !binding.Registered
                || binding.RunningAtListen?.Contains((property, startSec)) == true
                || HasRun(element, id, startSec))
            {
                return curve;
            }
            return ToShaped(element, binding)(curve) ?? curve;
        }

        private static bool HasRun(VisualElement element, object id, double startSec)
            => s_bindings.TryGetValue(element, out var binding) && binding.Run?.Contains((id, startSec)) == true;

        // The timing the element's own transitions give a property whose entry a followed play wrote, as a curve over its
        // delay and duration together. durationSec: what UI Toolkit runs the transition over by that entry, which a reversal
        // has shortened.
        internal static (Func<float, float> Curve, float DurationSec) OwnTiming(VisualElement element, string property,
            float durationSec)
        {
            var (ownSec, delaySec, mode) = StyleCascade.Transition(element, property,
                MotionNativeTransitionGuard.ShorthandNamed(element, new StylePropertyName(property)));
            var left = durationSec / MotionFollowedValues.OutlastsSec;
            ownSec = Math.Max(ownSec, 0f) * left;
            if (delaySec < 0f) delaySec *= left;
            var spanSec = ownSec + delaySec;
            if (spanSec <= 0f) return (static _ => 1f, 0f);
            var function = CurveFor(element, mode, property);
            return (t =>
            {
                var activeSec = t * spanSec - delaySec;
                if (activeSec < 0f) return 0f;
                return Evaluate(function, mode, ownSec > 0f ? Math.Min(activeSec / ownSec, 1f) : 1f);
            }, spanSec);
        }

        // A curve of a shorter run as one over durationSec.
        private static Func<float, float> OverDuration((Func<float, float> Curve, float DurationSec) run, float durationSec)
            => t => run.Curve(run.DurationSec > 0f ? Math.Min(t * durationSec / run.DurationSec, 1f) : 1f);

        private static EaseFunction? TweenCurveOf(VisualElement element, string? property)
        {
            if (!s_bindings.TryGetValue(element, out var binding)) return null;
            if (property != null && binding.Waiting?.Names(property) == true) return binding.Waiting.Curve;
            return property == null || !binding.HasEntryFor(property) ? binding.TweenCurve : null;
        }

        // What a play's transitions take from the play it replaced ahead of that one's swap and no entry of a transition
        // list can say: the curve it eases by.
        internal sealed class WaitingCurves
        {
            private readonly List<string> _curved = new();

            public EaseFunction? Curve { get; init; }

            public void Add(string property) => _curved.Add(property);

            public bool Names(string property) => _curved.Contains(property);
        }

        private static bool RanAtTween(VisualElement element, string property, double startSec)
            => s_bindings.TryGetValue(element, out var binding) && binding.RunningAtTween?.Contains((property, startSec)) == true;

        // For an element whose transitions a Motion's tween on that repeat and those entries is about to time, which UI
        // Toolkit then runs; listened to until NoteTweenEnded finds no tween left playing on it.
        internal static void NoteTween(VisualElement element, MotionRepeat repeat,
            IReadOnlyList<StylePropertyTransition>? overrides, EaseFunction? curve, WaitingCurves? waiting)
        {
            var binding = s_bindings.GetValue(element, static _ => new Binding());
            binding.TweenCurve = curve;
            binding.Waiting = waiting;
            binding.Tweened = true;
            binding.TweenRepeat = repeat;
            binding.TweenOverrides = overrides;
            binding.RunningAtTween = RunningStyleTransition.Running(element);
            Sync(element, binding);
        }

        internal static void NoteTweenEnded(VisualElement element)
        {
            if (s_bindings.TryGetValue(element, out var binding))
            {
                binding.Tweened = MotionTweenTiming.Playing(element);
                Sync(element, binding);
            }
        }

        // For an element about to serve another consumer.
        internal static void Release(VisualElement element)
        {
            if (s_bindings.TryGetValue(element, out var binding))
            {
                binding.Layer = null;
                binding.Classed = false;
                binding.Tweened = false;
                binding.Followed = null;
                Sync(element, binding);
            }
        }

        private static void Sync(VisualElement element, Binding binding)
        {
            var wanted = binding.Layer.HasValue || binding.Classed || binding.Tweened || binding.Followed is { Count: > 0 };
            if (wanted == binding.Registered)
            {
                return;
            }
            binding.Registered = wanted;
            binding.RunningAtListen = wanted ? RunningStyleTransition.Running(element) : null;
            binding.Run = null;
            if (wanted)
            {
                element.RegisterCallback(s_onRun);
            }
            else
            {
                element.UnregisterCallback(s_onRun);
            }
        }

        private static void OnRun(TransitionRunEvent evt)
        {
            if (evt.currentTarget is not VisualElement element || !ReferenceEquals(evt.target, element)
                || !s_bindings.TryGetValue(element, out var binding))
            {
                return;
            }
            var classes = MotionTweenTiming.PlaysCurve(element) ? null : ToShaped(element, binding);
            // Only the transitions the event reports, which start now: one already running keeps the curve it started
            // on, as a CSS transition keeps its timing function.
            foreach (var name in evt.stylePropertyNames)
            {
                // Left to StyleTransitionInterpolation, which eases them on the curve TakenOver gives: a curve it has
                // wrapped can match a keyword's here, where this callback comes second, and be swapped out.
                if (StyleTransitionInterpolation.Interpolates(name))
                {
                    continue;
                }
                if (FollowedBy(element, name.ToString()) is { } followed)
                {
                    var started = RunningStyleTransition.Retime(element, name, (_, startSec, durationSec) => followed.Takes(startSec)
                        ? (followed.Curve, MotionFollowedValues.OutlastsSec) : OwnTiming(element, name.ToString(), durationSec));
                    if (started is { } taken) NoteRun(binding.Run ??= new(), taken);
                    continue;
                }
                var given = classes == null ? TweenCurveOf(element, name.ToString()) : null;
                if (RunningStyleTransition.Retime(element, name,
                        given is { } curve ? _ => curve.Evaluate : classes ?? (OnWebAnimations(element, name.ToString()) ? s_engineToAcceleratedMotion : s_engineToMotion))
                    is { } run)
                {
                    NoteRun(binding.Run ??= new(), run);
                }
            }
        }

        private static void NoteRun(List<(object Id, double StartSec)> runs, (object Id, double StartSec) run)
        {
            for (var i = runs.Count - 1; i >= 0; i--)
            {
                if (runs[i].Id.Equals(run.Id)) runs.RemoveAt(i);
            }
            runs.Add(run);
        }

        // Replaces the curve UI Toolkit runs a keyword by with the classes' or the layer's function for that keyword, and
        // keeps one they give no function for.
        private static Func<Func<float, float>, Func<float, float>?> ToShaped(VisualElement element, Binding binding)
        {
            var shaped = binding.Shaped ??= new (EasingMode, EaseFunction, Func<float, float>)?[s_candidates.Length];
            for (var i = 0; i < shaped.Length; i++)
            {
                var function = CurveFor(element, s_candidates[i]);
                if (function is { } given && shaped[i]?.Function.Equals(given) == true) continue;
                shaped[i] = function is { } changed ? (s_candidates[i], changed, changed.Evaluate) : null;
            }
            return binding.ToShaped ??= current => InPlaceOf(current, shaped);
        }

        private static Func<float, float>? InPlaceOf(Func<float, float> engineCurve,
            (EasingMode Mode, EaseFunction Function, Func<float, float> Curve)?[] shaped)
        {
            foreach (var entry in shaped)
            {
                if (entry is { } keyword && UssEasing.Is(engineCurve, keyword.Mode)) return keyword.Curve;
            }
            return null;
        }
    }
}
