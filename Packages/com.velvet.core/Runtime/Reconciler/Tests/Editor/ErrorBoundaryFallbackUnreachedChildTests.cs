using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a fallback repeating a stateful child of its boundary mounts it afresh where the failed output threw
    /// ahead of that child and so never reached it, whether the boundary's own render or its parent's walk expands the
    /// output. <see cref="ErrorBoundaryFallbackRemountTests"/> pins the same where the child stands ahead of the throw.
    /// </summary>
    [TestFixture]
    internal sealed class ErrorBoundaryFallbackUnreachedChildTests
    {
        private static StateUpdater<int> s_setCount;
        private static StateUpdater<int> s_setTick;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_setCount = default;
            s_setTick = default;
        }

        [Component(Compiler = false)]
        private static VNode Counter()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_setCount = setCount;
            return V.Label(name: "count", text: "count:" + count);
        }

        [Component(Compiler = false)]
        private static VNode RenderThrower(int tick)
            => tick > 0 ? throw new InvalidOperationException("render throw") : V.Label(text: "render-thrower");

        private static VNode ThrowerThenCounter(int tick)
        {
            Hooks.UseFallback(_ => V.Component(Counter, key: "counter"));
            return V.Fragment(new VNode[]
            {
                V.Component(RenderThrower, tick, key: "thrower"),
                V.Component(Counter, key: "counter"),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OwnRenderBoundary()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return ThrowerThenCounter(tick);
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ParentWalkBoundary(int tick) => ThrowerThenCounter(tick);

        [Component(Compiler = false)]
        private static VNode ParentOfTheBoundary()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Component(ParentWalkBoundary, tick, key: "boundary");
        }

        private MountedTree MountWithCount(Func<VNode> component)
        {
            var mounted = V.Mount(_root, V.Component(component, key: "top"), CaughtErrors.Unlogged);
            s_setCount.Invoke(5);
            mounted.FlushStateForTest();
            return mounted;
        }

        // GREEN_ON_BASE(characterization): the base unmounts what the boundary shows ahead of its fallback.
        // Drop the UnmountShownRows call of FiberErrorBoundary.ShowFallbackTree and the fallback's child reads count:5.
        [Test]
        public void Given_AFallbackRepeatingAChildBehindTheThrower_When_TheBoundarysOwnRenderThrows_Then_TheFallbacksChildStartsFromItsInitialState()
        {
            // Arrange
            using var mounted = MountWithCount(OwnRenderBoundary);

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — a boundary that did not catch shows the thrower as well
            Assert.That(_root.DisplayedLabelTexts("|"), Is.EqualTo("count:0"));
        }

        // GREEN_ON_BASE(characterization): the base takes what the boundary shows out of its fallback's reach.
        // Drop the HideInto call of BoundaryRemounts.Open and the fallback's child reads count:5.
        [Test]
        public void Given_AFallbackRepeatingAChildBehindTheThrower_When_TheParentsWalkExpandsTheBoundary_Then_TheFallbacksChildStartsFromItsInitialState()
        {
            // Arrange
            using var mounted = MountWithCount(ParentOfTheBoundary);

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — a boundary that did not catch shows the thrower as well
            Assert.That(_root.DisplayedLabelTexts("|"), Is.EqualTo("count:0"));
        }
    }
}
