using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.Editor;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the frame a tween enter or exit swaps in: at the first scheduler update after the element has been
    /// styled at its from-pose and any stagger has passed, whether the commit that played it ran inside a scheduler
    /// update or outside one. A panel that styles nothing has the element styled by the scheduler once
    /// StyleAnimateDriver.TickMs has passed. A from-pose takes effect with no transition on a styled element, while a
    /// replayed enter, a variant exit, a preset exit and an exit replacing an unfinished enter go on from what the
    /// element shows, a preset exit on a driven clock included, and a re-added key sends that last one back to its
    /// resting pose. An exit replacing an unfinished enter holds what it moves at the value the enter had reached until
    /// its stagger and delay have passed, on the panel clock too, and what it does not move runs on. Frames are 8 ms, shorter than that wait, so a swap
    /// waiting it out starts its transition a frame later than one that follows the style pass.
    /// </summary>
    internal sealed class MotionEnterStartFrameTests : PanelTestBase
    {
        private const long FrameMs = 8;

        private static readonly Dictionary<string, MotionVariant> s_fade = new()
        {
            ["hidden"] = "opacity-0",
            ["visible"] = "opacity-100",
        };

        private static readonly StyleTransitionConfig s_linearSecond = new() { DurationSec = 1f, Easing = EasingMode.Linear };

        private static readonly StyleTransitionConfig s_classicLinearSecond = new()
        {
            DurationSec = 1f, Easing = EasingMode.Linear, EnterFromClass = "opacity-0", EnterToClass = "opacity-100",
        };

        private static readonly StyleTransitionConfig s_classicFadeBothWays = new()
        {
            DurationSec = 1f, Easing = EasingMode.Linear, EnterFromClass = "opacity-0", EnterToClass = "opacity-100",
            ExitFromClass = "opacity-100", ExitToClass = "opacity-0",
        };

        private static StateUpdater<bool> s_setShown;

        private StyleAnimationScheduler _scheduler;
        private StyleSheet _applicationSheet;
        private bool _retained;

        public override void TearDown()
        {
            _scheduler?.CancelAll();
            if (_applicationSheet != null)
            {
                UnityEngine.Object.DestroyImmediate(_applicationSheet);
                _applicationSheet = null;
            }
            base.TearDown();
            if (_retained)
            {
                MotionClock.ReleaseMount();
                _retained = false;
            }
        }

        // An element on the panel the panel has not styled yet.
        private VisualElement Unstyled()
        {
            var element = new VisualElement { name = "m" };
            _window.rootVisualElement.Add(element);
            return element;
        }

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        private static VNode EnteringMotion()
            => V.Motion(key: "m", name: "m", variants: s_fade, initial: "hidden", animate: "visible",
                transition: s_linearSecond);

        [Component(Compiler = false)]
        private static VNode StandaloneToggler()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_setShown = setShown;
            return V.Div(name: "toggler", children: shown ? new[] { EnteringMotion() } : Array.Empty<VNode>());
        }

        [Component(Compiler = false)]
        private static VNode PresenceToggler()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_setShown = setShown;
            return V.AnimatePresence(children: shown
                ? new VNode[] { V.Motion(key: "m", name: "m", transition: s_classicLinearSecond) }
                : Array.Empty<VNode>());
        }

        [Component(Compiler = false)]
        private static VNode ReAddToggler()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.AnimatePresence(children: shown
                ? new VNode[] { V.Motion(key: "m", name: "m", transition: s_classicFadeBothWays) }
                : Array.Empty<VNode>());
        }

        private IPanel Panel => _window.rootVisualElement.panel;

        // A frame: the scheduler, the running transitions, then the style and layout pass.
        private void Frame(long ms)
        {
            UseFrameFakeClockHost.Ms += ms;
            EditorPanelTestHelpers.DriveSchedulerOnce(Panel);
            EditorPanelTestHelpers.DriveAnimationsOnce(Panel);
            ForcePanelUpdate(Panel);
        }

        private void StartFakeClock()
        {
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(Panel, UseFrameFakeClockHost.ReadFakeClock);
        }

        // The Motion's opacity two frames after the one whose scheduler update ran the drain that mounted it; NaN
        // where that drain is not what mounted it.
        private float OpacityAfterAMountInsideATick(Func<VNode> toggler)
        {
            StartFakeClock();
            _mounted = V.Mount(_window.rootVisualElement, V.Component(toggler, key: "root"));
            ForcePanelUpdate(Panel);
            s_setShown.Invoke(true);
            var mountedLater = _window.rootVisualElement.Q("m") == null;
            Frame(0);
            var mountedByTheTick = mountedLater && _window.rootVisualElement.Q("m") != null;
            Frame(FrameMs);
            Frame(FrameMs);
            return mountedByTheTick ? _window.rootVisualElement.Q("m").resolvedStyle.opacity : float.NaN;
        }

        // The Motion's opacity two frames after a commit outside any scheduler update mounted it, the first of them
        // opened by the repaint's own pass, which updates the scheduler ahead of its style pass where the hierarchy
        // changed since the scheduler's last update, as the mount changed it.
        private float OpacityAfterAMountOutsideATick()
        {
            StartFakeClock();
            _mounted = V.Mount(_window.rootVisualElement, EnteringMotion());
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(FrameMs);
            return _window.rootVisualElement.Q("m").resolvedStyle.opacity;
        }

        [Test]
        public void Given_AStandaloneMotionMountedInsideASchedulerUpdate_When_TwoFramesRun_Then_ItHasLeftItsInitialPose()
        {
            // Act
            var opacity = OpacityAfterAMountInsideATick(StandaloneToggler);

            // Assert
            Assert.That(opacity, Is.GreaterThan(0f));
        }

        [Test]
        public void Given_APresenceEnterMountedInsideASchedulerUpdate_When_TwoFramesRun_Then_ItHasLeftItsFromClass()
        {
            // Act
            var opacity = OpacityAfterAMountInsideATick(PresenceToggler);

            // Assert
            Assert.That(opacity, Is.GreaterThan(0f));
        }

        [Test]
        public void Given_AStandaloneMotionMountedOutsideASchedulerUpdate_When_TwoFramesRun_Then_ItHasLeftItsInitialPose()
        {
            // Act
            var opacity = OpacityAfterAMountOutsideATick();

            // Assert
            Assert.That(opacity, Is.GreaterThan(0f));
        }

        // GREEN_ON_BASE(characterization): in these frames the base swaps after the element's first style pass.
        // Swap with no wait, as `host.schedule.Execute(startAction)`, and this reddens: the repaint's scheduler update
        // ahead of that pass swaps, and the element is first styled at its animate pose.
        [Test]
        public void Given_AStandaloneMotionMountedOutsideASchedulerUpdate_When_TwoFramesRun_Then_ItHasNotReachedItsAnimatePose()
        {
            // Act
            var opacity = OpacityAfterAMountOutsideATick();

            // Assert
            Assert.That(opacity, Is.LessThan(1f));
        }

        [Test]
        public void Given_AMotionOnAPanelThatUpdatesOnlyItsScheduler_When_FramesFollowTheSwap_Then_ItIsStillFadingIn()
        {
            // Arrange
            StartFakeClock();
            _mounted = V.Mount(_window.rootVisualElement, EnteringMotion());
            var element = _window.rootVisualElement.Q("m");

            // Act — one scheduler update a tick after the mount, with no style pass before it.
            UseFrameFakeClockHost.Ms += StyleAnimateDriver.TickMs;
            EditorPanelTestHelpers.DriveSchedulerOnce(Panel);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.LessThan(1f));
        }
    
        [Test]
        public void Given_AStaggeredEnterWhoseDelayRunsOutBeforeItsElementIsStyled_When_TwoFramesRun_Then_ItHasNotReachedItsAnimatePose()
        {
            // Arrange
            StartFakeClock();
            var element = Unstyled();
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond,
                additionalDelaySec: 0.05f);
            UseFrameFakeClockHost.Ms += 50;
            EditorPanelTestHelpers.DriveSchedulerOnce(Panel);
            ForcePanelUpdate(Panel);

            // Act
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.LessThan(1f));
        }

        [Test]
        public void Given_AnExitPlayedOnAnElementNotYetStyled_When_TwoFramesRun_Then_ItHasNotReachedItsExitPose()
        {
            // Arrange
            StartFakeClock();
            var element = Unstyled();
            _scheduler = new StyleAnimationScheduler();
            var fadeOut = new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, ExitFromClass = "opacity-100", ExitToClass = "opacity-0",
            };
            _scheduler.PlayExit(element, fadeOut, onComplete: null);
            ForcePanelUpdate(Panel);

            // Act
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.GreaterThan(0f));
        }
    
        // GREEN_ON_BASE(characterization): the base swaps a styled element's staggered enter once its delay has passed.
        // Compare `waitedMs > delayMs` in ScheduleSwapOnceStyled and this reddens: the update at the delay waits on.
        [Test]
        public void Given_AStaggeredEnterWhoseElementIsStyledBeforeItsDelayRunsOut_When_TheUpdateAtItsDelayRuns_Then_ItSwaps()
        {
            // Arrange
            StartFakeClock();
            var element = Unstyled();
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond,
                additionalDelaySec: 0.05f);
            ForcePanelUpdate(Panel);

            // Act
            UseFrameFakeClockHost.Ms += 50;
            EditorPanelTestHelpers.DriveSchedulerOnce(Panel);

            // Assert
            Assert.That(element.ClassListContains("opacity-100"), Is.True);
        }

        // GREEN_ON_BASE(characterization): the base waits a tick before swapping an enter on a styled element.
        // Swap with no wait, as `host.schedule.Execute(startAction)`, and this reddens: the repaint's scheduler update
        // swaps before the style pass that follows it.
        [Test]
        public void Given_AnEnterOnAnElementAlreadyStyled_When_TheRepaintUpdatesTheSchedulerBeforeStyling_Then_ItHasNotSwapped()
        {
            // Arrange — a sibling added after the play changes the hierarchy, so the repaint's pass updates the
            // scheduler before it styles.
            StartFakeClock();
            var element = Unstyled();
            element.AddToClassList("opacity-100");
            ForcePanelUpdate(Panel);
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond);
            _window.rootVisualElement.Add(new VisualElement());
            var updated = false;
            _window.rootVisualElement.schedule.Execute(() => updated = true);

            // Act
            ForcePanelUpdate(Panel);

            // Assert — null where the repaint's pass ran no scheduler update.
            Assert.That(updated ? element.ClassListContains("opacity-0") : (bool?)null, Is.EqualTo(true));
        }

        // GREEN_ON_BASE(characterization): the base swaps an enter on a styled element at the update a tick after it.
        // Make the swap due only where `waitedMs > delayMs + StyleAnimateDriver.TickMs`, styled or not, and this
        // reddens: that update waits on.
        [Test]
        public void Given_AnEnterOnAnElementAlreadyStyled_When_TheUpdateATickAfterItRuns_Then_ItSwaps()
        {
            // Arrange
            StartFakeClock();
            var element = Unstyled();
            element.AddToClassList("opacity-100");
            ForcePanelUpdate(Panel);
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond);
            ForcePanelUpdate(Panel);
            // Whether the play took its to-class off, which the swap puts back.
            var stripped = !element.ClassListContains("opacity-100");

            // Act
            UseFrameFakeClockHost.Ms += StyleAnimateDriver.TickMs;
            EditorPanelTestHelpers.DriveSchedulerOnce(Panel);

            // Assert — null where the play left its to-class on, so its presence would say nothing of the swap.
            Assert.That(stripped ? element.ClassListContains("opacity-100") : (bool?)null, Is.EqualTo(true));
        }

        // An element on the panel the panel has styled, carrying one class of the bundled sheet.
        private VisualElement Styled(string className)
        {
            var element = Unstyled();
            element.AddToClassList(className);
            ForcePanelUpdate(Panel);
            return element;
        }

        [Component(Compiler = false)]
        private static VNode PoseToggler()
        {
            var (hidden, setHidden) = Hooks.UseState(false);
            s_setShown = setHidden;
            return V.Motion(key: "m", name: "m", variants: s_fade, animate: hidden ? "hidden" : "visible",
                transition: s_linearSecond);
        }

        [Test]
        public void Given_ASettledMotion_When_ItsAnimateLabelChangesAndTwoFramesRun_Then_ItHasLeftItsOldPose()
        {
            // Arrange — enterOnMount plays nothing here: no initial label, and the second is past by the change.
            StartFakeClock();
            _mounted = V.Mount(_window.rootVisualElement, V.Component(PoseToggler, key: "root"));
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var element = _window.rootVisualElement.Q("m");
            var settled = element.resolvedStyle.opacity;

            // Act — the sibling has the next repaint update the scheduler ahead of its style pass.
            s_setShown.Invoke(true);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            _window.rootVisualElement.Add(new VisualElement());
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert — NaN where the Motion had not come to rest at its first pose.
            Assert.That(settled == 1f ? element.resolvedStyle.opacity : float.NaN, Is.GreaterThan(0f).And.LessThan(1f));
        }

        [Test]
        public void Given_AStyledElement_When_AnEnterPlaysOnItAndThreeFramesRun_Then_ItStartsFromItsFromPose()
        {
            // Arrange
            StartFakeClock();
            var element = Styled("opacity-100");
            _scheduler = new StyleAnimationScheduler();

            // Act
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.LessThan(0.5f));
        }

        // GREEN_ON_BASE(characterization): the base swaps a tick after the play, from a from-class the element was
        // already styled with. Drop the class toggle from StyleFromPoseAfresh and this reddens: no pass styles the
        // element again before the swap, so the one after it gives the animate pose with no transition.
        [Test]
        public void Given_AnEnterFromAClassLeftByAnEarlierEnter_When_ThreeFramesRun_Then_ItIsStillFading()
        {
            // Arrange — the element has played an enter to its end: a first play restyles it by what it adds.
            StartFakeClock();
            var element = Styled("opacity-100");
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(2000);
            Frame(2000);

            // Act
            _scheduler.PlayVariantEnter(element, new[] { "opacity-100" }, new[] { "opacity-0" }, s_linearSecond);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.GreaterThan(0.5f));
        }

        private static readonly StyleTransitionConfig s_linearPresetFade =
            StyleTransition.Fade.With(durationSec: 1f, easing: EasingMode.Linear, exitEasing: EasingMode.Linear);

        [Test]
        public void Given_APresetExitStaggeredOnAHalfOpaqueElement_When_HalfASecondPasses_Then_ItStillShowsHalfOpacity()
        {
            // Arrange
            StartFakeClock();
            var element = Styled("opacity-50");
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayExit(element, s_linearPresetFade, onComplete: null, additionalDelaySec: 1f);

            // Act
            Frame(FrameMs);
            Frame(500);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.5f).Within(0.01f));
        }

        // GREEN_ON_BASE(characterization): the base starts a driven preset exit at its from-class, which this element
        // shows. Drop `_interruptedEnters.Remove(element)` from CancelExitForTeardown and this reddens: the exit starts
        // from what the torn-down enter drew.
        [Test]
        public void Given_ADrivenEnterStoppedByATeardown_When_APresetExitPlaysOnTheElement_Then_ItDrawsWhatItShows()
        {
            // Arrange — the cleaner cancels both flavours; the element is then used again.
            StartFakeClock();
            var clock = new SteppedClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler { Clock = clock };
            _scheduler.PlayEnter(element, s_linearPresetFade);
            Step(clock, FrameMs);
            Step(clock, 500);
            var drawn = element.style.opacity.value;
            _scheduler.CancelEnter(element);
            _scheduler.CancelExitForTeardown(element);
            Frame(FrameMs);

            // Act
            _scheduler.PlayExit(element, s_linearPresetFade, onComplete: null);

            // Assert — NaN where the enter was not part way.
            var partWay = drawn > 0.1f && drawn < 0.9f;
            Assert.That(partWay ? element.style.opacity.value : float.NaN, Is.EqualTo(1f).Within(0.01f));
        }

        // A driven variant exit that replaces an enter half way, played half way and then cancelled, as a re-added key
        // cancels it. reversalMs is how far into the reversal the clock has stepped when this returns.
        private VisualElement ReAddedAfterReplacingAnEnter(string from, string to, long reversalMs,
            TransitionType exitType = TransitionType.Tween)
        {
            StartFakeClock();
            var clock = new SteppedClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler { Clock = clock };
            _scheduler.PlayVariantEnter(element, new[] { from }, new[] { to }, s_linearSecond);
            Step(clock, FrameMs);
            Step(clock, 500);
            _scheduler.CancelEnter(element);
            var exit = new StyleTransitionConfig
            {
                Type = exitType, DurationSec = 1f, Easing = EasingMode.Linear, ExitFromClass = to, ExitToClass = from,
            };
            _scheduler.PlayExit(element, exit, onComplete: null, restoreFromOnCancel: true);
            Step(clock, FrameMs);
            Step(clock, 500);
            _scheduler.CancelExit(element, new[] { to });
            Step(clock, FrameMs);
            Step(clock, reversalMs);
            return element;
        }

        // GREEN_ON_BASE(characterization): the base's exit starts at its from-pose, which is where it heads back to.
        // Pass `fromDrawn: true` in StartDriven and this reddens: the reversal heads to the mid-enter value.
        [Test]
        public void Given_AnExitThatReplacedAnEnter_When_ItsKeyComesBack_Then_ItHeadsToItsRestingOpacity()
        {
            // Act — the exit left 0.25 and reverses over half a second.
            var element = ReAddedAfterReplacingAnEnter("opacity-0", "opacity-100", reversalMs: 300);

            // Assert — the mid-enter value the exit started from is 0.5.
            Assert.That(element.resolvedStyle.opacity, Is.InRange(0.55f, 0.95f));
        }

        // GREEN_ON_BASE(characterization): as the opacity case above. Set the continued color channel's Rest to null
        // in BezierTweenDriver.ContinueFrom and this reddens.
        [Test]
        public void Given_AnExitThatReplacedAnEnter_When_ItsKeyComesBack_Then_ItHeadsToItsRestingColor()
        {
            // Act
            var element = ReAddedAfterReplacingAnEnter("bg-[#ff0000]", "bg-[#0000ff]", reversalMs: 300);

            // Assert — blue is half in the color the exit started from, and whole at rest.
            Assert.That(element.resolvedStyle.backgroundColor.b, Is.InRange(0.55f, 0.95f));
        }

        // GREEN_ON_BASE(characterization): the base's spring exit starts at its from-pose, which is where it heads back
        // to. Pass `keepsRest: false` in ContinueSpring and this reddens: the reversal settles at the mid-enter value.
        [TestCase("opacity", "opacity-0", "opacity-100")]
        [TestCase("color", "bg-[#ff0000]", "bg-[#0000ff]")]
        public void Given_ASpringExitThatReplacedAnEnter_When_ItsKeyComesBack_Then_ItSettlesAtItsRestingPose(
            string property, string from, string to)
        {
            // Act
            var element = ReAddedAfterReplacingAnEnter(from, to, reversalMs: 5000, TransitionType.Spring);

            // Assert
            Assert.That(Progress(element, property), Is.EqualTo(1f).Within(0.01f));
        }

        [Test]
        public void Given_APresetExitOnADrivenClock_When_ItStartsOnAHalfOpaqueElement_Then_ItDrawsWhatItShows()
        {
            // Arrange
            StartFakeClock();
            var element = Styled("opacity-50");
            _scheduler = new StyleAnimationScheduler { Clock = new SteppedClock() };

            // Act
            _scheduler.PlayExit(element, s_linearPresetFade, onComplete: null);

            // Assert
            Assert.That(element.style.opacity.value, Is.EqualTo(0.5f).Within(0.01f));
        }

        [Test]
        public void Given_ADrivenEnterPartWay_When_APresetExitReplacesIt_Then_ItDrawsWhatTheEnterDrew()
        {
            // Arrange
            StartFakeClock();
            var clock = new SteppedClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler { Clock = clock };
            _scheduler.PlayEnter(element, s_linearPresetFade);
            Step(clock, FrameMs);
            Step(clock, 500);
            var drawn = element.style.opacity.value;

            // Act — as a presence's removal cancels the enter, then plays the exit.
            _scheduler.CancelEnter(element);
            _scheduler.PlayExit(element, s_linearPresetFade, onComplete: null);

            // Assert — NaN where the enter was not part way.
            var partWay = drawn > 0.1f && drawn < 0.9f;
            Assert.That(partWay ? element.style.opacity.value : float.NaN, Is.EqualTo(drawn).Within(0.01f));
        }

        [Test]
        public void Given_AnEnterHeldAtItsFromPose_When_ARepeatingExitReplacesIt_Then_ItDrawsWhatTheElementShows()
        {
            // Arrange — no transition runs on the held element and no driver draws it; the exit repeats, so one does.
            StartFakeClock();
            var element = Unstyled();
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayEnter(element, s_classicLinearSecond, additionalDelaySec: 1f);
            Frame(FrameMs);
            var held = element.resolvedStyle.opacity;
            var repeating = new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, Repeat = 1f, ExitFromClass = "opacity-100",
                ExitToClass = "opacity-0",
            };

            // Act
            _scheduler.CancelEnter(element);
            _scheduler.PlayExit(element, repeating, onComplete: null);

            // Assert — NaN where the enter was not holding the element at its from-pose.
            Assert.That(held == 0f ? element.style.opacity.value : float.NaN, Is.EqualTo(0f));
        }

        [Test]
        public void Given_AClassicChildExiting_When_ItIsReAddedBeforeTheExitSwaps_Then_ItStaysAtRest()
        {
            // Arrange — entered and settled.
            StartFakeClock();
            _mounted = V.Mount(_window.rootVisualElement, V.Component(ReAddToggler, key: "root"));
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var element = _window.rootVisualElement.Q("m");
            var settled = element.resolvedStyle.opacity;

            // Act — removed, then back before any scheduler update.
            s_setShown.Invoke(false);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_setShown.Invoke(true);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert — NaN where the child had not come to rest, or came back as another element.
            var same = ReferenceEquals(_window.rootVisualElement.Q("m"), element);
            Assert.That(settled == 1f && same ? element.resolvedStyle.opacity : float.NaN, Is.EqualTo(1f));
        }

        // A frame on which the clock a driven play reads advances with the panel's.
        private void Step(SteppedClock clock, long ms)
        {
            clock.Now += ms / 1000.0;
            Frame(ms);
        }

        [Test]
        public void Given_AClassicChildOnItsOwnClock_When_ItIsReAddedBeforeItsExitStarts_Then_ItStaysAtRest()
        {
            // Arrange — entered, past the delay both ways take.
            StartFakeClock();
            var clock = new SteppedClock();
            _mounted = V.Mount(_window.rootVisualElement, V.Component(DelayedReAddToggler, key: "root"),
                new MountOptions { MotionClock = clock });
            ForcePanelUpdate(Panel);
            Step(clock, 2000);
            Step(clock, 2000);
            var element = _window.rootVisualElement.Q("m");
            var settled = element.resolvedStyle.opacity;

            // Act — removed, then back inside the exit's delay.
            s_setShown.Invoke(false);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_setShown.Invoke(true);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Frame(FrameMs);

            // Assert — NaN where the child had not come to rest.
            Assert.That(settled == 1f ? element.resolvedStyle.opacity : float.NaN, Is.EqualTo(1f));
        }

        [Test]
        public void Given_AClassicChildOnItsOwnClock_When_ItIsReAddedAFrameIntoItsExitDelay_Then_ItStaysAtRest()
        {
            // Arrange — entered, past the delay both ways take.
            StartFakeClock();
            var clock = new SteppedClock();
            _mounted = V.Mount(_window.rootVisualElement, V.Component(DelayedReAddToggler, key: "root"),
                new MountOptions { MotionClock = clock });
            ForcePanelUpdate(Panel);
            Step(clock, 2000);
            Step(clock, 2000);
            var element = _window.rootVisualElement.Q("m");
            var settled = element.resolvedStyle.opacity;

            // Act — removed, then back a frame later, still inside the exit's delay.
            s_setShown.Invoke(false);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Step(clock, FrameMs);
            s_setShown.Invoke(true);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Frame(FrameMs);

            // Assert — NaN where the child had not come to rest.
            Assert.That(settled == 1f ? element.resolvedStyle.opacity : float.NaN, Is.EqualTo(1f));
        }

        private static readonly StyleTransitionConfig s_delayedFade = new()
        {
            DurationSec = 1f, DelaySec = 0.5f, Easing = EasingMode.Linear, EnterFromClass = "opacity-0",
            EnterToClass = "opacity-100", ExitFromClass = "opacity-100", ExitToClass = "opacity-0",
        };

        [Component(Compiler = false)]
        private static VNode DelayedReAddToggler()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.AnimatePresence(children: shown
                ? new VNode[] { V.Motion(key: "m", name: "m", transition: s_delayedFade) }
                : Array.Empty<VNode>());
        }

        private static int s_exitCompletions;

        // The longest duration a play accepts.
        private static readonly StyleTransitionConfig s_linearTenSeconds = new() { DurationSec = 10f, Easing = EasingMode.Linear };

        // The preset's own classes: the replayed enter's opacity-* classes would displace an opacity-* exit class.
        [Component(Compiler = false)]
        private static VNode AnchorOverASlowExitToggler()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            var child = V.Motion(key: "c", variants: s_fade, animate: "visible", exit: "hidden",
                transition: s_linearTenSeconds);
            return V.AnimatePresence(onExitComplete: () => s_exitCompletions++, children: shown
                ? new VNode[]
                {
                    V.Motion(key: "m", name: "m", transition: StyleTransition.Fade, children: new VNode[] { child }),
                }
                : Array.Empty<VNode>());
        }

        [Test]
        public void Given_AClassicAnchorFadedOutWhileItsRemovalIsStillHeld_When_ItsKeyIsReAdded_Then_ItComesBack()
        {
            // Arrange
            StartFakeClock();
            s_exitCompletions = 0;
            _mounted = V.Mount(_window.rootVisualElement, V.Component(AnchorOverASlowExitToggler, key: "root"));
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var element = _window.rootVisualElement.Q("m");
            s_setShown.Invoke(false);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Frame(2000);
            Frame(2000);
            var held = element.resolvedStyle.opacity == 0f && s_exitCompletions == 0
                && !_mounted.Root.Reconciler.Context.StyleAnimationScheduler.IsExiting(element);

            // Act
            s_setShown.Invoke(true);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Frame(2000);
            Frame(2000);

            // Assert — NaN where the anchor's exit had not finished under a removal still held.
            var same = ReferenceEquals(_window.rootVisualElement.Q("m"), element);
            Assert.That(held && same ? element.resolvedStyle.opacity : float.NaN, Is.EqualTo(1f));
        }

        private sealed class SteppedClock : MotionClock
        {
            public double Now;

            public override double NowSec => Now;
        }

        // Drop `|| RunningStyleAnimations.Any(element) != false` from StyleFromPoseAfresh and this reddens: the pass
        // after the replay shows the from-pose.
        [Test]
        public void Given_AnEnterStillRunning_When_ItIsPlayedAgainAndAFrameRuns_Then_ItDoesNotShowTheFromPose()
        {
            // Arrange
            StartFakeClock();
            var element = Styled("opacity-100");
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(500);
            var reached = element.resolvedStyle.opacity;

            // Act
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond);
            Frame(FrameMs);

            // Assert — NaN where the first enter was not under way.
            Assert.That(reached > 0.2f && reached < 0.8f ? element.resolvedStyle.opacity : float.NaN,
                Is.GreaterThan(0.2f));
        }

        private static readonly StyleTransitionConfig s_variantFadeOut = new()
        {
            DurationSec = 1f, Easing = EasingMode.Linear, ExitFromClass = "opacity-100", ExitToClass = "opacity-0",
        };

        // An element whose panel-clock fade-in is half way, the opacity it shows, and NaN for that where it is not part
        // way.
        private (VisualElement Element, float Reached) HalfFadedIn(bool variant)
        {
            StartFakeClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler();
            if (variant)
            {
                _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond);
            }
            else
            {
                _scheduler.PlayEnter(element, s_linearPresetFade);
            }
            Frame(StyleAnimateDriver.TickMs);
            Frame(FrameMs);
            Frame(500);
            var reached = element.resolvedStyle.opacity;
            return (element, reached > 0.3f && reached < 0.7f ? reached : float.NaN);
        }

        // As a presence's removal cancels the enter, then plays the exit, and the frame that commits them styles it.
        private void Replace(VisualElement element, bool variant, float staggerSec, StyleTransitionConfig config = null)
        {
            _scheduler.CancelEnter(element);
            _scheduler.PlayExit(element, config ?? (variant ? s_variantFadeOut : s_linearPresetFade), onComplete: null,
                restoreFromOnCancel: variant, additionalDelaySec: staggerSec);
            ForcePanelUpdate(Panel);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AnEnterPartWay_When_AStaggeredExitReplacesItAndHalfTheStaggerPasses_Then_ItHoldsTheValueReached(
            bool variant)
        {
            // Arrange
            var (element, reached) = HalfFadedIn(variant);

            // Act
            Replace(element, variant, staggerSec: 1f);
            Frame(FrameMs);
            Frame(500);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(reached).Within(0.001f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AnEnterPartWay_When_AStaggeredExitReplacesItAndItsSlotPasses_Then_ItFadesFromTheValueReached(
            bool variant)
        {
            // Arrange
            var (element, reached) = HalfFadedIn(variant);

            // Act — a transition back to where the enter began runs for the half second the enter had taken.
            Replace(element, variant, staggerSec: 1f);
            Frame(FrameMs);
            Frame(1000);
            Frame(250);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(reached / 2f).Within(0.05f));
        }

        [Test]
        public void Given_AnEnterPartWay_When_ADelayedExitReplacesIt_Then_TheNextFrameHoldsTheValueReached()
        {
            // Arrange
            var (element, reached) = HalfFadedIn(variant: true);
            var delayed = new StyleTransitionConfig
            {
                DurationSec = 1f, DelaySec = 1f, Easing = EasingMode.Linear, ExitFromClass = "opacity-100",
                ExitToClass = "opacity-0",
            };

            // Act
            Replace(element, variant: true, staggerSec: 0f, delayed);
            Frame(100);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(reached).Within(0.001f));
        }

        [Test]
        public void Given_AnEnterPartWay_When_AnExitWhoseWaitNeverEndsReplacesIt_Then_ItHoldsTheValueReached()
        {
            // Arrange
            var (element, reached) = HalfFadedIn(variant: true);

            // Act
            Replace(element, variant: true, staggerSec: float.PositiveInfinity);
            Frame(FrameMs);
            Frame(2000);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(reached).Within(0.001f));
        }

        // Each reading runs from 0 at the from-class to 1 at the to-class.
        private static float Progress(VisualElement element, string property) => property switch
        {
            "opacity" => element.resolvedStyle.opacity,
            "translate" => 1f - element.resolvedStyle.translate.x / 100f,
            "scale" => (element.resolvedStyle.scale.value.x - 0.5f) / 0.5f,
            "rotate" => 1f - element.resolvedStyle.rotate.angle.ToDegrees() / 90f,
            "width" => (element.resolvedStyle.width - 100f) / 100f,
            _ => element.resolvedStyle.backgroundColor.b,
        };

        [TestCase("opacity", "opacity-0", "opacity-100")]
        [TestCase("translate", "translate-x-[100px]", "translate-x-[0px]")]
        [TestCase("scale", "scale-50", "scale-100")]
        [TestCase("rotate", "rotate-90", "rotate-0")]
        [TestCase("width", "w-[100px]", "w-[200px]")]
        [TestCase("color", "bg-[#ff0000]", "bg-[#0000ff]")]
        public void Given_ASpringEnterPartWay_When_AStaggeredTweenExitReplacesIt_Then_ItHoldsTheValueReached(
            string property, string from, string to)
        {
            // Arrange
            StartFakeClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { from }, new[] { to },
                new StyleTransitionConfig { Type = TransitionType.Spring, Stiffness = 20f, Damping = 10f });
            for (var i = 0; i < 20; i++)
            {
                Frame(StyleAnimateDriver.TickMs);
            }
            var reached = Progress(element, property);

            // Act
            Replace(element, variant: true, staggerSec: 1f, new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, ExitFromClass = to, ExitToClass = from,
            });
            Frame(FrameMs);
            Frame(500);

            // Assert — NaN where the enter was not part way.
            Assert.That(Progress(element, property),
                Is.EqualTo(reached > 0.1f && reached < 0.9f ? reached : float.NaN).Within(0.01f));
        }

        [TestCase("opacity", "opacity-0", "opacity-100")]
        [TestCase("translate", "translate-x-[100px]", "translate-x-[0px]")]
        [TestCase("scale", "scale-50", "scale-100")]
        [TestCase("rotate", "rotate-90", "rotate-0")]
        [TestCase("width", "w-[100px]", "w-[200px]")]
        [TestCase("color", "bg-[#ff0000]", "bg-[#0000ff]")]
        public void Given_ASpringEnterPartWay_When_AStaggeredSpringExitReplacesIt_Then_ItHoldsTheValueReached(
            string property, string from, string to)
        {
            // Arrange
            StartFakeClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler();
            var spring = new StyleTransitionConfig
            {
                Type = TransitionType.Spring, Stiffness = 20f, Damping = 10f, ExitFromClass = to, ExitToClass = from,
            };
            _scheduler.PlayVariantEnter(element, new[] { from }, new[] { to }, spring);
            for (var i = 0; i < 20; i++)
            {
                Frame(StyleAnimateDriver.TickMs);
            }
            var reached = Progress(element, property);

            // Act
            Replace(element, variant: true, staggerSec: 1f, spring);
            Frame(FrameMs);
            Frame(500);

            // Assert — NaN where the enter was not part way.
            Assert.That(Progress(element, property),
                Is.EqualTo(reached > 0.1f && reached < 0.9f ? reached : float.NaN).Within(0.01f));
        }

        // GREEN_ON_BASE(characterization): the base runs the whole enter on through the exit's wait. Have
        // StyleTransitionHold.Moved.Differ return true and this reddens: the scale waits with the opacity.
        [Test]
        public void Given_AnEnterMovingTwoValues_When_AStaggeredExitMovingOneReplacesIt_Then_TheOtherRunsOnToRest()
        {
            // Arrange
            StartFakeClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0", "scale-50" }, new[] { "opacity-100", "scale-100" },
                s_linearSecond);
            Frame(StyleAnimateDriver.TickMs);
            Frame(FrameMs);
            Frame(500);
            var partWay = element.resolvedStyle.scale.value.x < 0.9f;

            // Act
            Replace(element, variant: true, staggerSec: 5f);
            Frame(FrameMs);
            Frame(700);

            // Assert — NaN where the enter was not part way.
            Assert.That(partWay ? element.resolvedStyle.scale.value.x : float.NaN, Is.EqualTo(1f).Within(0.001f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AnEnterStillWaitingItsStagger_When_AStaggeredExitReplacesIt_Then_ItHoldsTheEntersFromPose(
            bool styled)
        {
            // Arrange — removed before its slot, on an element the panel has or has not styled at the from-pose.
            StartFakeClock();
            var element = Unstyled();
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond,
                additionalDelaySec: 1f);
            if (styled)
            {
                Frame(FrameMs);
            }

            // Act
            Replace(element, variant: true, staggerSec: 1f);
            Frame(FrameMs);
            Frame(500);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0f));
        }

        // GREEN_ON_BASE(characterization): the base's exit has not swapped, so its cancel leaves the enter to run on.
        // Return 0 from StyleTransitionHold.End without its Resume and this reddens: the enter stays where it was held.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_AStaggeredExitHoldingAnEntersValue_When_ItIsCancelledInItsWait_Then_ItReturnsToRest(bool variant)
        {
            // Arrange
            var (element, _) = HalfFadedIn(variant);
            Replace(element, variant, staggerSec: 5f);
            Frame(FrameMs);
            Frame(500);

            // Act
            _scheduler.CancelExit(element);
            Frame(FrameMs);
            Frame(1200);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(1f));
        }

        // GREEN_ON_BASE(characterization): the base's exit pose has shown the resting value since the exit started.
        // Have ApplyTransitionStyles leave a zero duration at 0 ms rather than 1 and this reddens: the value goes back
        // on the "all" entry's ten seconds.
        [Test]
        public void Given_AStaggeredExitLandingItsOpacityAtOnce_When_ItIsCancelledInItsWait_Then_TheOpacityGoesBackAtOnce()
        {
            // Arrange — over an enter still waiting its own stagger at opacity 0.
            StartFakeClock();
            var element = Unstyled();
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond,
                additionalDelaySec: 1f);
            Frame(FrameMs);
            Replace(element, variant: true, staggerSec: 1f, new StyleTransitionConfig
            {
                DurationSec = 10f, Easing = EasingMode.Linear, ExitFromClass = "opacity-100", ExitToClass = "opacity-0",
                PropertyOverrides = new[] { new StylePropertyTransition("opacity", durationSec: 0f) },
            });
            Frame(FrameMs);
            Frame(500);

            // Act
            _scheduler.CancelExit(element);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(1f));
        }

        private static bool Shows(VisualElement element, string cls) => cls switch
        {
            "absolute" => element.resolvedStyle.position == Position.Absolute,
            "italic" => element.resolvedStyle.unityFontStyleAndWeight == FontStyle.Italic,
            _ => element.resolvedStyle.flexDirection == FlexDirection.RowReverse,
        };

        // GREEN_ON_BASE(characterization): the base swaps every class at the slot. Pass `0L` for both waits
        // PlayTransitionExit gives ScheduleSwapOnceStyled and the cases with nothing past it redden; drop AddClasses(ToClasses) from
        // RunExitStartAction and those past the slot do.
        [TestCase("absolute", 0, false)]
        [TestCase("absolute", 700, true)]
        [TestCase("italic", 0, false)]
        [TestCase("italic", 700, true)]
        [TestCase("app-reversed", 0, false)]
        [TestCase("app-reversed", 700, true)]
        public void Given_AStaggeredExitReplacingAnEnter_When_ItsPoseSwitchesAProperty_Then_ThePropertySwitchesAfterItsSlot(
            string cls, int pastSlotMs, bool switched)
        {
            // Arrange — the last class is an application's own.
            var (element, reached) = HalfFadedIn(variant: true);
            _applicationSheet = ApplicationSheet();
            _window.rootVisualElement.styleSheets.Add(_applicationSheet);
            var exit = new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, ExitFromClass = "opacity-100", ExitToClass = "opacity-0 " + cls,
            };

            // Act
            Replace(element, variant: true, staggerSec: 1f, exit);
            Frame(FrameMs);
            Frame(500);
            if (pastSlotMs > 0)
            {
                Frame(500);
                Frame(pastSlotMs);
            }

            // Assert — null where the enter was not part way.
            Assert.That(float.IsNaN(reached) ? (bool?)null : Shows(element, cls), Is.EqualTo(switched));
        }

        private static StyleSheet ApplicationSheet()
        {
            var sheet = ScriptableObject.CreateInstance<StyleSheet>();
            var impl = Activator.CreateInstance(StockStyleSheetImport.Impl!, true)!;
            try
            {
                StockStyleSheetImport.Import!.Invoke(impl, new object[] { sheet, ".app-reversed { flex-direction: row-reverse; }" });
            }
            catch (TargetInvocationException)
            {
                // The importer reports through its context, which this instance has none of; what it stored is used.
            }
            return sheet;
        }

        [TestCase(TransitionType.Tween)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_ARingedEnterPartWay_When_AStaggeredExitReplacesIt_Then_ItsBandStartsAtTheOpacityReached(
            TransitionType type)
        {
            // Arrange
            var (element, reached) = HalfFadedIn(variant: true);
            var binding = RingOverlay.Attach(element, new RingSpec(hasRing: true,
                new RingBand(2f, 0f, Color.red, currentColor: false), fill: default, inset: false, outline: default),
                Array.Empty<string>());
            // Lays the band out: the geometry change copies the element's opacity onto it.
            ForcePanelUpdate(Panel);
            var exit = new StyleTransitionConfig
            {
                Type = type, DurationSec = 1f, ExitFromClass = "opacity-100", ExitToClass = "opacity-0",
            };

            // Act
            Replace(element, variant: true, staggerSec: 1f, exit);

            // Assert
            Assert.That(binding.Overlay.style.opacity.value, Is.EqualTo(reached).Within(0.001f));
        }

        // The hidden and the visible pose of the kinds that move one value other than a preset's opacity.
        private static readonly Dictionary<string, (string Hidden, string Visible)> s_poses = new()
        {
            ["variant"] = ("opacity-0", "opacity-100"),
            ["inline"] = ("opacity-[0.2]", "opacity-[0.9]"),
            ["color"] = ("bg-[#ff0000]", "bg-[#0000ff]"),
            ["rotate"] = ("rotate-90", "rotate-0"),
            ["width"] = ("w-[100px]", "w-[200px]"),
            ["filter"] = ("brightness-[0]", "brightness-[1]"),
            ["filter on its own timing"] = ("brightness-[0]", "brightness-[1]"),
            ["backdrop"] = ("backdrop-brightness-0", "backdrop-brightness-100"),
            ["discrete"] = ("opacity-0 justify-end", "opacity-100 justify-start"),
            ["omitted scale"] = ("opacity-0 scale-50", "opacity-100 scale-100"),
            ["omitted inline scale"] = ("opacity-0 scale-[0.5]", "opacity-100 scale-[1]"),
            ["omitted filter"] = ("opacity-0 brightness-[0]", "opacity-100 brightness-[1]"),
            ["repeated scale"] = ("opacity-0 scale-50", "opacity-100 scale-110"),
            ["omitted scale beside an application's class"] = ("opacity-0 scale-50", "opacity-100 scale-100 app-shown"),
            ["omitted padding"] = ("p-16", "p-0 opacity-100"),
            ["omitted margin"] = ("m-16", "m-0 opacity-100"),
            ["omitted radius"] = ("rounded-3xl", "rounded-none opacity-100"),
            ["omitted border width"] = ("border-[64px]", "border-[0px] opacity-100"),
            ["omitted minimum width"] = ("min-w-16", "min-w-0 opacity-100"),
            ["a button's omitted padding"] = ("p-16", "p-0 opacity-100"),
        };

        // The exit pose of the kinds whose exit is not their hidden pose.
        private static readonly Dictionary<string, string> s_exits = new()
        {
            ["discrete"] = "opacity-0 justify-center",
            ["omitted scale"] = "opacity-0",
            ["omitted inline scale"] = "opacity-0",
            ["omitted filter"] = "opacity-0",
            ["omitted scale beside an application's class"] = "opacity-0",
            ["repeated scale"] = "opacity-0 scale-110",
            ["omitted padding"] = "opacity-0",
            ["omitted margin"] = "opacity-0",
            ["omitted radius"] = "opacity-0",
            ["omitted border width"] = "opacity-0",
            ["omitted minimum width"] = "opacity-0",
            ["a button's omitted padding"] = "opacity-0",
        };

        private static readonly StyleTransitionConfig s_classicOmittingScale = new()
        {
            DurationSec = 1f, Easing = EasingMode.Linear, EnterFromClass = "opacity-0 scale-50",
            EnterToClass = "opacity-100 scale-100", ExitFromClass = "opacity-100 scale-100", ExitToClass = "opacity-0",
        };

        private static VNode StaggeredChild(string key, string kind)
        {
            if (kind == "preset")
            {
                return V.Motion(key: key, name: key, transition: s_linearPresetFade);
            }
            if (kind == "classic omitting scale")
            {
                return V.Motion(key: key, name: key, className: "transition-all", transition: s_classicOmittingScale);
            }
            var (hidden, visible) = s_poses[kind];
            // The entry's duration differs from the play's, so that UI Toolkit does not run the filter (EngineTimesFilterWrites).
            var transition = kind == "filter on its own timing"
                ? new StyleTransitionConfig
                {
                    DurationSec = 2f, Easing = EasingMode.Linear,
                    PropertyOverrides = new[] { new StylePropertyTransition("filter", 1f, EasingMode.Linear) },
                }
                : s_linearSecond;
            // A radius is fitted to the box, which an empty child has none of.
            var className = kind == "omitted radius" ? "transition-discrete w-40 h-40" : "transition-discrete";
            return V.Motion(key: key, name: key, className: className,
                variants: new Dictionary<string, MotionVariant>
                {
                    ["hidden"] = hidden, ["visible"] = visible, ["gone"] = s_exits.GetValueOrDefault(kind, hidden),
                },
                initial: "hidden", animate: "visible", exit: "gone", transition: transition,
                elementType: kind.StartsWith("a button's", StringComparison.Ordinal) ? typeof(Button) : null);
        }

        // What the child shows of the value its kind moves.
        private float Reading(VisualElement element, string kind) => kind switch
        {
            "preset" or "variant" or "inline" => element.resolvedStyle.opacity,
            "filter" or "filter on its own timing" => FirstBrightness(element),
            "backdrop" => _mounted.Root.Reconciler.Context.BackdropBindings[element].Layer.Shown()[0].A,
            _ => Progress(element, kind),
        };

        private static float FirstBrightness(VisualElement element)
        {
            foreach (var function in element.resolvedStyle.filter)
            {
                return function.GetParameter(0).floatValue;
            }
            return float.NaN;
        }

        private static string s_kind;
        private static AnimatePresenceMode s_mode;
        private static StateUpdater<string> s_setOrder;

        // The panel's own time, as the default clock is to a scheduler, read off the clock the cases step.
        private sealed class PanelClock : MotionClock
        {
            public override double NowSec => UseFrameFakeClockHost.Ms / 1000.0;

            internal override bool StepsOnPanelTime => true;
        }

        [Component(Compiler = false)]
        private static VNode StaggeredToggler()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(staggerSec: 0.5f, mode: s_mode, children: shown
                    ? new[] { StaggeredChild("a", s_kind), StaggeredChild("b", s_kind) }
                    : Array.Empty<VNode>()),
            });
        }

        [Component(Compiler = false)]
        private static VNode OrderedToggler()
        {
            var (order, setOrder) = Hooks.UseState("abcd");
            s_setOrder = setOrder;
            var children = new List<VNode>();
            foreach (var key in order)
            {
                children.Add(StaggeredChild(key.ToString(), "variant"));
            }
            return V.AnimatePresence(delayChildrenSec: 1f, children: children.ToArray());
        }

        // The second of two staggered children, about enteredMs past the slot its enter waits half a second for. The
        // slot falls in a short frame: a transition an inline write starts counts from the frame before it.
        private VisualElement SecondStaggeredChild(string kind, long enteredMs,
            AnimatePresenceMode mode = AnimatePresenceMode.Sync)
        {
            StartFakeClock();
            s_kind = kind;
            s_mode = mode;
            // Has the filter and the backdrop read the mount's clock, which a mount on the panel's time does not record.
            MotionClock.RetainMount();
            _retained = true;
            _mounted = V.Mount(_window.rootVisualElement, V.Component(StaggeredToggler, key: "root"),
                new MountOptions { MotionClock = new PanelClock() });
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            if (enteredMs > 0)
            {
                Frame(480);
                Frame(2 * FrameMs);
                Frame(enteredMs);
            }
            return _window.rootVisualElement.Q("b");
        }

        private void Show(bool shown)
        {
            s_setShown.Invoke(shown);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            ForcePanelUpdate(Panel);
        }

        [TestCase("preset", AnimatePresenceMode.Sync)]
        [TestCase("variant", AnimatePresenceMode.Sync)]
        [TestCase("inline", AnimatePresenceMode.Sync)]
        [TestCase("color", AnimatePresenceMode.Sync)]
        [TestCase("filter", AnimatePresenceMode.Sync)]
        [TestCase("filter on its own timing", AnimatePresenceMode.Sync)]
        [TestCase("backdrop", AnimatePresenceMode.Sync)]
        [TestCase("preset", AnimatePresenceMode.PopLayout)]
        [TestCase("variant", AnimatePresenceMode.PopLayout)]
        [TestCase("inline", AnimatePresenceMode.PopLayout)]
        [TestCase("color", AnimatePresenceMode.PopLayout)]
        [TestCase("rotate", AnimatePresenceMode.PopLayout)]
        [TestCase("width", AnimatePresenceMode.PopLayout)]
        public void Given_AStaggeredChildHalfEntered_When_ItIsRemoved_Then_ItHoldsTheValueReachedUntilItsSlot(
            string kind, AnimatePresenceMode mode)
        {
            // Arrange
            var element = SecondStaggeredChild(kind, enteredMs: 500, mode);
            var reached = Reading(element, kind);

            // Act
            Show(false);
            Frame(FrameMs);
            Frame(300);

            // Assert — NaN where the enter was not part way.
            Assert.That(Reading(element, kind),
                Is.EqualTo(reached > 0.3f && reached < 0.7f ? reached : float.NaN).Within(0.001f));
        }

        // How far from its hidden pose to its visible one the child shows the value its exit does not change.
        private static float Unchanged(VisualElement element, string kind) => kind switch
        {
            "omitted filter" => FirstBrightness(element),
            "repeated scale" => (element.resolvedStyle.scale.value.x - 0.5f) / 0.6f,
            "omitted padding" or "a button's omitted padding" => 1f - element.resolvedStyle.paddingLeft / 64f,
            "omitted margin" => 1f - element.resolvedStyle.marginLeft / 64f,
            "omitted radius" => 1f - element.resolvedStyle.borderTopLeftRadius / 24f,
            "omitted border width" => 1f - element.resolvedStyle.borderLeftWidth / 64f,
            "omitted minimum width" => 1f - element.resolvedStyle.minWidth.value / 64f,
            _ => Progress(element, "scale"),
        };

        // GREEN_ON_BASE(characterization): the base runs the whole enter on through the exit's wait. Have
        // StyleTransitionHold.Moved.Differ return true and every case reddens: the value waits with the opacity.
        [TestCase("omitted scale")]
        [TestCase("omitted inline scale")]
        [TestCase("omitted filter")]
        [TestCase("repeated scale")]
        [TestCase("omitted scale beside an application's class")]
        [TestCase("omitted padding")]
        [TestCase("omitted margin")]
        [TestCase("omitted radius")]
        [TestCase("omitted border width")]
        [TestCase("omitted minimum width")]
        [TestCase("classic omitting scale")]
        public void Given_AStaggeredChildHalfEntered_When_ItsExitLeavesAValueWhereItWasHeading_Then_ThatValueRunsOn(
            string kind)
        {
            // Arrange
            var element = SecondStaggeredChild(kind, enteredMs: 500);
            var reached = Unchanged(element, kind);

            // Act
            Show(false);
            Frame(FrameMs);
            Frame(300);

            // Assert — NaN where the enter was not part way.
            Assert.That(Unchanged(element, kind),
                Is.EqualTo(reached > 0.3f && reached < 0.6f ? reached + 0.308f : float.NaN).Within(0.02f));
        }

        [TestCase("omitted scale")]
        [TestCase("omitted inline scale")]
        [TestCase("omitted filter")]
        [TestCase("repeated scale")]
        [TestCase("omitted scale beside an application's class")]
        [TestCase("classic omitting scale")]
        public void Given_AStaggeredChildHalfEntered_When_ItsExitLeavesAValueWhereItWasHeading_Then_ItsOpacityHolds(
            string kind)
        {
            // Arrange
            var element = SecondStaggeredChild(kind, enteredMs: 500);
            var reached = element.resolvedStyle.opacity;

            // Act
            Show(false);
            Frame(FrameMs);
            Frame(300);

            // Assert — NaN where the enter was not part way.
            Assert.That(element.resolvedStyle.opacity,
                Is.EqualTo(reached > 0.3f && reached < 0.7f ? reached : float.NaN).Within(0.001f));
        }

        [Test]
        public void Given_AStaggeredButtonHalfEntered_When_ItsExitOmitsItsZeroPadding_Then_ThePaddingHolds()
        {
            // Arrange — without the class the button goes back to its own padding.
            var element = SecondStaggeredChild("a button's omitted padding", enteredMs: 500);
            var reached = Unchanged(element, "a button's omitted padding");

            // Act
            Show(false);
            Frame(FrameMs);
            Frame(300);

            // Assert — NaN where the enter was not part way.
            Assert.That(Unchanged(element, "a button's omitted padding"),
                Is.EqualTo(reached > 0.3f && reached < 0.7f ? reached : float.NaN).Within(0.001f));
        }

        // GREEN_ON_BASE(characterization): the base puts the whole resting pose back as the wait begins. Drop the
        // AddClasses of `kept` from ShowExitStart and this reddens: the scale heads for 1.
        [Test]
        public void Given_AStaggeredChildNotYetEntering_When_ItsExitRepeatsItsRestingScale_Then_ItGoesToThatScale()
        {
            // Arrange
            var element = SecondStaggeredChild("repeated scale", enteredMs: 0);

            // Act
            Show(false);
            Frame(FrameMs);
            Frame(400);

            // Assert
            Assert.That(Unchanged(element, "repeated scale"), Is.EqualTo(0.408f).Within(0.02f));
        }

        // left: how much of the value is left a quarter second past the slot. UI Toolkit runs a transition back to where
        // the enter began for the half second the enter had taken; in these swaps Velvet's own run the whole second.
        [TestCase("color", 0.5f)]
        [TestCase("filter", 0.5f)]
        [TestCase("filter on its own timing", 0.75f)]
        [TestCase("backdrop", 0.75f)]
        public void Given_AStaggeredChildHalfEntered_When_ItsExitsSlotPasses_Then_ItMovesFromTheValueReached(
            string kind, float left)
        {
            // Arrange
            var element = SecondStaggeredChild(kind, enteredMs: 500);
            var reached = Reading(element, kind);

            // Act
            Show(false);
            Frame(FrameMs);
            Frame(480);
            Frame(2 * FrameMs);
            Frame(250);

            // Assert — NaN where the enter was not part way.
            Assert.That(Reading(element, kind),
                Is.EqualTo(reached > 0.3f && reached < 0.7f ? reached * left : float.NaN).Within(0.03f));
        }

        // GREEN_ON_BASE(characterization): the base's exit waits its stagger ahead of its swap alone. Add
        // `play.OrchestrationSec` to the DelayOffsetSec PlayTransitionExit hands its transition and this reddens: the
        // switch comes half a second later.
        [Test]
        public void Given_AStaggeredChildUnderTransitionDiscrete_When_ItsExitIsPastHalfWay_Then_ItsJustifyContentHasSwitched()
        {
            // Arrange — removed before its enter switches justify-content, half way through.
            var element = SecondStaggeredChild("discrete", enteredMs: 200);

            // Act
            Show(false);
            Frame(FrameMs);
            Frame(500);
            Frame(FrameMs);
            Frame(700);

            // Assert
            Assert.That(element.resolvedStyle.justifyContent, Is.EqualTo(Justify.Center));
        }

        private void Order(string order)
        {
            s_setOrder.Invoke(order);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            ForcePanelUpdate(Panel);
        }

        [Test]
        public void Given_AnExitWaitingItsSlot_When_AReorderMovesItsElement_Then_ItHoldsTheValueReached()
        {
            // Arrange
            StartFakeClock();
            _mounted = V.Mount(_window.rootVisualElement, V.Component(OrderedToggler, key: "root"));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(980);
            Frame(2 * FrameMs);
            Frame(500);
            var element = _window.rootVisualElement.Q("b");
            var reached = element.resolvedStyle.opacity;
            Order("acd");
            Frame(FrameMs);
            var moves = 0;
            element.RegisterCallback<AttachToPanelEvent>(_ => moves++);

            // Act
            Order("dca");
            Frame(FrameMs);
            Order("cad");
            Frame(FrameMs);
            Order("acd");
            Frame(FrameMs);
            Frame(500);

            // Assert — NaN where no reorder moved the element, or the enter was not part way.
            var arranged = moves > 0 && reached > 0.3f && reached < 0.7f;
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(arranged ? reached : float.NaN).Within(0.001f));
        }

        [TestCase("preset", 0f, AnimatePresenceMode.Sync)]
        [TestCase("variant", 0f, AnimatePresenceMode.Sync)]
        [TestCase("inline", 0.2f, AnimatePresenceMode.Sync)]
        [TestCase("color", 0f, AnimatePresenceMode.Sync)]
        [TestCase("variant", 0f, AnimatePresenceMode.PopLayout)]
        [TestCase("inline", 0.2f, AnimatePresenceMode.PopLayout)]
        [TestCase("color", 0f, AnimatePresenceMode.PopLayout)]
        [TestCase("rotate", 0f, AnimatePresenceMode.PopLayout)]
        [TestCase("width", 0f, AnimatePresenceMode.PopLayout)]
        public void Given_AStaggeredChildNotYetEntering_When_ItIsRemoved_Then_ItHoldsItsInitialPose(string kind,
            float initial, AnimatePresenceMode mode)
        {
            // Arrange
            var element = SecondStaggeredChild(kind, enteredMs: 0, mode);

            // Act
            Show(false);
            Frame(FrameMs);
            Frame(300);

            // Assert
            Assert.That(Reading(element, kind), Is.EqualTo(initial).Within(0.001f));
        }

        // GREEN_ON_BASE(characterization): the base's child drifts to its resting pose on its own while it waits.
        // Drop `StyleAnimationClassUtils.RemoveClasses(element, pending.ToClasses, keptClasses, Context)` from
        // CancelPending and the first two cases redden: the child keeps the exit's classes. The last one's pose is inline
        // values, which FiberNodePatcher.RestoreInlineAfterExit writes back.
        [TestCase("preset", 1f)]
        [TestCase("variant", 1f)]
        [TestCase("inline", 0.9f)]
        public void Given_AStaggeredChildRemovedPartWay_When_ItIsReAddedDuringTheWait_Then_ItReturnsToItsRestingPose(
            string kind, float resting)
        {
            // Arrange
            var element = SecondStaggeredChild(kind, enteredMs: 500);
            Show(false);
            Frame(FrameMs);
            Frame(300);

            // Act
            Show(true);
            Frame(FrameMs);
            Frame(500);
            Frame(FrameMs);
            Frame(1200);

            // Assert — NaN where the child came back as another element.
            var same = ReferenceEquals(_window.rootVisualElement.Q("b"), element);
            Assert.That(same ? element.resolvedStyle.opacity : float.NaN, Is.EqualTo(resting).Within(0.001f));
        }
    }
}
