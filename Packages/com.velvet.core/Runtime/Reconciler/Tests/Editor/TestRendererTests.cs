#nullable enable
using System;
using NUnit.Framework;
using Velvet.TestUtilities;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    /// <summary>
    /// Trees whose components render no element, on a host that knows nothing of UI Toolkit: what the mount takes from that
    /// host, and what drives the tree on it.
    /// </summary>
    [TestFixture]
    internal sealed class TestRendererTests
    {
        private EventLog _log = null!;

        [SetUp]
        public void SetUp() => _log = new EventLog();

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
            return FiberLane.IsExpired(counter!, FiberUpdatePriority.Transition);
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
                V.Mount(_ => host = new ThrowingHost(_log), _log.Provide(V.Component(Counter)), new MountOptions());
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
