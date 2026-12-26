using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies how much of a pass an error boundary's catch of a render error replaces when the boundary
    /// renders inside another component's pass: the boundary's own output, and nothing else.
    /// <list type="bullet">
    /// <item>A sibling on either side of the boundary renders beside the fallback on mount, whether the two
    /// sit in an element or in a fragment, and its passive effect runs.</item>
    /// <item>On an update, a sibling behind the boundary renders what that update gave it.</item>
    /// <item>A component the failed output mounted never runs its effect, the boundary's own update included. One it had already mounted is
    /// cleaned up once, in the commit, after the rest of the pass has rendered. A component whose first render threw
    /// in an update a boundary above the updating component caught is disposed.</item>
    /// <item>A boundary with no fallback passes the error on, and the boundary above replaces its own whole
    /// output with its fallback.</item>
    /// <item>The fallback never takes over an element of the boundary's output, one the failed output never
    /// reached included, so nothing that output wrote to it stays and a row of the boundary's own is replaced,
    /// while a sibling's element is kept. The failed output's
    /// pooled nodes go back to the pool, and a boundary catches again on a later update.</item>
    /// <item>Where the fallback's own content throws, it renders once, and the content's error goes to the
    /// boundary above whether that boundary catches in the walk or aborts its own render. Where every boundary
    /// above declines the content's error, the root takes it and unmounts the tree, and the original error goes no
    /// further.</item>
    /// <item>What the failed output left behind goes with it: an AnimatePresence it rendered keeps no state
    /// of it, an enter it completed without playing reports no completion while one ahead of the boundary
    /// still reports its own, a Suspense fallback it showed is no longer recorded as shown, and a Portal target
    /// keeps none of the rows it inserted.</item>
    /// <item>An element callback's error below a boundary leaves no effect set up under that element. A boundary
    /// catches the error of an element it renders itself, an element callback's or a ref's, and leaves its
    /// fallback's own element to the boundary above.</item>
    /// <item>An AnimatePresence's onExitComplete that throws reaches a boundary from the passive-effect flush after
    /// the render removing its child, which runs after that commit's layout effects, and none where a V.Motion
    /// child completed it. A removal that render never committed completes nothing. A V.Motion's onEnterComplete
    /// that throws reaches no boundary.</item>
    /// <item>An element callback's error below a boundary mounting in a fragment or an element leaves the fallback
    /// and the siblings ahead of the boundary rendered.</item>
    /// <item>An error out of the disposal of a boundary's failed output, or of the cleanup of a child its fallback
    /// replaces, is the boundary's own: it is reported after the error the boundary caught, and nothing above it
    /// catches. A boundary removed together with the component whose cleanup throws catches nothing; the boundary
    /// above the removal does.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class BoundaryCatchScopeTests
    {
        private static bool s_throws;
        private static int s_siblingEffects;
        private static int s_innerEffects;
        private static int s_innerCleanups;
        private static Action<int> s_setTick;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_throws = false;
            s_siblingEffects = 0;
            s_innerEffects = 0;
            s_innerCleanups = 0;
            s_setTick = null;
            s_setOwnRecordTick = null;
            s_brokenFallbackRenders = 0;
            s_setOwnerTick = null;
            s_enterCompletions = 0;
            s_setOwnEnterTick = null;
            s_setSuspendingOwnTick = null;
            s_setOuterCatchTick = null;
            s_outerCatchFactoryRuns = 0;
            s_setStoppedTick = null;
            s_insidePending = new VelvetTaskCompletionSource<int>();
            s_insideThrows = false;
            s_stoppedExitCompletions = 0;
            s_statefulRenders = 0;
            s_setOwnRowsTick = null;
            s_setSiblingCount = null;
            s_outerSaw = null;
            s_target = new VisualElement { name = "target" };
            s_callbackSetups = 0;
            s_callbackCleanups = 0;
            s_siblingLayoutSetups = 0;
            s_siblingLayoutCleanups = 0;
            s_wrapRefSetups = 0;
            s_setSelfCatchTick = null;
            s_setExitFailTick = null;
            s_exitFailCompletions = 0;
            s_exitFailChild = () => V.Label(text: "exiting", key: "exiting");
            s_exitFailNeighbour = null;
            s_exitFailChildren = null;
            s_setOwnerShown = null;
            s_setAbortedEnterTick = null;
            s_setAbortedExitTick = null;
            s_abortedExits = 0;
            s_abortedExitChild = () => V.Label(text: "a", key: "a");
            s_abortedExitCallback = () => s_abortedExits++;
            s_ghostCleanups = 0;
            s_setPoolGhostTick = null;
            s_setSuspendedTick = null;
            s_suspendedExits = 0;
            s_suspendedSource = new VelvetTaskCompletionSource<int>();
            s_unsubscribeThrows = false;
            s_setDisposedTick = null;
            s_swapReports.Clear();
            s_setListTick = null;
            s_setSwapThrowerTick = null;
            s_setDeletedPanelTick = null;
            s_setOrderedExitTick = null;
            s_exitOrder.Clear();
            s_failingRowBefore = null;
        }

        [TearDown]
        public void TearDown() => LogAssert.ignoreFailingMessages = false;

        private string Texts() => string.Join(",", _root.Query<Label>().ToList().Select(label => label.text));

        #region A sibling of the boundary

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ASiblingAheadOfABoundaryInAnElement_When_TheBoundaryCatchesOnMount_Then_TheSiblingRendersBesideTheFallback()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(SiblingAheadInElementRender, key: "host"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts(), Is.EqualTo("sibling,fallback"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ASiblingBehindABoundaryInAnElement_When_TheBoundaryCatchesOnMount_Then_TheSiblingRendersBesideTheFallback()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(SiblingBehindInElementRender, key: "host"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts(), Is.EqualTo("fallback,sibling"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ASiblingAheadOfABoundaryInAFragment_When_TheBoundaryCatchesOnMount_Then_TheSiblingRendersBesideTheFallback()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(SiblingAheadInFragmentRender, key: "host"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts(), Is.EqualTo("sibling,fallback"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ASiblingWithAPassiveEffectAheadOfABoundary_When_TheBoundaryCatchesOnMount_Then_TheEffectRunsOnce()
        {
            // Arrange
            s_throws = true;
            using var mounted = V.Mount(_root, V.Component(SiblingAheadInElementRender, key: "host"), CaughtErrors.Unlogged);

            // Act
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(s_siblingEffects, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ASiblingBehindABoundaryTakingItsParentsState_When_TheBoundaryCatchesInTheParentsUpdate_Then_TheSiblingRendersTheUpdate()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(UpdatingHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("fallback,sibling:1"));
        }

        [Component(Compiler = false)]
        private static VNode ThrowerRender()
        {
            if (s_throws) throw new InvalidOperationException("Boundary catch scope throw");
            return V.Label(text: "child");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Component(ThrowerRender, key: "thrower");
        }

        [Component(Compiler = false)]
        private static VNode SiblingRender()
        {
            Hooks.UseEffect(() =>
            {
                s_siblingEffects++;
                return (Action)null;
            }, Array.Empty<object>());
            return V.Label(text: "sibling");
        }

        [Component(Compiler = false)]
        private static VNode SiblingAheadInElementRender()
            => V.Div(children: new VNode[]
            {
                V.Component(SiblingRender, key: "sibling"),
                V.Component(BoundaryRender, key: "boundary"),
            });

        [Component(Compiler = false)]
        private static VNode SiblingBehindInElementRender()
            => V.Div(children: new VNode[]
            {
                V.Component(BoundaryRender, key: "boundary"),
                V.Component(SiblingRender, key: "sibling"),
            });

        [Component(Compiler = false)]
        private static VNode SiblingAheadInFragmentRender()
            => V.Fragment(new VNode[]
            {
                V.Component(SiblingRender, key: "sibling"),
                V.Component(BoundaryRender, key: "boundary"),
            });

        [Component(Compiler = false)]
        private static VNode TickedSiblingRender(int tick) => V.Label(text: "sibling:" + tick);

        [Component(Compiler = false)]
        private static VNode UpdatingHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(BoundaryRender, key: "boundary"),
                V.Component(TickedSiblingRender, tick, key: "sibling"),
            });
        }

        #endregion

        #region What the failed output leaves

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base sweeps this component in the fallback's own reconcile.
        // The case pins that the catch taken inside the walk disposes a component the failed output mounted.
        [Test]
        public void Given_AComponentMountedAheadOfTheThrowInsideTheBoundary_When_TheBoundaryCatches_Then_ItsEffectNeverRuns()
        {
            // Arrange
            s_throws = true;
            using var mounted = V.Mount(_root, V.Component(InnerHostRender, key: "host"), CaughtErrors.Unlogged);

            // Act
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(s_innerEffects, Is.EqualTo(1 - 1));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_AComponentMountingAheadOfTheThrowInTheBoundarysOwnUpdate_When_TheBoundaryCatches_Then_ItsEffectNeverRuns()
        {
            // Arrange — the boundary's own state brings the component in, so the render that fails is the
            // boundary's own
            using var mounted = V.Mount(_root, V.Component(OwnUpdateHostRender, key: "host"), CaughtErrors.Unlogged);
            mounted.FlushEffectsForTest();
            s_throws = true;

            // Act
            s_setOwnBoundaryTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert — the fallback is read with the count, since a boundary that never caught runs the effect rightly
            Assert.That(Texts() + ", effects " + s_innerEffects, Is.EqualTo("fallback, effects 0"));
        }

        private static Action<int> s_setOwnBoundaryTick;

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OwnUpdateBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOwnBoundaryTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                tick > 0 ? V.Component(InnerRender, key: "inner") : null,
                V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode OwnUpdateHostRender() => V.Div(children: new VNode[] { V.Component(OwnUpdateBoundaryRender, key: "boundary") });

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base sweeps this component in the fallback's own reconcile.
        // The case pins that the catch taken inside the walk hands an already mounted one to the pass's sweep.
        [Test]
        public void Given_AComponentAheadOfTheThrowInsideTheBoundary_When_TheBoundaryCatchesOnAnUpdate_Then_ItsCleanupRunsOnce()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(InnerHostRender, key: "host"), CaughtErrors.Unlogged);
            mounted.FlushEffectsForTest();
            s_throws = true;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(s_innerCleanups, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base stops the pass before the observer renders again.
        // The case pins that the catch taken inside the walk leaves the cleanup to the commit, as React does.
        [Test]
        public void Given_AComponentAheadOfTheThrowInsideTheBoundary_When_TheBoundaryCatchesOnAnUpdate_Then_ARenderLaterInThePassSeesNoCleanup()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(InnerHostRender, key: "host"), CaughtErrors.Unlogged);
            mounted.FlushEffectsForTest();
            s_throws = true;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("fallback,cleanups:0"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ABoundaryWithoutAFallbackInsideAnother_When_ItsChildThrowsOnMount_Then_TheOuterFallbackReplacesTheOutersWholeOutput()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(NestedHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts(), Is.EqualTo("outer-fallback"));
        }

        [Component(Compiler = false)]
        private static VNode InnerRender()
        {
            Hooks.UseEffect(() =>
            {
                s_innerEffects++;
                return () => s_innerCleanups++;
            }, Array.Empty<object>());
            return V.Label(text: "inner");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode InnerBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Component(InnerRender, key: "inner"),
                V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode CleanupObserverRender(int tick) => V.Label(text: "cleanups:" + s_innerCleanups);

        [Component(Compiler = false)]
        private static VNode InnerHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(InnerBoundaryRender, key: "boundary"),
                V.Component(CleanupObserverRender, tick, key: "observer"),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BoundaryWithoutFallbackRender() => V.Component(ThrowerRender, key: "thrower");

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OuterBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return V.Fragment(new VNode[]
            {
                V.Component(BoundaryWithoutFallbackRender, key: "inner"),
                V.Label(text: "outer-sibling"),
            });
        }

        [Component(Compiler = false)]
        private static VNode NestedHostRender() => V.Div(children: new VNode[] { V.Component(OuterBoundaryRender, key: "outer") });

        #endregion
        #region The fallback and what it replaces

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base diffs the fallback against the failed output's rows.
        // The catch taken in the walk builds the fallback afresh instead, and that it writes the row's name is what this pins.
        [Test]
        public void Given_AFailedOutputThatPatchedItsRow_When_TheBoundaryCatchesOnAnUpdate_Then_TheFallbackRowCarriesOnlyItsOwnProps()
        {
            // Arrange — the failed output renames the row the fallback also names "row", then throws
            using var mounted = V.Mount(_root, V.Component(RowHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(
                _root.Query<Label>().ToList().Where(label => label.text == "fallback").Select(label => label.name)
                    .FirstOrDefault(),
                Is.EqualTo("row"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_AFallbackRowAtThePositionOfARowTheFailedOutputPatched_When_TheBoundaryCatchesOnAnUpdate_Then_TheFallbackRowIsAnotherElement()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SamePositionHostRender, key: "host"), CaughtErrors.Unlogged);
            var rowBefore = _root.Query<Label>().ToList().FirstOrDefault(label => label.text == "t0");
            s_throws = true;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the row is read as found, since a row never found differs from every element
            var fallbackRow = _root.Query<Label>().ToList().FirstOrDefault(label => label.text == "fallback");
            Assert.That((rowBefore != null, fallbackRow != null && !ReferenceEquals(fallbackRow, rowBefore)),
                Is.EqualTo((true, true)));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base shows the fallback in a reconcile of its own, whose
        // key set holds none of the failed output's keys. What this pins is that the catch taken in the walk
        // takes the failed output's keys back before the fallback commits.
        [Test]
        public void Given_AFallbackRowKeyedLikeARowTheFailedOutputCommitted_When_TheBoundaryCatchesOnAnUpdate_Then_NoDuplicateKeyIsReported()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SamePositionHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;
            var duplicateWarnings = 0;
            void OnLog(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && condition.Contains("Duplicate key detected")) duplicateWarnings++;
            }

            // Act
            Application.logMessageReceived += OnLog;
            try
            {
                s_setTick.Invoke(1);
                mounted.FlushStateForTest();
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
            }

            // Assert — the fallback is read beside the count, since a pass that never caught reports nothing either
            Assert.That((Texts(), duplicateWarnings), Is.EqualTo(("fallback", 0)));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [TestCase("nothing")]
        [TestCase("a label")]
        [TestCase("an element holding the thrower")]
        public void Given_AFailedOutputWhoseFirstRowThrowsOutOfItsOwnBuild_When_TheBoundaryCatchesOnAnUpdate_Then_NoDuplicateKeyIsReported(
            string rowBefore)
        {
            // Arrange — what the row's position held before decides whether the row is created, replaces it, or
            // patches it
            s_failingRowBefore = rowBefore;
            using var mounted = V.Mount(_root, V.Component(FailingRowHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;
            var duplicateWarnings = 0;
            void OnLog(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && condition.Contains("Duplicate key detected")) duplicateWarnings++;
            }

            // Act
            Application.logMessageReceived += OnLog;
            try
            {
                s_setTick.Invoke(1);
                mounted.FlushStateForTest();
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
            }

            // Assert — the fallback is read beside the count for the reason the case above gives
            Assert.That(Texts() + " | duplicate warnings " + duplicateWarnings,
                Is.EqualTo("fallback | duplicate warnings 0"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_AFallbackRowKeyedLikeARowTheFailedOutputNeverReached_When_TheBoundaryCatchesOnAnUpdate_Then_TheFallbackRowIsAnotherElement()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SameKeyHostRender, key: "host"), CaughtErrors.Unlogged);
            var rowBefore = _root.Query<Label>().ToList().FirstOrDefault(label => label.text == "t0");
            s_throws = true;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the row is read as found, since a row never found differs from every element
            var fallbackRow = _root.Query<Label>().ToList().FirstOrDefault(label => label.text == "fallback");
            Assert.That((rowBefore != null, fallbackRow != null && !ReferenceEquals(fallbackRow, rowBefore)),
                Is.EqualTo((true, true)));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base stops the pass short of this sibling and leaves it alone.
        // The catch taken in the walk patches it in place, and that its element is kept is what this pins.
        [Test]
        public void Given_ASiblingBehindABoundary_When_TheBoundaryCatchesOnAnUpdate_Then_TheSiblingKeepsItsElement()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(UpdatingHostRender, key: "host"), CaughtErrors.Unlogged);
            var siblingBefore = _root.Query<Label>().ToList().FirstOrDefault(label => label.text == "sibling:0");
            s_throws = true;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(
                ReferenceEquals(_root.Query<Label>().ToList().FirstOrDefault(label => label.text.StartsWith("sibling")),
                    siblingBefore) && siblingBefore != null,
                Is.True);
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ABoundaryThatCaughtInItsParentsUpdate_When_TheParentUpdatesAgain_Then_TheBoundaryKeepsItsFallbackAndTheSiblingUpdates()
        {
            // Arrange — the child no longer throws, so a boundary that rendered it again would show it
            using var mounted = V.Mount(_root, V.Component(UpdatingHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();
            s_throws = false;

            // Act
            s_setTick.Invoke(2);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("fallback,sibling:2"));
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode RowBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Fragment(new VNode[] { V.Label(name: "row", text: "fallback") }));
            return V.Fragment(new VNode[]
            {
                V.Label(name: tick == 0 ? "row" : "failed", text: "t" + tick),
                V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode RowHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(children: new VNode[] { V.Component(RowBoundaryRender, tick, key: "boundary") });
        }

        // The fallback row is unwrapped, so it carries the key of the row the failed output patches first.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SamePositionBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Label(text: "t" + tick),
                V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode SamePositionHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(children: new VNode[] { V.Component(SamePositionBoundaryRender, tick, key: "boundary") });
        }

        // The thrower comes first, so the failed output reaches none of the rows, and the fallback row at
        // another position carries the key of the row behind it.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SameKeyBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(key: "row", text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Component(ThrowerRender, key: "thrower"),
                V.Label(key: "row", text: "t" + tick),
            });
        }

        [Component(Compiler = false)]
        private static VNode SameKeyHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(children: new VNode[] { V.Component(SameKeyBoundaryRender, tick, key: "boundary") });
        }

        private static string s_failingRowBefore;

        // The failing row is the first node of the boundary's output once its unkeyed fragment is unwrapped, and the
        // fallback a bare element, the one node of the tree FiberErrorBoundary.CatchInTheWalk hands the walk: both
        // sit at position 0 of the boundary's root, so the two share a key. A row further in, or a fallback wrapped
        // in a fragment, would not. The row throws out of its own build, from the component inside it.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode FailingRowBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            var failingRow = V.Div(children: new VNode[] { V.Component(ThrowerRender, key: "thrower") });
            VNode rowBefore = s_failingRowBefore switch
            {
                "nothing" => null,
                "a label" => V.Label(text: "row"),
                "an element holding the thrower" => failingRow,
                _ => throw new ArgumentException("No row is named " + s_failingRowBefore),
            };
            return V.Fragment(new VNode[] { tick == 0 ? rowBefore : failingRow, V.Label(text: "t" + tick) });
        }

        [Component(Compiler = false)]
        private static VNode FailingRowHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(children: new VNode[] { V.Component(FailingRowBoundaryRender, tick, key: "boundary") });
        }

        #endregion

        #region A fallback whose own content throws

        private static int s_brokenFallbackRenders;
        private static Action<int> s_setOwnerTick;

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_AFallbackWhoseContentThrowsInsideABoundaryCatchingInTheWalk_When_ItsChildThrowsOnMount_Then_TheOuterFallbackShowsAndTheContentRendersOnce()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(BrokenNestedHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert — the render count is folded in, since a fallback attempted twice shows the outer one too
            Assert.That((Texts(), s_brokenFallbackRenders), Is.EqualTo(("outer-fallback", 1)));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base takes both errors on the aborting path to the same end.
        // The catch taken in the walk leaves the original error with the boundary the aborting path disposed, which this pins.
        [Test]
        public void Given_AFallbackWhoseContentThrowsUnderABoundaryRenderingItself_When_TheInnerChildThrows_Then_TheOwnersFallbackShowsWithNothingLogged()
        {
            // Arrange — the owner is the boundary whose own update is the pass, so it catches on the aborting path
            using var mounted = V.Mount(_root, V.Component(OwnerBoundaryRender, key: "owner"), CaughtErrors.Unlogged);
            s_throws = true;

            // Act
            s_setOwnerTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — an uncaught error logged on the way fails the case as well
            Assert.That(Texts(), Is.EqualTo("owner-fallback"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AFallbackWhoseContentThrowsWithNoBoundaryAbove_When_ItsChildThrowsOnMount_Then_OnlyTheContentsErrorIsReported()
        {
            // Arrange — the root takes the content's error and unmounts the boundary with the rest of the tree, so the
            // error the boundary was showing its fallback for goes no further
            s_throws = true;
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: Broken fallback content");
            LogAssert.Expect(LogType.Warning,
                "An error occurred in the <BoundaryCatchScopeTests.BrokenFallbackContentRender> component.\n\n"
                + "Consider adding an error boundary to your tree to customize error handling behavior.");

            // Act
            using var mounted = V.Mount(_root, V.Component(BrokenAloneHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert
            LogAssert.NoUnexpectedReceived();
        }

        [Component(Compiler = false)]
        private static VNode BrokenFallbackContentRender()
        {
            s_brokenFallbackRenders++;
            if (s_throws) throw new InvalidOperationException("Broken fallback content");
            return V.Label(text: "broken-content");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BrokenFallbackBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Component(BrokenFallbackContentRender, key: "content"));
            return V.Component(ThrowerRender, key: "thrower");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OuterOfBrokenRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return V.Component(BrokenFallbackBoundaryRender, key: "inner");
        }

        [Component(Compiler = false)]
        private static VNode BrokenNestedHostRender() => V.Div(children: new VNode[] { V.Component(OuterOfBrokenRender, key: "outer") });

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OwnerBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOwnerTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "owner-fallback"));
            return V.Fragment(new VNode[] { V.Label(text: "owner:" + tick), V.Component(BrokenFallbackBoundaryRender, key: "inner") });
        }

        [Component(Compiler = false)]
        private static VNode BrokenAloneHostRender()
            => V.Div(children: new VNode[] { V.Component(BrokenFallbackBoundaryRender, key: "boundary") });

        #endregion
        #region What the failed output leaves behind

        private static int s_enterCompletions;
        private static VisualElement s_target;

        private static readonly System.Collections.Generic.Dictionary<string, MotionVariant> s_fade = new()
        {
            ["visible"] = "opacity-100",
            ["hidden"] = "opacity-0",
        };

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ASuspenseInTheFailedOutputOfTheBoundarysOwnUpdate_When_TheBoundaryCatches_Then_NoSuspenseFallbackIsRecordedAsShown()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(OwnSuspenseHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;

            // Act
            s_setOwnRecordTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the screen is read beside the record, since a boundary that never caught records its
            // Suspense too
            Assert.That(Texts() + "|" + mounted.Root.Reconciler.Context.AnyBoundaryShowingFallback,
                Is.EqualTo("outside,fallback|False"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_APresenceInTheFailedOutputOfTheBoundarysOwnUpdate_When_TheBoundaryCatches_Then_NoStateOfItIsKept()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(NewPresenceHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;

            // Act
            s_setOwnRecordTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the screen is read beside the count, since a boundary that never caught keeps its
            // presence's state too
            Assert.That(Texts() + "|" + mounted.Root.Reconciler.Context.PresenceStates.Count,
                Is.EqualTo("outside,fallback|0"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_APresenceTheHostRendersBesideTheBoundary_When_TheBoundarysOwnUpdateFailsAndIsCaught_Then_TheHostsPresenceKeepsItsState()
        {
            // Arrange — the boundary's failed render adds a presence of its own, which the catch drops
            using var mounted = V.Mount(_root, V.Component(HostPresenceHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;

            // Act
            s_setOwnRecordTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the fallback is read beside the count, since a boundary that never caught keeps its own
            // presence's state as well
            Assert.That(Texts() + "|" + mounted.Root.Reconciler.Context.PresenceStates.Count,
                Is.EqualTo("outside,fallback|1"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ABoundaryWithAPresenceWhoseOwnUpdateAddsASecondAndFails_When_TheBoundaryCatches_Then_TheFallbackReplacesTheFirstAndNeitherStateIsKept()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(TwoPresenceHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;

            // Act
            s_setOwnRecordTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            var items = _root.Q("host").Children().Count(child => child.name.StartsWith("item-"));
            Assert.That(Texts() + "|" + items + "|" + mounted.Root.Reconciler.Context.PresenceStates.Count,
                Is.EqualTo("outside,fallback|0|0"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ABoundaryShowingItsOwnSuspensesFallback_When_ItsOwnUpdateThrows_Then_TheFallbackReplacesThoseRowsAndNothingIsRecordedAsShown()
        {
            // Arrange — the boundary's committed output is its Suspense showing its own fallback
            using var mounted = V.Mount(_root, V.Component(ShownSuspenseHostRender, key: "host"), CaughtErrors.Unlogged);
            var before = Texts();
            s_throws = true;

            // Act
            s_setOwnRecordTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(before + "|" + Texts() + "|" + mounted.Root.Reconciler.Context.AnyBoundaryShowingFallback,
                Is.EqualTo("outside,loading|outside,fallback|False"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_APresenceInTheBoundarysOwnUpdate_When_TheBoundaryCatches_Then_ItsChildrenLeaveAndNoStateOfItIsKept()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(OwnPresenceHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;

            // Act
            s_setOwnRecordTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            var items = _root.Q("host").Children().Count(child => child.name.StartsWith("item-"));
            Assert.That(Texts() + "|" + items + "|" + mounted.Root.Reconciler.Context.PresenceStates.Count,
                Is.EqualTo("outside,fallback|0|0"));
        }

        private static Action<int> s_setOwnRecordTick;

        // Renders no Suspense until its own update, whose render is the one that fails.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OwnSuspenseBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOwnRecordTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return tick == 0
                ? V.Label(text: "ok")
                : V.Fragment(new VNode[]
                {
                    V.Suspense(
                        fallback: V.Label(text: "loading"),
                        children: new VNode[] { V.Component(PendingReaderRender, key: "reader") }),
                    V.Component(ThrowerRender, key: "thrower"),
                });
        }

        [Component(Compiler = false)]
        private static VNode OwnSuspenseHostRender()
            => V.Div(children: new VNode[]
            {
                V.Label(text: "outside"),
                V.Component(OwnSuspenseBoundaryRender, key: "boundary"),
            });

        // Renders no AnimatePresence until its own update, whose render is the one that fails.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode NewPresenceBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOwnRecordTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return tick == 0
                ? V.Label(text: "ok")
                : V.Fragment(new VNode[]
                {
                    V.AnimatePresence(key: "presence", children: new VNode[]
                    {
                        V.Motion(name: "item-a", key: "a", variants: s_fade, animate: "visible", exit: "hidden",
                            transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false),
                    }),
                    V.Component(ThrowerRender, key: "thrower"),
                });
        }

        [Component(Compiler = false)]
        private static VNode NewPresenceHostRender()
            => V.Div(children: new VNode[]
            {
                V.Label(text: "outside"),
                V.Component(NewPresenceBoundaryRender, key: "boundary"),
            });

        [Component(Compiler = false)]
        private static VNode HostPresenceHostRender()
            => V.Div(children: new VNode[]
            {
                V.AnimatePresence(key: "host-presence", children: new VNode[]
                {
                    V.Motion(name: "host-item", key: "h", variants: s_fade, animate: "visible", exit: "hidden",
                        transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false),
                }),
                V.Label(text: "outside"),
                V.Component(NewPresenceBoundaryRender, key: "boundary"),
            });

        // Keeps its first presence across its own update, whose render adds a second and then fails.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode TwoPresenceBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOwnRecordTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            var first = V.AnimatePresence(key: "first", children: new VNode[]
            {
                V.Motion(name: "item-a", key: "a", variants: s_fade, animate: "visible", exit: "hidden",
                    transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false),
            });
            return tick == 0
                ? V.Fragment(new VNode[] { first })
                : V.Fragment(new VNode[]
                {
                    first,
                    V.AnimatePresence(key: "second", children: new VNode[]
                    {
                        V.Motion(name: "item-b", key: "b", variants: s_fade, animate: "visible", exit: "hidden",
                            transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false),
                    }),
                    V.Component(ThrowerRender, key: "thrower"),
                });
        }

        [Component(Compiler = false)]
        private static VNode TwoPresenceHostRender()
            => V.Div(name: "host", children: new VNode[]
            {
                V.Label(text: "outside"),
                V.Component(TwoPresenceBoundaryRender, key: "boundary"),
            });

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ShownSuspenseBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOwnRecordTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(PendingReaderRender, key: "reader") }),
                tick == 0 ? null : V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode ShownSuspenseHostRender()
            => V.Div(children: new VNode[]
            {
                V.Label(text: "outside"),
                V.Component(ShownSuspenseBoundaryRender, key: "boundary"),
            });

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OwnPresenceBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOwnRecordTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            var key = tick == 0 ? "a" : "b";
            return V.Fragment(new VNode[]
            {
                V.AnimatePresence(key: "presence", children: new VNode[]
                {
                    V.Motion(name: "item-" + key, key: key, variants: s_fade, animate: "visible", exit: "hidden",
                        transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false),
                }),
                tick == 0 ? null : V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode OwnPresenceHostRender()
            => V.Div(name: "host", children: new VNode[]
            {
                V.Label(text: "outside"),
                V.Component(OwnPresenceBoundaryRender, key: "boundary"),
            });

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base's catch in the walk prunes the presence's state too. The case
        // reads it on the mount alone because the boundary no longer renders its children on its parent's next
        // render, which the form it replaces went through.
        [Test]
        public void Given_APresenceInAFailedOutput_When_TheBoundaryCatchesOnMount_Then_NoStateOfItIsKept()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(GhostHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert — the fallback is read with the count, since a mount that rendered nothing records nothing
            Assert.That(Texts() + ", states " + mounted.Root.Reconciler.Context.PresenceStates.Count,
                Is.EqualTo("fallback, states 0"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base takes this catch on the aborting path, which drops the enters
        // the failed render queued too. What this pins is that the catch the boundary's own reconcile takes drops them.
        [Test]
        public void Given_AnEnterWithNothingToPlayInTheFailedRenderOfTheBoundarysOwnUpdate_When_TheBoundaryCatches_Then_ItsCompletionNeverRuns()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(OwnUpdateEnterHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;

            // Act
            s_setOwnEnterTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the fallback is read with the count, since an update that never rendered the presence
            // completes nothing either
            Assert.That(Texts() + ",enters " + s_enterCompletions, Is.EqualTo("fallback,enters 0"));
        }

        private static Action<int> s_setOwnEnterTick;

        // Renders the presence only from its own update on, so the render that queues the enter is that update's.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OwnUpdateEnterBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOwnEnterTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return tick == 0
                ? V.Label(text: "ok")
                : V.Fragment(new VNode[]
                {
                    V.AnimatePresence(key: "presence", initial: false, children: new VNode[]
                    {
                        V.Motion(name: "item-a", key: "a", transition: StyleTransition.Fade,
                            onEnterComplete: () => s_enterCompletions++),
                    }),
                    V.Component(ThrowerRender, key: "thrower"),
                });
        }

        [Component(Compiler = false)]
        private static VNode OwnUpdateEnterHostRender()
            => V.Div(children: new VNode[] { V.Component(OwnUpdateEnterBoundaryRender, key: "boundary") });

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base takes this catch on the aborting path. What this pins is
        // that the catch the boundary's own reconcile takes leaves the sibling on its own row as well.
        [Test]
        public void Given_AnInlineSiblingBehindABoundaryWhoseOwnUpdateInsertedARowBeforeFailing_When_TheSiblingUpdates_Then_ItRewritesOnlyItsOwnRow()
        {
            // Arrange — the failed update's leaf list takes the fast path and inserts a row before the throw
            using var mounted = V.Mount(_root, V.Component(RowsHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;
            s_setOwnRowsTick.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            s_setSiblingCount.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the fallback is read beside the sibling's rows, since a boundary that never caught leaves
            // the sibling one row too
            var labels = Texts().Split(',');
            Assert.That(labels.Contains("fallback") + "|" + string.Join(",", labels.Where(text => text.StartsWith("s:"))),
                Is.EqualTo("True|s:1"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base takes this catch on the aborting path. What this pins is
        // that the catch the boundary's own reconcile takes leaves the sibling on its own row as well.
        [Test]
        public void Given_AnInlineSiblingBehindABoundaryWhoseOwnUpdateMountsAPortalWhoseContentThrows_When_TheSiblingUpdates_Then_ItRewritesOnlyItsOwnRow()
        {
            // Arrange — the Portal's content mounts in the drain that ends the boundary's own pass
            using var mounted = V.Mount(_root, V.Component(PortalRowsHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;
            s_setOwnRowsTick.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            s_setSiblingCount.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the fallback is read beside the sibling's rows, since a boundary that never caught leaves
            // the sibling one row too
            var labels = Texts().Split(',');
            Assert.That(labels.Contains("fallback") + "|" + string.Join(",", labels.Where(text => text.StartsWith("s:"))),
                Is.EqualTo("True|s:1"));
        }

        private static Action<int> s_setOwnRowsTick;
        private static Action<int> s_setSiblingCount;

        [Component(Compiler = false)]
        private static VNode RowsSiblingRender()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_setSiblingCount = setCount;
            return V.Label(text: "s:" + count);
        }

        // Its output is host leaves only, so its own reconcile takes the fast path.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode RowsBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOwnRowsTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return tick == 0
                ? V.Fragment(new VNode[] { V.Label(text: "a") })
                : V.Fragment(new VNode[]
                {
                    V.Label(text: "a"),
                    V.Label(text: "b"),
                    V.Div(children: new VNode[] { V.Component(ThrowerRender, key: "thrower") }),
                });
        }

        [Component(Compiler = false)]
        private static VNode RowsHostRender()
            => V.Div(children: new VNode[]
            {
                V.Component(RowsBoundaryRender, key: "boundary"),
                V.Component(RowsSiblingRender, key: "sibling"),
            });

        // Its first row is the same Button before and after the update, since the fallback is diffed against the rows
        // before the update.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode PortalRowsBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOwnRowsTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return tick == 0
                ? V.Button(text: "open", onClick: () => { })
                : V.Fragment(new VNode[]
                {
                    V.Button(text: "open", onClick: () => { }),
                    V.Portal(s_target, new VNode[] { V.Component(ThrowerRender, key: "dialog") }),
                });
        }

        [Component(Compiler = false)]
        private static VNode PortalRowsHostRender()
            => V.Div(children: new VNode[]
            {
                V.Component(PortalRowsBoundaryRender, key: "boundary"),
                V.Component(RowsSiblingRender, key: "sibling"),
            });

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base records the Suspense this update suspends as well. What
        // this pins is that the catch armed on the boundary's own reconcile puts no record back when it caught nothing.
        [Test]
        public void Given_ABoundaryWhoseOwnUpdateSuspendsItsSuspenseWithoutThrowing_When_ThatUpdateCommits_Then_TheSuspenseIsRecordedAsShowingItsFallback()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SuspendingOwnUpdateHostRender, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setSuspendingOwnTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts() + "|" + mounted.Root.Reconciler.Context.AnyBoundaryShowingFallback,
                Is.EqualTo("loading|True"));
        }

        private static Action<int> s_setSuspendingOwnTick;

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SuspendingOwnUpdateBoundaryRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setSuspendingOwnTick = setTick;
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Suspense(
                fallback: V.Label(text: "loading"),
                children: new VNode[] { tick == 0 ? V.Label(text: "ready") : V.Component(PendingReaderRender, key: "reader") });
        }

        [Component(Compiler = false)]
        private static VNode SuspendingOwnUpdateHostRender()
            => V.Div(children: new VNode[] { V.Component(SuspendingOwnUpdateBoundaryRender, key: "boundary") });

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_AnEnterWithNothingToPlayInAFailedOutput_When_TheBoundaryCatchesOnMount_Then_ItsCompletionNeverRuns()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(EnterHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert — the fallback is read with the count, since a mount that rendered nothing completes nothing
            Assert.That(Texts() + ",enters " + s_enterCompletions, Is.EqualTo("fallback,enters 0"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base completes this enter inside the walk of a render that commits.
        // The completion now waits for the end of the pass, and that it still runs there is what this pins.
        [Test]
        public void Given_AnEnterWithNothingToPlayInAnOutputThatCommits_When_ItMounts_Then_ItsCompletionRunsOnce()
        {
            // Arrange
            s_throws = false;

            // Act
            using var mounted = V.Mount(_root, V.Component(EnterHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(s_enterCompletions, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_AnEnterWithNothingToPlayAheadOfABoundary_When_TheBoundaryCatchesOnMount_Then_ThatEnterCompletesOnce()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(EnterAheadHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert — the fallback is read with the count, since a boundary that never caught takes nothing back
            Assert.That(Texts() + ",enters " + s_enterCompletions, Is.EqualTo("fallback,enters 1"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the merge base drops the enter a failed render queued when its boundary
        // catches on the aborting path. What this pins is that it still does where the boundary is above the updating
        // component, which is not catching in the walk.
        [Test]
        public void Given_AnEnterWithNothingToPlayInAComponentsOwnUpdate_When_ABoundaryAboveItCatchesOnTheAbortingPath_Then_ItsCompletionNeverRuns()
        {
            // Arrange — the update is the component's own pass, so the boundary above it catches on the aborting path
            using var mounted = V.Mount(_root, V.Component(AbortedEnterHostRender, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setAbortedEnterTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the fallback is read with the count, since an update that commits completes the enter
            Assert.That(Texts() + ",enters " + s_enterCompletions, Is.EqualTo("fallback,enters 0"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AComponentsOwnUpdateMountingAChildWhoseFirstRenderThrows_When_ABoundaryAboveItCatchesOnTheAbortingPath_Then_TheChildIsDisposed()
        {
            // Arrange — the update is the component's own pass, so the boundary above it catches on the aborting path
            s_mountFailChild = null;
            using var mounted = V.Mount(_root, V.Component(MountFailHostRender, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setMountFailShown.Invoke(true);
            mounted.FlushStateForTest();

            // Assert — the fallback is read with it, since a child whose render does not throw stays mounted
            Assert.That(Texts() + "," + (s_mountFailChild?.IsDisposed == true), Is.EqualTo("fallback,True"));
        }

        private static Action<bool> s_setMountFailShown;
        private static ComponentFiber s_mountFailChild;

        [Component(Compiler = false)]
        private static VNode MountFailChildRender()
        {
            s_mountFailChild = FiberAmbientStack.Current;
            throw new InvalidOperationException("Mount throw");
        }

        [Component(Compiler = false)]
        private static VNode MountFailParentRender()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_setMountFailShown = setShown;
            return shown ? V.Component(MountFailChildRender, key: "child") : V.Label(text: "parent");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode MountFailBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Component(MountFailParentRender, key: "parent");
        }

        [Component(Compiler = false)]
        private static VNode MountFailHostRender()
            => V.Div(children: new VNode[] { V.Component(MountFailBoundaryRender, key: "boundary") });

        private static Action<int> s_setAbortedEnterTick;

        [Component(Compiler = false)]
        private static VNode AbortedEnterInnerRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setAbortedEnterTick = setTick;
            if (tick == 0) return V.Label(text: "inner");
            return V.Fragment(new VNode[]
            {
                V.AnimatePresence(key: "presence", initial: false, children: new VNode[]
                {
                    V.Motion(name: "item-a", key: "a", transition: StyleTransition.Fade,
                        onEnterComplete: () => s_enterCompletions++),
                }),
                V.ScrollView(onCreated: _ => throw new InvalidOperationException("Element callback throw")),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode AbortedEnterBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Component(AbortedEnterInnerRender, key: "inner");
        }

        [Component(Compiler = false)]
        private static VNode AbortedEnterHostRender()
            => V.Div(children: new VNode[] { V.Component(AbortedEnterBoundaryRender, key: "boundary") });

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_AnInheritingEnterBlockedInAFailedOutput_When_TheBoundaryCatchesOnMount_Then_ItsCompletionNeverRuns()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(
                _root, V.Component(InheritedEnterHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert — the fallback is read with the count, since a mount that rendered nothing completes nothing
            Assert.That(Texts() + ",enters " + s_enterCompletions, Is.EqualTo("fallback,enters 0"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        // Before that, as characterization: the merge base completes this enter inside the walk of a render that commits.
        // The completion now waits for the end of the pass, and that it still runs there is what this pins.
        [Test]
        public void Given_AnInheritingEnterBlockedInAnOutputThatCommits_When_ItMounts_Then_ItsCompletionRunsOnce()
        {
            // Arrange
            s_throws = false;

            // Act
            using var mounted = V.Mount(
                _root, V.Component(InheritedEnterHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(s_enterCompletions, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_ASuspenseShowingItsFallbackInAFailedOutput_When_TheBoundaryCatchesOnMount_Then_NoSuspenseFallbackIsRecordedAsShown()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(
                _root, V.Component(SuspenseFailedHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert — the screen is read beside the record, since a mount that rendered nothing records nothing
            Assert.That(Texts() + "|" + mounted.Root.Reconciler.Context.AnyBoundaryShowingFallback,
                Is.EqualTo("fallback|False"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_APortalWhoseChildrenGrowAheadOfAThrow_When_TheBoundaryCatchesOnAnUpdate_Then_TheTargetKeepsNothing()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(PortalHostRender, key: "host"), CaughtErrors.Unlogged);
            var before = string.Join(",", s_target.Children().Select(child => child.name));
            s_throws = true;

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(before + "|" + string.Join(",", s_target.Children().Select(child => child.name)) + "|" + Texts(),
                Is.EqualTo("x||fallback"));
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode GhostBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            var key = tick == 0 ? "a" : "b";
            return V.Fragment(new VNode[]
            {
                V.AnimatePresence(key: "presence", children: new VNode[]
                {
                    V.Motion(name: "item-" + key, key: key, variants: s_fade, animate: "visible", exit: "hidden",
                        transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false),
                }),
                V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode GhostHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(name: "host", children: new VNode[] { V.Component(GhostBoundaryRender, tick, key: "boundary") });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode EnterBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.AnimatePresence(key: "presence", initial: false, children: new VNode[]
                {
                    V.Motion(name: "item-a", key: "a", transition: StyleTransition.Fade,
                        onEnterComplete: () => s_enterCompletions++),
                }),
                V.Component(ThrowerRender, key: "thrower"),
            });
        }

        // The presence's child names no animate of its own, so the enter it inherits from the Motion above is the
        // one the element's creation resolves and, under initial: false, blocks.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode InheritedEnterBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Motion(variants: s_fade, initial: "hidden", animate: "visible", children: new VNode[]
                {
                    V.AnimatePresence(key: "presence", initial: false, children: new VNode[]
                    {
                        V.Motion(key: "a", variants: s_fade, onEnterComplete: () => s_enterCompletions++, transition: StyleTransition.Fade),
                    }),
                }, transition: StyleTransition.Fade),
                V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode InheritedEnterHostRender()
            => V.Div(children: new VNode[] { V.Component(InheritedEnterBoundaryRender, key: "boundary") });

        [Component(Compiler = false)]
        private static VNode EnterAheadHostRender()
            => V.Div(children: new VNode[]
            {
                V.AnimatePresence(key: "presence", initial: false, children: new VNode[]
                {
                    V.Motion(name: "item-a", key: "a", transition: StyleTransition.Fade,
                        onEnterComplete: () => s_enterCompletions++),
                }),
                V.Component(BoundaryRender, key: "boundary"),
            });

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SuspenseFailedBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(PendingReaderRender, key: "reader") }),
                V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode PendingReaderRender()
        {
            var value = Hooks.Use<int>(_ => new VelvetTaskCompletionSource<int>().Task, "pending");
            return V.Label(text: "value " + value);
        }

        [Component(Compiler = false)]
        private static VNode SuspenseFailedHostRender()
            => V.Div(children: new VNode[] { V.Component(SuspenseFailedBoundaryRender, key: "boundary") });

        [Component(Compiler = false)]
        private static VNode EnterHostRender() => V.Div(children: new VNode[] { V.Component(EnterBoundaryRender, key: "boundary") });

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode PortalBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            var children = tick == 0
                ? new VNode[] { V.Label(name: "x", text: "x") }
                : new VNode[]
                {
                    V.Label(name: "x", text: "x"),
                    V.Label(name: "y", text: "y"),
                    V.Div(name: "body", children: new VNode[] { V.Component(ThrowerRender, key: "thrower") }),
                };
            return V.Portal(s_target, children);
        }

        [Component(Compiler = false)]
        private static VNode PortalHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(name: "host", children: new VNode[] { V.Component(PortalBoundaryRender, tick, key: "boundary") });
        }

        #endregion

        #region Where the original error goes after the fallback's own

        private static string s_outerSaw;

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this fixture reads the pool's rented-out counts changed.
        // VNodePoolTestAccess now finds the event-array sets by their type rather than by the old name.
        [Test]
        public void Given_AFallbackWhoseContentThrowsUnderABoundaryCatchingInTheWalk_When_TheChildThrows_Then_TheOuterBoundaryReceivesTheContentsError()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(RecordingHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts() + "|" + s_outerSaw, Is.EqualTo("outer-fallback|Broken fallback content"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AnOuterBoundaryThatDeclinesTheFallbacksError_When_NoBoundaryAboveItCatchesThat_Then_TheRootUnmountsTheTree()
        {
            // Arrange
            s_throws = true;
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: Broken fallback content");

            // Act
            using var mounted = V.Mount(_root, V.Component(DecliningHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts(), Is.EqualTo(""));
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode RecordingOuterRender()
        {
            Hooks.UseFallback(ex =>
            {
                s_outerSaw = ex.Message;
                return V.Label(text: "outer-fallback");
            });
            return V.Component(BrokenFallbackBoundaryRender, key: "inner");
        }

        [Component(Compiler = false)]
        private static VNode RecordingHostRender() => V.Div(children: new VNode[] { V.Component(RecordingOuterRender, key: "outer") });

        // Declines the fallback content's error, by giving no fallback for it, and catches the original one.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode DecliningOuterRender()
        {
            Hooks.UseFallback(ex => ex.Message == "Broken fallback content" ? null : V.Label(text: "declined-fallback"));
            return V.Component(BrokenFallbackBoundaryRender, key: "inner");
        }

        [Component(Compiler = false)]
        private static VNode DecliningHostRender()
            => V.Div(children: new VNode[]
            {
                V.Component(DecliningOuterRender, key: "outer"),
                V.Label(text: "sibling"),
            });

        #endregion

        #region An element callback's error below a boundary

        private static int s_callbackSetups;
        private static int s_callbackCleanups;

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the merge base takes this error on the aborting path, which disposes what
        // the element built. What this pins is that the catch in the walk leaves no effect under the element set up.
        [Test]
        public void Given_AnElementCallbackErrorBelowABoundary_When_TheBoundaryCatchesOnMount_Then_NoEffectUnderTheElementIsLeftSetUp()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(CallbackHostRender, key: "host"), CaughtErrors.Unlogged);

            // Act
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(s_callbackSetups - s_callbackCleanups, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_ASiblingAheadOfABoundaryInAFragment_When_TheBoundaryCatchesAnElementCallbackErrorOnMount_Then_TheSiblingRendersBesideTheFallback()
        {
            // Act
            using var mounted = V.Mount(_root, V.Component(SiblingAheadOfCallbackBoundaryInFragmentRender, key: "host"),
                CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts(), Is.EqualTo("sibling,fallback"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_ASiblingAheadOfABoundaryInAnElement_When_TheBoundaryCatchesAnElementCallbackErrorOnMount_Then_TheSiblingRendersBesideTheFallback()
        {
            // Act
            using var mounted = V.Mount(_root, V.Component(SiblingAheadOfCallbackBoundaryInElementRender, key: "host"),
                CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts(), Is.EqualTo("sibling,fallback"));
        }

        [Component(Compiler = false)]
        private static VNode SiblingAheadOfCallbackBoundaryInFragmentRender()
            => V.Fragment(new VNode[]
            {
                V.Component(SiblingRender, key: "sibling"),
                V.Component(CallbackBoundaryRender, key: "boundary"),
            });

        [Component(Compiler = false)]
        private static VNode SiblingAheadOfCallbackBoundaryInElementRender()
            => V.Div(children: new VNode[]
            {
                V.Component(SiblingRender, key: "sibling"),
                V.Component(CallbackBoundaryRender, key: "boundary"),
            });

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AWrapElementThatFailsBelowABoundary_When_TheBoundaryCatchesOnMount_Then_TheFallbackShowsAndTheElementsRefNeverRuns()
        {
            // Act — the element's ref is queued before its wrapElement runs
            using var mounted = V.Mount(_root, V.Component(WrapHostRender, key: "host"), CaughtErrors.Unlogged);
            mounted.FlushEffectsForTest();

            // Assert — the sibling after the boundary is read with it, since a catch that stops the mount's walk
            // leaves that sibling uncreated
            Assert.That(Texts() + ", refs " + s_wrapRefSetups, Is.EqualTo("fallback,after, refs 0"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AnElementABoundaryRendersItselfWhoseCallbackFails_When_ItsParentsRenderCreatesIt_Then_ThatBoundaryCatchesIt()
        {
            // Arrange — the element is the inner boundary's own output, with no component between them
            using var mounted = V.Mount(_root, V.Component(SelfCatchHostRender, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setSelfCatchTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("inner-fallback,inner-sib,after"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AnElementABoundaryRendersItselfWhoseRefSetupFails_When_ItMounts_Then_ThatBoundaryCatchesIt()
        {
            // Act — the ref is set up once the mount's pass has ended
            using var mounted = V.Mount(_root, V.Component(RefCatchOuterRender, key: "outer"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts(), Is.EqualTo("inner-fallback,inner-sib"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_ItsParentsRenderRemovesItsChild_Then_TheBoundaryCatchesOnceThatRenderHasCommitted()
        {
            // Arrange — the removed child is no V.Motion, so the error goes to a boundary
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);

            // Act
            var rendered = TicksOfTheExitFailHost(mounted);

            // Assert
            Assert.That(rendered, Is.EqualTo("o-fallback,tail:1 | o-fallback,tail:2"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceBesideABoundaryWhoseOnExitCompleteFails_When_OneRenderRemovesBothChildren_Then_TheOtherPresencesChildLeavesAndItsExitCompletes()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, true, key: "host"), CaughtErrors.Unlogged);

            // Act
            var rendered = TicksOfTheExitFailHost(mounted);

            // Assert
            Assert.That(rendered + ", exits " + s_exitFailCompletions, Is.EqualTo("o-fallback,tail:1 | o-fallback,tail:2, exits 1"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base logged the error and took the child away in the removing render.
        // The flush added runs the render that drops the child now.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_ItsMotionChildLeaves_Then_NoBoundaryTakesTheError()
        {
            // Arrange — Framer Motion calls it from a Motion's exit promise
            s_exitFailChild = () => V.Motion(key: "exiting", transition: StyleTransitionConfig.None,
                children: new VNode[] { V.Label(text: "m") });
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: Exit complete throw");

            // Act — the last flush runs the render the settled exit asks for, which drops the child
            s_setExitFailTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("tail:1"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base logged the error and took the child away in the removing render.
        // The flush added runs the render that drops the child now.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_ItsChildHoldsAMotionInsideAnElement_Then_NoBoundaryTakesTheError()
        {
            // Arrange — the Motion is no anchor of the child, which is a plain element
            s_exitFailChild = () => V.Div(key: "exiting", children: new VNode[]
            {
                V.Motion(transition: StyleTransitionConfig.None, children: new VNode[] { V.Label(text: "m") }),
            });
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: Exit complete throw");

            // Act — the last flush runs the render the settled exit asks for, which drops the child
            s_setExitFailTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("tail:1"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_ItsChildIsAnElementHoldingNoMotion_Then_TheBoundaryCatches()
        {
            // Arrange — the element holds children of its own, none of them a Motion
            s_exitFailChild = () => V.Div(key: "exiting", children: new VNode[] { V.Label(text: "plain") });
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setExitFailTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("o-fallback,tail:1"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_ItsChildHoldsOnlyAnInnerPresencesMotion_Then_TheBoundaryCatches()
        {
            // Arrange — the Motion is the inner presence's child, whose exit is that presence's
            s_exitFailChild = () => V.Div(key: "exiting", children: new VNode[]
            {
                V.AnimatePresence(key: "inner", children: new VNode[]
                {
                    V.Motion(key: "im", transition: StyleTransitionConfig.None, children: new VNode[] { V.Label(text: "m") }),
                }),
            });
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setExitFailTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("o-fallback,tail:1"));
        }

        // The onExitComplete of a presence whose child holds a Motion in a Portal is read as a Motion's: the Motion
        // sits in the Portal's target, not under the child's own element.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_ItsChildHoldsAMotionInsideAPortal_Then_NoBoundaryTakesTheError()
        {
            // Arrange
            s_exitFailChild = () => V.Div(key: "exiting", children: new VNode[]
            {
                V.Portal(s_target, new VNode[]
                {
                    V.Motion(transition: StyleTransitionConfig.None, children: new VNode[] { V.Label(text: "m") }),
                }),
            });
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: Exit complete throw");

            // Act
            s_setExitFailTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("tail:1"));
        }

        // A Portal of the presence's child is read over the slots its own children took in the target, which another
        // Portal's Motion in the same target sits just behind.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_ItsChildHoldsAPortalBesideAnotherPortalsMotion_Then_TheBoundaryCatches()
        {
            // Arrange
            s_exitFailChild = () => V.Div(key: "exiting", children: new VNode[]
            {
                V.Portal(s_target, new VNode[] { V.Label(text: "plain") }),
            });
            s_exitFailNeighbour = () => V.Portal(s_target, new VNode[]
            {
                V.Motion(transition: StyleTransitionConfig.None, children: new VNode[] { V.Label(text: "m") }),
            });
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setExitFailTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("o-fallback,tail:1"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AMotionInABoundaryWhoseOnEnterCompleteFails_When_ItsEnterPlaysNothing_Then_NoBoundaryTakesTheError()
        {
            // Arrange — Framer Motion's onAnimationComplete runs in a promise
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: Enter complete throw");

            // Act
            using var mounted = V.Mount(_root, V.Component(EnterFailHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts(), Is.EqualTo("motion,sibling"));
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode EnterFailBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Component(EnterFailChildRender, key: "child"),
                V.Label(text: "sibling"),
            });
        }

        // The presence is rendered below the boundary, not by it, so the completion's owner has the boundary above it.
        [Component(Compiler = false)]
        private static VNode EnterFailChildRender()
            => V.AnimatePresence(key: "presence", initial: false, children: new VNode[]
            {
                V.Motion(name: "item-a", key: "a", transition: StyleTransition.Fade,
                    onEnterComplete: () => throw new InvalidOperationException("Enter complete throw"),
                    children: new VNode[] { V.Label(text: "motion") }),
            });

        [Component(Compiler = false)]
        private static VNode EnterFailHostRender()
            => V.Div(children: new VNode[] { V.Component(EnterFailBoundaryRender, key: "boundary") });

        // A removal the pass never committed completes nothing: the sibling boundary's catch stops the walk the
        // presence is expanded in, and the removals that walk owed do not run.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceBesideABoundaryThatAbortsTheWalk_When_ThatRenderRemovesItsChild_Then_OnExitCompleteNeverRuns()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AbortedExitHostRender, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setAbortedExitTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert — the fallback is read with the count, since a render that stops no walk completes the exit
            Assert.That((Texts().StartsWith("o-fallback"), s_abortedExits), Is.EqualTo((true, 0)));
        }

        // The render the abort discarded is taken again, and the removal it skipped completes then, once: a presence
        // that had forgotten the child would find nothing to remove, and one that completed in the aborted render
        // would complete twice over the two.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceWhoseRemovalAnAbortedRenderSkipped_When_TheHostRendersAgain_Then_OnExitCompleteRunsOnceAndOnlyThen()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AbortedExitHostRender, key: "host"), CaughtErrors.Unlogged);
            s_setAbortedExitTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            var afterTheAbortedRender = s_abortedExits;

            // Act
            s_setAbortedExitTick.Invoke(2);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That((afterTheAbortedRender, s_abortedExits), Is.EqualTo((0, 1)));
        }

        private static Action<int> s_setAbortedExitTick;
        private static int s_abortedExits;

        // The element the render that follows creates raises an error the boundary catches on the aborting path.
        [Component(Compiler = false)]
        private static VNode AbortingChildRender(int tick)
            => tick == 0 ? V.Label(text: "child") : AbortingElement.Raising("Walk throw");

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode AbortingBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "o-fallback"));
            return V.Component(AbortingChildRender, tick, key: "child");
        }

        [Component(Compiler = false)]
        private static VNode AbortedExitHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setAbortedExitTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(AbortingBoundaryRender, tick, key: "o"),
                V.AnimatePresence(key: "p", onExitComplete: () => s_abortedExitCallback(),
                    children: tick == 0 ? new VNode[] { s_abortedExitChild() } : Array.Empty<VNode>()),
                V.Label(text: "tail:" + tick),
            });
        }

        private static Func<VNode> s_abortedExitChild;
        private static Action s_abortedExitCallback;

        // A subscription the failed output made is released when the boundary catches, and its unsubscribe fails. The
        // boundary is the nearest mounted ancestor of that output, so the failure is its own and nothing is uncaught.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AnUnsubscribeThatFailsInAFailedOutputBelowABoundary_When_TheBoundaryCatchesInTheWalkOfAnElementItMounts_Then_TheFallbackShowsWithNothingUncaught()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(SubscribedFailureHostRender, key: "host"), CaughtErrors.Unlogged);

            // Assert — an uncaught error logged on the way fails the case as well
            Assert.That(Texts(), Is.EqualTo("fallback"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AnUnsubscribeThatFailsInAFailedOutputOfABoundary_When_TheBoundaryCatchesInItsOwnReconcile_Then_TheFallbackShowsWithNothingUncaught()
        {
            // Arrange
            s_throws = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(SubscribedFailureBoundaryRender, key: "boundary"), CaughtErrors.Unlogged);

            // Assert — an uncaught error logged on the way fails the case as well
            Assert.That(Texts(), Is.EqualTo("fallback"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base runs the removed child's cleanup in the walk, and the passive flush
        // added here finds nothing left. Have FiberEffects.StageDeletedPassiveCleanups drop the cleanups rather than stage
        // them and nothing is reported.
        [Test]
        public void Given_ABoundaryWhoseCommittedChildsCleanupThrows_When_ASiblingsUpdateThrows_Then_TheBoundaryReportsTheCleanupErrorAfterTheRenderError()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SwapCleanupBoundaryRender, key: "boundary"),
                new MountOptions { OnCaughtError = (exception, _) => s_swapReports.Add(exception.Message) });
            mounted.FlushEffectsForTest();

            // Act — the catch swaps the fallback in, which unmounts the child whose cleanup throws, and its passive
            // cleanup runs once the commit's passive effects flush
            s_setSwapThrowerTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(string.Join(",", s_swapReports), Is.EqualTo("Swap render throw,Swap cleanup throw"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base runs the removed child's cleanup in the walk, and the passive flush
        // added here finds nothing left. Have FiberEffects.StageDeletedPassiveCleanups drop the cleanups rather than stage
        // them and nothing is reported.
        // The list's row is mounted on an anchor of its own and is disposed before it unmounts what it rendered, so the
        // walk from the child whose cleanup throws starts at a fiber already torn down.
        [Test]
        public void Given_AListRowWhoseChildsCleanupThrows_When_TheListLeavesBelowABoundary_Then_TheBoundaryCatchesIt()
        {
            // Arrange — the viewport height a geometry pass would have left, so the host's re-render renders a row
            using var mounted = V.Mount(_root, V.Component(ListBoundaryRender, key: "boundary"),
                new MountOptions { OnCaughtError = (exception, _) => s_swapReports.Add(exception.Message) });
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(mounted.Root.Reconciler.Context.VirtualListControllers[_root.Q<ScrollView>()], 50f);
            s_setListTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Act
            s_setListTick.Invoke(2);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(string.Join(",", s_swapReports), Is.EqualTo("List row child cleanup throw"));
        }

        private static Action<int> s_setListTick;

        [Component(Compiler = false)]
        private static VNode ListRowChildRender()
        {
            Hooks.UseEffect(
                (Func<Action>)(() => () => throw new InvalidOperationException("List row child cleanup throw")),
                Array.Empty<object>());
            return V.Label(text: "row-child");
        }

        [Component(Compiler = false)]
        private static VNode ListRowRender() => V.Div(children: new VNode[] { V.Component(ListRowChildRender, key: "child") });

        [Component(Compiler = false)]
        private static VNode ListHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setListTick = setTick;
            if (tick > 1) return V.Label(text: "gone");
            return V.VirtualList(
                items: tick > 0 ? new[] { "a" } : Array.Empty<string>(),
                keySelector: item => item,
                itemHeight: 50f,
                renderer: item => V.Component(ListRowRender, key: item),
                overscan: 0,
                key: "list");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ListBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "list-fallback"));
            return V.Component(ListHostRender, key: "host");
        }

        private static readonly System.Collections.Generic.List<string> s_swapReports = new();
        private static Action<int> s_setSwapThrowerTick;

        [Component(Compiler = false)]
        private static VNode SwapCleanupChildRender()
        {
            Hooks.UseEffect((Func<Action>)(() => () => throw new InvalidOperationException("Swap cleanup throw")),
                Array.Empty<object>());
            return V.Label(text: "cleanup-child");
        }

        [Component(Compiler = false)]
        private static VNode SwapThrowerRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setSwapThrowerTick = setTick;
            if (tick > 0) throw new InvalidOperationException("Swap render throw");
            return V.Label(text: "thrower");
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base runs the removed child's cleanup in the walk, and the passive flush
        // added here finds nothing left. Have FiberEffects.StageDeletedPassiveCleanups drop the cleanups rather than stage
        // them and nothing is reported.
        // React's commit-phase capture of a deletion's error starts at the nearest ancestor outside the deletion,
        // so a boundary removed with the component whose cleanup throws does not catch it.
        [Test]
        public void Given_ABoundaryRemovedWithAChildWhoseCleanupThrows_When_ARenderRemovesIt_Then_TheBoundaryAboveTheRemovalCatches()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(DeletedPanelOuterRender, key: "outer"),
                new MountOptions { OnCaughtError = (_, info) => s_swapReports.Add(info.ErrorBoundary) });
            mounted.FlushEffectsForTest();

            // Act
            s_setDeletedPanelTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(string.Join(",", s_swapReports), Is.EqualTo("BoundaryCatchScopeTests.DeletedPanelOuterRender"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base runs the removed child's cleanup in the walk, and the passive flush
        // added here finds nothing left. Have FiberEffects.StageDeletedPassiveCleanups drop the cleanups rather than stage
        // them and nothing is reported.
        // The element holding the boundary leaves with it, so the deletion disposes the fibers mounted under that
        // element together rather than through the orphan sweep of a component's rows.
        [Test]
        public void Given_ABoundaryRemovedWithTheElementHoldingIt_When_ItsChildsCleanupThrows_Then_TheBoundaryAboveTheRemovalCatches()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(DeletedPanelInElementOuterRender, key: "outer"),
                new MountOptions { OnCaughtError = (_, info) => s_swapReports.Add(info.ErrorBoundary) });
            mounted.FlushEffectsForTest();

            // Act
            s_setDeletedPanelTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(string.Join(",", s_swapReports),
                Is.EqualTo("BoundaryCatchScopeTests.DeletedPanelInElementOuterRender"));
        }

        private static Action<int> s_setDeletedPanelTick;

        [Component(Compiler = false)]
        private static VNode DeletedPanelInElementHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setDeletedPanelTick = setTick;
            return tick == 0
                ? V.Div(name: "panel-holder", children: new VNode[] { V.Component(DeletedPanelRender, key: "panel") })
                : V.Label(text: "removed");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode DeletedPanelInElementOuterRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return V.Component(DeletedPanelInElementHostRender, key: "host");
        }

        [Component(Compiler = false)]
        private static VNode DeletedPanelWidgetRender()
        {
            Hooks.UseEffect(
                (Func<Action>)(() => () => throw new InvalidOperationException("Deleted panel cleanup throw")),
                Array.Empty<object>());
            return V.Label(text: "widget");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode DeletedPanelRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "panel-fallback"));
            return V.Component(DeletedPanelWidgetRender, key: "widget");
        }

        [Component(Compiler = false)]
        private static VNode DeletedPanelHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setDeletedPanelTick = setTick;
            return V.Div(children: new VNode[] { tick == 0 ? V.Component(DeletedPanelRender, key: "panel") : null });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode DeletedPanelOuterRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return V.Component(DeletedPanelHostRender, key: "host");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SwapCleanupBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Component(SwapCleanupChildRender, key: "child"),
                V.Component(SwapThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode SubscribingRender()
        {
            Hooks.UseSyncExternalStore(_ => () => throw new InvalidOperationException("Unsubscribe throw"), () => 0);
            return V.Label(text: "subscribed");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SubscribedFailureBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Component(SubscribingRender, key: "subscribing"),
                V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode SubscribedFailureHostRender()
            => V.Div(children: new VNode[] { V.Component(SubscribedFailureBoundaryRender, key: "boundary") });

        // The Motion the skipped removal took is still found by the retry, so its completion is the Motion's: logged.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AMotionChildWhoseRemovalAnAbortedRenderSkipped_When_TheHostRendersAgainAndOnExitCompleteFails_Then_NoBoundaryTakesTheError()
        {
            // Arrange
            s_abortedExitChild = () => V.Motion(key: "a", transition: StyleTransitionConfig.None,
                children: new VNode[] { V.Label(text: "m") });
            s_abortedExitCallback = () => throw new InvalidOperationException("Exit complete throw");
            using var mounted = V.Mount(_root, V.Component(MotionRoutedRootRender, key: "root"), CaughtErrors.Unlogged);
            s_setAbortedExitTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: Exit complete throw");

            // Act
            s_setAbortedExitTick.Invoke(2);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(Texts().Contains("q-fallback"), Is.False);
        }

        // The Motion element the presence kept for the key is still known to the render that drops the ghost next.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AMotionChildWhoseDropAnAbortedRenderSkipped_When_TheDropIsPutBack_Then_ThePresenceKeepsItsMotionElement()
        {
            // Arrange — the child's exit settles, so the render the boundary aborts is the one dropping it
            s_abortedExitChild = () => V.Motion(key: "a", transition: StyleTransitionConfig.None,
                children: new VNode[] { V.Label(text: "m") });
            using var mounted = V.Mount(_root, V.Component(AbortedDropHostRender, key: "host"), CaughtErrors.Unlogged);
            s_setAbortedExitTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Act
            s_setAbortedExitTick.Invoke(2);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(mounted.Root.Reconciler.Context.PresenceStates.Values.Single().MotionElements.ContainsKey("a"),
                Is.True);
        }

        // A drop the abort skipped is still a finished exit to the render after it, which drops the ghost rather than
        // starting its exit over.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base removed the child in the removing render and completed its exit
        // once. No drop was left for an abort to skip there.
        [Test]
        public void Given_AGhostWhoseDropAnAbortedRenderSkipped_When_TheHostRendersAgain_Then_ItsExitDoesNotCompleteAgain()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AbortedDropHostRender, key: "host"), CaughtErrors.Unlogged);
            s_setAbortedExitTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            s_setAbortedExitTick.Invoke(2);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Act
            s_setAbortedExitTick.Invoke(3);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(s_abortedExits, Is.EqualTo(1));
        }

        // A component under the ghost's element stands with the leaves the abort left on screen.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AGhostWhoseDropAnAbortedRenderSkipped_When_ThatRenderEnds_Then_AComponentUnderItIsNotDisposed()
        {
            // Arrange
            s_abortedExitChild = () => V.Div(key: "a", children: new VNode[] { V.Component(GhostEffectRender, key: "g") });
            using var mounted = V.Mount(_root, V.Component(AbortedDropHostRender, key: "host"), CaughtErrors.Unlogged);
            mounted.FlushEffectsForTest();
            s_setAbortedExitTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Act
            s_setAbortedExitTick.Invoke(2);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_ghostCleanups, Is.EqualTo(0));
        }

        private static int s_ghostCleanups;

        [Component(Compiler = false)]
        private static VNode GhostEffectRender()
        {
            Hooks.UseEffect(() => (Action)(() => s_ghostCleanups++), Array.Empty<object>());
            return V.Label(text: "g");
        }

        // The boundary aborts the walk only once the presence's child is gone from its children, in the render the
        // settled exit asks for, which drops the ghost.
        [Component(Compiler = false)]
        private static VNode AbortedDropHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setAbortedExitTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(AbortingBoundaryRender, tick >= 2 ? 1 : 0, key: "o"),
                V.AnimatePresence(key: "p", onExitComplete: () => s_abortedExitCallback(),
                    children: tick == 0 ? new VNode[] { s_abortedExitChild() } : Array.Empty<VNode>()),
                V.Label(text: "tail:" + tick),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode MotionRoutedRootRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "q-fallback"));
            return V.Component(AbortedExitHostRender, key: "host");
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base put the ghost back after the abort as well.
        // The removing render goes through one drain, since a later fiber's door in FlushStateForTest's walk would run
        // the settle and render the owner's drop before the render the boundary aborts.
        // The presence's owner is an inline child the host's pass re-renders, and the boundary that aborts comes after it.
        [Test]
        public void Given_APresenceWhoseOwnerIsAnInlineChildOfAnAbortedPass_When_ItsGhostDropIsPutBack_Then_ThePresenceStillCommitsTheGhost()
        {
            // Arrange — the child's exit settles, so the pass the boundary aborts is the one dropping it
            using var mounted = V.Mount(_root, V.Component(PoolGhostHostRender, key: "host"), CaughtErrors.Unlogged);
            s_setPoolGhostTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Act
            s_setPoolGhostTick.Invoke(2);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(mounted.Root.Reconciler.Context.PresenceStates.Values.Single().Committed.Count, Is.EqualTo(1));
        }

        private static Action<int> s_setPoolGhostTick;

        [Component(Compiler = false)]
        private static VNode PresenceOwnerRender(int tick)
            => V.AnimatePresence(key: "p",
                children: tick == 0 ? new VNode[] { V.Label(text: "a", key: "a") } : Array.Empty<VNode>());

        [Component(Compiler = false)]
        private static VNode PoolGhostHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setPoolGhostTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(PresenceOwnerRender, tick, key: "p"),
                V.Component(AbortingBoundaryRender, tick >= 2 ? 1 : 0, key: "o"),
                V.Label(text: "tail:" + tick),
            });
        }

        // A walk that threw before its removals ran completes nothing and leaves the child to the next render.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base completed the exit once and removed the child when the read
        // resolved. The flush added runs the render that drops the child now.
        [Test]
        public void Given_ARenderThatSuspendsBesideAPresenceWithNoSuspenseAbove_When_ItRemovedAChild_Then_TheExitCompletesOnceWhenTheReadResolves()
        {
            // Arrange
            LogAssert.ignoreFailingMessages = true;
            using var mounted = V.Mount(_root, V.Component(SuspendedRemovalHostRender, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setSuspendedTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            var afterTheSuspendedRender = s_suspendedExits;
            s_suspendedSource.TrySetResult(7);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();
            mounted.FlushStateForTest();

            // Assert
            Assert.That((afterTheSuspendedRender, s_suspendedExits, Texts().Split(',').Contains("a")),
                Is.EqualTo((0, 1, false)));
        }

        private static Action<int> s_setSuspendedTick;
        private static int s_suspendedExits;
        private static VelvetTaskCompletionSource<int> s_suspendedSource;

        [Component(Compiler = false)]
        private static VNode SuspendedReaderRender(int tick)
        {
            var value = Hooks.Use<int>(_ => tick > 0 ? s_suspendedSource.Task : VelvetTask.FromResult(0), tick);
            return V.Label(text: "read:" + value);
        }

        [Component(Compiler = false)]
        private static VNode SuspendedRemovalHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setSuspendedTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(key: "p", onExitComplete: () => s_suspendedExits++,
                    children: tick == 0 ? new VNode[] { V.Label(text: "a", key: "a") } : Array.Empty<VNode>()),
                V.Component(SuspendedReaderRender, tick, key: "reader"),
            });
        }

        private static bool s_unsubscribeThrows;

        [Component(Compiler = false)]
        private static VNode FlakySubscribingRender()
        {
            Hooks.UseSyncExternalStore(
                _ => () =>
                {
                    if (s_unsubscribeThrows) throw new InvalidOperationException("Unsubscribe throw");
                },
                () => 0);
            return V.Label(text: "subscribed");
        }

        // The inner boundary is the nearest mounted ancestor of the output it disposes, so the error out of that
        // disposal is its own, and the ancestor never catches.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_AnErrorOutOfAnInnerBoundarysDisposalOfItsFailedOutput_When_TheInnerBoundaryMountsOnAnUpdate_Then_TheInnerBoundaryShowsItsFallback()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(DisposedInnerHostRender, key: "host"), CaughtErrors.Unlogged);
            s_throws = true;
            s_unsubscribeThrows = true;

            // Act
            s_setDisposedTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the ancestor's catch would replace the inner fallback with its own
            Assert.That(Texts(), Is.EqualTo("inner-fallback"));
        }

        private static Action<int> s_setDisposedTick;

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode PresenceFallbackBoundaryRender()
        {
            Hooks.UseFallback(_ => V.AnimatePresence(key: "fallback-presence",
                children: new VNode[] { V.Label(text: "inner-fallback", key: "f") }));
            return V.Fragment(new VNode[]
            {
                V.Component(FlakySubscribingRender, key: "subscribing"),
                V.Component(ThrowerRender, key: "thrower"),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode DisposedOuterBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return tick == 0 ? V.Label(text: "ok") : V.Component(PresenceFallbackBoundaryRender, key: "inner");
        }

        [Component(Compiler = false)]
        private static VNode DisposedInnerHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setDisposedTick = setTick;
            return V.Div(children: new VNode[] { V.Component(DisposedOuterBoundaryRender, tick, key: "outer") });
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceWhoseChildLeavesWithNothingToAnimate_When_ARenderRemovesItBesideALayoutEffect_Then_OnExitCompleteRunsAfterThatLayoutEffect()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(OrderedExitHostRender, key: "host"), CaughtErrors.Unlogged);
            mounted.FlushEffectsForTest();
            s_exitOrder.Clear();

            // Act
            s_setOrderedExitTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(string.Join(",", s_exitOrder), Is.EqualTo("layout:1,exit"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base registered the drain at the commit that removed the child as well.
        // The render goes through one drain, since a later fiber's door in FlushStateForTest's walk runs that drain.
        [Test]
        public void Given_APresenceWhoseChildLeavesWithNothingToAnimate_When_ARenderRemovesIt_Then_ThePassiveDrainIsRegisteredBeforeAnyFlush()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(OrderedExitHostRender, key: "host"), CaughtErrors.Unlogged);
            mounted.FlushEffectsForTest();
            s_exitOrder.Clear();

            // Act
            s_setOrderedExitTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — no passive effect is staged by this tree, so the drain is registered for the completion alone;
            // null where the completion has already run
            var registered = mounted.Root.Reconciler.Context.PassiveEffectDrainScheduled;
            Assert.That(s_exitOrder.Contains("exit") ? null : (bool?)registered, Is.True);
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the merge base completes the exit in the removing render, before its
        // owner can unmount. What this pins is that moving the completion to the passive flush keeps it.
        [Test]
        public void Given_AnExitCompletionStagedByARender_When_ItsOwnerUnmountsBeforeThePassiveFlush_Then_ItStillRuns()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(UnmountingOwnerHostRender, key: "host"), CaughtErrors.Unlogged);
            mounted.FlushEffectsForTest();
            s_setOrderedExitTick.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            s_setOwnerShown.Invoke(false);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert — Framer Motion calls it for a presence that left with an enclosing child as well
            Assert.That(s_exitOrder.Contains("exit"), Is.True);
        }

        private static Action<bool> s_setOwnerShown;

        [Component(Compiler = false)]
        private static VNode ExitOwnerRender(int tick)
            => V.AnimatePresence(key: "p", onExitComplete: () => s_exitOrder.Add("exit"),
                children: tick == 0 ? new VNode[] { V.Label(text: "a", key: "a") } : Array.Empty<VNode>());

        [Component(Compiler = false)]
        private static VNode UnmountingOwnerHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            var (shown, setShown) = Hooks.UseState(true);
            s_setOrderedExitTick = setTick;
            s_setOwnerShown = setShown;
            return V.Div(children: new VNode[] { shown ? V.Component(ExitOwnerRender, tick, key: "owner") : null });
        }

        private static Action<int> s_setOrderedExitTick;
        private static readonly System.Collections.Generic.List<string> s_exitOrder = new();

        [Component(Compiler = false)]
        private static VNode OrderedExitLayoutRender(int tick)
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_exitOrder.Add("layout:" + tick);
                return () => { };
            }, new object[] { tick });
            return V.Label(text: "layout:" + tick);
        }

        [Component(Compiler = false)]
        private static VNode OrderedExitHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOrderedExitTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(key: "p", onExitComplete: () => s_exitOrder.Add("exit"),
                    children: tick == 0 ? new VNode[] { V.Label(text: "a", key: "a") } : Array.Empty<VNode>()),
                V.Component(OrderedExitLayoutRender, tick, key: "layout"),
            });
        }

        private static Func<VNode> s_exitFailChild;
        private static Func<VNode> s_exitFailNeighbour;
        private static Action<int> s_setExitFailTick;
        private static int s_exitFailCompletions;

        // Each reading follows the render a settled exit asks for, which drops the child it removed.
        private string TicksOfTheExitFailHost(MountedTree mounted)
        {
            s_setExitFailTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            mounted.FlushStateForTest();
            var first = Texts();
            s_setExitFailTick.Invoke(2);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            return first + " | " + Texts();
        }

        [Component(Compiler = false)]
        private static VNode ExitFailerRender(bool shown)
            => V.AnimatePresence(key: "exit", onExitComplete: () => throw new InvalidOperationException("Exit complete throw"),
                children: shown ? s_exitFailChildren?.Invoke() ?? new VNode[] { s_exitFailChild() } : Array.Empty<VNode>());

        // Set by a case removing several children at once from the presence whose onExitComplete fails.
        private static Func<VNode[]> s_exitFailChildren;

        // A Motion with no transition names no exit target, so Framer Motion resolves its exit from a promise. Outside a
        // discrete event that runs ahead of the plain child's effect: the plain child settles last, and a boundary
        // takes the error.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_APlainChildAndAMotionWithNoExitTargetLeaveTogether_Then_TheBoundaryCatches()
        {
            // Arrange
            s_exitFailChildren = () => new VNode[]
            {
                V.Label(text: "plain", key: "plain"),
                new MotionNode
                {
                    Key = "m",
                    ElementType = typeof(VisualElement),
                    Transition = null,
                    Children = new VNode[] { V.Label(text: "m") },
                },
            };
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setExitFailTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("o-fallback,tail:1"));
        }

        // An exit pose reached on no duration resolves like an exit naming no target: motion-dom's animateMotionValue
        // skips the animation, so the exit's promise settles with nothing to wait on. A removal outside a discrete
        // event settles the promise ahead of the plain child's effect, and the plain child settles last.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_AMotionWithAnInstantExitPoseAndAPlainChildLeaveTogether_Then_TheBoundaryCatches()
        {
            // Arrange
            s_exitFailChildren = InstantPoseMotionAndPlainChild;
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setExitFailTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("o-fallback,tail:1"));
        }

        // A removal from a discrete event is an Urgent commit, which React flushes the passive effects of before any
        // promise reaction runs: the plain child settles first and the Motion's promise last, so no boundary takes the
        // error.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base read any removed V.Motion as the completion's and logged the error.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_ADiscreteEventRemovesAMotionWithAnInstantExitPoseAndAPlainChild_Then_NoBoundaryTakesTheError()
        {
            // Arrange
            s_exitFailChildren = InstantPoseMotionAndPlainChild;
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: Exit complete throw");

            // Act
            TickInADiscreteEvent();
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("tail:1"));
        }

        // The no-target Motion settles from the same promise phase, so the discrete lane reorders it the same way.
        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base read any removed V.Motion as the completion's and logged the error.
        [Test]
        public void Given_APresenceInABoundaryWhoseOnExitCompleteFails_When_ADiscreteEventRemovesAMotionWithNoExitTargetAndAPlainChild_Then_NoBoundaryTakesTheError()
        {
            // Arrange
            s_exitFailChildren = NoTargetMotionAndPlainChild;
            using var mounted = V.Mount(_root, V.Component(ExitFailHostRender, false, key: "host"), CaughtErrors.Unlogged);
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: Exit complete throw");

            // Act
            TickInADiscreteEvent();
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("tail:1"));
        }

        private static void TickInADiscreteEvent()
        {
            FiberWorkLoop.IsInDiscreteEvent = true;
            try
            {
                s_setExitFailTick.Invoke(1);
            }
            finally
            {
                FiberWorkLoop.IsInDiscreteEvent = false;
            }
        }

        private static VNode[] InstantPoseMotionAndPlainChild() => new VNode[]
        {
            V.Motion(key: "m", variants: s_fade, animate: "visible", exit: "hidden",
                transition: StyleTransitionConfig.None, children: new VNode[] { V.Label(text: "m") }, enterOnMount: false),
            V.Label(text: "plain", key: "plain"),
        };

        private static VNode[] NoTargetMotionAndPlainChild() => new VNode[]
        {
            V.Label(text: "plain", key: "plain"),
            new MotionNode
            {
                Key = "m",
                ElementType = typeof(VisualElement),
                Transition = null,
                Children = new VNode[] { V.Label(text: "m") },
            },
        };

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ExitFailBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "o-fallback"));
            return V.Component(ExitFailerRender, tick == 0, key: "ef");
        }

        [Component(Compiler = false)]
        private static VNode ExitFailHostRender(bool withPresence)
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setExitFailTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(ExitFailBoundaryRender, tick, key: "o"),
                withPresence
                    ? V.AnimatePresence(key: "p", onExitComplete: () => s_exitFailCompletions++,
                        children: tick == 0 ? new VNode[] { V.Label(text: "a", key: "a") } : Array.Empty<VNode>())
                    : null,
                V.Label(text: "tail:" + tick),
                s_exitFailNeighbour?.Invoke(),
            });
        }

        private static Action<int> s_setSelfCatchTick;

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SelfCatchInnerRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "inner-fallback"));
            return tick == 0
                ? V.Label(text: "inner-child")
                : V.ScrollView(onCreated: _ => throw new InvalidOperationException("Element callback throw"),
                    children: new VNode[] { V.Label(text: "in-scroll") });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SelfCatchOuterRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return V.Div(children: new VNode[]
            {
                V.Component(SelfCatchInnerRender, tick, key: "inner"),
                V.Label(text: "inner-sib"),
            });
        }

        [Component(Compiler = false)]
        private static VNode SelfCatchHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setSelfCatchTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(SelfCatchOuterRender, tick, key: "outer"),
                V.Label(text: "after"),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode RefCatchInnerRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "inner-fallback"));
            return V.Label(text: "inner-child", refCallback: _ => throw new InvalidOperationException("Ref setup throw"));
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode RefCatchOuterRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return V.Div(children: new VNode[]
            {
                V.Component(RefCatchInnerRender, key: "inner"),
                V.Label(text: "inner-sib"),
            });
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the merge base starts this search above the boundary, so the boundary above
        // takes the error. What this pins is that starting at the boundary still leaves its fallback's own element
        // to the boundary above, as a render error in the fallback's content goes there.
        [Test]
        public void Given_AnElementOfABoundarysFallbackWhoseCallbackFails_When_TheFallbackRenders_Then_TheBoundaryAboveCatchesIt()
        {
            // Act — the inner boundary's child throws while rendering, and the fallback that replaces it fails
            using var mounted = V.Mount(_root, V.Component(FallbackCallbackOuterRender, key: "outer"), CaughtErrors.Unlogged);

            // Assert
            Assert.That(Texts(), Is.EqualTo("outer-fallback"));
        }

        [Component(Compiler = false)]
        private static VNode RenderThrowingRender() => throw new InvalidOperationException("Render throw");

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode FallbackCallbackInnerRender()
        {
            Hooks.UseFallback(_ => V.ScrollView(onCreated: _ => throw new InvalidOperationException("Fallback callback throw"),
                children: new VNode[] { V.Label(text: "inner-fallback") }));
            return V.Component(RenderThrowingRender, key: "child");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode FallbackCallbackOuterRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return V.Div(children: new VNode[] { V.Component(FallbackCallbackInnerRender, key: "inner") });
        }

        private static int s_wrapRefSetups;

        [Component(Compiler = false)]
        private static VNode WrapThrowingRender()
            => V.Button(text: "wrapped", key: "wrapped",
                wrapElement: _ => throw new InvalidOperationException("Wrap throw"),
                refCallback: _ =>
                {
                    s_wrapRefSetups++;
                    return null;
                });

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode WrapBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Component(WrapThrowingRender, key: "wrapped");
        }

        [Component(Compiler = false)]
        private static VNode WrapHostRender()
            => V.Div(children: new VNode[]
            {
                V.Component(WrapBoundaryRender, key: "boundary"),
                V.Label(text: "after"),
            });

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_ALayoutEffectBesideAnElementWhoseCallbackFails_When_TheBoundaryCatchesOnMount_Then_ItNeverRuns()
        {
            // Act — an onCreated is a read the element's render takes, so its error is a render error, and React
            // commits nothing of a subtree whose render threw
            using var mounted = V.Mount(_root, V.Component(SiblingEffectCallbackHostRender, key: "host"), CaughtErrors.Unlogged);
            mounted.FlushEffectsForTest();

            // Assert — the fallback is read with the counts, since a mount nothing threw in sets the effect up, and
            // the sibling after the boundary with it, since a catch that stops the mount's walk leaves it uncreated
            Assert.That(Texts() + ", setups " + s_siblingLayoutSetups + ", cleanups " + s_siblingLayoutCleanups,
                Is.EqualTo("fallback,after, setups 0, cleanups 0"));
        }

        private static int s_siblingLayoutSetups;
        private static int s_siblingLayoutCleanups;

        [Component(Compiler = false)]
        private static VNode LayoutEffectSiblingRender()
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_siblingLayoutSetups++;
                return () => s_siblingLayoutCleanups++;
            }, Array.Empty<object>());
            return V.Label(text: "sibling");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SiblingEffectCallbackBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Component(LayoutEffectSiblingRender, key: "sibling"),
                V.Component(CallbackThrowingRender, key: "callback"),
            });
        }

        [Component(Compiler = false)]
        private static VNode SiblingEffectCallbackHostRender()
            => V.Div(children: new VNode[]
            {
                V.Component(SiblingEffectCallbackBoundaryRender, key: "boundary"),
                V.Label(text: "after"),
            });

        [Component(Compiler = false)]
        private static VNode EffectUnderTheElementRender()
        {
            Hooks.UseEffect(() =>
            {
                s_callbackSetups++;
                return () => s_callbackCleanups++;
            }, Array.Empty<object>());
            return V.Label(text: "under");
        }

        [Component(Compiler = false)]
        private static VNode CallbackThrowingRender()
            => V.ScrollView(onCreated: _ => throw new InvalidOperationException("Element callback throw"),
                children: new VNode[] { V.Component(EffectUnderTheElementRender, key: "under") });

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode CallbackBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Component(CallbackThrowingRender, key: "callback");
        }

        [Component(Compiler = false)]
        private static VNode CallbackHostRender() => V.Div(children: new VNode[] { V.Component(CallbackBoundaryRender, key: "boundary") });

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        [Test]
        public void Given_ARowBehindAnElementCallbackErrorABoundaryAboveCaught_When_ThatRenderCommits_Then_TheRowAfterTheBoundaryKeepsItsText()
        {
            // Arrange — the host's row behind the throwing element matches the slot the sibling after the boundary
            // moves into once the boundary's fallback has replaced the host's rows
            using var mounted = V.Mount(_root, V.Component(StoppedRowsRootRender, key: "root"), CaughtErrors.Unlogged);

            // Act
            s_setStoppedTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("outer-fallback,sibling"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this case spells its MountOptions changed.
        // OnCaughtError is now set as the init property the options take, which the base's record accepts too.
        [Test]
        public void Given_ABoundaryInsideAPendingPrimaryCatchingAnElementCallbackError_When_TheReadResolvesWithTheChildNoLongerThrowing_Then_ItRendersItsChildrenAndNothingWasReported()
        {
            // Arrange — the update mounts the boundary beside a memoized reader whose read is still pending
            var reports = 0;
            using var mounted = V.Mount(_root, V.Component(InsidePendingHostRender, key: "host"),
                new MountOptions { OnCaughtError = (_, _) => reports++ });
            s_insideThrows = true;
            s_setStoppedTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            var whilePending = Texts() + " r" + reports;
            s_insideThrows = false;

            // Act
            s_insidePending.TrySetResult(7);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That((whilePending, Texts() + " r" + reports), Is.EqualTo(("loading r0", "value 7,b-child r0")));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base removed the child in the render the boundary caught in.
        // The flush added runs the render that drops the child now.
        [Test]
        public void Given_APresenceBehindABoundaryCatchingAnElementCallbackError_When_ThatRenderRemovesItsChild_Then_TheChildLeavesTheTailUpdatesAndTheExitCompletes()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(StoppedPresenceHostRender, key: "host"), CaughtErrors.Unlogged);

            // Act — the render the boundary catches in also removes the presence's child and moves the tail on, and
            // the last flush runs the render the settled exit asks for
            s_setStoppedTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
            mounted.FlushStateForTest();

            // Assert
            Assert.That(Texts() + ", exits " + s_stoppedExitCompletions, Is.EqualTo("o-fallback,tail:1, exits 1"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the merge base expands the presence's children on the stopped walk too,
        // which records the component among them as met. What this pins is that the presence's own handling of a
        // stopped walk still does.
        [Test]
        public void Given_AComponentInAPresenceBehindABoundaryThatCaughtAnElementCallbackError_When_TheNextRenderReachesIt_Then_ItKeepsItsState()
        {
            // Arrange — the presence belongs to a component the stopped render reached, whose tree stands
            using var mounted = V.Mount(_root, V.Component(StoppedStateRootRender, key: "root"), CaughtErrors.Unlogged);
            s_setStoppedTick.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            s_setStoppedTick.Invoke(2);
            mounted.FlushStateForTest();

            // Assert — the fallback is read with it, since a render nothing stopped keeps the state as well
            Assert.That(Texts(), Is.EqualTo("o-fallback,state:1"));
        }

        private static Action<int> s_setStoppedTick;
        private static int s_statefulRenders;

        // Its state is the render count at its mount, so a remount reads a later count.
        [Component(Compiler = false)]
        private static VNode StatefulRender()
        {
            var (mountedAt, _) = Hooks.UseState(++s_statefulRenders);
            return V.Label(text: "state:" + mountedAt);
        }

        [Component(Compiler = false)]
        private static VNode StoppedStateHostRender(int tick)
            => V.Fragment(new VNode[]
            {
                V.Component(StoppedPresenceBoundaryRender, tick, key: "o"),
                V.AnimatePresence(key: "p", children: new VNode[] { V.Component(StatefulRender, key: "s") }),
            });

        // The host is rendered in this component's pass, so the host's own tree stands after a catch stops it.
        [Component(Compiler = false)]
        private static VNode StoppedStateRootRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setStoppedTick = setTick;
            return V.Div(children: new VNode[] { V.Component(StoppedStateHostRender, tick, key: "host") });
        }
        private static VelvetTaskCompletionSource<int> s_insidePending;
        private static bool s_insideThrows;
        private static int s_stoppedExitCompletions;

        [Component(Compiler = false, Memoize = true)]
        private static VNode InsidePendingReaderRender()
        {
            var value = Hooks.Use<int>(_ => s_insidePending.Task, "inside-pending");
            return V.Label(text: "value " + value);
        }

        [Component(Compiler = false)]
        private static VNode InsideChildRender()
            => s_insideThrows
                ? V.ScrollView(onCreated: _ => throw new InvalidOperationException("Element callback throw"),
                    children: new VNode[] { V.Label(text: "inner") })
                : V.Label(text: "b-child");

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode InsideBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "b-fallback"));
            return V.Component(InsideChildRender, key: "child");
        }

        [Component(Compiler = false)]
        private static VNode InsidePendingHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setStoppedTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[]
                {
                    V.Component(InsidePendingReaderRender, key: "pending"),
                    tick == 0 ? null : V.Component(InsideBoundaryRender, key: "b"),
                }),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode StoppedPresenceBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "o-fallback"));
            return tick == 0 ? V.Label(text: "o-child") : V.Component(CallbackThrowingRender, key: "callback");
        }

        // The presence's child has no exit animation, so its exit completes in the passive flush after the render
        // that removes it.
        [Component(Compiler = false)]
        private static VNode StoppedPresenceHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setStoppedTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(StoppedPresenceBoundaryRender, tick, key: "o"),
                V.AnimatePresence(key: "p", onExitComplete: () => s_stoppedExitCompletions++,
                    children: tick == 0 ? new VNode[] { V.Label(text: "a", key: "a") } : Array.Empty<VNode>()),
                V.Label(text: "tail:" + tick),
            });
        }

        [Component(Compiler = false)]
        private static VNode StoppedRowsHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setStoppedTick = setTick;
            return V.Fragment(new VNode[]
            {
                V.Label(text: "before"),
                tick == 0 ? null : V.Component(CallbackThrowingRender, key: "callback"),
                V.Label(text: "after:" + tick),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode StoppedRowsBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return V.Component(StoppedRowsHostRender, key: "host");
        }

        [Component(Compiler = false)]
        private static VNode StoppedRowsRootRender()
            => V.Div(children: new VNode[]
            {
                V.Component(StoppedRowsBoundaryRender, key: "boundary"),
                V.Label(text: "sibling"),
            });


        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as refactor: only how this case spells its MountOptions changed.
        // OnCaughtError is now set as the init property the options take, which the base's record accepts too.
        [Test]
        public void Given_ABoundaryAboveASuspenseOwnerCatchingAnElementCallbackErrorInAPrimaryThatStaysPending_When_ThatRenderCommits_Then_TheCatchIsReported()
        {
            // Arrange — the primary holds a memoized reader that bails while its read is still pending
            var reports = 0;
            using var mounted = V.Mount(_root, V.Div(children: new VNode[] { V.Component(OuterCatchBoundaryRender, key: "outer") }),
                new MountOptions { OnCaughtError = (_, _) => reports++ });

            // Act
            s_setOuterCatchTick.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert — the factory's runs are read with it, since a callback that never ran is reported by nobody
            Assert.That((s_outerCatchFactoryRuns, reports), Is.EqualTo((1, 1)));
        }

        private static Action<int> s_setOuterCatchTick;
        private static int s_outerCatchFactoryRuns;

        // Memoized with no props, so the update reaches it without rendering it again, its read still pending.
        [Component(Compiler = false, Memoize = true)]
        private static VNode MemoPendingRender()
        {
            var value = Hooks.Use<int>(_ => new VelvetTaskCompletionSource<int>().Task, "memo-pending");
            return V.Label(text: "value " + value);
        }

        // Its own update is the pass, so the boundary above it takes the callback's error on the aborting path.
        [Component(Compiler = false)]
        private static VNode OuterCatchHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setOuterCatchTick = setTick;
            return V.Suspense(
                fallback: V.Label(text: "loading"),
                children: new VNode[]
                {
                    V.Component(MemoPendingRender, key: "pending"),
                    tick == 0 ? null : V.Component(CallbackThrowingRender, key: "callback"),
                });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OuterCatchBoundaryRender()
        {
            Hooks.UseFallback(_ =>
            {
                s_outerCatchFactoryRuns++;
                return V.Label(text: "outer-fallback");
            });
            return V.Component(OuterCatchHostRender, key: "host");
        }


        #endregion

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SuspendingFallbackEnterBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Component(InsidePendingReaderRender, key: "pending"));
            return V.Component(AbortedEnterInnerRender, key: "inner");
        }

        [Component(Compiler = false)]
        private static VNode SuspendingFallbackEnterHostRender()
            => V.Div(children: new VNode[] { V.Component(SuspendingFallbackEnterBoundaryRender, key: "boundary") });

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base drops the enter a failed render queued when the fallback its
        // boundary swapped in suspends. Drop `ctx.DropCompletions(failedCompletions);` in the catch of
        // FiberSuspendSignal in TryCatch and the enter completes once the read resolves.
        [Test]
        public void Given_AnEnterInAComponentsOwnUpdate_When_TheBoundaryAboveItsFallbackSuspendsAndTheReadResolves_Then_TheEntersCompletionNeverRuns()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SuspendingFallbackEnterHostRender, key: "host"), CaughtErrors.Unlogged);
            s_setAbortedEnterTick.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            s_insidePending.TrySetResult(7);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert — the fallback is read with the count, since a catch that never happened leaves its text out
            Assert.That(Texts() + ",enters " + s_enterCompletions, Is.EqualTo("value 7,enters 0"));
        }

        private static Action<int> s_setCarriedChildTick;

        [Component(Compiler = false)]
        private static VNode CarriedChildRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setCarriedChildTick = setTick;
            if (tick > 0) throw new InvalidOperationException("Carried child throw");
            return V.Label(text: "child");
        }

        [Component(Compiler = false)]
        private static VNode ThrowsOnceTheReadResolvesRender()
        {
            Hooks.Use<int>(_ => s_insidePending.Task, "inside-pending");
            throw new InvalidOperationException("Fallback throw after the read");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode CarryingBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Component(ThrowsOnceTheReadResolvesRender, key: "fallback"));
            return V.Component(CarriedChildRender, key: "child");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode TopBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "top-fallback"));
            return V.Component(CarryingBoundaryRender, key: "carrying");
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; what aborts a pass in its file moved to AbortingElement.
        // Before that, as characterization: the base does not report the carried catch of a boundary that the render
        // it ran in disposed. Drop `&& !fiber.IsDisposed` from the call of ReportCarriedCatch in RenderAndReconcile and
        // the report reads the unmounted fiber's reconciler.
        [Test]
        public void Given_ABoundaryHoldingACarriedCatch_When_ItsFallbackThrowsOnceTheReadResolvesAndABoundaryAboveReplacesIt_Then_NothingEscapes()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(TopBoundaryRender, key: "top"), CaughtErrors.Unlogged);
            s_setCarriedChildTick.Invoke(1);
            mounted.FlushStateForTest();
            var escaped = "nothing";

            // Act
            try
            {
                s_insidePending.TrySetResult(7);
                mounted.FlushStateForTest();
                mounted.GetSchedulerForTest().DrainImmediateForTest();
                mounted.FlushEffectsForTest();
            }
            catch (Exception thrown)
            {
                escaped = thrown.GetType().Name;
            }

            // Assert
            Assert.That(Texts() + "|" + escaped, Is.EqualTo("top-fallback|nothing"));
        }
    }
}
