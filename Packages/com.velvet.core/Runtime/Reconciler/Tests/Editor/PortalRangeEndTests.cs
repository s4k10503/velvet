using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that a Portal whose child replaced its root element on its own render takes its own rows off the target
    /// when it unmounts, and leaves the row of another Portal there that reuses the replaced element.
    /// </summary>
    [TestFixture]
    internal sealed class PortalRangeEndTests
    {
        private static VisualElement s_target;
        private static StateUpdater<bool> s_setReplaced;
        private static StateUpdater<bool> s_setShown;
        private static StateUpdater<bool> s_setOtherShown;

        [SetUp]
        public void SetUp()
        {
            s_target = new VisualElement();
            VNodePoolTestAccess.ClearLabelPoolForTest();
            FiberStrictMode.Enabled = false;
        }

        [Component]
        private static VNode ReplacingItsRoot()
        {
            var (replaced, setReplaced) = Hooks.UseState(false);
            s_setReplaced = setReplaced;
            return replaced ? V.Div(name: "replacing") : V.Label(name: "replaced");
        }

        [Component]
        private static VNode Unmounting(bool holdsARowAhead)
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Fragment(shown
                ? V.Portal(s_target, new VNode[]
                {
                    holdsARowAhead ? V.Div(name: "ahead", key: "ahead") : null,
                    V.Component(ReplacingItsRoot, key: "child"),
                }, key: "portal")
                : null);
        }

        [Component]
        private static VNode Other()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_setOtherShown = setShown;
            return V.Fragment(shown ? V.Portal(s_target, new VNode[] { V.Label(name: "other") }, key: "other") : null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AnotherPortalReusingTheElementAPortalsLastChildReplaced_When_ThatPortalUnmounts_Then_OnlyTheOthersRowIsLeft(bool holdsARowAhead)
        {
            // Arrange — each update renders its own component alone, so nothing patches the first Portal in between
            using var mounted = V.Mount(new VisualElement(), V.Fragment(
                V.Component(Unmounting, holdsARowAhead, key: "unmounting"), V.Component(Other, key: "other")));
            mounted.DrainForTest();
            var replaced = s_target.Children().Last();
            s_setReplaced.Invoke(true);
            mounted.DrainForTest();
            s_setOtherShown.Invoke(true);
            mounted.DrainForTest();
            var reused = ReferenceEquals(s_target.Children().Last(), replaced);

            // Act
            s_setShown.Invoke(false);
            mounted.DrainForTest();

            // Assert — another Portal whose row is a new element reads as text the expected name is not
            Assert.That(reused ? string.Join(" ", s_target.Children().Select(row => row.name)) : "not reused", Is.EqualTo("other"));
        }
    }
}
