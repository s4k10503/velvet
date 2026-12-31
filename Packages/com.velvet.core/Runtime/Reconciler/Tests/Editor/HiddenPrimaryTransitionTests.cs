#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a <c>V.Suspense</c> renders its children again for the transition or the deferred value one of them holds
    /// as it is hidden, or asked for in the render that hid it, and shows them where that render suspends no longer.
    /// Each expectation is what React 19.2.3 gives for the same tree.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenPrimaryTransitionTests
    {
        private static readonly Dictionary<string, VelvetTaskCompletionSource<int>> s_reads = new();
        private static readonly List<string> s_renders = new();
        private static StateUpdater<string> s_setKey;
        private static StateUpdater<bool> s_setReads;
        private static TransitionStarter s_start;

        private VisualElement _root = null!;
        private MountedTree _starter = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_renders.Clear();
            s_reads.Clear();
            foreach (var key in new[] { "p", "q" }) s_reads[key] = new VelvetTaskCompletionSource<int>();
            // In a tree of its own, so its renders reach nothing of the Suspense.
            _starter = V.Mount(new VisualElement(), V.Component(Starter));
        }

        [TearDown]
        public void TearDown() => _starter.Dispose();

        [Component]
        private static VNode Starter()
        {
            (_, s_start) = Hooks.UseTransition();
            return V.Div();
        }

        private static void Read(string key)
            => Hooks.Use(() => s_reads.TryGetValue(key, out var read) ? read.Task : VelvetTask.FromResult(0), key);

        [Component(Compiler = false)]
        private static VNode ReadsItsState()
        {
            var (key, setKey) = Hooks.UseState("none");
            s_setKey = setKey;
            s_renders.Add(key);
            Read(key);
            return V.Label(text: key);
        }

        [Component(Compiler = false)]
        private static VNode ReadsADeferredValue()
        {
            var (key, setKey) = Hooks.UseState("p");
            var (reads, setReads) = Hooks.UseState(false);
            s_setKey = setKey;
            s_setReads = setReads;
            var deferred = Hooks.UseDeferredValue(key);
            s_renders.Add(key + "," + deferred);
            Read(reads ? deferred : "none");
            return V.Label(text: key + "," + deferred);
        }

        [Component(Compiler = false)]
        private static VNode ReadsFromAnInitialValue(string value)
        {
            var deferred = Hooks.UseDeferredValue(value, "p");
            s_renders.Add(deferred);
            Read(deferred);
            return V.Label(text: deferred);
        }

        [Component]
        private static VNode Holding(VNode child)
            => V.Suspense(fallback: V.Label(text: "loading"), children: new[] { child });

        private MountedTree MountHolding(VNode child)
        {
            var mounted = V.Mount(_root, V.Component(Holding, child));
            Drain(mounted);
            return mounted;
        }

        // Behind the transition the commit asks for, and behind what that one asks for in turn.
        private static void Drain(MountedTree mounted)
        {
            for (var i = 0; i < 3; i++)
            {
                mounted.DrainForTest();
                mounted.GetSchedulerForTest().DrainDelayedForTest();
            }
        }

        private static void HideWithATransitionHeld(MountedTree mounted, string key)
        {
            s_renders.Clear();
            s_setKey.Invoke("p");
            s_start.Invoke(() => s_setKey.Invoke(key));
            Drain(mounted);
        }

        [Test]
        public void Given_AComponentHoldingATransition_When_AnUpdateOfTheSameEventHidesIt_Then_TheTransitionShowsTheChildren()
        {
            // Arrange
            using var mounted = MountHolding(V.Component(ReadsItsState));

            // Act
            HideWithATransitionHeld(mounted, "ready");

            // Assert
            Assert.That(_root.DisplayedLabelTexts("|"), Is.EqualTo("ready"));
        }

        [Test]
        public void Given_AHiddenComponentWhoseTransitionSuspendedToo_When_TheUrgentReadSettles_Then_TheFallbackStaysForTheTransitions()
        {
            // Arrange
            using var mounted = MountHolding(V.Component(ReadsItsState));
            HideWithATransitionHeld(mounted, "q");

            // Act
            s_reads["p"].TrySetResult(1);
            Drain(mounted);

            // Assert
            Assert.That(_root.DisplayedLabelTexts("|"), Is.EqualTo("loading"));
        }

        [Test]
        public void Given_AHiddenComponentReadingADeferredValue_When_ItsInputStopsSuspending_Then_TheChildrenAreShown()
        {
            // Arrange
            using var mounted = MountHolding(V.Component(ReadsADeferredValue));
            s_setReads.Invoke(true);
            Drain(mounted);

            // Act
            s_setKey.Invoke("ready");
            Drain(mounted);

            // Assert
            Assert.That(_root.DisplayedLabelTexts("|"), Is.EqualTo("ready,ready"));
        }

        [Test]
        public void Given_AHiddenComponentReadingADeferredValue_When_ItsInputChanges_Then_OneRenderTakesTheInputAsDeferred()
        {
            // Arrange
            using var mounted = MountHolding(V.Component(ReadsADeferredValue));
            s_setReads.Invoke(true);
            Drain(mounted);
            s_renders.Clear();

            // Act
            s_setKey.Invoke("ready");
            Drain(mounted);

            // Assert
            Assert.That(string.Join(" ", s_renders), Is.EqualTo("ready,ready"));
        }

        [Test]
        public void Given_AMountSuspendingOnTheInitialValueOfADeferredOne_When_TheFallbackIsShown_Then_TheDeferredValueShowsTheChildren()
        {
            // Act
            using var mounted = MountHolding(V.Component(ReadsFromAnInitialValue, "ready"));

            // Assert
            Assert.That(_root.DisplayedLabelTexts("|"), Is.EqualTo("ready"));
        }

        [Test]
        public void Given_AMountWhoseDeferredValueSuspendsToo_When_TheInitialValuesReadSettles_Then_TheFallbackStaysForTheDeferredOnes()
        {
            // Arrange
            using var mounted = MountHolding(V.Component(ReadsFromAnInitialValue, "q"));

            // Act
            s_reads["p"].TrySetResult(1);
            Drain(mounted);

            // Assert
            Assert.That(_root.DisplayedLabelTexts("|"), Is.EqualTo("loading"));
        }
    }
}
