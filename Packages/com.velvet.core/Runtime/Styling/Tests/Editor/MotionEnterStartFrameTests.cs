using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the frame a tween enter or exit of an element not yet styled swaps in: at the first scheduler update
    /// after the element has been styled at its from-pose and any stagger has passed, whether the commit that mounted
    /// it ran inside a scheduler update or outside one, and after StyleAnimateDriver.TickMs on a panel that styles
    /// nothing. Frames are 8 ms, shorter than that wait, so a swap waiting it out starts its transition a frame later
    /// than one that follows the style pass.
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

        // GREEN_ON_BASE(characterization): the base swaps a tick after the play whether or not the element was styled.
        // Drop `|| waitedMs >= delayMs + StyleAnimateDriver.TickMs` from ScheduleSwapOnceStyled and this reddens.
        [Test]
        public void Given_AMotionOnAPanelThatStylesNothing_When_ATickOfItsClockPasses_Then_TheEnterSwapsToItsAnimatePose()
        {
            // Arrange
            StartFakeClock();
            _mounted = V.Mount(_window.rootVisualElement, EnteringMotion());
            var element = _window.rootVisualElement.Q("m");
            var styled = typeof(VisualElement)
                .GetProperty("styleInitialized", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(element);

            // Act
            UseFrameFakeClockHost.Ms += StyleAnimateDriver.TickMs;
            EditorPanelTestHelpers.DriveSchedulerOnce(Panel);

            // Assert — null where the element had a style already, or its flag could not be read.
            Assert.That(styled is false ? element.ClassListContains("opacity-100") : (bool?)null, Is.EqualTo(true));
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

        // The opacity two 16 ms frames after an enter from opacity-0 replays on an element already styled at
        // opacity-100, played with a sibling added, so the repaint's own pass updates the scheduler before it styles.
        private float OpacityAfterAnEnterOnAStyledElement()
        {
            StartFakeClock();
            var element = Unstyled();
            element.AddToClassList("opacity-100");
            ForcePanelUpdate(Panel);
            _scheduler = new StyleAnimationScheduler();
            _scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" }, s_linearSecond);
            _window.rootVisualElement.Add(new VisualElement());
            ForcePanelUpdate(Panel);
            Frame(StyleAnimateDriver.TickMs);
            Frame(StyleAnimateDriver.TickMs);
            return element.resolvedStyle.opacity;
        }

        // GREEN_ON_BASE(characterization): the base waits a tick before swapping an enter on a styled element.
        // Make the unwitnessed wait `staggerDelayMs >= 0 ? staggerDelayMs : StyleAnimateDriver.TickMs` and this
        // reddens: the repaint's scheduler update swaps before the from-pose is styled, and nothing transitions.
        [Test]
        public void Given_AnEnterOnAnElementAlreadyStyled_When_TwoTicksRun_Then_ItHasNotReachedItsAnimatePose()
        {
            // Act
            var opacity = OpacityAfterAnEnterOnAStyledElement();

            // Assert
            Assert.That(opacity, Is.LessThan(1f));
        }

        // GREEN_ON_BASE(characterization): the base swaps an enter on a styled element at the update a tick after it.
        // Compare `waitedMs > unwitnessedMs` in ScheduleSwapOnceStyled and this reddens: that update waits on.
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
    }
}
