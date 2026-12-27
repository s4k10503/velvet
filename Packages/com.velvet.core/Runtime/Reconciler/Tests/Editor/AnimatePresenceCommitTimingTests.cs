using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a presence's starts wait for the pass to apply its writes rather than run while it renders: a component
    /// rendered after the presence row, in the same pass, reads what the pass has started so far. An exit start is
    /// read from the leaving child's element, which a started exit puts its exit-from class on; an enter start from
    /// the entering child's, which a started enter puts its enter-from class on. A child the pass adds and then takes
    /// down again is played no enter.
    /// </summary>
    [TestFixture]
    internal sealed class AnimatePresenceCommitTimingTests
    {
        private static readonly StyleTransitionConfig s_timedConfig = new()
        {
            EnterFromClass = "test-enter-from",
            EnterToClass = "test-enter-to",
            ExitFromClass = "test-exit-from",
            ExitToClass = "test-exit-to",
            DurationSec = 0.3f,
        };

        private static readonly StyleTransitionConfig s_instantConfig = new()
        {
            EnterFromClass = "test-enter-from",
            EnterToClass = "test-enter-to",
            ExitFromClass = "test-exit-from",
            ExitToClass = "test-exit-to",
            DurationSec = 0f,
        };

        private static ComponentFiber s_hostFiber;
        private static VisualElement s_leaving;
        private static int s_generation;
        private static int s_enterCompletes;
        private static string s_exitReadInRender;
        private static VisualElement s_enteringContent;
        private static string s_enterReadInRender;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_hostFiber = null;
            s_leaving = null;
            s_generation = 0;
            s_enterCompletes = 0;
            s_exitReadInRender = "the probe never rendered the change";
            s_enteringContent = null;
            s_enterReadInRender = "the probe never rendered the change";
        }

        [Test]
        public void Given_APresenceChildLeaving_When_ALaterComponentRendersInTheSamePass_Then_ItsExitHasNotStarted()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            mounted.DrainForTest();
            s_leaving = _root.Q("item-b");
            s_generation = 1;

            // Act
            s_hostFiber.ScheduleRerenderForTest(FiberUpdatePriority.Normal);
            mounted.DrainForTest();

            // Assert
            Assert.That(s_exitReadInRender, Is.EqualTo("not-started"));
        }

        // GREEN_ON_BASE(characterization): the base starts an enter where the pass that adds its child commits.
        // Have HostCommitQueue.WritePresence call write() at once and the enter reads `started` in the later render.
        [Test]
        public void Given_APresenceChildEntering_When_ALaterComponentRendersInTheSamePass_Then_ItsEnterHasNotStarted()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            mounted.DrainForTest();
            s_leaving = _root.Q("item-b");
            s_generation = 1;

            // Act
            s_hostFiber.ScheduleRerenderForTest(FiberUpdatePriority.Normal);
            mounted.DrainForTest();

            // Assert
            Assert.That(s_enterReadInRender, Is.EqualTo("not-started"));
        }

        [Test]
        public void Given_AChildAddedInARender_When_ABoundaryCatchDiscardsThatRender_Then_ItsEnterNeverCompletes()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(BoundaryHostRender, key: "host"),
                new MountOptions { OnCaughtError = (_, _) => { } });
            mounted.DrainForTest();
            s_generation = 1;

            // Act — the sibling after the presence throws, so the boundary takes down the child the presence added.
            s_hostFiber.ScheduleRerenderForTest(FiberUpdatePriority.Normal);
            mounted.DrainForTest();

            // Assert — a boundary that caught nothing reads -1.
            Assert.That(_root.Q("caught") != null ? s_enterCompletes : -1, Is.EqualTo(0));
        }

        [Component(Compiler = false)]
        private static VNode ThrowerRender(ProbeProps props)
            => props.Generation == 1
                ? throw new InvalidOperationException("render throw")
                : V.Label(text: "thrower");

        [Component(Compiler = false)]
        private static VNode BoundaryHostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var generation = s_generation;
            var entering = generation == 0
                ? Array.Empty<VNode>()
                : new VNode[]
                {
                    V.Motion(name: "item-c", key: "c", transition: s_instantConfig,
                        onEnterComplete: () => s_enterCompletes++,
                        children: new VNode[] { V.Label(text: "C") }),
                };
            return V.ErrorBoundary(_ => V.Label(name: "caught", text: "caught"), new VNode[]
            {
                V.AnimatePresence(key: "presence", children: entering),
                V.Component(ThrowerRender, new ProbeProps(generation), key: "thrower"),
            });
        }

        private sealed record ProbeProps(int Generation);

        // The tree does not hold the entering element until the pass applies, so it is reached through its content.
        private static string EnterOfTheEnteringChild()
            => s_enteringContent?.hierarchy.parent is not { } entering ? "never-created"
                : entering.ClassListContains("test-enter-from") ? "started" : "not-started";

        [Component(Compiler = false)]
        private static VNode ProbeRender(ProbeProps props)
        {
            if (props.Generation == 1)
            {
                s_exitReadInRender = s_leaving.ClassListContains("test-exit-from") ? "started" : "not-started";
                s_enterReadInRender = EnterOfTheEnteringChild();
            }
            return V.Label(text: "probe");
        }

        [Component(Compiler = false)]
        private static VNode HostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var generation = s_generation;
            return V.Fragment(new VNode[]
            {
                V.Div(key: "presence-row", children: new VNode[]
                {
                    V.AnimatePresence(key: "presence", children: PresenceChildren(generation)),
                }),
                V.Div(key: "probe-row", children: new VNode[]
                {
                    V.Component(ProbeRender, new ProbeProps(generation), key: "probe"),
                }),
            });
        }

        private static VNode[] PresenceChildren(int generation)
        {
            var kept = V.Motion(name: "item-a", key: "a", transition: s_timedConfig, enterOnMount: false,
                children: new VNode[] { V.Label(text: "A") });
            if (generation == 0)
            {
                return new[]
                {
                    kept,
                    V.Motion(name: "item-b", key: "b", transition: s_timedConfig, enterOnMount: false,
                        children: new VNode[] { V.Label(text: "B") }),
                };
            }
            return new[]
            {
                kept,
                V.Motion(name: "item-c", key: "c", transition: s_timedConfig,
                    children: new VNode[] { V.ScrollView(onCreated: element => s_enteringContent = element) }),
            };
        }
    }
}
