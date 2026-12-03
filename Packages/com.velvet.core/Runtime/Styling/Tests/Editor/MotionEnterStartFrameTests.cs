using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the frame a tween enter starts in: the swap to its animate pose runs at the first scheduler update
    /// after the element has been styled at its initial pose, whether the commit that mounted it ran inside a
    /// scheduler update or outside one, and after StyleAnimateDriver.TickMs on a panel that styles nothing. Frames are
    /// 8 ms, shorter than that wait, so a swap waiting it out starts its transition a frame later than one that
    /// follows the style pass.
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
        // Drop the `waitedMs < StyleAnimateDriver.TickMs` bound from ScheduleSwapOnceStyled and this reddens.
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
    }
}
