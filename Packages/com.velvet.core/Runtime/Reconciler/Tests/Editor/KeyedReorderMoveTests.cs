#nullable enable
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies which rows a keyed reorder takes out of the panel and puts back: as few as the new order takes.
    /// </summary>
    [TestFixture]
    internal sealed class KeyedReorderMoveTests : PanelTestBase
    {
        private static StateUpdater<string> s_setOrder;
        private static ComponentFiber? s_list;
        private static bool s_ofComponents;

        [Component]
        private static VNode Row(string name) => V.Label(name: name, text: name);

        private static VNode RowOf(string name)
            => s_ofComponents ? V.Component(Row, name, key: name) : V.Label(name: name, text: name, key: name);

        [Component(Compiler = false)]
        private static VNode List()
        {
            s_list = FiberAmbientStack.Current;
            var (order, setOrder) = Hooks.UseState("abcdef");
            s_setOrder = setOrder;
            return V.Fragment(children: order.Select(static letter => RowOf(letter.ToString())).ToArray());
        }

        private List<string> MountAndListenForDetaches(bool ofComponents)
        {
            s_ofComponents = ofComponents;
            _mounted = V.Mount(_window.rootVisualElement, V.Component(List));
            var detached = new List<string>();
            _window.rootVisualElement.Query<Label>().ForEach(
                label => label.RegisterCallback<DetachFromPanelEvent>(_ => detached.Add(label.name)));
            return detached;
        }

        [Test]
        public void Given_SixRows_When_TheSecondAndTheFifthSwap_Then_OnlyTheyMove([Values] bool ofComponents)
        {
            // Arrange
            var detached = MountAndListenForDetaches(ofComponents);

            // Act
            s_setOrder.Invoke("aecdbf");
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(detached, Is.EquivalentTo(new[] { "b", "e" }));
        }

        [Test]
        public void Given_SixRows_When_ATimeSlicedRenderSwapsTwo_Then_OnlyTheyMove()
        {
            // Arrange
            var detached = MountAndListenForDetaches(ofComponents: false);

            // Act
            s_setOrder.Invoke("aecdbf");
            s_list!.FlushStateWithTinyBudgetForTest();
            s_list!.DrainTimeSlicedReconcileForTest();

            // Assert
            Assert.That(detached, Is.EquivalentTo(new[] { "b", "e" }));
        }

        // GREEN_ON_BASE(characterization): the base moves the rows React moves, and here no fewer would do.
        // Dropping the `longest.Count <= staying.Count` return of ChildElementPlacement.MoveTheFewest reddens it.
        [Test]
        public void Given_SixRows_When_TwoNeighboursSwap_Then_TheOneReactMovesMoves()
        {
            // Arrange
            var detached = MountAndListenForDetaches(ofComponents: false);

            // Act
            s_setOrder.Invoke("acbdef");
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(detached, Is.EqualTo(new[] { "b" }));
        }
    }
}
