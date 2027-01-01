using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;
using System.Text.RegularExpressions;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies when the row models are compared with the live lists across the slices of a time-sliced pass: by the
    /// probes alone where a pass parked, and whole once no walk of the context is parked, not by the passes that run
    /// between the slices.
    /// </summary>
    [TestFixture]
    internal sealed class SlicedPassVerificationTests
    {
        private const double TinyBudgetMs = 1e-6;
        private const string Drift = "ContainerRows drifted";

        private static int s_rowCount;
        private static ComponentFiber s_fiber;
        private static ComponentFiber s_tickerFiber;

        private Reconciler _reconciler = null!;
        private VisualElement _root = null!;
        private int _drifts;
        private IDisposable _mounted;

        [SetUp]
        public void SetUp()
        {
            FiberWorkLoop.IsInDiscreteEvent = false;
            _reconciler = HostReconciler.Create();
            _root = new VisualElement();
            _drifts = 0;
            s_rowCount = 8;
            s_fiber = null;
            s_tickerFiber = null;
            _mounted = null;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= CountDrift;
            // A case leaves its container drifted, which the unmount below can report.
            LogAssert.ignoreFailingMessages = true;
            _mounted?.Dispose();
            _reconciler.Dispose();
            ChildListWrites.VerifyTouched();
            LogAssert.ignoreFailingMessages = false;
        }

        private void CountDrift(string message, string stack, LogType type)
        {
            if (message.Contains(Drift)) _drifts++;
        }

        private static VNode[] Labels(int count)
            => Enumerable.Range(0, count).Select(i => (VNode)V.Label(key: "row-" + i, text: "row")).ToArray();

        [Component]
        private static VNode Rows()
        {
            s_fiber = FiberAmbientStack.Current;
            return V.Fragment(children: Labels(s_rowCount));
        }

        [Component]
        private static VNode Ticker()
        {
            s_tickerFiber = FiberAmbientStack.Current;
            return V.Label(text: "tick");
        }

        [Component]
        private static VNode RowsBesideATicker()
            => V.Fragment(children: new VNode[]
            {
                V.Component(Rows, key: "rows"),
                V.Div(key: "beside", children: new VNode[] { V.Component(Ticker, key: "ticker") }),
            });

        // The walk patches the eight rows it keeps before it appends, so it has to be taken past them.
        private const int SlicesIntoTheAppends = 12;

        // A move that keeps the count and the first and last child, so the probes cannot see it.
        private static void MoveAnInteriorRow(VisualElement container) => container[3].PlaceBehind(container[1]);

        private void ParkWhileAppending()
        {
            var initial = Labels(8);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), initial);
            _reconciler.Reconcile(_root, initial, Labels(40), TinyBudgetMs);
            for (var slice = 0; slice < SlicesIntoTheAppends; slice++)
            {
                _reconciler.ContinueReconcile(TinyBudgetMs);
            }
        }

        private ComponentFiber ParkAComponentWhileAppending()
        {
            var fiber = s_fiber;
            s_rowCount = 40;
            fiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            fiber.FlushStateWithTinyBudgetForTest();
            for (var slice = 0; slice < SlicesIntoTheAppends; slice++)
            {
                FiberWorkLoop.ContinueReconcile(fiber);
            }
            return fiber;
        }

        // GREEN_ON_BASE(characterization): the base reports a drift only where the pass completes as well.
        [Test]
        public void Given_AParkedPassWhoseContainerDrifted_When_TheNextSliceParks_Then_TheDriftIsNotYetReported()
        {
            // Arrange
            ParkWhileAppending();
            MoveAnInteriorRow(_root);
            Application.logMessageReceived += CountDrift;

            // Act
            _reconciler.ContinueReconcile(TinyBudgetMs);

            // Assert
            Assert.That(_reconciler.HasPendingWork ? _drifts : -1, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base reports the drift at the slice that follows it. Drop the
        // comparison where a top-level pass ends and nothing reports it.
        [Test]
        public void Given_AParkedPassWhoseContainerDrifted_When_TheWalkFinishes_Then_TheDriftIsReported()
        {
            // Arrange
            ParkWhileAppending();
            MoveAnInteriorRow(_root);
            LogAssert.Expect(LogType.Assert, new Regex(Drift));
            Application.logMessageReceived += CountDrift;

            // Act
            while (_reconciler.HasPendingWork)
            {
                _reconciler.ContinueReconcile(TinyBudgetMs);
            }

            // Assert
            Assert.That(_drifts, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): the base reports a drift only where the pass completes as well.
        [Test]
        public void Given_AParkedComponentPassWhoseContainerDrifted_When_TheNextSliceParks_Then_TheDriftIsNotYetReported()
        {
            // Arrange
            _mounted = V.Mount(_root, V.Component(Rows, key: "rows"));
            var fiber = ParkAComponentWhileAppending();
            MoveAnInteriorRow(_root);
            Application.logMessageReceived += CountDrift;

            // Act
            FiberWorkLoop.ContinueReconcile(fiber);

            // Assert
            Assert.That(fiber.HasPendingReconcileWorkForTest() ? _drifts : -1, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base reports the drift at the slice that follows it. Drop the
        // comparison where a wave ends and nothing reports it for a component's walk.
        [Test]
        public void Given_AParkedComponentPassWhoseContainerDrifted_When_TheWalkFinishes_Then_TheDriftIsReported()
        {
            // Arrange
            _mounted = V.Mount(_root, V.Component(Rows, key: "rows"));
            var fiber = ParkAComponentWhileAppending();
            MoveAnInteriorRow(_root);
            LogAssert.Expect(LogType.Assert, new Regex(Drift));
            Application.logMessageReceived += CountDrift;

            // Act
            fiber.DrainTimeSlicedReconcileForTest();

            // Assert
            Assert.That(_drifts, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): the base has compared and dropped the container by the end of the slice.
        // Leave a parked pass's containers in the touched set and the next pass's start compares them.
        [Test]
        public void Given_AParkedPassWhoseContainerDrifted_When_APassOfAnotherTreeRunsBetweenSlices_Then_TheDriftIsNotYetReported()
        {
            // Arrange
            ParkWhileAppending();
            MoveAnInteriorRow(_root);
            using var other = HostReconciler.Create();
            Application.logMessageReceived += CountDrift;

            // Act
            other.Reconcile(new VisualElement(), Array.Empty<VNode>(), Labels(2));

            // Assert
            Assert.That(_reconciler.HasPendingWork ? _drifts : -1, Is.Zero);
        }

        [Test]
        public void Given_AParkedComponentPassWhoseContainerDrifted_When_ASiblingRendersBetweenSlices_Then_ThePassCommitsFirstAndReportsTheDrift()
        {
            // Arrange
            _mounted = V.Mount(_root, V.Component(RowsBesideATicker, key: "both"));
            var fiber = ParkAComponentWhileAppending();
            MoveAnInteriorRow(_root);
            var parked = fiber.HasPendingReconcileWorkForTest();
            LogAssert.Expect(LogType.Assert, new Regex(Drift));
            Application.logMessageReceived += CountDrift;

            // Act
            s_tickerFiber.ScheduleRerenderForTest(FiberUpdatePriority.Normal);
            FiberWorkLoop.FlushState(s_tickerFiber);

            // Assert — -1 where nothing parked, which the expected value cannot equal.
            Assert.That(parked ? _drifts : -1, Is.EqualTo(1));
        }

        [Test]
        public void Given_AContainerAParkedPassKept_When_ItDriftsAndAPassEndsWithNothingParked_Then_ItIsReported()
        {
            // Arrange
            var context = _reconciler.Context;
            var container = new VisualElement();
            for (var i = 0; i < 5; i++)
            {
                ElementLists.Add(container, new VisualElement());
            }
            context.ParkedDiffParents[this] = container.AsInstance();
            ChildListWrites.VerifyPass(context, passParked: true);
            context.ParkedDiffParents.Remove(this);
            MoveAnInteriorRow(container);
            LogAssert.Expect(LogType.Assert, new Regex(Drift));
            Application.logMessageReceived += CountDrift;

            // Act
            ChildListWrites.VerifyPass(context, passParked: false);

            // Assert
            Assert.That(_drifts, Is.EqualTo(1));
        }

        [Test]
        public void Given_AForeignWriteTheProbesSee_When_AParkedPassEnds_Then_ItIsReported()
        {
            // Arrange
            var context = _reconciler.Context;
            var container = new VisualElement();
            ElementLists.Add(container, new VisualElement());
            ElementLists.Add(container, new VisualElement());
            container[0].BringToFront();
            context.ParkedDiffParents[this] = container.AsInstance();
            LogAssert.Expect(LogType.Assert, new Regex(Drift));
            Application.logMessageReceived += CountDrift;

            // Act
            ChildListWrites.VerifyPass(context, passParked: true);

            // Assert
            Assert.That(_drifts, Is.EqualTo(1));
        }
    }
}
