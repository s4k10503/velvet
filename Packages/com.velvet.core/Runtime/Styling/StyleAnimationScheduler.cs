#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // transition-duration and transition-timing-function are set as inline styles rather than in USS, with
    // C# as the Single Source of Truth for every play's timing.
    internal sealed class StyleAnimationScheduler
    {
        // The completion timeout is scheduled at the swap, and the transition the swap asks for starts at the style
        // pass after it, so the timeout waits this much past the transition's own length: more than a frame at 30 fps.
        private const long AnimationGraceMs = 50;
        // Far above any legitimate UI transition length; catches a sec/ms unit mixup (an order-of-magnitude
        // mistake) rather than acting as a real cap.
        private const float MaxDurationSec = 10f;

        // EasingMode values are finite, so caching is safe.
        private static readonly Dictionary<EasingMode, List<EasingFunction>> s_easingCache = new();

#if UNITY_EDITOR
        // The cache lingers in EditorTest environments without Domain Reload, but it is safe because
        // the same EasingMode always produces the same EasingFunction instance.
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticFields() => s_easingCache.Clear();
#endif

        // The half of a play that is the same whichever driver runs it: which element, which class sets the
        // swap moves between, what a cancel must put back, when the swap may start, and what to run once it
        // lands. A struct taken by `in` so the three drivers share one definition of a play without putting an
        // object on the heap — one of these is built per element per enter on a Motion mount.
        private readonly struct VariantPlay
        {
            internal VisualElement Element { get; init; }
            internal string[] FromClasses { get; init; }
            internal string[] ToClasses { get; init; }
            // The persistent resting set a cancel must restore — a variant exit's from-classes, a variant
            // enter's to-classes; null for preset plays, whose classes are all transient.
            internal string[]? RestingClasses { get; init; }
            internal Action? OnComplete { get; init; }
            internal Action? OnSwap { get; init; }
            internal float DelaySec { get; init; }
            // OrchestrationStart's two parts. An entry's own delay counts from the end of the wait, in place of the slot.
            internal float WaitSec { get; init; }
            internal float OrchestrationSec { get; init; }
            internal float AdditionalDelaySec => WaitSec + OrchestrationSec;
            // Selects both the exit-shaped self-cancel and which bookkeeping map the play registers into — a
            // separate map field would only ever repeat that same choice.
            internal bool IsExit { get; init; }
            internal MotionPlayback? Playback { get; init; }
            // How the play repeats.
            internal MotionRepeat Repeat { get; init; }
            // The from-pose is the one the element already shows, so the swap has no style pass to wait for.
            internal bool FromShown { get; init; }
            // DrawnByExit's reading, for an enter replayed over a cancelled exit, or ReadExitStart's, for an exit.
            internal MotionDrawnValues? Shown { get; init; }
            // What was to be seen of the element as the play started, or as the enter it replaces was stopped.
            internal MotionShownToEnd.Seen Seen { get; init; }
            // The enter that had not finished an exit stands in for: Shown is part way there rather than where the
            // element rests.
            internal InterruptedEnter? Replaced { get; init; }
            internal bool ReplacesEnter => Replaced != null;
            // The unfinished enter one going on from what the element shows (FromShown) takes the place of.
            internal InterruptedEnter? Interrupted { get; init; }
            // MotionSlotContext.ShownSkew, read before the plays running on give the angle up.
            internal (float X, float Y)? ShownSkew { get; init; }
            internal Action<bool>? LandInline { get; init; }
            // What an exit applies ahead of its swap, ReadExitStart's.
            internal string[]? AppliedAhead { get; init; }
            // The per-property timings a bezier or spring play gives the channels they name, with the easing and duration an
            // entry that names none takes.
            internal IReadOnlyList<StylePropertyTransition>? PropertyOverrides { get; init; }
            internal EasingMode Easing { get; init; }
            internal float DurationSec { get; init; }
            // Whether a spring play runs each channel on the transition Framer picks for its type
            // (StyleTransitionConfig.PerValueDefaults).
            internal bool PerValueDefaults { get; init; }
            // Set on a spring or bezier play that UI Toolkit's transitions run beside the driver.
            internal MotionBesideCurve? BesideCurve { get; init; }
        }

        // What an enter CancelEnter stopped leaves to the exit that replaces it.
        private sealed class InterruptedEnter
        {
            // What a driven one and those that ran on before it drew, whose inline values the cancel, or the exit, drops.
            internal MotionDrawnValues? Drawn { get; init; }
            // The from-classes one stopped ahead of its swap was showing, null after the swap.
            internal string[]? FromClasses { get; init; }
            internal string[]? RestingClasses { get; init; }
            internal MotionShownToEnd.Seen Seen { get; init; }
            // What the element showed as it was stopped, ahead of the inline values the reconciler lands for it then
            // (FiberNodePatcher.LandInlineHold).
            internal MotionDrawnValues? Shown { get; init; }
            // The timing transitions of it, or ones kept running since an earlier enter (KeepRunning), run on; null for none.
            internal TweenSpec? Timing { get; init; }
            // Whether a driven one goes on with what the exit does not move (LetRunOn).
            internal bool RunsOn { get; init; }
            // Whether a driver of Velvet's ran it.
            internal bool Driven { get; init; }

            // This, where drawn is drawn over it.
            internal InterruptedEnter Over(MotionDrawnValues drawn)
                => new()
                {
                    Drawn = Drawn?.With(drawn) ?? drawn, Shown = Shown?.With(drawn) ?? drawn, FromClasses = FromClasses,
                    RestingClasses = RestingClasses, Seen = Seen, Timing = Timing, RunsOn = true, Driven = Driven,
                };

            // Whether transitions run that go on where the exit does not move what they do.
            internal bool RunsTransitions => Timing is { AllProperties: true };
        }

        // The timing of a play whose transitions run on under the driven one that replaced it (KeepRunning).
        private sealed class KeptTiming
        {
            internal TweenSpec Spec { get; init; }
            internal MotionTweenTiming.Play? Timing { get; init; }
            internal List<TimeValue>? DurationList { get; init; }
            internal List<TimeValue>? DelayList { get; init; }
            internal IVisualElementScheduledItem? Timeout { get; set; }
            // Every transition it timed has had its time, while that play still holds some of them, or what a cancelled one
            // held has not run out (LetKeptRunOut).
            internal bool Due { get; set; }
            internal IVisualElementScheduledItem? HeldTimeout { get; set; }
        }

        private readonly Dictionary<VisualElement, KeptTiming> _keptTimings = new();
        private readonly Dictionary<VisualElement, PendingAnimation> _pendingExits = new();
        private readonly Dictionary<VisualElement, PendingAnimation> _pendingEnters = new();
        // Elements whose enter CancelEnter stopped unfinished: the PlayExit that replaces it goes on from there. A
        // play's self-cancel goes through CancelPending and leaves no mark.
        private readonly Dictionary<VisualElement, InterruptedEnter> _interruptedEnters = new();
        // The driven enters an exit replaced, each with the channels no play since has moved: those go on to where they were
        // heading, beside the element's own play.
        private readonly Dictionary<VisualElement, List<PendingAnimation>> _runningOn = new();
        // The Spring and Bezier plays CancelPlay stopped at their starting values, kept until ReleaseHeld.
        private readonly Dictionary<VisualElement, PendingAnimation> _held = new();
        // Scoped to this scheduler instance so a leaked or double-returned rent stays contained to it instead
        // of corrupting a pool every other scheduler instance also draws from (see TimeValueListPool).
        private readonly TimeValueListPool _listPool = new();

        // Set once by the mount before its first render, which is what lets a mount enter take it.
        internal MotionClock Clock { get; set; } = MotionClock.Realtime;

        // The reconciler whose elements this plays on, which a play's class tells of the gate tokens it moves
        // (StyleAnimationClassUtils). Null for a scheduler built outside one.
        internal ReconcilerContext? Context { get; set; }
        private bool _retainsClock;

        // A mount's own clock. One other than Realtime keeps MotionClock's element record live until ReleaseClock.
        internal void MountOn(MotionClock clock)
        {
            Clock = clock;
            if (!clock.StepsOnPanelTime)
            {
                MotionClock.RetainMount();
                _retainsClock = true;
            }
        }

        internal void ReleaseClock()
        {
            if (_retainsClock)
            {
                _retainsClock = false;
                MotionClock.ReleaseMount();
            }
        }

        // The deferred class swap (EnterFromClass -> EnterToClass) is what fires the CSS transition.
        // additionalDelaySec: extra delay (seconds) added on top of the StyleTransitionConfig delay, used by
        // AnimatePresenceNode.StaggerSec to sequentially delay child elements. 0 (default) means no extra delay.
        // fromShown: the element is returning from an interrupted exit, so the enter adds no from-classes and goes on
        // from the values it shows. shown: DrawnByExit's reading of that exit.
        public void PlayEnter(VisualElement? element, StyleTransitionConfig? config, Action? onComplete = null,
            float additionalDelaySec = 0f, bool fromShown = false, MotionDrawnValues? shown = null)
        {
            if (element == null || config == null)
            {
                return;
            }

            // A spring or bezier config carries no enter classes: they are settable only inside this assembly, and
            // only the tween presets set them. So the play moves nothing and completes at once, and it leaves a
            // pending enter running, as a zero-duration tween's does: cancelling it would drop the pose swap an
            // inherited label change starts in the same render (FiberNodePatcher.PlayMotionSwap).
            if (config.Type == TransitionType.Spring)
            {
                ValidateSpringParameters(config.Stiffness, config.Damping, config.Mass);
                onComplete?.Invoke();
                return;
            }

            if (config.Type == TransitionType.Bezier)
            {
                ValidateBezierParameters(config.BezierX1, config.BezierY1, config.BezierX2, config.BezierY2,
                    config.DurationSec);
                onComplete?.Invoke();
                return;
            }

            // A classic (non-variant) enter's classes are all transient overlays on top of the element's base
            // classes, so nothing rests and RestingClasses stays null.
            var play = new VariantPlay
            {
                Element = element,
                FromClasses = fromShown ? Array.Empty<string>() : config.EnterFromClasses,
                ToClasses = config.EnterToClasses,
                RestingClasses = null,
                OnComplete = onComplete,
                DelaySec = config.DelaySec,
                OrchestrationSec = additionalDelaySec,
                IsExit = false,
                FromShown = fromShown,
                Shown = shown,
            };

            if (DrivesTween(config.DurationSec) || LandsOnceWaited(in play, config.DurationSec))
            {
                StartDrivenTween(in play, config.DurationSec, config.Easing, propertyOverrides: null,
                    removesToClasses: true);
                return;
            }

            // Classic transition enter: the to-classes are a TRANSIENT overlay, so they are removed on
            // completion (variantMode: false). Per-property overrides are wired only where a variant swap sets
            // transition-property: all (see PlayVariantEnter / PlayExit); a preset's own USS-declared
            // transition-property is untouched, so PropertyOverrides is not read here.
            PlayEnterInternal(in play, config.DurationSec, config.Easing,
                variantMode: false, propertyOverrides: null);
        }

        // Config-taking overload: every production call site holds its timing/spring knobs as a
        // StyleTransitionConfig, so this unpacks it once here instead of each call site repeating the unpack.
        // onSwap: run at the swap, once the classes have moved. Only a play for which RunsOnSwap holds runs it,
        // and one cancelled before its swap never does.
        // appliedClasses: the element's whole resting class set once this play lands — its own classes and the
        // pose's — where the caller knows it (see CancelSwapAhead); the to classes stand in for it elsewhere.
        // playback: the MotionPlayback the play runs on. A Tween handed one is driven (RunsDriven), as one that
        // repeats is, so UI Toolkit's own transition never meets it.
        // additionalDelaySec, waitSec: the slot and the wait of the play's OrchestrationStart.
        public void PlayVariantEnter(VisualElement? element, string[]? fromClasses, string[]? toClasses,
            StyleTransitionConfig config, Action? onComplete = null, float additionalDelaySec = 0f,
            Action? onSwap = null, string[]? appliedClasses = null, MotionPlayback? playback = null, float waitSec = 0f,
            bool fromShown = false)
        {
            // A spring landing at once plays as the zero-duration tween its DurationSec already is. An instant one
            // with a delay still to wait plays as a spring that ends where it starts moving. Neither repeats
            // (PlayedRepeat).
            var landsAtOnce = config.LandsAtOnceAfter(waitSec + additionalDelaySec);
            PlayVariantEnter(element, fromClasses, toClasses, config.DurationSec, config.Easing, config.DelaySec,
                onComplete, additionalDelaySec, config.PropertyOverrides,
                landsAtOnce ? TransitionType.Tween : config.Type, config.Stiffness, config.Damping, config.Mass,
                config.BezierX1, config.BezierY1, config.BezierX2, config.BezierY2, onSwap, appliedClasses,
                playback, config.PlayedRepeat, config.SpringSettleSec,
                config.SpringDescription, config.PerValueDefaults, waitSec, fromShown);
        }

        // additionalDelaySec, here and in LandsAtOnce: the stagger the caller hands the play, which an instant one
        // waits out before it lands.
        internal static bool RunsOnSwap(StyleTransitionConfig config, float additionalDelaySec)
            => !LandsAtOnce(config, additionalDelaySec);

        // A play whose own timing lands at once still runs a PropertyOverrides entry that animates its value, as
        // Framer runs each value on its own transition.
        private static bool EntriesAnimate(StyleTransitionConfig config)
            => !IsPlayableDuration(config.DurationSec) && StylePropertyTransition.AnyAnimates(config.PropertyOverrides);

        internal static bool TweensOnSwap(StyleTransitionConfig config)
            => config.Type == TransitionType.Tween && IsPlayableDuration(config.DurationSec);

        // Whether a classic enter on the config moves its classes, and so takes the place of an enter still pending.
        internal static bool MovesClassicEnter(StyleTransitionConfig config, float additionalDelaySec)
            => TweensOnSwap(config)
                || (config.Type == TransitionType.Tween && config.IsInstant && config.DelaySec + additionalDelaySec > 0f
                    && config.EnterFromClasses.Length + config.EnterToClasses.Length > 0);

        // Whether a play of no duration still has a delay to wait before it lands, as Framer waits it: not one that moves
        // no classes, which is no animation.
        private static bool LandsOnceWaited(in VariantPlay play, float durationSec)
            => durationSec == 0f && play.FromClasses.Length + play.ToClasses.Length > 0
                && (play.DelaySec + play.AdditionalDelaySec > 0f || StylePropertyTransition.AnyWaits(play.PropertyOverrides));

        // A swap on such a config plays nothing: it lands the properties its pose names (LandNamedProperties) and
        // moves no classes.
        internal static bool LandsAtOnce(StyleTransitionConfig config, float additionalDelaySec = 0f)
            => !EntriesAnimate(config) && (config.IsInstant ? config.LandsAtOnceAfter(additionalDelaySec)
                : config.Type == TransitionType.Tween && !IsPlayableDuration(config.DurationSec));

        // Whether a hold is still owed: by the pending enter's swap, or by the exit that cancelled that enter ahead of
        // the element's patch and lands the hold on its own transition.
        internal bool IsSwapPending(VisualElement element, Action onSwap)
            => _interruptedEnters.ContainsKey(element)
                || (_pendingEnters.TryGetValue(element, out var enter) && ReferenceEquals(enter.OnSwap, onSwap));

        // Variant-driven enter (initial → animate). Unlike PlayEnter, the
        // element already carries the toClasses (the resting variants[animate], applied
        // at create) when this is called: step 1 strips them to reveal the fromClasses
        // (variants[initial]), step 2 swaps back to the to-classes (firing the transition), and — the key
        // difference — the to-classes are KEPT after completion, since they ARE the persistent resting state
        // (the animate target persists). A zero/invalid duration leaves the element at its
        // already-applied resting state (no strip, mounts directly at animate).
        // type/stiffness/damping/mass: the enclosing StyleTransitionConfig's spring knobs (Tween/100/10/1 by
        // default — the caller passes the config's own values through, since this overload takes the
        // already-unpacked timing primitives rather than the config itself).
        // bezierX1/bezierY1/bezierX2/bezierY2: the config's cubic-bezier control points (cubic-bezier(0.4, 0,
        // 0.2, 1) by default), meaningful only when type is Bezier — passed through the same way, as are repeat and
        // springSettleSec (StyleTransitionConfig.SpringSettleSec).
        public void PlayVariantEnter(VisualElement? element, string[]? fromClasses, string[]? toClasses,
            float durationSec, EasingMode easing, float delaySec, Action? onComplete = null, float additionalDelaySec = 0f,
            IReadOnlyList<StylePropertyTransition>? propertyOverrides = null,
            TransitionType type = TransitionType.Tween, float stiffness = 100f, float damping = 10f, float mass = 1f,
            float bezierX1 = 0.4f, float bezierY1 = 0f, float bezierX2 = 0.2f, float bezierY2 = 1f,
            Action? onSwap = null, string[]? appliedClasses = null, MotionPlayback? playback = null,
            MotionRepeat repeat = default, double? springSettleSec = null,
            DurationSpringDescription? springDescription = null, bool perValueDefaults = false, float waitSec = 0f,
            bool fromShown = false)
        {
            if (element == null)
            {
                return;
            }

            TakeScopedForEnter(element, fromShown, fromClasses, toClasses);
            // The to-classes are the persistent resting state on every branch, so a cancel must restore them.
            var resolvedTo = toClasses ?? System.Array.Empty<string>();
            var play = new VariantPlay
            {
                Element = element,
                FromClasses = fromClasses ?? System.Array.Empty<string>(),
                ToClasses = resolvedTo,
                RestingClasses = resolvedTo,
                OnComplete = onComplete,
                OnSwap = onSwap,
                DelaySec = delaySec,
                OrchestrationSec = additionalDelaySec,
                WaitSec = waitSec,
                IsExit = false,
                Seen = element.panel != null ? MotionShownToEnd.On(element)
                    : MotionShownToEnd.Under(element, fromClasses ?? Array.Empty<string>()),
                Playback = playback,
                Repeat = repeat,
                PropertyOverrides = propertyOverrides,
                Easing = easing,
                DurationSec = durationSec,
                PerValueDefaults = perValueDefaults,
                FromShown = fromShown,
                Interrupted = fromShown && element.panel != null ? ReadInterrupted(element, runsOn: true) : null,
                ShownSkew = fromShown ? SkewOn(element) : null,
            };

            if (type == TransitionType.Spring)
            {
                if (WithSpringBeside(in play, stiffness, damping, mass, springSettleSec, springDescription) is { } sprung)
                {
                    PlayEnterInternal(in sprung, sprung.DurationSec, sprung.Easing, variantMode: true, propertyOverrides);
                    return;
                }
                StartSpringVariant(FromPoseShown(in play), stiffness, damping, mass, springSettleSec, springDescription);
                return;
            }

            if (type == TransitionType.Bezier && (durationSec != 0f || StylePropertyTransition.AnyAnimates(propertyOverrides)
                || LandsOnceWaited(in play, durationSec)))
            {
                if (WithBezierBeside(in play, new BezierCurve(bezierX1, bezierY1, bezierX2, bezierY2), durationSec) is { } curved)
                {
                    PlayEnterInternal(in curved, curved.DurationSec, curved.Easing, variantMode: true, propertyOverrides);
                    return;
                }
                StartBezierVariant(FromPoseShown(in play), bezierX1, bezierY1, bezierX2, bezierY2, durationSec);
                return;
            }

            if (RunsDriven(in play, durationSec))
            {
                StartDrivenTween(FromPoseShown(in play), durationSec, easing, propertyOverrides, removesToClasses: false);
                return;
            }

            // From here the play is a Tween on the panel's clock that repeats nothing and is on no playback, so UI
            // Toolkit's own transition plays it, or a Bezier of no duration, which lands at once.
            if (!IsPlayableDuration(durationSec))
            {
                Cover(element, resolvedTo);
                CancelSwapAhead(element, resolvedTo, appliedClasses ?? resolvedTo);
                LandWaitedPose(element, appliedClasses ?? resolvedTo);
                RestPendingAt(element, resolvedTo, appliedClasses ?? resolvedTo);
            }
            PlayEnterInternal(in play, durationSec, easing, variantMode: true, propertyOverrides);
        }

        private void PlayEnterInternal(in VariantPlay play, float durationSec, EasingMode easing,
            bool variantMode, IReadOnlyList<StylePropertyTransition>? propertyOverrides)
        {
            var element = play.Element;
            var fromClasses = play.FromClasses;
            var toClasses = play.ToClasses;
            var onComplete = play.OnComplete;
            // A tween starts from the values the element resolves, which a held play's would override.
            ReleaseHeld(element);

            // DurationSec=0 / invalid: complete immediately. For variantMode this happens BEFORE any strip, so
            // the element keeps its already-applied resting (to) classes and mounts directly at animate.
            if (!ValidateDuration(durationSec, onComplete))
            {
                return;
            }
            // What a play that goes on from what the element shows finds there: the values the play it interrupts drew,
            // or, where that one's swap had not run, the pose it waited at, which this one then waits at in its place.
            var interrupted = play.FromShown ? _pendingEnters.GetValueOrDefault(element) : null;
            var ahead = TakePoseWaitedAt(interrupted);
            var fromPoseShown = ahead == null ? play : play with { FromClasses = ahead };
            // The old pose comes off as the interrupted play is left to run on, or with the cancel, and the pose this play
            // starts from goes on below.
            using var shows = new StyleSwapBatch(element, Context, play.FromShown);
            LetInterruptedRunOn(in play);
            var left = Drawn(_pendingEnters.GetValueOrDefault(element));
            var drawn = play.FromShown ? DrawnByRunning(element, fromPoseShown.FromClasses, toClasses, left ?? play.Shown) : null;
            var drawnBefore = drawn;
            var delay = SplitNativeDelay(play.DelaySec, play.AdditionalDelaySec, variantMode ? propertyOverrides : null,
                play.OrchestrationSec);
            var (staggerDelayMs, delayOffsetSec) = delay;
            var beside = DriveBesideEnter(in fromPoseShown, variantMode, delay, ref drawn, out var driven, out var unstyled);
            CancelPending(_pendingEnters, element);

            var neverStarts = NeverStarts(play.AdditionalDelaySec);
            StyleFromPoseAfresh(element, play.FromShown, fromClasses.Length > 0 || (variantMode && toClasses.Length > 0));

            // Step 1: set duration / easing as inline styles, then show the from-state. In variantMode the
            // element already carries the resting to-classes, so strip them first so they don't fight the from-state.
            var spec = new TweenSpec
            {
                DurationSec = durationSec, Easing = easing, DelaySec = play.DelaySec, DelayOffsetSec = delayOffsetSec,
                AllProperties = variantMode, PropertyOverrides = propertyOverrides, OrchestrationSec = play.OrchestrationSec,
                Repeat = play.Repeat, AtOnce = AtOnceOf(in play), Curve = play.BesideCurve?.Curve,
            };
            StopKeeping(element);
            var (durationList, delayList) = ApplyTransitionsFrom(element, drawn, spec, out var timing);
            var shownClasses = ahead ?? fromClasses;
            ReassertRunning(element);
            var moved = ShowEnterStart(in play, variantMode, shownClasses, interrupted?.Undoes,
                waits: staggerDelayMs > 0 || neverStarts);
            shows.Dispose();
            ReassertRunning(element);

            // Step 2: swap classes once ScheduleSwapOnceStyled lets it (fires the CSS transition).
            var pending = new PendingAnimation
            {
                FromClasses = shownClasses,
                ToClasses = toClasses,
                // A variant enter's to-classes ARE the persistent resting state the strip above just
                // removed — a cancel (an exit starting mid-enter, a teardown) must put them back, or the
                // element is left without its resting variant for whatever follows (a classic exit with no
                // variant from-classes to re-add them would play out on a stripped element).
                RestingClasses = play.RestingClasses,
                AtOnceWaits = play.WaitSec > 0f,
                Mounts = Mounting(in play),
                DurationList = durationList,
                DelayList = delayList,
                Timing = timing,
                AnimatingElement = element,
                OnSwap = play.OnSwap,
                SwapAhead = variantMode,
                ShowsFromClasses = true,
                OnComplete = onComplete,
                Spec = spec,
                Beside = beside,
            };
            // Seed the ring band at the from-value (0 = invisible) NOW (synchronously, before the deferred
            // swap) so there is no first-frame flash; the tick (started at the swap) then ramps it to follow
            // the caster's opacity. Released on completion / cancel.
            RingCoFadeCoordinator.BindRing(element, pending, 0f);
            _pendingEnters[element] = pending;
            KeepShownInTheWait(in play, pending);

            // Schedules the deferred swap (and its own completion timeout) on a STABLE host (PanelHostContent.TreeOf), not the
            // entering element itself — mirrors PlayExit's identical ScheduleOnHost: a keyed reorder can
            // transiently detach an already-attached element (RemoveFromHierarchy + re-Insert), and a one-shot
            // scheduled item's delay restarts in full on every re-attach — repeated reorders would keep
            // resetting the wait and could stall the enter forever (or, for a stagger claimed from an
            // ancestor's orchestration, drop the claimed delay's clear entirely). The element only needs to
            // stay attached for its OWN CSS transition to keep tweening — it does, a reorder moves it, never
            // removes it.
            var started = play;
            pending.PlanBeside = unstyled ? () => PlanBesideStyled(in fromPoseShown, pending, delay, drawnBefore) : null;
            var firstTickMs = play.FromShown || staggerDelayMs > 0 ? staggerDelayMs : StyleAnimateDriver.TickMs;
            void ScheduleOnHost()
            {
                // Superseded before it ever got to schedule (a cancel-before-attach removed this exact pending).
                if (!_pendingEnters.TryGetValue(element, out var cur) || !ReferenceEquals(cur, pending))
                {
                    return;
                }

                var panel = element.panel;
                if (panel == null)
                {
                    return;
                }
                var host = PanelHostContent.TreeOf(element)!;
                if (moved != null)
                {
                    pending.Hold = StyleTransitionHold.Begin(element, moved.Without(driven), Context);
                }

                pending.SwapSec = neverStarts ? double.PositiveInfinity
                    : StyleTransitionInterpolation.Now(element) + staggerDelayMs / 1000.0;
                if (neverStarts)
                {
                    return;
                }
                SetAtOnceBehindTheWait(started, pending, host, staggerDelayMs / 1000f);
                var startAction = new Action(() =>
                    RunEnterStartAction(pending, host, variantMode, onComplete));

                pending.ScheduledItem = ScheduleSwapOnceStyled(element, host, startAction, staggerDelayMs,
                    firstTickMs);
            }

            // A stable host only exists once the element is attached. Off-panel at call time is the COMMON
            // case here — a standalone Motion's mount enter plays inside CreateElement, before the element is
            // inserted into the tree — so defer scheduling until attach, exactly like PlayExit's own off-panel
            // branch below.
            if (element.panel != null)
            {
                ScheduleOnHost();
            }
            else
            {
                DeferUntilAttached(element, pending, ScheduleOnHost);
            }
        }

        // Shows the pose an enter waits for its swap at (shownClasses), and returns what one going on from what the element
        // shows moves, which is held until the swap as under an exit (PlayTransitionExit); null for any other.
        private StyleTransitionHold.Moved? ShowEnterStart(in VariantPlay play, bool variantMode, string[] shownClasses,
            (string[] From, string[] To)? undoes, bool waits)
        {
            var element = play.Element;
            using (new StyleSwapBatch(element, Context))
            {
                if (variantMode)
                {
                    TakeOff(element, play.ToClasses, shownClasses);
                }
                if (!ReferenceEquals(shownClasses, play.FromClasses))
                {
                    TakeOff(element, play.FromClasses, shownClasses);
                }
                StyleAnimationClassUtils.AddClasses(element, shownClasses, StyleLayerPriority.Animation, Context,
                    realiseInline: !variantMode);
                SetAtOnce(in play, shownClasses);
            }
            if (!play.FromShown || (!waits && ReferenceEquals(shownClasses, play.FromClasses)))
            {
                return null;
            }
            using (StyleThemeTokens.Use(Context, element))
            {
                return MovedByEnter(element, play.FromClasses, play.ToClasses, shownClasses, undoes);
            }
        }

        // What a play going on from what the element shows moves: between its poses, between the pose it waits at, an
        // interrupted play's perhaps (shownClasses), and its own, and between those of the exit whose cancel is taking the element
        // back (undoes).
        private StyleTransitionHold.Moved MovedByEnter(VisualElement element, string[] fromClasses, string[] toClasses,
            string[] shownClasses, (string[] From, string[] To)? undoes)
        {
            var resting = new List<string>(RestingClassesOf(element));
            var moved = StyleTransitionHold.Moved.Between(element, fromClasses, toClasses, resting);
            if (!ReferenceEquals(shownClasses, fromClasses))
            {
                moved.Add(StyleTransitionHold.Moved.Between(element, shownClasses, toClasses, resting));
            }
            if (undoes is { } undone)
            {
                var to = new List<string>(undone.To);
                to.AddRange(toClasses);
                moved.Add(StyleTransitionHold.Moved.Between(element, undone.From, to.ToArray(), resting));
            }
            return moved;
        }

        // ApplyTransitionStyles for a play that starts from what a driver drew, whose cancel has dropped it: that is put
        // back ahead of the timing and dropped again under it, so that the transitions start from there.
        private (List<TimeValue> durationList, List<TimeValue>? delayList) ApplyTransitionsFrom(VisualElement element,
            MotionDrawnValues? drawn, TweenSpec spec, out MotionTweenTiming.Play timing)
        {
            if (drawn == null)
            {
                return ApplyTransitionStyles(element, spec, out timing);
            }
            WriteDrawn(element, drawn);
            var lists = ApplyTransitionStyles(element, spec, out timing);
            DropDrawn(element, drawn);
            return lists;
        }

        // How an exit starts. fromClasses: what it applies ahead of its swap. A preset's from-class names the pose the
        // element is assumed to rest at, and Framer's exit starts from the value it has, so it is not applied: under
        // the transition it would move the element there for as long as the swap waits. startsFrom: what a driven
        // tween continues from in place of its from-pose.
        private (string[] fromClasses, MotionDrawnValues? startsFrom, InterruptedEnter? replaced) ReadExitStart(
            VisualElement element, StyleTransitionConfig config, bool variant)
        {
            var preset = !variant && MotionPresetClasses.Covers(config.ExitFromClasses);
            _interruptedEnters.Remove(element, out var replaced);
            return (preset ? Array.Empty<string>() : config.ExitFromClasses,
                replaced?.Shown ?? (preset ? OnScreen(element) : null), replaced);
        }

        // The values a driven exit continues from where no driver drew them, null before a style pass has given
        // the element any.
        private static MotionDrawnValues? OnScreen(VisualElement element)
        {
            if (StyleInitialized(element) != true)
            {
                return null;
            }
            var style = element.resolvedStyle;
            var translate = style.translate;
            var scale = style.scale.value;
            return new MotionDrawnValues
            {
                Opacity = (style.opacity, 0f),
                TranslateX = (translate.x, 0f),
                TranslateY = (translate.y, 0f),
                TranslateXUnit = LengthUnit.Pixel,
                TranslateYUnit = LengthUnit.Pixel,
                Scale = (scale.x, 0f),
                ScaleY = (scale.y, 0f),
                Rotate = (style.rotate.angle.ToDegrees(), 0f),
            };
        }

        // What a driven exit in place of an enter starts from. The plan reads a color or a length off the screen only
        // where a transition of it runs, which an enter ahead of its swap has not started and a PopLayout pin's width
        // and height end, so those are read here. The enter's cancel has put the resting translate back, so that is taken
        // from what was read ahead of it, in the units the exit moves it in (translate).
        private static MotionDrawnValues? ShownByEnter(in VariantPlay play, MotionSlotContext? context,
            (LengthUnit? X, LengthUnit? Y) translate, IEnumerable<ArbitraryProperty>? colors,
            IEnumerable<(ArbitraryProperty Property, LengthUnit Unit)>? lengths)
        {
            var shown = play.Shown;
            if (shown == null || context == null)
            {
                return shown;
            }
            if (!play.Replaced!.Driven)
            {
                In(ArbitraryProperty.TranslateX, translate.X, ref shown.TranslateX, ref shown.TranslateXUnit);
                In(ArbitraryProperty.TranslateY, translate.Y, ref shown.TranslateY, ref shown.TranslateYUnit);
            }
            // A driven enter's own, where it drew any.
            if (shown.Colors == null)
            {
                foreach (var property in colors ?? Array.Empty<ArbitraryProperty>())
                {
                    if (context.TryReadShown(property, LengthUnit.Pixel, out var color))
                    {
                        (shown.Colors ??= new()).Add((property, color.Color));
                    }
                }
            }
            if (shown.Lengths == null)
            {
                foreach (var (property, unit) in lengths ?? Array.Empty<(ArbitraryProperty, LengthUnit)>())
                {
                    if (context.TryReadShown(property, unit, out var length))
                    {
                        (shown.Lengths ??= new()).Add((property, unit, length.Value, 0f));
                    }
                }
            }
            return shown;

            void In(ArbitraryProperty axis, LengthUnit? unit, ref (float Value, float Velocity)? value, ref LengthUnit valueUnit)
            {
                if (unit is { } wanted && value is { } read && context.TryInUnit(axis, read.Value, valueUnit, wanted, out var length))
                {
                    (value, valueUnit) = ((length, 0f), wanted);
                }
            }
        }

        // Not readonly: a delegate that throws is dropped, as RunningStyleAnimations drops one.
        private static Func<VisualElement, bool>? s_styleInitialized =
            EngineMember.ElementStyleInitialized.ResolveGetter<Func<VisualElement, bool>>();

        private static readonly Action<VisualElement, bool>? s_setStyleInitialized =
            EngineMember.ElementStyleInitialized.ResolveProperty()?.SetMethod is { } setter
                ? (Action<VisualElement, bool>)Delegate.CreateDelegate(typeof(Action<VisualElement, bool>), setter)
                : null;

        // Has the next style pass take the element for one already styled, whose transitions it leaves running.
        internal static void MarkStyled(VisualElement element) => s_setStyleInitialized?.Invoke(element, true);

        private const string RestyleClass = "velvet-restyle";

        // Has the next style pass give the element the from-pose as a first style, which starts no transition, the
        // way CSS applies a from-class before the transition is on. It is left alone while a transition runs on it:
        // that one goes on from the value it has reached, and where fromShown says the element goes on from what it
        // shows, which may be short of its from-pose.
        private static void StyleFromPoseAfresh(VisualElement element, bool fromShown, bool changesClasses)
        {
            if (fromShown || !changesClasses || !StylesAfresh(element))
            {
                return;
            }
            s_setStyleInitialized!(element, false);
            // Marks the element for that pass where the from-classes are ones it already carries.
            element.AddToClassList(RestyleClass);
            element.RemoveFromClassList(RestyleClass);
        }

        // Whether StyleFromPoseAfresh can: the element has had its first style and runs no transition.
        private static bool StylesAfresh(VisualElement element)
            => StyleInitialized(element) == true && RunningStyleAnimations.Any(element) == false && s_setStyleInitialized != null;

        // Whether the next style pass takes the element for one already styled, which MarkStyled and StyleFromPoseAfresh
        // set as well as a pass; null where the engine does not say.
        internal static bool? StyleInitialized(VisualElement element)
        {
            if (s_styleInitialized is not { } read)
            {
                return null;
            }
            try
            {
                return read(element);
            }
            catch (Exception)
            {
                // MUTANT_SURVIVES(unreachable): the getter reads a flag of the element, which throws for no element the suite plays an enter on.
                s_styleInitialized = null;
                return null;
            }
        }

        // The swap waits for a style pass that has resolved the from-pose: on an element not yet styled, a swap ahead
        // of that pass gives it its first style at the to-pose, which starts no transition
        // (MotionEnterStartFrameTests). An element unstyled when the wait begins, never styled or restyled by
        // StyleFromPoseAfresh, already carries the from-pose, so the first pass that styles it resolves that pose,
        // and once delayMs has passed the swap runs at the first scheduler update that finds it styled. A panel that
        // updates its scheduler without styling it has its styles applied here, StyleAnimateDriver.TickMs past
        // delayMs, ahead of the swap. An element
        // styled already, or one whose flag cannot be read, swaps once unwitnessedMs has passed.
        private static IVisualElementScheduledItem ScheduleSwapOnceStyled(VisualElement element, VisualElement host,
            Action swap, long delayMs, long unwitnessedMs)
        {
            var unstyledAtStart = StyleInitialized(element) == false;
            var waitedMs = 0L;
            IVisualElementScheduledItem? polling = null;
            polling = host.schedule.Execute((TimerState ts) =>
            {
                waitedMs += ts.deltaTime;
                var due = unstyledAtStart
                    ? waitedMs >= delayMs && (StyleInitialized(element) == true
                        || waitedMs >= delayMs + StyleAnimateDriver.TickMs)
                    : waitedMs >= unwitnessedMs;
                if (!due)
                {
                    return;
                }
                polling!.Pause();
                if (StyleInitialized(element) == false)
                {
                    FiberLayoutReflow.TryApplyStyles(element.panel);
                }
                swap();
            }).Every(0);
            // MUTANT_SURVIVES(equivalent): the due test alone decides the swap; this only skips polling through the delay.
            polling.ExecuteLater(Math.Min(delayMs, unwitnessedMs));
            return polling;
        }

        // The deferred-swap body PlayEnterInternal's ScheduleOnHost runs once attached (after the stagger delay, or
        // once ScheduleSwapOnceStyled lets it): swaps the from/to classes (firing the CSS transition), starts the
        // shadow co-fade tick, then schedules the completion timeout.
        private void RunEnterStartAction(PendingAnimation pending, VisualElement host, bool variantMode,
            Action? onComplete)
        {
            // Every value this needs beyond the host and the two completion knobs was recorded on the pending
            // when the play was registered, so it is read back rather than threaded through the closure.
            var element = pending.AnimatingElement!;
            var toClasses = pending.ToClasses!;
            // MUTANT_SURVIVES(equivalent): every site that replaces or removes an entry pauses its scheduled swap first.
            if (!_pendingEnters.TryGetValue(element, out var current) || !ReferenceEquals(current, pending))
            {
                return;
            }

            pending.PlanBeside?.Invoke();
            pending.SwapAhead = false;
            pending.ShowsFromClasses = false;
            PutTimingBack(pending);
            using (new StyleSwapBatch(element, Context))
            {
                var seen = MotionShownToEnd.On(element);
                TakeWholeTime(element, pending);
                LetGoOfValues(element, pending);
                // What drives a spring's or a bezier's other values has it too, unless planned before the sheets were known.
                if (pending.Spec!.Value.Curve == null || !DrivenByRunningPlay(element, ArbitraryProperty.Display))
                {
                    KeepShownBeside(element, toClasses, seen, pending.Spec!.Value);
                }
                TakeOff(element, pending.FromClasses, toClasses);
                StyleAnimationClassUtils.AddClasses(element, toClasses, StyleLayerPriority.Animation, Context,
                    realiseInline: !variantMode);
                pending.Hold?.EndAtSwap(host);
                RunOnSwap(pending);
            }
            ReassertRunning(element);
            // The CSS opacity transition is now firing — start sampling the caster's opacity each frame so its
            // ring band fades in lockstep with it.
            RingCoFadeCoordinator.StartRingCoFadeTick(pending);
            if (pending.Beside is { } beside) StartBeside(element, beside);

            // Step 3: after the duration, restore the element's transition timing. Classic enter also removes the
            // transient to-classes; variantMode KEEPS them (they are the persistent resting variant). Sized from the
            // SLOWEST animating property (SlowestPropertyTimeoutMs) rather than just the top-level
            // durationSec/delaySec: PropertyOverrides can give one property a longer duration than the
            // top-level value, and completing on the top-level timing alone would restore the element's own
            // transition-duration (snapping the still-mid-tween slower property to its resting value) before
            // it actually finishes.
            var durationMs = (long)SlowestPropertyTimeoutMs(pending.DurationList, pending.DelayList)
                + AnimationGraceMs;
            IVisualElementScheduledItem? timeout = null;
            timeout = host.schedule.Execute(() =>
            {
                if (WaitsForBeside(pending, timeout!)) return;
                if (_pendingEnters.Remove(element, out var completed))
                {
                    if (!variantMode)
                    {
                        StyleAnimationClassUtils.RemoveClasses(element, toClasses, ctx: Context);
                    }
                    else
                    {
                        StyleAnimationClassUtils.Rest(element, toClasses, Context);
                    }
                    // Target is opaque now — stop the co-fade and release the band's inline opacity.
                    RingCoFadeCoordinator.EndRingCoFade(completed);
                    RestoreTransitionStyles(element, completed.Timing);
                    _listPool.ReturnDurationList(completed.DurationList);
                    _listPool.ReturnDelayList(completed.DelayList);
                    if (completed.Beside is { } landed) EndRunning(element, landed);
                    onComplete?.Invoke();
                }
            });
            timeout.ExecuteLater(durationMs);
            pending.TimeoutItem = timeout;
        }

        // The deferred class swap (ExitFromClass -> ExitToClass) is what fires the CSS transition; onComplete
        // runs after the duration (the caller removes the element).
        // restoreFromOnCancel: when true, the exit's FromClasses are the persistent resting state (a variant
        // exit's variants[animate]); cancelling the exit (the key is re-added mid-exit) re-applies them so the
        // element returns to its resting variant instead of being left without it. Default false (preset exits,
        // whose FromClasses are transient).
        // additionalDelaySec: extra delay before the exit transition fires, on top of config.DelaySec. Used for
        // exit staggering (each removed child delayed by stagger × its index), mirroring the enter stagger.
        // onSwap: as PlayVariantEnter's. landInline: writes the inline values the swap of the enter it replaces still owed, or
        // with false puts back the ones they stand in for, for an exit that is not on UI Toolkit's transition: its plan reads
        // them, and the element shows them on the timing kept for that enter.
        public void PlayExit(VisualElement? element, StyleTransitionConfig? config, Action? onComplete,
            // MUTANT_SURVIVES(unreachable): every PlayExit call outside the test assemblies passes the flag.
            // Only a test's call reads this default, and none of those reads what a cancel restores.
            bool restoreFromOnCancel = false, float additionalDelaySec = 0f, Action? onSwap = null, float waitSec = 0f,
            Action<bool>? landInline = null)
        {
            if (element == null || config == null)
            {
                landInline?.Invoke(true);
                onComplete?.Invoke();
                return;
            }

            TakeScopedForExit(element, config.ExitToClasses);
            _exitPoses[element] = config.ExitToClasses;
            var (fromClasses, startsFrom, replaced) = ReadExitStart(element, config, restoreFromOnCancel);
            var play = new VariantPlay
            {
                Element = element,
                FromClasses = config.ExitFromClasses,
                ToClasses = config.ExitToClasses,
                RestingClasses = restoreFromOnCancel ? config.ExitFromClasses : null,
                OnComplete = onComplete,
                OnSwap = onSwap,
                DelaySec = config.DelaySec,
                OrchestrationSec = additionalDelaySec,
                WaitSec = waitSec,
                IsExit = true,
                Repeat = config.PlayedRepeat,
                PropertyOverrides = VariantOverrides(config, restoreFromOnCancel),
                Easing = ExitEasingOf(config),
                DurationSec = config.DurationSec,
                PerValueDefaults = config.PerValueDefaults,
                // Read for what a driver moves: UI Toolkit's transition goes on from what the element shows.
                Shown = startsFrom,
                Replaced = replaced,
                Seen = replaced?.Seen ?? MotionShownToEnd.On(element),
                AppliedAhead = fromClasses,
                LandInline = landInline,
            };

            TimeWaitingPaint(in play);
            if (ExitBeside(in play, config) is { } carried)
            {
                ReleaseHeld(element);
                CancelExit(element);
                PlayTransitionExit(in carried);
                // On the exit's transitions, as the reconciler lands them behind a Tween exit.
                landInline?.Invoke(true);
                return;
            }

            // A spring landing at once takes the zero-duration path below.
            if (config.Type == TransitionType.Spring && !config.LandsAtOnceAfter(play.AdditionalDelaySec))
            {
                // Deferred to attach when off-panel: a presence exit can start while its subtree is transiently
                // detached by a keyed reorder (see the tween exit's own ScheduleOnHost below) and this exit must
                // still eventually complete so the reconciler's ghost-removal re-render fires.
                StartSpringExit(in play, config);
                return;
            }

            // One that lands at once lands its pose as a Bezier of no duration does.
            if (config.Type == TransitionType.Bezier || (config.IsInstant && LandsAtOnce(config, play.AdditionalDelaySec)
                && play.FromClasses.Length + play.ToClasses.Length > 0))
            {
                StartBezierExit(in play, config);
                return;
            }

            if (RunsDriven(in play, config.DurationSec))
            {
                // Per-property overrides reach the variant exit alone, as below.
                StartDrivenTween(in play, config.DurationSec, config.ExitEasing ?? config.Easing,
                    restoreFromOnCancel ? config.PropertyOverrides : null, removesToClasses: false);
                return;
            }

            landInline?.Invoke(true);
            // As PlayEnterInternal's.
            ReleaseHeld(element);
            // StyleTransitionConfig.None (DurationSec=0): complete immediately (no warning).
            if (!ValidateDuration(config.DurationSec, onComplete))
            {
                return;
            }
            // Cancel any existing exit animation.
            CancelExit(element);
            PlayTransitionExit(in play);
        }

        // An exit UI Toolkit's own transition plays.
        private void PlayTransitionExit(in VariantPlay play)
        {
            var element = play.Element;
            var onComplete = play.OnComplete;
            var variant = play.RestingClasses != null;

            // Step 1: set duration / easing as inline styles, then show the pose the exit starts from. A variant exit
            // swaps variant utility classes, so it needs transition-property: all to tween — the same condition that
            // gates reading PropertyOverrides (a preset exit's own USS-declared transition-property is untouched).
            var neverStarts = NeverStarts(play.AdditionalDelaySec);
            var delay = SplitNativeDelay(play.DelaySec, play.AdditionalDelaySec, play.PropertyOverrides, play.OrchestrationSec);
            var (staggerDelayMs, delayOffsetSec) = delay;
            var spec = new TweenSpec
            {
                DurationSec = play.DurationSec, Easing = play.Easing, DelaySec = play.DelaySec,
                DelayOffsetSec = delayOffsetSec, AllProperties = variant,
                PropertyOverrides = play.PropertyOverrides,
                OrchestrationSec = play.OrchestrationSec,
                Repeat = play.Repeat,
                AtOnce = AtOnceOf(in play),
                Curve = play.BesideCurve?.Curve,
            };
            StopKeeping(element);
            // What the exit moves is held where the enter left it until the swap, and the rest of the enter runs on.
            var moved = MovedFromEnter(in play);
            spec = WithWaiting(in play, moved, spec);
            var runsOn = _runningOn.ContainsKey(element);
            if (play.BesideCurve != null) LandInline(in play, lands: true);
            var beside = DriveBeside(in play, moved, delay, null, out var driven, out _);
            if (play.BesideCurve != null) LandInline(in play, lands: false);
            var drawn = play.Replaced?.Drawn;
            if (beside != null || (moved != null && runsOn))
            {
                drawn = (drawn ?? new MotionDrawnValues()).Only(
                    StyleTransitionHold.Moved.Except(runsOn ? moved?.Longhands : null, driven));
            }
            var (durationList, delayList) = ApplyTransitionsFrom(element, drawn, spec, out var timing);
            // The transitions leave what runs on to it before a class writes one of its slots, and it draws over that after.
            ReassertRunning(element);
            var fromClasses = ShowExitStart(in play, moved, out var withheld);
            SetAtOnce(in play, fromClasses);
            ReassertRunning(element);

            // Step 2: swap classes once ScheduleSwapOnceStyled lets it.
            var pending = new PendingAnimation
            {
                FromClasses = fromClasses,
                ShowsFromClasses = true,
                ToClasses = play.ToClasses,
                RestingClasses = play.RestingClasses,
                AtOnceWaits = play.WaitSec > 0f,
                DurationList = durationList,
                DelayList = delayList,
                Timing = timing,
                AnimatingElement = element,
                OnSwap = play.OnSwap,
                WithheldClasses = withheld.Classes,
                HeldValues = withheld.Values,
                Beside = beside,
                Spec = spec,
                OwnEntries = 1 + (play.PropertyOverrides?.Count ?? 0),
            };
            // Seed the ring band at the from-value; the tick (started at the swap) then ramps it down to follow the
            // caster's fading opacity. Released on completion / cancel.
            RingCoFadeCoordinator.BindRing(element, pending, RingStartOf(in play));
            _pendingExits[element] = pending;
            HoldValuesAfterThePass(element, pending);
            KeepShownInTheWait(in play, pending);
            var started = play;

            // Schedule the exit's frame callbacks on a STABLE host (PanelHostContent.TreeOf), not on the exiting
            // element itself. An element-bound scheduled item pauses while its element is off the panel and
            // its delay RESTARTS in full on re-attach, and a reconcile reorder briefly detaches a
            // still-exiting ghost (RemoveFromHierarchy + re-Insert) to move it — repeated moves would keep
            // restarting the startAction/timeout, stall the exit, and leak the
            // ghost (it never completes, so the diff never removes it). A reorder never detaches that host; the exiting child only needs to stay
            // attached for its CSS opacity tween (it does — a committed ghost stays in the DOM). Exit
            // completion is driven from a global frame loop rather than a per-node timer.
            void ScheduleOnHost()
            {
                // Schedule only if this exact exit is still the live one. A deferred (off-panel) exit can be
                // cancelled or superseded by a newer PlayExit before the element attaches; the stale attach
                // callback must not then schedule on top of the replacement.
                if (!_pendingExits.TryGetValue(element, out var cur) || !ReferenceEquals(cur, pending))
                {
                    return;
                }

                var panel = element.panel;
                if (panel == null)
                {
                    return;
                }
                if (moved != null)
                {
                    pending.Hold = StyleTransitionHold.Begin(element, moved.Without(driven), Context);
                }
                if (neverStarts)
                {
                    return;
                }
                var host = PanelHostContent.TreeOf(element)!;
                SetAtOnceBehindTheWait(started, pending, host, staggerDelayMs / 1000f);
                var startAction = new Action(() => RunExitStartAction(pending, host, onComplete));

                // Delayed by the stagger offset, so each removed child fades on its turn.
                pending.ScheduledItem = ScheduleSwapOnceStyled(element, host, startAction, staggerDelayMs,
                    staggerDelayMs);
            }

            // A stable host only exists once the element is attached. If it is off-panel at exit start (the
            // presence boundary reconciled while its subtree was temporarily detached), defer scheduling until
            // the element attaches — scheduling on the still-detached element here would put the exit's
            // one-shot callbacks on a host whose delay restarts in full the next time the element moves,
            // stalling the exit and leaking the ghost (the very failure the stable-host scheduling exists to
            // prevent).
            if (element.panel != null)
            {
                ScheduleOnHost();
            }
            else
            {
                DeferUntilAttached(element, pending, ScheduleOnHost);
            }
        }

        // The exit sibling of RunEnterStartAction: the deferred-swap body PlayExit's ScheduleOnHost runs once
        // attached — swaps the from/to classes (firing the CSS transition), starts the shadow co-fade tick, then
        // schedules the completion timeout. No variantMode parameter: unlike an enter, an exit never keeps its
        // to-classes on completion (the caller removes the element).
        private void RunExitStartAction(PendingAnimation pending, VisualElement host, Action? onComplete)
        {
            var element = pending.AnimatingElement!;
            // MUTANT_SURVIVES(equivalent): every site that replaces or removes an entry pauses its scheduled swap first.
            if (!_pendingExits.TryGetValue(element, out var current) || !ReferenceEquals(current, pending))
            {
                return;
            }

            pending.ShowsFromClasses = false;
            PutTimingBack(pending);
            TakeWholeTime(element, pending);
            LandPose(element, pending, host, StyleLayerPriority.Exit, realiseInline: pending.RestingClasses == null);
            // The CSS opacity fade-out is now firing — sample the caster's opacity each frame on the
            // stable host so its ring band fades out in lockstep (and keeps ticking through any
            // reconcile-reorder detach of the exiting ghost, which is why the host is not the ghost).
            RingCoFadeCoordinator.StartRingCoFadeTick(pending);
            if (pending.Beside is { } beside) StartBeside(element, beside);

            // Step 3: invoke onComplete after the duration. Sized from the SLOWEST animating property
            // (SlowestPropertyTimeoutMs) rather than just the top-level DurationSec/DelaySec: a variant
            // exit's PropertyOverrides can give one property a longer duration than the top-level value,
            // and completing on the top-level timing alone would drop the ghost — removing its element —
            // while that slower property is still mid-tween.
            var durationMs = (long)SlowestPropertyTimeoutMs(pending.DurationList, pending.DelayList,
                pending.OwnEntries)
                + AnimationGraceMs;
            IVisualElementScheduledItem? timeout = null;
            timeout = host.schedule.Execute(() =>
            {
                if (WaitsForBeside(pending, timeout!)) return;
                if (_pendingExits.Remove(element, out var completed))
                {
                    RingCoFadeCoordinator.EndRingCoFade(completed);
                    // A completed exit's element can outlive its drop (a re-entry preempting the drop
                    // render), so the exit's timing must not stay on it for later class changes to tween by.
                    RestoreTransitionStyles(element, completed.Timing);
                    _listPool.ReturnDurationList(completed.DurationList);
                    _listPool.ReturnDelayList(completed.DelayList);
                    if (completed.Beside is { } landed) EndRunning(element, landed);
                    onComplete?.Invoke();
                }
            });
            timeout.ExecuteLater(durationMs);
            pending.TimeoutItem = timeout;
        }

        private void LandPose(VisualElement element, PendingAnimation pending, VisualElement? host, long priority,
            bool realiseInline, (WaitingTiming Filter, WaitingTiming Backdrop)? starts = null)
        {
            using (new StyleSwapBatch(element, Context, starts: starts))
            {
                TakeOff(element, pending.FromClasses, pending.ToClasses!);
                PutBackWithheld(element, pending);
                var variantExit = priority == StyleLayerPriority.Exit && pending.RestingClasses != null;
                AddPose(element, pending.ToClasses!, priority, realiseInline, variantExit);
                LetGoOfValues(element, pending);
                pending.Hold?.EndAtSwap(host);
                RunOnSwap(pending);
            }
            ReassertRunning(element);
        }

        // variantExit: an exit to a pose of the Motion's own, whose inline values PlanInlineExit writes at the pose's rank,
        // beneath a gesture state's. They show at the exit's, but for what the exit's pin decides.
        private void AddPose(VisualElement element, string[] classes, long priority, bool realiseInline, bool variantExit)
        {
            if (!variantExit)
            {
                StyleAnimationClassUtils.AddClasses(element, classes, priority, Context, realiseInline: realiseInline);
                return;
            }
            string[] left;
            using (StyleThemeTokens.Use(Context, element)) left = PresencePopLayoutPin.LeftOf(element, classes);
            if (left.Length < classes.Length)
            {
                StyleAnimationClassUtils.AddClasses(element, Array.FindAll(classes, cls => Array.IndexOf(left, cls) < 0),
                    priority, Context);
            }
            StyleAnimationClassUtils.AddClasses(element, left, priority, Context, realiseInline: true);
        }

        // Has UI Toolkit run what the pose about to land moves for the play's own duration, back to where a running
        // transition started too.
        private void TakeWholeTime(VisualElement element, PendingAnimation pending)
        {
            if (pending.Spec == null) return;
            using (StyleThemeTokens.Use(Context, element))
            {
                StyleTransitionHold.EndReversals(element, StyleTransitionHold.Moved.Between(element, pending.FromClasses!,
                    pending.ToClasses!, RestingClassesOf(element)), Context);
            }
        }

        // What an exit in place of an unfinished enter moves, null for any other exit.
        private StyleTransitionHold.Moved? MovedFromEnter(in VariantPlay play)
        {
            if (play.Replaced == null)
            {
                return null;
            }
            StyleTransitionHold.Moved moved;
            // What a class of the theme's writes is known only in the theme's scope.
            using (StyleThemeTokens.Use(Context, play.Element))
            {
                moved = StyleTransitionHold.Moved.Replacing(play.Element, play.FromClasses, play.ToClasses,
                    RestingClassesOf(play.Element),
                    PinOf(play.Element) != null ? PresencePopLayoutPin.Longhands : StyleLonghandSet.Empty);
            }
            moved.Take(MotionShownToEnd.TakenAway(play.Element, play.ToClasses));
            moved.Axes = Read(in play, moved.Axes);
            return moved;
        }

        // Those of axes whose end a driver reads: another goes with the whole value, on whatever moves that.
        private MotionLoneAxes Read(in VariantPlay play, MotionLoneAxes axes)
        {
            var (translate, scale) = (axes.Translate, axes.Scale);
            return new MotionLoneAxes(
                translate != null && ReadsEnd(in play, StyleLonghand.Translate, translate.Value) ? translate : null,
                scale != null && ReadsEnd(in play, StyleLonghand.Scale, ArbitraryProperty.Scale) ? scale : null);
        }

        // MovedFromEnter for one going on from what the element shows of another, null for any other enter.
        private StyleTransitionHold.Moved? MovedFromInterrupted(in VariantPlay play)
        {
            if (play.Interrupted == null)
            {
                return null;
            }
            StyleTransitionHold.Moved moved;
            using (StyleThemeTokens.Use(Context, play.Element))
            {
                moved = MovedByEnter(play.Element, play.FromClasses, play.ToClasses, play.FromClasses, undoes: null);
            }
            moved.Axes = Read(in play, moved.Axes);
            return moved;
        }

        // The axes a driven play leaves the others of to what runs on: of an exit, moved's.
        private MotionLoneAxes LoneAxes(in VariantPlay play, StyleTransitionHold.Moved? moved)
        {
            if (moved != null)
            {
                return moved.Axes;
            }
            if (MovedFromInterrupted(in play) is not { } own)
            {
                return default;
            }
            var axes = BesideOtherAxes(in play, own.Axes);
            RunOtherAxesOn(in play, axes);
            return axes;
        }

        // Whether a driver can take longhand to where the exit leaves it: a class no parser reads a number from is on UI
        // Toolkit's transition, or lands.
        private bool ReadsEnd(in VariantPlay play, StyleLonghand longhand, ArbitraryProperty slot)
        {
            var (element, fromClasses) = (play.Element, play.FromClasses);
            var after = new List<string>(RestingClassesOf(element));
            after.RemoveAll(cls => Array.IndexOf(fromClasses, cls) >= 0);
            after.AddRange(play.ToClasses);
            var name = StyleUtilityProperties.UssName(longhand);
            after.RemoveAll(cls => StyleSheetClassRules.TransformOf(element, cls, name) != null);
            if (StyleTransitionHold.Moved.AnyRuleWrites(element, after, StyleLonghandSet.Of(longhand)))
            {
                return false;
            }
            var (planFrom, planTo) = (MotionPresetClasses.Expand(fromClasses), MotionPresetClasses.Expand(play.ToClasses));
            return MotionSpringClassParser.ReadsEnd(planFrom, planTo, slot, ReadPlanContext(in play, planFrom, planTo).Slots);
        }

        // Whether the skew an enter running on draws ends with a play in its place, which moves the scale or the rotation
        // composed with it where ReadsEnd cannot follow. moves: what the play moves.
        private bool EndsSkew(in VariantPlay play, StyleLonghandSet moves)
            => RunningOn(play.Element).Any(static on => State(on)!.DrawsSkew)
                && !StyleSkewClass.HasSkewClass(play.FromClasses) && !StyleSkewClass.HasSkewClass(play.ToClasses)
                && ((moves.Contains(StyleLonghand.Scale) && !ReadsEnd(in play, StyleLonghand.Scale, ArbitraryProperty.Scale))
                    || (moves.Contains(StyleLonghand.Rotate) && !ReadsEnd(in play, StyleLonghand.Rotate, ArbitraryProperty.Rotate)));

        // MovedFromEnter for a driven exit, which takes that from the plays running on ahead of reading the slots.
        private StyleTransitionHold.Moved? TakeMoved(in VariantPlay play)
        {
            var moved = MovedFromEnter(in play);
            if (moved != null)
            {
                var endsSkew = EndsSkew(in play, moved.Longhands);
                RunOtherAxesOn(in play, moved.Axes);
                GiveUp(play.Element, moved.Longhands, endsSkew, endsSkew, moved.Axes);
            }
            return moved;
        }

        // A driven play that starts later shows the pose it leaves until it does, a value no channel drives among it; an
        // exit planned in its element's style pass lands its own at once.
        private static bool SwapsAtStart(in VariantPlay play, float startDelaySec, bool waits, bool follows)
        {
            if (follows)
            {
                StyleFromPoseAfresh(play.Element, play.FromShown || play.IsExit, changesClasses: true);
                return true;
            }
            return startDelaySec > 0f && (!play.IsExit || (!waits && play.Element.panel != null));
        }

        // play, from the pose the element shows where the one it interrupts has not swapped.
        private VariantPlay FromPoseShown(in VariantPlay play)
        {
            var waiting = play.FromShown ? _pendingEnters.GetValueOrDefault(play.Element) : null;
            return TakePoseWaitedAt(waiting) is { } shown ? play with { FromClasses = shown } : play;
        }

        // The pose a play that has not swapped waits at, null for any other. The one it was heading for, which its cancel
        // would put on as the resting one, has not been shown, so that is dropped.
        private static string[]? TakePoseWaitedAt(PendingAnimation? waiting)
        {
            if (waiting is not ({ SwapAhead: true } or { SwapsAtStart: true }))
            {
                return null;
            }
            waiting.RestingClasses = null;
            return waiting.FromClasses;
        }

        // Takes off the pose a driven enter still waits at, for the one that interrupts it to be planned over the classes
        // the element rests with and then to wait at that pose in its place; null where there is none to wait at.
        private string[]? TakeWaitedPose(in VariantPlay play)
        {
            if (play.IsExit || _pendingEnters.GetValueOrDefault(play.Element) is not { SwapsAtStart: true } waiting)
            {
                return null;
            }
            waiting.SwapsAtStart = false;
            Strip(play.Element, waiting.FromClasses, play.ToClasses, kept: play.ToClasses);
            return play.FromShown ? waiting.FromClasses : null;
        }

        // Shows what a driven play starts from, or lands its pose where it does not wait (swapsAtStart). ahead:
        // TakeWaitedPose's. Returns the classes the swap takes off.
        private string[] ShowDrivenStart(in VariantPlay play, StyleTransitionHold.Moved? moved, string[]? ahead,
            bool swapsAtStart, bool plays, out (string[]? Classes, HeldPose? Values) withheld)
        {
            withheld = default;
            if (!swapsAtStart)
            {
                return LandDriven(in play, moved, plays);
            }
            if (play.IsExit)
            {
                var held = ShowExitStart(in play, moved, out withheld);
                SetAtOnce(in play, held);
                return held;
            }
            var shown = ahead ?? play.FromClasses;
            using (new StyleSwapBatch(play.Element, Context))
            {
                TakeOff(play.Element, play.ToClasses, shown);
                TakeOff(play.Element, play.FromClasses, shown);
                StyleAnimationClassUtils.AddClasses(play.Element, shown, StyleLayerPriority.Animation, Context);
                SetAtOnce(in play, shown);
            }
            return shown;
        }

        private List<StylePropertyName>? AtOnceOf(in VariantPlay play)
        {
            if (play.RestingClasses == null)
            {
                return null;
            }
            using var themeScope = StyleThemeTokens.Use(Context, play.Element);
            return MotionAtOnce.Names(play.Element, play.FromClasses, play.ToClasses);
        }

        // Has a play that a BeforeChildren or AfterChildren wait holds back set what it does at once as that ends, ahead of
        // its own delay, which runs until startSec.
        private void SetAtOnceBehindTheWait(VariantPlay play, PendingAnimation pending, VisualElement host, float startSec)
        {
            if (pending.Mounts && pending.ShowsFromClasses) SetAtOnce(in play, pending.FromClasses!);
            if (play.WaitSec <= 0f || startSec <= play.WaitSec)
            {
                return;
            }
            void Set()
            {
                (pending.SetWaited, pending.AtOnceWaits) = (null, false);
                if (pending.ShowsFromClasses) SetAtOnce(play with { WaitSec = 0f }, pending.FromClasses!);
            }
            if (pending.Playback != null)
            {
                (pending.SetWaited, pending.WaitedAtSec) = (Set, play.WaitSec - startSec);
                return;
            }
            pending.WaitedItem = ScheduleDelayedStart(host, play.WaitSec, _ => Set());
        }

        private static bool Mounting(in VariantPlay play) => !play.IsExit && play.Element.panel == null;

        // The elements whose play shows a pose.
        internal IEnumerable<VisualElement> ElementsInPlay => _pendingExits.Keys.Concat(_pendingEnters.Keys).Union(_held.Keys);

        // The poses of a Motion's own a play takes element between, and whether it still shows the first; null where none does.
        internal (string[] From, string[] To, bool ShowsFrom, bool IsExit)? PosesOf(VisualElement element)
            => InPlay(element) is { RestingClasses: not null } pending
                ? (pending.FromClasses!, pending.ToClasses!, pending.ShowsFromClasses, _pendingExits.ContainsKey(element))
                : null;

        // Whether element's exit holds, until it starts, a value of the unfinished play it took the place of.
        internal bool ExitHoldsAnUnfinishedPlay(VisualElement element)
            => _pendingExits.GetValueOrDefault(element) is { } exit
                && (exit.Hold != null || exit.HeldValues != null || exit.StartsPartWay);

        private PendingAnimation? InPlay(VisualElement element)
            => (_pendingExits.GetValueOrDefault(element) ?? _pendingEnters.GetValueOrDefault(element) ?? _held.GetValueOrDefault(element))
                is { FromClasses: not null, ToClasses: not null } pending ? pending : null;

        // Has a play yet to swap write another inline pose then (FiberNodePatcher.FollowTheme).
        internal void SwapWith(VisualElement element, Action? onSwap) => InPlay(element)!.OnSwap = onSwap;

        // Brings the pose a play shows on element from the scope before to the one the mount reads now, around rewrite, which
        // does so for the element's own class list. What a driver moves keeps the ends it started with.
        internal void FollowTheme(VisualElement element, StyleThemeTokens.Scope before, Action rewrite)
        {
            if (InPlay(element) is not { } pending)
            {
                rewrite();
                return;
            }
            var now = Context!.Host.Styling.ThemeScope!;
            var (shown, other) = PoseShown(element, pending);
            string[] shownBefore;
            bool Moved(string cls) => !StyleThemeClass.SameAcross(new[] { cls }, new[] { cls }, before, now);
            string[] Rewritten(string[] classes, string[] over)
                => Array.FindAll(classes, cls => Array.IndexOf(over, cls) < 0 || Moved(cls));
            // The element's own and those it rests at show what they mean now with the pose.
            var resting = Array.FindAll(RestingClassesOf(element).ToArray(), Moved);
            StyleLonghandSet changes;
            using (StyleThemeTokens.Under(before, Context, element))
            {
                shownBefore = PoseShown(element, pending).Shown;
                changes = StyleTransitionHold.Moved.WrittenBy(element, resting.Concat(Rewritten(shownBefore, shown)));
            }
            changes = changes.Union(StyleTransitionHold.Moved.WrittenBy(element, resting.Concat(Rewritten(shown, shownBefore))));
            var variant = pending.RestingClasses != null;
            using var batch = new StyleSwapBatch(element, Context);
            ShowAtOnce(element, pending, changes);
            StyleThemeTokens.Swap(before, Context, element, on =>
            {
                if (!on)
                {
                    StyleAnimationClassUtils.RemoveClasses(element, Rewritten(shownBefore, shown), ctx: Context);
                    return;
                }
                rewrite();
                if (variant)
                {
                    TakeOff(element, Array.FindAll(other, cls => Array.IndexOf(shown, cls) < 0 && Moved(cls)), shown);
                }
                var exits = _pendingExits.ContainsKey(element);
                AddPose(element, Rewritten(shown, shownBefore), StyleLayerPriority.PlayOf(exits), realiseInline: !variant,
                    variantExit: variant && exits && !pending.ShowsFromClasses);
            });
            pending.HeldValues?.Write(element);
            DrawOver(element, pending);
            ReassertRunning(element);
        }

        // The classes of the pose a play shows, with what it has set at once (SetAtOnce), and those of its other one.
        private static (string[] Shown, string[] Other) PoseShown(VisualElement element, PendingAnimation pending)
        {
            var (from, to) = (StyleThemeTokens.Decide(pending.FromClasses!), StyleThemeTokens.Decide(pending.ToClasses!));
            if (!pending.ShowsFromClasses)
            {
                return (to, from);
            }
            if (pending.RestingClasses == null || pending.AtOnceWaits)
            {
                return (from, to);
            }
            var shown = new List<string>(Array.FindAll(from,
                cls => Array.IndexOf(to, cls) >= 0 || !MotionAtOnce.Lands(element, cls)));
            shown.AddRange(Array.FindAll(to, cls => Array.IndexOf(shown.ToArray(), cls) < 0 && MotionAtOnce.Lands(element, cls)));
            return (shown.ToArray(), to);
        }

        // Has an element waiting at a pose under its play's own transitions show another meaning of what changes writes at once,
        // leaving the transitions of the rest: until the swap (PutTimingBack), since the style pass that shows it is to come.
        // The one that follows an edited sheet has moved the old meaning on them already.
        private static void ShowAtOnce(VisualElement element, PendingAnimation pending, StyleLonghandSet changes)
        {
            var timing = pending.Timing;
            if (!pending.ShowsFromClasses || timing == null)
            {
                return;
            }
            if (pending.Hold is { } hold) changes = StyleTransitionHold.Moved.Except(changes, hold.Interrupted());
            if (changes.IsEmpty)
            {
                return;
            }
            for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
            {
                if (changes.Contains((StyleLonghand)i))
                {
                    MotionSlotContext.CancelNativeTransition(element, (StyleLonghand)i);
                }
            }
            var names = MotionTweenTiming.Copy(element.style.transitionProperty);
            if (names.value == null)
            {
                element.style.transitionProperty = new List<StylePropertyName>(element.resolvedStyle.transitionProperty);
            }
            pending.PutTimingBack ??= MotionTweenTiming.PutBack(element, timing, names);
            MotionNativeTransitionGuard.ExcludeFromHeldList(element, changes);
        }

        private static void PutTimingBack(PendingAnimation pending)
        {
            pending.PutTimingBack?.Invoke();
            pending.PutTimingBack = null;
        }

        // Brings an element shown at a pose to what a variant play sets as it starts (MotionAtOnce), unless it waits first
        // (SetAtOnceBehindTheWait).
        private void SetAtOnce(in VariantPlay play, string[] shown)
        {
            if (play.RestingClasses == null || play.WaitSec > 0f)
            {
                return;
            }
            var (element, toClasses) = (play.Element, play.ToClasses);
            string[] leaves, lands;
            using (StyleThemeTokens.Use(Context, element))
            {
                SetPartsAtOnce(element, shown, toClasses, play.IsExit);
                leaves = Array.FindAll(shown, cls => Array.IndexOf(toClasses, cls) < 0 && MotionAtOnce.Lands(element, cls));
                lands = Array.FindAll(toClasses, cls => MotionAtOnce.Lands(element, cls));
            }
            if (leaves.Length + lands.Length == 0)
            {
                return;
            }
            using var batch = new StyleSwapBatch(element, Context);
            Strip(element, leaves, toClasses);
            string[] back;
            using (StyleThemeTokens.Use(Context, element))
            {
                back = Array.FindAll(UncoveredBy(element, toClasses), cls => MotionAtOnce.Lands(element, cls));
            }
            StyleAnimationClassUtils.AddClasses(element, back, ctx: Context);
            StyleAnimationClassUtils.AddClasses(element, lands, StyleLayerPriority.PlayOf(play.IsExit), Context,
                realiseInline: play.IsExit);
        }

        // SetAtOnce for a class of an application's that writes values of both kinds.
        private void SetPartsAtOnce(VisualElement element, string[] shown, string[] toClasses, bool exits)
        {
            var own = Context?.MotionNodes.GetValueOrDefault(element)?.ClassNames ?? Array.Empty<string>();
            foreach (var cls in shown.Union(toClasses).ToArray())
            {
                var (leaves, lands) = (Array.IndexOf(toClasses, cls) < 0, Array.IndexOf(shown, cls) < 0);
                if (leaves == lands) continue;
                if (!MotionAtOnce.Mixes(element, cls, out var atOnce)) continue;
                if (lands) MotionPoseSheets.ShowPart(element, cls, atOnce, StyleLayerPriority.PlayOf(exits));
                else if (Array.IndexOf(own, cls) < 0) MotionPoseSheets.HideOf(element, cls, atOnce);
            }
        }

        // Whether a play with nothing to drive, state null, still changes the element once its delay has passed. waits: that is
        // not known yet.
        private static bool LandsLater(in VariantPlay play, object? state, bool waits, float startDelaySec)
            => state == null && !waits && startDelaySec > 0f && !MotionPlaySpan.SameClasses(play.FromClasses, play.ToClasses);

        // The plan of a driven exit in place of an enter that runs on, without what the exit does not move: a
        // channel would hold that through the exit's delay.
        private static MotionSpringClassParser.SpringPlan WithoutRunning(in VariantPlay play,
            StyleTransitionHold.Moved? moved, MotionSpringClassParser.SpringPlan plan)
            => moved != null && play.Replaced! is { RunsTransitions: true } or { RunsOn: true }
                ? MotionSpringClassParser.Only(plan, moved.Longhands)
                : plan;

        // Whether what play goes on from runs on, and so moves what both poses give one value.
        private bool LeavesRepeated(in VariantPlay play)
            => !play.IsExit && play.Interrupted != null
                && (_pendingEnters.GetValueOrDefault(play.Element) is not { SwapsAtStart: false, AwaitsStart: false } pending
                    || State(pending) == null);

        private MotionSpringClassParser.SpringPlan WithoutRepeated(in VariantPlay play, MotionSpringClassParser.SpringPlan plan)
        {
            if (!LeavesRepeated(in play)) return plan;
            using var themeScope = StyleThemeTokens.Use(Context, play.Element);
            var moved = MovedByEnter(play.Element, play.FromClasses, play.ToClasses, play.FromClasses,
                _pendingEnters.GetValueOrDefault(play.Element)?.Undoes);
            plan = MotionSpringClassParser.Keeping(plan, moved.Longhands);
            var (from, to) = StyleTransitionHold.Moved.DifferingClasses(play.Element, play.FromClasses, play.ToClasses);
            if (!StyleSkewClass.HasSkewClass(from) && !StyleSkewClass.HasSkewClass(to)) (plan.SkewX, plan.SkewY) = (null, null);
            return plan;
        }

        private IMotionPaintLease? OpenPaint(in VariantPlay play, string[] from, string[] to)
        {
            if (LeavesRepeated(in play))
            {
                using var themeScope = StyleThemeTokens.Use(Context, play.Element);
                (from, to) = StyleTransitionHold.Moved.DifferingClasses(play.Element, from, to);
            }
            return Context?.Host.Paint.PaintLeases?.Open(play.Element, from, to, play.IsExit);
        }

        private static void LandInline(in VariantPlay play, bool lands) => play.LandInline?.Invoke(lands);

        // Leaves the transitions of the play a driven one replaces running on timing, TimingReplaced's, and says whether
        // there are any; plays: the new one has something to drive.
        private bool LeaveRunning(in VariantPlay play, StyleTransitionHold.Moved? moved, TweenSpec? timing, bool plays)
        {
            var element = play.Element;
            if (moved == null || (play.IsExit && !plays) || element.panel == null || timing == null)
            {
                StopKeeping(element);
                return false;
            }
            KeepRunning(element, timing.Value with { AtOnce = AtOnceOf(in play) });
            if (play.IsExit) StyleTransitionHold.Carry(element, moved, Context);
            return true;
        }

        // The timing the transitions a driven play finds running go on, null where it finds none: those of the enter an exit
        // replaces, or of the play that one going on from what the element shows interrupts.
        private TweenSpec? TimingReplaced(in VariantPlay play)
        {
            var timing = play.IsExit ? play.Replaced?.Timing
                : play.FromShown ? _pendingEnters.GetValueOrDefault(play.Element)?.Spec ?? KeptSpec(play.Element)
                : null;
            return timing is { AllProperties: true } ? timing : null;
        }

        // What a driven play moves of what runs on timing: moved for an exit, TakeMoved's.
        private StyleTransitionHold.Moved? MovedOver(in VariantPlay play, StyleTransitionHold.Moved? moved, TweenSpec? timing)
        {
            if (play.IsExit || timing == null || play.Element.panel == null)
            {
                return moved;
            }
            using (StyleThemeTokens.Use(Context, play.Element))
            {
                return MovedByEnter(play.Element, play.FromClasses, play.ToClasses, play.FromClasses,
                    _pendingEnters.GetValueOrDefault(play.Element)?.Undoes);
            }
        }

        // Has the driven play that one going on from what the element shows interrupts go on with what the new one does not
        // name, as LetRunOn; one still to start gives way whole, its pose never having been shown.
        private void LetInterruptedRunOn(in VariantPlay play)
        {
            var element = play.Element;
            if (play.FromShown && _pendingEnters.GetValueOrDefault(element) is { SwapsAtStart: false, AwaitsStart: false } pending
                && State(pending) != null && CanRunOn(element, pending))
            {
                var kept = new List<string>(ListedAheadOfSwap(in play));
                kept.AddRange(pending.KeptClasses ?? Array.Empty<string>());
                CancelPending(_pendingEnters, element, restingOverride: Array.Empty<string>(), keptClasses: kept.ToArray(),
                    runsOn: true);
            }
        }

        // The classes of play's poses the element lists until its swap: what runs on is written over what they name
        // (ReapplyMotionOwnedInlineValues), and OnSwap has yet to write the new pose's inline values.
        private string[] ListedAheadOfSwap(in VariantPlay play)
        {
            if (play.OnSwap == null) return play.ToClasses;
            using var themeScope = StyleThemeTokens.Use(Context, play.Element);
            var comes = FiberNodePatcher.WrittenAtSwap(play.ToClasses);
            return play.ToClasses.Except(comes).Concat(FiberNodePatcher.WrittenAtSwap(play.FromClasses)).ToArray();
        }

        // Lands a driven play's pose as it starts, ahead of any delay. Returns the classes it took off.
        private string[] LandDriven(in VariantPlay play, StyleTransitionHold.Moved? moved, bool plays)
        {
            var element = play.Element;
            LandUnkept(element, moved);
            using var batch = new StyleSwapBatch(element, Context);
            TakeOff(element, play.FromClasses, play.ToClasses);
            AddPose(element, play.ToClasses, plays ? StyleLayerPriority.PlayOf(play.IsExit) : StyleLayerPriority.Base,
                realiseInline: false, variantExit: plays && play.IsExit && play.RestingClasses != null);
            play.OnSwap?.Invoke();
            return play.FromClasses;
        }

        // Leaves a driven play's pose to LandAtStart, holding meanwhile what it moves of the play it replaced and no channel
        // drives.
        private void HoldUntilStart(in VariantPlay play, PendingAnimation pending, StyleTransitionHold.Moved? moved,
            StyleLonghandSet driven, (string[]? Classes, HeldPose? Values) withheld)
        {
            (pending.SwapsAtStart, pending.ShowsFromClasses, pending.Moved) = (true, true, moved);
            (pending.OnSwap, pending.WithheldClasses, pending.HeldValues) = (play.OnSwap, withheld.Classes, withheld.Values);
            HoldValuesAfterThePass(play.Element, pending);
            KeepShownInTheWait(in play, pending);
            if (moved != null)
            {
                pending.Hold = StyleTransitionHold.Begin(play.Element, moved.Without(driven), Context);
            }
        }

        // Lands the pose of a driven play whose start it was left to, under the values its channels hold. host: the top
        // of its tree (PanelHostContent.TreeOf).
        private void LandAtStart(VisualElement element, PendingAnimation pending, VisualElement? host)
        {
            if (!pending.SwapsAtStart)
            {
                return;
            }
            (pending.SwapsAtStart, pending.ShowsFromClasses) = (false, false);
            LandUnkept(element, pending.Moved);
            LandPose(element, pending, host, StyleLayerPriority.PlayOf(pending.IsExit), realiseInline: false,
                StartFollowing(element, pending));
            if (pending.Spring != null)
            {
                MotionSpringDriver.ApplyCurrentValues(element, pending.Spring);
            }
            else if (pending.Bezier is { } bezier)
            {
                bezier.LeavesTransitions &= pending.Followed != null || _keptTimings.ContainsKey(element)
                    || MotionFollowedValues.FollowOn(element);
                BezierTweenDriver.ApplyCurrentValues(element, bezier);
            }
        }

        // Puts back the timing of the play a driven one replaced, which that play's cancel took off, so that what the new
        // one does not move runs on to where it was heading: a transition whose property the element no longer times is
        // ended by the next style pass. The new play's driver takes its own properties out of the list
        // (MotionNativeTransitionGuard.ExcludeFromHeldList).
        private void KeepRunning(VisualElement element, TweenSpec spec)
        {
            StopKeeping(element);
            var (durationList, delayList) = ApplyTransitionStyles(element, spec, out var timing);
            var kept = new KeptTiming { Spec = spec, Timing = timing, DurationList = durationList, DelayList = delayList };
            kept.Timeout = PanelHostContent.TreeOf(element)!.schedule.Execute(() =>
            {
                if (kept.HeldTimeout != null || _pendingExits.GetValueOrDefault(element) is { SwapsAtStart: true }
                    || _pendingEnters.GetValueOrDefault(element) is { SwapsAtStart: true })
                {
                    kept.Due = true;
                    return;
                }
                StopKeeping(element);
            });
            kept.Timeout.ExecuteLater((long)SlowestPropertyTimeoutMs(durationList, delayList) + AnimationGraceMs);
            _keptTimings[element] = kept;
        }

        // Takes the transitions running on a kept timing across the detach that puts a pinned PopLayout child back in its slot,
        // but those the exit holds, which its hold carries.
        internal void CarryRunning(VisualElement ghost)
        {
            foreach (var element in _keptTimings.Keys)
            {
                if (element == ghost || ghost.Contains(element))
                {
                    StyleTransitionHold.Carry(element,
                        _pendingExits.GetValueOrDefault(element)?.Moved ?? new StyleTransitionHold.Moved(), Context);
                }
            }
        }

        // The exit the timing was kept for is cancelled ahead of its start: the timing goes once what that exit held has run
        // on to where it was heading, which takes heldLeftMs, and the rest has had its time.
        private void LetKeptRunOut(VisualElement element, float heldLeftMs)
        {
            if (!_keptTimings.TryGetValue(element, out var kept))
            {
                return;
            }
            if (heldLeftMs <= 0f || element.panel == null)
            {
                if (kept.Due) StopKeeping(element);
                return;
            }
            kept.HeldTimeout = PanelHostContent.TreeOf(element)!.schedule.Execute(() =>
            {
                kept.HeldTimeout = null;
                if (kept.Due) StopKeeping(element);
            });
            kept.HeldTimeout.ExecuteLater((long)heldLeftMs + AnimationGraceMs);
        }

        // Has what the exit moves land with its classes rather than run on the enter's timing.
        private void LandUnkept(VisualElement element, StyleTransitionHold.Moved? moved)
        {
            if (moved == null || !_keptTimings.TryGetValue(element, out var kept))
            {
                return;
            }
            if (kept.Due)
            {
                StopKeeping(element);
                return;
            }
            MotionNativeTransitionGuard.ExcludeFromHeldList(element, moved.Longhands);
        }

        private TweenSpec? KeptSpec(VisualElement element) => _keptTimings.GetValueOrDefault(element)?.Spec;

        private void StopKeeping(VisualElement element)
        {
            if (_keptTimings.Remove(element, out var kept))
            {
                kept.Timeout?.Pause();
                kept.HeldTimeout?.Pause();
                RestoreTransitionStyles(element, kept.Timing);
                _listPool.ReturnDurationList(kept.DurationList);
                _listPool.ReturnDelayList(kept.DelayList);
            }
        }

        // Those on its class list, and a Motion's inline ones, which that does not name.
        private IEnumerable<string> RestingClassesOf(VisualElement element)
        {
            var classes = new List<string>(element.GetClasses());
            classes.AddRange(Context?.MotionAppliedClasses.GetValueOrDefault(element).Merged ?? Array.Empty<string>());
            return classes;
        }

        // The inline values a driver drew, written with the element's own transitions suspended.
        private static void WriteDrawn(VisualElement element, MotionDrawnValues drawn)
        {
            MotionNativeTransitionGuard.SuspendIfIntercepted(element, drawn, MotionTransitionSlots.All);
            WriteValues(element, drawn);
            MotionNativeTransitionGuard.Release(element, drawn);
        }

        private static void WriteValues(VisualElement element, MotionDrawnValues drawn)
        {
            if (drawn.Opacity is { } opacity)
            {
                MotionOpacity.Write(element, opacity.Value);
            }
            if (drawn.TranslateX != null || drawn.TranslateY != null)
            {
                var held = element.style.translate.value;
                element.style.translate = new Translate(
                    drawn.TranslateX is { } x ? new Length(x.Value, drawn.TranslateXUnit) : held.x,
                    drawn.TranslateY is { } y ? new Length(y.Value, drawn.TranslateYUnit) : held.y);
            }
            if (drawn.Scale != null || drawn.ScaleY != null)
            {
                var held = MotionAxisShare.Scale(element);
                AuthoredTransform.SetScale(element,
                    new Scale(new UnityEngine.Vector2(drawn.Scale?.Value ?? held.x, drawn.YScale?.Value ?? held.y)));
            }
            if (drawn.Rotate is { } rotate)
            {
                AuthoredTransform.SetRotate(element, new Rotate(Angle.Degrees(rotate.Value)));
            }
            drawn.Colors?.ForEach(color => StyleArbitraryValueResolver.ApplyDriven(element,
                new ArbitraryStyle(color.Property, color.Color)));
            drawn.Lengths?.ForEach(length => StyleArbitraryValueResolver.ApplyDriven(element,
                new ArbitraryStyle(length.Property, length.Value, length.Unit)));
        }

        private void DropDrawn(VisualElement element, MotionDrawnValues drawn)
        {
            var pin = PinOf(element);
            if (drawn.Opacity != null) MotionOpacity.Write(element, StyleKeyword.Null);
            if (drawn.TranslateX != null || drawn.TranslateY != null) element.style.translate = StyleKeyword.Null;
            if (drawn.Scale != null || drawn.ScaleY != null) AuthoredTransform.SetScale(element, StyleKeyword.Null);
            if (drawn.Rotate != null) AuthoredTransform.SetRotate(element, StyleKeyword.Null);
            drawn.Colors?.ForEach(color => StyleArbitraryValueResolver.ReleaseDriven(element, color.Property, keepsLayered: true));
            drawn.Lengths?.ForEach(length => StyleArbitraryValueResolver.ReleaseDriven(element, length.Property,
                keepsLayered: true));
            StyleArbitraryValueResolver.ReapplyLayeredValues(element);
            ReapplyBeneath(element, pin);
            ReassertHeld(element);
        }

        // Shows the pose an exit waits for its swap at, and returns the classes that swap takes off. An enter whose swap
        // had not run goes on showing its from-classes for what the exit moves; withheld: the resting classes those stand
        // in for, which the exit does not take off itself. A class of either that writes a value the exit leaves beside one
        // it moves gives way to that one's value.
        private string[] ShowExitStart(in VariantPlay play, StyleTransitionHold.Moved? moved,
            out (string[]? Classes, HeldPose? Values) withheld)
        {
            var element = play.Element;
            var (fromClasses, replaced) = (play.AppliedAhead!, play.Replaced);
            using var themeScope = StyleThemeTokens.Use(Context, element);
            withheld = default;
            var enterFrom = replaced?.FromClasses;
            if (enterFrom == null || moved == null)
            {
                StyleAnimationClassUtils.AddClasses(element, fromClasses, StyleLayerPriority.Exit, Context,
                    realiseInline: play.RestingClasses == null);
                return fromClasses;
            }
            var enterResting = replaced!.RestingClasses;
            var values = HeldPose.Of(this, element, moved, enterFrom, enterResting ?? Array.Empty<string>());
            bool Whole(string cls) => moved.Overlaps(cls) && values?.StandsFor(cls) != true;
            var takenOff = Array.FindAll(enterResting ?? Array.Empty<string>(),
                cls => Array.IndexOf(fromClasses, cls) < 0 && Whole(cls));
            var shownWhole = Array.FindAll(enterFrom, Whole);
            StyleAnimationClassUtils.RemoveClasses(element, fromClasses, ctx: Context);
            StyleAnimationClassUtils.RemoveClasses(element, takenOff, ctx: Context);
            foreach (var cls in takenOff) values?.LeaveRest(element, cls);
            var toClasses = play.ToClasses;
            var kept = Array.FindAll(fromClasses, cls => !Whole(cls) || Array.IndexOf(toClasses, cls) >= 0);
            StyleAnimationClassUtils.AddClasses(element, kept,
                StyleLayerPriority.Exit, Context, realiseInline: enterResting == null);
            StyleAnimationClassUtils.AddClasses(element, shownWhole, StyleLayerPriority.Animation, Context,
                realiseInline: enterResting == null);
            values?.Write(element);
            withheld = (takenOff, values);
            var shown = new List<string>(fromClasses);
            shown.AddRange(shownWhole);
            return shown.ToArray();
        }

        // The values an exit holds from its commit to its swap in place of the classes that write them, which write others
        // too: those head for rest at once.
        private sealed class HeldPose
        {
            private readonly MotionDrawnValues _values;
            private readonly HashSet<string> _classes;
            // Of the classes held by a stylesheet's own rules (MotionPoseSheets): what the exit changes of each from-class,
            // and what it leaves of each resting one.
            private readonly Dictionary<string, (StyleLonghandSet Longhands, bool Filter)> _parts, _rests;

            private HeldPose(MotionDrawnValues values, HashSet<string> classes,
                Dictionary<string, (StyleLonghandSet, bool)> parts, Dictionary<string, (StyleLonghandSet, bool)> rests)
                => (_values, _classes, _parts, _rests) = (values, classes, parts, rests);

            // Null where there is no such class.
            public static HeldPose? Of(StyleAnimationScheduler owner, VisualElement element, StyleTransitionHold.Moved moved,
                string[] enterFrom, string[] enterResting)
            {
                if (OnScreen(element) is not { } screen || owner.ReadSlotContext(element, enterFrom, enterResting) is not { } context)
                {
                    return null;
                }
                var (classes, longhands) = (new HashSet<string>(), StyleLonghandSet.Empty);
                var values = new MotionDrawnValues();
                var parts = new Dictionary<string, (StyleLonghandSet, bool)>();
                var rests = new Dictionary<string, (StyleLonghandSet, bool)>();
                foreach (var cls in enterFrom) Take(cls, false);
                foreach (var cls in enterResting) Take(cls, true);
                if (classes.Count + rests.Count == 0)
                {
                    return null;
                }
                var own = screen.Only(longhands);
                (own.Colors, own.Lengths) = (values.Colors, values.Lengths);
                return new HeldPose(own, classes, parts, rests);

                void Take(string cls, bool resting)
                {
                    if (!moved.Splits(cls, out var changed, out var left))
                    {
                        return;
                    }
                    var read = new MotionDrawnValues();
                    for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                    {
                        if (!changed.Filter && (!changed.Longhands.Contains((StyleLonghand)i)
                            || Read((StyleLonghand)i, context, UnitOf(cls), read))) continue;
                        TakePart(cls, changed, left, resting);
                        return;
                    }
                    values = values.With(read);
                    longhands = longhands.Union(changed.Longhands);
                    classes.Add(cls);
                }

                void TakePart(string cls, (StyleLonghandSet, bool) changed, (StyleLonghandSet Longhands, bool) left, bool resting)
                {
                    if (!StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls)
                        || !MotionPoseSheets.Parts(element, cls, left.Longhands)) return;
                    if (resting)
                    {
                        rests[cls] = left;
                        return;
                    }
                    parts[cls] = changed;
                    classes.Add(cls);
                }
            }

            public static LengthUnit UnitOf(string cls)
                => MotionPropertyClassParser.TryParse(StyleArbitraryValueResolver.StripImportant(cls, out _), out var style)
                    ? style.Unit : LengthUnit.Pixel;

            // Adds what the element shows of longhand, but one OnScreen reads, and says whether it can be held.
            public static bool Read(StyleLonghand longhand, MotionSlotContext context, LengthUnit unit, MotionDrawnValues values)
            {
                if (longhand is StyleLonghand.Opacity or StyleLonghand.Translate or StyleLonghand.Scale or StyleLonghand.Rotate)
                {
                    return true;
                }
                if (!s_slots.TryGetValue(longhand, out var slot) || !context.TryReadShown(slot, unit, out var shown))
                {
                    return false;
                }
                if (MotionPropertyClassParser.IsColor(slot))
                {
                    (values.Colors ??= new()).Add((slot, shown.Color));
                }
                else
                {
                    (values.Lengths ??= new()).Add((slot, shown.Unit, shown.Value, 0f));
                }
                return true;
            }

            // The property that writes each longhand alone, the first where several do.
            private static readonly Dictionary<StyleLonghand, ArbitraryProperty> s_slots = Slots();

            private static Dictionary<StyleLonghand, ArbitraryProperty> Slots()
            {
                var slots = new Dictionary<StyleLonghand, ArbitraryProperty>();
                foreach (ArbitraryProperty property in Enum.GetValues(typeof(ArbitraryProperty)))
                {
                    for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                    {
                        if (StyleArbitraryLonghands.Of(property).Equals(StyleLonghandSet.Of((StyleLonghand)i)))
                        {
                            slots.TryAdd((StyleLonghand)i, property);
                        }
                    }
                }
                return slots;
            }

            public bool StandsFor(string cls) => _classes.Contains(cls);

            // Has what the exit leaves of a resting class it takes off head for rest.
            public void LeaveRest(VisualElement element, string cls)
            {
                if (_rests.TryGetValue(cls, out var left)) ShowPart(element, cls, left, StyleLayerPriority.Animation);
            }

            public void Write(VisualElement element)
            {
                WriteValues(element, _values);
                foreach (var (cls, part) in _parts) ShowPart(element, cls, part, StyleLayerPriority.Exit);
            }

            private static void ShowPart(VisualElement element, string cls, (StyleLonghandSet Longhands, bool Filter) part, long priority)
                => MotionPoseSheets.ShowPart(element, cls,
                    part.Filter ? part.Longhands.Union(StyleLonghandSet.Of(StyleLonghand.Filter)) : part.Longhands, priority);

            public void Drop(StyleAnimationScheduler owner, VisualElement element)
            {
                owner.DropDrawn(element, _values);
                foreach (var cls in _parts.Keys) MotionPoseSheets.HidePart(element, cls);
            }
        }

        // The commit still lands the inline values the enter's swap owed (FiberNodePatcher.LandInlineHold).
        private void HoldValuesAfterThePass(VisualElement element, PendingAnimation pending)
        {
            if (pending.HeldValues == null)
            {
                return;
            }
            Context?.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(() =>
            {
                if (!IsCurrent(_pendingExits, element, pending))
                {
                    return;
                }
                pending.HeldValues?.Write(element);
                DrawOver(element, pending);
                ReassertRunning(element);
            }, null, null));
        }

        private void LetGoOfValues(VisualElement element, PendingAnimation pending)
        {
            var held = pending.HeldValues;
            pending.HeldValues = null;
            held?.Drop(this, element);
            if (pending.KeptShown) MotionShownToEnd.LetGo(element);
            pending.KeptShown = false;
        }

        // Keeps an element shown where the pose it waits at takes it away, as from an interrupted play that was to: a delay
        // holds what is shown.
        private static void KeepShownInTheWait(in VariantPlay play, PendingAnimation pending)
        {
            if (!play.FromShown && !play.ReplacesEnter) return;
            if (pending.ShowsFromClasses) pending.KeptShown = MotionShownToEnd.Keep(play.Element, pending.FromClasses!, play.Seen);
        }

        // UI Toolkit transitions no `display`, so a driver moves it under the transitions a swap to toClasses starts. An
        // exit's is among what DriveBeside draws.
        private void KeepShownBeside(VisualElement element, string[] toClasses, MotionShownToEnd.Seen seen, in TweenSpec spec)
        {
            var plan = new MotionSpringClassParser.SpringPlan();
            MotionShownToEnd.Plan(element, toClasses, seen, slot => DrivenByRunningPlay(element, slot), ref plan);
            plan = MotionSpringClassParser.Keeping(plan, StyleArbitraryLonghands.Of(ArbitraryProperty.Display));
            if (plan.IsEmpty)
            {
                return;
            }
            var timing = new DrivenTweenTiming(spec.DelaySec, spec.DurationSec, spec.Easing, spec.PropertyOverrides,
                spec.OrchestrationSec);
            var state = BezierTweenDriver.CreateTween(plan, timing)!;
            (state.ElapsedSec, state.AtStart) = (-(timing.StartDelaySec + spec.DelayOffsetSec), true);
            state.LeavesTransitions = true;
            var beside = new PendingAnimation { AnimatingElement = element, Bezier = state };
            AddRunning(element, beside);
            StartBezierTick(element, beside);
        }

        // Puts the values of a driven play back over what else was written to its slots.
        private static void DrawOver(VisualElement element, PendingAnimation pending)
        {
            if (pending.Spring != null)
            {
                MotionSpringDriver.ApplyCurrentValues(element, pending.Spring);
            }
            else if (pending.Bezier != null)
            {
                BezierTweenDriver.ApplyCurrentValues(element, pending.Bezier);
            }
        }

        // Strips an element of a pose that gives way to shown.
        private void TakeOff(VisualElement element, string[]? classes, string[] shown, string[]? kept = null)
        {
            Strip(element, classes, shown, kept);
            Cover(element, shown);
        }

        // Takes a pose's classes off for those of the one shown next, except those of kept, and those a Motion's own className
        // names too: such a class goes on applying unless the pose shown writes what it writes.
        private void Strip(VisualElement element, string[]? classes, string[] shown, string[]? kept = null)
        {
            var own = Context?.MotionNodes.GetValueOrDefault(element)?.ClassNames;
            var left = Array.Empty<string>();
            if (own != null && classes != null)
            {
                using var themeScope = StyleThemeTokens.Use(Context, element);
                var stays = Array.FindAll(classes, cls => Array.IndexOf(own, cls) >= 0 && !Writes(element, shown, cls));
                left = kept == null ? stays : Array.FindAll(stays, cls => Array.IndexOf(kept, cls) < 0);
                kept = kept == null ? stays : Array.FindAll(classes,
                    cls => Array.IndexOf(kept, cls) >= 0 || Array.IndexOf(stays, cls) >= 0);
                foreach (var cls in classes)
                {
                    if (Array.IndexOf(own, cls) < 0 || Array.IndexOf(kept, cls) >= 0) continue;
                    if (!_covered.TryGetValue(element, out var covered)) _covered[element] = covered = new HashSet<string>();
                    covered.Add(cls);
                }
            }
            StyleAnimationClassUtils.RemoveClasses(element, classes, kept, Context);
            foreach (var cls in left) MotionPoseRanks.Moved(Context, element, cls, on: false);
        }

        // Has the classes of a Motion's own that a pose names too, and TakeOff took off once for one writing what they write,
        // on the element under every pose shown that does not.
        private void Cover(VisualElement element, string[] shown)
        {
            var back = UncoveredBy(element, shown);
            if (back.Length > 0) StyleAnimationClassUtils.AddClasses(element, back, ctx: Context);
            if (!_covered.TryGetValue(element, out var covered)) return;
            var off = covered.Where(cls => StyleAnimationClassUtils.Lists(element, cls) && Array.IndexOf(shown, cls) < 0
                && Array.IndexOf(back, cls) < 0 && WritesOver(element, shown, cls)).ToArray();
            if (off.Length > 0) StyleAnimationClassUtils.RemoveClasses(element, off, ctx: Context);
        }

        // The classes Cover puts back for a pose.
        internal string[] UncoveredBy(VisualElement element, string[]? shown)
        {
            if (!_covered.TryGetValue(element, out var covered)
                || Context?.MotionNodes.GetValueOrDefault(element)?.ClassNames is not { } own)
            {
                return Array.Empty<string>();
            }
            return Array.FindAll(own, cls => covered.Contains(cls) && !StyleAnimationClassUtils.Lists(element, cls)
                && !WritesOver(element, shown ?? Array.Empty<string>(), cls));
        }

        private bool WritesOver(VisualElement element, string[] shown, string cls)
        {
            using var themeScope = StyleThemeTokens.Use(Context, element);
            return Writes(element, shown, cls);
        }

        private readonly Dictionary<VisualElement, HashSet<string>> _covered = new();

        // Whether one of classes writes a value cls writes.
        private static bool Writes(VisualElement element, string[] classes, string cls)
        {
            var longhands = FiberNodePatcher.LonghandsOf(new[] { cls });
            return FiberNodePatcher.LonghandsOf(classes).Overlaps(longhands)
                || StyleTransitionHold.Moved.AnyRuleWrites(element, classes, longhands);
        }

        private void PutBackWithheld(VisualElement element, PendingAnimation pending)
        {
            if (pending.WithheldClasses is { } withheld)
            {
                StyleAnimationClassUtils.AddClasses(element, withheld, ctx: Context);
            }
        }

        // Defers an action until the element attaches to a panel — shared by any animation that can start
        // while its element is off-panel (freshly created but not yet inserted, or transiently detached by a
        // keyed reorder) and therefore has no working schedule / stable host to run on yet. The callback
        // registers Once; pending.PendingAttach is tracked so a cancel-before-attach (see CancelPending) can
        // remove the still-dangling registration instead of leaking it — and the closure pinning the caller's
        // PendingAnimation — on the element across pool reuse.
        private static void DeferUntilAttached(VisualElement element, PendingAnimation pending, Action onAttach)
        {
            EventCallback<AttachToPanelEvent> handler = _ =>
            {
                pending.PendingAttach = null;
                onAttach();
            };
            element.RegisterCallback(handler, CallbackOptions.Once);
            pending.PendingAttach = handler;
        }

        // Starts a spring-driven variant enter/exit (StyleTransitionConfig.Type == Spring). Unlike the tween
        // path, a spring needs no CSS-transition-triggering frame boundary, so the from→to class swap lands
        // as it starts; MotionSpringClassParser then resolves whatever channels that swap touches
        // (opacity / translate / scale / rotate, plus the color- and length-valued properties) into a from/to
        // pair each, and a per-frame physics tick (StartSpringTick) drives them via inline styles until they
        // settle — replacing the tween's fixed-duration completion timeout with a dynamic settle check.
        // Both directions defer the tick start until attach when off-panel: a standalone Motion's enter plays
        // during element creation (FiberNodeFactory), and a presence enter plays before the entering element is
        // placed into the tree (GeneralPathReconciler) — so BOTH, like a presence exit, can start while still
        // detached (see PlayExit's own ScheduleOnHost/AttachToPanelEvent for the same rationale on the exit side).
        private void StartSpringVariant(in VariantPlay play, float stiffness, float damping, float mass,
            double? settleSec, DurationSpringDescription? description)
        {
            // Copied out because a local function cannot capture an `in` parameter.
            var element = play.Element;
            var fromClasses = play.FromClasses;
            var toClasses = play.ToClasses;
            var onComplete = play.OnComplete;
            var delaySec = play.DelaySec;
            var additionalDelaySec = play.AdditionalDelaySec;
            // The driver starts at the earliest entry's delay where one is sooner than the play's (WithOverrides).
            var earliestSec = StylePropertyTransition.EarliestAfterSec(play.PropertyOverrides, play.DelaySec,
                play.OrchestrationSec);
            var isExit = play.IsExit;
            var map = isExit ? _pendingExits : _pendingEnters;

            // A spring or bezier play this one interrupts hands on its velocity, and a native transition its rate, both
            // read before the cancel and the class swap below end them. The interrupted play's values are an enter's
            // start only where no context was read: a context reads the start of each slot a running play drives
            // off the screen (MotionSpringClassParser.HoldsExplicitStart), which an inline write over the play's
            // frame moves and the play's own values do not (MotionSlotContextTests).
            var interrupted = Interrupted(map.GetValueOrDefault(element));
            var follows = CarriedBeside(in play).Any;
            // The old pose comes off as the interrupted play is left to run on, or with the cancel, and the pose this play
            // starts from goes on below.
            using var shows = new StyleSwapBatch(element, Context, play.FromShown);
            LetInterruptedRunOn(in play);
            var ahead = TakeWaitedPose(in play);
            LandInline(in play, true);
            var moved = TakeMoved(in play);
            var axes = LoneAxes(in play, moved);
            var (context, slots) = ReadPlanContext(in play, fromClasses, toClasses);
            var waits = Waits(in play, slots, map.GetValueOrDefault(element));
            var drawnFrom = DrawnFrom(in play, fromClasses);
            var paint = Following(in play, OpenPaint(in play, drawnFrom, toClasses), follows, waits);
            var plan = waits ? WaitingPlan(paint)
                : WithoutRepeated(in play, WithoutRunning(in play, moved, Plan(element, drawnFrom, toClasses, slots, paint, play.Seen)));
            var (repeat, perValueDefaults) = (play.Repeat, play.PerValueDefaults);
            var (overrides, orchestrationSec) = (play.PropertyOverrides, play.OrchestrationSec);
            // An invalid configuration (see ValidateSpringParameters) degrades exactly like an empty plan
            // below: no state is built, so the shared "land the classes, complete immediately" branch handles
            // it without a separate code path.
            var valid = ValidateSpringParameters(stiffness, damping, mass);
            MotionSpringState? Create(MotionSpringClassParser.SpringPlan from) => Skewing(
                valid
                    ? MotionSpringDriver.WithOverrides(
                        MotionSpringDriver.Create(from, stiffness, damping, mass, repeat, settleSec, description,
                            perValueDefaults),
                        overrides, delaySec, orchestrationSec)
                    : null);
            var started = play;
            MotionSpringState? Planned(MotionSpringClassParser.SpringPlan from, MotionDrawnValues? drawn)
            {
                var next = Create(from);
                GestureChannelMask.MarkExit(next, isExit);
                if (next != null)
                {
                    ContinueSpring(in started, next, context, drawn);
                }
                return next;
            }
            var state = Planned(plan, waits ? null : interrupted());
            var landsOnly = LandsLater(in play, state, waits, delaySec + additionalDelaySec + earliestSec);
            if (landsOnly) state = Planned(WaitingPlan(null), null);
            TakeOver(in play, fromClasses, toClasses, plan, waits, axes);
            ShareAxes(element, state, axes);
            LandInline(in play, false);
            var timing = TimingReplaced(in play);
            moved = MovedOver(in play, moved, timing);
            follows = Follows(in play, paint, state != null && !landsOnly, ref moved);

            CancelPending(map, element, animateReversal: isExit);

            // The classes land either way — nothing recognized to animate (or invalid spring parameters) degrades to a
            // plain, instantaneous class swap (the spring equivalent of a zero-duration tween).
            var kept = LeaveRunning(in play, moved, timing, state != null);
            LandInline(in play, true);
            var swapsAtStart = state != null
                && SwapsAtStart(in play, delaySec + additionalDelaySec + earliestSec, waits, follows);
            var shownClasses = ShowDrivenStart(in play, moved, ahead, swapsAtStart, state != null, out var withheld);
            shows.Dispose();

            if (state == null)
            {
                paint?.Release();
                ReassertRunning(element);
                onComplete?.Invoke();
                return;
            }

            MotionSpringDriver.ApplyCurrentValues(element, state);
            ReassertRunning(element);

            var pending = new PendingAnimation
            {
                FromClasses = shownClasses,
                ToClasses = toClasses,
                RestingClasses = play.RestingClasses,
                AtOnceWaits = play.WaitSec > 0f,
                Mounts = Mounting(in play),
                AnimatingElement = element,
                Spring = state,
                Playback = play.Playback,
                IsExit = isExit,
                StartsPartWay = play.ReplacesEnter && !waits,
                LandsOnly = landsOnly,
                Followed = TimingFollowed(in play, follows),
            };
            if (swapsAtStart)
            {
                HoldUntilStart(in play, pending, moved, MotionSpringClassParser.Longhands(plan), withheld);
            }
            // Seed the ring band with the spring exactly like the tween paths (PlayEnterInternal / PlayExit):
            // at the from-value NOW (synchronously, before the spring ever ticks) so there is no first-frame
            // flash, then the recurring tick — started alongside the spring's own tick in StartSpringTick —
            // samples the caster's opacity each frame so the band tracks it exactly as it does a tween. RingStartOf
            // rather than the spring's own opacity channel, which may not even exist for a
            // translate/scale/rotate-only play, keeps a spring's band behavior identical to a tween's for the same
            // enter/exit direction.
            RingCoFadeCoordinator.BindRing(element, pending, RingStartOf(in play));
            state.OnSettled = onComplete;
            map[element] = pending;
            play.Playback?.Track(this, element, pending);
            RewriteAfterLanding(in play, pending);

            void ScheduleStart()
            {
                // Superseded before it ever got to start (a cancel-before-attach removed this exact pending).
                if (!map.TryGetValue(element, out var current) || !ReferenceEquals(current, pending))
                {
                    return;
                }
                var totalDelaySec = delaySec + additionalDelaySec + earliestSec;
                pending.AwaitsStart = AwaitsStart(pending, totalDelaySec);
                if (NeverStarts(totalDelaySec))
                {
                    return;
                }
                SetAtOnceBehindTheWait(started, pending, PanelHostContent.TreeOf(element)!, totalDelaySec);
                if (StartsNow(map, element, pending, totalDelaySec))
                {
                    return;
                }

                // A delayed start is parked on the stable host, not element.schedule: ScheduleStart only
                // ever runs once attached (called directly below, or from DeferUntilAttached's onAttach), but
                // a keyed reorder can transiently detach the element again during the delay window itself, and
                // a one-shot scheduled item's delay restarts in full on every re-attach (mirrors PlayExit's
                // ScheduleOnHost rationale). The host should therefore always be available here; the null
                // guard is defensive (mirrors StartSpringTick's own should-not-happen bail) rather than an
                // expected path.
                var host = PanelHostContent.TreeOf(element);
                if (host == null)
                {
                    return;
                }
                pending.ScheduledItem = ScheduleDelayedStart(host, totalDelaySec, pastSec =>
                {
                    // Re-check on fire, not just on schedule: the host outlives a transient detach, so this
                    // closure can still run after a later cancel/supersede replaced this exact pending.
                    if (StartsAfterDelay(map, element, pending) && !FinishesOnLanding(element, pending))
                    {
                        LandAtStart(element, pending, host);
                        StartSpringTick(element, pending, pastSec);
                    }
                });
            }

            if (waits)
            {
                var resting = OwnClasses(element, slots);
                MotionSpringState? Styled(IMotionPaintLease? lease)
                    => Planned(PlanStyled(element, fromClasses, toClasses, slots, lease, resting), interrupted());
                pending.PlanNow = () => PlanStyled(element, fromClasses, toClasses, slots, null, resting);
                pending.PlanStart = () => Styled(null) is { } start ? MotionSpringDriver.Drawn(start) : null;
                pending.PlanWaited = () =>
                {
                    var next = Styled(paint);
                    pending.LandsOnly = LandsLater(in started, next, waits: false, delaySec + additionalDelaySec + earliestSec);
                    Replace(element, pending, state, next);
                };
            }
            Start(element, pending, startsBehind: delaySec + additionalDelaySec + earliestSec < 0f, ScheduleStart,
                slots.AwaitsLayout);
        }

        // Starts a play with no delay to wait out on the host, one on a playback among them, and says whether it is one. Where
        // values follow it, it starts once its from-pose has been styled, as a tween's transition does.
        private bool StartsNow(Dictionary<VisualElement, PendingAnimation> map, VisualElement element, PendingAnimation pending,
            float delaySec)
        {
            if (delaySec > 0f && pending.Playback == null) return false;
            if (delaySec > 0f || pending.Followed == null)
            {
                StartPast(element, pending, delaySec);
                return true;
            }
            var host = PanelHostContent.TreeOf(element)!;
            pending.ScheduledItem = ScheduleSwapOnceStyled(element, host, () =>
            {
                if (!StartsAfterDelay(map, element, pending)) return;
                if (FinishesOnLanding(element, pending)) return;
                LandAtStart(element, pending, host);
                StartPast(element, pending, delaySec);
            }, 0, 0);
            return true;
        }

        private void StartPast(VisualElement element, PendingAnimation pending, float delaySec)
        {
            if (pending.Playback != null) StartOnPlayback(element, pending, delaySec);
            else if (pending.Spring != null) StartSpringTick(element, pending, -delaySec);
            else StartBezierTick(element, pending, -delaySec);
        }

        // Whether values follow a driven play that plays, whose moved then names what it moves of what the element shows.
        private bool Follows(in VariantPlay play, IMotionPaintLease? paint, bool plays, ref StyleTransitionHold.Moved? moved)
        {
            if (!plays) return false;
            if (paint is not MotionFollowedValues) return false;
            moved ??= MovedFromShown(in play);
            return true;
        }

        private static FollowedTiming? TimingFollowed(in VariantPlay play, bool follows)
        {
            if (!follows) return null;
            var earliestSec = StylePropertyTransition.EarliestAfterSec(play.PropertyOverrides, play.DelaySec, play.OrchestrationSec);
            return new FollowedTiming(play.PropertyOverrides, play.OrchestrationSec, play.DelaySec + earliestSec);
        }

        // What a play that goes on from what the element shows moves of it, null for any other.
        private StyleTransitionHold.Moved? MovedFromShown(in VariantPlay play)
        {
            if (!play.FromShown || play.Element.panel == null) return null;
            using var themeScope = StyleThemeTokens.Use(Context, play.Element);
            return StyleTransitionHold.Moved.Between(play.Element, play.FromClasses, play.ToClasses, RestingClassesOf(play.Element));
        }

        private static bool AwaitsStart(PendingAnimation pending, float delaySec) => pending.Playback == null && delaySec > 0f;

        // Whether a play whose delay has run out is still to start: as the element's own, or beside the exit that replaced it.
        private bool StartsAfterDelay(Dictionary<VisualElement, PendingAnimation> map, VisualElement element,
            PendingAnimation pending)
        {
            pending.AwaitsStart = false;
            return IsCurrent(map, element, pending) || RunningOn(element).Contains(pending);
        }

        private bool FinishesOnLanding(VisualElement element, PendingAnimation pending)
        {
            if (pending.LandsOnly) Finish(element, pending);
            return pending.LandsOnly;
        }

        // Whether a play is planned only in its element's next style pass: its plan needs what the element has not been
        // given yet, or it takes its start from a play that waits for that pass itself.
        private static bool Waits(in VariantPlay play, MotionSlotContext slots, PendingAnimation? continued)
            => slots.AwaitsStyles || slots.AwaitsLayout || continued?.PlanStart != null
                || (!play.IsExit && MotionShownToEnd.AwaitsSheets(play.Element, play.ToClasses));

        // The plan of a play on element, off whose inline translate an axis the pair does not name takes the value it rests
        // at, as a base translate-y-8 gives beside a pose pair that only touches translate-x.
        private MotionSpringClassParser.SpringPlan Plan(VisualElement element, string[] fromClasses, string[] toClasses,
            MotionSlotContext slots, IMotionPaintLease? paint, MotionShownToEnd.Seen seen)
        {
            var plan = MotionSpringClassParser.ResolveResting(fromClasses, toClasses, element.style.translate.value, slots);
            plan = StartFromHeld(element, plan, fromClasses, toClasses);
            MotionShownToEnd.Plan(element, toClasses, seen, slot => DrivenByRunningPlay(element, slot), ref plan);
            plan.Paint = paint;
            return PresencePopLayoutPin.LeftOf(element, plan);
        }

        // The plan of a play that waited for its element's style pass, whose values the theme gives only then. slots is
        // what was read when the play started, ahead of the class swap that has landed since.
        private MotionSpringClassParser.SpringPlan PlanStyled(VisualElement element, string[] fromClasses,
            string[] toClasses, MotionSlotContext slots, IMotionPaintLease? paint, Func<string[]> resting)
        {
            StyleCustomProperties.ReresolveInline(element);
            var own = resting();
            var styled = MotionSlotContext.ReadLanded(element, fromClasses, toClasses, Context, own);
            (styled.ForExit, styled.RestingSkew, styled.OwnSkew, styled.ShownSkew)
                = (slots.ForExit, slots.RestingSkew, slots.OwnSkew, slots.ShownSkew);
            return Plan(element, fromClasses, toClasses, styled, paint, MotionShownToEnd.Under(element, fromClasses.Concat(own).ToArray()));
        }

        // Reads the element's own classes as a waiting play is planned: those it has by then, or those it has now where
        // another pose has been put on it meanwhile. That one is of a play interrupting this one, and may cover some.
        private Func<string[]> OwnClasses(VisualElement element, MotionSlotContext slots)
        {
            var (pose, before) = (Pose(), Read());
            return () => Pose().AsSpan().SequenceEqual(pose) ? Read() : before;

            string[] Pose()
                => Context?.MotionAppliedClasses.GetValueOrDefault(element).VariantClasses ?? Array.Empty<string>();

            string[] Read()
            {
                using var themeScope = slots.UseTheme();
                return slots.AllResting();
            }
        }

        // A play's plan until its element's style pass: it moves no value, and holds the paint layers of the pose the play
        // starts from where there are any.
        private static MotionSpringClassParser.SpringPlan WaitingPlan(IMotionPaintLease? paint)
            => new() { Paint = paint ?? NoPaint.Lease };

        // Stands for the paint of a waiting play that has none, so its plan is not the empty one that ends a play at once.
        private sealed class NoPaint : IMotionPaintLease
        {
            internal static readonly NoPaint Lease = new();

            public bool DrawsAny => false;

            public bool Draws(string[] classNames) => false;

            public void RunOn() { }

            public void Yield(string[] classNames) { }

            public void Apply(float progress) { }

            public void Release() { }
        }

        // Runs start now, or once the element attaches. A play waiting for its theme is planned in the element's next
        // style pass and starts there; what start may finish at once (a play on a playback, one that starts part-way
        // through) runs a scheduler tick later, since finishing a play may add or remove an element, which that pass is
        // walking. laidOut: it waits for its element's size as well.
        private void Start(VisualElement element, PendingAnimation pending, bool startsBehind, Action start, bool laidOut)
        {
            if (pending.PlanWaited == null)
            {
                WhenAttached(start);
                return;
            }
            pending.StylePass = FirstStylePass.Await(element, () =>
            {
                pending.StylePass = null;
                if (!PlanWaiting(element, pending))
                {
                    return;
                }
                if (startsBehind || pending.Playback != null)
                {
                    pending.ScheduledItem = PanelHostContent.TreeOf(element)!.schedule.Execute(start);
                    return;
                }
                start();
            }, laidOut);
            if (pending.StylePass == null)
            {
                WhenAttached(() =>
                {
                    if (PlanWaiting(element, pending)) start();
                });
            }

            void WhenAttached(Action run)
            {
                if (element.panel != null)
                {
                    run();
                }
                else
                {
                    DeferUntilAttached(element, pending, run);
                }
            }
        }

        // Plans a play that waited, and says whether it is to start. A play cancelled meanwhile by its playback stays
        // held, at the values it would have started from.
        private bool PlanWaiting(VisualElement element, PendingAnimation pending)
        {
            var plan = pending.PlanWaited!;
            (pending.PlanStart, pending.PlanWaited) = (null, null);
            var held = IsCurrent(_held, element, pending);
            if (!held && !IsCurrent(_pendingEnters, element, pending) && !IsCurrent(_pendingExits, element, pending))
            {
                return false;
            }
            // Out of the record while it is planned, which takes a held play's values as a start (StartFromHeld).
            if (held) _held.Remove(element);
            plan();
            if (held) _held[element] = pending;
            return !held;
        }

        private static bool IsCurrent(Dictionary<VisualElement, PendingAnimation> map, VisualElement element,
            PendingAnimation pending)
            => map.TryGetValue(element, out var current) && ReferenceEquals(current, pending);

        // Ends a play's wait for its element to attach or to be styled, so nothing of it stays on an element a pool hands on.
        private static void StopWaiting(VisualElement element, PendingAnimation pending)
        {
            if (pending.PendingAttach != null) element.UnregisterCallback(pending.PendingAttach);
            pending.PendingAttach = null;
            pending.StylePass?.Stop();
            pending.StylePass = null;
        }

        // Puts next, the state a waiting play was planned, in place of the one it waited with. The paint lease goes on
        // with next, which already draws the pose the play starts from. A plan that moves nothing completes the play, a
        // tick later for the reason Start gives, or once its delay has passed where it only lands (LandsOnly).
        private void Replace(VisualElement element, PendingAnimation pending, MotionSpringState state,
            MotionSpringState? next)
        {
            if (next == null)
            {
                state.Repeat = default;
                if (!pending.LandsOnly) FinishNextTick(element, pending);
                return;
            }
            next.OnSettled = state.OnSettled;
            state.Paint = null;
            MotionSpringDriver.ClearInlineOverrides(element, state);
            pending.Spring = next;
            var paint = next.Paint;
            next.Paint = null;
            MotionSpringDriver.ApplyCurrentValues(element, next);
            next.Paint = paint;
            InheritedStyleHash.Refresh(element);
        }

        private void Replace(VisualElement element, PendingAnimation pending, BezierTweenState state,
            BezierTweenState? next)
        {
            if (next == null)
            {
                state.Repeat = default;
                if (!pending.LandsOnly) FinishNextTick(element, pending);
                return;
            }
            next.OnSettled = state.OnSettled;
            state.Paint = null;
            BezierTweenDriver.ClearInlineOverrides(element, state);
            pending.Bezier = next;
            var paint = next.Paint;
            next.Paint = null;
            BezierTweenDriver.ApplyCurrentValues(element, next);
            next.Paint = paint;
            InheritedStyleHash.Refresh(element);
        }

        private void FinishNextTick(VisualElement element, PendingAnimation pending)
            => pending.ScheduledItem = PanelHostContent.TreeOf(element)!.schedule.Execute(() =>
            {
                if (IsCurrent(_pendingEnters, element, pending) || IsCurrent(_pendingExits, element, pending))
                {
                    Finish(element, pending);
                }
            });

        // running: what the play of the same direction it interrupts draws. An exit in place of an enter starts from what
        // the element shows.
        private static void ContinueSpring(in VariantPlay play, MotionSpringState state, MotionSlotContext? context,
            MotionDrawnValues? running)
        {
            var interrupted = play.ReplacesEnter
                ? ShownByEnter(in play, context, (state.TranslateX?.Unit, state.TranslateY?.Unit),
                    state.Colors?.ConvertAll(c => c.Property),
                    state.Lengths?.ConvertAll(l => (l.Property, l.Unit)))
                : running;
            if (interrupted != null)
            {
                MotionSpringDriver.ContinueFrom(state, interrupted,
                    fromDrawn: play.ReplacesEnter || (!play.IsExit && context == null), keepsRest: play.ReplacesEnter);
            }
            if (context != null)
            {
                MotionSpringDriver.InheritVelocity(state, context.NativeVelocity);
            }
        }

        // ContinueSpring's counterpart for the bezier driver. running: what ContinuedValues gives.
        private static void ContinueBezier(in VariantPlay play, BezierTweenState state, MotionSlotContext? context,
            MotionDrawnValues? running)
        {
            var interrupted = play.ReplacesEnter
                ? ShownByEnter(in play, context, (state.TranslateX?.Unit, state.TranslateY?.Unit),
                    state.Colors?.ConvertAll(c => c.Property),
                    state.Lengths?.ConvertAll(l => (l.Property, l.Unit)))
                : running;
            if (interrupted != null)
            {
                BezierTweenDriver.ContinueFrom(state, interrupted, fromDrawn: !play.ReplacesEnter);
            }
        }

        // The reconciler lands the inline values an unfinished enter's swap owed once PlayExit has returned
        // (FiberNodePatcher.LandInlineHold), over the first ones a driven exit wrote.
        private void RewriteAfterLanding(in VariantPlay play, PendingAnimation pending)
        {
            if (!play.ReplacesEnter || Context == null)
            {
                return;
            }
            var element = play.Element;
            Context.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(() =>
            {
                if (!ReferenceEquals(_pendingExits.GetValueOrDefault(element), pending))
                {
                    return;
                }
                if (pending.Spring != null)
                {
                    MotionSpringDriver.ApplyCurrentValues(element, pending.Spring);
                }
                else
                {
                    BezierTweenDriver.ApplyCurrentValues(element, pending.Bezier!);
                }
                ReassertRunning(element);
            }, null, null));
        }

        // Starts a bezier-driven variant enter/exit (StyleTransitionConfig.Type == Bezier). Structurally the
        // spring's sibling (StartSpringVariant), not the tween's: it bypasses CSS transitions to sample an EXACT
        // cubic-bezier curve, so the from→to class swap lands as it starts and a per-frame tick
        // (StartBezierTick) drives the resolved channels via inline styles. The one difference from the spring is
        // its completion is a fixed duration (BezierTweenDriver.Step reports done once elapsed reaches it) rather
        // than a dynamic settle. x1/y1/x2/y2 are the CSS cubic-bezier control points; durationSec is the fixed
        // length of one pass, which the play's Repeat plays again; VariantPlay owns the rest, and StartSpringVariant the
        // shared off-panel-defer contract.
        private void StartBezierVariant(in VariantPlay play, float x1, float y1, float x2, float y2,
            float durationSec)
        {
            // Copied out because a lambda cannot capture an `in` parameter.
            var repeat = play.Repeat;
            var overrides = play.PropertyOverrides;
            var delaySec = play.DelaySec;
            var orchestrationSec = play.OrchestrationSec;
            // A play of no duration still runs the entries that animate their values and waits its delay; its own curve
            // lands at once.
            var plays = StylePropertyTransition.AnyAnimates(overrides) || LandsOnceWaited(in play, durationSec);
            var curveSec = durationSec == 0f && plays ? 1f : durationSec;
            var valid = ValidateBezierParameters(x1, y1, x2, y2, curveSec);
            StartDriven(in play, play.FromClasses, play.ToClasses,
                plan => valid
                    ? BezierTweenDriver.WithOverrides(
                        BezierTweenDriver.Create(plan, x1, y1, x2, y2, durationSec, repeat), overrides, delaySec,
                        orchestrationSec)
                    : null,
                play.DelaySec + play.AdditionalDelaySec
                + StylePropertyTransition.EarliestAfterSec(overrides, delaySec, orchestrationSec),
                removesToClasses: false);
        }

        // A Tween that UI Toolkit's transition cannot play as asked: one on a mount whose clock is not the panel's,
        // one on a playback, one that repeats. The bezier path's driver runs it, eased by the curve the transition
        // eases by (MotionEasing) on the transition's own timing, PropertyOverrides included. removesToClasses: a
        // classic enter's, whose to-classes are a transient overlay its completion takes off, as PlayEnterInternal's
        // does.
        private void StartDrivenTween(in VariantPlay play, float durationSec, EasingMode easing,
            IReadOnlyList<StylePropertyTransition>? propertyOverrides, bool removesToClasses)
        {
            var timing = new DrivenTweenTiming(play.DelaySec, durationSec, easing, propertyOverrides, play.OrchestrationSec);
            // Copied out because a lambda cannot capture an `in` parameter.
            var repeat = play.Repeat;
            StartDriven(in play, MotionPresetClasses.Expand(play.FromClasses), MotionPresetClasses.Expand(play.ToClasses),
                plan => BezierTweenDriver.CreateTween(plan, timing, repeat),
                play.AdditionalDelaySec + timing.StartDelaySec, removesToClasses);
        }

        private bool DrivesTween(float durationSec) => !Clock.StepsOnPanelTime && IsPlayableDuration(durationSec);

        // UI Toolkit's transition cannot move a skew angle, which no style slot holds: DriveBeside hands the driver that
        // and what else BeyondTransitions gives. A Tween on a playback
        // or with passes to repeat has no transition to hand either: the transition runs on the panel's time, once.
        // Nor can it run a value on a spring or an arbitrary cubic-bezier, which an entry naming no timing takes, or
        // animate an entry's value where the play's own duration of 0 lands the rest at once, nor land one behind a delay.
        private bool RunsDriven(in VariantPlay play, float durationSec)
            => DrivesTween(durationSec)
                || (IsPlayableDuration(durationSec) && (play.Playback != null || play.Repeat.Count > 0f))
                || StylePropertyTransition.AnyUndefined(play.PropertyOverrides)
                || (durationSec == 0f && StylePropertyTransition.AnyAnimates(play.PropertyOverrides))
                || LandsOnceWaited(in play, durationSec)
                || (play.IsExit && InsidePinnedGhost(play.Element));

        // An exit inside a pinned PopLayout ghost runs on the driver, whose inline values and recurring tick outlive the
        // ghost's detach and reattach when the exit is cancelled and the ghost returns to its slot.
        private bool InsidePinnedGhost(VisualElement element)
        {
            if (Context == null) return false;
            for (var e = element; e != null; e = e.hierarchy.parent)
            {
                if (Context.PinnedGhosts.TryGetValue(e, out _)) return true;
            }
            return false;
        }

        // fromClasses, for an exit in place of an enter, without those that give no skew or no shadow where the swap leaves
        // it at none: the enter's play of it runs on, as that of a scale-100 the exit drops does.
        private string[] DrawnFrom(in VariantPlay play, string[] fromClasses)
        {
            if (!play.ReplacesEnter)
            {
                return fromClasses;
            }
            var after = new List<string>(RestingClassesOf(play.Element));
            after.RemoveAll(cls => Array.IndexOf(fromClasses, cls) >= 0);
            after.AddRange(play.ToClasses);
            return FiberPaintLeases.WithoutBlank(fromClasses, after.ToArray());
        }

        // What of a play UI Toolkit's transition cannot move, for the driver to: a skew angle and the scale and rotate it is
        // composed into, the play's own, the element's or that of an enter running on; and of an exit the box or the visibility it takes
        // away, which KeepShownBeside has for an enter; a paint layer
        // such an enter draws; and the translate or the scale the exit moves along one axis (axes) while the enter takes it
        // along the other.
        private (StyleLonghandSet Longhands, MotionLoneAxes Axes, bool Paint) BeyondTransitions(in VariantPlay play,
            StyleTransitionHold.Moved? moved, StyleLonghandSet moves)
        {
            var longhands = StyleLonghandSet.Empty;
            var axes = moved == null ? default : BesideOtherAxes(in play, moved.Axes);
            foreach (var (_, longhand) in axes.All())
            {
                longhands = longhands.Union(StyleLonghandSet.Of(longhand));
            }
            if (play.IsExit) longhands = longhands.Union(MotionShownToEnd.TakenAway(play.Element, play.ToClasses));
            if (moved != null) longhands = longhands.Union(moved.Renewed);
            else if (MeasuresItself(in play)) longhands = longhands.Union(StyleLonghandSet.Of(StyleLonghand.Translate));
            var skews = TweenDrivesSkew(in play, play.DurationSec);
            var running = RunningOn(play.Element);
            if (skews || (moves.Overlaps(s_transform)
                && (AuthoredTransform.TryGetSkew(play.Element, out _, out _) || running.Any(static on => State(on)!.DrawsSkew))))
            {
                longhands = longhands.Union(s_transform);
            }
            var (fromClasses, toClasses) = (DrawnFrom(in play, play.FromClasses), play.ToClasses);
            return (longhands, axes, skews || running.Any(on => Paint(on) is { } paint
                && (paint.Draws(fromClasses) || paint.Draws(toClasses))));
        }

        // Starts drawing what BeyondTransitions gives of a play where the element shows it, beside the transition that moves
        // the rest: its tick starts with the swap and keeps that transition's time. Has the plays running on give up what the
        // play moves. drawn: what an enter starts from, null for its from-pose. driven: what the transition is to leave to it.
        // unstyled: the plan lacks what a style pass has yet to give the element.
        private PendingAnimation? DriveBeside(in VariantPlay play, StyleTransitionHold.Moved? moved,
            (long SwapMs, float OffsetSec) delay, MotionDrawnValues? drawn, out StyleLonghandSet driven,
            out bool unstyled)
        {
            var element = play.Element;
            (driven, unstyled) = (StyleLonghandSet.Empty, false);
            var moves = moved?.Longhands ?? Named(element, play.FromClasses, play.ToClasses);
            if (EndsSkew(in play, moves)) GiveUp(element, StyleLonghandSet.Empty, skewX: true, skewY: true);
            var (longhands, axes, paints) = BeyondTransitions(in play, moved, moves);
            if (moved != null)
            {
                RunOtherAxesOn(in play, axes);
                GiveUp(element, moved.Longhands, axes: axes);
                if (!play.IsExit) GiveUpNamed(element, play.FromClasses, play.ToClasses, transitions: false, axes);
            }
            else
            {
                GiveUpNamed(element, play.FromClasses, play.ToClasses, transitions: false);
            }
            paints |= play.BesideCurve != null;
            if (longhands.IsEmpty && !paints && !MayConvert(in play))
            {
                return null;
            }
            var (planFrom, planTo) = (MotionPresetClasses.Expand(play.FromClasses), MotionPresetClasses.Expand(play.ToClasses));
            var (context, slots) = ReadPlanContext(in play, planFrom, planTo);
            var drawnFrom = DrawnFrom(in play, planFrom);
            unstyled = slots.AwaitsStyles || slots.AwaitsLayout;
            var lease = paints ? OpenPaint(in play, drawnFrom, planTo) : null;
            var plan = WithoutRepeated(in play, Plan(element, drawnFrom, planTo, slots, lease, play.Seen));
            // UI Toolkit converts by the parent's border box, and a percentage is of its content box.
            if (play.BesideCurve == null) plan = MotionSpringClassParser.Keeping(plan, longhands.Union(plan.Converts));
            if (plan.IsEmpty)
            {
                return null;
            }
            driven = MotionSpringClassParser.Longhands(plan);
            var spring = Skewing(play.BesideCurve?.Spring(plan));
            var state = spring != null ? null : BesideBezier(in play, plan, delay.OffsetSec, context, drawn);
            if (spring != null)
            {
                GestureChannelMask.MarkExit(spring, play.IsExit);
                ContinueSpring(in play, spring, context, drawn);
            }
            GiveUp(element, driven, plan.SkewX != null, plan.SkewY != null, axes);
            var beside = new PendingAnimation
            {
                AnimatingElement = element, Spring = spring, Bezier = state, StartsPartWay = play.ReplacesEnter,
                IsExit = play.IsExit, Settles = play.BesideCurve != null,
                PreRollSec = play.BesideCurve == null ? 0f : Math.Max(0f, -(delay.OffsetSec + play.DelaySec
                    + StylePropertyTransition.EarliestAfterSec(play.PropertyOverrides, play.DelaySec, play.OrchestrationSec))),
            };
            MotionAxisShare.Share(State(beside)!, axes, RunningOn(element).Select(static on => State(on)!));
            AddRunning(element, beside);
            // As RewriteAfterLanding.
            Context?.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(() => ReassertRunning(element), null, null));
            return beside;
        }

        // The driver's state of what a Tween, or a Bezier with a curve beside it, leaves to it.
        private BezierTweenState BesideBezier(in VariantPlay play, MotionSpringClassParser.SpringPlan plan, float offsetSec,
            MotionSlotContext? context, MotionDrawnValues? drawn)
        {
            var state = Skewing(play.BesideCurve?.Bezier(plan));
            if (state == null)
            {
                var timing = new DrivenTweenTiming(play.DelaySec, play.DurationSec, play.Easing, play.PropertyOverrides,
                    play.OrchestrationSec);
                state = Skewing(BezierTweenDriver.CreateTween(plan, timing))!;
                state.ElapsedSec = -(timing.StartDelaySec + offsetSec);
                // What the transition's own list says.
                state.DelayBaseSec += offsetSec;
            }
            (state.AtStart, state.LeavesTransitions) = (true, true);
            GestureChannelMask.MarkExit(state, play.IsExit);
            ContinueBezier(in play, state, context, drawn);
            return state;
        }

        // play with its spring beside UI Toolkit's transitions, for a value no driver reads; null where the driver plays it
        // all.
        private VariantPlay? WithSpringBeside(in VariantPlay play, float stiffness, float damping, float mass,
            double? settleSec, DurationSpringDescription? description)
        {
            if (!CarriesBeside(in play)) return null;
            // Copied out because a lambda cannot capture an `in` parameter.
            var (defaults, overrides) = (play.PerValueDefaults, play.PropertyOverrides);
            var (delaySec, orchestrationSec) = (play.DelaySec, play.OrchestrationSec);
            return On(in play, MotionBesideCurve.OfSpring((stiffness, damping, mass), settleSec, defaults,
                plan => MotionSpringDriver.WithOverrides(
                    MotionSpringDriver.Create(plan, stiffness, damping, mass, default, settleSec, description, defaults),
                    overrides, delaySec, orchestrationSec)));
        }

        private VariantPlay? WithBezierBeside(in VariantPlay play, BezierCurve curve, float durationSec)
        {
            if (!CarriesBeside(in play) || !ValidateBezierParameters(curve.X1, curve.Y1, curve.X2, curve.Y2, durationSec))
            {
                return null;
            }
            var (overrides, delaySec, orchestrationSec) = (play.PropertyOverrides, play.DelaySec, play.OrchestrationSec);
            return On(in play, MotionBesideCurve.OfBezier(curve, durationSec,
                plan => BezierTweenDriver.WithOverrides(
                    BezierTweenDriver.Create(plan, curve.X1, curve.Y1, curve.X2, curve.Y2, durationSec), overrides, delaySec,
                    orchestrationSec)));
        }

        private static VariantPlay? On(in VariantPlay play, MotionBesideCurve? curve)
            => curve == null ? null
                : play with { BesideCurve = curve, DurationSec = curve.DurationSec, Easing = StyleEaseCurve.NearestMode(curve.Curve) };

        private VariantPlay? ExitBeside(in VariantPlay play, StyleTransitionConfig config)
        {
            if (config.Type == TransitionType.Spring && !config.LandsAtOnceAfter(play.AdditionalDelaySec))
            {
                return config.ExitSpring is { } physics
                    ? WithSpringBeside(in play, physics.Stiffness, physics.Damping, physics.Mass, null, null)
                    : WithSpringBeside(in play, config.Stiffness, config.Damping, config.Mass, config.SpringSettleSec,
                        config.SpringDescription);
            }
            return config.Type == TransitionType.Bezier ? WithBezierBeside(in play, ExitCurveOf(config), config.DurationSec) : null;
        }

        // Whether UI Toolkit's transitions can run a spring or bezier play's value no driver reads: on the panel's time, once,
        // and where no detach ends them.
        private bool CarriesBeside(in VariantPlay play)
        {
            if (!Clock.StepsOnPanelTime || play.Playback != null || play.Repeat.Count > 0f
                || (play.IsExit && InsidePinnedGhost(play.Element)))
            {
                return false;
            }
            return CarriedBeside(in play).Any;
        }

        private MotionBesideCurve.Values CarriedBeside(in VariantPlay play)
        {
            if (play.RestingClasses == null) return default;
            var shown = FromPoseShown(in play);
            var moved = MovedFromEnter(in shown);
            using var themeScope = StyleThemeTokens.Use(Context, play.Element);
            return MotionBesideCurve.Carried(play.Element, shown.FromClasses, play.ToClasses,
                moved ?? StyleTransitionHold.Moved.Between(play.Element, shown.FromClasses, play.ToClasses,
                    RestingClassesOf(play.Element)), awaitsPanel: !play.IsExit && Mounts(play.Element));
        }

        // drawn, the paint of a driven play, with the values no driver reads following it where it has any. An exit planned in
        // its element's first style pass lands its pose at once.
        private static IMotionPaintLease? Following(in VariantPlay play, IMotionPaintLease? drawn, bool follows, bool waits)
            => follows && !(play.IsExit && (waits || play.Element.panel == null))
                ? new MotionFollowedValues(play.Element, drawn) : drawn;

        // Has the swap of a driven play start what follows it.
        private (WaitingTiming Filter, WaitingTiming Backdrop)? StartFollowing(VisualElement element, PendingAnimation pending)
        {
            if (Paint(pending) is not MotionFollowedValues followed) return null;
            if (pending.Followed is not { } timed) return null;
            MotionBesideCurve.Values values;
            using (StyleThemeTokens.Use(Context, element))
            {
                values = MotionBesideCurve.Carried(element, pending.FromClasses!, pending.ToClasses!,
                    StyleTransitionHold.Moved.Between(element, pending.FromClasses!, pending.ToClasses!, RestingClassesOf(element)),
                    awaitsPanel: false);
            }
            var bindings = Context?.Host.Paint.BackdropBindings;
            if (bindings?.ContainsKey(element) == false && StyleBackdropClass.HasBackdropClass(pending.ToClasses!))
            {
                bindings[element] = BackdropFilterLayer.Attach(element, BackdropSpec.None);
            }
            var pass = pending.Spring is { } driving ? PassOf(driving) : PassOf(pending.Bezier!);
            var endSec = (float)followed.Begin(values.Longhands, bindings?.GetValueOrDefault(element)?.Layer, timed, pass,
                () => pending.Spring?.ElapsedSec ?? pending.Bezier?.OnceSec ?? 0.0);
            if (pending.Spring is { } spring) spring.FollowedEndSec = endSec;
            if (pending.Bezier is { } bezier) Outlast(bezier, endSec);
            return followed.Timing();
        }

        // Whether element is off a panel and not in the mount's tree yet.
        internal bool Mounts(VisualElement element)
        {
            if (element.panel != null) return false;
            for (var above = element; above != null; above = above.hierarchy.parent)
            {
                if (ReferenceEquals(above, Context?.ThemeRoot)) return false;
            }
            return true;
        }

        // MotionPlaySpan.HeldBy of what UI Toolkit's transitions run beside a spring or bezier play's driver, 0 for none.
        internal double BesideSpanSec(VisualElement element, StyleTransitionConfig config, string[]? fromClasses, string[]? toClasses)
        {
            var play = new VariantPlay
            {
                Element = element, FromClasses = fromClasses ?? Array.Empty<string>(),
                ToClasses = toClasses ?? Array.Empty<string>(), RestingClasses = Array.Empty<string>(),
                Repeat = config.PlayedRepeat, PropertyOverrides = config.PropertyOverrides, DelaySec = config.DelaySec,
                PerValueDefaults = config.PerValueDefaults,
            };
            var beside = config.Type == TransitionType.Spring && !config.LandsAtOnceAfter(0f)
                ? WithSpringBeside(in play, config.Stiffness, config.Damping, config.Mass, config.SpringSettleSec,
                    config.SpringDescription)
                : config.Type == TransitionType.Bezier
                    ? WithBezierBeside(in play, new BezierCurve(config.BezierX1, config.BezierY1, config.BezierX2, config.BezierY2),
                        config.DurationSec)
                    : null;
            var values = CarriedBeside(in play);
            if (beside is { } carried) return config.DelaySec + MotionPlaySpan.TransitionsEndSec(config, values, carried.DurationSec);
            return config.Type != TransitionType.Tween && values.Any ? MotionPlaySpan.FollowedSec(config, values) : 0.0;
        }

        private void StartBeside(VisualElement element, PendingAnimation beside)
        {
            if (beside.Spring != null)
            {
                StartSpringTick(element, beside, beside.PreRollSec);
                return;
            }
            StartBezierTick(element, beside, beside.PreRollSec);
        }

        // Has the completion of a play wait on for a spring beside it that rests after the transitions do.
        private bool WaitsForBeside(PendingAnimation pending, IVisualElementScheduledItem timeout)
        {
            if (pending.Beside is not { Settles: true, Settled: false } beside) return false;
            if (!RunningOn(pending.AnimatingElement!).Contains(beside)) return false;
            timeout.ExecuteLater(StyleAnimateDriver.TickMs);
            return true;
        }

        // Whether pending is beside an exit's transitions, where it stays until that exit completes, which its cancel can still
        // turn back.
        private bool StaysBeside(VisualElement element, PendingAnimation pending)
        {
            pending.Settled = true;
            return ReferenceEquals(_pendingExits.GetValueOrDefault(element)?.Beside, pending);
        }

        // Whether a pose gives a part of the element's own size and a length, which is written once a layout has measured it:
        // a swap in the frame after would find the transition no value to leave.
        private static bool MeasuresItself(in VariantPlay play)
            => Array.Exists(play.FromClasses, Measures) || Array.Exists(play.ToClasses, Measures);

        private static bool Measures(string cls) => MotionSpringClassParser.TryParseMeasuredTranslate(cls, out _);

        private static bool MayConvert(in VariantPlay play)
            => FiberNodePatcher.LonghandsOf(play.FromClasses).Union(FiberNodePatcher.LonghandsOf(play.ToClasses))
                .Overlaps(MotionSlotContext.PercentOfParent);

        // DriveBeside for an enter, and for a preset's what that does to the plays running on alone. drawn: leaves the transition
        // what it is still to start.
        private PendingAnimation? DriveBesideEnter(in VariantPlay play, bool variant,
            (long SwapMs, float OffsetSec) delay, ref MotionDrawnValues? drawn, out StyleLonghandSet driven,
            out bool unstyled)
        {
            if (!variant)
            {
                (driven, unstyled) = (StyleLonghandSet.Empty, false);
                GiveUpNamed(play.Element, play.FromClasses, play.ToClasses, transitions: true);
                return null;
            }
            var beside = DriveBeside(in play, MovedFromInterrupted(in play), delay, drawn, out driven, out unstyled);
            if (beside != null) drawn = drawn?.Only(StyleTransitionHold.Moved.Except(null, driven));
            return beside;
        }

        // before: what the play it interrupted drew, for one the first plan had nothing of.
        private void PlanBesideStyled(in VariantPlay play, PendingAnimation pending,
            (long SwapMs, float OffsetSec) delay, MotionDrawnValues? before)
        {
            var drawn = play.FromShown ? Drawn(pending.Beside) ?? before : null;
            var unstyled = pending.Beside;
            var plays = _runningOn.GetValueOrDefault(play.Element);
            if (unstyled != null && plays?.Contains(unstyled) == true)
            {
                StopRunning(play.Element, plays, unstyled, landed: false);
            }
            pending.Beside = DriveBeside(in play, null, delay, drawn, out _, out _);
        }

        // Has what the driver moved of a cancelled exit go back to where the element rests, beside the transition's own way
        // back, or stops it where there is none.
        private void TurnBack(VisualElement element, PendingAnimation beside, bool reverses)
        {
            var fromWait = TickOf(beside) == null;
            if (!RunningOn(element).Contains(beside))
            {
                return;
            }
            if (!reverses || (fromWait && !beside.StartsPartWay))
            {
                StopRunning(element, _runningOn[element], beside, landed: false);
                ReapplyMotionOwnedInlineValues(element);
                ReassertHeld(element);
                return;
            }
            beside.Settled = false;
            if (beside.Spring is { } spring)
            {
                if (fromWait) MotionSpringDriver.Halt(spring);
                MotionSpringDriver.Retarget(spring);
            }
            else
            {
                BezierTweenDriver.Retarget(beside.Bezier!, fromWait);
            }
            ReassertRunning(element);
            beside.PreRollSec = 0f;
            if (fromWait) StartBeside(element, beside);
        }

        private static bool GoesOn(PendingAnimation beside) => (TickOf(beside) ?? beside.ScheduledItem) != null;

        private static IVisualElementScheduledItem? TickOf(PendingAnimation pending)
            => pending.Spring != null ? pending.Spring.Tick : pending.Bezier!.Tick;

        private static readonly StyleLonghandSet s_transform =
            StyleLonghandSet.Of(StyleLonghand.Scale).Union(StyleLonghandSet.Of(StyleLonghand.Rotate));

        private static bool TweenDrivesSkew(in VariantPlay play, float durationSec)
            => IsPlayableDuration(durationSec)
                && (StyleSkewClass.HasSkewClass(play.FromClasses) || StyleSkewClass.HasSkewClass(play.ToClasses));

        // What the spring or bezier play pending draws, its velocity on the clock the play is shown on: a play on a
        // playback moves by its rate, and not at all while it is paused. One still to start is at rest.
        private static MotionDrawnValues? Drawn(PendingAnimation? pending)
            => pending?.Spring is { } spring ? MotionSpringDriver.Drawn(spring)
                : pending?.Bezier is { } bezier ? BezierTweenDriver.Drawn(bezier, pending.Playback?.Scale(1f) ?? (bezier.Tick == null ? 0f : 1f))
                : null;

        // An exit runs on the physics of ExitSpring where the config gives it, and then no duration-described spring.
        private void StartSpringExit(in VariantPlay play, StyleTransitionConfig config)
        {
            if (config.ExitSpring is { } physics)
            {
                StartSpringVariant(in play, physics.Stiffness, physics.Damping, physics.Mass, null, null);
                return;
            }
            StartSpringVariant(in play, config.Stiffness, config.Damping, config.Mass, config.SpringSettleSec,
                config.SpringDescription);
        }

        private static EasingMode ExitEasingOf(StyleTransitionConfig config) => config.ExitEasing ?? config.Easing;

        // The opacity a play's ring band starts at: an enter fades it in, and an exit fades it out from the rest it
        // is assumed to leave, or from what the element shows where it replaces an unfinished enter.
        private static float RingStartOf(in VariantPlay play)
            => !play.IsExit ? 0f
                : play.ReplacesEnter ? play.Shown?.Opacity?.Value ?? 1f
                : 1f;

        // Per-property overrides reach a variant exit alone.
        private static IReadOnlyList<StylePropertyTransition>? VariantOverrides(StyleTransitionConfig config, bool variant)
            => variant ? config.PropertyOverrides : null;

        private static BezierCurve ExitCurveOf(StyleTransitionConfig config)
            => config.ExitBezier ?? new BezierCurve(config.BezierX1, config.BezierY1, config.BezierX2, config.BezierY2);

        // Deferred-to-attach when off-panel, same as the spring exit.
        private void StartBezierExit(in VariantPlay play, StyleTransitionConfig config)
        {
            var curve = ExitCurveOf(config);
            StartBezierVariant(in play, curve.X1, curve.Y1, curve.X2, curve.Y2, config.DurationSec);
        }

        // What a driven play starts from in place of the values it reads off the element. A variant enter
        // interrupting a spring or bezier play where no context was read starts from the values that play drew, as a
        // spring's does (StartSpringVariant). A classic preset enter's from-classes are its own start, which Framer,
        // having no such enter, has nothing to say about; one replayed over a cancelled exit is handed that exit's, and
        // an exit is handed what PlayExit read.
        private static Func<MotionDrawnValues?> ContinuedValues(in VariantPlay play, MotionSlotContext? context,
            bool removesToClasses, Func<MotionDrawnValues?> interrupted)
        {
            var shown = play.Shown;
            return shown != null || context != null || play.IsExit || removesToClasses
                ? () => shown
                : interrupted;
        }

        // What the play pending draws, as Drawn; a play still waiting for its element's style pass has nothing drawn yet,
        // and is asked in that pass for the values it would have started from.
        private static Func<MotionDrawnValues?> Interrupted(PendingAnimation? pending)
        {
            if (pending?.PlanStart is { } planned)
            {
                return planned;
            }
            var drawn = Drawn(pending);
            return () => drawn;
        }

        // The bezier driver's half of a play, shared by a Bezier (StartBezierVariant) and a driven Tween. planFrom /
        // planTo: the classes the plan is read from, where a preset's tokens stand in for its classes. create: the
        // state for the resolved plan, null to land the classes and complete at once. startDelaySec: how long the
        // tick waits, a negative one starting it that far in.
        private void StartDriven(in VariantPlay play, string[] planFrom, string[] planTo,
            Func<MotionSpringClassParser.SpringPlan, BezierTweenState?> create, float startDelaySec,
            bool removesToClasses)
        {
            // Copied out because a local function cannot capture an `in` parameter.
            var element = play.Element;
            var fromClasses = play.FromClasses;
            var toClasses = play.ToClasses;
            var onComplete = play.OnComplete;
            var map = play.IsExit ? _pendingExits : _pendingEnters;

            // Read before the hand-off and the cancel below end the play it reads.
            var drawnByInterrupted = Interrupted(_pendingEnters.GetValueOrDefault(element));
            var follows = CarriedBeside(in play).Any;
            // The old pose comes off as the interrupted play is left to run on, or with the cancel, and the pose this play
            // starts from goes on below.
            using var shows = new StyleSwapBatch(element, Context, play.FromShown);
            LetInterruptedRunOn(in play);
            var ahead = TakeWaitedPose(in play);
            LandInline(in play, true);
            var moved = TakeMoved(in play);
            var axes = LoneAxes(in play, moved);
            var (context, slots) = ReadPlanContext(in play, planFrom, planTo);
            var waits = Waits(in play, slots, map.GetValueOrDefault(element));
            var drawnFrom = DrawnFrom(in play, planFrom);
            var paint = Following(in play, OpenPaint(in play, drawnFrom, planTo), follows, waits);
            var plan = waits ? WaitingPlan(paint)
                : WithoutRepeated(in play, WithoutRunning(in play, moved, Plan(element, drawnFrom, planTo, slots, paint, play.Seen)));
            // A bezier's invalid configuration (see ValidateBezierParameters) degrades exactly like its empty plan:
            // no state is built, so the shared "land the classes, complete immediately" branch handles it. A zero
            // duration is one such case — it completes immediately with no warning, exactly like a Tween's None.
            var interrupted = ContinuedValues(in play, context, removesToClasses, drawnByInterrupted);
            var started = play;
            BezierTweenState? Planned(MotionSpringClassParser.SpringPlan from, MotionDrawnValues? drawn)
            {
                var next = Skewing(create(from));
                GestureChannelMask.MarkExit(next, started.IsExit);
                if (next != null)
                {
                    ContinueBezier(in started, next, context, drawn);
                    next.AtStart = startDelaySec > 0f;
                }
                return next;
            }
            var state = Planned(plan, waits ? null : interrupted());
            var landsOnly = LandsLater(in play, state, waits, startDelaySec);
            if (landsOnly) state = Planned(WaitingPlan(null), null);
            TakeOver(in play, planFrom, planTo, plan, waits, axes);
            ShareAxes(element, state, axes);
            LandInline(in play, false);
            var timing = TimingReplaced(in play);
            moved = MovedOver(in play, moved, timing);
            follows = Follows(in play, paint, state != null && !landsOnly, ref moved);

            CancelPending(map, element, animateReversal: play.IsExit);

            var kept = LeaveRunning(in play, moved, timing, state != null);
            LandInline(in play, true);
            var swapsAtStart = state != null && SwapsAtStart(in play, startDelaySec, waits, follows);
            var shownClasses = ShowDrivenStart(in play, moved, ahead, swapsAtStart, state != null, out var withheld);
            shows.Dispose();

            if (state == null)
            {
                paint?.Release();
                ReassertRunning(element);
                onComplete?.Invoke();
                return;
            }

            state.LeavesTransitions = MotionFollowedValues.FollowOn(element, or: kept || follows);
            BezierTweenDriver.ApplyCurrentValues(element, state);
            ReassertRunning(element);

            var pending = new PendingAnimation
            {
                FromClasses = shownClasses,
                ToClasses = toClasses,
                RestingClasses = play.RestingClasses,
                AtOnceWaits = play.WaitSec > 0f,
                Mounts = Mounting(in play),
                AnimatingElement = element,
                Bezier = state,
                Playback = play.Playback,
                RemovesToClasses = removesToClasses,
                IsExit = play.IsExit,
                StartsPartWay = play.ReplacesEnter && !waits,
                LandsOnly = landsOnly,
                Followed = TimingFollowed(in play, follows),
            };
            if (swapsAtStart)
            {
                HoldUntilStart(in play, pending, moved, MotionSpringClassParser.Longhands(plan), withheld);
            }
            RingCoFadeCoordinator.BindRing(element, pending, RingStartOf(in play));
            state.OnSettled = onComplete;
            map[element] = pending;
            play.Playback?.Track(this, element, pending);
            RewriteAfterLanding(in play, pending);

            void ScheduleStart()
            {
                // Superseded before it ever got to start (a cancel-before-attach removed this exact pending).
                if (!map.TryGetValue(element, out var current) || !ReferenceEquals(current, pending))
                {
                    return;
                }
                pending.AwaitsStart = AwaitsStart(pending, startDelaySec);
                if (NeverStarts(startDelaySec))
                {
                    return;
                }
                SetAtOnceBehindTheWait(started, pending, PanelHostContent.TreeOf(element)!, startDelaySec);
                if (StartsNow(map, element, pending, startDelaySec))
                {
                    return;
                }

                // See StartSpringVariant for why a delayed start parks on the stable host (survives a
                // transient reorder detach) rather than element.schedule.
                var host = PanelHostContent.TreeOf(element);
                if (host == null)
                {
                    return;
                }
                pending.ScheduledItem = ScheduleDelayedStart(host, startDelaySec, pastSec =>
                {
                    if (StartsAfterDelay(map, element, pending) && !FinishesOnLanding(element, pending))
                    {
                        LandAtStart(element, pending, host);
                        StartBezierTick(element, pending, pastSec);
                    }
                });
            }

            if (waits)
            {
                var resting = OwnClasses(element, slots);
                BezierTweenState? Styled(IMotionPaintLease? lease)
                    => Planned(PlanStyled(element, planFrom, planTo, slots, lease, resting), interrupted());
                pending.PlanNow = () => PlanStyled(element, planFrom, planTo, slots, null, resting);
                pending.PlanStart = () => Styled(null) is { } start ? BezierTweenDriver.Drawn(start, 1f) : null;
                pending.PlanWaited = () =>
                {
                    var next = Styled(paint);
                    pending.LandsOnly = LandsLater(in started, next, waits: false, startDelaySec);
                    Replace(element, pending, state, next);
                };
            }
            Start(element, pending, startsBehind: startDelaySec < 0f, ScheduleStart, slots.AwaitsLayout);
        }

        // Starts the recurring spring tick on the top of the tree (PanelHostContent.TreeOf) — the stable host, mirroring the shadow co-fade
        // tick's own rationale: a recurring item survives a keyed reorder's detach/re-attach of the animating
        // element on its own (UI Toolkit pauses and reschedules it automatically), but that host is
        // already where the co-fade sampling and the rest of this pending animation's bookkeeping run, so this
        // tick shares that same stable host rather than tracking a second one. Under MotionClock.Realtime each
        // tick reads the elapsed time from the SAME clock the scheduler itself used to decide when to fire this
        // callback (TimerState.deltaTime, backed by Panel.TimeSinceStartupMs — the panel's
        // own time source, which a test's simulated panel overrides) rather than sampling a different clock
        // (e.g. Time.realtimeSinceStartupAsDouble) that could disagree with it, so the elapsed time always matches
        // what actually elapsed on the clock this tick is scheduled against. No-op if there is no host (should
        // not happen for the on-panel / already-deferred-to-attach cases this is called from, but this guards
        // rather than throws).
        private void StartSpringTick(VisualElement element, PendingAnimation pending, float preRollSec = 0f)
        {
            var state = pending.Spring;
            if (state == null)
            {
                return;
            }
            var host = PanelHostContent.TreeOf(element);
            if (host == null)
            {
                return;
            }

            // The spring's own physics tick is now live — start sampling the caster's opacity each frame
            // (StartRingCoFadeTick) so a co-faded ring band tracks it exactly like a tween's, from the same
            // moment its CSS transition would have started firing.
            RingCoFadeCoordinator.StartRingCoFadeTick(pending);

            for (var remaining = preRollSec; remaining > 0f; remaining -= PreRollStepSec)
            {
                if (MotionSpringDriver.Step(element, state, Math.Min(remaining, PreRollStepSec)) && !StaysBeside(element, pending))
                {
                    FinishSpring(element, pending, state);
                    return;
                }
            }

            var clock = Clock;
            var lastSec = clock.NowSec;
            state.Tick = host.schedule.Execute((TimerState ts) =>
            {
                var dt = clock.StepSince(ref lastSec, ts);
                if (dt <= 0f)
                {
                    return;
                }
                if (pending.Playback != null)
                {
                    StepOnPlayback(element, pending, dt);
                    return;
                }

                if (MotionSpringDriver.Step(element, state, dt) && !StaysBeside(element, pending))
                {
                    FinishSpring(element, pending, state);
                }
            }).Every(StyleAnimateDriver.TickMs);
        }

        private const float PreRollStepSec = StyleAnimateDriver.TickMs / 1000f;

        // A clock other than the panel's counts the delay itself, polled at the tick cadence, so a clock that
        // holds still holds the delay too rather than letting it run out on the panel's time. start takes how far
        // past the delay the play already is when it fires, which its first step carries.
        private IVisualElementScheduledItem ScheduleDelayedStart(VisualElement host, float delaySec, Action<float> start)
        {
            var clock = Clock;
            if (clock.StepsOnPanelTime)
            {
                var scheduled = host.schedule.Execute((TimerState ts) =>
                    start(Math.Max(0f, (ts.now - ts.start) / 1000f - delaySec)));
                scheduled.ExecuteLater((long)(delaySec * 1000));
                return scheduled;
            }
            var startSec = clock.NowSec;
            IVisualElementScheduledItem? polling = null;
            polling = host.schedule.Execute(() =>
            {
                var pastSec = clock.NowSec - startSec - delaySec;
                if (pastSec < 0d)
                {
                    return;
                }
                polling!.Pause();
                start((float)pastSec);
            }).Every(StyleAnimateDriver.TickMs);
            return polling;
        }

        private void FinishSpring(VisualElement element, PendingAnimation pending, MotionSpringState state)
        {
            StopWaiting(element, pending);
            state.Tick?.Pause();
            state.Tick = null;
            if (MotionSpringDriver.EndsAtFrom(state))
            {
                // Held as FinishBezier holds a bezier play that ends on its from-values.
                RingCoFadeCoordinator.HoldRingCoFade(pending);
                state.OnSettled?.Invoke();
                return;
            }
            if (EndRunning(element, pending))
            {
                return;
            }
            // Removes this entry from whichever of the two bookkeeping maps currently owns it — ordinarily
            // the map this play was started into, but an exit-cancel reversal hand-off (CancelPending) can
            // have MOVED it into _pendingEnters since then, so both are probed rather than assuming the
            // original one still holds it.
            if (!RemoveIfCurrent(_pendingExits, element, pending))
            {
                RemoveIfCurrent(_pendingEnters, element, pending);
            }
            // Target is at rest now — stop the co-fade and release the band's inline opacity (a no-op when
            // this element carries none, the common case).
            RingCoFadeCoordinator.EndRingCoFade(pending);
            MotionSpringDriver.ClearInlineOverrides(element, state, landed: true);
            StyleAnimationClassUtils.Rest(element, pending.ToClasses, Context);
            ReapplyMotionOwnedInlineValues(element);
            ReassertHeld(element);
            state.OnSettled?.Invoke();
        }

        // The bezier sibling of StartSpringTick: identical recurring-tick shape (same stable-host and
        // same-clock deltaTime rationale — see StartSpringTick), stepping the fixed-duration bezier tween instead
        // of the spring's physics and finalizing once BezierTweenDriver.Step reports elapsed has reached the
        // duration rather than a dynamic settle. No-op if there is no host (guards rather than throws).
        private void StartBezierTick(VisualElement element, PendingAnimation pending, float preRollSec = 0f)
        {
            var state = pending.Bezier;
            if (state == null)
            {
                return;
            }
            var host = PanelHostContent.TreeOf(element);
            if (host == null)
            {
                return;
            }

            RingCoFadeCoordinator.StartRingCoFadeTick(pending);

            if (preRollSec > 0f && BezierTweenDriver.Step(element, state, preRollSec) && !StaysBeside(element, pending))
            {
                FinishBezier(element, pending, state);
                return;
            }

            var clock = Clock;
            var lastSec = clock.NowSec;
            state.Tick = host.schedule.Execute((TimerState ts) =>
            {
                var dt = clock.StepSince(ref lastSec, ts);
                if (dt <= 0f)
                {
                    return;
                }
                if (pending.Playback != null)
                {
                    StepOnPlayback(element, pending, dt);
                    return;
                }

                if (BezierTweenDriver.Step(element, state, dt) && !StaysBeside(element, pending))
                {
                    FinishBezier(element, pending, state);
                }
            }).Every(StyleAnimateDriver.TickMs);
        }

        private void FinishBezier(VisualElement element, PendingAnimation pending, BezierTweenState state)
        {
            StopWaiting(element, pending);
            state.Tick?.Pause();
            state.Tick = null;
            if (BezierTweenDriver.EndsAtFrom(state))
            {
                // The classes the play landed are its to-pose, so clearing the inline values would jump the element
                // there. The play stays registered holding its from-values, and its ring band the opacity they
                // leave, until a cancel releases them as it releases a running play's.
                RingCoFadeCoordinator.HoldRingCoFade(pending);
                state.OnSettled?.Invoke();
                return;
            }
            if (EndRunning(element, pending))
            {
                return;
            }
            // Probe both maps, not just the one this play started into: an exit-cancel reversal hand-off
            // (CancelPending) can have MOVED it into _pendingEnters since then (same as the spring path).
            if (!RemoveIfCurrent(_pendingExits, element, pending))
            {
                RemoveIfCurrent(_pendingEnters, element, pending);
            }
            RingCoFadeCoordinator.EndRingCoFade(pending);
            if (pending.RemovesToClasses)
            {
                StyleAnimationClassUtils.RemoveClasses(element, pending.ToClasses, ctx: Context);
            }
            BezierTweenDriver.ClearInlineOverrides(element, state, landed: true);
            StyleAnimationClassUtils.Rest(element, pending.ToClasses, Context);
            ReapplyMotionOwnedInlineValues(element);
            ReassertHeld(element);
            state.OnSettled?.Invoke();
        }

        // A play on a playback starts on the playback's time, less its delay, so a delay is waited out in the tick,
        // where a pause holds it and a rate stretches it as in a Framer Motion sequence's timeline.
        private void StartOnPlayback(VisualElement element, PendingAnimation pending, float delaySec)
        {
            pending.PlayTimeSec = -delaySec;
            if (SeekOnPlayback(element, pending))
            {
                Finish(element, pending);
                return;
            }
            if (pending.Spring != null)
            {
                StartSpringTick(element, pending);
            }
            else
            {
                StartBezierTick(element, pending);
            }
        }

        // A frame of a play on a playback: its time moves by the playback's share of the frame.
        private void StepOnPlayback(VisualElement element, PendingAnimation pending, float dtSec)
        {
            var stepSec = pending.Playback!.Scale(dtSec);
            if (stepSec == 0f)
            {
                if (pending.Spring != null)
                {
                    MotionSpringDriver.Halt(pending.Spring);
                }
                return;
            }
            pending.PlayTimeSec += stepSec;
            if (SeekOnPlayback(element, pending))
            {
                Finish(element, pending);
            }
        }

        // Writes the play at its time and reports whether that time has reached its end. Inside its delay it holds
        // its from-values and has not.
        private bool SeekOnPlayback(VisualElement element, PendingAnimation pending)
        {
            var inDelay = pending.PlayTimeSec < 0f;
            if (inDelay && pending.PlayTimeSec >= pending.WaitedAtSec) pending.SetWaited?.Invoke();
            if (!inDelay) LandAtStart(element, pending, PanelHostContent.TreeOf(element));
            var timeSec = Math.Max(0f, pending.PlayTimeSec);
            var done = pending.Spring != null
                ? MotionSpringDriver.SeekTo(element, pending.Spring, timeSec, pending.Playback!.Scale(1f))
                : BezierTweenDriver.SeekTo(element, pending.Bezier!, timeSec);
            return (done || pending.LandsOnly) && !inDelay;
        }

        private void Finish(VisualElement element, PendingAnimation pending)
        {
            // A waiting play whose plan turns out to move nothing ends with its delay still to run.
            LandAtStart(element, pending, PanelHostContent.TreeOf(element));
            // A play ending on its from-values stays registered holding them (FinishBezier, FinishSpring), so it
            // stays listed for the cancel or the reseed that releases them.
            var holdsFromValues = pending.Spring != null
                ? MotionSpringDriver.EndsAtFrom(pending.Spring)
                : BezierTweenDriver.EndsAtFrom(pending.Bezier!);
            if (!holdsFromValues)
            {
                pending.Playback?.Untrack(pending);
            }
            if (pending.Spring != null)
            {
                FinishSpring(element, pending, pending.Spring);
            }
            else
            {
                FinishBezier(element, pending, pending.Bezier!);
            }
        }

        // Framer Motion's cancel(): the play returns to its time-0 values, its starting ones, and stops there with
        // no completion. It leaves the enter map for _held, its inline values and its ring co-fade kept, so the
        // next play on the element starts from those values (StartFromHeld) and a later play of no duration,
        // a reseed or a teardown takes them off (ReleaseHeld).
        internal void CancelPlay(VisualElement element, object play)
        {
            if (!_pendingEnters.TryGetValue(element, out var pending) || !ReferenceEquals(pending, play))
            {
                return;
            }
            _pendingEnters.Remove(element);
            pending.WaitedItem?.Pause();
            pending.ScheduledItem?.Pause();
            // A play waiting for its style pass still has that pass to give it the values it is held at.
            if (pending.PlanWaited == null) StopWaiting(element, pending);
            pending.Spring?.Tick?.Pause();
            pending.Bezier?.Tick?.Pause();
            // An element holds one play: an earlier held one, which this play took the channels it names from,
            // gives up the rest too rather than staying on with no entry to release it by.
            ReleaseHeld(element);
            LandAtStart(element, pending, PanelHostContent.TreeOf(element));
            SeekToStart(element, pending);
            if (pending.Bezier != null)
            {
                BezierTweenDriver.NarrowSuspension(element, pending.Bezier);
            }
            _held[element] = pending;
        }

        // Decides again which of the element's own transitions its running plays take out, after a class patch that
        // may have started or stopped declaring one over what they write.
        internal void ResyncTransitions(VisualElement element)
        {
            ResyncTransitions(_pendingEnters, element);
            ResyncTransitions(_pendingExits, element);
            ResyncTransitions(_held, element);
            foreach (var running in RunningOn(element))
            {
                GestureChannelMask.ResyncNarrowing(element, State(running)!);
            }
        }

        private static void ResyncTransitions(Dictionary<VisualElement, PendingAnimation> map, VisualElement element)
        {
            if (map.TryGetValue(element, out var pending) && pending.Bezier is not { Easing: not null }
                && State(pending) is { } state)
            {
                GestureChannelMask.ResyncNarrowing(element, state);
            }
        }

        // A held play's values are the ones the element's next Spring or Bezier play on the channels both drive
        // starts from, as Framer Motion's next animation starts from where a cancelled one left its value.
        private MotionSpringClassParser.SpringPlan StartFromHeld(VisualElement element,
            MotionSpringClassParser.SpringPlan plan, string[]? fromClasses, string[]? toClasses)
        {
            if (!_held.TryGetValue(element, out var held))
            {
                return plan;
            }
            var start = HeldValues(held);
            HandOver(element, held, plan, start, fromClasses, toClasses);
            return MotionSpringClassParser.StartingFrom(plan, start);
        }

        private static MotionSpringClassParser.SpringPlan HeldValues(PendingAnimation held)
            => held.Spring != null
                ? MotionSpringDriver.StartValues(held.Spring)
                : BezierTweenDriver.StartValues(held.Bezier!);

        // The held play gives up the channels the starting play's classes name and keeps the rest where the cancel
        // left them, as a Framer Motion value no later animation touches stays there. Translate is one style for
        // both axes, so where the play names one axis alone the pair stays held, that axis at where the play lands
        // it, for ReassertHeld to write back once the play has finished.
        private void HandOver(VisualElement element, PendingAnimation held, MotionSpringClassParser.SpringPlan plan,
            MotionSpringClassParser.SpringPlan start, string[]? fromClasses, string[]? toClasses)
        {
            using var themeScope = StyleThemeTokens.Use(Context, element);
            var named = FiberNodePatcher.LonghandsOf(fromClasses ?? Array.Empty<string>())
                .Union(FiberNodePatcher.LonghandsOf(toClasses ?? Array.Empty<string>()));
            if (held.Spring != null)
            {
                MotionSpringDriver.ReleaseChannels(element, held.Spring, named);
            }
            else
            {
                BezierTweenDriver.ReleaseChannels(element, held.Bezier!, named);
            }
            if (start.TranslateX != null && plan.LoneTranslate != null)
            {
                var (axis, to) = plan.LoneTranslate.Value;
                var (x, y) = axis == SpringAxis.TranslateX
                    ? (new Length(to, plan.TranslateXUnit), new Length(start.TranslateY!.Value.from, start.TranslateYUnit))
                    : (new Length(start.TranslateX.Value.from, start.TranslateXUnit), new Length(to, plan.TranslateYUnit));
                if (held.Spring != null)
                {
                    MotionSpringDriver.HoldTranslate(held.Spring, x, y);
                }
                else
                {
                    BezierTweenDriver.HoldTranslate(held.Bezier!, x, y);
                }
            }
            if (HeldValues(held).IsEmpty)
            {
                ReleaseHeld(element);
            }
        }

        private static void SeekToStart(VisualElement element, PendingAnimation pending)
        {
            if (pending.Spring != null)
            {
                MotionSpringDriver.SeekTo(element, pending.Spring, 0f, timeScale: 0f);
            }
            else
            {
                BezierTweenDriver.SeekTo(element, pending.Bezier!, 0f);
            }
        }

        // Takes a held play's values off its element, which then shows the pose its classes name.
        private void ReleaseHeld(VisualElement element)
        {
            if (!_held.Remove(element, out var held))
            {
                return;
            }
            StopWaiting(element, held);
            RingCoFadeCoordinator.EndRingCoFade(held);
            if (held.Spring != null)
            {
                MotionSpringDriver.ClearInlineOverrides(element, held.Spring);
            }
            else
            {
                BezierTweenDriver.ClearInlineOverrides(element, held.Bezier!);
            }
            StyleAnimationClassUtils.Rest(element, held.ToClasses, Context);
            ReapplyMotionOwnedInlineValues(element);
            held.Playback!.Untrack(held);
        }

        // ReleaseHeld for `play`, where it is still the element's held play.
        internal void ReleaseHeldPlay(VisualElement element, object play)
        {
            if (_held.TryGetValue(element, out var held) && ReferenceEquals(held, play))
            {
                ReleaseHeld(element);
            }
        }

        // What a play on element between fromClasses and toClasses is planned against, read before its swap lands;
        // MotionPlaySpan reads it too, so a span counts the channels the play has.
        internal MotionSlotContext SlotContext(VisualElement element, string[]? fromClasses, string[]? toClasses)
        {
            var slots = ReadSlotContext(element, fromClasses, toClasses)
                ?? MotionSlotContext.ReadImportant(element, fromClasses, toClasses, Context);
            (slots.RestingSkew, slots.OwnSkew) = (RestingSkew(element), OwnSkew(element));
            return slots;
        }

        // The angles the element's classes resolve its skew to, which a play's skew channels run toward or away from.
        private (float X, float Y) RestingSkew(VisualElement element)
        {
            if (Context?.Host.Paint.SkewDriven.TryGetValue(element, out var resting) == true)
            {
                return resting;
            }
            return SkewOn(element);
        }

        private (float X, float Y) OwnSkew(VisualElement element)
        {
            if (Context?.MotionNodes.GetValueOrDefault(element) is not { } motion) return RestingSkew(element);
            var (x, y) = StyleSkewClass.WrittenAngles(motion.ClassNames);
            return (x ?? 0f, y ?? 0f);
        }

        private static (float X, float Y) SkewOn(VisualElement element)
            => AuthoredTransform.TryGetSkew(element, out var x, out var y) ? (x, y) : default;

        private FiberSkewApplier? _skewDriver;

        private MotionSpringState? Skewing(MotionSpringState? state)
        {
            if (state != null) state.Skew = SkewDriver;
            return state;
        }

        private BezierTweenState? Skewing(BezierTweenState? state)
        {
            if (state != null) state.Skew = SkewDriver;
            return state;
        }

        private FiberSkewApplier? SkewDriver => Context == null ? null : _skewDriver ??= new FiberSkewApplier(Context);

        // What the plan of play reads the element's slots from: ReadSlotContext's, or where that is null the important ones.
        private (MotionSlotContext? Context, MotionSlotContext Slots) ReadPlanContext(in VariantPlay play,
            string[] fromClasses, string[] toClasses)
        {
            var context = ReadSlotContext(play.Element, fromClasses, toClasses);
            var slots = context ?? MotionSlotContext.ReadImportant(play.Element, fromClasses, toClasses, Context);
            slots.ForExit = play.IsExit;
            slots.FromRest = play.ReplacesEnter;
            (slots.RestingSkew, slots.OwnSkew) = (RestingSkew(play.Element), OwnSkew(play.Element));
            slots.ShownSkew = play.ShownSkew;
            return (context, slots);
        }

        // Null off a panel, which the spring and bezier starts read as a play to continue from the values drawn and
        // inherit no native velocity; SlotContext stands ReadImportant's in for it in the plan alone.
        // The poses of an element on a panel that no style pass has reached yet have the panel's styles applied first,
        // except by a render still under way: that would leave the panel styled where the render is given up. A span is
        // read again ahead of that render's ops (MotionOrchestrationWait.HeldSec).
        private MotionSlotContext? ReadSlotContext(VisualElement element, string[]? fromClasses, string[]? toClasses)
        {
            var context = Read();
            if (ChildListWrites.IsRecording || context == null || !AwaitsStyles(element, context))
            {
                return context;
            }
            FiberLayoutReflow.TryApplyStyles(element.panel);
            StyleCustomProperties.ReresolveInline(element);
            return Read();

            MotionSlotContext? Read() => MotionSlotContext.Read(element, fromClasses, toClasses,
                slot => DrivenByRunningPlay(element, slot), slot => DrivenByLivePlay(element, slot), Context);
        }

        // Whether context, read for element, gives way to one read once a style pass has reached the element.
        internal bool AwaitsStyles(VisualElement element, MotionSlotContext context)
            => element.panel != null && (context.AwaitsStyles || WaitsForStyles(element));

        private bool WaitsForStyles(VisualElement element)
            => _pendingEnters.GetValueOrDefault(element)?.PlanWaited != null
                || _pendingExits.GetValueOrDefault(element)?.PlanWaited != null;

        // A held play counts, so the slots it holds read as its values rather than as resting inline holders.
        private bool DrivenByRunningPlay(VisualElement element, ArbitraryProperty slot)
            => DrivenByLivePlay(element, slot) || Drives(_held.GetValueOrDefault(element), slot);

        private bool DrivenByLivePlay(VisualElement element, ArbitraryProperty slot)
            => Drives(_pendingEnters.GetValueOrDefault(element), slot) || Drives(_pendingExits.GetValueOrDefault(element), slot)
                || (_runningOn.TryGetValue(element, out var plays) && plays.Exists(running => Drives(running, slot)));

        private static bool Drives(PendingAnimation? pending, ArbitraryProperty slot)
        {
            if (pending == null)
            {
                return false;
            }
            var longhands = StyleArbitraryLonghands.Of(slot);
            if (pending.Spring is { } spring)
            {
                return DrivesAxis(slot, spring.Opacity, spring.TranslateX, spring.TranslateY, spring.Scale, spring.Rotate)
                    || (spring.Colors?.Exists(c => StyleArbitraryLonghands.Of(c.Property).Overlaps(longhands)) ?? false)
                    || (spring.Lengths?.Exists(l => StyleArbitraryLonghands.Of(l.Property).Overlaps(longhands)) ?? false);
            }
            if (pending.Bezier is { } bezier)
            {
                return DrivesAxis(slot, bezier.Opacity, bezier.TranslateX, bezier.TranslateY, bezier.Scale, bezier.Rotate)
                    || (bezier.Colors?.Exists(c => StyleArbitraryLonghands.Of(c.Property).Overlaps(longhands)) ?? false)
                    || (bezier.Lengths?.Exists(l => StyleArbitraryLonghands.Of(l.Property).Overlaps(longhands)) ?? false);
            }
            return false;
        }

        // Same ownership rule as MotionSpringClassParser.PairTranslate.
        private static bool DrivesAxis(ArbitraryProperty slot, object? opacity, object? translateX, object? translateY,
            object? scale, object? rotate)
            => (slot == ArbitraryProperty.Opacity && opacity != null)
                || ((slot == ArbitraryProperty.TranslateX || slot == ArbitraryProperty.TranslateY)
                    // MUTANT_SURVIVES(equivalent, logic): scheduler translates are paired by Resolve and created and released together by both drivers.
                    && (translateX != null || translateY != null))
                || (slot == ArbitraryProperty.Scale && scale != null)
                || (slot == ArbitraryProperty.Rotate && rotate != null);

        // Removes element's entry from map, but only when it is STILL exactly pending (a later cancel/supersede
        // may have already replaced or removed it) — the identity check a settled tick and a cancelled play both
        // need before touching a map entry that might no longer be theirs. Returns whether it removed anything,
        // so a caller checking more than one candidate map (see StartSpringTick) can stop at the first hit.
        private static bool RemoveIfCurrent(Dictionary<VisualElement, PendingAnimation> map, VisualElement element, PendingAnimation pending)
        {
            if (map.TryGetValue(element, out var current) && ReferenceEquals(current, pending))
            {
                map.Remove(element);
                return true;
            }
            return false;
        }

        // A driver's ClearInlineOverrides (spring or bezier) nulls whichever style slots it wrote, letting the
        // cascade take back over — but a class the element still carries can OWN one of those same slots as a
        // resolver-applied inline value with no USS rule behind it at all (translate-x-4, translate-x-[100px],
        // opacity-[.5], w-[240px], bg-[#fff] — see MotionSpringClassParser's own scope
        // note: translate has no USS form whatsoever), so clearing the slot loses that value instead of letting
        // it fall back to a cascade rule that does not exist. DiffClassList only re-applies such a value when a
        // class REMOVAL triggers it; nothing removes a class here (the swap already landed its classes back
        // when the motion started), so nobody else re-asserts it. Re-read the element's OWN current class list
        // and re-apply whatever inline-resolved values it still names, mirroring
        // FiberAnimateMotionApplier.RestoreSharedInlineSlot's identical problem for the animate-* motions.
        // Driver-agnostic (takes only the element, reads its own class list), so both the spring and bezier
        // settle/cancel paths share it.
        private static void ReapplyMotionOwnedInlineValues(VisualElement element)
        {
            List<string>? classes = null;
            foreach (var cls in element.GetClasses())
            {
                (classes ??= new List<string>()).Add(cls);
            }
            if (classes != null)
            {
                FiberNodePatcher.ReapplyArbitraryValues(element, classes.ToArray());
            }
            SilhouetteFaceStash.Retake(element);
        }

        // Writes the element's held play's values, and those of the plays running on beside its own, back over whatever wrote
        // the same inline slots since: another
        // play's clear and ReapplyMotionOwnedInlineValues as it finishes or is stopped, translate's other axis
        // included, or a hover:, focus: or other variant payload (StyleVariantPayload.Apply), so the element shows
        // what the next play will start from, as it does while a play runs.
        internal void ReassertHeld(VisualElement element)
        {
            if (_held.TryGetValue(element, out var held))
            {
                SeekToStart(element, held);
            }
            ReassertRunning(element);
        }

        // Cancels the exit animation on the given element and removes the applied CSS classes; the
        // element reverses toward its resting classes with the transition kept alive (the inline
        // transition styles are cleared only after the reversal has run its course).
        // restingClasses: what a variant exit's cancel restores in place of the resting classes the exit started
        // from, for a caller that has re-applied the element's resting state since; keptClasses: the classes that
        // resting state carries, which the cancel leaves on the element, or puts back where the exit's swap
        // removed them, rather than removing with the exit's.
        public void CancelExit(VisualElement element, string[]? restingClasses = null, string[]? keptClasses = null)
        {
            if (_pendingExits.ContainsKey(element)) _exitPoses.Remove(element);
            CancelPending(_pendingExits, element, animateReversal: true, restingOverride: restingClasses,
                keptClasses: keptClasses);
        }

        // Cancels the exit animation on an element being torn down for good (pool return / disposal) — never
        // hands off to a reversal, regardless of whether the element is still attached at the moment this
        // runs. FiberElementCleaner releases scheduler resources BEFORE the caller physically detaches the
        // element (DOM operations are the caller's own job), so element.panel can still be non-null here even
        // though the element is on its way to the pool. An ordinary CancelExit's reversal hand-off assumes the
        // element keeps living: for a spring, it re-adds a live entry into the enter map whose recurring,
        // panel-root-scheduled tick keeps calling MotionSpringDriver.Step and writing inline styles — nothing
        // ever calls CancelEnter on this element again to catch that re-added entry, so it would otherwise
        // keep corrupting whatever the pooled element is reused for next.
        public void CancelExitForTeardown(VisualElement element)
        {
            CancelPending(_pendingExits, element, animateReversal: true, forTeardown: true);
            // A held play's values would otherwise go to the pool with the element.
            ReleaseHeld(element);
            StopKeeping(element);
            StopRunning(element);
            _interruptedEnters.Remove(element);
            _exitPoses.Remove(element);
        }

        // The pose each element's last exit went to, which stays on it once that exit has completed.
        private readonly Dictionary<VisualElement, string[]> _exitPoses = new();

        internal string[]? TakeExitPose(VisualElement element)
            => _exitPoses.Remove(element, out var classes) ? classes : null;

        // Cancels the enter animation on the given element and removes the applied CSS classes and inline styles.
        // An enter whose element no style pass has reached is given that pass first, for the exit that replaces it to start
        // from what it shows or draws there; teardown: no exit follows. runsOn: a driven enter goes on with what no play
        // since moves (LetRunOn).
        public void CancelEnter(VisualElement element, bool teardown = false, bool runsOn = false)
        {
            if (!teardown && element.panel != null && (WaitsForStyles(element)
                || (_pendingEnters.ContainsKey(element) && StyleInitialized(element) == false)))
            {
                FiberLayoutReflow.TryApplyStyles(element.panel);
            }
            var waits = runsOn && element.panel != null;
            runsOn = runsOn && (!_pendingEnters.TryGetValue(element, out var pending) || CanRunOn(element, pending));
            if (ReadInterrupted(element, runsOn) is { } interrupted) _interruptedEnters[element] = interrupted;
            if (waits)
            {
                LetBesideWait(element);
                LetPaintWait(element);
            }
            CancelPending(_pendingEnters, element, runsOn: runsOn);
            if (!teardown) return;
            StopRunning(element);
            _covered.Remove(element);
        }

        // What starts as the commit ends of a cancelled enter's filter and backdrop-filter, by element.
        private readonly Dictionary<VisualElement, WaitingPaint> _waitingPaint = new();

        private sealed class WaitingPaint
        {
            public BackdropBinding? Backdrop;
            public WaitingTiming? FilterTiming;
            public WaitingTiming? BackdropTiming;
        }

        // Leaves the filter and the backdrop-filter that the cancel of an enter ahead of its swap puts back to the commit's
        // end, when the exit that replaces it has said what times them (TimeWaitingPaint) and its inline values have landed.
        private void LetPaintWait(VisualElement element)
        {
            var pending = _pendingEnters.GetValueOrDefault(element);
            if (pending is not { ShowsFromClasses: true, RestingClasses: { } resting } || Context is not { } context) return;
            if (_waitingPaint.ContainsKey(element)) return;
            var bindings = context.Host.Paint.BackdropBindings;
            if (!bindings.ContainsKey(element) && StyleBackdropClass.HasBackdropClass(resting))
            {
                bindings[element] = BackdropFilterLayer.Attach(element, BackdropSpec.None);
            }
            var backdrop = bindings.GetValueOrDefault(element);
            var filters = StyleFilterTransitionDriver.BeginSwap(element, starts: true);
            var paint = new WaitingPaint { Backdrop = backdrop?.Layer.BeginSwap(starts: true) == true ? backdrop : null };
            _waitingPaint[element] = paint;
            context.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(() =>
            {
                _waitingPaint.Remove(element);
                if (filters) StyleFilterTransitionDriver.EndSwap(element, paint.FilterTiming);
                if (paint.Backdrop == null || bindings.GetValueOrDefault(element) != paint.Backdrop) return;
                BackdropFilterLayer.EndSwap(paint.Backdrop, paint.BackdropTiming);
            }, null, null));
        }

        // Has what an exit leaves of the filter and the backdrop-filter of the enter it replaces start when that enter's swap
        // was due.
        private void TimeWaitingPaint(in VariantPlay play)
        {
            if (!_waitingPaint.TryGetValue(play.Element, out var paint)) return;
            if (play.Replaced is not { FromClasses: { } from, RestingClasses: { } to, Timing: { AllProperties: true } enter })
            {
                return;
            }
            StyleTransitionHold.Moved left;
            using (StyleThemeTokens.Use(Context, play.Element))
            {
                left = StyleTransitionHold.Moved.Between(play.Element, from, to, RestingClassesOf(play.Element));
            }
            var moved = MovedFromEnter(in play)!;
            if (left.Filter && !moved.Filter) paint.FilterTiming = TimingOf(in enter, "filter");
            if (left.Backdrop && !moved.Backdrop) paint.BackdropTiming = TimingOf(in enter, "backdrop-filter");
        }

        private static WaitingTiming TimingOf(in TweenSpec enter, string property)
        {
            var entry = property == "filter"
                ? DrivenTweenTiming.LastNaming(enter.PropertyOverrides, StyleLonghandSet.Of(StyleLonghand.Filter)) : null;
            var easing = entry?.EasingOrDefault ?? enter.Easing;
            if (entry is { } own)
            {
                return new WaitingTiming(own.DurationOrDefaultSec, own.OwnDelaySec(enter.OrchestrationSec) + enter.DelayOffsetSec,
                    easing, MotionEasing.FunctionOf(easing, accelerated: true));
            }
            return new WaitingTiming(enter.DurationSec, enter.DelaySec + enter.DelayOffsetSec, easing,
                enter.Curve ?? MotionEasing.FunctionOf(easing, property == "filter" && enter.Repeat.KeepsWebAnimations));
        }

        // Has what the driver moves of a tween enter cancelled before its swap start when that swap was due.
        private void LetBesideWait(VisualElement element)
        {
            if (_pendingEnters.GetValueOrDefault(element) is not { SwapAhead: true } pending) return;
            pending.PlanBeside?.Invoke();
            if (pending.Beside is not { } beside) return;
            var start = PanelHostContent.TreeOf(element)!.schedule.Execute(() => StartBeside(element, beside));
            beside.ScheduledItem = start;
            var leftSec = pending.SwapSec - StyleTransitionInterpolation.Now(element);
            if (double.IsPositiveInfinity(leftSec)) start.Pause();
            else start.ExecuteLater(leftSec > 0.0 ? (long)(leftSec * 1000.0) : 0L);
        }

        // Has what an Animator writes of longhands on element run on as a play's driver does, for the play starting now to take
        // from there. translate: ScopedValues.Take's.
        private bool TakeScoped(VisualElement element, StyleLonghandSet longhands, ArbitraryProperty? translate)
        {
            if (element.panel == null || ScopedValues.Take(element, longhands, translate) is not { } state) return false;
            AddRunning(element, new PendingAnimation { AnimatingElement = element, Bezier = state });
            return true;
        }

        private bool TakeScopedForEnter(VisualElement element, bool fromShown, string[]? fromClasses, string[]? toClasses)
        {
            if (!fromShown) return false;
            StyleLonghandSet named;
            ArbitraryProperty? translate;
            using (StyleThemeTokens.Use(Context, element))
            {
                var (from, to) = StyleTransitionHold.Moved.DifferingClasses(element, fromClasses ?? Array.Empty<string>(),
                    toClasses ?? Array.Empty<string>());
                named = FiberNodePatcher.LonghandsOf(from).Union(FiberNodePatcher.LonghandsOf(to));
                translate = StyleTransitionHold.Moved.TranslateAxisOf(element, from.Concat(to));
            }
            return TakeScoped(element, named, translate);
        }

        // For the play of a Motion a V.Activity shows again, from the classes returned: from, or what an Animator left where
        // the play goes on from what was shown. BesideAnAxis: an Animator left the other axis of the translate the play moves,
        // which a play from what the element shows leaves there.
        internal (string[] From, bool BesideAnAxis) TakeScopedForShow(VisualElement element, string[] from, string[] to, bool goesOn)
        {
            if (!TakeScopedForEnter(element, fromShown: true, from, to) || !goesOn) return (from, false);
            var running = _runningOn[element][^1];
            var shown = Drawn(running)!;
            var fed = running.Bezier!.Fed;
            if (fed == ArbitraryProperty.TranslateX) shown.TranslateX = null;
            if (fed == ArbitraryProperty.TranslateY) shown.TranslateY = null;
            var pose = MotionPoseSpelling.Of(shown);
            var spelled = FiberNodePatcher.LonghandsOf(pose.ToArray());
            using var themeScope = StyleThemeTokens.Use(Context, element);
            pose.AddRange(from.Where(cls => !FiberNodePatcher.LonghandsOf(new[] { cls }).Overlaps(spelled) || IsFed(cls)));
            return (pose.ToArray(), fed != null);

            bool IsFed(string cls) => fed != null && StyleTransitionHold.Moved.TranslateAxisOf(element, new[] { cls }) == fed;
        }

        private void TakeScopedForExit(VisualElement element, string[] toClasses)
        {
            StyleLonghandSet named;
            ArbitraryProperty? translate;
            using (StyleThemeTokens.Use(Context, element))
            {
                named = FiberNodePatcher.LonghandsOf(MotionPresetClasses.Expand(toClasses));
                translate = StyleTransitionHold.Moved.TranslateAxisOf(element, toClasses);
            }
            if (!TakeScoped(element, named, translate)) return;
            var drawn = Drawn(_runningOn[element][^1])!;
            _interruptedEnters[element] = _interruptedEnters.GetValueOrDefault(element) is { } enter
                ? enter.Over(drawn)
                : ReadInterrupted(element, runsOn: true)!;
        }

        // What the enter unfinished on element leaves to a play in its place, null where there is none. runsOn: CancelEnter's.
        private InterruptedEnter? ReadInterrupted(VisualElement element, bool runsOn)
        {
            if (_pendingEnters.TryGetValue(element, out var pending))
            {
                var own = Drawn(pending);
                var drawn = DrawnByRunning(element, own);
                return new InterruptedEnter
                {
                    Drawn = drawn,
                    Shown = own != null ? drawn : OnScreen(element)?.With(drawn) ?? drawn,
                    Driven = own != null,
                    RunsOn = runsOn || _runningOn.ContainsKey(element),
                    FromClasses = pending.ShowsFromClasses ? pending.FromClasses : null,
                    RestingClasses = pending.RestingClasses,
                    Seen = MotionShownToEnd.On(element),
                    Timing = TimingLeft(element, pending) ?? KeptSpec(element),
                };
            }
            if (!runsOn || (!_runningOn.ContainsKey(element) && !_keptTimings.ContainsKey(element)))
            {
                return null;
            }
            var ran = DrawnByRunning(element, null);
            return new InterruptedEnter
            {
                Drawn = ran, Shown = OnScreen(element)?.With(ran) ?? ran, Driven = ran != null, RunsOn = ran != null,
                Timing = KeptSpec(element), Seen = MotionShownToEnd.On(element),
            };
        }

        // spec, an exit's, with the timing of the enter it replaces for what that one, still to swap, moves and the exit does
        // not.
        private TweenSpec WithWaiting(in VariantPlay play, StyleTransitionHold.Moved? moved, TweenSpec spec)
        {
            if (moved == null || !spec.AllProperties || play.Replaced is not
                { FromClasses: { } from, RestingClasses: { } to, Timing: { AllProperties: true } enter })
            {
                return spec;
            }
            StyleTransitionHold.Moved left;
            using (StyleThemeTokens.Use(Context, play.Element))
            {
                left = StyleTransitionHold.Moved.Between(play.Element, from, to, RestingClassesOf(play.Element));
            }
            var entries = new List<StylePropertyTransition>(spec.PropertyOverrides ?? Array.Empty<StylePropertyTransition>());
            var orchestrationSec = float.IsInfinity(spec.OrchestrationSec) ? 0f : spec.OrchestrationSec;
            var curves = new StyleEaseCurve.WaitingCurves { Curve = enter.Curve };
            for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
            {
                var longhand = (StyleLonghand)i;
                if (!left.Longhands.Contains(longhand) || moved.Longhands.Contains(longhand)) continue;
                var entry = DrivenTweenTiming.LastNaming(enter.PropertyOverrides, StyleLonghandSet.Of(longhand));
                if (entry == null) curves.Add(StyleUtilityProperties.UssName(longhand));
                var delaySec = (entry?.OwnDelaySec(enter.OrchestrationSec) ?? enter.DelaySec) + enter.DelayOffsetSec;
                entries.Add(new StylePropertyTransition(StyleUtilityProperties.UssName(longhand),
                    entry?.DurationOrDefaultSec ?? enter.DurationSec, entry?.EasingOrDefault ?? enter.Easing,
                    delaySec - spec.DelayOffsetSec + orchestrationSec));
            }
            spec = spec with { Waiting = curves };
            return entries.Count == (spec.PropertyOverrides?.Count ?? 0) ? spec : spec with { PropertyOverrides = entries };
        }

        // The timing pending's transitions have, from now: one whose swap is still to come waits for it.
        private static TweenSpec? TimingLeft(VisualElement element, PendingAnimation pending)
        {
            if (pending is not { SwapAhead: true, Spec: { } spec } || element.panel == null) return pending.Spec;
            var leftSec = Math.Min(LongestDelaySec, pending.SwapSec - StyleTransitionInterpolation.Now(element));
            return leftSec > 0.0 ? spec with { DelayOffsetSec = spec.DelayOffsetSec + (float)leftSec } : spec;
        }

        // Stands for a swap that never comes.
        private const double LongestDelaySec = 1e6;

        // Ends the play of element and what earlier plays left running, with no completion: the pose a later play goes on
        // from, null where nothing ran, and what goes on drawing its paint layers until that play takes them over.
        internal (string[]? From, List<IMotionPaintLease>? Paint) Stop(VisualElement element)
        {
            var pose = StoppedPose(element);
            var paint = TakePaint(element);
            CancelEnter(element, teardown: true);
            CancelPending(_pendingExits, element, forTeardown: true);
            _interruptedEnters.Remove(element);
            StopKeeping(element);
            return (pose, paint);
        }

        private PendingAnimation? Unfinished(VisualElement element)
            => _pendingEnters.GetValueOrDefault(element) ?? _pendingExits.GetValueOrDefault(element);

        private string[]? StoppedPose(VisualElement element)
        {
            var pending = Unfinished(element);
            var runs = _runningOn.ContainsKey(element);
            if (pending == null && !runs) return null;
            var from = pending?.FromClasses ?? Array.Empty<string>();
            if ((pending is { ShowsFromClasses: true } && !runs) || StyleInitialized(element) != true) return from;
            var to = pending?.ToClasses ?? Array.Empty<string>();
            using var themeScope = StyleThemeTokens.Use(Context, element);
            var named = Named(element, from, to).Union(LandedLonghands(from)).Union(LandedLonghands(to));
            var context = SlotContext(element, from, to);
            var (read, values) = (StyleLonghandSet.Empty, new MotionDrawnValues());
            foreach (var cls in to.Concat(from))
            {
                var longhands = FiberNodePatcher.LonghandsOf(new[] { cls });
                for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                {
                    var longhand = (StyleLonghand)i;
                    if (longhands.Contains(longhand) && named.Contains(longhand) && !read.Contains(longhand)
                        && HeldPose.Read(longhand, context, HeldPose.UnitOf(cls), values))
                    {
                        read = read.Union(StyleLonghandSet.Of(longhand));
                    }
                }
            }
            var shown = OnScreen(element)!.Only(named).With(values).With(DrawnByRunning(element, Drawn(pending)));
            var pose = MotionPoseSpelling.Of(shown);
            if (named.Contains(StyleLonghand.Filter) && MotionPoseSpelling.OfFilter(element, pose))
            {
                read = read.Union(StyleLonghandSet.Of(StyleLonghand.Filter));
            }
            if (StyleSkewClass.HasSkewClass(from) || StyleSkewClass.HasSkewClass(to))
            {
                MotionPoseSpelling.AddSkew(pose, SkewOn(element));
            }
            pose.AddRange(from.Where(cls => !StyleSkewClass.HasSkewClass(new[] { cls })
                && LacksAny(LandedLonghands(new[] { cls }))));
            return pose.ToArray();

            bool LacksAny(StyleLonghandSet longhands) => longhands.IsEmpty || read.Union(longhands) != read;
        }

        private List<IMotionPaintLease>? TakePaint(VisualElement element)
        {
            List<IMotionPaintLease>? taken = null;
            if (Unfinished(element) is { } pending) Take(pending);
            foreach (var running in RunningOn(element)) Take(running);
            return taken;

            void Take(PendingAnimation play)
            {
                if (Paint(play) is not { } paint) return;
                (taken ??= new()).Add(paint);
                if (play.Spring != null) play.Spring.Paint = null;
                if (play.Bezier != null) play.Bezier.Paint = null;
            }
        }

        // Takes back an enter that has shown nothing yet, for one to be played in its place.
        internal void TakeBackEnter(VisualElement element) => CancelPending(_pendingEnters, element);

        // What the play of element moves, planned on what the element is laid out with now.
        internal MotionSpringClassParser.SpringPlan PlanNow(VisualElement element, string[]? fromClasses, string[]? toClasses)
            => _pendingEnters.GetValueOrDefault(element) is { PlanNow: { } plan } waiting
                && waiting.ToClasses.AsSpan().SequenceEqual(toClasses)
                ? plan() : MotionSpringClassParser.Resolve(fromClasses, toClasses, context: SlotContext(element, fromClasses, toClasses));

        // Reached only from PlayVariantEnter's tween path when the duration is not playable. It cancels an earlier
        // tween variant enter whose swap has not run, which would otherwise put that enter's target classes back
        // beside this play's. The cancel puts back what RestingAt gives. The cancelled enter's phase ends with the
        // cancel, so its completion runs then, inside the call that starts this play.
        private void CancelSwapAhead(VisualElement element, string[] restingTo, string[] appliedClasses)
        {
            if (_pendingEnters.TryGetValue(element, out var pending) && pending.SwapAhead)
            {
                CancelPending(_pendingEnters, element, restingOverride: RestingAt(pending, restingTo, appliedClasses));
                pending.OnComplete?.Invoke();
            }
        }

        // A driven enter still waiting its delay as a zero-duration pose lands goes on moving its values, and shows no more
        // of the pose it was waiting at than the pose landed has. A bracket value of its own pose that the one landed does
        // not name goes on the list, for its finish to leave the element there (ReapplyMotionOwnedInlineValues).
        private void LandWaitedPose(VisualElement element, string[] appliedClasses)
        {
            if (_pendingEnters.GetValueOrDefault(element) is not { SwapsAtStart: true } waiting)
            {
                return;
            }
            (waiting.SwapsAtStart, waiting.ShowsFromClasses) = (false, false);
            LandUnkept(element, waiting.Moved);
            waiting.Hold?.EndAtSwap(PanelHostContent.TreeOf(element));
            waiting.Hold = null;
            using var batch = new StyleSwapBatch(element, Context);
            StyleAnimationClassUtils.RemoveClasses(element, waiting.FromClasses,
                Array.FindAll(waiting.FromClasses!, cls => Array.IndexOf(appliedClasses, cls) >= 0), Context);
            StyleAnimationClassUtils.AddClasses(element, UnnamedInline(element, waiting.ToClasses!, appliedClasses),
                StyleLayerPriority.Animation, Context);
            RunOnSwap(waiting);
        }

        private string[] UnnamedInline(VisualElement element, string[] classes, string[] by)
        {
            using var themeScope = StyleThemeTokens.Use(Context, element);
            var named = FiberNodePatcher.LonghandsOf(by);
            return Array.FindAll(classes, cls => FiberNodePatcher.IsInlineResolved(cls)
                && !FiberNodePatcher.LonghandsOf(new[] { cls }).Overlaps(named));
        }

        // The play a zero-duration swap leaves running rests at the new pose from here on: a later cancel of it puts
        // back that pose rather than the one the play was started toward, and keeps what the element's applied set
        // holds. A play with no resting classes — a classic enter, a preset exit's reversal — puts nothing back.
        private void RestPendingAt(VisualElement element, string[] restingTo, string[] appliedClasses)
        {
            if (!_pendingEnters.TryGetValue(element, out var pending) || pending.RestingClasses == null)
            {
                return;
            }
            pending.RestingClasses = RestingAt(pending, restingTo, appliedClasses);
            if (pending.KeptClasses != null)
            {
                pending.KeptClasses = appliedClasses;
            }
        }

        // restingTo, and those of the play's own classes, which its cancel removes, that appliedClasses still holds:
        // a Motion's own class is among them where the play's poses repeat it.
        private static string[] RestingAt(PendingAnimation pending, string[] restingTo, string[] appliedClasses)
        {
            var resting = new List<string>(restingTo);
            foreach (var removed in new[] { pending.FromClasses, pending.ToClasses })
            {
                foreach (var cls in removed ?? Array.Empty<string>())
                {
                    if (Array.IndexOf(appliedClasses, cls) >= 0)
                    {
                        resting.Add(cls);
                    }
                }
            }
            return resting.ToArray();
        }

        // A gesture state turning on takes the values its classes set from the spring or bezier enter or held play
        // this scheduler drives on element, which run on without writing them (GestureChannelMask.MaskChannels) and
        // then show the gesture's class; an exit keeps them, as variantPriorityOrder ranks exit above every gesture
        // state. A play starting while the state is on leaves them out of its plan (MotionSlotContext.HoldsGesture).
        internal void YieldToGesture(VisualElement element, string[] classes)
        {
            var (named, backdrop) = (SetBy(element, classes), StyleBackdropClass.HasBackdropClass(classes));
            if (named.IsEmpty && !backdrop)
            {
                return;
            }
            YieldToGesture(element, _pendingEnters.GetValueOrDefault(element), named, backdrop);
            YieldToGesture(element, _held.GetValueOrDefault(element), named, backdrop);
            foreach (var running in RunningOn(element))
            {
                YieldToGesture(element, running, named, backdrop);
            }
        }

        // What classes write on element, an application's among them.
        private StyleLonghandSet SetBy(VisualElement element, string[] classes)
        {
            using var themeScope = StyleThemeTokens.Use(Context, element);
            return FiberNodePatcher.LonghandsOf(classes).Union(StyleTransitionHold.Moved.WrittenBy(element, classes));
        }

        private static void YieldToGesture(VisualElement element, PendingAnimation? pending, StyleLonghandSet named, bool backdrop)
        {
            if (pending == null) return;
            if (State(pending) is not { } state) return;
            (Paint(pending) as MotionFollowedValues)?.YieldTo(named, backdrop);
            GestureChannelMask.MaskChannels(element, state, named);
        }

        // A gesture state turning off hands the values its classes set back to the play still running on element,
        // from what the element shows (MotionSpringDriver.ReturnChannels); a value another gesture state still sets
        // stays with that state.
        internal void ReturnFromGesture(VisualElement element, string[] classes)
        {
            var named = SetBy(element, classes);
            if (named.IsEmpty)
            {
                return;
            }
            var shown = MotionSlotContext.ReadImportant(element, null, null);
            ReturnFromGesture(element, _pendingEnters.GetValueOrDefault(element), named, shown);
            ReturnFromGesture(element, _held.GetValueOrDefault(element), named, shown);
            foreach (var running in RunningOn(element))
            {
                ReturnFromGesture(element, running, named, shown);
            }
        }

        private static void ReturnFromGesture(VisualElement element, PendingAnimation? pending,
            StyleLonghandSet named, MotionSlotContext shown)
        {
            if (pending == null)
            {
                return;
            }
            var followed = Paint(pending) as MotionFollowedValues;
            if (pending.Spring is { } spring)
            {
                if (followed != null) spring.FollowedEndSec = Math.Max(spring.FollowedEndSec, followed.Return(named));
                MotionSpringDriver.ReturnChannels(element, spring, named, shown);
            }
            else if (pending.Bezier is { } bezier)
            {
                if (followed != null) Outlast(bezier, followed.Return(named));
                BezierTweenDriver.ReturnChannels(element, bezier, named, shown);
            }
        }

        private static void Outlast(BezierTweenState bezier, double endSec)
            => bezier.SlowestTimingEndSec = Math.Max(bezier.SlowestTimingEndSec, (float)endSec);

        // One pass of a play, as a value takes it that nothing else names.
        private static (float DurationSec, EaseFunction Curve) PassOf(MotionSpringState spring)
        {
            var pass = MotionBesideCurve.OfSpring((spring.Stiffness, spring.Damping, spring.Mass), spring.SettleSec,
                perValueDefaults: spring.PaintProgress!.EaseSec > 0f, static _ => null);
            return pass == null ? (0f, MotionFollowedValues.Eased(EasingMode.Linear)) : (pass.DurationSec, pass.Curve);
        }

        private static (float DurationSec, EaseFunction Curve) PassOf(BezierTweenState bezier)
            => (bezier.DurationSec, bezier.Easing is { } easing ? MotionFollowedValues.Eased(easing)
                : new BezierCurve(bezier.X1, bezier.Y1, bezier.X2, bezier.Y2));

        // Whether a spring or bezier enter is still running on the element, whose settle re-applies the inline
        // values its class list names (FiberNodePatcher.RemoveStaleInlineTokens). A bezier or spring enter
        // holding its from-values after its last pass counts, and its cancel is what re-applies them. One
        // CancelPlay holds is in _held, since it never settles.
        internal bool IsDriving(VisualElement element)
            => _pendingEnters.TryGetValue(element, out var enter) && (enter.Spring != null || enter.Bezier != null);

        // A zero-duration pose lands the properties it names: the enter or reversal still running on the element
        // stops animating them and keeps animating the rest. leavingClasses: the pose the element rests at. The caller runs
        // this before it writes the pose, so an inline value it writes is timed by the transition this leaves
        // (InlineStyleTransitionTimingTests).
        internal void LandNamedProperties(VisualElement element, string[] leavingClasses, string[] poseClasses,
            StyleTransitionConfig config, float additionalDelaySec = 0f)
        {
            if (!LandsAtOnce(config, additionalDelaySec))
            {
                return;
            }
            using (StyleThemeTokens.Use(Context, element))
            {
                poseClasses = StyleTransitionHold.Moved.DifferingClasses(element, leavingClasses, poseClasses).To;
            }
            var translate = StyleTransitionHold.Moved.TranslateAxisOf(element, poseClasses);
            TakeScoped(element, FiberNodePatcher.LonghandsOf(poseClasses), translate);
            GiveUpNamed(element, Array.Empty<string>(), poseClasses, transitions: false, new MotionLoneAxes(translate, scale: null));
            var pending = _pendingEnters.GetValueOrDefault(element);
            var driven = pending != null && State(pending) != null;
            if (driven)
            {
                LandDrivenChannels(element, pending!, FiberNodePatcher.LonghandsOf(poseClasses));
            }
            // Transitions run under a driven play, or none, only where their timing was kept for them (KeepRunning).
            var heading = _keptTimings.ContainsKey(element) ? leavingClasses : driven ? null : pending?.RestingClasses;
            if (heading != null)
            {
                LandOnHeldTransition(element, heading, poseClasses, LandedLonghands(poseClasses));
            }
        }

        private static void LandDrivenChannels(VisualElement element, PendingAnimation pending, StyleLonghandSet named)
        {
            if (pending.Spring != null)
            {
                MotionSpringDriver.ReleaseChannels(element, pending.Spring, named);
            }
            else
            {
                BezierTweenDriver.ReleaseChannels(element, pending.Bezier!, named);
            }
            // A released slot takes the value the play's resting classes give it, which are the ones the sync
            // that follows diffs from: a value the pose repeats is not written by that sync.
            FiberNodePatcher.ReapplyArbitraryValues(element,
                Writing(pending.RestingClasses ?? pending.ToClasses!, named));
            RemoveOwnedInlineTokens(element, pending, named);
        }

        // The play's settle re-applies the inline values the element's class list names, so the inline-resolved
        // resting classes writing what the pose now owns leave that list. An exit's cancel restored them before
        // handing this play its reversal, and no class diff takes them off. The play's own to-classes leave it
        // with the rest of the old pose's (FiberNodePatcher.RemoveStaleInlineTokens).
        private static void RemoveOwnedInlineTokens(VisualElement element, PendingAnimation pending,
            StyleLonghandSet named)
        {
            foreach (var cls in pending.RestingClasses ?? Array.Empty<string>())
            {
                RemoveIfOwned(element, cls, named);
            }
        }

        private static void RemoveIfOwned(VisualElement element, string cls, StyleLonghandSet named)
        {
            if (FiberNodePatcher.IsInlineResolved(cls) && Writes(cls, named))
            {
                element.RemoveFromClassList(cls);
            }
        }

        private static bool Writes(string cls, StyleLonghandSet named)
            => LandedLonghands(new[] { cls }).Overlaps(named);

        // LonghandsOf holds the filter family out of the cascade comparison (StyleArbitraryLonghands), while a
        // landing still has to time a filter the pose names.
        private static StyleLonghandSet LandedLonghands(string[] classes)
        {
            var longhands = FiberNodePatcher.LonghandsOf(classes);
            return Array.Exists(classes,
                cls => StyleFilterValueParser.IsFilterLeaf(StyleArbitraryValueResolver.StripImportant(cls, out _)))
                ? longhands.Union(StyleLonghandSet.Of(StyleLonghand.Filter))
                : longhands;
        }

        private static string[] Writing(string[] classes, StyleLonghandSet named)
            => Array.FindAll(classes, cls => Writes(cls, named));

        // Lands each named longhand of a variant tween within two frames while the entries before it keep timing
        // the rest of what they timed (MotionZeroDurationLandingTests). One whose value the pose changes gets a 1ms
        // entry appended; `filter`'s comes with one for `background-size` on the same timing, which the engine
        // animates an inline filter write by, so the engine lands a pose's blur (StyleFilterTransitionDriver
        // .EngineTimesFilterWrites). One whose value
        // the pose repeats from the play's target leaves the list, which rests it at that target
        // (HeldTransitionOverrideEngineTests), through the rewrite MotionNativeTransitionGuard uses for the slots
        // a driver owns. A classic enter's or a preset exit's transition-property is its USS one, which is why
        // only a play with resting classes reaches here. Rejected: a zero duration, under which an earlier `all`
        // still times the longhand.
        private static void LandOnHeldTransition(VisualElement element, string[] heading,
            string[] poseClasses, StyleLonghandSet named)
        {
            var repeated = RepeatedLonghands(heading, poseClasses, named);
            if (!repeated.IsEmpty)
            {
                MotionNativeTransitionGuard.ExcludeFromHeldList(element, repeated);
            }
            var names = new List<StylePropertyName>(element.style.transitionProperty.value ?? s_noNames);
            var count = names.Count;
            var durations = Wrapped(element.style.transitionDuration.value ?? s_zeroDurations, count);
            var easings = Wrapped(element.style.transitionTimingFunction.value ?? s_easeEasings, count);
            // Written only where the play wrote one (ApplyTransitionStyles), so a USS delay keeps applying.
            var delayList = element.style.transitionDelay.value;
            var delays = delayList != null ? Wrapped(delayList, count) : null;
            foreach (StyleLonghand longhand in Enum.GetValues(typeof(StyleLonghand)))
            {
                if (named.Contains(longhand) && !repeated.Contains(longhand))
                {
                    AppendLanding(names, durations, easings, delays, longhand);
                    if (longhand == StyleLonghand.Filter)
                    {
                        AppendLanding(names, durations, easings, delays, StyleLonghand.BackgroundSize);
                    }
                }
            }
            element.style.transitionProperty = names;
            MotionTweenTiming.Write(element, durations, easings, delays);
        }

        private static void AppendLanding(List<StylePropertyName> names, List<TimeValue> durations,
            List<EasingFunction> easings, List<TimeValue>? delays, StyleLonghand longhand)
        {
            names.Add(new StylePropertyName(StyleUtilityProperties.UssName(longhand)));
            durations.Add(new TimeValue(1f, TimeUnit.Millisecond));
            easings.Add(new EasingFunction(EasingMode.Linear));
            delays?.Add(new TimeValue(0f, TimeUnit.Millisecond));
        }

        private static readonly List<StylePropertyName> s_noNames = new();
        private static readonly List<TimeValue> s_zeroDurations = new() { new TimeValue(0f) };
        private static readonly List<EasingFunction> s_easeEasings = new() { new EasingFunction(EasingMode.Ease) };

        // The named longhands the pose writes with the values the target classes give them.
        private static StyleLonghandSet RepeatedLonghands(string[] target, string[] poseClasses, StyleLonghandSet named)
        {
            var repeated = StyleLonghandSet.Empty;
            foreach (StyleLonghand longhand in Enum.GetValues(typeof(StyleLonghand)))
            {
                var one = StyleLonghandSet.Of(longhand);
                if (named.Overlaps(one) && SameValues(Writing(target, one), Writing(poseClasses, one)))
                {
                    repeated = repeated.Union(one);
                }
            }
            return repeated;
        }

        private static bool SameValues(string[] a, string[] b)
        {
            var keysA = Array.ConvertAll(a, FiberNodePatcher.ValueKey);
            var keysB = Array.ConvertAll(b, FiberNodePatcher.ValueKey);
            return Array.TrueForAll(keysA, key => Array.IndexOf(keysB, key) >= 0)
                && Array.TrueForAll(keysB, key => Array.IndexOf(keysA, key) >= 0);
        }

        private static List<T> Wrapped<T>(List<T> list, int count)
        {
            var wrapped = new List<T>();
            for (var i = 0; i < count; i++)
            {
                wrapped.Add(list[i % list.Count]);
            }
            return wrapped;
        }

        // Read ahead of CancelExit, which drops a driven exit's inline values where the exit is still behind its delay;
        // the element can then read a value of the exit's to-pose (pinned by
        // Given_AClassicChildOnItsOwnClock_When_ItIsReAddedAFrameIntoItsExitDelay_Then_ItStaysAtRest).
        public MotionDrawnValues? DrawnByExit(VisualElement element) => Drawn(_pendingExits.GetValueOrDefault(element));

        // Whether the given element is currently exiting.
        public bool IsExiting(VisualElement element) => _pendingExits.ContainsKey(element);

        internal bool IsEntering(VisualElement element) => _pendingEnters.ContainsKey(element);

        // Whether nothing moves element: no play, no transition and no gesture state.
        internal bool IsAtRest(VisualElement element)
            => InPlay(element) == null && RunningOn(element).Count == 0 && RunningStyleAnimations.Any(element) != true
                && Context?.Host.Styling.GestureManipulators.GetValueOrDefault(element)?.IsOn != true;

        // Cancels every animation and removes the applied CSS classes and inline styles.
        public void CancelAll()
        {
            foreach (var element in new List<VisualElement>(_keptTimings.Keys))
            {
                StopKeeping(element);
            }
            foreach (var element in new List<VisualElement>(_runningOn.Keys))
            {
                StopRunning(element);
            }
            CancelAllInMap(_pendingExits);
            CancelAllInMap(_pendingEnters);
            foreach (var element in new List<VisualElement>(_held.Keys))
            {
                ReleaseHeld(element);
            }
        }

        private static void RunOnSwap(PendingAnimation pending)
        {
            var onSwap = pending.OnSwap;
            pending.OnSwap = null;
            onSwap?.Invoke();
        }

        private static bool IsPlayableDuration(float durationSec)
            // MUTANT_SURVIVES(equivalent, boundary): durationSec != 0f already rules out both zeros.
            // They are the only values where durationSec < 0f and durationSec <= 0f disagree.
            => durationSec != 0f && !(durationSec < 0f || durationSec > MaxDurationSec);

        internal static bool ValidateDuration(float durationSec, Action? onComplete)
        {
            if (durationSec == 0f)
            {
                onComplete?.Invoke();
                return false;
            }
            if (!IsPlayableDuration(durationSec))
            {
                UnityEngine.Debug.LogWarning(
                    $"[StyleAnimationScheduler] Invalid DurationSec: {durationSec}. Expected 0 < duration <= {MaxDurationSec}.");
                onComplete?.Invoke();
                return false;
            }
            return true;
        }

        // Mirrors ValidateDuration's guard, for the spring path: under a non-finite or non-positive stiffness,
        // damping or mass, MotionSpringDriver.PassDurationSec finds no sample at which a spring the play has to
        // move rests, so a channel on Framer's main-thread rule never ends. Left unvalidated, the panel-root tick
        // this drives would run indefinitely and its completion callback — the ONLY thing that removes a
        // presence exit's ghost — would never fire.
        internal static bool ValidateSpringParameters(float stiffness, float damping, float mass)
        {
            if (SpringIntegrator.AreValidParameters(stiffness, damping, mass))
            {
                return true;
            }

            FiberLogger.LogWarning("Spring",
                $"Invalid spring parameters (stiffness={stiffness}, damping={damping}, mass={mass}). " +
                "Expected finite, positive values for all three. Completing immediately instead of ticking forever.");
            return false;
        }

        // Validates a bezier play's control points and duration. Duration is validated like the tween path
        // (ValidateDuration), NOT ignored like a spring's: a zero duration is an intentional "no animation" (the
        // same silent immediate-complete as StyleTransitionConfig.None), while a negative / out-of-range duration
        // or a non-finite control point IS a misconfiguration and warns. A NaN/Infinity control point would
        // propagate into every inline style write (LerpUnclamped) and never reach a target, so the tick this
        // drives would run forever and its completion callback — the only thing that removes a presence exit's
        // ghost — would never fire.
        internal static bool ValidateBezierParameters(float x1, float y1, float x2, float y2, float durationSec)
        {
            if (durationSec == 0f)
            {
                return false;
            }

            if (float.IsFinite(x1) && float.IsFinite(y1) && float.IsFinite(x2) && float.IsFinite(y2)
                && durationSec > 0f && durationSec <= MaxDurationSec)
            {
                return true;
            }

            FiberLogger.LogWarning("Bezier",
                $"Invalid bezier parameters (x1={x1}, y1={y1}, x2={x2}, y2={y2}, duration={durationSec}). " +
                $"Expected finite control points and 0 < duration <= {MaxDurationSec}. " +
                "Completing immediately instead of ticking forever.");
            return false;
        }

        // C# becomes the Single Source of Truth, so they need not be defined in USS.
        // The EasingFunction lists are cached per EasingMode and the TimeValue lists rented from TimeValueListPool,
        // and the element receives MotionTweenTiming's copy of each, never one of these.
        private static readonly List<UnityEngine.UIElements.StylePropertyName> s_allTransitionProperties =
            new() { new UnityEngine.UIElements.StylePropertyName("all") };

        // A delay that never runs out — a BeforeChildren wait on a parent repeating without end — leaves the play
        // registered at its from-pose and never starts it, as Framer Motion never starts a child animation that waits
        // on one. A cancel still finds it.
        private static bool NeverStarts(float delaySec) => float.IsPositiveInfinity(delaySec);

        // How much of a play's wait the swap takes, up to its first value's start, and what that leaves the transition:
        // a class no transition moves changes with the swap.
        private static (long swapDelayMs, float transitionOffsetSec) SplitNativeDelay(float delaySec,
            float additionalDelaySec, IReadOnlyList<StylePropertyTransition>? overrides, float orchestrationSec)
        {
            if (NeverStarts(additionalDelaySec))
            {
                return (0, 0f);
            }
            var earliestDelaySec = delaySec;
            if (overrides != null)
            {
                foreach (var property in overrides)
                {
                    earliestDelaySec = Math.Min(earliestDelaySec, property.OwnDelaySec(orchestrationSec));
                }
            }
            var swapDelaySec = Math.Max(0f, additionalDelaySec + earliestDelaySec);
            return ((long)(swapDelaySec * 1000), additionalDelaySec - swapDelaySec);
        }

        private readonly struct TweenSpec
        {
            public float DurationSec { get; init; }
            public EasingMode Easing { get; init; }
            public float DelaySec { get; init; }
            public float DelayOffsetSec { get; init; }
            // A variant swap's: transition-property: all, and the per-property overrides that extend it.
            public bool AllProperties { get; init; }
            public IReadOnlyList<StylePropertyTransition>? PropertyOverrides { get; init; }
            // The stagger the play waits, from which an entry's own delay counts.
            public float OrchestrationSec { get; init; }
            public MotionRepeat Repeat { get; init; }

            // The from-pose is the one the element already shows, so the swap has no style pass to wait for.
            public bool FromShown { get; init; }

            // MotionAtOnce.Names of the play.
            public List<StylePropertyName>? AtOnce { get; init; }

            // MotionBesideCurve.Curve.
            public EaseFunction? Curve { get; init; }

            public StyleEaseCurve.WaitingCurves? Waiting { get; init; }
        }

        private (List<TimeValue> durationList, List<TimeValue>? delayList) ApplyTransitionStyles(
            VisualElement element, TweenSpec spec, out MotionTweenTiming.Play timing)
        {
            var (durationSec, easing, delaySec, delayOffsetSec) =
                (spec.DurationSec, spec.Easing, spec.DelaySec, spec.DelayOffsetSec);
            var (allProperties, propertyOverrides) = (spec.AllProperties, spec.PropertyOverrides);
            timing = MotionTweenTiming.Begin(element);
            StyleEaseCurve.NoteTween(element, spec.Repeat, allProperties ? propertyOverrides : null, spec.Curve, spec.Waiting);
            // Per-property overrides extend the "all" catch-all with an explicit property list — reachable only
            // where a variant swap would otherwise set transition-property: all (allProperties), matching the
            // contract documented on StyleTransitionConfig.PropertyOverrides. Every other combination (no
            // overrides, or a preset transition that never sets allProperties) falls through unchanged below.
            if (allProperties && (propertyOverrides is { Count: > 0 } || spec.AtOnce != null))
            {
                return ApplyPropertyOverrideTransitionStyles(element, spec,
                    propertyOverrides ?? Array.Empty<StylePropertyTransition>());
            }

            var durationMs = (int)(durationSec * 1000);
            var durationList = _listPool.RentDurationList(durationMs);
            MotionTweenTiming.Write(element, durationList, GetOrCreateEasingList(easing), null);

            // Variant animations swap user utility classes (e.g. opacity-0 ↔ opacity-100) that carry no
            // transition-* of their own, so UITK has no property to tween and the swap would snap. Set
            // transition-property: all so the changed computed values animate (a variant tween supplies just
            // a duration). Preset transitions keep their USS transition-property and don't pass this flag.
            if (allProperties)
            {
                element.style.transitionProperty = s_allTransitionProperties;
            }

            delaySec += delayOffsetSec;
            List<TimeValue>? delayList = null;
            if (delaySec != 0f || delayOffsetSec != 0f)
            {
                var delayMs = (int)(delaySec * 1000);
                delayList = _listPool.RentDelayList(delayMs);
                MotionTweenTiming.Write(element, null, null, delayList);
            }

            return (durationList, delayList);
        }

        // Per-overrides-list cache of the property-name list transition-property is set to: WHICH properties
        // are named never depends on the enter/exit direction (unlike the easing list below, an override's own
        // Property is never direction-dependent), and PropertyOverrides is fixed at config-authoring time and
        // typically shared across every element/render a given Motion plays — so building this once per
        // distinct overrides list (auto-evicted when that list itself is collected, mirroring
        // StyleArbitraryValueResolver's per-element layer cache) avoids repeating an identical List<T> on every
        // single enter/exit that reuses the same config.
        private static readonly ConditionalWeakTable<IReadOnlyList<StylePropertyTransition>, List<StylePropertyName>> s_propertyNameListCache = new();

        // Per-property override path: transition-property becomes "all" on the top-level timing followed by the
        // overridden properties (in declaration order), as Framer's per-value transition leaves every value it does
        // not name on the default one. The "all" entry has to come first: UI Toolkit takes the last entry naming a
        // property among those whose span is positive (MotionPerPropertyTransitionTests pins both halves).
        // Duration / delay are positionally-matched lists, rented EMPTY
        // and filled directly in the loop below (rather than staged through an intermediary int[] first) from
        // the SAME pools the single-entry path above uses, so they are returned through the existing
        // PendingAnimation.DurationList / DelayList bookkeeping unchanged. An entry's timing is its own
        // (StylePropertyTransition), its delay counted from the stagger rather than after the play's delay. The easing list
        // is built each call rather than cached, since the "all" entry's easing is the direction's: PropertyOverrides
        // is a handful of entries, so the allocation is bounded and one-shot per animation start (never per-frame)
        // — the per-mode EasingFunction INSTANCES it holds are still reused via the existing static cache
        // (GetOrCreateEasingList) rather than reallocated.
        private (List<TimeValue> durationList, List<TimeValue>? delayList) ApplyPropertyOverrideTransitionStyles(
            VisualElement element, TweenSpec spec, IReadOnlyList<StylePropertyTransition> overrides)
        {
            var (defaultDurationSec, defaultEasing, defaultDelaySec, delayOffsetSec) =
                (spec.DurationSec, spec.Easing, spec.DelaySec, spec.DelayOffsetSec);
            var count = overrides.Count;
            var propertyNames = s_propertyNameListCache.GetValue(overrides, static ov =>
            {
                var names = new List<StylePropertyName> { s_allTransitionProperties[0] };
                for (var i = 0; i < ov.Count; i++)
                {
                    names.Add(new StylePropertyName(ov[i].Property));
                }
                return names;
            });
            var easingList = new List<EasingFunction>(count);
            var durationList = _listPool.RentEmptyDurationList(count);
            var delayList = _listPool.RentEmptyDelayList(count);
            var hasDelay = delayOffsetSec != 0f;
            // i = -1 is the leading "all" entry: an override with every field left null takes the top-level timing.
            for (var i = -1; i < count; i++)
            {
                var o = i < 0 ? default : overrides[i];
                easingList.Add(GetOrCreateEasingList(i < 0 ? defaultEasing : o.EasingOrDefault)[0]);
                var durationMs = (int)((i < 0 ? defaultDurationSec : o.DurationOrDefaultSec) * 1000);
                var delaySec = (i < 0 ? defaultDelaySec : o.OwnDelaySec(spec.OrchestrationSec)) + delayOffsetSec;
                if (delaySec != 0f)
                {
                    hasDelay = true;
                }
                var delayMs = (int)(delaySec * 1000);
                // UI Toolkit drops an entry whose span is not positive before it looks for the last one naming a
                // property, which would leave that property on the "all" entry's timing: a 1ms span lands it
                // instead, as LandOnHeldTransition does (MotionPerPropertyTransitionTests).
                if (Math.Max(0, durationMs) + delayMs <= 0)
                {
                    durationMs = 1;
                    delayMs = 0;
                }
                durationList.Add(new TimeValue(durationMs, TimeUnit.Millisecond));
                delayList.Add(new TimeValue(delayMs, TimeUnit.Millisecond));
            }

            if (spec.AtOnce is { } atOnce)
            {
                propertyNames = new List<StylePropertyName>(propertyNames);
                propertyNames.AddRange(atOnce);
                foreach (var _ in atOnce)
                {
                    easingList.Add(easingList[0]);
                    durationList.Add(new TimeValue(1, TimeUnit.Millisecond));
                    delayList.Add(new TimeValue(0, TimeUnit.Millisecond));
                }
            }
            element.style.transitionProperty = propertyNames;
            MotionTweenTiming.Write(element, durationList, easingList, null);

            // Mirrors the single-entry path: transition-delay is set only when at least one property actually
            // needs one (an all-zero delay list is behaviorally identical to leaving it unset) — the rented list
            // is returned immediately rather than handed to the caller for a later ReturnDelayList that would
            // never come (this play's own bookkeeping only tracks a DelayList when it set one).
            if (!hasDelay)
            {
                _listPool.ReturnDelayList(delayList);
                return (durationList, null);
            }
            MotionTweenTiming.Write(element, null, null, delayList);
            return (durationList, delayList);
        }

        // If the timeout callback already ran, map.Remove returns false and the cancellation is skipped.
        // This is safe because the classes have already been cleaned up in that case.
        // forTeardown: true only from CancelExitForTeardown — the element is being torn down for good (pool
        // return / disposal), not merely interrupted, so a reversal (tween or spring) is never appropriate
        // even when animateReversal is requested and the element still happens to be attached: see
        // CancelExitForTeardown for why handing off to one would corrupt the element after it is pooled.
        private void CancelPending(Dictionary<VisualElement, PendingAnimation> map, VisualElement element,
            bool animateReversal = false, bool forTeardown = false, string[]? restingOverride = null,
            string[]? keptClasses = null, bool runsOn = false)
        {
            if (map.Remove(element, out var pending))
            {
                pending.Playback?.Untrack(pending);
                // Written back onto the pending, since a reversal hand-off below carries it on and a later cancel
                // of that reversal reads both again.
                if (restingOverride != null && pending.RestingClasses != null)
                {
                    pending.RestingClasses = restingOverride;
                }
                if (keptClasses != null)
                {
                    pending.KeptClasses = keptClasses;
                }
                keptClasses = pending.KeptClasses;
                // Pause() corresponds to cancelling a one-shot schedule produced by schedule.Execute().
                // Removing from the dictionary also makes the ContainsKey check inside the callback fail,
                // providing defense in depth.
                pending.WaitedItem?.Pause();
                if (!runsOn) pending.ScheduledItem?.Pause();
                pending.TimeoutItem?.Pause();
                pending.HeldLeftMs = pending.Hold?.End() ?? 0f;
                pending.Hold = null;
                PutTimingBack(pending);
                if (pending.SwapsAtStart) LetKeptRunOut(element, pending.HeldLeftMs);
                (pending.SwapsAtStart, pending.ShowsFromClasses) = (false, false);
                // Remove the off-panel deferred-attach callback if it never fired (cancel-before-attach), else it
                // and its captured PendingAnimation linger on the element across pool reuse.
                StopWaiting(element, pending);
                if (animateReversal && pending is { FromClasses: { } from, ToClasses: { } to })
                {
                    pending.Undoes = (to, from);
                }
                using var batch = new StyleSwapBatch(element, Context);
                var resting = pending.RestingClasses ?? Array.Empty<string>();
                TakeOff(element, pending.FromClasses, resting, keptClasses);
                TakeOff(element, pending.ToClasses, resting, keptClasses);
                LetGoOfValues(element, pending);
                PutBackWithheld(element, pending);
                // A variant exit's FromClasses ARE the resting state (variants[animate]); cancelling the exit
                // (key re-added mid-exit) must return the element to that resting variant rather than strip it.
                // Re-add after the removals so the element is left in its resting state and stays consistent with
                // the MotionAppliedClasses cache (which still records the resting class as applied).
                if (pending.RestingClasses != null)
                {
                    StyleAnimationClassUtils.AddClasses(element, pending.RestingClasses, ctx: Context);
                }
                // Interrupted enter / exit: the target returns to its resting (opaque) state, so stop this
                // tween's co-fade and release the band's inline opacity back to the cascade.
                RingCoFadeCoordinator.EndRingCoFade(pending);

                if (runsOn)
                {
                    LetRunOn(element, pending);
                    return;
                }

                if (pending.Spring != null)
                {
                    CancelSpringPending(element, pending, pending.Spring, animateReversal, forTeardown);
                    return;
                }

                if (pending.Bezier != null)
                {
                    CancelBezierPending(element, pending, pending.Bezier, animateReversal, forTeardown);
                    return;
                }

                CancelTweenPending(element, pending, animateReversal, forTeardown);
            }
        }

        // One a playback drives is that playback's to end, and one that holds its from-values past its end has no way to go.
        private static bool CanRunOn(VisualElement element, PendingAnimation pending)
            => element.panel != null && pending.PlanWaited == null && pending.Playback == null
                && !pending.LandsOnly && (pending.AwaitsStart || (pending.Spring?.Tick ?? pending.Bezier?.Tick) != null);

        // Has a cancelled enter's driver go on, as motion.dev leaves alone the values the next animation does not name;
        // the plays that follow take what they move from it (GiveUp).
        private void LetRunOn(VisualElement element, PendingAnimation pending)
        {
            (pending.FromClasses, pending.ToClasses, pending.RestingClasses, pending.KeptClasses) = (null, null, null, null);
            (pending.OnSwap, pending.OnComplete, pending.RemovesToClasses) = (null, null, false);
            if (pending.Spring is { } spring)
            {
                spring.OnSettled = null;
            }
            else if (pending.Bezier is { } bezier)
            {
                bezier.OnSettled = null;
                bezier.LeavesTransitions = true;
                BezierTweenDriver.NarrowSuspension(element, bezier);
            }
            Paint(pending)?.RunOn();
            AddRunning(element, pending);
            ReapplyMotionOwnedInlineValues(element);
            ReassertHeld(element);
            // Over the inline values the commit still lands for the enter (FiberNodePatcher.LandInlineHold).
            Context?.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(() => ReassertRunning(element), null, null));
        }

        private void AddRunning(VisualElement element, PendingAnimation pending)
        {
            if (!_runningOn.TryGetValue(element, out var plays))
            {
                _runningOn[element] = plays = new List<PendingAnimation>(1);
            }
            plays.Add(pending);
        }

        // Has the driver take over the axis an exit leaves of a translate or a scale it moves along the other: UI Toolkit's
        // transition of an enter runs the two as one value.
        private void RunOtherAxesOn(in VariantPlay play, MotionLoneAxes axes)
        {
            foreach (var (axis, longhand) in axes.All())
            {
                if (OtherAxisOf(in play, axis, longhand) is { } state)
                {
                    var pending = new PendingAnimation { AnimatingElement = play.Element, Bezier = state };
                    AddRunning(play.Element, pending);
                    BezierTweenDriver.ApplyCurrentValues(play.Element, state);
                    StartBezierTick(play.Element, pending);
                }
            }
        }

        // The rest of the way a UI Toolkit transition of the enter play replaces takes the axis beside axis, which stands
        // where it is shown; null where none moves it. An enter ahead of its swap has it to come, from now, under an exit;
        // a label change skips that enter's pose.
        private BezierTweenState? OtherAxisOf(in VariantPlay play, ArbitraryProperty axis, StyleLonghand longhand)
        {
            var element = play.Element;
            var enter = play.Replaced ?? play.Interrupted;
            var shown = play.Shown ?? enter?.Shown;
            if (element.panel == null || enter is not { RunsTransitions: true } || shown == null
                || (longhand == StyleLonghand.Scale && AuthoredTransform.TryGetSkew(element, out _, out _)))
            {
                return null;
            }
            if (!play.IsExit && enter.FromClasses != null)
            {
                return null;
            }
            var spec = enter.Timing!.Value;
            var entry = DrivenTweenTiming.LastNaming(spec.PropertyOverrides, StyleLonghandSet.Of(longhand));
            var durationSec = entry?.DurationOrDefaultSec ?? spec.DurationSec;
            var elapsedSec = -((entry?.OwnDelaySec(spec.OrchestrationSec) ?? spec.DelaySec) + spec.DelayOffsetSec);
            (float From, float To, LengthUnit Unit) way;
            if (enter.FromClasses == null || enter.Driven)
            {
                var property = new StylePropertyName(StyleUtilityProperties.UssName(longhand));
                if (StyleTransitionInterpolation.Running(element, property) is not { } running
                    || StyleTransitionInterpolation.DurationOf(element, property) is not { } takesSec)
                {
                    return null;
                }
                (durationSec, elapsedSec) = (takesSec, (float)(StyleTransitionInterpolation.Now(element) - running.Start));
                way = MotionAxisShare.Way(element, MotionLoneAxes.Other(axis), running.From, running.End);
            }
            else
            {
                using var themeScope = StyleThemeTokens.Use(Context, element);
                var resting = enter.RestingClasses ?? Array.Empty<string>();
                way = MotionAxisShare.Way(MotionLoneAxes.Other(axis), MotionSpringClassParser.Resolve(enter.FromClasses, resting,
                    context: ReadSlotContext(element, enter.FromClasses, resting)));
            }
            if (way.From == way.To)
            {
                return null;
            }
            var state = BezierTweenDriver.CreateTween(MotionAxisShare.PlanOf(axis, shown, way),
                new DrivenTweenTiming(0f, durationSec, entry?.EasingOrDefault ?? spec.Easing, null));
            (state.ElapsedSec, state.LeavesTransitions) = (elapsedSec, true);
            return state;
        }

        // Those of axes, which an exit keeps to, beside which the enter it replaces takes the other.
        private MotionLoneAxes BesideOtherAxes(in VariantPlay play, MotionLoneAxes axes)
        {
            var (translate, scale) = ((ArbitraryProperty?)null, (ArbitraryProperty?)null);
            foreach (var (axis, longhand) in axes.All())
            {
                var other = MotionLoneAxes.Other(axis);
                if (!RunningOn(play.Element).Any(running => State(running)!.MovesAxis(other))
                    && OtherAxisOf(in play, axis, longhand) == null)
                {
                    continue;
                }
                if (longhand == StyleLonghand.Translate) translate = axis;
                else scale = axis;
            }
            return new MotionLoneAxes(translate, scale);
        }

        // Has a driven exit leave the other axis of a translate or a scale it moves along one to the play running on that
        // draws it.
        private void ShareAxes(VisualElement element, IGestureMaskableState? state, MotionLoneAxes axes)
        {
            if (state != null)
            {
                MotionAxisShare.Share(state, axes, RunningOn(element).Select(static running => State(running)!));
            }
        }

        private static IGestureMaskableState? State(PendingAnimation pending)
            => (IGestureMaskableState?)pending.Spring ?? pending.Bezier;

        private static IMotionPaintLease? Paint(PendingAnimation pending) => pending.Spring?.Paint ?? pending.Bezier?.Paint;

        private IReadOnlyList<PendingAnimation> RunningOn(VisualElement element)
            => _runningOn.TryGetValue(element, out var plays) ? plays : Array.Empty<PendingAnimation>();

        private void ReassertRunning(VisualElement element)
        {
            foreach (var running in RunningOn(element))
            {
                DrawOver(element, running);
            }
        }

        // over, and beneath it what the plays running on draw.
        private MotionDrawnValues? DrawnByRunning(VisualElement element, MotionDrawnValues? over)
        {
            MotionDrawnValues? drawn = null;
            foreach (var running in RunningOn(element))
            {
                drawn = drawn?.With(Drawn(running)) ?? Drawn(running);
            }
            return drawn?.With(over) ?? over;
        }

        // DrawnByRunning for a play between two poses, of what those name.
        private MotionDrawnValues? DrawnByRunning(VisualElement element, string[] fromClasses, string[] toClasses,
            MotionDrawnValues? over)
            => _runningOn.ContainsKey(element)
                ? DrawnByRunning(element, null)!.Only(Named(element, fromClasses, toClasses)).With(over)
                : over;

        // As in motion.dev, a value both poses give is left to what already moves it.
        private StyleLonghandSet Named(VisualElement element, string[] fromClasses, string[] toClasses)
        {
            using var themeScope = StyleThemeTokens.Use(Context, element);
            var (from, to) = StyleTransitionHold.Moved.DifferingClasses(element, fromClasses, toClasses);
            return FiberNodePatcher.LonghandsOf(from).Union(FiberNodePatcher.LonghandsOf(to));
        }

        // Has the plays running on give up what a driven play starting on the element drives. An enter takes what its
        // poses name besides, and one still waiting to be planned takes everything.
        private void TakeOver(in VariantPlay play, string[] fromClasses, string[] toClasses,
            MotionSpringClassParser.SpringPlan plan, bool waits, MotionLoneAxes axes)
        {
            if (waits)
            {
                StopRunning(play.Element);
                return;
            }
            GiveUp(play.Element, MotionSpringClassParser.Longhands(plan), plan.SkewX != null, plan.SkewY != null,
                axes);
            if (!play.IsExit) GiveUpNamed(play.Element, fromClasses, toClasses, transitions: false, axes);
        }

        // Has the plays running on give up what the poses of a play that is not an exit name. transitions: UI Toolkit
        // moves them, which cannot share the slots a skew is composed into.
        private void GiveUpNamed(VisualElement element, string[] fromClasses, string[] toClasses, bool transitions,
            MotionLoneAxes axes = default)
        {
            if (!_runningOn.TryGetValue(element, out var plays))
            {
                return;
            }
            using (StyleThemeTokens.Use(Context, element))
            {
                (fromClasses, toClasses) = StyleTransitionHold.Moved.DifferingClasses(element, fromClasses, toClasses);
            }
            var named = Named(element, fromClasses, toClasses);
            var skew = StyleSkewClass.HasSkewClass(fromClasses) || StyleSkewClass.HasSkewClass(toClasses)
                || (transitions && named.Overlaps(s_transform));
            foreach (var running in plays)
            {
                Paint(running)?.Yield(fromClasses);
                Paint(running)?.Yield(toClasses);
            }
            GiveUp(element, named, skew, skew, axes);
        }

        // Has the plays running on stop driving longhands and the skew axes given, and ends one left with nothing. axes: the
        // ones it is to stop driving a translate and a scale among longhands along, where that is not both.
        internal void GiveUp(VisualElement element, StyleLonghandSet longhands, bool skewX = false, bool skewY = false,
            MotionLoneAxes axes = default)
        {
            if (!_runningOn.TryGetValue(element, out var plays))
            {
                return;
            }
            var pin = PinOf(element);
            foreach (var running in plays.ToArray())
            {
                var whole = MotionAxisShare.Leave(State(running)!, longhands, axes);
                if (running.Spring is { } spring)
                {
                    MotionSpringDriver.ReleaseChannels(element, spring, whole);
                }
                else
                {
                    BezierTweenDriver.ReleaseChannels(element, running.Bezier!, whole);
                }
                GestureChannelMask.ReleaseSkewAxes(element, State(running)!, skewX, skewY);
                (Paint(running) as MotionFollowedValues)?.GiveUp(longhands);
                if (!DrivesAnything(running)) StopRunning(element, plays, running, landed: false);
            }
            ReapplyBeneath(element, pin);
            ReassertHeld(element);
        }

        private static bool DrivesAnything(PendingAnimation running)
        {
            var state = State(running)!;
            var (opacity, translateX, translateY, scale, rotate) = state.Scalars;
            return opacity != null || translateX != null || translateY != null || scale != null || rotate != null
                || state.DrawsSkew || state.ColorChannels is { Count: > 0 } || state.LengthChannels is { Count: > 0 }
                || Paint(running)?.DrawsAny == true;
        }

        // Ends pending where it runs on beside the element's play, having landed, and says whether it did.
        private bool EndRunning(VisualElement element, PendingAnimation pending)
        {
            if (!_runningOn.TryGetValue(element, out var plays) || !plays.Contains(pending))
            {
                return false;
            }
            var pin = PinOf(element);
            var landed = Drawn(pending)!;
            StopRunning(element, plays, pending, landed: true);
            ReapplyBeneath(element, pin);
            foreach (var play in new List<PendingAnimation?>(plays)
                { _pendingExits.GetValueOrDefault(element), _pendingEnters.GetValueOrDefault(element) })
            {
                if (play != null && State(play) is { } state) MotionAxisShare.TakeBack(state, landed);
            }
            ReassertPlay(_pendingExits, element);
            ReassertPlay(_pendingEnters, element);
            ReassertHeld(element);
            return true;
        }

        private static void ReassertPlay(Dictionary<VisualElement, PendingAnimation> map, VisualElement element)
        {
            if (map.TryGetValue(element, out var pending)) DrawOver(element, pending);
        }

        private void StopRunning(VisualElement element)
        {
            if (!_runningOn.TryGetValue(element, out var plays))
            {
                return;
            }
            var pin = PinOf(element);
            foreach (var running in plays.ToArray())
            {
                StopRunning(element, plays, running, landed: false);
            }
            ReapplyBeneath(element, pin);
            ReassertHeld(element);
        }

        // ReapplyMotionOwnedInlineValues for a play of an exiting child, whose PopLayout pin holds the slots it writes.
        private static void ReapplyBeneath(VisualElement element, UnityEngine.Rect? pin)
        {
            ReapplyMotionOwnedInlineValues(element);
            if (pin is { } pinned) PresencePopLayoutPin.Pin(ClipPathLayoutBox.Of(element), pinned);
        }

        private static UnityEngine.Rect? PinOf(VisualElement element) => PresencePopLayoutPin.Of(ClipPathLayoutBox.Of(element));

        private void StopRunning(VisualElement element, List<PendingAnimation> plays, PendingAnimation running, bool landed)
        {
            plays.Remove(running);
            if (plays.Count == 0) _runningOn.Remove(element);
            if (running.Bezier != null) running.Bezier.Fed = null;
            running.ScheduledItem?.Pause();
            if (running.Spring is { } spring)
            {
                spring.Tick?.Pause();
                spring.Tick = null;
                MotionSpringDriver.ClearInlineOverrides(element, spring, landed);
            }
            else if (running.Bezier is { } bezier)
            {
                bezier.Tick?.Pause();
                bezier.Tick = null;
                BezierTweenDriver.ClearInlineOverrides(element, bezier, landed);
            }
        }

        // Spring branch of CancelPending's post-removal dispatch: hand off to a reversal spring, or stop the
        // tick and drop its inline overrides outright. See CancelPending for the shared prefix (dictionary
        // removal, class/resting-class bookkeeping, co-fade end) this runs after.
        private void CancelSpringPending(VisualElement element, PendingAnimation pending, MotionSpringState spring,
            bool animateReversal, bool forTeardown)
        {
            var fromWait = spring.Tick == null;
            if (!forTeardown && animateReversal && element.panel != null && (!fromWait || pending.StartsPartWay))
            {
                // Hand off to a reversal spring: retarget every channel toward the value it STARTED
                // from, released from the value and velocity it was last sampled at (see
                // MotionSpringDriver.Retarget), drop the original completion (a reversal settling is
                // not "finishing" anything the original caller asked for), and move ownership into the
                // enter map — mirroring the tween reversal's own move into _pendingEnters below. The
                // recurring tick keeps running uninterrupted throughout; only the springs it samples and
                // its eventual finalize action change. A cancel ahead of the tick finds the element at rest and
                // finalizes below, except where the exit was holding an enter's values part way: those go on from
                // there on a tick started here, at no velocity, since they were standing still.
                if (fromWait) MotionSpringDriver.Halt(spring);
                MotionSpringDriver.Retarget(spring);
                StyleArbitraryValueResolver.Redrive(element);
                spring.OnSettled = null;
                CancelPending(_pendingEnters, element);
                _pendingEnters[element] = pending;
                if (fromWait) StartSpringTick(element, pending);
            }
            else
            {
                // No reversal (a plain CancelEnter, an off-panel exit with nothing left to interpolate
                // against, a cancel before the tick ever started, or a teardown cancel that must never
                // hand off regardless): stop the tick now and drop the inline overrides immediately.
                spring.Tick?.Pause();
                spring.Tick = null;
                MotionSpringDriver.ClearInlineOverrides(element, spring);
                ReapplyMotionOwnedInlineValues(element);
                ReassertHeld(element);
            }
        }

        // Bezier branch of CancelPending's post-removal dispatch: the bezier sibling of CancelSpringPending —
        // see CancelPending for the shared prefix this runs after.
        private void CancelBezierPending(VisualElement element, PendingAnimation pending, BezierTweenState bezier,
            bool animateReversal, bool forTeardown)
        {
            var fromWait = bezier.Tick == null;
            if (!forTeardown && animateReversal && element.panel != null && (!fromWait || pending.StartsPartWay))
            {
                // Hand off to a reversal exactly like the spring branch above: freeze each channel at its
                // current sampled value, retarget it back toward its resting value, drop the original
                // completion, and move ownership into the enter map.
                bezier.LeavesTransitions &= _keptTimings.ContainsKey(element);
                BezierTweenDriver.Retarget(bezier, fromWait);
                StyleArbitraryValueResolver.Redrive(element);
                bezier.OnSettled = null;
                CancelPending(_pendingEnters, element);
                _pendingEnters[element] = pending;
                if (fromWait) StartBezierTick(element, pending);
            }
            else
            {
                bezier.Tick?.Pause();
                bezier.Tick = null;
                BezierTweenDriver.ClearInlineOverrides(element, bezier);
                ReapplyMotionOwnedInlineValues(element);
                ReassertHeld(element);
            }
        }

        // Tween branch of CancelPending's post-removal dispatch (neither Spring nor Bezier set) — see
        // CancelPending for the shared prefix this runs after.
        private void CancelTweenPending(VisualElement element, PendingAnimation pending,
            bool animateReversal, bool forTeardown)
        {
            var reverses = !forTeardown && animateReversal && element.panel != null;
            // An enter's goes on with what no play since moves, once it has started or been left to wait (LetBesideWait).
            var beside = pending.Beside;
            if (beside != null && (beside.IsExit || !GoesOn(beside)))
            {
                TurnBack(element, beside, reverses && beside.IsExit);
            }
            if (reverses && pending.DurationList is { Count: > 0 })
            {
                // A cancelled exit retargets a still-attached element back to its resting
                // classes. Clearing the inline transition styles in this same call would make
                // the next style resolve snap straight to the resting values; keep the
                // transition alive instead so the panel interpolates from the currently
                // resolved value, and defer the clear (and list return) until the reversal has
                // run its course. Off-panel there is nothing to interpolate (and scheduling
                // would plant a fresh deferred-attach callback), so clear immediately.
                ScheduleReversalCleanup(element, pending);
            }
            else
            {
                RestoreTransitionStyles(element, pending.Timing);
                _listPool.ReturnDurationList(pending.DurationList);
                _listPool.ReturnDelayList(pending.DelayList);
            }
        }

        // Parks the cancelled animation's transition styles until the reversal tween completes,
        // then clears them and reclaims the lists. The parked entry lives in the ENTER map — the
        // reversal is a motion toward the resting state — so a follow-up enter/exit on the same
        // element cancels it like any other pending animation instead of racing its deferred
        // cleanup (the recursive CancelPending call takes the non-reversal branch: the parked entry
        // carries only RestingClasses, which re-adding is idempotent).
        private void ScheduleReversalCleanup(VisualElement element, PendingAnimation pending)
        {
            CancelPending(_pendingEnters, element);
            var reversal = new PendingAnimation
            {
                Undoes = pending.Undoes,
                Spec = pending.Spec,
                RestingClasses = pending.RestingClasses,
                DurationList = pending.DurationList,
                DelayList = pending.DelayList,
                Timing = pending.Timing,
            };
            // A transition the exit held runs on for as long as it had left.
            var timeoutMs = Math.Max(SlowestPropertyTimeoutMs(pending.DurationList, pending.DelayList), pending.HeldLeftMs);
            var timeout = element.schedule.Execute(() =>
            {
                if (_pendingEnters.Remove(element))
                {
                    RestoreTransitionStyles(element, reversal.Timing);
                    _listPool.ReturnDurationList(reversal.DurationList);
                    _listPool.ReturnDelayList(reversal.DelayList);
                }
            });
            timeout.ExecuteLater((long)timeoutMs);
            reversal.TimeoutItem = timeout;
            _pendingEnters[element] = reversal;
        }

        // How long a tween must stay alive before it is safe to restore the element's transition timing / fire
        // completion: the SLOWEST animating property's delay + duration. For the single-entry case (no
        // PropertyOverrides) that is just duration[0] + delay[0], same as a plain top-level DurationSec/DelaySec;
        // PropertyOverrides can give each property its own duration / delay, so an interrupted reversal, and an
        // enter/exit's own completion, must both wait for whichever property finishes last, not just the first
        // (or the first-declared) one — otherwise a slower property's transition-duration gets replaced (snapping
        // it to the resting value, or dropping the ghost) while it is still mid-tween. Shared by
        // ScheduleReversalCleanup (a cancelled exit's reversal) and PlayEnterInternal / PlayExit's own
        // completion timeout, all three of which already hold the exact duration/delay lists ApplyTransitionStyles
        // built for this play, so the slowest-property computation only has to live here once.
        private static float SlowestPropertyTimeoutMs(List<TimeValue>? durationList, List<TimeValue>? delayList,
            int count = int.MaxValue)
        {
            if (durationList is not { Count: > 0 })
            {
                return 0f;
            }
            var maxMs = 0f;
            for (var i = 0; i < Math.Min(count, durationList.Count); i++)
            {
                var ms = durationList[i].value;
                if (delayList is { Count: > 0 })
                {
                    ms += delayList[Math.Min(i, delayList.Count - 1)].value;
                }
                if (ms > maxMs)
                {
                    maxMs = ms;
                }
            }
            return maxMs;
        }

        private void CancelAllInMap(Dictionary<VisualElement, PendingAnimation> map)
        {
            foreach (var (element, pending) in map)
            {
                pending.WaitedItem?.Pause();
                pending.ScheduledItem?.Pause();
                pending.TimeoutItem?.Pause();
                StopWaiting(element, pending);
                pending.Hold?.End();
                // No reconciler context: CancelAll runs only from Reconciler.Dispose, after the context is marked
                // disposed and before its paint and manipulator bindings are torn down, so a context would only
                // update its gate records and re-run the gated passes over bindings about to go. The classes land on
                // the same elements either way (StyleVariantPayload.DestinationOf).
                StyleAnimationClassUtils.RemoveClasses(element, pending.FromClasses);
                StyleAnimationClassUtils.RemoveClasses(element, pending.ToClasses);
                RingCoFadeCoordinator.EndRingCoFade(pending);
                if (pending.Spring != null)
                {
                    // A hard stop, no reversal: pause the tick and drop the inline overrides it owns.
                    pending.Spring.Tick?.Pause();
                    MotionSpringDriver.ClearInlineOverrides(element, pending.Spring);
                    ReapplyMotionOwnedInlineValues(element);
                }
                if (pending.Bezier != null)
                {
                    // A hard stop, no reversal, as the spring branch above.
                    pending.Bezier.Tick?.Pause();
                    BezierTweenDriver.ClearInlineOverrides(element, pending.Bezier);
                    ReapplyMotionOwnedInlineValues(element);
                }
                RestoreTransitionStyles(element, pending.Timing);
                _listPool.ReturnDurationList(pending.DurationList);
                _listPool.ReturnDelayList(pending.DelayList);
            }
            map.Clear();
        }

        private void RestoreTransitionStyles(VisualElement element, MotionTweenTiming.Play? timing)
        {
            MotionTweenTiming.End(element, timing);
            StyleEaseCurve.NoteTweenEnded(element);
            // Release the variant transition-property: all (set by ApplyTransitionStyles for variant swaps).
            // A no-op for preset transitions, which never set it inline (USS provides transition-property).
            // Routed through the guard rather than nulled here: a per-frame animate-* driver can be holding the
            // same slot suspended for longer than this play, and it owns what the slot goes back to.
            MotionNativeTransitionGuard.RestoreAfterForeignWrite(element);
            MotionFollowedValues.Rewrite(element);
        }

        private static List<EasingFunction> GetOrCreateEasingList(EasingMode easing)
        {
            if (!s_easingCache.TryGetValue(easing, out var list))
            {
                list = new List<EasingFunction>(1) { new(easing) };
                s_easingCache[easing] = list;
            }
            return list;
        }

        // Fields are sufficient since this is a private sealed class, not a public API surface.
        private sealed class PendingAnimation
        {
            public IVisualElementScheduledItem? ScheduledItem;
            public IVisualElementScheduledItem? TimeoutItem;
            public string[]? FromClasses;
            public string[]? ToClasses;
            // Classes to RE-ADD when this animation is cancelled (interrupted). Set for variant-driven
            // plays, whose class set includes the persistent resting state (variants[animate]) — an exit's
            // FromClasses, an enter's ToClasses: cancelling such a play must return the element to its
            // resting variant (interrupt behavior), not strip it. Null for preset exits / enters, whose
            // classes are all transient and correctly removed on cancel.
            public string[]? RestingClasses;
            public List<TimeValue>? DurationList;
            public List<TimeValue>? DelayList;
            // The tween timing this play wrote, which a reversal it hands on to carries.
            public MotionTweenTiming.Play? Timing;
            // Gives the play the transitions ShowAtOnce took from it.
            public Action? PutTimingBack;
            // The element whose transition-interpolated opacity the co-fade tick samples each frame (the
            // animating subtree root). Stored so the tick reads it without recapturing.
            public VisualElement? AnimatingElement;
            // The recurring ring co-fade tick. Paused on completion / cancel. Null when
            // the animating element carries no band.
            public IVisualElementScheduledItem? RingTick;
            // For an exit started while the element was off-panel: the AttachToPanelEvent callback that defers
            // scheduling until attach. The callback is registered Once, but a cancel-before-attach
            // never fires it, so it must be unregistered on cancel — otherwise it (and the closure pinning this
            // PendingAnimation) lingers on the element, surviving even pool reuse. Null for on-panel exits.
            public EventCallback<AttachToPanelEvent>? PendingAttach;
            // A spring or bezier play's wait for the style pass that gives its poses their theme's values, and until that
            // pass what plans the play in it (PlanWaited) and what a play interrupting it starts from (PlanStart). Null for a
            // play that did not wait, and from its plan on.
            public FirstStylePass? StylePass;
            public Action? PlanWaited;
            public Func<MotionDrawnValues?>? PlanStart;
            // The plan such a play has where it is made now.
            public Func<MotionSpringClassParser.SpringPlan>? PlanNow;
            // Non-null for a spring-driven entry (StyleAnimationScheduler.StartSpringVariant) — the per-channel
            // integrators/targets and the recurring tick. Null for a tween entry, which never touches this
            // (DurationList/DelayList/ScheduledItem/TimeoutItem are the tween's own equivalents). Which of the
            // two bookkeeping maps (_pendingEnters / _pendingExits) currently holds this entry is NOT tracked
            // as a field here — a spring's exit-cancel hand-off can MOVE it from one to the other, and the
            // settled tick just probes both (see RemoveIfCurrent) rather than keeping that choice in sync.
            public MotionSpringState? Spring;
            // Non-null for a bezier-driven entry (StartBezierVariant) — the bezier sibling of Spring. Mutually
            // exclusive with it per play (which one is set depends on config.Type); both null for a plain tween.
            public BezierTweenState? Bezier;
            // A variant play's onSwap until the swap runs it; null once it has run, and for a play given none.
            public Action? OnSwap;
            // True from a tween variant enter's registration until its swap runs; false for every other entry.
            public bool SwapAhead;
            // An exit's: how many of its timing's entries time what it moves itself, ahead of WithWaiting's.
            public int OwnEntries;
            // True from the registration of a tween, or of a driven play that waits a delay, until its swap takes its
            // from-classes off.
            public bool ShowsFromClasses;
            // Whether an enter began off its panel, whose stylesheets say what of an application's class is set at once.
            public bool Mounts;
            // On a play in place of an unfinished one: the hold its wait runs under, which its swap or its cancel ends,
            // the milliseconds a cancelled one's transitions had left, and the enter's resting classes and the held values
            // that swap or cancel puts back and drops.
            public StyleTransitionHold? Hold;
            public float HeldLeftMs;
            public string[]? WithheldClasses;
            public HeldPose? HeldValues;
            // Whether the element is kept shown over a pose it waits at which takes it away.
            public bool KeptShown;
            // SetAtOnceBehindTheWait's: what sets it on the panel's clock, or on a playback once the play's time there is
            // WaitedAtSec.
            public IVisualElementScheduledItem? WaitedItem;
            public Action? SetWaited;
            // Whether what the play sets at once still waits for its WaitSec to pass.
            public bool AtOnceWaits;
            public float WaitedAtSec;
            // Whether a driven play has its delay still to wait.
            public bool AwaitsStart;
            // On a driven play with nothing to drive, which only waits its delay to land its classes.
            public bool LandsOnly;
            // Whether a driven play's classes land when it starts (LandAtStart), and what it then moves off the timing kept
            // for the play it replaced; null where it replaced none.
            public bool SwapsAtStart;
            // Null where no value follows the play.
            public FollowedTiming? Followed;
            public StyleTransitionHold.Moved? Moved;
            public bool IsExit;
            // Whether a driven exit starts from the values of an enter it replaced, away from where the element rests; false
            // for one still waiting for its element's styles to plan it.
            public bool StartsPartWay;
            // The timing a transition's play wrote, for an exit that replaces it to keep (KeepRunning).
            public TweenSpec? Spec;
            // What a driver moves of a play UI Toolkit's transition runs (DriveBeside), and has that planned again on the styled
            // element ahead of the swap; null where it was.
            public PendingAnimation? Beside;
            // Of what runs beside a play's transitions: how far in it starts, whether the play completes only once this has come
            // to rest, and whether it has.
            public float PreRollSec;
            public bool Settles;
            public bool Settled;
            public Action? PlanBeside;
            // When a tween enter's swap is due, on the panel's time.
            public double SwapSec;
            // The poses a cancelled exit's reversal takes the element from and back to.
            public (string[] From, string[] To)? Undoes;
            // A driven classic enter's (StartDrivenTween): its settle takes the transient to-classes off.
            public bool RemovesToClasses;
            // A tween enter's completion, which CancelSwapAhead runs when it cancels the entry before its swap.
            public Action? OnComplete;
            // The classes a CancelExit caller kept (see CancelExit), for a reversal that is cancelled in turn.
            public string[]? KeptClasses;

            // The animating element's OWN ring binding, when it has one. Only its own: a band belonging to a
            // DESCENDANT sits beside that descendant, inside the subtree UI Toolkit's opacity compositing already
            // fades — except an outline hosted above the animating element, which its own binding does not reach
            // either.
            public RingBinding? Ring;

            // A spring or bezier play's MotionPlayback, null for one on none, and the play's time on it, negative
            // inside its delay.
            public MotionPlayback? Playback;
            public float PlayTimeSec;
        }

        // Ring-band co-fade bookkeeping for every StyleAnimationScheduler play (tween / spring / bezier, enter /
        // exit). A ring band is a separate element parented BESIDE its caster (see RingOverlay), so it is
        // outside the subtree the caster's opacity composites and only an explicit per-frame push fades it
        // along. A paint that the caster's own opacity does reach needs no push, because the renderer already
        // scales it (pinned by PaintOpacityParityPlaybackTests) — which is why nothing else is driven
        // here today, and equally why a paint MOVED out of its caster would have to join. Depends only on the
        // PendingAnimation instance each play already carries, not on any of the scheduler's own map/pool state.
        private static class RingCoFadeCoordinator
        {
            // Binds the element's own band (if it has one) to this play and seeds it at the play's start factor
            // (0 for an enter, 1 for an exit), synchronously, so there is no first-frame flash before the tick
            // takes over.
            internal static void BindRing(VisualElement element,
                StyleAnimationScheduler.PendingAnimation pending, float startFactor)
            {
                if (pending.LandsOnly) return;
                if (RingOverlay.TryGet(element) is not { } binding)
                {
                    return;
                }
                pending.Ring = binding;
                // An inset band is the element's own child, so the element's opacity composites it already.
                if (!binding.Inside)
                {
                    binding.Overlay.style.opacity = startFactor;
                }
                binding.OutlineOverlay.style.opacity = startFactor;
            }

            // Starts the recurring co-fade tick: every frame, sample the animating element's current (transition-
            // interpolated) opacity and push it to the band. Scheduled on the top of the tree (not the animating
            // element): a recurring item survives a keyed reorder's detach/re-attach of the animating element on
            // its own (UI Toolkit pauses and reschedules it automatically), but that is already the one
            // stable host every other piece of this animation's bookkeeping runs against, so the tick shares it
            // instead of tracking its own. No-op when the element carries no band (the common case), so a
            // ringless animation costs nothing. Paused by EndRingCoFade on completion / cancel.
            internal static void StartRingCoFadeTick(StyleAnimationScheduler.PendingAnimation pending)
            {
                if (pending.Ring == null)
                {
                    return;
                }
                var animatingElement = pending.AnimatingElement;
                if (animatingElement == null)
                {
                    return;
                }
                var host = PanelHostContent.TreeOf(animatingElement);
                if (host == null)
                {
                    return;
                }
                pending.RingTick = host.schedule.Execute(() =>
                {
                    var ring = pending.Ring;
                    if (ring == null)
                    {
                        return;
                    }
                    var raw = animatingElement.resolvedStyle.opacity;
                    var opacity = float.IsNaN(raw) ? 1f : UnityEngine.Mathf.Clamp01(raw);
                    if (!ring.Inside)
                    {
                        ring.Overlay.style.opacity = opacity;
                    }
                    ring.OutlineOverlay.style.opacity = opacity;
                }).Every(StyleAnimateDriver.TickMs);
            }

            // Stops the co-fade tick of a play holding its from-values past its end, which no longer moves the
            // opacity it samples; the cancel that ends the hold releases the band through EndRingCoFade.
            internal static void HoldRingCoFade(StyleAnimationScheduler.PendingAnimation pending)
                => pending.RingTick?.Pause();

            // Stops the co-fade tick and releases the band's inline opacity (null-safe; balanced one-for-one
            // with BindRing).
            internal static void EndRingCoFade(StyleAnimationScheduler.PendingAnimation pending)
            {
                pending.RingTick?.Pause();
                if (pending.Ring == null)
                {
                    return;
                }
                // Null, not 1: the inline opacity is this play's alone, so releasing it returns the band
                // to whatever the cascade says rather than pinning it opaque.
                if (!pending.Ring.Inside)
                {
                    pending.Ring.Overlay.style.opacity = StyleKeyword.Null;
                }
                pending.Ring.OutlineOverlay.style.opacity = StyleKeyword.Null;
                pending.Ring = null;
            }
        }

        // TimeValue buffer pool for the transition-duration / transition-delay inline style lists every tween play
        // rents: reuses an existing List<TimeValue> instead of allocating one per animation start. Duration and
        // delay lists pool separately (distinct backing Stacks) even though both are structurally List<TimeValue>,
        // since a duration list and a delay list are never interchangeable at a call site. One instance per
        // StyleAnimationScheduler (not shared process-wide): every rent is returned by that same scheduler's own
        // completion/cancel path, so a leaked or double-returned entry from a bug in one scheduler cannot corrupt
        // a pool other, unrelated scheduler instances also draw from.
        private sealed class TimeValueListPool
        {
            // A loose upper bound on concurrently animating elements, not a hard capacity limit.
            private const int MaxPoolSize = 16;

            private readonly Stack<List<TimeValue>> _durationPool = new();
            private readonly Stack<List<TimeValue>> _delayPool = new();

            internal List<TimeValue> RentDurationList(int ms) => RentTimeValueList(_durationPool, ms);
            internal void ReturnDurationList(List<TimeValue>? list) => ReturnTimeValueList(_durationPool, list);
            internal List<TimeValue> RentDelayList(int ms) => RentTimeValueList(_delayPool, ms);
            internal void ReturnDelayList(List<TimeValue>? list) => ReturnTimeValueList(_delayPool, list);
            // n-entry siblings for PropertyOverrides: rented EMPTY (the caller fills them directly, positionally
            // matching each override — see StyleAnimationScheduler.ApplyPropertyOverrideTransitionStyles) rather
            // than pre-filled from an intermediary int[], but drawn from the SAME pools the single-entry methods
            // above use (a rented list's capacity just grows to whatever size it was last asked for, so
            // ReturnTimeValueList already handles returning either shape without change).
            internal List<TimeValue> RentEmptyDurationList(int capacity) => RentEmptyTimeValueList(_durationPool, capacity);
            internal List<TimeValue> RentEmptyDelayList(int capacity) => RentEmptyTimeValueList(_delayPool, capacity);

            // Single-entry hot path: every enter / exit without PropertyOverrides rents exactly one of these per
            // animation.
            private static List<TimeValue> RentTimeValueList(Stack<List<TimeValue>> pool, int ms)
            {
                var list = RentEmptyTimeValueList(pool, capacity: 1);
                list.Add(new TimeValue(ms, TimeUnit.Millisecond));
                return list;
            }

            // Rents a list with no entries — either a fresh one sized to capacity, or a pooled one cleared of
            // whatever it held last. Shared by the single-entry rent above (which adds its one TimeValue itself)
            // and the PropertyOverrides path (which fills several, positionally, in its own loop).
            private static List<TimeValue> RentEmptyTimeValueList(Stack<List<TimeValue>> pool, int capacity)
            {
                if (!pool.TryPop(out var list))
                {
                    list = new List<TimeValue>(capacity);
                }
                else
                {
                    list.Clear();
                }
                return list;
            }

            private static void ReturnTimeValueList(Stack<List<TimeValue>> pool, List<TimeValue>? list)
            {
                if (list != null && pool.Count < MaxPoolSize)
                {
                    pool.Push(list);
                }
            }
        }

    }
}
