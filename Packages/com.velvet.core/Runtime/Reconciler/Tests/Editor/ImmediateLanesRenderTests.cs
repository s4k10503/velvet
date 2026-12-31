using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a component holding an update of the Urgent lane and one of the Normal lane renders once for both, as
    /// React renders its sync and default lanes together, and that what arrives during that render has the next one.
    /// </summary>
    [TestFixture]
    internal sealed class ImmediateLanesRenderTests
    {
        private static readonly List<string> s_renders = new();
        private static StateUpdater<int> s_setFirst;
        private static StateUpdater<int> s_setSecond;
        private static StateUpdater<int> s_setKey;
        private static TransitionStarter s_start;
        private static int s_snapshot;
        private static Action s_notify;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_snapshot = 0;
            s_notify = null;
        }

        [TearDown]
        public void TearDown() => s_renders.Clear();

        [Test]
        public void Given_AComponentThatStartsATransition_When_ItsStateIsSetInTheSameCallback_Then_OneRenderShowsTheFlagAndTheState()
        {
            // Arrange
            using var mounted = Mount(V.Component(TransitionOwnerRender));

            // Act
            s_start.Invoke(() => s_setSecond.Invoke(1));
            s_setFirst.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(" ", s_renders), Is.EqualTo("True,1,0"));
        }

        [Test]
        public void Given_AnExternalStoresReader_When_TheStoreAndItsStateChangeInOneCallback_Then_OneRenderShowsBoth()
        {
            // Arrange
            using var mounted = Mount(V.Component(StoreReaderRender));

            // Act
            s_snapshot = 1;
            s_notify();
            s_setFirst.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(" ", s_renders), Is.EqualTo("1,1"));
        }

        [Test]
        public void Given_AnUpdateWaitingForTheNextFrame_When_AClickUpdatesTheComponent_Then_OneRenderShowsBoth()
        {
            // Arrange
            using var mounted = Mount(V.Component(ClickedRender));
            s_setFirst.Invoke(1);

            // Act
            _root.Q<Button>().SimulateClick();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(" ", s_renders), Is.EqualTo("1,1"));
        }

        // GREEN_ON_BASE(characterization): the base renders the update apart from the retry.
        // Deciding on the first lane alone whether the render is only the retry's reddens this.
        [Test]
        public void Given_AComponentWithAnUpdateWaiting_When_AClickRetriesItsSuspense_Then_ItShowsTheUpdate()
        {
            // Arrange
            using var mounted = Mount(V.Component(BoundaryRender));
            s_setKey.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_setFirst.Invoke(1);

            // Act
            _root.Q<Button>().SimulateClick();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(_root.Q<Label>("own").text, Is.EqualTo("1"));
        }

        // GREEN_ON_BASE(characterization): the base queues the update for a render of its own too.
        // Emptying the queue and clearing IsDirty once the render has ended, rather than ahead of it, reddens this.
        [Test]
        public void Given_AComponentWithAnUpdateWaiting_When_ItsChildUpdatesItWhileThatRenders_Then_TheChildsUpdateIsShown()
        {
            // Arrange
            using var mounted = Mount(V.Component(AskedParentRender));

            // Act
            s_setFirst.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(_root.Q<Label>().text, Is.EqualTo("1,1"));
        }

        private MountedTree Mount(VNode node)
        {
            var mounted = V.Mount(_root, node);
            mounted.FlushEffectsForTest();
            s_renders.Clear();
            return mounted;
        }

        [Component(Compiler = false)]
        private static VNode TransitionOwnerRender()
        {
            var (first, setFirst) = Hooks.UseState(0);
            s_setFirst = setFirst;
            var (second, setSecond) = Hooks.UseState(0);
            s_setSecond = setSecond;
            var (pending, start) = Hooks.UseTransition();
            s_start = start;
            s_renders.Add($"{pending},{first},{second}");
            return V.Label();
        }

        [Component(Compiler = false)]
        private static VNode StoreReaderRender()
        {
            var (first, setFirst) = Hooks.UseState(0);
            s_setFirst = setFirst;
            var snapshot = Hooks.UseSyncExternalStore(Subscribe, ReadSnapshot);
            s_renders.Add($"{first},{snapshot}");
            return V.Label();
        }

        private static Action Subscribe(Action notify)
        {
            s_notify = notify;
            return () => { };
        }

        private static int ReadSnapshot() => s_snapshot;

        [Component(Compiler = false)]
        private static VNode ClickedRender()
        {
            var (first, setFirst) = Hooks.UseState(0);
            s_setFirst = setFirst;
            var (second, setSecond) = Hooks.UseState(0);
            s_renders.Add($"{first},{second}");
            return V.Button(onClick: () => setSecond.Invoke(1));
        }

        [Component(Compiler = false)]
        private static VNode AskedParentRender()
        {
            var (first, setFirst) = Hooks.UseState(0);
            s_setFirst = setFirst;
            var (second, setSecond) = Hooks.UseState(0);
            s_setSecond = setSecond;
            return V.Component(AskingChildRender, (First: first, Second: second));
        }

        [Component(Compiler = false)]
        private static VNode AskingChildRender((int First, int Second) shown)
        {
            if (shown is { First: 1, Second: 0 }) s_setSecond.Invoke(1);
            return V.Label(text: $"{shown.First},{shown.Second}");
        }

        [Component(Compiler = false)]
        private static VNode BoundaryRender()
        {
            var (first, setFirst) = Hooks.UseState(0);
            s_setFirst = setFirst;
            return V.Div(children: new VNode[]
            {
                V.Label(name: "own", text: first.ToString()),
                V.Button(onClick: () => s_setKey.Invoke(2)),
                V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[] { V.Component(ReaderRender, key: "r") }),
            });
        }

        [Component(Compiler = false)]
        private static VNode ReaderRender()
        {
            var (key, setKey) = Hooks.UseState(0);
            s_setKey = setKey;
            var value = Hooks.Use(
                () => key == 0 ? VelvetTask.FromResult(0) : new VelvetTaskCompletionSource<int>().Task, key);
            return V.Label(text: value.ToString());
        }
    }
}
