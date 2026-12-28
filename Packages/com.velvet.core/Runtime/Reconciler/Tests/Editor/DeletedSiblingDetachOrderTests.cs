using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the order removed rows leave the panel in, read off their <c>DetachFromPanelEvent</c> callbacks: the
    /// deleted rows of one component first to last and ahead of those of a component inside it, and the rows of the
    /// Portals inside a deleted row, in tree order, ahead of that row. A recorded removal behind one that threw takes the
    /// row it recorded.
    /// </summary>
    /// <remarks>
    /// The rows sit on a real panel, which is what runs a detach callback.
    /// </remarks>
    [TestFixture]
    internal sealed class DeletedSiblingDetachOrderTests
    {
        private const double TinyBudgetMs = 0.001;

        private HeadlessEditorPanelHost _host = null!;
        private VisualElement _container = null!;
        private Reconciler _reconciler = null!;
        private readonly List<string> _left = new();

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            _container = new VisualElement();
            _host.Root.Add(_container);
            _reconciler = new Reconciler();
            _left.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            _reconciler.Dispose();
            _host.Dispose();
        }

        private static VNode[] Rows(bool keyed, params string[] names)
        {
            var rows = new VNode[names.Length];
            for (var i = 0; i < names.Length; i++) rows[i] = V.Div(name: names[i], key: keyed ? names[i] : null);
            return rows;
        }

        private void LogDetachOf(VisualElement root, params string[] names)
        {
            foreach (var name in names)
            {
                root.Q<VisualElement>(name).RegisterCallback<DetachFromPanelEvent>(_ => _left.Add(name));
            }
        }

        private string Left() => string.Join(" ", _left);

        private void ResumeUntilDone()
        {
            for (var slice = 0; slice < 100 && _reconciler.HasPendingWork; slice++)
            {
                _reconciler.ContinueReconcile(frameBudgetMs: TinyBudgetMs);
            }
        }

        [Component(Compiler = false)]
        private static VNode RowsWhileShown()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Div(name: "rows", children: new VNode?[]
            {
                shown ? V.Div(name: "a") : null,
                shown ? V.Div(name: "b") : null,
                shown ? V.Div(name: "c") : null,
            });
        }

        [Component]
        private static VNode ChildDroppingItsSecondRow(bool shown)
            => V.Fragment(V.Div(name: "c1"), shown ? V.Div(name: "c2") : null);

        [Component]
        private static VNode HoldsAChildAndARow()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Fragment(
                V.Component(ChildDroppingItsSecondRow, shown, key: "c"),
                shown ? V.Div(name: "x") : null);
        }

        [Test]
        public void Given_AComponentHoldingAnotherComponentAndARow_When_BothDropARowInOneRender_Then_TheOuterComponentsRowDetachesFirst()
        {
            // Arrange — the outer component's own row is x, the inner one's is c2, and one render drops both, so the
            // container's walk deletes at two turns.
            var log = new EventLog();
            using var mounted = V.Mount(_container, log.Provide(V.Component(HoldsAChildAndARow)));
            LogDetachOf(_container, "x", "c2");

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(Left(), Is.EqualTo("x c2"));
        }

        [Test]
        public void Given_ThreeRowsOfAnElementOnAPanel_When_ARenderLeavesEachOfTheirSlotsEmpty_Then_TheyDetachFirstToLast()
        {
            // Arrange — a slot the new side leaves empty sends the element's children to the general walk.
            var log = new EventLog();
            using var mounted = V.Mount(_container, log.Provide(V.Component(RowsWhileShown)));
            LogDetachOf(_container, "a", "b", "c");

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        [Component(Compiler = false)]
        private static VNode RelocatedRowsWhileShown()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Div(name: "rows", children: shown
                ? new VNode?[]
                {
                    V.Div(name: "a", className: "z-10", key: "a"),
                    V.Div(name: "b", key: "b"),
                    V.Div(name: "c", className: "order-first", key: "c"),
                    V.Div(name: "d", key: "d"),
                }
                : new VNode?[] { null });
        }

        [Test]
        public void Given_RowsAmongWhichTwoAreRelocated_When_ARenderDeletesThem_Then_TheyDetachInTreeOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(_container, log.Provide(V.Component(RelocatedRowsWhileShown)));
            LogDetachOf(_container, "a", "b", "c", "d");

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c d"));
        }

        [Test]
        public void Given_ThreeUnkeyedRowsBehindOneThatStays_When_AReconcileRemovesThem_Then_TheyDetachFirstToLast()
        {
            // Arrange — k is patched where it stands, so it stays on the panel.
            var before = Rows(keyed: false, "k", "a", "b", "c");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_container, "k", "a", "b", "c");

            // Act
            _reconciler.Reconcile(_container, before, Rows(keyed: false, "k"));

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        [Test]
        public void Given_ThreeKeyedRowsOnAPanel_When_AReconcileRemovesThemAll_Then_TheyDetachFirstToLast()
        {
            // Arrange — the linear scan matches nothing and the new side ends there, which leaves a tail removal.
            var before = Rows(keyed: true, "a", "b", "c");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_container, "a", "b", "c");

            // Act
            _reconciler.Reconcile(_container, before, Array.Empty<VNode>());

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        [Test]
        public void Given_ThreeKeyedRowsBetweenTwoThatStay_When_AReconcileRemovesThem_Then_TheyDetachFirstToLast()
        {
            // Arrange — x matches at the head and y at the tail, which leaves the middle to the suffix trim. Both are
            // patched where they stand, so they stay on the panel.
            var before = Rows(keyed: true, "x", "a", "b", "c", "y");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_container, "x", "a", "b", "c", "y");

            // Act
            _reconciler.Reconcile(_container, before, Rows(keyed: true, "x", "y"));

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        [Test]
        public void Given_ThreeKeyedRowsAheadOfOneThatStays_When_AReconcileRemovesThemBesideANewRow_Then_TheyDetachFirstToLast()
        {
            // Arrange — neither end matches, which leaves the rows to the map pass.
            var before = Rows(keyed: true, "a", "b", "c", "x");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_container, "a", "b", "c");

            // Act
            _reconciler.Reconcile(_container, before, Rows(keyed: true, "x", "z"));

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        [Test]
        public void Given_ThreeKeyedRowsOnAPanel_When_ATimeSlicedReconcileRemovesThemAll_Then_TheyDetachFirstToLast()
        {
            // Arrange — the time-sliced counterpart of the tail removal above.
            var before = Rows(keyed: true, "a", "b", "c");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_container, "a", "b", "c");

            // Act
            _reconciler.Reconcile(_container, before, Array.Empty<VNode>(), frameBudgetMs: TinyBudgetMs);
            ResumeUntilDone();

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        [Test]
        public void Given_ThreeKeyedRowsAheadOfOneThatStays_When_ATimeSlicedReconcileRemovesThemBesideANewRow_Then_TheyDetachFirstToLast()
        {
            // Arrange — the time-sliced counterpart of the map pass above.
            var before = Rows(keyed: true, "a", "b", "c", "x");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_container, "a", "b", "c");

            // Act
            _reconciler.Reconcile(_container, before, Rows(keyed: true, "x", "z"), frameBudgetMs: TinyBudgetMs);
            ResumeUntilDone();

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        private VisualElement AttachedTarget()
        {
            var target = new VisualElement();
            _host.Root.Add(target);
            return target;
        }

        private static VNode?[] PortalsAndRowsAlternating(VisualElement target) => new VNode?[]
        {
            V.Portal(target, children: Rows(keyed: false, "P1")),
            V.Div(name: "r1"),
            V.Portal(target, children: Rows(keyed: false, "P2")),
            V.Div(name: "r2"),
        };

        // GREEN_ON_BASE(characterization): the base already takes the Portals' rows first and the element whole.
        [Test]
        public void Given_ADeletedElementHoldingPortalsAndRowsAlternating_When_AReconcileLeavesItsSlotEmpty_Then_ThePortalsRowsDetachBeforeItsOwn()
        {
            // Arrange
            var target = AttachedTarget();
            var before = new VNode[] { V.Div(name: "holder", children: PortalsAndRowsAlternating(target)) };
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_host.Root, "P1", "r1", "P2", "r2");

            // Act
            _reconciler.Reconcile(_container, before, new VNode?[] { null });

            // Assert
            Assert.That(Left(), Is.EqualTo("P1 P2 r1 r2"));
        }

        [Test]
        public void Given_DeletedSiblingsAlternatingPortalsAndRows_When_AReconcileLeavesTheirSlotsEmpty_Then_TheyDetachInTreeOrder()
        {
            // Arrange
            var target = AttachedTarget();
            var before = PortalsAndRowsAlternating(target);
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_host.Root, "P1", "r1", "P2", "r2");

            // Act
            _reconciler.Reconcile(_container, before, new VNode?[] { null });

            // Assert
            Assert.That(Left(), Is.EqualTo("P1 r1 P2 r2"));
        }

        [Test]
        public void Given_ADeletedRelocatedElementHoldingAPortalAheadOfARowAndAPortal_When_AReconcileLeavesTheirSlotsEmpty_Then_TheyDetachInTreeOrder()
        {
            // Arrange
            var target = AttachedTarget();
            var before = new VNode[]
            {
                V.Div(className: "relative", children: new VNode?[]
                {
                    V.Div(className: "absolute z-10", children: new VNode?[] { V.Portal(target, children: Rows(keyed: false, "P1")) }),
                    V.Div(name: "r1"),
                    V.Portal(target, children: Rows(keyed: false, "P2")),
                }),
            };
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_host.Root, "P1", "r1", "P2");
            var relocated = _reconciler.Context.ZLayerPlaceholders.Count;

            // Act
            _reconciler.Reconcile(_container, before,
                new VNode[] { V.Div(className: "relative", children: new VNode?[] { null, null, null }) });

            // Assert — an element that kept its declared slot reads as text the expected order does not spell
            Assert.That(relocated == 1 ? Left() : "unrelocated", Is.EqualTo("P1 r1 P2"));
        }

        [Test]
        public void Given_APortalInsideARowOfADeletedPortal_When_AReconcileLeavesTheOutersSlotEmpty_Then_TheInnersRowDetachesBeforeTheRowHoldingIt()
        {
            // Arrange
            var outer = AttachedTarget();
            var inner = AttachedTarget();
            var before = new VNode[]
            {
                V.Portal(outer, children: new VNode[]
                {
                    V.Div(name: "holding", children: new VNode?[] { V.Portal(inner, children: Rows(keyed: false, "held")) }),
                }),
            };
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_host.Root, "holding", "held");

            // Act
            _reconciler.Reconcile(_container, before, new VNode?[] { null });

            // Assert
            Assert.That(Left(), Is.EqualTo("held holding"));
        }

        // GREEN_ON_BASE(characterization): the base takes the outer Portal's rows first, which is tree order here.
        [Test]
        public void Given_APortalBehindARowOfADeletedPortal_When_AReconcileLeavesTheOutersSlotEmpty_Then_TheRowDetachesBeforeTheInnersRow()
        {
            // Arrange
            var outer = AttachedTarget();
            var inner = AttachedTarget();
            var before = new VNode[]
            {
                V.Portal(outer, children: new VNode[]
                {
                    V.Div(name: "div"),
                    V.Portal(inner, children: Rows(keyed: false, "span")),
                }),
            };
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_host.Root, "div", "span");

            // Act
            _reconciler.Reconcile(_container, before, new VNode?[] { null });

            // Assert
            Assert.That(Left(), Is.EqualTo("div span"));
        }

        // GREEN_ON_BASE(characterization): the base removes every detached Portal's rows, whatever became of the removed row.
        [Test]
        public void Given_ARemovedRowRegisteredForNoCleanup_When_ItsDeletionIsQueuedAndApplied_Then_ThePortalInItLeavesItsTargetEmpty()
        {
            // Arrange
            var target = AttachedTarget();
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), Holder(target, "a"));
            var mounted = target.childCount;
            var ctx = _reconciler.Context;
            var deletion = DeletionCommit.Begin(ctx, new FiberElementCleaner(ctx), _container, slotStart: 0, occupants: null);
            deletion.AddRemovedRow(0, _container[0], owner: null);
            var pass = new ReconcilePass();
            ChildListWrites.BeginRecording(pass);
            deletion.BuildPlan(new List<ComponentFiber>(), new HashSet<ComponentFiber>(), oldLength: 1);
            deletion.Settle(deferred: true);

            // Act
            deletion.Queue();
            ChildListWrites.EndRecording(pass);
            deletion.Complete();

            // Assert — a Portal that mounted no row reads as a count the expected one is not
            Assert.That(mounted == 1 ? target.childCount : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_ThreeRowsOfAVirtualList_When_ARangeChangeTakesThemOutOfView_Then_TheyDetachFirstToLast()
        {
            // Arrange — the first range covers a, b and c, three rows of ten in a viewport three rows tall.
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            _container.Add(scrollView);
            var node = V.VirtualList(
                items: new[] { "a", "b", "c", "d", "e", "f", "g", "h", "i", "j" },
                keySelector: item => item,
                itemHeight: 10f,
                renderer: item => V.Div(name: item),
                overscan: 0);
            using var controller = new FiberVirtualListController(scrollView, node, _reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 30f);
            LogDetachOf(scrollView, "a", "b", "c");

            // Act
            controller.UpdateVisibleRange(scrollY: 30f, viewportHeight: 30f);

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        [Test]
        public void Given_ThreeKeyedRowsShortOfTheirClaimedBaseline_When_AReconcileRebuildsTheRange_Then_TheyDetachFirstToLast()
        {
            // Arrange — three rows are live, but the baseline the next reconcile claims counts four, so the live
            // range is short of it and the keyed diff rebuilds the range instead of running.
            var before = Rows(keyed: true, "a", "b", "c");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_container, "a", "b", "c");

            // Act
            _reconciler.Reconcile(_container, Rows(keyed: true, "a", "b", "c", "d"), Rows(keyed: true, "z"));

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        [Test]
        public void Given_ThreeRowsOnAPanel_When_TheirRangeIsTakenBack_Then_TheyDetachFirstToLast()
        {
            // Arrange — a Portal's patch that unwinds takes back the rows it inserted through this host call, over
            // exactly the range it inserted.
            var before = Rows(keyed: false, "a", "b", "c");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_container, "a", "b", "c");

            // Act
            ((IReconcilerHost)_reconciler).RemoveRows(_container, slotStart: 0, count: 3);

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        [Test]
        public void Given_ThreeRowsOnAPanel_When_TheirContainerIsClearedWhileAPassRecords_Then_TheyDetachFirstToLast()
        {
            // Arrange — a queue write the pass records into the container makes the pass hold it, so a clear of the
            // container is recorded behind that write and applies where the pass ends.
            var before = Rows(keyed: false, "a", "b", "c");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_container, "a", "b", "c");
            var pass = new ReconcilePass();
            ChildListWrites.BeginRecording(pass);
            using (ChildListWrites.QueueWrite()) ChildListWrites.Insert(_container, 3, new VisualElement());

            // Act
            ChildListWrites.Clear(_container);
            ChildListWrites.EndRecording(pass);

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        private sealed class RemovalThrowState
        {
            public bool Armed = true;
        }

        // The panel's hierarchy announcement passes its change as an internal enum, which a delegate binds only
        // to a method taking that same type, so the thrower is closed over it, as RelationalTreeWatch's is.
        private sealed class RemovalThrower<TChange> where TChange : struct
        {
            private readonly RemovalThrowState _state;
            private readonly TChange _removed;

            public RemovalThrower(RemovalThrowState state)
            {
                _state = state;
                _removed = (TChange)EngineMember.HierarchyRemovedFromParent.ResolveField()!.GetValue(null);
            }

            public Delegate Bind(Type handlerType)
            {
                Action<VisualElement, TChange, IReadOnlyList<VisualElement>?> on = On;
                return Delegate.CreateDelegate(handlerType, this, on.Method);
            }

            private void On(VisualElement element, TChange change, IReadOnlyList<VisualElement>? additionalContext)
            {
                if (_state.Armed && element.name == "a" && EqualityComparer<TChange>.Default.Equals(change, _removed))
                {
                    _state.Armed = false;
                    throw new InvalidOperationException("The take of the first recorded removal throws.");
                }
            }
        }

        private RemovalThrowState ThrowOnFirstRemovalsAnnouncement()
        {
            var state = new RemovalThrowState();
            var add = EngineMember.PanelHierarchyChangedAdd.ResolveMethod()!;
            var handlerType = add.GetParameters()[0].ParameterType;
            var changeType = handlerType.GetMethod(nameof(Action.Invoke))!.GetParameters()[1].ParameterType;
            var thrower = Activator.CreateInstance(typeof(RemovalThrower<>).MakeGenericType(changeType!), state);
            var bound = (Delegate)thrower.GetType().GetMethod(nameof(RemovalThrower<int>.Bind))!
                .Invoke(thrower, new object[] { handlerType });
            add.Invoke(_container.panel, new object[] { bound });
            return state;
        }

        [Test]
        public void Given_FourRowsAndTwoRemovalsAPassRecords_When_TheFirstRemovalsTakeThrowsBeforeItsRowLeaves_Then_TheSecondRemovalTakesItsOwnRow()
        {
            // Arrange — a queue write the pass records into the container makes the pass hold it, so the removals
            // of a and of c are recorded behind that write at the indices the model holds them at when each is
            // recorded: a at 0, then c at 1, a having already left the model. A panel hierarchy listener throws
            // on the announcement of a's removal, which the panel sends before a leaves the live list.
            var before = Rows(keyed: false, "a", "b", "c", "d");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(_container, "a", "b", "c", "d");
            var state = ThrowOnFirstRemovalsAnnouncement();
            var pass = new ReconcilePass();
            ChildListWrites.BeginRecording(pass);
            using (ChildListWrites.QueueWrite()) ChildListWrites.Insert(_container, 4, new VisualElement());
            ChildListWrites.RemoveAt(_container, 0);
            ChildListWrites.RemoveAt(_container, 1);

            // Act
            try { ChildListWrites.EndRecording(pass); }
            catch (InvalidOperationException) { }
            state.Armed = false;

            // Assert
            Assert.That(Left(), Is.EqualTo("c"));
        }

        [Test]
        public void Given_ARowHoldingAPortalOfThreeRows_When_AReconcileLeavesItsSlotEmpty_Then_ThePortalsRowsDetachFirstToLast()
        {
            // Arrange — the empty slot sends the row to the general walk, which defers its deletion to where the pass
            // applies its writes (DeletionCommit.Settle).
            var target = new VisualElement();
            _host.Root.Add(target);
            var before = new VNode[]
            {
                V.Div(name: "holder", children: new VNode?[]
                {
                    V.Portal(target, children: Rows(keyed: false, "a", "b", "c")),
                }),
            };
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(target, "a", "b", "c");

            // Act
            _reconciler.Reconcile(_container, before, new VNode?[] { null });

            // Assert
            Assert.That(Left(), Is.EqualTo("a b c"));
        }

        private static VNode[] Holder(VisualElement target, params string[] portals)
        {
            var children = new VNode?[portals.Length];
            for (var i = 0; i < portals.Length; i++)
            {
                children[i] = V.Portal(target, children: Rows(keyed: false, portals[i]), key: portals[i]);
            }
            return new VNode[] { V.Div(name: "holder", children: children) };
        }

        [Test]
        public void Given_ARowHoldingTwoPortalsTheLaterOfWhichMountedFirst_When_AReconcileLeavesItsSlotEmpty_Then_TheirRowsDetachInTreeOrder()
        {
            // Arrange — the Portal written first mounts after the other, so its rows follow the other's in the target.
            var target = new VisualElement();
            _host.Root.Add(target);
            var later = Holder(target, "b");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), later);
            var both = Holder(target, "a", "b");
            _reconciler.Reconcile(_container, later, both);
            LogDetachOf(target, "a", "b");

            // Act
            _reconciler.Reconcile(_container, both, new VNode?[] { null });

            // Assert
            Assert.That(Left(), Is.EqualTo("a b"));
        }

        [Test]
        public void Given_TwoPortalsMountedInTreeOrderWhereTwoOthersWereUnmounted_When_AReconcileLeavesTheirRowsSlotEmpty_Then_TheirRowsDetachInTreeOrder()
        {
            // Arrange — the first pair's records are let go and the second pair's take their places.
            var target = new VisualElement();
            _host.Root.Add(target);
            var first = Holder(target, "x", "y");
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), first);
            _reconciler.Reconcile(_container, first, new VNode?[] { null });
            var second = Holder(target, "a", "b");
            _reconciler.Reconcile(_container, new VNode?[] { null }, second);
            LogDetachOf(target, "a", "b");

            // Act
            _reconciler.Reconcile(_container, second, new VNode?[] { null });

            // Assert
            Assert.That(Left(), Is.EqualTo("a b"));
        }

        // GREEN_ON_BASE(characterization): the base takes the Portals in the order their records were made, tree order here.
        // The z-index or flex order sorts the element holding one Portal away from its slot in the holder's own list.
        // A flex order moves the element only under a flex or grid holder.
        [TestCase("relative", "absolute z-10", true, "a b")]
        [TestCase("relative", "absolute -z-10", false, "b a")]
        [TestCase("relative flex", "order-last", true, "a b")]
        public void Given_ARowHoldingAPortalInsideARelocatedElementBesideAnotherPortal_When_AReconcileLeavesItsSlotEmpty_Then_TheirRowsDetachInTreeOrder(
            string holder, string relocated, bool relocatedFirst, string expected)
        {
            // Arrange — the Portal inside the relocated element holds the row named a, the one beside it the row named b.
            var target = new VisualElement();
            _host.Root.Add(target);
            var inside = V.Div(name: "relocated", className: relocated, children: new VNode?[]
            {
                V.Portal(target, children: Rows(keyed: false, "a"), key: "inside"),
            });
            var beside = V.Portal(target, children: Rows(keyed: false, "b"), key: "beside");
            var before = new VNode[]
            {
                V.Div(name: "holder", className: holder,
                    children: relocatedFirst ? new VNode?[] { inside, beside } : new VNode?[] { beside, inside }),
            };
            _reconciler.Reconcile(_container, Array.Empty<VNode>(), before);
            LogDetachOf(target, "a", "b");
            var sorted = HolderListOutOfTreeOrder(relocatedFirst);

            // Act
            _reconciler.Reconcile(_container, before, new VNode?[] { null });

            // Assert — a holder whose own list kept tree order reads as text no expected order spells
            Assert.That(sorted ? Left() : "unsorted", Is.EqualTo(expected));
        }

        // Whether the holder's own child list puts the relocated element on the other side of the Portal beside it from
        // where the tree declares it.
        private bool HolderListOutOfTreeOrder(bool relocatedFirst)
        {
            var holder = _container.Q<VisualElement>("holder");
            var relocated = holder.hierarchy.IndexOf(_container.Q<VisualElement>("relocated"));
            var beside = -1;
            for (var i = 0; i < holder.hierarchy.childCount; i++)
            {
                if (_reconciler.Context.PortalState.ContainsKey(holder.hierarchy[i])) beside = i;
            }
            return beside >= 0 && (relocatedFirst ? relocated > beside : relocated < beside);
        }
    }
}
