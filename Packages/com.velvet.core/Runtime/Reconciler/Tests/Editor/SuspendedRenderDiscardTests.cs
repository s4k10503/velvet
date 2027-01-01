using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what a render given up by a suspend no boundary catches leaves behind: nothing it did, the update waiting
    /// for the read, and the resources its new components started, which the retry takes up.
    /// </summary>
    [TestFixture]
    internal sealed class SuspendedRenderDiscardTests
    {
        // What the update itself and the wait it is put into move.
        internal static readonly string[] s_waiting =
        {
            "HeldUpdates", "_carriedReads", "SuspendingReader", "SuspendingRead", "SuspendedInTransition", "SuspendedPass",
            "NextCaughtErrorSequence", "NextCaptureSequence", "_firstCatch", "_isDirty", "Queue",
            "LanesRequestedSinceReset", "TransitionPendingSince", "_immediateOrder", "_immediateSet", "_delayedOrder",
            "_delayedEntries", "_delayedDue", "_drainBuffer", "_walk", "_pending", "_baseQueue", "ImmediateIntake",
            "_immediateScheduled", "_unadmitted", "_admittedForNextPass", "_syncLaneQueued",
            "_nestedPasses", "_immediateIntake", "_immediateWorkArrivedMidDrain", "ScheduledCallbackCount",
            // Counters, and marks and caches the next render of what they are about checks again.
            "CleanupSerial", "ContextPropagationGeneration", "LastForceRenderGeneration", "_nextSeq",
            "_suspenseContainers", "_pendingWorkBelow", "ContextFreeOutput", "ContextFreeOutputAnswer", "_freeAnchors",
            "_hooksAtSegment",
            // Made on the first use and empty, or staged for a commit that a later render stages again.
            "Lanes", "_childReconciler", "_factory", "_patcher", "_patchWalk", "_createWalk", "_cleaner", "_parentToInlineFibers",
            "_pool", "_skewDriver", "NextDeps", "NextValue", "NextCallback", "NextFactory",
        };

        private static VelvetTaskCompletionSource<int> s_source;
        private static CancellationToken s_token;
        private static int s_starts;
        private static StateUpdater<int> s_setTick;
        private static StateUpdater<int> s_setOther;
        private static TransitionStarter s_start;
        private static ComponentContext<int> s_context;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_source = new VelvetTaskCompletionSource<int>();
            s_context = new ComponentContext<int>(0);
            s_starts = 0;
            s_renders = 0;
            s_keyedTokens.Clear();
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; s_waiting names the walk that creates nodes as well.
        [Test]
        public void Given_AnUpdateOfEveryKindOfRow_When_AReadBehindThemSuspendsIt_Then_NothingItDidRemains()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            mounted.FlushEffectsForTest();
            var context = mounted.Root.Reconciler.HostContext();
            var snapshot = new ContextSnapshot(s_waiting);
            var before = snapshot.Take(context, _root);

            // Act
            s_setTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(ContextSnapshot.Difference(before, snapshot.Take(context, _root)), Is.Empty);
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; s_waiting names the walk that creates nodes as well.
        [Test]
        public void Given_ATransitionOfEveryKindOfRow_When_AReadBehindThemSuspendsIt_Then_NothingItDidRemains()
        {
            // Arrange — no warning: the first read it reaches is under a Suspense showing its content
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            mounted.FlushEffectsForTest();
            s_start.Invoke(() => s_setTick.Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();
            var context = mounted.Root.Reconciler.HostContext();
            var snapshot = new ContextSnapshot(s_waiting);
            var before = snapshot.Take(context, _root);

            // Act — a slice that runs out of its budget ahead of the read parks, and the rest of the pass reaches it
            mounted.GetSchedulerForTest().DrainDelayedForTest();
            mounted.GetSchedulerForTest().DrainDelayedForTest();

            // Assert
            Assert.That(s_starts > 0 ? ContextSnapshot.Difference(before, snapshot.Take(context, _root)) : "no read",
                Is.Empty);
        }

        // GREEN_ON_BASE(refactor): no line of this case changed, and it does not read s_waiting, which did.
        [Test]
        public void Given_AReaderAGivenUpRenderMounted_When_TheRetryMountsItAgain_Then_ItTakesUpTheResourceItStarted()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            s_setTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That($"{Texts()} starts={s_starts}", Is.EqualTo("host:1|read:5 starts=1"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed, and it does not read s_waiting, which did.
        [Test]
        public void Given_AReaderAGivenUpRenderMounted_When_ALaterRenderDoesWithoutIt_Then_ItsResourceIsCancelled()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            s_setTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_setTick.Invoke(2);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That($"{Texts()} cancelled={s_token.IsCancellationRequested}", Is.EqualTo("host:2 cancelled=True"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed, and it does not read s_waiting, which did.
        [Test]
        public void Given_AReaderAGivenUpRenderMounted_When_TheTreeUnmounts_Then_ItsResourceIsCancelled()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            s_setTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var started = s_starts;

            // Act
            mounted.Dispose();

            // Assert
            Assert.That($"starts={started} cancelled={s_token.IsCancellationRequested}",
                Is.EqualTo("starts=1 cancelled=True"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed, and it does not read s_waiting, which did.
        [Test]
        public void Given_AReaderAGivenUpTransitionMounted_When_AnUrgentRenderCommits_Then_ItsResourceIsKept()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setTick.Invoke(1));
            mounted.GetSchedulerForTest().DrainDelayedForTest();
            mounted.GetSchedulerForTest().DrainDelayedForTest();

            // Act
            s_setOther.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That($"{Texts()} starts={s_starts} cancelled={s_token.IsCancellationRequested}",
                Is.EqualTo("host:0 other starts=1 cancelled=False"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed, and it does not read s_waiting, which did.
        [Test]
        public void Given_AReadWhoseKeyAnUpdateChanged_When_TheUpdateIsGivenUp_Then_TheResourceOnScreenIsNotCancelled()
        {
            // Arrange
            using var mounted = MountKeyedReadAndChangeItsKey();

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That($"{Texts()} starts={s_starts} cancelled={s_keyedTokens[0].IsCancellationRequested}",
                Is.EqualTo("key 0:10 starts=2 cancelled=False"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed, and it does not read s_waiting, which did.
        [Test]
        public void Given_AReadWhoseKeyAGivenUpUpdateChanged_When_TheUpdateIsTakenBack_Then_NothingIsReadAgain()
        {
            // Arrange
            using var mounted = MountKeyedReadAndChangeItsKey();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_setTick.Invoke(0);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That($"{Texts()} starts={s_starts}", Is.EqualTo("key 0:10 starts=2"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed, and it does not read s_waiting, which did.
        [Test]
        public void Given_AReadWhoseKeyAGivenUpUpdateChanged_When_TheNewReadSettles_Then_TheRetryShowsItAndCancelsTheOld()
        {
            // Arrange
            using var mounted = MountKeyedReadAndChangeItsKey();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_source.TrySetResult(11);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That($"{Texts()} starts={s_starts} cancelled={s_keyedTokens[0].IsCancellationRequested}",
                Is.EqualTo("key 1:11 starts=2 cancelled=True"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed, and it does not read s_waiting, which did.
        [Test]
        public void Given_AnUpdateADeferredValueFollows_When_ItIsGivenUp_Then_NoTransitionRenderIsLeftToMake()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(DeferringRender, key: "host"));
            s_setTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var renders = s_renders;

            // Act
            mounted.GetSchedulerForTest().DrainDelayedForTest();

            // Assert
            Assert.That($"{renders}+{s_renders - renders}", Is.EqualTo("2+0"));
        }

        // GREEN_ON_BASE(refactor): no line of this case changed, and it does not read s_waiting, which did.
        [Test]
        public void Given_AGivenUpUpdateADeferredValueFollows_When_TheRetryCommits_Then_TheDeferredValueCatchesUp()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(DeferringRender, key: "host"));
            s_setTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var retried = Texts();

            // Act
            mounted.GetSchedulerForTest().DrainDelayedForTest();

            // Assert
            Assert.That($"{retried} > {Texts()}", Is.EqualTo("1:0|read:5 > 1:1|read:5"));
        }

        private static readonly List<CancellationToken> s_keyedTokens = new();
        private static int s_renders;

        // Key 0 reads at once, and key 1 waits for s_source.
        private MountedTree MountKeyedReadAndChangeItsKey()
        {
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            var mounted = V.Mount(_root, V.Component(KeyedReaderRender, key: "reader"));
            s_setTick.Invoke(1);
            return mounted;
        }

        private string Texts()
            => string.Join("|", _root.Query<Label>().ToList().ConvertAll(static label => label.text));

        [Component(Compiler = false)]
        private static VNode HostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            var (other, setOther) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setTick = setTick;
            s_setOther = setOther;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Label(text: $"host:{tick}{(other == 0 ? "" : " other")}"),
                tick == 1 ? V.Component(ReaderRender, key: "reader") : null,
            });
        }

        [Component(Compiler = false)]
        private static VNode KeyedReaderRender()
        {
            var (key, setKey) = Hooks.UseState(0);
            s_setTick = setKey;
            var value = Hooks.Use<int>(token =>
            {
                s_starts++;
                s_keyedTokens.Add(token);
                return key == 0 ? VelvetTask.FromResult(10) : s_source.Task;
            }, key);
            return V.Label(text: $"key {key}:{value}");
        }

        [Component(Compiler = false)]
        private static VNode DeferringRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            s_renders++;
            var deferred = Hooks.UseDeferredValue(tick);
            return V.Fragment(
                V.Label(text: $"{tick}:{deferred}"),
                tick == 0 ? null : V.Component(ReaderRender, key: "reader"));
        }

        [Component(Compiler = false)]
        private static VNode ReaderRender()
        {
            var value = Hooks.Use<int>(token =>
            {
                s_starts++;
                s_token = token;
                return s_source.Task;
            }, 1);
            return V.Label(text: $"read:{value}");
        }

        [Component(Compiler = false)]
        private static VNode AppRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setTick = setTick;
            s_start = start;
            return V.Provider(s_context, tick, new VNode[]
            {
                V.Div(className: tick == 0 ? "hover:opacity-50" : "first:opacity-50 hover:opacity-75"),
                tick == 0 ? V.Component(CellRender, key: "removed") : null,
                V.Component(HooksRender, key: "hooks"),
                V.Div(children: new VNode[] { V.Component(ConsumerRender, key: "consumer") }),
                V.ErrorBoundary(
                    _ => V.Label(text: "caught"),
                    new VNode[] { V.Component(ThrowerRender, tick, key: "thrower") }),
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { tick == 0 ? V.Component(CellRender, key: "cell") : V.Component(ReaderRender, key: "inner") }),
                tick == 0 ? null : V.Div(children: new VNode[]
                {
                    V.Component(CellRender, key: "added"),
                    V.Component(ReaderRender, key: "reader"),
                }),
            });
        }

        [Component(Compiler = false)]
        private static VNode HooksRender()
        {
            var value = Hooks.UseContext(s_context);
            var deferred = Hooks.UseDeferredValue(value);
            var doubled = Hooks.UseMemo(() => value * 2, new object[] { value });
            var callback = Hooks.UseCallback((Action)(() => { }), new object[] { value });
            var id = Hooks.UseId();
            Hooks.UseEffect((Func<Action>)(() => null), new object[] { value });
            Hooks.UseLayoutEffect((Func<Action>)(() => null), new object[] { value });
            Hooks.UseInsertionEffect((Func<Action>)(() => null), new object[] { callback });
            return V.Label(text: $"{value}:{deferred}:{doubled}:{id.Length > 0}");
        }

        [Component(Compiler = false)]
        private static VNode ConsumerRender() => V.Label(text: $"consumer:{Hooks.UseContext(s_context)}");

        [Component(Compiler = false)]
        private static VNode ThrowerRender(int tick)
            => tick == 0 ? V.Label(text: "fine") : throw new InvalidOperationException("thrown");

        [Component(Compiler = false)]
        private static VNode CellRender()
        {
            var (value, _) = Hooks.UseState(0);
            Hooks.UseEffect((Func<Action>)(() => null), Array.Empty<object>());
            return V.Label(text: $"cell {value}");
        }
    }
}
