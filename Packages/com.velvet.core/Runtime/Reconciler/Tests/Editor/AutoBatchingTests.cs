using System;
using System.Collections.Generic;
using NUnit.Framework;
using Velvet.TestUtilities;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the cross-fiber auto-batching contract: setState on several fibers within one event handler
    /// coalesces into a single frame-boundary flush.
    /// <list type="bullet">
    /// <item>N cross-fiber setState calls in one handler schedule a single frame-boundary drain callback.</item>
    /// <item>Draining the batch renders each dirty fiber exactly once with no intermediate render between the
    /// updates and commits each fiber's latest value.</item>
    /// <item>Repeated setState on one fiber renders it once, with the last value.</item>
    /// <item>The pass that renders a Normal-lane update shows a transition's pending state, and its content renders behind
    /// that.</item>
    /// <item>The drain callback is anchored on the tree-stable root, so a fiber unmounted before the boundary is
    /// not rendered while still-mounted fibers flush.</item>
    /// <item>The drain flushes a dirty parent ahead of its dirty child.</item>
    /// <item>A synchronous immediate flush is a no-op while a drain is already in progress; the update it
    /// schedules is deferred to the next-frame drain rather than committed re-entrantly.</item>
    /// <item>setState calls performed after an await in a plain async handler schedule a single one too.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class AutoBatchingTests
    {
        [SetUp]
        public void SetUp()
        {
            ResetAll();
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_SettersOnThreeFibers_When_OneEventHandler_Then_SchedulesSingleDrainCallback()
        {
            // Arrange
            using var mounted = MountThree();
            mounted.Act();
            var scheduler = mounted.Tree.GetSchedulerForTest();
            var callbacksBefore = scheduler.ScheduledCallbackCount;

            // Act — one synchronous event handler touching three different fibers
            s_setA.Invoke("a-updated");
            s_setB.Invoke("b-updated");
            s_setC.Invoke("c-updated");

            // Assert
            Assert.AreEqual(callbacksBefore + 1, scheduler.ScheduledCallbackCount,
                "Three cross-fiber setState calls coalesce into a single frame-boundary drain callback");
        }

        [Test]
        public void Given_SettersOnThreeFibers_When_NotYetDrained_Then_NoIntermediateRender()
        {
            // Arrange
            using var mounted = MountThree();
            Assume.That((s_renderCountA, s_renderCountB, s_renderCountC), Is.EqualTo((1, 1, 1)),
                "Precondition: each fiber rendered once on mount");

            // Act
            s_setA.Invoke("a-updated");
            s_setB.Invoke("b-updated");
            s_setC.Invoke("c-updated");

            // Assert
            Assert.AreEqual((1, 1, 1), (s_renderCountA, s_renderCountB, s_renderCountC),
                "No render runs before the frame-boundary drain");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_SettersOnThreeFibers_When_BatchDrained_Then_EachRendersExactlyOnce()
        {
            // Arrange
            using var mounted = MountThree();
            s_setA.Invoke("a-updated");
            s_setB.Invoke("b-updated");
            s_setC.Invoke("c-updated");

            // Act
            mounted.Act();

            // Assert
            Assert.AreEqual((2, 2, 2), (s_renderCountA, s_renderCountB, s_renderCountC),
                "Each fiber renders exactly once in the single batch pass");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_SettersOnThreeFibers_When_BatchDrained_Then_EachCommitsItsLatestValue()
        {
            // Arrange
            using var mounted = MountThree();
            s_setA.Invoke("a-updated");
            s_setB.Invoke("b-updated");
            s_setC.Invoke("c-updated");

            // Act
            mounted.Act();

            // Assert
            Assert.AreEqual(("a-updated", "b-updated", "c-updated"), (s_lastA, s_lastB, s_lastC));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_SameFiberSetTwice_When_Drained_Then_LastValueWinsInOneRender()
        {
            // Arrange
            using var mounted = MountThree();
            s_setA.Invoke("a-1");
            s_setA.Invoke("a-2");

            // Act
            mounted.Act();

            // Assert
            Assert.AreEqual((2, "a-2"), (s_renderCountA, s_lastA),
                "The coalesced render runs once and commits the last value");
        }

        // GREEN_ON_BASE(characterization): the base flushed the Normal-lane fiber in the immediate drain too.
        // The test renderer passes it too.
        [Test]
        public void Given_MixedNormalAndTransition_When_ImmediateDrained_Then_TheNormalLaneFiberRenders()
        {
            // Arrange
            using var mounted = MountThree();
            s_setA.Invoke("a-normal");
            s_startTransitionB.Invoke(() => s_setB.Invoke("b-transition"));

            // Act
            mounted.Step();

            // Assert
            Assert.AreEqual(2, s_renderCountA, "The immediate drain flushes the Normal-lane fiber");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_MixedNormalAndTransition_When_ImmediateDrained_Then_TheTransitionLaneFiberRendersItsPendingState()
        {
            // Arrange
            using var mounted = MountThree();
            s_setA.Invoke("a-normal");
            s_startTransitionB.Invoke(() => s_setB.Invoke("b-transition"));

            // Act
            mounted.Step();

            // Assert
            Assert.AreEqual(2, s_renderCountB, "The Transition-lane fiber renders once for the state the call asked for");
        }

        // GREEN_ON_BASE(characterization): the base left the Transition-lane fiber's content pending in the
        // immediate drain by not rendering it. The case before it is what shows the head rendered it.
        // The test renderer passes it too.
        [Test]
        public void Given_MixedNormalAndTransition_When_ImmediateDrained_Then_TheTransitionContentIsStillPending()
        {
            // Arrange
            using var mounted = MountThree();
            s_setA.Invoke("a-normal");
            s_startTransitionB.Invoke(() => s_setB.Invoke("b-transition"));

            // Act
            mounted.Step();

            // Assert
            Assert.AreEqual("b", s_lastB, "The immediate drain does not commit the transition's value");
        }

        // GREEN_ON_BASE(refactor): the delayed drain commits the Transition-lane value on the base as well.
        // The test renderer passes it too.
        [Test]
        public void Given_MixedNormalAndTransition_When_DelayedDrained_Then_TransitionLaneFiberFlushes()
        {
            // Arrange
            using var mounted = MountThree();
            s_setA.Invoke("a-normal");
            s_startTransitionB.Invoke(() => s_setB.Invoke("b-transition"));
            mounted.Step();

            // Act
            mounted.Act();

            // Assert
            Assert.AreEqual("b-transition", s_lastB, "The delayed drain commits the Transition-lane value");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_MixedNormalAndTransition_When_DelayedDrained_Then_OneContentRenderFollowsThePendingRender()
        {
            // Arrange
            using var mounted = MountThree();
            s_setA.Invoke("a-normal");
            s_startTransitionB.Invoke(() => s_setB.Invoke("b-transition"));
            mounted.Step();

            // Act
            mounted.Act();

            // Assert
            Assert.AreEqual(3, s_renderCountB,
                "The mount, the immediate drain's pending render and the content commit");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_LeadFiberUnmountedBeforeDrain_When_BatchDrained_Then_ItDoesNotRender()
        {
            // Arrange
            using var mounted = MountThree();
            s_setA.Invoke("a-updated");
            s_setB.Invoke("b-updated");
            s_renderLog.Clear();

            // Act
            FiberRenderer.Unmount(s_fiberA);
            mounted.Act();

            // Assert
            Assert.That(s_renderLog.ToString(), Is.EqualTo("render:B=b-updated"),
                "The unmounted lead fiber does not render");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_LeadFiberUnmountedBeforeDrain_When_BatchDrained_Then_SurvivingFiberStillFlushes()
        {
            // The drain callback is anchored on the tree-stable root mount element, not on the lead fiber's
            // mount point. Unity stops a scheduled item when its target VE detaches, so anchoring on a descendant
            // would strand still-mounted fibers when the lead unmounts before the next frame.
            // Arrange
            using var mounted = MountThree();
            s_setA.Invoke("a-updated");
            s_setB.Invoke("b-updated");
            FiberRenderer.Unmount(s_fiberA);

            // Act
            mounted.Act();

            // Assert
            Assert.AreEqual((2, "b-updated"), (s_renderCountB, s_lastB),
                "The surviving fiber is flushed and commits its value even though the lead unmounted");
        }

        // GREEN_ON_BASE(characterization): the base's depth sort also flushes the parent ahead of its child.
        // The test renderer passes it too.
        [Test]
        public void Given_NestedParentAndChildBothDirty_When_Drained_Then_TheParentFlushesBeforeTheChild()
        {
            // Arrange — the parent is dirtied before the child
            using var mounted = MountParentChild();
            s_orderLog.Clear();
            s_setParent.Invoke("p-updated");
            s_setChild.Invoke("c-updated");

            // Act
            mounted.Act();

            // Assert
            Assert.AreEqual(new[] { "parent", "child" }, s_orderLog.ToArray(),
                "The drain flushes the parent ahead of its child");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ImmediateFlushDuringDrain_When_TheDelayedDrainEnds_Then_TheSiblingCommitsAtTheBoundaryNotReentrantly()
        {
            // A FlushImmediate raised while a drain is on the stack must no-op: re-entering would re-enter the
            // reconciler at depth > 0 (corrupting shared abort / context-snapshot state) and clobber the shared
            // drain buffer. The sibling update it schedules stays queued on the immediate tier and commits at
            // the drain's own boundary — the setState-in-commit guarantee is tier-agnostic, so the delayed
            // drain's tail runs the immediate queue rather than leaving a one-frame slot/UI desync.
            // Arrange
            using var mounted = MountReentrantPair();
            Assume.That((s_reentrantHostRenderCount, s_reentrantSiblingRenderCount), Is.EqualTo((1, 1)),
                "Precondition: both fibers rendered once on mount");
            // Arm the host's layout effect and enroll it on the delayed tier. When the delayed drain commits the
            // host, the effect schedules an immediate-tier sibling update and calls FlushImmediate mid-drain.
            s_reentrantArmed = true;
            s_reentrantHostFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);

            // Act
            mounted.Act();

            // Assert — exactly one boundary commit: the mid-drain FlushImmediate did not run it re-entrantly
            // (that would have flushed against a half-committed host), the drain tail did.
            Assert.AreEqual(2, s_reentrantSiblingRenderCount,
                "The sibling update commits once, at the delayed drain's boundary");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ImmediateFlushDuringDrain_When_ThePassThatCommitsTheHostEnds_Then_TheSiblingHasRendered()
        {
            // Arrange
            using var mounted = MountReentrantPair();
            s_reentrantArmed = true;
            s_reentrantHostFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);

            // Act — no further than the pass that commits the host
            while (s_reentrantArmed && mounted.Step())
            {
            }

            // Assert
            Assert.AreEqual(2, s_reentrantSiblingRenderCount, "The pass that commits the host commits the sibling too");
        }

        #region Async batching

        // GREEN_ON_BASE(refactor): two post-await setters already shared one drain callback.
        // Swapping the completion source they resume from must not split them into two.
        // The test renderer passes it too.
        [Test]
        public void Given_TwoSettersAfterTheSameAwait_When_ContinuationRuns_Then_SchedulesSingleDrainCallback()
        {
            // Arrange
            using var mounted = MountThree();
            var gate = new VelvetTaskCompletionSource();
            RunAfterAwait(gate, () => { s_setA.Invoke("a-async"); s_setB.Invoke("b-async"); });
            mounted.Act();
            var scheduler = mounted.Tree.GetSchedulerForTest();
            var callbacksBefore = scheduler.ScheduledCallbackCount;

            // Act — completing the gate runs the continuation synchronously
            gate.TrySetResult();

            // Assert
            Assert.AreEqual(callbacksBefore + 1, scheduler.ScheduledCallbackCount,
                "Two setStates after the same await coalesce into a single frame-boundary drain callback");
        }

        // GREEN_ON_BASE(refactor): completing the gate renders nothing on its own already.
        // A completion source that rendered where it resumed would be seen here and nowhere else.
        [Test]
        public void Given_TwoSettersAfterTheSameAwait_When_NotYetDrained_Then_NoIntermediateRender()
        {
            // Arrange
            using var mounted = MountThree();
            Assume.That((s_renderCountA, s_renderCountB), Is.EqualTo((1, 1)), "Precondition: each rendered once on mount");
            var gate = new VelvetTaskCompletionSource();
            RunAfterAwait(gate, () => { s_setA.Invoke("a-async"); s_setB.Invoke("b-async"); });

            // Act
            gate.TrySetResult();

            // Assert
            Assert.AreEqual((1, 1), (s_renderCountA, s_renderCountB), "No render runs before the frame-boundary drain");
        }

        // GREEN_ON_BASE(refactor): each fiber already renders once for a batch of two setters.
        // A continuation the new source resumed twice would render each of them twice.
        // The test renderer passes it too.
        [Test]
        public void Given_TwoSettersAfterTheSameAwait_When_BatchDrained_Then_EachRendersExactlyOnce()
        {
            // Arrange
            using var mounted = MountThree();
            var gate = new VelvetTaskCompletionSource();
            RunAfterAwait(gate, () => { s_setA.Invoke("a-async"); s_setB.Invoke("b-async"); });
            gate.TrySetResult();

            // Act
            mounted.Act();

            // Assert
            Assert.AreEqual((2, 2), (s_renderCountA, s_renderCountB),
                "Each fiber renders exactly once for setStates batched after an await");
        }

        // GREEN_ON_BASE(refactor): each fiber already commits the value its own setter wrote.
        // What the new completion source resumes is what makes those writes happen at all.
        // The test renderer passes it too.
        [Test]
        public void Given_TwoSettersAfterTheSameAwait_When_BatchDrained_Then_EachCommitsItsLatestValue()
        {
            // Arrange
            using var mounted = MountThree();
            var gate = new VelvetTaskCompletionSource();
            RunAfterAwait(gate, () => { s_setA.Invoke("a-async"); s_setB.Invoke("b-async"); });
            gate.TrySetResult();

            // Act
            mounted.Act();

            // Assert
            Assert.AreEqual(("a-async", "b-async"), (s_lastA, s_lastB));
        }

        #endregion

        private static TestRenderer MountThree()
        {
            var tree = V.Div(name: "host", children: new VNode[]
            {
                V.Component(RenderA, key: "a"),
                V.Component(RenderB, key: "b"),
                V.Component(RenderC, key: "c"),
            });
            return TestRenderer.Create(tree);
        }

        private static TestRenderer MountParentChild()
        {
            return TestRenderer.Create(V.Component(RenderParent, key: "parent"));
        }

        // Runs `body` as a fire-and-forget async handler whose continuation resumes when `gate` completes,
        // standing in for a setState performed after an await in a plain (non-transition) async handler.
        private static void RunAfterAwait(VelvetTaskCompletionSource gate, Action body)
        {
            RunAsync(gate, body).Forget();
        }

        private static async VelvetTask RunAsync(
            VelvetTaskCompletionSource gate, Action body)
        {
            await gate.Task.Bounded();
            body();
        }

        private static readonly EventLog s_renderLog = new();
        private static ComponentFiber s_fiberA;
        private static string s_lastA;
        private static string s_lastB;
        private static string s_lastC;
        private static int s_renderCountA;
        private static int s_renderCountB;
        private static int s_renderCountC;
        private static Action<string> s_setA;
        private static Action<string> s_setB;
        private static Action<string> s_setC;
        private static Action<Action> s_startTransitionB;

        private static void ResetAll()
        {
            s_renderLog.Clear();
            s_fiberA = null;
            s_lastA = s_lastB = s_lastC = null;
            s_renderCountA = s_renderCountB = s_renderCountC = 0;
            s_setA = s_setB = s_setC = null;
            s_startTransitionB = null;
            s_orderLog.Clear();
            s_renderCountParent = 0;
            s_renderCountChild = 0;
            s_setParent = null;
            s_setChild = null;
            s_reentrantHostRenderCount = 0;
            s_reentrantSiblingRenderCount = 0;
            s_reentrantHostFiber = null;
            s_reentrantSiblingTouch = null;
            s_reentrantScheduler = null;
            s_reentrantArmed = false;
        }

        [Component]
        private static VNode RenderA()
        {
            s_renderCountA++;
            s_fiberA = FiberAmbientStack.Current;
            var (value, setValue) = Hooks.UseState("a");
            s_setA = setValue;
            s_lastA = value;
            s_renderLog.Add("render:A=" + value);
            return V.Label(name: "a", text: value);
        }

        [Component]
        private static VNode RenderB()
        {
            s_renderCountB++;
            var (value, setValue) = Hooks.UseState("b");
            s_setB = setValue;
            s_lastB = value;
            s_renderLog.Add("render:B=" + value);
            var (_, start) = Hooks.UseTransition();
            s_startTransitionB = start;
            return V.Label(name: "b", text: value);
        }

        [Component]
        private static VNode RenderC()
        {
            s_renderCountC++;
            var (value, setValue) = Hooks.UseState("c");
            s_setC = setValue;
            s_lastC = value;
            s_renderLog.Add("render:C=" + value);
            return V.Label(name: "c", text: value);
        }

        private static readonly List<string> s_orderLog = new();
        private static int s_renderCountParent;
        private static int s_renderCountChild;
        private static Action<string> s_setParent;
        private static Action<string> s_setChild;

        [Component]
        private static VNode RenderParent()
        {
            s_renderCountParent++;
            if (s_renderCountParent > 1) s_orderLog.Add("parent");
            var (value, setValue) = Hooks.UseState("p");
            s_setParent = setValue;
            return V.Div(name: "parent", children: new VNode[]
            {
                V.Label(text: value),
                V.Component(RenderChild, key: "child"),
            });
        }

        [Component]
        private static VNode RenderChild()
        {
            s_renderCountChild++;
            if (s_renderCountChild > 1) s_orderLog.Add("child");
            var (value, setValue) = Hooks.UseState("c");
            s_setChild = setValue;
            return V.Label(name: "child", text: value);
        }

        private static int s_reentrantHostRenderCount;
        private static int s_reentrantSiblingRenderCount;
        private static ComponentFiber s_reentrantHostFiber;
        private static Action s_reentrantSiblingTouch;
        private static FiberBatchScheduler s_reentrantScheduler;
        private static bool s_reentrantArmed;

        [Component]
        private static VNode ReentrantHost()
        {
            s_reentrantHostRenderCount++;
            s_reentrantHostFiber = FiberAmbientStack.Current;
            s_reentrantScheduler = FiberAmbientStack.Current.Reconciler.Context.BatchScheduler;
            var (value, _) = Hooks.UseState("x");
            // No deps: runs after every commit. When armed, it stands in for a discrete-event boundary reached
            // while THIS fiber is being committed by the delayed-tier drain — it schedules an immediate-tier
            // update on a sibling and flushes it the way a discrete handler does at its end.
            Hooks.UseLayoutEffect(() =>
            {
                if (s_reentrantArmed)
                {
                    s_reentrantArmed = false;
                    s_reentrantSiblingTouch();
                    s_reentrantScheduler.FlushImmediate();
                }
                return (Action)null; // no cleanup; cast disambiguates the Func<Action> / Func<IDisposable> overloads
            });
            return V.Label(name: "reentrant-host", text: value);
        }

        [Component]
        private static VNode ReentrantSibling()
        {
            s_reentrantSiblingRenderCount++;
            var (value, setValue) = Hooks.UseState("a");
            s_reentrantSiblingTouch = () => setValue.Invoke("b");
            return V.Label(name: "reentrant-sib", text: value);
        }

        private static TestRenderer MountReentrantPair()
        {
            var tree = V.Div(name: "reentrant-root", children: new VNode[]
            {
                V.Component(ReentrantHost, key: "reentrant-host"),
                V.Component(ReentrantSibling, key: "reentrant-sib"),
            });
            return TestRenderer.Create(tree);
        }
    }
}
