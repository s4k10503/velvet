#nullable enable
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// The plays of Motions inside a V.Activity, as motion.dev 12.23 takes them inside React's Activity. Each play here is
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

        private HeldMotionClock _clock = null!;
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
            _mounted = V.Mount(Root, V.Component(Host, hidden, key: "host"), new MountOptions { MotionClock = _clock });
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
                _clock.Now += HeldMotionClock.FrameSec;
                Tick();
            }
        }

        private float Opacity => Root.Q<VisualElement>("box") is { } box ? box.style.opacity.value : float.NaN;

        private static VNode Box(string label, Action? onEnterComplete = null, string? key = null)
            => V.Motion(key: key, name: "box", variants: s_poses, initial: "hidden", animate: label, exit: "hidden",
                transition: s_linear, onEnterComplete: onEnterComplete);

        private static VNode Below(string label)
            => V.Motion(variants: new Dictionary<string, MotionVariant> { ["hidden"] = "", ["visible"] = "", ["dim"] = "" },
                initial: "hidden", animate: label, transition: s_linear,
                children: new VNode[] { V.Motion(name: "box", variants: s_poses, transition: s_linear) });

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

        // motion.dev keeps this child for good, entering again at the show. It leaves here, as the render says.
        [Test]
        public void Given_APresenceChildRemovedWhileHidden_When_ItIsShown_Then_TheChildIsGone()
        {
            // Arrange
            Mount(false, label => V.AnimatePresence(new[] { label == "visible" ? Box(label, key: "child") : null }));
            Play(2);
            Set(s_setHidden, true);
            Set(s_setLabel, "dim");

            // Act
            Set(s_setHidden, false);

            // Assert
            Assert.That(Root.Q<VisualElement>("box"), Is.Null);
        }

        [Test]
        public void Given_APresenceChildPartWayThroughItsExit_When_ItIsHidden_Then_TheExitCompletesThere()
        {
            // Arrange
            var completed = 0;
            Mount(false, label => V.AnimatePresence(
                new[] { label == "visible" ? Box(label, key: "child") : null }, onExitComplete: () => completed++));
            Play(2);
            Set(s_setLabel, "dim");
            Play(0.25);

            // Act
            Set(s_setHidden, true);

            // Assert
            Assert.That(completed, Is.EqualTo(1));
        }
    }
}
