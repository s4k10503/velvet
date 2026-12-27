using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the turns of a wave whose render was sliced, was owed by a settle, or mounted a Portal, a <c>z-*</c> element
    /// or a list row: each runs where React 19 runs it for the same tree, among the teardowns of the components the wave
    /// removes, and finds in the tree what React has placed and taken out by then.
    /// </summary>
    [TestFixture]
    internal sealed class TurnPlacementTests
    {
        private static readonly List<string> s_log = new();
        private static VisualElement s_target;
        private static VisualElement s_holder;
        private static TransitionStarter s_start;
        private static Action<string> s_add;
        private static StateUpdater<int> s_setTick;
        private static ComponentFiber s_flushed;

        [SetUp]
        public void SetUp()
        {
            s_log.Clear();
            s_target = new VisualElement();
            s_holder = null;
            s_start = default;
            s_add = null;
            s_setTick = default;
            s_flushed = null;
            FiberStrictMode.Enabled = false;
            AsyncActionsInFlightTestAccess.ResetForTest();
        }

        [TearDown]
        public void TearDown()
        {
            FiberStrictMode.Enabled = false;
            AsyncActionsInFlightTestAccess.ResetForTest();
        }

        private sealed record Dep(string Name, int Version);

        [Component]
        private static VNode Logged(Dep props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, new object[] { props.Version });
            return V.Div(name: props.Name);
        }

        private static readonly Func<VisualElement, Action> s_hold = element =>
        {
            s_holder = element;
            return null;
        };

        private static void Drain(EventLog log, Action write, MountedTree mounted)
        {
            log.Clear();
            write();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        #region A sliced render

        private sealed class Slicing
        {
            internal ComponentFiber Fiber;
            internal int Version;
            internal bool RemovesTheRow;
        }

        // The last row, or the component inside it, goes in the second version. Unwoven, so the write to the object is
        // rendered.
        [Component(Compiler = false)]
        private static VNode SlicedRows(Slicing slicing)
        {
            slicing.Fiber = FiberAmbientStack.Current;
            var keeps = slicing.Version == 0;
            var rows = new List<VNode>
            {
                V.Div(key: "row0", children: new VNode[] { V.Component(Logged, new Dep("U", slicing.Version), key: "u") }),
                V.Div(key: "row1"),
            };
            if (keeps || !slicing.RemovesTheRow)
            {
                rows.Add(V.Div(key: "row2", children: new VNode[]
                {
                    keeps ? V.Component(Logged, new Dep("D", 0), key: "d") : null,
                }));
            }
            return V.Fragment(rows.ToArray());
        }

        [TestCase(false, "parked ins-x:U ins:U lay-x:U ins-x:D lay-x:D lay:U")]
        [TestCase(true, "parked ins-x:D lay-x:D ins-x:U ins:U lay-x:U lay:U")]
        public void Given_ASlicedTransitionUpdatingAComponentAheadOfTheSliceThatRemovesAnother_When_ItCommits_Then_TheirTurnsRunInTreeOrder(
            bool removesTheRow, string expected)
        {
            // Arrange
            var log = new EventLog();
            var slicing = new Slicing { RemovesTheRow = removesTheRow };
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(SlicedRows, slicing)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            slicing.Version = 1;
            slicing.Fiber!.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            slicing.Fiber.FlushStateWithTinyBudgetForTest();
            log.Add(slicing.Fiber.HasPendingReconcileWorkForTest() ? "parked" : "never-parked");
            slicing.Fiber.DrainTimeSlicedReconcileForTest();
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(expected));
        }

        #endregion

        #region A render a settle owes

        [Component(Compiler = false)]
        private static VNode Starter()
        {
            var (_, start) = Hooks.UseTransition();
            s_start = start;
            return V.Label();
        }

        [Component(Compiler = false, Memoize = true)]
        private static VNode OptimisticHolder()
        {
            Hooks.UseLayoutEffect((Func<Action>)(() => () => s_log.Add("holder-x")));
            var (state, add) = Hooks.UseOptimistic<string, string>("base", (current, action) => current + "+" + action);
            s_add = add;
            return V.Label(text: state);
        }

        [Component(Compiler = false)]
        private static VNode Leaving()
        {
            Hooks.UseLayoutEffect((Func<Action>)(() => () => s_log.Add("deleted-x")), Array.Empty<object>());
            return V.Label();
        }

        private static VNode SetsTheTick(Func<int, VNode> render)
        {
            s_flushed = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return render(tick);
        }

        [Component(Compiler = false)]
        private static VNode RemovesOnTheTick()
            => SetsTheTick(tick => V.Div(children: new VNode[] { tick == 0 ? V.Component(Leaving, key: "d") : null }));

        [Component(Compiler = false)]
        private static VNode HolderAheadOfTheFlushed()
            => V.Div(children: new VNode[]
            {
                V.Component(Starter, key: "starter"),
                V.Component(OptimisticHolder, key: "holder"),
                V.Component(RemovesOnTheTick, key: "flushed"),
            });

        [Component(Compiler = false)]
        private static VNode FlushedAroundTheHolder()
            => SetsTheTick(tick => V.Div(children: new VNode[]
            {
                V.Component(Starter, key: "starter"),
                V.Component(OptimisticHolder, key: "holder"),
                V.Div(key: "after", children: new VNode[] { tick == 0 ? V.Component(Leaving, key: "d") : null }),
            }));

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AFlushRemovingAComponentWhoseSettleOwesOneAheadOfItARender_When_BothCommit_Then_TheEarlierComponentsCleanupRunsFirst(
            bool flushedAbove)
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(),
                flushedAbove ? V.Component(FlushedAroundTheHolder) : V.Component(HolderAheadOfTheFlushed));
            var flushed = s_flushed;
            s_start.Invoke(() =>
            {
                s_add.Invoke("sent");
                s_setTick.Invoke(1);
            });
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_log.Clear();

            // Act
            FiberWorkLoop.FlushState(flushed);

            // Assert
            Assert.That(string.Join(" ", s_log), Is.EqualTo("holder-x deleted-x"));
        }

        #endregion

        #region What a turn finds in the tree

        // Records the names of the holder's children as its layout cleanup runs.
        [Component]
        private static VNode CleansUpOverTheHolder(int version)
        {
            var log = EventLog.UseLog();
            Hooks.UseLayoutEffect((Func<Action>)(() => () => log.Add("lay-x:" + ChildrenOf(s_holder))), new object[] { version });
            return V.Div(name: "U");
        }

        private static string ChildrenOf(VisualElement element)
            => string.Join(",", element.Children().Select(child => child.name));

        [Component]
        private static VNode UpdatedAheadOfADeletedSibling()
        {
            var (version, _) = EventLog.UseState("Version", 0);
            return V.Div(refCallback: s_hold, children: new VNode[]
            {
                V.Component(CleansUpOverTheHolder, version, key: "u"),
                version == 0 ? V.Component(Logged, new Dep("D", 0), key: "d") : null,
            });
        }

        [Test]
        public void Given_AComponentUpdatedAheadOfADeletedSibling_When_ItsLayoutCleanupRuns_Then_TheSiblingsElementIsGone()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(UpdatedAheadOfADeletedSibling)));

            // Act
            Drain(log, () => log.Setter<int>("Version").Invoke(1), mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:D lay-x:D lay-x:U"));
        }

        // Records, as its insertion effect runs, the names of the children of what holds its element.
        [Component]
        private static VNode LooksAround(Dep props)
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect((Func<Action>)(() =>
            {
                log.Add("ins:" + props.Name + "[" + ChildrenOf(s_target) + "]");
                return null;
            }), Array.Empty<object>());
            return V.Div(name: props.Name);
        }

        private static VNode[] LookingOrNothing(bool shown)
            => shown
                ? new VNode[]
                {
                    V.Portal(s_target, children: new VNode[]
                    {
                        V.Component(LooksAround, new Dep("A", 0), key: "a"),
                        V.Component(LooksAround, new Dep("B", 0), key: "b"),
                    }, key: "portal"),
                    V.Div(key: "after"),
                }
                : new VNode[]
                {
                    null,
                    V.Div(key: "after", children: new VNode[] { V.Component(Logged, new Dep("D", 0), key: "d") }),
                };

        [Component]
        private static VNode OpensAPortalAheadOfADeletion()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(children: LookingOrNothing(shown));
        }

        [Test]
        public void Given_APortalMountingTwoComponentsAheadOfADeletion_When_OneDrainRendersThem_Then_EachFindsItselfPlacedLastAndTheDeletionFollows()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(OpensAPortalAheadOfADeletion)));

            // Act
            Drain(log, () => log.Setter<bool>("Shown").Invoke(true), mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:A[A] ins:B[A,B] ins-x:D lay-x:D"));
        }

        [Component]
        private static VNode NewElementAheadOfADeletion()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            var after = V.Div(key: "after", children: new VNode[] { shown ? null : V.Component(Logged, new Dep("D", 0), key: "d") });
            return V.Div(children: shown
                ? new VNode[] { V.Div(key: "new", children: new VNode[] { V.Component(Logged, new Dep("N", 0), key: "n") }), after }
                : new VNode[] { after });
        }

        [Test]
        public void Given_AnElementMountedAheadOfTheOneADeletionIsIn_When_OneDrainRendersThem_Then_TheMountedComponentsTurnComesFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(NewElementAheadOfADeletion)));

            // Act
            Drain(log, () => log.Setter<bool>("Shown").Invoke(true), mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:N ins-x:D lay-x:D lay:N"));
        }

        [Component]
        private static VNode PortalOfAnElementAheadOfALooker()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(children: new VNode[]
            {
                shown ? V.Portal(s_target, children: new VNode[] { V.Div(name: "E") }, key: "portal") : null,
                shown ? V.Component(LooksAround, new Dep("L", 0), key: "l") : null,
            });
        }

        // GREEN_ON_BASE(characterization): the base runs this effect at the layout commit, behind the Portal's mount.
        // Deleting the PortalEnd arm of ChildListWrites.ApplyOp reddens it: the effect then finds the target empty.
        [Test]
        public void Given_APortalOfAnElementMountedAheadOfAComponent_When_TheComponentsInsertionEffectRuns_Then_TheElementIsInTheTarget()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(PortalOfAnElementAheadOfALooker)));

            // Act
            Drain(log, () => log.Setter<bool>("Shown").Invoke(true), mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:L[E]"));
        }

        [Component]
        private static VNode NestedPortals()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            var (emptied, _) = EventLog.UseState("Emptied", false);
            return V.Div(children: new VNode[]
            {
                shown
                    ? V.Portal(s_target, children: new VNode[]
                    {
                        V.Component(LooksAround, new Dep("A", 0), key: "a"),
                        V.Div(name: "B", key: "b", children: new VNode[]
                        {
                            V.Portal(s_target, children: new VNode[]
                            {
                                emptied ? null : V.Component(LooksAround, new Dep("C", 0), key: "c"),
                            }),
                        }),
                    }, key: "portal")
                    : null,
            });
        }

        // GREEN_ON_BASE(characterization): the base places the outer Portal's rows ahead of the inner's. Having
        // ChildReconciler.ReadyToPlace finish no Portal queued ahead reddens it: the inner then keeps a range that starts
        // ahead of the outer's last row, which goes in its row's place.
        [Test]
        public void Given_APortalInsideAnotherOnOneTarget_When_TheInnersRowIsRemoved_Then_TheOutersRowsStay()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(NestedPortals)));
            Drain(log, () => log.Setter<bool>("Shown").Invoke(true), mounted);

            // Act
            Drain(log, () => log.Setter<bool>("Emptied").Invoke(true), mounted);

            // Assert
            Assert.That(ChildrenOf(s_target), Is.EqualTo("A,B"));
        }

        [Component]
        private static VNode Stacked()
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect((Func<Action>)(() =>
            {
                log.Add(s_holder.Q<VisualElement>("Z") != null ? "ins:Z:attached" : "ins:Z:none");
                return null;
            }), Array.Empty<object>());
            return V.Div(name: "Z", className: "z-10");
        }

        [Component]
        private static VNode MountsStackedAheadOfADeletion()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(refCallback: s_hold, children: new VNode[]
            {
                shown ? V.Component(Stacked, key: "z") : null,
                V.Div(key: "after", children: new VNode[] { shown ? null : V.Component(Logged, new Dep("D", 0), key: "d") }),
            });
        }

        [Test]
        public void Given_AStackedComponentMountedAheadOfADeletion_When_OneDrainRendersBoth_Then_ItFindsItselfPlacedAndTheDeletionFollows()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(MountsStackedAheadOfADeletion)));

            // Act
            Drain(log, () => log.Setter<bool>("Shown").Invoke(true), mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:Z:attached ins-x:D lay-x:D"));
        }

        [Component]
        private static VNode CountsRows(Dep props)
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect((Func<Action>)(() =>
            {
                log.Add("ins:" + props.Name + ":" + s_holder.Query<VisualElement>("row").ToList().Count);
                return null;
            }), Array.Empty<object>());
            return V.Div(name: "row");
        }

        [Component]
        private static VNode ListOfWhatItsStateHolds()
        {
            var (items, _) = EventLog.UseState("Items", new[] { "a" });
            return V.Div(refCallback: s_hold, children: new VNode[]
            {
                V.VirtualList(items, item => item, itemHeight: 10f,
                    renderer: item => V.Component(CountsRows, new Dep(item, 0), key: item), overscan: 0, key: "list"),
            });
        }

        [Test]
        public void Given_AListGivenTwoMoreRows_When_TheirInsertionEffectsRun_Then_EachFindsItselfPlacedAndNotTheNext()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(ListOfWhatItsStateHolds)));
            foreach (var list in mounted.Root.Reconciler.Context.VirtualListControllers.Values.ToArray())
            {
                // The height a geometry pass would have left, without which a render keeps to the rows the list holds.
                list.UpdateVisibleRange(scrollY: 0f, viewportHeight: 100f);
                typeof(FiberVirtualListController)
                    .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .SetValue(list, 100f);
            }

            // Act
            Drain(log, () => log.Setter<string[]>("Items").Invoke(new[] { "a", "b", "c" }), mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:b:2 ins:c:3"));
        }

        #endregion
    }
}
