using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins whole commit sequences — insertion, layout and passive effects with their cleanups, and ref attach and
    /// detach — as one <see cref="EventLog"/> string per case, each one the sequence React 19's
    /// <c>ReactFiberCommitWork</c> produces for the same tree.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class CommitOrderEventLogTests
    {
        private readonly EventLogRenderer _renderer;

        public CommitOrderEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        private sealed record LeafProps(string Name, int Dep);

        [Component]
        private static VNode Leaf(LeafProps props)
        {
            EventLog.UseRender(props.Name);
            // The name is a dependency so that a sibling patched with another's props, rather than moved with its
            // own, re-runs its effects.
            EventLog.UseEffects(props.Name, new object[] { props.Name, props.Dep });
            return V.Div(refCallback: EventLog.UseRefCallback<VisualElement>(props.Name));
        }

        [Component]
        private static VNode Parent()
        {
            var (dep, _) = EventLog.UseState("P", 0);
            EventLog.UseRender("P");
            EventLog.UseEffects("P", new object[] { dep });
            return V.Div(refCallback: EventLog.UseRefCallback<VisualElement>("P"), children: new VNode[]
            {
                V.Component(Leaf, new LeafProps("C1", dep), key: "c1"),
                V.Component(Leaf, new LeafProps("C2", dep), key: "c2"),
            });
        }

        // Without the compiler a and b are fresh elements each render, so both children render on the reorder; the
        // compiler would cache them, and a child handed back its own element bails.
        [Component(Compiler = false)]
        private static VNode Reorderer()
        {
            var (reversed, _) = EventLog.UseState("Order", false);
            EventLog.UseRender("Order");
            var a = V.Component(Leaf, new LeafProps("A", 0), key: "a");
            var b = V.Component(Leaf, new LeafProps("B", 0), key: "b");
            return V.Div(children: reversed ? new VNode[] { b, a } : new VNode[] { a, b });
        }

        private sealed record Named(string Name);

        [Component]
        private static VNode Probed(Named props)
        {
            EventLog.UseEffects(props.Name, Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<VisualElement>(props.Name));
        }

        // Re-renders on its own state, which its effects take as a dependency.
        [Component]
        private static VNode SetsItself(Named props)
        {
            var (dep, _) = EventLog.UseState(props.Name, 0);
            EventLog.UseInsertionAndLayoutEffects(props.Name, new object[] { dep });
            return V.Div();
        }

        [Component]
        private static VNode SetsItselfAboveAChild(Named props)
        {
            var (dep, _) = EventLog.UseState(props.Name, 0);
            EventLog.UseInsertionAndLayoutEffects(props.Name, new object[] { dep });
            return V.Div(children: new VNode[] { V.Component(Leaf2, new LeafProps("C", dep), key: "c") });
        }

        [Component]
        private static VNode Leaf2(LeafProps props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, new object[] { props.Dep });
            return V.Div();
        }

        [Component]
        private static VNode TwoSiblingRoots()
            => V.Fragment(
                V.Component(SetsItself, new Named("A"), key: "a"),
                V.Component(SetsItselfAboveAChild, new Named("B"), key: "b"));

        private static readonly System.Collections.Generic.List<VisualElement> s_holders = new();

        // Records, as its insertion effect runs, whether the holder already has the element it rendered.
        [Component]
        private static VNode Placed(Named props)
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect((Func<Action>)(() =>
            {
                var attached = s_holders[0].Q<VisualElement>(props.Name) != null;
                log.Add("ins:" + props.Name + (attached ? ":attached" : ":none"));
                return null;
            }), Array.Empty<object>());
            return V.Div(name: props.Name);
        }

        [Component]
        private static VNode PlacedParent()
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect((Func<Action>)(() =>
            {
                log.Add(s_holders[0].Q<VisualElement>("P") != null ? "ins:P:attached" : "ins:P:none");
                return null;
            }), Array.Empty<object>());
            return V.Fragment(
                V.Div(name: "P"),
                V.Component(Placed, new Named("C1"), key: "c1"),
                V.Component(Placed, new Named("C2"), key: "c2"));
        }

        [Component]
        private static VNode Holder()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(refCallback: (Func<VisualElement, Action>)(element =>
            {
                s_holders.Add(element);
                return () => s_holders.Remove(element);
            }), children: shown
                ? new VNode[] { V.Component(PlacedParent, key: "p") }
                : Array.Empty<VNode>());
        }

        [Component]
        private static VNode Between()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(refCallback: (Func<VisualElement, Action>)(element =>
            {
                s_holders.Add(element);
                return () => s_holders.Remove(element);
            }), children: new VNode?[]
            {
                V.Div(name: "A"),
                shown ? V.Component(PlacedParent, key: "p") : null,
                shown ? V.Component(Placed, new Named("Q"), key: "q") : null,
                V.Div(name: "B"),
            });
        }

        // Records, as its insertion effect runs, whether the holder still has the element it replaces.
        [Component]
        private static VNode Replacement()
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect((Func<Action>)(() =>
            {
                log.Add(s_holders[0].Q<VisualElement>("old") != null ? "ins:beside-old" : "ins:old-gone");
                return null;
            }), Array.Empty<object>());
            return V.Div(name: "new");
        }

        [Component]
        private static VNode Replaces()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(refCallback: (Func<VisualElement, Action>)(element =>
            {
                s_holders.Add(element);
                return () => s_holders.Remove(element);
            }), children: new VNode?[]
            {
                shown ? V.Component(Replacement, key: "new") : V.Div(key: "old", name: "old"),
            });
        }

        [Component]
        private static VNode MountsStacked()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(refCallback: (Func<VisualElement, Action>)(element =>
            {
                s_holders.Add(element);
                return () => s_holders.Remove(element);
            }), children: new VNode?[] { shown ? V.Component(Stacked, key: "z") : null });
        }

        [Component]
        private static VNode Stacked()
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect((Func<Action>)(() =>
            {
                log.Add(s_holders[0].Q<VisualElement>("Z") != null ? "ins:Z:attached" : "ins:Z:none");
                return null;
            }), Array.Empty<object>());
            return V.Div(name: "Z", className: "z-10");
        }

        [Component]
        private static VNode StrictStacked()
            => V.Div(children: new VNode[]
            {
                V.Div(className: "z-10", refCallback: EventLog.UseRefCallback<VisualElement>("Z")),
            });

        [Component]
        private static VNode StrictClipped()
            => V.Div(children: new VNode[]
            {
                V.Div(className: "clip-path-[inset(10%)]", refCallback: EventLog.UseRefCallback<VisualElement>("K")),
            });

        // Records, as its layout cleanup runs, whether the holder has the element a later sibling mounts.
        [Component]
        private static VNode Updated(LeafProps props)
        {
            var log = EventLog.UseLog();
            Hooks.UseLayoutEffect((Func<Action>)(() => () =>
            {
                // The holder's ref is detached first where the whole tree unmounts.
                if (s_holders.Count > 0) log.Add(s_holders[0].Q<VisualElement>("H") != null ? "lay-x:after" : "lay-x:before");
            }),
                new object[] { props.Dep });
            return V.Div();
        }

        [Component]
        private static VNode HostsAStackedChild()
            => V.Div(name: "H", children: new VNode[] { V.Div(className: "z-10") });

        [Component]
        private static VNode UpdatesBesideAStackedMount()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(refCallback: (Func<VisualElement, Action>)(element =>
            {
                s_holders.Add(element);
                return () => s_holders.Remove(element);
            }), children: new VNode?[]
            {
                V.Component(Updated, new LeafProps("U", shown ? 1 : 0), key: "u"),
                shown ? V.Component(HostsAStackedChild, key: "h") : null,
            });
        }

        [Component]
        private static VNode Bare() => V.Div(name: "A");

        [Component]
        private static VNode LooksForItsSibling()
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect((Func<Action>)(() =>
            {
                log.Add(s_holders[0].Q<VisualElement>("A") != null ? "ins:A:attached" : "ins:A:none");
                return null;
            }), Array.Empty<object>());
            return V.Div();
        }

        [Component]
        private static VNode MountsBareThenLooking()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(refCallback: (Func<VisualElement, Action>)(element =>
            {
                s_holders.Add(element);
                return () => s_holders.Remove(element);
            }), children: new VNode?[]
            {
                shown ? V.Component(Bare, key: "a") : null,
                shown ? V.Component(LooksForItsSibling, key: "l") : null,
            });
        }

        [Component]
        private static VNode ReordersAroundPlacements()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            var a = V.Div(key: "a", name: "a");
            var b = V.Div(key: "b", name: "b");
            var c = V.Div(key: "c", name: "c");
            return V.Div(refCallback: (Func<VisualElement, Action>)(element =>
            {
                s_holders.Add(element);
                return () => s_holders.Remove(element);
            }), children: shown
                ? new VNode[]
                {
                    b, V.Component(Placed, new Named("P"), key: "p"), c, a,
                }
                : new VNode[] { a, b, c });
        }

        // Each component has all three effects and a ref, the parent's element holding the child.
        [Component]
        private static VNode StrictParent()
        {
            EventLog.UseEffects("P", Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<VisualElement>("P"),
                children: new VNode[] { V.Component(StrictChild, key: "c") });
        }

        [Component]
        private static VNode StrictChild()
        {
            EventLog.UseEffects("C", Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<VisualElement>("C"));
        }

        [TearDown]
        public void TearDown()
        {
            FiberStrictMode.Enabled = false;
            s_holders.Clear();
        }

        [Test]
        public void Given_AComponentWithTwoChildren_When_PlacedIntoAMountedElement_Then_TheChildrensInsertionEffectsRunAheadOfItsPlacement()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(Holder)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:C1:none ins:C2:none ins:P:attached"));
        }

        // GREEN_ON_BASE(characterization): the base puts these rows in where the container's walk ends. Making
        // PlacementAnchors.IndexFor return the child count reddens it: they go in behind the row already there.
        [Test]
        public void Given_TwoComponentsMountedBetweenSiblings_When_TheirRowsArePlaced_Then_TheTreeHoldsThemInRenderOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(Between)));
            mounted.DrainForTest();

            // Act
            log.Setter<bool>("Shown").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(" ", s_holders[0].Children().Select(child => child.name)),
                Is.EqualTo("A P C1 C2 Q B"));
        }

        // GREEN_ON_BASE(characterization): the base removes the replaced element before the layout commit runs the
        // insertion effect. Making ChildListWrites.PlanPlacements apply no removal reddens it.
        [Test]
        public void Given_AComponentReplacingAnElement_When_ItsInsertionEffectRuns_Then_TheElementIsGone()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(Replaces)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:old-gone"));
        }

        // GREEN_ON_BASE(characterization): the base runs this effect at the layout commit, behind the z-* mount.
        // Dropping the KeepBatchOrder call in ChildListWrites.RecordTurnEnd reddens it.
        [Test]
        public void Given_AStackedComponentMountedIntoAMountedElement_When_ItsInsertionEffectRuns_Then_ItFindsItsElement()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(MountsStacked)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:Z:attached"));
        }

        // GREEN_ON_BASE(characterization): the base runs this cleanup at its turn, ahead of the mount. Dropping the
        // insertion-effect term from the z-* test in ChildListWrites.RecordTurnEnd reddens it.
        [Test]
        public void Given_AMountWithAStackedChildBesideAnUpdate_When_TheUpdatedCleanupRuns_Then_TheMountIsNotYetPlaced()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(UpdatesBesideAStackedMount)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:before"));
        }

        // GREEN_ON_BASE(characterization): the base runs this effect with every row in. Placing only a component with
        // turn-end work of its own, in ChildListWrites.EndTurn, reddens it.
        [Test]
        public void Given_AComponentWithNoEffectsAheadOfOneThatLooks_When_BothMount_Then_ItIsInPlace()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(MountsBareThenLooking)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:A:attached"));
        }

        // GREEN_ON_BASE(characterization): the base inserts in the recorded order. Making
        // PlacementAnchors.LiveIndexOf return where its search starts reddens it.
        [Test]
        public void Given_AReorderAroundPlacedComponents_When_TheyArePlaced_Then_TheTreeHoldsRenderOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(ReordersAroundPlacements)));
            mounted.DrainForTest();

            // Act
            log.Setter<bool>("Shown").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(" ", s_holders[0].Children().Select(child => child.name)),
                Is.EqualTo("b P c a"));
        }

        [Test]
        public void Given_StrictMode_When_AStackedElementWithARefMounts_Then_TheRefIsDetachedAndAttachedAgain()
        {
            // Arrange
            var log = new EventLog();
            FiberStrictMode.Enabled = true;

            // Act
            using var mounted = _renderer.Mount(log.Provide(V.Component(StrictStacked)));
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ref:Z ref-x:Z ref:Z"));
        }

        [Test]
        public void Given_StrictMode_When_AClippedElementWithARefMounts_Then_TheRefIsDetachedAndAttachedAgain()
        {
            // Arrange
            var log = new EventLog();
            FiberStrictMode.Enabled = true;

            // Act
            using var mounted = _renderer.Mount(log.Provide(V.Component(StrictClipped)));
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ref:K ref-x:K ref:K"));
        }

        [Test]
        public void Given_StrictMode_When_AParentAndChildWithEffectsAndRefsMount_Then_TheWholeTreeIsDoubleInvokedAfterItsPassiveEffects()
        {
            // Arrange
            var log = new EventLog();
            FiberStrictMode.Enabled = true;

            // Act
            using var mounted = _renderer.Mount(log.Provide(V.Component(StrictParent)));
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "ins:C ins:P ref:C lay:C ref:P lay:P eff:C eff:P"
                + " lay-x:P ref-x:P lay-x:C ref-x:C eff-x:P eff-x:C ref:C lay:C ref:P lay:P eff:C eff:P"));
        }

        [Component]
        private static VNode Thrower() => throw new InvalidOperationException("thrown by the probe");

        [Component]
        private static VNode ThrowerParent()
        {
            EventLog.UseEffects("M", Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<VisualElement>("M"),
                children: new VNode[] { V.Component(Thrower) });
        }

        [Component]
        private static VNode BoundaryHost()
            => V.ErrorBoundary(
                fallback: _ => V.Component(Probed, new Named("F")),
                children: new VNode[]
                {
                    V.Component(Probed, new Named("S"), key: "s"),
                    V.Component(ThrowerParent, key: "m"),
                });

        // GREEN_ON_BASE(characterization): through the renderer source the base commits the same mount sequence.
        // A mount hands no child its own element back, so the same-element bail leaves the sequence whole.
        [Test]
        public void Given_AParentWithTwoChildrenEachWithEffectsAndARef_When_Mounted_Then_RendersRunTopDownAndEachEffectPhaseRunsPostOrder()
        {
            // Arrange
            var log = new EventLog();

            // Act
            using var mounted = _renderer.Mount(log.Provide(V.Component(Parent)));
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:P render:C1 render:C2 ins:C1 ins:C2 ins:P ref:C1 lay:C1 ref:C2 lay:C2 ref:P lay:P eff:C1 eff:C2 eff:P"));
        }

        // GREEN_ON_BASE(characterization): through the renderer source the base commits the same update sequence.
        // Each child's props are built from the changed dep, so none is handed its own element back.
        [Test]
        public void Given_AMountedParentWithTwoChildren_When_EveryDepChanges_Then_InsertionAndLayoutCleanupsRunPerFiberPostOrderBeforeAnyLayoutSetupAndPassiveCleanupsPrecedePassiveSetups()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(Parent)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<int>("P").Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:P render:C1 render:C2"
                + " ins-x:C1 ins:C1 lay-x:C1 ins-x:C2 ins:C2 lay-x:C2 ins-x:P ins:P lay-x:P"
                + " lay:C1 lay:C2 lay:P"
                + " eff-x:C1 eff-x:C2 eff-x:P eff:C1 eff:C2 eff:P"));
        }

        // GREEN_ON_BASE(characterization): through the renderer source the base commits the same keyed reorder.
        // Built without the compiler, the reordered children are fresh elements, so neither bails.
        [Test]
        public void Given_KeyedChildrenWithEffectsAndRefs_When_Reordered_Then_OnlyRendersAreLogged()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(Reorderer)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Order").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("render:Order render:B render:A"));
        }

        // GREEN_ON_BASE(characterization): through the renderer source the base commits the fallback alone.
        // A mount hands no child its own element back, so the discarded pass commits none of its effects.
        [Test]
        public void Given_AnErrorBoundaryAroundAThrowingGrandchild_When_Mounted_Then_OnlyTheFallbacksEffectsAndRefAreCommitted()
        {
            // Arrange
            var log = new EventLog();

            // Act
            using var mounted = _renderer.Mount(log.Provide(V.Component(BoundaryHost)),
                new MountOptions { OnCaughtError = (_, _) => { } });
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:F ref:F lay:F eff:F"));
        }

        // GREEN_ON_BASE(characterization): one commit takes the drain's roots in tree order, which is React's: the base
        // places the root that was set last ahead of the entries it precedes.
        [Test]
        public void Given_TwoSiblingRootsWithAChildBelowTheSecond_When_TheSecondIsSetBeforeTheFirstInOneDrain_Then_CleanupsRunInTreeOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(TwoSiblingRoots)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<int>("B").Invoke(1);
            log.Setter<int>("A").Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "ins-x:A ins:A lay-x:A ins-x:C ins:C lay-x:C ins-x:B ins:B lay-x:B lay:A lay:C lay:B"));
        }
    }
}
