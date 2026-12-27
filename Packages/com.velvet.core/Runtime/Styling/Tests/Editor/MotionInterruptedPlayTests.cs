using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what a mounted Motion shows while the play that interrupts another waits its delay: a value the play
    /// moves stays where the interrupted one had it, whichever driver runs either, a value it leaves alone runs on, and a
    /// value no transition moves changes once the delay has passed.
    /// </summary>
    internal sealed class MotionInterruptedPlayTests : PanelTestBase
    {
        private const long FrameMs = 8;
        private const string ThemeSheet = "Packages/com.velvet.core/Runtime/Styling/Tests/Editor/ThemeTokenSheet.uss";

        private static readonly StyleTransitionConfig s_linearSecond = new() { DurationSec = 1f, Easing = EasingMode.Linear };

        private static readonly StyleTransitionConfig s_classicFade = new()
        {
            DurationSec = 1f, Easing = EasingMode.Linear, EnterFromClass = "opacity-0", EnterToClass = "opacity-100",
            ExitFromClass = "opacity-100", ExitToClass = "opacity-0",
        };

        private static bool s_shownFirst;
        private static AnimatePresenceMode s_mode;
        private static float s_staggerSec;
        private static StyleTransitionConfig s_transition;
        private static Dictionary<string, MotionVariant> s_poses;
        private static StateUpdater<bool> s_setShown;
        private static StateUpdater<string> s_setLabel;

        private bool _retained;

        public override void SetUp()
        {
            base.SetUp();
            s_shownFirst = true;
            s_mode = AnimatePresenceMode.Sync;
            s_staggerSec = 0.5f;
            s_transition = s_linearSecond;
            s_poses = null;
        }

        public override void TearDown()
        {
            base.TearDown();
            if (_retained)
            {
                MotionClock.ReleaseMount();
                _retained = false;
            }
        }

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        private IPanel Panel => _window.rootVisualElement.panel;

        // The panel's own time, as MotionEnterStartFrameTests' clock of this name.
        private sealed class PanelClock : MotionClock
        {
            public override double NowSec => UseFrameFakeClockHost.Ms / 1000.0;

            internal override bool StepsOnPanelTime => true;
        }

        private static VNode Child(string key)
            => s_poses == null
                ? V.Motion(key: key, name: key, transition: s_transition)
                : V.Motion(key: key, name: key, variants: s_poses, initial: "hidden", animate: "visible", exit: "gone",
                    transition: s_transition);

        [Component(Compiler = false)]
        private static VNode Toggler()
        {
            var (shown, setShown) = Hooks.UseState(s_shownFirst);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(staggerSec: s_staggerSec, mode: s_mode, children: shown
                    ? new[] { Child("a"), Child("b") }
                    : Array.Empty<VNode>()),
            });
        }

        // A child taking its parent's label half a second after it changes.
        [Component(Compiler = false)]
        private static VNode Labelled()
        {
            var (label, setLabel) = Hooks.UseState("hidden");
            s_setLabel = setLabel;
            var orchestration = new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, DelayChildrenSec = 0.5f,
            };
            var parent = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "", ["visible"] = "", ["third"] = "",
            };
            return V.Motion(variants: parent, animate: label, transition: orchestration, enterOnMount: false,
                children: new VNode[] { V.Motion(name: "b", variants: s_poses, transition: s_linearSecond) });
        }

        private void Frame(long ms)
        {
            UseFrameFakeClockHost.Ms += ms;
            EditorPanelTestHelpers.DriveSchedulerOnce(Panel);
            EditorPanelTestHelpers.DriveAnimationsOnce(Panel);
            ForcePanelUpdate(Panel);
        }

        private void Mount(Func<VNode> component)
        {
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(Panel, UseFrameFakeClockHost.ReadFakeClock);
            MotionClock.RetainMount();
            _retained = true;
            _mounted = V.Mount(_window.rootVisualElement, V.Component(component, key: "root"),
                new MountOptions { MotionClock = new PanelClock() });
        }

        private VisualElement Second => _window.rootVisualElement.Q("b");

        // Past the half second the second child waits, whose end falls in a short frame, and by ms more.
        private void PassSlot(long ms)
        {
            Frame(480);
            Frame(2 * FrameMs);
            Frame(ms);
        }

        private void Commit(Action change)
        {
            change();
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        private void Remove()
        {
            Commit(() => s_setShown.Invoke(false));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
        }

        private static Dictionary<string, MotionVariant> Poses(string hidden, string visible, string gone,
            StyleTransitionConfig exit = null)
            => new() { ["hidden"] = hidden, ["visible"] = visible, ["gone"] = new MotionVariant(gone, exit) };

        private static StyleTransitionConfig Exit(TransitionType type)
            => new() { Type = type, DurationSec = 1f, Easing = EasingMode.Linear };

        private static float PartWay(float reached) => reached > 0.3f && reached < 0.65f ? reached : float.NaN;

        [Test]
        public void Given_AStaggeredChildInItsOwnPlay_When_ItIsRemovedBeforeThePanelStylesIt_Then_ItHoldsItsInlineInitialPose()
        {
            // Arrange
            (s_shownFirst, s_poses) = (false, Poses("opacity-[0.2]", "opacity-[0.9]", "opacity-[0.1]"));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Commit(() => s_setShown.Invoke(true));
            var element = Second;

            // Act
            Remove();
            Frame(300);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(0.001f));
        }

        [Test]
        public void Given_AClassicChildHalfExited_When_ItsStaggeredEnterReplaysOverTheExit_Then_ItHoldsTheValueReached()
        {
            // Arrange
            s_transition = s_classicFade;
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var element = Second;
            Remove();
            PassSlot(500);
            var reached = element.resolvedStyle.opacity;

            // Act
            Commit(() => s_setShown.Invoke(true));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(300);

            // Assert — NaN where the exit was not part way.
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(PartWay(reached)).Within(0.001f));
        }

        [Test]
        public void Given_AChildHalfWayToALabel_When_ItsParentsLabelChangesBack_Then_ItHoldsTheValueReachedThroughItsDelay()
        {
            // Arrange
            s_poses = Poses("opacity-0", "opacity-100", "");
            Mount(Labelled);
            Frame(FrameMs);
            Commit(() => s_setLabel.Invoke("visible"));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            var reached = Second.resolvedStyle.opacity;

            // Act
            Commit(() => s_setLabel.Invoke("hidden"));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(300);

            // Assert — NaN where the first change was not part way.
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(PartWay(reached)).Within(0.001f));
        }

        [Test]
        public void Given_AChildWaitingToTakeALabel_When_ItsParentsLabelChangesAgain_Then_ItHoldsThePoseItShows()
        {
            // Arrange
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "opacity-0", ["visible"] = "opacity-100", ["third"] = "opacity-50",
            };
            Mount(Labelled);
            Frame(FrameMs);
            Commit(() => s_setLabel.Invoke("visible"));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(100);

            // Act
            Commit(() => s_setLabel.Invoke("third"));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0f).Within(0.001f));
        }

        [TestCase(TransitionType.Spring, AnimatePresenceMode.Sync)]
        [TestCase(TransitionType.Bezier, AnimatePresenceMode.Sync)]
        [TestCase(TransitionType.Spring, AnimatePresenceMode.PopLayout)]
        [TestCase(TransitionType.Tween, AnimatePresenceMode.PopLayout)]
        public void Given_ATweenEnterPartWay_When_ADrivenExitOmitsAValueItMoves_Then_ThatValueRunsOn(TransitionType type,
            AnimatePresenceMode mode)
        {
            // Arrange
            (s_mode, s_poses) = (mode, Poses("opacity-0 scale-50", "opacity-100 scale-100", "opacity-0", Exit(type)));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            var element = Second;
            var reached = (element.resolvedStyle.scale.value.x - 0.5f) / 0.5f;

            // Act
            Remove();
            Frame(300);

            // Assert — NaN where the enter was not part way.
            Assert.That((element.resolvedStyle.scale.value.x - 0.5f) / 0.5f,
                Is.EqualTo(PartWay(reached) + 0.308f).Within(0.02f));
        }

        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AChildAtRest_When_AStaggeredDrivenExitChangesItsFilter_Then_TheFilterWaitsForTheExitsSlot(
            TransitionType type)
        {
            // Arrange
            s_poses = Poses("opacity-0", "opacity-100 blur-[0px]", "opacity-0 blur-[8px]", Exit(type));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var element = Second;

            // Act
            Remove();
            Frame(300);

            // Assert
            Assert.That(Blur(element), Is.EqualTo(0f));
        }

        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AChildAtRest_When_AStaggeredDrivenExitChangesItsBackdrop_Then_TheBackdropWaitsForTheExitsSlot(
            TransitionType type)
        {
            // Arrange
            s_poses = Poses("opacity-0 backdrop-brightness-100", "opacity-100 backdrop-brightness-100",
                "opacity-0 backdrop-brightness-0", Exit(type));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var element = Second;

            // Act
            Remove();
            Frame(300);

            // Assert
            Assert.That(_mounted.Root.Reconciler.Context.BackdropBindings[element].Layer.Shown()[0].A, Is.EqualTo(1f));
        }

        // GREEN_ON_BASE(characterization): the base lands every class as the exit's wait begins. Drop the LandAtStart call
        // from the two delayed starts and this reddens: the class never lands.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AChildAtRest_When_AStaggeredDrivenExitsSlotPasses_Then_ItsUnanimatedClassesHaveChanged(
            TransitionType type)
        {
            // Arrange
            s_poses = Poses("opacity-0", "opacity-100", "opacity-0 absolute", Exit(type));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var element = Second;

            // Act
            Remove();
            PassSlot(100);

            // Assert
            Assert.That(element.resolvedStyle.position, Is.EqualTo(Position.Absolute));
        }

        // Of the exit's blur the element's filter list shows, 0 with none.
        private static float Blur(VisualElement element)
        {
            foreach (var function in element.resolvedStyle.filter)
            {
                return function.GetParameter(0).floatValue;
            }
            return 0f;
        }

        [Test]
        public void Given_AnExitWithADelayOfItsOwn_When_TheDelayIsUnderWay_Then_AClassNoTransitionMovesHasNotChanged()
        {
            // Arrange
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0", "opacity-100", "opacity-0 absolute",
                new StyleTransitionConfig { DurationSec = 1f, DelaySec = 0.5f, Easing = EasingMode.Linear }));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var element = Second;

            // Act
            Remove();
            Frame(300);

            // Assert
            Assert.That(element.resolvedStyle.position, Is.EqualTo(Position.Relative));
        }

        [Test]
        public void Given_AnEnterWithADelayOfItsOwn_When_TheDelayIsUnderWay_Then_AClassNoTransitionMovesHasNotChanged()
        {
            // Arrange
            s_staggerSec = 0f;
            s_transition = new StyleTransitionConfig { DurationSec = 1f, DelaySec = 0.5f, Easing = EasingMode.Linear };
            s_poses = Poses("opacity-0 absolute", "opacity-100", "opacity-0");
            Mount(Toggler);
            ForcePanelUpdate(Panel);

            // Act
            Frame(FrameMs);
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.position, Is.EqualTo(Position.Absolute));
        }

        // GREEN_ON_BASE(characterization): the base hands the whole delay to the transition. Return `delaySec` as part of
        // SplitNativeDelay's offset beside the swap's wait and this reddens: the delay is waited twice.
        [Test]
        public void Given_AnExitWithADelayOfItsOwn_When_HalfItsDurationFollowsTheDelay_Then_ItIsHalfWay()
        {
            // Arrange
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0", "opacity-100", "opacity-0",
                new StyleTransitionConfig { DurationSec = 1f, DelaySec = 0.5f, Easing = EasingMode.Linear }));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var element = Second;

            // Act
            Remove();
            PassSlot(500);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_ADrivenEnterThatWaitsForItsTheme_When_ThePanelUpdatesOnlyItsScheduler_Then_ItStarts()
        {
            // Arrange
            _window.rootVisualElement.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemeSheet));
            (s_staggerSec, s_transition) = (0f, Exit(TransitionType.Bezier));
            s_poses = Poses("opacity-0 p-0", "opacity-100 p-guttertest", "opacity-0");
            Mount(Toggler);

            // Act
            for (var i = 0; i < 10; i++)
            {
                UseFrameFakeClockHost.Ms += StyleAnimateDriver.TickMs;
                EditorPanelTestHelpers.DriveSchedulerOnce(Panel);
            }

            // Assert
            Assert.That(Second.style.opacity.value, Is.GreaterThan(0f));
        }
    }
}
