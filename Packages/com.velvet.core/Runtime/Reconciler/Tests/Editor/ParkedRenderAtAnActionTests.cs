using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that an async action another root starts while a transition's render is parked interrupts that render: none
    /// of its rows takes up the transition until the action ends, and it commits nothing meanwhile.
    /// </summary>
    [TestFixture]
    internal sealed class ParkedRenderAtAnActionTests
    {
        private const int RowCount = 9;

        private static readonly List<StateUpdater<int>> s_setCells = new();
        private static ComponentFiber s_rows;
        private static StateUpdater<int> s_setRows;
        private static TransitionStarter s_startRows;
        private static TransitionStarter s_startAction;
        private static int s_commits;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            AsyncActionsInFlightTestAccess.ResetForTest();
            s_setCells.Clear();
            s_rows = null;
            s_commits = 0;
        }

        [TearDown]
        public void TearDown() => AsyncActionsInFlightTestAccess.ResetForTest();

        [Test]
        public void Given_AParkedTransition_When_AnActionStartsAndEnds_Then_EveryRowTakesTheTransitionUpAsItEnds()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            using var other = V.Mount(new VisualElement(), V.Component(ActionRender));
            var parked = ParkATransition(mounted);
            var gate = new VelvetTaskCompletionSource();

            // Act
            s_startAction.Invoke(async () => await gate.Task.Bounded());
            Finish(mounted);
            var meanwhile = DistinctCells();
            gate.TrySetResult();
            Finish(mounted);

            // Assert — the sentinel where the transition did not park
            Assert.That(parked ? meanwhile + "|" + DistinctCells() : "the render did not park", Is.EqualTo("cell 0|cell 1"));
        }

        [Test]
        public void Given_AParkedTransition_When_AnActionStarts_Then_NothingCommitsForItMeanwhile()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            using var other = V.Mount(new VisualElement(), V.Component(ActionRender));
            var parked = ParkATransition(mounted);
            var commitsBefore = s_commits;

            // Act
            s_startAction.Invoke(static async () => await new VelvetTaskCompletionSource().Task);
            Finish(mounted);

            // Assert — the sentinel where the transition did not park
            Assert.That(parked ? s_commits - commitsBefore : -1, Is.EqualTo(0));
        }

        // Returns whether the transition's render parked.
        private static bool ParkATransition(MountedTree mounted)
        {
            mounted.FlushEffectsForTest();
            s_startRows.Invoke(static () =>
            {
                s_setRows.Invoke(1);
                foreach (var setCell in s_setCells) setCell.Invoke(1);
            });
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_rows.FlushStateWithTinyBudgetForTest();
            for (var slices = 1; slices < RowCount / 2 && s_rows.HasPendingReconcileWorkForTest(); slices++)
            {
                FiberWorkLoop.ContinueReconcile(s_rows);
            }
            return s_rows.HasPendingReconcileWorkForTest();
        }

        private static void Finish(MountedTree mounted)
        {
            s_rows.DrainTimeSlicedReconcileForTest();
            mounted.GetSchedulerForTest().DrainDelayedForTest();
            s_rows.DrainTimeSlicedReconcileForTest();
        }

        private string DistinctCells()
            => string.Join(",", _root.Query<Label>().ToList().Select(static label => label.text).Distinct());

        [Component(Compiler = false)]
        private static VNode ActionRender()
        {
            (_, s_startAction) = Hooks.UseTransition();
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode AppRender() => V.Div(children: new VNode[] { V.Component(RowsRender, key: "rows") });

        // A top-level Fragment of host nodes takes the reconciler's time-sliceable fast path.
        [Component(Compiler = false)]
        private static VNode RowsRender()
        {
            s_rows = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setRows = setTick;
            s_startRows = start;
            Hooks.UseLayoutEffect(static () =>
            {
                s_commits++;
                return (Action)null;
            });
            var rows = new VNode[RowCount];
            for (var i = 0; i < rows.Length; i++)
            {
                rows[i] = V.Div(
                    className: tick == 0 ? "p-1" : "p-2", children: new VNode[] { V.Component(CellRender, key: "cell") });
            }
            return V.Fragment(children: rows);
        }

        [Component(Compiler = false)]
        private static VNode CellRender()
        {
            var (value, setValue) = Hooks.UseState(0);
            if (!s_setCells.Contains(setValue)) s_setCells.Add(setValue);
            return V.Label(text: $"cell {value}");
        }
    }
}
