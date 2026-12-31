using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a boundary's fallback mounts afresh on the routes a catch takes besides the boundary's own render,
    /// and that a walk given up after the catch leaves the rows the boundary showed as they were:
    /// <list type="bullet">
    /// <item>a fallback that suspends in a transition leaves the shown component mounted, so its effect cleanup runs
    /// and its store subscription goes when the tree is unmounted;</item>
    /// <item>a retry of a fallback that suspended mounts its component afresh;</item>
    /// <item>a boundary above that takes the fallback's own error, out of the pass, shows its fallback alone and
    /// reports once;</item>
    /// <item>an AnimatePresence the boundary shows keeps its state through a fallback that suspends;</item>
    /// <item>an error a layout effect throws, taken while a parent's walk renders the boundary, and an error a swap
    /// takes while its rows are deleted at once, each mount the next fallback afresh;</item>
    /// <item>a catch in a later slice of a parked transition leaves the shown component mounted.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class ErrorBoundaryRemountRouteTests
    {
        private static StateUpdater<int> s_setCount;
        private static StateUpdater<int> s_setHostTick;
        private static TransitionStarter s_start;
        private static Func<int, VNode> s_hostContent;
        private static VelvetTaskCompletionSource<int> s_source;
        private static VelvetTaskCompletionSource<int> s_never;
        private static CountStore s_store;
        private static int s_cleanups;
        private static int s_catches;
        private static int s_seed;
        private static VisualElement s_container;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_container = _root;
            s_setCount = default;
            s_setHostTick = default;
            s_start = default;
            s_hostContent = null;
            s_source = new VelvetTaskCompletionSource<int>();
            s_never = new VelvetTaskCompletionSource<int>();
            s_store = new CountStore();
            s_cleanups = 0;
            s_catches = 0;
            s_seed = 5;
            s_sliceHost = null;
            s_sliceReaderRenders = 0;
        }

        private sealed class CountStore : Store<int>
        {
            public CountStore() : base(0) { }
            protected override void ResetCore() => SetState(_ => 0);
        }

        private static int StoreSubscriberCount(CountStore store)
        {
            var stateField = typeof(Store<int>).GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("Could not find Store<T>._state.");
            var notifier = stateField.GetValue(store) ?? throw new InvalidOperationException("Store<T>._state was null.");
            var listenersField = notifier.GetType().GetField("_listeners", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("Could not find StoreStateNotifier._listeners.");
            return ((System.Collections.ICollection)listenersField.GetValue(notifier)).Count;
        }

        private string Texts() => string.Join(",", _root.Query<Label>().ToList().Select(label => label.text));

        #region Components

        [Component(Compiler = false)]
        private static VNode Counter()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_setCount = setCount;
            return V.Label(name: "count", text: "count:" + count);
        }

        // Mounted, it holds a store subscription and an effect whose cleanup counts.
        [Component(Compiler = false)]
        private static VNode StoreCounter()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_setCount = setCount;
            var stored = Hooks.UseStore(s_store, value => value);
            Hooks.UseEffect((Func<Action>)(() => () => s_cleanups++), Array.Empty<object>());
            return V.Label(name: "count", text: "count:" + count + "/" + stored);
        }

        [Component(Compiler = false)]
        private static VNode RenderThrower(int tick)
            => tick > 0 ? throw new InvalidOperationException("render throw") : V.Label(text: "render-thrower");

        [Component(Compiler = false)]
        private static VNode LayoutThrower(int tick)
        {
            Hooks.UseLayoutEffect(
                (Func<Action>)(() => tick > 0 ? throw new InvalidOperationException("layout throw") : (Action)null),
                new object[] { tick });
            return V.Label(text: "layout-thrower");
        }

        [Component(Compiler = false)]
        private static VNode NeverRead()
        {
            var read = Hooks.Use(() => s_never.Task, "never");
            return V.Label(text: "never:" + read);
        }

        [Component(Compiler = false)]
        private static VNode SourceRead()
        {
            var read = Hooks.Use(() => s_source.Task, "source");
            return V.Label(text: "read:" + read);
        }

        [Component(Compiler = false)]
        private static VNode BrokenContent() => throw new InvalidOperationException("broken fallback content");

        // Renders the content for its tick, which a transition or a plain update moves.
        [Component(Compiler = false)]
        private static VNode Host()
        {
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setHostTick = setTick;
            s_start = start;
            return s_hostContent(tick);
        }

        // The fallback repeats the shown counter ahead of a read that never resolves.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode CounterThenNeverBoundary(int tick)
        {
            Hooks.UseFallback(_ => V.Fragment(new VNode[]
            {
                V.Component(StoreCounter, key: "counter"),
                V.Component(NeverRead, key: "wait"),
            }));
            return V.Fragment(new VNode[]
            {
                V.Component(StoreCounter, key: "counter"),
                V.Component(RenderThrower, tick, key: "thrower"),
            });
        }

        // The fallback reads first, so the read suspends before the repeated counter is reached.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ReadThenCounterBoundary(int tick)
        {
            Hooks.UseFallback(_ => V.Fragment(new VNode[]
            {
                V.Component(SourceRead, key: "read"),
                V.Component(Counter, key: "counter"),
            }));
            return V.Fragment(new VNode[]
            {
                V.Component(Counter, key: "counter"),
                V.Component(RenderThrower, tick, key: "thrower"),
            });
        }

        // The fallback's own content throws.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BrokenFallbackBoundary(int tick)
        {
            Hooks.UseFallback(_ => V.Fragment(new VNode[]
            {
                V.Component(Counter, key: "counter"),
                V.Component(BrokenContent, key: "broken"),
            }));
            return V.Fragment(new VNode[]
            {
                V.Component(Counter, key: "counter"),
                V.Component(RenderThrower, tick, key: "thrower"),
            });
        }

        // As BrokenFallbackBoundary, over a counter that holds a store subscription.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BrokenFallbackOverAStoreBoundary(int tick)
        {
            Hooks.UseFallback(_ => V.Fragment(new VNode[]
            {
                V.Component(StoreCounter, key: "counter"),
                V.Component(BrokenContent, key: "broken"),
            }));
            return V.Fragment(new VNode[]
            {
                V.Component(StoreCounter, key: "counter"),
                V.Component(RenderThrower, tick, key: "thrower"),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OuterBoundary()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return V.Component(Host, key: "host");
        }

        private static VNode Presence() => V.AnimatePresence(children: new VNode[] { V.Label(key: "a", text: "a") });

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode PresenceThenNeverBoundary(int tick)
        {
            Hooks.UseFallback(_ => V.Fragment(new VNode[] { V.Component(NeverRead, key: "wait") }));
            return V.Fragment(new VNode[] { Presence(), V.Component(RenderThrower, tick, key: "thrower") });
        }

        // Its parent's layout effect moves the parent on once more after the commit whose layout effect below the
        // boundary throws, so the parent's walk renders the boundary while the capture waits on it.
        [Component(Compiler = false)]
        private static VNode LayoutHost()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setHostTick = setTick;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick == 1) setTick.Invoke(2);
                return null;
            }), new object[] { tick });
            return V.Component(LayoutCaptureBoundary, tick, key: "boundary");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode LayoutCaptureBoundary(int tick)
        {
            Hooks.UseFallback(_ => V.Component(Counter, key: "counter"));
            return V.Fragment(new VNode[]
            {
                V.Component(Counter, key: "counter"),
                V.Component(LayoutThrower, tick, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode SeededCounter()
        {
            var (count, _) = Hooks.UseState(s_seed);
            return V.Label(name: "count", text: "count:" + count);
        }

        [Component(Compiler = false)]
        private static VNode LowerSeed()
        {
            s_seed = 0;
            return V.Label(text: "lower-seed");
        }

        [Component(Compiler = false)]
        private static VNode LayoutCleanupThrower()
        {
            Hooks.UseLayoutEffect(
                (Func<Action>)(() => () => throw new InvalidOperationException("swap cleanup throw")),
                Array.Empty<object>());
            return V.Label(text: "cleanup-thrower");
        }

        // As ErrorBoundaryFallbackRemountTests.SwapCatchBoundary, with a Portal row whose target is the boundary's own
        // container, which keeps the deletion of the shown rows from waiting for the pass's end, and a component whose
        // layout cleanup throws in that deletion where SwapCatchBoundary has a row whose ref cleanup throws: a ref
        // cleanup is taken as a capture even in a deletion that runs at once.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ImmediateSwapCatchBoundary()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setHostTick = setTick;
            Hooks.UseFallback(error => error.Message == "swap cleanup throw"
                ? V.Component(SeededCounter, key: "counter")
                : V.Fragment(new VNode[]
                {
                    V.Component(SeededCounter, key: "counter"),
                    V.Component(LowerSeed, key: "lower"),
                }));
            return V.Fragment(new VNode[]
            {
                V.Component(SeededCounter, key: "counter"),
                V.Component(LayoutCleanupThrower, key: "cleanup-thrower"),
                V.Portal(s_container, new VNode[] { V.Label(text: "portal") }),
                V.Component(RenderThrower, tick, key: "thrower"),
            });
        }

        #endregion

        private MountedTree MountHost(Func<int, VNode> content)
        {
            s_hostContent = content;
            var mounted = V.Mount(_root, V.Component(Host, key: "host"),
                new MountOptions { OnCaughtError = (_, _) => s_catches++ });
            mounted.DrainForTest();
            return mounted;
        }

        private static void TransitionTo(MountedTree mounted, int tick)
        {
            s_start.Invoke(() => s_setHostTick.Invoke(tick));
            // One flush renders only the isPending render; the transition's write takes a second, as SuspenseTransitionTests'
            // FlushTwice has it.
            mounted.FlushStateForTest();
            mounted.FlushStateForTest();
        }

        private static void SetCountTo(MountedTree mounted, int count)
        {
            s_setCount.Invoke(count);
            mounted.FlushStateForTest();
        }

        // GREEN_ON_BASE(characterization): the base-red lane measured the merge base running the shown component's cleanup at unmount after this catch; this keeps the remount's give-up from leaking it.
        [Test]
        public void Given_AFallbackRepeatingTheShownComponentAheadOfAReadThatSuspends_When_TheTransitionIsLeftSuspendedAndTheTreeUnmounts_Then_TheShownComponentsEffectCleanupRuns()
        {
            // Arrange
            var mounted = MountHost(tick => V.Component(CounterThenNeverBoundary, tick, key: "boundary"));
            TransitionTo(mounted, 1);

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(s_cleanups, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): the base-red lane measured the merge base releasing the shown component's subscription at unmount after this catch; this keeps the remount's give-up from leaking it.
        [Test]
        public void Given_AFallbackRepeatingTheShownComponentAheadOfAReadThatSuspends_When_TheTransitionIsLeftSuspendedAndTheTreeUnmounts_Then_TheShownComponentsStoreSubscriptionIsGone()
        {
            // Arrange
            var mounted = MountHost(tick => V.Component(CounterThenNeverBoundary, tick, key: "boundary"));
            TransitionTo(mounted, 1);

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(StoreSubscriberCount(s_store), Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): the base-red lane measured the merge base mounting the retried fallback's component afresh; this keeps the give-up's put-back from pairing it with the shown one.
        [Test]
        public void Given_AFallbackThatSuspendedInATransitionAheadOfRepeatingTheShownComponent_When_TheReadResolvesAndTheFallbackRendersAgain_Then_ItsComponentStartsFromItsInitialState()
        {
            // Arrange
            using var mounted = MountHost(tick => V.Component(ReadThenCounterBoundary, tick, key: "boundary"));
            SetCountTo(mounted, 5);
            TransitionTo(mounted, 1);

            // Act — the retry the resolve asks for is on the Transition lane, which a drain of the immediate tier
            // leaves queued
            s_source.TrySetResult(1);
            mounted.FlushStateForTest();
            mounted.FlushStateForTest();

            // Assert — a retry that never showed the fallback shows the counter it had, which reads count:5
            Assert.That(_root.Q<Label>("count")?.text, Is.EqualTo("count:0"));
        }

        [Test]
        public void Given_AFallbackWhoseContentThrowsUnderABoundaryOutsideThePass_When_TheBoundaryAboveTakesThatError_Then_OnlyItsFallbackIsShown()
        {
            // Arrange
            s_hostContent = tick => V.Component(BrokenFallbackBoundary, tick, key: "boundary");
            using var mounted = V.Mount(_root, V.Component(OuterBoundary, key: "outer"),
                new MountOptions { OnCaughtError = (_, _) => s_catches++ });
            mounted.DrainForTest();

            // Act
            s_setHostTick.Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("outer-fallback"));
        }

        [Test]
        public void Given_AFallbackWhoseContentThrowsUnderABoundaryOutsideThePass_When_TheBoundaryAboveTakesThatError_Then_ItReportsOneCatch()
        {
            // Arrange
            s_hostContent = tick => V.Component(BrokenFallbackBoundary, tick, key: "boundary");
            using var mounted = V.Mount(_root, V.Component(OuterBoundary, key: "outer"),
                new MountOptions { OnCaughtError = (_, _) => s_catches++ });
            mounted.DrainForTest();

            // Act
            s_setHostTick.Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(s_catches, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): the base takes the fallback's component down before it puts the shown one back.
        // Have BoundaryRemounts.GiveUp skip TakeFallbackDown and ComponentRegistry.PutBack decline a held key, and one subscriber is left.
        [Test]
        public void Given_AFallbackRepeatingTheShownComponentAheadOfContentThatThrows_When_ABoundaryOutsideThePassTakesThatError_Then_TheShownComponentsStoreSubscriptionIsGone()
        {
            // Arrange
            s_hostContent = tick => V.Component(BrokenFallbackOverAStoreBoundary, tick, key: "boundary");
            using var mounted = V.Mount(_root, V.Component(OuterBoundary, key: "outer"), CaughtErrors.Unlogged);
            mounted.DrainForTest();
            mounted.FlushEffectsForTest();

            // Act
            s_setHostTick.Invoke(1);
            mounted.DrainForTest();

            // Assert — a boundary that never showed its fallback reads -1
            Assert.That(Texts() == "outer-fallback" ? StoreSubscriberCount(s_store) : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_ABoundaryShowingAnAnimatePresence_When_ItsFallbackSuspendsInATransition_Then_ThePresenceKeepsItsState()
        {
            // Arrange
            using var mounted = MountHost(tick => V.Component(PresenceThenNeverBoundary, tick, key: "boundary"));
            var presences = mounted.Root.Reconciler.Context.PresenceStates;
            var shown = presences.Values.Single();

            // Act
            TransitionTo(mounted, 1);

            // Assert — a presence whose state was dropped reads as null
            Assert.That(presences.Values.SingleOrDefault(), Is.SameAs(shown));
        }

        [Test]
        public void Given_AFallbackRepeatingAStatefulChild_When_ALayoutEffectThrowsAndTheParentsWalkRendersTheBoundaryWithTheCapture_Then_TheFallbacksChildStartsFromItsInitialState()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(LayoutHost, key: "host"), CaughtErrors.Unlogged);
            SetCountTo(mounted, 5);

            // Act
            s_setHostTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — a boundary that did not catch shows the counter it had, which reads count:5
            Assert.That(_root.Q<Label>("count")?.text, Is.EqualTo("count:0"));
        }

        // GREEN_ON_BASE(characterization): the base-red lane measured the merge base mounting the second fallback's child afresh; this keeps that from regressing.
        [Test]
        public void Given_ASecondFallbackRepeatingAChildOfTheFirst_When_ALayoutCleanupThrowsWhileTheShownRowsAreDeletedAtOnce_Then_TheChildStartsFromItsInitialState()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ImmediateSwapCatchBoundary, key: "boundary"), CaughtErrors.Unlogged);

            // Act
            s_setHostTick.Invoke(1);
            mounted.DrainForTest();

            // Assert — the first fallback's counter mounted reading 5, before the seed went to 0
            Assert.That(_root.Q<Label>("count")?.text, Is.EqualTo("count:0"));
        }

        #region A catch in a later slice of a parked transition

        private const int PortalAt = 20;
        private static ComponentFiber s_sliceHost;
        private static int s_sliceReaderRenders;
        private static bool s_sliceFallbackReads;
        private static VisualElement s_portalTarget;

        [Component(Compiler = false)]
        private static VNode SliceSourceRead()
        {
            s_sliceReaderRenders++;
            var read = Hooks.Use(() => s_never.Task, "never");
            return V.Label(text: "read:" + read);
        }

        [Component(Compiler = false)]
        private static VNode SliceWithoutARead()
        {
            s_sliceReaderRenders++;
            return V.Label(text: "no-read");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SliceBoundary(int tick)
        {
            Hooks.UseFallback(_ => V.Fragment(new VNode[]
            {
                s_sliceFallbackReads ? V.Component(SliceSourceRead, key: "read") : V.Component(SliceWithoutARead, key: "read"),
                V.Component(StoreCounter, key: "counter"),
            }));
            return V.Fragment(new VNode[]
            {
                V.Component(StoreCounter, key: "counter"),
                V.Component(RenderThrower, tick, key: "thrower"),
            });
        }

        // Forty-one rows, each patched by the transition, with the boundary in a Portal at the twenty-first, laid out
        // as ParkedTransitionPassSuspendTests lays out its rows so that a slice parks.
        [Component(Compiler = false)]
        private static VNode SliceHost()
        {
            s_sliceHost = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setHostTick = setTick;
            s_start = start;
            var children = new VNode[41];
            for (var i = 0; i < children.Length; i++)
            {
                children[i] = i == PortalAt
                    ? V.Portal(s_portalTarget, new VNode[] { V.Component(SliceBoundary, tick, key: "boundary") })
                    : V.Label(text: "row-" + i + ":" + tick);
            }
            return V.Fragment(children: children);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Given_ABoundaryInAPortalALaterSliceReaches_When_ItCatchesAndTheTreeUnmountsAheadOfTheCommit_Then_TheShownComponentsStoreSubscriptionIsGone(bool fallbackSuspends)
        {
            // Arrange
            s_sliceFallbackReads = fallbackSuspends;
            s_portalTarget = new VisualElement { name = "portal-target" };
            var mounted = V.Mount(_root, V.Component(SliceHost, key: "host"), CaughtErrors.Unlogged);
            mounted.FlushEffectsForTest();
            s_start.Invoke(() => s_setHostTick.Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_sliceHost.FlushStateWithTinyBudgetForTest();
            for (var slices = 0; slices < 100 && s_sliceHost.HasPendingReconcileWorkForTest() && s_sliceReaderRenders == 0; slices++)
            {
                FiberWorkLoop.ContinueReconcile(s_sliceHost);
            }

            // Act
            mounted.Dispose();

            // Assert — slices that never reached the fallback's read report -1
            Assert.That(s_sliceReaderRenders > 0 ? StoreSubscriberCount(s_store) : -1, Is.EqualTo(0));
        }

        #endregion
    }
}
