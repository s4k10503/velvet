using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a time-sliced transition that parked commits nothing until it has rendered whole, and what another
    /// render does to it: an Urgent update throws it away, a Normal one flushed past the scheduler completes it.
    /// </summary>
    [TestFixture]
    internal sealed class ParkedRenderCommitTests
    {
        private const int RowCount = 9;
        private const int GrownRowCount = 12;

        private static ComponentFiber s_rows;
        private static ComponentFiber s_other;
        private static StateUpdater<int> s_setRows;
        private static StateUpdater<int> s_setOther;
        private static TransitionStarter s_startRows;
        private static VisualElement s_target;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_target = new VisualElement();
            s_rows = null;
            s_other = null;
        }

        [Test]
        public void Given_ATransitionThatAddsRows_When_ItParks_Then_NoRowIsAddedYet()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            QueueRowsTransition(mounted);

            // Act
            s_rows.FlushStateWithTinyBudgetForTest();

            // Assert — -1 where the slice did not park
            Assert.That(s_rows.HasPendingReconcileWorkForTest() ? Rows() : -1, Is.EqualTo(RowCount));
        }

        [Test]
        public void Given_ATransitionThatMountsAPortal_When_ItParks_Then_TheTargetStaysEmpty()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            QueueRowsTransition(mounted);

            // Act
            s_rows.FlushStateWithTinyBudgetForTest();

            // Assert — -1 where the slice did not park
            Assert.That(s_rows.HasPendingReconcileWorkForTest() ? s_target.childCount : -1, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): the base had added the rows by the last slice. Leaving the pass suspended
        // where the last resume ends reddens it.
        [Test]
        public void Given_AParkedTransition_When_ItsSlicesComplete_Then_TheRowsAreAdded()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            QueueRowsTransition(mounted);
            s_rows.FlushStateWithTinyBudgetForTest();

            // Act
            s_rows.DrainTimeSlicedReconcileForTest();

            // Assert — GrownRowCount - 1 in the root: the first row moved into the target
            Assert.That(Rows(), Is.EqualTo(GrownRowCount - 1));
        }

        [Test]
        public void Given_AParkedTransition_When_AnotherComponentIsFlushed_Then_TheParkedRenderIsCommittedFirst()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            QueueRowsTransition(mounted);
            s_rows.FlushStateWithTinyBudgetForTest();
            s_setOther.Invoke(1);

            // Act
            FiberWorkLoop.FlushState(s_other);

            // Assert — GrownRowCount - 1 in the root: the first row moved into the target
            Assert.That(Rows(), Is.EqualTo(GrownRowCount - 1));
        }

        [Test]
        public void Given_AParkedTransition_When_AnUrgentUpdateIsDrained_Then_TheParkedRenderIsThrownAway()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            QueueRowsTransition(mounted);
            s_rows.FlushStateWithTinyBudgetForTest();
            s_setOther.Invoke(1);
            mounted.GetSchedulerForTest().RaiseQueuedRendersToUrgentForTest();

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — -1 where a parked render was left behind
            Assert.That(s_rows.HasPendingReconcileWorkForTest() ? -1 : Rows(), Is.EqualTo(RowCount));
        }

        // GREEN_ON_BASE(characterization): the base adds the rows in the end as well.
        [Test]
        public void Given_ATransitionAnUrgentUpdateInterrupted_When_TheTransitionTierDrains_Then_TheRowsAreAdded()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            QueueRowsTransition(mounted);
            s_rows.FlushStateWithTinyBudgetForTest();
            s_setOther.Invoke(1);
            mounted.GetSchedulerForTest().RaiseQueuedRendersToUrgentForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            mounted.GetSchedulerForTest().DrainDelayedForTest();
            s_rows.DrainTimeSlicedReconcileForTest();

            // Assert — GrownRowCount - 1 in the root: the first row moved into the target
            Assert.That(Rows(), Is.EqualTo(GrownRowCount - 1));
        }

        [Test]
        public void Given_AParkedTransition_When_ItsComponentIsFlushedAgain_Then_ItStaysPending()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            QueueRowsTransition(mounted);
            s_rows.FlushStateWithTinyBudgetForTest();

            // Act — a flush of the clean component, whose render has not committed
            FiberWorkLoop.FlushState(s_rows);

            // Assert — false where the slice did not park
            Assert.That(s_rows.HasPendingReconcileWorkForTest() && s_rows.IsTransitionPending, Is.True);
        }

        private static void QueueRowsTransition(MountedTree mounted)
        {
            s_startRows.Invoke(() => s_setRows.Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        private int Rows() => _root.Query<Label>(className: "row").ToList().Count;

        [Component(Compiler = false)]
        private static VNode AppRender()
            => V.Div(children: new VNode[]
            {
                V.Component(RowsRender, key: "rows"),
                V.Component(OtherRender, key: "other"),
            });

        // A top-level Fragment of host nodes takes the reconciler's time-sliceable fast path.
        [Component(Compiler = false)]
        private static VNode RowsRender()
        {
            s_rows = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setRows = setTick;
            s_startRows = start;
            var rows = new VNode[tick == 0 ? RowCount : GrownRowCount];
            for (var i = 0; i < rows.Length; i++) rows[i] = V.Label(className: "row", text: $"{i}-{tick}");
            // The first row becomes a Portal, so a slice that applied would mount into the target at once.
            if (tick > 0) rows[0] = V.Portal(s_target, children: new VNode[] { V.Label(className: "row", text: "ported") });
            return V.Fragment(children: rows);
        }

        [Component(Compiler = false)]
        private static VNode OtherRender()
        {
            s_other = FiberAmbientStack.Current;
            var (value, setValue) = Hooks.UseState(0);
            s_setOther = setValue;
            return V.Label(name: "other", text: $"{value}");
        }
    }
}
