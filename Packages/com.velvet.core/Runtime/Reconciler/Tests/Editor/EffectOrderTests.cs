using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the commit-phase ordering contract for layout and insertion effects, and the teardown contract
    /// for a mounted tree.
    /// <list type="bullet">
    /// <item>Layout and insertion effects commit bottom-up: a child's effect runs before its parent's, through
    /// any depth of single-child nesting.</item>
    /// <item>Sibling effects commit left-to-right, then the parent — on both the mount commit and the update
    /// commit (parent re-render) path, including a parent's own update flushed outside any drain.</item>
    /// <item>Disposing a mounted tree marks the root fiber disposed, so disposed-gated closures short-circuit.</item>
    /// <item>A parent re-render that changes an inline child's props runs the prior setup's cleanup then the new
    /// setup (deps changed) for layout, insertion, and passive effects; a parent re-render that leaves the
    /// child's props unchanged runs neither (deps retained).</item>
    /// <item>Under StrictMode, the mount commit double-invokes an effect (setup, cleanup, setup), while the
    /// update-commit re-expansion runs cleanup then setup exactly once (no double-invoke).</item>
    /// <item>When a mount-staged passive entry and an update-staged entry drain in the same paint-tick under
    /// StrictMode, the drain runs each staged setup once with no spurious double-invoke.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class EffectOrderTests
    {
        private VisualElement _root;
        private static List<string> s_log;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_log = new List<string>();
            s_reexpansionChildLayoutSetupCount = 0;
            s_reexpansionChildLayoutCleanupCount = 0;
            s_reexpansionChildInsertionSetupCount = 0;
            s_reexpansionChildInsertionCleanupCount = 0;
            s_reexpansionChildEffectSetupCount = 0;
            s_reexpansionChildEffectCleanupCount = 0;
            s_reexpansionParentSet = null;
            s_reexpansionParentForceReRender = null;
            s_siblingParentSet = null;
            // StrictMode is a global Editor-only toggle; reset it so a sibling fixture's failure can not leak it
            // into this run and silently flip the double-invoke expectations.
            FiberStrictMode.Enabled = false;
        }

        [TearDown]
        public void TearDown()
        {
            // Load-bearing across fixtures: tests below enable StrictMode mid-body, and sibling fixtures do not
            // reset FiberStrictMode.Enabled in their own SetUp, so leaving it true here would double-invoke their
            // renders and produce false failures.
            FiberStrictMode.Enabled = false;
        }

        #region Nested layout / insertion effects (bottom-up)

        [Component]
        private static VNode RenderChildWithLayoutLog()
        {
            Hooks.UseLayoutEffect(() => { s_log.Add("layout:Child"); return (Action)null; }, System.Array.Empty<object>());
            Hooks.UseInsertionEffect(() => { s_log.Add("insertion:Child"); return (Action)null; }, System.Array.Empty<object>());
            return V.Label(name: "child-label", text: "child");
        }

        [Component]
        private static VNode RenderParentWithLayoutLog()
        {
            Hooks.UseLayoutEffect(() => { s_log.Add("layout:Parent"); return (Action)null; }, System.Array.Empty<object>());
            Hooks.UseInsertionEffect(() => { s_log.Add("insertion:Parent"); return (Action)null; }, System.Array.Empty<object>());
            return V.Div(
                name: "parent-div",
                children: new VNode[]
                {
                    V.Component(RenderChildWithLayoutLog, key: "child"),
                });
        }

        [Test]
        public void Given_NestedInlineMount_When_Committed_Then_ChildLayoutEffectRunsBeforeParent()
        {
            // Act
            using var mounted = V.Mount(_root, V.Component(RenderParentWithLayoutLog, key: "parent"));

            // Assert
            var childIdx = s_log.IndexOf("layout:Child");
            var parentIdx = s_log.IndexOf("layout:Parent");
            Assume.That(childIdx, Is.GreaterThanOrEqualTo(0), "Precondition: both layout effects ran");
            Assert.That(childIdx, Is.LessThan(parentIdx),
                "Layout effects commit bottom-up — the child's runs before the parent's");
        }

        [Test]
        public void Given_NestedInlineMount_When_Committed_Then_ChildInsertionEffectRunsBeforeParent()
        {
            // Act
            using var mounted = V.Mount(_root, V.Component(RenderParentWithLayoutLog, key: "parent"));

            // Assert
            var childIdx = s_log.IndexOf("insertion:Child");
            var parentIdx = s_log.IndexOf("insertion:Parent");
            Assume.That(childIdx, Is.GreaterThanOrEqualTo(0), "Precondition: both insertion effects ran");
            Assert.That(childIdx, Is.LessThan(parentIdx),
                "Insertion effects commit bottom-up alongside layout effects");
        }

        #endregion

        #region Sibling layout / insertion effects (left-to-right then parent)

        [Component]
        private static VNode RenderSiblingChildA()
        {
            Hooks.UseLayoutEffect(() => { s_log.Add("layout:A"); return (Action)null; }, System.Array.Empty<object>());
            Hooks.UseInsertionEffect(() => { s_log.Add("insertion:A"); return (Action)null; }, System.Array.Empty<object>());
            return V.Label(name: "sibling-a", text: "a");
        }

        [Component]
        private static VNode RenderSiblingChildB()
        {
            Hooks.UseLayoutEffect(() => { s_log.Add("layout:B"); return (Action)null; }, System.Array.Empty<object>());
            Hooks.UseInsertionEffect(() => { s_log.Add("insertion:B"); return (Action)null; }, System.Array.Empty<object>());
            return V.Label(name: "sibling-b", text: "b");
        }

        [Component]
        private static VNode RenderSiblingParent()
        {
            Hooks.UseLayoutEffect(() => { s_log.Add("layout:Parent"); return (Action)null; }, System.Array.Empty<object>());
            Hooks.UseInsertionEffect(() => { s_log.Add("insertion:Parent"); return (Action)null; }, System.Array.Empty<object>());
            return V.Div(
                name: "sibling-parent",
                children: new VNode[]
                {
                    V.Component(RenderSiblingChildA, key: "a"),
                    V.Component(RenderSiblingChildB, key: "b"),
                });
        }

        [Test]
        public void Given_Siblings_When_LayoutEffectsCommit_Then_LeftSiblingRunsBeforeRight()
        {
            // Act
            using var mounted = V.Mount(_root, V.Component(RenderSiblingParent, key: "parent"));

            // Assert
            var idxA = s_log.IndexOf("layout:A");
            var idxB = s_log.IndexOf("layout:B");
            Assume.That(idxA, Is.GreaterThanOrEqualTo(0), "Precondition: both sibling layout effects ran");
            Assert.That(idxA, Is.LessThan(idxB), "Left sibling A commits before right sibling B");
        }

        [Test]
        public void Given_Siblings_When_LayoutEffectsCommit_Then_BothSiblingsRunBeforeParent()
        {
            // Act
            using var mounted = V.Mount(_root, V.Component(RenderSiblingParent, key: "parent"));

            // Assert
            var idxB = s_log.IndexOf("layout:B");
            var idxParent = s_log.IndexOf("layout:Parent");
            Assume.That(idxParent, Is.GreaterThanOrEqualTo(0), "Precondition: the parent layout effect ran");
            Assert.That(idxB, Is.LessThan(idxParent), "Both siblings commit before the parent (bottom-up)");
        }

        [Test]
        public void Given_Siblings_When_InsertionEffectsCommit_Then_LeftSiblingRunsBeforeRight()
        {
            // Act
            using var mounted = V.Mount(_root, V.Component(RenderSiblingParent, key: "parent"));

            // Assert
            var idxA = s_log.IndexOf("insertion:A");
            var idxB = s_log.IndexOf("insertion:B");
            Assume.That(idxA, Is.GreaterThanOrEqualTo(0), "Precondition: both sibling insertion effects ran");
            Assert.That(idxA, Is.LessThan(idxB), "Left sibling A insertion runs before right sibling B");
        }

        [Test]
        public void Given_Siblings_When_InsertionEffectsCommit_Then_BothSiblingsRunBeforeParent()
        {
            // Act
            using var mounted = V.Mount(_root, V.Component(RenderSiblingParent, key: "parent"));

            // Assert
            var idxB = s_log.IndexOf("insertion:B");
            var idxParent = s_log.IndexOf("insertion:Parent");
            Assume.That(idxParent, Is.GreaterThanOrEqualTo(0), "Precondition: the parent insertion effect ran");
            Assert.That(idxB, Is.LessThan(idxParent), "Both siblings' insertion runs before the parent's");
        }

        #endregion

        #region Deep nesting (single-child chain)

        [Component]
        private static VNode RenderNestedDeepest()
        {
            Hooks.UseLayoutEffect(() => { s_log.Add("layout:Deepest"); return (Action)null; }, System.Array.Empty<object>());
            return V.Label(name: "deepest", text: "deepest");
        }

        [Component]
        private static VNode RenderNestedMid()
        {
            Hooks.UseLayoutEffect(() => { s_log.Add("layout:Mid"); return (Action)null; }, System.Array.Empty<object>());
            return V.Div(name: "mid", children: new VNode[] { V.Component(RenderNestedDeepest, key: "deepest") });
        }

        [Component]
        private static VNode RenderNestedTop()
        {
            Hooks.UseLayoutEffect(() => { s_log.Add("layout:Top"); return (Action)null; }, System.Array.Empty<object>());
            return V.Div(name: "top", children: new VNode[] { V.Component(RenderNestedMid, key: "mid") });
        }

        [Test]
        public void Given_ThreeLevelNesting_When_LayoutEffectsCommit_Then_RunsDeepestToTop()
        {
            // The post-order ancestor reconstruction must walk three fiber.Parent links without losing the chain.
            // Act
            using var mounted = V.Mount(_root, V.Component(RenderNestedTop, key: "top"));

            // Assert
            var idxDeepest = s_log.IndexOf("layout:Deepest");
            var idxMid = s_log.IndexOf("layout:Mid");
            var idxTop = s_log.IndexOf("layout:Top");
            Assume.That(idxTop, Is.GreaterThanOrEqualTo(0), "Precondition: all three layout effects ran");
            Assert.That(idxDeepest < idxMid && idxMid < idxTop, Is.True,
                "Layout effects commit deepest, then mid, then top");
        }

        #endregion

        #region Sibling layout effects on the update-commit path

        private static Action<int> s_siblingParentSet;

        [Component]
        private static VNode RenderSiblingChildAVar(int tick)
        {
            Hooks.UseLayoutEffect(() => { s_log.Add($"layout:A:{tick}"); return (Action)null; }, new object[] { tick });
            return V.Label(name: "sibling-a-var", text: $"a{tick}");
        }

        [Component]
        private static VNode RenderSiblingChildBVar(int tick)
        {
            Hooks.UseLayoutEffect(() => { s_log.Add($"layout:B:{tick}"); return (Action)null; }, new object[] { tick });
            return V.Label(name: "sibling-b-var", text: $"b{tick}");
        }

        [Component]
        private static VNode RenderSiblingParentVar()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_siblingParentSet = setTick;
            return V.Div(
                name: "sibling-parent-var",
                children: new VNode[]
                {
                    V.Component(RenderSiblingChildAVar, tick, key: "a"),
                    V.Component(RenderSiblingChildBVar, tick, key: "b"),
                });
        }

        [Test]
        public void Given_Siblings_When_ParentReRenders_Then_LayoutEffectsCommitLeftToRight()
        {
            // The update-commit path drains effects post-order too; a left-to-right sibling order must hold here, not
            // only on the mount path.
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RenderSiblingParentVar, key: "parent"));
            s_log.Clear();

            // Act
            s_siblingParentSet.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            var idxA = s_log.IndexOf("layout:A:1");
            var idxB = s_log.IndexOf("layout:B:1");
            Assume.That(idxA, Is.GreaterThanOrEqualTo(0), "Precondition: both sibling update effects ran");
            Assert.That(idxA, Is.LessThan(idxB),
                "Left sibling A commits before right sibling B on the update-commit path");
        }

        // GREEN_ON_BASE(characterization): the base runs a flushed parent's re-rendered child first already.
        // Its commit of the parent took the whole deferred stack, the child's entry included.
        [Test]
        public void Given_AParentAndItsChildWithLayoutEffects_When_TheParentsOwnUpdateIsFlushed_Then_TheChildsSetupRunsFirst()
        {
            // Arrange — a flush outside any drain commits the parent's re-render in a commit of its own.
            using var mounted = V.Mount(_root, V.Component(ScopedCommitParentRender, key: "parent"));
            s_log.Clear();
            s_scopedParentSet.Invoke(1);

            // Act
            mounted.FlushStateForTest();

            // Assert
            Assert.That(string.Join(", ", s_log), Is.EqualTo("child:1, parent:1"));
        }

        private static StateUpdater<int> s_scopedParentSet;

        [Component]
        private static VNode ScopedCommitParentRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_scopedParentSet = setTick;
            Hooks.UseLayoutEffect(() => { s_log.Add("parent:" + tick); return (Action)null; }, new object[] { tick });
            return V.Div(children: new VNode[] { V.Component(ScopedCommitChildRender, tick, key: "child") });
        }

        [Component]
        private static VNode ScopedCommitChildRender(int tick)
        {
            Hooks.UseLayoutEffect(() => { s_log.Add("child:" + tick); return (Action)null; }, new object[] { tick });
            return V.Label(text: "child");
        }

        #endregion

        #region Mounted tree teardown

        [Test]
        public void Given_MountedTree_When_Disposed_Then_RootFiberIsMarkedDisposed()
        {
            // Arrange
            var mounted = V.Mount(_root, V.Component(RenderChildWithLayoutLog, key: "root"));
            Assume.That(mounted.Root.IsDisposed, Is.False, "Precondition: the root fiber starts not-disposed");

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(mounted.Root.IsDisposed, Is.True,
                "Dispose takes the FiberRenderer.Dispose path so disposed-gated closures short-circuit");
        }

        #endregion

        #region Re-expansion deps comparison (changed vs unchanged)

        private static int s_reexpansionChildLayoutSetupCount;
        private static int s_reexpansionChildLayoutCleanupCount;
        private static int s_reexpansionChildInsertionSetupCount;
        private static int s_reexpansionChildInsertionCleanupCount;
        private static int s_reexpansionChildEffectSetupCount;
        private static int s_reexpansionChildEffectCleanupCount;
        private static Action<string> s_reexpansionParentSet;
        // A second parent state whose updates do NOT flow into the child's props, used by deps-unchanged tests to
        // force a re-render without bypassing the setter's equality bailout.
        private static Action s_reexpansionParentForceReRender;

        private readonly record struct ReexpansionChildProps(string Token);

        [Component]
        private static VNode ReexpansionChildRender(ReexpansionChildProps p)
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_reexpansionChildLayoutSetupCount++;
                return () => s_reexpansionChildLayoutCleanupCount++;
            }, new object[] { p.Token });
            Hooks.UseInsertionEffect(() =>
            {
                s_reexpansionChildInsertionSetupCount++;
                return () => s_reexpansionChildInsertionCleanupCount++;
            }, new object[] { p.Token });
            Hooks.UseEffect(() =>
            {
                s_reexpansionChildEffectSetupCount++;
                return () => s_reexpansionChildEffectCleanupCount++;
            }, new object[] { p.Token });
            return V.Label(name: "reexpansion-child", text: p.Token);
        }

        [Component]
        private static VNode ReexpansionParentRender()
        {
            var (value, setValue) = Hooks.UseState("a");
            s_reexpansionParentSet = setValue;
            // A second state whose value never leaves the parent: bumping the nonce forces a parent re-render
            // (the setter equality check sees a new int) while the inline child's props stay unchanged.
            var (_, setNonce) = Hooks.UseState(0);
            s_reexpansionParentForceReRender = () => setNonce.Invoke(n => n + 1);
            return V.Div(
                name: "reexpansion-parent",
                children: new VNode[]
                {
                    V.Component(ReexpansionChildRender, new ReexpansionChildProps(value), key: "child"),
                });
        }

        [Test]
        public void Given_InlineChild_When_Mounted_Then_LayoutSetupRunsOnceWithNoCleanup()
        {
            // Act
            using var mounted = V.Mount(_root, V.Component(ReexpansionParentRender, key: "parent"));

            // Assert
            Assert.That((s_reexpansionChildLayoutSetupCount, s_reexpansionChildLayoutCleanupCount), Is.EqualTo((1, 0)),
                "The mount commit runs the child layout setup once with no cleanup");
        }

        [Test]
        public void Given_InlineChildProp_When_ParentReRenderChangesIt_Then_LayoutRunsCleanupThenSetup()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ReexpansionParentRender, key: "parent"));

            // Act
            s_reexpansionParentSet.Invoke("b");
            mounted.FlushStateForTest();

            // Assert
            Assert.That((s_reexpansionChildLayoutCleanupCount, s_reexpansionChildLayoutSetupCount), Is.EqualTo((1, 2)),
                "Re-expansion with changed deps runs the prior setup's cleanup then the new setup");
        }

        [Test]
        public void Given_InlineChildProp_When_ParentReRenderChangesIt_Then_InsertionRunsCleanupThenSetup()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ReexpansionParentRender, key: "parent"));
            Assume.That(s_reexpansionChildInsertionSetupCount, Is.EqualTo(1),
                "Precondition: the mount commit ran the insertion setup once");

            // Act
            s_reexpansionParentSet.Invoke("b");
            mounted.FlushStateForTest();

            // Assert
            Assert.That((s_reexpansionChildInsertionCleanupCount, s_reexpansionChildInsertionSetupCount), Is.EqualTo((1, 2)),
                "Re-expansion with changed deps runs the prior insertion cleanup then the new setup");
        }

        [Test]
        public void Given_InlineChildProp_When_ParentReRendersWithUnchangedDeps_Then_LayoutRunsNeitherCleanupNorSetup()
        {
            // The parent re-renders via a separate state so the setter equality bailout does not skip the re-render.
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ReexpansionParentRender, key: "parent"));
            Assume.That(s_reexpansionChildLayoutSetupCount, Is.EqualTo(1), "Precondition: the mount setup ran once");

            // Act
            s_reexpansionParentForceReRender.Invoke();
            mounted.FlushStateForTest();

            // Assert
            Assert.That((s_reexpansionChildLayoutSetupCount, s_reexpansionChildLayoutCleanupCount), Is.EqualTo((1, 0)),
                "A re-render whose child deps are unchanged bails the layout effect — no cleanup, no new setup");
        }

        [Test]
        public void Given_DepsChangedThenUnchanged_When_ParentReRenders_Then_OnlyTheChangeReRunsTheLayoutEffect()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ReexpansionParentRender, key: "parent"));
            s_reexpansionParentSet.Invoke("b");
            mounted.FlushStateForTest();
            Assume.That((s_reexpansionChildLayoutSetupCount, s_reexpansionChildLayoutCleanupCount), Is.EqualTo((2, 1)),
                "Precondition: the a->b deps change re-ran the layout effect");

            // Act — a further re-render with the same child props
            s_reexpansionParentForceReRender.Invoke();
            mounted.FlushStateForTest();

            // Assert
            Assert.That((s_reexpansionChildLayoutSetupCount, s_reexpansionChildLayoutCleanupCount), Is.EqualTo((2, 1)),
                "A re-render with unchanged child props after a deps change still bails the layout effect");
        }

        [Test]
        public void Given_InlineChildProp_When_ParentReRenderChangesIt_Then_PassiveEffectRunsCleanupThenSetup()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ReexpansionParentRender, key: "parent"));
            mounted.FlushEffectsForTest();
            Assume.That(s_reexpansionChildEffectSetupCount, Is.EqualTo(1),
                "Precondition: the mount's scheduled passive effect ran setup once after the first paint-tick");

            // Act
            s_reexpansionParentSet.Invoke("b");
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That((s_reexpansionChildEffectCleanupCount, s_reexpansionChildEffectSetupCount), Is.EqualTo((1, 2)),
                "Re-expansion with changed deps schedules the prior passive cleanup then the new setup");
        }

        #endregion

        #region StrictMode double-invoke

        // GREEN_ON_BASE(characterization): the base doubles a mount's layout effect too. Emptying StrictMounts.Run
        // reddens it: the setup then runs once.
        [Test]
        public void Given_StrictMode_When_Mounted_Then_LayoutEffectDoubleInvokesSetupCleanupSetup()
        {
            // Arrange
            FiberStrictMode.Enabled = true;

            // Act
            using var mounted = V.Mount(_root, V.Component(ReexpansionParentRender, key: "parent"));
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That((s_reexpansionChildLayoutSetupCount, s_reexpansionChildLayoutCleanupCount), Is.EqualTo((2, 1)),
                "A StrictMode mount runs setup, cleanup, setup (setup count 2, cleanup count 1)");
        }

        // GREEN_ON_BASE(characterization): the base doubles nothing on an update either. Dropping the
        // !fiber.HasCommitted term where FiberEffects records a mounted fiber for StrictMode reddens it: the update
        // is then doubled as a mount is.
        [Test]
        public void Given_StrictMode_When_ParentReRenderReexpandsChild_Then_LayoutEffectRunsCleanupSetupOnce()
        {
            // The child an update re-expands was mounted by an earlier commit, so re-expansion must not double-invoke.
            // Arrange
            FiberStrictMode.Enabled = true;
            using var mounted = V.Mount(_root, V.Component(ReexpansionParentRender, key: "parent"));
            mounted.FlushEffectsForTest();
            // Isolate the update commit's contribution from the mount double-invoke asserted above.
            s_reexpansionChildLayoutSetupCount = 0;
            s_reexpansionChildLayoutCleanupCount = 0;

            // Act
            s_reexpansionParentSet.Invoke("b");
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That((s_reexpansionChildLayoutCleanupCount, s_reexpansionChildLayoutSetupCount), Is.EqualTo((1, 1)),
                "The update commit fires cleanup once and the new setup once — no StrictMode mount double-invoke");
        }

        private static readonly List<string> s_parkedChildLog = new();
        private static bool s_parkedRowsShown;
        private static string s_parkedToken;
        private static ComponentFiber s_parkedOwnerFiber;

        // Slow enough that a Transition slice's budget runs out after it, so the slice parks with it mounted.
        [Component(Compiler = false)]
        private static VNode SlowEffectChildRender(string token)
        {
            System.Threading.Thread.Sleep(25);
            Hooks.UseEffect(() =>
            {
                s_parkedChildLog.Add("setup:" + token);
                return () => s_parkedChildLog.Add("cleanup:" + token);
            }, new object[] { token });
            return V.Label(text: token);
        }

        // Keyed Divs at the top level, so its reconcile takes the time-sliceable keyed path.
        [Component(Compiler = false)]
        private static VNode ParkingOwnerRender()
        {
            s_parkedOwnerFiber = FiberAmbientStack.Current;
            if (!s_parkedRowsShown) return V.Fragment(children: new VNode[] { V.Label(text: "empty", key: "empty") });
            return V.Fragment(children: new VNode[]
            {
                V.Div(key: "slow", children: new VNode[]
                {
                    V.Component<string>(SlowEffectChildRender, s_parkedToken, key: "child"),
                }),
                V.Div(key: "row1", children: new VNode[] { V.Label(text: "row-1") }),
                V.Div(key: "row2", children: new VNode[] { V.Label(text: "row-2") }),
            });
        }

        // React double-invokes the effects of a component in the commit that mounts it. The render that completes the
        // parked pass mounting the child renders it again with the update and commits both.
        [Test]
        public void Given_StrictModeAndAParkedPassThatMountedAChild_When_AnUpdateCompletesThePassAndRendersTheChildAgain_Then_ItsMountEffectIsDoubleInvoked()
        {
            // Arrange — the Transition drain's slice parks after the slow child mounts
            FiberStrictMode.Enabled = true;
            s_parkedChildLog.Clear();
            s_parkedRowsShown = false;
            s_parkedToken = "a";
            using var mounted = V.Mount(_root, V.Component(ParkingOwnerRender, key: "owner"));
            mounted.FlushEffectsForTest();
            s_parkedRowsShown = true;
            s_parkedOwnerFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            mounted.GetSchedulerForTest().DrainDelayedForTest();

            // Act
            s_parkedToken = "b";
            s_parkedOwnerFiber.ScheduleRerenderForTest(FiberUpdatePriority.Urgent);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert — "setup:b" where the update took the mount's double-invoke away
            Assert.That(string.Join(" ", s_parkedChildLog), Is.EqualTo("setup:b cleanup:b setup:b"));
        }

        #endregion
    }

    /// <summary>
    /// Specifies the commit-phase ordering across a batched drain: ALL fibers' mutations (renders) complete
    /// before ANY fiber's layout effect runs, so a layout effect observes the already-committed output of the
    /// other fibers flushed in the same batch — not a half-updated tree. Previously each fiber ran its layout
    /// effects immediately after its own render, so an earlier sibling's layout effect fired before a later
    /// sibling had even rendered. Across the drain, every layout-effect cleanup runs before any setup, each a
    /// child before its parent, and components in tree order whatever order their updates were enqueued in,
    /// siblings and cousins alike, and in the order a keyed reorder of the elements holding them left. The passive effects of the drain run in tree order too, whether a component was
    /// flushed on its own or rendered by its parent's pass.
    /// </summary>
    [TestFixture]
    internal sealed class LayoutEffectDrainPhaseTests
    {
        private VisualElement _root;

        private readonly record struct AppState(int Tick);

        private sealed class TickStore : Store<AppState>
        {
            public TickStore() : base(new AppState(0)) { }
            public void Bump() => SetState(s => new AppState(s.Tick + 1));
            protected override void ResetCore() => SetState(_ => new AppState(0));
        }

        private static TickStore s_store;
        private static List<string> s_log;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_store = null;
            s_log = new List<string>();
            s_setters.Clear();
        }

        // Sibling A: re-renders on the store tick and has a layout effect (keyed on the tick so it re-runs).
        [Component]
        private static VNode SiblingA()
        {
            var tick = Hooks.UseStore(s_store, s => s.Tick);
            Hooks.UseLayoutEffect(() => { s_log.Add("A-layout"); return (Action)null; }, new object[] { tick });
            return V.Label(name: "a", text: "A" + tick);
        }

        // Sibling B: re-renders on the store tick and logs its render. Enqueued AFTER A.
        [Component]
        private static VNode SiblingB()
        {
            var tick = Hooks.UseStore(s_store, s => s.Tick);
            s_log.Add("B-render");
            return V.Label(name: "b", text: "B" + tick);
        }

        [Component]
        private static VNode Host()
            => V.Div(children: new VNode[]
            {
                V.Component(SiblingA, key: "a"),
                V.Component(SiblingB, key: "b"),
            });

        [Test]
        public void Given_TwoSiblingsDirtiedInOneDrain_When_Drained_Then_AllRendersPrecedeAnyLayoutEffect()
        {
            // Arrange — both siblings subscribe to the store; one bump dirties both into the same drain.
            using var store = new TickStore();
            s_store = store;
            using var mounted = V.Mount(_root, V.Component(Host, key: "host"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            s_log.Clear();

            // Act — one store update enqueues both A and B (A first); drain the batch.
            store.Bump();
            scheduler.DrainImmediateForTest();

            // Assert — A's layout effect runs AFTER B has rendered (all mutations precede any layout effect).
            // Per-fiber commit would run A-layout before B-render. Both entries are asserted present in the
            // same comparison: a missing B-render reads as index -1, which the ordering term alone accepts.
            Assert.That(
                (s_log.Contains("A-layout") && s_log.Contains("B-render"),
                    s_log.IndexOf("A-layout") > s_log.IndexOf("B-render")),
                Is.EqualTo((true, true)),
                "All renders in a batch must complete before any layout effect runs (React commit-phase order)");
        }

        [Test]
        public void Given_TwoSiblingsWithInlineChildrenDirtiedInOneDrain_When_Drained_Then_EveryLayoutCleanupPrecedesAnySetupInTreeOrder()
        {
            // Arrange
            using var store = new TickStore();
            s_store = store;
            using var mounted = V.Mount(_root, V.Component(PhaseHost, key: "host"));
            s_log.Clear();
            store.Bump();

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(
                string.Join(", ", s_log),
                Is.EqualTo("A-child:cleanup, A:cleanup, B-child:cleanup, B:cleanup, A-child:setup, A:setup, B-child:setup, B:setup"));
        }

        [Test]
        public void Given_SiblingsWhoseUpdatesAreEnqueuedOutOfTreeOrder_When_Drained_Then_TheirLayoutSetupsRunInTreeOrder()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(OwnStateHost, key: "host"));
            s_log.Clear();
            s_setters["second"].Invoke(1);
            s_setters["first"].Invoke(1);
            s_setters["third"].Invoke(1);

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(", ", s_log), Is.EqualTo("first:setup, second:setup, third:setup"));
        }

        // GREEN_ON_BASE(characterization): the base runs these three setups in tree order already.
        // Its commit of the item took the whole deferred stack, the host's re-rendered child included.
        [Test]
        public void Given_AHostWhoseDrainedRenderMountsAVirtualListItemAfterReRenderingAnEarlierChild_When_Drained_Then_TheirLayoutSetupsRunInTreeOrder()
        {
            // Arrange — the viewport height a geometry pass would have left, so the host's re-render renders a
            // range; the item mounts through a mount of its own inside the drain, and the child is re-rendered by
            // the host's render.
            using var mounted = V.Mount(_root, V.Component(ListHost, key: "host"));
            var controller = mounted.Root.Reconciler.Context.VirtualListControllers[_root.Q<ScrollView>()];
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(controller, 50f);
            s_log.Clear();
            s_setters["child"].Invoke(1);
            s_setters["host"].Invoke(1);

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(", ", s_log), Is.EqualTo("child:setup, item:setup, host:setup"));
        }

        [Test]
        public void Given_CousinsWhoseUpdatesAreEnqueuedOutOfTreeOrder_When_Drained_Then_TheirLayoutSetupsRunInTreeOrder()
        {
            // Arrange — each cousin sits under a parent of its own that the drain does not re-render.
            using var mounted = V.Mount(_root, V.Component(CousinHost, key: "host"));
            s_log.Clear();
            s_setters["second-child"].Invoke(1);
            s_setters["first-child"].Invoke(1);

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(", ", s_log), Is.EqualTo("first-child:setup, second-child:setup"));
        }

        [Test]
        public void Given_KeyedContainersHoldingComponentsThatWereReordered_When_TheComponentsUpdatesAreEnqueuedInTheirFormerOrder_Then_TheirLayoutSetupsRunInTheNewTreeOrder()
        {
            // Arrange — the reorder moves the containers, so the components keep their fibers and states
            using var mounted = V.Mount(_root, V.Component(ReorderingContainersHost, key: "host"));
            s_setters["host"].Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_log.Clear();
            s_setters["first"].Invoke(1);
            s_setters["second"].Invoke(1);

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(", ", s_log), Is.EqualTo("second:setup, first:setup"));
        }

        [Component]
        private static VNode ReorderingContainersHost()
        {
            var (flipped, setFlipped) = Hooks.UseState(0);
            s_setters["host"] = setFlipped;
            var first = V.Div(key: "first", children: new VNode[] { V.Component(OwnStateSibling, "first", key: "first") });
            var second = V.Div(key: "second", children: new VNode[] { V.Component(OwnStateSibling, "second", key: "second") });
            return V.Div(children: flipped == 0 ? new VNode[] { first, second } : new VNode[] { second, first });
        }

        // GREEN_ON_BASE(characterization): kills the ComponentRegistry.cs:572 line-removed survivor; main already keeps two components of one row in their parent's child-list order.
        [Test]
        public void Given_KeyedContainersEachHoldingTwoComponentsThatWereReordered_When_TheComponentsUpdatesAreEnqueuedInTheirFormerOrder_Then_TheTwoInAContainerKeepTheirOrder()
        {
            // Arrange — as the test above, with two components in each container: a container's two share a
            // row, so only their place in the parent's child list can order them.
            using var mounted = V.Mount(_root, V.Component(ReorderingPairContainersHost, key: "host"));
            s_setters["host"].Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_log.Clear();
            s_setters["first-a"].Invoke(1);
            s_setters["first-b"].Invoke(1);
            s_setters["second-a"].Invoke(1);
            s_setters["second-b"].Invoke(1);

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(", ", s_log), Is.EqualTo("second-a:setup, second-b:setup, first-a:setup, first-b:setup"));
        }

        [Component]
        private static VNode ReorderingPairContainersHost()
        {
            var (flipped, setFlipped) = Hooks.UseState(0);
            s_setters["host"] = setFlipped;
            var first = V.Div(key: "first", children: new VNode[]
            {
                V.Component(OwnStateSibling, "first-a", key: "first-a"),
                V.Component(OwnStateSibling, "first-b", key: "first-b"),
            });
            var second = V.Div(key: "second", children: new VNode[]
            {
                V.Component(OwnStateSibling, "second-a", key: "second-a"),
                V.Component(OwnStateSibling, "second-b", key: "second-b"),
            });
            return V.Div(children: flipped == 0 ? new VNode[] { first, second } : new VNode[] { second, first });
        }

        [Test]
        public void Given_SiblingsWhoseUpdatesAreEnqueuedOutOfTreeOrder_When_TheirPassiveEffectsFlush_Then_TheyRunInTreeOrder()
        {
            // Arrange — no component above the three stages a passive effect, so each is a root of the order
            using var mounted = V.Mount(_root, V.Component(PassiveOwnStateHost, key: "host"));
            mounted.FlushEffectsForTest();
            s_log.Clear();
            s_setters["second"].Invoke(1);
            s_setters["first"].Invoke(1);
            s_setters["third"].Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(string.Join(", ", s_log), Is.EqualTo("first:passive, second:passive, third:passive"));
        }

        // GREEN_ON_BASE(characterization): the base already runs the flushed sibling and the parent's later sibling in tree order before the parent.
        [Test]
        public void Given_ASiblingFlushedOnItsOwnAheadOfAParentWhosePassReachesALaterSibling_When_TheirPassiveEffectsFlush_Then_TheSiblingsRunInTreeOrderBeforeTheParent()
        {
            // Arrange — the first sibling's own flush stages it after the second, which the parent's pass staged as
            // it rendered, and both are staged below the parent
            using var mounted = V.Mount(_root, V.Component(MemoPassiveHost, key: "host"));
            mounted.FlushEffectsForTest();
            s_log.Clear();
            s_setters["first"].Invoke(1);
            s_setters["host"].Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(string.Join(", ", s_log), Is.EqualTo("first:passive, second:passive, host:passive"));
        }

        [Component]
        private static VNode PassiveOwnStateSibling(string name)
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setters[name] = setTick;
            Hooks.UseEffect(() => { s_log.Add(name + ":passive"); return (Action)null; }, new object[] { tick });
            return V.Label(text: name);
        }

        [Component]
        private static VNode PassiveOwnStateHost()
            => V.Div(children: new VNode[]
            {
                V.Component(PassiveOwnStateSibling, "first", key: "first"),
                V.Component(PassiveOwnStateSibling, "second", key: "second"),
                V.Component(PassiveOwnStateSibling, "third", key: "third"),
            });

        // Memoized, so the host's pass renders only the sibling whose props it changed.
        [Component(Memoize = true)]
        private static VNode MemoPassiveSibling((string Name, int Tick) props)
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_setters[props.Name] = setOwn;
            Hooks.UseEffect(() => { s_log.Add(props.Name + ":passive"); return (Action)null; }, new object[] { props.Tick, own });
            return V.Label(text: props.Name);
        }

        [Component]
        private static VNode MemoPassiveHost()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setters["host"] = setTick;
            Hooks.UseEffect(() => { s_log.Add("host:passive"); return (Action)null; }, new object[] { tick });
            return V.Div(children: new VNode[]
            {
                V.Component(MemoPassiveSibling, ("first", 0), key: "first"),
                V.Component(MemoPassiveSibling, ("second", tick), key: "second"),
            });
        }

        [Component]
        private static VNode CousinParent(string name)
            => V.Div(children: new VNode[] { V.Component(OwnStateSibling, name + "-child", key: "child") });

        [Component]
        private static VNode CousinHost()
            => V.Div(children: new VNode[]
            {
                V.Component(CousinParent, "first", key: "first"),
                V.Component(CousinParent, "second", key: "second"),
            });

        private static readonly Dictionary<string, StateUpdater<int>> s_setters = new();

        [Component]
        private static VNode OwnStateSibling(string name)
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setters[name] = setTick;
            Hooks.UseLayoutEffect(() => { s_log.Add(name + ":setup"); return (Action)null; }, new object[] { tick });
            return V.Label(text: name);
        }

        [Component]
        private static VNode OwnStateHost()
            => V.Div(children: new VNode[]
            {
                V.Component(OwnStateSibling, "first", key: "first"),
                V.Component(OwnStateSibling, "second", key: "second"),
                V.Component(OwnStateSibling, "third", key: "third"),
            });

        [Component]
        private static VNode ListHost()
        {
            var (items, setItems) = Hooks.UseState(0);
            s_setters["host"] = setItems;
            Hooks.UseLayoutEffect(() => { s_log.Add("host:setup"); return (Action)null; }, new object[] { items });
            return V.Div(children: new VNode[]
            {
                V.Component(OwnStateSibling, "child", key: "child"),
                V.VirtualList(
                    items: items == 0 ? Array.Empty<string>() : new[] { "item" },
                    keySelector: item => item,
                    itemHeight: 50f,
                    renderer: item => V.Component(OwnStateSibling, item, key: item),
                    overscan: 0),
            });
        }

        // Each parent re-renders on the store tick on its own, and hands the tick to its inline child, so one bump
        // puts both parents in the drain and each re-render reaches its child.
        [Component]
        private static VNode PhaseParent(string name)
        {
            var tick = Hooks.UseStore(s_store, s => s.Tick);
            Hooks.UseLayoutEffect(
                () =>
                {
                    s_log.Add(name + ":setup");
                    return (Action)(() => s_log.Add(name + ":cleanup"));
                },
                new object[] { name, tick });
            return V.Div(children: new VNode[] { V.Component(PhaseChild, (name + "-child", tick), key: "child") });
        }

        [Component]
        private static VNode PhaseChild((string Name, int Tick) props)
        {
            Hooks.UseLayoutEffect(
                () =>
                {
                    s_log.Add(props.Name + ":setup");
                    return (Action)(() => s_log.Add(props.Name + ":cleanup"));
                },
                new object[] { props.Name, props.Tick });
            return V.Label(text: props.Name);
        }

        [Component]
        private static VNode PhaseHost()
            => V.Div(children: new VNode[]
            {
                V.Component(PhaseParent, "A", key: "a"),
                V.Component(PhaseParent, "B", key: "b"),
            });
    }

    /// <summary>
    /// Pins React's all-cleanups-before-all-setups for inline-effect commits: across the parent/inline-child
    /// boundary (a parent cleanup that reads state an inline child's setup writes observes the pre-update value)
    /// and across a batch of inline siblings (every sibling's cleanup precedes any sibling's setup). Committing
    /// a fiber fully — its setup included — before a later fiber's cleanup ran would invert the pair.
    /// </summary>
    [TestFixture]
    internal sealed class InlineChildLayoutEffectTwoPhaseTests
    {
        private VisualElement _root;
        private static List<string> s_log;
        private static Action<int> s_parentSet;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_log = new List<string>();
            s_parentSet = null;
        }

        // Inline child: keyed on the tick prop so its layout effect re-runs when the parent re-renders. The
        // setup logs; a null cleanup keeps the cleanup pass silent so only the parent's cleanup is recorded.
        [Component]
        private static VNode Child(int tick)
        {
            Hooks.UseLayoutEffect(() => { s_log.Add("child:setup"); return (Action)null; }, new object[] { tick });
            return V.Label(name: "child", text: $"c{tick}");
        }

        // Parent: owns the tick state, passes it to the inline child, and has a layout effect whose CLEANUP
        // logs. The parent's cleanup must land before the child's setup on the re-render commit.
        [Component]
        private static VNode Parent()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_parentSet = setTick;
            Hooks.UseLayoutEffect(
                () => (Action)(() => s_log.Add("parent:cleanup")),
                new object[] { tick });
            return V.Div(name: "parent", children: new VNode[]
            {
                V.Component(Child, tick, key: "child"),
            });
        }

        [Test]
        public void Given_ParentAndInlineChildLayoutEffectsRerun_When_Committed_Then_ParentCleanupPrecedesChildSetup()
        {
            // Arrange — mount, then discard the mount-phase log so only the update commit is measured.
            using var mounted = V.Mount(_root, V.Component(Parent, key: "parent"));
            s_log.Clear();

            // Act — the parent re-renders and re-expands the child inline; both layout effects re-run.
            s_parentSet.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — parent cleanup (mutation phase) runs before child setup (layout phase).
            Assume.That(s_log, Does.Contain("parent:cleanup").And.Contain("child:setup"),
                "Precondition: both the parent cleanup and the child setup ran on this commit");
            Assert.That(s_log.IndexOf("parent:cleanup"), Is.LessThan(s_log.IndexOf("child:setup")),
                "React commits all layout cleanups before all layout setups across the parent/inline-child boundary");
        }

        private static Action<int> s_siblingSet;

        // Inline sibling: logs both its cleanup and setup, keyed on the tick prop so both re-run on the parent's
        // re-render. Two siblings together pin that every sibling's cleanup precedes any sibling's setup.
        [Component]
        private static VNode SiblingA(int tick)
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_log.Add("a:setup");
                return (Action)(() => s_log.Add("a:cleanup"));
            }, new object[] { tick });
            return V.Label(name: "a", text: $"a{tick}");
        }

        [Component]
        private static VNode SiblingB(int tick)
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_log.Add("b:setup");
                return (Action)(() => s_log.Add("b:cleanup"));
            }, new object[] { tick });
            return V.Label(name: "b", text: $"b{tick}");
        }

        [Component]
        private static VNode SiblingParent()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_siblingSet = setTick;
            return V.Div(name: "sibling-parent", children: new VNode[]
            {
                V.Component(SiblingA, tick, key: "a"),
                V.Component(SiblingB, tick, key: "b"),
            });
        }

        [Test]
        public void Given_TwoInlineSiblingsLayoutEffectsRerun_When_Committed_Then_AllCleanupsPrecedeAllSetups()
        {
            // Arrange — mount, then discard the mount-phase log (setups only) so only the update commit counts.
            using var mounted = V.Mount(_root, V.Component(SiblingParent, key: "sibling-parent"));
            s_log.Clear();

            // Act — the parent re-renders and re-expands both siblings inline; every layout effect re-runs.
            s_siblingSet.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the last cleanup across the batch runs before the first setup (all cleanups, then all setups).
            var lastCleanup = Math.Max(s_log.IndexOf("a:cleanup"), s_log.IndexOf("b:cleanup"));
            var firstSetup = Math.Min(s_log.IndexOf("a:setup"), s_log.IndexOf("b:setup"));
            Assume.That(s_log, Does.Contain("a:cleanup").And.Contain("b:setup"),
                "Precondition: both siblings' cleanup and setup ran on this commit");
            Assert.That(lastCleanup, Is.LessThan(firstSetup),
                "Every inline sibling's layout cleanup commits before any sibling's layout setup (React mutation-before-layout)");
        }
    }

    /// <summary>
    /// Specifies the ordering contract for passive (UseEffect) effects across a re-render that
    /// dirties both a parent and its child:
    /// <list type="bullet">
    /// <item>All passive cleanups run before any passive setup (tree-wide 2-phase commit).</item>
    /// <item>Child passive effects run before parent passive effects (bottom-up / post-order), for both
    /// cleanup and setup.</item>
    /// </list>
    /// Mirrors <see cref="EffectOrderTests"/> for layout / insertion effects.
    /// </summary>
    [TestFixture]
    internal sealed class PassiveEffectOrderingParityTests
    {
        private VisualElement _root;
        private static List<string> s_log;
        private static Action<int> s_parentSet;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_log = new List<string>();
            s_parentSet = null;
            FiberStrictMode.Enabled = false;
        }

        [TearDown]
        public void TearDown()
        {
            FiberStrictMode.Enabled = false;
        }

        [Component]
        private static VNode RenderPassiveChild(int tick)
        {
            Hooks.UseEffect(() =>
            {
                s_log.Add("setup:Child");
                return (Action)(() => s_log.Add("cleanup:Child"));
            }, new object[] { tick });
            return V.Label(name: "passive-child", text: $"c{tick}");
        }

        [Component]
        private static VNode RenderPassiveParent()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_parentSet = setTick;
            Hooks.UseEffect(() =>
            {
                s_log.Add("setup:Parent");
                return (Action)(() => s_log.Add("cleanup:Parent"));
            }, new object[] { tick });
            return V.Div(
                name: "passive-parent",
                children: new VNode[]
                {
                    V.Component(RenderPassiveChild, tick, key: "child"),
                });
        }

        [Test]
        public void Given_ParentAndChild_When_BothReRenderWithChangedDeps_Then_AllCleanupsRunBeforeAnySetup()
        {
            // Arrange — mount and settle the first round of passive setups.
            using var mounted = V.Mount(_root, V.Component(RenderPassiveParent, key: "parent"));
            mounted.FlushEffectsForTest();
            Assume.That(s_log, Does.Contain("setup:Child").And.Contain("setup:Parent"),
                "Precondition: the mount commit's passive setups ran");
            s_log.Clear();

            // Act — a re-render that changes the deps of both the parent and the child effect.
            s_parentSet.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert — ALL passive cleanups run before ANY passive setup.
            var lastCleanup = Math.Max(s_log.IndexOf("cleanup:Child"), s_log.IndexOf("cleanup:Parent"));
            var firstSetup = Math.Min(IndexOrMax(s_log, "setup:Child"), IndexOrMax(s_log, "setup:Parent"));
            Assume.That(lastCleanup, Is.GreaterThanOrEqualTo(0), "Precondition: both passive cleanups ran");
            Assert.That(lastCleanup, Is.LessThan(firstSetup),
                $"All passive cleanups must run before any passive setup. Order: {string.Join(",", s_log)}");
        }

        [Test]
        public void Given_ParentAndChild_When_BothReRenderWithChangedDeps_Then_ChildSetupRunsBeforeParentSetup()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RenderPassiveParent, key: "parent"));
            mounted.FlushEffectsForTest();
            s_log.Clear();

            // Act
            s_parentSet.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert — passive setups commit bottom-up: the child's before the parent's.
            var childSetup = s_log.IndexOf("setup:Child");
            var parentSetup = s_log.IndexOf("setup:Parent");
            Assume.That(childSetup, Is.GreaterThanOrEqualTo(0).And.LessThan(int.MaxValue),
                "Precondition: both passive setups ran");
            Assert.That(childSetup, Is.LessThan(parentSetup),
                $"Child passive setup must run before parent passive setup. Order: {string.Join(",", s_log)}");
        }

        [Test]
        public void Given_ParentAndChild_When_BothReRenderWithChangedDeps_Then_ChildCleanupRunsBeforeParentCleanup()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RenderPassiveParent, key: "parent"));
            mounted.FlushEffectsForTest();
            s_log.Clear();

            // Act
            s_parentSet.Invoke(1);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();

            // Assert — passive cleanups also commit bottom-up.
            var childCleanup = s_log.IndexOf("cleanup:Child");
            var parentCleanup = s_log.IndexOf("cleanup:Parent");
            Assume.That(childCleanup, Is.GreaterThanOrEqualTo(0), "Precondition: both passive cleanups ran");
            Assert.That(childCleanup, Is.LessThan(parentCleanup),
                $"Child passive cleanup must run before parent passive cleanup. Order: {string.Join(",", s_log)}");
        }

        private static int IndexOrMax(List<string> log, string value)
        {
            var idx = log.IndexOf(value);
            return idx < 0 ? int.MaxValue : idx;
        }
    }
}
