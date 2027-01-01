using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins where a deleted component's <c>UseEffect</c> cleanup runs among those of the components the same commit
    /// updated: React 19 reaches a deletion at what it was deleted out of, a Fragment or a list as much as an element.
    /// </summary>
    [TestFixture]
    internal sealed class PassiveDeletionOrderTests
    {
        private sealed record Shape(int Blocked = 0, bool Updated = false, bool Lost = false);

        private static readonly List<string> s_log = new();
        private static StateUpdater<Shape> s_set;
        private static VelvetTaskCompletionSource<int> s_source;

        [SetUp]
        public void SetUp()
        {
            s_log.Clear();
            s_set = default;
            s_source = null;
            FiberStrictMode.Enabled = false;
        }

        private static void Render(MountedTree mounted, Shape shape)
        {
            s_set.Invoke(shape);
            mounted.DrainForTest();
        }

        [Component]
        private static VNode Leaf(string name)
        {
            Hooks.UseEffect(() => (Action)(() => s_log.Add(name)), Array.Empty<object>());
            return V.Div();
        }

        [Component(Memoize = true)]
        private static VNode Updated(bool updated)
        {
            Hooks.UseEffect(() => (Action)(() => s_log.Add("updated")), new object[] { updated });
            return V.Div();
        }

        private static VNode[] Items(bool lost, VNode stays)
            => lost ? new[] { stays } : new[] { V.Component(Leaf, "deleted", key: "leaf"), stays };

        [Component(Compiler = false)]
        private static VNode UpdatedAheadOfAConstruct(string construct)
        {
            var (shape, set) = Hooks.UseState(new Shape());
            s_set = set;
            var items = Items(shape.Lost, stays: V.Div(key: "stays"));
            return V.Fragment(
                V.Component(Updated, shape.Updated, key: "u"),
                construct switch
                {
                    "Fragment" => V.Fragment(items, key: "f"),
                    "Fragment left empty" => V.Fragment(shape.Lost ? Array.Empty<VNode>() : items[..1], key: "f"),
                    _ => V.ListFragment(items, item => item.Key, item => item),
                });
        }

        [Component(Compiler = false)]
        private static VNode UpdatedInTheFragment()
        {
            var (shape, set) = Hooks.UseState(new Shape());
            s_set = set;
            return V.Fragment(V.Fragment(Items(shape.Lost, stays: V.Component(Updated, shape.Updated, key: "u")), key: "f"));
        }

        // Pending until s_source resolves, once blocked.
        [Component]
        private static VNode Reader(int blocked)
        {
            Hooks.Use<int>(_ => blocked > 0
                ? (s_source = new VelvetTaskCompletionSource<int>()).Task
                : VelvetTask.FromResult(0), blocked);
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode SuspenseAheadOfAnElement()
        {
            var (shape, set) = Hooks.UseState(new Shape());
            s_set = set;
            return V.Fragment(
                V.Suspense(
                    fallback: V.Component(Leaf, "fallback", key: "fallback"),
                    children: new VNode[]
                    {
                        V.Component(Updated, shape.Updated, key: "u"),
                        V.Component(Reader, shape.Blocked, key: "reader"),
                    }),
                V.Div(key: "behind", children: new[] { shape.Lost ? null : V.Component(Leaf, "behind", key: "leaf") }));
        }

        [TestCase("Fragment")]
        [TestCase("Fragment left empty")]
        [TestCase("list")]
        public void Given_AnUpdatedComponentAheadOfAConstructThatLostAChild_When_TheCommitsEffectsFlush_Then_TheUpdatedCleanupRunsFirst(
            string construct)
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(), V.Component(UpdatedAheadOfAConstruct, construct));
            mounted.DrainForTest();

            // Act
            Render(mounted, new Shape(Updated: true, Lost: true));

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("updated,deleted"));
        }

        // GREEN_ON_BASE(characterization): the base runs a deletion out of a Fragment ahead of every update below the
        // component that rendered it. Have FiberEffects.RunStagedDeletions break wherever updated is not null and the
        // order flips.
        [Test]
        public void Given_AnUpdatedComponentInAFragmentThatLostAChild_When_TheCommitsEffectsFlush_Then_TheDeletedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(), V.Component(UpdatedInTheFragment));
            mounted.DrainForTest();

            // Act
            Render(mounted, new Shape(Updated: true, Lost: true));

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("deleted,updated"));
        }

        // The component's effect changed while the fallback showed, and the render that reveals it leaves it as it is.
        // GREEN_ON_BASE(characterization): the base orders these as React does. Taking the ReachTurn call from
        // ChildListWrites.ApplyOp reddens it.
        [Test]
        public void Given_AnEffectChangedUnderAFallback_When_TheRevealAlsoDeletesBehindTheSuspense_Then_ItsCleanupRunsBetweenTheDeletedOnes()
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(), V.Component(SuspenseAheadOfAnElement));
            mounted.DrainForTest();
            Render(mounted, new Shape(Blocked: 1));
            Render(mounted, new Shape(Blocked: 1, Updated: true));

            // Act
            Render(mounted, new Shape(Updated: true, Lost: true));

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("fallback,updated,behind"));
        }
    }
}
