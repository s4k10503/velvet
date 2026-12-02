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
    /// output takes the general walk.
    /// </summary>
    [TestFixture]
    internal sealed class VirtualListHandedBackRowRenderTests
    {
        private const float ViewportHeight = 200f;

        private static readonly IReadOnlyList<string> s_items = new[] { "a", "b" };

        private static VirtualListNode s_list;
        private static int s_rowRenders;
        private static StateUpdater<int> s_setTick;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_list = V.VirtualList(s_items, item => item, itemHeight: 50f,
                renderer: item => V.Component(CountingRowRender, key: item), overscan: 0);
            s_rowRenders = 0;
            s_setTick = default;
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
    }
}
