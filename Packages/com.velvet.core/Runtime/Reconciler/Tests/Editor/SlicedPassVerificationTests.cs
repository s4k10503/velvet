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
    /// Specifies when the row models are compared with the live lists across the slices of a time-sliced pass: whole
    /// where the pass ends with its walk finished, and by the probes alone where it parked.
    /// </summary>
    [TestFixture]
    internal sealed class SlicedPassVerificationTests
    {
        private const double TinyBudgetMs = 1e-6;
        private const string Drift = "ContainerRows drifted";

        private static int s_rowCount;
        private static ComponentFiber s_fiber;

        private Reconciler _reconciler = null!;
        private VisualElement _root = null!;
        private int _drifts;
        private IDisposable _mounted;

        [SetUp]
        public void SetUp()
        {
            FiberWorkLoop.IsInDiscreteEvent = false;
            _reconciler = new Reconciler();
            _root = new VisualElement();
            _drifts = 0;
            s_rowCount = 8;
            s_fiber = null;
            _mounted = null;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= CountDrift;
            // A walk left parked keeps its drifted container for the next verification, which the unmount below and
            // the next case both run.
            LogAssert.ignoreFailingMessages = true;
            ChildListWrites.VerifyTouched();
            LogAssert.ignoreFailingMessages = false;
            _mounted?.Dispose();
            _reconciler.Dispose();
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

        // The walk patches the rows it keeps before it appends, and only an append writes the container.
        private const int RowsOnceAppending = 10;

        // A move that keeps the count and the first and last child, so the probes cannot see it.
        private static void MoveAnInteriorRow(VisualElement container) => container[3].PlaceBehind(container[1]);

        private void ParkWhileAppending()
        {
            var initial = Labels(8);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), initial);
            _reconciler.Reconcile(_root, initial, Labels(40), TinyBudgetMs);
            while (_reconciler.HasPendingWork && _root.childCount <= RowsOnceAppending)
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
            while (fiber.HasPendingReconcileWorkForTest() && _root.childCount <= RowsOnceAppending)
            {
                FiberWorkLoop.ContinueReconcile(fiber);
            }
            return fiber;
        }

        [Test]
        public void Given_AParkedPassWhoseContainerDrifted_When_TheNextSliceWritesItAndParks_Then_TheDriftIsNotYetReported()
        {
            // Arrange
            ParkWhileAppending();
            MoveAnInteriorRow(_root);
            var before = _root.childCount;
            Application.logMessageReceived += CountDrift;

            // Act
            _reconciler.ContinueReconcile(TinyBudgetMs);

            // Assert
            Assert.That(_reconciler.HasPendingWork && _root.childCount > before ? _drifts : -1, Is.Zero);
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

        [Test]
        public void Given_AParkedComponentPassWhoseContainerDrifted_When_TheNextSliceWritesItAndParks_Then_TheDriftIsNotYetReported()
        {
            // Arrange
            _mounted = V.Mount(_root, V.Component(Rows, key: "rows"));
            var fiber = ParkAComponentWhileAppending();
            MoveAnInteriorRow(_root);
            var before = _root.childCount;
            Application.logMessageReceived += CountDrift;

            // Act
            FiberWorkLoop.ContinueReconcile(fiber);

            // Assert
            Assert.That(fiber.HasPendingReconcileWorkForTest() && _root.childCount > before ? _drifts : -1, Is.Zero);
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

        [Test]
        public void Given_AContainerAParkedPassKept_When_ItDriftsAndAPassEndsUnparked_Then_ItIsReported()
        {
            // Arrange
            var container = new VisualElement();
            for (var i = 0; i < 5; i++)
            {
                ChildListWrites.Add(container, new VisualElement());
            }
            ChildListWrites.VerifyTouched(parked: true);
            MoveAnInteriorRow(container);
            LogAssert.Expect(LogType.Assert, new Regex(Drift));
            Application.logMessageReceived += CountDrift;

            // Act
            ChildListWrites.VerifyTouched();

            // Assert
            Assert.That(_drifts, Is.EqualTo(1));
        }

        [Test]
        public void Given_AForeignWriteTheProbesSee_When_AParkedPassEnds_Then_ItIsReported()
        {
            // Arrange
            var container = new VisualElement();
            ChildListWrites.Add(container, new VisualElement());
            ChildListWrites.Add(container, new VisualElement());
            container[0].BringToFront();
            LogAssert.Expect(LogType.Assert, new Regex(Drift));
            Application.logMessageReceived += CountDrift;

            // Act
            ChildListWrites.VerifyTouched(parked: true);

            // Assert
            Assert.That(_drifts, Is.EqualTo(1));
        }
    }
}
