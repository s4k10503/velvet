using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what the render a resolved <c>Hooks.Use</c> resource gives the component a Suspense hid for it
    /// settles on that component's lane queue.
    /// <list type="bullet">
    /// <item>An update queued on the component while it was hidden is satisfied by that render: the reveal
    /// commits it without rendering the component again, including after the component committed a transition's
    /// work earlier.</item>
    /// <item>A lane that render asks for again survives it, so a deferred value the render left pending still
    /// commits.</item>
    /// <item>A transition that updates the component while it is hidden commits with the fallback still shown, so its
    /// <c>isPending</c> clears ahead of the reveal.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class AsyncResourceCompletionSettleTests
    {
        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_secondSource = new VelvetTaskCompletionSource<string>();
            s_setTick = null;
            s_childRenderCount = 0;
            s_startTransition = default;
            s_resourceKey = "first";
            s_keyedTask = VelvetTask.FromResult("a");
        }

        // GREEN_ON_BASE(characterization): the base's one render of the child satisfies the update too.
        // FiberRenderer.SettleSubsumedFiber keeping every lane that is queued reddens it.
        [Test]
        public void Given_AHiddenMemoizedChildWithAnUpdateQueued_When_ItsResourceResolvesAndTheRevealFlushes_Then_ItRendersOnceAndShowsTheUpdate()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(KeyedHostRender, key: "host"));
            Hide(mounted);
            var rendersBefore = s_childRenderCount;

            // Act
            s_setTick(2);
            s_secondSource.TrySetResult("b");
            mounted.FlushStateForTest();

            // Assert — the renders are read with the label: a second one shows the same text
            Assert.That($"{_root.Q<Label>(name: "content")?.text} after {s_childRenderCount - rendersBefore}",
                Is.EqualTo("b-2 after 1"));
        }

        // GREEN_ON_BASE(characterization): the base keeps the lane the render asks for too.
        // FiberRenderer.SettleSubsumedFiber dropping LanesRequestedSinceReset reddens it.
        [Test]
        public void Given_AHiddenMemoizedChildDeferringAnUpdate_When_ItsResourceResolvesAndTheLanesDrain_Then_TheDeferredValueCommits()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(DeferringHostRender, key: "host"));
            Hide(mounted);

            // Act
            s_setTick(2);
            s_secondSource.TrySetResult("b");
            mounted.FlushStateForTest();
            mounted.FlushStateForTest();

            // Assert
            Assert.That(_root.Q<Label>(name: "content")?.text, Is.EqualTo("b-2-2"),
                "The Transition lane the resolve's render queues for the deferred value survives that render's settle");
        }

        // GREEN_ON_BASE(characterization): the base clears the flag with the fallback shown too.
        // ComponentFiber.OpenSubsumedRenderWindow and SettleTransitionPending both keeping the enrolments redden it.
        [Test]
        public void Given_AHiddenChild_When_ATransitionUpdatesItWhileItsReadWaits_Then_IsPendingClearsWithTheFallbackShown()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(KeyedHostRender, key: "host"));
            Hide(mounted);
            s_shownPending.Clear();

            // Act
            s_startTransition.Invoke(() => s_setTick(2));
            mounted.FlushStateForTest();
            mounted.FlushStateForTest();

            // Assert
            Assert.That(string.Join(" ", s_shownPending), Is.EqualTo("pending idle"));
        }

        [Test]
        public void Given_AMemoizedChildThatOnceHeldTransitionWork_When_ItSuspendsWithAnUpdateQueuedAndItsResourceResolves_Then_ItRendersOnce()
        {
            // Arrange — a committed transition leaves the child's enrolment list empty rather than absent
            using var mounted = V.Mount(_root, V.Component(KeyedHostRender, key: "host"));
            s_startTransition.Invoke(() => s_setTick(1));
            mounted.FlushStateForTest();
            s_resourceKey = "second";
            s_keyedTask = s_secondSource.Task;
            s_setTick(2);
            mounted.FlushStateForTest();
            mounted.FlushStateForTest();
            var rendersBefore = s_childRenderCount;

            // Act
            s_secondSource.TrySetResult("b");
            mounted.FlushStateForTest();

            // Assert
            Assert.That(
                (_root.Q<Label>(name: "content")?.text, s_childRenderCount - rendersBefore),
                Is.EqualTo(("b-2", 1)),
                "Transition work the child already committed does not keep the resolve's render from settling it");
        }

        // Has the child ask for a read that waits, beside an update of its own.
        private static void Hide(MountedTree mounted)
        {
            s_resourceKey = "second";
            s_keyedTask = s_secondSource.Task;
            s_setTick(1);
            mounted.FlushStateForTest();
            mounted.FlushStateForTest();
        }

        #region Components

        private static VelvetTaskCompletionSource<string> s_secondSource;
        private static Action<int> s_setTick;
        private static int s_childRenderCount;
        private static TransitionStarter s_startTransition;
        private static readonly List<string> s_shownPending = new();
        private static string s_resourceKey;
        private static VelvetTask<string> s_keyedTask;

        [Component(Memoize = true)]
        private static VNode DeferringChildRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            var deferredTick = Hooks.UseDeferredValue(tick);
            var value = Hooks.Use<string>(ReadKeyed, s_resourceKey);
            return V.Label(name: "content", text: $"{value}-{tick}-{deferredTick}");
        }

        [Component]
        private static VNode DeferringHostRender()
            => V.Suspense(
                fallback: V.Label(text: "loading"),
                children: new VNode[] { V.Component(DeferringChildRender, key: "child") });

        // Declares the transition outside the Suspense, so rendering it re-walks nothing of the child.
        [Component]
        private static VNode PendingIndicatorRender()
        {
            var (isPending, startTransition) = Hooks.UseTransition();
            s_startTransition = startTransition;
            Hooks.UseLayoutEffect(() =>
            {
                s_shownPending.Add(isPending ? "pending" : "idle");
                return (Action)null;
            }, new object[] { isPending });
            return V.Label(text: isPending ? "pending" : "idle");
        }

        private static VelvetTask<string> ReadKeyed(CancellationToken _) => s_keyedTask;

        // Memoized and props-less, so the reveal re-renders the child only where it is still dirty: a plain
        // component is re-rendered by its parent whatever its lanes hold.
        [Component(Memoize = true)]
        private static VNode KeyedChildRender()
        {
            s_childRenderCount++;
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            var value = Hooks.Use<string>(ReadKeyed, s_resourceKey);
            return V.Label(name: "content", text: $"{value}-{tick}");
        }

        [Component]
        private static VNode KeyedHostRender()
            => V.Div(children: new VNode[]
            {
                V.Component(PendingIndicatorRender, key: "indicator"),
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(KeyedChildRender, key: "child") }),
            });

        #endregion
    }
}
