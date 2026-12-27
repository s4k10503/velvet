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
    /// Specifies where the rows of Portals sharing a target stand, one declared inside another's children among them: a
    /// new row goes ahead of the next sibling of its own Portal that stays, or to the end of the target, whichever
    /// Portal it is a row of. An outer Portal that dropped an inner one held in an element of its own takes every row it
    /// still renders off the target when it unmounts.
    /// </summary>
    [TestFixture]
    internal sealed class NestedPortalRangeTests
    {
        private static StateUpdater<int> s_setStage;
        private static VisualElement s_target;

        [SetUp]
        public void SetUp()
        {
            s_target = new VisualElement();
            s_target.Add(new VisualElement { name = "own" });
            FiberStrictMode.Enabled = false;
        }

        private static VNode Row(string name) => V.Div(name: name, key: name);

        private static VNode Portal(string key, params VNode[] rows) => V.Portal(s_target, rows, key: key);

        private static VNode InnerB(params VNode[] more) => Portal("inner", new[] { Row("B") }.Concat(more).ToArray());

        private static readonly Dictionary<string, Func<bool, VNode[]>> s_shapes = new()
        {
            ["outer grows at the end"] = updated => new[]
            {
                Portal("outer", Row("A"), InnerB(), Row("C"), updated ? Row("D") : null),
            },
            ["outer grows ahead of a row that stays"] = updated => new[]
            {
                Portal("outer", Row("A"), InnerB(), updated ? Row("D") : null, Row("C")),
            },
            ["inner grows at the end"] = updated => new[]
            {
                Portal("outer", Row("A"), updated ? InnerB(Row("E")) : InnerB(), Row("C")),
            },
            ["inner grows at the start"] = updated => new[]
            {
                Portal("outer", Row("A"), Portal("inner", updated ? Row("E") : null, Row("B")), Row("C")),
            },
            ["inner added"] = updated => new[] { Portal("outer", Row("A"), updated ? InnerB() : null, Row("C")) },
            ["inner added with a row behind it"] = updated => new[]
            {
                Portal("outer", Row("A"), updated ? InnerB() : null, updated ? Row("C") : null),
            },
            ["outer and inner grow"] = updated => new[]
            {
                Portal("outer", Row("A"), updated ? Row("N") : null, updated ? InnerB(Row("X")) : InnerB()),
            },
            ["first of two grows"] = updated => new[]
            {
                Portal("first", Row("A"), updated ? Row("B") : null), Portal("second", Row("C")),
            },
            ["empty first of two fills"] = updated => new[]
            {
                Portal("first", updated ? Row("A") : null), Portal("second", Row("C")),
            },
            ["two swap places"] = updated => updated
                ? new[] { Portal("second", Row("C")), Portal("first", Row("A")) }
                : new[] { Portal("first", Row("A")), Portal("second", Row("C")) },
            ["inner inside an element"] = updated => new VNode[]
            {
                Portal("outer", V.Div(name: "A", key: "A", children: new[] { InnerB() })),
            },
        };

        [Component]
        private static VNode Shaped(string shape)
        {
            var (stage, setStage) = Hooks.UseState(0);
            s_setStage = setStage;
            return V.Div(children: s_shapes[shape](stage == 1));
        }

        // A Portal among another's children leaves its placeholder there, which has no name.
        private static string Names() => string.Join(" ", s_target.Children().Select(row => row.name).Where(name => name != ""));

        private static void Update(MountedTree mounted, int stage)
        {
            s_setStage.Invoke(stage);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        [TestCase("outer grows at the end", "own A B C")]
        [TestCase("inner inside an element", "own B A")]
        public void Given_APortalInsideAnotherOnOneTarget_When_TheyMount_Then_TheTargetHoldsTheirRowsInTheOrderTheyWereReached(
            string shape, string expected)
        {
            // Act
            using var mounted = V.Mount(new VisualElement(), V.Component(Shaped, shape, key: "host"));

            // Assert
            Assert.That(Names(), Is.EqualTo(expected));
        }

        [TestCase("outer grows at the end", "own A B C D")]
        [TestCase("outer grows ahead of a row that stays", "own A B D C")]
        [TestCase("inner grows at the end", "own A B C E")]
        [TestCase("inner grows at the start", "own A E B C")]
        [TestCase("inner added", "own A C B")]
        [TestCase("inner added with a row behind it", "own A B C")]
        [TestCase("outer and inner grow", "own A B N X")]
        [TestCase("first of two grows", "own A C B")]
        [TestCase("empty first of two fills", "own C A")]
        [TestCase("two swap places", "own A C")]
        public void Given_TwoPortalsOnOneTarget_When_AnUpdateAddsRows_Then_EachGoesAheadOfTheSiblingThatStaysOrToTheEnd(
            string shape, string expected)
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(), V.Component(Shaped, shape, key: "host"));

            // Act
            Update(mounted, 1);

            // Assert
            Assert.That(Names(), Is.EqualTo(expected));
        }

        [TestCase("outer grows at the end", "own A B C")]
        [TestCase("inner grows at the end", "own A B C")]
        [TestCase("inner added", "own A C")]
        [TestCase("first of two grows", "own A C")]
        public void Given_TwoPortalsOnOneTargetWhoseUpdateAddedRows_When_TheNextTakesThemAway_Then_TheRowsLeftAreTheOnesThatStood(
            string shape, string expected)
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(), V.Component(Shaped, shape, key: "host"));
            Update(mounted, 1);

            // Act
            Update(mounted, 2);

            // Assert
            Assert.That(Names(), Is.EqualTo(expected));
        }

        private static List<ReconcilerContext> AttachedContexts()
            => (List<ReconcilerContext>)typeof(FiberFocusNavigator)
                .GetField("s_attachedContexts", BindingFlags.Static | BindingFlags.NonPublic)!
                .GetValue(null);

        // GREEN_ON_BASE(characterization): the base attributes the row to the inner Portal too.
        // Having ReconcilerContext.PortalHoldingRow answer null reddens it.
        [Test]
        public void Given_APortalInsideAnotherOnOneTarget_When_TheLogicalParentOfItsRowIsRead_Then_ItIsTheInnerPortalsPlaceholder()
        {
            // Arrange — the navigator reads only the contexts attached to a panel.
            using var mounted = V.Mount(new VisualElement(), V.Component(Shaped, "inner grows at the end", key: "host"));
            var ctx = mounted.Root.Reconciler.Context;
            AttachedContexts().Add(ctx);

            // Act
            var parent = FiberFocusNavigator.LogicalParentOf(s_target.Q<VisualElement>("B"));
            AttachedContexts().Remove(ctx);

            // Assert
            Assert.That(parent, Is.SameAs(s_target.Children().Single(row => row.name == "")));
        }

        // Stage 0 mounts both Portals, 1 drops the inner one, and 2 unmounts the outer one. The inner one is held in an
        // element of the outer's and dropped for a null, so its rows leave through DeletionCommit.DetachPortals;
        // dropped from among the outer's own children, they leave through FiberElementCleaner.CleanupPortal.
        [Component]
        private static VNode HeldInnerHost()
        {
            var (stage, setStage) = Hooks.UseState(0);
            s_setStage = setStage;
            if (stage == 2) return V.Div();
            return V.Div(children: new VNode[]
            {
                V.Portal(s_target, key: "outer", children: new VNode[]
                {
                    V.Label(text: "a", key: "a"),
                    V.Div(key: "holder", children: new VNode[]
                    {
                        stage == 0 ? V.Portal(s_target, key: "inner", children: new VNode[] { V.Label(text: "b", key: "b") }) : null,
                    }),
                }),
            });
        }

        // GREEN_ON_BASE(characterization): the base takes the outer Portal's rows off the target too.
        // Having DeletionCommit.DetachPortals leave the rows of a Portal in place reddens it.
        [Test]
        public void Given_AnOuterPortalWhosePatchDroppedAnInnerOneHeldInAnElementOfItsOwn_When_TheOuterUnmounts_Then_OnlyTheTargetsOwnRowIsLeft()
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(), V.Component(HeldInnerHost, key: "host"));
            s_setStage.Invoke(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_setStage.Invoke(2);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(Names(), Is.EqualTo("own"));
        }
    }
}
