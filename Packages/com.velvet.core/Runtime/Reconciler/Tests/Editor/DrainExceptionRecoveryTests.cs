using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;
using UnityEditor.UIElements.TestFramework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what an exception leaving an immediate-tier drain leaves behind: the tier still registers a
    /// frame-boundary drain for a later update, and for an update queued before the exception left. Once a bounded
    /// run of drains in a row has thrown, what is still queued is dropped with an error instead, and nothing is
    /// reported where nothing is queued; a drain that completes starts that run again, and a dropped component's
    /// next update commits. A Transition-tier callback whose immediate drain throws commits the transition it served in a
    /// later pass, and leaves one waiting on another admission where it was.
    /// </summary>
    /// <remarks>
    /// Two exceptions leave the drain here. Where the component's update is to stay queued, its body throws a
    /// <see cref="BoundaryCaughtSignal"/> naming no boundary, as <see cref="DrainFlushThrowTests"/> does, and the
    /// render that threw leaves the update queued. Where nothing is to stay queued, its layout effect writes a new
    /// value on every pass until the nested-update limit drops the queued updates and throws. Each assertion on
    /// the scheduler folds in that the drains did throw, so a change that stops the exception leaving reddens those
    /// cases rather than passing them with nothing measured. The case reading the log for an absent drop cannot fold
    /// that in, and passes vacuously under such a change.
    /// </remarks>
    [TestFixture]
    internal sealed class DrainExceptionRecoveryTests
    {
        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_setTick = default;
            s_setOther = default;
            s_setTransitioned = default;
            s_startTransition = default;
            s_setSecond = default;
            s_startSecond = default;
            s_queueOtherBeforeThrowing = false;
            s_queueSelfBeforeThrowing = false;
            s_selfQueuesLeft = int.MaxValue;
            s_throwsLeft = int.MaxValue;
        }

        [Test]
        public void Given_AnExceptionThatLeftAnImmediateDrain_When_AnotherComponentUpdates_Then_AFrameBoundaryDrainIsRegistered()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            var scheduler = mounted.GetSchedulerForTest();
            s_setTick.Invoke(1);
            var threw = DrainThrows(scheduler);
            var callbacksBefore = scheduler.ScheduledCallbackCount;

            // Act
            s_setOther.Invoke(1);

            // Assert
            Assert.That((threw, scheduler.ScheduledCallbackCount - callbacksBefore), Is.EqualTo((true, 1)),
                "A drain that threw must not leave the immediate tier refusing to register the next one");
        }

        // GREEN_ON_BASE(refactor): the exception now leaves the owner's render rather than its handle factory.
        // A handle factory's exception reaches the root on the branch, so the device changed and this count with it:
        // the owner's own update stays queued beside the other's.
        [Test]
        public void Given_AnUpdateQueuedInADrainBeforeAnExceptionLeftIt_When_TheExceptionLeaves_Then_AFrameBoundaryDrainIsRegisteredForIt()
        {
            // Arrange — the owner's render updates the other component, then throws
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            var scheduler = mounted.GetSchedulerForTest();
            s_queueOtherBeforeThrowing = true;
            s_setTick.Invoke(1);
            var callbacksBefore = scheduler.ScheduledCallbackCount;

            // Act
            var threw = DrainThrows(scheduler);

            // Assert
            Assert.That(
                (threw, scheduler.ImmediatePendingCount, scheduler.ScheduledCallbackCount - callbacksBefore),
                Is.EqualTo((true, 2, 1)),
                "An update the drain that threw never reached is left with a drain registered to commit it");
        }

        [Test]
        public void Given_ACommitThatQueuesItselfAndThrowsOnEveryDrain_When_TheBoundedRunOfThrowingDrainsEnds_Then_ItsUpdateIsDroppedWithNoDrainRegistered()
        {
            // Arrange — every drain but the last of the run throws and re-arms
            LogAssert.Expect(LogType.Error, new Regex("in a row threw"));
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            var scheduler = mounted.GetSchedulerForTest();
            s_queueSelfBeforeThrowing = true;
            s_setTick.Invoke(1);
            var earlierDrainsThrew = true;
            for (var i = 1; i < ThrowingDrainLimit; i++) earlierDrainsThrew &= DrainThrows(scheduler);
            var callbacksBefore = scheduler.ScheduledCallbackCount;

            // Act
            var threw = DrainThrows(scheduler);

            // Assert
            Assert.That(
                (earlierDrainsThrew, threw, scheduler.ImmediatePendingCount,
                    scheduler.ScheduledCallbackCount - callbacksBefore),
                Is.EqualTo((true, true, 0, 0)),
                "A commit that throws on every drain is dropped rather than throwing once a frame for good");
        }

        [Test]
        public void Given_ThrowingDrainsInterruptedByOneThatCompletes_When_ADrainThrowsAgain_Then_ItsQueuedUpdateStillHasADrainRegistered()
        {
            // Arrange — one throwing drain short of the bound, then a drain that completes
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            var scheduler = mounted.GetSchedulerForTest();
            s_queueSelfBeforeThrowing = true;
            s_throwsLeft = ThrowingDrainLimit - 1;
            s_setTick.Invoke(1);
            var earlierDrainsThrew = true;
            for (var i = 1; i < ThrowingDrainLimit; i++) earlierDrainsThrew &= DrainThrows(scheduler);
            var completingDrainThrew = DrainThrows(scheduler);
            s_throwsLeft = 1;
            s_setTick.Invoke(100);
            var callbacksBefore = scheduler.ScheduledCallbackCount;

            // Act
            var threw = DrainThrows(scheduler);

            // Assert
            Assert.That(
                (earlierDrainsThrew, completingDrainThrew, threw, scheduler.ImmediatePendingCount,
                    scheduler.ScheduledCallbackCount - callbacksBefore),
                Is.EqualTo((true, false, true, 1, 1)),
                "A drain that completes starts the run of throwing drains again");
        }

        [Test]
        public void Given_AnUpdateDroppedAfterTheBoundedRunOfThrowingDrains_When_TheComponentUpdatesAgain_Then_ItCommits()
        {
            // Arrange — the drop has to leave the component clean and unqueued for its next update to enrol
            LogAssert.Expect(LogType.Error, new Regex("in a row threw"));
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            var scheduler = mounted.GetSchedulerForTest();
            s_queueSelfBeforeThrowing = true;
            s_setTick.Invoke(1);
            var runThrew = true;
            for (var i = 0; i < ThrowingDrainLimit; i++) runThrew &= DrainThrows(scheduler);
            s_throwsLeft = 0;
            var callbacksBefore = scheduler.ScheduledCallbackCount;

            // Act
            s_setTick.Invoke(50);
            scheduler.DrainImmediateForTest();

            // Assert
            Assert.That((runThrew, scheduler.ScheduledCallbackCount - callbacksBefore, _root.Q<Label>().text),
                Is.EqualTo((true, 1, "owner:50")),
                "A component whose update was dropped renders its next one");
        }

        // GREEN_ON_BASE(characterization): a run ending in the nested-update limit drops nothing more, on the base too.
        // What this pins is that the bound leaves a run ending with nothing queued alone; the last throw is now the
        // limit's, since a handle factory's no longer leaves the drain.
        [Test]
        public void Given_TheBoundedRunOfThrowingDrainsEndingWithNothingQueued_When_TheLastOneThrows_Then_NoDropIsReported()
        {
            // Arrange — the last drain of the run throws at the nested-update limit, which leaves nothing queued
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            var scheduler = mounted.GetSchedulerForTest();
            s_queueSelfBeforeThrowing = true;
            s_selfQueuesLeft = ThrowingDrainLimit - 1;
            s_setTick.Invoke(1);
            for (var i = 1; i < ThrowingDrainLimit; i++) DrainThrows(scheduler);

            // Act
            DrainThrows(scheduler);

            // Assert — the drop's error log is what this reads; with nothing queued there is nothing to drop
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void Given_AnImmediateDrainThatThrowsInsideATransitionTiersCallback_When_TheNextPassesRun_Then_OnlyTheTransitionItServedCommits()
        {
            // Arrange — the callback that runs serves "transition"; "second" waits for an earlier admission than the
            // one the next pass runs; the immediate update that callback renders first is the one that throws
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            var scheduler = mounted.GetSchedulerForTest();
            QueueTwoTransitionsAndAThrowingUpdate(scheduler);
            var callbacksBefore = scheduler.ScheduledCallbackCount;

            // Act
            var threw = DrainThrows(scheduler.RunDelayedCallbackForTest);
            var registered = scheduler.ScheduledCallbackCount - callbacksBefore;
            var admitted = scheduler.TryRunAdmitCallbackForTest();
            scheduler.RunDelayedCallbackForTest();

            // Assert
            Assert.That((threw, registered, admitted, Text(_root, "transition"), Text(_root, "second")),
                Is.EqualTo((true, 1, true, "transition:1", "second:0")),
                "A transition left waiting for a callback that has run is moved to one that will, and no other is");
        }

        [Test]
        public void Given_AnImmediateDrainThatThrowsInsideATransitionTiersCallbackOnAPanel_When_TheNextPassRuns_Then_OnlyTheTransitionItServedCommits()
        {
            // Arrange — on a panel, a request made inside a pass is admitted to a drain registered directly
            using var sim = new EditorPanelSimulator { panelSize = new Vector2(800, 600) };
            using var mounted = V.Mount(sim.rootVisualElement, V.Component(HostRender, key: "host"));
            var scheduler = mounted.GetSchedulerForTest();
            QueueTwoTransitionsAndAThrowingUpdate(scheduler);
            var callbacksBefore = scheduler.ScheduledCallbackCount;

            // Act
            var threw = DrainThrows(scheduler.RunDelayedCallbackForTest);
            var registered = scheduler.ScheduledCallbackCount - callbacksBefore;
            scheduler.RunDelayedCallbackForTest();

            // Assert
            Assert.That((threw, registered, Text(sim.rootVisualElement, "transition"), Text(sim.rootVisualElement, "second")),
                Is.EqualTo((true, 1, "transition:1", "second:0")),
                "A transition left waiting for a callback that has run is moved to the drain the pass it ran in registered");
        }

        private static void QueueTwoTransitionsAndAThrowingUpdate(FiberBatchScheduler scheduler)
        {
            s_throwsLeft = 1;
            // The throw leaves the owner's update queued: the nested-update limit would drop the Transition lanes its
            // runaway promotes along with it.
            s_queueSelfBeforeThrowing = true;
            s_startSecond.Invoke(() => s_setSecond.Invoke(1));
            scheduler.DrainImmediateForTest();
            scheduler.RunAdmitCallbackForTest();
            s_startTransition.Invoke(() => s_setTransitioned.Invoke(1));
            scheduler.DrainImmediateForTest();
            scheduler.RunAdmitCallbackForTest();
            s_setTick.Invoke(1);
        }

        private static string Text(VisualElement root, string name) => root.Q<Label>(name).text;

        private static bool DrainThrows(FiberBatchScheduler scheduler) => DrainThrows(scheduler.RunImmediateCallbackForTest);

        private static bool DrainThrows(Action drain)
        {
            try
            {
                drain();
            }
            catch (BoundaryCaughtSignal)
            {
                return true;
            }
            catch (InvalidOperationException thrown) when (thrown.Message.StartsWith(NestedUpdateLimitFailure))
            {
                return true;
            }
            return false;
        }

        // FiberBatchScheduler.ConsecutiveThrowingDrainLimit, spelled out rather than reflected for so that the base,
        // which has no such constant, still runs these cases. The dropping case reddens when the two differ.
        private const int ThrowingDrainLimit = 3;

        private const string NestedUpdateLimitFailure = "Maximum update depth exceeded";

        private static StateUpdater<int> s_setTick;
        private static StateUpdater<int> s_setOther;
        private static StateUpdater<int> s_setTransitioned;
        private static TransitionStarter s_startTransition;
        private static StateUpdater<int> s_setSecond;
        private static TransitionStarter s_startSecond;
        private static bool s_queueOtherBeforeThrowing;
        private static bool s_queueSelfBeforeThrowing;
        private static int s_selfQueuesLeft;
        private static int s_throwsLeft;

        private static VNode HostRender()
            => V.Div(children: new VNode[]
            {
                V.Component(HandleOwnerRender, key: "owner"),
                V.Component(OtherRender, key: "other"),
                V.Component(TransitionRender, key: "transition"),
                V.Component(SecondTransitionRender, key: "second"),
            });

        [Component(Compiler = false)]
        private static VNode TransitionRender()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setTransitioned = setValue;
            var (_, start) = Hooks.UseTransition();
            s_startTransition = start;
            return V.Label(name: "transition", text: "transition:" + value);
        }

        [Component(Compiler = false)]
        private static VNode SecondTransitionRender()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setSecond = setValue;
            var (_, start) = Hooks.UseTransition();
            s_startSecond = start;
            return V.Label(name: "second", text: "second:" + value);
        }

        // An update throws from the render while it is to stay queued, and otherwise runs away from the layout
        // effect until the nested-update limit throws.
        private static VNode HandleOwnerRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick > 0 && s_throwsLeft > 0) setTick.Invoke(tick + 1);
                return null;
            }), new object[] { tick });
            var staysQueued = (s_queueSelfBeforeThrowing && s_selfQueuesLeft > 0) || s_queueOtherBeforeThrowing;
            if (tick > 0 && s_throwsLeft > 0 && staysQueued)
            {
                s_throwsLeft--;
                s_selfQueuesLeft--;
                if (s_queueOtherBeforeThrowing) s_setOther.Invoke(1);
                throw new BoundaryCaughtSignal(null, Array.Empty<VNode>(), null,
                    new InvalidOperationException("owner failed"), new ErrorInfo(string.Empty));
            }
            return V.Label(text: "owner:" + tick);
        }

        private static VNode OtherRender()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setOther = setValue;
            return V.Label(text: "other:" + value);
        }
    }
}
