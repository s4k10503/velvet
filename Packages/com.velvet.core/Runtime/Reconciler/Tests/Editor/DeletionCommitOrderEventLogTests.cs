using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the order a commit takes deleted components down in, as one <see cref="EventLog"/> string per case, each
    /// the sequence react-reconciler 19.1's deletion walk (<c>commitDeletionEffectsOnFiber</c>) produces for the
    /// same tree: a component's insertion and layout destroys run, and an element's ref detaches, where its
    /// pre-order walk reaches them. A deleted component's <c>UseEffect</c> cleanup runs after the commit, in the same
    /// pre-order, which the one case whose probes register a passive effect reads. The case of Portals into a registered id's rows
    /// reads components React keeps: the children of Portals declared elsewhere into elements a deletion removes, which
    /// the walk reaches no place for and takes down after it, in the order it collected them.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class DeletionCommitOrderEventLogTests
    {
        private readonly EventLogRenderer _renderer;

        public DeletionCommitOrderEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        private sealed record Named(string Name);

        [Component]
        private static VNode Probed(Named props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>(props.Name));
        }

        [Component]
        private static VNode DeletedParent()
        {
            EventLog.UseInsertionAndLayoutEffects("P", Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>("P"), children: new VNode[]
            {
                V.Component(Probed, new Named("C1"), key: "c1"),
                V.Component(Probed, new Named("C2"), key: "c2"),
            });
        }

        [Component]
        private static VNode PassiveProbed(Named props)
        {
            EventLog.UseEffects(props.Name, Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>(props.Name));
        }

        [Component]
        private static VNode PassiveDeletedParent()
        {
            EventLog.UseEffects("P", Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>("P"), children: new VNode[]
            {
                V.Component(PassiveProbed, new Named("C1"), key: "c1"),
                V.Component(PassiveProbed, new Named("C2"), key: "c2"),
            });
        }

        [Component]
        private static VNode PassiveParentHost()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            EventLog.UseRender("Root");
            return V.Fragment(shown ? V.Component(PassiveDeletedParent, key: "p") : null);
        }

        [Component]
        private static VNode ParentHost()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            EventLog.UseRender("Root");
            EventLog.UseInsertionAndLayoutEffects("Root", Array.Empty<object>());
            return V.Fragment(shown ? V.Component(DeletedParent, key: "p") : null);
        }

        [Component]
        private static VNode ElementHost()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            EventLog.UseRender("Root");
            var holderRef = EventLog.UseRefCallback<object>("H");
            return V.Fragment(shown
                ? V.Div(refCallback: holderRef, children: new VNode[]
                {
                    V.Component(Probed, new Named("C1"), key: "c1"),
                    V.Component(Probed, new Named("C2"), key: "c2"),
                })
                : null);
        }

        [Component]
        private static VNode Stateful()
        {
            var (value, _) = EventLog.UseState("S", 0);
            EventLog.UseInsertionAndLayoutEffects("S", new object[] { value });
            return V.Div();
        }

        [Component]
        private static VNode Dropper()
        {
            var (shown, _) = EventLog.UseState("M", true);
            return V.Fragment(shown ? V.Component(Probed, new Named("D"), key: "d") : null);
        }

        private sealed record Versioned(string Name, int Version);

        [Component]
        private static VNode InsertionProbed(Versioned props)
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect(() =>
            {
                log.Add("ins:" + props.Name);
                return () => log.Add("ins-x:" + props.Name);
            }, new object[] { props.Version });
            return V.Div();
        }

        // An updating sibling ahead of an element holding the component the same render deletes, both driven by
        // the one state so the update and the deletion land in a single commit.
        [Component]
        private static VNode UpdatingSiblingBeforeADeletion()
        {
            var (phase, _) = EventLog.UseState("Phase", 0);
            return V.Fragment(
                V.Component(InsertionProbed, new Versioned("U", phase), key: "u"),
                V.Div(children: new VNode[]
                {
                    phase == 0 ? V.Component(Probed, new Named("D"), key: "d") : null,
                }));
        }

        // One switch deletes a component of the outer container and a component of a nested element's
        // container in the same render.
        [Component]
        private static VNode TwoContainersHost()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Fragment(
                shown ? V.Component(Probed, new Named("A"), key: "a") : null,
                V.Div(children: new VNode[]
                {
                    shown ? V.Component(Probed, new Named("C"), key: "c") : null,
                }));
        }

        // The deleted child's parent is a component whose rows follow a sibling's.
        [Component]
        private static VNode SiblingBeforeTheParent()
            => V.Div(children: new VNode[] { V.Component(Stateful, key: "s"), V.Component(Dropper, key: "m") });

        [Component]
        private static VNode InnerEmpty()
        {
            EventLog.UseInsertionAndLayoutEffects("Y", Array.Empty<object>());
            return V.Fragment(Array.Empty<VNode>());
        }

        [Component]
        private static VNode OuterEmpty()
        {
            EventLog.UseInsertionAndLayoutEffects("X", Array.Empty<object>());
            return V.Fragment(V.Component(InnerEmpty, key: "y"));
        }

        // Neither component holds a row, so the walk reaches no element for either.
        [Component]
        private static VNode EmptyHost()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            EventLog.UseRender("Root");
            return V.Fragment(shown ? V.Component(OuterEmpty, key: "x") : null);
        }

        private static VNode[] KeyedRows(string[] keys, Func<object, Action> refA, Func<object, Action> refB)
        {
            var rows = new VNode[keys.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                rows[i] = V.Div(key: keys[i], refCallback: keys[i] == "A" ? refA : refB, children: new VNode[]
                {
                    V.Component(Probed, new Named("C" + keys[i]), key: "c"),
                });
            }
            return rows;
        }

        // A flat list of keyed elements, each holding a component, so a removal takes the list's own diff.
        [Component]
        private static VNode KeyedElements()
        {
            var (keys, _) = EventLog.UseState("Keys", new[] { "A", "B" });
            EventLog.UseRender("L");
            var refA = EventLog.UseRefCallback<object>("A");
            var refB = EventLog.UseRefCallback<object>("B");
            return V.Div(children: KeyedRows(keys, refA, refB));
        }

        private sealed record Targets(object Removed, object Kept);

        [Component]
        private static VNode PortalChild(Named props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>(props.Name), children: new VNode[]
            {
                V.Component(Probed, new Named(props.Name + "C"), key: "c"),
            });
        }

        // A portal inside the removed element, and one beside it into another target that stays.
        [Component]
        private static VNode PortalInARemovedElement(Targets targets)
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            EventLog.UseRender("Root");
            var holderRef = EventLog.UseRefCallback<object>("O");
            return V.Fragment(
                shown
                    ? V.Div(refCallback: holderRef, children: new VNode[]
                    {
                        RenderedNode.Portal(targets.Removed, new VNode[] { V.Component(PortalChild, new Named("PC"), key: "pc") },
                            key: "portal"),
                    })
                    : null,
                RenderedNode.Portal(targets.Kept, new VNode[] { V.Component(PortalChild, new Named("K"), key: "k") }, key: "kept"));
        }

        [Component(Compiler = false)]
        private static VNode LayoutCleanupThrower()
        {
            Hooks.UseLayoutEffect(
                () => () => throw new InvalidOperationException("Deletion commit order test throw"), Array.Empty<object>());
            return V.Label(text: "thrower");
        }

        [Component]
        private static VNode LabelThenChild(Named props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Fragment(V.Label(text: props.Name), V.Component(Unreffed, new Named(props.Name + "c"), key: "c"));
        }

        [Component(IsErrorBoundary = true)]
        private static VNode BoundaryOverAThrower(Shown props)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Div(children: new VNode[] { props.Value ? V.Component(LayoutCleanupThrower, key: "t") : null });
        }

        private sealed record Shown(bool Value);

        // A component nesting another is dropped ahead of a boundary whose element deletes a component whose layout
        // cleanup throws into the boundary.
        [Component]
        private static VNode DropsNestedAheadOfACatch(Shown props)
            => V.Fragment(
                props.Value ? V.Component(LabelThenChild, new Named("P"), key: "p") : null,
                V.Component(BoundaryOverAThrower, props, key: "b"));

        [Component]
        private static VNode HostOfNestedAndACatch()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Component(DropsNestedAheadOfACatch, new Shown(shown), key: "host");
        }

        [Component]
        private static VNode ListRow(Named props)
        {
            var (value, _) = EventLog.UseState(props.Name, 0);
            EventLog.UseInsertionAndLayoutEffects(props.Name, new object[] { value });
            return V.Label(text: props.Name);
        }

        [Component]
        private static VNode Unreffed(Named props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Label(text: props.Name);
        }

        [Component]
        private static VNode UnreffedHolder(Named props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Div(children: new VNode[] { V.Component(Unreffed, new Named(props.Name + "i"), key: "i") });
        }

        // Two removed rows, each holding a component, in a tree with no ref anywhere.
        [Component]
        private static VNode UnreffedRows()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Fragment(
                shown ? V.Component(UnreffedHolder, new Named("A"), key: "a") : null,
                shown ? V.Component(UnreffedHolder, new Named("B"), key: "b") : null);
        }

        // Two siblings removed together, each its own row with a ref and nothing inside it.
        [Component]
        private static VNode TwoRemovedSiblings()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Fragment(
                shown ? V.Component(Probed, new Named("A"), key: "a") : null,
                shown ? V.Component(Probed, new Named("B"), key: "b") : null);
        }

        [Component]
        private static VNode Rowless(Named props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Fragment(new VNode[] { null });
        }

        // A deleted component holding no row ahead of a sibling's row that stays, and a deletion after that row.
        [Component]
        private static VNode RowlessAheadOfAKeptRow()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Fragment(
                shown ? V.Component(Rowless, new Named("A"), key: "a") : null,
                V.Component(Probed, new Named("S"), key: "s"),
                shown ? V.Component(Probed, new Named("B"), key: "b") : null);
        }

        private sealed record InnerTarget(string Name, object Target, bool Shown);

        // A Portal child whose element holds a second Portal, of a list, ahead of a component.
        [Component]
        private static VNode HoldsAListPortal(InnerTarget props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>(props.Name), children: new VNode[]
            {
                props.Shown
                    ? RenderedNode.Portal(props.Target, new VNode[]
                    {
                        V.VirtualList(
                            items: new[] { "R" },
                            keySelector: item => item,
                            itemHeight: 50f,
                            renderer: item => V.Component(ListRow, new Named(item), key: item),
                            overscan: 0),
                    }, key: "inner")
                    : null,
                V.Component(Probed, new Named("Z"), key: "z"),
            });
        }

        private sealed record PortalTargets(object Spare, object Outer, object Inner);

        // Phase 1 takes a spare Portal away and gives the outer Portal's child its own Portal, recorded after the
        // spare's went; phase 2 removes the element around the outer Portal.
        [Component]
        private static VNode PortalOfAListPortalInARemovedElement(PortalTargets targets)
        {
            var (phase, _) = EventLog.UseState("Phase", 0);
            var holderRef = EventLog.UseRefCallback<object>("O");
            return V.Fragment(
                phase == 0 ? RenderedNode.Portal(targets.Spare, new VNode[] { V.Div() }, key: "spare") : null,
                phase < 2
                    ? V.Div(refCallback: holderRef, children: new VNode[]
                    {
                        RenderedNode.Portal(targets.Outer, new VNode[]
                        {
                            V.Component(HoldsAListPortal, new InnerTarget("P", targets.Inner, phase >= 1), key: "p"),
                        }, key: "outer"),
                    })
                    : null);
        }

        [Component]
        private static VNode Wrapping(Named props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Component(Probed, new Named(props.Name + "i"), key: "i");
        }

        [Component]
        private static VNode WrappingTwice(Named props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Component(Wrapping, new Named(props.Name + "i"), key: "i");
        }

        // A component holding no row ahead of one that renders another with no element between them, so all three
        // start at the innermost one's element.
        [Component]
        private static VNode RowlessAheadOfAWrapper()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Fragment(
                shown ? V.Component(Rowless, new Named("X"), key: "x") : null,
                shown ? V.Component(Wrapping, new Named("O"), key: "o") : null);
        }

        // Keyed elements, each holding three components nested with no element between them, so all three start at
        // the innermost one's element.
        [Component]
        private static VNode KeyedWrappedRows()
        {
            var (keys, _) = EventLog.UseState("WrappedKeys", new[] { "A", "B" });
            var refA = EventLog.UseRefCallback<object>("A");
            var refB = EventLog.UseRefCallback<object>("B");
            var rows = new VNode[keys.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                rows[i] = V.Div(key: keys[i], refCallback: keys[i] == "A" ? refA : refB, children: new VNode[]
                {
                    V.Component(WrappingTwice, new Named("W" + keys[i]), key: "w"),
                });
            }
            return V.Div(children: rows);
        }

        private sealed record Target(object Element);

        // Keyed Portals into one target, each of two elements with a ref and no component, as a list's own rows.
        [Component]
        private static VNode KeyedPortals(Target target)
        {
            var (keys, _) = EventLog.UseState("PortalKeys", new[] { "A", "B" });
            var refA1 = EventLog.UseRefCallback<object>("A1");
            var refA2 = EventLog.UseRefCallback<object>("A2");
            var refB1 = EventLog.UseRefCallback<object>("B1");
            var refB2 = EventLog.UseRefCallback<object>("B2");
            var portals = new VNode[keys.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                var isA = keys[i] == "A";
                portals[i] = RenderedNode.Portal(target.Element, new VNode[]
                {
                    V.Div(refCallback: isA ? refA1 : refB1),
                    V.Div(refCallback: isA ? refA2 : refB2),
                }, key: keys[i]);
            }
            return V.Div(children: portals);
        }

        // Keyed elements in a tree with no ref, each holding a component ahead of a Portal of another.
        [Component]
        private static VNode KeyedRowsWithAPortal(Target target)
        {
            var (keys, _) = EventLog.UseState("PortalRowKeys", new[] { "A", "B" });
            var rows = new VNode[keys.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                rows[i] = V.Div(key: keys[i], children: new VNode[]
                {
                    V.Component(Unreffed, new Named("D" + keys[i]), key: "d"),
                    RenderedNode.Portal(target.Element, new VNode[] { V.Component(Unreffed, new Named("C" + keys[i]), key: "c") },
                        key: "p"),
                });
            }
            return V.Div(children: rows);
        }

        private const string RegisteredId = "deletion-commit-order-target";

        // A Portal into a registered id, whose element holds a component.
        [Component]
        private static VNode RegisteredPortal()
        {
            var holderRef = EventLog.UseRefCallback<object>("R");
            return V.Div(children: new VNode[]
            {
                V.Portal(RegisteredId, new VNode[]
                {
                    V.Div(refCallback: holderRef, children: new VNode[] { V.Component(Probed, new Named("C"), key: "c") }),
                }),
            });
        }

        private sealed class RowTargets
        {
            internal object First;
            internal object Second;
        }

        // A Portal into a registered id whose two rows each hold an element another Portal renders into.
        [Component]
        private static VNode RetargetedRows(RowTargets targets)
        {
            var keepFirst = Hooks.UseCallback<Func<object, Action>>(element =>
            {
                targets.First = element;
                return null;
            }, Array.Empty<object>());
            var keepSecond = Hooks.UseCallback<Func<object, Action>>(element =>
            {
                targets.Second = element;
                return null;
            }, Array.Empty<object>());
            return V.Portal(RegisteredId, new VNode[]
            {
                V.Div(key: "r1", children: new VNode[] { V.Div(refCallback: keepFirst) }),
                V.Div(key: "r2", children: new VNode[] { V.Div(refCallback: keepSecond) }),
            });
        }

        // Beside those rows, once aimed, a Portal into each row's element, of a component holding no row.
        [Component]
        private static VNode PortalsIntoRetargetedRows(RowTargets targets)
        {
            var (aimed, _) = EventLog.UseState("Aimed", false);
            return V.Fragment(
                V.Component(RetargetedRows, targets, key: "rows"),
                aimed
                    ? RenderedNode.Portal(targets.First, new VNode[] { V.Component(Rowless, new Named("Q1"), key: "q1") }, key: "q1")
                    : null,
                aimed
                    ? RenderedNode.Portal(targets.Second, new VNode[] { V.Component(Rowless, new Named("Q2"), key: "q2") }, key: "q2")
                    : null);
        }

        private static object s_unlinkedByCleanup;

        // Its layout cleanup takes the element of the child it holds out of its own, so the walk reaches the child
        // only if it read the children before that cleanup ran.
        [Component(Compiler = false)]
        private static VNode UnlinksItsChild()
        {
            var log = EventLog.UseLog();
            var childRef = EventLog.UseRefCallback<object>("Z");
            Hooks.UseLayoutEffect(() => () =>
            {
                log.Add("lay-x:M");
                if (s_unlinkedByCleanup != null) RenderedNode.TakeOut(s_unlinkedByCleanup);
            }, Array.Empty<object>());
            return V.Div(children: new VNode[]
            {
                V.Div(key: "z", refCallback: (Func<object, Action>)(element =>
                {
                    s_unlinkedByCleanup = element;
                    return childRef(element);
                })),
            });
        }

        [Component(Compiler = false)]
        private static VNode UnlinkingHost()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Fragment(shown ? V.Component(UnlinksItsChild, key: "m") : null);
        }

        private MountedEventLogTree Mount(EventLog log, VNode root)
        {
            var mounted = _renderer.Mount(log.Provide(root));
            mounted.DrainForTest();
            log.Clear();
            return mounted;
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_AComponentWithNestedComponentsAndRefs_When_ItsParentStopsRenderingIt_Then_EachIsTakenDownInPreOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(ParentHost));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:Root ins-x:P lay-x:P ref-x:P ins-x:C1 lay-x:C1 ref-x:C1 ins-x:C2 lay-x:C2 ref-x:C2"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_AComponentWithNestedComponentsAndPassiveEffects_When_ItsParentStopsRenderingIt_Then_TheirPassiveCleanupsRunAfterTheWalkInPreOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(PassiveParentHost));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:Root ins-x:P lay-x:P ref-x:P ins-x:C1 lay-x:C1 ref-x:C1 ins-x:C2 lay-x:C2 ref-x:C2"
                + " eff-x:P eff-x:C1 eff-x:C2"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_AnElementHoldingComponentsWithRefs_When_ItsParentStopsRenderingIt_Then_ItsRefDetachesAheadOfTheComponentsInside()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(ElementHost));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:Root ref-x:H ins-x:C1 lay-x:C1 ref-x:C1 ins-x:C2 lay-x:C2 ref-x:C2"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_NestedComponentsHoldingNoRow_When_TheirParentStopsRenderingThem_Then_TheOuterIsTakenDownFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(EmptyHost));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("render:Root ins-x:X lay-x:X ins-x:Y lay-x:Y"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_AKeyedElementHoldingAComponent_When_ItLeavesAListOfElements_Then_ItsRefDetachesAheadOfTheComponentInside()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(KeyedElements));

            // Act
            log.Setter<string[]>("Keys").Invoke(new[] { "B" });
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("render:L ref-x:A ins-x:CA lay-x:CA ref-x:CA"));
        }

        // GREEN_ON_BASE(characterization): with targets from the renderer source the base takes the Portal's children down in place.
        // Both renderers pass it.
        [Test]
        public void Given_APortalInsideARemovedElement_When_TheElementIsRemoved_Then_ThePortalsChildrenAreTakenDownWhereThePortalSits()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(PortalInARemovedElement,
                new Targets(_renderer.CreatePortalTarget(), _renderer.CreatePortalTarget())));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:Root ref-x:O ins-x:PC lay-x:PC ref-x:PC ins-x:PCC lay-x:PCC ref-x:PCC"));
        }

        // GREEN_ON_BASE(characterization): with a target from the renderer source the base keeps the other Portal's children.
        // Both renderers pass it.
        [Test]
        public void Given_APortalInsideARemovedElementAndOneBesideItOnTheSameTarget_When_TheElementIsRemoved_Then_TheOtherPortalsChildrenStay()
        {
            // Arrange
            var log = new EventLog();
            var target = _renderer.CreatePortalTarget();
            using var mounted = Mount(log, V.Component(PortalInARemovedElement, new Targets(target, target)));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:Root ref-x:O ins-x:PC lay-x:PC ref-x:PC ins-x:PCC lay-x:PCC ref-x:PCC"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_RowsHoldingComponentsInATreeWithNoRef_When_TheirParentStopsRenderingThem_Then_EachRowIsTakenDownBeforeTheNext()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(UnreffedRows));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:A lay-x:A ins-x:Ai lay-x:Ai ins-x:B lay-x:B ins-x:Bi lay-x:Bi"));
        }

        // GREEN_ON_BASE(characterization): the base runs an orphan's cleanups ahead of its container's removals.
        // The walk finds the orphan's row from its slot less the container's first (DeletionCommit.PlaceDeleted), which
        // is what this pins.
        // Both renderers pass it.
        [Test]
        public void Given_AChildOfAComponentWhoseRowsFollowASiblings_When_ItsParentStopsRenderingIt_Then_ItIsTakenDownAheadOfItsElement()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(SiblingBeforeTheParent));

            // Act
            log.Setter<bool>("M").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:D lay-x:D ref-x:D"));
        }

        // GREEN_ON_BASE(characterization): the apply step the render/commit split added already runs an earlier
        // sibling's turn-end insertion effects ahead of a deletion's teardown; this case keeps that order from regressing.
        // Both renderers pass it.
        [Test]
        public void Given_AnUpdatingSiblingAheadOfAnElementHoldingAComponent_When_TheSiblingUpdatesAndTheComponentIsDeletedInTheSameRender_Then_TheSiblingsInsertionDestroyAndCreateRunBeforeTheDeletedComponentsDestroys()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(UpdatingSiblingBeforeADeletion));

            // Act
            log.Setter<int>("Phase").Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:U ins:U ins-x:D lay-x:D ref-x:D"));
        }

        // GREEN_ON_BASE(characterization): the apply step the render/commit split added already runs an outer
        // container's deletion ahead of a nested container's deletion; this case keeps that order from regressing.
        // Both renderers pass it.
        [Test]
        public void Given_AComponentOfAnOuterContainerAndAComponentOfANestedElement_When_BothAreDeletedInTheSameRender_Then_TheOuterContainersDeletionRunsBeforeTheNestedOnes()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(TwoContainersHost));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:A lay-x:A ref-x:A ins-x:C lay-x:C ref-x:C"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_TwoSiblingsWithRefsRemovedTogether_When_TheirParentStopsRenderingThem_Then_EachIsTakenDownWithItsRefBeforeTheNext()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(TwoRemovedSiblings));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:A lay-x:A ref-x:A ins-x:B lay-x:B ref-x:B"));
        }

        // GREEN_ON_BASE(characterization): the base runs an orphan's cleanups ahead of its container's removals.
        // The walk takes an orphan whose slot holds a row that stays down at that row (DeletionCommit.Run), which is
        // what this pins.
        // Both renderers pass it.
        [Test]
        public void Given_AComponentHoldingNoRowAheadOfARowThatStays_When_ItAndARowAfterAreDeleted_Then_ItIsTakenDownFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(RowlessAheadOfAKeptRow));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:A lay-x:A ins-x:B lay-x:B ref-x:B"));
        }

        // GREEN_ON_BASE(characterization): mounted through the renderer source, the base takes the outer component down first.
        // Both renderers pass it.
        [Test]
        public void Given_ANestedComponentDroppedAheadOfABoundaryThatCatchesALayoutCleanup_When_TheRenderCommits_Then_TheOuterIsTakenDownFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(HostOfNestedAndACatch)), CaughtErrors.Unlogged);
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:P lay-x:P ins-x:Pc lay-x:Pc"));
        }

        // GREEN_ON_BASE(characterization): with a target from the renderer source the base detaches the two refs in order.
        // Both renderers pass it.
        [Test]
        public void Given_AKeyedPortalOfTwoElementsWithRefs_When_ItLeavesAListOfPortals_Then_TheirRefsDetachInTheirOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(KeyedPortals, new Target(_renderer.CreatePortalTarget())));

            // Act
            log.Setter<string[]>("PortalKeys").Invoke(new[] { "B" });
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ref-x:A1 ref-x:A2"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_AKeyedElementHoldingNestedComponentsWithNoElementBetween_When_ItLeavesAListOfElements_Then_TheOutermostIsTakenDownFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(KeyedWrappedRows));

            // Act
            log.Setter<string[]>("WrappedKeys").Invoke(new[] { "B" });
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "ref-x:A ins-x:WA lay-x:WA ins-x:WAi lay-x:WAi ins-x:WAii lay-x:WAii ref-x:WAii"));
        }

        // GREEN_ON_BASE(characterization): with a target from the renderer source the base takes the component down first.
        // Both renderers pass it.
        [Test]
        public void Given_AKeyedElementHoldingAComponentAheadOfAPortalInATreeWithNoRef_When_ItLeavesAListOfElements_Then_TheComponentIsTakenDownFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(KeyedRowsWithAPortal, new Target(_renderer.CreatePortalTarget())));

            // Act
            log.Setter<string[]>("PortalRowKeys").Invoke(new[] { "B" });
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:DA lay-x:DA ins-x:CA lay-x:CA"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_AComponentHoldingNoRowAheadOfNestedComponents_When_TheirParentStopsRenderingThem_Then_TheyAreTakenDownInTreeOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(RowlessAheadOfAWrapper));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:X lay-x:X ins-x:O lay-x:O ins-x:Oi lay-x:Oi ref-x:Oi"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_ACleanupInADeletedElementThatUnlinksItsChildsElement_When_TheElementsParentStopsRenderingIt_Then_TheChildsRefStillDetaches()
        {
            // Arrange
            s_unlinkedByCleanup = null;
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(UnlinkingHost));

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:M ref-x:Z"));
        }

        [TestFixture]
        internal sealed class UIToolkitOnlyDeletions
        {
            [TearDown]
            public void TearDown() => RuntimeStateProbe.ClearPortalRegistry();

            private static MountedTree Mount(EventLog log, VNode root)
            {
                var mounted = V.Mount(new VisualElement(), log.Provide(root));
                mounted.DrainForTest();
                log.Clear();
                return mounted;
            }

            // GREEN_ON_BASE(characterization): on the UI renderer's own fixture the base takes the row down in place.
            // It stays on UI Toolkit.
            [Test]
            public void Given_APortalChildHoldingAPortalOfAList_When_TheElementAroundTheOuterPortalIsRemoved_Then_TheListsRowIsTakenDownWhereItsPortalSits()
            {
                // Arrange — the list holds its row once a range update has placed it
                var log = new EventLog();
                var inner = new VisualElement();
                using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(PortalOfAListPortalInARemovedElement,
                    new PortalTargets(new VisualElement(), new VisualElement(), inner))));
                mounted.DrainForTest();
                log.Setter<int>("Phase").Invoke(1);
                mounted.DrainForTest();
                mounted.Root.Reconciler!.Context.VirtualListControllers[inner.Q<ScrollView>()]
                    .UpdateVisibleRange(scrollY: 0f, viewportHeight: 50f);
                mounted.DrainForTest();
                log.Clear();

                // Act
                log.Setter<int>("Phase").Invoke(2);
                mounted.DrainForTest();

                // Assert
                Assert.That(log.ToString(), Is.EqualTo(
                    "ref-x:O ins-x:P lay-x:P ref-x:P ins-x:R lay-x:R ins-x:Z lay-x:Z ref-x:Z"));
            }

            // GREEN_ON_BASE(characterization): on the UI renderer's own fixture the base takes them down before they mount again.
            // It stays on UI Toolkit.
            [Test]
            public void Given_APortalIntoARegisteredId_When_TheIdIsRegisteredToAnotherElement_Then_ItsChildrenAreTakenDownInPreOrderBeforeTheyMountAgain()
            {
                // Arrange
                var log = new EventLog();
                FiberPortalRegistry.Register(RegisteredId, new VisualElement());
                using var mounted = Mount(log, V.Component(RegisteredPortal));
                LogAssert.Expect(LogType.Warning, $"[FiberPortalRegistry] Id \"{RegisteredId}\" is already registered. Overwriting.");

                // Act
                FiberPortalRegistry.Register(RegisteredId, new VisualElement());
                mounted.FlushStateForTest();

                // Assert
                Assert.That(log.ToString(), Is.EqualTo("ref-x:R ins-x:C lay-x:C ref-x:C ins:C ref:C lay:C ref:R"));
            }

            // GREEN_ON_BASE(characterization): on the UI renderer's own fixture the base takes them down in row order.
            // It stays on UI Toolkit.
            [Test]
            public void Given_PortalsIntoTheRowsOfAPortalIntoARegisteredId_When_TheIdIsRegisteredToAnotherElement_Then_TheirChildrenAreTakenDownInTheRowsOrder()
            {
                // Arrange
                var log = new EventLog();
                FiberPortalRegistry.Register(RegisteredId, new VisualElement());
                using var mounted = Mount(log, V.Component(PortalsIntoRetargetedRows, new RowTargets()));
                log.Setter<bool>("Aimed").Invoke(true);
                mounted.DrainForTest();
                log.Clear();
                LogAssert.Expect(LogType.Warning, $"[FiberPortalRegistry] Id \"{RegisteredId}\" is already registered. Overwriting.");

                // Act
                FiberPortalRegistry.Register(RegisteredId, new VisualElement());
                mounted.FlushStateForTest();

                // Assert
                Assert.That(log.ToString(), Is.EqualTo("ins-x:Q1 lay-x:Q1 ins-x:Q2 lay-x:Q2"));
            }
        }
    }
}
