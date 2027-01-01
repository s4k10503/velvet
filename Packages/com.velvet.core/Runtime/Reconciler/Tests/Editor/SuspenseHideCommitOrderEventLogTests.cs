using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the commit sequence of a revealed <c>V.Suspense</c> that suspends again as one <see cref="EventLog"/>
    /// string: React 19's <c>disappearLayoutEffects</c> walks the hidden tree in pre-order, running a component's
    /// layout cleanups as it reaches the component and detaching an element's ref as it reaches the element. A
    /// Suspense removed while it hides that tree runs the tree's insertion cleanups ahead of its fallback's, and none
    /// of the layout cleanups the hide ran, as react-reconciler's deletion walk (<c>commitDeletionEffectsOnFiber</c>)
    /// does from 19.2, which turned <c>enableHiddenSubtreeInsertionEffectCleanup</c> on. 19.1's default flags leave
    /// it off, and its walk skips those insertion cleanups.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class SuspenseHideCommitOrderEventLogTests
    {
        private readonly EventLogRenderer _renderer;

        public SuspenseHideCommitOrderEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        private enum Shape
        {
            Nested,
            PortalInside,
            EmptyLast,
            EmptyMountedFirst,
            Relocated,
            RelocatedFirst,
            PortalChildEmpty,
            PortalChildRelocated,
            PortalIntoOwnElement,
            PortalIntoOwnElementRelocated,
            PortalIntoOwnElementAfterEmpty,
            TopLevelPortalEmpty,
            PortalInPortalRow,
            PortalToMissingTarget,
            PortalChildRenderedAlone,
            PortalChildFellBack,
            PortalRangeBehindThrowingHide,
            SwappedRootPortalBehindThrowingHide,
            GrownPortalBehindThrowingHide,
            SwappedRootPortal,
            RelocatedRootPortal,
            PortalBehindARowInserted,
        }

        private sealed record Named(string Name, string? ClassName = null);

        private sealed class Holder
        {
            internal object? Element;
        }

        private sealed record HostProps(Shape Shape, object Target, object Second, Holder Own);

        [Component]
        private static VNode Probed(Named props)
        {
            EventLog.UseEffects(props.Name, Array.Empty<object>());
            return V.Div(className: props.ClassName, refCallback: EventLog.UseRefCallback<object>(props.Name));
        }

        [Component]
        private static VNode Empty(Named props)
        {
            EventLog.UseEffects(props.Name, Array.Empty<object>());
            return V.Fragment(Array.Empty<VNode>());
        }

        [Component]
        private static VNode Outer()
        {
            EventLog.UseEffects("O", Array.Empty<object>());
            var refO = EventLog.UseRefCallback<object>("O");
            var refO2 = EventLog.UseRefCallback<object>("O2");
            return V.Div(refCallback: refO, children: new VNode[]
            {
                V.Component(Probed, new Named("I"), key: "i"),
                V.Div(refCallback: refO2, key: "o2"),
            });
        }

        [Component]
        private static VNode PortalOuter(HostProps props)
        {
            EventLog.UseEffects("O", Array.Empty<object>());
            var refO = EventLog.UseRefCallback<object>("O");
            var refO2 = EventLog.UseRefCallback<object>("O2");
            var refPZ = EventLog.UseRefCallback<object>("PZ");
            VNode portalChild = props.Shape switch
            {
                Shape.PortalChildEmpty => V.Component(Empty, new Named("PC"), key: "pc"),
                Shape.PortalChildRelocated => V.Div(className: "absolute z-10", refCallback: refPZ, key: "pz"),
                Shape.PortalInPortalRow => V.Component(InnerPortal, props, key: "inner"),
                _ => V.Component(Probed, new Named("PC"), key: "pc"),
            };
            return V.Div(refCallback: refO, children: new VNode[]
            {
                RenderedNode.Portal(props.Target, new VNode[] { portalChild }, key: "portal"),
                V.Div(refCallback: refO2, key: "o2"),
            });
        }

        [Component(Memoize = true)]
        private static VNode MemoizedPortalOuter(HostProps props)
        {
            var refO = EventLog.UseRefCallback<object>("O");
            var refO2 = EventLog.UseRefCallback<object>("O2");
            return V.Div(refCallback: refO, children: new VNode[]
            {
                RenderedNode.Portal(props.Target, new VNode[] { V.Component(SelfUpdating, key: "c1") }, key: "portal"),
                V.Div(refCallback: refO2, key: "o2"),
            });
        }

        [Component(Memoize = true)]
        private static VNode MemoizedBoundaryPortalOuter(HostProps props)
        {
            var refO = EventLog.UseRefCallback<object>("O");
            var refO2 = EventLog.UseRefCallback<object>("O2");
            return V.Div(refCallback: refO, children: new VNode[]
            {
                RenderedNode.Portal(props.Target, new VNode[] { V.Component(FallingBack, key: "boundary") }, key: "portal"),
                V.Div(refCallback: refO2, key: "o2"),
            });
        }

        [Component(IsErrorBoundary = true)]
        private static VNode FallingBack()
        {
            var (broken, _) = EventLog.UseState("Broken", 0);
            var refD = EventLog.UseRefCallback<object>("D");
            Hooks.UseFallback(_ => V.Fragment(
                V.Component(Empty, new Named("E"), key: "e"), V.Div(refCallback: refD, key: "d")));
            return V.Component(ThrowsWhenBroken, broken, key: "breaking");
        }

        [Component]
        private static VNode ThrowsWhenBroken(int broken)
            => broken == 1 ? throw new InvalidOperationException("thrown by the probe") : V.Div();

        [Component]
        private static VNode SelfUpdating()
        {
            EventLog.UseState("C1", 0);
            EventLog.UseEffects("C1", Array.Empty<object>());
            var refD = EventLog.UseRefCallback<object>("D");
            return V.Fragment(V.Component(Empty, new Named("E"), key: "e"), V.Div(refCallback: refD, key: "d"));
        }

        [Component]
        private static VNode InnerPortal(HostProps props)
            => RenderedNode.Portal(props.Second, new VNode[] { V.Component(Probed, new Named("PC"), key: "pc") });

        [Component]
        private static VNode PortalIntoOwnOuter(HostProps props)
        {
            var (show, _) = EventLog.UseState("Show", false);
            EventLog.UseEffects("O", Array.Empty<object>());
            var refO = EventLog.UseRefCallback<object>("O");
            var refPZ = EventLog.UseRefCallback<object>("PZ");
            var keepTarget = Hooks.UseCallback<Func<object, Action>>(element =>
            {
                props.Own.Element = element;
                return null;
            }, Array.Empty<object>());
            VNode portalChild = props.Shape == Shape.PortalIntoOwnElementRelocated
                ? V.Div(className: "absolute z-10", refCallback: refPZ, key: "pz")
                : V.Component(Probed, new Named("PC"), key: "pc");
            var targetChildren = props.Shape == Shape.PortalIntoOwnElementAfterEmpty
                ? new VNode[] { V.Component(Empty, new Named("TN"), key: "tn") }
                : Array.Empty<VNode>();
            return V.Div(refCallback: refO, children: new VNode[]
            {
                V.Div(refCallback: keepTarget, key: "target", children: targetChildren),
                V.Component(Probed, new Named("B"), key: "b"),
                show ? RenderedNode.Portal(props.Own.Element!, new VNode[] { portalChild }, key: "portal") : null,
            });
        }

        [Component]
        private static VNode ThrowingEmpty()
        {
            Hooks.UseLayoutEffect(() => () => throw new InvalidOperationException("hide cleanup"),
                Array.Empty<object>());
            return V.Fragment(Array.Empty<VNode>());
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ThrowingCleanupBoundary()
        {
            var refS = EventLog.UseRefCallback<object>("S");
            Hooks.UseFallback(_ => V.Div(refCallback: refS, key: "s"));
            return V.Component(ThrowingEmpty, key: "thrower");
        }

        [Component]
        private static VNode CoveredPortalOuter(HostProps props)
        {
            var (show, _) = EventLog.UseState("Show", false);
            EventLog.UseEffects("O", Array.Empty<object>());
            var refO = EventLog.UseRefCallback<object>("O");
            var refA = EventLog.UseRefCallback<object>("a");
            var refB = EventLog.UseRefCallback<object>("b");
            var keepTarget = Hooks.UseCallback<Func<object, Action>>(element =>
            {
                props.Own.Element = element;
                return null;
            }, Array.Empty<object>());
            return V.Div(refCallback: refO, children: new VNode[]
            {
                V.Div(refCallback: keepTarget, key: "target", children: new VNode[]
                {
                    V.Component(ThrowingCleanupBoundary, key: "boundary"),
                }),
                show
                    ? RenderedNode.Portal(props.Own.Element!, new VNode[]
                    {
                        props.Shape is Shape.SwappedRootPortalBehindThrowingHide or Shape.GrownPortalBehindThrowingHide
                            ? V.Component(ChangingRoot, props.Shape, key: "kid")
                            : V.Component(Probed, new Named("Kid"), key: "kid"),
                        V.Div(refCallback: refA, key: "a"),
                        V.Div(refCallback: refB, key: "b"),
                    }, key: "portal")
                    : null,
            });
        }

        // On its own render, takes the z class that relocates its element, adds a row behind it, or replaces it.
        [Component]
        private static VNode ChangingRoot(Shape shape)
        {
            var (changed, _) = EventLog.UseState("Changed", false);
            EventLog.UseEffects("Kid", Array.Empty<object>());
            var refKid = EventLog.UseRefCallback<object>("Kid");
            if (shape == Shape.RelocatedRootPortal) return V.Div(className: changed ? "absolute z-10" : null, refCallback: refKid);
            if (shape == Shape.GrownPortalBehindThrowingHide)
            {
                return V.Fragment(V.Div(refCallback: refKid, key: "kid"), changed ? V.Div(key: "added") : null);
            }
            return changed ? V.Div(refCallback: refKid) : V.Label(refCallback: refKid);
        }

        // Bails where its props are equal, so the render that hides it does not patch the Portal, which would record the
        // range again.
        [Component(Memoize = true)]
        private static VNode MemoizedCoveredPortalOuter(HostProps props) => V.Component(CoveredPortalOuter, props, key: "covered");

        [Component(Memoize = true)]
        private static VNode MemoizedChangingPortal(HostProps props)
            => RenderedNode.Portal(props.Target, new VNode[]
            {
                V.Component(ChangingRoot, props.Shape, key: "kid"),
                V.Div(refCallback: EventLog.UseRefCallback<object>("a"), key: "a"),
            }, key: "portal");

        [Component]
        private static VNode VisiblePortal(object target)
        {
            var (show, _) = EventLog.UseState("ShowVisible", false);
            var refV = EventLog.UseRefCallback<object>("V");
            return V.Fragment(show ? RenderedNode.Portal(target, new VNode[] { V.Label(refCallback: refV, key: "v") }, key: "visible") : null);
        }

        [Component]
        private static VNode TrailingOuter()
        {
            EventLog.UseEffects("O", Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>("O"), children: new VNode[]
            {
                V.Component(Probed, new Named("I"), key: "i"),
                V.Component(Empty, new Named("N"), key: "n"),
            });
        }

        [Component]
        private static VNode LeadingOuter()
        {
            var (lead, _) = EventLog.UseState("Lead", false);
            EventLog.UseEffects("O", Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>("O"), children: new VNode[]
            {
                lead ? V.Component(Empty, new Named("N"), key: "n") : null,
                V.Component(Probed, new Named("I"), key: "i"),
            });
        }

        [Component]
        private static VNode RelocatingOuter()
        {
            EventLog.UseEffects("O", Array.Empty<object>());
            var refO = EventLog.UseRefCallback<object>("O");
            var refZ = EventLog.UseRefCallback<object>("Z");
            // The positioned parent is kept apart from O's element: the case is about Z's slot, and the case whose
            // first element is relocated owns what becomes of a component starting there.
            return V.Div(refCallback: refO, children: new VNode[]
            {
                V.Div(className: "relative", children: new VNode[]
                {
                    V.Component(Probed, new Named("A"), key: "a"),
                    V.Div(className: "absolute -z-10", refCallback: refZ, key: "z"),
                    V.Component(Probed, new Named("B"), key: "b"),
                }),
            });
        }

        // Pending for good once blocked, so the boundary keeps its fallback for the rest of the case.
        [Component]
        private static VNode Reader(int blocked)
        {
            var value = Hooks.Use(
                () => blocked > 0 ? new VelvetTaskCompletionSource<int>().Task : VelvetTask.FromResult(0), blocked);
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode InsertsAheadAsItIsHidden(object target)
        {
            var log = EventLog.UseLog();
            Hooks.UseLayoutEffect((Func<Action>)(() => () =>
            {
                log.Add("lay-x:J");
                RenderedNode.InsertForeignRowFirst(target);
            }), Array.Empty<object>());
            return V.Div();
        }

        [Component]
        private static VNode ProbedThenTwoRefs()
        {
            var refA = EventLog.UseRefCallback<object>("a");
            var refB = EventLog.UseRefCallback<object>("b");
            return V.Fragment(
                V.Component(Probed, new Named("Kid"), key: "kid"),
                V.Div(refCallback: refA, key: "a"),
                V.Div(refCallback: refB, key: "b"));
        }

        [Component]
        private static VNode SuspenseHost(HostProps props)
        {
            var (blocked, _) = EventLog.UseState("Block", 0);
            var reader = V.Component(Reader, blocked, key: "reader");
            return V.Suspense(
                fallback: V.Component(Probed, new Named("F"), key: "f"),
                children: props.Shape switch
                {
                    Shape.Nested => new VNode[] { V.Component(Outer, key: "outer"), reader },
                    Shape.EmptyLast => new VNode[]
                    {
                        V.Component(TrailingOuter, key: "outer"), V.Component(Probed, new Named("Z"), key: "z"), reader,
                    },
                    Shape.EmptyMountedFirst => new VNode[] { V.Component(LeadingOuter, key: "outer"), reader },
                    Shape.PortalBehindARowInserted => new VNode[]
                    {
                        RenderedNode.Portal(props.Target, new VNode[] { V.Component(InsertsAheadAsItIsHidden, props.Target, key: "j") }, key: "ahead"),
                        RenderedNode.Portal(props.Target, new VNode[] { V.Component(ProbedThenTwoRefs, key: "rows") }, key: "behind"),
                        reader,
                    },
                    Shape.Relocated => new VNode[] { V.Component(RelocatingOuter, key: "outer"), reader },
                    Shape.RelocatedFirst => new VNode[]
                    {
                        V.Component(Probed, new Named("G", "absolute z-10"), key: "outer"), reader,
                    },
                    Shape.PortalIntoOwnElement or Shape.PortalIntoOwnElementRelocated or Shape.PortalIntoOwnElementAfterEmpty
                        => new VNode[] { V.Component(PortalIntoOwnOuter, props, key: "outer"), reader },
                    Shape.PortalRangeBehindThrowingHide
                        => new VNode[] { V.Component(CoveredPortalOuter, props, key: "outer"), reader },
                    Shape.SwappedRootPortalBehindThrowingHide or Shape.GrownPortalBehindThrowingHide => new VNode[]
                    {
                        V.Div(children: new VNode[] { V.Component(MemoizedCoveredPortalOuter, props, key: "outer") }), reader,
                    },
                    Shape.SwappedRootPortal or Shape.RelocatedRootPortal => new VNode[]
                    {
                        V.Div(children: new VNode[] { V.Component(MemoizedChangingPortal, props, key: "outer") }), reader,
                    },
                    Shape.PortalChildFellBack => new VNode[]
                    {
                        V.Div(children: new VNode[] { V.Component(MemoizedBoundaryPortalOuter, props, key: "outer") }), reader,
                    },
                    Shape.PortalChildRenderedAlone => new VNode[]
                    {
                        V.Div(children: new VNode[] { V.Component(MemoizedPortalOuter, props, key: "outer") }), reader,
                    },
                    Shape.PortalToMissingTarget => new VNode[]
                    {
                        V.Div(children: new VNode[]
                        {
                            V.Portal("suspense-hide-missing-target", new VNode[] { V.Component(Probed, new Named("PC"), key: "pc") }),
                        }),
                        reader,
                    },
                    Shape.TopLevelPortalEmpty => new VNode[]
                    {
                        RenderedNode.Portal(props.Target, new VNode[] { V.Component(Empty, new Named("PC"), key: "pc") }, key: "portal"),
                        V.Component(Probed, new Named("B"), key: "b"),
                        reader,
                    },
                    _ => new VNode[] { V.Component(PortalOuter, props, key: "outer"), reader },
                });
        }

        private MountedEventLogTree MountShown(EventLog log, Shape shape)
        {
            var props = new HostProps(shape, _renderer.CreatePortalTarget(), _renderer.CreatePortalTarget(), new Holder());
            var mounted = _renderer.Mount(log.Provide(V.Component(SuspenseHost, props)),
                new MountOptions { OnCaughtError = (_, _) => { } });
            mounted.DrainForTest();
            return mounted;
        }

        private MountedEventLogTree MountShownWithItsPortal(EventLog log, Shape shape)
        {
            var mounted = MountShown(log, shape);
            log.Setter<bool>("Show").Invoke(true);
            mounted.DrainForTest();
            return mounted;
        }

        [Component]
        private static VNode InsertionAndLayoutProbe(Named props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Div();
        }

        // A Suspense its parent can remove, whose primary and fallback each hold a component with an insertion and a
        // layout effect.
        [Component]
        private static VNode RemovableSuspense()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            var (blocked, _) = EventLog.UseState("Block", 0);
            return V.Fragment(shown
                ? V.Suspense(
                    fallback: V.Component(InsertionAndLayoutProbe, new Named("F"), key: "f"),
                    children: new VNode[]
                    {
                        V.Component(InsertionAndLayoutProbe, new Named("H"), key: "h"),
                        V.Component(Reader, blocked, key: "reader"),
                    })
                : null);
        }

        private static void Suspend(EventLog log, MountedEventLogTree mounted)
        {
            log.Clear();
            log.Setter<int>("Block").Invoke(1);
            mounted.DrainForTest();
        }

        [Test]
        public void Given_ARevealedPrimaryWithNestedComponentsAndRefs_When_ItSuspendsAgain_Then_LayoutCleanupsAndRefDetachesInterleaveInPreOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.Nested);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "lay-x:O ref-x:O lay-x:I ref-x:I ref-x:O2 ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_ARevealedPrimaryWithAPortalInsideAnElement_When_ItSuspendsAgain_Then_ThePortalsChildIsTakenDownWhereThePortalSits()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.PortalInside);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "lay-x:O ref-x:O lay-x:PC ref-x:PC ref-x:O2 ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_AComponentRenderingNothingLastInAnElementWithASiblingAfterTheElement_When_ItSuspendsAgain_Then_ItsCleanupRunsBeforeTheSiblings()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.EmptyLast);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "lay-x:O ref-x:O lay-x:I ref-x:I lay-x:N lay-x:Z ref-x:Z ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_AComponentRenderingNothingMountedInFrontOfAnEarlierOne_When_ItSuspendsAgain_Then_ItsCleanupRunsFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.EmptyMountedFirst);
            log.Setter<bool>("Lead").Invoke(true);
            mounted.DrainForTest();

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "lay-x:O ref-x:O lay-x:N lay-x:I ref-x:I ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_ARevealedPrimaryWithAnElementItsZClassPaintsBehindItsSiblings_When_ItSuspendsAgain_Then_ItsRefDetachesAtTheSlotItWasDeclaredAt()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.Relocated);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "lay-x:O ref-x:O lay-x:A ref-x:A ref-x:Z lay-x:B ref-x:B ins:F ref:F lay:F eff:F"));
        }
        [Test]
        public void Given_ARevealedPrimaryWhoseFirstElementItsZClassRelocates_When_ItSuspendsAgain_Then_ItsComponentIsTakenDownAheadOfItsRef()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.RelocatedFirst);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:G ref-x:G ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_APortalWhoseChildRendersNothingInsideAnElement_When_ItSuspendsAgain_Then_TheChildIsTakenDownWhereThePortalSits()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.PortalChildEmpty);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:O ref-x:O lay-x:PC ref-x:O2 ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_APortalWhoseElementItsZClassRelocates_When_ItSuspendsAgain_Then_ThatElementsRefDetachesWhereThePortalSits()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.PortalChildRelocated);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:O ref-x:O ref-x:PZ ref-x:O2 ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_APortalIntoAnEarlierElementOfTheSamePrimary_When_ItSuspendsAgain_Then_ItsChildIsTakenDownWhereThePortalSits()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShownWithItsPortal(log, Shape.PortalIntoOwnElement);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "lay-x:O ref-x:O lay-x:B ref-x:B lay-x:PC ref-x:PC ins:F ref:F lay:F eff:F"));
        }
        [Test]
        public void Given_APortalIntoAnEarlierElementWhoseRowItsZClassRelocates_When_ItSuspendsAgain_Then_ThatRowsRefDetachesWhereThePortalSits()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShownWithItsPortal(log, Shape.PortalIntoOwnElementRelocated);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:O ref-x:O lay-x:B ref-x:B ref-x:PZ ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_APortalIntoAnElementWhoseOwnChildRendersNothing_When_ItSuspendsAgain_Then_ThatChildIsTakenDownInItsElement()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShownWithItsPortal(log, Shape.PortalIntoOwnElementAfterEmpty);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "lay-x:O ref-x:O lay-x:TN lay-x:B ref-x:B lay-x:PC ref-x:PC ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_APrimaryWhosePortalChildRendersNothing_When_ItSuspendsAgain_Then_TheChildIsTakenDownWhereThePortalSits()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.TopLevelPortalEmpty);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:PC lay-x:B ref-x:B ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_APortalInsideAnotherPortalsChildren_When_ItSuspendsAgain_Then_ItsChildIsTakenDownWhereTheInnerPortalSits()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.PortalInPortalRow);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:O ref-x:O lay-x:PC ref-x:PC ref-x:O2 ins:F ref:F lay:F eff:F"));
        }

        // GREEN_ON_BASE(characterization): the base takes a hidden Portal with no target down without reading rows.
        // What this pins is that the walk, which reads a Portal's rows where it sits, reads none there.
        [Test]
        public void Given_APortalWhoseRegisteredTargetIsMissing_When_ItsPrimarySuspendsAgain_Then_OnlyTheFallbackCommits()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.PortalToMissingTarget);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_APortalChildThatRenderedAloneUnderAComponentThatBails_When_ItSuspendsAgain_Then_ItsChildRenderingNothingIsTakenDownWhereItSits()
        {
            // Arrange — the Portal's child re-renders on its own, under a memoized component inside an element
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.PortalChildRenderedAlone);
            log.Setter<int>("C1").Invoke(1);
            mounted.DrainForTest();

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "ref-x:O lay-x:C1 lay-x:E ref-x:D ref-x:O2 ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_APortalChildBoundaryShowingItsFallbackUnderAComponentThatBails_When_ItSuspendsAgain_Then_TheFallbacksChildRenderingNothingIsTakenDownWhereItSits()
        {
            // Arrange — the boundary inside the Portal swaps its fallback in on its own render, under a memoized
            // component inside an element
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.PortalChildFellBack);
            log.Setter<int>("Broken").Invoke(1);
            mounted.DrainForTest();

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ref-x:O lay-x:E ref-x:D ref-x:O2 ins:F ref:F lay:F eff:F"));
        }

        [Test]
        public void Given_APortalIntoAnElementWhoseBoundaryChildRendersNothing_When_TheHideRunsThatChildsThrowingCleanup_Then_TheBoundarysFallbackDoesNotMountBehindTheHide()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShownWithItsPortal(log, Shape.PortalRangeBehindThrowingHide);

            // Act
            Suspend(log, mounted);

            // Assert — S is the ref of the boundary's fallback
            Assert.That(log.ToString(), Is.EqualTo(
                "lay-x:O ref-x:O lay-x:Kid ref-x:Kid ref-x:a ref-x:b ins:F ref:F lay:F eff:F"));
        }

        // GREEN_ON_BASE(characterization): the base finds the range by its ends in the rows it read ahead of the cleanup too.
        // PreOrderTeardown.VisitPortalRows starting from the range's SlotStart in every case reddens it.
        [Test]
        public void Given_ALayoutCleanupThatInsertsARowAheadOfAPortalsRange_When_TheHideRunsIt_Then_ThePortalsRowsAreStillTakenDownInOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.PortalBehindARowInserted);

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "lay-x:J lay-x:Kid ref-x:Kid ref-x:a ref-x:b ins:F ref:F lay:F eff:F"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_APortalWhoseFirstChildReplacedItsRootOrAddedARowOnItsOwnRender_When_AHideRunsAThrowingCleanupAheadOfThePortal_Then_ThatChildIsTakenDownAheadOfTheRowsBehindIt(bool addsARow)
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShownWithItsPortal(
                log, addsARow ? Shape.GrownPortalBehindThrowingHide : Shape.SwappedRootPortalBehindThrowingHide);
            log.Setter<bool>("Changed").Invoke(true);
            mounted.DrainForTest();

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "lay-x:O ref-x:O lay-x:Kid ref-x:Kid ref-x:a ref-x:b ins:F ref:F lay:F eff:F"));
        }

        // GREEN_ON_BASE(characterization): the base walks the rows from the start recorded for the range here too.
        [Test]
        public void Given_APortalWhoseFirstChildTookAZClassOnItsOwnRender_When_ItSuspendsAgain_Then_ItsRowsAreTakenDownInTheOrderTheyWereDeclared()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, Shape.RelocatedRootPortal);
            log.Setter<bool>("Changed").Invoke(true);
            mounted.DrainForTest();

            // Act
            Suspend(log, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:Kid ref-x:Kid ref-x:a ins:F ref:F lay:F eff:F"));
        }

        // GREEN_ON_BASE(characterization): the base runs a removed hidden component's insertion cleanup, not its layout one.
        // Skip it for a fiber a Suspense hides (FiberEffects.CleanUpDeleted) and this reads the fallback's alone; run
        // the layout cleanup the hide already ran a second time and `lay-x:H` joins it.
        [Test]
        public void Given_ASuspenseHidingAComponentWithInsertionAndLayoutEffects_When_TheSuspenseIsRemoved_Then_OnlyItsInsertionCleanupRunsAheadOfTheFallbacks()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(RemovableSuspense)),
                new MountOptions { OnCaughtError = (_, _) => { } });
            mounted.DrainForTest();
            Suspend(log, mounted);
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:H ins-x:F lay-x:F"));
        }

        [TestFixture]
        internal sealed class UIToolkitOnlyHides
        {
            // GREEN_ON_BASE(characterization): the base walks the hidden Portal's rows from the start recorded for its range.
            [Test]
            public void Given_AVisiblePortalReusingTheRootAHiddenPortalsChildReplaced_When_TheOtherPortalsTreeIsHidden_Then_TheVisibleRowKeepsItsRef()
            {
                // Arrange — the Portals share a target, the visible one's row behind the hidden one's
                VNodePoolTestAccess.ClearLabelPoolForTest();
                var log = new EventLog();
                var target = new VisualElement();
                var props = new HostProps(Shape.SwappedRootPortal, target, new VisualElement(), new Holder());
                using var mounted = EventLogRenderer.UIToolkit.Mount(log.Provide(V.Fragment(
                    V.Component(SuspenseHost, props, key: "host"), V.Component(VisiblePortal, props.Target, key: "visible"))));
                mounted.DrainForTest();
                var replaced = target[0];
                log.Setter<bool>("Changed").Invoke(true);
                mounted.DrainForTest();
                log.Setter<bool>("ShowVisible").Invoke(true);
                mounted.DrainForTest();
                var reused = ReferenceEquals(target[2], replaced);

                // Act
                Suspend(log, mounted);

                // Assert — a visible row that is a new element reads as one that lost its ref
                Assert.That(!reused || log.ToString().Contains("ref-x:V"), Is.False);
            }
        }
    }
}
