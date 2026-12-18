using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins when a presence change inside a transition starts its animations: the change is rendered by a
    /// time-sliced pass that parks after the presence row, with filler rows still to render, so the pass has
    /// not committed. An exit start is read from the leaving child's element, which a started exit puts its
    /// exit-from class on at the start; an enter start from the entering child's completion callback, which
    /// its zero-duration enter fires inside the play that starts it. Neither may have happened while the
    /// pass is parked.
    /// </summary>
    [TestFixture]
    internal sealed class AnimatePresenceParkedTransitionTests
    {
        private const int FillerRowCount = 8;

        private static readonly StyleTransitionConfig s_exitConfig = new()
        {
            EnterFromClass = "test-enter-from",
            EnterToClass = "test-enter-to",
            ExitFromClass = "test-exit-from",
            ExitToClass = "test-exit-to",
            DurationSec = 0.3f,
        };

        private static readonly StyleTransitionConfig s_enterConfig = new()
        {
            EnterFromClass = "test-enter-from",
            EnterToClass = "test-enter-to",
            ExitFromClass = "test-exit-from",
            ExitToClass = "test-exit-to",
            DurationSec = 0f,
        };

        private static ComponentFiber s_hostFiber;
        private static int s_generation;
        private static int s_fillerRenders;
        private static int s_enterCompletes;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_hostFiber = null;
            s_generation = 0;
            s_fillerRenders = 0;
            s_enterCompletes = 0;
        }

        [Test]
        public void Given_APresenceChangeInATransition_When_ThePassParksAfterThePresenceRow_Then_NoExitAndNoEnterHasStarted()
        {
            // Arrange — [a, b] settled under the host, whose later rows re-render on a generation change.
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            mounted.DrainForTest();
            var leaving = _root.Q("item-b");
            Assume.That(leaving, Is.Not.Null, "Precondition: the leaving child is mounted before the change");
            s_generation = 1;

            // Act — the transition pass renders the presence row (b leaves, c enters) and parks with filler
            // rows still to render; a filler render proves the presence row ahead of it was rendered, since
            // the rows render in order.
            s_hostFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            s_hostFiber.FlushStateWithTinyBudgetForTest();
            for (var slices = 0;
                 slices < 100 && s_fillerRenders == 0 && s_hostFiber.HasPendingReconcileWorkForTest();
                 slices++)
            {
                FiberWorkLoop.ContinueReconcile(s_hostFiber);
            }

            // Assert — a pass that never parked, or whose presence row no resume reached, reads as a sentinel
            // rather than the parked reading.
            var parkedReading = s_hostFiber.HasPendingReconcileWorkForTest() && s_fillerRenders > 0
                ? "exit:" + (leaving.ClassListContains("test-exit-from") ? "started" : "not-started")
                    + " enter-completes:" + s_enterCompletes
                : "the pass never parked short of the filler rows";
            Assert.That(parkedReading, Is.EqualTo("exit:not-started enter-completes:0"));
        }

        private sealed record FillerProps(int Generation);

        [Component(Compiler = false)]
        private static VNode FillerRowRender(FillerProps props)
        {
            s_fillerRenders++;
            return V.Label(text: "filler-" + props.Generation);
        }

        [Component(Compiler = false)]
        private static VNode HostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var generation = s_generation;
            var rows = new VNode[FillerRowCount + 1];
            rows[0] = V.Div(key: "presence-row", children: new VNode[]
            {
                V.AnimatePresence(key: "presence", children: PresenceChildren(generation)),
            });
            for (var i = 0; i < FillerRowCount; i++)
            {
                rows[i + 1] = V.Div(key: "filler-row-" + i, children: new VNode[]
                {
                    V.Component(FillerRowRender, new FillerProps(generation), key: "filler"),
                });
            }
            return V.Fragment(rows);
        }

        private static VNode[] PresenceChildren(int generation)
        {
            var kept = V.Motion(name: "item-a", key: "a", transition: s_exitConfig, enterOnMount: false,
                children: new VNode[] { V.Label(text: "A") });
            if (generation == 0)
            {
                return new[]
                {
                    kept,
                    V.Motion(name: "item-b", key: "b", transition: s_exitConfig, enterOnMount: false,
                        children: new VNode[] { V.Label(text: "B") }),
                };
            }
            return new[]
            {
                kept,
                V.Motion(name: "item-c", key: "c", transition: s_enterConfig,
                    onEnterComplete: () => s_enterCompletes++,
                    children: new VNode[] { V.Label(text: "C") }),
            };
        }
    }
}
