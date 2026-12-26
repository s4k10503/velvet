using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what a render given up for a read keeps of the hooks: the update waits on its own lane, a render of another
    /// lane leaves it out, and what an earlier render committed stays committed.
    /// </summary>
    [TestFixture]
    internal sealed class HeldUpdateLaneTests
    {
        private static VelvetTaskCompletionSource<int> s_source;
        private static StateUpdater<int> s_setKey;
        private static StateUpdater<int> s_setOther;
        private static StateUpdater<int> s_setThird;
        private static TransitionStarter s_start;
        private static TransitionStarter s_throwingStart;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_source = new VelvetTaskCompletionSource<int>();
        }

        [Test]
        public void Given_AnUpdateWaitingForItsRead_When_ATransitionWritesAnotherState_Then_TheTransitionCommitsWithoutIt()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = MountTwoStates();
            s_setKey.Invoke(1);
            Drain(mounted);

            // Act
            s_start.Invoke(() => s_setOther.Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            DrainTransition(mounted);

            // Assert
            Assert.That(Texts(), Is.EqualTo("k0 o1"));
        }

        // GREEN_ON_BASE(characterization): the base ends with both updates shown as well.
        [Test]
        public void Given_ATransitionThatCommittedPastAWaitingUpdate_When_TheReadSettles_Then_BothShow()
        {
            // Arrange
            LogAssert.ignoreFailingMessages = true;
            using var mounted = MountTwoStates();
            s_setKey.Invoke(1);
            Drain(mounted);
            s_start.Invoke(() => s_setOther.Invoke(1));
            Drain(mounted);

            // Act
            s_source.TrySetResult(1);
            Drain(mounted);

            // Assert
            Assert.That(Texts(), Is.EqualTo("k1 o1"));
        }

        [Test]
        public void Given_ATransitionWhoseCallbackThrew_When_ASiblingsReadHoldsIt_Then_TheErrorShowsWithTheSiblingsRead()
        {
            // Arrange
            LogAssert.ignoreFailingMessages = true;
            using var mounted = V.Mount(_root, V.Component(ThrowingPairRender, key: "pair"));
            mounted.FlushEffectsForTest();
            s_throwingStart.Invoke(() =>
            {
                s_setKey.Invoke(1);
                throw new InvalidOperationException("boom");
            });
            Drain(mounted);
            var waiting = Texts();

            // Act
            s_source.TrySetResult(1);
            Drain(mounted);

            // Assert
            Assert.That($"{waiting} then {Texts()}", Is.EqualTo("pending True|k0 then caught boom|k1"));
        }

        // GREEN_ON_BASE(characterization): the base keeps the committed state across the suspended transition as well.
        [Test]
        public void Given_AStateDeclaredBehindTheRead_When_ATransitionOfTheReadsKeyIsGivenUp_Then_TheStateKeepsWhatItCommitted()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RevealedRender, key: "revealed"));
            mounted.FlushEffectsForTest();
            s_start.Invoke(() => s_setOther.Invoke(1));
            Drain(mounted);

            // Act
            s_start.Invoke(() => s_setKey.Invoke(1));
            Drain(mounted);
            s_setThird.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("k0 b1 c1"));
        }

        private MountedTree MountTwoStates()
        {
            var mounted = V.Mount(_root, V.Component(TwoStatesRender, key: "two"));
            mounted.FlushEffectsForTest();
            return mounted;
        }

        private static void Drain(MountedTree mounted)
        {
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            DrainTransition(mounted);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        // A slice that runs out of its budget parks, and the rest of the pass follows it.
        private static void DrainTransition(MountedTree mounted)
        {
            mounted.GetSchedulerForTest().DrainDelayedForTest();
            FiberWorkLoop.CompleteParkedPass(mounted.Root.Reconciler.Context);
        }

        private string Texts()
            => string.Join("|", _root.Query<Label>().ToList().ConvertAll(static label => label.text));

        private static int Read(int key)
            => Hooks.Use<int>(_ => key == 0 ? VelvetTask.FromResult(0) : s_source.Task, key);

        [Component(Compiler = false)]
        private static VNode TwoStatesRender()
        {
            var (key, setKey) = Hooks.UseState(0);
            var (other, setOther) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            (s_setKey, s_setOther, s_start) = (setKey, setOther, start);
            Read(key);
            return V.Label(text: $"k{key} o{other}");
        }

        [Component(Compiler = false)]
        private static VNode ThrowingPairRender()
            => V.Fragment(
                V.ErrorBoundary(static error => V.Label(text: $"caught {error.Message}"),
                    new VNode[] { V.Component(StarterRender, key: "starter") }),
                V.Component(KeyedRender, key: "keyed"));

        [Component(Compiler = false)]
        private static VNode StarterRender()
        {
            var (pending, start) = Hooks.UseTransition();
            s_throwingStart = start;
            return V.Label(text: $"pending {pending}");
        }

        [Component(Compiler = false)]
        private static VNode KeyedRender()
        {
            var (key, setKey) = Hooks.UseState(0);
            s_setKey = setKey;
            Read(key);
            return V.Label(text: $"k{key}");
        }

        [Component(Compiler = false)]
        private static VNode RevealedRender()
        {
            var (_, start) = Hooks.UseTransition();
            s_start = start;
            return V.Suspense(fallback: V.Label(text: "loading"),
                children: new VNode[] { V.Component(BehindTheReadRender, key: "behind") });
        }

        [Component(Compiler = false)]
        private static VNode BehindTheReadRender()
        {
            var (key, setKey) = Hooks.UseState(0);
            Read(key);
            var (behind, setBehind) = Hooks.UseState(0);
            var (third, setThird) = Hooks.UseState(0);
            (s_setKey, s_setOther, s_setThird) = (setKey, setBehind, setThird);
            return V.Label(text: $"k{key} b{behind} c{third}");
        }
    }
}
