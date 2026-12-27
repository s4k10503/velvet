using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that an error boundary mounts its fallback afresh, as React's boundary reconciles it against none of the
    /// children it replaces: an error a layout effect of the boundary's update throws, one the render of the
    /// boundary's own update throws, one a child of the boundary throws while a parent's walk expands it, and one a
    /// ref cleanup throws while the swap to the first fallback takes the shown rows down, which the boundary
    /// catches a second time and answers with a second fallback.
    /// <list type="bullet">
    /// <item>A component of the fallback with the type and key of one the boundary showed starts from its initial
    /// state, after any of those errors.</item>
    /// <item>A row the boundary showed lets go of its ref where the fallback has a row with the same key.</item>
    /// <item>Where a layout cleanup of a Suspense's hide throws inside the pass that hides, a fallback repeating the
    /// Suspense the boundary showed takes nothing that Suspense recorded: it keeps none of the children it never
    /// committed, whether the shown Suspense was hiding its children or showing them, and an AnimatePresence it
    /// repeats starts with state of its own.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class ErrorBoundaryFallbackRemountTests
    {
        private static StateUpdater<int> s_setCount;
        private static StateUpdater<int> s_setTick;
        private static StateUpdater<int> s_setParentTick;
        private static int s_rowDetaches;
        private static StateUpdater<int> s_setPage;
        private static Func<int, VNode> s_pagedContent;
        private static int s_catches;
        private static VelvetTaskCompletionSource<int> s_never;
        private static int s_seed;

        private static readonly Func<VisualElement, Action> s_rowRef = _ => () => s_rowDetaches++;

        private static readonly Func<VisualElement, Action> s_swapRefCleanupThrows =
            _ => () => throw new InvalidOperationException("swap ref throw");

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_setCount = default;
            s_setTick = default;
            s_setParentTick = default;
            s_rowDetaches = 0;
            s_setPage = default;
            s_pagedContent = null;
            s_catches = 0;
            s_never = new VelvetTaskCompletionSource<int>();
            s_seed = 5;
        }

        [Component(Compiler = false)]
        private static VNode Counter()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_setCount = setCount;
            return V.Label(name: "count", text: "count:" + count);
        }

        [Component(Compiler = false)]
        private static VNode LayoutThrower(int tick)
        {
            Hooks.UseLayoutEffect(
                (Func<Action>)(() => tick > 0 ? throw new InvalidOperationException("layout throw") : (Action)null),
                new object[] { tick });
            return V.Label(text: "layout-thrower");
        }

        [Component(Compiler = false)]
        private static VNode RenderThrower(int tick)
            => tick > 0 ? throw new InvalidOperationException("render throw") : V.Label(text: "render-thrower");

        // The fallback is the first child the boundary shows, at its position and with its key.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode CounterLayoutBoundary()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            Hooks.UseFallback(_ => V.Component(Counter, key: "counter"));
            return V.Fragment(new VNode[]
            {
                V.Component(Counter, key: "counter"),
                V.Component(LayoutThrower, tick, key: "thrower"),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode CounterRenderBoundary()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            Hooks.UseFallback(_ => V.Component(Counter, key: "counter"));
            return V.Fragment(new VNode[]
            {
                V.Component(Counter, key: "counter"),
                V.Component(RenderThrower, tick, key: "thrower"),
            });
        }

        // The tick arrives as a prop, so the throw is raised while the parent's walk expands the boundary, not by
        // the boundary's own render.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ParentWalkBoundary(int tick)
        {
            Hooks.UseFallback(_ => V.Component(Counter, key: "counter"));
            return V.Fragment(new VNode[]
            {
                V.Component(Counter, key: "counter"),
                V.Component(RenderThrower, tick, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode ParentOfParentWalkBoundary()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setParentTick = setTick;
            return V.Component(ParentWalkBoundary, tick, key: "boundary");
        }

        // Its initial state is whatever the seed stands at when it mounts, so a fresh mount and a patch of an
        // earlier mount read differently once the seed has moved.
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

        // The first fallback holds the seeded counter beside the component that lowers the seed, so it mounts
        // reading 5 and leaves the seed at 0; the second fallback, for the error the swap itself raised, repeats
        // the counter alone.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode SwapCatchBoundary()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            Hooks.UseFallback(error => error.Message == "swap ref throw"
                ? V.Component(SeededCounter, key: "counter")
                : V.Fragment(new VNode[]
                {
                    V.Component(SeededCounter, key: "counter"),
                    V.Component(LowerSeed, key: "lower"),
                }));
            return V.Fragment(new VNode[]
            {
                V.Component(SeededCounter, key: "counter"),
                V.Label(key: "row", name: "row", text: "row", refCallback: s_swapRefCleanupThrows),
                V.Component(RenderThrower, tick, key: "thrower"),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode RowLayoutBoundary()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            Hooks.UseFallback(_ => V.Label(key: "row", name: "row", text: "row", refCallback: s_rowRef));
            return V.Fragment(new VNode[]
            {
                V.Label(key: "row", name: "row", text: "row", refCallback: s_rowRef),
                V.Component(LayoutThrower, tick, key: "thrower"),
            });
        }

        private MountedTree MountWithCount(Func<VNode> boundary)
        {
            var mounted = V.Mount(_root, V.Component(boundary, key: "boundary"), CaughtErrors.Unlogged);
            s_setCount.Invoke(5);
            mounted.FlushStateForTest();
            return mounted;
        }

        [Test]
        public void Given_AFallbackRepeatingAStatefulChildOfTheBoundary_When_ALayoutEffectOfTheBoundarysUpdateThrows_Then_TheFallbacksChildStartsFromItsInitialState()
        {
            // Arrange
            using var mounted = MountWithCount(CounterLayoutBoundary);

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — a boundary that did not catch shows the child it had, which reads count:5
            Assert.That(_root.Q<Label>("count")?.text, Is.EqualTo("count:0"));
        }

        [Test]
        public void Given_AFallbackRepeatingAStatefulChildOfTheBoundary_When_TheRenderOfTheBoundarysOwnUpdateThrows_Then_TheFallbacksChildStartsFromItsInitialState()
        {
            // Arrange
            using var mounted = MountWithCount(CounterRenderBoundary);

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — a boundary that did not catch shows the child it had, which reads count:5
            Assert.That(_root.Q<Label>("count")?.text, Is.EqualTo("count:0"));
        }

        [Test]
        public void Given_AFallbackRepeatingAStatefulChildOfTheBoundary_When_TheParentRerendersAndTheChildThrowsDuringThatWalk_Then_TheFallbacksChildStartsFromItsInitialState()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ParentOfParentWalkBoundary, key: "parent"), CaughtErrors.Unlogged);
            s_setCount.Invoke(5);
            mounted.FlushStateForTest();

            // Act
            s_setParentTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — a boundary that did not catch shows the child it had, which reads count:5
            Assert.That(_root.Q<Label>("count")?.text, Is.EqualTo("count:0"));
        }

        // Throws ahead of the counter it shows, which its failed output therefore never reaches.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ThrowerAheadOfACounterBoundary(int tick)
        {
            Hooks.UseFallback(_ => V.Component(Counter, key: "counter"));
            return V.Fragment(new VNode[]
            {
                V.Component(RenderThrower, tick, key: "thrower"),
                V.Component(Counter, key: "counter"),
            });
        }

        [Component(Compiler = false)]
        private static VNode ReadsWhenTicked(int tick)
        {
            Hooks.Use(() => tick > 0 ? s_never.Task : VelvetTask.FromResult(0), tick);
            return V.Label(text: "reader");
        }

        [Component(Compiler = false)]
        private static VNode ParentOfThrowerAheadOfACounterBoundary(bool besideAReader)
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setParentTick = setTick;
            return V.Fragment(new VNode[]
            {
                V.Component(ThrowerAheadOfACounterBoundary, tick, key: "boundary"),
                besideAReader ? V.Component(ReadsWhenTicked, tick, key: "reader") : null,
            });
        }

        // GREEN_ON_BASE(characterization): the base takes every child the boundary shows out of the fallback's reach.
        // Leaving out the HideInto call of BoundaryRemounts.Open reddens it.
        [Test]
        public void Given_AFallbackRepeatingAChildBehindTheOneThatThrows_When_TheParentsWalkCatches_Then_TheFallbacksChildStartsFromItsInitialState()
        {
            // Arrange
            using var mounted = V.Mount(
                _root, V.Component(ParentOfThrowerAheadOfACounterBoundary, false, key: "parent"), CaughtErrors.Unlogged);
            s_setCount.Invoke(5);
            mounted.FlushStateForTest();

            // Act
            s_setParentTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — a boundary that did not catch shows the child it had, which reads count:5
            Assert.That(_root.Q<Label>("count")?.text, Is.EqualTo("count:0"));
        }

        // GREEN_ON_BASE(characterization): the base puts the shown children back as well.
        // Having BoundaryRemounts.GiveUp and ComponentRegistry.UnhideOnDiscard put nothing back reddens it.
        [Test]
        public void Given_AFallbackRepeatingAShownChild_When_ASiblingSuspendsTheWalkThatCaughtAndTheNextOneDoesNotThrow_Then_TheShownChildKeepsItsState()
        {
            // Arrange
            using var mounted = V.Mount(
                _root, V.Component(ParentOfThrowerAheadOfACounterBoundary, true, key: "parent"), CaughtErrors.Unlogged);
            s_setCount.Invoke(5);
            mounted.FlushStateForTest();
            s_setParentTick.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            s_setParentTick.Invoke(0);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(_root.Q<Label>("count")?.text, Is.EqualTo("count:5"));
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BoundaryWhoseFallbackThrows(int tick)
        {
            Hooks.UseFallback(_ => V.Component(RenderThrower, 1, key: "fallback"));
            return V.Fragment(new VNode[]
            {
                V.Label(text: "inner-row"),
                V.Component(RenderThrower, tick, key: "thrower"),
            });
        }

        [Component(Compiler = false)]
        private static VNode ParentOfABoundaryWhoseFallbackThrows()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setParentTick = setTick;
            return V.Component(BoundaryWhoseFallbackThrows, tick, key: "boundary");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BoundaryAboveTheUpdate()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer-fallback"));
            return V.Component(ParentOfABoundaryWhoseFallbackThrows, key: "parent");
        }

        // GREEN_ON_BASE(characterization): the base takes the rows down as well.
        // Leaving out the GiveUpBelow call of FiberErrorBoundary.UnmountShownRows reddens it.
        [Test]
        public void Given_ABoundaryAboveTheUpdatedComponent_When_TheFallbackOfOneBelowItThrows_Then_ItShowsItsFallbackAlone()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(BoundaryAboveTheUpdate, key: "outer"), CaughtErrors.Unlogged);

            // Act
            s_setParentTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(string.Join(" ", _root.Query<Label>().ToList().Select(label => label.text)), Is.EqualTo("outer-fallback"));
        }

        // GREEN_ON_BASE(characterization): the base already mounts the second fallback afresh when a ref cleanup throws during the first fallback's swap; this case keeps that from regressing.
        [Test]
        public void Given_ASecondFallbackRepeatingAStatefulChildOfTheFirstFallback_When_ARefCleanupThrowsDuringTheFirstFallbacksSwap_Then_TheChildStartsFromItsInitialState()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SwapCatchBoundary, key: "boundary"), CaughtErrors.Unlogged);
            mounted.FlushStateForTest();

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — a second fallback patched into the first keeps the counter the first mounted, which reads count:5
            Assert.That(_root.Q<Label>("count")?.text, Is.EqualTo("count:0"));
        }

        [Test]
        public void Given_AFallbackRepeatingARowOfTheBoundary_When_ALayoutEffectOfTheBoundarysUpdateThrows_Then_TheRowTheBoundaryShowedLetsGoOfItsRef()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RowLayoutBoundary, key: "boundary"), CaughtErrors.Unlogged);

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — a boundary that did not catch keeps the row it had, which lets go of nothing
            Assert.That(s_rowDetaches, Is.EqualTo(1));
        }

        #region A swap a Suspense's hide runs

        // Reads page 0 at once, and waits for good on any later page.
        [Component(Compiler = false)]
        private static VNode PagedRead(int page)
        {
            var read = Hooks.Use(() => page == 0 ? VelvetTask.FromResult(0) : s_never.Task, page);
            return V.Label(text: "read:" + read);
        }

        [Component(Compiler = false)]
        private static VNode HideCleanupThrower()
        {
            Hooks.UseLayoutEffect(
                (Func<Action>)(() => () => throw new InvalidOperationException("hide cleanup throw")),
                Array.Empty<object>());
            return V.Label(text: "hide-cleanup-thrower");
        }

        private static VNode[] WaitingChildren() => new VNode[]
        {
            V.Label(name: "waiting", text: "waiting"),
            V.Component(PagedRead, 1, key: "wait"),
        };

        // Its fallback repeats the Suspense it renders, at the same position, with children that wait for good.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode HidingSuspenseBoundary(int page)
        {
            Hooks.UseFallback(_ => V.Suspense(fallback: V.Div(name: "loading"), children: WaitingChildren()));
            return V.Suspense(fallback: V.Div(name: "loading"), children: new VNode[]
            {
                V.Component(HideCleanupThrower, key: "thrower"),
                V.Component(PagedRead, page, key: "read"),
            });
        }

        // Shows its Suspense's children; its fallback repeats that Suspense, at the same position, with children that
        // wait for good.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ShowingSuspenseBoundary()
        {
            Hooks.UseFallback(_ => V.Suspense(fallback: V.Div(name: "inner-loading"), children: WaitingChildren()));
            return V.Suspense(
                fallback: V.Div(name: "inner-loading"),
                children: new VNode[] { V.Component(HideCleanupThrower, key: "thrower") });
        }

        private static VNode Presence() => V.AnimatePresence(children: new VNode[] { V.Label(key: "a", text: "a") });

        // Its fallback repeats the Suspense it renders, at the same position, holding the same AnimatePresence.
        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode PresenceSuspenseBoundary(int page)
        {
            Hooks.UseFallback(_ => V.Suspense(fallback: V.Div(name: "loading"), children: new VNode[] { Presence() }));
            return V.Suspense(fallback: V.Div(name: "loading"), children: new VNode[]
            {
                Presence(),
                V.Component(HideCleanupThrower, key: "thrower"),
                V.Component(PagedRead, page, key: "read"),
            });
        }

        [Component(Compiler = false)]
        private static VNode PagedHost()
        {
            var (page, setPage) = Hooks.UseState(0);
            s_setPage = setPage;
            return s_pagedContent(page);
        }

        private MountedTree MountPaged(Func<int, VNode> content)
        {
            s_pagedContent = content;
            var mounted = V.Mount(_root, V.Component(PagedHost, key: "host"),
                new MountOptions { OnCaughtError = (_, _) => s_catches++ });
            mounted.DrainForTest();
            return mounted;
        }

        private static void TurnPage(MountedTree mounted, int page = 1)
        {
            s_setPage.Invoke(page);
            mounted.DrainForTest();
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackIsTheSuspenseItShowsWithChildrenThatWait_When_ALayoutCleanupOfThatSuspensesHideThrows_Then_NoneOfThoseChildrenIsKept()
        {
            // Arrange
            using var mounted = MountPaged(page => V.Component(HidingSuspenseBoundary, page, key: "boundary"));

            // Act
            TurnPage(mounted);

            // Assert — a boundary that did not catch once reads as a Label kept
            Assert.That(s_catches == 1 ? _root.Q<Label>("waiting") : new Label(), Is.Null);
        }

        // GREEN_ON_BASE(characterization): the base swaps the fallback in from the hide, and the reveal shows it waiting.
        // What this pins is that a fallback rendered with the reveal keeps none of them either.
        [Test]
        public void Given_ABoundaryShowingItsSuspensesChildrenWhoseFallbackIsThatSuspenseWithChildrenThatWait_When_ALayoutCleanupOfAnEnclosingSuspensesHideThrowsAndItReveals_Then_NoneOfThoseChildrenIsKept()
        {
            // Arrange
            using var mounted = MountPaged(page => V.Suspense(
                fallback: V.Label(text: "outer-loading"),
                children: new VNode[]
                {
                    V.Component(ShowingSuspenseBoundary, key: "boundary"),
                    V.Component(PagedRead, page, key: "read"),
                }));

            // Act — the boundary the hide covers renders its fallback with the reveal
            TurnPage(mounted);
            TurnPage(mounted, 0);

            // Assert — a boundary that did not catch once reads as a Label kept
            Assert.That(s_catches == 1 ? _root.Q<Label>("waiting") : new Label(), Is.Null);
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackRepeatsItsSuspenseAndPresence_When_ALayoutCleanupOfThatSuspensesHideThrows_Then_ThePresenceStartsWithStateOfItsOwn()
        {
            // Arrange
            using var mounted = MountPaged(page => V.Component(PresenceSuspenseBoundary, page, key: "boundary"));
            var presences = mounted.Root.Reconciler.Context.PresenceStates;
            var shown = presences.Values.Single();

            // Act
            TurnPage(mounted);

            // Assert — a boundary that did not catch, or a fallback that kept no presence, reads as the state shown
            Assert.That(presences.Values.SingleOrDefault() ?? shown, Is.Not.SameAs(shown));
        }

        #endregion
    }
}
