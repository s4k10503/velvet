#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Velvet.TestUtilities;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    /// <summary>
    /// Trees on a host that knows nothing of UI Toolkit: what the mount and the removal of one take from that host, and what
    /// drives the tree on it.
    /// </summary>
    [TestFixture]
    internal sealed class TestRendererTests
    {
        private EventLog _log = null!;
        private TestNode _target = null!;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _target = TestNode.Container();
        }

        private TestRenderer Create(VNode tree) => TestRenderer.Create(_log.Provide(tree), log: _log);

        private TestRenderer CreateQuiet(VNode tree)
        {
            var renderer = Create(tree);
            renderer.Act();
            _log.Clear();
            return renderer;
        }

        [Test]
        public void Given_AComponent_When_ItIsMountedOnTheTestHost_Then_ItsPassiveEffectsWaitForAnAct()
        {
            // Act
            using var renderer = Create(V.Component(Counter));

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("render:C=0 ins:C lay:C"));
        }

        [Test]
        public void Given_AnUpdateMadeInAnAct_When_TheActReturns_Then_ItsPassiveEffectsHaveRun()
        {
            // Arrange
            using var renderer = CreateQuiet(V.Component(Counter));

            // Act
            renderer.Act(() => _log.Setter<int>("count").Invoke(1));

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("render:C=1 ins-x:C ins:C lay-x:C lay:C eff-x:C eff:C"));
        }

        [Test]
        public void Given_AComponentInsideAnother_When_TheInnerOneIsUpdated_Then_ItAloneRenders()
        {
            // Arrange
            using var renderer = CreateQuiet(V.Component(Outer));

            // Act
            renderer.Act(() => _log.Setter<int>("count").Invoke(1));

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("render:C=1 ins-x:C ins:C lay-x:C lay:C eff-x:C eff:C"));
        }

        [Test]
        public void Given_ATransitionStartedInAnAct_When_TheActReturns_Then_TheValueRenderedBehindThePendingFlag()
        {
            // Arrange
            using var renderer = CreateQuiet(V.Component(Counter));

            // Act
            renderer.Act(() => _log.Transition("t").Invoke(() => _log.Setter<int>("count").Invoke(5)));

            // Assert
            Assert.That(_log.ToString(), Does.StartWith("render:C=0 render:C=5 "));
        }

        [Test]
        public void Given_AnUpdateInTheQueue_When_OneStepRuns_Then_ItsPassiveEffectsWaitForTheNext()
        {
            // Arrange
            using var renderer = CreateQuiet(V.Component(Counter));
            _log.Setter<int>("count").Invoke(1);

            // Act
            renderer.Step();

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("render:C=1 ins-x:C ins:C lay-x:C lay:C"));
        }

        [TestCase(4999, ExpectedResult = false)]
        [TestCase(5000, ExpectedResult = true)]
        public bool Given_ATransitionQueuedAsTheHostsClockStarts_When_TheClockMoves_Then_ItExpiresByThatClock(double time)
        {
            // Arrange
            ComponentFiber? counter = null;
            using var renderer = CreateQuiet(V.Component<Action>(Reading, () => counter = FiberAmbientStack.Current));
            FiberWorkLoop.ScheduleRerender(counter!, FiberUpdatePriority.Transition);

            // Act
            renderer.Host.Passes.Now = time;

            // Assert
            return FiberLane.IsTransitionExpired(counter!);
        }

        [Test]
        public void Given_AComponentWithUseFrame_When_TheHostsClockTicks_Then_ItIsHandedTheFrame()
        {
            // Arrange
            using var renderer = CreateQuiet(V.Component(Framed));

            // Act
            renderer.Host.Frames.Tick(0.25f);

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("frame:0.25"));
        }

        [Test]
        public void Given_AnUpdateMadeInAFrame_When_TheFrameEnds_Then_ItWaitsForThePassAfterIt()
        {
            // Arrange
            using var renderer = CreateQuiet(V.Fragment(new VNode[] { V.Component(FramedUpdater), V.Component(Counter) }));

            // Act
            renderer.Host.Frames.Tick(0.25f);
            _log.Add("ticked");
            renderer.Step();

            // Assert
            Assert.That(_log.ToString(), Does.StartWith("ticked render:C=1 "));
        }

        [Test]
        public void Given_AMountedTree_When_ItIsDisposed_Then_TheHostIsDisposedBehindItsCleanups()
        {
            // Arrange
            // Starts as the failing value, for a cleanup that never runs.
            var disposedAtTheCleanup = true;
            TestRenderer renderer = null!;
            renderer = CreateQuiet(V.Component<Action>(Cleaned, () => disposedAtTheCleanup = renderer.Host.Disposed));

            // Act
            renderer.Dispose();

            // Assert
            Assert.That(renderer.Host.Disposed && !disposedAtTheCleanup, Is.True);
        }

        [Test]
        public void Given_ATreeWhoseFirstRenderLeavesAnErrorBehind_When_TheMountThrows_Then_TheHostIsDisposed()
        {
            // Arrange
            TestHost? host = null;

            // Act
            try
            {
                V.Mount(new RuntimeContext(), _ => host = new ThrowingHost(_log), _log.Provide(V.Component(Counter)), new MountOptions());
            }
            catch (InvalidOperationException)
            {
            }

            // Assert
            Assert.That(host!.Disposed, Is.True);
        }

        [Test]
        public void Given_AButtonThatUpdates_When_ItsClickIsDispatched_Then_TheUpdateHasRenderedWithoutAPass()
        {
            // Arrange
            using var renderer = CreateQuiet(V.Component(Counter));
            var button = (TestNode)renderer.Host.Create(V.Button(onClick: () => _log.Setter<int>("count").Invoke(1)), null).Value!;
            _log.Clear();

            // Act
            renderer.Dispatch(button, "clicked");

            // Assert
            Assert.That(_log.ToString(), Does.StartWith("render:C=1 "));
        }

        [Test]
        public void Given_AFieldWithAChangeHandler_When_AChangeIsDispatched_Then_ItIsHandedTheValue()
        {
            // Arrange
            string? handed = null;
            using var renderer = Create(V.Component(Counter));
            var field = (TestNode)renderer.Host.Create(V.TextField(value: "", onValueChanged: value => handed = value), null).Value!;

            // Act
            renderer.DispatchChange(field, "typed");

            // Assert
            Assert.That(handed, Is.EqualTo("typed"));
        }

        [Test]
        public void Given_APointerBinding_When_ItsEventIsDispatched_Then_TheRendererRefusesIt()
        {
            // Arrange
            using var renderer = Create(V.Component(Counter));
            var node = (TestNode)renderer.Host.Create(
                V.Div("x", new FiberEventBinding[] { new PointerDownBinding() }), null).Value!;

            // Act
            void Act() => renderer.Dispatch(node, "pointerdown");

            // Assert
            Assert.Throws<NotSupportedException>(Act);
        }

        private TestRenderer CreateTree()
        {
            var renderer = Create(V.Component(Tree));
            renderer.Act();
            return renderer;
        }

        private string HostWrites()
            => string.Join(" ", _log.ToString().Split(' ').Where(static entry => entry.StartsWith("host:")));

        private static TestNode Row(TestRenderer renderer, int index) => renderer.Host.Root.Rows[0].Rows[index];

        // Each of these fails where a cast to an element is left on the way of a mount.
        [Test]
        public void Given_ATreeOfElements_When_ItIsMounted_Then_TheHostHoldsIt()
        {
            // Act
            using var renderer = CreateTree();

            // Assert
            Assert.That(renderer.ToString(), Is.EqualTo(string.Join("\n",
                "<VisualElement name=\"root\">",
                "  <Label>",
                "    \"count:0\"",
                "  </Label>",
                "  <Button name=\"add\">",
                "    \"add\"",
                "  </Button>",
                "</VisualElement>")));
        }

        [Test]
        public void Given_AnElementWithARef_When_ItIsMounted_Then_TheRefIsHandedWhatTheHostMade()
        {
            // Act
            using var renderer = CreateTree();

            // Assert
            Assert.That(_log.ToString(), Does.Contain("ref:count:0"));
        }

        [Test]
        public void Given_AButtonInATree_When_ItsClickIsDispatched_Then_TheTextAloneIsWritten()
        {
            // Arrange
            using var renderer = CreateTree();
            _log.Clear();

            // Act
            renderer.Dispatch(Row(renderer, 1), "clicked");

            // Assert
            Assert.That(HostWrites(), Is.EqualTo("host:text:Label=count:1"));
        }

        [Test]
        public void Given_AKeyedListOnTheHost_When_ARowIsAdded_Then_ItAloneIsMadeAndPlaced()
        {
            // Arrange
            using var renderer = Create(V.Component(Rows));
            renderer.Act();
            _log.Clear();

            // Act
            renderer.Act(() => _log.Setter<int>("rows").Invoke(3));

            // Assert
            Assert.That(HostWrites(), Is.EqualTo("host:create:r2 host:append:r2"));
        }

        // Each of these fails where a cast to an element is left on the way of a removal.
        [Test]
        public void Given_AKeyedListOnTheHost_When_ARowIsRemoved_Then_ItAloneIsTakenOut()
        {
            // Arrange
            using var renderer = Create(V.Component(Rows));
            renderer.Act();
            _log.Clear();

            // Act
            renderer.Act(() => _log.Setter<int>("rows").Invoke(1));

            // Assert
            Assert.That(HostWrites(), Is.EqualTo("host:remove:r1"));
        }

        [Test]
        public void Given_ATreeOfElements_When_ItIsDisposed_Then_TheHostTearsEachDownOnceAndAParentAheadOfWhatItHolds()
        {
            // Arrange
            var renderer = CreateTree();

            // Act
            renderer.Dispose();

            // Assert
            Assert.That(string.Join(" ", renderer.Host.TornDown.Select(static node => node.Label)), Is.EqualTo("root Label add"));
        }

        [Test]
        public void Given_AnElementWithARef_When_ItsTreeIsDisposed_Then_TheRefsCleanupRunsAheadOfTheElementsRemoval()
        {
            // Arrange
            var renderer = CreateTree();
            _log.Clear();

            // Act
            renderer.Dispose();

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("unref host:remove:root"));
        }

        [Test]
        public void Given_APortalIntoWhatTheHostMade_When_ItIsMounted_Then_ItsRowsAreThere()
        {
            // Arrange
            using var renderer = Create(V.Component(PortalIntoAContainer, _target));

            // Act
            renderer.Act();

            // Assert
            Assert.That(_target.ToString(), Is.EqualTo("<Label name=\"held\">\n  \"held\"\n</Label>"));
        }

        [Test]
        public void Given_APortalIntoWhatTheHostMade_When_ItLeaves_Then_ItsRowsAreTakenOut()
        {
            // Arrange
            using var renderer = Create(V.Component(PortalIntoAContainer, _target));
            renderer.Act();
            _log.Clear();

            // Act
            renderer.Act(() => _log.Setter<bool>("shown").Invoke(false));

            // Assert
            Assert.That(HostWrites(), Is.EqualTo("host:remove:held"));
        }

        [Test]
        public void Given_APortalIntoTheElementItIsWrittenIn_When_ARowIsPutAheadOfIt_Then_TheRowStandsBehindThePortals()
        {
            // Arrange
            using var renderer = Create(V.Component(PortalIntoItsOwnParent));
            renderer.Act(() => _log.Setter<TestNode?>("target").Invoke(renderer.Host.Root.Rows[0]));

            // Act
            renderer.Act(() => _log.Setter<bool>("grown").Invoke(true));

            // Assert
            var names = renderer.Host.Root.Rows[0].Rows.Where(static row => !row.IsAnchor).Select(static row => row.Label);
            Assert.That(string.Join(" ", names), Is.EqualTo("first held new"));
        }

        // The test host has no IMotionHost.
        [Test]
        public void Given_APresenceOnAHostThatPlaysNothing_When_ItsMotionMounts_Then_TheEnterCompletes()
        {
            // Act
            using var renderer = Create(V.Component(MotionInAPresence));
            renderer.Act();

            // Assert
            Assert.That(_log.ToString(), Does.Contain("entered"));
        }

        [Test]
        public void Given_APresenceOnAHostThatPlaysNothing_When_ItsMotionLeaves_Then_ItsRowIsTakenOut()
        {
            // Arrange
            using var renderer = Create(V.Component(MotionInAPresence));
            renderer.Act();
            _log.Clear();

            // Act
            renderer.Act(() => _log.Setter<bool>("shown").Invoke(false));

            // Assert
            Assert.That(HostWrites(), Is.EqualTo("host:remove:moving"));
        }

        [Test]
        public void Given_APresenceOnAHostThatPlaysNothing_When_ItsMotionLeaves_Then_TheExitCompletesOnce()
        {
            // Arrange
            using var renderer = Create(V.Component(MotionInAPresence));
            renderer.Act();
            _log.Clear();

            // Act
            renderer.Act(() => _log.Setter<bool>("shown").Invoke(false));

            // Assert
            Assert.That(_log.ToString().Split(' ').Count(static entry => entry == "exited"), Is.EqualTo(1));
        }

        private static readonly Dictionary<string, MotionVariant> s_poses = new()
        {
            ["in"] = new MotionVariant("opacity-100"),
            ["out"] = new MotionVariant("opacity-0"),
        };

        private sealed class ThrowingHost : TestHost
        {
            internal ThrowingHost(EventLog log) : base(log)
            {
            }

            internal override void At(HostStep step, HostInstance at = default)
            {
                if (step == HostStep.PassEnding) throw new InvalidOperationException("thrown in a step");
            }
        }

        [Component(Compiler = false)]
        private static VNode? Counter()
        {
            var (count, _) = EventLog.UseState("count", 0);
            EventLog.UseTransition("t");
            EventLog.UseRender("C", count);
            EventLog.UseEffects("C", new object[] { count });
            return null;
        }

        [Component(Compiler = false)]
        private static VNode Tree()
        {
            var (count, setCount) = EventLog.UseState("count", 0);
            var log = EventLog.UseLog();
            var attach = Hooks.UseCallback<Func<TestNode, Action?>>(node =>
            {
                log.Add("ref:" + node.Text);
                return () => log.Add("unref");
            }, log);
            var label = V.Label(text: "count:" + count);
            label.HostRef = attach;
            return V.Div(name: "root", children: new VNode[]
            {
                label,
                V.Button(text: "add", name: "add", onClick: () => setCount.Invoke(previous => previous + 1)),
            });
        }

        [Component(Compiler = false)]
        private static VNode PortalIntoAContainer(TestNode target)
        {
            var (shown, _) = EventLog.UseState("shown", true);
            return V.Div(children: new VNode?[]
            {
                shown ? new PortalNode { HostTarget = target, Children = new VNode[] { V.Label(text: "held", name: "held") } } : null,
            });
        }

        [Component(Compiler = false)]
        private static VNode PortalIntoItsOwnParent()
        {
            var (target, _) = EventLog.UseState<TestNode?>("target", null);
            var (grown, _) = EventLog.UseState("grown", false);
            return V.Div(children: new VNode?[]
            {
                V.Div(name: "first", key: "first"),
                grown ? V.Div(name: "new", key: "new") : null,
                target == null ? null : new PortalNode { Key = "portal", HostTarget = target, Children = new VNode[] { V.Div(name: "held") } },
            });
        }

        [Component(Compiler = false)]
        private static VNode MotionInAPresence()
        {
            var (shown, _) = EventLog.UseState("shown", true);
            var log = EventLog.UseLog();
            return V.Div(children: new VNode?[]
            {
                V.AnimatePresence(onExitComplete: () => log.Add("exited"), children: new VNode?[]
                {
                    shown
                        ? V.Motion(key: "moving", name: "moving", duration: 0.3f, onEnterComplete: () => log.Add("entered"),
                            variants: s_poses, initial: "out", animate: "in", exit: "out")
                        : null,
                }),
            });
        }

        [Component(Compiler = false)]
        private static VNode Rows()
        {
            var (rows, _) = EventLog.UseState("rows", 2);
            return V.Div(children: Enumerable.Range(0, rows)
                .Select(static row => (VNode?)V.Label(name: "r" + row, key: "r" + row)).ToArray());
        }

        [Component(Compiler = false)]
        private static VNode Outer()
        {
            EventLog.UseRender("Outer", 0);
            return V.Fragment(new VNode[] { V.Component(Counter) });
        }

        [Component(Compiler = false)]
        private static VNode? Framed()
        {
            var log = EventLog.UseLog();
            Hooks.UseFrame(dt => log.Add("frame:" + dt.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            return null;
        }

        [Component(Compiler = false)]
        private static VNode? FramedUpdater()
        {
            var log = EventLog.UseLog();
            Hooks.UseFrame(_ => log.Setter<int>("count").Invoke(1));
            return null;
        }

        [Component(Compiler = false)]
        private static VNode? Reading(Action read)
        {
            read();
            return null;
        }

        [Component(Compiler = false)]
        private static VNode? Cleaned(Action cleanup)
        {
            Hooks.UseEffect(() => cleanup, Array.Empty<object>());
            return null;
        }
    }
}
