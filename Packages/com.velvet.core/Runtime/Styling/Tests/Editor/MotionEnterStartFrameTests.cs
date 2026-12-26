using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the frame a tween enter or exit swaps in: at the first scheduler update after the element has been
    /// styled at its from-pose and any stagger has passed, whether the commit that played it ran inside a scheduler
    /// update or outside one. A panel that styles nothing has the element styled by the scheduler once
    /// StyleAnimateDriver.TickMs has passed. A from-pose takes effect with no transition on a styled element, while a
    /// replayed enter, a variant exit, a preset exit and an exit replacing an unfinished enter go on from what the
    /// element shows, a preset exit on a driven clock included. Frames are 8 ms, shorter than that wait, so a swap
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

        public override void TearDown()
        {
            _scheduler?.CancelAll();
            base.TearDown();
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

        private static StyleTransitionConfig FadeOutFrom(string exitFromClass) => new()
        {
            DurationSec = 1f, Easing = EasingMode.Linear, ExitFromClass = exitFromClass, ExitToClass = "opacity-0",
        };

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

        // GREEN_ON_BASE(characterization): the base exits from the value the element shows. Pass restoreFromOnCancel
        // alone to PlayExit's StyleFromPoseAfresh and this reddens: the element takes its exit-from pose at once.
        [Test]
        public void Given_AnEnterThatHasNotSwapped_When_AnExitPlaysInItsPlace_Then_ItDoesNotShowTheExitFromPose()
        {
            // Arrange — the stagger holds the enter at its from-pose.
            StartFakeClock();
            var element = Unstyled();
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayEnter(element, s_classicLinearSecond, additionalDelaySec: 1f);
            Frame(FrameMs);
            var held = element.resolvedStyle.opacity;

            // Act — a presence's exit cancels the enter, then plays.
            _scheduler.CancelEnter(element);
            _scheduler.PlayExit(element, FadeOutFrom("opacity-100"), onComplete: null);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert — NaN where the enter was not holding the element at its from-pose.
            Assert.That(held == 0f ? element.resolvedStyle.opacity : float.NaN, Is.LessThan(0.5f));
        }

        [Test]
        public void Given_APresetExitWhoseFromClassItDoesNotShow_When_ThreeFramesRun_Then_ItFadesFromTheFromClass()
        {
            // Arrange — played outside a scheduler update, so the first frame's update runs ahead of its style pass.
            StartFakeClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler();

            // Act
            _scheduler.PlayExit(element, FadeOutFrom("opacity-50"), onComplete: null);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.InRange(0.25f, 0.5f));
        }

        [Test]
        public void Given_AnEnterStoppedByATeardown_When_APresetExitPlaysOnTheElement_Then_ItFadesFromTheFromClass()
        {
            // Arrange — the cleaner cancels both flavours; the element is then used again.
            StartFakeClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayEnter(element, s_classicLinearSecond, additionalDelaySec: 1f);
            _scheduler.CancelEnter(element);
            _scheduler.CancelExitForTeardown(element);
            ForcePanelUpdate(Panel);

            // Act
            _scheduler.PlayExit(element, FadeOutFrom("opacity-50"), onComplete: null);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.InRange(0.25f, 0.5f));
        }

        // GREEN_ON_BASE(characterization): the base exits from the value the element shows. Pass enterInterrupted
        // alone to PlayExit's StyleFromPoseAfresh and this reddens: the element takes its exit-from pose at once.
        [Test]
        public void Given_AVariantExitWhosePoseTheElementDoesNotShow_When_ThreeFramesRun_Then_ItFadesFromWhatItShows()
        {
            // Arrange
            StartFakeClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler();

            // Act
            _scheduler.PlayExit(element, FadeOutFrom("opacity-50"), onComplete: null, restoreFromOnCancel: true);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.GreaterThan(0.75f));
        }

        private static readonly StyleTransitionConfig s_linearPresetFade =
            StyleTransition.Fade.With(durationSec: 1f, easing: EasingMode.Linear, exitEasing: EasingMode.Linear);

        // GREEN_ON_BASE(characterization): the base exits from the value the element shows. Drop `|| fromPreset` from
        // PlayExit's StyleFromPoseAfresh and this reddens: the element takes the preset's from-class at once.
        [Test]
        public void Given_APresetExitOnAHalfOpaqueElement_When_ThreeFramesRun_Then_ItFadesFromWhatItShows()
        {
            // Arrange
            StartFakeClock();
            var element = Styled("opacity-50");
            _scheduler = new StyleAnimationScheduler();

            // Act
            _scheduler.PlayExit(element, s_linearPresetFade, onComplete: null);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.InRange(0.4f, 0.5f));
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
        public void Given_ATransitionedEnterPartWay_When_ARepeatingExitReplacesIt_Then_ItDrawsWhatTheElementShows()
        {
            // Arrange — the enter runs on UI Toolkit's transition, which no driver draws; the exit repeats, so one does.
            StartFakeClock();
            var element = Styled("flex-row");
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayEnter(element, s_classicLinearSecond);
            Frame(FrameMs);
            Frame(FrameMs);
            Frame(500);
            var shown = element.resolvedStyle.opacity;
            var repeating = new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, Repeat = 1f, ExitFromClass = "opacity-100",
                ExitToClass = "opacity-0",
            };

            // Act
            _scheduler.CancelEnter(element);
            _scheduler.PlayExit(element, repeating, onComplete: null);

            // Assert — NaN where the enter was not part way.
            var partWay = shown > 0.1f && shown < 0.9f;
            Assert.That(partWay ? element.style.opacity.value : float.NaN, Is.EqualTo(shown).Within(0.01f));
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
    }
}
