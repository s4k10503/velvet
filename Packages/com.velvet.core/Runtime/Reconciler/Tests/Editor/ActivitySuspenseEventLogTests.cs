#nullable enable
using System;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what an Activity commits where what it holds, or what holds it, suspends or throws. Each case is the log react-dom 19.2.3 gives for the same tree and steps,
    /// one line per step with the mount first.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class ActivitySuspenseEventLogTests : ActivityEventLogFixture
    {
        public ActivitySuspenseEventLogTests(EventLogRenderer renderer) : base(renderer)
        {
        }

        // Keeping both entries of an element its turn reveals and then hides reddens it.
        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_ASuspenseShowingItsFallbackInTwoHiddenActivities_When_ItsChildrenReturnWithAnUpdateBesideThem_Then_TheyStayHidden()
        {
            // Arrange
            object kept = null!;
            Func<object, Action> keep = element =>
            {
                kept = element;
                return static () => { };
            };
            Mount(false, (hidden, v) => Activity(hidden,
                Activity(hidden, LoadingByKey(Reader(), V.Div(refCallback: keep))), Probe("O", v)));

            // Act
            Play(Hide, Set<string?>("Key", "a"), Both(Set<string?>("Key", "0"), Increment("V")),
                Note(() => RenderedNode.IsHidden(kept) ? "hidden" : "displayed"));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=0 render:O=0 ins:R ins:O ref:R lay:R ref:O lay:O eff:R eff:O",
                "lay-x:R ref-x:R lay-x:O ref-x:O eff-x:R eff-x:O render:R=0 render:O=0",
                "render:R=a load:a render:F ins:F",
                "render:R=0 render:O=1 ins-x:F ins-x:O ins:O",
                "hidden")));
        }

        [Test]
        public void Given_AReaderInASuspenseMountedHidden_When_ItSettlesBeforeTheShow_Then_NothingConnectsUntilTheShow()
        {
            // Arrange
            Mount(true, (hidden, _) => Activity(hidden, Loading(Reader("a"), Probe("C"))));

            // Act
            Play(
                Settle("a"),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=a load:a render:C=0 render:F ins:F",
                "render:R=a render:C=0 ins-x:F ins:R ins:C",
                "render:R=a render:C=0 ref:R lay:R ref:C lay:C eff:R eff:C")));
        }

        [Test]
        public void Given_AReaderInASuspenseMountedHidden_When_ItIsShownPending_Then_TheFallbackConnectsWithTheShow()
        {
            // Arrange
            Mount(true, (hidden, _) => Activity(hidden, Loading(Reader("a"), Probe("C"))));

            // Act
            Play(
                Show,
                Settle("a"));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=a load:a render:C=0 render:F ins:F",
                "render:R=a render:F ref:F lay:F eff:F render:R=a render:C=0",
                "render:R=a render:C=0 ins-x:F lay-x:F ref-x:F ins:R ins:C ref:R lay:R ref:C lay:C eff-x:F eff:R eff:C")));
        }

        [Test]
        public void Given_AShownSuspenseThatWasHidden_When_ItSuspendsAndSettlesWhileHidden_Then_TheShowConnectsOnlyItsChildren()
        {
            // Arrange
            Mount(false, (hidden, _) => Activity(hidden, LoadingByKey(Reader(), Probe("C"))));

            // Act
            Play(
                Hide,
                Set("Key", "a"),
                Settle("a"),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=0 render:C=0 ins:R ins:C ref:R lay:R ref:C lay:C eff:R eff:C",
                "lay-x:R ref-x:R lay-x:C ref-x:C eff-x:R eff-x:C render:R=0 render:C=0",
                "render:R=a load:a render:F ins:F",
                "render:R=a ins-x:F ins-x:R ins:R",
                "render:R=a render:C=0 ref:R lay:R ref:C lay:C eff:R eff:C")));
        }

        [Test]
        public void Given_AShownSuspenseThatWasHidden_When_ItSuspendsAndIsShownPending_Then_TheShowConnectsItsFallback()
        {
            // Arrange
            Mount(false, (hidden, _) => Activity(hidden, LoadingByKey(Reader(), Probe("C"))));

            // Act
            Play(
                Hide,
                Set("Key", "a"),
                Show,
                Settle("a"));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=0 render:C=0 ins:R ins:C ref:R lay:R ref:C lay:C eff:R eff:C",
                "lay-x:R ref-x:R lay-x:C ref-x:C eff-x:R eff-x:C render:R=0 render:C=0",
                "render:R=a load:a render:F ins:F",
                "render:R=a render:F ref:F lay:F eff:F render:R=a render:C=0",
                "render:R=a render:C=0 ins-x:F lay-x:F ref-x:F ins-x:R ins:R ref:R lay:R ref:C lay:C eff-x:F eff:R eff:C")));
        }

        [Test]
        public void Given_ASuspenseShowingItsFallback_When_ItsActivityHides_Then_TheFallbackDisconnectsAndTheChildrensPassiveEffectsToo()
        {
            // Arrange
            Mount(false, (hidden, _) => Activity(hidden, LoadingByKey(Reader(), Probe("C"))));

            // Act
            Play(
                Set("Key", "a"),
                Hide,
                Settle("a"),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=0 render:C=0 ins:R ins:C ref:R lay:R ref:C lay:C eff:R eff:C",
                "render:R=a load:a render:F lay-x:R ref-x:R lay-x:C ref-x:C ins:F ref:F lay:F eff:F render:R=a",
                "lay-x:F ref-x:F eff-x:R eff-x:C eff-x:F render:R=a render:C=0 render:F",
                "render:R=a render:C=0 ins-x:F ins-x:R ins:R",
                "render:R=a render:C=0 ref:R lay:R ref:C lay:C eff:R eff:C")));
        }

        [Test]
        public void Given_AVisibleActivityInASuspense_When_TheSuspenseHidesIt_Then_ItsPassiveEffectsStay()
        {
            // Arrange
            Mount(false, (hidden, _) => LoadingByKey(Reader(), Activity(hidden, Probe("C"))));

            // Act
            Play(
                Set("Key", "a"),
                Settle("a"));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=0 render:C=0 ins:R ins:C ref:R lay:R ref:C lay:C eff:R eff:C",
                "render:R=a load:a render:F lay-x:R ref-x:R lay-x:C ref-x:C ins:F ref:F lay:F eff:F render:R=a",
                "render:R=a ins-x:F lay-x:F ref-x:F ins-x:R ins:R ref:R lay:R ref:C lay:C eff-x:F eff-x:R eff:R")));
        }

        [Test]
        public void Given_AnActivityInASuspendedSuspense_When_ItHides_Then_TheRevealLeavesItDisconnected()
        {
            // Arrange
            Mount(false, (hidden, _) => LoadingByKey(Reader(), Activity(hidden, Probe("C"))));

            // Act
            Play(
                Set("Key", "a"),
                Hide,
                Settle("a"),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=0 render:C=0 ins:R ins:C ref:R lay:R ref:C lay:C eff:R eff:C",
                "render:R=a load:a render:F lay-x:R ref-x:R lay-x:C ref-x:C ins:F ref:F lay:F eff:F render:R=a",
                "render:R=a render:F render:R=a",
                "render:R=a ins-x:F lay-x:F ref-x:F ins-x:R ins:R ref:R lay:R eff-x:F eff-x:R eff-x:C eff:R render:C=0",
                "render:R=a render:C=0 ref:C lay:C eff:C")));
        }

        [Test]
        public void Given_AHiddenActivityInASuspendedSuspense_When_ItsChildUpdates_Then_TheChildRendersAfterTheReveal()
        {
            // Arrange
            Mount(true, (hidden, _) => LoadingByKey(Reader(), Activity(hidden, Probe("C"))));

            // Act
            Play(
                Set("Key", "a"),
                Set("C", 1),
                Settle("a"),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=0 ins:R ref:R lay:R eff:R render:C=0 ins:C",
                "render:R=a load:a render:F lay-x:R ref-x:R ins:F ref:F lay:F eff:F render:R=a",
                "render:R=a render:R=a",
                "render:R=a ins-x:F lay-x:F ref-x:F ins-x:R ins:R ref:R lay:R eff-x:F eff-x:R eff:R render:C=0,1 ins-x:C ins:C",
                "render:R=a render:C=0,1 ref:C lay:C eff:C")));
        }

        [Test]
        public void Given_AHiddenReadBelowOnlyAnOuterSuspense_When_ItIsPending_Then_TheOuterFallbackIsNotShown()
        {
            // Arrange
            Mount(true, (hidden, _) => Loading(Probe("B"), Activity(hidden, Reader("a"), Probe("C"))));

            // Act
            Play(
                Settle("a"),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:B=0 ins:B ref:B lay:B eff:B render:R=a load:a render:C=0",
                "render:R=a render:C=0 ins:R ins:C",
                "render:B=0 render:R=a render:C=0 ref:R lay:R ref:C lay:C eff:R eff:C")));
        }

        [Test]
        public void Given_AHiddenReadBelowOnlyAnOuterSuspense_When_ItIsShownPending_Then_TheOuterFallbackIsShown()
        {
            // Arrange
            Mount(true, (hidden, _) => Loading(Probe("B"), Activity(hidden, Reader("a"), Probe("C"))));

            // Act
            Play(
                Show,
                Settle("a"));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:B=0 ins:B ref:B lay:B eff:B render:R=a load:a render:C=0",
                "render:B=0 render:R=a render:F lay-x:B ref-x:B ins:F ref:F lay:F eff:F render:B=0 render:R=a render:C=0",
                "render:B=0 render:R=a render:C=0 ins-x:F lay-x:F ref-x:F ins:R ins:C ref:B lay:B ref:R lay:R ref:C lay:C eff-x:F eff:R eff:C")));
        }

        [Test]
        public void Given_AHiddenReadBelowOnlyAnOuterSuspense_When_ATransitionShowsItPending_Then_TheShowWaitsForTheRead()
        {
            // Arrange
            Mount(true, (hidden, _) => Loading(Probe("B"), Activity(hidden, Reader("a"), Probe("C"))));

            // Act
            Play(
                InTransition(Show),
                Settle("a"));

            // Assert
            Assert.That(LogWithoutRenders, Is.EqualTo(Steps(
                "ins:B ref:B lay:B eff:B load:a",
                "",
                "ins:R ins:C ref:R lay:R ref:C lay:C eff:R eff:C")));
        }

        [Test]
        public void Given_AHiddenReadWithNoSuspense_When_ItIsPending_Then_VisibleUpdatesStillCommit()
        {
            // Arrange
            Mount(true, (hidden, _) => V.Fragment(Probe("B"), Activity(hidden, Reader("a"), Probe("C"))));

            // Act
            Play(
                Set("B", 1),
                Settle("a"),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:B=0 ins:B ref:B lay:B eff:B render:R=a load:a render:C=0",
                "render:B=0,1 ins-x:B ins:B lay-x:B lay:B eff-x:B eff:B",
                "render:R=a render:C=0 ins:R ins:C",
                "render:B=0,1 render:R=a render:C=0 ref:R lay:R ref:C lay:C eff:R eff:C")));
        }

        [Test]
        public void Given_AShownReadThatWasHidden_When_ItSuspendsBelowOnlyAnOuterSuspense_Then_NothingCommitsUntilItSettles()
        {
            // Arrange
            Mount(false, (hidden, _) => Loading(Probe("B"), Activity(hidden, Reader(), Probe("C"))));

            // Act
            Play(
                Hide,
                Set("R", "a"),
                Settle("a"),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:B=0 render:R=0 render:C=0 ins:B ins:R ins:C ref:B lay:B ref:R lay:R ref:C lay:C eff:B eff:R eff:C",
                "render:B=0 lay-x:R ref-x:R lay-x:C ref-x:C eff-x:R eff-x:C render:R=0 render:C=0",
                "render:R=a load:a",
                "render:R=a ins-x:R ins:R",
                "render:B=0 render:R=a render:C=0 ref:R lay:R ref:C lay:C eff:R eff:C")));
        }

        [Test]
        public void Given_AnErrorBoundaryAroundAnActivity_When_AHiddenRenderThrows_Then_TheBoundaryShowsItsFallback()
        {
            // Arrange
            Mount(true, (hidden, _) => V.Fragment(Probe("B"), Catches(Activity(hidden, Throws(), Probe("C")))));

            // Act
            Play(
                Set("X", 1));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:B=0 ins:B ref:B lay:B eff:B render:X=0 render:C=0 ins:C",
                "render:X=1 render:F ins-x:C ins:F ref:F lay:F caught:Catcher:boom eff:F")));
        }

        [Test]
        public void Given_AnErrorBoundaryInAHiddenActivity_When_ItCatches_Then_ItReportsWithTheShow()
        {
            // Arrange
            Mount(true, (hidden, _) => V.Fragment(Probe("B"), Activity(hidden, Catches(Throws(), Probe("C")))));

            // Act
            Play(
                Set("X", 1),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:B=0 ins:B ref:B lay:B eff:B render:X=0 render:C=0 ins:C",
                "render:X=1 render:F ins-x:C ins:F",
                "render:B=0 render:F ref:F lay:F caught:Catcher:boom eff:F")));
        }

        [Test]
        public void Given_NoErrorBoundary_When_AHiddenRenderThrows_Then_TheTreeUnmounts()
        {
            // Arrange
            Mount(true, (hidden, _) => V.Fragment(Probe("B"), Activity(hidden, Throws(), Probe("C"))));

            // Act
            Play(
                Set("X", 1));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:B=0 ins:B ref:B lay:B eff:B render:X=0 render:C=0 ins:C",
                "render:X=1 ins-x:B lay-x:B ref-x:B ins-x:C uncaught:boom eff-x:B")));
        }

        [Test]
        public void Given_ALayoutEffectThatThrows_When_ItsHiddenTreeIsShown_Then_TheBoundaryCatchesItThere()
        {
            // Arrange
            Mount(true, (hidden, _) => Catches(Activity(hidden, Throws(), Probe("C"))));

            // Act
            Play(
                Set("X", 2),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:X=0 render:C=0 ins:C",
                "render:X=2",
                "render:X=2 render:C=0 ref:C lay:C eff:C render:F ins-x:C lay-x:C ref-x:C ins:F ref:F lay:F caught:Catcher:layboom eff-x:C eff:F")));
        }
    }
}
