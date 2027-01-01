using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that discarding a parked render leaves the reconciler's tables, the fibers registered under them and the
    /// element tree as they were before it parked. The comparison reads fields by reflection, so a table a later
    /// change makes the walk write is compared without being named here.
    /// </summary>
    [TestFixture]
    internal sealed class ParkedRenderDiscardTests
    {
        private const int RowCount = 9;
        private const int GrownRowCount = 12;
        private const int SliceCount = 11;

        private static ComponentFiber s_rows;
        private static StateUpdater<int> s_setRows;
        private static TransitionStarter s_startRows;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_rows = null;
        }

        [Test]
        public void Given_AParkedRenderThatPatchedAndAddedRows_When_ItIsDiscarded_Then_NothingItDidRemains()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            mounted.FlushEffectsForTest();
            s_startRows.Invoke(() => s_setRows.Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var context = s_rows.Reconciler.HostContext();
            var snapshot = new ContextSnapshot();
            var before = snapshot.Take(context, _root);
            s_rows.FlushStateWithTinyBudgetForTest();
            for (var i = 1; i < SliceCount && s_rows.HasPendingReconcileWorkForTest(); i++)
            {
                FiberWorkLoop.ContinueReconcile(s_rows);
            }
            var parked = s_rows.HasPendingReconcileWorkForTest();

            // Act
            FiberWorkLoop.DiscardParkedPass(context);

            // Assert — the sentinel where the slices did not leave the render parked
            var after = snapshot.Take(context, _root);
            Assert.That(parked ? ContextSnapshot.Difference(before, after) : "the render did not park", Is.Empty);
        }

        [Test]
        public void Given_AParkedRenderThatRemovedAComponent_When_ItIsDiscarded_Then_NothingItDidRemains()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(DroppingAppRender));
            mounted.FlushEffectsForTest();
            s_startRows.Invoke(() => s_setRows.Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var context = s_rows.Reconciler.HostContext();
            var snapshot = new ContextSnapshot();
            var before = snapshot.Take(context, _root);
            s_rows.FlushStateWithTinyBudgetForTest();
            for (var i = 1; i < SliceCount && s_rows.HasPendingReconcileWorkForTest(); i++)
            {
                FiberWorkLoop.ContinueReconcile(s_rows);
            }
            var parked = s_rows.HasPendingReconcileWorkForTest();

            // Act
            FiberWorkLoop.DiscardParkedPass(context);

            // Assert — the sentinel where the slices did not leave the render parked
            var after = snapshot.Take(context, _root);
            Assert.That(parked ? ContextSnapshot.Difference(before, after) : "the render did not park", Is.Empty);
        }

        [Component(Compiler = false)]
        private static VNode DroppingAppRender()
            => V.Div(children: new VNode[] { V.Component(DroppingRowsRender, key: "rows") });

        // The first row loses its component in the update, which the first slice reaches.
        [Component(Compiler = false)]
        private static VNode DroppingRowsRender()
        {
            s_rows = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setRows = setTick;
            s_startRows = start;
            var rows = new VNode[tick == 0 ? RowCount : GrownRowCount];
            for (var i = 0; i < rows.Length; i++)
            {
                rows[i] = V.Div(children: tick != 0 && i == 0
                    ? Array.Empty<VNode>()
                    : new VNode[] { V.Component(CellRender, key: "cell") });
            }
            return V.Fragment(children: rows);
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
            var rows = new VNode[tick == 0 ? RowCount : GrownRowCount];
            for (var i = 0; i < rows.Length; i++)
            {
                rows[i] = V.Div(
                    className: tick == 0 ? "hover:opacity-50" : "first:opacity-50 hover:opacity-75",
                    children: new VNode[] { V.Component(CellRender, key: "cell") });
            }
            return V.Fragment(children: rows);
        }

        [Component(Compiler = false)]
        private static VNode CellRender()
        {
            var (value, _) = Hooks.UseState(0);
            Hooks.UseEffect((Func<Action>)(() => null), Array.Empty<object>());
            return V.Label(text: $"cell {value}");
        }
    }
}
