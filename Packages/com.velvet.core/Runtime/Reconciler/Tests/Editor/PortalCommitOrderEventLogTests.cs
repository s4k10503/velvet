using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the commit sequence of a tree holding a <c>V.Portal</c> as one <see cref="EventLog"/> string: React 19's
    /// <c>ReactFiberCommitWork</c> walks a portal's children where the portal sits among its siblings, whichever
    /// container they mount into.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class PortalCommitOrderEventLogTests
    {
        private readonly EventLogRenderer _renderer;

        public PortalCommitOrderEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        private sealed record Named(string Name);

        private sealed record ParentProps(object Target, bool LastRendersNothing);

        private sealed record Dep(string Name, int Value);

        private sealed class Slicing
        {
            internal ComponentFiber? Fiber;
            internal int Version;
        }

        private sealed record SlicedProps(object Target, Slicing Slicing);

        private const int SlicedRowCount = 4;

        [Component]
        private static VNode Probed(Named props)
        {
            EventLog.UseEffects(props.Name, Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>(props.Name));
        }

        [Component]
        private static VNode Empty(Named props)
        {
            EventLog.UseEffects(props.Name, Array.Empty<object>());
            return V.Fragment(Array.Empty<VNode>());
        }

        [Component]
        private static VNode PortalParent(ParentProps props)
        {
            EventLog.UseEffects("P", Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>("P"), children: new VNode[]
            {
                V.Component(Probed, new Named("A"), key: "a"),
                RenderedNode.Portal(props.Target, new VNode[] { V.Component(Probed, new Named("PC"), key: "pc") }, key: "portal"),
                props.LastRendersNothing
                    ? V.Component(Empty, new Named("N"), key: "n")
                    : V.Component(Probed, new Named("B"), key: "b"),
            });
        }

        [Component]
        private static VNode Leaf(Dep props)
        {
            EventLog.UseEffects(props.Name, new object[] { props.Value });
            return V.Fragment(Array.Empty<VNode>());
        }

        [Component]
        private static VNode PortalChild()
        {
            var (value, _) = EventLog.UseState("PortalChild", 0);
            return V.Fragment(V.Component(Leaf, new Dep("Leaf", value), key: "leaf"), V.Div());
        }

        [Component]
        private static VNode After()
        {
            var (value, _) = EventLog.UseState("After", 0);
            EventLog.UseEffects("After", new object[] { value });
            return V.Div();
        }

        [Component]
        private static VNode PortalThenSibling(ParentProps props)
            => V.Fragment(
                RenderedNode.Portal(props.Target, new VNode[] { V.Component(PortalChild, key: "child") }, key: "portal"),
                V.Component(After, key: "after"));

        [Component]
        private static VNode SlicedPortalHost(SlicedProps props)
            => V.Fragment(
                RenderedNode.Portal(props.Target, new VNode[]
                {
                    V.Div(children: new VNode[] { V.Component(SlicedRows, props.Slicing, key: "rows") }),
                }, key: "portal"),
                V.Component(After, key: "after"));

        // Keyed elements with a component one level down, so a time-sliced update of this component parks between
        // rows. Its version is read off the holder and the test schedules the Transition lane itself, so no
        // UseTransition slot's pending-clear render follows the slices; and with the compiler off, nothing memoizes
        // the rows against that read.
        [Component(Compiler = false)]
        private static VNode SlicedRows(Slicing slicing)
        {
            slicing.Fiber = FiberAmbientStack.Current;
            EventLog.UseRender("Rows");
            var version = slicing.Version;
            var rows = new VNode[SlicedRowCount];
            for (var i = 0; i < SlicedRowCount; i++)
            {
                rows[i] = V.Div(key: "row" + i,
                    children: new VNode?[] { V.Component(SlicedRow, new Dep("R" + i, version), key: "row") });
            }
            return V.Fragment(rows);
        }

        [Component]
        private static VNode SlicedRow(Dep props)
        {
            var (value, _) = EventLog.UseState(props.Name, 0);
            EventLog.UseEffects(props.Name, new object[] { value });
            return V.Fragment(Array.Empty<VNode>());
        }

        [Component]
        private static VNode ChildRenderingAComponentThenAnElement()
        {
            EventLog.UseEffects("C1", Array.Empty<object>());
            return V.Fragment(V.Component(Empty, new Named("E"), key: "e"), V.Div(refCallback: EventLog.UseRefCallback<object>("D")));
        }

        [Component]
        private static VNode PortalOfAChildWithAComponentThenAnElement(ParentProps props)
            => V.Fragment(RenderedNode.Portal(props.Target,
                new VNode[] { V.Component(ChildRenderingAComponentThenAnElement, key: "c1") }, key: "portal"));

        private sealed record TwoTargets(object First, object Second);

        [Component]
        private static VNode Row(Named props)
        {
            EventLog.UseEffects(props.Name, Array.Empty<object>());
            return V.Div();
        }

        [Component]
        private static VNode PortalIntoTheContainerItRendersIn(VisualElement container)
            => V.Fragment(
                V.Portal(container, new VNode[] { V.Component(Row, new Named("X"), key: "x") }, key: "portal"),
                V.Component(Row, new Named("A"), key: "a"),
                V.Component(Empty, new Named("N"), key: "n"));

        [Component]
        private static VNode PortalOfNothingThenAPortalIntoAnotherTarget(TwoTargets targets)
            => V.Fragment(
                RenderedNode.Portal(targets.First, new VNode[] { V.Component(Empty, new Named("M"), key: "m") }, key: "first"),
                RenderedNode.Portal(targets.Second, new VNode[] { V.Component(Probed, new Named("T"), key: "t") }, key: "second"));

        [Component]
        private static VNode VirtualRow(Named props)
        {
            var (value, _) = EventLog.UseState(props.Name, 0);
            EventLog.UseEffects(props.Name, new object[] { value });
            return V.Div();
        }

        [Component]
        private static VNode VirtualListInAPortalThenSibling(ParentProps props)
            => V.Fragment(
                RenderedNode.Portal(props.Target, new VNode[]
                {
                    V.VirtualList(
                        items: new[] { "R" },
                        keySelector: item => item,
                        itemHeight: 50f,
                        renderer: item => V.Component(VirtualRow, new Named(item), key: item),
                        overscan: 0),
                }, key: "portal"),
                V.Component(After, key: "after"));

        [Component(Compiler = false)]
        private static VNode VirtualListThenSibling()
            => V.Fragment(
                V.VirtualList(
                    items: new[] { "R" },
                    keySelector: item => item,
                    itemHeight: 50f,
                    renderer: item => V.Component(VirtualRow, new Named(item), key: item),
                    overscan: 0),
                V.Component(After, key: "after"));

        // The list renders its row again in the pass that reconciles the Portal's children, which reaches the component
        // after the list once the row's scope has ended.
        [Component]
        private static VNode ListThenChildInAPortalThenSibling(ParentProps props)
        {
            var (value, _) = EventLog.UseState("Gen", 0);
            return V.Fragment(
                RenderedNode.Portal(props.Target, new VNode[]
                {
                    V.VirtualList(
                        items: new[] { "R" },
                        keySelector: item => item,
                        itemHeight: 50f,
                        renderer: item => V.Component(Leaf, new Dep(item, value), key: item),
                        overscan: 0),
                    V.Component(PortalChild, key: "child"),
                }, key: "portal"),
                V.Component(After, key: "after"));
        }

        private string MountAndLog(bool lastRendersNothing)
        {
            var log = new EventLog();
            using var mounted = _renderer.Mount(
                log.Provide(V.Component(PortalParent, new ParentProps(_renderer.CreatePortalTarget(), lastRendersNothing))));
            mounted.DrainForTest();
            return log.ToString();
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_APortalBetweenTwoSiblings_When_Mounted_Then_ThePortalsChildCommitsAtThePortalsPositionInEveryPhase()
        {
            // Arrange
            const bool lastRendersNothing = false;

            // Act
            var logged = MountAndLog(lastRendersNothing);

            // Assert
            Assert.That(logged, Is.EqualTo(
                "ins:A ins:PC ins:B ins:P ref:A lay:A ref:PC lay:PC ref:B lay:B ref:P lay:P eff:A eff:PC eff:B eff:P"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_APortalFollowedByAComponentRenderingNothing_When_Mounted_Then_ThePortalsChildCommitsAheadOfThatComponent()
        {
            // Arrange
            const bool lastRendersNothing = true;

            // Act
            var logged = MountAndLog(lastRendersNothing);

            // Assert
            Assert.That(logged, Is.EqualTo(
                "ins:A ins:PC ins:N ins:P ref:A lay:A ref:PC lay:PC lay:N ref:P lay:P eff:A eff:PC eff:N eff:P"));
        }

        // GREEN_ON_BASE(characterization): mounted through the renderer source, the base runs the Portal child's effects first.
        // Both renderers pass it.
        [Test]
        public void Given_APortalChildAndASiblingAfterThePortalUpdatedTogether_When_TheyCommit_Then_ThePortalChildsEffectsRunFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(
                log.Provide(V.Component(PortalThenSibling, new ParentProps(_renderer.CreatePortalTarget(), false))));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<int>("PortalChild").Invoke(1);
            log.Setter<int>("After").Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "ins-x:Leaf ins:Leaf lay-x:Leaf ins-x:After ins:After lay-x:After lay:Leaf lay:After"
                + " eff-x:Leaf eff-x:After eff:Leaf eff:After"));
        }

        // GREEN_ON_BASE(characterization): mounted through the renderer source, the base attaches the ref between them.
        // Both renderers pass it.
        [Test]
        public void Given_APortalChildRenderingAComponentAheadOfAnElementWithARef_When_Mounted_Then_TheRefAttachesBetweenTheirLayoutEffects()
        {
            // Arrange
            var log = new EventLog();

            // Act
            using var mounted = _renderer.Mount(log.Provide(
                V.Component(PortalOfAChildWithAComponentThenAnElement, new ParentProps(_renderer.CreatePortalTarget(), false))));
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:E ins:C1 lay:E ref:D lay:C1 eff:E eff:C1"));
        }

        // M holds no row, so its output sits at the end of its Portal's range, which is where its target ends.
        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_APortalChildRenderingNothingAheadOfAPortalIntoAnotherTarget_When_Mounted_Then_ItsEffectsRunAheadOfTheSecondPortalsChildInEveryPhase()
        {
            // Arrange
            var log = new EventLog();

            // Act
            using var mounted = _renderer.Mount(log.Provide(V.Component(PortalOfNothingThenAPortalIntoAnotherTarget,
                new TwoTargets(_renderer.CreatePortalTarget(), _renderer.CreatePortalTarget()))));
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:M ins:T lay:M ref:T lay:T eff:M eff:T"));
        }

        [TestFixture]
        internal sealed class UIToolkitOnlyPortals
        {
            // N holds no row and is the last of the container's own children, so its slot holds the first row of the
            // Portal's range behind them.
            // GREEN_ON_BASE(refactor): moving its fixture onto both renderers leaves this case on UI Toolkit.
            [Test]
            public void Given_AComponentRenderingNothingLastInAContainerThatAPortalAheadOfItTargets_When_Mounted_Then_ThePortalsChildsEffectsRunFirst()
            {
                // Arrange
                var log = new EventLog();
                var container = new VisualElement();

                // Act
                using var mounted = V.Mount(container, log.Provide(V.Component(PortalIntoTheContainerItRendersIn, container)));
                mounted.DrainForTest();

                // Assert
                Assert.That(log.ToString(), Is.EqualTo("ins:X ins:A ins:N lay:X lay:A lay:N eff:X eff:A eff:N"));
            }

            // GREEN_ON_BASE(characterization): on the UI renderer's own fixture the base runs the row's effects first.
            // It stays on UI Toolkit.
            [Test]
            public void Given_AVirtualListRowInAPortalAndASiblingAfterThePortalUpdatedTogether_When_TheyCommit_Then_TheRowsEffectsRunFirst()
            {
                // Arrange — the row renders from a range update outside any pass, the way a scroll renders one
                var log = new EventLog();
                var target = new VisualElement();
                using var mounted = V.Mount(new VisualElement(),
                    log.Provide(V.Component(VirtualListInAPortalThenSibling, new ParentProps(target, false))));
                mounted.DrainForTest();
                var list = mounted.Root.Reconciler!.Context.VirtualListControllers[target.Q<ScrollView>()];
                list.UpdateVisibleRange(scrollY: 0f, viewportHeight: 50f);
                mounted.DrainForTest();
                log.Clear();

                // Act
                log.Setter<int>("R").Invoke(1);
                log.Setter<int>("After").Invoke(1);
                mounted.DrainForTest();

                // Assert
                Assert.That(log.ToString(), Is.EqualTo(
                    "ins-x:R ins:R lay-x:R ins-x:After ins:After lay-x:After lay:R lay:After"
                    + " eff-x:R eff-x:After eff:R eff:After"));
            }

            // GREEN_ON_BASE(refactor): moving its fixture onto both renderers leaves this case on UI Toolkit.
            [Test]
            public void Given_AVirtualListRowAndASiblingAfterTheListUpdatedTogether_When_TheyCommit_Then_TheRowsEffectsRunFirst()
            {
                // Arrange — a scroll mounts the row, behind the sibling in the order the fibers joined their parent
                var log = new EventLog();
                var container = new VisualElement();
                using var mounted = V.Mount(container, log.Provide(V.Component(VirtualListThenSibling)));
                mounted.DrainForTest();
                var list = mounted.Root.Reconciler!.Context.VirtualListControllers[container.Q<ScrollView>()];
                list.UpdateVisibleRange(scrollY: 0f, viewportHeight: 50f);
                mounted.DrainForTest();
                log.Clear();

                // Act
                log.Setter<int>("R").Invoke(1);
                log.Setter<int>("After").Invoke(1);
                mounted.DrainForTest();

                // Assert
                Assert.That(log.ToString(), Is.EqualTo(
                    "ins-x:R ins:R lay-x:R ins-x:After ins:After lay-x:After lay:R lay:After"
                    + " eff-x:R eff-x:After eff:R eff:After"));
            }

            // GREEN_ON_BASE(characterization): on the UI renderer's own fixture the base leaves no Portal in flight.
            // It stays on UI Toolkit.
            [Test]
            public void Given_APortalChildThatRendersOnItsOwn_When_ThatRenderCommits_Then_NoPortalIsLeftInFlight()
            {
                // Arrange
                var log = new EventLog();
                using var mounted = V.Mount(new VisualElement(),
                    log.Provide(V.Component(PortalThenSibling, new ParentProps(new VisualElement(), false))));
                mounted.DrainForTest();

                // Act
                log.Setter<int>("PortalChild").Invoke(1);
                mounted.DrainForTest();

                // Assert
                Assert.That(mounted.Root.Reconciler!.Context.CurrentPortalPlaceholder.IsNone, Is.True);
            }

            // GREEN_ON_BASE(characterization): on the UI renderer's own fixture the base runs the row's effects first.
            // It stays on UI Toolkit.
            [Test]
            public void Given_APortalChildsRowReachedByAResumedSliceOfItsUpdate_When_ThatRowAndASiblingAfterThePortalUpdateTogether_Then_TheRowsEffectsRunFirst()
            {
                // Arrange — a transition of a component inside the Portal parks, and its resumed slices reach the rows it
                // left
                var log = new EventLog();
                var slicing = new Slicing();
                using var mounted = V.Mount(new VisualElement(),
                    log.Provide(V.Component(SlicedPortalHost, new SlicedProps(new VisualElement(), slicing))));
                mounted.DrainForTest();
                slicing.Version = 1;
                slicing.Fiber!.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
                slicing.Fiber.FlushStateWithTinyBudgetForTest();
                var parked = slicing.Fiber.HasPendingReconcileWorkForTest();
                log.Clear();
                slicing.Fiber.DrainTimeSlicedReconcileForTest();
                var survivedTheSlices = slicing.Fiber.IsMounted;
                mounted.DrainForTest();
                var renderedAfterTheSlices = log.ToString().Contains("render:Rows");
                log.Clear();
                var last = "R" + (SlicedRowCount - 1);

                // Act
                log.Setter<int>(last).Invoke(1);
                log.Setter<int>("After").Invoke(1);
                mounted.DrainForTest();

                // Assert — a pass that never parked reaches every row in its first slice, and a render of the component
                // after its slices reaches every row again, so neither says anything here
                var unmet = !parked ? "the transition's pass never parked"
                    : !survivedTheSlices ? "the component was unmounted while its slices resumed"
                    : renderedAfterTheSlices ? "the component rendered again after its slices"
                    : null;
                Assert.That(unmet ?? log.ToString(), Is.EqualTo(
                    $"ins-x:{last} ins:{last} lay-x:{last} ins-x:After ins:After lay-x:After lay:{last} lay:After"
                    + $" eff-x:{last} eff-x:After eff:{last} eff:After"));
            }

            // GREEN_ON_BASE(characterization): on the UI renderer's own fixture the base runs the component's effects first.
            // It stays on UI Toolkit.
            [Test]
            public void Given_APassThatRenderedAListsRowInAPortal_When_TheComponentAfterTheListAndASiblingAfterThePortalUpdate_Then_TheComponentsEffectsRunFirst()
            {
                // Arrange — the list holds its row once a range update has placed it, and the viewport height a geometry
                // pass would have left at that row, so the pass that renders the host renders the row too
                var log = new EventLog();
                var target = new VisualElement();
                using var mounted = V.Mount(new VisualElement(),
                    log.Provide(V.Component(ListThenChildInAPortalThenSibling, new ParentProps(target, false))));
                mounted.DrainForTest();
                var list = mounted.Root.Reconciler!.Context.VirtualListControllers[target.Q<ScrollView>()];
                list.UpdateVisibleRange(scrollY: 0f, viewportHeight: 50f);
                typeof(FiberVirtualListController)
                    .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .SetValue(list, 50f);
                mounted.DrainForTest();
                log.Clear();
                log.Setter<int>("Gen").Invoke(1);
                mounted.DrainForTest();
                var renderedTheRow = log.ToString().Contains("eff:R");
                log.Clear();

                // Act
                log.Setter<int>("PortalChild").Invoke(1);
                log.Setter<int>("After").Invoke(1);
                mounted.DrainForTest();

                // Assert — a pass that rendered no row of the list says nothing here, so that reading is a sentinel
                Assert.That(renderedTheRow ? log.ToString() : "the pass rendered no row of the list", Is.EqualTo(
                    "ins-x:Leaf ins:Leaf lay-x:Leaf ins-x:After ins:After lay-x:After lay:Leaf lay:After"
                    + " eff-x:Leaf eff-x:After eff:Leaf eff:After"));
            }
        }
    }
}
