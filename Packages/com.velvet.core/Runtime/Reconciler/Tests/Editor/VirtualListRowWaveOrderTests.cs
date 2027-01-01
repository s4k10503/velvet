using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins where a <c>V.VirtualList</c>'s component rows sit in the render and the commit of the list's owner, as one
    /// <see cref="EventLog"/> string per case, each the order React 19 logs for the same tree with its rows mapped: a row
    /// renders in the owner's walk ahead of what follows the list, its effects run at its place in the tree, and a row
    /// the list lets go is cleaned up ahead of the effects of the rows it keeps.
    /// </summary>
    [TestFixture]
    internal sealed class VirtualListRowWaveOrderTests
    {
        private sealed record Named(string Name);

        private static VelvetTaskCompletionSource<int> s_read;

        [Component]
        private static VNode Logged(Named props)
        {
            var (tick, _) = EventLog.UseState(props.Name, 0);
            EventLog.UseRender(props.Name);
            EventLog.UseEffects(props.Name, new object[] { tick });
            return V.Label(text: props.Name + tick);
        }

        private static VNode ListOf(string[] items)
            => V.VirtualList(items, item => item, itemHeight: 50f,
                renderer: item => V.Component(Logged, new Named(item), key: item), overscan: 0, key: "list");

        // Without the compiler, which would hand the list back by instance and leave its unset row unrendered.
        [Component(Compiler = false)]
        private static VNode ListThenSibling()
        {
            var (tick, _) = EventLog.UseState("P", 0);
            EventLog.UseRender("P");
            EventLog.UseEffects("P", new object[] { tick });
            return V.Div(children: new VNode[]
            {
                ListOf(new[] { "Ra", "Rb" }),
                V.Component(Logged, new Named("Y"), key: "y"),
            });
        }

        [Component]
        private static VNode ListOfWhatItsStateHolds()
        {
            var (items, _) = EventLog.UseState("P", new[] { "a", "b" });
            return V.Div(children: new[] { ListOf(items) });
        }

        [Component]
        private static VNode ReadsOnceSet(Named props)
        {
            var (tick, _) = EventLog.UseState(props.Name, 0);
            EventLog.UseEffects(props.Name, new object[] { tick });
            Hooks.Use(_ => tick > 0 ? s_read.Task : VelvetTask.FromResult(0), tick);
            return V.Label(text: props.Name + tick);
        }

        [Component]
        private static VNode SuspenseAroundAList()
        {
            var (tick, _) = EventLog.UseState("P", 0);
            EventLog.UseEffects("P", new object[] { tick });
            return V.Suspense(fallback: V.Label(text: "wait"), children: new VNode[]
            {
                V.VirtualList(new[] { "a", "b" }, item => item, itemHeight: 50f,
                    renderer: item => V.Component(ReadsOnceSet, new Named(item), key: item), overscan: 0, key: "list"),
            });
        }

        [Component]
        private static VNode ThrowsOnceNegative(Named props)
        {
            var (tick, _) = EventLog.UseState(props.Name, 0);
            if (tick < 0) throw new InvalidOperationException(props.Name);
            EventLog.UseEffects(props.Name, new object[] { tick });
            return V.Label(text: props.Name + tick);
        }

        [Component]
        private static VNode LoggedFallback(Named props)
        {
            EventLog.UseEffects(props.Name, Array.Empty<object>());
            return V.Label(text: props.Name);
        }

        [Component(IsErrorBoundary = true)]
        private static VNode RowUnderItsBoundary(Named props)
        {
            Hooks.UseFallback(_ => V.Component(LoggedFallback, new Named("F" + props.Name)));
            return V.Component(ThrowsOnceNegative, props);
        }

        [Component(IsErrorBoundary = true)]
        private static VNode BoundaryAroundItsList(Named props)
        {
            Hooks.UseFallback(_ => V.Component(LoggedFallback, new Named("F" + props.Name)));
            return V.VirtualList(new[] { "Ra", "Rb" }, item => item, itemHeight: 50f,
                renderer: item => V.Component(ThrowsOnceNegative, new Named(item), key: item), overscan: 0);
        }

        [Component(Compiler = false)]
        private static VNode ListOfThrowingRowsThenSibling(bool boundaryPerRow)
        {
            var (tick, _) = EventLog.UseState("P", 0);
            EventLog.UseEffects("P", new object[] { tick });
            return V.Div(children: new VNode[]
            {
                boundaryPerRow
                    ? V.VirtualList(new[] { "Ra", "Rb" }, item => item, itemHeight: 50f,
                        renderer: item => V.Component(RowUnderItsBoundary, new Named(item), key: item), overscan: 0, key: "list")
                    : V.Component(BoundaryAroundItsList, new Named("L"), key: "list"),
                V.Component(ThrowsOnceNegative, new Named("Y"), key: "y"),
            });
        }

        [Component(Compiler = false)]
        private static VNode RowHoldingAList(Named props)
        {
            var (tick, _) = EventLog.UseState(props.Name, 0);
            EventLog.UseRender(props.Name);
            EventLog.UseEffects(props.Name, new object[] { tick });
            return ListOf(new[] { props.Name + "a", props.Name + "b" });
        }

        [Component(Compiler = false)]
        private static VNode ListOfListsThenSibling()
        {
            var (tick, _) = EventLog.UseState("P", 0);
            EventLog.UseRender("P");
            EventLog.UseEffects("P", new object[] { tick });
            return V.Div(children: new VNode[]
            {
                V.VirtualList(new[] { "M", "N" }, item => item, itemHeight: 50f,
                    renderer: item => V.Component(RowHoldingAList, new Named(item), key: item), overscan: 0, key: "list"),
                V.Component(Logged, new Named("Y"), key: "y"),
            });
        }

        [Component]
        private static VNode DoublesItsStateWhileRendering(Named props)
        {
            var (tick, _) = EventLog.UseState(props.Name, 0);
            var (doubled, setDoubled) = Hooks.UseState(0);
            EventLog.UseRender(props.Name, tick + "," + doubled);
            if (doubled != tick * 2) setDoubled.Invoke(tick * 2);
            EventLog.UseEffects(props.Name, new object[] { tick });
            return V.Label(text: props.Name + doubled);
        }

        [Component(Compiler = false)]
        private static VNode ListOfDoublingRowsThenSibling()
        {
            var (tick, _) = EventLog.UseState("P", 0);
            EventLog.UseRender("P");
            EventLog.UseEffects("P", new object[] { tick });
            return V.Div(children: new VNode[]
            {
                V.VirtualList(new[] { "Ra", "Rb" }, item => item, itemHeight: 50f,
                    renderer: item => V.Component(DoublesItsStateWhileRendering, new Named(item), key: item),
                    overscan: 0, key: "list"),
                V.Component(Logged, new Named("Y"), key: "y"),
            });
        }

        // The rows a layout pass would have the list render, and the viewport height it would leave.
        private static void ShowRows(MountedTree mounted, float viewportHeight = 100f)
        {
            var lists = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers;
            foreach (var list in lists.Values.ToArray())
            {
                list.UpdateVisibleRange(scrollY: 0f, viewportHeight: 100f);
                typeof(FiberVirtualListController)
                    .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .SetValue(list, viewportHeight);
            }
            mounted.FlushEffectsForTest();
        }

        [Test]
        public void Given_AListARowOfItAndASiblingBehindItAllSet_When_OneDrainRendersThem_Then_TheRowRendersAndCommitsAheadOfTheSibling()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(ListThenSibling)));
            ShowRows(mounted);
            log.Clear();

            // Act
            log.Setter<int>("Ra").Invoke(1);
            log.Setter<int>("Y").Invoke(1);
            log.Setter<int>("P").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:P render:Ra render:Rb render:Y "
                + "ins-x:Ra ins:Ra lay-x:Ra ins-x:Y ins:Y lay-x:Y ins-x:P ins:P lay-x:P lay:Ra lay:Y lay:P "
                + "eff-x:Ra eff-x:Y eff-x:P eff:Ra eff:Y eff:P"));
        }

        [Test]
        public void Given_AListWhoseViewportHasNoExtentHoldingRows_When_OneDrainRendersItARowAndASiblingBehindIt_Then_TheRowRendersAheadOfTheSibling()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(ListThenSibling)));
            ShowRows(mounted, viewportHeight: 0f);
            log.Clear();

            // Act
            log.Setter<int>("Ra").Invoke(1);
            log.Setter<int>("Y").Invoke(1);
            log.Setter<int>("P").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Does.StartWith("render:P render:Ra render:Rb render:Y "));
        }

        // GREEN_ON_BASE(characterization): the base runs a kept row's cleanups in the layout commit, behind the pass that
        // cleans up the rows it lets go. Recording the leaving rows without the turn they belong to
        // (FiberVirtualListController.DisposeUntakenRows) reddens it: the kept row's turn then ends ahead of them.
        [Test]
        public void Given_AListKeepingAnUpdatedRowAndDroppingTheOneBehindIt_When_OneDrainRendersThem_Then_TheDroppedRowIsCleanedUpFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(ListOfWhatItsStateHolds)));
            ShowRows(mounted);
            log.Clear();

            // Act
            log.Setter<int>("a").Invoke(1);
            log.Setter<string[]>("P").Invoke(new[] { "a" });
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:a ins-x:b lay-x:b ins-x:a ins:a lay-x:a lay:a eff-x:b eff-x:a eff:a"));
        }

        [Test]
        public void Given_ASuspenseAroundAListWhoseRowSuspendsInItsOwnersRender_When_OneDrainRendersThem_Then_OneCommitHidesTheRowsAndUpdatesTheOwner()
        {
            // Arrange
            s_read = new VelvetTaskCompletionSource<int>();
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(SuspenseAroundAList)));
            ShowRows(mounted);
            log.Clear();

            // Act
            log.Setter<int>("a").Invoke(1);
            log.Setter<int>("P").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:a lay-x:b ins-x:P ins:P lay-x:P lay:P eff-x:P eff:P"));
        }

        // GREEN_ON_BASE(characterization): the base renders the rows behind the list's owner and commits the same order.
        // Having ChildListWrites.RecordTurnEnd skip a component that has not committed reddens both: the fallback's
        // insertion effect then runs in the layout commit, behind the turns of the sibling and the owner.
        [TestCase(true, "ins-x:Ra lay-x:Ra ins:FRa ins-x:Rb ins:Rb lay-x:Rb ins-x:Y ins:Y lay-x:Y ins-x:P ins:P lay-x:P "
            + "lay:FRa lay:Rb lay:Y lay:P eff-x:Ra eff-x:Rb eff-x:Y eff-x:P eff:FRa eff:Rb eff:Y eff:P")]
        [TestCase(false, "ins-x:Ra lay-x:Ra ins-x:Rb lay-x:Rb ins:FL ins-x:Y ins:Y lay-x:Y ins-x:P ins:P lay-x:P "
            + "lay:FL lay:Y lay:P eff-x:Ra eff-x:Rb eff-x:Y eff-x:P eff:FL eff:Y eff:P")]
        public void Given_AListWhoseFirstRowThrowsInItsOwnersRender_When_OneDrainRendersThem_Then_TheFallbackTakesItsPlaceInTheCommit(
            bool boundaryPerRow, string expected)
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(),
                log.Provide(V.Component(ListOfThrowingRowsThenSibling, boundaryPerRow)), CaughtErrors.Unlogged);
            ShowRows(mounted);
            log.Clear();

            // Act
            log.Setter<int>("Ra").Invoke(-1);
            log.Setter<int>("Rb").Invoke(1);
            log.Setter<int>("Y").Invoke(1);
            log.Setter<int>("P").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(expected));
        }

        [Test]
        public void Given_AListOfListsBothLevelsOfWhichAreSet_When_OneDrainRendersThem_Then_TheInnerRowsRenderAndCommitInTreeOrder()
        {
            // Arrange — the inner lists are mounted by the first call, and show their rows from the second
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(ListOfListsThenSibling)));
            ShowRows(mounted);
            ShowRows(mounted);
            log.Clear();

            // Act
            log.Setter<int>("Mb").Invoke(1);
            log.Setter<int>("N").Invoke(1);
            log.Setter<int>("Y").Invoke(1);
            log.Setter<int>("P").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:P render:M render:Ma render:Mb render:N render:Na render:Nb render:Y "
                + "ins-x:Mb ins:Mb lay-x:Mb ins-x:N ins:N lay-x:N ins-x:Y ins:Y lay-x:Y ins-x:P ins:P lay-x:P "
                + "lay:Mb lay:N lay:Y lay:P eff-x:Mb eff-x:N eff-x:Y eff-x:P eff:Mb eff:N eff:Y eff:P"));
        }

        [Test]
        public void Given_ARowThatSetsItsStateWhileRendering_When_OneDrainRendersItWithItsOwner_Then_ItRendersAgainAtOnceAndCommitsInItsPlace()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(ListOfDoublingRowsThenSibling)));
            ShowRows(mounted);
            log.Clear();

            // Act
            log.Setter<int>("Ra").Invoke(1);
            log.Setter<int>("Y").Invoke(1);
            log.Setter<int>("P").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:P render:Ra=1,0 render:Ra=1,2 render:Rb=0,0 render:Y "
                + "ins-x:Ra ins:Ra lay-x:Ra ins-x:Y ins:Y lay-x:Y ins-x:P ins:P lay-x:P lay:Ra lay:Y lay:P "
                + "eff-x:Ra eff-x:Y eff-x:P eff:Ra eff:Y eff:P"));
        }
    }
}
