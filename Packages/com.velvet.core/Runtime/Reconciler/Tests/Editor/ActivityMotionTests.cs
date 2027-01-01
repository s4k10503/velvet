#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// The plays of Motions inside a V.Activity, as motion.dev 12.31.3 takes them inside React's Activity. Each play here is
    /// linear over one second of a held clock.
    /// </summary>
    internal sealed class ActivityMotionTests : MotionSimulatedPanelTestsBase
    {
        private static readonly Dictionary<string, MotionVariant> s_poses = new()
        {
            ["hidden"] = "opacity-0", ["visible"] = "opacity-100", ["dim"] = "opacity-40",
        };

        private static readonly StyleTransitionConfig s_linear = new()
        {
            Type = TransitionType.Bezier, DurationSec = 1f, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
        };

        private static Func<string, VNode?> s_content = null!;
        private static StateUpdater<bool> s_setHidden;
        private static StateUpdater<string> s_setLabel;

        // Null where the panel's own time plays.
        private HeldMotionClock? _clock;
        private MountedTree? _mounted;

        public override void SetUp()
        {
            base.SetUp();
            _clock = new HeldMotionClock();
        }

        public override void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            base.TearDown();
        }

        [Component(Compiler = false)]
        private static VNode Host(bool startsHidden)
        {
            var (hidden, setHidden) = Hooks.UseState(startsHidden);
            var (label, setLabel) = Hooks.UseState("visible");
            (s_setHidden, s_setLabel) = (setHidden, setLabel);
            return V.Div(children: new VNode[]
            {
                V.Activity(hidden ? ActivityMode.Hidden : ActivityMode.Visible, new[] { s_content(label) }),
            });
        }

        private void Mount(bool hidden, Func<string, VNode?> content)
        {
            s_content = content;
            _mounted = V.Mount(Root, V.Component(Host, hidden, key: "host"), new MountOptions { MotionClock = _clock ?? MotionClock.Realtime });
            Settle();
        }

        // Every update and the renders behind it, with the clock held.
        private void Settle()
        {
            for (var i = 0; i < 8; i++) Tick();
        }

        private void Set<T>(StateUpdater<T> setter, T value)
        {
            setter.Invoke(value);
            Settle();
        }

        private void Play(double seconds)
        {
            for (var frame = 0; frame < seconds / HeldMotionClock.FrameSec; frame++)
            {
                _clock!.Now += HeldMotionClock.FrameSec;
                Tick();
            }
        }

        private float Opacity => Root.Q<VisualElement>("box") is { } box ? box.style.opacity.value : float.NaN;

        private static VNode Box(string label, Action? onEnterComplete = null, string? key = null)
            => V.Motion(key: key, name: "box", variants: s_poses, initial: "hidden", animate: label, exit: "hidden",
                transition: s_linear, onEnterComplete: onEnterComplete);

        private static VNode Below(string label) => Around(label, s_linear, V.Motion(name: "box", variants: s_poses, transition: s_linear));

        // A Motion whose label those below it take.
        private static VNode Around(string label, StyleTransitionConfig transition, params VNode[] below)
            => V.Motion(variants: new Dictionary<string, MotionVariant> { ["hidden"] = "", ["visible"] = "", ["dim"] = "" },
                initial: "hidden", animate: label, transition: transition, children: below);

        private static StyleTransitionConfig Orchestrating(float stagger = 0f, float delay = 0f, TransitionWhen when = TransitionWhen.Together,
            int direction = 1)
            => new()
            {
                Type = TransitionType.Bezier, DurationSec = 1f, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
                StaggerChildrenSec = stagger, StaggerDirection = direction, DelayChildrenSec = delay, When = when,
            };

        private static VNode Row(int index) => V.Motion(key: "row" + index, name: "row" + index, variants: s_poses, transition: s_linear);

        private float OpacityOf(string name) => Root.Q<VisualElement>(name)!.style.opacity.value;

        // Memoized, so that a show finds it as it was.
        [Component(Compiler = false, Memoize = true)]
        private static VNode UnderlineOf((string Name, int Left) at)
            => V.Div(children: new VNode[]
            {
                V.Motion(name: at.Name, layoutId: "underline", transition: s_linear,
                    className: $"absolute left-[{at.Left}px] top-[0px] w-[100px] h-[10px]"),
            });

        private static VNode Underline(string name, int left) => V.Component(UnderlineOf, (name, left), key: name);

        // Tab a while the label is "visible", tab b otherwise.
        private static VNode Tabs(string label)
            => V.Div(children: new VNode[]
            {
                V.Activity(label == "visible" ? ActivityMode.Visible : ActivityMode.Hidden, new[] { Underline("a", 0) }, key: "a"),
                V.Activity(label == "visible" ? ActivityMode.Hidden : ActivityMode.Visible, new[] { Underline("b", 300) }, key: "b"),
            });

        [Test]
        public void Given_AMotionMountedHidden_When_ItIsShown_Then_ItEntersFromThere()
        {
            // Arrange
            Mount(true, label => Box(label));
            Play(2);

            // Act
            Set(s_setHidden, false);
            Play(0.25);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.25f).Within(1e-3f));
        }

        [Test]
        public void Given_AMotionAtRest_When_ItIsHiddenAndShown_Then_ItEntersAgain()
        {
            // Arrange
            Mount(false, label => Box(label));
            Play(2);
            Set(s_setHidden, true);

            // Act
            Set(s_setHidden, false);
            Play(0.25);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.25f).Within(1e-3f));
        }

        [Test]
        public void Given_AMotionPartWayThroughItsEnter_When_ItIsHidden_Then_TheEnterDoesNotComplete()
        {
            // Arrange
            var completed = 0;
            Mount(false, label => Box(label, () => completed++));
            Play(0.25);

            // Act
            Set(s_setHidden, true);
            Play(2);

            // Assert
            Assert.That(completed, Is.Zero);
        }

        [Test]
        public void Given_ATweenThePanelRunsPartWay_When_ItIsHidden_Then_TheEnterDoesNotComplete()
        {
            // Arrange
            var completed = 0;
            _clock = null;
            Mount(false, label => V.Motion(variants: s_poses, initial: "hidden", animate: label, duration: 1f,
                onEnterComplete: () => completed++));

            // Act
            Set(s_setHidden, true);
            AdvancePast(1f);

            // Assert
            Assert.That(completed, Is.Zero);
        }

        [Test]
        public void Given_AMotionHiddenPartWayThroughItsEnter_When_ItIsShown_Then_TheEnterItPlaysAgainCompletesOnce()
        {
            // Arrange
            var completed = 0;
            Mount(false, label => Box(label, () => completed++));
            Play(0.25);
            Set(s_setHidden, true);

            // Act
            Set(s_setHidden, false);
            Play(2);

            // Assert
            Assert.That(completed, Is.EqualTo(1));
        }

        [Test]
        public void Given_AMotionTakingItsLabelFromAbove_When_ItIsHiddenPartWayAndShown_Then_ItGoesOnFromWhereItStopped()
        {
            // Arrange
            Mount(false, Below);
            Play(0.25);
            Set(s_setHidden, true);
            Play(2);

            // Act
            Set(s_setHidden, false);
            Play(0.25);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.4375f).Within(1e-3f));
        }

        [Test]
        public void Given_AMotionTakingItsLabelFromAbove_When_TheLabelChangesWhileHidden_Then_ItMovesToItAtTheShow()
        {
            // Arrange
            Mount(false, Below);
            Play(2);
            Set(s_setHidden, true);
            Set(s_setLabel, "dim");
            Play(2);

            // Act
            Set(s_setHidden, false);
            Play(0.25);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.85f).Within(1e-3f));
        }

        private static Animator s_animator = null!;
        private static Func<string, VNode> s_animated = null!;

        [Component(Compiler = false)]
        private static VNode Animated(string label)
        {
            (_, s_animator) = Hooks.UseAnimate();
            return s_animated(label);
        }

        private void AnimateToHalf(Func<string, VNode> content) => Animate(content, new AnimateValues { Opacity = new[] { 1f, 0.5f } });

        private void Animate(Func<string, VNode> content, AnimateValues values)
        {
            s_animated = content;
            Mount(false, label => V.Component(Animated, label, key: "animated"));
            if (_clock == null) AdvancePast(1f);
            else Play(2);
            s_animator.Animate(Root.Q<VisualElement>("box")!, values, s_linear);
            if (_clock == null) AdvancePast(1f);
            else Play(1.1);
            Set(s_setHidden, true);
        }

        [Test]
        public void Given_AValueAnAnimatorLeft_When_ItsMotionIsHiddenAndEntersAgain_Then_TheEnterTakesTheValueOver()
        {
            // Arrange
            _clock = null;
            AnimateToHalf(static label => V.Motion(name: "box", variants: s_poses, initial: "hidden", animate: label, duration: 1f));
            var left = Opacity;

            // Act
            Set(s_setHidden, false);
            AdvancePast(1f);

            // Assert
            Assert.That($"{left:0.0} then {Root.Q<VisualElement>("box")!.style.opacity.keyword}", Is.EqualTo("0.5 then Null"));
        }

        [Test]
        public void Given_AValueAnAnimatorLeft_When_TheLabelChangesWhileHidden_Then_ItMovesFromThereAtTheShow()
        {
            // Arrange
            AnimateToHalf(Below);
            Set(s_setLabel, "dim");

            // Act
            Set(s_setHidden, false);
            Play(0.5);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.45f).Within(1e-3f));
        }

        [Test]
        public void Given_AnAxisAnAnimatorLeft_When_TheLabelMovesTheOtherWhileHidden_Then_ItStaysThereAtTheShow()
        {
            // Arrange
            var poses = new Dictionary<string, MotionVariant>
            {
                ["visible"] = "translate-x-[0px] translate-y-[4px]", ["dim"] = "translate-x-[20px] translate-y-[4px]",
            };
            Animate(label => Around(label, s_linear, V.Motion(name: "box", variants: poses, transition: s_linear)),
                new AnimateValues { Y = new[] { 4f, 50f } });
            Set(s_setLabel, "dim");

            // Act
            Set(s_setHidden, false);
            Play(0.5);

            // Assert — NaN where the other axis is not half way.
            var shown = Root.Q<VisualElement>("box")!.style.translate.value;
            Assert.That(Math.Abs(shown.x.value - 10f) < 0.1f ? shown.y.value : float.NaN, Is.EqualTo(50f).Within(0.01f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_APresenceChildInsideAHiddenElement_When_TheUpdateThatShowsItRemovesIt_Then_ItLeavesWithNoExit(bool holdsAnother)
        {
            // Arrange
            VNode[] Inner() => holdsAnother
                ? new VNode[] { V.Motion(name: "inner", variants: s_poses, animate: "visible", exit: "hidden", transition: s_linear) }
                : Array.Empty<VNode>();
            Mount(false, label => V.Div(children: new VNode[]
            {
                V.AnimatePresence(label == "visible"
                    ? new VNode[]
                    {
                        V.Motion(key: "child", name: "box", variants: s_poses, animate: "visible", exit: "hidden", transition: s_linear,
                            children: Inner()),
                    }
                    : Array.Empty<VNode>()),
            }));
            Play(2);
            Set(s_setHidden, true);
            var hidden = Root.Q<VisualElement>("box");

            // Act
            s_setLabel.Invoke("gone");
            Set(s_setHidden, false);

            // Assert
            Assert.That(hidden == null ? "gone before" : Root.Q<VisualElement>("box") == null ? "gone" : "leaving", Is.EqualTo("gone"));
        }

        [Test]
        public void Given_ALayeredPresenceChildInsideAHiddenElement_When_TheUpdateThatShowsItRemovesIt_Then_ItLeavesWithNoExit()
        {
            // Arrange
            Mount(false, label => V.Div(children: new VNode[]
            {
                V.AnimatePresence(label == "visible"
                    ? new VNode[]
                    {
                        V.Motion(key: "child", name: "box", className: "absolute z-10", variants: s_poses, animate: "visible", exit: "hidden",
                            transition: s_linear),
                    }
                    : Array.Empty<VNode>()),
            }));
            Play(2);
            Set(s_setHidden, true);
            var hidden = Root.Q<VisualElement>("box");

            // Act
            s_setLabel.Invoke("gone");
            Set(s_setHidden, false);

            // Assert
            Assert.That(hidden == null ? "gone before" : Root.Q<VisualElement>("box") == null ? "gone" : "leaving", Is.EqualTo("gone"));
        }

        [Test]
        public void Given_APresenceInAnElementHandedToAComponent_When_TheExitOfItsChildEnds_Then_TheChildIsGone()
        {
            // Arrange — the Activity is that component: its own render hands the same element back.
            Mount(false, label => V.Div(children: new VNode[]
            {
                V.AnimatePresence(label == "visible" ? new[] { Box(label, key: "child") } : Array.Empty<VNode>()),
            }));
            Play(2);
            Set(s_setLabel, "gone");
            var leaving = Root.Q<VisualElement>("box");

            // Act
            Play(1.5);

            // Assert
            Assert.That(leaving == null ? "gone before" : Root.Q<VisualElement>("box") == null ? "gone" : "there", Is.EqualTo("gone"));
        }

        [Test]
        public void Given_AMotionWhoseLabelChangedWhileHidden_When_ItIsShown_Then_ItEntersToTheNewPose()
        {
            // Arrange
            Mount(false, label => Box(label));
            Play(2);
            Set(s_setHidden, true);
            Set(s_setLabel, "dim");

            // Act
            Set(s_setHidden, false);
            Play(0.5);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.2f).Within(1e-3f));
        }

        [Test]
        public void Given_APresenceChildAddedWhileHidden_When_ItIsShown_Then_ItEntersFromThere()
        {
            // Arrange
            Mount(true, label => V.AnimatePresence(new[] { label == "dim" ? Box(label, key: "child") : null }));
            Set(s_setLabel, "dim");
            Play(2);

            // Act
            Set(s_setHidden, false);
            Play(0.5);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.2f).Within(1e-3f));
        }

        [Test]
        public void Given_AMotionMountedHidden_When_ItsLabelChangesWithTheShow_Then_ItEntersToTheNewPose()
        {
            // Arrange
            Mount(true, label => Box(label));

            // Act
            s_setLabel.Invoke("dim");
            Set(s_setHidden, false);
            Play(0.5);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.2f).Within(1e-3f));
        }

        [Test]
        public void Given_AMotionMountedHidden_When_ItsLabelChangedBeforeTheShow_Then_ItEntersToTheNewPose()
        {
            // Arrange
            Mount(true, label => Box(label));
            Set(s_setLabel, "dim");
            Play(2);

            // Act
            Set(s_setHidden, false);
            Play(0.5);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.2f).Within(1e-3f));
        }

        [Test]
        public void Given_AMotionWithNoInitialMovingToANewLabel_When_ItIsHiddenPartWayAndShown_Then_ItGoesOnFromThere()
        {
            // Arrange
            Mount(false, label => V.Motion(name: "box", variants: s_poses, animate: label, transition: s_linear));
            Play(2);
            Set(s_setLabel, "dim");
            Play(0.5);
            Set(s_setHidden, true);

            // Act
            Set(s_setHidden, false);
            Play(0.5);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.55f).Within(1e-3f));
        }

        [Test]
        public void Given_AMotionThatDoesNotEnterOnMount_When_ItIsHiddenAndShown_Then_ItStaysAtItsPose()
        {
            // Arrange
            VelvetStyleUtilities.AttachTo(Root);
            Mount(false, label => V.Motion(name: "box", variants: s_poses, initial: "hidden", animate: label, transition: s_linear,
                enterOnMount: false));
            Set(s_setHidden, true);

            // Act
            Set(s_setHidden, false);
            Play(0.25);

            // Assert
            Assert.That(Root.Q<VisualElement>("box")!.resolvedStyle.opacity, Is.EqualTo(1f).Within(1e-3f));
        }

        [TestCase(1, "row1")]
        [TestCase(-1, "row0")]
        public void Given_AStaggeredGroupMountedHidden_When_ItIsShown_Then_TheRowPlayedSecondWaitsItsSlot(int direction, string second)
        {
            // Arrange
            Mount(true, label => Around(label, Orchestrating(stagger: 0.5f, direction: direction), Row(0), Row(1)));

            // Act
            Set(s_setHidden, false);
            Play(0.75);

            // Assert
            Assert.That(OpacityOf(second), Is.EqualTo(0.25f).Within(1e-3f));
        }

        // The panel prepared in a hidden Activity, opened by the update that changes the label above it.
        private static VNode Panel(string label, StyleTransitionConfig transition, params VNode[] rows)
            => V.Motion(name: "box", variants: s_poses, initial: "hidden", animate: label == "dim" ? "visible" : "hidden",
                transition: transition, children: new VNode[]
                {
                    Row(0),
                    V.Activity(label == "dim" ? ActivityMode.Visible : ActivityMode.Hidden, rows, key: "panel"),
                });

        [TestCase(0.5f, 0f, TransitionWhen.Together, 0.75f)]
        [TestCase(0f, 0.5f, TransitionWhen.Together, 0.75f)]
        [TestCase(0f, 0f, TransitionWhen.BeforeChildren, 1.25f)]
        public void Given_AHiddenPanel_When_TheUpdateThatShowsItPlaysTheGroupAroundIt_Then_ItsRowWaitsItsTurn(
            float stagger, float delay, TransitionWhen when, float played)
        {
            // Arrange
            Mount(false, label => Panel(label, Orchestrating(stagger, delay, when), Row(1)));
            Play(2);

            // Act
            Set(s_setLabel, "dim");
            Play(played);

            // Assert
            Assert.That(OpacityOf("row1"), Is.EqualTo(0.25f).Within(1e-3f));
        }

        [Test]
        public void Given_AHiddenPanelThatHasYetToBeShown_When_TheGroupPlaysAfterItsChildren_Then_ItWaitsForThePanel()
        {
            // Arrange
            Mount(false, label => V.Motion(name: "box", variants: s_poses, initial: "hidden", animate: label == "dim" ? "visible" : "hidden",
                transition: Orchestrating(when: TransitionWhen.AfterChildren), children: new VNode[]
                {
                    V.Activity(label == "dim" ? ActivityMode.Visible : ActivityMode.Hidden, new[] { Row(0) }, key: "panel"),
                }));
            Play(2);

            // Act
            Set(s_setLabel, "dim");
            Play(1.25);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.25f).Within(1e-3f));
        }

        [Test]
        public void Given_AHiddenPanelShownBefore_When_TheGroupPlaysAfterItsChildren_Then_ItWaitsForThePanel()
        {
            // Arrange
            Mount(false, label => V.Motion(name: "box", variants: s_poses, initial: "hidden", animate: label == "dim" ? "dim" : "visible",
                transition: Orchestrating(when: TransitionWhen.AfterChildren), children: new VNode[]
                {
                    V.Activity(label == "gone" ? ActivityMode.Hidden : ActivityMode.Visible, new[] { Row(0) }, key: "panel"),
                }));
            Play(3);
            Set(s_setLabel, "gone");

            // Act
            Set(s_setLabel, "dim");
            Play(1.25);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.85f).Within(1e-3f));
        }

        [Test]
        public void Given_AGroupWithARowInAPortalMountedHidden_When_ItIsShown_Then_TheRowWaitsItsSlot()
        {
            // Arrange
            var target = new VisualElement();
            Root.Add(target);
            Mount(true, label => Around(label, Orchestrating(stagger: 0.5f), Row(0), V.Portal(target, new[] { Row(1) })));

            // Act
            Set(s_setHidden, false);
            Play(0.75);

            // Assert
            Assert.That(OpacityOf("row1"), Is.EqualTo(0.25f).Within(1e-3f));
        }

        [Component(Compiler = false)]
        private static VNode ReversedGroupBesideAnActivity()
            => V.Div(children: new VNode[]
            {
                V.Activity(ActivityMode.Visible, new VNode[] { V.Div() }),
                Around("visible", Orchestrating(stagger: 0.5f, direction: -1), Row(0), Row(1)),
            });

        [Test]
        public void Given_ATreeThatHoldsAnActivity_When_AReversedGroupOutsideItMounts_Then_ItsFirstRowWaitsItsSlot()
        {
            // Arrange
            _mounted = V.Mount(Root, V.Component(ReversedGroupBesideAnActivity, key: "host"), new MountOptions { MotionClock = _clock! });
            Settle();

            // Act
            Play(0.75);

            // Assert
            Assert.That(OpacityOf("row0"), Is.EqualTo(0.25f).Within(1e-3f));
        }

        [TestCase(true, 2)]
        [TestCase(false, 1)]
        public void Given_APresetPresenceChildAtRest_When_ItIsHiddenAndShown_Then_ItEntersAgainUnlessItNeverDid(bool initial, int expected)
        {
            // Arrange
            var completed = 0;
            _clock = null;
            Mount(false, _ => V.AnimatePresence(new VNode[]
            {
                V.Motion(key: "child", duration: 1f, onEnterComplete: () => completed++),
            }, initial: initial));
            AdvancePast(1f);
            Set(s_setHidden, true);

            // Act
            Set(s_setHidden, false);
            AdvancePast(1f);

            // Assert
            Assert.That(completed, Is.EqualTo(expected));
        }

        [TestCase(false, false, "visible dim")]
        [TestCase(true, false, "visible dim")]
        [TestCase(false, true, "dim")]
        [TestCase(true, true, "dim")]
        public void Given_APresetPresenceChildRenderedAgain_When_ItIsShown_Then_ItEntersAsItsLatestRenderHasIt(
            bool inAWrapper, bool mountedHidden, string expected)
        {
            // Arrange
            var completed = new List<string>();
            _clock = null;
            Mount(mountedHidden, label =>
            {
                var motion = V.Motion(key: "child", duration: label == "dim" ? 0.2f : 1f, onEnterComplete: () => completed.Add(label));
                return V.AnimatePresence(new VNode[] { inAWrapper ? V.Div(key: "wrapper", className: "absolute z-10", children: new VNode[] { motion }) : motion });
            });
            AdvancePast(1f);
            Set(s_setLabel, "dim");
            Set(s_setHidden, true);

            // Act
            Set(s_setHidden, false);
            AdvancePast(0.2f);

            // Assert
            Assert.That(string.Join(" ", completed), Is.EqualTo(expected));
        }

        [TestCase("a", "", false, "")]
        [TestCase("a", "b", false, "b")]
        [TestCase("ac", "c", false, "")]
        [TestCase("a", "", true, "")]
        [TestCase("a", "b", true, "b")]
        [TestCase("ac", "c", true, "")]
        public void Given_APresetMotionInAWrapper_When_ARenderTakesItOutAndTheWrapperIsShownAgain_Then_ItsEnterDoesNotPlay(
            string before, string after, bool withTheShow, string expected)
        {
            // Arrange
            var completed = new List<string>();
            _clock = null;
            VNode Page(char page) => V.Motion(key: page.ToString(), duration: 0.2f, onEnterComplete: () => completed.Add(page.ToString()));
            Mount(false, label => V.AnimatePresence(new VNode[]
            {
                V.Div(key: "wrapper", className: "absolute z-10", children: (label == "dim" ? after : before).Select(Page).ToArray()),
            }));
            AdvancePast(0.2f);
            if (!withTheShow) Set(s_setLabel, "dim");
            AdvancePast(0.2f);
            Set(s_setHidden, true);
            completed.Clear();
            if (withTheShow) s_setLabel.Invoke("dim");

            // Act
            Set(s_setHidden, false);
            AdvancePast(0.2f);

            // Assert
            Assert.That(string.Join(" ", completed), Is.EqualTo(expected));
        }

        [Test]
        public void Given_APresetMotionANestedPresenceReplaced_When_ItIsShownAgain_Then_TheNestedOneEnters()
        {
            // Arrange
            var completed = new List<string>();
            _clock = null;
            VNode Page(string page) => V.Motion(key: page, duration: 0.2f, onEnterComplete: () => completed.Add(page));
            Mount(false, label => V.AnimatePresence(new VNode[]
            {
                V.Fragment(new VNode?[] { label is "nested" or "again" ? V.AnimatePresence(new[] { Page("b") }) : Page("a") }, key: "child"),
            }));
            AdvancePast(0.2f);
            Set(s_setLabel, "nested");
            Set(s_setLabel, "again");
            AdvancePast(0.2f);
            Set(s_setHidden, true);
            completed.Clear();

            // Act
            Set(s_setHidden, false);
            AdvancePast(0.2f);

            // Assert
            Assert.That(string.Join(" ", completed), Is.EqualTo("b"));
        }

        // GREEN_ON_BASE(characterization): the base lets go of an enter only for the Motion it was put there for.
        // Letting go of it for the Motion torn down, whoever it is for, is the cut.
        [Test]
        public void Given_AnExitingWrapperReAddedWithItsMotionsSwapped_When_TheOldFirstLeavesAndItIsShownAgain_Then_TheNewFirstEnters()
        {
            // Arrange
            var completed = new List<string>();
            _clock = null;
            VNode Page(char page) => V.Motion(key: page.ToString(), duration: 1f, onEnterComplete: () => completed.Add(page.ToString()));
            Mount(false, label => V.AnimatePresence(label == "gone"
                ? Array.Empty<VNode>()
                : new VNode[]
                {
                    V.Div(key: "wrapper", className: "z-10", children: (label == "visible" ? "ab" : label).Select(Page).ToArray()),
                }));
            AdvancePast(1f);
            Set(s_setLabel, "gone");
            Set(s_setLabel, "ba");
            AdvancePast(1f);
            Set(s_setLabel, "b");
            Set(s_setHidden, true);
            completed.Clear();

            // Act
            Set(s_setHidden, false);
            AdvancePast(1f);

            // Assert
            Assert.That(string.Join(" ", completed), Is.EqualTo("b"));
        }

        // A pooled element: the Motion elsewhere takes the one the removed Motion had.
        [Test]
        public void Given_APresetMotionRemovedFromAWrapper_When_AnotherMotionTookItsElementAndTheWrapperIsShownAgain_Then_TheOtherDoesNotEnterForIt()
        {
            // Arrange
            var completed = new List<string>();
            _clock = null;
            VNode Page(string page, bool enters) => V.Motion(key: page, duration: 0.2f, elementType: typeof(Button), enterOnMount: enters,
                onEnterComplete: () => completed.Add(page));
            Mount(false, label => V.Div(children: new VNode?[]
            {
                V.AnimatePresence(new VNode[]
                {
                    V.Div(key: "wrapper", className: "absolute z-10",
                        children: label is "removed" or "taken" ? Array.Empty<VNode>() : new[] { Page("a", enters: true) }),
                }),
                label == "taken" ? Page("elsewhere", enters: false) : null,
            }));
            AdvancePast(0.2f);
            Set(s_setLabel, "removed");
            Set(s_setLabel, "taken");
            Set(s_setHidden, true);

            // Act
            Set(s_setHidden, false);
            AdvancePast(0.2f);

            // Assert
            Assert.That(string.Join(" ", completed), Is.EqualTo("a"));
        }

        // A staggered group at label around rows in an Activity of their own.
        private static VNode PanelIn(string label, bool hidden, params VNode[] rows)
            => Around(label, Orchestrating(stagger: 0.5f), Row(0), V.Activity(hidden ? ActivityMode.Hidden : ActivityMode.Visible, rows, key: "panel"));

        [Test]
        public void Given_AGroupAroundAShownPanel_When_OnlyItsLabelChanges_Then_TheRowWaitsItsSlot()
        {
            // Arrange
            Mount(false, label => PanelIn(label, false, Row(1)));
            Play(3);

            // Act
            Set(s_setLabel, "dim");
            Play(0.75);

            // Assert
            Assert.That(OpacityOf("row1"), Is.EqualTo(0.85f).Within(1e-3f));
        }

        [Test]
        public void Given_AGroupAtRestAroundAHiddenPanel_When_OnlyThePanelIsShown_Then_TheRowStartsAtOnce()
        {
            // Arrange
            Mount(false, label => PanelIn("visible", label == "visible", Row(1)));
            Play(3);

            // Act
            Set(s_setLabel, "dim");
            Play(0.25);

            // Assert
            Assert.That(OpacityOf("row1"), Is.EqualTo(0.25f).Within(1e-3f));
        }

        [Test]
        public void Given_APanelWithAHiddenActivityInIt_When_ThePanelIsShownAndThenThatActivity_Then_ItsRowEntersAtItsOwnShow()
        {
            // Arrange
            Mount(false, label => PanelIn(label == "visible" ? "hidden" : "visible", label == "visible", Row(1),
                V.Activity(label == "gone" ? ActivityMode.Visible : ActivityMode.Hidden, new[] { Row(2) }, key: "inner")));
            Play(3);
            Set(s_setLabel, "dim");
            Play(3);

            // Act
            Set(s_setLabel, "gone");
            Play(0.25);

            // Assert
            Assert.That(OpacityOf("row2"), Is.EqualTo(0.25f).Within(1e-3f));
        }

        [Test]
        public void Given_AnOpenPanel_When_ItClosesAndOpensInConsecutiveUpdates_Then_ItsRowStaysAtItsPose()
        {
            // Arrange
            VelvetStyleUtilities.AttachTo(Root);
            Mount(false, label => PanelIn(label == "dim" ? "hidden" : "visible", label == "dim", Row(1)));
            Play(3);

            // Act
            s_setLabel.Invoke("dim");
            _mounted!.FlushStateForTest();
            Set(s_setLabel, "visible");
            Play(0.25);

            // Assert
            Assert.That(Root.Q<VisualElement>("row1")!.resolvedStyle.opacity, Is.EqualTo(1f).Within(1e-3f));
        }

        [Test]
        public void Given_AStaggeredGroupHiddenPartWay_When_ItIsShown_Then_ItsSecondRowWaitsItsSlotAgain()
        {
            // Arrange
            Mount(false, label => Around(label, Orchestrating(stagger: 0.5f), Row(0), Row(1)));
            Play(0.75);
            Set(s_setHidden, true);

            // Act
            Set(s_setHidden, false);
            Play(0.75);

            // Assert
            Assert.That(OpacityOf("row1"), Is.EqualTo(0.4375f).Within(1e-3f));
        }

        [Test]
        public void Given_AGroupThatDelaysItsChildrenMountedHidden_When_ItIsShown_Then_TheyWaitTheDelay()
        {
            // Arrange
            Mount(true, label => Around(label, Orchestrating(delay: 0.5f), Row(0)));

            // Act
            Set(s_setHidden, false);
            Play(0.75);

            // Assert
            Assert.That(OpacityOf("row0"), Is.EqualTo(0.25f).Within(1e-3f));
        }

        [Test]
        public void Given_AGroupThatPlaysBeforeItsChildrenMountedHidden_When_ItIsShown_Then_TheyWaitForItsPlay()
        {
            // Arrange
            Mount(true, label => V.Motion(variants: s_poses, initial: "hidden", animate: label,
                transition: Orchestrating(when: TransitionWhen.BeforeChildren), children: new[] { Row(0) }));

            // Act
            Set(s_setHidden, false);
            Play(1.25);

            // Assert
            Assert.That(OpacityOf("row0"), Is.EqualTo(0.25f).Within(1e-3f));
        }

        [Test]
        public void Given_AMotionTakingItsLabelFromAbove_When_ItIsHiddenPartWayAndShown_Then_ItsEnterCompletes()
        {
            // Arrange
            var completed = 0;
            Mount(false, label => Around(label, s_linear,
                V.Motion(variants: s_poses, transition: s_linear, onEnterComplete: () => completed++)));
            Play(0.25);
            Set(s_setHidden, true);

            // Act
            Set(s_setHidden, false);
            Play(2);

            // Assert
            Assert.That(completed, Is.EqualTo(1));
        }

        private static readonly (string From, string To, Func<VisualElement, float> Read)[] s_values =
        {
            ("w-[0px]", "w-[100px]", static box => box.style.width.value.value / 100f),
            ("bg-[#000000]", "bg-[#ffffff]", static box => box.style.backgroundColor.value.r),
            ("translate-x-[0px]", "translate-x-[100px]", static box => box.style.translate.value.x.value / 100f),
        };

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void Given_AMotionMovingAValuePartWay_When_ItIsHiddenAndShown_Then_ItGoesOnFromWhereItStopped(int value)
        {
            // Arrange
            var (from, to, read) = s_values[value];
            var poses = new Dictionary<string, MotionVariant> { ["hidden"] = from, ["visible"] = to };
            Mount(false, label => Around(label, s_linear, V.Motion(name: "box", variants: poses, transition: s_linear)));
            Play(0.25);
            Set(s_setHidden, true);
            Play(2);

            // Act
            Set(s_setHidden, false);
            Play(0.25);

            // Assert
            Assert.That(read(Root.Q<VisualElement>("box")!), Is.EqualTo(0.4375f).Within(5e-3f));
        }

        [Test]
        public void Given_AMotionPartWay_When_ItsLabelChangesInTheCommitThatHidesIt_Then_ItMovesFromWhereItStoppedAtTheShow()
        {
            // Arrange
            Mount(false, Below);
            Play(0.25);
            s_setLabel.Invoke("dim");
            Set(s_setHidden, true);
            Play(2);

            // Act
            Set(s_setHidden, false);
            Play(0.5);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.325f).Within(1e-3f));
        }

        private static AnimationSequenceControls s_sequence;

        [Component(Compiler = false)]
        private static VNode SequenceHost()
        {
            var (hidden, setHidden) = Hooks.UseState(false);
            s_setHidden = setHidden;
            var (state, controls) = Hooks.UseAnimationSequence(s_steps, deps: Array.Empty<object>());
            s_sequence = controls;
            return V.Activity(hidden ? ActivityMode.Hidden : ActivityMode.Visible, new VNode[]
            {
                V.Motion(name: "box", variants: s_poses, initial: "hidden", animate: state.CurrentLabel, transition: state.CurrentTransition),
            });
        }

        private static readonly AnimationSequenceStep[] s_steps = { AnimationSequenceStep.To("visible", s_linear) };

        [Test]
        public void Given_AMotionASequencePlays_When_ItIsShownAgainAndTheSequenceStops_Then_ItStopsToo()
        {
            // Arrange
            _mounted = V.Mount(Root, V.Component(SequenceHost, key: "host"), new MountOptions { MotionClock = _clock! });
            Settle();
            Set(s_setHidden, true);
            Set(s_setHidden, false);
            Play(0.25);

            // Act
            s_sequence.Speed = 0f;
            Play(0.5);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.25f).Within(1e-3f));
        }

        private static VNode Presence(string label, IReadOnlyDictionary<string, MotionVariant> poses,
            AnimatePresenceMode mode = AnimatePresenceMode.Sync, Action? onExitComplete = null)
            => V.AnimatePresence(new[]
            {
                label == "gone" ? null : V.Motion(key: "child", name: "box", variants: poses, initial: "hidden", animate: label,
                    exit: "out", transition: s_linear),
            }, mode: mode, onExitComplete: onExitComplete);

        private int RunningOn()
        {
            var scheduler = _mounted!.Root.Reconciler!.Context.StyleAnimationScheduler;
            return ((System.Collections.IDictionary)scheduler.GetType()
                .GetField("_runningOn", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(scheduler)!).Count;
        }

        [Test]
        public void Given_ALabelThatLeftAValueOfTheEnterRunning_When_ItsActivityHides_Then_ThatValueStopsToo()
        {
            // Arrange
            var poses = new Dictionary<string, MotionVariant>
            {
                ["hidden"] = "opacity-0 rotate-90", ["visible"] = "opacity-100", ["dim"] = "opacity-40",
            };
            Mount(false, label => V.Motion(variants: poses, initial: "hidden", animate: label, transition: s_linear));
            Play(0.25);
            Set(s_setLabel, "dim");
            var running = RunningOn();

            // Act
            Set(s_setHidden, true);

            // Assert
            Assert.That(running + ">" + RunningOn(), Is.EqualTo("1>0"));
        }

        [Test]
        public void Given_AReturnPartWay_When_ItIsHidden_Then_ItStopsAtOnce()
        {
            // Arrange
            var poses = new Dictionary<string, MotionVariant>(s_poses) { ["out"] = "opacity-0" };
            Mount(false, label => Presence(label, poses));
            Play(2);
            Set(s_setLabel, "gone");
            Play(0.5);
            Set(s_setLabel, "visible");
            Play(0.25);

            // Act
            Set(s_setHidden, true);

            // Assert
            Assert.That(_mounted!.Root.Reconciler!.Context.StyleAnimationScheduler.IsEntering(Root.Q<VisualElement>("box")!), Is.False);
        }

        [Test]
        public void Given_AReturnCommittedAsItsActivityHides_When_TimePasses_Then_NothingPlays()
        {
            // Arrange
            var poses = new Dictionary<string, MotionVariant>(s_poses) { ["out"] = "opacity-0" };
            Mount(false, label => Presence(label, poses));
            Play(2);
            Set(s_setLabel, "gone");
            Play(0.5);

            // Act
            s_setLabel.Invoke("visible");
            Set(s_setHidden, true);

            // Assert
            Assert.That(_mounted!.Root.Reconciler!.Context.StyleAnimationScheduler.IsEntering(Root.Q<VisualElement>("box")!), Is.False);
        }

        // A child that leaves in a second, with a box taking its labels in an Activity of its own. slow: beside a row that
        // takes four seconds to leave.
        private static VNode LeavingAround(string label, bool hidden, bool slow = false, Action? onExitComplete = null)
        {
            var poses = new Dictionary<string, MotionVariant>(s_poses) { ["out"] = "opacity-0" };
            var around = new Dictionary<string, MotionVariant> { ["hidden"] = "", ["visible"] = "", ["dim"] = "", ["out"] = "" };
            return V.AnimatePresence(new[]
            {
                label == "gone" ? null : V.Motion(key: "child", variants: around, initial: "hidden", animate: "visible", exit: "out",
                    transition: s_linear, children: new VNode?[]
                    {
                        V.Activity(hidden ? ActivityMode.Hidden : ActivityMode.Visible,
                            new VNode[] { V.Motion(name: "box", variants: poses, transition: s_linear) }),
                        slow ? V.Motion(variants: poses, transition: new StyleTransitionConfig
                        {
                            Type = TransitionType.Bezier, DurationSec = 4f, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
                        }) : null,
                    }),
            }, onExitComplete: onExitComplete);
        }

        private bool Plays()
        {
            var scheduler = _mounted!.Root.Reconciler!.Context.StyleAnimationScheduler;
            var box = Root.Q<VisualElement>("box")!;
            return scheduler.IsEntering(box) || scheduler.IsExiting(box);
        }

        [Test]
        public void Given_AHiddenMotionInAPresenceChild_When_TheChildLeaves_Then_ItPlaysNoExit()
        {
            // Arrange
            Mount(false, label => LeavingAround(label, hidden: true, slow: true));
            Play(4);

            // Act
            Set(s_setLabel, "gone");

            // Assert
            Assert.That(Plays(), Is.False);
        }

        [Test]
        public void Given_AHiddenMotionInAPresenceChild_When_TheChildLeaves_Then_ItsRemovalWaitsForNoExitOfIt()
        {
            // Arrange
            var completed = 0;
            Mount(false, label => LeavingAround(label, hidden: true, onExitComplete: () => completed++));
            Play(2);

            // Act
            Set(s_setLabel, "gone");

            // Assert
            Assert.That(completed, Is.EqualTo(1));
        }

        // The label dim keeps the child, and hides the Activity in it.
        [TestCase(0.5, false)]
        [TestCase(2, true)]
        public void Given_AMotionOfALeavingChildPartWayOrDone_When_TheChildReturnsInTheUpdateThatHidesIt_Then_NothingPlays(
            double left, bool slow)
        {
            // Arrange
            Mount(false, label => LeavingAround(label, hidden: label == "dim", slow));
            Play(4);
            Set(s_setLabel, "gone");
            Play(left);

            // Act
            Set(s_setLabel, "dim");

            // Assert
            Assert.That(Plays(), Is.False);
        }

        [Test]
        public void Given_AMotionOfALeavingChildPartWay_When_TheChildReturnsHiddenAndIsShown_Then_ItGoesOnFromWhereItsExitStopped()
        {
            // Arrange
            Mount(false, label => LeavingAround(label, hidden: label == "dim"));
            Play(2);
            Set(s_setLabel, "gone");
            Play(0.5);
            Set(s_setLabel, "dim");
            Play(2);

            // Act
            Set(s_setLabel, "visible");
            Play(0.5);

            // Assert
            Assert.That(Opacity, Is.EqualTo(0.75f).Within(1e-3f));
        }

        [Component(Compiler = false)]
        private static VNode InnerHost(int _)
        {
            var (hidden, setHidden) = Hooks.UseState(false);
            s_setInnerHidden = setHidden;
            var poses = new Dictionary<string, MotionVariant>(s_poses) { ["out"] = "opacity-0" };
            return V.Activity(hidden ? ActivityMode.Hidden : ActivityMode.Visible,
                new VNode[] { V.Motion(name: "box", variants: poses, transition: s_linear) });
        }

        private static StateUpdater<bool> s_setInnerHidden;

        [Test]
        public void Given_ALeavingChild_When_AnActivityInItHidesTheMotionItWaitsFor_Then_ItsExitCompletesAtOnce()
        {
            // Arrange
            var completed = 0;
            var around = new Dictionary<string, MotionVariant> { ["hidden"] = "", ["visible"] = "", ["out"] = "" };
            Mount(false, label => V.AnimatePresence(new[]
            {
                label == "gone" ? null : V.Motion(key: "child", variants: around, initial: "hidden", animate: "visible", exit: "out",
                    transition: s_linear, children: new VNode[] { V.Component(InnerHost, 0, key: "inner") }),
            }, onExitComplete: () => completed++));
            Play(2);
            Set(s_setLabel, "gone");
            Play(0.25);

            // Act
            Set(s_setInnerHidden, true);

            // Assert
            Assert.That(completed, Is.EqualTo(1));
        }

        [TestCase(AnimatePresenceMode.Sync)]
        [TestCase(AnimatePresenceMode.PopLayout)]
        public void Given_AnExitPartWay_When_ItsActivityIsHiddenAndShown_Then_TheChildIsGoneAndItsExitCompletedOnce(AnimatePresenceMode mode)
        {
            // Arrange
            var completed = 0;
            var poses = new Dictionary<string, MotionVariant>(s_poses) { ["out"] = "opacity-0" };
            Mount(false, label => Presence(label, poses, mode, () => completed++));
            Play(2);
            Set(s_setLabel, "gone");
            Play(0.25);

            // Act
            Set(s_setHidden, true);
            Set(s_setHidden, false);

            // Assert
            Assert.That(Root.Q<VisualElement>("box") == null ? completed : -1, Is.EqualTo(1));
        }

        [Test]
        public void Given_AHoverInForce_When_ThePointerLeavesAsTheMotionHides_Then_TheShowDrawsItWithoutTheHover()
        {
            // Arrange
            VelvetStyleUtilities.AttachTo(Root);
            Mount(false, label => V.Motion(name: "box", variants: s_poses, animate: label, whileHoverClass: "opacity-20",
                transition: s_linear, enterOnMount: false));
            var box = Root.Q<VisualElement>("box")!;
            using (var over = PointerOverEvent.GetPooled()) box.SimulateEvent(over);
            Set(s_setHidden, true);
            using (var left = PointerOutEvent.GetPooled()) box.SimulateEvent(left);

            // Act
            Set(s_setHidden, false);
            Play(2);

            // Assert
            Assert.That(box.resolvedStyle.opacity, Is.EqualTo(1f).Within(1e-3f));
        }

        [Test]
        public void Given_ALayoutIdOnTheVisibleTab_When_AHiddenTabMountsUnderIt_Then_TheVisibleOneIsStillDrawn()
        {
            // Arrange
            Mount(false, Tabs);

            // Act
            Play(2);

            // Assert
            Assert.That(Root.Q<VisualElement>("a")!.resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
        }

        [Test]
        public void Given_ALayoutIdOnTheVisibleTab_When_AHiddenTabUnderItRendersAgain_Then_TheVisibleOneIsStillDrawn()
        {
            // Arrange
            Mount(false, label => V.Div(children: new VNode[]
            {
                Underline("a", 0),
                V.Activity(ActivityMode.Hidden, new VNode[]
                {
                    V.Motion(name: "b", layoutId: "underline", transition: s_linear,
                        className: $"absolute left-[{(label == "dim" ? 400 : 300)}px] top-[0px] w-[100px] h-[10px]"),
                }, key: "b"),
            }));
            Play(2);

            // Act
            Set(s_setLabel, "dim");
            Play(2);

            // Assert
            Assert.That(Root.Q<VisualElement>("a")!.resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
        }

        [TestCase("dim", "b", -225f)]
        [TestCase("visible", "a", 225f)]
        public void Given_ALayoutIdOnEachTab_When_TheTabsSwitch_Then_TheShownOneMovesFromTheOther(string label, string shown, float expected)
        {
            // Arrange
            Mount(false, Tabs);
            Set(s_setLabel, label == "visible" ? "dim" : "visible");
            Play(2);

            // Act
            Set(s_setLabel, label);
            Play(0.25);

            // Assert
            Assert.That(Root.Q<VisualElement>(shown)!.style.translate.value.x.value, Is.EqualTo(expected).Within(1f));
        }
    }
}
