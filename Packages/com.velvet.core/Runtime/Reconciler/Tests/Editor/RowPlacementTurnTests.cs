using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the rows each insertion effect, layout cleanup and ref cleanup of a commit finds in the tree: React 19 places
    /// a new or moved row, and takes a deleted one out, at that row's own turn, and places what a new or moved component,
    /// Fragment, Provider or Suspense holds only behind the turns inside it.
    /// </summary>
    [TestFixture]
    internal sealed class RowPlacementTurnTests
    {
        private static readonly ComponentContext<int> s_context = ComponentContext<int>.Create(0);

        // What the rows of each render are, given whether the update has been made.
        private static Func<bool, VNode[]> s_rows;
        private static VisualElement s_watched;
        private static VisualElement s_target;

        [SetUp]
        public void SetUp()
        {
            s_rows = null;
            s_target = new VisualElement();
            s_watched = null;
            FiberStrictMode.Enabled = false;
        }

        [TearDown]
        public void TearDown()
        {
            s_rows = null;
            s_ownRows = null;
            s_target = null;
            s_watched = null;
            FiberStrictMode.Enabled = false;
        }

        private static readonly Func<VisualElement, Action> s_watch = element =>
        {
            s_watched = element;
            return null;
        };

        // The insertion effects of the mount run ahead of the ref.
        private static string Seen()
            => s_watched == null ? "[none]" : "[" + string.Concat(s_watched.Children().Select(child => child.name)) + "]";

        private sealed record Row(string Name, bool Updated, string ClassName = null);

        // Records what the watched element holds as the insertion effect is set up and as the layout effect is cleaned up.
        [Component]
        private static VNode Looks(Row props)
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect((Func<Action>)(() =>
            {
                log.Add("ins:" + props.Name + Seen());
                return null;
            }), new object[] { props.Updated });
            Hooks.UseLayoutEffect((Func<Action>)(() => () => log.Add("lay-x:" + props.Name + Seen())), new object[] { props.Updated });
            return V.Div(name: props.Name, className: props.ClassName);
        }

        private static VNode Look(string name, bool updated = false, string className = null)
            => V.Component(Looks, new Row(name, updated, className), key: name);

        private static VNode Plain(string name) => V.Div(name: name, key: name);

        // Unwoven, so that the rows a case poses are read by every render.
        [Component(Compiler = false)]
        private static VNode Holder()
        {
            var (updated, _) = EventLog.UseState("Updated", false);
            return V.Div(refCallback: s_watch, children: s_rows(updated));
        }

        [Component(Compiler = false)]
        private static VNode HolderOfAPortal()
        {
            var (updated, _) = EventLog.UseState("Updated", false);
            s_watched = s_target;
            return V.Div(children: s_rows(updated));
        }

        private static string LogOfTheUpdate(Func<bool, VNode[]> rows, bool intoAPortal = false)
        {
            s_rows = rows;
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(),
                log.Provide(intoAPortal ? V.Component(HolderOfAPortal) : V.Component(Holder)));
            mounted.DrainForTest();
            log.Clear();
            log.Setter<bool>("Updated").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            return log.ToString();
        }

        #region Moved and new rows

        [Test]
        public void Given_ThreeUpdatedComponents_When_TheFirstMovesToTheEnd_Then_ItsTurnRunsWithItInPlaceAndTheOthersAheadOfTheMove()
        {
            // Act
            var log = LogOfTheUpdate(updated => (updated ? new[] { "B", "C", "A" } : new[] { "A", "B", "C" })
                .Select(name => Look(name, updated)).ToArray());

            // Assert
            Assert.That(log, Is.EqualTo(
                "ins:B[ABC] lay-x:B[ABC] ins:C[ABC] lay-x:C[ABC] ins:A[BCA] lay-x:A[BCA]"));
        }

        [Test]
        public void Given_ThreeUpdatedComponents_When_TheLastMovesToTheFront_Then_ItStaysAndTheOthersMoveAtTheirTurns()
        {
            // Act
            var log = LogOfTheUpdate(updated => (updated ? new[] { "C", "A", "B" } : new[] { "A", "B", "C" })
                .Select(name => Look(name, updated)).ToArray());

            // Assert
            Assert.That(log, Is.EqualTo(
                "ins:C[ABC] lay-x:C[ABC] ins:A[BCA] lay-x:A[BCA] ins:B[CAB] lay-x:B[CAB]"));
        }

        [Test]
        public void Given_AnElementMountedAheadOfEachUpdatedComponent_When_TheirTurnsRun_Then_EachFindsTheElementsAheadOfItAlone()
        {
            // Act
            var log = LogOfTheUpdate(updated => new[]
            {
                updated ? Plain("x") : null,
                Look("A", updated),
                updated ? Plain("y") : null,
                Look("B", updated),
            });

            // Assert
            Assert.That(log, Is.EqualTo("ins:A[xAB] lay-x:A[xAB] ins:B[xAyB] lay-x:B[xAyB]"));
        }

        [Component]
        private static VNode TwoRows() => V.Fragment(new[] { Plain("p"), Plain("q") });

        [Component]
        private static VNode ThrowsOnceUpdated(bool updated) => updated ? throw new InvalidOperationException("thrown") : null;

        // Dropping `commit.ForgetUnitsFrom(preCount, _ctx.Pass.Around);` reddens it.
        [Test]
        public void Given_ABoundaryThatShowsItsFallbackAheadOfAFragmentTurnedRound_When_TheTurnsInTheFragmentRun_Then_EachFindsTheRowsAheadOfItPlaced()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: thrown");

            // Act
            var log = LogOfTheUpdate(updated => new VNode[]
            {
                V.ErrorBoundary(_ => Plain("f"), new VNode[]
                {
                    V.Component(TwoRows, key: "two"),
                    V.Component(ThrowsOnceUpdated, updated, key: "throws"),
                }, key: "boundary"),
                V.Fragment((updated ? new[] { "X", "C", "Y" } : new[] { "Y", "C", "X" })
                    .Select(name => Look(name, updated)).ToArray(), key: "w"),
            });

            // Assert
            Assert.That(log, Is.EqualTo("ins:X[YCfX] lay-x:X[YCfX] ins:C[YfXC] lay-x:C[YfXC] ins:Y[fXCY] lay-x:Y[fXCY]"));
        }

        private static VNode Wrap(string kind, params VNode[] children)
            => kind switch
            {
                "fragment" => V.Fragment(children, key: "w"),
                "provider" => V.Provider(s_context, 1, children, key: "w"),
                _ => V.Suspense(fallback: V.Div(), key: "w", children: children),
            };

        [TestCase("fragment")]
        [TestCase("provider")]
        [TestCase("suspense")]
        public void Given_AConstructMountedWithTwoComponents_When_TheirInsertionEffectsRun_Then_NeitherIsPlacedAheadOfTheTurnBehindTheConstruct(
            string kind)
        {
            // Act
            var log = LogOfTheUpdate(updated => new[]
            {
                updated ? Wrap(kind, Look("A"), Look("B")) : null,
                Look("Z", updated),
            });

            // Assert
            Assert.That(log, Is.EqualTo("ins:A[Z] ins:B[Z] ins:Z[ABZ] lay-x:Z[ABZ]"));
        }

        // GREEN_ON_BASE(characterization): the base has the row in place as well, having every row placed by then. Having
        // TurnPlacements.Take place nothing reddens it.
        [TestCase("fragment")]
        [TestCase("provider")]
        [TestCase("suspense")]
        public void Given_AConstructAlreadyMounted_When_AComponentMountsInIt_Then_ItsInsertionEffectFindsItPlaced(string kind)
        {
            // Act
            var log = LogOfTheUpdate(updated => new[]
            {
                Wrap(kind, updated ? Look("A") : null, Look("B", updated)),
                Look("Z", updated),
            });

            // Assert
            Assert.That(log, Is.EqualTo(
                "ins:A[ABZ] ins:B[ABZ] lay-x:B[ABZ] ins:Z[ABZ] lay-x:Z[ABZ]"));
        }

        // GREEN_ON_BASE(characterization): the base moves the row at its own turn as well. Having TurnPlacements.Take go on
        // past its limit reddens it.
        [Test]
        public void Given_AFragmentMovedToTheEndAndLosingAComponent_When_TheTurnsInsideItRun_Then_ItsRowsStandWhereTheyStood()
        {
            // Act
            var log = LogOfTheUpdate(updated =>
            {
                var moved = V.Fragment(new[] { Look("A", updated), updated ? null : Look("B") }, key: "w");
                var stays = new[] { Look("X", updated), Look("Y", updated), Look("Z", updated) };
                return updated ? stays.Append(moved).ToArray() : stays.Prepend(moved).ToArray();
            });

            // Assert
            Assert.That(log, Is.EqualTo("ins:X[ABXYZ] lay-x:X[ABXYZ] ins:Y[ABXYZ] lay-x:Y[ABXYZ] ins:Z[ABXYZ] lay-x:Z[ABXYZ] "
                + "lay-x:B[ABXYZ] ins:A[AXYZ] lay-x:A[AXYZ]"));
        }

        [Component(Compiler = false, Memoize = true)]
        private static VNode SetsItself()
        {
            var (updated, _) = EventLog.UseState("Own", false);
            return Look("O", updated);
        }

        [Test]
        public void Given_AnElementMountedAheadOfAComponentItsParentBailsOn_When_ThatComponentUpdatesInTheSameDrain_Then_ItsTurnFindsTheElement()
        {
            // Arrange
            s_rows = updated => new[]
            {
                updated ? Plain("x") : null,
                V.Component(SetsItself, key: "o"),
                updated ? Plain("y") : null,
            };
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(Holder)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Updated").Invoke(true);
            log.Setter<bool>("Own").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:O[xO] lay-x:O[xO]"));
        }

        // Rows of its own, given whether the update of its own has been made.
        private static Func<bool, VNode[]> s_ownRows;

        [Component(Compiler = false, Memoize = true)]
        private static VNode DropsOnItsOwn()
        {
            var (updated, _) = EventLog.UseState("Own", false);
            return V.Fragment(s_ownRows(updated));
        }

        private static string LogOfBothUpdates(Func<bool, VNode[]> rows, Func<bool, VNode[]> ownRows)
        {
            s_rows = rows;
            s_ownRows = ownRows;
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(Holder)));
            mounted.DrainForTest();
            log.Clear();
            log.Setter<bool>("Updated").Invoke(true);
            log.Setter<bool>("Own").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            return log.ToString();
        }

        private static VNode[] BehindAnElementMounted(bool updated)
            => new[] { updated ? Plain("x") : null, V.Component(DropsOnItsOwn, key: "m"), updated ? Plain("y") : null };

        [Test]
        public void Given_AnElementMountedAheadOfAComponentThatDropsItsOnlyRowOnItsOwn_When_TheRowsCleanupRuns_Then_ItFindsTheElement()
        {
            // Act
            var log = LogOfBothUpdates(
                updated => new[] { updated ? Plain("x") : null, V.Component(DropsOnItsOwn, key: "m") },
                updated => new[] { updated ? null : Look("D") });

            // Assert
            Assert.That(log, Is.EqualTo("lay-x:D[Dx]"));
        }

        [Test]
        public void Given_ElementsMountedOnBothSidesOfAComponentThatDropsARowOnItsOwn_When_ItsTurnsRun_Then_EachFindsTheElementAheadAlone()
        {
            // Act
            var log = LogOfBothUpdates(BehindAnElementMounted,
                updated => new[] { updated ? null : Look("D"), Look("K", updated) });

            // Assert
            Assert.That(log, Is.EqualTo("lay-x:D[DxK] ins:K[xK] lay-x:K[xK]"));
        }

        [Component(Compiler = false)]
        private static VNode Refs(string name)
        {
            var log = EventLog.UseLog();
            return V.Div(name: name, refCallback: Hooks.UseCallback<Func<VisualElement, Action>>(
                _ => () => log.Add("ref-x:" + name + Seen()), name));
        }

        [Test]
        public void Given_AnElementMountedAheadOfAComponentThatDropsARefOnItsOwn_When_TheRefsCleanupRuns_Then_ItFindsTheElement()
        {
            // Act
            var log = LogOfBothUpdates(BehindAnElementMounted,
                updated => new[] { updated ? null : V.Component(Refs, "D", key: "D") });

            // Assert
            Assert.That(log, Is.EqualTo("ref-x:D[Dx]"));
        }

        // GREEN_ON_BASE(characterization): the base runs the turn of a component that rendered on its own ahead of every row.
        // Having TurnPlacements.Place pass over the units that are new or moved reddens it.
        [Test]
        public void Given_AComponentThatMovesToTheEndAndDropsARowOnItsOwn_When_ItsTurnsRun_Then_ItsRowsStandWhereTheyStood()
        {
            // Act
            var log = LogOfBothUpdates(
                updated => updated
                    ? new[] { Look("A", true), Plain("p"), Plain("q"), V.Component(DropsOnItsOwn, key: "m") }
                    : new[] { V.Component(DropsOnItsOwn, key: "m"), Look("A"), Plain("p"), Plain("q") },
                updated => new[] { updated ? null : Look("D"), Look("K", updated) });

            // Assert
            Assert.That(log, Is.EqualTo("ins:A[DKApq] lay-x:A[DKApq] lay-x:D[DKApq] ins:K[KApq] lay-x:K[KApq]"));
        }

        [Component(Compiler = false)]
        private static VNode HolderOfARefReplaced()
        {
            var log = EventLog.UseLog();
            var (updated, _) = EventLog.UseState("Updated", false);
            return V.Div(refCallback: s_watch, children: new[]
            {
                updated ? Plain("x") : null,
                V.Div(name: "R", key: "r", refCallback: _ => () => log.Add("ref-x:R" + Seen())),
                updated ? Plain("y") : null,
            });
        }

        [Test]
        public void Given_ElementsMountedOnBothSidesOfOneWhoseRefIsReplaced_When_TheRefsCleanupRuns_Then_ItFindsTheOneAheadAlone()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(HolderOfARefReplaced)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Updated").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var written = log.ToString();

            // Assert
            Assert.That(written, Is.EqualTo("ref-x:R[xR]"));
        }

        #endregion

        #region Deleted rows

        [Test]
        public void Given_TwoComponentsDeletedByOneParent_When_TheSecondsCleanupRuns_Then_TheFirstIsGone()
        {
            // Act
            var log = LogOfTheUpdate(updated => new[]
            {
                updated ? null : Look("D"),
                updated ? null : Look("E"),
                Look("A", updated),
            });

            // Assert
            Assert.That(log, Is.EqualTo("lay-x:D[DEA] lay-x:E[EA] ins:A[A] lay-x:A[A]"));
        }

        [Test]
        public void Given_ADeletedFragmentWithAnElementBetweenItsComponents_When_TheLastsCleanupRuns_Then_BothRowsAheadOfItAreGone()
        {
            // Act
            var log = LogOfTheUpdate(updated => new[]
            {
                updated ? null : V.Fragment(new[] { Look("D"), Plain("x"), Look("E") }, key: "w"),
                Look("A", updated),
            });

            // Assert
            Assert.That(log, Is.EqualTo("lay-x:D[DxEA] lay-x:E[EA] ins:A[A] lay-x:A[A]"));
        }

        [Test]
        public void Given_TwoStackedComponentsDeletedByOneParent_When_TheSecondsCleanupRuns_Then_TheFirstIsGone()
        {
            // Act
            var log = LogOfTheUpdate(updated => updated
                ? new VNode[] { null, null }
                : new[] { Look("D", className: "z-10"), Look("E", className: "z-10") });

            // Assert
            Assert.That(log, Is.EqualTo("lay-x:D[DE] lay-x:E[E]"));
        }

        [Test]
        public void Given_ADeletedPortalOfTwoComponents_When_TheSecondsCleanupRuns_Then_TheFirstHasLeftTheTarget()
        {
            // Act
            var log = LogOfTheUpdate(updated => new VNode[]
            {
                updated ? null : V.Portal(s_target, children: new[] { Look("D"), Look("E") }, key: "p"),
            }, intoAPortal: true);

            // Assert
            Assert.That(log, Is.EqualTo("lay-x:D[DE] lay-x:E[E]"));
        }

        [Test]
        public void Given_TwoOfAPortalsThreeComponentsDeleted_When_TheTurnsRun_Then_EachFindsTheOnesAheadOfItGone()
        {
            // Act
            var log = LogOfTheUpdate(updated => new VNode[]
            {
                V.Portal(s_target, children: new[]
                {
                    updated ? null : Look("D"),
                    updated ? null : Look("E"),
                    Look("A", updated),
                }, key: "p"),
            }, intoAPortal: true);

            // Assert
            Assert.That(log, Is.EqualTo("lay-x:D[DEA] lay-x:E[EA] ins:A[A] lay-x:A[A]"));
        }

        // GREEN_ON_BASE(refactor): the base holds a Portal's rows in an element, which its host looks up as any other.
        // Having ReconcilerContext.SlotHolderOf ask the host about every instance reddens it.
        [Test]
        public void Given_AStackedElementBesideAPortal_When_TwoOfThePortalsComponentsAreDeleted_Then_EachFindsTheOnesAheadOfItGone()
        {
            // Act
            var log = LogOfTheUpdate(updated => new VNode[]
            {
                V.Div(key: "z", className: "z-10"),
                V.Portal(s_target, children: new[]
                {
                    updated ? null : Look("D"),
                    updated ? null : Look("E"),
                    Look("A", updated),
                }, key: "p"),
            }, intoAPortal: true);

            // Assert
            Assert.That(log, Is.EqualTo("lay-x:D[DEA] lay-x:E[EA] ins:A[A] lay-x:A[A]"));
        }

        #endregion
    }
}
