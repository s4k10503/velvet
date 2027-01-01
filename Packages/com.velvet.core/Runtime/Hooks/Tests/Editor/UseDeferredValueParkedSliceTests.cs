using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// What a transition that parks does with a deferred value of a component its later slices expand.
    /// </summary>
    [TestFixture]
    internal sealed class UseDeferredValueParkedSliceTests
    {
        private static string s_slicedObserved;
        private static StateUpdater<string> s_slicedSetQuery;
        private static StateUpdater<int> s_slicedSetTick;
        private static TransitionStarter s_slicedStart;
        private static ComponentFiber s_slicedFiber;

        [SetUp]
        public void SetUp()
        {
            s_slicedObserved = null;
            s_slicedSetQuery = default;
            s_slicedSetTick = default;
            s_slicedStart = default;
            s_slicedFiber = null;
        }

        // GREEN_ON_BASE(characterization): a deferred value shares the Transition lane on the base, so the slice commits it.
        [Test]
        public void Given_APendingValueUnderAParkedTransitionSlice_When_TheSliceResumes_Then_ItCommitsTheDeferredValue()
        {
            // Arrange — one urgent render leaves beta pending on the child; a transition render would commit it
            using var mounted = V.Mount(new VisualElement(), V.Component(SlicedParentRender, key: "sliced-parent"));
            var parent = s_slicedFiber;
            // Only the parent flushes: a whole-tree flush would render the child's deferred value too,
            // committing beta before the parked slice this case is about ever runs
            s_slicedSetQuery.Invoke("beta");
            FiberWorkLoop.FlushState(parent);
            var pending = s_slicedObserved;

            // Act — a second transition render parks on its first slice, so the child is reached only by the
            // resume rather than by the flush's own render
            s_slicedStart.Invoke(() => s_slicedSetTick.Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            parent.FlushStateWithTinyBudgetForTest();
            var parked = parent.HasPendingReconcileWorkForTest();
            parent.DrainTimeSlicedReconcileForTest();

            // Assert — the park travels with the assertion: without one the child is expanded by the flush's
            // own render, where the marker is set for a reason this case does not pin
            Assert.That(parked ? $"{pending}, then {s_slicedObserved}" : "not parked", Is.EqualTo("alpha, then beta"),
                "A resumed slice answers the deferred-commit question the same way the flush that parked it did");
        }

        // A cached child the transition brings no new props keeps its deferred value for a render of its own.
        [Component(Compiler = false)]
        private static VNode SlicedParentRender()
        {
            s_slicedFiber = FiberAmbientStack.Current;
            var (query, setQuery) = Hooks.UseState("alpha");
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_slicedSetQuery = setQuery;
            s_slicedSetTick = setTick;
            s_slicedStart = start;
            // A top-level Fragment of host nodes is unwrapped to the flat array, so the fiber's own reconcile
            // takes the time-sliceable fast path — GeneralPathReconciler.NeedsExpansion looks only at this
            // array, and the component is one level below its last entry, so a parked slice reaches it on
            // resume rather than in the pass that parked.
            var rows = new VNode[9];
            for (var i = 0; i < rows.Length - 1; i++)
            {
                rows[i] = V.Label(name: $"row{i}", text: $"{i}-{tick}");
            }
            rows[^1] = V.Div(name: "host-of-child",
                children: new VNode[] { V.Component(SlicedChildRender, query, key: "sliced-child") });
            return V.Fragment(children: rows);
        }

        [Component]
        private static VNode SlicedChildRender(string query)
        {
            s_slicedObserved = Hooks.UseDeferredValue(query);
            return V.Label(text: s_slicedObserved ?? string.Empty);
        }
    }
}
