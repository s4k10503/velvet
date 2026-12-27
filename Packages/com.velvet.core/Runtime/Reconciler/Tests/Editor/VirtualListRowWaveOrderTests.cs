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
            return V.Div(children: new[]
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

        // The rows a layout pass would have the list render, and the viewport height it would leave.
        private static void ShowRows(MountedTree mounted, float viewportHeight = 100f)
        {
            foreach (var list in mounted.Root.Reconciler.Context.VirtualListControllers.Values)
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
    }
}
