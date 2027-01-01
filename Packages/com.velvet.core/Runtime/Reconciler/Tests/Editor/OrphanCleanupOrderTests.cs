using System;
using System.Collections.Generic;
using NUnit.Framework;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the layout-cleanup order when a subtree of directly-nested inline components is orphaned in one
    /// reconcile (a conditional unmount of a component that itself returns another component, with no host
    /// element in between — the shape of a link wrapper or a functional error boundary): parent first, as
    /// react-reconciler 19.1's <c>commitDeletionEffectsOnFiber</c> runs a function component's layout destroys
    /// before it recurses into the component's children.
    /// </summary>
    [TestFixture]
    internal sealed class OrphanCleanupOrderTests
    {
        private readonly record struct ToggleState(bool Show);

        private sealed class ToggleStore : Store<ToggleState>
        {
            public ToggleStore() : base(new ToggleState(true)) { }
            public void Set(bool show) => SetState(_ => new ToggleState(show));
            protected override void ResetCore() => SetState(_ => new ToggleState(true));
        }

        private static ToggleStore s_store;
        private static readonly List<string> s_log = new();

        [SetUp]
        public void SetUp()
        {
            s_store = null;
            s_log.Clear();
        }

        [Component]
        private static VNode OrderProbeInner()
        {
            Hooks.UseLayoutEffect(() => () => s_log.Add("cleanup:Inner"), Array.Empty<object>());
            return V.Div(name: "inner");
        }

        // Directly returns another component — no host element in between, so both fibers are
        // collected by the same old-side expansion walk when the subtree is orphaned.
        [Component]
        private static VNode OrderProbeOuter()
        {
            Hooks.UseLayoutEffect(() => () => s_log.Add("cleanup:Outer"), Array.Empty<object>());
            return V.Component(OrderProbeInner, key: "inner");
        }

        [Component]
        private static VNode OrderProbeRoot()
        {
            var visible = Hooks.UseStore(s_store, s => s.Show);
            return V.Div(name: "root", children: visible
                ? new VNode[] { V.Component(OrderProbeOuter, key: "outer") }
                : Array.Empty<VNode>());
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_NestedInlineComponentsAreOrphanedTogether_When_CleanupsRun_Then_TheParentCleansUpBeforeTheChild()
        {
            // Arrange — a mounted parent→child inline chain with one layout-effect cleanup each.
            using var store = new ToggleStore();
            s_store = store;
            using var mounted = TestRenderer.Create(V.Component(OrderProbeRoot, key: "probe-root"));
            mounted.Act();
            Assume.That(s_log, Is.Empty, "Precondition: no cleanup has run while mounted");

            // Act — orphan the whole chain in one reconcile.
            mounted.Act(() => store.Set(false));

            // Assert
            Assert.That(s_log, Is.EqualTo(new[] { "cleanup:Outer", "cleanup:Inner" }));
        }
    }
}
