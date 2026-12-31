#nullable enable
using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    /// <summary>
    /// What drives a tree on the test renderer, over a tree <c>V.Mount</c> made: its scheduler is put in the place of the
    /// panel's once the tree is up, so what the core registers after that runs in the passes a case asks for.
    /// </summary>
    [TestFixture]
    internal sealed class TestRendererTests
    {
        private EventLog _log = null!;
        private MountedTree _mounted = null!;
        private TestHostScheduler _scheduler = null!;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _mounted = V.Mount(new VisualElement(), _log.Provide(V.Component(Counter.Render)));
            _mounted.DrainForTest();
            _scheduler = new TestHostScheduler(_ => true);
            var updates = _mounted.GetSchedulerForTest();
            var host = typeof(FiberBatchScheduler).GetField("<Host>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(nameof(FiberBatchScheduler), "Host");
            host.SetValue(updates, _scheduler);
            _log.Clear();
        }

        [TearDown]
        public void TearDown() => _mounted.Dispose();

        [Test]
        public void Given_AnUpdateMadeInAnAct_When_TheActReturns_Then_ItsPassiveEffectsHaveRun()
        {
            // Act
            _scheduler.Act(() => _log.Setter<int>("count").Invoke(1));

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("render:C=1 ins-x:C ins:C lay-x:C lay:C eff-x:C eff:C"));
        }

        [Test]
        public void Given_ATransitionStartedInAnAct_When_TheActReturns_Then_TheValueRenderedBehindThePendingFlag()
        {
            // Act
            _scheduler.Act(() => _log.Transition("t").Invoke(() => _log.Setter<int>("count").Invoke(5)));

            // Assert
            Assert.That(_log.ToString(), Does.StartWith("render:C=0 render:C=5 "));
        }

        [Test]
        public void Given_AnUpdateInTheQueue_When_OneStepRuns_Then_ItsPassiveEffectsWaitForTheNext()
        {
            // Arrange
            _log.Setter<int>("count").Invoke(1);

            // Act
            _scheduler.Step();

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("render:C=1 ins-x:C ins:C lay-x:C lay:C"));
        }

        [Test]
        public void Given_AButtonThatUpdates_When_ItsClickIsDispatched_Then_TheUpdateHasRenderedWithoutAPass()
        {
            // Arrange
            var renderer = new TestRenderer(new EventLog()) { Updates = _mounted.GetSchedulerForTest() };
            var button = (TestNode)renderer.Host.Create(V.Button(onClick: () => _log.Setter<int>("count").Invoke(1)), null).Value!;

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
            var renderer = new TestRenderer(new EventLog());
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
            var renderer = new TestRenderer(new EventLog());
            var node = (TestNode)renderer.Host.Create(
                V.Div("x", new FiberEventBinding[] { new PointerDownBinding() }), null).Value!;

            // Act
            void Act() => renderer.Dispatch(node, "pointerdown");

            // Assert
            Assert.Throws<NotSupportedException>(Act);
        }

        private static class Counter
        {
            [Component(Compiler = false)]
            internal static VNode Render()
            {
                var (count, _) = EventLog.UseState("count", 0);
                EventLog.UseTransition("t");
                EventLog.UseRender("C", count);
                EventLog.UseEffects("C", new object[] { count });
                return V.Div(name: "row");
            }
        }
    }
}
