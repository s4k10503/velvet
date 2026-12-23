using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a parked time-sliced pass is carried through to its end. An error a boundary catches from a removed
    /// ref's cleanup in a resume does not stop the rows the pass has yet to patch, a reading an aborted reconcile
    /// left does not discard the component's later renders, and a memoized component's parked pass is completed by
    /// its parent's walk.
    /// </summary>
    [TestFixture]
    internal sealed class ParkedPassCompletionTests
    {
        private const int GrownRows = 20;

        private static readonly Func<VisualElement, Action> s_refWithThrowingCleanup =
            static _ => () => throw new InvalidOperationException("ref cleanup refused");

        private static ComponentFiber s_hostFiber;
        private static ComponentFiber s_childFiber;
        private static StateUpdater<int> s_setTick;
        private static StateUpdater<bool> s_setArmed;
        private static bool s_refHeld;
        private static bool s_abortOnCreate;
        private static string s_title;
        private static int s_rowCount;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            (s_hostFiber, s_childFiber, s_setTick, s_setArmed) = (null, null, default, default);
            (s_refHeld, s_abortOnCreate, s_title, s_rowCount) = (true, false, "before", 2);
        }

        [Test]
        public void Given_AParkedPassWhoseResumeRemovesABoundarysThrowingRef_When_ItCompletes_Then_TheRowAfterTheBoundaryIsPatched()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RowsAroundABoundary, key: "host"), CaughtErrors.Unlogged);
            var parked = ParkTheRetitlingPass();
            // The rest of the pass in one slice, so the catch and the rows after it share it.
            s_hostFiber.PendingReconcileBudgetMs = 60_000;

            // Act
            s_hostFiber.DrainTimeSlicedReconcileForTest();

            // Assert — null where the pass never parked.
            Assert.That(parked ? _root.Q<Label>("tail").text : null, Is.EqualTo("after"));
        }

        // GREEN_ON_BASE(characterization): the base shows the fallback by a swap inside the resume, and this ends with
        // it shown too.
        [Test]
        public void Given_AParkedPassWhoseResumeRemovesABoundarysThrowingRef_When_ItCompletes_Then_TheBoundaryShowsItsFallback()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RowsAroundABoundary, key: "host"), CaughtErrors.Unlogged);
            var parked = ParkTheRetitlingPass();
            // The rest of the pass in one slice, so the catch and the rows after it share it.
            s_hostFiber.PendingReconcileBudgetMs = 60_000;

            // Act
            s_hostFiber.DrainTimeSlicedReconcileForTest();

            // Assert — null where the pass never parked.
            Assert.That(parked ? _root.Q<Label>("fallback")?.name : null, Is.EqualTo("fallback"));
        }

        // The abort is raised by hand, from an element's creation callback: it stands in for a boundary catching on the
        // aborting path in the component's own reconcile.
        [Test]
        public void Given_AComponentWhoseOwnReconcileWasAborted_When_ItsParentRendersItAgain_Then_ItsNewOutputIsShown()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AbortedChildHost, key: "host"));
            s_abortOnCreate = true;
            s_setArmed.Invoke(true);
            mounted.FlushStateForTest();
            var aborted = !s_abortOnCreate;

            // Act
            s_title = "after";
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — null where nothing raised the abort.
            Assert.That(aborted ? _root.Q<Label>("title").text : null, Is.EqualTo("after"));
        }

        [Test]
        public void Given_AMemoizedComponentWithAParkedPass_When_ItsParentRendersItWithEqualProps_Then_TheParentsPassCompletesIt()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(MemoizedRowsHost, key: "host"));
            s_rowCount = GrownRows;
            s_childFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            s_childFiber.FlushStateWithTinyBudgetForTest();
            var parked = s_childFiber.HasPendingReconcileWorkForTest();

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — null where the pass never parked.
            Assert.That(parked ? s_childFiber.HasPendingReconcileWorkForTest() : (bool?)null, Is.False);
        }

        [Test]
        public void Given_AMemoizedComponentWithAParkedPassUnderAShowingSuspense_When_ItsParentRendersItWithEqualProps_Then_TheParentsPassCompletesIt()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SuspendedRowsHost, key: "host"));
            s_rowCount = GrownRows;
            s_childFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            s_childFiber.FlushStateWithTinyBudgetForTest();
            var parked = s_childFiber.HasPendingReconcileWorkForTest();

            // Act
            s_setTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — null where the pass never parked.
            Assert.That(parked ? s_childFiber.HasPendingReconcileWorkForTest() : (bool?)null, Is.False);
        }

        // Keyed host leaves, so a render on the Transition lane under the tiny budget parks ahead of the box, whose
        // boundary's label that render takes the ref away from.
        private bool ParkTheRetitlingPass()
        {
            (s_refHeld, s_title) = (false, "after");
            s_hostFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            s_hostFiber.FlushStateWithTinyBudgetForTest();
            return s_hostFiber.HasPendingReconcileWorkForTest() && _root.Q<Label>("tail").text == "before";
        }

        [Component(Compiler = false)]
        private static VNode RowsAroundABoundary()
        {
            s_hostFiber = FiberAmbientStack.Current;
            return V.Fragment(children: new VNode[]
            {
                V.Label(name: "p0", key: "p0"),
                V.Label(name: "p1", key: "p1"),
                V.Div(name: "box", key: "box", children: new VNode[]
                {
                    V.Component(RefBoundary, s_refHeld, key: "boundary"),
                }),
                V.Label(name: "tail", key: "tail", text: s_title),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode RefBoundary(bool holdRef)
        {
            Hooks.UseFallback(_ => V.Label(name: "fallback", text: "fallback"));
            return V.Label(name: "held", refCallback: holdRef ? s_refWithThrowingCleanup : null);
        }

        [Component(Compiler = false)]
        private static VNode AbortedChildHost()
        {
            var (_, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(children: new VNode[] { V.Component(AbortedChild, s_title, key: "child") });
        }

        [Component(Compiler = false)]
        private static VNode AbortedChild(string title)
        {
            var fiber = FiberAmbientStack.Current;
            var (armed, setArmed) = Hooks.UseState(false);
            s_setArmed = setArmed;
            return V.Fragment(children: new VNode[]
            {
                V.Label(name: "title", key: "title", text: title),
                armed
                    ? V.ScrollView(key: "abort", onCreated: _ =>
                    {
                        if (!s_abortOnCreate) return;
                        s_abortOnCreate = false;
                        fiber.Reconciler.Context.IsAborted = true;
                    })
                    : null,
            });
        }

        [Component(Compiler = false)]
        private static VNode MemoizedRowsHost()
        {
            var (_, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(name: "box", children: new VNode[] { V.Component(MemoizedRows, 0, key: "rows") });
        }

        [Component(Compiler = false)]
        private static VNode SuspendedRowsHost()
        {
            var (_, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[]
            {
                V.Component(MemoizedRows, 0, key: "rows"),
            });
        }

        [Component(Memoize = true, Compiler = false)]
        private static VNode MemoizedRows(int unchanging)
        {
            s_childFiber = FiberAmbientStack.Current;
            return V.Fragment(children: Enumerable.Range(0, s_rowCount)
                .Select(i => (VNode)V.Label(name: "row" + i, key: "row" + i)).ToArray());
        }
    }
}
