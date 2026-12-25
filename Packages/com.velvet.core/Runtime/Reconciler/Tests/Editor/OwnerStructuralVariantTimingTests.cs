using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins when the structural variants of a container that a component re-renders into are re-derived: with the
    /// pass's other writes, so a component rendered later in the same drain reads the previous ones.
    /// </summary>
    [TestFixture]
    internal sealed class OwnerStructuralVariantTimingTests
    {
        private static VisualElement s_root;
        private static StateUpdater<bool> s_setSecond;
        private static StateUpdater<int> s_setReader;
        private static bool s_firstStillLast;

        [Test]
        public void Given_AListComponentThatAppendsARow_When_ALaterComponentRendersInTheSameDrain_Then_ThePreviousLastRowStillMatches()
        {
            // Arrange
            s_root = new VisualElement();
            s_firstStillLast = false;
            using var mounted = V.Mount(s_root, V.Component(AppRender, key: "app"));

            // Act
            s_setSecond.Invoke(true);
            s_setReader.Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(s_firstStillLast, Is.True);
        }

        [Component]
        private static VNode AppRender()
            => V.Div(children: new VNode[]
            {
                V.Div(name: "box", children: new VNode[] { V.Component(ListRender, key: "list") }),
                V.Component(ReaderRender, key: "reader"),
            });

        [Component]
        private static VNode ListRender()
        {
            var (second, setSecond) = Hooks.UseState(false);
            s_setSecond = setSecond;
            var first = V.Div(key: "a", name: "a", className: "last:on");
            return second
                ? V.Fragment(children: new VNode[] { first, V.Div(key: "b", name: "b", className: "last:on") })
                : V.Fragment(children: new VNode[] { first });
        }

        [Component(Compiler = false)]
        private static VNode ReaderRender()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setReader = setValue;
            if (value == 1) s_firstStillLast = s_root.Q<VisualElement>("a").ClassListContains("on");
            return V.Label(text: value.ToString());
        }
    }
}
