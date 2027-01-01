using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what a <see cref="V.VirtualList{T}"/> range rendered in its host's render does with the rest of the
    /// range once an error boundary inside a row catches: as React, the boundary's siblings and the rows after it
    /// commit.
    /// </summary>
    [TestFixture]
    internal sealed class VirtualListRowBoundaryCatchTests
    {
        private const float ItemHeight = 10f;

        private static StateUpdater<int> s_setTick;
        private static Func<int, VNode> s_child;

        private VisualElement _root;
        private MountedTree _mounted;
        private int _caught;

        private sealed record Tick(int Value);

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_setTick = default;
            s_child = null;
            _caught = 0;
        }

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode Boundary(Tick props)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return s_child(props.Value);
        }

        [Component(Compiler = false)]
        private static VNode Host()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.VirtualList(
                items: new[] { "a", "b", "c" },
                keySelector: item => item,
                itemHeight: ItemHeight,
                renderer: item => item == "b"
                    ? V.Div(children: new VNode[]
                    {
                        V.Component(Boundary, new Tick(tick), key: "boundary"),
                        V.Label(name: "beside", text: "tick " + tick),
                    })
                    : V.Div(children: new VNode[] { V.Label(name: "row-" + item, text: "tick " + tick) }),
                key: "list");
        }

        private void MountAndRenderAgain()
        {
            _mounted = V.Mount(_root, V.Component(Host, key: "host"), new MountOptions { OnCaughtError = (_, _) => _caught++ });
            // The viewport a layout pass would have measured, so that each render of the host renders the range.
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(_mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[_root.Q<ScrollView>()], 50f);
            s_setTick.Invoke(1);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_setTick.Invoke(2);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        // The label's text once the boundary has caught, so that a shape that stopped throwing fails the case.
        private string TextOnceCaught(string label)
            => _caught == 1 ? _root.Q<Label>(label)?.text : "caught " + _caught;

        private static VNode RefDroppedAtTickTwo(int tick)
            => V.Div(refCallback: tick < 2
                ? _ => () => throw new InvalidOperationException("row ref cleanup")
                : null);

        [Component(Compiler = false)]
        private static VNode LayoutCleanupThrower()
        {
            Hooks.UseLayoutEffect(
                (Func<Action>)(() => () => throw new InvalidOperationException("row layout cleanup")),
                Array.Empty<object>());
            return V.Label(text: "thrower");
        }

        private static VNode ComponentFlippedAtTickTwo(int tick)
            => tick < 2 ? V.Component(LayoutCleanupThrower, key: "flip") : V.Label(key: "flip", text: "flipped");

        [Component(Compiler = false)]
        private static VNode RenderThrower(Tick props)
            => props.Value < 2 ? V.Label(text: "fine") : throw new InvalidOperationException("row render");

        private static VNode ThrowingRenderAtTickTwo(int tick) => V.Component(RenderThrower, new Tick(tick));

        // GREEN_ON_BASE(characterization): the base captures a cleanup's error for a follow-up commit and takes a
        // render error inside the walk, so neither aborts the range. Aborting the pass for either is the cut that
        // reddens this.
        [TestCase(nameof(RefDroppedAtTickTwo))]
        [TestCase(nameof(ComponentFlippedAtTickTwo))]
        [TestCase(nameof(ThrowingRenderAtTickTwo))]
        public void Given_ABoundaryInAListRowCatches_When_TheHostRendersTheRange_Then_TheRowAfterItIsPatched(string shape)
        {
            // Arrange
            s_child = (Func<int, VNode>)typeof(VirtualListRowBoundaryCatchTests)
                .GetMethod(shape, BindingFlags.NonPublic | BindingFlags.Static)!
                .CreateDelegate(typeof(Func<int, VNode>));

            // Act
            MountAndRenderAgain();

            // Assert
            Assert.That(TextOnceCaught("row-c"), Is.EqualTo("tick 2"));
        }

        // GREEN_ON_BASE(characterization): as the case above, for the boundary's sibling inside its row.
        [TestCase(nameof(RefDroppedAtTickTwo))]
        [TestCase(nameof(ComponentFlippedAtTickTwo))]
        [TestCase(nameof(ThrowingRenderAtTickTwo))]
        public void Given_ABoundaryInAListRowCatches_When_TheHostRendersTheRange_Then_TheSiblingAfterItIsPatched(
            string shape)
        {
            // Arrange
            s_child = (Func<int, VNode>)typeof(VirtualListRowBoundaryCatchTests)
                .GetMethod(shape, BindingFlags.NonPublic | BindingFlags.Static)!
                .CreateDelegate(typeof(Func<int, VNode>));

            // Act
            MountAndRenderAgain();

            // Assert
            Assert.That(TextOnceCaught("beside"), Is.EqualTo("tick 2"));
        }
    }
}
