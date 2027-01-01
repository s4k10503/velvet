#nullable enable
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins how hidden Activities share the render behind the visible ones: what one that suspends leaves to the others,
    /// and what an update queued ahead of a hide becomes. Each case is the log react-dom 19.2.3 gives for the same tree and
    /// steps, one line per step with the mount first.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.WithTheTestRenderer))]
    internal sealed class HiddenActivitiesEventLogTests : ActivityEventLogFixture
    {
        public HiddenActivitiesEventLogTests(EventLogRenderer renderer) : base(renderer)
        {
        }

        [TestCase(false, true, false, true,
            "render:P=0 render:O=0 render:C=0 ins:P ins:O ins:C ref:P lay:P ref:O lay:O ref:C lay:C eff:P eff:O eff:C",
            "render:O=1 lay-x:P ref-x:P ins-x:O ins:O lay-x:O lay-x:C ref-x:C lay:O eff-x:P eff-x:O eff-x:C eff:O "
            + "render:P=1 render:C=1 ins-x:P ins:P ins-x:C ins:C")]
        [TestCase(false, true, true, false,
            "render:P=0 render:O=0 ins:P ins:O ref:P lay:P ref:O lay:O eff:P eff:O render:C=0 ins:C",
            "render:O=1 render:C=1 lay-x:P ref-x:P ins-x:O ins:O lay-x:O ins-x:C ins:C lay:O ref:C lay:C eff-x:P eff-x:O eff:O eff:C "
            + "render:P=1 ins-x:P ins:P")]
        [TestCase(true, false, false, true,
            "render:O=0 render:C=0 ins:O ins:C ref:O lay:O ref:C lay:C eff:O eff:C render:P=0 ins:P",
            "render:P=1 render:O=1 ins-x:P ins:P ins-x:O ins:O lay-x:O lay-x:C ref-x:C ref:P lay:P lay:O eff-x:O eff-x:C eff:P eff:O "
            + "render:C=1 ins-x:C ins:C")]
        public void Given_AComponentBetweenTwoActivities_When_OneUpdateRendersItAndTurnsBoth_Then_TheCleanupsRunInTreeOrder(
            bool firstHidden, bool firstHides, bool secondHidden, bool secondHides, string mount, string update)
        {
            // Arrange
            Mount(false, (turned, v) => V.Fragment(new VNode?[]
            {
                Activity(turned ? firstHides : firstHidden, Probe("P", v)), Probe("O", v),
                Activity(turned ? secondHides : secondHidden, Probe("C", v)),
            }));

            // Act
            Play(Both(Hide, Increment("V")));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(mount, update)));
        }

        [Test]
        public void Given_TwoHiddenActivities_When_TheSecondSuspends_Then_TheFirstCommitsAndRendersNoMore()
        {
            // Arrange
            Mount(true, (hidden, _) => V.Fragment(Activity(hidden, Probe("A")), Activity(hidden, Reader(), Probe("C"))));

            // Act
            Play(
                Both(Set("A", 1), Set("R", "a")),
                Settle("a"),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:A=0 render:R=0 render:C=0 ins:A ins:R ins:C",
                "render:A=0,1 render:R=a load:a ins-x:A ins:A",
                "render:R=a ins-x:R ins:R",
                "render:A=0,1 render:R=a render:C=0 ref:A lay:A ref:R lay:R ref:C lay:C eff:A eff:R eff:C")));
        }

        [Test]
        public void Given_TwoHiddenActivities_When_TheFirstSuspends_Then_TheSecondRendersAndCommits()
        {
            // Arrange
            Mount(true, (hidden, _) => V.Fragment(Activity(hidden, Reader()), Activity(hidden, Probe("A"))));

            // Act
            Play(
                Both(Set("A", 1), Set("R", "a")),
                Settle("a"));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=0 render:A=0 ins:R ins:A",
                "render:R=a load:a render:A=0,1 ins-x:A ins:A",
                "render:R=a ins-x:R ins:R")));
        }

        [Test]
        public void Given_AHiddenActivityOfTwoComponents_When_OneSuspends_Then_NeitherCommitsUntilItSettles()
        {
            // Arrange
            Mount(true, (hidden, _) => Activity(hidden, Probe("A"), Reader()));

            // Act
            Play(
                Both(Set("A", 1), Set("R", "a")),
                Settle("a"));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:A=0 render:R=0 ins:A ins:R",
                "render:A=0,1 render:R=a load:a",
                "render:A=0,1 render:R=a ins-x:A ins:A ins-x:R ins:R")));
        }

        [Test]
        public void Given_TwoActivitiesMountedHidden_When_OneMountsPending_Then_TheOtherMounts()
        {
            // Arrange
            Mount(true, (hidden, _) => V.Fragment(Activity(hidden, Probe("A")), Activity(hidden, Reader("a"), Probe("C"))));

            // Act
            Play(Settle("a"));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:A=0 render:R=a load:a render:C=0 ins:A",
                "render:R=a render:C=0 ins:R ins:C")));
        }

        [Test]
        public void Given_TwoHiddenActivitiesOnAReadEach_When_TheReadsSettle_Then_EachRendersForItsOwn()
        {
            // Arrange
            Mount(true, (hidden, _) => V.Fragment(Activity(hidden, Reader("a")), Activity(hidden, Reader("b"))));

            // Act
            Play(
                Settle("b"),
                Settle("a"));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:R=a load:a render:R=b load:b",
                "render:R=b ins:R",
                "render:R=a ins:R")));
        }

        [Test]
        public void Given_NestedHiddenActivities_When_TheInnerOneSuspends_Then_TheOuterOneCommits()
        {
            // Arrange
            Mount(true, (hidden, _) => Activity(hidden, Probe("A"), Activity(hidden, Reader()), Probe("D")));

            // Act
            Play(
                Both(Set("A", 1), Set("R", "a"), Set("D", 1)),
                Settle("a"));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:A=0 render:R=0 render:D=0 ins:A ins:R ins:D",
                "render:A=0,1 render:R=a load:a render:D=0,1 ins-x:A ins:A ins-x:D ins:D",
                "render:R=a ins-x:R ins:R")));
        }

        [Test]
        public void Given_AnErrorBoundaryAroundOneOfTwoHiddenActivities_When_ItCatches_Then_TheOtherCommitsToo()
        {
            // Arrange
            Mount(true, (hidden, _) => V.Fragment(Catches(Activity(hidden, Throws())), Activity(hidden, Probe("D"))));

            // Act
            Play(
                Both(Set("X", 1), Set("D", 1)),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:X=0 render:D=0 ins:D",
                "render:X=1 render:F render:D=0,1 ins:F ins-x:D ins:D ref:F lay:F caught:Catcher:boom eff:F",
                "render:F render:D=0,1 ref:D lay:D eff:D")));
        }

        [Test]
        public void Given_StrictMode_When_OneOfTwoHiddenActivitiesSuspends_Then_TheShowRunsTheEffectsOfBothTwice()
        {
            // Arrange
            FiberStrictMode.Enabled = true;
            Mount(true, (hidden, _) => V.Fragment(Activity(hidden, Probe("A")), Activity(hidden, Reader())));

            // Act
            Play(
                Both(Set("A", 1), Set("R", "a")),
                Settle("a"),
                Show);

            // Assert
            Assert.That(LogWithoutRenders, Is.EqualTo(Steps(
                "ins:A ins:R",
                "load:a ins-x:A ins:A",
                "ins-x:R ins:R",
                "ref:A lay:A ref:R lay:R eff:A eff:R lay-x:A ref-x:A eff-x:A ref:A lay:A eff:A lay-x:R ref-x:R eff-x:R ref:R lay:R eff:R")));
        }

        [Test]
        public void Given_ATransitionQueuedWithTheHide_When_TheyRender_Then_TheHiddenTreeCommitsWithoutItFirst()
        {
            // Arrange
            Mount(false, (hidden, _) => Activity(hidden, Group()));

            // Act
            Play(
                Both(InTransition(Set("G", 1)), Hide),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:G=0 render:C=0 render:D=0 render:E=0 ins:C ins:D ins:E ref:C lay:C ref:D lay:D ref:E lay:E eff:C eff:D eff:E",
                "lay-x:C ref-x:C lay-x:D ref-x:D lay-x:E ref-x:E eff-x:C eff-x:D eff-x:E render:G=0 render:C=0 render:D=0 render:E=0 render:G=1 render:C=1 render:D=1 render:E=1 ins-x:C ins:C ins-x:D ins:D ins-x:E ins:E",
                "render:G=1 render:C=1 render:D=1 render:E=1 ref:C lay:C ref:D lay:D ref:E lay:E eff:C eff:D eff:E")));
        }

        [Test]
        public void Given_ATransitionQueuedWithTheHide_When_AnUpdateOfTheSameStateFollows_Then_TheUpdateCommitsAloneFirst()
        {
            // Arrange
            Mount(false, (hidden, _) => Activity(hidden, Group()));

            // Act
            Play(Both(InTransition(Set("G", 1)), Hide, Increment("G")));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:G=0 render:C=0 render:D=0 render:E=0 ins:C ins:D ins:E ref:C lay:C ref:D lay:D ref:E lay:E eff:C eff:D eff:E",
                "lay-x:C ref-x:C lay-x:D ref-x:D lay-x:E ref-x:E eff-x:C eff-x:D eff-x:E render:G=1 render:C=1 render:D=1 render:E=1 ins-x:C ins:C ins-x:D ins:D ins-x:E ins:E render:G=2 render:C=2 render:D=2 render:E=2 ins-x:C ins:C ins-x:D ins:D ins-x:E ins:E")));
        }

        [Test]
        public void Given_ATransitionOfAComponentBeingHidden_When_TheyRender_Then_ItIsPendingUntilItsUpdateRenders()
        {
            // Arrange
            Mount(false, (hidden, _) => Activity(hidden, Starts()));

            // Act
            Play(
                Both(InItsOwnTransition(Set("G", 1)), Hide),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:G=0 render:C=0 ins:C ref:C lay:C eff:C",
                "lay-x:C ref-x:C eff-x:C render:G=0! render:C=0 render:G=1 render:C=1 ins-x:C ins:C",
                "render:G=1 render:C=1 ref:C lay:C eff:C")));
        }

        [Test]
        public void Given_AHiddenComponent_When_ItStartsATransition_Then_ItRendersPendingFirst()
        {
            // Arrange
            Mount(true, (hidden, _) => Activity(hidden, Starts()));

            // Act
            Play(InItsOwnTransition(Set("G", 1)));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:G=0 render:C=0 ins:C",
                "render:G=0! render:C=0 render:G=1 render:C=1 ins-x:C ins:C")));
        }

        [Test]
        public void Given_AHiddenComponent_When_ItStartsATransitionAndIsShown_Then_TheShowCommitsItPending()
        {
            // Arrange
            Mount(true, (hidden, _) => Activity(hidden, Starts()));

            // Act
            Play(Both(InItsOwnTransition(Set("G", 1)), Show));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:G=0 render:C=0 ins:C",
                "render:G=0! render:C=0 ref:C lay:C eff:C render:G=1 render:C=1 ins-x:C ins:C lay-x:C lay:C eff-x:C eff:C")));
        }
    }
}
