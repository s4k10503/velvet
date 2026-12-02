using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a <c>V.VirtualList</c> node its owner hands back by instance renders no row where no component below
    /// the owner has work: under a memoized owner that bails while its parent renders, and under an owner whose own
    /// output takes the general walk. Where a component below has work, only the component owing it renders: a row with
    /// an update of its own, and a row, or a component inside one, owed a render no flush gives it.
    /// </summary>
    [TestFixture]
    internal sealed class VirtualListHandedBackRowRenderTests
    {
        private const float ViewportHeight = 200f;

        private static readonly IReadOnlyList<string> s_items = new[] { "a", "b" };

        private static VirtualListNode s_list;
        private static int s_rowRenders;
        private static StateUpdater<int> s_setTick;
        private static readonly Dictionary<string, StateUpdater<int>> s_rowSetters = new();
        private static readonly Dictionary<string, ComponentFiber> s_rowFibers = new();

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_list = ListOf(item => V.Component(CountingRowRender, key: item));
            s_rowRenders = 0;
            s_setTick = default;
            s_rowSetters.Clear();
            s_rowFibers.Clear();
        }

        [Test]
        public void Given_AMemoizedOwnerReturningAVirtualListOfComponentRows_When_ItsParentReRendersAndTheOwnerBails_Then_NoRowRendersAgain()
        {
            // Arrange — laid out, so an update of the list renders its range again.
            using var mounted = V.Mount(_root, V.Component(ParentOfMemoizedListOwnerRender, key: "parent"));
            RenderRangeAndLayOut(mounted);
            var rendersBefore = s_rowRenders;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — -1 where the range rendered no row to begin with.
            Assert.That(rendersBefore > 0 ? s_rowRenders - rendersBefore : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_AnOwnerOnTheGeneralPathHandingBackItsVirtualListByInstance_When_ItReRendersForStateNoRowReads_Then_NoRowRendersAgain()
        {
            // Arrange — laid out, so an update of the list renders its range again.
            using var mounted = V.Mount(_root, V.Component(OwnerHandingBackItsListRender, key: "owner"));
            RenderRangeAndLayOut(mounted);
            var rendersBefore = s_rowRenders;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — -1 where the range rendered no row to begin with.
            Assert.That(rendersBefore > 0 ? s_rowRenders - rendersBefore : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_AMemoizedOwnerReturningAVirtualListWhoseRowHasAnUpdate_When_ItsParentReRendersAndTheOwnerBails_Then_OnlyThatRowRendersAgain()
        {
            // Arrange
            s_list = ListOf(item => V.Component(StatefulRowRender, item, key: item));
            using var mounted = V.Mount(_root, V.Component(ParentOfMemoizedListOwnerRender, key: "parent"));
            RenderRangeAndLayOut(mounted);
            var rendersBefore = s_rowRenders;

            // Act
            s_rowSetters["a"].Invoke(1);
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — -1 where the range rendered no row to begin with.
            Assert.That(rendersBefore > 0 ? s_rowRenders - rendersBefore : -1, Is.EqualTo(1));
        }

        [Test]
        public void Given_AnOwnerHandingBackItsVirtualListWhileAComponentRowIsOwedARender_When_ItReRenders_Then_OnlyThatRowRendersAgain()
        {
            // Arrange — owed as FiberPassJournal.Abandon leaves a fiber the abandoned pass rendered, which no flush renders.
            s_list = ListOf(item => V.Component(RecordedRowRender, item, key: item));
            using var mounted = V.Mount(_root, V.Component(OwnerHandingBackItsListRender, key: "owner"));
            RenderRangeAndLayOut(mounted);
            var rendersBefore = s_rowRenders;
            s_rowFibers["a"].RenderOwed = true;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — -1 where the range rendered no row to begin with.
            Assert.That(rendersBefore > 0 ? s_rowRenders - rendersBefore : -1, Is.EqualTo(1));
        }

        [Test]
        public void Given_AnOwnerHandingBackItsVirtualListWhileAComponentInARowIsOwedARender_When_ItReRenders_Then_OnlyThatComponentRendersAgain()
        {
            // Arrange — owed as FiberPassJournal.Abandon leaves a fiber the abandoned pass rendered, which no flush renders.
            s_list = ListOf(item => V.Div(name: item, children: new VNode[] { V.Component(RecordedRowRender, item, key: "in") }));
            using var mounted = V.Mount(_root, V.Component(OwnerHandingBackItsListRender, key: "owner"));
            RenderRangeAndLayOut(mounted);
            var rendersBefore = s_rowRenders;
            s_rowFibers["a"].RenderOwed = true;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — -1 where the range rendered no row to begin with.
            Assert.That(rendersBefore > 0 ? s_rowRenders - rendersBefore : -1, Is.EqualTo(1));
        }

        private static VirtualListNode ListOf(System.Func<string, VNode> renderer)
            => V.VirtualList(s_items, item => item, itemHeight: 50f, renderer: renderer, overscan: 0);

        // Renders the range a geometry pass would have rendered, then leaves the viewport height that pass would have
        // left, without which an update of the list renders no range (FiberVirtualListController.ForceRefresh).
        private void RenderRangeAndLayOut(MountedTree mounted)
        {
            var controller = mounted.Root.Reconciler.Context.VirtualListControllers[_root.Q<ScrollView>()];
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: ViewportHeight);
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(controller, ViewportHeight);
        }

        [Component(Compiler = false)]
        private static VNode ParentOfMemoizedListOwnerRender()
        {
            var (_, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Component(MemoizedListOwnerRender, key: "owner");
        }

        // Its list is the whole of its output, so the walk emits the list as a leaf of the parent's container.
        [Component(Compiler = false, Memoize = true)]
        private static VNode MemoizedListOwnerRender() => s_list;

        // Its output takes the general walk (GeneralPathReconciler) rather than the flat diff.
        [Component(Compiler = false)]
        private static VNode OwnerHandingBackItsListRender()
        {
            var (_, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Fragment(children: new VNode[] { null, s_list });
        }

        [Component(Compiler = false)]
        private static VNode CountingRowRender()
        {
            s_rowRenders++;
            return V.Label(text: "row");
        }

        [Component(Compiler = false)]
        private static VNode StatefulRowRender(string item)
        {
            s_rowRenders++;
            var (tick, setTick) = Hooks.UseState(0);
            s_rowSetters[item] = setTick;
            return V.Label(text: item + tick);
        }

        [Component(Compiler = false)]
        private static VNode RecordedRowRender(string item)
        {
            s_rowRenders++;
            s_rowFibers[item] = FiberAmbientStack.Current;
            return V.Label(text: item);
        }
    }
}
