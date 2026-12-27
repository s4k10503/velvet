using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a row a keyed time-sliced pass creates in one slice, and reorders in a later one, keeps its mount: the
    /// content of a <c>V.Portal</c>, and a <c>z-*</c> element painted out of its slot.
    /// </summary>
    [TestFixture]
    internal sealed class ParkedPassCommitTests
    {
        private const string NeverParked = "never-parked";

        private sealed class Slicing
        {
            internal ComponentFiber Fiber;
            internal int Version;
            internal bool RowMounted;
            internal VisualElement Target;
        }

        private static void ParkBehindTheFirstRow(Slicing slicing)
        {
            slicing.Version = 1;
            slicing.Fiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            slicing.Fiber.FlushStateWithTinyBudgetForTest();
        }

        [Component(Compiler = false)]
        private static VNode NotesItsMount(Slicing slicing)
        {
            slicing.RowMounted = true;
            return V.Label(text: "content");
        }

        // The last row moves to the front, so the row added behind it is created ahead of the keyed pass's reorder.
        private static VNode ReorderedAround(Slicing slicing, Func<VNode> added)
        {
            slicing.Fiber = FiberAmbientStack.Current;
            VNode Row(string name) => V.Div(key: name, name: name);
            return V.Fragment(slicing.Version == 0
                ? new[] { Row("a"), Row("b"), Row("c") }
                : new[] { Row("c"), added(), Row("a"), Row("b") });
        }

        [Component(Compiler = false)]
        private static VNode RowsGainingAPortal(Slicing slicing)
            => ReorderedAround(slicing, () => V.Portal(slicing.Target,
                new VNode[] { V.Component(NotesItsMount, slicing, key: "content") }, key: "added"));

        [Component(Compiler = false)]
        private static VNode RowsGainingAStackedRow(Slicing slicing)
            => ReorderedAround(slicing, () => V.Div(key: "added", name: "added", className: "relative z-10",
                children: new VNode[] { V.Component(NotesItsMount, slicing, key: "content") }));

        // Runs slices until the added row's child has rendered, and answers whether the pass is parked there.
        private static bool ParksBehindTheAddedRow(Slicing slicing)
        {
            ParkBehindTheFirstRow(slicing);
            while (!slicing.RowMounted && slicing.Fiber.HasPendingReconcileWorkForTest())
            {
                FiberWorkLoop.ContinueReconcile(slicing.Fiber);
            }
            return slicing.RowMounted && slicing.Fiber.HasPendingReconcileWorkForTest();
        }

        // GREEN_ON_BASE(characterization): the base keeps a parked pass's queued mounts for the slice that completes it.
        // Have ReconcilerContext.SuspendPass clear PendingPortalMounts and the target stays empty.
        [Test]
        public void Given_APortalRowAKeyedTransitionCreatesAndParksBehind_When_ALaterSliceReordersTheRows_Then_ItsTargetHoldsTheContentOnce()
        {
            // Arrange
            var slicing = new Slicing { Target = new VisualElement() };
            using var mounted = V.Mount(new VisualElement(), V.Component(RowsGainingAPortal, slicing));

            // Act
            var parked = ParksBehindTheAddedRow(slicing);
            slicing.Fiber.DrainTimeSlicedReconcileForTest();

            // Assert
            Assert.That(parked ? slicing.Target.DisplayedLabelTexts("|") : NeverParked, Is.EqualTo("content"));
        }

        // GREEN_ON_BASE(characterization): the base keeps a parked pass's queued mounts for the slice that completes it.
        // Have ReconcilerContext.SuspendPass clear PendingPortalMounts and "added" is missing from the paint order.
        [Test]
        public void Given_AStackedRowAKeyedTransitionCreatesAndParksBehind_When_ALaterSliceReordersTheRows_Then_ItPaintsInFrontOfThem()
        {
            // Arrange
            var root = new VisualElement();
            var slicing = new Slicing();
            using var mounted = V.Mount(root,
                V.Div(name: "parent", children: new VNode[] { V.Component(RowsGainingAStackedRow, slicing) }));

            // Act
            var parked = ParksBehindTheAddedRow(slicing);
            slicing.Fiber.DrainTimeSlicedReconcileForTest();

            // Assert
            Assert.That(parked ? ZBandProbe.PaintOrder(root.Q("parent")) : NeverParked, Is.EqualTo("c,a,b,added"));
        }
    }
}
