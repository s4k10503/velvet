using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what the commit of a time-sliced transition makes of work its earlier slices left: the rows' passive effects
    /// run in tree order, as react-reconciler 19.1 runs them, and a row a keyed pass created in one slice and reorders in
    /// a later one keeps its mount.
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

        private sealed record Dep(string Name, int Version);

        [Component]
        private static VNode PassiveRow(Dep props)
        {
            var log = EventLog.UseLog();
            Hooks.UseEffect(() =>
            {
                log.Add("eff:" + props.Name);
                return () => log.Add("eff-x:" + props.Name);
            }, new object[] { props.Version });
            return V.Fragment(Array.Empty<VNode>());
        }

        [Component(Compiler = false)]
        private static VNode PassiveRows(Slicing slicing)
        {
            slicing.Fiber = FiberAmbientStack.Current;
            var rows = new VNode[3];
            for (var i = 0; i < rows.Length; i++)
            {
                rows[i] = V.Div(key: "row" + i,
                    children: new VNode[] { V.Component(PassiveRow, new Dep("R" + i, slicing.Version), key: "row") });
            }
            return V.Fragment(rows);
        }

        private static void ParkBehindTheFirstRow(Slicing slicing)
        {
            slicing.Version = 1;
            slicing.Fiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            slicing.Fiber.FlushStateWithTinyBudgetForTest();
        }

        // GREEN_ON_BASE(characterization): the base runs a completed pass's passive effects in tree order.
        // Have FiberEffects.HoldWhileParked answer false and R0's cleanup and setup run ahead of R1's cleanup.
        [Test]
        public void Given_RowsWithPassiveEffectsRenderedAcrossSlices_When_ThePassCompletes_Then_TheirPassiveEffectsRunInTreeOrder()
        {
            // Arrange
            var log = new EventLog();
            var slicing = new Slicing();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(PassiveRows, slicing)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            ParkBehindTheFirstRow(slicing);
            log.Add(slicing.Fiber.HasPendingReconcileWorkForTest() ? "parked" : NeverParked);
            slicing.Fiber.DrainTimeSlicedReconcileForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("parked eff-x:R0 eff-x:R1 eff-x:R2 eff:R0 eff:R1 eff:R2"));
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
