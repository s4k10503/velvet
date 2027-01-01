#nullable enable
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what an Activity commits as it is hidden, updated while hidden, and shown. A log a case compares is the one
    /// react-dom 19.2.3 gives for the same tree and steps, one line per step with the mount first; those of a
    /// <c>V.Motion</c> follow motion.dev 12.31.3.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class ActivityEventLogTests : ActivityEventLogFixture
    {
        public ActivityEventLogTests(EventLogRenderer renderer) : base(renderer)
        {
        }

        [Test]
        public void Given_ATreeMountedHidden_When_ItIsShownAndHidden_Then_OnlyInsertionEffectsRunWhileItIsHidden()
        {
            // Arrange
            Mount(true, (hidden, _) => Activity(hidden, Probe("P", 0, Probe("C"))));

            // Act
            Play(
                Show,
                Hide);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 render:C=0 ins:C ins:P",
                "render:P=0 render:C=0 ref:C lay:C ref:P lay:P eff:C eff:P",
                "lay-x:P ref-x:P lay-x:C ref-x:C eff-x:P eff-x:C render:P=0 render:C=0")));
        }

        [Test]
        public void Given_AShownTree_When_ItIsHiddenAndShown_Then_ItsEffectsAndRefsAreTakenDownAndSetUpAgain()
        {
            // Arrange
            Mount(false, (hidden, _) => Activity(hidden, Probe("P", 0, Probe("C"))));

            // Act
            Play(
                Hide,
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 render:C=0 ins:C ins:P ref:C lay:C ref:P lay:P eff:C eff:P",
                "lay-x:P ref-x:P lay-x:C ref-x:C eff-x:P eff-x:C render:P=0 render:C=0",
                "render:P=0 render:C=0 ref:C lay:C ref:P lay:P eff:C eff:P")));
        }

        [Test]
        public void Given_AShownTree_When_TransitionsHideAndShowIt_Then_TheCommitsAreThoseOfUrgentUpdates()
        {
            // Arrange
            Mount(false, (hidden, _) => Activity(hidden, Probe("P", 0, Probe("C"))));

            // Act
            Play(
                InTransition(Hide),
                InTransition(Show));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 render:C=0 ins:C ins:P ref:C lay:C ref:P lay:P eff:C eff:P",
                "lay-x:P ref-x:P lay-x:C ref-x:C eff-x:P eff-x:C render:P=0 render:C=0",
                "render:P=0 render:C=0 ref:C lay:C ref:P lay:P eff:C eff:P")));
        }

        [Test]
        public void Given_AHiddenTree_When_ItAndItsParentUpdate_Then_TheHiddenRenderFollowsTheVisibleCommit()
        {
            // Arrange
            Mount(true, (hidden, v) => V.Fragment(Probe("O", v), Activity(hidden, Probe("P", v, Probe("C", v)))));

            // Act
            Play(
                Set("C", 1),
                InTransition(Set("C", 2)),
                Set("V", 1),
                InTransition(Set("V", 2)),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:O=0 ins:O ref:O lay:O eff:O render:P=0 render:C=0 ins:C ins:P",
                "render:C=0,1 ins-x:C ins:C",
                "render:C=0,2 ins-x:C ins:C",
                "render:O=1 ins-x:O ins:O lay-x:O lay:O eff-x:O eff:O render:P=1 render:C=1,2 ins-x:C ins:C ins-x:P ins:P",
                "render:O=2 ins-x:O ins:O lay-x:O lay:O eff-x:O eff:O render:P=2 render:C=2,2 ins-x:C ins:C ins-x:P ins:P",
                "render:O=2 render:P=2 render:C=2,2 ref:C lay:C ref:P lay:P eff:C eff:P")));
        }

        [Test]
        public void Given_AHiddenTree_When_ItUpdatesWithAVisibleComponentAndWithItsReveal_Then_OnlyTheRevealRendersItAtOnce()
        {
            // Arrange
            Mount(true, (hidden, v) => V.Fragment(Probe("O", v), Activity(hidden, Probe("P", v, Probe("C", v)))));

            // Act
            Play(
                Both(Set("C", 1), Set("O", 1)),
                Both(Set("C", 2), Show));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:O=0 ins:O ref:O lay:O eff:O render:P=0 render:C=0 ins:C ins:P",
                "render:O=0,1 ins-x:O ins:O lay-x:O lay:O eff-x:O eff:O render:C=0,1 ins-x:C ins:C",
                "render:O=0,1 render:P=0 render:C=0,2 ins-x:C ins:C ref:C lay:C ref:P lay:P eff:C eff:P")));
        }

        [Test]
        public void Given_AShownTree_When_AnUpdateHidesItAndAnotherShowsIt_Then_TheHiddenRenderFollowsOnlyTheHide()
        {
            // Arrange
            Mount(false, (hidden, v) => V.Fragment(Probe("O", v), Activity(hidden, Probe("P", v, Probe("C", v)))));

            // Act
            Play(
                Both(Set("V", 1), Hide),
                Both(Set("V", 2), Show));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:O=0 render:P=0 render:C=0 ins:O ins:C ins:P ref:O lay:O ref:C lay:C ref:P lay:P eff:O eff:C eff:P",
                "render:O=1 ins-x:O ins:O lay-x:O lay-x:P ref-x:P lay-x:C ref-x:C lay:O eff-x:O eff-x:P eff-x:C eff:O render:P=1 render:C=1 ins-x:C ins:C ins-x:P ins:P",
                "render:O=2 render:P=2 render:C=2 ins-x:O ins:O lay-x:O ins-x:C ins:C ins-x:P ins:P lay:O ref:C lay:C ref:P lay:P eff-x:O eff:O eff:C eff:P")));
        }

        [Test]
        public void Given_ATreeMountedHidden_When_ItIsRemoved_Then_OnlyItsInsertionEffectsAreCleanedUp()
        {
            // Arrange
            Mount(true, (hidden, v) => v == 1 ? null : Activity(hidden, Probe("P", 0, Probe("C"))));

            // Act
            Play(
                Set("V", 1));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 render:C=0 ins:C ins:P",
                "ins-x:P ins-x:C")));
        }

        [Test]
        public void Given_AShownTreeThatWasHidden_When_ItIsRemoved_Then_OnlyItsInsertionEffectsAreCleanedUp()
        {
            // Arrange
            Mount(false, (hidden, v) => v == 1 ? null : Activity(hidden, Probe("P", 0, Probe("C"))));

            // Act
            Play(
                Hide,
                Set("V", 1));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 render:C=0 ins:C ins:P ref:C lay:C ref:P lay:P eff:C eff:P",
                "lay-x:P ref-x:P lay-x:C ref-x:C eff-x:P eff-x:C render:P=0 render:C=0",
                "ins-x:P ins-x:C")));
        }

        [Test]
        public void Given_AVisibleTransitionBesideTwoHiddenTrees_When_EachUpdates_Then_TheHiddenOnesRenderTogetherAfterIt()
        {
            // Arrange
            Mount(true, (hidden, _) => V.Fragment(Activity(hidden, Probe("P")), Activity(hidden, Probe("C")), Probe("O")));

            // Act
            Play(
                Both(Set("P", 1), Set("C", 1), InTransition(Set("O", 1))));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:O=0 ins:O ref:O lay:O eff:O render:P=0 render:C=0 ins:P ins:C",
                "render:O=0,1 ins-x:O ins:O lay-x:O lay:O eff-x:O eff:O render:P=0,1 render:C=0,1 ins-x:P ins:P ins-x:C ins:C")));
        }

        [Test]
        public void Given_AMemoizedChild_When_ItIsHiddenAndShown_Then_ItsEffectsMoveWithoutARender()
        {
            // Arrange
            Mount(false, (hidden, _) => Activity(hidden, V.Memo(ProbeRender, new ProbeProps("P", 0, Array.Empty<VNode>()), (_, _) => true)));

            // Act
            Play(
                Hide,
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 ins:P ref:P lay:P eff:P",
                "lay-x:P ref-x:P eff-x:P",
                "ref:P lay:P eff:P")));
        }

        [Test]
        public void Given_ALayoutEffectThatSetsState_When_ItsHiddenTreeIsShown_Then_ItRunsThere()
        {
            // Arrange
            Mount(true, (hidden, _) => Activity(hidden, V.Component(SetsStateInALayoutEffect)));

            // Act
            Play(
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:Lay=0",
                "render:Lay=0 lay:Lay render:Lay=1")));
        }

        [Test]
        public void Given_AHiddenDeferredValue_When_TheValueChanges_Then_ItIsNotDeferredAgain()
        {
            // Arrange
            Mount(true, (hidden, v) => Activity(hidden, V.Component(Defers, v)));

            // Act
            Play(
                Set("V", 1),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:Df=0,0",
                "render:Df=1,1",
                "render:Df=1,1")));
        }

        [Test]
        public void Given_AStoreSubscriber_When_TheStoreChangesWhileItIsHidden_Then_TheShowReadsItAndSubscribes()
        {
            // Arrange
            var store = new Store();
            Mount(false, (hidden, _) => Activity(hidden, V.Component(StoreReader, store)));

            // Act
            Play(
                Hide,
                () => store.Set(1),
                Show,
                () => store.Set(2));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:St=0 sub",
                "unsub render:St=0",
                "",
                "render:St=1 sub",
                "render:St=2")));
        }

        [Test]
        public void Given_AHiddenConsumer_When_ItsContextChanges_Then_ItRendersWhileHiddenAndTheShowOnlyConnectsIt()
        {
            // Arrange
            Mount(true, (hidden, v) => V.Provider(s_context, v, new VNode[] { Activity(hidden, V.Memo(ConsumerRender, 0, (_, _) => true)) }));

            // Act
            Play(
                Set("V", 1),
                InTransition(Set("V", 2)),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:Rd=0 ins:Rd",
                "render:Rd=1 ins-x:Rd ins:Rd",
                "render:Rd=2 ins-x:Rd ins:Rd",
                "lay:Rd eff:Rd")));
        }

        [Test]
        public void Given_NestedActivities_When_TheOuterHidesFirst_Then_TheInnerOneStaysHiddenBehindTheOuterShow()
        {
            // Arrange
            Mount(false, (hidden, v) => Activity(hidden, Probe("P"), Activity(v == 1, Probe("C"))));

            // Act
            Play(
                Hide,
                Set("V", 1),
                Show,
                Set("V", 0));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 render:C=0 ins:P ins:C ref:P lay:P ref:C lay:C eff:P eff:C",
                "lay-x:P ref-x:P lay-x:C ref-x:C eff-x:P eff-x:C render:P=0 render:C=0",
                "render:P=0 render:C=0",
                "render:P=0 ref:P lay:P eff:P render:C=0",
                "render:P=0 render:C=0 ref:C lay:C eff:C")));
        }

        [Test]
        public void Given_NestedActivities_When_TheInnerHidesFirst_Then_ItsShowWaitsForTheOuterOne()
        {
            // Arrange
            Mount(false, (hidden, v) => Activity(hidden, Probe("P"), Activity(v == 1, Probe("C"))));

            // Act
            Play(
                Set("V", 1),
                Hide,
                Set("V", 0),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 render:C=0 ins:P ins:C ref:P lay:P ref:C lay:C eff:P eff:C",
                "render:P=0 lay-x:C ref-x:C eff-x:C render:C=0",
                "lay-x:P ref-x:P eff-x:P render:P=0 render:C=0",
                "render:P=0 render:C=0",
                "render:P=0 render:C=0 ref:P lay:P ref:C lay:C eff:P eff:C")));
        }

        [Test]
        public void Given_NestedActivitiesMountedHidden_When_TheyAreShownInTurn_Then_EachConnectsWithItsOwnShow()
        {
            // Arrange
            Mount(true, (hidden, v) => Activity(hidden, Probe("P"), Activity(v == 0, Probe("C"))));

            // Act
            Play(
                Show,
                Set("V", 1));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 render:C=0 ins:P ins:C",
                "render:P=0 ref:P lay:P eff:P render:C=0",
                "render:P=0 render:C=0 ref:C lay:C eff:C")));
        }

        [Test]
        public void Given_AHiddenKeyedActivity_When_ItMoves_Then_NothingOfItIsTakenDown()
        {
            // Arrange
            Mount(false, (_, v) => v == 0
                    ? V.Fragment(KeyedActivity("a", true, Probe("P")), Keyed("b", "B"), Keyed("e", "E"))
                    : V.Fragment(Keyed("b", "B"), Keyed("e", "E"), KeyedActivity("a", true, Probe("P"))));

            // Act
            Play(
                Set("V", 1));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:B=0 render:E=0 ins:B ins:E ref:B lay:B ref:E lay:E eff:B eff:E render:P=0 ins:P",
                "render:B=0 render:E=0 render:P=0")));
        }

        [Test]
        public void Given_KeyedChildrenOfAHiddenActivity_When_TheyMove_Then_TheShowConnectsThemInTheirNewOrder()
        {
            // Arrange
            Mount(true, (hidden, v) => v == 0
                    ? Activity(hidden, Keyed("x", "x"), Keyed("y", "y"))
                    : Activity(hidden, Keyed("y", "y"), Keyed("x", "x")));

            // Act
            Play(
                Set("V", 1),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:x=0 render:y=0 ins:x ins:y",
                "render:y=0 render:x=0",
                "render:y=0 render:x=0 ref:y lay:y ref:x lay:x eff:y eff:x")));
        }

        [Test]
        public void Given_AHiddenActivity_When_ItsKeyChanges_Then_TheOldOneGoesAheadOfTheNewHiddenRender()
        {
            // Arrange
            Mount(false, (_, v) => KeyedActivity("k" + v, true, Probe("P")));

            // Act
            Play(
                Set("V", 1));

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 ins:P",
                "ins-x:P render:P=0 ins:P")));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_APortalInAnActivity_When_ItIsHiddenUpdatedAndShown_Then_ItsRowsFollowTheActivity()
        {
            // Arrange
            var target = CreatePortalTarget();
            Mount(false, (hidden, v) => Activity(hidden, Probe("P", v), RenderedNode.Portal(target, new VNode[] { Probe("C", v) })));

            // Act
            Play(
                Hide,
                Set("V", 1),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "render:P=0 render:C=0 ins:P ins:C ref:P lay:P ref:C lay:C eff:P eff:C",
                "lay-x:P ref-x:P lay-x:C ref-x:C eff-x:P eff-x:C render:P=0 render:C=0",
                "render:P=1 render:C=1 ins-x:P ins:P ins-x:C ins:C",
                "render:P=1 render:C=1 ref:P lay:P ref:C lay:C eff:P eff:C")));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_APortalAddedToAHiddenActivity_When_ItIsShown_Then_ItConnectsWithTheShow()
        {
            // Arrange
            var target = CreatePortalTarget();
            Mount(true, (hidden, v) => Activity(hidden, v == 0 ? null : RenderedNode.Portal(target, new VNode[] { Probe("C", v) })));

            // Act
            Play(
                Set("V", 1),
                Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps(
                "",
                "render:C=1 ins:C",
                "render:C=1 ref:C lay:C eff:C")));
        }

        [Test]
        public void Given_StrictMode_When_AHiddenTreeIsShown_Then_ItsEffectsRunTwiceAtEachShow()
        {
            // Arrange
            FiberStrictMode.Enabled = true;
            Mount(true, (hidden, _) => Activity(hidden, Probe("P")));

            // Act
            Play(Show, Hide, Show);

            // Assert
            Assert.That(LogWithoutRenders, Is.EqualTo(Steps(
                "ins:P",
                "ref:P lay:P eff:P lay-x:P ref-x:P eff-x:P ref:P lay:P eff:P",
                "lay-x:P ref-x:P eff-x:P",
                "ref:P lay:P eff:P lay-x:P ref-x:P eff-x:P ref:P lay:P eff:P")));
        }

        [Test]
        public void Given_AnImperativeHandle_When_ItIsHiddenAndShown_Then_ItIsClearedAndMadeAgain()
        {
            // Arrange
            var handle = new Ref<object>();
            Mount(false, (hidden, _) => Activity(hidden, V.Component(HandleOwner, handle)));

            // Act
            Play(Hide, Note(() => handle.Current == null ? "cleared" : "set"), Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps("handle", "", "cleared", "handle")));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_APortalInAnActivity_When_ItIsHidden_Then_ItsRowsAreNotDisplayed()
        {
            // Arrange
            var target = CreatePortalTarget();
            Mount(false, (hidden, _) => Activity(hidden, RenderedNode.Portal(target, new VNode[] { V.Label(text: "row") })));
            var shown = RenderedNode.DisplayedTexts(target, "|");

            // Act
            Play(Hide);

            // Assert
            Assert.That(shown + ">" + RenderedNode.DisplayedTexts(target, "|"), Is.EqualTo("row>"));
        }

        [TestFixture]
        internal sealed class UIToolkitOnlyActivities : ActivityEventLogFixture
        {
            public UIToolkitOnlyActivities() : base(EventLogRenderer.UIToolkit)
            {
            }

            private static readonly Dictionary<string, MotionVariant> s_fade = new()
            {
                ["out"] = "opacity-0", ["in"] = "opacity-100",
            };

            private VNode Fading(StyleTransitionConfig transition, params VNode[] children)
                => V.Motion(key: "row", variants: s_fade, initial: "out", animate: "in", exit: "out", transition: transition,
                    onEnterComplete: () => Note(() => "entered")(), children: children);

            // GREEN_ON_BASE(refactor): moving its fixture onto both renderers leaves this case on UI Toolkit.
            [Test]
            public void Given_AMotionMountedHidden_When_ItIsShownAndHiddenAndShown_Then_ItEntersAtEachShow()
            {
                // Arrange
                Mount(true, (hidden, _) => Activity(hidden, Fading(StyleTransitionConfig.None)));

                // Act
                Play(Show, Hide, Show);

                // Assert
                Assert.That(Log, Is.EqualTo(Steps("", "entered", "", "entered")));
            }

            // GREEN_ON_BASE(refactor): moving its fixture onto both renderers leaves this case on UI Toolkit.
            [Test]
            public void Given_APresenceChildLeaving_When_ItsActivityHides_Then_TheExitCompletesThere()
            {
                // Arrange
                Mount(false, (hidden, v) => Activity(hidden, V.AnimatePresence(
                    children: new[] { v == 0 ? Fading(StyleTransition.Fade) : null },
                    onExitComplete: () => Note(() => "exited")())));

                // Act
                Play(Set("V", 1), Hide, Show);

                // Assert
                Assert.That(Log, Is.EqualTo(Steps("", "", "exited", "")));
            }

            // A decision: motion.dev 12.31.3 brings this child back at the show and keeps it.
            // GREEN_ON_BASE(refactor): moving its fixture onto both renderers leaves this case on UI Toolkit.
            [Test]
            public void Given_APresenceChildRemovedWhileHidden_When_ItsActivityShows_Then_ItIsGoneWithoutAnExit()
            {
                // Arrange
                var target = CreatePortalTarget();
                Mount(false, (hidden, v) => Activity(hidden, RenderedNode.Portal(target, new VNode[]
                {
                    V.AnimatePresence(children: new[] { v == 0 ? Fading(StyleTransition.Fade, V.Label(text: "row")) : null }),
                })));
                var shown = RenderedNode.DisplayedTexts(target, "|");

                // Act
                Play(Hide, Set("V", 1), Show);

                // Assert
                Assert.That(shown + ">" + RenderedNode.DisplayedTexts(target, "|"), Is.EqualTo("row>"));
            }
        }
    }
}
