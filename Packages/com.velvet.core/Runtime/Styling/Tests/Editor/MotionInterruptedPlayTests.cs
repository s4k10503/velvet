using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.Editor;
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
        private static string s_className;
        private static MotionVariant s_parentThird;
        private static StyleTransitionConfig s_parentTransition;
        private static StateUpdater<bool> s_setShown;
        private static StateUpdater<string> s_setLabel;
        private static StateUpdater<int> s_render;
        private static string s_hoverClass;
        private static string s_tapClass;

        private bool _retained;
        private StyleSheet _applicationSheet;

        public override void SetUp()
        {
            base.SetUp();
            s_shownFirst = true;
            s_mode = AnimatePresenceMode.Sync;
            s_staggerSec = 0.5f;
            s_direction = -1;
            s_transition = s_linearSecond;
            s_poses = null;
            (s_className, s_hoverClass, s_tapClass) = (null, null, null);
            s_parentThird = "";
            s_parentTransition = null;
        }

        public override void TearDown()
        {
            if (_applicationSheet != null)
            {
                Panel.visualTree.styleSheets.Remove(_applicationSheet);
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

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        private IPanel Panel => _window.rootVisualElement.panel;

        // The panel's own time, as MotionEnterStartFrameTests' clock of this name.
        private sealed class PanelClock : MotionClock
        {
            public override double NowSec => UseFrameFakeClockHost.Ms / 1000.0;

            internal override bool StepsOnPanelTime => true;
        }

        // A clock of an application's own, at half the panel's pace.
        private sealed class HalfPaceClock : MotionClock
        {
            public override double NowSec => UseFrameFakeClockHost.Ms / 2000.0;
        }

        private static VNode Child(string key, string label)
            => s_poses == null
                ? V.Motion(key: key, name: key, transition: s_transition)
                : V.Motion(key: key, name: key, className: s_className, variants: s_poses, initial: "hidden", animate: label, exit: "gone",
                    transition: s_transition);

        [Component(Compiler = false)]
        private static VNode Toggler()
        {
            var (shown, setShown) = Hooks.UseState(s_shownFirst);
            s_setShown = setShown;
            var (label, setLabel) = Hooks.UseState("visible");
            s_setLabel = setLabel;
            return V.Div(name: "app-room", children: new VNode[]
            {
                V.AnimatePresence(staggerSec: s_staggerSec, mode: s_mode, children: shown
                    ? new[] { Child("a", label), Child("b", label) }
                    : Array.Empty<VNode>()),
            });
        }

        // A child taking its parent's label half a second after it changes.
        [Component(Compiler = false)]
        private static VNode Labelled()
        {
            var (label, setLabel) = Hooks.UseState("hidden");
            s_setLabel = setLabel;
            return Parent(label, initial: null);
        }

        // The same child entering from hidden to visible half a second after it mounts.
        [Component(Compiler = false)]
        private static VNode Entering()
        {
            var (label, setLabel) = Hooks.UseState("visible");
            s_setLabel = setLabel;
            return Parent(label, initial: "hidden");
        }

        private static VNode Parent(string label, string initial)
        {
            var orchestration = s_parentTransition ?? new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, DelayChildrenSec = 0.5f,
            };
            var parent = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "", ["visible"] = "", ["third"] = s_parentThird, ["fourth"] = "",
            };
            return V.Motion(name: "app-parent", variants: parent, initial: initial, animate: label, transition: orchestration,
                enterOnMount: initial != null,
                children: new VNode[] { V.Motion(name: "b", className: s_className, variants: s_poses, transition: s_transition) });
        }

        // A Motion created, and its enter with it, ahead of its insertion into the tree.
        [Component(Compiler = false)]
        private static VNode Standalone()
            => V.Motion(name: "b", className: s_className, variants: s_poses, initial: "hidden", animate: "visible",
                transition: s_transition);

        // An enter that changes its visibility and nothing a driver moves. over: from the pose's own to one a class of the
        // child's writes, which a play reads in the child's first style pass.
        private void MountHiding(TransitionType type, bool over)
        {
            (s_transition, s_className, s_poses) = (Exit(type, 0.5f), over ? "visible" : null,
                over ? Poses("invisible", "", "") : Poses("", "invisible", ""));
            Mount(Standalone);
            ForcePanelUpdate(Panel);
        }

        private void Frame(long ms)
        {
            UseFrameFakeClockHost.Ms += ms;
            EditorPanelTestHelpers.DriveSchedulerOnce(Panel);
            EditorPanelTestHelpers.DriveAnimationsOnce(Panel);
            ForcePanelUpdate(Panel);
        }

        private void Mount(Func<VNode> component, MotionClock clock = null)
        {
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(Panel, UseFrameFakeClockHost.ReadFakeClock);
            EditorPanelTestHelpers.DriveAnimationsOnce(Panel);
            MotionClock.RetainMount();
            _retained = true;
            _mounted = V.Mount(_window.rootVisualElement, V.Component(component, key: "root"),
                new MountOptions { MotionClock = clock ?? new PanelClock() });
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

        private void ReAdd()
        {
            Commit(() => s_setShown.Invoke(true));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
        }

        private void SetLabel(string label)
        {
            Commit(() => s_setLabel.Invoke(label));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
        }

        private void MountAtRest(Func<VNode> component)
        {
            Mount(component);
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
        }

        private static Dictionary<string, MotionVariant> Poses(string hidden, string visible, string gone,
            StyleTransitionConfig exit = null)
            => new() { ["hidden"] = hidden, ["visible"] = visible, ["gone"] = new MotionVariant(gone, exit) };

        private static StyleTransitionConfig Exit(TransitionType type, float delaySec = 0f)
            => new()
            {
                Type = type, DurationSec = 1f, DelaySec = delaySec, Easing = EasingMode.Linear,
                BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
            };

        // A transition a driver of Velvet's runs: a Tween takes one for its second pass.
        private static StyleTransitionConfig Driven(TransitionType type, float delaySec = 0f)
        {
            var config = Exit(type, delaySec);
            return type == TransitionType.Tween
                ? new StyleTransitionConfig { DurationSec = 1f, DelaySec = delaySec, Easing = EasingMode.Linear, Repeat = 1f }
                : config;
        }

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
            Assert.That(_mounted.Root.Reconciler.Context.Host.Paint.BackdropBindings[element].Layer.Shown()[0].A, Is.EqualTo(1f));
        }

        // GREEN_ON_BASE(characterization): the base shows the child at the slot too, by taking the whole resting pose off,
        // the exit naming its visibility or not. Drop the LandAtStart call from the two delayed starts and this reddens: the
        // class never lands.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AChildAtRest_When_AStaggeredDrivenExitsSlotPasses_Then_ItsUnanimatedClassesHaveChanged(
            TransitionType type)
        {
            // Arrange
            s_poses = Poses("opacity-0", "opacity-100 invisible", "opacity-0 visible", Exit(type));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var element = Second;

            // Act
            Remove();
            PassSlot(100);

            // Assert
            Assert.That(element.resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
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

        // GREEN_ON_BASE(characterization): the base has every class of a pose wait. Have MotionAtOnce.Holds answer true for
        // the visibility and this reddens: it is set as the play starts.
        [Test]
        public void Given_AnEnterWithADelayOfItsOwn_When_TheDelayIsUnderWay_Then_AClassNoTransitionMovesHasNotChanged()
        {
            // Arrange
            s_staggerSec = 0f;
            s_transition = new StyleTransitionConfig { DurationSec = 1f, DelaySec = 0.5f, Easing = EasingMode.Linear };
            s_poses = Poses("opacity-0 invisible", "opacity-100", "opacity-0");
            Mount(Toggler);
            ForcePanelUpdate(Panel);

            // Act
            Frame(FrameMs);
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.visibility, Is.EqualTo(Visibility.Hidden));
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

        // GREEN_ON_BASE(characterization): the base has every class of a pose wait. Have MotionAtOnce.Holds answer true for
        // the visibility and this reddens: it is set as the play starts.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_AStaggeredDrivenEnter_When_ItsSlotHasNotPassed_Then_AClassNothingAnimatesHasNotChanged(
            TransitionType type)
        {
            // Arrange
            s_transition = Driven(type);
            s_poses = Poses("opacity-0 invisible", "opacity-100", "opacity-0");
            Mount(Toggler);
            ForcePanelUpdate(Panel);

            // Act
            Frame(FrameMs);
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.visibility, Is.EqualTo(Visibility.Hidden));
        }

        // GREEN_ON_BASE(characterization): the base changes the class then too. Have LandAtStart return
        // for a play that is no exit and this reddens: the class never lands.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_AStaggeredDrivenEnter_When_ItsSlotPasses_Then_AClassNothingAnimatesHasChanged(TransitionType type)
        {
            // Arrange
            s_transition = Driven(type);
            s_poses = Poses("opacity-0 invisible", "opacity-100", "opacity-0");
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);

            // Act
            PassSlot(100);

            // Assert
            Assert.That(Second.resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
        }

        // GREEN_ON_BASE(characterization): the base has every class of a pose wait. Have MotionAtOnce.Holds answer true for
        // the visibility and this reddens: it is set as the play starts.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_AStandaloneDrivenEnterWithADelay_When_TheDelayIsUnderWay_Then_AClassNothingAnimatesHasNotChanged(
            TransitionType type)
        {
            // Arrange
            s_transition = Driven(type).With(delaySec: 0.5f);
            s_poses = Poses("opacity-0 invisible", "opacity-100", "opacity-0");
            Mount(Standalone);
            ForcePanelUpdate(Panel);

            // Act
            Frame(FrameMs);
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.visibility, Is.EqualTo(Visibility.Hidden));
        }

        // GREEN_ON_BASE(characterization): the base has every class of a pose wait. Have MotionAtOnce.Holds answer true for
        // the visibility and this reddens: it is set as the play starts.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_AChildAtRest_When_ItTakesALabelOnADrivenTransitionLater_Then_AClassNothingAnimatesWaits(
            TransitionType type)
        {
            // Arrange
            s_transition = Driven(type);
            s_poses = Poses("opacity-0", "opacity-100 invisible", "");
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);

            // Act
            SetLabel("visible");
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
        }

        // GREEN_ON_BASE(characterization): the base has every class of a pose wait. Have MotionAtOnce.Holds answer true for
        // the visibility and this reddens: it is set as the play starts.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_ADrivenLabelChangeWaiting_When_TheLabelChangesAgain_Then_TheChildWaitsAtThePoseItShows(
            TransitionType type)
        {
            // Arrange
            s_transition = Driven(type);
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "opacity-0 invisible", ["visible"] = "opacity-100",
                ["third"] = new MotionVariant("opacity-50", type == TransitionType.Tween ? s_linearSecond : null),
            };
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            SetLabel("visible");
            Frame(100);

            // Act
            SetLabel("third");
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.visibility, Is.EqualTo(Visibility.Hidden));
        }

        // GREEN_ON_BASE(characterization): the base waits at the pose shown too. Have FromPoseShown return the play
        // it is given and this reddens: the pose that never swapped in shows through the wait.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_ATweenLabelChangeNotSwappedYet_When_ADrivenOneFollows_Then_TheSkippedPosesClassDoesNotShow(
            TransitionType type)
        {
            // Arrange
            MountSkippingALabel(type);

            // Act
            SetLabel("third");
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
        }

        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_ATweenLabelChangeNotSwappedYet_When_ADrivenOneFollows_Then_TheChildWaitsAtTheValueItShows(
            TransitionType type)
        {
            // Arrange
            MountSkippingALabel(type);

            // Act
            SetLabel("third");
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0f).Within(0.001f));
        }

        public enum Follower { Spring, Bezier, DrivenTween, Tween }

        private static StyleTransitionConfig Following(Follower follower) => follower switch
        {
            Follower.Spring => Driven(TransitionType.Spring),
            Follower.Bezier => Driven(TransitionType.Bezier),
            Follower.DrivenTween => Driven(TransitionType.Tween),
            _ => Exit(TransitionType.Tween),
        };

        [Test]
        public void Given_ALabelChangeNotSwappedYet_When_AnotherFollows_Then_ABracketValueOfTheSkippedPoseDoesNotShow(
            [Values] Follower follower)
        {
            // Arrange
            MountSkipping("opacity-0", "opacity-100 translate-x-[100px]",
                new MotionVariant("opacity-50", Following(follower)));

            // Act
            SetLabel("third");
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.translate.x, Is.EqualTo(0f));
        }

        // GREEN_ON_BASE(characterization): the base ends the skipped play whole. Have TakePoseWaitedAt keep the RestingClasses
        // it drops and this reddens: the child goes to the skipped pose.
        [Test]
        public void Given_ADrivenLabelChangeNotSwappedYet_When_AnotherFollows_Then_ABracketValueOfTheSkippedPoseDoesNotShow(
            [Values(TransitionType.Spring, TransitionType.Bezier)] TransitionType skipped, [Values] Follower follower)
        {
            // Arrange
            s_transition = Driven(skipped);
            MountSkipping("opacity-0", "opacity-100 translate-x-[100px]",
                new MotionVariant("opacity-50", Following(follower)));

            // Act
            SetLabel("third");
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.translate.x, Is.EqualTo(0f));
        }

        [Test]
        public void Given_ALabelChangeNotSwappedYet_When_OneNamingTheOtherAxisPlays_Then_TheSkippedPosesAxisStaysAtRest(
            [Values] Follower follower)
        {
            // Arrange
            MountSkipping("opacity-0", "opacity-100 translate-x-[100px]",
                new MotionVariant("translate-y-[20px]", Following(follower)));

            // Act
            SetLabel("third");
            PassSlot(500);

            // Assert — NaN where the play is not under way.
            var translate = Second.resolvedStyle.translate;
            Assert.That(translate.y > 0f ? translate.x : float.NaN, Is.EqualTo(0f));
        }

        [Test]
        public void Given_ASkewedLabelChangeNotSwappedYet_When_OneNamingTheOtherAxisPlays_Then_TheSkippedPosesAxisStaysAtRest(
            [Values] Follower follower)
        {
            // Arrange
            MountSkipping("opacity-0", "opacity-100 skew-x-6 translate-x-[100px]",
                new MotionVariant("translate-y-[20px]", Following(follower)));

            // Act
            SetLabel("third");
            PassSlot(500);

            // Assert — NaN where the play is not under way.
            var translate = Second.resolvedStyle.translate;
            Assert.That(translate.y > 0f ? translate.x : float.NaN, Is.EqualTo(0f));
        }

        [Test]
        public void Given_ADrivenLabelChangeNotSwappedYet_When_OneNamingTheOtherAxisPlays_Then_TheSkippedPosesAxisStaysAtRest(
            [Values(TransitionType.Spring, TransitionType.Bezier)] TransitionType skipped, [Values] Follower follower)
        {
            // Arrange
            s_transition = Driven(skipped);
            MountSkipping("opacity-0", "opacity-100 translate-x-[100px]",
                new MotionVariant("translate-y-[20px]", Following(follower)));

            // Act
            SetLabel("third");
            PassSlot(500);

            // Assert — NaN where the play is not under way.
            var translate = Second.resolvedStyle.translate;
            Assert.That(translate.y > 0f ? translate.x : float.NaN, Is.EqualTo(0f));
        }

        [Test]
        public void Given_TwoLabelChangesNotSwappedYet_When_AThirdFollows_Then_NoBracketValueOfEitherShows(
            [Values] Follower follower)
        {
            // Arrange
            MountSkipping("opacity-0", "opacity-100 translate-x-[100px]", "opacity-50 translate-x-[50px]");
            s_poses["fourth"] = new MotionVariant("opacity-25", Following(follower));
            SetLabel("third");
            Frame(100);

            // Act
            SetLabel("fourth");
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.translate.x, Is.EqualTo(0f));
        }

        [Test]
        public void Given_AMountEnterNotSwappedYet_When_ALabelChangeFollows_Then_ABracketValueOfTheSkippedPoseDoesNotShow(
            [Values] Follower follower)
        {
            // Arrange
            s_poses = Poses("opacity-0", "opacity-100 translate-x-[100px]", "");
            s_poses["third"] = new MotionVariant("opacity-50", Following(follower));
            Mount(Entering);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(100);

            // Act
            SetLabel("third");
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.translate.x, Is.EqualTo(0f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_ADrivenLabelChangeWaiting_When_AnotherPlaysHalfWay_Then_ABracketValueNeitherNamesIsHalfWayToRest(
            TransitionType type)
        {
            // Arrange
            s_transition = Driven(type);
            MountSkipping("opacity-0 translate-y-[10px]", "opacity-100", "opacity-50");

            // Act
            SetLabel("third");
            PassSlot(500);

            // Assert
            Assert.That(Second.resolvedStyle.translate.y, Is.EqualTo(5f).Within(0.2f));
        }

        // The child waits to play from hidden to visible, for a change to third to skip.
        private void MountSkipping(string hidden, string visible, MotionVariant third)
        {
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = hidden, ["visible"] = visible, ["third"] = third,
            };
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            SetLabel("visible");
            Frame(100);
        }

        private void MountSkippingALabel(TransitionType type)
            => MountSkipping("opacity-0", "opacity-100 invisible", new MotionVariant("opacity-50", Driven(type)));

        // GREEN_ON_BASE(characterization): the base takes the pose waited at off too. Drop the
        // LandWaitedPose call from PlayVariantEnter and this reddens: the pose waited at stays on.
        [Test]
        public void Given_ADrivenLabelChangeWaiting_When_APoseWithNoTransitionLands_Then_NothingOfThePoseWaitedAtStays()
        {
            // Arrange
            s_transition = Driven(TransitionType.Bezier);
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "opacity-0 invisible", ["visible"] = "opacity-100",
                ["third"] = new MotionVariant("opacity-50", StyleTransitionConfig.None),
            };
            s_parentThird = new MotionVariant("", StyleTransitionConfig.None);
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            SetLabel("visible");
            Frame(100);

            // Act
            SetLabel("third");

            // Assert
            Assert.That(Second.resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
        }

        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_ADrivenExitWaitingInPlaceOfAnEnter_When_TheChildIsReAdded_Then_ItGoesOnFromTheValueShown(
            TransitionType type)
        {
            // Arrange
            s_poses = Poses("opacity-0", "opacity-100", "opacity-0", Driven(type));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            var element = Second;
            var reached = element.resolvedStyle.opacity;
            Remove();
            Frame(200);

            // Act
            ReAdd();

            // Assert — NaN where the enter was not part way.
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(PartWay(reached)).Within(0.05f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_ADrivenExitWaitingInPlaceOfAnEnter_When_HalfItsDurationFollowsTheReAdd_Then_TheChildIsHalfWayBack(
            TransitionType type)
        {
            // Arrange
            s_poses = Poses("opacity-0", "opacity-100", "opacity-0", Driven(type));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            var element = Second;
            var reached = element.resolvedStyle.opacity;
            Remove();
            Frame(200);

            // Act
            ReAdd();
            Frame(500);

            // Assert — NaN where the enter was not part way.
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo((PartWay(reached) + 1f) / 2f).Within(0.02f));
        }

        [Test]
        public void Given_ABezierExitUnderWayInPlaceOfAnEnter_When_HalfItsDurationFollowsTheReAdd_Then_TheChildIsHalfWayToRest()
        {
            // Arrange
            s_poses = Poses("opacity-0", "opacity-100", "opacity-0", Exit(TransitionType.Bezier));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            var element = Second;
            Remove();
            PassSlot(200);
            var reached = element.resolvedStyle.opacity;

            // Act
            ReAdd();
            Frame(500);

            // Assert — NaN where the exit was not part way.
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo((PartWay(reached) + 1f) / 2f).Within(0.02f));
        }

        // GREEN_ON_BASE(characterization): the base keeps no timing of the enter past its cancel. Drop the LetKeptRunOut
        // call from CancelPending and this reddens: the enter's 0.3 seconds stay on the element.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_ADrivenExitWaitingPastTheEndOfTheEnterItReplaced_When_TheChildIsReAdded_Then_TheEntersTimingLeavesIt(
            TransitionType type)
        {
            // Arrange
            s_transition = new StyleTransitionConfig { DurationSec = 0.3f, Easing = EasingMode.Linear };
            s_poses = Poses("opacity-0", "opacity-100", "opacity-0", Exit(type));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(150);
            var element = Second;
            Remove();
            Frame(400);

            // Act
            ReAdd();
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(new List<TimeValue>(element.resolvedStyle.transitionDuration)[0].value, Is.EqualTo(0f));
        }

        // GREEN_ON_BASE(characterization): the base takes the layer off as the change starts. Drop the SettledToNone call
        // from BackdropFilterLayer.Tick and this reddens: the layer stays beside the child.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AnEnterMovingABackdropPartWay_When_ADrivenLabelChangeWithoutOneHasRun_Then_TheLayerIsGone(
            TransitionType type)
        {
            // Arrange
            s_poses = Poses("opacity-0 backdrop-brightness-100", "opacity-100 backdrop-brightness-0", "");
            s_poses["third"] = new MotionVariant("opacity-0", Exit(type));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            var element = Second;
            SetLabel("third");

            // Act
            PassSlot(2000);
            PassSlot(2000);

            // Assert
            Assert.That(_mounted.Root.Reconciler.Context.Host.Paint.BackdropBindings.ContainsKey(element), Is.False);
        }

        public enum Painted { Skew, BlankSkew, Shadow, BlankShadow, Gradient, Scale }

        // What a play draws of layer on element, NaN where it draws none.
        private float Shows(VisualElement element, Painted layer)
        {
            var context = _mounted.Root.Reconciler.Context;
            return layer switch
            {
                Painted.Skew or Painted.BlankSkew => AuthoredTransform.TryGetSkew(element, out var x, out _) ? x : float.NaN,
                Painted.Shadow or Painted.BlankShadow => context.Host.Paint.ShadowBindings.TryGetValue(element, out var shadow) ? shadow.Layers[0].Blur : float.NaN,
                Painted.Gradient => context.Host.Paint.GradientBackgrounds.TryGetValue(element, out var gradient)
                    ? gradient.Spec.Stops[0].Color.r : float.NaN,
                _ => element.resolvedStyle.scale.value.x,
            };
        }

        private static (string Hidden, string Visible) Travel(Painted layer) => layer switch
        {
            Painted.Skew => ("skew-x-[20deg]", ""),
            Painted.BlankSkew => ("skew-x-[20deg]", "skew-x-[0deg]"),
            Painted.Shadow => ("shadow-[0px_0px_40px_0px_#000000]", ""),
            Painted.BlankShadow => ("shadow-[0px_0px_40px_0px_#000000]", "shadow-none"),
            Painted.Gradient => ("bg-gradient-to-l from-[#ffffff]", ""),
            _ => ("scale-50", "scale-100"),
        };

        // Half a second into its enter, the second child is removed or left alone, and 308 ms later this reads layer. Left
        // alone, a layer that is not drawn or did not move in that time reads as an infinity, which no play draws.
        private float AfterHalfAnEnter(Painted layer, bool removed)
        {
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(300);
            var element = Second;
            var reached = Shows(element, layer);
            if (removed)
            {
                Remove();
            }
            else
            {
                ForcePanelUpdate(Panel);
                Frame(FrameMs);
            }
            Frame(300);
            var shown = Shows(element, layer);
            _mounted.Dispose();
            MotionClock.ReleaseMount();
            _retained = false;
            return !removed && (float.IsNaN(shown) || shown == reached) ? float.NegativeInfinity : shown;
        }

        [Test]
        public void Given_ADrivenEnterPartWay_When_AnExitOmitsAValueItMoves_Then_ThatValueGoesOnAsIfNotRemoved(
            [Values(TransitionType.Spring, TransitionType.Bezier, TransitionType.Tween)] TransitionType enter,
            [Values(TransitionType.Tween, TransitionType.Spring)] TransitionType exit, [Values] Painted layer)
        {
            // Arrange
            s_transition = Driven(enter);
            var (hidden, visible) = Travel(layer);
            s_className = layer == Painted.Gradient ? "bg-gradient-to-r to-[#400000]" : null;
            s_poses = Poses("opacity-0 " + hidden, "opacity-100 " + visible, "opacity-0", Exit(exit));
            var undisturbed = AfterHalfAnEnter(layer, removed: false);

            // Act
            var shown = AfterHalfAnEnter(layer, removed: true);

            // Assert
            Assert.That(shown, Is.EqualTo(undisturbed).Within(Math.Abs(shown) * 0.01f));
        }

        // What shows reads of the second child, given change enteredMs after it mounts or left alone, laterMs and 8 more after
        // that. Left alone, a value that did not move in that time reads as an infinity, which no play draws.
        private float Later(Func<VisualElement, float> shows, long enteredMs, long laterMs, Action change)
        {
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            for (var ms = enteredMs; ms > 0; ms -= 50) Frame(Math.Min(ms, 50));
            var element = Second;
            var reached = shows(element);
            if (change != null)
            {
                change();
            }
            else
            {
                ForcePanelUpdate(Panel);
                Frame(FrameMs);
            }
            for (var ms = laterMs; ms > 0; ms -= 50) Frame(Math.Min(ms, 50));
            var shown = shows(element);
            _mounted.Dispose();
            MotionClock.ReleaseMount();
            _retained = false;
            return change == null && shown == reached ? float.NegativeInfinity : shown;
        }

        // GREEN_ON_BASE(refactor): the rows are the ones the base runs, with the removal handed in as the change.
        [Test]
        public void Given_ADrivenEnterWaitingForItsSlot_When_AnExitOmitsAValueItMoves_Then_ThatValueGoesOnAsIfNotRemoved(
            [Values(Follower.Spring, Follower.Bezier, Follower.DrivenTween)] Follower enter,
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType exit,
            [Values("opacity-100", "opacity-100 scale-100")] string visible)
        {
            // Arrange
            s_transition = Following(enter);
            s_poses = Poses("opacity-0 scale-50", visible, "opacity-0", Exit(exit));
            var undisturbed = Later(ScaleX, enteredMs: 100, laterMs: 800, change: null);

            // Act
            var shown = Later(ScaleX, enteredMs: 100, laterMs: 800, change: Remove);

            // Assert
            Assert.That(shown, Is.EqualTo(undisturbed).Within(0.01f));

            static float ScaleX(VisualElement element) => element.resolvedStyle.scale.value.x;
        }

        public enum Crossing { AlongX, AlongY, ScalingX, ScalingY }

        // Of 1, how far from rest the axis the later play does not move stands.
        private static float Off(VisualElement element, Crossing crossing)
        {
            var (translate, scale) = (element.resolvedStyle.translate, element.resolvedStyle.scale.value);
            return crossing switch
            {
                Crossing.AlongX => translate.y / 64f,
                Crossing.AlongY => translate.x / 64f,
                Crossing.ScalingX => (1f - scale.y) * 2f,
                _ => (1f - scale.x) * 2f,
            };
        }

        private static (string Hidden, string Next) Across(Crossing crossing) => crossing switch
        {
            Crossing.AlongX => ("translate-y-[64px]", "translate-x-[32px]"),
            Crossing.AlongY => ("translate-x-[64px]", "translate-y-[32px]"),
            Crossing.ScalingX => ("scale-y-50", "scale-x-75"),
            _ => ("scale-x-50", "scale-y-75"),
        };

        [Test]
        public void Given_AnEnterPartWayAlongOneAxis_When_ALabelMovesTheOther_Then_TheFirstGoesOnAsIfNotChanged(
            [Values] Follower enter,
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType change,
            [Values] Crossing crossing)
        {
            // Arrange
            s_transition = Following(enter);
            var (hidden, next) = Across(crossing);
            s_poses = Poses("opacity-0 " + hidden, "opacity-100", "");
            s_poses["third"] = new MotionVariant("opacity-50 " + next, Exit(change));
            var undisturbed = Later(element => Off(element, crossing), enteredMs: 700, laterMs: 300, change: null);

            // Act
            var shown = Later(element => Off(element, crossing), enteredMs: 700, laterMs: 300, change: () => SetLabel("third"));

            // Assert
            Assert.That(shown, Is.EqualTo(undisturbed).Within(0.02f));
        }

        // GREEN_ON_BASE(refactor): the rows are the ones the base runs, with the removal handed in as the change.
        [Test]
        public void Given_AnEnterPartWayAlongOneAxis_When_AnExitMovesTheOther_Then_TheFirstGoesOnAsIfNotRemoved(
            [Values] Follower enter,
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType exit,
            [Values] Crossing crossing)
        {
            // Arrange
            s_transition = Following(enter);
            var (hidden, gone) = Across(crossing);
            s_poses = Poses("opacity-0 " + hidden, "opacity-100", "opacity-0 " + gone, Exit(exit));
            var undisturbed = Later(element => Off(element, crossing), enteredMs: 700, laterMs: 300, change: null);

            // Act
            var shown = Later(element => Off(element, crossing), enteredMs: 700, laterMs: 300, change: Remove);

            // Assert
            Assert.That(shown, Is.EqualTo(undisturbed).Within(0.02f));
        }

        [Test]
        public void Given_ADrivenEnterOfAClippedChildPartWay_When_APopLayoutExitPinsIt_Then_ItsWidthStaysAtThePin()
        {
            // Arrange
            (s_mode, s_transition) = (AnimatePresenceMode.PopLayout, Driven(TransitionType.Bezier));
            s_className = "w-[100px] clip-path-[circle(50%)]";
            s_poses = Poses("opacity-0 w-[0px]", "opacity-100", "opacity-0", Exit(TransitionType.Tween));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            var element = ClipPathLayoutBox.Of(Second);
            var reached = element.resolvedStyle.width;

            // Act
            Remove();
            Frame(300);

            // Assert — NaN where the enter was not part way.
            Assert.That(element.resolvedStyle.width, Is.EqualTo(PartWay(reached / 100f) * 100f).Within(0.01f));
        }

        [TestCase("h-[20px] w-[100px]")]
        [TestCase("h-[20px] w-[100px] clip-path-[circle(50%)]")]
        public void Given_APopLayoutExitOverADrivenEnter_When_WhatTheEnterRanOnWithLands_Then_TheChildStaysAtThePin(
            string className)
        {
            // Arrange
            (s_mode, s_transition) = (AnimatePresenceMode.PopLayout, Driven(TransitionType.Bezier));
            s_className = className;
            s_poses = Poses("opacity-0 scale-50 top-[10px]", "opacity-100 top-[10px]", "opacity-0 top-[10px]",
                Exit(TransitionType.Bezier));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(900);
            var element = ClipPathLayoutBox.Of(Second);

            // Act
            Remove();
            Frame(300);

            // Assert — below the first child's 20 px.
            Assert.That(element.resolvedStyle.top, Is.EqualTo(30f).Within(0.01f));
        }

        // GREEN_ON_BASE(characterization): the base ends the enter's drive of the width. Drop the GiveUp call ahead of the
        // PopLayout pin and this reddens: the width runs on.
        [Test]
        public void Given_ADrivenEnterPartWay_When_APopLayoutExitPinsTheChild_Then_ItsWidthStaysAtThePin()
        {
            // Arrange
            (s_mode, s_transition) = (AnimatePresenceMode.PopLayout, Driven(TransitionType.Bezier));
            s_className = "w-[100px]";
            s_poses = Poses("opacity-0 w-[0px]", "opacity-100", "opacity-0", Exit(TransitionType.Tween));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            var element = Second;
            var reached = element.resolvedStyle.width;

            // Act
            Remove();
            Frame(300);

            // Assert — NaN where the enter was not part way.
            Assert.That(element.resolvedStyle.width, Is.EqualTo(PartWay(reached / 100f) * 100f).Within(0.01f));
        }

        private void AttachSheet(string uss)
        {
            _applicationSheet = UnityEngine.ScriptableObject.CreateInstance<StyleSheet>();
            var impl = Activator.CreateInstance(StockStyleSheetImport.Impl!, true)!;
            try
            {
                StockStyleSheetImport.Import!.Invoke(impl, new object[] { _applicationSheet, uss });
            }
            catch (System.Reflection.TargetInvocationException)
            {
                // The importer reports through its context, which this instance has none of; what it stored is used.
            }
            Panel.visualTree.styleSheets.Add(_applicationSheet);
        }

        [Test]
        public void Given_ATweenEnterToAPoseWithAnApplicationsClass_When_AnExitDropsThePose_Then_AValueNeitherWritesRunsOn(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType exit)
        {
            // Arrange
            AttachSheet(".app-reversed { flex-direction: row-reverse; }");
            s_poses = Poses("opacity-0 scale-50", "opacity-100 app-reversed", "opacity-0", Exit(exit));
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

        // GREEN_ON_BASE(characterization): the base holds it too. Have StyleTransitionHold.Moved.Between read no class
        // under the two poses and this reddens: a scale of one counts as none, so the change moves nothing.
        [Test]
        public void Given_AnApplicationsClassOnTheChild_When_ALabelChangeUncoversTheValueItWrites_Then_ThatValueIsHeld()
        {
            // Arrange
            AttachSheet(".app-small { scale: 0.25 0.25; }");
            s_className = "app-small";
            s_poses = Poses("opacity-0 scale-50", "opacity-100 scale-100", "");
            s_poses["third"] = new MotionVariant("opacity-0", Exit(TransitionType.Tween, delaySec: 0.5f));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            var element = Second;
            var reached = (element.resolvedStyle.scale.value.x - 0.5f) / 0.5f;

            // Act
            SetLabel("third");
            Frame(300);

            // Assert — NaN where the enter was not part way.
            Assert.That((element.resolvedStyle.scale.value.x - 0.5f) / 0.5f, Is.EqualTo(PartWay(reached)).Within(0.001f));
        }

        // Whether swapping an application's class for none changes the opacity of an element named "card" under ".panel".
        private bool ChangesOpacity(string uss)
        {
            AttachSheet(uss);
            var (panel, row, card) = (new VisualElement(), new VisualElement(), new VisualElement { name = "card" });
            panel.AddToClassList("panel");
            _window.rootVisualElement.Add(panel);
            panel.Add(row);
            row.Add(card);
            return StyleTransitionHold.Moved.Between(card, new[] { "app" }, Array.Empty<string>(), Array.Empty<string>())
                .Longhands.Contains(StyleLonghand.Opacity);
        }

        [TestCase(".app { width: 10px; }")]
        [TestCase(".panel > .app { opacity: 0.5; }")]
        [TestCase(".other .app { opacity: 0.5; }")]
        [TestCase("#other.app { opacity: 0.5; }")]
        [TestCase("Button.app { opacity: 0.5; }")]
        [TestCase(".app:hover { opacity: 0.5; }")]
        [TestCase(".app .inner { opacity: 0.5; }")]
        public void Given_AnApplicationsClass_When_NoRuleOfItWritesAValueOnTheElement_Then_ItsSwapDoesNotChangeTheValue(
            string uss)
        {
            // Act
            var changes = ChangesOpacity(uss);

            // Assert
            Assert.That(changes, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base takes an application's class to write everything. Return an empty reading
        // from StyleSheetClassRules.Read and these redden.
        [TestCase(".app { opacity: 0.5; }")]
        [TestCase(".panel .app { opacity: 0.5; }")]
        [TestCase(":root .app { opacity: 0.5; }")]
        [TestCase("VisualElement#card.app { opacity: 0.5; }")]
        [TestCase(".app { --card-opacity: 0.5; }")]
        public void Given_AnApplicationsClass_When_ARuleOfItMayWriteAValueOnTheElement_Then_ItsSwapChangesTheValue(string uss)
        {
            // Act
            var changes = ChangesOpacity(uss);

            // Assert
            Assert.That(changes, Is.True);
        }

        // The second child, 100 ms into the half second it waits to enter from p-16, on an exit that moves its left padding.
        private VisualElement WaitingToLoseItsPadding(TransitionType exit)
        {
            s_poses = Poses("opacity-0 p-16", "opacity-100 p-0", "opacity-0 pl-2", Exit(exit));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(100);
            return Second;
        }

        [TestCase(TransitionType.Tween)]
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AnEnterNotSwappedYet_When_AnExitMovesOneValueOfAClass_Then_TheOthersHeadForRest(TransitionType exit)
        {
            // Arrange
            var element = WaitingToLoseItsPadding(exit);

            // Act
            Remove();
            Frame(300);
            Frame(400);

            // Assert
            Assert.That(element.resolvedStyle.paddingTop, Is.EqualTo(64f * (1f - 0.308f)).Within(1.5f));
        }

        // GREEN_ON_BASE(characterization): the base holds the class whole. Leave HeldPose.Of's Lengths unset and this
        // reddens: neither a driver nor a transition holds an application class's padding.
        [Test]
        public void Given_ADrivenEnterNotStartedYet_When_AnExitMovesOneValueOfAnApplicationsClass_Then_ThatValueWaits(
            [Values(TransitionType.Spring, TransitionType.Bezier)] TransitionType exit)
        {
            // Arrange
            AttachSheet(".app-wide { padding-left: 40px; padding-right: 40px; } .app-lopsided { padding-left: 10px; }");
            s_transition = Driven(TransitionType.Bezier);
            s_poses = Poses("opacity-0 app-wide", "opacity-100", "opacity-0 app-lopsided", Exit(exit));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(100);
            var element = Second;

            // Act
            Remove();
            Frame(300);

            // Assert
            Assert.That(element.resolvedStyle.paddingLeft, Is.EqualTo(40f).Within(0.01f));
        }

        // GREEN_ON_BASE(characterization): the base swaps the class out. Drop LandPose's LetGoOfValues call and this reddens:
        // the value stays held.
        [Test]
        public void Given_AValueOfAClassHeldForAnExit_When_TheExitIsHalfWay_Then_TheValueIsToo()
        {
            // Arrange
            var element = WaitingToLoseItsPadding(TransitionType.Tween);

            // Act
            Remove();
            PassSlot(500);

            // Assert
            Assert.That(element.resolvedStyle.paddingLeft, Is.EqualTo(36f).Within(3f));
        }

        // GREEN_ON_BASE(characterization): the base puts the resting classes back. Drop CancelPending's LetGoOfValues call and
        // this reddens: the value stays held.
        [Test]
        public void Given_AValueOfAClassHeldForAnExit_When_TheChildIsReAdded_Then_TheValueComesToRest()
        {
            // Arrange
            WaitingToLoseItsPadding(TransitionType.Tween);
            Remove();
            Frame(100);

            // Act
            ReAdd();
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(Second.resolvedStyle.paddingLeft, Is.EqualTo(0f).Within(0.01f));
        }

        // The second child, ms and 8 more after an exit that moves one axis replaces the enter it waits for.
        private VisualElement AfterLosingItsPlace(string hidden, string visible, string gone, long ms, float exitDelaySec = 0f)
        {
            s_poses = Poses("opacity-0 " + hidden, "opacity-100 " + visible, "opacity-0 " + gone,
                Exit(TransitionType.Tween, exitDelaySec));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(100);
            var element = Second;
            Remove();
            for (; ms > 0; ms -= 100) Frame(Math.Min(ms, 100));
            return element;
        }

        private const string Unmoved = "translate-x-0 translate-y-0";

        [Test]
        public void Given_AnEnterNotSwappedYet_When_AnExitAlongXIsUnderWay_Then_ItHasGoneOnTowardsRestAlongY()
        {
            // Act
            var element = AfterLosingItsPlace("translate-x-16 translate-y-16", Unmoved, "translate-x-32", ms: 1200);

            // Assert
            Assert.That(element.resolvedStyle.translate.y, Is.EqualTo(64f * (1f - 0.808f)).Within(1.5f));
        }

        [Test]
        public void Given_AnEnterNotSwappedYet_When_AnExitOfItsScaleAlongXIsUnderWay_Then_ItsHeightHasGoneOnTowardsRest()
        {
            // Act
            var element = AfterLosingItsPlace("scale-x-50 scale-y-50", "scale-x-100 scale-y-100", "scale-x-75", ms: 1200);

            // Assert
            Assert.That(element.resolvedStyle.scale.value.y, Is.EqualTo(0.5f + 0.5f * 0.808f).Within(0.015f));
        }

        // GREEN_ON_BASE(characterization): the base has it at rest by then too. It starts it on the way with the exit, half a
        // second ahead of the enter's slot.
        [Test]
        public void Given_AnEnterNotSwappedYet_When_AnExitAlongXWaitsPastItsWayToRest_Then_ItStaysAtRestAlongY()
        {
            // Act
            var element = AfterLosingItsPlace("translate-16", "", "translate-x-32", ms: 1700, exitDelaySec: 2f);

            // Assert
            Assert.That(element.resolvedStyle.translate.y, Is.EqualTo(0f).Within(0.01f));
        }

        [TestCase("translate-16")]
        [TestCase("translate-x-16 translate-y-16")]
        [TestCase("translate-x-[64px] translate-y-[64px]")]
        public void Given_AnEnterNotSwappedYet_When_AnExitMovesItAlongX_Then_ItHeadsForRestAlongY(string hidden)
        {
            // Act
            var shown = AfterLosingItsPlace(hidden, Unmoved, "translate-x-32", ms: 700).resolvedStyle.translate;

            // Assert
            Assert.That(shown.y, Is.EqualTo(64f * (1f - 0.308f)).Within(1.5f));
        }

        [Test]
        public void Given_AnEnterNotSwappedYet_When_AnExitMovesItAlongY_Then_ItHeadsForRestAlongX()
        {
            // Act
            var shown = AfterLosingItsPlace("translate-16", Unmoved, "translate-y-32", ms: 700).resolvedStyle.translate;

            // Assert
            Assert.That(shown.x, Is.EqualTo(64f * (1f - 0.308f)).Within(1.5f));
        }

        // GREEN_ON_BASE(characterization): the base holds both axes. Drop the ContinueBezier call from StartDriven and this
        // reddens: the exit starts from rest.
        [TestCase("translate-16")]
        [TestCase("translate-x-16 translate-y-16")]
        [TestCase("translate-x-[64px] translate-y-[64px]")]
        public void Given_AnEnterNotSwappedYet_When_AnExitMovesItAlongX_Then_ItWaitsAlongX(string hidden)
        {
            // Act
            var shown = AfterLosingItsPlace(hidden, Unmoved, "translate-x-32", ms: 300).resolvedStyle.translate;

            // Assert
            Assert.That(shown.x, Is.EqualTo(64f).Within(0.01f));
        }

        // The second child, half way through an enter along y as an exit along x to gone replaces it.
        private VisualElement LeavingAlongX(string gone, StyleTransitionConfig exit)
        {
            AttachSheet(".app-gone { opacity: 0; background-color: rgb(255, 0, 0); }");
            s_poses = Poses("opacity-0 translate-y-[64px]", "opacity-100", gone + " translate-x-[320px]", exit);
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            var element = Second;
            Remove();
            return element;
        }

        [Test]
        public void Given_AnEnterPartWayAlongOneAxis_When_AnExitAlongTheOtherFadesItByAnApplicationsClass_Then_ItIsAQuarterFadedInAQuarterOfTheExitsTime()
        {
            // Arrange
            var element = LeavingAlongX("app-gone", Exit(TransitionType.Tween));
            var reached = element.resolvedStyle.opacity;

            // Act
            PassSlot(250);

            // Assert — NaN where the enter was not part way.
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(PartWay(reached) * 0.75f).Within(0.02f));
        }

        public enum Beside { ApplicationsColor, Tracking, EasedFilter }

        // GREEN_ON_BASE(characterization): the base leaves the exit whole to UI Toolkit's transition. Have RunsDriven answer
        // for an exit BeyondTransitions finds something in and these redden: the value lands with the swap.
        [TestCase(Beside.ApplicationsColor, 0.5f)]
        [TestCase(Beside.Tracking, 0.5f)]
        [TestCase(Beside.EasedFilter, 0.125f)]
        public void Given_AnEnterPartWayAlongOneAxis_When_AnExitAlongTheOtherIsHalfWay_Then_WhatNoDriverTakesHasItsShareOfTheWay(
            Beside value, float share)
        {
            // Arrange
            var (gone, easing) = value switch
            {
                Beside.ApplicationsColor => ("app-gone", EasingMode.Linear),
                Beside.Tracking => ("opacity-0 tracking-wide", EasingMode.Linear),
                _ => ("opacity-0 blur-[8px]", EasingMode.EaseInCubic),
            };
            var element = LeavingAlongX(gone, new StyleTransitionConfig { DurationSec = 1f, Easing = easing });

            // Act
            PassSlot(500);

            // Assert
            Assert.That(Shown(), Is.EqualTo(share).Within(0.04f));

            float Shown() => value switch
            {
                Beside.ApplicationsColor => element.resolvedStyle.backgroundColor.a,
                Beside.Tracking => element.resolvedStyle.letterSpacing / (element.resolvedStyle.fontSize * 0.025f),
                _ => Blur(element) / 8f,
            };
        }

        // GREEN_ON_BASE(characterization): the base moves both axes as one value. Drop RunExitStartAction's StartBezierTick
        // call and this reddens: the axis the exit moves stands still.
        [Test]
        public void Given_AnEnterPartWayAlongOneAxis_When_AnExitAlongTheOtherIsHalfWay_Then_ItIsHalfWayAlongThat()
        {
            // Arrange
            var element = LeavingAlongX("app-gone", Exit(TransitionType.Tween));

            // Act
            PassSlot(500);

            // Assert
            Assert.That(element.resolvedStyle.translate.x, Is.EqualTo(160f).Within(8f));
        }

        // GREEN_ON_BASE(characterization): as above. Leave DriveBeside's ElapsedSec at zero and this reddens: the axis starts
        // its way from the beginning.
        [Test]
        public void Given_AnEnterPartWayAlongOneAxis_When_AnExitAlongTheOtherStartsPartIn_Then_ThatAxisDoesToo()
        {
            // Arrange — a quarter in, less the half second the child waits.
            var element = LeavingAlongX("app-gone", Exit(TransitionType.Tween, delaySec: -0.75f));

            // Act
            Frame(250);

            // Assert
            Assert.That(element.resolvedStyle.translate.x, Is.EqualTo(160f).Within(8f));
        }

        [Test]
        public void Given_AnExitHalfWayAlongTheOtherAxis_When_TheChildIsReAdded_Then_ItComesAQuarterOfTheWayBackInAQuarterOfItsTime()
        {
            // Arrange
            var element = LeavingAlongX("app-gone", Exit(TransitionType.Tween));
            PassSlot(500);

            // Act
            ReAdd();
            Frame(250);

            // Assert
            Assert.That(element.resolvedStyle.translate.x, Is.EqualTo(120f).Within(8f));
        }

        [Test]
        public void Given_AnExitWhoseAxisHasLandedAhead_When_TheChildIsReAdded_Then_TheAxisTakesTheAnimatePosesTimeBack()
        {
            // Arrange
            var element = LeavingAlongX("app-gone", new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear,
                PropertyOverrides = new[] { new StylePropertyTransition("translate", durationSec: 0.4f, easing: EasingMode.Linear) },
            });
            PassSlot(600);

            // Act
            ReAdd();
            Frame(200);

            // Assert
            Assert.That(element.resolvedStyle.translate.x, Is.EqualTo(256f).Within(12f));
        }

        // GREEN_ON_BASE(characterization): as above. Have TurnBack stop a play whose exit has not started and this reddens:
        // the axis held jumps to rest.
        [Test]
        public void Given_AnExitAlongXWaitingInPlaceOfAnEnter_When_TheChildIsReAdded_Then_ItIsHalfWayToRestInHalfItsDuration()
        {
            // Arrange
            var element = AfterLosingItsPlace("translate-x-16 translate-y-16", Unmoved, "translate-x-32", ms: 100);

            // Act
            ReAdd();
            Frame(500);

            // Assert
            Assert.That(element.resolvedStyle.translate.x, Is.EqualTo(32f).Within(2f));
        }

        [Test]
        public void Given_AChildAtRest_When_ATweenExitThatSkewsItIsHalfWay_Then_AnApplicationsColorIsHalfWayToo()
        {
            // Arrange
            AttachSheet(".app-gone { background-color: rgb(255, 0, 0); }");
            s_poses = Poses("opacity-0", "opacity-100", "opacity-0 skew-x-6 app-gone", Exit(TransitionType.Tween));
            MountAtRest(Toggler);
            var element = Second;

            // Act
            Remove();
            PassSlot(500);

            // Assert
            Assert.That(element.resolvedStyle.backgroundColor.a, Is.EqualTo(0.5f).Within(0.04f));
        }

        [TestCase(Play.Enter)]
        [TestCase(Play.LabelChange)]
        public void Given_ATweenOutOfASkew_When_ItIsHalfWay_Then_AnApplicationsColorIsHalfWayToo(Play play)
        {
            // Arrange
            AttachSheet(".app-gone { background-color: rgb(255, 0, 0); }");
            var element = Waiting(play, Exit(TransitionType.Tween), "skew-x-6 app-gone", "");

            // Act
            PassSlot(500);

            // Assert
            Assert.That(element.resolvedStyle.backgroundColor.a, Is.EqualTo(0.5f).Within(0.04f));
        }

        [Test]
        public void Given_APaddedParent_When_ATweenBetweenPixelsAndAPercentageIsHalfWay_Then_TheWidthIsHalfWayBetweenTheTwo(
            [Values] Play play, [Values("w-[30px]|w-1/2", "w-1/2|w-[30px]", "w-[30px]|w-[50%]")] string widths)
        {
            // Arrange
            AttachSheet("#app-room, #app-parent { width: 200px; padding-left: 40px; padding-right: 40px; }");
            var ends = widths.Split('|');
            var element = Waiting(play, Exit(TransitionType.Tween), ends[0], ends[1]);

            // Act
            PassSlot(500);

            // Assert
            Assert.That(element.resolvedStyle.width, Is.EqualTo(45f).Within(1.5f));
        }

        [Test]
        public void Given_ATweenHalfWayOutOfASkew_When_ALabelWithoutOneInterruptsIt_Then_TheSkewRunsOn(
            [Values("opacity-50", "opacity-50 scale-100", "opacity-50 scale-50")] string next)
        {
            // Arrange
            var element = Waiting(Play.LabelChange, Exit(TransitionType.Tween), "skew-x-[20deg]", "");
            s_poses["third"] = new MotionVariant(next, Exit(TransitionType.Tween));
            PassSlot(500);

            // Act
            SetLabel("third");
            Frame(200);

            // Assert
            Assert.That(Shows(element, Painted.Skew), Is.EqualTo(5.7f).Within(0.7f));
        }

        [Test]
        public void Given_ATweenPartWayOutOfASkew_When_ALabelThatScalesItIsHalfWay_Then_TheScaleIsHalfWay()
        {
            // Arrange
            var element = Waiting(Play.LabelChange, new StyleTransitionConfig { DurationSec = 4f, Easing = EasingMode.Linear },
                "skew-x-[20deg]", "");
            s_poses["third"] = new MotionVariant("opacity-50 scale-50", Exit(TransitionType.Tween));
            PassSlot(200);

            // Act
            SetLabel("third");
            PassSlot(500);

            // Assert — NaN where the skew has ended.
            var skewed = AuthoredTransform.TryGetSkew(element, out _, out _);
            Assert.That(skewed ? AuthoredTransform.Scale(element).value.value.x : float.NaN, Is.EqualTo(0.75f).Within(0.03f));
        }

        // Of 1, how far a waiting label's scale or rotation has gone from the pose shown to the one named after it.
        private static float Turned(VisualElement element, bool rotates)
            => rotates ? 1f - (AuthoredTransform.Rotate(element).value.angle.ToDegrees() / 45f)
                : 1.5f - AuthoredTransform.Scale(element).value.value.x;

        // GREEN_ON_BASE(characterization): the base plays the whole of a skewing label on a driver, from the pose shown. Have
        // PlayEnterInternal hand DriveBesideEnter the play as it came and this reddens: it starts from the skipped pose.
        [TestCase("scale-150", "scale-100", "scale-50 skew-x-6")]
        [TestCase("rotate-45", "", "skew-x-6")]
        public void Given_ALabelChangeNotSwappedYet_When_ASkewingOneFollows_Then_ItPlaysFromThePoseShown(
            string shown, string skipped, string next)
        {
            // Arrange
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "opacity-0 " + shown, ["visible"] = "opacity-100 " + skipped, ["third"] = "opacity-50 " + next,
            };
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            SetLabel("visible");
            Frame(100);

            // Act
            SetLabel("third");
            PassSlot(500);

            // Assert
            Assert.That(Turned(Second, rotates: skipped == ""), Is.EqualTo(0.5f).Within(0.03f));
        }

        // GREEN_ON_BASE(characterization): the base plays the whole of a skewing enter on a driver, which waits its slot. Drop
        // CancelEnter's LetBesideWait and this reddens: the skew ends with the removal.
        [TestCase(300, 0.0f)]
        [TestCase(1000, 0.5f)]
        public void Given_ASkewedTweenEnterWaitingForItsSlot_When_AnExitWithoutTheSkewReplacesIt_Then_TheAngleWaitsOutTheSlot(
            int laterMs, float expected)
        {
            // Arrange
            s_poses = Poses("opacity-0 skew-x-[20deg]", "opacity-100", "opacity-0", new StyleTransitionConfig { DurationSec = 3f });
            s_shownFirst = false;
            Mount(Toggler);
            Frame(FrameMs);
            ReAdd();
            Frame(100);
            var element = Second;

            // Act
            Remove();
            for (var ms = laterMs - 100; ms > 0; ms -= 10) Frame(10);

            // Assert — NaN where the element draws no skew.
            Assert.That(1f - (Shows(element, Painted.Skew) / 20f), Is.EqualTo(expected).Within(0.03f));
        }

        [Test]
        public void Given_ATweenHalfWayOutOfASkew_When_ALabelSkewsItAgain_Then_TheSkewGoesBackFromWhereItWas(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var element = Waiting(Play.LabelChange, Exit(TransitionType.Tween), "skew-x-[20deg]", "");
            s_poses["third"] = new MotionVariant("opacity-50 skew-x-[20deg]", Exit(type));
            PassSlot(500);
            var reached = PartWay(Shows(element, Painted.Skew) / 20f);

            // Act
            SetLabel("third");
            PassSlot(500);

            // Assert — NaN where the first label change was not part way.
            Assert.That((Shows(element, Painted.Skew) / 20f - reached) / (1f - reached), Is.EqualTo(0.5f).Within(0.05f));
        }

        // GREEN_ON_BASE(characterization): the base leaves the exit whole to UI Toolkit's transition. Drop DriveBeside's
        // write to LeavesTransitions and this reddens: the color lands with the swap.
        [Test]
        public void Given_AnEnterPartWayThroughASkew_When_AnExitThatScalesItIsHalfWay_Then_AnApplicationsColorIsHalfWayToo()
        {
            // Arrange
            AttachSheet(".app-gone { background-color: rgb(255, 0, 0); }");
            s_poses = Poses("opacity-0 skew-x-6", "opacity-100", "opacity-0 scale-50 app-gone", Exit(TransitionType.Tween));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(100);
            var element = Second;

            // Act
            Remove();
            PassSlot(500);

            // Assert
            Assert.That(element.resolvedStyle.backgroundColor.a, Is.EqualTo(0.5f).Within(0.04f));
        }

        // The second child, half a second into an enter from hidden to visible, as an exit to gone that waits for nothing
        // takes its place.
        private VisualElement CutShort(string hidden, string visible, string gone, StyleTransitionConfig exit)
        {
            AttachSheet(".app-small { scale: 0.5 0.5; }");
            (s_staggerSec, s_className, s_poses) = (0f, "w-[100px]", Poses(hidden, visible, gone, exit));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(500);
            var element = Second;
            Remove();
            return element;
        }

        private const string Slid = "opacity-0 translate-x-[calc(100%+16px)]";

        // GREEN_ON_BASE(characterization): the base moves both axes as one value. Have
        // MotionSlotContext.TryMeasureTranslate take the percentage of nothing and this reddens: the axis stops short.
        [TestCase("opacity-100")]
        [TestCase("opacity-100 translate-y-0")]
        public void Given_AnEnterPartWayAlongOneAxis_When_AnExitAlongTheOtherEndsAtAnExpression_Then_ItSlidesThere(string visible)
        {
            // Arrange
            var element = CutShort("opacity-0 translate-y-[64px]", visible, Slid, Exit(TransitionType.Tween));

            // Act
            Frame(400);

            // Assert
            Assert.That(element.resolvedStyle.translate.x, Is.EqualTo(116f * 0.4f).Within(4f));
        }

        [TestCase(TransitionType.Bezier, "opacity-100")]
        [TestCase(TransitionType.Tween, "opacity-100")]
        [TestCase(TransitionType.Bezier, "opacity-100 translate-y-0")]
        [TestCase(TransitionType.Tween, "opacity-100 translate-y-0")]
        public void Given_AnEnterPartWayAlongOneAxis_When_ADrivenExitAlongTheOtherEndsAtAnExpression_Then_ItSlidesThere(
            TransitionType exit, string visible)
        {
            // Arrange
            var element = CutShort("opacity-0 translate-y-[64px]", visible, Slid, Driven(exit));

            // Act
            Frame(400);

            // Assert
            Assert.That(element.resolvedStyle.translate.x, Is.EqualTo(116f * 0.4f).Within(4f));
        }

        // As in motion.dev, where the exit takes the scale alone.
        [Test]
        public void Given_AnEnterPartWayThroughASkew_When_AnExitScalesItByAnApplicationsClass_Then_TheSkewGoesOn(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType exit)
        {
            // Arrange
            var element = CutShort("opacity-0 skew-x-[20deg]", "opacity-100", "opacity-0 app-small", Exit(exit));

            // Act
            Frame(250);

            // Assert
            Assert.That(Shows(element, Painted.Skew), Is.EqualTo(5f).Within(0.5f));
        }

        [Test]
        public void Given_AChildWithASkewOfItsOwnPartWayAlongOneAxis_When_ALabelScalesTheOther_Then_TheFirstGoesOn(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType change,
            [Values(Crossing.ScalingX, Crossing.ScalingY)] Crossing crossing)
        {
            // Arrange
            (s_staggerSec, s_className) = (0f, "skew-x-6");
            var (hidden, next) = Across(crossing);
            s_poses = Poses("opacity-0 " + hidden, "opacity-100", "");
            s_poses["third"] = new MotionVariant("opacity-50 " + next, Exit(change));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(250);

            // Act
            SetLabel("third");
            Frame(250);

            // Assert
            var scale = AuthoredTransform.ResolvedScale(Second).value;
            Assert.That(crossing == Crossing.ScalingX ? scale.y : scale.x, Is.EqualTo(0.75f).Within(0.02f));
        }

        // GREEN_ON_BASE(characterization): the base ends the skew with the enter and scales the element without it. Drop
        // MotionSlotContext.AddTransform's scale and this reddens: the skew draws the scale at rest.
        [Test]
        public void Given_AnEnterPartWayThroughASkew_When_AnExitScalesItByAnApplicationsClass_Then_TheScaleIsNotHeldBack()
        {
            // Arrange
            var element = CutShort("opacity-0 skew-x-6", "opacity-100", "opacity-0 app-small", Exit(TransitionType.Tween));

            // Act
            Frame(400);

            // Assert
            Assert.That(AuthoredTransform.ResolvedScale(element).value.x, Is.EqualTo(0.8f).Within(0.03f));
        }

        // The second child at rest, ms into a Tween exit that skews it.
        private VisualElement Skewing(long ms)
        {
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0", "opacity-100", "opacity-0 skew-x-[20deg]", Exit(TransitionType.Tween)));
            MountAtRest(Toggler);
            var element = Second;
            Remove();
            Frame(ms);
            return element;
        }

        [Test]
        public void Given_ATweenExitHalfWayThroughASkew_When_TheChildIsReAdded_Then_TheSkewIsAQuarterBackInAQuarterOfItsTime()
        {
            // Arrange
            var element = Skewing(500);

            // Act
            ReAdd();
            Frame(250);

            // Assert
            Assert.That(Shows(element, Painted.Skew), Is.EqualTo(7.5f).Within(0.5f));
        }

        [Test]
        public void Given_ATweenExitWhoseSkewHasLanded_When_TheChildIsReAddedAheadOfItsEnd_Then_TheSkewTakesItsTimeBack()
        {
            // Arrange
            var element = Skewing(1010);

            // Act
            ReAdd();
            Frame(500);

            // Assert
            Assert.That(Shows(element, Painted.Skew), Is.EqualTo(10f).Within(0.5f));
        }

        private static float ScaleX(VisualElement element) => element.resolvedStyle.scale.value.x;

        // The way a scale has come from scale-50 to rest.
        private static float Scaled(VisualElement element) => (ScaleX(element) - 0.5f) * 2f;

        // The second child half way through a Tween enter from scale-50, as an exit that leaves the scale alone takes its
        // place. reached: the way its scale had come, NaN where that was not part way.
        private VisualElement ScalingUnderAnExit(TransitionType exit, out float reached)
        {
            s_poses = Poses("opacity-0 scale-50", "opacity-100 scale-100", "opacity-0", Exit(exit));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(400);
            var element = Second;
            reached = PartWay(Scaled(element));
            Remove();
            return element;
        }

        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AValueOfTheEnterRunningOnUnderAnExit_When_TheChildIsReAddedAndRemovedAgain_Then_ItStillRunsOn(
            TransitionType exit)
        {
            // Arrange
            var element = ScalingUnderAnExit(exit, out var reached);
            Frame(50);
            ReAdd();
            Frame(50);

            // Act
            Remove();
            Frame(100);

            // Assert — the frames since, eight milliseconds of each change among them.
            Assert.That(Scaled(element), Is.EqualTo(reached + 0.224f).Within(0.02f));
        }

        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AnExitTurnedBackAndOverWhileTheEnterRunsOn_When_TheChildIsRemovedAgain_Then_TheValueStillRunsOn(
            TransitionType exit)
        {
            // Arrange
            s_staggerSec = 0f;
            s_poses = Poses("opacity-0 scale-50", "opacity-100 scale-100", "opacity-0", new StyleTransitionConfig
            {
                Type = exit, DurationSec = 0.1f, Stiffness = 5000f, Damping = 200f,
            });
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(100);
            Remove();
            Frame(40);
            ReAdd();
            Frame(300);
            var element = Second;
            var reached = PartWay(Scaled(element));

            // Act
            Remove();
            Frame(40);

            // Assert — NaN where the enter was not part way.
            Assert.That(Scaled(element), Is.EqualTo(reached + 0.048f).Within(0.02f));
        }

        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AValueRunningOnUnderAPopLayoutExit_When_TheChildIsReAdded_Then_ItStillRunsOn(TransitionType exit)
        {
            // Arrange
            s_mode = AnimatePresenceMode.PopLayout;
            var element = ScalingUnderAnExit(exit, out var reached);
            Frame(100);

            // Act
            ReAdd();
            Frame(100);

            // Assert
            Assert.That(Scaled(element), Is.EqualTo(reached + 0.216f).Within(0.02f));
        }

        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AValueRunningOnUnderACancelledExit_When_ALabelWithNoTransitionLands_Then_TheValueIsThereAtOnce(
            TransitionType exit)
        {
            // Arrange
            var element = ScalingUnderAnExit(exit, out _);
            s_poses["third"] = new MotionVariant("opacity-100 scale-150", StyleTransitionConfig.None);
            Frame(50);
            ReAdd();
            Frame(50);

            // Act
            SetLabel("third");
            Frame(FrameMs);

            // Assert
            Assert.That(ScaleX(element), Is.EqualTo(1.5f).Within(0.001f));
        }

        // The child, half way through a Tween from hidden to visible, whose parent's label turns to third, which it plays
        // half a second later.
        private void MountTurning(string hidden, string visible, string third, StyleTransitionConfig on)
        {
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = hidden, ["visible"] = visible, ["third"] = new MotionVariant(third, on),
            };
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            SetLabel("visible");
            PassSlot(500);
        }

        [Test]
        public void Given_ALabelChangeMovingAFilterPartWay_When_AnotherReplacesIt_Then_TheFilterWaitsWhereItIs(
            [Values] Follower follower)
        {
            // Arrange
            MountTurning("opacity-0 blur-[0px]", "opacity-100 blur-[8px]", "opacity-50 blur-[0px]", Following(follower));
            var reached = PartWay(Blur(Second) / 8f);

            // Act
            SetLabel("third");
            Frame(300);

            // Assert — NaN where the first change was not part way.
            Assert.That(Blur(Second) / 8f, Is.EqualTo(reached).Within(0.02f));
        }

        [Test]
        public void Given_ALabelChangeMovingABackdropPartWay_When_AnotherReplacesIt_Then_TheBackdropWaitsWhereItIs(
            [Values] Follower follower)
        {
            // Arrange
            MountTurning("opacity-0 backdrop-brightness-100", "opacity-100 backdrop-brightness-0",
                "opacity-50 backdrop-brightness-100", Following(follower));
            var reached = PartWay(Brightness());

            // Act
            SetLabel("third");
            Frame(300);

            // Assert — NaN where the first change was not part way.
            Assert.That(Brightness(), Is.EqualTo(reached).Within(0.02f));

            float Brightness() => _mounted.Root.Reconciler.Context.Host.Paint.BackdropBindings[Second].Layer.Shown()[0].A;
        }

        [Test]
        public void Given_ALabelChangeMovingAValuePartWay_When_ALabelNeitherPoseOfWhichNamesItFollows_Then_TheValueRunsOn(
            [Values] Follower first, [Values] Follower follower)
        {
            // Arrange
            s_transition = first == Follower.Spring
                ? new StyleTransitionConfig { Type = TransitionType.Spring, Stiffness = 20f, Damping = 9f }
                : Following(first);
            MountTurning("opacity-0 rotate-90", "opacity-100", "opacity-50", Following(follower));
            var before = Turned();

            // Act
            SetLabel("third");
            Frame(100);

            // Assert — nearer rest than it was; NaN where the first change was not part way.
            Assert.That(before > 1f && before < 89f ? Turned() : float.NaN, Is.LessThan(before - 1f).And.GreaterThan(0f));

            float Turned() => Second.resolvedStyle.rotate.angle.ToDegrees();
        }

        // GREEN_ON_BASE(characterization): the base has every class of a pose wait. Have MotionAtOnce.Holds answer true for
        // the visibility and this reddens: it is set as the play starts.
        [Test]
        public void Given_ADrivenEnterWithNothingToAnimate_When_ItsDelayIsUnderWay_Then_ItsClassHasNotChanged(
            [Values(TransitionType.Spring, TransitionType.Bezier)] TransitionType type, [Values] bool over)
        {
            // Arrange
            MountHiding(type, over);

            // Act
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.visibility, Is.EqualTo(over ? Visibility.Hidden : Visibility.Visible));
        }

        // GREEN_ON_BASE(characterization): the base changes this class as the delay ends too. Drop
        // FinishesOnLanding's Finish call and this reddens.
        [Test]
        public void Given_ADrivenEnterWithNothingToAnimate_When_ItsDelayPasses_Then_ItsClassHasChanged(
            [Values(TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            MountHiding(type, over: true);

            // Act
            PassSlot(100);

            // Assert
            Assert.That(Second.resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
        }

        // The second child, on an exit to gone that replaces the enter it waits for 100 ms in.
        private VisualElement LosingItsBlur(TransitionType exit, string gone, long ms = 300)
        {
            s_poses = Poses("opacity-0 blur-[8px]", "opacity-100 blur-[0px]", gone, Exit(exit));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(100);
            var element = Second;
            Remove();
            for (; ms > 0; ms -= 100) Frame(100);
            return element;
        }

        [Test]
        public void Given_AnEnterNotSwappedYet_When_ADrivenExitChangesItsBracketFilter_Then_TheFilterWaits(
            [Values(TransitionType.Spring, TransitionType.Bezier, TransitionType.Tween)] TransitionType exit)
        {
            // Act
            var element = LosingItsBlur(exit, "opacity-0 blur-[4px]");

            // Assert
            Assert.That(Blur(element), Is.EqualTo(8f).Within(0.01f));
        }

        [Test]
        public void Given_AnEnterNotSwappedYet_When_ADrivenExitLeavesItsBracketFilterAlone_Then_TheFilterHeadsForRest(
            [Values(TransitionType.Spring, TransitionType.Bezier, TransitionType.Tween)] TransitionType exit)
        {
            // Act
            var element = LosingItsBlur(exit, "opacity-0", 700);

            // Assert
            Assert.That(Blur(element), Is.EqualTo(8f * (1f - 0.308f)).Within(0.3f));
        }

        private void MountSlidIn(TransitionType type, string own = "")
        {
            (s_transition, s_poses) = (Driven(type), Poses($"w-[100px] {own} opacity-0 translate-x-[calc(100%+16px)] translate-y-2",
                $"w-[100px] {own} opacity-100 translate-y-0", ""));
            Mount(Standalone);
            ForcePanelUpdate(Panel);
        }

        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_ADrivenEnterFromATranslateMeasuredOnTheChild_When_ThePanelFirstLaysItOut_Then_ItStandsThere(
            TransitionType type)
        {
            // Act
            MountSlidIn(type);

            // Assert
            Assert.That(Second.resolvedStyle.translate.x, Is.EqualTo(116f).Within(0.5f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_ADrivenEnterFromATranslateMeasuredOnTheChild_When_ItIsPartWay_Then_ItHasSlidPartOfTheWay(
            TransitionType type)
        {
            // Arrange
            MountSlidIn(type);

            // Act
            Frame(400);

            // Assert
            Assert.That(Second.resolvedStyle.translate.x, Is.EqualTo(116f * 0.6f).Within(4f));
        }

        // GREEN_ON_BASE(characterization): the base plans the enter in the style pass. Drop the Run that
        // FirstStylePass.OnStyled schedules and this reddens: the fade never starts.
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_AChildThatIsNotLaidOut_When_ADrivenEnterStartsAtATranslateMeasuredOnIt_Then_TheRestOfTheEnterPlays(
            TransitionType type)
        {
            // Arrange
            MountSlidIn(type, "hidden");

            // Act
            Frame(2 * FrameMs);
            Frame(2 * FrameMs);
            Frame(200);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.GreaterThan(0.05f).And.LessThan(0.95f));
        }

        // The child at rest at visible, then part of the way to a label on a driven transition.
        private void TurnTo(string visible, string third, TransitionType type, long ms)
        {
            (s_staggerSec, s_className, s_poses) = (0f, "w-[100px]", Poses("", visible, ""));
            s_poses["third"] = new MotionVariant(third, Driven(type));
            MountAtRest(Toggler);
            SetLabel("third");
            Frame(ms);
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_AChildAtRest_When_ALabelTakesItToATranslateMeasuredOnIt_Then_ItSlidesThere(TransitionType type)
        {
            // Act
            TurnTo("translate-y-0", "translate-x-[calc(100%+16px)] translate-y-4", type, 400);

            // Assert
            Assert.That(Second.resolvedStyle.translate.x, Is.EqualTo(116f * 0.4f).Within(4f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_AChildAtRest_When_ALabelTakesItToATranslateOnBothAxesMeasuredOnIt_Then_EachAxisTakesItsOwnSide(
            TransitionType type)
        {
            // Act
            TurnTo("h-[20px]", "h-[20px] translate-[calc(100%+16px)]", type, 400);

            // Assert
            Assert.That(Second.resolvedStyle.translate.y, Is.EqualTo(36f * 0.4f).Within(1.5f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_AChildHalfItsWidthAlong_When_ALabelTakesItToADistanceInPixels_Then_ItSlidesBetweenTheTwo(
            TransitionType type)
        {
            // Act
            TurnTo("translate-x-1/2", "translate-x-[20px]", type, 492);

            // Assert
            Assert.That(Second.resolvedStyle.translate.x, Is.EqualTo(35f).Within(1.5f));
        }

        private void LeaveBySliding(TransitionType type)
        {
            (s_staggerSec, s_className, s_poses) = (0f, "w-[100px]",
                Poses("", "translate-y-0", "translate-x-[calc(100%+16px)] translate-y-0", Driven(type, 0.5f)));
            MountAtRest(Toggler);
            Remove();
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Tween)]
        public void Given_AnExitThatOnlySlidesByAMeasuredTranslate_When_ItsDelayHasPassed_Then_TheChildSlides(
            TransitionType type)
        {
            // Arrange
            LeaveBySliding(type);

            // Act
            PassSlot(400);

            // Assert — NaN where the child has gone.
            Assert.That(Second?.resolvedStyle.translate.x ?? float.NaN, Is.EqualTo(116f * 0.4f).Within(4f));
        }

        [Test]
        public void Given_AChildWhoseWidthIsAVariants_When_ItIsReAddedDuringAPopLayoutExit_Then_ItHasThatWidth()
        {
            // Arrange
            using var dark = DarkScope();
            s_mode = AnimatePresenceMode.PopLayout;
            (s_staggerSec, s_className, s_poses) = (0f, "dark:w-[120px]", Poses("", "opacity-100", "opacity-0", Exit(TransitionType.Tween)));
            MountAtRest(Toggler);
            Remove();

            // Act
            ReAdd();

            // Assert
            Assert.That(Second.style.width.value.value, Is.EqualTo(120f));
        }

        // The panel runs its scheduler ahead of the style pass, as a repaint after a hierarchy change does. The swap is
        // not held back for a pose the child has yet to be styled at, since it goes on from what it shows.
        // GREEN_ON_BASE(characterization): the base already swaps at the first update. Have PlayEnterInternal's firstTickMs be
        // TickMs for a play from what is shown and this reddens: the child still stands at its old pose.
        [Test]
        public void Given_FramesShorterThanATick_When_ALabelChangesAheadOfASchedulerUpdate_Then_TheNextFrameShowsAValueInBetween()
        {
            // Arrange
            (s_staggerSec, s_transition, s_poses) = (0f, new StyleTransitionConfig { DurationSec = 0.1f, Easing = EasingMode.Linear },
                Poses("", "opacity-100", ""));
            s_poses["third"] = "opacity-0";
            MountAtRest(Toggler);
            Commit(() => s_setLabel.Invoke("third"));

            // Act
            UseFrameFakeClockHost.Ms += 4;
            EditorPanelTestHelpers.DriveSchedulerOnce(Panel);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.GreaterThan(0f).And.LessThan(1f));
        }

        public enum Play { Enter, LabelChange, Exit }

        // The child under a play that waits half a second, from a pose naming one class to one naming the other.
        private VisualElement Waiting(Play play, TransitionType type, string from, string to)
            => Waiting(play, Driven(type), from, to, Exit(type));

        private VisualElement Waiting(Play play, StyleTransitionConfig transition, string from, string to,
            StyleTransitionConfig exit = null)
        {
            s_transition = transition;
            (from, to) = ("opacity-0 " + from, "opacity-100 " + to);
            s_poses = play == Play.Exit ? Poses(from, from, to, exit ?? transition) : Poses(from, to, "");
            Mount(play == Play.LabelChange ? Labelled : Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            var element = Second;
            if (play == Play.LabelChange)
            {
                SetLabel("visible");
            }
            else if (play == Play.Exit)
            {
                Frame(2000);
                Frame(2000);
                Remove();
            }
            Frame(100);
            return element;
        }

        [Test]
        public void Given_APoseWithAKeyword_When_ThePlayToItWaits_Then_TheKeywordIsSet([Values] Play play,
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Act
            var element = Waiting(play, type, "", "absolute");

            // Assert
            Assert.That(element.resolvedStyle.position, Is.EqualTo(Position.Absolute));
        }

        // GREEN_ON_BASE(characterization): the base takes it off too. Have SetAtOnce take nothing off and this reddens.
        [Test]
        public void Given_APoseWithoutTheKeywordOfTheLast_When_ThePlayToItWaits_Then_TheKeywordIsGone(
            [Values(Play.Enter, Play.LabelChange)] Play play,
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Act
            var element = Waiting(play, type, "absolute", "");

            // Assert
            Assert.That(element.resolvedStyle.position, Is.EqualTo(Position.Relative));
        }

        [Test]
        public void Given_APoseWithAStackingOrder_When_ThePlayToItWaits_Then_TheOrderIsSet([Values] Play play,
            [Values(TransitionType.Tween, TransitionType.Spring)] TransitionType type)
        {
            // Act
            var element = Waiting(play, type, "", "z-10");

            // Assert
            Assert.That(element.ClassListContains("z-10"), Is.True);
        }

        private static StyleTransitionConfig s_other;

        // b behind the Motion it is in, or behind the one in it, whichever its transition or that one's names.
        [Component(Compiler = false)]
        private static VNode BehindAnother()
        {
            var fade = new Dictionary<string, MotionVariant> { ["hidden"] = "opacity-0", ["visible"] = "opacity-100" };
            return s_transition.When == TransitionWhen.AfterChildren
                ? V.Motion(name: "b", variants: s_poses, initial: "hidden", animate: "visible", transition: s_transition,
                    children: new VNode[] { V.Motion(name: "other", variants: fade, transition: s_other) })
                : V.Motion(name: "other", variants: fade, initial: "hidden", animate: "visible", transition: s_other,
                    children: new VNode[] { V.Motion(name: "b", variants: s_poses, transition: s_transition) });
        }

        public enum Runs { Tween, Spring, Bezier, OnAPlayback }

        // b, which waits half a second for another's play, and then as long again for its own delay, ms after they mount.
        private VisualElement Behind(TransitionWhen when, Runs runs, float repeat, params long[] frames)
            => Behind("absolute", when, runs, repeat, frames);

        private VisualElement Behind(string visible, TransitionWhen when, Runs runs, float repeat, params long[] frames)
        {
            (s_poses, s_other) = (Poses("opacity-0", "opacity-100 " + visible, ""), new StyleTransitionConfig
            {
                DurationSec = 0.5f, Easing = EasingMode.Linear, When = when, Repeat = repeat,
            });
            s_transition = new StyleTransitionConfig
            {
                Type = runs switch { Runs.Spring => TransitionType.Spring, Runs.Bezier => TransitionType.Bezier, _ => TransitionType.Tween },
                DurationSec = 1f, DelaySec = 0.5f, When = when,
            };
            if (runs == Runs.OnAPlayback) s_transition = s_transition.WithPlayback(new MotionPlayback());
            Mount(BehindAnother);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            foreach (var ms in frames) Frame(ms);
            return Second;
        }

        // GREEN_ON_BASE(characterization): the base has every class of a pose wait. Drop SetAtOnce's look at the wait and this
        // reddens: the keyword is set as the two mount.
        [Test]
        public void Given_APoseWithAKeyword_When_ThePlayToItIsBehindAnotherPlay_Then_TheKeywordIsNotSet(
            [Values(TransitionWhen.BeforeChildren, TransitionWhen.AfterChildren)] TransitionWhen when, [Values] Runs runs)
        {
            // Act
            var element = Behind(when, runs, repeat: 0f, 200, 100);

            // Assert
            Assert.That(element.resolvedStyle.position, Is.EqualTo(Position.Relative));
        }

        [Test]
        public void Given_APoseWithAKeyword_When_ThePlayItWaitedForHasEnded_Then_TheKeywordIsSetAheadOfTheDelay(
            [Values(TransitionWhen.BeforeChildren, TransitionWhen.AfterChildren)] TransitionWhen when, [Values] Runs runs)
        {
            // Act
            var element = Behind(when, runs, repeat: 0f, 200, 300, 200);

            // Assert — nothing where the delay is over.
            Assert.That(element.resolvedStyle.opacity == 0f ? element.resolvedStyle.position : (Position?)null,
                Is.EqualTo(Position.Absolute));
        }

        // GREEN_ON_BASE(characterization): the base has every class of a pose wait. Drop SetAtOnce's look at the wait and this
        // reddens: the keyword is set as the two mount.
        [Test]
        public void Given_APoseWithAKeyword_When_ThePlayItWaitsForNeverEnds_Then_TheKeywordIsNotSet([Values] Runs runs)
        {
            // Act
            var element = Behind(TransitionWhen.BeforeChildren, runs, float.PositiveInfinity, 900, 900, 900);

            // Assert
            Assert.That(element.resolvedStyle.position, Is.EqualTo(Position.Relative));
        }

        [Test]
        public void Given_AValueWithItsOwnDelay_When_ThePlayItWaitsForNeverEnds_Then_ThePlayDoesNotStart(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            s_poses = Poses("opacity-0", "opacity-100", "");
            s_other = new StyleTransitionConfig
            {
                DurationSec = 0.5f, When = TransitionWhen.BeforeChildren, Repeat = float.PositiveInfinity,
            };
            s_transition = new StyleTransitionConfig
            {
                Type = type, DurationSec = 0.5f, When = TransitionWhen.BeforeChildren,
                PropertyOverrides = new[] { new StylePropertyTransition("opacity", durationSec: 0.5f, delaySec: 0.1f) },
            };
            Mount(BehindAnother);
            ForcePanelUpdate(Panel);

            // Act
            Frame(900);
            Frame(900);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0f).Within(0.001f));
        }

        // b takes its label, behind the slide of a child that mounts with it.
        [Component(Compiler = false)]
        private static VNode BehindANewChild()
        {
            var (label, setLabel) = Hooks.UseState("hidden");
            s_setLabel = setLabel;
            var slide = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "translate-x-[calc(100%+16px)]", ["visible"] = "translate-x-0",
            };
            return V.Motion(name: "b", variants: s_poses, initial: "hidden", animate: label, transition: s_transition,
                children: label == "hidden" ? Array.Empty<VNode>() : new VNode[]
                {
                    V.Motion(name: "new", className: "w-[100px]", variants: slide,
                        transition: new StyleTransitionConfig
                        {
                            Type = TransitionType.Bezier, DurationSec = 0.5f, BezierX2 = 1f, BezierY2 = 1f,
                        }),
                });
        }

        private float OpacityBehindANewChild(params long[] frames)
        {
            s_poses = Poses("opacity-0", "opacity-100", "");
            s_transition = new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, When = TransitionWhen.AfterChildren,
            };
            MountAtRest(BehindANewChild);
            SetLabel("visible");
            foreach (var ms in frames) Frame(ms);
            return Second.resolvedStyle.opacity;
        }

        // GREEN_ON_BASE(characterization): the base waits for no slide. Have OrchestrationSec's conversion to float measure and
        // this reddens: the parent is styled at its new pose ahead of its play, and fades from there.
        [Test]
        public void Given_AParentBehindAChildThatMountsWithItsLabel_When_ItTakesTheLabel_Then_ItIsNotShownAtItsNewPose()
        {
            // Act
            var opacity = OpacityBehindANewChild(FrameMs);

            // Assert
            Assert.That(opacity, Is.EqualTo(0f).Within(0.05f));
        }

        [Test]
        public void Given_AParentBehindAChildThatMountsWithItsLabel_When_TheChildsSlideHasEnded_Then_TheParentStarts()
        {
            // Act
            var opacity = OpacityBehindANewChild(300, 200, 500);

            // Assert
            Assert.That(opacity, Is.EqualTo(0.5f).Within(0.05f));
        }

        // The child, ms into a play from a distance in pixels to a share of a size that doubles as the play starts.
        private VisualElement Resized(Play play, TransitionType type, string own, string from, string to, Action<VisualElement> resize)
        {
            (s_staggerSec, s_className, s_transition) = (0f, own, Exit(type));
            s_poses = play == Play.Exit ? Poses(from, from, to, Exit(type)) : Poses(play == Play.Enter ? from : "", play == Play.Enter ? to : from, "");
            s_poses["third"] = to;
            s_shownFirst = play != Play.Enter;
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            if (play == Play.Enter) Commit(() => s_setShown.Invoke(true));
            else if (play == Play.LabelChange) Commit(() => s_setLabel.Invoke("third"));
            else Commit(() => s_setShown.Invoke(false));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            resize(Second);
            Frame(500 - FrameMs);
            return Second;
        }

        [Test]
        public void Given_ASlideFromPixelsToAShareOfTheChild_When_TheChildGrowsUnderIt_Then_ItGoesOnToWhereItWasHeading(
            [Values] Play play)
        {
            // Act
            var element = Resized(play, TransitionType.Bezier, "w-[100px]", "translate-x-[20px]", "translate-x-1/2",
                static child => child.style.width = 200f);

            // Assert
            Assert.That(element.resolvedStyle.translate.x, Is.EqualTo(35f).Within(1.5f));
        }

        [Test]
        public void Given_AWidthFromPixelsToAShareOfTheParent_When_TheParentGrowsUnderIt_Then_ItGoesOnToWhereItWasHeading(
            [Values(Play.Enter, Play.LabelChange)] Play play)
        {
            // Arrange
            AttachSheet("#app-room { width: 100px; }");

            // Act
            var element = Resized(play, TransitionType.Bezier, null, "w-[20px]", "w-1/2", static child => child.parent.style.width = 200f);

            // Assert
            Assert.That(element.resolvedStyle.width, Is.EqualTo(35f).Within(1.5f));
        }

        private static float Turned(VisualElement element) => element.resolvedStyle.rotate.angle.ToDegrees();

        [Test]
        public void Given_AClassOfTheHiddenPoseAndOfTheChildsOwn_When_TheEnterHasRun_Then_ItStillApplies(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType enter,
            [Values(Painted.Skew, Painted.Shadow)] Painted layer)
        {
            // Arrange
            s_transition = Driven(enter);
            (s_className, _) = Travel(layer);
            s_poses = Poses("opacity-0 " + s_className, "opacity-100", "");

            // Act
            MountAtRest(Toggler);

            // Assert
            Assert.That(Shows(Second, layer), Is.EqualTo(layer == Painted.Skew ? 20f : 40f).Within(0.01f));
        }

        [Test]
        public void Given_ARotationOfTheHiddenPoseAndOfTheChildsOwn_When_TheEnterHasRun_Then_TheChildIsStillTurned(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType enter)
        {
            // Arrange
            s_transition = Driven(enter);
            s_className = "rotate-6";
            s_poses = Poses("opacity-0 rotate-6", "opacity-100", "");

            // Act
            MountAtRest(Toggler);

            // Assert
            Assert.That(Turned(Second), Is.EqualTo(6f).Within(0.01f));
        }

        // GREEN_ON_BASE(characterization): the base takes every class of the hidden pose off. Have the scheduler's Writes
        // answer false and this reddens: the child stays at 12 degrees, whose rule comes later in the sheet.
        [Test]
        public void Given_AHiddenClassOfTheChildsOwnThatTheVisiblePoseOverrides_When_TheEnterHasRun_Then_ThePoseWins(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType enter)
        {
            // Arrange
            s_transition = Driven(enter);
            s_className = "rotate-12";
            s_poses = Poses("rotate-12", "rotate-6", "");

            // Act
            MountAtRest(Toggler);

            // Assert
            Assert.That(Turned(Second), Is.EqualTo(6f).Within(0.01f));
        }

        // The child at rest at a pose that turns it back from its own class's angle, which its hidden pose names too, and
        // then on its way to one that leaves the angle to that class.
        private void Unturned(StyleTransitionConfig transition)
        {
            (s_staggerSec, s_className, s_poses) = (0f, "rotate-12", Poses("rotate-12", "rotate-0", ""));
            s_poses["third"] = new MotionVariant("opacity-50", transition);
            MountAtRest(Toggler);
            if (Turned(Second) != 0f) Assert.Fail("The visible pose does not turn the child back.");
            SetLabel("third");
        }

        [Test]
        public void Given_AnOwnClassAPoseOverrode_When_ALabelLeavesItsValueAlone_Then_ItAppliesAgain(
            [Values(0f, 1f)] float durationSec,
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Act
            Unturned(new StyleTransitionConfig { Type = type, DurationSec = durationSec });
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(Turned(Second), Is.EqualTo(12f).Within(0.01f));
        }

        [Test]
        public void Given_AnOwnClassAPoseOverrode_When_ALabelLeavesItsValueAlone_Then_TheChildTurnsToIt(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type)
        {
            // Act
            Unturned(Exit(type));
            Frame(500);

            // Assert
            Assert.That(Turned(Second), Is.EqualTo(6f).Within(1f));
        }

        // The child, part of the way through the delay of a play away from a pose that overrides its own class.
        private VisualElement InTheDelay(string own, string visible, TransitionType type)
        {
            (s_staggerSec, s_className, s_poses) = (0f, own, Poses(own, visible, ""));
            s_poses["third"] = new MotionVariant("opacity-50 absolute", Exit(type, delaySec: 0.5f));
            MountAtRest(Toggler);
            SetLabel("third");
            Frame(200);
            return Second;
        }

        [Test]
        public void Given_AKeywordOfTheChildsOwnThatAPoseOverrode_When_APlayAwayFromThatPoseWaits_Then_TheKeywordIsBack(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Act
            var element = InTheDelay("justify-end", "justify-start", type);

            // Assert
            Assert.That(element.resolvedStyle.justifyContent, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_AnOwnClassInPlace_When_APlayToAPoseThatOverridesItSetsAKeywordInItsDelay_Then_TheClassStillApplies()
        {
            // Arrange
            (s_staggerSec, s_className, s_poses) = (0f, "w-[100px] origin-right", Poses("origin-right", "", ""));
            s_poses["visible"] = new MotionVariant("origin-left absolute", Exit(TransitionType.Spring, delaySec: 0.5f));
            s_poses["third"] = new MotionVariant("opacity-50", Exit(TransitionType.Spring));
            MountAtRest(Toggler);
            SetLabel("third");
            Frame(2000);
            Frame(2000);

            // Act
            SetLabel("visible");
            Frame(200);

            // Assert
            Assert.That(Second.resolvedStyle.transformOrigin.x, Is.EqualTo(100f).Within(0.01f));
        }

        public enum Theme { Comes, Goes }

        // border-2 is a width until a sheet declares the colour 2.
        private static string Border(VisualElement element)
            => element.resolvedStyle.borderLeftWidth + (Redness(element) > 0.9f ? " red" : Redness(element) < 0.1f ? " plain" : " between");

        private static float Redness(VisualElement element)
            => element.resolvedStyle.borderLeftColor.r - element.resolvedStyle.borderLeftColor.g;

        private static string BorderUnder(Theme change) => change == Theme.Comes ? "0 red" : "2 plain";

        // The child under a play from one pose to another whose theme changes ms into it, half a second of which is its delay.
        private VisualElement Rethemed(Play play, TransitionType type, Theme change, string from, string to, long ms)
            => Rethemed(change, () => Waiting(play, Exit(type), from, to), ms);

        private VisualElement Rethemed(Theme change, Func<VisualElement> waiting, long ms, string token = "2",
            string rules = "")
        {
            AttachSheet(":root { --color-" + token + ": #ff0000; }" + rules);
            if (change == Theme.Comes) Panel.visualTree.styleSheets.Remove(_applicationSheet);
            var element = waiting();
            if (ms > 100) Frame(ms - 100);
            if (change == Theme.Comes) Panel.visualTree.styleSheets.Add(_applicationSheet);
            else Panel.visualTree.styleSheets.Remove(_applicationSheet);
            ForcePanelUpdate(Panel);
            Frame(110);
            Frame(FrameMs);
            return element;
        }

        [Test]
        public void Given_APoseWithAThemedClass_When_TheThemeChangesWhileAPlayFromItWaits_Then_TheChildShowsTheNewMeaning(
            [Values] Play play, [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values] Theme change)
        {
            // Act
            var element = Rethemed(play, type, change, "border-2", "", 100);

            // Assert
            Assert.That(Border(element), Is.EqualTo(BorderUnder(change)));
        }

        [Test]
        public void Given_APresetWithAThemedClass_When_TheThemeChangesWhileItsEnterWaits_Then_TheChildShowsTheNewMeaning(
            [Values] Theme change)
        {
            // Arrange
            s_transition = new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, EnterFromClass = "opacity-0 border-2", EnterToClass = "opacity-100",
            };

            // Act
            var element = Rethemed(change, () =>
            {
                Mount(Toggler);
                ForcePanelUpdate(Panel);
                Frame(100);
                return Second;
            }, 100);

            // Assert
            Assert.That(Border(element), Is.EqualTo(BorderUnder(change)));
        }

        [Test]
        public void Given_AWaitingPoseWithAThemedClass_When_TheSheetTransitionsAnotherValueToo_Then_TheChildShowsTheNewMeaning(
            [Values] Play play, [Values] Theme change)
        {
            // Arrange
            s_className = "app-tinted";

            // Act
            var element = Rethemed(change, () => Waiting(play, Exit(TransitionType.Tween), "border-2", ""), 100,
                rules: " .app-tinted { background-color: #0000ff; }");

            // Assert
            Assert.That(Border(element), Is.EqualTo(BorderUnder(change)));
        }

        public enum Interrupting { Exit, Label }

        // GREEN_ON_BASE(characterization): the base leaves a waiting play as it is. Have ShowAtOnce end the transition of every
        // longhand, those the interrupted play still has included, and the Tween rows redden: the value is let go.
        [Test]
        public void Given_AWaitHoldingAnInterruptedPlay_When_TheThemeChangesNoClassOfIt_Then_TheValueIsStillHeld(
            [Values] Interrupting by, [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var waits = new MotionVariant("opacity-0", Exit(type, delaySec: 0.5f));
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0", "opacity-100", "", Exit(type)));
            (s_poses["gone"], s_poses["third"]) = (waits, waits);

            // Act
            var element = Rethemed(Theme.Comes, () =>
            {
                Mount(Toggler);
                ForcePanelUpdate(Panel);
                Frame(FrameMs);
                Frame(500);
                var child = Second;
                if (by == Interrupting.Exit) Remove();
                else SetLabel("third");
                return child;
            }, 100);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.5f).Within(0.1f));
        }

        // As CSS transitions a value whose rule changes: from the one shown.
        // GREEN_ON_BASE(characterization): the base's class takes its new meaning on the element's transitions. Have ShowAtOnce
        // go on where the play shows its to-pose and this reddens: the colour is gone at once.
        [Test]
        public void Given_ATweenOnItsWayToAColour_When_TheThemeTakesTheColourAway_Then_ItGoesBackOnItsTransition()
        {
            // Arrange
            var element = Rethemed(Theme.Goes, () =>
            {
                var child = Waiting(Play.LabelChange, Exit(TransitionType.Tween), "", "bg-2");
                PassSlot(500);
                return child;
            }, 100);
            var before = element.resolvedStyle.backgroundColor.a;

            // Act
            Frame(200);

            // Assert
            Assert.That(element.resolvedStyle.backgroundColor.a, Is.GreaterThan(0.05f).And.LessThan(before));
        }

        // GREEN_ON_BASE(characterization): the base brings the element to its label's pose as the play ends. Drop the
        // rewrite and the AddClasses of FollowTheme and this reddens: the class is never written as what it means now.
        [Test]
        public void Given_APoseWithAThemedClass_When_TheThemeChangesOnTheWayToIt_Then_TheChildRestsAtTheClasssNewMeaning(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type, [Values] Theme change)
        {
            // Arrange
            var element = Rethemed(Play.LabelChange, type, change, "", "border-2", 800);

            // Act
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(Border(element), Is.EqualTo(BorderUnder(change)));
        }

        // GREEN_ON_BASE(characterization): the base takes the pose off as it was put on. Have TakeOff take nothing off
        // and this reddens: the class stays with the meaning it has now.
        [Test]
        public void Given_APoseWithAThemedClass_When_TheThemeGoesWhileAPlayFromItWaits_Then_NeitherMeaningIsLeft(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var element = Rethemed(Play.LabelChange, type, Theme.Goes, "border-2", "", 100);

            // Act
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(Border(element), Is.EqualTo("0 plain"));
        }

        // A cancelled play holds what it moved at the start, over the classes of the pose it was to.
        // GREEN_ON_BASE(characterization): the base has the element's own classes follow. Drop the rewrite and the AddClasses of
        // FollowTheme and this reddens: the class is never written as what it means now.
        [Test]
        public void Given_APlayHeldWhereItStarted_When_TheThemeChanges_Then_ItsClassTakesTheNewMeaning(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type, [Values] Theme change)
        {
            // Act
            var element = Rethemed(change, () =>
            {
                var playback = new MotionPlayback();
                var child = Waiting(Play.LabelChange, Exit(type).WithPlayback(playback), "", "border-2");
                Frame(600);
                playback.CancelPlays();
                return child;
            }, 100);

            // Assert
            Assert.That(Border(element), Is.EqualTo(BorderUnder(change)));
        }

        // text-center is a keyword, which a play sets ahead of its delay, until a sheet declares the colour center.
        [Test]
        public void Given_AKeywordSetAheadOfTheDelay_When_TheThemeChanges_Then_ItIsSetWhereItStandsForOne(
            [Values] Play play, [Values] Theme change)
        {
            // Act
            var element = Rethemed(change, () => Waiting(play, Exit(TransitionType.Tween), "", "text-center"), 100, "center");

            // Assert
            Assert.That(element.resolvedStyle.unityTextAlign,
                Is.EqualTo(change == Theme.Comes ? UnityEngine.TextAnchor.UpperLeft : UnityEngine.TextAnchor.MiddleCenter));
        }

        // GREEN_ON_BASE(characterization): the base brings no pose to a changed theme. Drop PoseShown's look at AtOnceWaits
        // and this reddens: the alignment is set while the play waits.
        [Test]
        public void Given_APoseWithAColourBehindAnotherPlay_When_TheThemeMakesItAKeyword_Then_TheKeywordIsNotSet([Values] Runs runs)
        {
            // Act
            var element = Rethemed(Theme.Goes,
                () => Behind("text-center", TransitionWhen.BeforeChildren, runs, 0f, 100), 100, "center");

            // Assert
            Assert.That(element.resolvedStyle.unityTextAlign, Is.EqualTo(UnityEngine.TextAnchor.UpperLeft));
        }

        // A driver goes on to a colour it was already moving to.
        [Test]
        public void Given_AnExitPoseWithAThemedClass_When_TheThemeChangesOnTheWayToIt_Then_TheChildLeavesInTheNewColour(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values] Theme change, [Values(100, 800)] int ms)
        {
            // Arrange
            var element = Rethemed(Play.Exit, type, change, "", "border-2", ms);

            // Act
            Frame(1350 - ms);

            // Assert
            Assert.That(Redness(element),
                change == Theme.Comes || type != TransitionType.Tween ? Is.GreaterThan(0.3f) : Is.LessThan(0.3f));
        }

        public enum Mover { Tween, RepeatingTween, Spring, Bezier }

        private static StyleTransitionConfig On(Mover mover, params StylePropertyTransition[] overrides)
        {
            var type = mover == Mover.RepeatingTween ? TransitionType.Tween : Enum.Parse<TransitionType>(mover.ToString());
            return new StyleTransitionConfig
            {
                Type = type, DurationSec = 1f, Bounce = 0f, Easing = EasingMode.Linear, BezierX1 = 0f, BezierY1 = 0f,
                BezierX2 = 1f, BezierY2 = 1f, Repeat = mover == Mover.RepeatingTween ? 1f : 0f,
                PropertyOverrides = overrides.Length > 0 ? overrides : null,
            };
        }

        // "gone" for an element out of the tree, without a box or unseen.
        private static string Seen(VisualElement element)
            => element.panel != null && element.resolvedStyle.display == DisplayStyle.Flex
                && element.resolvedStyle.visibility == Visibility.Visible ? "shown" : "gone";

        // Whether the child is part way in its opacity, or at the end of the play.
        private static string Reach(VisualElement element)
            => element.resolvedStyle.opacity is > 0.02f and < 0.98f ? " part way" : " at an end";

        // The child under a play that takes it away, once its wait is over.
        private VisualElement TakenAway(Play play, Mover mover, string by, params StylePropertyTransition[] overrides)
        {
            AttachSheet(".app-gone { display: none; } .app-unseen { visibility: hidden; }");
            var transition = On(mover, overrides);
            var element = Waiting(play, transition, "", by, transition);
            Frame(400);
            Frame(2 * FrameMs);
            return element;
        }

        [Test]
        public void Given_APoseThatTakesTheChildAway_When_ThePlayToItRuns_Then_TheChildGoesAtItsEnd([Values] Play play,
            [Values] Mover mover, [Values("hidden", "invisible", "app-gone", "app-unseen")] string by)
        {
            // Arrange
            var element = TakenAway(play, mover, by);

            // Act
            Frame(300);
            var midway = Seen(element) + Reach(element);
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(midway + ", " + Seen(element), Is.EqualTo("shown part way, gone"));
        }

        [Test]
        public void Given_ADurationOfItsOwnForTheBox_When_ThePlayToAPoseWithoutOneRuns_Then_TheChildGoesAtThatTime(
            [Values] Play play, [Values(Mover.Tween, Mover.Bezier)] Mover mover)
        {
            // Arrange
            var element = TakenAway(play, mover, "hidden",
                new StylePropertyTransition("display", durationSec: 0.4f, easing: EasingMode.Linear),
                new StylePropertyTransition("opacity", durationSec: 1f, easing: EasingMode.Linear));

            // Act
            Frame(200);
            var before = Seen(element) + Reach(element);
            Frame(400);

            // Assert
            Assert.That(before + ", " + Seen(element) + Reach(element), Is.EqualTo("shown part way, gone part way"));
        }

        [Test]
        public void Given_APlayThatIsTakingTheChildAway_When_AnotherLabelWaitsItsDelay_Then_TheChildIsStillShown(
            [Values] Mover mover, [Values("hidden", "invisible")] string by, [Values("", "hidden")] string next)
        {
            // Arrange
            var element = TakenAway(Play.LabelChange, mover, by);
            s_poses["third"] = "opacity-50 " + next;
            Frame(300);

            // Act
            SetLabel("third");
            Frame(200);

            // Assert
            Assert.That(Seen(element), Is.EqualTo("shown"));
        }

        [Test]
        public void Given_APlayThatIsTakingTheChildAway_When_AnExitThatDoesSoTooInterruptsIt_Then_TheChildIsShownUntilThatEnds(
            [Values] Mover mover, [Values("hidden", "invisible")] string by)
        {
            // Arrange
            var element = TakenAway(Play.Enter, mover, by);
            s_poses["gone"] = new MotionVariant("opacity-50 " + by, On(mover));
            Frame(300);

            // Act — past the end of the enter, within the exit.
            Remove();
            Frame(1000);
            var before = Seen(element);
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(before + ", " + Seen(element), Is.EqualTo("shown, gone"));
        }

        [Test]
        public void Given_APlayThatIsTakingTheChildAway_When_ASuspenseHidesTheChild_Then_ItIsHidden([Values] Mover mover)
        {
            // Arrange
            var element = TakenAway(Play.Enter, mover, "hidden");
            Frame(300);
            var midway = Seen(element);

            // Act
            SuspenseHiddenElements.Hide(element);
            Frame(FrameMs);

            // Assert
            Assert.That(midway + ", " + Seen(element), Is.EqualTo("shown, gone"));
        }

        [Component(Compiler = false)]
        private static VNode GappedRow()
            => V.Div(className: "flex gap-4", children: new VNode[]
            {
                V.Motion(name: "b", variants: s_poses, initial: "hidden", animate: "visible", transition: s_transition),
                V.Div(name: "after"),
            });

        [Test]
        public void Given_AGappedRow_When_ItsFirstItemIsOnTheWayToNoBox_Then_TheGapGoesWithTheItem([Values] Mover mover)
        {
            // Arrange
            (s_transition, s_poses) = (On(mover), Poses("opacity-0 w-10 h-10", "opacity-100 w-10 h-10 hidden", ""));
            Mount(GappedRow);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(2 * FrameMs);
            var after = _window.rootVisualElement.Q("after");

            // Act
            Frame(400);
            var midway = after.resolvedStyle.marginLeft;
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(midway + " then " + after.resolvedStyle.marginLeft, Is.EqualTo("16 then 0"));
        }

        // A play of no duration whose opacity waits the slot the play is handed, or an entry's own delay in its place.
        private static StyleTransitionConfig NoDuration(TransitionType type, bool byEntry)
            => new()
            {
                Type = type, DurationSec = 0f,
                PropertyOverrides = byEntry
                    ? new[] { new StylePropertyTransition("opacity", durationSec: 0f, easing: EasingMode.Linear, delaySec: 0.7f) }
                    : null,
            };

        [Test]
        public void Given_APlayOfNoDuration_When_ItsDelayRuns_Then_TheChildHoldsItsPoseAndLandsAsItEnds(
            [Values] Play play, [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type, [Values] bool byEntry)
        {
            // Arrange — an exiting child that has left the tree has landed.
            var element = Waiting(play, NoDuration(type, byEntry), "", "");
            float Reached() => element.panel == null ? 1f : element.resolvedStyle.opacity;

            // Act
            Frame(300);
            var before = Reached();
            Frame(400);
            Frame(2 * FrameMs);

            // Assert
            Assert.That(before + " then " + Reached(), Is.EqualTo("0 then 1"));
        }

        [Test]
        public void Given_AMountEnterOfNoDurationWhoseWidthIsWrittenInline_When_ItsSlotRuns_Then_TheWidthLandsAsItEnds(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            (s_transition, s_poses) = (NoDuration(type, byEntry: false), Poses("w-[20px]", "w-[120px]", ""));
            Mount(Entering);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);

            // Act
            Frame(300);
            var before = Second.resolvedStyle.width;
            Frame(400);
            Frame(2 * FrameMs);

            // Assert
            Assert.That(before + " then " + Second.resolvedStyle.width, Is.EqualTo("20 then 120"));
        }

        private static StyleTransitionConfig Passing(TransitionType type, TransitionRepeatType repeats, float repeat)
            => new() { Type = type, DurationSec = 0f, Repeat = repeat, RepeatType = repeats, RepeatDelaySec = 0.5f };

        // As in motion.dev, whose pass of no duration shows its target, a mirrored one the start.
        [Test]
        public void Given_APlayOfNoDurationThatWaitsBetweenPasses_When_ItsPassesRun_Then_EachLandsAsItStarts(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type,
            [Values("Loop|3|1 1", "Reverse|3|1 1", "Reverse|4|1 1", "Mirror|3|0 1")] string passes)
        {
            // Arrange
            var parts = passes.Split('|');
            var repeats = Enum.Parse<TransitionRepeatType>(parts[0]);
            (s_staggerSec, s_poses) = (0f, Poses("", "opacity-0", "opacity-100", Passing(type, repeats, float.Parse(parts[1]))));
            MountAtRest(Toggler);
            var element = Second;
            Remove();
            Frame(FrameMs);

            // Act
            Frame(700);
            var second = Reached(element);
            Frame(400);

            // Assert
            Assert.That(second + " " + Reached(element), Is.EqualTo(parts[2]));
        }

        private static string Reached(VisualElement element)
            => element.panel == null ? "unmounted" : element.resolvedStyle.opacity.ToString("0.#");

        // The child, ms into an exit from a pose of rest to one that names gone and its opacity.
        private VisualElement Leaving(TransitionType type, string rest, string gone, long ms)
        {
            AttachSheet(".app-wide { width: 80px; min-height: 30px; background-color: #ff0000; }");
            (s_staggerSec, s_poses) = (0f, Poses("", "opacity-100 " + rest, "opacity-0 " + gone, Exit(type)));
            MountAtRest(Toggler);
            var element = Second;
            Remove();
            Frame(ms);
            return element;
        }

        private static string Shown(VisualElement element, string value)
        {
            var style = element.resolvedStyle;
            return element.panel == null ? "unmounted" : value switch
            {
                "width" => style.width.ToString("0.#"),
                "colour" => UnityEngine.ColorUtility.ToHtmlStringRGBA(style.backgroundColor),
                "position" => style.position.ToString(),
                "x" => style.translate.x.ToString("0.#"),
                "scale y" => style.scale.value.y.ToString("0.##"),
                "padding" => style.paddingRight + " " + style.paddingTop,
                "minimum" => style.minHeight.value.ToString("0.#"),
                "picking" => element.pickingMode.ToString(),
                "blur" => string.Join(",", style.filter.Select(function => function.type.ToString())),
                _ => throw new ArgumentOutOfRangeException(value),
            };
        }

        [Test]
        public void Given_ARestingPoseWithAValueTheExitPoseOmits_When_TheExitRuns_Then_TheValueStays(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values("w-[80px]||width|80", "w-20||width|80", "app-wide||width|80", "bg-[#ff0000]||colour|FF0000FF",
                "absolute||position|Absolute", "translate-x-[40px]|translate-y-[40px]|x|40", "scale-50|scale-x-0|scale y|0.5",
                "p-4|pl-0|padding|16 16", "p-[16px]|pl-0|padding|16 16", "blur-sm||blur|Blur",
                "app-wide|w-0|minimum|30", "app-wide|w-0|colour|FF0000FF", "app-wide|bg-[#0000ff]|width|80", "app-wide|bg-primary|width|80",
                "!p-4|pl-0|padding|16 16", "pointer-events-none|ring-2|picking|Ignore")] string omitted)
        {
            // Arrange
            var parts = omitted.Split('|');

            // Act
            var element = Leaving(type, parts[0], parts[1], 500);

            // Assert
            Assert.That(Shown(element, parts[2]), Is.EqualTo(parts[3]));
        }

        // GREEN_ON_BASE(characterization): the base takes the whole resting pose off. Have StyleTransitionHold.Moved.GivingWay
        // answer no class and the w-20 to w-0 rows of the drivers redden: the width stays.
        [Test]
        public void Given_ARestingPoseWithAValueTheExitPoseNames_When_TheExitRuns_Then_TheValueLeaves(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values("w-[80px]|w-0", "w-20|w-0", "w-20|w-[0px]", "app-wide|w-0", "w-[80px] w-20|w-0")] string named)
        {
            // Arrange
            var parts = named.Split('|');

            // Act
            var element = Leaving(type, parts[0], parts[1], 950);

            // Assert
            Assert.That(element.resolvedStyle.width, Is.LessThan(20f));
        }

        // GREEN_ON_BASE(characterization): the base already moves the one it names. Reading it once it is off the panel reddens it.
        [Test]
        public void Given_ARestingPoseWithSeveralValuesOfAClass_When_TheExitNamesOne_Then_ThatOneLeaves(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values("app-wide|w-0|width", "app-wide|bg-white|green", "app-wide|bg-primary|red", "!p-4|pl-0|left")] string named)
        {
            // Arrange
            var parts = named.Split('|');

            // Act
            var element = Leaving(type, parts[0], parts[1], 500);

            // Assert — the part of its way it has left.
            Assert.That(element.panel == null ? float.PositiveInfinity : parts[2] switch
            {
                "width" => element.resolvedStyle.width / 80f,
                "red" => element.resolvedStyle.backgroundColor.r,
                "green" => 1f - element.resolvedStyle.backgroundColor.g,
                _ => element.resolvedStyle.paddingLeft / 16f,
            }, Is.LessThan(0.75f));
        }

        // GREEN_ON_BASE(characterization): the base takes the whole resting pose off. Have
        // StyleTransitionHold.Moved.Outranking answer exit as it is and this reddens: the resting token goes on outranking
        // the exit's.
        [Test]
        public void Given_ARestingPoseWithAnImportantGateToken_When_TheExitNamesItsFamily_Then_TheExitsApplies()
        {
            // Act
            var element = Leaving(TransitionType.Tween, "!pointer-events-none", "pointer-events-auto", 500);

            // Assert
            Assert.That(Shown(element, "picking"), Is.EqualTo("Position"));
        }

        // As in motion.dev, where an exit that animates nothing is over as it starts.
        [Test]
        public void Given_AnExitPoseThatNamesNothing_When_TheChildIsRemoved_Then_ItLeavesAtOnce(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            (s_staggerSec, s_poses) = (0f, Poses("", "opacity-100 w-[80px]", "", Exit(type)));
            MountAtRest(Toggler);

            // Act
            Remove();
            Frame(FrameMs);

            // Assert
            Assert.That(Second, Is.Null);
        }

        // As in motion.dev, which animates no value already where its target is.
        [Test]
        public void Given_AnExitPoseTheChildRestsAt_When_TheChildIsRemoved_Then_ItLeavesAtOnce(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values("opacity-100", "opacity-100 translate-x-[16px]")] string gone)
        {
            // Arrange
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0", "opacity-100 translate-x-4", gone, Exit(type)));
            MountAtRest(Toggler);

            // Act
            Remove();
            Frame(FrameMs);

            // Assert
            Assert.That(Second, Is.Null);
        }

        // As above, beside a value the exit leaves alone that is important.
        [Test]
        public void Given_AnImportantValueTheExitPoseOmits_When_AChildRestingAtTheRestIsRemoved_Then_ItLeavesAtOnce(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values("opacity-100", "opacity-100 p-4")] string gone)
        {
            // Arrange
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0", "opacity-100 !p-4", gone, Exit(type)));
            MountAtRest(Toggler);

            // Act
            Remove();
            Frame(FrameMs);

            // Assert
            Assert.That(Second, Is.Null);
        }

        public enum Undriven { Blur, BlurByAnEntry, Backdrop, LetterSpacing, GrowByItsShorthand }

        // The part of its way to the pose both the enter and the exit name.
        private float WayOf(VisualElement element, Undriven value)
            => value switch
            {
                Undriven.Backdrop => 1f - _mounted.Root.Reconciler.Context.Host.Paint.BackdropBindings[element].Layer.Shown()[0].A,
                Undriven.LetterSpacing => element.resolvedStyle.letterSpacing / 10f,
                Undriven.GrowByItsShorthand => element.resolvedStyle.flexGrow,
                _ => Blur(element) / 8f,
            };

        private (string Before, string After) EndsOf(Undriven value)
        {
            AttachSheet(".app-tight { letter-spacing: 0px; } .app-tracked { letter-spacing: 10px; }");
            return value switch
            {
                Undriven.Backdrop => ("backdrop-brightness-100", "backdrop-brightness-0"),
                Undriven.LetterSpacing => ("app-tight", "app-tracked"),
                Undriven.GrowByItsShorthand => ("grow-0", "grow"),
                _ => ("blur-[0px]", "blur-[8px]"),
            };
        }

        [Test]
        public void Given_APoseWithAValueNoDriverReads_When_ASpringOrABezierPlaysToIt_Then_TheValueKeepsUpWithTheOpacity(
            [Values] Play play, [Values(TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values(Undriven.Blur, Undriven.Backdrop, Undriven.LetterSpacing)] Undriven value)
        {
            // Arrange
            var (before, after) = EndsOf(value);
            var element = Waiting(play, type, before, after);

            // Act — the slot ends in a long frame, which a value timed from the frame before would be ahead by.
            Frame(480);
            Frame(type == TransitionType.Spring ? 120 : 500);

            // Assert — NaN where the opacity is not part way.
            Assert.That(WayOf(element, value) - PartWay(element.resolvedStyle.opacity), Is.EqualTo(0f).Within(0.05f));
        }

        private static StateUpdater<bool> s_setHidden;

        [Component(Compiler = false)]
        private static VNode HidingBlur()
        {
            var (hidden, setHidden) = Hooks.UseState(false);
            s_setHidden = setHidden;
            var linear = new StyleTransitionConfig
            {
                Type = TransitionType.Bezier, DurationSec = 1f, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
            };
            return V.Activity(hidden ? ActivityMode.Hidden : ActivityMode.Visible, new VNode[]
            {
                V.Motion(variants: new Dictionary<string, MotionVariant> { ["hidden"] = "", ["visible"] = "" },
                    initial: "hidden", animate: "visible", transition: linear, children: new VNode[]
                    {
                        V.Motion(name: "b", transition: linear, variants: new Dictionary<string, MotionVariant>
                        {
                            ["hidden"] = "opacity-0 blur-[0px]", ["visible"] = "opacity-100 blur-[8px]",
                        }),
                    }),
            });
        }

        private void Hide(bool hidden)
        {
            Commit(() => s_setHidden.Invoke(hidden));
            ForcePanelUpdate(Panel);
        }

        private void Run(int ms)
        {
            for (var at = 0; at < ms; at += 4) Frame(4);
        }

        [Test]
        public void Given_ABlurPartWay_When_AnActivityHidesAndShowsIt_Then_ItGoesOnFromWhereItStopped()
        {
            // Arrange
            Mount(HidingBlur);
            ForcePanelUpdate(Panel);
            Run(500);
            Hide(true);
            Run(2000);

            // Act
            Hide(false);
            Run(200);

            // Assert
            Assert.That(Blur(Second) / 8f, Is.EqualTo(0.6f).Within(0.05f));
        }

        [Test]
        public void Given_AParentWhosePoseMovesOnlyAFilter_When_ItsChildrenWaitForIt_Then_TheyStartOnceItHasPlayed(
            [Values(TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            s_parentThird = "blur-[8px]";
            s_parentTransition = new StyleTransitionConfig
            {
                Type = type, DurationSec = 1f, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
                When = TransitionWhen.BeforeChildren,
            };
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "opacity-0", ["visible"] = "opacity-0", ["third"] = "opacity-100",
            };
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);

            // Act
            SetLabel("third");
            Frame(FrameMs);
            Frame(300);

            // Assert — NaN where the parent has not begun.
            var parent = _window.rootVisualElement.Q("app-parent");
            Assert.That(Blur(parent) > 0.5f ? Second.resolvedStyle.opacity : float.NaN, Is.EqualTo(0f));
        }

        // Exit's transition, run twice, the second time back.
        private static StyleTransitionConfig Returning(TransitionType type)
            => new()
            {
                Type = type, DurationSec = 1f, Easing = EasingMode.Linear, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
                Repeat = 1f, RepeatType = TransitionRepeatType.Mirror,
            };

        // The second child, a frame into its enter between two poses that name a value and its opacity.
        private VisualElement EnteringBetween((string Before, string After) ends, StyleTransitionConfig transition,
            MotionClock clock = null)
        {
            (s_staggerSec, s_transition) = (0f, transition);
            s_poses = Poses("opacity-0 " + ends.Before, "opacity-100 " + ends.After, "");
            Mount(Toggler, clock);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            return Second;
        }

        [Test]
        public void Given_APoseWithAValueNoDriverReads_When_ARepeatingPlayIsOnItsWayBack_Then_TheValueIsWhereTheOpacityIs(
            [Values] TransitionType type,
            [Values(Undriven.Blur, Undriven.Backdrop, Undriven.LetterSpacing, Undriven.GrowByItsShorthand)] Undriven value)
        {
            // Arrange
            var element = EnteringBetween(EndsOf(value), Returning(type));

            // Act
            var (arrived, reached) = (false, float.NaN);
            for (var i = 0; i < 150 && float.IsNaN(reached); i++)
            {
                Frame(20);
                arrived |= element.resolvedStyle.opacity > 0.97f;
                if (arrived) reached = PartWay(element.resolvedStyle.opacity);
            }

            // Assert — NaN where the opacity never came back part way.
            Assert.That(WayOf(element, value) - reached, Is.EqualTo(0f).Within(0.05f));
        }

        [Test]
        public void Given_APoseWithAValueNoDriverReads_When_ThePlayIsOnAClockAtHalfPace_Then_TheValueIsWhereTheOpacityIs(
            [Values] TransitionType type,
            [Values(Undriven.Blur, Undriven.Backdrop, Undriven.LetterSpacing)] Undriven value)
        {
            // Arrange
            var element = EnteringBetween(EndsOf(value), Exit(type), new HalfPaceClock());

            // Act
            Frame(type == TransitionType.Spring ? 240 : 1000);

            // Assert — NaN where the opacity is not part way.
            Assert.That(WayOf(element, value) - PartWay(element.resolvedStyle.opacity), Is.EqualTo(0f).Within(0.05f));
        }

        // The second child at rest at a pose it is then played to again on a playback at half pace, from one naming before.
        private (VisualElement Element, MotionPlayback Playback) OnAPlayback(Undriven value, StyleTransitionConfig config)
        {
            var (before, after) = EndsOf(value);
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0", "opacity-100 " + after, ""));
            MountAtRest(Toggler);
            var (element, playback) = (Second, new MotionPlayback { Rate = 0.5f });
            var (context, from) = (_mounted.Root.Reconciler.Context, new[] { "opacity-0", before });
            var onSwap = new FiberNodePatcher(context).HoldInlineForEnter(element, null, from, config, 0f);
            context.StyleAnimationScheduler.PlayVariantEnter(element, from, new[] { "opacity-100", after }, config,
                onSwap: onSwap, playback: playback);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            return (element, playback);
        }

        [Test]
        public void Given_APoseWithAValueNoDriverReads_When_ItsPlaybackIsPausedPartWay_Then_TheValueStopsWhereTheOpacityDoes(
            [Values] TransitionType type,
            [Values(Undriven.Blur, Undriven.Backdrop, Undriven.LetterSpacing)] Undriven value)
        {
            // Arrange
            var (element, playback) = OnAPlayback(value, Exit(type));

            // Act
            Frame(type == TransitionType.Spring ? 240 : 1000);
            playback.IsPaused = true;
            Frame(700);

            // Assert — NaN where the opacity is not part way.
            Assert.That(WayOf(element, value) - PartWay(element.resolvedStyle.opacity), Is.EqualTo(0f).Within(0.05f));
        }

        [Test]
        public void Given_AFilterOnATransitionOfItsOwn_When_ThePlayIsOnAPlaybackAtHalfPace_Then_TheFilterKeepsItsOwnDurationAtThatPace(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var config = new StyleTransitionConfig
            {
                Type = type, DurationSec = 4f, Easing = EasingMode.Linear,
                PropertyOverrides = new[] { new StylePropertyTransition("filter", durationSec: 1f, easing: EasingMode.Linear) },
            };
            var (element, _) = OnAPlayback(Undriven.Blur, config);

            // Act
            Frame(1000);

            // Assert
            Assert.That(WayOf(element, Undriven.Blur), Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_APopLayoutGhost_When_ASpringOrABezierTakesItToAValueNoDriverReads_Then_TheValueKeepsUpWithTheOpacity(
            [Values(TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values(Undriven.Blur, Undriven.Backdrop, Undriven.LetterSpacing)] Undriven value)
        {
            // Arrange
            var (before, after) = EndsOf(value);
            (s_mode, s_staggerSec) = (AnimatePresenceMode.PopLayout, 0f);
            s_poses = Poses("opacity-100 " + before, "opacity-100 " + before, "opacity-0 " + after, Exit(type));
            MountAtRest(Toggler);
            var element = Second;

            // Act
            Remove();
            Frame(FrameMs);
            Frame(type == TransitionType.Spring ? 120 : 500);

            // Assert — NaN where the opacity is not part way.
            Assert.That(WayOf(element, value) - PartWay(1f - element.resolvedStyle.opacity), Is.EqualTo(0f).Within(0.05f));
        }

        [Test]
        public void Given_ARepeatingPlayPartWay_When_ALabelTakesAValueNoDriverReadsBack_Then_ItGoesBackFromWhereItWasInTheNewTime(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type, [Values] bool repeatsAgain,
            [Values(Undriven.Blur, Undriven.Backdrop, Undriven.LetterSpacing)] Undriven value)
        {
            // Arrange
            var ends = EndsOf(value);
            var element = EnteringBetween(ends, Returning(type));
            s_poses["third"] = new MotionVariant("opacity-0 " + ends.Before, repeatsAgain ? Returning(type) : Exit(type));
            Frame(FrameMs);
            Frame(500);
            var reached = PartWay(WayOf(element, value));

            // Act
            SetLabel("third");
            Frame(FrameMs);
            Frame(500);

            // Assert — NaN where the enter was not part way.
            Assert.That(WayOf(element, value) / reached, Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_AParentWhosePoseMovesOnlyAFilterTwice_When_TheFirstPassHasRun_Then_ItsChildrenStillWait(
            [Values(TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            s_parentThird = "blur-[8px]";
            s_parentTransition = new StyleTransitionConfig
            {
                Type = type, DurationSec = 1f, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f, Repeat = 1f,
                When = TransitionWhen.BeforeChildren,
            };
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "opacity-0", ["visible"] = "opacity-0", ["third"] = "opacity-100",
            };
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);

            // Act
            SetLabel("third");
            Frame(FrameMs);
            Frame(1000);
            Frame(300);

            // Assert — NaN where the parent is not in its second pass.
            var parent = _window.rootVisualElement.Q("app-parent");
            Assert.That(Blur(parent) > 0.5f ? Second.resolvedStyle.opacity : float.NaN, Is.EqualTo(0f));
        }

        // GREEN_ON_BASE(characterization): the base writes no transition list for such a value. Drop the restore at the end of
        // MotionFollowedValues.Release and this reddens: the names stay inline.
        [Test]
        public void Given_ARepeatingPlayToAValueNoDriverReads_When_ItHasEnded_Then_NoTransitionListIsLeftInline()
        {
            // Arrange
            var element = EnteringBetween(EndsOf(Undriven.LetterSpacing), Driven(TransitionType.Bezier));

            // Act
            Frame(1500);
            Frame(1500);

            // Assert
            Assert.That(element.style.transitionProperty.keyword + " at " + element.resolvedStyle.letterSpacing,
                Is.EqualTo(StyleKeyword.Null + " at 10"));
        }

        // GREEN_ON_BASE(characterization): the base's spring exit, which leaves the blur to land, lasts as long. Have
        // WaitsForBeside return false and this reddens: the child leaves with its blur.
        [Test]
        public void Given_ASpringExitWhoseBlurRestsAheadOfItsTranslate_When_TheBlurHasRested_Then_TheChildIsStillThere()
        {
            // Arrange
            s_staggerSec = 0f;
            s_poses = Poses("opacity-0", "opacity-100", "translate-x-[4000px] blur-[8px]",
                new StyleTransitionConfig { Type = TransitionType.Spring, Stiffness = 100f, Damping = 4f });
            MountAtRest(Toggler);

            // Act
            Remove();
            for (var i = 0; i < 40; i++) Frame(100);

            // Assert
            Assert.That(Second, Is.Not.Null);
        }

        // As in motion.dev, where a value both targets give alike goes on with the play that moves it.
        [Test]
        public void Given_ARepeatingPlayPartWay_When_ALabelKeepsAValueNoDriverReadsAndTakesTheOpacity_Then_TheValueGoesOn(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type,
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType next,
            [Values(Undriven.Blur, Undriven.Backdrop, Undriven.LetterSpacing, Undriven.GrowByItsShorthand)] Undriven value)
        {
            // Arrange
            var ends = EndsOf(value);
            var element = EnteringBetween(ends, Returning(type));
            s_poses["third"] = new MotionVariant("opacity-50 " + ends.After, Exit(next));
            Frame(FrameMs);
            Frame(500);
            var reached = PartWay(WayOf(element, value));

            // Act
            SetLabel("third");
            Frame(FrameMs);
            Frame(200);

            // Assert — NaN where the enter was not part way.
            Assert.That(WayOf(element, value) - reached, Is.EqualTo(0.2f).Within(0.05f));
        }

        [Test]
        public void Given_AValueGoingOnUnderANewerPlayWithOneOfItsOwn_When_TheNewerHasEnded_Then_TheFirstStillGoesOn()
        {
            // Arrange
            var ends = EndsOf(Undriven.LetterSpacing);
            var element = EnteringBetween((ends.Before + " grow-0", ends.After + " grow-0"), Returning(TransitionType.Bezier));
            s_poses["third"] = new MotionVariant("opacity-50 grow " + ends.After, new StyleTransitionConfig
            {
                Type = TransitionType.Bezier, DurationSec = 0.1f, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
            });
            Frame(FrameMs);
            Frame(400);
            var reached = PartWay(WayOf(element, Undriven.LetterSpacing));

            // Act
            SetLabel("third");
            Frame(FrameMs);
            for (var i = 0; i < 10; i++) Frame(20);

            // Assert — NaN where the first play was not part way or the second has not ended.
            Assert.That(element.resolvedStyle.flexGrow > 0.99f ? WayOf(element, Undriven.LetterSpacing) - reached : float.NaN,
                Is.EqualTo(0.2f).Within(0.05f));
        }

        // As in motion.dev, where the repeat of a play is none of an entry's.
        [TestCase("letter-spacing")]
        [TestCase("translate")]
        public void Given_AnEndlessPlayWithALongerEntry_When_ThePlayHasFoldedItsTime_Then_TheEntryGoesOn(string entry)
        {
            // Arrange
            var (before, after) = EndsOf(Undriven.LetterSpacing);
            var element = EnteringBetween((before, after + " translate-x-[100px]"), new StyleTransitionConfig
            {
                Type = TransitionType.Bezier, DurationSec = 0.5f, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
                Repeat = float.PositiveInfinity, RepeatType = TransitionRepeatType.Mirror,
                PropertyOverrides = new[] { new StylePropertyTransition(entry, durationSec: 4f, easing: EasingMode.Linear) },
            });

            // Act
            for (var i = 0; i < 20; i++) Frame(100);

            // Assert
            var reached = entry == "translate" ? element.resolvedStyle.translate.x / 100f : WayOf(element, Undriven.LetterSpacing);
            Assert.That(reached, Is.EqualTo(0.5f).Within(0.05f));
        }

        // The second child half way through an enter of a second to a pose, whose exit names that value too or takes it back.
        private VisualElement PartWayTo(Undriven value, bool back, TransitionType type = TransitionType.Tween)
        {
            var (before, after) = EndsOf(value);
            var entry = value switch
            {
                Undriven.BlurByAnEntry => "filter",
                Undriven.GrowByItsShorthand => "flex",
                _ => null,
            };
            s_transition = entry == null
                ? Exit(type)
                : new StyleTransitionConfig
                {
                    Type = type, DurationSec = 4f, Easing = EasingMode.Linear,
                    PropertyOverrides = new[] { new StylePropertyTransition(entry, durationSec: 1f, easing: EasingMode.Linear) },
                };
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0 " + before, "opacity-100 " + after, "opacity-0 " + (back ? before : after), s_transition));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(500);
            return Second;
        }

        [Test]
        public void Given_AnEnterPartWay_When_AnExitNamesWhereItTakesAValueNoDriverReads_Then_TheValueGoesThereInTheExitsTime(
            [Values] Undriven value, [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var element = PartWayTo(value, back: false, type);
            var reached = PartWay(WayOf(element, value));

            // Act
            Remove();
            Frame(FrameMs);
            Frame(500);

            // Assert — NaN where the enter was not part way.
            Assert.That((WayOf(element, value) - reached) / (1f - reached), Is.EqualTo(0.5f).Within(0.05f));
        }

        // As in motion.dev, where an animation back runs for the duration it is given.
        [Test]
        public void Given_AnEnterPartWay_When_AnExitTakesAValueBack_Then_TheValueGoesBackInTheExitsTime([Values] Undriven value,
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var element = PartWayTo(value, back: true, type);
            var reached = PartWay(WayOf(element, value));

            // Act
            Remove();
            Frame(FrameMs);
            Frame(500);

            // Assert — NaN where the enter was not part way.
            Assert.That(WayOf(element, value) / reached, Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_ATweenPartWay_When_ALabelTakesItBack_Then_TheValueGoesBackInTheTweensTime()
        {
            // Arrange
            var element = PartWayTo(Undriven.Blur, back: true);
            s_poses["third"] = s_poses["gone"];
            var reached = PartWay(element.resolvedStyle.opacity);

            // Act
            SetLabel("third");
            Frame(FrameMs);
            Frame(500);

            // Assert — NaN where the enter was not part way.
            Assert.That(element.resolvedStyle.opacity / reached, Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_AnEnterPartWay_When_AnExitNamesWhereTheEnterTakesAValue_Then_TheValueGoesThereInTheExitsTime(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType enter,
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType exit)
        {
            // Arrange
            (s_staggerSec, s_transition) = (0f, Exit(enter));
            s_poses = Poses("opacity-0", "opacity-100", "opacity-100 scale-50", Exit(exit));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(500);
            var element = Second;
            var reached = PartWay(element.resolvedStyle.opacity);

            // Act
            Remove();
            Frame(FrameMs);
            Frame(500);

            // Assert — NaN where the enter was not part way.
            Assert.That((element.resolvedStyle.opacity - reached) / (1f - reached), Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_AnExitToAThemedColour_When_TheThemeGoesBeforeTheChildIsReAdded_Then_ItRestsAtItsOwnColour(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var element = Rethemed(Play.Exit, type, Theme.Goes, "!bg-[#00ff00]", "bg-2", 800);
            var left = element.resolvedStyle.backgroundColor.r;

            // Act
            ReAdd();
            Frame(2500);
            Frame(FrameMs);

            // Assert
            Assert.That((left > 0f ? "" : "never left ") + element.resolvedStyle.backgroundColor,
                Is.EqualTo(new UnityEngine.Color(0f, 1f, 0f, 1f).ToString()));
        }

        [Test]
        public void Given_AnExitThatOmitsAValue_When_TheChildIsReAddedMidWay_Then_TheValueHasStayed(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values("w-[80px]", "w-20", "app-wide")] string rest)
        {
            // Arrange
            var element = Leaving(type, rest, "", 500);
            var leaving = Shown(element, "width");

            // Act
            ReAdd();

            // Assert
            Assert.That(leaving + " then " + Shown(element, "width"), Is.EqualTo("80 then 80"));
        }

        [Test]
        public void Given_AnExitThatOmitsAValue_When_TheChildLeavesAPopLayout_Then_TheValueStays(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values("bg-[#ff0000]", "bg-red-500")] string rest)
        {
            // Arrange
            s_mode = AnimatePresenceMode.PopLayout;

            // Act
            var element = Leaving(type, rest, "", 500);

            // Assert
            Assert.That(element.resolvedStyle.backgroundColor.a, Is.EqualTo(1f));
        }

        // A second child half way through an exit of a second, whose visible and third poses take back over 2 s after delaySec.
        private float HalfExited(TransitionType animate, TransitionType exit, float delaySec = 0f)
        {
            var slow = new StyleTransitionConfig
            {
                Type = animate, DurationSec = 2f, DelaySec = delaySec, Easing = EasingMode.Linear,
                BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
            };
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0", "", "opacity-0", Exit(exit)));
            (s_poses["visible"], s_poses["third"]) = (new MotionVariant("opacity-100", slow), new MotionVariant("opacity-100 w-20", slow));
            MountAtRest(Toggler);
            Remove();
            Frame(500);
            return PartWay(Second.resolvedStyle.opacity);
        }

        // As in motion.dev, where the animate pose plays again as the exit ends its hold on what it moved.
        [Test]
        public void Given_AnExitHalfWay_When_TheChildIsReAdded_Then_ItGoesBackInItsAnimatePosesOwnTime(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType animate,
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType exit,
            [Values("visible", "third")] string label)
        {
            // Arrange
            var reached = HalfExited(animate, exit);

            // Act
            Commit(() =>
            {
                s_setShown.Invoke(true);
                s_setLabel.Invoke(label);
            });
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(500);

            // Assert — NaN where the exit was not part way.
            Assert.That((Second.resolvedStyle.opacity - reached) / (1f - reached), Is.EqualTo(0.25f).Within(0.03f));
        }

        [Test]
        public void Given_AnExitHalfWay_When_TheChildIsReAddedUnderAnAnimatePoseWithADelay_Then_ItWaitsWhereTheExitHadIt(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType animate,
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType exit)
        {
            // Arrange
            var reached = HalfExited(animate, exit, delaySec: 0.5f);

            // Act
            ReAdd();
            Frame(300);

            // Assert — NaN where the exit was not part way.
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(reached).Within(0.02f));
        }

        private static int s_entered;

        [Component(Compiler = false)]
        private static VNode Family()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            var labels = new Dictionary<string, MotionVariant> { ["visible"] = "", ["gone"] = "" };
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "family", variants: labels, animate: "visible", exit: "gone",
                            transition: new StyleTransitionConfig { DurationSec = 1f, Easing = EasingMode.Linear, StaggerChildrenSec = 0.4f },
                            children: new VNode[]
                            {
                                V.Motion(name: "a", variants: s_poses, transition: s_linearSecond),
                                V.Motion(name: "b", variants: s_poses, transition: s_linearSecond),
                            }),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        [Test]
        public void Given_AFamilyHalfWayOut_When_ItIsReAdded_Then_ItsSecondChildWaitsItsSlotWhereTheExitHadIt()
        {
            // Arrange
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["visible"] = "opacity-100", ["gone"] = new MotionVariant("opacity-0", s_linearSecond),
            };
            MountAtRest(Family);
            Remove();
            Frame(500);
            Frame(300);
            var reached = Second.resolvedStyle.opacity;

            // Act
            ReAdd();
            Frame(300);

            // Assert — NaN where the exit was not part way.
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(reached > 0.1f && reached < 0.9f ? reached : float.NaN).Within(0.02f));
        }

        [Test]
        public void Given_AnExitWaitingInPlaceOfAnEnter_When_TheChildIsReAdded_Then_ItWaitsTheAnimatePosesDelayAtTheValueShown(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType animate,
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType exit)
        {
            // Arrange
            s_poses = Poses("opacity-0", "", "opacity-0", Exit(exit));
            s_poses["visible"] = new MotionVariant("opacity-100", Exit(animate, delaySec: 0.5f));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            PassSlot(500);
            Frame(500);
            var reached = Second.resolvedStyle.opacity;
            Remove();
            Frame(200);

            // Act
            ReAdd();
            Frame(300);

            // Assert — NaN where the enter was not part way.
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(PartWay(reached)).Within(0.02f));
        }

        private static VNode[] s_household;

        // Family's, its second child given poses of its own, and the two the same nodes in every render.
        [Component(Compiler = false)]
        private static VNode Household()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            var labels = new Dictionary<string, MotionVariant> { ["visible"] = "", ["gone"] = "" };
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "family", variants: labels, animate: "visible", exit: "gone",
                            transition: new StyleTransitionConfig { DurationSec = 1f, Easing = EasingMode.Linear, StaggerChildrenSec = 0.4f },
                            children: s_household),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        private static VNode[] HouseholdLeavingIn(float secondSec)
        {
            VNode Leaving(string name, float durationSec) => V.Motion(name: name, transition: s_linearSecond,
                variants: new Dictionary<string, MotionVariant>
                {
                    ["visible"] = "opacity-100",
                    ["gone"] = new MotionVariant("opacity-0",
                        new StyleTransitionConfig { DurationSec = durationSec, Easing = EasingMode.Linear }),
                });
            return new[] { Leaving("a", 2f), Leaving("b", secondSec) };
        }

        [TestCase(1f, 0.4f)]
        [TestCase(0.1f, 0f)]
        public void Given_AMemoizedChildOfAFamilyLeaving_When_ItIsReAdded_Then_ItWaitsItsSlotWhereItsExitHadIt(
            float secondSec, float left)
        {
            // Arrange
            s_household = HouseholdLeavingIn(secondSec);
            MountAtRest(Household);
            Remove();
            Frame(500);
            Frame(500);
            var reached = Second.resolvedStyle.opacity;

            // Act
            ReAdd();
            Frame(300);

            // Assert — NaN where the exit had not brought it there.
            Assert.That(Second.resolvedStyle.opacity,
                Is.EqualTo(Math.Abs(reached - left) < 0.1f ? reached : float.NaN).Within(0.02f));
        }

        [Test]
        public void Given_AChildWhoseOwnExitHasEndedUnderALongerOne_When_TheFamilyIsReAdded_Then_ItComesBackFromItsExitPose()
        {
            // Arrange
            s_household = HouseholdLeavingIn(0.1f);
            MountAtRest(Household);
            Remove();
            Frame(500);
            Frame(500);
            var reached = Second.resolvedStyle.opacity;
            s_household = HouseholdLeavingIn(0.1f);

            // Act
            ReAdd();
            Frame(400);
            Frame(500);

            // Assert — NaN where the exit had not ended.
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(reached == 0f ? 0.5f : float.NaN).Within(0.05f));
        }

        // How the Motion of a re-added key is the node the render before it left.
        public enum Kept
        {
            ByTheCompiler,
            ByUseMemo,
            ByUseMemoInsideADiv,
            ByAMemoizedComponent,
            ByACardsDivInsideADiv,
            ByAComponentsNodeInsideADiv,
            ByAListRow,
            ByACardsDivInAListRow,
        }

        private static readonly StyleTransitionConfig s_twoSeconds = new() { DurationSec = 2f, Easing = EasingMode.Linear };

        private static readonly Dictionary<string, MotionVariant> s_keptPoses = new()
        {
            ["visible"] = new MotionVariant("opacity-100", s_twoSeconds), ["gone"] = new MotionVariant("opacity-0", s_linearSecond),
        };

        private static readonly Action s_countEntered = () => s_entered++;

        private static VNode KeptMotion()
            => V.Motion(key: "b", name: "b", variants: s_keptPoses, animate: "visible", exit: "gone", transition: s_linearSecond,
                onEnterComplete: s_countEntered);

        [Component(Compiler = false)]
        private static VNode UsingMemo()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            var child = Hooks.UseMemo(KeptMotion, Array.Empty<object>());
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown ? new[] { child } : Array.Empty<VNode>()),
            });
        }

        [Component(Compiler = false)]
        private static VNode UsingMemoInsideADiv()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            var child = Hooks.UseMemo(KeptMotion, Array.Empty<object>());
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown ? new VNode[] { V.Div(key: "row", children: new[] { child }) } : Array.Empty<VNode>()),
            });
        }

        [Component(Compiler = false, Memoize = true)]
        private static VNode Card() => KeptMotion();

        [Component]
        private static VNode CompiledCard()
        {
            // The compiler keys a body only on a prop or a hook value it reads.
            var (name, _) = Hooks.UseState("b");
            return V.Div(children: new VNode[]
            {
                V.Motion(name: name, variants: s_keptPoses, animate: "visible", exit: "gone", transition: s_linearSecond,
                    onEnterComplete: s_countEntered),
            });
        }

        [Component(Compiler = false, Memoize = true)]
        private static VNode DivCard() => V.Div(children: new[] { KeptMotion() });

        [Component(Compiler = false)]
        private static VNode PlainDivCard() => V.Div(children: new[] { KeptMotion() });

        [Component(Compiler = false)]
        private static VNode DivOfADivCard() => V.Div(children: new VNode[] { V.Component(DivCard) });

        [Component(Compiler = false)]
        private static VNode DivOfAKeptComponent()
            => V.Div(children: new[] { Hooks.UseMemo(static () => V.Component(PlainDivCard), Array.Empty<object>()) });

        [Component(Compiler = false)]
        private static VNode HoldingADivOfADivCard() => Holding(DivOfADivCard);

        [Component(Compiler = false)]
        private static VNode HoldingADivOfAKeptComponent() => Holding(DivOfAKeptComponent);

        [Component(Compiler = false)]
        private static VNode HoldingAListOfADivCard() => Holding(ListOfADivCard);

        private static readonly VNode s_listOfADivCard = V.VirtualList(new[] { "card" }, item => item, itemHeight: 50f,
            renderer: item => V.Component(DivOfADivCard, key: item), overscan: 0);

        [Component(Compiler = false)]
        private static VNode ListOfADivCard() => s_listOfADivCard;

        [Component(Compiler = false)]
        private static VNode HoldingACard() => Holding(Card);

        [Component(Compiler = false)]
        private static VNode HoldingAList() => Holding(ListOfACard);

        private static readonly VNode s_listOfACard = V.VirtualList(new[] { "card" }, item => item, itemHeight: 50f,
            renderer: item => V.Component(Card, key: item), overscan: 0);

        [Component(Compiler = false)]
        private static VNode ListOfACard() => s_listOfACard;

        [Component(Compiler = false)]
        private static VNode HoldingACompiledCard() => Holding(CompiledCard);

        private static VNode Holding(Func<VNode> card)
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown ? new VNode[] { V.Component(card, key: "card") } : Array.Empty<VNode>()),
            });
        }

        // Gives each list the range a layout of its own would have it render.
        private void ShowRows()
        {
            foreach (var list in _mounted.Root.Reconciler.Context.VirtualListControllers.Values)
            {
                list.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            }
            Frame(2000);
            Frame(2000);
        }

        // b half way through its exit of a second.
        private float KeptHalfExited(Kept kept)
        {
            MountAtRest(kept switch
            {
                Kept.ByTheCompiler => HoldingACompiledCard,
                Kept.ByUseMemo => UsingMemo,
                Kept.ByUseMemoInsideADiv => UsingMemoInsideADiv,
                Kept.ByAMemoizedComponent => HoldingACard,
                Kept.ByACardsDivInsideADiv => HoldingADivOfADivCard,
                Kept.ByAComponentsNodeInsideADiv => HoldingADivOfAKeptComponent,
                Kept.ByAListRow => HoldingAList,
                Kept.ByACardsDivInAListRow => HoldingAListOfADivCard,
                _ => throw new ArgumentOutOfRangeException(nameof(kept)),
            });
            if (kept is Kept.ByAListRow or Kept.ByACardsDivInAListRow) ShowRows();
            Remove();
            Frame(500);
            return PartWay(Second.resolvedStyle.opacity);
        }

        [Test]
        public void Given_AnExitHalfWay_When_ItsKeyIsReAddedAsTheSameNode_Then_ItGoesBackInItsAnimatePosesOwnTime([Values] Kept kept)
        {
            // Arrange
            var reached = KeptHalfExited(kept);

            // Act
            ReAdd();
            Frame(500);

            // Assert — NaN where the exit was not part way.
            Assert.That((Second.resolvedStyle.opacity - reached) / (1f - reached), Is.EqualTo(0.25f).Within(0.03f));
        }

        [Test]
        public void Given_AnExitHalfWay_When_ItsKeyIsReAddedAsTheSameNode_Then_ItsEnterCompletesOnceItIsBack([Values] Kept kept)
        {
            // Arrange
            var reached = KeptHalfExited(kept);
            s_entered = 0;

            // Act
            ReAdd();
            Frame(100);
            var underWay = s_entered;
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(float.IsNaN(reached) ? "not part way" : underWay + " then " + s_entered, Is.EqualTo("0 then 1"));
        }

        // An outer Motion of two children in slots 0.4 s apart: a presence whose key has poses for the label it takes from
        // there, and b. The key's exit is that of the Motion in it.
        [Component(Compiler = false)]
        private static VNode PresenceAheadOfASibling()
        {
            var (shown, setShown) = Hooks.UseState(true);
            var (label, setLabel) = Hooks.UseState("visible");
            (s_setShown, s_setLabel) = (setShown, setLabel);
            var poses = new Dictionary<string, MotionVariant> { ["visible"] = "opacity-100", ["third"] = "opacity-0" };
            return V.Motion(animate: label,
                transition: new StyleTransitionConfig { DurationSec = 1f, Easing = EasingMode.Linear, StaggerChildrenSec = 0.4f },
                children: new VNode[]
                {
                    V.AnimatePresence(children: shown
                        ? new VNode[]
                        {
                            V.Motion(key: "key", variants: poses, transition: s_linearSecond, children: new VNode[]
                            {
                                V.Motion(name: "inner", variants: s_keptPoses, animate: "visible", exit: "gone",
                                    transition: s_linearSecond),
                            }),
                        }
                        : Array.Empty<VNode>()),
                    V.Motion(name: "b", variants: poses, transition: s_linearSecond),
                });
        }

        // GREEN_ON_BASE(characterization): the base has the child in that slot too. Have FiberNodePatcher claim a second slot
        // for a Motion it patches where ReconcilerContext.PatchesEveryNode holds and this reddens: the child starts one later.
        [Test]
        public void Given_AKeyHalfWayOutBesideAVariantChild_When_ItIsReAddedAsTheLabelChanges_Then_TheChildStartsInTheNextSlot()
        {
            // Arrange
            MountAtRest(PresenceAheadOfASibling);
            Remove();
            Frame(500);
            var reached = PartWay(_window.rootVisualElement.Q("inner").resolvedStyle.opacity);

            // Act
            Commit(() =>
            {
                s_setShown.Invoke(true);
                s_setLabel.Invoke("third");
            });
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(400);
            Frame(400);

            // Assert — NaN where the exit was not part way.
            Assert.That(float.IsNaN(reached) ? float.NaN : Second.resolvedStyle.opacity, Is.EqualTo(0.6f).Within(0.05f));
        }

        // A family whose second child is there only from the render that re-adds it, its first the same node in each.
        [Component(Compiler = false)]
        private static VNode GrowingFamily()
        {
            var (shown, setShown) = Hooks.UseState(true);
            var (grown, setGrown) = Hooks.UseState(false);
            (s_setShown, s_setGrown) = (setShown, setGrown);
            var kept = Hooks.UseMemo(() => GrowingChild("a"), Array.Empty<object>());
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "family", name: "family", initial: "gone", animate: "visible", exit: "gone",
                            transition: s_family,
                            variants: new Dictionary<string, MotionVariant>
                            {
                                ["visible"] = "opacity-100", ["gone"] = new MotionVariant("opacity-50", s_linearSecond),
                            },
                            children: grown ? new[] { kept, GrowingChild("b") } : new[] { kept }),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        private static StateUpdater<bool> s_setGrown;
        private static StyleTransitionConfig s_family;

        private static VNode GrowingChild(string name)
            => V.Motion(key: name, name: name, transition: s_linearSecond, variants: new Dictionary<string, MotionVariant>
            {
                ["visible"] = "opacity-100", ["gone"] = new MotionVariant("opacity-0", s_linearSecond),
            });

        // The family back with its second child, ms after it: null where its first was not part way out.
        private VisualElement BackAndGrown(TransitionWhen when, int ms)
        {
            s_family = new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, StaggerChildrenSec = 0.4f, When = when,
            };
            MountAtRest(GrowingFamily);
            Remove();
            Frame(500);
            var reached = PartWay(_window.rootVisualElement.Q("a").resolvedStyle.opacity);
            Commit(() =>
            {
                s_setShown.Invoke(true);
                s_setGrown.Invoke(true);
            });
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            for (var at = 0; at < ms; at += 100) Frame(100);
            return float.IsNaN(reached) ? null : _window.rootVisualElement;
        }

        [Test]
        public void Given_AFamilyHalfWayOut_When_ItIsReAddedWithASecondChild_Then_ThatChildStartsInTheSecondSlot()
        {
            // Arrange & Act
            var shown = BackAndGrown(TransitionWhen.Together, 900);

            // Assert — NaN where the exit was not part way.
            Assert.That(shown?.Q("b").resolvedStyle.opacity ?? float.NaN, Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_AFamilyThatPlaysAfterItsChildrenHalfWayOut_When_ItIsReAddedWithASecondChild_Then_ItWaitsForThatChild()
        {
            // Arrange & Act — ahead of the 1.4 s the second child ends at, past the second the first does.
            var shown = BackAndGrown(TransitionWhen.AfterChildren, 1300);

            // Assert — NaN where the exit was not part way.
            Assert.That(shown?.Q("family").resolvedStyle.opacity ?? float.NaN, Is.EqualTo(0.75f).Within(0.02f));
        }

        [Component(Compiler = false, Memoize = true)]
        private static VNode FirstInADiv() => V.Div(children: new[] { GrowingChild("a") });

        // A family whose first child is in the element of a component that does not render again.
        [Component(Compiler = false)]
        private static VNode FamilyOfACard()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "family", animate: "visible", exit: "gone", transition: new StyleTransitionConfig
                        {
                            DurationSec = 1f, Easing = EasingMode.Linear, StaggerChildrenSec = 0.4f,
                        },
                        variants: new Dictionary<string, MotionVariant>
                        {
                            ["visible"] = "opacity-100", ["gone"] = new MotionVariant("opacity-50", s_linearSecond),
                        },
                        children: new VNode[] { V.Component(FirstInADiv, key: "a"), GrowingChild("b") }),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        [Test]
        public void Given_AFamilyHalfWayOut_When_ItIsReAddedWithAFirstChildThatDoesNotRender_Then_ItsSecondWaitsItsSlot()
        {
            // Arrange
            MountAtRest(FamilyOfACard);
            Remove();
            Frame(500);
            var reached = PartWay(Second.resolvedStyle.opacity);

            // Act
            ReAdd();
            Frame(300);

            // Assert — NaN where the exit was not part way.
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(reached).Within(0.02f));
        }

        private static StateUpdater<bool> s_setThrows;

        [Component(Compiler = false)]
        private static VNode ThrowsWhenAsked()
        {
            var (throws, setThrows) = Hooks.UseState(false);
            s_setThrows = setThrows;
            return throws ? throw new InvalidOperationException("asked to") : V.Label(text: "row");
        }

        private static readonly VNode s_listOfABoundary = V.VirtualList(new[] { "row" }, item => item, itemHeight: 50f,
            renderer: item => V.ErrorBoundary(static _ => V.Label(name: "caught"), new VNode[] { V.Component(ThrowsWhenAsked) }, key: item),
            overscan: 0);

        // A list of a boundary, and a child after it that is there once the list is back.
        [Component(Compiler = false)]
        private static VNode ListAheadOfASibling()
        {
            var (shown, setShown) = Hooks.UseState(true);
            var (grown, setGrown) = Hooks.UseState(false);
            (s_setShown, s_setGrown) = (setShown, setGrown);
            var children = new List<VNode>();
            if (shown)
            {
                children.Add(V.Motion(key: "list", name: "b", variants: s_keptPoses, animate: "visible", exit: "gone",
                    transition: s_linearSecond, children: new[] { s_listOfABoundary }));
            }
            if (grown) children.Add(V.Motion(key: "after", name: "after"));
            return V.Div(children: new VNode[] { V.AnimatePresence(children: children.ToArray()) });
        }

        // GREEN_ON_BASE(characterization): the base patches nothing below the list. Have
        // FiberRenderer.WalkCommittedOutput call FiberCommitWork.ReconcileOwnRows in place of RenderAndReconcile, and the
        // sibling is not there.
        [Test]
        public void Given_AListOfABoundaryHalfWayOut_When_ItIsReAddedAsARowThrows_Then_ItsNextSiblingIsThereToo()
        {
            // Arrange
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Exception, "InvalidOperationException: asked to");
            MountAtRest(ListAheadOfASibling);
            ShowRows();
            Remove();
            Frame(500);
            var reached = PartWay(Second.resolvedStyle.opacity);

            // Act
            Commit(() =>
            {
                s_setShown.Invoke(true);
                s_setGrown.Invoke(true);
                s_setThrows.Invoke(true);
            });

            // Assert
            Assert.That(float.IsNaN(reached) ? "not part way"
                    : (_window.rootVisualElement.Q("caught") == null ? "no fallback" : "a fallback")
                    + (_window.rootVisualElement.Q("after") == null ? " alone" : " and the sibling"),
                Is.EqualTo("a fallback and the sibling"));
        }

        private static int s_fallbacks;
        private static ComponentFiber s_boundary;

        [Component(Compiler = false)]
        private static VNode Throws()
        {
            s_boundary = FiberAmbientStack.Current.Parent;
            throw new InvalidOperationException("always");
        }

        private static readonly VNode s_caughtRow = V.ErrorBoundary(static _ =>
        {
            s_fallbacks++;
            return V.Label(name: "caught");
        }, new VNode[] { V.Component(Throws) }, key: "row");

        private static readonly VNode s_listOfACaughtRow = V.VirtualList(new[] { "row" }, item => item, itemHeight: 50f,
            renderer: static _ => s_caughtRow, overscan: 0);

        private static VNode LeavingList(VNode list, bool shown)
            => V.AnimatePresence(children: shown
                ? new VNode[]
                {
                    V.Motion(key: "list", name: "b", variants: s_keptPoses, animate: "visible", exit: "gone",
                        transition: s_linearSecond, children: new[] { list }),
                }
                : Array.Empty<VNode>());

        [Component(Compiler = false)]
        private static VNode HoldingACaughtRow()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new[] { LeavingList(s_listOfACaughtRow, shown) });
        }

        // What read counted from the re-adding of a row that shows its fallback.
        private string CountedOverACaughtRowsReturn(Func<int> read)
        {
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Exception, "InvalidOperationException: always");
            MountAtRest(HoldingACaughtRow);
            ShowRows();
            Remove();
            Frame(500);
            var reached = PartWay(Second.resolvedStyle.opacity);
            var before = read();
            ReAdd();
            return float.IsNaN(reached) ? "not part way"
                : _window.rootVisualElement.Q("caught") == null ? "no fallback" : (read() - before).ToString();
        }

        // GREEN_ON_BASE(characterization): the base patches nothing below the list. Have
        // FiberRenderer.OutputToReconcile drop its first return, and the fallback is rendered again.
        [Test]
        public void Given_ABoundaryRowShowingItsFallbackHalfWayOut_When_ItIsReAdded_Then_ItsFallbackIsNotRenderedAgain()
        {
            // Act
            var rendered = CountedOverACaughtRowsReturn(static () => s_fallbacks);

            // Assert
            Assert.That(rendered, Is.EqualTo("0"));
        }

        // GREEN_ON_BASE(characterization): the base patches nothing below the list. Have
        // FiberRenderer.RendersToCount answer one for a walk too, and the walk is counted.
        [Test]
        public void Given_ABoundaryRowShowingItsFallbackHalfWayOut_When_ItIsReAdded_Then_NoRenderOfItIsCounted()
        {
            // Act
            var rendered = CountedOverACaughtRowsReturn(static () => s_boundary.RenderCount);

            // Assert
            Assert.That(rendered, Is.EqualTo("0"));
        }

        private static readonly List<string> s_rowEffects = new();
        private static Action<string> s_addToRow;
        private static StateUpdater<int> s_setTick;
        private static TransitionStarter s_startAhead;
        private static TransitionStarter s_startReAdd;

        [Component(Compiler = false, Memoize = true)]
        private static VNode OptimisticRow()
        {
            var (shown, add) = Hooks.UseOptimistic<string, string>("base", static (current, action) => current + "+" + action);
            s_addToRow = add;
            Hooks.UseLayoutEffect(() =>
            {
                s_rowEffects.Add("up " + shown);
                return () => s_rowEffects.Add("down " + shown);
            }, new object[] { shown });
            return V.Label(text: shown);
        }

        private static readonly VNode s_listOfAnOptimisticRow = V.VirtualList(new[] { "row" }, item => item, itemHeight: 50f,
            renderer: item => V.Component(OptimisticRow, key: item), overscan: 0);

        [Component(Compiler = false)]
        private static VNode Starters()
        {
            (_, s_startAhead) = Hooks.UseTransition();
            (_, s_startReAdd) = Hooks.UseTransition();
            return V.Label(text: "starters");
        }

        [Component(Compiler = false)]
        private static VNode Ticking()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Label(text: "tick " + tick);
        }

        [Component(Compiler = false)]
        private static VNode HoldingAnOptimisticRow()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new[] { LeavingList(s_listOfAnOptimisticRow, shown) });
        }

        [Component(Compiler = false)]
        private static VNode TickingAheadOfAnOptimisticRow()
            => V.Div(children: new VNode[]
            {
                V.Component(Starters, key: "starters"), V.Component(Ticking, key: "ticking"),
                V.Component(HoldingAnOptimisticRow, key: "holding"),
            });

        // GREEN_ON_BASE(characterization): the base patches nothing below the list. Have
        // FiberRenderer.LayoutEffectsToKeep answer zero for a walk too, and the row's effect neither goes down nor up.
        [Test]
        public void Given_ARowHalfWayOut_When_ItIsReAddedInTheWaveThatRenderedTheRow_Then_ItsLayoutEffectRuns()
        {
            // Arrange — the first transition lands at the ticking component, which has the row drop what it added ahead
            // of the render that re-adds the list.
            MountAtRest(TickingAheadOfAnOptimisticRow);
            ShowRows();
            Remove();
            Frame(500);
            var reached = PartWay(Second.resolvedStyle.opacity);
            s_startAhead.Invoke(() =>
            {
                s_addToRow.Invoke("sent");
                s_setTick.Invoke(1);
            });
            s_startReAdd.Invoke(() => s_setShown.Invoke(true));
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_rowEffects.Clear();

            // Act
            _mounted.GetSchedulerForTest().DrainDelayedForTest();

            // Assert
            Assert.That(float.IsNaN(reached) ? "not part way" : string.Join(", ", s_rowEffects),
                Is.EqualTo("down base+sent, up base"));
        }

        private static bool s_waits;
        private static readonly List<string> s_enters = new();

        // Pending for good from the render that finds s_waits set.
        [Component(Compiler = false)]
        private static VNode Reader()
        {
            var waits = s_waits;
            var value = Hooks.Use<int>(_ => waits ? new VelvetTaskCompletionSource<int>().Task : VelvetTask.FromResult(0), waits);
            return V.Label(text: "read " + value);
        }

        private static VNode Entering(string name)
            => V.Motion(key: name, name: name, variants: s_keptPoses, animate: "visible", exit: "gone", transition: s_linearSecond,
                onEnterComplete: () => s_enters.Add(name));

        [Component(Compiler = false)]
        private static VNode HoldingAReader()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "key", variants: s_keptPoses, animate: "visible", exit: "gone", transition: s_linearSecond,
                            children: new VNode[]
                            {
                                V.Suspense(V.Label(name: "waiting"), new[] { Entering("b"), V.Component(Reader, key: "reader") }),
                                Entering("beside"),
                            }),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        [Test]
        public void Given_AKeyHalfWayOut_When_ItIsReAddedAsASuspenseInItWaits_Then_OnlyTheMotionBesideTheSuspenseEnters()
        {
            // Arrange
            s_waits = false;
            MountAtRest(HoldingAReader);
            Remove();
            Frame(500);
            var reached = PartWay(Second.resolvedStyle.opacity);
            s_enters.Clear();
            s_waits = true;

            // Act
            ReAdd();
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(float.IsNaN(reached) ? "not part way"
                    : _window.rootVisualElement.Q("waiting") == null ? "no fallback" : string.Join(", ", s_enters),
                Is.EqualTo("beside"));
        }

        // A family of a Suspense, its slots 0.4 s apart.
        [Component(Compiler = false)]
        private static VNode FamilyOfASuspense()
        {
            var (label, setLabel) = Hooks.UseState(s_firstLabel);
            s_setLabel = setLabel;
            var poses = new Dictionary<string, MotionVariant> { ["visible"] = "opacity-100", ["gone"] = "opacity-50" };
            return V.Motion(initial: "gone", animate: label, transition: s_family, variants: poses, children: new VNode[]
            {
                V.Suspense(s_waitingNode, new[] { GrowingChild("a"), V.Component(Reader, key: "reader") }), GrowingChild("b"),
            });
        }

        private static string s_firstLabel;
        private static VNode s_waitingNode;

        private static StyleTransitionConfig Staggered(int direction)
            => new()
            {
                DurationSec = 1f, Easing = EasingMode.Linear, StaggerChildrenSec = 0.4f, StaggerDirection = direction,
            };

        // The opacity name has half a second after the family's label changed, as its Suspense waits. NaN where the element
        // is not there.
        private float HalfASecondAfterTheLabelChanged(int direction, VNode fallback, string name)
        {
            (s_waits, s_firstLabel, s_family, s_waitingNode) = (false, "gone", Staggered(direction), fallback);
            MountAtRest(FamilyOfASuspense);
            s_waits = true;
            SetLabel("visible");
            for (var at = 0; at < 500; at += 100) Frame(100);
            return _window.rootVisualElement.Q("waiting") == null ? float.NaN
                : _window.rootVisualElement.Q(name).resolvedStyle.opacity;
        }

        [Test]
        public void Given_AFamilyOfASuspense_When_ItsLabelChangesAsTheSuspenseWaits_Then_TheFallbackStartsInTheFirstSlot()
        {
            // Arrange & Act
            var reached = HalfASecondAfterTheLabelChanged(1, GrowingChild("waiting"), "waiting");

            // Assert
            Assert.That(reached, Is.EqualTo(0.5f).Within(0.05f));
        }

        // GREEN_ON_BASE(characterization): the base counts the hidden children both in the slots and in what they are
        // counted back from. Have MotionOrchestrationFrame.SlotCountedBack read its slot as it is claimed, and the fallback
        // starts a slot early.
        [Test]
        public void Given_AReversedFamilyOfASuspense_When_ItsLabelChangesAsTheSuspenseWaits_Then_TheFallbackStartsInTheSecondSlot()
        {
            // Arrange & Act
            var reached = HalfASecondAfterTheLabelChanged(-1, GrowingChild("waiting"), "waiting");

            // Assert
            Assert.That(reached, Is.EqualTo(0.1f).Within(0.05f));
        }

        [Test]
        public void Given_AReversedFamilyOfASuspenseWithAPlainFallback_When_ItsLabelChangesAsTheSuspenseWaits_Then_TheLastChildStartsInTheFirstSlot()
        {
            // Arrange & Act
            var reached = HalfASecondAfterTheLabelChanged(-1, V.Label(name: "waiting"), "b");

            // Assert
            Assert.That(reached, Is.EqualTo(0.5f).Within(0.05f));
        }

        private static int s_direction;
        private static StateUpdater<int> s_renderAgain;

        // Built in each render, so that a component among them renders with the family.
        private static Func<VNode[]> s_children;

        [Component(Compiler = false)]
        private static VNode FamilyOfChildren()
        {
            var (label, setLabel) = Hooks.UseState(s_firstLabel);
            var (shown, setShown) = Hooks.UseState(true);
            (s_setLabel, s_setShown) = (setLabel, setShown);
            (_, s_renderAgain) = Hooks.UseState(0);
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "family", initial: "gone", animate: label, exit: "gone", transition: Staggered(s_direction),
                            variants: new Dictionary<string, MotionVariant>
                            {
                                ["visible"] = "opacity-100", ["gone"] = new MotionVariant("opacity-50", Staggered(s_direction)),
                            },
                            children: s_children()),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        [Component(Compiler = false)]
        private static VNode TwoChildren() => V.Fragment(children: new[] { GrowingChild("a"), GrowingChild("b") });

        private static VNode[] AroundASuspense() => new VNode[]
        {
            GrowingChild("a"),
            V.Suspense(V.Label(name: "waiting"), new[] { GrowingChild("hidden"), V.Component(Reader, key: "reader") }),
            GrowingChild("b"),
        };

        // The family at rest with its Suspense waiting.
        private void MountWaiting(int direction, Func<VNode[]> children)
        {
            (s_direction, s_waits, s_firstLabel, s_children) = (direction, false, "gone", children);
            MountAtRest(FamilyOfChildren);
            s_waits = true;
            SetLabel("visible");
            Frame(2000);
            Frame(2000);
        }

        // The opacity of a 900 ms after the change, its slot being the second.
        private float OfTheFirst(Action change) => Of("a", change);

        private float Of(string name, Action change)
        {
            change();
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            for (var at = 0; at < 900; at += 100) Frame(100);
            return _window.rootVisualElement.Q(name).resolvedStyle.opacity;
        }

        [TestCase(1, "b")]
        [TestCase(-1, "a")]
        public void Given_AFamilyWhoseSuspenseWaits_When_ItIsRemoved_Then_TheChildAcrossTheSuspenseLeavesInTheSecondSlot(
            int direction, string second)
        {
            // Arrange
            MountWaiting(direction, AroundASuspense);
            var waiting = _window.rootVisualElement.Q("waiting");

            // Act
            var reached = Of(second, () => Commit(() => s_setShown.Invoke(false)));

            // Assert — NaN where the Suspense was not waiting.
            Assert.That(waiting == null ? float.NaN : reached, Is.EqualTo(0.5f).Within(0.05f));
        }

        private static readonly List<string> s_exited = new();

        private static readonly StyleTransitionConfig s_atOnce = new()
        {
            Type = TransitionType.Bezier, DurationSec = 0f, StaggerChildrenSec = 0.4f, StaggerDirection = -1,
        };

        private static VNode LeavingAtOnce(string name, string gone, params VNode[] children)
            => V.AnimatePresence(key: name, onExitComplete: () => s_exited.Add(name), children: s_shownFirst
                ? new VNode[]
                {
                    V.Motion(key: "motion", animate: "visible", exit: "gone", transition: s_atOnce, children: children,
                        variants: new Dictionary<string, MotionVariant>
                        {
                            ["visible"] = "opacity-100", ["gone"] = new MotionVariant(gone, s_atOnce),
                        }),
                }
                : Array.Empty<VNode>());

        [Component(Compiler = false)]
        private static VNode TwoLeavingAtOnce()
        {
            var (shown, setShown) = Hooks.UseState(true);
            (s_shownFirst, s_setShown) = (shown, setShown);
            return V.Div(children: new[]
            {
                LeavingAtOnce("family", "opacity-100", V.Motion(key: "child", transition: s_atOnce,
                    variants: new Dictionary<string, MotionVariant>
                    {
                        ["visible"] = "opacity-100", ["gone"] = new MotionVariant("opacity-0", s_atOnce),
                    })),
                LeavingAtOnce("other", "opacity-0"),
            });
        }

        [Test]
        public void Given_AReversedFamilyWhoseOnlyChildLeavesAtOnce_When_AnotherPresenceLeavesInItsCommit_Then_TheyCompleteInOrder()
        {
            // Arrange
            MountAtRest(TwoLeavingAtOnce);
            s_exited.Clear();

            // Act
            Commit(() => s_setShown.Invoke(false));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(",", s_exited), Is.EqualTo("family,other"));
        }

        // Its own exit takes a second and its last child's ends at 1.4 s, where the hidden child's would at 1.8 s.
        [Test]
        public void Given_AFamilyWhoseLastChildASuspenseHides_When_ItIsRemoved_Then_TheRemovalDoesNotWaitForTheHiddenChild()
        {
            // Arrange — the hidden child at the pose its exit leaves.
            (s_direction, s_waits, s_firstLabel) = (1, false, "visible");
            s_children = static () => new VNode[]
            {
                GrowingChild("a"), GrowingChild("b"),
                V.Suspense(V.Label(name: "waiting"), new[] { GrowingChild("hidden"), V.Component(Reader, key: "reader") }),
            };
            MountAtRest(FamilyOfChildren);
            s_waits = true;
            Commit(() => s_renderAgain.Invoke(1));
            Frame(FrameMs);
            var waiting = _window.rootVisualElement.Q("waiting");

            // Act
            Commit(() => s_setShown.Invoke(false));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            for (var at = 0; at < 1600; at += 100) Frame(100);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(waiting == null ? "nothing waited" : Second == null ? "removed" : "still there", Is.EqualTo("removed"));
        }

        [Test]
        public void Given_AReversedFamilyWithAChildAheadOfASuspense_When_ItsLabelChangesAsTheSuspenseWaits_Then_TheHiddenChildrenAreNotCounted()
        {
            // Arrange
            (s_waits, s_firstLabel) = (false, "gone");
            s_children = () => new VNode[]
            {
                GrowingChild("a"),
                V.Suspense(V.Label(name: "waiting"), new[] { GrowingChild("hidden"), V.Component(Reader, key: "reader") }),
                GrowingChild("b"),
            };
            MountAtRest(FamilyOfChildren);
            s_waits = true;

            // Act
            var reached = OfTheFirst(() => Commit(() => s_setLabel.Invoke("visible")));

            // Assert — NaN where no fallback shows.
            Assert.That(_window.rootVisualElement.Q("waiting") == null ? float.NaN : reached,
                Is.EqualTo(0.5f).Within(0.05f));
        }

        public enum TwoBelow { AComponent, AMemo, APortal }

        private static VNode HoldingTwo(TwoBelow below, VisualElement target)
        {
            switch (below)
            {
                case TwoBelow.AComponent: return V.Component(TwoChildren);
                case TwoBelow.AMemo: return V.Memoized(TwoChildren);
                case TwoBelow.APortal: return V.Portal(target, new[] { GrowingChild("a"), GrowingChild("b") });
                default: throw new ArgumentOutOfRangeException(nameof(below), below, null);
            }
        }

        [Test]
        public void Given_AReversedFamilyWithTwoChildrenBelowWhatItDeclares_When_ItsLabelChanges_Then_TheFirstStartsInTheSecondSlot(
            [Values] TwoBelow below)
        {
            // Arrange
            var target = new VisualElement();
            (s_firstLabel, s_children) = ("gone", () => new[] { HoldingTwo(below, target) });
            MountAtRest(FamilyOfChildren);
            _window.rootVisualElement.Add(target);
            ForcePanelUpdate(Panel);
            Frame(2000);

            // Act
            var reached = OfTheFirst(() => Commit(() => s_setLabel.Invoke("visible")));

            // Assert
            Assert.That(reached, Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_AReversedFamilyOfAComponentOfTwo_When_ItMounts_Then_TheFirstStartsInTheSecondSlot()
        {
            // Arrange
            (s_firstLabel, s_children) = ("visible", () => new VNode[] { V.Component(TwoChildren) });

            // Act
            var reached = OfTheFirst(() => Mount(FamilyOfChildren));

            // Assert
            Assert.That(reached, Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_AReversedFamilyOfAComponentOfTwo_When_ItIsRemoved_Then_TheFirstLeavesInTheSecondSlot()
        {
            // Arrange
            (s_firstLabel, s_children) = ("visible", () => new VNode[] { V.Component(TwoChildren) });
            MountAtRest(FamilyOfChildren);

            // Act
            var reached = OfTheFirst(() => Commit(() => s_setShown.Invoke(false)));

            // Assert
            Assert.That(reached, Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_AFamilyOfASuspense_When_ItMountsAsTheSuspenseWaits_Then_TheFallbackStartsInTheFirstSlot()
        {
            // Arrange
            (s_waits, s_firstLabel, s_family, s_waitingNode) = (true, "visible", Staggered(1), GrowingChild("waiting"));

            // Act
            Mount(FamilyOfASuspense);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            for (var at = 0; at < 500; at += 100) Frame(100);

            // Assert — NaN where no fallback shows.
            Assert.That(_window.rootVisualElement.Q("waiting")?.resolvedStyle.opacity ?? float.NaN,
                Is.EqualTo(0.5f).Within(0.05f));
        }

        private static VelvetTaskCompletionSource<int> s_read;

        // Waits from its mount on.
        [Component(Compiler = false)]
        private static VNode LateReader() => V.Label(text: "read " + Hooks.Use<int>(static _ => s_read.Task, 0));

        [Component(Compiler = false, Memoize = true)]
        private static VNode RowOfASuspense()
            => V.Div(children: new VNode[]
            {
                GrowingChild("a"), V.Suspense(V.Label(name: "waiting"), new VNode[] { V.Component(LateReader, key: "reader") }),
            });

        private static readonly VNode s_listOfASuspense = V.VirtualList(new[] { "row" }, item => item, itemHeight: 50f,
            renderer: item => V.Component(RowOfASuspense, key: item), overscan: 0);

        [Component(Compiler = false, Memoize = true)]
        private static VNode RowOf(string name) => V.Div(children: new[] { GrowingChild(name) });

        private static VNode ListOf(params string[] names) => V.VirtualList(names, item => item, itemHeight: 50f,
            renderer: item => V.Component(RowOf, item, key: item), overscan: 1);

        private static VNode s_list;

        [Component(Compiler = false)]
        private static VNode FamilyOfAList()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "family", animate: "visible", exit: "gone", transition: Staggered(1),
                            variants: new Dictionary<string, MotionVariant>
                            {
                                ["visible"] = "opacity-100", ["gone"] = new MotionVariant("opacity-50", s_linearSecond),
                            },
                            children: new[] { s_list, GrowingChild("b") }),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        // How much of its way back b has covered, ms after the family half way out is re-added with what before changes.
        // NaN where its exit was not part way.
        private float CoveredByTheChildAfterTheList(VNode list, Action before, int ms)
        {
            s_list = list;
            MountAtRest(FamilyOfAList);
            ShowRows();
            Remove();
            Frame(500);
            var reached = PartWay(Second.resolvedStyle.opacity);
            Commit(() =>
            {
                before();
                s_setShown.Invoke(true);
            });
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            for (var at = 0; at < ms; at += 100) Frame(100);
            return (Second.resolvedStyle.opacity - reached) / (1f - reached);
        }

        [Test]
        public void Given_AFamilyHalfWayOutWhoseRowIsToRetryItsSuspense_When_ItIsReAdded_Then_TheChildAfterTheRowStartsInTheSecondSlot()
        {
            // Arrange
            s_read = new VelvetTaskCompletionSource<int>();

            // Act
            var covered = CoveredByTheChildAfterTheList(s_listOfASuspense, () => s_read.TrySetResult(1), 900);

            // Assert — NaN where the row did not retry.
            Assert.That(_window.rootVisualElement.Q("waiting") == null ? covered : float.NaN,
                Is.EqualTo(0.5f).Within(0.05f));
        }

        [Test]
        public void Given_AFamilyHalfWayOut_When_ItIsReAddedWithASecondRow_Then_TheChildAfterTheRowsStartsInTheThirdSlot()
        {
            // Arrange & Act
            var covered = CoveredByTheChildAfterTheList(ListOf("a"), () => s_list = ListOf("a", "c"), 1300);

            // Assert — NaN where the second row is not there.
            Assert.That(_window.rootVisualElement.Q("c") == null ? float.NaN : covered, Is.EqualTo(0.5f).Within(0.05f));
        }

        // A key whose own exit is over in a tenth of a second and its child's in two.
        [Component(Compiler = false)]
        private static VNode LeavingAheadOfItsChild()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "b", name: "b", variants: s_poses, animate: "visible", exit: "gone", transition: s_transition,
                            onEnterComplete: s_countEntered, children: s_household),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        private float LeftAheadOfItsChild(TransitionType type)
        {
            s_transition = s_linearSecond;
            s_household = new VNode[]
            {
                V.Motion(name: "child", transition: s_linearSecond, variants: new Dictionary<string, MotionVariant>
                {
                    ["visible"] = "w-20", ["gone"] = new MotionVariant("w-10", s_twoSeconds),
                }),
            };
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["visible"] = new MotionVariant("opacity-100", Exit(type)),
                ["gone"] = new MotionVariant("opacity-0", new StyleTransitionConfig { DurationSec = 0.1f, Easing = EasingMode.Linear }),
            };
            MountAtRest(LeavingAheadOfItsChild);
            Remove();
            Frame(500);
            Frame(500);
            return Second.resolvedStyle.opacity;
        }

        [Test]
        public void Given_AKeyWhoseOwnExitHasEndedUnderItsChilds_When_ItIsReAdded_Then_ItComesBackFromItsExitPose(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var reached = LeftAheadOfItsChild(type);

            // Act
            ReAdd();
            Frame(500);

            // Assert — NaN where the exit had not ended.
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(reached == 0f ? 0.5f : float.NaN).Within(0.05f));
        }

        // b's enter from hidden, with a callback.
        [Component(Compiler = false)]
        private static VNode ReportingItsEnter()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "b", name: "b", variants: s_poses, initial: "hidden", animate: "visible", exit: "gone",
                            transition: s_transition, onEnterComplete: s_countEntered),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        // b in the delay of an exit that took the place of its enter of 2 s, part way.
        private float WaitingToLeaveMidEnter(TransitionType animate, TransitionType exit)
        {
            s_poses = Poses("opacity-0", "", "opacity-0", Exit(exit, delaySec: 0.5f));
            s_poses["visible"] = new MotionVariant("opacity-100", new StyleTransitionConfig
            {
                Type = animate, DurationSec = 2f, Easing = EasingMode.Linear, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
            });
            Mount(ReportingItsEnter);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(800);
            Remove();
            Frame(200);
            return PartWay(Second.resolvedStyle.opacity);
        }

        [Test]
        public void Given_AnExitWaitingInPlaceOfAnEnter_When_TheChildIsReAdded_Then_ItGoesOnInItsAnimatePosesOwnTime(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType animate,
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType exit)
        {
            // Arrange
            var reached = WaitingToLeaveMidEnter(animate, exit);

            // Act
            ReAdd();
            Frame(500);

            // Assert — NaN where the enter was not part way.
            Assert.That((Second.resolvedStyle.opacity - reached) / (1f - reached), Is.EqualTo(0.25f).Within(0.03f));
        }

        [Test]
        public void Given_AnExitWaitingInPlaceOfAnEnter_When_TheChildIsReAdded_Then_ItsEnterCompletesOnceItIsThere(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType animate,
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType exit)
        {
            // Arrange
            var reached = WaitingToLeaveMidEnter(animate, exit);
            s_entered = 0;

            // Act
            ReAdd();
            Frame(100);
            var underWay = s_entered;
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(float.IsNaN(reached) ? "not part way" : underWay + " then " + s_entered, Is.EqualTo("0 then 1"));
        }

        [TestCase(TransitionType.Bezier, 2f, 1000, 1000)]
        [TestCase(TransitionType.Bezier, 0.2f, 100, 100)]
        [TestCase(TransitionType.Spring, 2f, 1000, 1000)]
        [TestCase(TransitionType.Spring, 0.2f, 100, 100)]
        public void Given_AParentWhosePoseBlursItInATimeOfItsOwn_When_TheBlurHasEnded_Then_ItsChildrenStart(
            TransitionType type, float blurSec, long firstMs, long secondMs)
        {
            // Arrange
            s_parentThird = "blur-md";
            s_parentTransition = new StyleTransitionConfig
            {
                Type = type, DurationSec = 0.5f, When = TransitionWhen.BeforeChildren,
                PropertyOverrides = new[] { new StylePropertyTransition("filter", durationSec: blurSec) },
            };
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "opacity-0", ["visible"] = "opacity-0", ["third"] = "opacity-100",
            };
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);

            // Act
            SetLabel("third");
            Frame(firstMs);
            Frame(secondMs);
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0.3f).Within(0.05f));
        }

        // As in motion.dev, whose changed-props check leaves a value the two targets share to the animation it is in.
        [Test]
        public void Given_AFadeHalfWay_When_TheLabelChangesToAPoseOfTheSameOpacity_Then_TheFadeKeepsItsTime(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType enter,
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType change)
        {
            // Arrange
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0", "", ""));
            s_poses["visible"] = new MotionVariant("opacity-100", Exit(enter));
            s_poses["third"] = new MotionVariant("opacity-100 w-20", Exit(change));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(500);
            var reached = PartWay(Second.resolvedStyle.opacity);

            // Act
            SetLabel("third");
            Frame(250);

            // Assert — NaN where the enter was not part way.
            Assert.That(Second.resolvedStyle.opacity - reached, Is.EqualTo(0.25f).Within(0.03f));
        }

        [Test]
        public void Given_AFadeHalfWay_When_TheLabelChangesAtOnceToAPoseOfTheSameOpacity_Then_TheFadeRunsOn(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType enter)
        {
            // Arrange
            (s_staggerSec, s_poses) = (0f, Poses("opacity-0", "", ""));
            s_poses["visible"] = new MotionVariant("opacity-100", Exit(enter));
            s_poses["third"] = new MotionVariant("opacity-100 w-20", StyleTransitionConfig.None);
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(500);
            var reached = PartWay(Second.resolvedStyle.opacity);

            // Act
            SetLabel("third");
            Frame(250);

            // Assert — NaN where the enter was not part way.
            Assert.That(Second.resolvedStyle.opacity - reached, Is.EqualTo(0.25f).Within(0.03f));
        }

        [Test]
        public void Given_AnEnterWaitingForItsSlot_When_AnExitOmitsAValueOfIt_Then_TheValueStartsAtTheSlot(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType exit)
        {
            // Arrange
            s_poses = Poses("opacity-0 w-[0px]", "opacity-100 w-[80px]", "opacity-0", Exit(exit));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(300);
            var element = Second;

            // Act
            Remove();
            Frame(200);
            Frame(500);

            // Assert
            Assert.That(element.resolvedStyle.width, Is.EqualTo(40f).Within(4f));
        }

        // The enter's curve is at 0.52 three quarters of the way, where no keyword's is under 0.75 and the exit's own timing
        // would have the value at 0.38.
        // GREEN_ON_BASE(refactor): the rows are the ones the base runs, with the arrangement moved into WaitingOnACurve.
        [Test]
        public void Given_ADrivenEnterWaitingForItsSlot_When_AnExitOmitsAValueNoDriverReads_Then_ItPlaysOnTheEntersCurve(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType exit,
            [Values(Undriven.Blur, Undriven.Backdrop)] Undriven value, [Values] bool fromNone)
        {
            // Arrange
            var (before, after) = EndsOf(value);
            var element = WaitingOnACurve(Toggler, exit, fromNone ? "" : before, after, "");

            // Act
            Remove();
            Frame(200);
            Frame(750);

            // Assert
            Assert.That(WayOf(element, value), Is.EqualTo(0.52f).Within(0.05f));
        }

        // The second child, 300 ms into the half second its enter on a cubic-bezier of a second waits; its exit takes two.
        private VisualElement WaitingOnACurve(Func<VNode> component, TransitionType exit, string before, string after, string gone)
        {
            s_transition = new StyleTransitionConfig
            {
                Type = TransitionType.Bezier, DurationSec = 1f, BezierX1 = 0f, BezierY1 = 1f, BezierX2 = 1f, BezierY2 = 0f,
            };
            s_poses = Poses("opacity-0 " + before, "opacity-100 " + after, "opacity-0 " + gone, new StyleTransitionConfig
            {
                Type = exit, DurationSec = 2f, Easing = EasingMode.Linear,
                BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
            });
            Mount(component);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(300);
            return Second;
        }

        // On the enter's timing the value would be at 0.52.
        // GREEN_ON_BASE(characterization): the base plays a value the exit names on the exit's timing too.
        [Test]
        public void Given_ADrivenEnterWaitingForItsSlot_When_AnExitNamesAValueNoDriverReads_Then_ItPlaysInTheExitsSlot(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType exit,
            [Values(Undriven.Blur, Undriven.Backdrop)] Undriven value)
        {
            // Arrange
            var (before, after) = EndsOf(value);
            var element = WaitingOnACurve(Toggler, exit, before, after, after);

            // Act
            Remove();
            Frame(200);
            Frame(300);
            Frame(FrameMs);
            Frame(450);

            // Assert
            Assert.That(WayOf(element, value), Is.EqualTo(0.225f).Within(0.05f));
        }

        private static Action s_onLeft;

        // Toggler, with an element beside the children once they leave whose ref calls s_onLeft ahead of the commit's end.
        [Component(Compiler = false)]
        private static VNode TogglerWithARef()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(key: "children", staggerSec: s_staggerSec, children: shown
                    ? new[] { Child("a", "visible"), Child("b", "visible") }
                    : Array.Empty<VNode>()),
                shown ? null : V.Div(key: "left", refCallback: static _ =>
                {
                    s_onLeft();
                    return null;
                }),
            });
        }

        // GREEN_ON_BASE(characterization): the base lands the value too as the child leaves the panel.
        [Test]
        public void Given_ADrivenEnterWaitingForItsSlot_When_TheChildIsTakenOffThePanelAsTheExitCommits_Then_TheValueItOmitsLands(
            [Values(Undriven.Blur, Undriven.Backdrop)] Undriven value)
        {
            // Arrange
            var (before, after) = EndsOf(value);
            var element = WaitingOnACurve(TogglerWithARef, TransitionType.Tween, before, after, "");
            s_onLeft = element.RemoveFromHierarchy;

            // Act
            Commit(() => s_setShown.Invoke(false));

            // Assert — NaN where it is still on the panel.
            Assert.That(element.panel == null ? WayOf(element, value) : float.NaN, Is.EqualTo(1f).Within(0.001f));
        }

        [Test]
        public void Given_AnEnterMountedOffAPanel_When_ItsRootIsAttached_Then_ItStartsWhereItsOwnSizePutsIt(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            (s_transition, s_className) = (Exit(type), "w-[84px]");
            s_poses = Poses("translate-x-[calc(100%+16px)]", "translate-x-[0px]", "");
            var root = new VisualElement();
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(Panel, UseFrameFakeClockHost.ReadFakeClock);
            MotionClock.RetainMount();
            _retained = true;
            _mounted = V.Mount(root, V.Component(Standalone, key: "root"), new MountOptions { MotionClock = new PanelClock() });

            // Act
            _window.rootVisualElement.Add(root);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);

            // Assert
            Assert.That(Second.resolvedStyle.translate.x, Is.EqualTo(100f).Within(4f));
        }

        private static Animator s_animator;

        [Component(Compiler = false)]
        private static VNode Scoped()
        {
            (_, s_animator) = Hooks.UseAnimate();
            return Toggler();
        }

        // A second child at rest at an opacity of 1, half way to another through an Animator.
        private float ScopedHalfWay(string third, string gone, TransitionType type)
        {
            (s_staggerSec, s_transition) = (0f, Exit(type));
            s_poses = Poses("", "opacity-100", gone, Exit(type));
            s_poses["third"] = new MotionVariant(third, Exit(type));
            MountAtRest(Scoped);
            s_animator.Animate(Second, new AnimateValues { Opacity = new[] { 1f, 0f } }, s_linearSecond);
            for (var ms = 0; ms < 500; ms += 10) Frame(10);
            return PartWay(Second.resolvedStyle.opacity);
        }

        // As in motion.dev, where an animation of a value stops the one that moves it and goes on from there.
        [Test]
        public void Given_AnAnimatorHalfWay_When_AnExitNamesTheValue_Then_TheExitTakesItFromThere(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type,
            [Values("opacity-0", "opacity-100")] string gone)
        {
            // Arrange
            var reached = ScopedHalfWay("", gone, type);
            var element = Second;

            // Act
            Remove();
            Frame(500);

            // Assert — NaN where the animator was not part way, or the child has left.
            var end = gone == "opacity-0" ? 0f : 1f;
            Assert.That(element.panel == null ? float.NaN : element.resolvedStyle.opacity,
                Is.EqualTo((reached + end) / 2f).Within(0.03f));
        }

        [Test]
        public void Given_AnAnimatorHalfWay_When_ALabelChangeNamesTheValue_Then_TheChangeTakesItFromThere(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var reached = ScopedHalfWay("opacity-90", "", type);

            // Act
            SetLabel("third");
            Frame(500);

            // Assert — NaN where the animator was not part way.
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo((reached + 0.9f) / 2f).Within(0.03f));
        }

        [Component(Compiler = false)]
        private static VNode Reporting()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "b", name: "b", variants: s_poses, animate: "visible", exit: "gone", transition: s_transition,
                            onEnterComplete: () => s_entered++),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        [Test]
        public void Given_AnExitHalfWay_When_TheChildIsReAdded_Then_ItsEnterCompletesOnceItIsBack(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            (s_transition, s_poses) = (Exit(type), Poses("", "opacity-100", "opacity-0", Exit(type)));
            MountAtRest(Reporting);
            Remove();
            Frame(500);
            s_entered = 0;

            // Act
            ReAdd();
            Frame(100);
            var underWay = s_entered;
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(underWay + " then " + s_entered, Is.EqualTo("0 then 1"));
        }

        [TestCase(TransitionType.Spring, "w-0")]
        [TestCase(TransitionType.Bezier, "w-0")]
        [TestCase(TransitionType.Bezier, "w-[0px]")]
        [TestCase(TransitionType.Tween, "w-0")]
        [TestCase(TransitionType.Tween, "w-[0px]")]
        public void Given_APopLayoutChild_When_ItsExitMovesTheWidth_Then_ItKeepsTheWidthItIsPinnedAt(
            TransitionType type, string narrow)
        {
            // Arrange
            (s_mode, s_transition) = (AnimatePresenceMode.PopLayout, Exit(type));
            s_poses = Poses("", "w-[80px] opacity-100", narrow + " opacity-0", Exit(type));
            MountAtRest(Toggler);
            var element = Second;

            // Act
            Remove();
            PassSlot(200);

            // Assert — NaN where the exit is not under way.
            Assert.That(element.resolvedStyle.opacity < 0.95f ? element.resolvedStyle.width : float.NaN, Is.EqualTo(80f).Within(0.01f));
        }

        [TestCase("opacity-100", "!opacity-0")]
        [TestCase("!opacity-100", "opacity-0")]
        [TestCase("!opacity-100", "!opacity-0")]
        public void Given_APoseOfAnImportantUtility_When_ATweenPlaysHalfOfItsExit_Then_TheOpacityIsHalfWay(
            string visible, string gone)
        {
            // Arrange
            s_poses = Poses("", visible, gone);
            MountAtRest(Toggler);
            var element = Second;

            // Act
            Remove();
            PassSlot(500);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.5f).Within(0.05f));
        }

        // GREEN_ON_BASE(characterization): the base ends at the value too, and is wrong only on the way from one.
        [Test]
        public void Given_ALabelOfAnImportantUtility_When_TheTweenToItHasEnded_Then_ItsValueStands()
        {
            // Arrange
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "", ["visible"] = "!opacity-100", ["third"] = "!opacity-50", ["gone"] = "",
            };
            MountAtRest(Toggler);

            // Act
            SetLabel("third");
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0.5f).Within(0.01f));
        }

        [TestCase("app-gone")]
        [TestCase("invisible")]
        public void Given_AParentWhosePoseOnlyHidesIt_When_ItHasPlayed_Then_ItsChildrenStart(string hiding)
        {
            // Arrange
            AttachSheet(".app-gone { visibility: hidden; }");
            s_parentThird = hiding;
            s_parentTransition = new StyleTransitionConfig
            {
                Type = TransitionType.Bezier, DurationSec = 1f, When = TransitionWhen.BeforeChildren,
            };
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "opacity-0", ["visible"] = "opacity-0", ["third"] = "opacity-100",
            };
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);

            // Act
            SetLabel("third");
            Frame(1000);
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0.3f).Within(0.05f));
        }

        // As in motion.dev, where a value the exit's target omits is left alone.
        [Test]
        public void Given_APoseOfAnApplicationsClass_When_AnExitOfAnotherIsHalfWay_Then_AValueTheExitOmitsHasNotMoved(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            AttachSheet(".app-gone { opacity: 0; } .app-open { opacity: 1; letter-spacing: 10px; }");
            s_poses = Poses("", "app-open", "app-gone", Exit(type));
            MountAtRest(Toggler);
            var element = Second;

            // Act
            Remove();
            PassSlot(type == TransitionType.Spring ? 120 : 500);

            // Assert — NaN where the exit is not part way.
            Assert.That(float.IsNaN(PartWay(element.resolvedStyle.opacity)) ? float.NaN : element.resolvedStyle.letterSpacing,
                Is.EqualTo(10f), "opacity " + element.resolvedStyle.opacity + " of " + string.Join(" ", element.GetClasses()));
        }

        [Test]
        public void Given_AnApplicationsClassOfTheMotionsOwn_When_APoseGivesTheSameValue_Then_ThePosesShows(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            AttachSheet(".app-faint { opacity: 0.2; } .app-solid { opacity: 0.8; }");
            (s_transition, s_className, s_poses) = (Exit(type), "app-solid", Poses("", "app-faint", ""));

            // Act
            MountAtRest(Standalone);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(0.001f));
        }

        [Test]
        public void Given_AnApplicationsClassOfAKeywordAndALength_When_ThePlayToItWaits_Then_TheKeywordIsSetAndTheLengthIsNot(
            [Values] Play play, [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            AttachSheet(".app-lifted { position: absolute; letter-spacing: 10px; }");

            // Act
            var element = Waiting(play, type, "", "app-lifted");

            // Assert — NaN where the keyword waits.
            Assert.That(element.resolvedStyle.position == Position.Absolute ? element.resolvedStyle.letterSpacing : float.NaN,
                Is.EqualTo(0f));
        }

        // GREEN_ON_BASE(characterization): the base leaves the class whole. Have SetPartsAtOnce hide the values of a class the
        // Motion's own className names and this reddens: the position falls to relative.
        [Test]
        public void Given_APoseNamingAClassOfTheMotionsOwn_When_ThePlayAwayFromItWaits_Then_TheKeywordOfTheClassStays(
            [Values] Play play, [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            AttachSheet(".app-lifted { position: absolute; letter-spacing: 10px; }");
            s_className = "app-lifted";

            // Act
            var element = Waiting(play, type, "app-lifted", "");

            // Assert
            Assert.That(element.resolvedStyle.position, Is.EqualTo(Position.Absolute));
        }

        // GREEN_ON_BASE(characterization): the base has what the exit leaves of the enter's class head for rest too.
        [TestCase(TransitionType.Tween)]
        [TestCase(TransitionType.Spring)]
        [TestCase(TransitionType.Bezier)]
        public void Given_AnEnterNotSwappedYet_When_AnExitMovesOneValueOfAnApplicationsClass_Then_TheOthersHeadForRest(
            TransitionType exit)
        {
            // Arrange
            AttachSheet(".app-wide { padding-left: 40px; letter-spacing: 10px; } .app-lopsided { padding-left: 10px; }");
            s_poses = Poses("opacity-0 app-wide", "opacity-100", "opacity-0 app-lopsided", Exit(exit));
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(100);
            var element = Second;

            // Act
            Remove();
            Frame(300);
            Frame(400);

            // Assert
            Assert.That(element.resolvedStyle.letterSpacing, Is.EqualTo(10f * (1f - 0.308f)).Within(0.25f));
        }

        [TestCase(TransitionType.Tween)]
        [TestCase(TransitionType.Bezier)]
        public void Given_APoseThatSkews_When_ThePlayToItIsHalfWay_Then_TheScaleOfAnApplicationsClassIsHalfWay(
            TransitionType type)
        {
            // Arrange
            AttachSheet(".app-big { scale: 1.5 1.5; }");
            var element = Waiting(Play.LabelChange, Exit(type), "", "skew-x-6 app-big");

            // Act
            PassSlot(500);

            // Assert — NaN where the skew is not drawn.
            var skewed = AuthoredTransform.TryGetSkew(element, out _, out _);
            Assert.That(skewed ? AuthoredTransform.Scale(element).value.value.x : float.NaN, Is.EqualTo(1.25f).Within(0.03f));
        }

        // A Bezier starts at its slot, and a Tween at the frame past it.
        // GREEN_ON_BASE(characterization): the base reads a bundled scale on both axes too. Have ScaleHolders.AddSheet give the
        // factor to x alone and this reddens: the other axis starts from 1.
        [TestCase(TransitionType.Tween, 500)]
        [TestCase(TransitionType.Bezier, 396)]
        public void Given_APoseThatSkewsAndScalesOneAxis_When_ThePlayToItIsHalfWay_Then_TheOtherAxisIsHalfWayToRest(
            TransitionType type, int ms)
        {
            // Arrange
            var element = Waiting(Play.LabelChange, Exit(type), "scale-150", "skew-x-6 scale-x-50");

            // Act
            PassSlot(ms);

            // Assert — NaN where the skew is not drawn.
            var skewed = AuthoredTransform.TryGetSkew(element, out _, out _);
            Assert.That(skewed ? AuthoredTransform.Scale(element).value.value.y : float.NaN, Is.EqualTo(1.25f).Within(0.03f));
        }

        // The engine caches a computed style by the rules matched, and each pair of copies matches rules of the same places.
        [Test]
        public void Given_TwoClassesOfAnApplicationsInTurn_When_TheChangeBackWaits_Then_TheValueHoldsWhereItShows()
        {
            // Arrange
            AttachSheet(".app-open { position: absolute; opacity: 1; } .app-closed { position: relative; opacity: 0; }");
            s_poses = Poses("app-closed", "app-open", "");
            Mount(Labelled);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            SetLabel("visible");
            Frame(300);
            Frame(2000);
            Frame(2000);

            // Act
            SetLabel("hidden");
            Frame(300);

            // Assert — NaN where the keyword waits.
            Assert.That(Second.resolvedStyle.position == Position.Relative ? Second.resolvedStyle.opacity : float.NaN,
                Is.EqualTo(1f).Within(0.001f));
        }

        public enum SheetChange
        {
            Swapped,
            Added,
            Removed,
        }

        [Test]
        public void Given_APoseOverAClassOfTheMotionsOwn_When_TheStylesheetsAboveItChange_Then_ThePoseShowsWhatTheyGiveIt(
            [Values] SheetChange change, [Values] bool between)
        {
            // Arrange
            AttachSheet(".app-faint { opacity: 0.2; } .app-solid { opacity: 0.8; }");
            var first = _applicationSheet;
            AttachSheet(".app-faint { opacity: 0.4; } .app-solid { opacity: 0.9; }");
            var second = _applicationSheet;
            (s_className, s_poses) = ("app-solid", Poses("", "app-faint", ""));
            Panel.visualTree.styleSheets.Remove(first);
            Panel.visualTree.styleSheets.Remove(second);
            Mount(Toggler);
            var holder = between ? _window.rootVisualElement.Q("app-room") : Panel.visualTree;
            using var restoring = new Restoring(() =>
            {
                holder.styleSheets.Remove(first);
                UnityEngine.Object.DestroyImmediate(first);
            });
            holder.styleSheets.Add(first);
            if (change == SheetChange.Removed) holder.styleSheets.Add(second);
            ForcePanelUpdate(Panel);
            Frame(2000);
            Frame(2000);
            var before = Second.resolvedStyle.opacity;

            // Act
            if (change != SheetChange.Added) holder.styleSheets.Remove(change == SheetChange.Removed ? second : first);
            if (change != SheetChange.Removed) holder.styleSheets.Add(second);
            Frame(FrameMs);
            Frame(FrameMs);

            // Assert
            Assert.That($"{before:0.0} then {Second.resolvedStyle.opacity:0.0}",
                Is.EqualTo(change == SheetChange.Removed ? "0.4 then 0.2" : "0.2 then 0.4"));
        }

        [Test]
        public void Given_AnExitToAClassOfTheMotionsOwn_When_TheChildIsReAddedMidway_Then_ItComesBackToItsPose()
        {
            // Arrange
            AttachSheet(".app-lit { opacity: 1; } .app-dim { opacity: 0.2; }");
            (s_className, s_poses) = ("app-dim", Poses("", "app-lit", "app-dim"));
            MountAtRest(Toggler);
            Remove();
            PassSlot(500);
            var reached = Second.resolvedStyle.opacity;

            // Act
            ReAdd();
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(reached > 0.9f ? float.NaN : Second.resolvedStyle.opacity, Is.EqualTo(1f).Within(0.001f));
        }

        [Test]
        public void Given_APoseOverAClassOfTheMotionsOwn_When_AnExitMovesAnotherValue_Then_ThePoseStillShows(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            AttachSheet(".app-faint { opacity: 0.2; } .app-solid { opacity: 0.8; }");
            (s_className, s_poses) = ("app-solid", Poses("", "app-faint", "translate-y-4", Exit(type)));
            MountAtRest(Toggler);
            var element = Second;

            // Act
            Remove();
            PassSlot(type == TransitionType.Spring ? 120 : 500);

            // Assert — NaN where the exit has moved nothing.
            Assert.That(element.resolvedStyle.translate.y > 0f ? element.resolvedStyle.opacity : float.NaN,
                Is.EqualTo(0.2f).Within(0.001f));
        }

        private static string s_gesture;

        // b, whose className s_setLabel gives.
        [Component(Compiler = false)]
        private static VNode Classed()
        {
            var (className, setClassName) = Hooks.UseState(s_className);
            s_setLabel = setClassName;
            return V.Motion(name: "b", className: className, variants: s_poses, initial: "hidden", animate: "visible",
                transition: s_transition, whileHoverClass: s_gesture);
        }

        [Test]
        public void Given_AKeywordSetAheadOfAnEntersDelay_When_TheMotionRendersAgainInTheDelay_Then_ItStaysSet(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            AttachSheet(".app-lifted { position: absolute; } .app-placed { position: relative; }");
            (s_className, s_gesture, s_transition) = ("app-placed", null, Exit(type, 0.5f));
            s_poses = Poses("opacity-0", "opacity-100 app-lifted", "");
            Mount(Classed);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            var before = Second.resolvedStyle.position;

            // Act
            SetLabel("app-placed p-1");

            // Assert
            Assert.That($"{before} then {Second.resolvedStyle.position}", Is.EqualTo("Absolute then Absolute"));
        }

        [Test]
        public void Given_APoseOverAClassOfTheMotionsOwn_When_ThePointerIsOverIt_Then_ItsHoverClassShowsOverThePose()
        {
            // Arrange
            AttachSheet(".app-lit { opacity: 0.5; } .app-faint { opacity: 0.2; } .app-solid { opacity: 0.8; }");
            (s_className, s_gesture, s_transition) = ("app-solid", "app-lit", s_linearSecond);
            s_poses = Poses("", "app-faint", "");
            MountAtRest(Classed);
            var before = Second.resolvedStyle.opacity;

            // Act
            using (var over = PointerOverEvent.GetPooled()) Second.SimulateEvent(over);
            Frame(FrameMs);

            // Assert
            Assert.That($"{before:0.0} then {Second.resolvedStyle.opacity:0.0}", Is.EqualTo("0.2 then 0.5"));
        }

        // b, leaving as s_setShown says.
        [Component(Compiler = false)]
        private static VNode GesturedLeaving()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.AnimatePresence(children: shown
                ? new VNode[]
                {
                    V.Motion(key: "b", name: "b", variants: s_poses, animate: "visible", exit: "gone", transition: s_transition,
                        enterOnMount: false, whileHoverClass: s_gesture),
                }
                : Array.Empty<VNode>());
        }

        // blur: of no channel a driver has, which so lands with the exit's pose.
        [Test]
        public void Given_AHoveredMotion_When_ItExitsToAnInlineValueOfAPose_Then_ItGoesFromTheHoversToTheExits(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values] bool blur)
        {
            // Arrange
            s_gesture = blur ? "blur-[16px]" : "opacity-[0.5]";
            s_poses = Poses("", "opacity-[1] blur-[0px]", blur ? "opacity-[1] blur-[8px]" : "opacity-[0] blur-[0px]", Exit(type));
            MountAtRest(GesturedLeaving);
            var element = Second;
            Send<PointerOverEvent>(element);
            Frame(2000);
            var hovered = blur ? Blur(element) / 16f : element.resolvedStyle.opacity / 0.5f;

            // Act
            Remove();
            Frame(FrameMs);
            Frame(950);

            // Assert — NaN where the hover did not show.
            var shown = blur ? Blur(element) - 8f : element.resolvedStyle.opacity;
            Assert.That(Math.Abs(hovered - 1f) < 1e-3f ? shown / (blur ? 8f : 0.5f) : float.NaN, Is.EqualTo(0f).Within(0.2f));
        }

        [TestCase("opacity-[0.5]", "opacity-[1]", "opacity-[0]", 0.25f)]
        [TestCase("scale-[2]", "scale-[1]", "scale-[0]", 1f)]
        [TestCase("scale-x-[2]", "scale-[1]", "scale-[0]", 1f)]
        [TestCase("translate-x-[40px]", "translate-x-[10px]", "translate-x-[0px]", 20f)]
        [TestCase("w-[200px]", "w-[100px]", "w-[0px]", 100f)]
        public void Given_AMotionAHoverMoves_When_ABezierExitIsHalfWay_Then_ItIsHalfWayFromTheHoversToTheExits(
            string hover, string pose, string gone, float halfWay)
        {
            // Arrange
            (s_gesture, s_poses) = (hover, Poses("", pose, gone, Exit(TransitionType.Bezier)));
            MountAtRest(GesturedLeaving);
            Send<PointerOverEvent>(Second);
            Frame(2000);

            // Act
            Remove();
            Frame(500);

            // Assert — NaN where the child has left already.
            var style = Second?.resolvedStyle;
            var shown = style == null ? float.NaN : hover[0] switch
            {
                'o' => style.opacity, 's' => style.scale.value.x, 't' => style.translate.x, _ => style.width,
            };
            Assert.That(shown / halfWay, Is.EqualTo(1f).Within(0.1f));
        }

        private VisualElement HoveredLeaving(TransitionType type)
        {
            s_gesture = "opacity-[0.5]";
            s_poses = Poses("", "opacity-[1]", "opacity-[0]", Exit(type));
            MountAtRest(GesturedLeaving);
            Send<PointerOverEvent>(Second);
            Frame(2000);
            return Second;
        }

        [Test]
        public void Given_AHoveredMotionPartWayOut_When_ItComesBack_Then_ItGoesBackToTheHovers(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var element = HoveredLeaving(type);
            Remove();
            Frame(500);
            var left = element.resolvedStyle.opacity;

            // Act
            ReAdd();
            Frame(2000);
            Frame(2000);

            // Assert — NaN where the exit had not taken it below the hover's.
            Assert.That(left < 0.45f ? element.resolvedStyle.opacity : float.NaN, Is.EqualTo(0.5f).Within(0.01f));
        }

        [Test]
        public void Given_AHoveredMotionPartWayOut_When_TheHoverEnds_Then_ItGoesOnToTheExits(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            var element = HoveredLeaving(type);
            var hovered = element.resolvedStyle.opacity;
            Remove();
            Frame(500);

            // Act
            Send<PointerOutEvent>(element);
            Frame(430);

            // Assert — NaN where the hover did not show.
            Assert.That(Math.Abs(hovered - 0.5f) < 1e-3f ? element.resolvedStyle.opacity : float.NaN, Is.EqualTo(0f).Within(0.1f));
        }

        // b, leaving as s_setShown says, over a child whose exit outlasts its own.
        [Component(Compiler = false)]
        private static VNode LeavingOverALongerExit()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.AnimatePresence(children: shown
                ? new VNode[]
                {
                    V.Motion(key: "b", name: "b", variants: s_poses, animate: "visible", exit: "gone", transition: s_transition,
                        enterOnMount: false, children: new VNode[]
                        {
                            V.Motion(name: "child", variants: new Dictionary<string, MotionVariant>
                            {
                                ["visible"] = "opacity-[1]",
                                ["gone"] = new MotionVariant("opacity-[0]", new StyleTransitionConfig { DurationSec = 9f }),
                            }, enterOnMount: false),
                        }),
                }
                : Array.Empty<VNode>());
        }

        // GREEN_ON_BASE(characterization): the base shows the pose's opacity again too, whichever exit it comes back with.
        [TestCase("scale-[0.5]")]
        [TestCase(null)]
        public void Given_AMotionWhoseExitEndedAheadOfItsChilds_When_ItComesBackWithAnotherExit_Then_TheOldOneLetsItGo(string other)
        {
            // Arrange
            s_poses = Poses("", "opacity-[1]", "opacity-[0]", Exit(TransitionType.Tween));
            MountAtRest(LeavingOverALongerExit);
            var element = Second;
            Remove();
            Frame(1000);
            Frame(500);
            var ended = !_mounted.Root.Reconciler.Context.StyleAnimationScheduler.IsExiting(element)
                && element.resolvedStyle.opacity < 0.01f && element.panel != null;
            if (other == null) s_poses = new Dictionary<string, MotionVariant> { ["hidden"] = "", ["visible"] = "opacity-[1]" };
            else s_poses = Poses("", "opacity-[1]", other, Exit(TransitionType.Tween));

            // Act
            ReAdd();
            Frame(2000);

            // Assert — NaN where the exit was not over with its element still there.
            Assert.That(ended ? element.resolvedStyle.opacity : float.NaN, Is.EqualTo(1f).Within(0.01f));
        }

        [TestCase("", "app-soft")]
        [TestCase("app-soft", "")]
        public void Given_AMotionBlurredOnAFilterTransitionOfItsOwn_When_APoseWhoseClassBlursItMoreComesOrGoes_Then_ItGoesFromTheOneToTheOther(
            string from, string to)
        {
            // Arrange
            AttachSheet(".app-soft { filter: blur(10px); }");
            (s_className, s_transition) = ("blur-[2px] transition-filter duration-1000 ease-linear", StyleTransitionConfig.None);
            s_poses = Poses(from, to, "");
            MountAtRest(Gestured);

            // Act
            SetLabel("visible");
            Frame(500);

            // Assert
            Assert.That(Blur(Second), Is.EqualTo(6f).Within(0.4f));
        }

        private const string SlowFilter = "transition-filter duration-1000 ease-linear";

        [TestCase("blur-[2px]", "app-soft")]
        [TestCase("app-soft", "blur-[2px]")]
        public void Given_APoseOfABlur_When_TheNextGivesAnotherByARule_Then_ItGoesFromTheOneToTheOther(string from, string to)
        {
            // Arrange
            AttachSheet(".app-soft { filter: blur(10px); }");
            (s_className, s_transition, s_poses) = (SlowFilter, StyleTransitionConfig.None, Poses(from, to, ""));
            MountAtRest(Gestured);

            // Act
            SetLabel("visible");
            Frame(500);

            // Assert
            Assert.That(Blur(Second), Is.EqualTo(6f).Within(0.4f));
        }

        // A timing of its own for the filter, which has Velvet's tween run a change of it on a Tween.
        [TestCase("blur-[2px]", "app-soft")]
        [TestCase("app-soft", "blur-[2px]")]
        public void Given_ATweenWithATimingOfTheFilters_When_ItsPoseGivesAnotherBlurByARule_Then_ItGoesFromTheOneToTheOther(
            string from, string to)
        {
            // Arrange
            AttachSheet(".app-soft { filter: blur(10px); }");
            (s_className, s_poses) = ("", Poses(from, to, ""));
            s_transition = new StyleTransitionConfig
            {
                DurationSec = 2f, Easing = EasingMode.Linear,
                PropertyOverrides = new[] { new StylePropertyTransition("filter", durationSec: 1f, easing: EasingMode.Linear) },
            };
            MountAtRest(Gestured);

            // Act
            SetLabel("visible");
            Frame(FrameMs);
            Frame(500);

            // Assert
            Assert.That(Blur(Second), Is.EqualTo(6f).Within(0.5f));
        }

        private void SetClassName(string className)
        {
            s_className = className;
            Commit(() => s_render.Invoke(1));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
        }

        [Test]
        public void Given_AMotionAtAPoseWhoseClassBlursIt_When_ItsOwnBlurUnderneathGoes_Then_NothingChanges()
        {
            // Arrange
            AttachSheet(".app-soft { filter: blur(10px); }");
            (s_className, s_poses) = ("blur-[2px] " + SlowFilter, Poses("app-soft", "", ""));
            MountAtRest(Gestured);
            var before = Blur(Second);

            // Act
            SetClassName(SlowFilter);
            Frame(500);

            // Assert — NaN where the pose did not show.
            Assert.That(Math.Abs(before - 10f) < 0.01f ? Blur(Second) : float.NaN, Is.EqualTo(10f).Within(0.01f));
        }

        [TestCase("blur-[2px]", "app-soft")]
        [TestCase("app-soft", "blur-[2px]")]
        public void Given_ABlurOfTheMotionsOwn_When_OneOfARuleTakesItsPlaceInTheClassName_Then_ItGoesFromTheOneToTheOther(
            string from, string to)
        {
            // Arrange
            AttachSheet(".app-soft { filter: blur(10px); }");
            (s_className, s_poses) = (from + " " + SlowFilter, Poses("", "", ""));
            MountAtRest(Gestured);

            // Act
            SetClassName(to + " " + SlowFilter);
            Frame(500);

            // Assert
            Assert.That(Blur(Second), Is.EqualTo(6f).Within(0.4f));
        }

        [Test]
        public void Given_AHoverVariantsBlurOverOneOfARule_When_TheHoverEnds_Then_ItGoesFromTheOneToTheOther()
        {
            // Arrange
            AttachSheet(".app-soft { filter: blur(10px); }");
            (s_className, s_poses) = ("app-soft hover:blur-[2px] " + SlowFilter, Poses("", "", ""));
            MountAtRest(Gestured);
            Send<PointerOverEvent>(Second);
            Frame(2000);
            var hovered = Blur(Second);

            // Act
            Send<PointerOutEvent>(Second);
            Frame(500);

            // Assert — NaN where the hover did not show.
            Assert.That(Math.Abs(hovered - 2f) < 0.01f ? Blur(Second) : float.NaN, Is.EqualTo(6f).Within(0.4f));
        }

        // b, whose change of pose a sibling that never loads gives up.
        [Component(Compiler = false)]
        private static VNode GivenUp()
        {
            var (label, setLabel) = Hooks.UseState("hidden");
            s_setLabel = setLabel;
            return V.Div(children: new VNode[]
            {
                V.Motion(name: "b", className: s_className, variants: s_poses, animate: label, transition: s_linearSecond,
                    enterOnMount: false),
                label == "hidden" ? null : V.Component(NeverLoads, key: "reader"),
            });
        }

        [Component(Compiler = false)]
        private static VNode NeverLoads()
            => V.Label(text: $"{Hooks.Use<int>(static _ => new VelvetTaskCompletionSource<int>().Task, 1)}");

        [Test]
        public void Given_APoseOverAClassOfTheMotionsOwn_When_ARenderThatChangesThePoseIsGivenUp_Then_ThePoseStillShows()
        {
            // Arrange
            AttachSheet(".app-faint { opacity: 0.2; } .app-lit { opacity: 0.5; } .app-solid { opacity: 0.8; }");
            (s_className, s_poses) = ("app-solid", Poses("app-faint", "app-lit", ""));
            MountAtRest(GivenUp);
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning,
                new System.Text.RegularExpressions.Regex("no Suspense boundary"));

            // Act
            SetLabel("visible");
            Frame(FrameMs);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(0.001f));
        }

        private static VNode Tile(string gone)
        {
            var poses = new Dictionary<string, MotionVariant> { ["visible"] = "app-lit" };
            if (gone != null) poses["gone"] = new MotionVariant(gone, s_linearSecond);
            return V.Motion(name: "a", className: "app-dim", variants: poses, transition: s_linearSecond);
        }

        [Test]
        public void Given_AnExitOfAMotionInAChildToAClassOfItsOwn_When_TheChildIsReAddedMidway_Then_ItComesBackToItsPose()
        {
            // Arrange
            AttachSheet(".app-lit { opacity: 1; } .app-dim { opacity: 0.2; }");
            (s_direction, s_firstLabel, s_children) = (1, "visible", static () => new[] { Tile("app-dim") });
            MountAtRest(FamilyOfChildren);
            Remove();
            Frame(500);
            var reached = _window.rootVisualElement.Q("a").resolvedStyle.opacity;

            // Act
            ReAdd();
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(reached > 0.9f ? float.NaN : _window.rootVisualElement.Q("a").resolvedStyle.opacity,
                Is.EqualTo(1f).Within(0.001f));
        }

        [Component(Compiler = false)]
        private static VNode LeavingAroundATile()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "b", name: "b", variants: s_poses, animate: "visible", exit: "gone", transition: s_linearSecond,
                            children: new[] { Tile(null) }),
                    }
                    : Array.Empty<VNode>()),
            });
        }

        // GREEN_ON_BASE(characterization): the base ranks no pose's class. Have MotionPoseSheets.MarkOf give every copy one mark and
        // this reddens: the copy the child leaves by reaches the Motion.
        [Test]
        public void Given_AMotionOfAPoseInAChild_When_TheChildLeavesToAClassOfTheMotionsOwn_Then_TheMotionStaysAtItsPose()
        {
            // Arrange
            AttachSheet(".app-dim { opacity: 0.2; } .app-lit { opacity: 1; }");
            s_poses = Poses("", "app-lit", "app-dim");
            MountAtRest(LeavingAroundATile);

            // Act
            Remove();
            Frame(500);

            // Assert — NaN where the child has not left part way.
            Assert.That(Second.resolvedStyle.opacity > 0.9f ? float.NaN : _window.rootVisualElement.Q("a").resolvedStyle.opacity,
                Is.EqualTo(1f).Within(0.001f));
        }

        [Test]
        public void Given_AnApplicationsClassOfTheMotionsOwn_When_APoseNamesAnotherAsImportant_Then_ThePosesShows()
        {
            // Arrange
            AttachSheet(".app-faint { opacity: 0.2; } .app-solid { opacity: 0.8; }");
            (s_className, s_poses) = ("app-solid", Poses("", "!app-faint", ""));

            // Act
            MountAtRest(Standalone);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(0.001f));
        }

        // GREEN_ON_BASE(characterization): the base takes the whole class off. Have MotionPoseSheets.ShowPart keep a class under the
        // name the pose gives it and this reddens: the class left on for its spacing shows over the exit's.
        [Test]
        public void Given_APoseOfAnApplicationsClass_When_AnExitNamesAnotherAsImportant_Then_TheExitMovesTheValue()
        {
            // Arrange
            AttachSheet(".app-faint { opacity: 0.2; } .app-solid { opacity: 0.8; letter-spacing: 10px; }");
            s_poses = Poses("", "app-solid", "!app-faint");
            MountAtRest(Toggler);
            var element = Second;

            // Act
            Remove();
            PassSlot(500);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.5f).Within(0.05f),
                string.Join(" ", element.GetClasses()));
        }

        // A child an Animator moves from 0 to 100 along one axis over a second, half a second before its label moves it to 40
        // along the other.
        private AnimateControls ScopedAcross(bool movesY, TransitionType type)
        {
            (s_staggerSec, s_transition) = (0f, Exit(type));
            s_poses = Poses("", "", "", Exit(type));
            s_poses["third"] = new MotionVariant(movesY ? "translate-x-[40px]" : "translate-y-[40px]", Exit(type));
            MountAtRest(Scoped);
            var way = new[] { 0f, 100f };
            var controls = s_animator.Animate(Second, movesY ? new AnimateValues { Y = way } : new AnimateValues { X = way },
                s_linearSecond);
            for (var ms = 0; ms < 500; ms += 10) Frame(10);
            SetLabel("third");
            return controls;
        }

        private float Along(bool y) => y ? Second.resolvedStyle.translate.y : Second.resolvedStyle.translate.x;

        [Test]
        public void Given_AnAnimatorHalfWayAlongOneAxis_When_ALabelChangeMovesTheOther_Then_EachAxisGoesItsOwnWay(
            [Values] bool movesY, [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            ScopedAcross(movesY, type);

            // Act
            for (var ms = 0; ms < 250; ms += 10) Frame(10);
            var underWay = Along(movesY);
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That(underWay > 65f && underWay < 90f ? $"{Along(movesY):0} and {Along(!movesY):0}" : "stopped at " + underWay,
                Is.EqualTo("100 and 40"));
        }

        // GREEN_ON_BASE(characterization): on the base no play takes a value from an Animator. Have ScopedValues.Take read no
        // axis as left and this reddens: the call ends stopped.
        [Test]
        public void Given_AnAnimatorHalfWayAlongOneAxis_When_ALabelChangeMovesTheOther_Then_TheAnimatorFinishes()
        {
            // Arrange
            var controls = ScopedAcross(movesY: true, TransitionType.Tween);

            // Act
            Frame(2000);
            Frame(2000);

            // Assert
            Assert.That($"finished {controls.IsFinished}, stopped {controls.IsStopped}", Is.EqualTo("finished True, stopped False"));
        }

        // Three quarters of a one second exit to 0 from where the value was when it began.
        private float NearTheEndOfAnExit(Action animate, int leadMs)
        {
            (s_staggerSec, s_poses) = (0f, Poses("", "opacity-100", "opacity-0", s_linearSecond));
            MountAtRest(Scoped);
            animate();
            for (var ms = 0; ms < leadMs; ms += 10) Frame(10);
            var element = Second;
            Remove();
            for (var ms = 0; ms < 750; ms += 10) Frame(10);
            return element.panel == null ? float.NaN : element.resolvedStyle.opacity;
        }

        // As motion.dev makes a sequence one animation of each value, which the exit's stops whole.
        [Test]
        public void Given_ASequenceInTheFirstOfTwoSegmentsOfAValue_When_AnExitTakesTheValue_Then_TheSecondNeverBegins()
        {
            // Arrange & Act
            var reached = NearTheEndOfAnExit(() => s_animator.Animate(new[]
            {
                new AnimateSegment(Second, new AnimateValues { Opacity = new[] { 1f, 0.5f } }, s_linearSecond),
                new AnimateSegment(Second, new AnimateValues { Opacity = new[] { 0.5f, 0.8f } }, s_linearSecond),
            }), 500);

            // Assert
            Assert.That(reached, Is.EqualTo(0.1875f).Within(0.03f));
        }

        [Test]
        public void Given_ACallWaitingOutItsDelay_When_AnExitTakesTheValue_Then_TheCallNeverBegins()
        {
            // Arrange & Act
            var reached = NearTheEndOfAnExit(() => s_animator.Animate(Second, new AnimateValues { Opacity = new[] { 0.6f, 0.9f } },
                Exit(TransitionType.Tween, delaySec: 0.7f)), 300);

            // Assert
            Assert.That(reached, Is.EqualTo(0.25f).Within(0.03f));
        }

        [Test]
        public void Given_ACallHalfWay_When_AShorterCallMovesTheSameValue_Then_TheValueStandsWhereTheSecondLeavesIt()
        {
            // Arrange
            (s_staggerSec, s_poses) = (0f, Poses("", "opacity-100", ""));
            MountAtRest(Scoped);
            s_animator.Animate(Second, new AnimateValues { Opacity = new[] { 1f, 0f } }, s_linearSecond);
            for (var ms = 0; ms < 500; ms += 10) Frame(10);

            // Act
            s_animator.Animate(Second, new AnimateValues { Opacity = new[] { 0.5f, 0.9f } },
                new StyleTransitionConfig { DurationSec = 0.1f, Easing = EasingMode.Linear });
            for (var ms = 0; ms < 1000; ms += 10) Frame(10);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0.9f).Within(0.001f));
        }

        private static string s_parentGone;

        private static VNode LeavingIn(string name, StyleTransitionConfig exit)
            => V.Motion(key: name, name: name, transition: exit, variants: new Dictionary<string, MotionVariant>
            {
                ["visible"] = "opacity-100", ["gone"] = new MotionVariant("opacity-0", exit),
            });

        private static StyleTransitionConfig AtOnce(TransitionType type) => new() { Type = type, DurationSec = 0f };

        // A family of s_children in a presence of its own, and another beside it whose child leaves at once.
        [Component(Compiler = false)]
        private static VNode TwoPresences()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(key: "family", onExitComplete: () => s_exited.Add("family"), children: shown
                    ? new VNode[]
                    {
                        V.Motion(key: "family", name: "family", animate: "visible", exit: "gone", transition: s_family,
                            variants: new Dictionary<string, MotionVariant>
                            {
                                ["visible"] = "opacity-100", ["gone"] = new MotionVariant(s_parentGone, s_family),
                            },
                            children: s_children()),
                    }
                    : Array.Empty<VNode>()),
                V.AnimatePresence(key: "other", onExitComplete: () => s_exited.Add("other"), children: shown
                    ? new[] { V.Motion(key: "other", animate: "visible", exit: "gone", transition: AtOnce(TransitionType.Tween),
                        variants: new Dictionary<string, MotionVariant>
                        {
                            ["visible"] = "opacity-100", ["gone"] = new MotionVariant("opacity-0", AtOnce(TransitionType.Tween)),
                        }) }
                    : Array.Empty<VNode>()),
            });
        }

        private static StyleTransitionConfig FamilyAtOnce(int direction = 1, TransitionWhen when = TransitionWhen.Together)
            => new() { DurationSec = 0f, StaggerChildrenSec = 0.4f, StaggerDirection = direction, When = when };

        [Test]
        public void Given_AFamilyWhoseChildrenLeaveAtOnce_When_TheSecondWaitsForItsSlot_Then_TheFirstHasGoneAlready(
            [Values(1, -1)] int direction,
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            (s_family, s_parentGone) = (FamilyAtOnce(direction), "opacity-100");
            s_children = () => new[] { LeavingIn("a", AtOnce(type)), LeavingIn("b", AtOnce(type)) };
            MountAtRest(TwoPresences);
            var (first, second) = direction > 0 ? ("a", "b") : ("b", "a");

            // Act
            Remove();
            Frame(200);

            // Assert
            var root = _window.rootVisualElement;
            Assert.That($"{root.Q(first)?.resolvedStyle.opacity:0} while {root.Q(second)?.resolvedStyle.opacity:0}",
                Is.EqualTo("0 while 1"));
        }

        [Test]
        public void Given_AParentLeavingAtOnce_When_ItsChildTakesASecond_Then_TheParentHasGoneAlready()
        {
            // Arrange
            (s_family, s_parentGone) = (FamilyAtOnce(), "opacity-0");
            s_children = static () => new[] { LeavingIn("a", s_linearSecond) };
            MountAtRest(TwoPresences);

            // Act
            Remove();
            Frame(200);

            // Assert
            Assert.That(_window.rootVisualElement.Q("family")?.resolvedStyle.opacity, Is.EqualTo(0f));
        }

        [Test]
        public void Given_AParentThatLeavesAtOnceAfterItsChild_When_TheChildLeavesAtOnce_Then_ThePresencesCompleteInOrder()
        {
            // Arrange
            (s_family, s_parentGone) = (FamilyAtOnce(direction: -1, TransitionWhen.AfterChildren), "opacity-0");
            s_children = static () => new[] { LeavingIn("a", AtOnce(TransitionType.Bezier)) };
            MountAtRest(TwoPresences);
            s_exited.Clear();

            // Act
            Remove();
            _mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(",", s_exited), Is.EqualTo("family,other"));
        }

        [Component(Compiler = false)]
        private static VNode TwoKeys()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(children: shown
                    ? new[] { Key("one", FamilyAtOnce(direction: -1)), Key("two", s_linearSecond) }
                    : Array.Empty<VNode>()),
            });

            static VNode Key(string name, StyleTransitionConfig exit)
                => V.Motion(key: name, name: name, animate: "visible", exit: "gone", transition: exit,
                    variants: new Dictionary<string, MotionVariant>
                    {
                        ["visible"] = "opacity-100", ["gone"] = new MotionVariant("opacity-0", exit),
                    },
                    children: new[] { LeavingIn(name + " child", exit) });
        }

        // GREEN_ON_BASE(characterization): the base removes it too. Have DispatchPresenceExits settle nothing where no exit of
        // the key plays and this reddens: the first key stays.
        [Test]
        public void Given_TwoKeysOfAPresence_When_OneLeavesAtOnceAndTheOtherTakesASecond_Then_OnlyTheOtherIsStillThere()
        {
            // Arrange
            MountAtRest(TwoKeys);

            // Act
            Remove();
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Frame(200);

            // Assert
            var root = _window.rootVisualElement;
            Assert.That($"one {root.Q("one") != null}, two {root.Q("two") != null}", Is.EqualTo("one False, two True"));
        }

        [Component(Compiler = false)]
        private static VNode ShowingItself()
            => V.Motion(name: "app-parent", initial: "hidden", animate: "visible", enterOnMount: true, transition: s_parentTransition,
                variants: new Dictionary<string, MotionVariant> { ["hidden"] = "app-gone", ["visible"] = "visible" },
                children: new VNode[] { V.Motion(name: "b", variants: s_poses, transition: s_transition) });

        // GREEN_ON_BASE(characterization): the base has the children of a parent that mounts so wait for it too.
        [Test]
        public void Given_AParentAnApplicationsClassHides_When_ItMountsToAPoseThatShowsIt_Then_ItsChildrenWaitForItsPlay()
        {
            // Arrange
            AttachSheet(".app-gone { visibility: hidden; }");
            s_parentTransition = new StyleTransitionConfig
            {
                Type = TransitionType.Bezier, DurationSec = 1f, When = TransitionWhen.BeforeChildren,
            };
            s_poses = Poses("opacity-0", "opacity-100", "");

            // Act
            Mount(ShowingItself);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(1000);
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0.3f).Within(0.05f));
        }

        [TestCase("", "app-dim")]
        [TestCase("app-dim", "")]
        public void Given_AClassOfTheMotionsOwnThatAnotherPoseNames_When_ItIsAtRest_Then_ItsPoseShows(
            string hidden, string gone)
        {
            // Arrange
            AttachSheet(".app-lit { opacity: 1; } .app-dim { opacity: 0.2; }");
            (s_className, s_poses) = ("app-dim", Poses(hidden, "app-lit", gone));

            // Act
            MountAtRest(Toggler);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(1f).Within(0.001f));
        }

        [Test]
        public void Given_AClassOfTheMotionsOwnThatItsPoseNames_When_ItWaitsToEnterFromAnother_Then_ThatOneShows(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            AttachSheet(".app-dim { opacity: 0.2; } .app-lit { opacity: 1; }");
            (s_className, s_transition, s_poses) = ("app-lit", Exit(type), Poses("app-dim", "app-lit", ""));

            // Act
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(300);

            // Assert
            Assert.That(Second.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(0.001f));
        }

        [Test]
        public void Given_AnExitToAClassOfTheMotionsOwn_When_TheChildStillWaitsForItsSlot_Then_ItStaysAtItsPose(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            AttachSheet(".app-lit { opacity: 1; } .app-dim { opacity: 0.2; }");
            (s_className, s_poses) = ("app-dim", Poses("", "app-lit", "app-dim", Exit(type)));
            MountAtRest(Toggler);
            var element = Second;

            // Act
            Remove();
            Frame(300);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(1f).Within(0.001f));
        }

        // GREEN_ON_BASE(characterization): the base brings the re-added child to its pose too.
        [Test]
        public void Given_ACompletedExitToAClassOfTheMotionsOwn_When_TheChildIsReAddedBeforeItIsDropped_Then_ItRestsAtItsPose()
        {
            // Arrange
            AttachSheet(".app-lit { opacity: 1; } .app-dim { opacity: 0.2; }");
            (s_staggerSec, s_className, s_poses) = (0f, "app-dim", Poses("", "app-lit", "app-dim"));
            MountAtRest(Toggler);
            var element = Second;
            Remove();
            Frame(FrameMs);
            Frame(2000);
            var left = element.resolvedStyle.opacity;

            // Act
            ReAdd();
            Frame(2000);
            Frame(2000);

            // Assert — NaN where the exit had not ended, or its child was dropped.
            Assert.That(left < 0.21f && ReferenceEquals(Second, element) ? element.resolvedStyle.opacity : float.NaN,
                Is.EqualTo(1f).Within(0.001f));
        }

        // GREEN_ON_BASE(characterization): the base holds the class whole. Have MotionPoseSheets.PropertiesOf keep only the
        // declarations that write nothing beyond the values held and this reddens: the padding heads for rest.
        [Test]
        public void Given_AValueOfAnApplicationsClassHeldForAnExit_When_AnEditJoinsItsDeclarationToAnothers_Then_ItStaysHeld()
        {
            // Arrange
            AttachSheet(".app-wide { padding-left: 40px; padding-right: 40px; } .app-lopsided { padding-left: 10px; }");
            var first = _applicationSheet;
            AttachSheet(".app-wide { padding: 40px; } .app-lopsided { padding-left: 10px; }");
            var second = _applicationSheet;
            Panel.visualTree.styleSheets.Remove(second);
            using var restoring = new Restoring(() =>
            {
                Panel.visualTree.styleSheets.Remove(first);
                UnityEngine.Object.DestroyImmediate(first);
            });
            s_poses = Poses("opacity-0 app-wide", "opacity-100", "opacity-0 app-lopsided");
            Mount(Toggler);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(100);
            var element = Second;
            Remove();

            // Act
            Panel.visualTree.styleSheets.Remove(first);
            Panel.visualTree.styleSheets.Add(second);
            Frame(FrameMs);
            Frame(200);

            // Assert
            Assert.That(element.resolvedStyle.paddingLeft, Is.EqualTo(40f).Within(0.01f));
        }

        // Where a spring to 60 takes the child along x from about 90, where it stands, and the farthest it has been on the way.
        private string SprungFromStanding(string springs)
        {
            var stood = Along(y: false);
            if (stood < 65f || stood > 115f) return "stood at " + stood;
            var farthest = stood;
            SetLabel(springs);
            for (var ms = 0; ms < 500; ms += 10)
            {
                Frame(10);
                farthest = Math.Max(farthest, Along(y: false));
            }
            Frame(2000);
            Frame(2000);
            return $"{(farthest > stood + 10f ? "on to " + farthest : "straight")} to {Along(y: false):0}";
        }

        [Test]
        public void Given_ACallThatStoppedAnotherAndWaits_When_ASpringTakesTheValue_Then_ItLeavesFromRest()
        {
            // Arrange
            s_staggerSec = 0f;
            s_poses = Poses("", "", "");
            s_poses["third"] = new MotionVariant("translate-x-[60px]", Exit(TransitionType.Spring));
            MountAtRest(Scoped);
            s_animator.Animate(Second, new AnimateValues { X = new[] { 0f, 900f } }, s_linearSecond);
            for (var ms = 0; ms < 100; ms += 10) Frame(10);
            s_animator.Animate(Second, new AnimateValues { X = new[] { 0f, 10f } }, Exit(TransitionType.Tween, delaySec: 1f));
            for (var ms = 0; ms < 100; ms += 10) Frame(10);

            // Act
            var way = SprungFromStanding("third");

            // Assert
            Assert.That(way, Is.EqualTo("straight to 60"));
        }

        [Test]
        public void Given_ACallStoppedBesideAPlayOfTheOtherAxis_When_ASpringTakesTheValue_Then_ItLeavesFromRest()
        {
            // Arrange
            s_staggerSec = 0f;
            s_poses = Poses("", "", "");
            s_poses["third"] = new MotionVariant("translate-y-[40px]", s_linearSecond);
            s_poses["fourth"] = new MotionVariant("translate-x-[60px] translate-y-[40px]", Exit(TransitionType.Spring));
            MountAtRest(Scoped);
            var controls = s_animator.Animate(Second, new AnimateValues { X = new[] { 0f, 900f } }, s_linearSecond);
            for (var ms = 0; ms < 50; ms += 10) Frame(10);
            SetLabel("third");
            for (var ms = 0; ms < 40; ms += 10) Frame(10);
            controls.Stop();

            // Act
            var way = SprungFromStanding("fourth");

            // Assert
            Assert.That(way, Is.EqualTo("straight to 60"));
        }

        private static IDisposable DarkScope()
        {
            var before = VelvetTheme.IsDark;
            VelvetTheme.IsDark = true;
            return new Restoring(() => VelvetTheme.IsDark = before);
        }

        private sealed class Restoring : IDisposable
        {
            private readonly Action _restore;

            public Restoring(Action restore) => _restore = restore;

            public void Dispose() => _restore();
        }

        [Component(Compiler = false)]
        private static VNode Gestured()
        {
            var (label, setLabel) = Hooks.UseState("hidden");
            s_setLabel = setLabel;
            (_, s_render) = Hooks.UseState(0);
            return V.Motion(name: "b", className: s_className, variants: s_poses, animate: label, transition: s_transition,
                enterOnMount: false, whileHoverClass: s_hoverClass, whileTapClass: s_tapClass);
        }

        private const string Tracked = ".app-tight { letter-spacing: 0px; } .app-tracked { letter-spacing: 10px; } "
            + ".app-wide { letter-spacing: 20px; } .app-wider { letter-spacing: 30px; } .app-even { letter-spacing: 10px; } "
            + ".app-dim { opacity: 0.3; }";

        private VisualElement PlayingTo(StyleTransitionConfig transition, string from, string to)
        {
            (s_transition, s_poses) = (transition, Poses("opacity-0 " + from, "opacity-100 " + to, ""));
            Mount(Gestured);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            SetLabel("visible");
            return Second;
        }

        // Half a second into an endless play there and back, a second each way.
        private VisualElement Swinging(string from, string to)
        {
            var element = PlayingTo(new StyleTransitionConfig
            {
                Type = TransitionType.Bezier, DurationSec = 1f, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
                Repeat = float.PositiveInfinity, RepeatType = TransitionRepeatType.Reverse,
            }, from, to);
            Frame(500);
            return element;
        }

        // The ends of value, and a hover class that gives it what WayOf reads as held. same: that gives it the pose's.
        private VisualElement SwingingUnderAHover(Undriven value, bool same, out float held)
        {
            var (before, after) = value == Undriven.LetterSpacing ? ("app-tight", "app-tracked") : EndsOf(value);
            if (value == Undriven.LetterSpacing) AttachSheet(Tracked);
            held = same ? 1f : value == Undriven.Backdrop ? -1f : 2f;
            s_hoverClass = value switch
            {
                Undriven.Backdrop => same ? "backdrop-brightness-0" : "backdrop-brightness-200",
                Undriven.Blur => same ? "blur-[8px]" : "blur-[16px]",
                _ => same ? "app-even" : "app-wide",
            };
            return Swinging(before, after);
        }

        private void Send<TEvent>(VisualElement element) where TEvent : PointerEventBase<TEvent>, new()
        {
            using (var sent = PointerEventBase<TEvent>.GetPooled()) element.SimulateEvent(sent);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
        }

        // GREEN_ON_BASE(characterization): a repeating play on the base lands such a value with its pose. The
        // hover's shows over it there too.
        [Test]
        public void Given_AnEndlessPlay_When_AHoverClassTakesAValueThatFollowsIt_Then_ItStaysWhereTheHoverHasIt(
            [Values(Undriven.Blur, Undriven.Backdrop, Undriven.LetterSpacing)] Undriven value, [Values] bool same)
        {
            // Arrange
            var element = SwingingUnderAHover(value, same, out var held);

            // Act
            Send<PointerOverEvent>(element);
            Frame(700);

            // Assert
            Assert.That(WayOf(element, value), Is.EqualTo(held).Within(0.02f));
        }

        // As in motion.dev, which takes the value back on the transition of the pose, once.
        [Test]
        public void Given_AValueAHoverClassTookOutOfAnEndlessPlay_When_ThePointerLeaves_Then_ItGoesBackInOnePassOfThePlay(
            [Values(Undriven.Blur, Undriven.Backdrop, Undriven.LetterSpacing)] Undriven value)
        {
            // Arrange
            var element = SwingingUnderAHover(value, same: false, out var held);
            Send<PointerOverEvent>(element);
            Frame(700);

            // Act
            Send<PointerOutEvent>(element);
            Frame(500);

            // Assert
            Assert.That(WayOf(element, value), Is.EqualTo((held + 1f) / 2f).Within(0.05f));
        }

        // GREEN_ON_BASE(characterization): a repeating play on the base lands such a value with its pose. It
        // goes back there too as the hover ends.
        [Test]
        public void Given_AValueAHoverClassTookOutOfAnEndlessPlay_When_ItHasGoneBackToThePose_Then_ItStaysThere(
            [Values(Undriven.Blur, Undriven.Backdrop, Undriven.LetterSpacing)] Undriven value)
        {
            // Arrange
            var element = SwingingUnderAHover(value, same: false, out var held);
            Send<PointerOverEvent>(element);
            Frame(700);
            var shown = WayOf(element, value);

            // Act
            Send<PointerOutEvent>(element);
            Frame(600);
            Frame(600);
            Frame(300);

            // Assert — NaN where the hover class did not show.
            Assert.That(Math.Abs(shown - held) < 0.05f ? WayOf(element, value) : float.NaN, Is.EqualTo(1f).Within(0.02f));
        }

        // GREEN_ON_BASE(characterization): a repeating play on the base lands such a value with its pose. The
        // important class shows over it there too.
        [Test]
        public void Given_AnEndlessPlay_When_AnImportantClassTakesAValueThatFollowsIt_Then_ItStaysWhereTheClassHasIt()
        {
            // Arrange
            AttachSheet(Tracked);
            var element = Swinging("app-tight", "app-tracked");

            // Act
            s_className = "!tracking-[20px]";
            Commit(static () => s_render.Invoke(static count => count + 1));
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            Frame(700);

            // Assert
            Assert.That(element.resolvedStyle.letterSpacing, Is.EqualTo(20f).Within(0.1f));
        }

        [Test]
        public void Given_AnEndlessPlay_When_AHoverClassOfAnApplicationsTakesAValueTheDriverMoves_Then_ItStaysWhereTheHoverHasIt()
        {
            // Arrange
            AttachSheet(Tracked);
            s_hoverClass = "app-dim";
            var element = Swinging("", "");

            // Act
            Send<PointerOverEvent>(element);
            Frame(700);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.3f).Within(0.01f));
        }

        // GREEN_ON_BASE(characterization): the base shows the class of the gesture still on too.
        [TestCase(true, 30f)]
        [TestCase(false, 20f)]
        public void Given_AValueAHoverAndATapClassBothTake_When_OneOfTheGesturesEnds_Then_ItStaysWhereTheOtherHasIt(
            bool hoverEnds, float expected)
        {
            // Arrange
            AttachSheet(Tracked);
            (s_hoverClass, s_tapClass) = ("app-wide", "app-wider");
            var element = Swinging("app-tight", "app-tracked");
            Send<PointerOverEvent>(element);
            Send<PointerDownEvent>(element);

            // Act
            if (hoverEnds) Send<PointerOutEvent>(element);
            else Send<PointerUpEvent>(element);
            Frame(700);

            // Assert
            Assert.That(element.resolvedStyle.letterSpacing, Is.EqualTo(expected).Within(0.1f));
        }

        // GREEN_ON_BASE(characterization): the base shows the hover's value at once after such a play too.
        [Test]
        public void Given_AValueThatFollowedAPlay_When_AHoverClassTakesItAfterTheEnd_Then_ItIsThereAtOnce(
            [Values(TransitionType.Spring, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            AttachSheet(Tracked);
            s_hoverClass = "app-wide";
            var element = PlayingTo(Exit(type), "app-tight", "app-tracked");
            for (var i = 0; i < 8; i++) Frame(500);
            var played = element.resolvedStyle.letterSpacing;

            // Act
            Send<PointerOverEvent>(element);

            // Assert — NaN where the play did not reach its pose.
            Assert.That(Math.Abs(played - 10f) < 0.1f ? element.resolvedStyle.letterSpacing : float.NaN, Is.EqualTo(20f).Within(0.1f));
        }

        // The keyword of the class is set ahead of the delay, and the length is not.
        // GREEN_ON_BASE(characterization): the base ends at the third label's pose too, and sets no part of a class ahead.
        [TestCase("opacity-50", "Relative 0")]
        [TestCase("opacity-50 app-lifted", "Absolute 10")]
        public void Given_AnApplicationsClassOfAKeywordAndALengthThatWaits_When_AThirdLabelCutsTheDelayShort_Then_ItEndsAsTheThirdHasIt(
            string third, string expected)
        {
            // Arrange
            AttachSheet(".app-lifted { position: absolute; letter-spacing: 10px; }");
            var element = Waiting(Play.LabelChange, TransitionType.Bezier, "", "app-lifted");
            s_poses["third"] = third;

            // Act
            SetLabel("third");
            Frame(600);
            for (var i = 0; i < 6; i++) Frame(500);

            // Assert
            Assert.That($"{element.resolvedStyle.position} {element.resolvedStyle.letterSpacing:0}", Is.EqualTo(expected));
        }

        [Component(Compiler = false)]
        private static VNode InAnActivity()
        {
            var (shown, setShown) = Hooks.UseState(true);
            var (label, setLabel) = Hooks.UseState("visible");
            (s_setShown, s_setLabel) = (setShown, setLabel);
            return V.Div(children: new VNode[]
            {
                V.Activity(shown ? ActivityMode.Visible : ActivityMode.Hidden, new VNode[]
                {
                    V.Motion(name: "b", variants: s_poses, animate: label, transition: s_transition, enterOnMount: false),
                }),
            });
        }

        // GREEN_ON_BASE(characterization): the base ends with both values too, and sets no part of a class ahead.
        [Test]
        public void Given_AnApplicationsClassOfAKeywordAndALengthThatWaits_When_ItsActivityHidesAndShows_Then_ItEndsWithBoth()
        {
            // Arrange
            AttachSheet(".app-lifted { position: absolute; letter-spacing: 10px; }");
            (s_transition, s_poses) = (Driven(TransitionType.Bezier, 0.5f), Poses("", "", ""));
            s_poses["third"] = "app-lifted";
            Mount(InAnActivity);
            ForcePanelUpdate(Panel);
            Frame(FrameMs);
            SetLabel("third");
            Frame(100);
            var waits = Second.resolvedStyle.letterSpacing;

            // Act
            Remove();
            ReAdd();
            for (var i = 0; i < 8; i++) Frame(500);

            // Assert
            Assert.That($"{waits:0}, {Second.resolvedStyle.position} {Second.resolvedStyle.letterSpacing:0}",
                Is.EqualTo("0, Absolute 10"));
        }

        // What lays a clipped Motion out is the wrapper that clips it.
        [Test]
        public void Given_AClippedMotionWithAnApplicationsWidthOfItsOwn_When_APoseOfAnotherLands_Then_ItsBoxHasThePoses()
        {
            // Arrange
            AttachSheet(".app-narrow { width: 50px; } .app-wide { width: 200px; }");
            (s_className, s_staggerSec) = ("app-wide h-[20px] clip-path-[inset(0)]", 0f);
            s_poses = Poses("", "app-narrow", "");

            // Act
            MountAtRest(Toggler);

            // Assert
            Assert.That(ClipPathLayoutBox.Of(Second).layout.width, Is.EqualTo(50f).Within(0.5f));
        }

        [Test]
        public void Given_ABracketOpacityOfTheMotionsOwn_When_AnExitToAClassOnlyItNamesIsHalfWay_Then_TheMotionHasHalfFaded(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type)
        {
            // Arrange
            AttachSheet(".app-gone { opacity: 0; }");
            (s_className, s_staggerSec) = ("opacity-[0.8]", 0f);
            s_poses = Poses("", "scale-100", "app-gone", Exit(type));
            MountAtRest(Toggler);
            var element = Second;

            // Act
            Remove();
            Frame(500);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.4f).Within(0.05f));
        }
    }
}
