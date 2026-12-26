using System;
using System.Collections;
using System.Reflection;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what a suspend does where no Suspense expansion is on the stack to catch it: in the render a
    /// component's own flush starts.
    /// <list type="bullet">
    /// <item>With no boundary above, the flush does not throw. A resource of the component whose read suspended
    /// the pass resolving retries that pass, an ancestor's included, and every pass on the way that suspended
    /// on that read, a memoized one included; a pass that suspended on another component's read is left alone.
    /// The component whose read suspended renders once in that retry, memoized components that bail between it
    /// and the retried pass included.
    /// The components that rendered ahead of the suspend in the abandoned pass, those it mounted among them, run
    /// no effect and create no handle for that render: the retry does, and a component of theirs that renders
    /// alone before the retry renders with the props it last committed.
    /// The resolve commits nothing ahead of that retry, and a resolve no suspended pass waits on renders
    /// nothing: the pass retried later reads the value without starting the read again. A pass that suspended
    /// commits none of the props it passed, so a later pass renders the component that suspended again, one the
    /// suspended pass first mounted included. A component whose own render suspended before it
    /// reconciled anything shows what it showed before, and a transition whose render suspended stays
    /// pending. A Portal the pass mounted whose child suspended holds none of its children until the retry
    /// mounts them, and the Portals mounted behind it in the same pass do not wait for it. A pass that parked
    /// with rows still to place keeps the rows it placed, and the retry does not create them again.</item>
    /// <item>With a boundary above, that boundary renders again and shows its fallback, a boundary the compiler
    /// memoized included, and the component whose update suspended renders that update inside it, a memoized
    /// one included. The boundary is the nearest above the component whose read suspended, so one that renders
    /// its own Suspense reveals through the boundary above it. A component the boundary had shown keeps its
    /// state offscreen with its layout effects and imperative handle taken down in the commit that shows the
    /// fallback — a pass that never commits it leaves them connected — none of the layout work of the render
    /// that hid it committing, and they come back, the handle created again, when the boundary reveals it; one
    /// first mounted under the fallback runs none of its effects and creates no handle until then.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class SuspendWithoutBoundaryTests
    {
        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_source = null;
            s_setOwn = default;
            s_parentSetKey = default;
            s_innerFiber = null;
            s_outerFiber = null;
            s_innerSetOwn = default;
            s_outerSetTick = default;
            s_outerStart = default;
            s_innerMemoized = false;
            s_unmemoizedChildRenders = 0;
            s_innerShowsLabel = false;
            s_ownerPassiveSetups = 0;
            s_innerPassiveSetups = 0;
            s_innerHandle.Set(null);
            s_innerHandleCreates = 0;
            s_ownerEffectSeen.Clear();
            s_firstMountSetups = 0;
            s_parentFiber = null;
            s_pageSetId = default;
            s_otherSource = null;
            s_readerSetOwn = default;
            s_readerFiber = null;
            s_twoReadersRenders = 0;
            s_indicatorFiber = null;
            s_indicatorStart = default;
            s_selfSetOwn = default;
            s_tickedSetKey = default;
            s_ownKeyRenders = 0;
            s_wholeSetTick = default;
            s_wholeInitialTick = 0;
            s_wholeSiblingSetups = 0;
            s_ownKeySetOther = default;
            s_tickedSetTick = default;
            s_showSetShow = default;
            s_pairSetA = default;
            s_pairSetB = default;
            s_sourceA = null;
            s_sourceB = null;
            s_effectSetOwn = default;
            s_layoutSetups = 0;
            s_layoutCleanups = 0;
            s_readerHandle.Set(null);
            s_siblingSetups = 0;
            s_siblingCleanups = 0;
            s_siblingHostSetTick = default;
            s_handleCreates = 0;
            s_otherHostSetTick = default;
            s_otherSource = null;
            s_mountEffectSetups = 0;
            s_mountInsertionSetups = 0;
            s_mountHostSetShown = default;
            s_mountPassiveSetups = 0;
            s_memoMountPassiveSetups = 0;
            s_memoMountHostSetShown = default;
            s_memoHandle.Set(null);
            s_memoHandleCreates = 0;
            s_nestedHandle.Set(null);
            s_nestedSource = null;
            s_nestedSetOwn = default;
            s_nestedReaderSetOwn = default;
            s_shownSetTick = default;
            s_shownLayoutSetups = 0;
            s_sharedHandle.Set(null);
            s_sharedSource = null;
            s_sharedReaderSetOwn = default;
            s_sharedSetTick = default;
            s_sharedSetShowLater = default;
            s_portalTarget = null;
            s_portalHostSetShown = default;
            s_portalHostEffects = 0;
            s_portalHostSetTick = default;
            s_parkedRowCount = 0;
            s_parkedPortalAt = 0;
            s_parkedReads = 0;
            s_parkedListFiber = null;
            FiberStrictMode.Enabled = false;
        }

        // StrictMode is a global toggle a case below turns on.
        [TearDown]
        public void TearDown() => FiberStrictMode.Enabled = false;

        // GREEN_ON_BASE(characterization): the merge base hides no tree, so a boundary that never suspends leaves
        // its children's layout effects alone. What this pins is that only a hidden fiber is reconnected.
        [Test]
        public void Given_AComponentUnderABoundaryThatNeverSuspended_When_ItsParentRendersAgain_Then_ItsLayoutEffectRunsOnce()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ShownHostRender, key: "shown-host"));

            // Act
            s_shownSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the label is read beside the count, since a parent render that never reached the
            // component runs its effect once as well
            Assert.That((Texts(), s_shownLayoutSetups), Is.EqualTo(("shown:1", 1)),
                "React runs a layout effect with empty dependencies once while its tree stays shown");
        }

        // GREEN_ON_BASE(characterization): the base removes the children the boundary had shown.
        // Read as every label rather than the displayed ones, this reddens on SetPrimaryHidden keeping
        // the handle's and the reader's labels in the tree, hidden.
        [Test]
        public void Given_AHiddenHandleWhoseRefAnotherComponentWroteSince_When_ThePassRendersTheBoundaryStillShowingItsFallback_Then_TheRefKeepsThatHandle()
        {
            // Arrange — the boundary hides the handle; a component outside it then writes the same ref
            using var mounted = V.Mount(_root, V.Component(SharedHandleHostRender, key: "shared-host"));
            s_sharedReaderSetOwn.Invoke(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_sharedSetShowLater.Invoke(true);
            s_sharedSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            s_sharedSetTick.Invoke(2);
            mounted.FlushStateForTest();

            // Assert — the fallback is read beside the ref, since a boundary that revealed would write it too
            Assert.That((_root.DisplayedLabelTexts("|"), s_sharedHandle.Current), Is.EqualTo(("loading|later", "later")),
                "React disconnects a hidden handle once, and leaves the ref to the component that wrote it since");
        }

        [Test]
        public void Given_StrictModeAndAComponentTheBoundaryHidAfterShowingIt_When_TheResourceResolves_Then_ItsLayoutEffectRunsOnce()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(EffectBoundaryHostRender, key: "effect-host"));
            s_effectSetOwn.Invoke(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            FiberStrictMode.Enabled = true;

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That((s_layoutSetups, s_layoutCleanups, Texts()), Is.EqualTo((2, 1, "reader:5")),
                "React's StrictMode double-invokes the effects of a first mount, not of a tree a Suspense reveals");
        }

        [Test]
        public void Given_AComponentFirstMountedBesideAReaderThatSuspends_When_TheBoundaryShowsItsFallbackAndThenReveals_Then_ItsPassiveEffectRunsOnlyOnReveal()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(MountInSuspenseHostRender, key: "mount-host"));
            s_mountHostSetShown.Invoke(true);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            var whileHidden = s_mountPassiveSetups;

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That((whileHidden, s_mountPassiveSetups), Is.EqualTo((0, 1)),
                "React runs no effect of a tree it has not mounted, and runs it on reveal");
        }

        [Test]
        public void Given_AMemoizedComponentFirstMountedBesideAReaderThatSuspends_When_TheRevealBailsOnIt_Then_ItsPassiveEffectRunsOnReveal()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(MemoMountInSuspenseHostRender, key: "memo-mount-host"));
            s_memoMountHostSetShown.Invoke(true);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            var whileHidden = s_memoMountPassiveSetups;

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That((whileHidden, s_memoMountPassiveSetups), Is.EqualTo((0, 1)),
                "React runs the effect a hidden tree held when it reveals it, a component the reveal does not render included");
        }

        [Test]
        public void Given_AMemoizedComponentWithAHandleTheBoundaryHid_When_TheRevealBailsOnIt_Then_ItsHandleIsCreatedAgain()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(MemoHandleBoundaryHostRender, key: "memo-host"));
            s_effectSetOwn.Invoke(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var whileHidden = s_memoHandle.Current;

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That((whileHidden, s_memoHandle.Current, s_memoHandleCreates), Is.EqualTo(((string)null, "memo", 2)),
                "React creates a reconnected handle again, a component the reveal does not render included");
        }

        // GREEN_ON_BASE(characterization): the base removes the children the boundary had shown.
        // Read as every label rather than the displayed ones, this reddens on SetPrimaryHidden keeping
        // the sibling's, the handle's and the reader's labels in the tree, hidden.
        [Test]
        public void Given_AHandleAnInnerBoundaryRevealsInThePassItsOuterBoundaryHides_When_ThatPassCommits_Then_TheHandleIsNotSet()
        {
            // Arrange — the inner boundary hides the handle it had shown; then its read resolves and, in the same
            // pass, a sibling under the outer boundary suspends
            using var mounted = V.Mount(_root, V.Component(NestedBoundaryHostRender, key: "nested-host"));
            s_nestedReaderSetOwn.Invoke(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_nestedSource.TrySetResult(5);
            s_nestedSetOwn.Invoke(1);

            // Act
            mounted.FlushStateForTest();

            // Assert
            Assert.That((_root.DisplayedLabelTexts("|"), s_nestedHandle.Current), Is.EqualTo(("outer-loading", (string)null)),
                "A handle revealed and hidden again in one pass is hidden, as React reconnects nothing it hides");
        }

        [Test]
        public void Given_AShownComponentWithAHandle_When_TheUpdateThatSuspendsItsBoundarySuspendsASiblingOutsideItToo_Then_ItStaysConnected()
        {
            // Arrange — the sibling outside the Suspense has no boundary above, so the update's pass is given up
            // and what the Suspense showed stays on screen
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(OtherSuspendsHostRender, key: "other-host"));

            // Act
            s_otherHostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the handle is read beside the cleanups, since a disconnect that left the handle reads 1 too
            Assert.That((s_siblingCleanups, s_readerHandle.Current), Is.EqualTo((0, "handle")),
                "A Suspense whose fallback never committed hid nothing, so nothing is disconnected");
        }

        [Test]
        public void Given_AComponentFirstMountedBesideAReaderThatSuspends_When_TheBoundaryShowsItsFallbackAndThenReveals_Then_ItsLayoutEffectRunsOnlyOnReveal()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(MountInSuspenseHostRender, key: "mount-host"));
            s_mountHostSetShown.Invoke(true);
            mounted.FlushStateForTest();
            var whileHidden = s_mountEffectSetups;

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That((whileHidden, s_mountEffectSetups, Texts()), Is.EqualTo((0, 1, "mounted|reader:5")),
                "React mounts nothing of a tree a Suspense shows its fallback for, and mounts it on reveal");
        }

        [Test]
        public void Given_AComponentFirstMountedBesideAReaderThatSuspends_When_TheBoundaryShowsItsFallbackAndThenReveals_Then_ItsInsertionEffectRunsOnlyOnReveal()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(MountInSuspenseHostRender, key: "mount-host"));
            s_mountHostSetShown.Invoke(true);
            mounted.FlushStateForTest();
            var whileHidden = s_mountInsertionSetups;

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That((whileHidden, s_mountInsertionSetups), Is.EqualTo((0, 1)),
                "A tree a Suspense shows its fallback for commits nothing until the reveal, which runs its insertion effect once");
        }

        [Test]
        public void Given_AComponentTheBoundaryShowedWithAnImperativeHandle_When_TheBoundaryHidesAndRevealsIt_Then_TheHandleIsTakenDownAndCreatedAgain()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(EffectBoundaryHostRender, key: "effect-host"));
            s_effectSetOwn.Invoke(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var whileHidden = s_readerHandle.Current;

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — the creations are read beside the handle, since writing the old handle back sets it as well
            Assert.That((whileHidden, s_readerHandle.Current, s_handleCreates), Is.EqualTo(((string)null, "handle", 2)),
                "An imperative handle is a layout effect, which React disconnects while hidden and creates again on reveal");
        }

        // GREEN_ON_BASE(characterization): the base removes the children the boundary had shown.
        // Read as every label rather than the displayed ones, this reddens on SetPrimaryHidden keeping
        // the sibling's and the reader's labels in the tree, hidden.
        [Test]
        public void Given_AShownSiblingWhoseLayoutEffectDepsChangeInTheUpdateThatSuspendsTheBoundary_When_ItCommits_Then_TheChangedEffectWaits()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SiblingBoundaryHostRender, key: "sibling-host"));

            // Act — one update changes the sibling's dependency and makes the reader beside it suspend
            s_siblingHostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the cleanup is read beside the setups, since a render that never reached the sibling sets
            // nothing up either
            Assert.That((s_siblingSetups, s_siblingCleanups, _root.DisplayedLabelTexts("|")), Is.EqualTo((1, 1, "loading")),
                "React commits nothing of the render a Suspense hides, the sibling's changed layout effect included");
        }

        // GREEN_ON_BASE(characterization): the base removes the children the boundary had shown.
        // Read as every label rather than the displayed ones, this reddens on SetPrimaryHidden keeping
        // the reader's label in the tree, hidden.
        [Test]
        public void Given_AComponentTheBoundaryShowedWhoseOwnUpdateSuspends_When_TheBoundaryShowsItsFallback_Then_ItsLayoutEffectIsCleanedUp()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(EffectBoundaryHostRender, key: "effect-host"));
            s_effectSetOwn.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — the setup count is folded in, since a mount that ran no layout effect cleans up none
            Assert.That((s_layoutSetups, s_layoutCleanups, _root.DisplayedLabelTexts("|")), Is.EqualTo((1, 1, "loading")),
                "React disconnects the layout effects of a tree a Suspense hides once it has shown it");
        }

        [Test]
        public void Given_AComponentTheBoundaryHidAfterShowingIt_When_TheResourceResolves_Then_ItsLayoutEffectRunsAgain()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(EffectBoundaryHostRender, key: "effect-host"));
            s_effectSetOwn.Invoke(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That((s_layoutSetups, s_layoutCleanups, Texts()), Is.EqualTo((2, 1, "reader:5")),
                "React reconnects the layout effects of the tree a Suspense reveals, whatever their dependencies");
        }

        [Test]
        public void Given_AComponentRenderingItsOwnSuspenseWhoseUpdateSuspendsUnderAnOuterBoundary_When_TheResourceResolves_Then_TheOuterBoundaryRevealsIt()
        {
            // Arrange — the component's own update suspends, and the boundary above it shows its fallback
            using var mounted = V.Mount(_root, V.Component(OuterSuspenseHostRender, key: "outer-host"));
            s_selfSetOwn.Invoke(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("self:5"),
                "React takes the nearest Suspense above the component that suspended, not the one it renders");
        }

        [Test]
        public void Given_AParentUpdateThatSuspendedItsMemoizedChildWithNoBoundary_When_AnotherParentUpdateRendersFirst_Then_NothingCommits()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(TickedHostRender, key: "ticked-host"));
            s_tickedSetKey.Invoke(1);
            mounted.FlushStateForTest();
            var whileSuspended = Texts();

            // Act
            s_tickedSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo(whileSuspended),
                "The later render passes the child its new props again and suspends again, as React keeps the old UI");
        }

        [Test]
        public void Given_AMemoizedComponentWhoseOwnUpdateSuspendedWithNoBoundary_When_ItsParentUpdates_Then_NothingCommits()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(OwnKeyHostRender, key: "own-key-host"));
            s_tickedSetKey.Invoke(1);
            mounted.FlushStateForTest();
            var whileSuspended = Texts();

            // Act
            s_tickedSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo(whileSuspended),
                "The later render renders the child with its own update and suspends again, as React keeps the old UI");
        }

        [Test]
        public void Given_AMemoizedComponentWhoseFirstMountSuspendsWithNoBoundary_When_TheResourceResolves_Then_ItRendersTheValue()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(ShowParentRender, key: "show-parent"));
            s_showSetShow.Invoke(true);
            mounted.FlushStateForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("reader:5|shown:True"),
                "The retried pass renders the component its suspended pass mounted, whose props it never committed");
        }

        [Test]
        public void Given_AReadNoSuspendedPassWaitsOn_When_ItsResourceResolves_Then_ThePassRetriedLaterReadsItsValueWithoutReadingAgain()
        {
            // Arrange — the first update suspends on A's read; the second suspends on B's, ahead of A's
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(PairParentRender, key: "pair-parent"));
            s_pairSetA.Invoke(1);
            mounted.FlushStateForTest();
            s_pairSetB.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            s_sourceA.TrySetResult(5);
            s_sourceB.TrySetResult(7);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("b:7|a:5"),
                "A's resolve renders nothing, and the retry of the pass that suspended on B reads A's value");
        }

        [Test]
        public void Given_AComponentWhoseOwnUpdateSuspendsWithNoBoundary_When_TheResourceResolves_Then_ItRendersTheResolvedValue()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(PlainHostRender, key: "host"));
            s_setOwn.Invoke(1);
            mounted.FlushStateForTest();
            var whileSuspended = Texts();

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert — the suspended reading is folded in, since output that came back only after the resolve
            // would read the same at the end
            Assert.That((whileSuspended, Texts()), Is.EqualTo(("host|child:0", "host|child:5")),
                "The component keeps its previous output while suspended and renders the value once the resource resolves");
        }

        [Test]
        public void Given_AParentUpdateThatSuspendsItsChildWithNoBoundary_When_TheResourceResolves_Then_TheParentsPassIsRetried()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(KeyedParentRender, key: "parent"));
            s_parentSetKey.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("child:5|parent:1"),
                "The resolve retries the parent's pass, which commits the parent's own output with the child's value");
        }

        [Test]
        public void Given_AParentUpdateThatSuspendsItsChildWithNoBoundary_When_TheResourceResolves_Then_NothingCommitsAheadOfTheParentsRetry()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(KeyedParentRender, key: "parent"));
            s_parentSetKey.Invoke(1);
            mounted.FlushStateForTest();
            var whileSuspended = Texts();

            // Act
            s_source.TrySetResult(5);

            // Assert
            Assert.That(Texts(), Is.EqualTo(whileSuspended),
                "The resolve asks for the parent's pass instead of committing the child's value beside the parent's old output");
        }

        [Test]
        public void Given_AParentPassRetriedAfterItsChildSuspended_When_TheRetryHasRendered_Then_TheParentIsNoLongerMarkedSuspended()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(KeyedParentRender, key: "parent"));
            s_parentSetKey.Invoke(1);
            mounted.FlushStateForTest();
            var markedWhileSuspended = MarkedSuspended(s_parentFiber);

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert — the retried output is folded in, since a mark that never went up reads false as well
            Assert.That((markedWhileSuspended, Texts(), MarkedSuspended(s_parentFiber)),
                Is.EqualTo((true, "child:5|parent:1", false)),
                "The retry takes down the mark that routed the resolve to the parent's pass");
        }

        [Test]
        public void Given_AChildPassAndThenItsParentsPassSuspendedOnOneResource_When_TheResourceResolves_Then_TheParentsPassIsRetried()
        {
            // Arrange — the child's own update suspends first, then the parent's pass reaches the same child and
            // suspends too, so both passes are marked; the parent's label sits after the child
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(OuterPassRender, key: "outer"));
            s_innerSetOwn.Invoke(1);
            FiberWorkLoop.FlushState(s_innerFiber);
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("child:5|outer:1"),
                "The resolve retries the outermost pass that suspended, which renders the inner one's too");
        }

        // GREEN_ON_BASE(characterization): the base builds the element again on every render and so reaches the child.
        // This pins that a parent handing the element back still reaches a child whose own pass suspended.
        [Test]
        public void Given_AChildPassSuspendedUnderAnElementTheParentHandsBack_When_TheParentsPassRuns_Then_ItReachesTheChildAndSuspendsToo()
        {
            // Arrange — the parent's compiler hands back the element holding the child, so only the child's own
            // suspended pass sends this pass into it
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(WrappedOuterPassRender, key: "outer"));
            s_innerSetOwn.Invoke(1);
            FiberWorkLoop.FlushState(s_innerFiber);

            // Act
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);

            // Assert — the parent's pass suspends with the child, so its label keeps the old tick
            Assert.That(Texts(), Is.EqualTo("child:0|outer:0"),
                "The parent's pass reaches the child whose own pass suspended, and suspends with it");
        }

        // GREEN_ON_BASE(characterization): the base renders the wrapper again on every render and so reaches the child.
        // This pins that a wrapper handed back, which renders nothing, still lets the pass reach that child.
        [Test]
        public void Given_AChildPassSuspendedUnderAComponentTheParentHandsBack_When_TheParentsPassRuns_Then_ItReachesTheChildAndSuspendsToo()
        {
            // Arrange — the parent's compiler hands back the component wrapping the child, which renders nothing
            // in this pass, so only the child's own suspended pass sends this pass into the wrapper's output
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(BailedWrapOuterPassRender, key: "outer"));
            s_innerSetOwn.Invoke(1);
            FiberWorkLoop.FlushState(s_innerFiber);

            // Act
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);

            // Assert — the parent's pass suspends with the child, so its label keeps the old tick
            Assert.That(Texts(), Is.EqualTo("child:0|outer:0"),
                "The parent's pass reaches the child whose own pass suspended, and suspends with it");
        }

        // GREEN_ON_BASE(characterization): the base builds the keyed row again on every render and so reaches the child.
        // This pins the keyed diff's linear head, which patches a row handed back by instance there.
        [Test]
        public void Given_AChildPassSuspendedUnderAKeyedRowKeptAtTheHead_When_TheParentsPassRuns_Then_ItReachesTheChildAndSuspendsToo()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_keyedRowMoved = false;
            using var mounted = V.Mount(_root, V.Component(KeyedHeadOuterPassRender, key: "outer"));
            s_innerSetOwn.Invoke(1);
            FiberWorkLoop.FlushState(s_innerFiber);

            // Act — the tail row is replaced, so the linear head reaches the kept row
            s_keyedRowMoved = true;
            s_outerFiber.ScheduleRerenderForTest(FiberUpdatePriority.Normal);
            FiberWorkLoop.FlushState(s_outerFiber);

            // Assert — the parent's pass suspends with the child, so its rows stay as they were
            Assert.That(Texts(), Is.EqualTo("child:0|b"),
                "The parent's pass reaches the child whose own pass suspended, and suspends with it");
        }

        // GREEN_ON_BASE(characterization): the base builds the keyed row again on every render and so reaches the child.
        // This pins the keyed diff's matched tail, which patches a row handed back by instance there.
        [Test]
        public void Given_AChildPassSuspendedUnderAKeyedRowKeptAtTheTail_When_TheParentsPassRuns_Then_ItReachesTheChildAndSuspendsToo()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_keyedRowMoved = false;
            using var mounted = V.Mount(_root, V.Component(KeyedTailOuterPassRender, key: "outer"));
            s_innerSetOwn.Invoke(1);
            FiberWorkLoop.FlushState(s_innerFiber);

            // Act — a row is inserted ahead, so the matched tail reaches the kept row
            s_keyedRowMoved = true;
            s_outerFiber.ScheduleRerenderForTest(FiberUpdatePriority.Normal);
            FiberWorkLoop.FlushState(s_outerFiber);

            // Assert — the parent's pass suspends with the child, so its rows stay as they were
            Assert.That(Texts(), Is.EqualTo("child:0"),
                "The parent's pass reaches the child whose own pass suspended, and suspends with it");
        }

        // GREEN_ON_BASE(characterization): the base builds the keyed row again on every render and so reaches the child.
        // This pins the time-sliced keyed diff's linear head, which patches a row handed back by instance there.
        [Test]
        public void Given_AChildPassSuspendedUnderAKeyedRowKeptAtTheHead_When_TheParentsTimeSlicedPassRuns_Then_ItReachesTheChildAndSuspendsToo()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_keyedRowMoved = false;
            using var mounted = V.Mount(_root, V.Component(KeyedHeadOuterPassRender, key: "outer"));
            s_innerSetOwn.Invoke(1);
            FiberWorkLoop.FlushState(s_innerFiber);

            // Act — a Transition-lane render takes the time-sliced keyed diff
            s_keyedRowMoved = true;
            s_outerFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            s_outerFiber.FlushStateWithTinyBudgetForTest();
            s_outerFiber.DrainTimeSlicedReconcileForTest();

            // Assert — the parent's pass suspends with the child, so its rows stay as they were
            Assert.That(Texts(), Is.EqualTo("child:0|b"),
                "The parent's pass reaches the child whose own pass suspended, and suspends with it");
        }

        [Test]
        public void Given_AMemoizedChildPassAndThenItsParentsPassSuspendedOnOneResource_When_TheResourceResolves_Then_BothPassesAreRetried()
        {
            // Arrange — as above, with the inner component memoized on the outer tick, so the outer retry alone
            // would bail on it
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_innerMemoized = true;
            using var mounted = V.Mount(_root, V.Component(OuterPassRender, key: "outer"));
            s_innerSetOwn.Invoke(1);
            FiberWorkLoop.FlushState(s_innerFiber);
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("child:5|outer:1"),
                "Every pass that suspended on the resource is retried, a memoized inner one included");
        }

        // GREEN_ON_BASE(characterization): the merge base already renders the reader through the chain; this pins
        // that it still does with the reader asked for by the retry rather than reached by the patch.
        [Test]
        public void Given_AnUpdateThatSuspendedTheReaderBelowTwoMemoizedComponentsWithNoBoundary_When_TheResourceResolves_Then_TheReaderRendersTheValue()
        {
            // Arrange — the outer tick reaches the reader through both memoized layers
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(OuterMemoizedChainRender, key: "outer"));
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("child:5|outer:1"),
                "The retry reaches the reader through memoized components that bail, however many there are");
        }

        // GREEN_ON_BASE(characterization): the merge base renders the reader once on a retry; the reader's own
        // request must not add a second render.
        [Test]
        public void Given_AReaderBelowTwoMemoizedComponentsWhoseAncestorsPassSuspended_When_TheImmediateTierDrainsTheRetry_Then_TheReaderRendersOnce()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(OuterMemoizedChainRender, key: "outer"));
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);
            var rendersBefore = s_unmemoizedChildRenders;

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(s_unmemoizedChildRenders - rendersBefore, Is.EqualTo(1),
                "The reader renders once per retry commit, as React renders it");
        }

        [Test]
        public void Given_AMemoizedComponentWhoseEffectDepsChangedInAPassThatSuspendedBelowIt_When_TheResourceResolves_Then_TheEffectRunsOnlyWithTheRetry()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(OuterOwnStateRender, key: "outer"));
            mounted.FlushEffectsForTest();
            s_innerSetOwn.Invoke(1);
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);
            mounted.FlushEffectsForTest();
            var whileSuspended = s_innerPassiveSetups;

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That((whileSuspended, s_innerPassiveSetups), Is.EqualTo((1, 2)),
                "React runs no effect of a render it gave up, and runs the one its deps changed for when the retry commits");
        }

        [Test]
        public void Given_AMemoizedComponentWhoseHandleDepsChangedInAPassThatSuspendedBelowIt_When_TheResourceResolves_Then_TheHandleIsCreatedOnlyWithTheRetry()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(OuterOwnStateRender, key: "outer"));
            s_innerSetOwn.Invoke(1);
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);
            var whileSuspended = s_innerHandleCreates;

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That((whileSuspended, s_innerHandleCreates), Is.EqualTo((1, 2)),
                "React creates the handle of a render it commits, and none for one it gave up");
        }

        [Test]
        public void Given_AComponentWhoseFirstRenderSuspendedAndASiblingThatSuspendsInTheRetry_When_TheSecondResourceResolves_Then_ItsEffectRunsOnlyWithTheCommit()
        {
            // Arrange — A suspended on its first render, so its render count is still zero when the retry renders it
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(FirstMountParentRender, key: "first-mount"));
            s_firstMountSetShow.Invoke(true);
            mounted.FlushStateForTest();
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            var whileSuspended = s_firstMountSetups;

            // Act
            s_otherSource.TrySetResult(7);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That((whileSuspended, s_firstMountSetups, Texts()), Is.EqualTo((0, 1, "a:5|b:7")),
                "The retry that suspends again commits none of what A rendered, a first render included");
        }

        [Test]
        public void Given_AnEffectPendingFromAnEarlierCommit_When_ARenderThatSuspendsRegistersItAgain_Then_TheEarlierClosureRuns()
        {
            // Arrange — the mount's passive effect has not run when the update renders
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(EffectOwnerRender, key: "effect-owner"));
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);
            mounted.FlushEffectsForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(string.Join("|", s_ownerEffectSeen), Is.EqualTo("0|1"),
                "The pending effect runs the closure of the render that committed it, and the retry runs its own");
        }

        [Test]
        public void Given_AnUpdateThatSuspendedItsOwnReaderWithNoBoundary_When_TheResourceResolves_Then_TheEffectTheUpdateQueuedRuns()
        {
            // Arrange — the component renders, and its effect deps change, before the reader below it suspends
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(EffectOwnerRender, key: "effect-owner"));
            mounted.FlushEffectsForTest();
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert — the label is read beside the count, since an effect that ran with no commit would count too
            Assert.That((Texts(), s_ownerPassiveSetups), Is.EqualTo(("child:5|owner:1", 2)),
                "An effect whose deps changed in a render that was given up runs when the retry commits");
        }

        [Test]
        public void Given_ATransitionThatSuspendedBelowAMemoizedComponent_When_ThatComponentRendersAloneBeforeTheResolve_Then_ItRendersWithThePropsItLastCommitted()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_innerShowsLabel = true;
            using var mounted = V.Mount(_root, V.Component(OuterMemoizedChainRender, key: "outer"));
            s_outerStart.Invoke(() => s_outerSetTick.Invoke(1));
            mounted.FlushStateForTest();

            // Act — the component's own urgent update, which leaves the suspended transition waiting
            s_innerSetOwn.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("child:0|inner:0:1|outer:0"),
                "A render of the component alone uses the props the pass that was given up never committed");
        }

        // GREEN_ON_BASE(characterization): the base removes the children the boundary had shown.
        // Read as every label rather than the displayed ones, this reddens on SetPrimaryHidden keeping
        // the child's label in the tree, hidden.
        [Test]
        public void Given_AResolvedBoundaryWhoseChildsOwnUpdateSuspends_When_TheImmediateTierDrains_Then_TheBoundaryShowsItsFallback()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(BoundaryHostRender, key: "boundary-host"));
            var beforeTheUpdate = _root.DisplayedLabelTexts("|");
            s_setOwn.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That((beforeTheUpdate, _root.DisplayedLabelTexts("|")), Is.EqualTo(("host|child:0", "host|loading")),
                "The boundary above a component whose own update suspends renders again and shows its fallback");
        }

        // GREEN_ON_BASE(characterization): the base removes the children the boundary had shown.
        // Read as every label rather than the displayed ones, this reddens on SetPrimaryHidden keeping
        // the child's label in the tree, hidden.
        [Test]
        public void Given_ACompilerMemoizedBoundaryWhoseChildsOwnUpdateSuspends_When_TheImmediateTierDrains_Then_TheBoundaryShowsItsFallback()
        {
            // Arrange — the boundary's prop is unchanged, so its memo cache still holds the tree it showed
            using var mounted = V.Mount(_root, V.Component(PropBoundaryHostRender, 0, key: "prop-boundary-host"));
            s_setOwn.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(_root.DisplayedLabelTexts("|"), Is.EqualTo("host|loading"),
                "A boundary whose inputs are unchanged still renders again and shows its fallback");
        }

        [Test]
        public void Given_ATransitionWhoseUpdateSuspendsWithNoBoundary_When_ItsLaneHasDrained_Then_ItIsStillPending()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(IndicatorHostRender, key: "indicator-host"));
            s_indicatorStart.Invoke(() => s_setOwn.Invoke(1));

            // Act — the flush renders the transition's update, on the lane it was queued on
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_indicatorFiber.IsTransitionPending, Is.True,
                "A transition whose render suspended has not committed, so React keeps isPending lit");
        }

        // GREEN_ON_BASE(characterization): the base bails the memoized component on its equal props. Drop the
        // RendersSuspendedLane term of ComponentRegistry.OwesRender and the component renders again.
        [Test]
        public void Given_AMemoizedComponentWhoseTransitionSuspendedWithNoBoundary_When_ItsParentUpdatesUrgently_Then_ItDoesNotRender()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(TransitionKeyHostRender, key: "transition-host"));
            s_indicatorStart.Invoke(() => s_tickedSetKey.Invoke(1));
            mounted.FlushStateForTest();
            var renders = s_ownKeyRenders;

            // Act
            s_tickedSetTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — the count is read only beside the parent's new label, since a parent that never rendered renders
            // no child
            Assert.That(_root.Q<Label>("parent").text == "parent:1" ? s_ownKeyRenders - renders : -1, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): as the case above, for a boundary that keeps its content.
        [Test]
        public void Given_AMemoizedComponentWhoseTransitionSuspendedUnderARevealedBoundary_When_ItsParentUpdatesUrgently_Then_ItDoesNotRender()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RevealedKeyHostRender, key: "revealed-host"));
            s_indicatorStart.Invoke(() => s_tickedSetKey.Invoke(1));
            mounted.FlushStateForTest();
            var renders = s_ownKeyRenders;

            // Act
            s_tickedSetTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(_root.Q<Label>("parent").text == "parent:1" ? s_ownKeyRenders - renders : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_AMemoizedComponentWhoseTransitionSuspendedWithNoBoundary_When_ItsParentUpdatesInATransition_Then_NothingCommits()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(TransitionKeyHostRender, key: "transition-host"));
            s_indicatorStart.Invoke(() => s_tickedSetKey.Invoke(1));
            mounted.FlushStateForTest();

            // Act
            s_indicatorStart.Invoke(() => s_tickedSetTick.Invoke(1));
            mounted.FlushStateForTest();

            // Assert
            Assert.That(_root.Q<Label>("parent").text, Is.EqualTo("parent:0"));
        }

        [Test]
        public void Given_AMemoizedComponentSuspendedUrgentlyAndThenInATransition_When_ItsParentUpdatesUrgently_Then_NothingCommits()
        {
            // Arrange — the transition's render folds the urgent update too, and suspends on it again
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(TransitionKeyHostRender, key: "transition-host"));
            s_tickedSetKey.Invoke(1);
            mounted.FlushStateForTest();
            s_indicatorStart.Invoke(() => s_ownKeySetOther.Invoke(1));
            mounted.FlushStateForTest();

            // Act
            s_tickedSetTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(_root.Q<Label>("parent").text, Is.EqualTo("parent:0"));
        }

        [Test]
        public void Given_AMemoizedComponentUnderABoundaryWhoseOwnUpdateSuspends_When_TheResourceResolves_Then_ItShowsTheUpdateWithTheValue()
        {
            // Arrange — the boundary's walk reaches the memoized page with equal props, so only a page left dirty
            // renders its update there
            using var mounted = V.Mount(_root, V.Component(PageBoundaryHostRender, key: "page-host"));
            s_pageSetId.Invoke(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("page:1|child:5"),
                "The boundary's render renders the page's update, whose read then resolves");
        }

        [Test]
        public void Given_APassSuspendedOnOneReadAndAnotherComponentsOwnPassSuspended_When_TheOtherResourceResolves_Then_NothingCommitsAheadOfTheFirstRead()
        {
            // Arrange — the reader's own pass suspends first, then the outer pass suspends on the other read ahead
            // of it
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(TwoReadersRender, key: "two-readers"));
            s_readerSetOwn.Invoke(1);
            FiberWorkLoop.FlushState(s_readerFiber);
            s_outerSetTick.Invoke(1);
            FiberWorkLoop.FlushState(s_outerFiber);
            var rendersBefore = s_twoReadersRenders;

            // Act
            s_otherSource.TrySetResult(7);
            mounted.FlushStateForTest();

            // Assert — the render count tells a retry that suspended again from a resolve that retried nothing
            Assert.That($"{s_twoReadersRenders - rendersBefore} {Texts()}", Is.EqualTo("1 child:0|reader:0|outer:0"),
                "Both updates render together, so neither commits while one of them still waits");
        }

        [Test]
        public void Given_AnUpdateThatMountsAPortalWhoseChildSuspendsWithNoBoundary_When_TheResourceResolves_Then_TheChildRendersInThePortalAndTheHostsEffectRunsWithTheRetry()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            using var mounted = V.Mount(_root, V.Component(PortalHostRender, key: "portal-host"));
            _root.Add(s_portalTarget);
            mounted.FlushEffectsForTest();
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            var whileSuspended = s_portalHostEffects;

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That((whileSuspended, s_portalHostEffects, Texts()), Is.EqualTo((1, 2, "child:5")),
                "The retry mounts the child the Portal's mount suspended on, and runs the effect whose deps changed once");
        }

        [Test]
        public void Given_AnUpdateThatMountsAPortalWhoseChildSuspendsWithNoBoundary_When_TheResourceResolves_Then_TheHostHoldsOnePlaceholderForThePortal()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            using var mounted = V.Mount(_root, V.Component(PortalHostRender, key: "portal-host"));
            _root.Add(s_portalTarget);
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(_root.Q<VisualElement>("portal-host").childCount, Is.EqualTo(1),
                "The retry patches the placeholder the suspended pass left, where one that diffed from the older tree would add a second");
        }

        [Test]
        public void Given_APortalWhoseChildSuspendsAheadOfAnotherOnTheSameTarget_When_TheMountingPassEnds_Then_TheOtherPortalHasMounted()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            using var mounted = V.Mount(_root, V.Component(TwoPortalsHostRender, key: "two-portals-host"));
            _root.Add(s_portalTarget);

            // Act
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(NamesOf(s_portalTarget), Is.EqualTo("second-a"),
                "The suspended Portal holds nothing, and the one queued behind it mounts as it would have");
        }

        [Test]
        public void Given_APortalWhoseChildSuspendsAheadOfAnotherOnTheSameTarget_When_TheResourceResolves_Then_TheRetryMountsThePortalsOwnRowsAheadOfTheOthers()
        {
            // Arrange — the other Portal's row sits where the suspended one's range starts
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            using var mounted = V.Mount(_root, V.Component(TwoPortalsHostRender, key: "two-portals-host"));
            _root.Add(s_portalTarget);
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(NamesOf(s_portalTarget), Is.EqualTo("first-a|child:5|second-a"),
                "The retry builds the first Portal's rows rather than patching them onto the row of the one beside it");
        }

        [Test]
        public void Given_APortalWhoseHostChildrenAreHalfMountedWhenOneSuspends_When_TheMountingPassEnds_Then_TheTargetHoldsNoneOfThem()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            using var mounted = V.Mount(_root, V.Component(PartialPortalHostRender, key: "partial-portal-host"));
            _root.Add(s_portalTarget);

            // Act
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_portalTarget.childCount, Is.EqualTo(0),
                "A row the mount inserted ahead of the child that suspended is taken back, since the Portal is recorded as holding none");
        }

        [Test]
        public void Given_APortalWhoseChildSuspendsAgainInTheRetryAfterInsertingARow_When_TheSecondResourceResolves_Then_TheTargetHoldsEachRowOnce()
        {
            // Arrange — the first row mounts in the retry, and the child behind it reads a second resource
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            s_sourceB = new VelvetTaskCompletionSource<int>();
            using var mounted = V.Mount(_root, V.Component(ChainedPortalHostRender, key: "chained-portal-host"));
            _root.Add(s_portalTarget);
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();
            s_sourceA.TrySetResult(5);
            mounted.FlushStateForTest();

            // Act
            s_sourceB.TrySetResult(7);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(NamesOf(s_portalTarget), Is.EqualTo("first-a|second-a"),
                "A patch that unwound takes back the rows it inserted, so the next one does not create them beside the stale ones");
        }

        [Test]
        public void Given_APortalWhoseChildSuspendsAgainInTheRetryAfterInsertingARow_When_TheFirstResourceResolves_Then_TheTargetHoldsNoRow()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            s_sourceB = new VelvetTaskCompletionSource<int>();
            using var mounted = V.Mount(_root, V.Component(ChainedPortalHostRender, key: "chained-portal-host"));
            _root.Add(s_portalTarget);
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();

            // Act
            s_sourceA.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_portalTarget.childCount, Is.EqualTo(0),
                "The retry that suspended on the second resource leaves the Portal holding none of its children, as the mount did");
        }

        [Test]
        public void Given_APortalWhoseHostChildrenMountedInTheRetry_When_TheHostRendersAgain_Then_TheTargetHoldsEachRowOnce()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            using var mounted = V.Mount(_root, V.Component(TickedElementPortalHostRender, key: "ticked-portal-host"));
            _root.Add(s_portalTarget);
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();
            s_sourceA.TrySetResult(5);
            mounted.FlushStateForTest();

            // Act
            s_portalHostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(NamesOf(s_portalTarget), Is.EqualTo("first-a|second-a"),
                "Once the retry has mounted the children the Portal is patched from them, not from nothing");
        }

        [Test]
        public void Given_APortalWhoseComponentChildMountedInTheRetry_When_TheHostRendersAgain_Then_TheTargetHoldsEachRowOnce()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            using var mounted = V.Mount(_root, V.Component(TickedComponentPortalHostRender, key: "ticked-portal-host"));
            _root.Add(s_portalTarget);
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Act
            s_portalHostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(NamesOf(s_portalTarget), Is.EqualTo("first-a|child:5"),
                "Once the retry has mounted the children the Portal is patched from them, not from nothing");
        }

        [Test]
        public void Given_APortalWhoseChildSuspendsInAnUpdateUnderABoundary_When_TheResourceResolves_Then_TheTargetHoldsTheChildOnce()
        {
            // Arrange
            s_portalTarget = new VisualElement { name = "portal-target" };
            using var mounted = V.Mount(_root, V.Component(BoundaryPortalHostRender, key: "boundary-portal-host"));
            _root.Add(s_portalTarget);
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(NamesOf(s_portalTarget), Is.EqualTo("child:5"),
                "The boundary retries the host, which patches the Portal the suspended pass left holding none of its children");
        }

        [Test]
        public void Given_APortalWhoseChildSuspendsInAHostElementItCreates_When_TheFirstResourceResolvesAndTheRetrySuspendsAgain_Then_OnlyTheLatestAttemptsReaderIsRegistered()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            s_sourceB = new VelvetTaskCompletionSource<int>();
            using var mounted = V.Mount(_root, V.Component(ChainedPortalHostRender, key: "chained-portal-host"));
            _root.Add(s_portalTarget);
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();

            // Act
            s_sourceA.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(RegisteredFibersMountedOnElementsNamed(mounted, "second-a", "reader"), Is.EqualTo(1),
                "Each attempt creates the host element again, so the fiber of the attempt whose read resolved is released with it");
        }

        [Test]
        public void Given_AComponentBesideTheReaderInTheHostElement_When_TheFirstResourceResolvesAndTheRetrySuspendsAgain_Then_NoAbandonedAttemptsSiblingIsRegistered()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            s_sourceB = new VelvetTaskCompletionSource<int>();
            using var mounted = V.Mount(_root, V.Component(SiblingPortalHostRender, key: "chained-portal-host"));
            _root.Add(s_portalTarget);
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();

            // Act
            s_sourceA.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(RegisteredFibersMountedOnElementsNamed(mounted, "second-a", "sibling"), Is.EqualTo(0),
                "Both attempts suspended, and the sibling mounted ahead of the reader is released as each is given up");
        }

        [Test]
        public void Given_AComponentAboveTheReaderInTheHostElement_When_TheFirstResourceResolvesAndTheRetrySuspendsAgain_Then_OnlyTheLatestAttemptsComponentIsRegistered()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            s_sourceB = new VelvetTaskCompletionSource<int>();
            using var mounted = V.Mount(_root, V.Component(NestedPortalHostRender, key: "chained-portal-host"));
            _root.Add(s_portalTarget);
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();

            // Act
            s_sourceA.TrySetResult(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(RegisteredFibersMountedOnElementsNamed(mounted, "second-a", "wrapper"), Is.EqualTo(1),
                "The reader mounts under an element the component creates, so the component is reached through its parent chain and released with the reader");
        }

        [Test]
        public void Given_AParkedPassWhoseMountedPortalChildSuspendsWithNoBoundary_When_TheResourceResolves_Then_TheHostHoldsEachRowOnceAndThePortalHoldsTheChild()
        {
            // Arrange — the budget runs out after the Portal row, and the drain that mounts the Portal follows the
            // last slice
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            using var mounted = V.Mount(_root, V.Component(ParkedListRender, key: "parked-list"));
            var fiber = s_parkedListFiber;
            s_parkedRowCount = 41;
            fiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            fiber.FlushStateWithTinyBudgetForTest();
            var parked = fiber.HasPendingReconcileWorkForTest();
            fiber.DrainTimeSlicedReconcileForTest();

            // Act
            s_sourceA.TrySetResult(5);
            mounted.FlushStateForTest();
            fiber.DrainTimeSlicedReconcileForTest();

            // Assert
            Assert.That((parked, _root.childCount, NamesOf(s_portalTarget)), Is.EqualTo((true, 41, "child:5")),
                "The retry diffs from the tree whose rows the parked pass placed, rather than placing them again");
        }

        [Test]
        public void Given_ATimeSlicedPassWhoseLaterSliceParksAndThenSuspendsInThePortalDrain_When_TheSliceEnds_Then_TheParkedPassStillHoldsItsBaseline()
        {
            // Arrange — the Portal is the twenty-first row, so a slice that has placed it parks with rows behind it
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            s_parkedRowCount = 1;
            s_parkedPortalAt = -1;
            using var mounted = V.Mount(_root, V.Component(ParkedListRender, key: "parked-list"));
            var fiber = s_parkedListFiber;
            s_parkedRowCount = 41;
            s_parkedPortalAt = 20;
            fiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            fiber.FlushStateWithTinyBudgetForTest();

            // Act — resumes until the slice whose drain mounted the Portal's reader
            for (var slices = 0; slices < 100 && fiber.HasPendingReconcileWorkForTest() && s_parkedReads == 0; slices++)
            {
                FiberWorkLoop.ContinueReconcile(fiber);
            }

            // Assert
            Assert.That((fiber.HasPendingReconcileWorkForTest(), fiber.PendingOldTree != null), Is.EqualTo((true, true)),
                "The rows the parked pass has yet to place diff against its baseline, which is not returned to the pool while they wait");
        }

        [Test]
        public void Given_AParkedPassTheSuspendedPortalDrainAbandoned_When_ItsScheduledResumeRuns_Then_ItPlacesNoRow()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            s_parkedRowCount = 1;
            s_parkedPortalAt = -1;
            using var mounted = V.Mount(_root, V.Component(ParkedListRender, key: "parked-list"));
            var fiber = s_parkedListFiber;
            s_parkedRowCount = 41;
            s_parkedPortalAt = 0;
            fiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            fiber.FlushStateWithTinyBudgetForTest();
            var rowsBefore = _root.childCount;

            // Act
            FiberWorkLoop.ContinueReconcile(fiber);

            // Assert
            Assert.That(_root.childCount - rowsBefore, Is.EqualTo(0),
                "A pass that suspended commits nothing more until its retry, and the resume would place rows of a tree no commit has reached");
        }

        // GREEN_ON_BASE(characterization): the merge base already shows the fallback when a Suspense is above the host.
        // This pins that the boundary path, which the discard of an abandoned mount skips, still shows it.
        [Test]
        public void Given_ASuspenseAboveAHostWhoseUpdateMountsAPortalElementWhoseChildSuspends_When_TheBoundaryHasRendered_Then_ItShowsItsFallback()
        {
            // Arrange
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            using var mounted = V.Mount(_root, V.Component(BoundaryElementPortalHostRender, key: "boundary-element-portal-host"));
            var beforeTheUpdate = _root.DisplayedLabelTexts("|");
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That((beforeTheUpdate, _root.DisplayedLabelTexts("|")), Is.EqualTo(("host", "host|loading")),
                "A suspend with a Suspense above the reader is the boundary's to show, whichever element the mount that suspended was creating");
        }

        // GREEN_ON_BASE(characterization): the merge base already reveals the content when the resource resolves.
        // This pins that the reveal mounts it into the Portal, which the discard of an abandoned mount skipped.
        [Test]
        public void Given_ASuspenseAboveAHostWhoseUpdateMountsAPortalElementWhoseChildSuspends_When_TheResourceResolves_Then_TheBoundaryRevealsTheContent()
        {
            // Arrange
            using var mounted = MountAndSuspendUnderTheBoundary();

            // Act
            s_sourceA.TrySetResult(5);
            SettleBoundaryPasses(mounted);

            // Assert
            Assert.That(LabelTextsIn(s_portalTarget), Is.EqualTo("sibling|stable:5"),
                "The boundary's reveal creates the host element again with the resolved value, beside the component that mounted ahead of the reader");
        }

        [Test]
        public void Given_ASuspenseAboveAHostWhoseUpdateMountsAPortalElementWhoseChildSuspends_When_TheResourceResolves_Then_OneReaderIsRegistered()
        {
            // Arrange
            using var mounted = MountAndSuspendUnderTheBoundary();

            // Act
            s_sourceA.TrySetResult(5);
            SettleBoundaryPasses(mounted);

            // Assert
            Assert.That(RegisteredFibersMountedOnElementsNamed(mounted, "second-a", "reader"), Is.EqualTo(1),
                "Under a Suspense the abandoned attempt is the boundary's to release, and what the resolve leaves registered is the reveal's reader alone");
        }

        [Test]
        public void Given_ASuspenseAboveAHostWhoseUpdateMountsAPortalElementWhoseChildSuspends_When_TheResourceResolves_Then_OneSiblingIsRegistered()
        {
            // Arrange
            using var mounted = MountAndSuspendUnderTheBoundary();

            // Act
            s_sourceA.TrySetResult(5);
            SettleBoundaryPasses(mounted);

            // Assert
            Assert.That(RegisteredFibersMountedOnElementsNamed(mounted, "second-a", "sibling"), Is.EqualTo(1),
                "The sibling of the attempt that suspended is neither disposed ahead of the reveal nor left registered beside the reveal's");
        }

        [Test]
        public void Given_AnErrorBoundaryBetweenASuspenseAndTheReaderOfAnAbandonedMount_When_TheResourceResolves_Then_OneReaderIsRegistered()
        {
            // Arrange
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            using var mounted = V.Mount(_root, V.Component(BoundaryErrorBoundaryHostRender, key: "boundary-error-boundary-host"));
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_sourceA.TrySetResult(5);
            SettleBoundaryPasses(mounted);

            // Assert
            Assert.That(RegisteredFibersMountedOnElementsNamed(mounted, "second-a", "reader"), Is.EqualTo(1),
                "An error boundary between the Suspense and the reader does not keep the abandoned attempt's reader registered beside the reveal's");
        }

        private MountedTree MountAndSuspendUnderTheBoundary()
        {
            s_portalTarget = new VisualElement { name = "portal-target" };
            s_sourceA = new VelvetTaskCompletionSource<int>();
            var mounted = V.Mount(_root, V.Component(BoundaryElementPortalHostRender, key: "boundary-element-portal-host"));
            s_portalHostSetShown.Invoke(true);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            return mounted;
        }

        // A reveal takes the boundary's render and the retried host's, which one flush of the tree may order either way.
        private static void SettleBoundaryPasses(MountedTree mounted)
        {
            for (var pass = 0; pass < 4; pass++)
            {
                mounted.FlushStateForTest();
                mounted.GetSchedulerForTest().DrainImmediateForTest();
            }
        }

        private static string LabelTextsIn(VisualElement element)
            => string.Join("|", element.Query<Label>().ToList().Select(label => label.text));

        private static int s_parkedRowCount;
        private static int s_parkedPortalAt;
        private static int s_parkedReads;
        private static ComponentFiber s_parkedListFiber;

        // The Portal sits at s_parkedPortalAt, and a pass with a one-row budget parks after each row it places.
        [Component]
        private static VNode ParkedListRender()
        {
            s_parkedListFiber = FiberAmbientStack.Current;
            var children = new VNode[s_parkedRowCount];
            for (var i = 0; i < s_parkedRowCount; i++)
            {
                children[i] = i == s_parkedPortalAt
                    ? V.Portal(s_portalTarget, new VNode[] { V.Component(ParkedReaderRender, key: "reader") })
                    : V.Label(text: "row-" + i);
            }
            return V.Fragment(children: children);
        }

        [Component]
        private static VNode ParkedReaderRender()
        {
            s_parkedReads++;
            var value = Hooks.Use<int>(_ => s_sourceA.Task, 1);
            return V.Label(text: "child:" + value);
        }

        [Component]
        private static VNode BoundaryElementPortalHostRender()
            => V.Div(name: "boundary-element-portal-host", children: new VNode[]
            {
                V.Label(text: "host"),
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ElementPortalHostRender, key: "element-portal-host") }),
            });

        [Component]
        private static VNode BoundaryErrorBoundaryHostRender()
            => V.Div(name: "boundary-error-boundary-host", children: new VNode[]
            {
                V.Label(text: "host"),
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[]
                    {
                        V.ErrorBoundary(
                            _ => V.Label(text: "error"),
                            new VNode?[] { V.Component(ElementPortalHostRender, key: "element-portal-host") }),
                    }),
            });

        // The reader mounts under an element the Portal's child creates, which is what a mount that suspends with no
        // Suspense above it abandons and releases.
        [Component]
        private static VNode ElementPortalHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_portalHostSetShown = setShown;
            return V.Div(name: "element-portal-host", children: new VNode[]
            {
                shown
                    ? V.Portal(s_portalTarget, new VNode[]
                    {
                        V.Div(name: "second-a", children: new VNode[]
                        {
                            V.Component(SiblingRender, key: "sibling"),
                            V.Component(StableReaderRender, key: "reader"),
                        }),
                    })
                    : null,
            });
        }

        [Component]
        private static VNode SiblingPortalHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_portalHostSetShown = setShown;
            return V.Div(name: "sibling-portal-host", children: new VNode[]
            {
                shown
                    ? V.Portal(s_portalTarget, new VNode[]
                    {
                        V.Div(name: "second-a", children: new VNode[]
                        {
                            V.Component(SiblingRender, key: "sibling"),
                            V.Component(ChainedReaderRender, key: "reader"),
                        }),
                    })
                    : null,
            });
        }

        [Component]
        private static VNode NestedPortalHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_portalHostSetShown = setShown;
            return V.Div(name: "nested-portal-host", children: new VNode[]
            {
                shown
                    ? V.Portal(s_portalTarget, new VNode[]
                    {
                        V.Div(name: "second-a", children: new VNode[] { V.Component(WrapperRender, key: "wrapper") }),
                    })
                    : null,
            });
        }

        [Component]
        private static VNode SiblingRender() => V.Label(text: "sibling");

        [Component]
        private static VNode WrapperRender()
            => V.Div(name: "inner", children: new VNode[] { V.Component(ChainedReaderRender, key: "reader") });

        private static int RegisteredFibersMountedOnElementsNamed(MountedTree mounted, string name, string key)
        {
            var registry = mounted.Root.Reconciler.Context.ComponentRegistry;
            var field = registry.GetType().GetField("_inlineFiberToKey", BindingFlags.NonPublic | BindingFlags.Instance);
            var count = 0;
            foreach (DictionaryEntry entry in (IDictionary)field!.GetValue(registry)!)
            {
                var fiber = (ComponentFiber)entry.Key;
                if (fiber.MountPoint?.name == name && fiber.SourceNode?.Key == key) count++;
            }
            return count;
        }

        private static string NamesOf(VisualElement element)
            => string.Join("|", element.Children().Select(child => child is Label label ? label.text : child.name));

        private static VisualElement s_portalTarget;
        private static StateUpdater<bool> s_portalHostSetShown;
        private static int s_portalHostEffects;

        [Component]
        private static VNode PortalHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_portalHostSetShown = setShown;
            Hooks.UseEffect(() =>
            {
                s_portalHostEffects++;
                return (Action)null;
            }, new object[] { shown });
            return V.Div(name: "portal-host", children: new VNode[]
            {
                shown
                    ? V.Portal(s_portalTarget, new VNode[] { V.Component(KeyedChildRender, 1, key: "reader") })
                    : null,
            });
        }

        private static StateUpdater<int> s_portalHostSetTick;

        // The second row's reader suspends on one resource and then on another, so the retry that resolves the
        // first inserts the row ahead of it before it suspends again.
        [Component]
        private static VNode ChainedPortalHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_portalHostSetShown = setShown;
            return V.Div(name: "chained-portal-host", children: new VNode[]
            {
                shown
                    ? V.Portal(s_portalTarget, new VNode[]
                    {
                        V.Div(name: "first-a"),
                        V.Div(name: "second-a", children: new VNode[] { V.Component(ChainedReaderRender, key: "reader") }),
                    })
                    : null,
            });
        }

        [Component]
        private static VNode ChainedReaderRender()
        {
            var a = Hooks.Use<int>(_ => s_sourceA.Task, 1);
            var b = Hooks.Use<int>(_ => s_sourceB.Task, 1);
            return V.Label(text: "chained:" + a + "+" + b);
        }

        // The resource is the test's rather than the fiber's: a reader inside a host element the Portal's children
        // create is mounted under that element, and the retry creates the element again, so the fiber that read
        // the resource is not the one that reads it next.
        [Component]
        private static VNode StableReaderRender()
        {
            var a = Hooks.Use<int>(_ => s_sourceA.Task, 1);
            return V.Label(text: "stable:" + a);
        }

        // The tick is in the host's name so the host's output differs between renders and its Portal is patched.
        [Component]
        private static VNode TickedElementPortalHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            var (tick, setTick) = Hooks.UseState(0);
            s_portalHostSetShown = setShown;
            s_portalHostSetTick = setTick;
            return V.Div(name: "ticked-portal-host-" + tick, children: new VNode[]
            {
                shown
                    ? V.Portal(s_portalTarget, new VNode[]
                    {
                        V.Div(name: "first-a"),
                        V.Div(name: "second-a", children: new VNode[] { V.Component(StableReaderRender, key: "reader") }),
                    })
                    : null,
            });
        }

        [Component]
        private static VNode TickedComponentPortalHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            var (tick, setTick) = Hooks.UseState(0);
            s_portalHostSetShown = setShown;
            s_portalHostSetTick = setTick;
            return V.Div(name: "ticked-portal-host-" + tick, children: new VNode[]
            {
                shown ? V.Portal(s_portalTarget, new VNode[] { V.Component(PortalRowsRender, key: "rows") }) : null,
            });
        }

        [Component]
        private static VNode PortalRowsRender()
            => V.Fragment(V.Div(name: "first-a"), V.Component(KeyedChildRender, 1, key: "reader"));

        [Component]
        private static VNode BoundaryPortalHostRender()
            => V.Div(name: "boundary-portal-host", children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(PortalHostRender, key: "portal-host") }),
            });

        // Both Portals share one target, so the second's rows start where the first's range does while the first
        // holds none.
        [Component]
        private static VNode TwoPortalsHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_portalHostSetShown = setShown;
            return V.Div(name: "two-portals-host", children: new VNode[]
            {
                shown
                    ? V.Portal(s_portalTarget, new VNode[]
                    {
                        V.Div(name: "first-a"),
                        V.Component(KeyedChildRender, 1, key: "reader"),
                    }, key: "first")
                    : null,
                shown ? V.Portal(s_portalTarget, new VNode[] { V.Div(name: "second-a") }, key: "second") : null,
            });
        }

        // No component among the Portal's own children, so the host children mount as a flat run, and the reader
        // sits inside the second of them.
        [Component]
        private static VNode PartialPortalHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_portalHostSetShown = setShown;
            return V.Div(name: "partial-portal-host", children: new VNode[]
            {
                shown
                    ? V.Portal(s_portalTarget, new VNode[]
                    {
                        V.Div(name: "first-a"),
                        V.Div(name: "second-a", children: new VNode[] { V.Component(KeyedChildRender, 1, key: "reader") }),
                    })
                    : null,
            });
        }

        private static VelvetTaskCompletionSource<int> s_source;
        private static StateUpdater<int> s_setOwn;
        private static StateUpdater<int> s_parentSetKey;
        private static ComponentFiber s_parentFiber;

        // Read by name so this file still builds on a tree without the property, where the case fails instead.
        private static bool MarkedSuspended(ComponentFiber fiber)
            => typeof(ComponentFiber).GetProperty("SuspendedOn",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.GetValue(fiber) != null;

        private string Texts() => string.Join("|", _root.Query<Label>().ToList().Select(label => label.text));

        [Test]
        public void Given_AnUpdateThatMountsASiblingBesideAReaderThatSuspendsWithNoBoundary_When_ItHasRendered_Then_NothingOfItShows()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(WholeHostRender, key: "host"));

            // Act
            s_wholeSetTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That($"{Texts()} effects={s_wholeSiblingSetups}", Is.EqualTo("host:0|read:0 effects=0"));
        }

        [Test]
        public void Given_AFirstMountWhoseReaderSuspendsWithNoBoundary_When_ItHasRendered_Then_NothingOfItShows()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_wholeInitialTick = 1;

            // Act
            using var mounted = V.Mount(_root, V.Component(WholeHostRender, key: "host"));
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That($"{Texts()} effects={s_wholeSiblingSetups}", Is.EqualTo(" effects=0"));
        }

        [Test]
        public void Given_AnUpdateThatSuspendedWithNoBoundary_When_TheResourceResolves_Then_TheWholeOfItShows()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(WholeHostRender, key: "host"));
            s_wholeSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That($"{Texts()} effects={s_wholeSiblingSetups}", Is.EqualTo("host:1|sibling|read:5 effects=1"));
        }

        private static StateUpdater<int> s_wholeSetTick;
        private static int s_wholeInitialTick;
        private static int s_wholeSiblingSetups;

        [Component]
        private static VNode WholeHostRender()
        {
            var (tick, setTick) = Hooks.UseState(s_wholeInitialTick);
            s_wholeSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Label(text: "host:" + tick),
                tick == 0 ? null : V.Component(WholeSiblingRender, key: "sibling"),
                V.Component(WholeReaderRender, tick, key: "reader"),
            });
        }

        [Component]
        private static VNode WholeSiblingRender()
        {
            Hooks.UseEffect((Func<Action>)(() =>
            {
                s_wholeSiblingSetups++;
                return null;
            }), Array.Empty<object>());
            return V.Label(text: "sibling");
        }

        [Component]
        private static VNode WholeReaderRender(int tick)
        {
            var value = Hooks.Use<int>(_ => tick == 0
                ? VelvetTask.FromResult(0)
                : (s_source = new VelvetTaskCompletionSource<int>()).Task, tick);
            return V.Label(text: "read:" + value);
        }

        // Memoized, so a pass above re-renders it only for being marked dirty.
        [Component(Memoize = true)]
        private static VNode SuspendingChildRender()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_setOwn = setOwn;
            var value = Hooks.Use<int>(_ => own == 0
                ? VelvetTask.FromResult(0)
                : (s_source = new VelvetTaskCompletionSource<int>()).Task, own);
            return V.Label(text: "child:" + value);
        }

        // Memoized for the reason SuspendingChildRender is.
        [Component(Memoize = true)]
        private static VNode KeyedChildRender(int key)
        {
            var value = Hooks.Use<int>(_ => key == 0
                ? VelvetTask.FromResult(0)
                : (s_source = new VelvetTaskCompletionSource<int>()).Task, key);
            return V.Label(text: "child:" + value);
        }

        [Component]
        private static VNode KeyedParentRender()
        {
            s_parentFiber = FiberAmbientStack.Current;
            var (key, setKey) = Hooks.UseState(0);
            s_parentSetKey = setKey;
            return V.Div(children: new VNode[]
            {
                V.Component(KeyedChildRender, key, key: "child"),
                V.Label(text: "parent:" + key),
            });
        }

        private static ComponentFiber s_innerFiber;
        private static ComponentFiber s_outerFiber;
        private static StateUpdater<int> s_innerSetOwn;
        private static StateUpdater<int> s_outerSetTick;
        private static bool s_innerMemoized;

        [Component]
        private static VNode OuterPassRender()
        {
            s_outerFiber = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            s_outerSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                s_innerMemoized
                    ? V.Component(MemoizedInnerPassRender, tick, key: "inner")
                    : V.Component(InnerPassRender, key: "inner"),
                V.Label(text: "outer:" + tick),
            });
        }

        private static bool s_keyedRowMoved;

        // The hook's value is read nowhere, so the body has no gate of its own and every render builds the rows
        // again from the static; the row holding the child reads nothing, so the compiler hands it back.
        [Component]
        private static VNode KeyedHeadOuterPassRender()
        {
            _ = Hooks.UseState(0);
            s_outerFiber = FiberAmbientStack.Current;
            var kept = V.Div(name: "kept", key: "kept", children: new VNode[] { V.Component(InnerPassRender, key: "inner") });
            return V.Fragment(children: s_keyedRowMoved
                ? new VNode[] { kept, V.Label(key: "c", text: "outer:1") }
                : new VNode[] { kept, V.Label(key: "b", text: "b") });
        }

        // As KeyedHeadOuterPassRender, with the kept row at the tail.
        [Component]
        private static VNode KeyedTailOuterPassRender()
        {
            _ = Hooks.UseState(0);
            s_outerFiber = FiberAmbientStack.Current;
            var kept = V.Div(name: "kept", key: "kept", children: new VNode[] { V.Component(InnerPassRender, key: "inner") });
            return V.Fragment(children: s_keyedRowMoved
                ? new VNode[] { V.Label(key: "c", text: "outer:1"), kept }
                : new VNode[] { kept });
        }

        [Component]
        private static VNode WrapRender()
            => V.Div(name: "wrap", children: new VNode[] { V.Component(InnerPassRender, key: "inner") });

        [Component]
        private static VNode BailedWrapOuterPassRender()
        {
            s_outerFiber = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            s_outerSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(WrapRender, key: "wrap"),
                V.Label(text: "outer:" + tick),
            });
        }

        [Component]
        private static VNode WrappedOuterPassRender()
        {
            s_outerFiber = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            s_outerSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Div(name: "inner-wrap", children: new VNode[] { V.Component(InnerPassRender, key: "inner") }),
                V.Label(text: "outer:" + tick),
            });
        }

        // Memoized, with the outer tick as a prop so the outer pass renders it again and suspends too.
        [Component(Memoize = true)]
        private static VNode MemoizedInnerPassRender(int tick)
        {
            s_innerFiber = FiberAmbientStack.Current;
            var (own, setOwn) = Hooks.UseState(0);
            s_innerSetOwn = setOwn;
            return V.Div(name: "inner-" + tick, children: new VNode[] { V.Component(UnmemoizedKeyedChildRender, own, key: "child") });
        }

        [Component]
        private static VNode InnerPassRender()
        {
            s_innerFiber = FiberAmbientStack.Current;
            var (own, setOwn) = Hooks.UseState(0);
            s_innerSetOwn = setOwn;
            return V.Div(children: new VNode[] { V.Component(UnmemoizedKeyedChildRender, own, key: "child") });
        }

        private static bool s_innerShowsLabel;

        [Component]
        private static VNode OuterMemoizedChainRender()
        {
            s_outerFiber = FiberAmbientStack.Current;
            var (_, start) = Hooks.UseTransition();
            s_outerStart = start;
            var (tick, setTick) = Hooks.UseState(0);
            s_outerSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                s_innerShowsLabel
                    ? V.Component(LabelledChainInnerRender, tick, key: "inner")
                    : V.Component(MemoizedChainInnerRender, tick, key: "inner"),
                V.Label(text: "outer:" + tick),
            });
        }

        [Component(Memoize = true)]
        private static VNode MemoizedChainInnerRender(int tick)
            => V.Div(children: new VNode[] { V.Component(MemoizedChainMidRender, tick, key: "mid") });

        [Component(Memoize = true)]
        private static VNode LabelledChainInnerRender(int tick)
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_innerSetOwn = setOwn;
            return V.Fragment(new VNode[]
            {
                V.Component(MemoizedChainMidRender, tick, key: "mid"),
                V.Label(text: "inner:" + tick + ":" + own),
            });
        }

        [Component]
        private static VNode OuterOwnStateRender()
        {
            s_outerFiber = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            s_outerSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(OwnStateInnerRender, key: "inner"),
                V.Label(text: "outer:" + tick),
            });
        }

        // No props, so the outer pass bails on it unless an update of its own is owed. The reader below it suspends on
        // that state.
        private static TransitionStarter s_outerStart;
        private static int s_innerPassiveSetups;
        private static readonly Ref<string> s_innerHandle = new();
        private static int s_innerHandleCreates;

        [Component(Memoize = true)]
        private static VNode OwnStateInnerRender()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_innerSetOwn = setOwn;
            Hooks.UseEffect(() =>
            {
                s_innerPassiveSetups++;
                return (Action)null;
            }, new object[] { own });
            Hooks.UseImperativeHandle(s_innerHandle, () =>
            {
                s_innerHandleCreates++;
                return "handle:" + own;
            }, new object[] { own });
            return V.Fragment(new VNode[]
            {
                V.Component(UnmemoizedKeyedChildRender, own, key: "child"),
                V.Label(text: "inner:" + own),
            });
        }

        private static int s_ownerPassiveSetups;
        private static readonly System.Collections.Generic.List<int> s_ownerEffectSeen = new();

        [Component]
        private static VNode EffectOwnerRender()
        {
            s_outerFiber = FiberAmbientStack.Current;
            var (own, setOwn) = Hooks.UseState(0);
            s_outerSetTick = setOwn;
            var seen = own;
            Hooks.UseEffect(() =>
            {
                s_ownerPassiveSetups++;
                s_ownerEffectSeen.Add(seen);
                return (Action)null;
            }, new object[] { own });
            return V.Div(children: new VNode[]
            {
                V.Component(UnmemoizedKeyedChildRender, own, key: "child"),
                V.Label(text: "owner:" + own),
            });
        }

        private static int s_firstMountSetups;
        private static StateUpdater<bool> s_firstMountSetShow;

        [Component]
        private static VNode FirstMountParentRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_firstMountSetShow = setShown;
            return V.Div(children: new VNode[]
            {
                shown ? V.Component(FirstMountAReadRender, key: "a") : null,
                shown ? V.Component(FirstMountBReadRender, key: "b") : null,
            });
        }

        [Component]
        private static VNode FirstMountAReadRender()
        {
            var value = Hooks.Use<int>(_ => (s_source = new VelvetTaskCompletionSource<int>()).Task, "a");
            Hooks.UseEffect(() =>
            {
                s_firstMountSetups++;
                return (Action)null;
            }, Array.Empty<object>());
            return V.Label(text: "a:" + value);
        }

        [Component]
        private static VNode FirstMountBReadRender()
        {
            var value = Hooks.Use<int>(_ => (s_otherSource = new VelvetTaskCompletionSource<int>()).Task, "b");
            return V.Label(text: "b:" + value);
        }

        [Component(Memoize = true)]
        private static VNode MemoizedChainMidRender(int tick)
            => V.Div(children: new VNode[] { V.Component(UnmemoizedKeyedChildRender, tick, key: "child") });

        private static int s_unmemoizedChildRenders;

        // Not memoized, so the outer pass renders it again and suspends on the resource the inner one did.
        [Component]
        private static VNode UnmemoizedKeyedChildRender(int key)
        {
            s_unmemoizedChildRenders++;
            var value = Hooks.Use<int>(_ => key == 0
                ? VelvetTask.FromResult(0)
                : (s_source = new VelvetTaskCompletionSource<int>()).Task, key);
            return V.Label(text: "child:" + value);
        }

        private static StateUpdater<int> s_pageSetId;

        [Component(Memoize = true)]
        private static VNode MemoizedPageRender()
        {
            var (id, setId) = Hooks.UseState(0);
            s_pageSetId = setId;
            return V.Fragment(new VNode[]
            {
                V.Label(text: "page:" + id),
                V.Component(KeyedChildRender, id, key: "details"),
            });
        }

        [Component]
        private static VNode PageBoundaryHostRender()
            => V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(MemoizedPageRender, key: "page") }),
            });

        private static VelvetTaskCompletionSource<int> s_otherSource;
        private static StateUpdater<int> s_readerSetOwn;
        private static ComponentFiber s_readerFiber;
        private static int s_twoReadersRenders;

        [Component]
        private static VNode TwoReadersRender()
        {
            s_outerFiber = FiberAmbientStack.Current;
            s_twoReadersRenders++;
            var (tick, setTick) = Hooks.UseState(0);
            s_outerSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(UnmemoizedKeyedChildRender, tick, key: "child"),
                V.Component(OwnReaderRender, key: "reader"),
                V.Label(text: "outer:" + tick),
            });
        }

        [Component]
        private static VNode OwnReaderRender()
        {
            s_readerFiber = FiberAmbientStack.Current;
            var (own, setOwn) = Hooks.UseState(0);
            s_readerSetOwn = setOwn;
            var value = Hooks.Use<int>(_ => own == 0
                ? VelvetTask.FromResult(0)
                : (s_otherSource = new VelvetTaskCompletionSource<int>()).Task, own);
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode PlainHostRender()
            => V.Div(children: new VNode[]
            {
                V.Label(text: "host"),
                V.Component(SuspendingChildRender, key: "child"),
            });

        // Takes a prop, without which a body calling no hook is left unmemoized by the compiler, as
        // BoundaryHostRender's is.
        [Component]
        private static VNode PropBoundaryHostRender(int tag)
            => V.Div(name: "host-" + tag, children: new VNode[]
            {
                V.Label(text: "host"),
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(SuspendingChildRender, key: "child") }),
            });

        private static ComponentFiber s_indicatorFiber;
        private static TransitionStarter s_indicatorStart;

        // A sibling of the component its transition writes, so nothing renders that component but its own flush.
        [Component]
        private static VNode IndicatorHostRender()
            => V.Div(children: new VNode[]
            {
                V.Component(IndicatorRender, key: "indicator"),
                V.Component(SuspendingChildRender, key: "child"),
            });

        [Component]
        private static VNode IndicatorRender()
        {
            s_indicatorFiber = FiberAmbientStack.Current;
            var (isPending, start) = Hooks.UseTransition();
            s_indicatorStart = start;
            return V.Label(text: "pending:" + isPending);
        }

        private static StateUpdater<int> s_selfSetOwn;

        // Renders a Suspense of its own around its output, so its read is caught by the one above it.
        [Component]
        private static VNode SelfSuspenseRender()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_selfSetOwn = setOwn;
            var value = Hooks.Use<int>(_ => own == 0
                ? VelvetTask.FromResult(0)
                : (s_source = new VelvetTaskCompletionSource<int>()).Task, own);
            return V.Suspense(
                fallback: V.Label(text: "inner-loading"),
                children: new VNode[] { V.Label(text: "self:" + value) });
        }

        [Component]
        private static VNode OuterSuspenseHostRender()
            => V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "outer-loading"),
                    children: new VNode[] { V.Component(SelfSuspenseRender, key: "self") }),
            });

        [Component(Memoize = true)]
        private static VNode OwnKeyMemoRender()
        {
            s_ownKeyRenders++;
            var (key, setKey) = Hooks.UseState(0);
            s_tickedSetKey = setKey;
            var (_, setOther) = Hooks.UseState(0);
            s_ownKeySetOther = setOther;
            var value = Hooks.Use<int>(_ => key == 0
                ? VelvetTask.FromResult(0)
                : (s_source = new VelvetTaskCompletionSource<int>()).Task, key);
            return V.Label(text: "own:" + value);
        }

        private static int s_ownKeyRenders;
        private static StateUpdater<int> s_ownKeySetOther;

        [Component]
        private static VNode TransitionKeyHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_tickedSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(IndicatorRender, key: "indicator"),
                V.Component(OwnKeyMemoRender, key: "child"),
                V.Label(name: "parent", text: "parent:" + tick),
            });
        }

        [Component]
        private static VNode RevealedKeyHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_tickedSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(IndicatorRender, key: "indicator"),
                V.Suspense(V.Label(text: "loading"), new VNode[] { V.Component(OwnKeyMemoRender, key: "child") }),
                V.Label(name: "parent", text: "parent:" + tick),
            });
        }

        [Component]
        private static VNode OwnKeyHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_tickedSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(OwnKeyMemoRender, key: "child"),
                V.Label(text: "parent:" + tick),
            });
        }

        private static StateUpdater<int> s_tickedSetKey;
        private static StateUpdater<int> s_tickedSetTick;

        [Component]
        private static VNode TickedParentRender()
        {
            var (key, setKey) = Hooks.UseState(0);
            var (tick, setTick) = Hooks.UseState(0);
            s_tickedSetKey = setKey;
            s_tickedSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(KeyedChildRender, key, key: "child"),
                V.Label(text: "parent:" + key + ":" + tick),
            });
        }

        // The Suspense beside the parent is expanded in this mount ahead of the parent's update, so that update
        // suspends after a Suspense expansion has closed; it catches nothing of it, since another component renders it.
        [Component]
        private static VNode TickedHostRender()
            => V.Div(children: new VNode[]
            {
                V.Component(TickedParentRender, key: "ticked-parent"),
                V.Component(StaticSuspenseRender, key: "static"),
            });

        [Component]
        private static VNode StaticSuspenseRender()
            => V.Suspense(fallback: V.Label(text: "static-loading"), children: new VNode[] { V.Label(text: "static") });

        private static StateUpdater<bool> s_showSetShow;

        [Component(Memoize = true)]
        private static VNode MemoizedReaderRender()
        {
            var value = Hooks.Use<int>(_ => (s_source = new VelvetTaskCompletionSource<int>()).Task, "reader");
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode ShowParentRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_showSetShow = setShown;
            return V.Div(children: new VNode[]
            {
                shown ? V.Component(MemoizedReaderRender, key: "reader") : null,
                V.Label(text: "shown:" + shown),
            });
        }

        private static StateUpdater<int> s_pairSetA;
        private static StateUpdater<int> s_pairSetB;
        private static VelvetTaskCompletionSource<int> s_sourceA;
        private static VelvetTaskCompletionSource<int> s_sourceB;

        [Component(Memoize = true)]
        private static VNode PairReaderARender(int key)
        {
            var value = Hooks.Use<int>(_ => key == 0
                ? VelvetTask.FromResult(0)
                : (s_sourceA = new VelvetTaskCompletionSource<int>()).Task, key);
            return V.Label(text: "a:" + value);
        }

        [Component(Memoize = true)]
        private static VNode PairReaderBRender(int key)
        {
            var value = Hooks.Use<int>(_ => key == 0
                ? VelvetTask.FromResult(0)
                : (s_sourceB = new VelvetTaskCompletionSource<int>()).Task, key);
            return V.Label(text: "b:" + value);
        }

        // B sits ahead of A, so the second update suspends on B before it reaches A.
        [Component]
        private static VNode PairParentRender()
        {
            var (a, setA) = Hooks.UseState(0);
            var (b, setB) = Hooks.UseState(0);
            s_pairSetA = setA;
            s_pairSetB = setB;
            return V.Div(children: new VNode[]
            {
                V.Component(PairReaderBRender, b, key: "b"),
                V.Component(PairReaderARender, a, key: "a"),
            });
        }

        private static StateUpdater<int> s_effectSetOwn;
        private static readonly Ref<string> s_readerHandle = new();
        private static int s_handleCreates;
        private static StateUpdater<int> s_otherHostSetTick;
        private static int s_mountEffectSetups;
        private static int s_mountInsertionSetups;
        private static int s_mountPassiveSetups;
        private static StateUpdater<int> s_shownSetTick;
        private static int s_shownLayoutSetups;
        private static readonly Ref<string> s_sharedHandle = new();
        private static VelvetTaskCompletionSource<int> s_sharedSource;
        private static StateUpdater<int> s_sharedReaderSetOwn;
        private static StateUpdater<int> s_sharedSetTick;
        private static StateUpdater<bool> s_sharedSetShowLater;

        [Component]
        private static VNode ShownEffectRender(int tick)
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_shownLayoutSetups++;
                return (Action)null;
            }, Array.Empty<object>());
            return V.Label(text: "shown:" + tick);
        }

        [Component]
        private static VNode ShownHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_shownSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ShownEffectRender, tick, key: "shown") }),
            });
        }

        [Component]
        private static VNode SharedHandleRender()
        {
            Hooks.UseImperativeHandle(s_sharedHandle, () => "hidden", Array.Empty<object>());
            return V.Label(text: "hidden");
        }

        [Component]
        private static VNode SharedReaderRender(int tick)
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_sharedReaderSetOwn = setOwn;
            var value = Hooks.Use<int>(_ => own == 0
                ? VelvetTask.FromResult(0)
                : (s_sharedSource ??= new VelvetTaskCompletionSource<int>()).Task, own);
            return V.Label(text: "shared:" + value + ":" + tick);
        }

        // Memoized with no props, so the host's later renders bail on it and its handle is not written again.
        [Component(Memoize = true)]
        private static VNode SharedLaterRender()
        {
            Hooks.UseImperativeHandle(s_sharedHandle, () => "later", Array.Empty<object>());
            return V.Label(text: "later");
        }

        [Component]
        private static VNode SharedHandleHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            var (showLater, setShowLater) = Hooks.UseState(false);
            s_sharedSetTick = setTick;
            s_sharedSetShowLater = setShowLater;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[]
                    {
                        V.Component(SharedHandleRender, key: "handle"),
                        V.Component(SharedReaderRender, tick, key: "reader"),
                    }),
                showLater ? V.Component(SharedLaterRender, key: "later") : null,
            });
        }
        private static int s_memoMountPassiveSetups;
        private static StateUpdater<bool> s_memoMountHostSetShown;

        // Memoized with no props, so the reveal bails on it.
        [Component(Memoize = true)]
        private static VNode MemoMountEffectRender()
        {
            Hooks.UseEffect(() =>
            {
                s_memoMountPassiveSetups++;
                return (Action)null;
            }, Array.Empty<object>());
            return V.Label(text: "memo-mounted");
        }

        [Component]
        private static VNode MemoMountInSuspenseHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_memoMountHostSetShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: shown
                        ? new VNode[]
                        {
                            V.Component(MemoMountEffectRender, key: "effect"),
                            V.Component(MountReaderRender, key: "reader"),
                        }
                        : Array.Empty<VNode>()),
            });
        }
        private static readonly Ref<string> s_memoHandle = new();
        private static int s_memoHandleCreates;
        private static readonly Ref<string> s_nestedHandle = new();
        private static VelvetTaskCompletionSource<int> s_nestedSource;
        private static StateUpdater<int> s_nestedSetOwn;
        private static StateUpdater<int> s_nestedReaderSetOwn;

        // Memoized with no props, so a walk reaching it unchanged bails on it.
        [Component(Memoize = true)]
        private static VNode MemoHandleRender()
        {
            Hooks.UseImperativeHandle(s_memoHandle, () =>
            {
                s_memoHandleCreates++;
                return "memo";
            }, Array.Empty<object>());
            return V.Label(text: "memo");
        }

        [Component]
        private static VNode MemoHandleBoundaryHostRender()
            => V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[]
                    {
                        V.Component(MemoHandleRender, key: "memo"),
                        V.Component(EffectReaderRender, key: "reader"),
                    }),
            });

        [Component]
        private static VNode NestedHandleRender()
        {
            Hooks.UseImperativeHandle(s_nestedHandle, () => "nested", Array.Empty<object>());
            return V.Label(text: "nested");
        }

        [Component]
        private static VNode NestedReaderRender()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_nestedReaderSetOwn = setOwn;
            var value = Hooks.Use<int>(_ => own == 0
                ? VelvetTask.FromResult(0)
                : (s_nestedSource = new VelvetTaskCompletionSource<int>()).Task, own);
            return V.Label(text: "inner:" + value);
        }

        [Component]
        private static VNode NestedSiblingRender()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_nestedSetOwn = setOwn;
            var value = Hooks.Use<int>(_ => own == 0
                ? VelvetTask.FromResult(0)
                : new VelvetTaskCompletionSource<int>().Task, own);
            return V.Label(text: "sibling:" + value);
        }

        [Component]
        private static VNode NestedBoundaryHostRender()
            => V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "outer-loading"),
                    children: new VNode[]
                    {
                        V.Suspense(
                            fallback: V.Label(text: "inner-loading"),
                            children: new VNode[]
                            {
                                V.Component(NestedHandleRender, key: "handle"),
                                V.Component(NestedReaderRender, key: "reader"),
                            }),
                        V.Component(NestedSiblingRender, key: "sibling"),
                    }),
            });
        private static StateUpdater<bool> s_mountHostSetShown;

        // Keeps a handle up beside its layout effect, so a disconnect shows on either.
        [Component]
        private static VNode HandleSiblingRender(int tick)
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_siblingSetups++;
                return (Action)(() => s_siblingCleanups++);
            }, Array.Empty<object>());
            Hooks.UseImperativeHandle(s_readerHandle, () => "handle", Array.Empty<object>());
            return V.Label(text: "sibling:" + tick);
        }

        [Component]
        private static VNode OtherReaderRender(int tick)
        {
            var value = Hooks.Use<int>(_ => tick == 0
                ? VelvetTask.FromResult(0)
                : (s_otherSource = new VelvetTaskCompletionSource<int>()).Task, tick);
            return V.Label(text: "other:" + value);
        }

        // The Suspense and the reader outside it share one container, whose walk the outside reader stops.
        [Component]
        private static VNode OtherSuspendsHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_otherHostSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[]
                    {
                        V.Component(HandleSiblingRender, tick, key: "sibling"),
                        V.Component(KeyedChildRender, tick, key: "reader"),
                    }),
                V.Component(OtherReaderRender, tick, key: "other"),
            });
        }

        [Component]
        private static VNode MountEffectRender()
        {
            Hooks.UseInsertionEffect(() =>
            {
                s_mountInsertionSetups++;
                return (Action)null;
            }, Array.Empty<object>());
            Hooks.UseLayoutEffect(() =>
            {
                s_mountEffectSetups++;
                return (Action)null;
            }, Array.Empty<object>());
            Hooks.UseEffect(() =>
            {
                s_mountPassiveSetups++;
                return (Action)null;
            }, Array.Empty<object>());
            return V.Label(text: "mounted");
        }

        [Component]
        private static VNode MountReaderRender()
        {
            var value = Hooks.Use<int>(_ => (s_source = new VelvetTaskCompletionSource<int>()).Task, "mount-reader");
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode MountInSuspenseHostRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_mountHostSetShown = setShown;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: shown
                        ? new VNode[]
                        {
                            V.Component(MountEffectRender, key: "effect"),
                            V.Component(MountReaderRender, key: "reader"),
                        }
                        : Array.Empty<VNode>()),
            });
        }
        private static int s_siblingSetups;
        private static int s_siblingCleanups;
        private static StateUpdater<int> s_siblingHostSetTick;

        [Component]
        private static VNode EffectSiblingRender(int tick)
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_siblingSetups++;
                return (Action)(() => s_siblingCleanups++);
            }, new object[] { tick });
            return V.Label(text: "sibling:" + tick);
        }

        // The Suspense is the host's own, so the host's update is the render the Suspense catches in.
        [Component]
        private static VNode SiblingBoundaryHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_siblingHostSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[]
                    {
                        V.Component(EffectSiblingRender, tick, key: "sibling"),
                        V.Component(KeyedChildRender, tick, key: "reader"),
                    }),
            });
        }

        private static int s_layoutSetups;
        private static int s_layoutCleanups;

        [Component]
        private static VNode EffectReaderRender()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_effectSetOwn = setOwn;
            Hooks.UseLayoutEffect(() =>
            {
                s_layoutSetups++;
                return (Action)(() => s_layoutCleanups++);
            }, Array.Empty<object>());
            Hooks.UseImperativeHandle(s_readerHandle, () =>
            {
                s_handleCreates++;
                return "handle";
            }, Array.Empty<object>());
            var value = Hooks.Use<int>(_ => own == 0
                ? VelvetTask.FromResult(0)
                : (s_source = new VelvetTaskCompletionSource<int>()).Task, own);
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode EffectBoundaryHostRender()
            => V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(EffectReaderRender, key: "reader") }),
            });

        [Component]
        private static VNode BoundaryHostRender()
            => V.Div(children: new VNode[]
            {
                V.Label(text: "host"),
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(SuspendingChildRender, key: "child") }),
            });
    }
}
