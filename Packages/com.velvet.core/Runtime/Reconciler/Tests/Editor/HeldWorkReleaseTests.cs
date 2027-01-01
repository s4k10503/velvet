using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the release of what was held while a root rendered or committed: in the order it was asked for, what an
    /// item holds behind what was waiting, one item's exception logged without stopping the rest or replacing the entry's
    /// own, held work of a root that earlier held work took down left unmade, a request that keeps asking for itself
    /// bounded per release while the rest still runs, a root's flush refused there dropping what that root has queued,
    /// a root listed as owing the sync lane flushed only while it still owes it, and a render or commit step reached
    /// with no entry on the stack asserted.
    /// </summary>
    [TestFixture]
    internal sealed class HeldWorkReleaseTests
    {
        private Reconciler _walker = null!;
        private Reconciler _holder = null!;
        private readonly List<MountedTree> _roots = new();

        [SetUp]
        public void CreateTheReconcilers()
        {
            FiberStrictMode.Enabled = false;
            s_kick = default;
            s_kickerMounted = false;
            s_kicksServed = 0;
            s_onKick = null;
            _walker = new Reconciler();
            _holder = new Reconciler();
        }

        [TearDown]
        public void DisposeTheReconcilers()
        {
            // First, since a root its own throw left owing the sync lane is drained where any other entry ends.
            if (s_rootAMountThrewOutOf != null) FiberRenderer.Dispose(s_rootAMountThrewOutOf);
            s_rootAMountThrewOutOf = null;
            foreach (var root in _roots) root.Dispose();
            _roots.Clear();
            foreach (var root in s_mountedFromCommits) root.Dispose();
            s_mountedFromCommits.Clear();
            _walker.Dispose();
            _holder.Dispose();
        }

        private static readonly List<MountedTree> s_mountedFromCommits = new();
        private static ComponentFiber? s_rootAMountThrewOutOf;

        private FiberBatchScheduler Holder => _holder.Context.BatchScheduler;

        // A walk of the walker's reconciler whose element creation runs ask, inside the entry the walk opens.
        private void WalkAsking(Action ask)
            => _walker.Reconcile(new VisualElement(), Array.Empty<VNode>(), new VNode[] { V.ScrollView(onCreated: _ => ask()) });

        private static void HoldFor(FiberBatchScheduler owner, Action run)
            => FiberExecutionContext.Hold(FiberExecutionContext.Request.Flush, null, owner, run);

        // Held work that, as it is made, holds more: the release runs it with nothing set, so it opens its own entry.
        private static Action Entering(Action ask) => () => FiberExecutionContext.Enter<object?>(null, null, _ => ask());

        private void MountOn(VisualElement host) => _roots.Add(V.Mount(host, V.Label(text: "root")));

        // --- An item that throws ---

        [Test]
        public void Given_AHeldItemThatThrows_When_TheOwnersPassEndsInAnException_Then_TheOwnersExceptionPropagates()
        {
            // Arrange — the held item's exception is logged
            LogAssert.Expect(LogType.Exception, new Regex("held"));
            var patcher = new FiberNodePatcher(_walker.Context);
            Action ask = () =>
            {
                HoldFor(Holder, () => throw new InvalidOperationException("held"));
                ChildListWrites.RecordPatchPre(new PendingPatch(patcher, new Label(), null, new ElementNode(), 0));
            };

            // Act
            TestDelegate act = () => WalkAsking(ask);

            // Assert
            Assert.Throws<NullReferenceException>(act);
        }

        [Test]
        public void Given_AHeldItemThatThrows_When_ThePassEnds_Then_TheItemAfterItStillRendered()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("held"));
            var host = new VisualElement();

            // Act
            WalkAsking(() =>
            {
                HoldFor(Holder, () => throw new InvalidOperationException("held"));
                MountOn(host);
            });

            // Assert
            Assert.That(host.childCount, Is.EqualTo(1));
        }

        // React reports an error a root's work throws where that work ran, not to whatever ended the entry before it.
        [Test]
        public void Given_AHeldItemThatThrows_When_ThePassEnds_Then_ItsExceptionIsLoggedRatherThanThrown()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("held"));

            // Act
            TestDelegate act = () => WalkAsking(() => HoldFor(Holder, () => throw new InvalidOperationException("held")));

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        private static FiberBatchScheduler s_holdIn = null!;

        // Holds work that throws, from inside its own first walk.
        [Component]
        private static VNode HoldsWorkThatThrows()
            => V.ScrollView(onCreated: _ => HoldFor(s_holdIn, () => throw new InvalidOperationException("held")));

        // Holds work that throws, and then a sibling the mount's own flush renders throws a signal naming no boundary,
        // which leaves the mount: a layout effect writing its state past the nested-update limit now reaches the root
        // instead. The signal comes from the sibling's own flush: the walk that creates an element reads the boundary a
        // signal it catches names, and this one names none.
        [Component]
        private static VNode HoldsWorkThatThrowsAndThenThrows()
            => V.Div(children: new VNode[]
            {
                V.ScrollView(onCreated: _ => HoldFor(s_holdIn, () => throw new InvalidOperationException("held"))),
                V.Component(ThrowsOnTheUpdateItsMountQueues, key: "thrower"),
            });

        [Component]
        private static VNode ThrowsOnTheUpdateItsMountQueues()
        {
            var (tick, setTick) = Hooks.UseState(0);
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick == 0) setTick.Invoke(1);
                return null!;
            }), new object[] { tick });
            if (tick > 0) throw Escape();
            return V.Label(text: "thrower");
        }

        [Test]
        public void Given_HeldWorkThatThrows_When_TheMountThatHeldItEnds_Then_VMountReturnsItsHandle()
        {
            // Arrange
            s_holdIn = Holder;
            LogAssert.Expect(LogType.Exception, new Regex("held"));

            // Act
            var mounted = V.Mount(new VisualElement(), V.Component(HoldsWorkThatThrows));
            _roots.Add(mounted);

            // Assert
            Assert.That(mounted, Is.Not.Null);
        }

        // GREEN_ON_BASE(refactor): the mount's own exception is now a render's.
        // The nested-update limit's reaches the root on the branch.
        [Test]
        public void Given_HeldWorkThatThrows_When_TheMountThatHeldItEndsInAnExceptionOfItsOwn_Then_ItsOwnPropagates()
        {
            // Arrange — the held work's exception is logged, since the mount's is the one in flight
            s_holdIn = Holder;
            LogAssert.Expect(LogType.Exception, new Regex("held"));

            // Act
            TestDelegate act = () => _roots.Add(V.Mount(new VisualElement(), V.Component(HoldsWorkThatThrowsAndThenThrows)));

            // Assert
            Assert.That(act, Throws.TypeOf<BoundaryCaughtSignal>());
        }

        // --- Order ---

        [Test]
        public void Given_HeldWorkThatAsksForMoreWhileItIsMade_When_ThePassEnds_Then_TheMoreRunsAfterWhatWasAheadOfIt()
        {
            // Arrange
            var log = new List<string>();

            // Act
            WalkAsking(() =>
            {
                HoldFor(Holder, Entering(() =>
                {
                    log.Add("a");
                    HoldFor(Holder, () => log.Add("c"));
                }));
                HoldFor(Holder, () => log.Add("b"));
            });

            // Assert
            Assert.That(string.Join(",", log), Is.EqualTo("a,b,c"));
        }

        [Test]
        public void Given_HeldWorkThatRunsAnEntryOfItsOwn_When_ThatEntryEnds_Then_TheWorkBehindItWaitsForItToReturn()
        {
            // Arrange
            var log = new List<string>();

            // Act
            WalkAsking(() =>
            {
                HoldFor(Holder, () =>
                {
                    FiberExecutionContext.Enter<object?>(null, null, _ => log.Add("entry"));
                    log.Add("after the entry");
                });
                HoldFor(Holder, () => log.Add("behind"));
            });

            // Assert
            Assert.That(string.Join(",", log), Is.EqualTo("entry,after the entry,behind"));
        }

        [Test]
        public void Given_TwoBareReconcilesAskedForInsideAWalk_When_ThePassEnds_Then_BothHaveRendered()
        {
            // Arrange — neither carries a key to be held once under
            var first = new VisualElement();
            var second = new VisualElement();

            // Act
            WalkAsking(() =>
            {
                _holder.Reconcile(first, Array.Empty<VNode>(), new VNode[] { V.Div() });
                _holder.Reconcile(second, Array.Empty<VNode>(), new VNode[] { V.Div() });
            });

            // Assert
            Assert.That(second.childCount, Is.EqualTo(1));
        }

        private static StateUpdater<int> s_setCounter;
        private static int s_counterRenders;

        [Component]
        private static VNode CountsItsUpdates()
        {
            var (_, set) = Hooks.UseState(0);
            s_setCounter = set;
            s_counterRenders++;
            return V.Label(text: "counted");
        }

        // A mount held for a scheduler is a request of another kind from its flush, which is still held.
        [Test]
        public void Given_AContextWithAMountHeldWhoseFlushIsAskedForInsideAWalk_When_ThePassEnds_Then_ItHasRendered()
        {
            // Arrange
            var counted = V.Mount(new VisualElement(), V.Component(CountsItsUpdates));
            _roots.Add(counted);
            var scheduler = counted.Root.Reconciler!.Context.BatchScheduler;
            var before = s_counterRenders;

            // Act
            WalkAsking(() =>
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Mount, scheduler, scheduler, () => { });
                s_setCounter.Invoke(1);
                scheduler.FlushImmediate();
            });

            // Assert
            Assert.That(s_counterRenders - before, Is.EqualTo(1));
        }

        private static int s_firstRenders;

        [Component]
        private static VNode CountsItsFirstRender()
        {
            s_firstRenders++;
            return V.Label(text: "first");
        }

        // The mount is held ahead of the unmount its handle's Dispose holds, so only taking it out of the queue keeps the
        // root from rendering.
        [Test]
        public void Given_ARootMountedAndDisposedInOneWalk_When_ThePassEnds_Then_ItNeverRenders()
        {
            // Arrange
            s_firstRenders = 0;

            // Act
            WalkAsking(() => V.Mount(new VisualElement(), V.Component(CountsItsFirstRender)).Dispose());

            // Assert
            Assert.That(s_firstRenders, Is.Zero);
        }

        [Test]
        public void Given_HeldWorkOfARootThatEarlierHeldWorkDisposed_When_TheReleaseReachesIt_Then_ItDoesNotRun()
        {
            // Arrange
            var disposed = MountALabel();
            var ran = false;

            // Act
            WalkAsking(() =>
            {
                HoldFor(_walker.Context.BatchScheduler, () => disposed.Dispose());
                HoldFor(disposed.GetSchedulerForTest(), () => ran = true);
            });

            // Assert
            Assert.That(ran, Is.False);
        }

        // The fiber shares the holder's context, which its unmount leaves alive, and the unmount takes its reconciler.
        [Test]
        public void Given_AHeldMountOfAFiberThatEarlierHeldWorkUnmounted_When_TheReleaseReachesIt_Then_NothingIsLogged()
        {
            // Arrange
            var fiber = FiberRenderer.CreateRoot(CountsItsFirstRender);

            // Act
            WalkAsking(() =>
            {
                HoldFor(_walker.Context.BatchScheduler, () => FiberRenderer.Unmount(fiber));
                FiberRenderer.Mount(fiber, new VisualElement(), _holder.Context);
            });

            // Assert
            LogAssert.NoUnexpectedReceived();
        }

        // --- Doors reached inside a walk ---

        [Test]
        public void Given_AFiberTheRendererMountsInsideAWalk_When_ThePassEnds_Then_ItHasRendered()
        {
            // Arrange
            s_firstRenders = 0;
            var fiber = FiberRenderer.CreateRoot(CountsItsFirstRender);

            // Act
            WalkAsking(() => FiberRenderer.Mount(fiber, new VisualElement(), _holder.Context));

            // Assert
            Assert.That(s_firstRenders, Is.EqualTo(1));
        }

        [Test]
        public void Given_ARootsDrainAskedForInsideAWalk_When_ThePassEnds_Then_ItsQueuedUpdateHasRendered()
        {
            // Arrange
            var counted = V.Mount(new VisualElement(), V.Component(CountsItsUpdates));
            _roots.Add(counted);
            var scheduler = counted.GetSchedulerForTest();
            var before = s_counterRenders;

            // Act
            WalkAsking(() =>
            {
                s_setCounter.Invoke(1);
                scheduler.DrainImmediateForTest();
            });

            // Assert
            Assert.That(s_counterRenders - before, Is.EqualTo(1));
        }

        private static int s_effectRuns;

        [Component]
        private static VNode CountsItsEffectRuns()
        {
            Hooks.UseEffect(() =>
            {
                s_effectRuns++;
                return (Action)null!;
            }, Array.Empty<object>());
            return V.Label(text: "effects");
        }

        // GREEN_ON_BASE(characterization): the base ran the walker's held passive flush where the walk ended as well.
        // The walk stages the effect after its entry's own start has flushed, so only the held request runs it: have
        // FiberBatchScheduler.FlushPendingPassiveEffects return while an entry is on the stack rather than hold the
        // request, and this reddens.
        [Test]
        public void Given_AWalksOwnPassiveFlushAskedForInsideIt_When_ThePassEnds_Then_TheEffectItsRenderStagedHasRun()
        {
            // Arrange
            s_effectRuns = 0;
            var scheduler = _walker.Context.BatchScheduler;

            // Act
            _walker.Reconcile(new VisualElement(), Array.Empty<VNode>(), new VNode[]
            {
                V.Component(CountsItsEffectRuns, key: "effects"),
                V.ScrollView(onCreated: _ => scheduler.FlushPendingPassiveEffects(), key: "asks"),
            });

            // Assert
            Assert.That(s_effectRuns, Is.EqualTo(1));
        }

        // --- The bound ---

        // One request, a flush of root's scheduler, the holder's where none is named, held under the key a held flush
        // carries.
        private void HoldTheRepeatedRequest(Action run, FiberBatchScheduler? root = null)
            => FiberExecutionContext.Hold(FiberExecutionContext.Request.Flush, root ?? Holder, root ?? Holder, run);

        // Held work that asks for itself again as that one request while it is made, times runs in all, finite where the
        // limit is not kept. At the fiftieth run, then is called after it has asked again.
        private Action AskingForItself(int times, Action? eachRun = null, Action? then = null, FiberBatchScheduler? root = null)
            => () =>
            {
                var left = times;
                Action again = null!;
                again = Entering(() =>
                {
                    eachRun?.Invoke();
                    if (--left == 0) return;
                    HoldTheRepeatedRequest(again, root);
                    if (left == times - 50) then?.Invoke();
                });
                HoldTheRepeatedRequest(again, root);
            };

        [Test]
        public void Given_HeldWorkThatAsksForItselfAgainSixtyTimes_When_ThePassEnds_Then_TheNestedUpdateLimitIsLogged()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("Maximum update depth exceeded"));

            // Act
            TestDelegate act = () => WalkAsking(AskingForItself(60));

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        [Test]
        public void Given_HeldWorkThatAsksForItselfAgainSixtyTimes_When_ThePassEnds_Then_ItRanAsOftenAsTheLimitAllows()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("Maximum update depth exceeded"));
            var runs = 0;

            // Act
            WalkAsking(AskingForItself(60, () => runs++));

            // Assert
            Assert.That(runs, Is.EqualTo(50));
        }

        // Requests a root makes once each, as sixty suspended readers resuming together do, are not one request asking for
        // itself again.
        [Test]
        public void Given_SixtyRequestsOfOneRootEachUnderItsOwnKey_When_ThePassEnds_Then_EveryOneRuns()
        {
            // Arrange
            var runs = 0;

            // Act
            WalkAsking(() =>
            {
                for (var i = 0; i < 60; i++)
                {
                    FiberExecutionContext.Hold(FiberExecutionContext.Request.Resolve, new object(), Holder, () => runs++);
                }
            });

            // Assert
            Assert.That(runs, Is.EqualTo(60));
        }

        [Test]
        public void Given_SixtyRequestsOfOneRootWithNoKey_When_ThePassEnds_Then_EveryOneRuns()
        {
            // Arrange
            var runs = 0;

            // Act
            WalkAsking(() =>
            {
                for (var i = 0; i < 60; i++) HoldFor(Holder, () => runs++);
            });

            // Assert
            Assert.That(runs, Is.EqualTo(60));
        }

        // The fiftieth run holds another request of the same root behind the run the bound refuses.
        [Test]
        public void Given_ARequestPastTheBound_When_ItsRootAsksForAnotherInTheSameRelease_Then_ThatOneRuns()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("Maximum update depth exceeded"));
            var ran = false;

            // Act
            WalkAsking(AskingForItself(60, then: () =>
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Resolve, new object(), Holder, () => ran = true)));

            // Assert
            Assert.That(ran, Is.True);
        }

        // The fiftieth run holds a mount which, as it is made, asks for the refused request once more.
        [Test]
        public void Given_ARequestPastTheBound_When_ItIsAskedForAgainInTheSameRelease_Then_TheLimitIsLoggedOnce()
        {
            // Arrange — one expected log, so a second is unexpected
            LogAssert.Expect(LogType.Exception, new Regex("Maximum update depth exceeded"));

            // Act
            WalkAsking(AskingForItself(60, then: () => FiberExecutionContext.Hold(
                FiberExecutionContext.Request.Mount, null, Holder, Entering(() => HoldTheRepeatedRequest(() => { })))));

            // Assert
            LogAssert.NoUnexpectedReceived();
        }

        // As above, the refused request asked for once more by a mount the fiftieth run holds.
        [Test]
        public void Given_ARequestPastTheBound_When_ItIsAskedForAgainInTheSameRelease_Then_ItDoesNotRunAgain()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("Maximum update depth exceeded"));
            var ranAgain = false;

            // Act
            WalkAsking(AskingForItself(60, then: () => FiberExecutionContext.Hold(
                FiberExecutionContext.Request.Mount, null, Holder, Entering(() => HoldTheRepeatedRequest(() => ranAgain = true)))));

            // Assert
            Assert.That(ranAgain, Is.False);
        }

        [Test]
        public void Given_ARequestStoppedAtTheBound_When_ALaterReleaseAsksForIt_Then_ItRuns()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("Maximum update depth exceeded"));
            WalkAsking(AskingForItself(60));
            var ran = false;

            // Act
            WalkAsking(() => HoldTheRepeatedRequest(() => ran = true));

            // Assert
            Assert.That(ran, Is.True);
        }

        [Test]
        public void Given_ARequestThatRanThirtyTimesInARelease_When_TheNextReleaseRunsItThirtyTimesMore_Then_EveryRunIsMade()
        {
            // Arrange
            var runs = 0;
            WalkAsking(AskingForItself(30, () => runs++));

            // Act
            WalkAsking(AskingForItself(30, () => runs++));

            // Assert
            Assert.That(runs, Is.EqualTo(60));
        }

        // --- The roots owing the sync lane ---

        private static Button s_echoButton;
        private static int s_echoRenders;

        // On a click asks for its own render, whose UseEffect asks for one more, off the sync lane.
        [Component]
        private static VNode EchoesItsClickFromAnEffect()
        {
            var (count, setCount) = Hooks.UseState(0);
            var (_, setEcho) = Hooks.UseState(0);
            s_echoRenders++;
            Hooks.UseEffect(() =>
            {
                if (count > 0) setEcho.Invoke(count);
                return (Action)null!;
            }, new object[] { count });
            return V.Button(text: "echo", onClick: () => setCount.Invoke(count + 1), refCallback: element =>
            {
                s_echoButton = (Button)element;
                return () => { };
            });
        }

        private MountedTree MountTheEcho()
        {
            var echo = V.Mount(new VisualElement(), V.Component(EchoesItsClickFromAnEffect));
            _roots.Add(echo);
            echo.FlushEffectsForTest();
            return echo;
        }

        private static List<FiberBatchScheduler> OwingTheSyncLane()
            => (List<FiberBatchScheduler>)typeof(FiberExecutionContext)
                .GetField("s_owingSyncLane", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        // The held click's drain leaves its root listed as owing the sync lane, with only a Normal-lane update queued.
        [Test]
        public void Given_AHeldClickWhoseEffectAsksForAnotherRender_When_ThePassEnds_Then_ThatRenderWaitsForTheRootsNextDrain()
        {
            // Arrange
            MountTheEcho();
            var before = s_echoRenders;

            // Act
            WalkAsking(() => s_echoButton.SimulateClick());

            // Assert
            Assert.That(s_echoRenders - before, Is.EqualTo(1));
        }

        [Test]
        public void Given_AClickOutsideEveryEntry_When_ItsFlushEnds_Then_ItsRootIsNoLongerListedAsOwingTheSyncLane()
        {
            // Arrange
            var echo = MountTheEcho();

            // Act
            s_echoButton.SimulateClick();

            // Assert
            Assert.That(OwingTheSyncLane(), Has.No.Member(echo.GetSchedulerForTest()));
        }

        // The click leaves the root owing the sync lane, and its flush joins the request already held under the same key,
        // which drains nothing until the bound refuses it. The refusal drops the click's update, so the root owes
        // nothing once that request is refused, and its next frame has nothing of the click to render.
        [Test]
        public void Given_ARootOwingTheSyncLaneWhoseFlushTheBoundRefused_When_ThePassEnds_Then_ItsQueuedUpdateIsDroppedUnrendered()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("Maximum update depth exceeded"));
            var root = MountTheEcho().GetSchedulerForTest();
            var before = s_echoRenders;

            // Act
            WalkAsking(() =>
            {
                AskingForItself(60, root: root)();
                s_echoButton.SimulateClick();
            });

            // Assert — 1 where the click's update survived queued, -1 where the release rendered it
            Assert.That(s_echoRenders == before ? root.ImmediatePendingCount : -1, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base drops nothing of a root whose flush the bound refuses.
        // A root with nothing queued has no update to drop, and a drop would forget the captures waiting on it.
        [Test]
        public void Given_ARootWithNothingQueuedWhoseFlushTheBoundRefused_When_ThePassEnds_Then_NothingOfItIsDropped()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("Maximum update depth exceeded"));
            var dropped = false;
            Holder.SetIntakeDropCallback(() => dropped = true);

            // Act
            WalkAsking(AskingForItself(60));

            // Assert
            Assert.That(dropped, Is.False);
        }

        private static readonly FieldInfo s_externalStoreRenderQueued = typeof(FiberBatchScheduler)
            .GetField("_externalStoreRenderQueued", BindingFlags.NonPublic | BindingFlags.Instance)!;

        private static bool ExternalStoreRenderQueued(FiberBatchScheduler scheduler)
            => (bool)s_externalStoreRenderQueued.GetValue(scheduler)!;

        // The counter's change queues its reader's re-render and posts the store flush that owes it, and the bound then
        // refuses the root's flush, which drops that re-render.
        [Test]
        public void Given_ARootWithAStoreRenderQueuedWhoseFlushTheBoundRefused_When_ThePassEnds_Then_ItOwesNoStoreFlush()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("Maximum update depth exceeded"));
            s_counter = new Counter();
            var host = V.Mount(new VisualElement(), V.Component(HostsACounterReader));
            _roots.Add(host);
            host.FlushEffectsForTest();
            var scheduler = host.GetSchedulerForTest();
            var owedInTheWalk = false;

            // Act
            WalkAsking(() =>
            {
                AskingForItself(60, root: scheduler)();
                s_counter.Set(1);
                owedInTheWalk = ExternalStoreRenderQueued(scheduler);
            });

            // Assert — null where the counter's change owed no store flush
            Assert.That(owedInTheWalk ? ExternalStoreRenderQueued(scheduler) : (bool?)null, Is.False);
        }

        private static ComponentFiber s_counterReaderFiber = null!;

        [Component]
        private static VNode ReadsTheCounter()
        {
            s_counterReaderFiber = FiberAmbientStack.Current!;
            Hooks.UseStore(s_counter, value => value);
            return V.Label(text: "reads");
        }

        [Component]
        private static VNode HostsACounterReader()
            => V.Div(children: new VNode[] { V.Component(ReadsTheCounter, key: "reader") });

        // GREEN_ON_BASE(characterization): the base delisted the root where the unmount's entry ended as well.
        // Have FiberExecutionContext.IndexOfOwing step past a scheduler that owes nothing rather than delist it, and this
        // reddens. The counter's change raises the root's sync-lane flag beside its reader's update, and the unmount
        // takes that update out of the tier without a drain, which leaves the flag raised over an empty tier: nothing
        // is owed.
        [Test]
        public void Given_ARootWhoseOnlySyncLaneUpdateIsUnmountedUndrained_When_TheUnmountEnds_Then_ItIsNoLongerListedAsOwingTheSyncLane()
        {
            // Arrange — nothing is left pending, since the unmount's entry would run it, and that flush ends by
            // draining the update
            s_counter = new Counter();
            var host = V.Mount(new VisualElement(), V.Component(HostsACounterReader));
            _roots.Add(host);
            host.FlushEffectsForTest();
            var scheduler = host.GetSchedulerForTest();
            s_counter.Set(1);
            var listedBefore = OwingTheSyncLane().Contains(scheduler);

            // Act
            FiberRenderer.Unmount(s_counterReaderFiber);

            // Assert — null where the counter's change left the root unlisted
            Assert.That(listedBefore ? OwingTheSyncLane().Contains(scheduler) : (bool?)null, Is.False);
        }

        private static StateUpdater<int> s_setThrower;

        // What leaves a drain here, since an error user code throws from a render or a commit reaches a boundary or the
        // root. A render that throws leaves nothing of its own queued, so a thrower queues itself again through a
        // Kicker beside it (KickAgainNextDrain), whose next render runs s_onKick.
        private static BoundaryCaughtSignal Escape()
            => new(null!, Array.Empty<VNode>(), null, new InvalidOperationException("render failed"),
                new ErrorInfo(string.Empty));

        private static StateUpdater<int> s_kick;
        private static bool s_kickerMounted;
        private static int s_kicksServed;
        private static Action? s_onKick;

        [Component]
        private static VNode Kicker()
        {
            var (kicks, setKicks) = Hooks.UseState(0);
            s_kick = setKicks;
            s_kickerMounted = true;
            if (kicks > s_kicksServed)
            {
                s_kicksServed = kicks;
                s_onKick?.Invoke();
            }
            return V.Label(text: "kicker");
        }

        private static void KickAgainNextDrain()
        {
            if (s_kickerMounted) s_kick.Invoke(s_kicksServed + 1);
        }

        private static VNode WithAKicker(params VNode[] children)
        {
            var all = new VNode[children.Length + 1];
            children.CopyTo(all, 0);
            all[children.Length] = V.Component(Kicker, key: "kicker");
            return V.Div(children: all);
        }

        private static bool s_threw;

        // Its first update's commit holds a mount and queues another, whose render queues it again and throws, once.
        [Component]
        private static VNode MountsQueuesAndThrows()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setThrower = setTick;
            s_onKick = () => setTick.Invoke(value => value + 1);
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick != 1) return null!;
                s_mountedFromCommits.Add(V.Mount(new VisualElement(), V.Label(text: "mounted")));
                setTick.Invoke(2);
                return null!;
            }), new object[] { tick });
            if (tick > 1 && !s_threw)
            {
                s_threw = true;
                KickAgainNextDrain();
                throw Escape();
            }
            return V.Label(text: "thrower");
        }

        // The held mount makes the release proceed past an entry the exception is leaving, whose own root owes the sync
        // lane for the update the throw left queued.
        // GREEN_ON_BASE(refactor): the exception now leaves a render, since a handle factory's reaches the root.
        [Test]
        public void Given_ADrainThatHoldsAMountAndThrowsAfterQueueingItsOwnUpdate_When_TheExceptionLeaves_Then_TheUpdateIsStillQueued()
        {
            // Arrange — the update renders without throwing a second time, so a release draining the root takes it
            s_threw = false;
            var thrower = V.Mount(new VisualElement(), WithAKicker(V.Component(MountsQueuesAndThrows, key: "thrower")));
            _roots.Add(thrower);
            var scheduler = thrower.GetSchedulerForTest();
            s_setThrower.Invoke(1);

            // Act
            try
            {
                scheduler.DrainImmediateForTest();
            }
            catch (BoundaryCaughtSignal)
            {
            }

            // Assert — 0 where the release drained the root again
            Assert.That(scheduler.ImmediatePendingCount, Is.EqualTo(1));
        }

        // Its first commit queues an update, whose render queues it again and throws, every time.
        [Component]
        private static VNode QueuesAndThrowsFromItsFirstCommit()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_onKick = () => setTick.Invoke(value => value + 1);
            var root = FiberAmbientStack.Current!;
            while (root.Parent != null) root = root.Parent;
            s_rootAMountThrewOutOf = root;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick == 0) setTick.Invoke(1);
                return null!;
            }), new object[] { tick });
            if (tick > 0)
            {
                KickAgainNextDrain();
                throw Escape();
            }
            return V.Label(text: "thrower");
        }

        // V.Mount's entry is the one an exception is leaving here: the render of the update its first commit queued
        // threw, with that update owed the sync lane again.
        // GREEN_ON_BASE(refactor): the exception now leaves a render, since a handle factory's reaches the root.
        [Test]
        public void Given_AMountWhoseFirstCommitThrowsAfterQueueingAnUpdate_When_TheExceptionLeavesVMount_Then_NothingIsLogged()
        {
            // Arrange
            TestDelegate mount = () => V.Mount(new VisualElement(),
                WithAKicker(V.Component(QueuesAndThrowsFromItsFirstCommit, key: "thrower")));

            // Act
            try
            {
                mount();
            }
            catch (BoundaryCaughtSignal)
            {
            }

            // Assert — a drain the release ran again would have its throw logged
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void Given_AMountWhoseFirstCommitThrows_When_TheExceptionLeavesVMount_Then_ItsTargetHasNoThemeScope()
        {
            // Arrange
            var target = new VisualElement();
            TestDelegate mount = () => V.Mount(target,
                WithAKicker(V.Component(QueuesAndThrowsFromItsFirstCommit, key: "thrower")));

            // Act
            try
            {
                mount();
            }
            catch (BoundaryCaughtSignal)
            {
            }

            // Assert
            Assert.That(StyleThemeTokens.ContextOf(target), Is.Null);
        }

        private static StateUpdater<int> s_setQueuesAndThrows;

        private static ComponentFiber s_queuesAndThrowsFiber = null!;
        private static int s_queuesAndThrowsUpdateRenders;

        // Every render of an update queues it again and throws.
        [Component]
        private static VNode QueuesAndThrowsOnEveryUpdate()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setQueuesAndThrows = setTick;
            s_queuesAndThrowsFiber = FiberAmbientStack.Current!;
            s_onKick = () => setTick.Invoke(value => value + 1);
            if (tick == 0) return V.Label(text: "thrower");
            s_queuesAndThrowsUpdateRenders++;
            KickAgainNextDrain();
            throw Escape();
        }

        private static int ThrowingDrainsOf(FiberBatchScheduler scheduler)
            => (int)typeof(FiberBatchScheduler)
                .GetField("_consecutiveThrowingDrains", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(scheduler)!;

        // The held flush's own entry is the one the exception leaves, inside the release, whose root it leaves owing the
        // sync lane for the update the factory queued.
        // GREEN_ON_BASE(refactor): the exception now leaves a render, since a handle factory's reaches the root.
        [Test]
        public void Given_AHeldFlushWhoseDrainThrowsAfterQueueingSyncLaneWork_When_ThePassEnds_Then_ItsRootHasThrownOnce()
        {
            // Arrange — the throw is logged where the release runs the held flush
            LogAssert.Expect(LogType.Exception, new Regex("BoundaryCaughtSignal"));
            s_queuesAndThrowsUpdateRenders = 0;
            var thrower = V.Mount(new VisualElement(), WithAKicker(V.Component(QueuesAndThrowsOnEveryUpdate, key: "thrower")));
            _roots.Add(thrower);
            var scheduler = thrower.GetSchedulerForTest();

            // Act
            WalkAsking(() =>
            {
                s_setQueuesAndThrows.Invoke(1);
                scheduler.FlushImmediate();
            });

            // Assert — the bound of throwing drains where the release drained the root again
            Assert.That(ThrowingDrainsOf(scheduler), Is.EqualTo(1));
        }

        // GREEN_ON_BASE(refactor): the exception now leaves a render, since a handle factory's reaches the root.
        [Test]
        public void Given_AHeldFlushOfARootThatThrows_When_AHeldFlushOfItsFiberFollows_Then_ThatFiberIsNotRenderedAgain()
        {
            // Arrange — the throw is logged where the release runs the held flush
            LogAssert.Expect(LogType.Exception, new Regex("BoundaryCaughtSignal"));
            s_queuesAndThrowsUpdateRenders = 0;
            var thrower = V.Mount(new VisualElement(), WithAKicker(V.Component(QueuesAndThrowsOnEveryUpdate, key: "thrower")));
            _roots.Add(thrower);
            var scheduler = thrower.GetSchedulerForTest();

            // Act
            WalkAsking(() =>
            {
                s_queuesAndThrowsFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
                s_setQueuesAndThrows.Invoke(1);
                scheduler.FlushImmediate();
                FiberWorkLoop.FlushState(s_queuesAndThrowsFiber);
            });

            // Assert — 2 where the release rendered the fiber again
            Assert.That(s_queuesAndThrowsUpdateRenders, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(refactor): the exception now leaves a render, since a handle factory's reaches the root.
        [Test]
        public void Given_AHeldFlushOfARootThatThrows_When_AHeldDrainOfItsTransitionTierFollows_Then_ItsFiberIsNotRenderedAgain()
        {
            // Arrange — the throw is logged where the release runs the held flush
            LogAssert.Expect(LogType.Exception, new Regex("BoundaryCaughtSignal"));
            s_queuesAndThrowsUpdateRenders = 0;
            var thrower = V.Mount(new VisualElement(), WithAKicker(V.Component(QueuesAndThrowsOnEveryUpdate, key: "thrower")));
            _roots.Add(thrower);
            var scheduler = thrower.GetSchedulerForTest();

            // Act
            WalkAsking(() =>
            {
                s_queuesAndThrowsFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
                s_setQueuesAndThrows.Invoke(1);
                scheduler.FlushImmediate();
                scheduler.DrainDelayedForTest();
            });

            // Assert — 2 where the Transition tier's drain rendered the fiber again
            Assert.That(s_queuesAndThrowsUpdateRenders, Is.EqualTo(1));
        }

        private static bool s_childsEffectRan;
        private static string? s_mountedSaw;

        [Component]
        private static VNode EffectChild()
        {
            Hooks.UseEffect(() =>
            {
                s_childsEffectRan = true;
                return (Action)null!;
            }, Array.Empty<object>());
            return V.Label(text: "child");
        }

        [Component]
        private static VNode ReadsWhetherTheChildsEffectRan()
        {
            s_mountedSaw = s_childsEffectRan ? "ran" : "pending";
            return V.Label(text: "mounted");
        }

        private static StateUpdater<int> s_setChildMounter;
        private static StateUpdater<int> s_setSiblingThrower;

        [Component]
        private static VNode MountsAnEffectChildAndHoldsARoot()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setChildMounter = setTick;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick > 0) s_mountedFromCommits.Add(V.Mount(new VisualElement(), V.Component(ReadsWhetherTheChildsEffectRan)));
                return null!;
            }), new object[] { tick });
            return V.Div(children: tick > 0 ? new VNode[] { V.Component(EffectChild, key: "child") } : Array.Empty<VNode>());
        }

        // Rendered after its sibling in the drain's pass, whose commit still runs as the exception leaves the drain.
        [Component]
        private static VNode ThrowsOnEveryUpdate()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setSiblingThrower = setTick;
            s_onKick ??= () => setTick.Invoke(value => value + 1);
            if (tick > 0)
            {
                KickAgainNextDrain();
                throw Escape();
            }
            return V.Label(text: "thrower");
        }

        private FiberBatchScheduler MountTheChildMounterWithAnUpdateQueued()
        {
            var thrower = V.Mount(new VisualElement(), WithAKicker(
                V.Component(MountsAnEffectChildAndHoldsARoot, key: "mounter"),
                V.Component(ThrowsOnEveryUpdate, key: "thrower")));
            _roots.Add(thrower);
            s_childsEffectRan = false;
            s_mountedSaw = null;
            s_setChildMounter.Invoke(1);
            s_setSiblingThrower.Invoke(1);
            return thrower.GetSchedulerForTest();
        }

        // GREEN_ON_BASE(refactor): the exception now leaves a render, since a handle factory's reaches the root.
        [Test]
        public void Given_AThrowingDrainThatLeftAnInlineChildsEffectPending_When_ItsReleaseRunsAHeldMount_Then_ItsRootHasThrownOnce()
        {
            // Arrange
            var scheduler = MountTheChildMounterWithAnUpdateQueued();

            // Act
            try
            {
                scheduler.DrainImmediateForTest();
            }
            catch (BoundaryCaughtSignal)
            {
            }

            // Assert — 2 where the release's passive flush drained the root again
            Assert.That(ThrowingDrainsOf(scheduler), Is.EqualTo(1));
        }

        // GREEN_ON_BASE(refactor): the exception now leaves a render, since a handle factory's reaches the root.
        [Test]
        public void Given_AThrowingDrainThatLeftAnInlineChildsEffectPending_When_ItsReleaseRunsAHeldMount_Then_TheEffectRanBeforeTheMountRendered()
        {
            // Arrange
            var scheduler = MountTheChildMounterWithAnUpdateQueued();

            // Act
            try
            {
                scheduler.DrainImmediateForTest();
            }
            catch (BoundaryCaughtSignal)
            {
            }

            // Assert — "pending" where the release left out the passive flush of the root that threw
            Assert.That(s_mountedSaw, Is.EqualTo("ran"));
        }

        // --- Held work that would render a root whose work threw ---

        private static readonly string[] SixItems = { "item-0", "item-1", "item-2", "item-3", "item-4", "item-5" };
        private static Ref<VirtualListHandle> s_rowListRef = null!;
        private static readonly Ref<string> s_rowHandle = new();
        private static int s_rowHandleRuns;
        private static bool s_rowThrows;

        [Component]
        private static VNode ScrollsItsListThenThrowsOnce(string item)
        {
            var (tick, setTick) = Hooks.UseState(0);
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick == 1) s_rowListRef.Current.ScrollToItem(1, VirtualListAlign.Start);
                return null!;
            }), new object[] { tick });
            Hooks.UseImperativeHandle(s_rowHandle, () =>
            {
                if (tick == 0) return item;
                s_rowHandleRuns++;
                if (!s_rowThrows) return item;
                s_rowThrows = false;
                setTick.Invoke(tick + 1);
                throw new InvalidOperationException("handle failed");
            });
            return V.Button(name: "bump-" + item, text: item, onClick: () => setTick.Invoke(1));
        }

        // On a panel, so that the scroller's change reaches the list. Each row's component mounts inline in an element
        // row, where a range that patches the row renders it.
        private static MountedTree MountARowThatScrollsItsList(HeadlessEditorPanelHost host, Func<string, VNode> row)
        {
            s_rowListRef = new Ref<VirtualListHandle>();
            s_rowHandleRuns = 0;
            s_rowThrows = true;
            s_otherWorkRan = false;
            s_scrolls = 0;
            var mounted = V.Mount(host.Root, V.VirtualList(SixItems, item => item, itemHeight: 50f,
                renderer: item => V.Div(children: new VNode[] { row(item) }), overscan: 0, listRef: s_rowListRef));
            var scrollView = host.Root.Q<ScrollView>();
            var list = mounted.Root.Reconciler.Context.VirtualListControllers[scrollView];
            typeof(FiberVirtualListController).GetField("_viewportHeight", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(list, 200f);
            scrollView.verticalScroller.highValue = 4800f;
            list.UpdateVisibleRange(0f, 200f);
            return mounted;
        }

        // Set where the row's handle exception left the click rather than reaching the root, which the row cases fold
        // into what they assert, so a click it leaves fails the comparison rather than the case's Act.
        private static bool s_clickEscaped;

        private static void ClickTheSecondRow(HeadlessEditorPanelHost host)
        {
            s_clickEscaped = false;
            try
            {
                host.Root.Q<Button>("bump-item-1").SimulateClick();
            }
            catch (BoundaryCaughtSignal)
            {
            }
            catch (InvalidOperationException exception) when (exception.Message == "handle failed")
            {
                s_clickEscaped = true;
            }
        }

        // The root unmounts at the handle's throw, as React's does for an error no boundary catches.
        [Test]
        public void Given_ARowWhoseLayoutEffectScrollsItsListAndWhoseHandleThrows_When_ItsClickReturns_Then_TheHandleHasRunOnce()
        {
            // Arrange
            LogAssert.Expect(LogType.Exception, new Regex("handle failed"));
            using var host = new HeadlessEditorPanelHost();
            using var mounted = MountARowThatScrollsItsList(host, item => V.Component(ScrollsItsListThenThrowsOnce, item));

            // Act
            ClickTheSecondRow(host);

            // Assert — 2 where something rendered the update the handle queued, -1 where the exception left the click
            Assert.That(s_clickEscaped ? -1 : s_rowHandleRuns, Is.EqualTo(1));
        }

        private static bool s_otherWorkRan;

        // Work of the panel's own, registered behind what the click registered.
        private static void ScheduleOtherWork(HeadlessEditorPanelHost host)
            => host.Root.schedule.Execute(() => s_otherWorkRan = true);

        private static void DrivePasses(HeadlessEditorPanelHost host, int passes)
        {
            for (var i = 0; i < passes; i++)
            {
                try
                {
                    EditorPanelTestHelpers.DriveSchedulerOnce(host.Panel);
                }
                catch (TargetInvocationException)
                {
                }
            }
        }

        [Component]
        private static VNode ScrollsItsListBackAndForthThenThrows(string item)
        {
            var (tick, setTick) = Hooks.UseState(0);
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick > 0) s_rowListRef.Current.ScrollToItem(tick % 2, VirtualListAlign.Start);
                return null!;
            }), new object[] { tick });
            Hooks.UseImperativeHandle(s_rowHandle, () =>
            {
                if (tick == 0) return item;
                s_rowHandleRuns++;
                setTick.Invoke(tick + 1);
                throw new InvalidOperationException("handle failed");
            });
            return V.Button(name: "bump-" + item, text: item, onClick: () => setTick.Invoke(1));
        }

        private static void ClickTheSecondRowThenScheduleOtherWork(HeadlessEditorPanelHost host)
        {
            ClickTheSecondRow(host);
            ScheduleOtherWork(host);
        }

        [Test]
        public void Given_ARowThatScrollsItsListBackAndForthAndThrowsOnEveryUpdate_When_ThePanelRunsSixPasses_Then_TheHandleHasRunOnce()
        {
            // Arrange — the root unmounts at the first throw and reports it once
            LogAssert.Expect(LogType.Exception, new Regex("handle failed"));
            using var host = new HeadlessEditorPanelHost();
            using var mounted = MountARowThatScrollsItsList(host, item => V.Component(ScrollsItsListBackAndForthThenThrows, item));
            ClickTheSecondRowThenScheduleOtherWork(host);

            // Act
            DrivePasses(host, 6);

            // Assert — more where a later pass rendered the row again, -1 where the exception left the click
            Assert.That(s_clickEscaped ? -1 : s_rowHandleRuns, Is.EqualTo(1));
        }

        [Test]
        public void Given_ARowThatScrollsItsListBackAndForthAndThrowsOnEveryUpdate_When_ThePanelRunsSixPasses_Then_ThePanelsOtherScheduledWorkHasRun()
        {
            // Arrange — the root unmounts at the first throw and reports it once
            LogAssert.Expect(LogType.Exception, new Regex("handle failed"));
            using var host = new HeadlessEditorPanelHost();
            using var mounted = MountARowThatScrollsItsList(host, item => V.Component(ScrollsItsListBackAndForthThenThrows, item));
            ClickTheSecondRowThenScheduleOtherWork(host);

            // Act
            DrivePasses(host, 6);

            // Assert — null where the exception left the click
            Assert.That(s_clickEscaped ? (bool?)null : s_otherWorkRan, Is.True);
        }

        private static int s_scrolls;

        [Component]
        private static VNode ScrollsItsListTheOtherWayOnEveryCommitThenThrows(string item)
        {
            var (tick, setTick) = Hooks.UseState(0);
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick > 0) s_rowListRef.Current.ScrollToItem(s_scrolls++ % 2 == 0 ? 1 : 0, VirtualListAlign.Start);
                return null!;
            }));
            Hooks.UseImperativeHandle(s_rowHandle, () =>
            {
                if (tick == 0) return item;
                s_rowHandleRuns++;
                throw new InvalidOperationException("handle failed");
            });
            return V.Button(name: "bump-" + item, text: item, onClick: () => setTick.Invoke(1));
        }

        // The handle queues nothing: what could run it again is a range the scroll handed on.
        [Test]
        public void Given_ARowWhoseEveryCommitScrollsItsListTheOtherWayAndThrows_When_ThePanelRunsSixPasses_Then_TheHandleHasRunOnce()
        {
            // Arrange — the root unmounts at the click's throw and reports it once
            LogAssert.Expect(LogType.Exception, new Regex("handle failed"));
            using var host = new HeadlessEditorPanelHost();
            using var mounted = MountARowThatScrollsItsList(host, item => V.Component(ScrollsItsListTheOtherWayOnEveryCommitThenThrows, item));
            ClickTheSecondRow(host);

            // Act
            DrivePasses(host, 6);

            // Assert — more where a range the scroll handed on rendered the row again, -1 where the exception left the click
            Assert.That(s_clickEscaped ? -1 : s_rowHandleRuns, Is.EqualTo(1));
        }

        private static VelvetTaskCompletionSource<string> s_read = null!;
        private static int s_readsReturned;
        private static StateUpdater<int> s_setResolver;

        [Component(Compiler = false)]
        private static VNode ReadsTheResource()
        {
            var text = Hooks.Use(_ => s_read.Task);
            s_readsReturned++;
            return V.Label(name: "read", text: text);
        }

        [Component(Memoize = true)]
        private static VNode SuspendsOnTheRead()
            => V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[] { V.Component(ReadsTheResource) });

        private static int s_resolvesAt;
        private static int s_resolverCommits;

        // Resolves the read in the commit of the update it renders s_resolvesAt-th.
        [Component]
        private static VNode ResolvesTheRead()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setResolver = setTick;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick > 0 && ++s_resolverCommits == s_resolvesAt) s_read.TrySetResult("read");
                return null!;
            }), new object[] { tick });
            return V.Div(children: new VNode[] { V.Component(SuspendsOnTheRead) });
        }

        // The resolver renders first in each drain's pass, and the sibling after it throws, so the resolver's commit runs
        // as the exception leaves the drain; the kicker queues both again for the next drain.
        private MountedTree MountAResolverBesideAThrower(VisualElement target, int resolvesAt)
        {
            s_read = new VelvetTaskCompletionSource<string>();
            s_readsReturned = 0;
            s_resolvesAt = resolvesAt;
            s_resolverCommits = 0;
            s_onKick = () =>
            {
                s_setResolver.Invoke(value => value + 1);
                s_setSiblingThrower.Invoke(value => value + 1);
            };
            var thrower = V.Mount(target, WithAKicker(
                V.Component(ResolvesTheRead, key: "resolver"),
                V.Component(ThrowsOnEveryUpdate, key: "thrower")));
            _roots.Add(thrower);
            s_setResolver.Invoke(1);
            s_setSiblingThrower.Invoke(1);
            return thrower;
        }

        // GREEN_ON_BASE(refactor): the exception now leaves a sibling's render, since a handle factory's reaches the root.
        [Test]
        public void Given_ADrainThatThrowsAfterResolvingARead_When_TheExceptionLeaves_Then_TheReaderHasNotRenderedItsValue()
        {
            // Arrange
            var thrower = MountAResolverBesideAThrower(new VisualElement(), 1);
            var scheduler = thrower.GetSchedulerForTest();

            // Act
            try
            {
                scheduler.DrainImmediateForTest();
            }
            catch (BoundaryCaughtSignal)
            {
            }

            // Assert — 1 where the release rendered the resolved reader
            Assert.That(s_readsReturned, Is.EqualTo(0));
        }

        // The drain this makes throws first, and the root's frame drains go on throwing until the bound drops the update.
        private MountedTree MountARunawayThatResolvesTheReadAt(HeadlessEditorPanelHost host, int resolvesAt)
        {
            var thrower = MountAResolverBesideAThrower(host.Root, resolvesAt);
            try
            {
                thrower.GetSchedulerForTest().DrainImmediateForTest();
            }
            catch (BoundaryCaughtSignal)
            {
            }
            return thrower;
        }

        // GREEN_ON_BASE(refactor): the exception now leaves a sibling's render, since a handle factory's reaches the root.
        [Test]
        public void Given_ARunawayDrainThatResolvedARead_When_TheRootsFramesRun_Then_TheReaderShowsItsValue()
        {
            // Arrange — the bound on throwing drains drops the runaway's queued update once
            LogAssert.Expect(LogType.Error, new Regex("in a row threw"));
            using var host = new HeadlessEditorPanelHost();
            using var thrower = MountARunawayThatResolvesTheReadAt(host, 1);

            // Act
            DrivePasses(host, 6);

            // Assert — null where the bound dropped the resolve along with the runaway's update
            Assert.That(host.Root.Q<Label>("read")?.text, Is.EqualTo("read"));
        }

        // The third throw resolves the read and reaches the bound, so the release that hands the resolve on runs with the
        // count already there.
        // GREEN_ON_BASE(refactor): the resolve now commits beside a sibling's render that throws.
        [Test]
        public void Given_ARunawayDrainThatResolvesAReadAtTheBound_When_TheRootsFramesRun_Then_TheReaderShowsItsValue()
        {
            // Arrange — the bound on throwing drains drops the runaway's queued update once
            LogAssert.Expect(LogType.Error, new Regex("in a row threw"));
            using var host = new HeadlessEditorPanelHost();
            using var thrower = MountARunawayThatResolvesTheReadAt(host, 3);

            // Act
            DrivePasses(host, 6);

            // Assert — null where the release refused to hand the resolve on past the bound
            Assert.That(host.Root.Q<Label>("read")?.text, Is.EqualTo("read"));
        }

        private static MountedTree s_disposedFromItsCommit = null!;
        private static StateUpdater<int> s_setDisposer;

        [Component]
        private static VNode DisposesItsRoot()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setDisposer = setTick;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick > 0) s_disposedFromItsCommit.Dispose();
                return null!;
            }), new object[] { tick });
            return V.Label(text: "disposes");
        }

        // The disposer renders first in the drain's pass and the sibling throws after it, so the disposer's commit runs as
        // the exception leaves the drain.
        // GREEN_ON_BASE(refactor): the exception now leaves a render, since a handle factory's reaches the root.
        [Test]
        public void Given_ADrainThatThrowsAfterDisposingItsRoot_When_TheExceptionLeaves_Then_TheRootIsUnmounted()
        {
            // Arrange
            var host = new VisualElement();
            s_disposedFromItsCommit = V.Mount(host, V.Div(children: new VNode[]
            {
                V.Component(DisposesItsRoot, key: "disposer"),
                V.Component(ThrowsOnEveryUpdate, key: "thrower"),
            }));
            _roots.Add(s_disposedFromItsCommit);
            var scheduler = s_disposedFromItsCommit.GetSchedulerForTest();
            s_setDisposer.Invoke(1);
            s_setSiblingThrower.Invoke(1);

            // Act
            try
            {
                scheduler.DrainImmediateForTest();
            }
            catch (BoundaryCaughtSignal)
            {
            }

            // Assert — 1 where the release handed the unmount to the root's next frame
            Assert.That(host.childCount, Is.EqualTo(0));
        }

        private sealed class Counter : Store<int>
        {
            public Counter() : base(0) { }

            public void Set(int value) => SetState(_ => value);

            protected override void ResetCore() => SetState(_ => 0);
        }

        private static Counter s_counter = null!;
        private static int s_counterRead;
        private static bool s_throwOnce;
        private static StateUpdater<int> s_setCounterReader;

        [Component]
        private static VNode ReadsTheCounterAndThrowsOnceWhenAsked()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setCounterReader = setTick;
            s_counterRead = Hooks.UseStore(s_counter, value => value);
            if (tick > 0 && s_throwOnce)
            {
                s_throwOnce = false;
                throw Escape();
            }
            return V.Label(text: "reader");
        }

        private MountedTree MountTheCounterReader()
        {
            s_counter = new Counter();
            var reader = V.Mount(new VisualElement(), V.Component(ReadsTheCounterAndThrowsOnceWhenAsked));
            _roots.Add(reader);
            reader.FlushEffectsForTest();
            s_throwOnce = true;
            s_setCounterReader.Invoke(1);
            return reader;
        }

        private VisualElement MountAnIdleButton()
        {
            var host = new VisualElement();
            _roots.Add(V.Mount(host, V.Button(name: "idle", onClick: () => { })));
            return host;
        }

        // A drain that threw marks its root for the rest of the release it ended in, here one with nothing else to do.
        // GREEN_ON_BASE(refactor): the exception now leaves a render, since a handle factory's reaches the root.
        [Test]
        public void Given_ARootWhoseOwnEntryThrew_When_ALaterEntryEndsOwingItsSyncLane_Then_ItIsFlushed()
        {
            // Arrange
            var reader = MountTheCounterReader();
            var idle = MountAnIdleButton();
            try
            {
                reader.GetSchedulerForTest().DrainImmediateForTest();
            }
            catch (BoundaryCaughtSignal)
            {
            }
            s_counter.Set(1);

            // Act
            idle.Q<Button>("idle").SimulateClick();

            // Assert
            Assert.That(s_counterRead, Is.EqualTo(1));
        }

        // As above, for a drain a held flush ran, inside a release that went on past it.
        // GREEN_ON_BASE(refactor): the exception now leaves a render, since a handle factory's reaches the root.
        [Test]
        public void Given_ARootWhoseHeldFlushThrew_When_ALaterEntryEndsOwingItsSyncLane_Then_ItIsFlushed()
        {
            // Arrange — the throw is logged where the release runs the held flush
            LogAssert.Expect(LogType.Exception, new Regex("BoundaryCaughtSignal"));
            var reader = MountTheCounterReader();
            var idle = MountAnIdleButton();
            WalkAsking(() => reader.GetSchedulerForTest().FlushImmediate());
            s_counter.Set(1);

            // Act
            idle.Q<Button>("idle").SimulateClick();

            // Assert
            Assert.That(s_counterRead, Is.EqualTo(1));
        }

        // --- A render or commit step reached with no entry on the stack ---

        private MountedTree MountALabel()
        {
            var mounted = V.Mount(new VisualElement(), V.Label(text: "mounted"));
            _roots.Add(mounted);
            return mounted;
        }

        private static void InvokePrivate(Type type, string name, object argument)
            => type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new[] { argument });

        [Test]
        public void Given_AnEntryOpenedInsideAnother_When_ItBegins_Then_ItAssertsThatOneWasOpen()
        {
            // Arrange
            LogAssert.Expect(LogType.Assert, "An entry began while another renders or commits.");

            // Act
            TestDelegate act = () => FiberExecutionContext.Enter<object?>(null, null,
                _ => FiberExecutionContext.Enter<object?>(null, null, _ => { }));

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        [Test]
        public void Given_WorkHeldWithNoEntryOnTheStack_When_ItIsHeld_Then_ItAssertsThatNoneWasOpen()
        {
            // Arrange — keyed, so that the case can take it back out before anything else meets it
            var key = new object();
            LogAssert.Expect(LogType.Assert, "Work was held with no entry on the stack to release it.");

            // Act
            TestDelegate act = () =>
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Flush, key, null, () => { });
                FiberExecutionContext.Drop(FiberExecutionContext.Request.Flush, key);
            };

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        [Test]
        public void Given_WorkHeldWithNoEntryOnTheStack_When_AnEntryBegins_Then_ItAssertsThatTheWorkHadNoEntryToReleaseIt()
        {
            // Arrange — the hold asserts as well, and the entry's end runs what it held
            LogAssert.Expect(LogType.Assert, "Work was held with no entry on the stack to release it.");
            FiberExecutionContext.Hold(FiberExecutionContext.Request.Flush, null, null, () => { });
            LogAssert.Expect(LogType.Assert, "Work is held with no entry left to release it.");

            // Act
            TestDelegate act = () => FiberExecutionContext.Enter<object?>(null, null, _ => { });

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        [Test]
        public void Given_APassReachedWithNoEntryOnTheStack_When_ItBegins_Then_ItAssertsThatItRanWithNone()
        {
            // Arrange
            LogAssert.Expect(LogType.Assert, "A reconcile pass ran with no entry on the stack.");

            // Act
            TestDelegate act = () => _holder.ReconcileCatching(new VisualElement().AsInstance(), Array.Empty<VNode>(),
                new VNode[] { V.Div() }, 0, 0, int.MaxValue);

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        [Test]
        public void Given_AResumeReachedWithNoEntryOnTheStack_When_ItContinues_Then_ItAssertsThatItRanWithNone()
        {
            // Arrange — a budget the first node already overruns parks the pass
            var rows = new VNode[50];
            for (var i = 0; i < rows.Length; i++) rows[i] = V.Div(key: "row-" + i);
            _holder.Reconcile(new VisualElement(), Array.Empty<VNode>(), rows, frameBudgetMs: 0.0001);
            LogAssert.Expect(LogType.Assert, "A resumed pass ran with no entry on the stack.");

            // Act
            TestDelegate act = () => _holder.ContinueReconcileWork(0);

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        [Test]
        public void Given_ARenderReachedWithNoEntryOnTheStack_When_ItRuns_Then_ItAssertsThatItRanWithNone()
        {
            // Arrange — the render's own pass asserts as well
            var mounted = MountALabel();
            LogAssert.Expect(LogType.Assert, "A render ran with no entry on the stack.");
            LogAssert.Expect(LogType.Assert, "A reconcile pass ran with no entry on the stack.");

            // Act
            TestDelegate act = () => FiberRenderer.RenderAndReconcile(mounted.Root);

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        [Test]
        public void Given_ALayoutCommitReachedWithNoEntryOnTheStack_When_ItRuns_Then_ItAssertsThatItRanWithNone()
        {
            // Arrange
            var mounted = MountALabel();
            LogAssert.Expect(LogType.Assert, "A layout commit ran with no entry on the stack.");

            // Act
            TestDelegate act = () => FiberEffects.CommitSubtreeEffects(mounted.Root);

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        [Test]
        public void Given_APassiveDrainReachedWithNoEntryOnTheStack_When_ItRuns_Then_ItAssertsThatItRanWithNone()
        {
            // Arrange
            var mounted = MountALabel();
            LogAssert.Expect(LogType.Assert, "A passive flush ran with no entry on the stack.");

            // Act
            TestDelegate act = () => InvokePrivate(typeof(FiberEffects), "DrainPassiveEffects", mounted.Root.Reconciler!.Context);

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        [Test]
        public void Given_AFibersOwnEffectsRunWithNoEntryOnTheStack_When_TheyRun_Then_ItAssertsThatTheyRanWithNone()
        {
            // Arrange
            var mounted = MountALabel();
            LogAssert.Expect(LogType.Assert, "A passive flush ran with no entry on the stack.");

            // Act
            TestDelegate act = () => InvokePrivate(typeof(FiberEffects), "RunEffects", mounted.Root);

            // Assert
            Assert.That(act, Throws.Nothing);
        }

        [Test]
        public void Given_ARangeReachedWithNoEntryOnTheStack_When_ItRenders_Then_ItAssertsThatItRanWithNone()
        {
            // Arrange
            var root = new VisualElement();
            var items = new string[100];
            for (var i = 0; i < items.Length; i++) items[i] = "item-" + i;
            var mounted = V.Mount(root, V.VirtualList(items, item => item, itemHeight: 50f,
                renderer: item => V.Label(text: item), overscan: 0));
            _roots.Add(mounted);
            var controller = mounted.Root.Reconciler!.Context.VirtualListControllers[root.Q<ScrollView>()];
            var body = typeof(FiberVirtualListController).GetMethod(
                "UpdateVisibleRangeWork", BindingFlags.Instance | BindingFlags.NonPublic)!;
            LogAssert.Expect(LogType.Assert, "A VirtualList range ran with no entry on the stack.");
            LogAssert.Expect(LogType.Assert, "A layout commit ran with no entry on the stack.");

            // Act
            TestDelegate act = () => body.Invoke(controller, new object[] { 2500f, 200f });

            // Assert
            Assert.That(act, Throws.Nothing);
        }
    }
}
