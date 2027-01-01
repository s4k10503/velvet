using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Velvet.TestUtilities;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what a Suspense does when a transition's render suspends the primary it shows. The pass is given up
    /// whole: the primary stays on screen, the transition stays pending, and the update renders again when the
    /// resource it waits on settles. A boundary that shows no primary yet, and a render that is not a
    /// transition's, show the fallback.
    /// </summary>
    [TestFixture]
    internal sealed class SuspenseTransitionTests
    {
        [SetUp]
        public void SetUp()
        {
            s_sources = new List<VelvetTaskCompletionSource<int>>();
            s_setKey = default;
            s_setTick = default;
            s_setShown = default;
            s_start = default;
            s_hostFiber = null;
            s_otherSource = null;
            s_readerKeys.Clear();
        }

        private static string Texts(TestRenderer mounted) => mounted.Host.Root.DisplayedTexts("|");

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ARevealedPrimary_When_ATransitionSuspendsIt_Then_ThePrimaryStaysShown()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            mounted.Act();

            // Assert
            Assert.That(Texts(mounted), Is.EqualTo("value:0"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ARevealedPrimary_When_ATransitionSuspendsIt_Then_TheTransitionIsStillPending()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            mounted.Act();

            // Assert
            Assert.That(s_hostFiber.IsTransitionPending, Is.True);
        }

        // GREEN_ON_BASE(characterization): the merge base already logs no cleanup and no ref detach when a
        // transition suspends a revealed primary; this case keeps that from regressing.
        // The test renderer passes it too.
        [Test]
        public void Given_ARevealedPrimary_When_ATransitionSuspendsIt_Then_NoCleanupAndNoRefDetachIsLogged()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = TestRenderer.Create(log.Provide(V.Component(ProbedHostRender, key: "host")));
            mounted.Act();
            log.Clear();

            // Act
            mounted.Act(() => s_start.Invoke(() => s_setKey.Invoke(1)));

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(""));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ATransitionThatSuspendedARevealedPrimary_When_TheResourceResolves_Then_TheNewContentIsShown()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            mounted.Act();
            var whileSuspended = Texts(mounted);

            // Act
            s_sources[0].TrySetResult(7);
            mounted.Act();

            // Assert — the reading while suspended is folded in, since the content after the resolve reads the same either way
            Assert.That((whileSuspended, Texts(mounted)), Is.EqualTo(("value:0", "value:7")));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ATransitionThatSuspendedARevealedPrimary_When_AnotherTransitionSupersedesIt_Then_ThePrimaryStaysShown()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            mounted.Act();
            s_start.Invoke(() => s_setKey.Invoke(2));

            // Act
            mounted.Act();

            // Assert
            Assert.That(Texts(mounted), Is.EqualTo("value:0"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ATransitionThatSuspendedARevealedPrimary_When_AnotherTransitionSupersedesItAndTheFirstResolves_Then_ThePrimaryStaysShown()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            mounted.Act();
            s_start.Invoke(() => s_setKey.Invoke(2));
            mounted.Act();

            // Act
            s_sources[0].TrySetResult(7);
            mounted.Act();

            // Assert
            Assert.That(Texts(mounted), Is.EqualTo("value:0"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ATransitionThatSuspendedARevealedPrimary_When_TheResourceFaults_Then_TheErrorBoundaryShowsItsFallback()
        {
            // Arrange
            using var mounted = TestRenderer.Create(
                V.Component(ErrorBoundaryRender, key: "errors"),
                new MountOptions { OnCaughtError = (_, _) => { } });
            s_start.Invoke(() => s_setKey.Invoke(1));
            mounted.Act();
            var whileSuspended = Texts(mounted);

            // Act
            s_sources[0].TrySetException(new InvalidOperationException("boom"));
            mounted.Act();

            // Assert — the reading while suspended is folded in, since the fallback after the fault reads the same either way
            Assert.That((whileSuspended, Texts(mounted)), Is.EqualTo(("value:0", "errors-fallback")));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_APendingTransitionSuspendingARevealedPrimary_When_AnUrgentUpdateRendersAndTheResourceResolves_Then_TheUrgentUpdateAndTheTransitionBothShow()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(TickHostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            s_setTick.Invoke(1);
            mounted.Act();
            var whileSuspended = Texts(mounted);

            // Act
            s_sources[0].TrySetResult(7);
            mounted.Act();

            // Assert — the reading while suspended is folded in, since the content after the resolve reads the same either way
            Assert.That((whileSuspended, Texts(mounted)), Is.EqualTo(("tick:1|value:0", "tick:1|value:7")));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_AHostUnderAnOuterBoundary_When_ATransitionSuspendsItsRevealedPrimary_Then_NeitherFallbackIsShown()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(OuterBoundaryRender, key: "outer"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            mounted.Act();

            // Assert
            Assert.That(Texts(mounted), Is.EqualTo("value:0"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_AComponentBelowABoundary_When_ItsOwnTransitionSuspendsIt_Then_TheBoundaryKeepsItsPrimary()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(BoundaryAboveOwnTransitionRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            mounted.Act();

            // Assert
            Assert.That(Texts(mounted), Is.EqualTo("value:0"));
        }

        // GREEN_ON_BASE(characterization): the base reveals it ahead of the transition's tier. HeldUpdates.TransitionWaitsForAReadOf
        // answering true whenever a transition waits for any read reddens it.
        // The test renderer passes it too.
        [Test]
        public void Given_ATransitionGivenUpOnOneBoundarysRead_When_AnotherBoundarysReadResolves_Then_ThatBoundaryShowsItsContent()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(TwoBoundaryHostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            mounted.Act();
            var givenUp = s_hostFiber.IsTransitionPending;

            // Act
            s_otherSource.TrySetResult(5);
            mounted.Act();

            // Assert — a host whose transition was not given up reads as no content, which the expected label is not in
            var shown = givenUp ? Texts(mounted) : "not given up";
            Assert.That(shown, Does.Contain("other:5"));
        }

        // GREEN_ON_BASE(characterization): the base renders the host's body for the transition as well.
        // FiberRenderer.TakeSuspenseRetry and FiberWorkLoop.FlushFiber both taking the retry of another lane for the one
        // they render redden it.
        // The test renderer passes it too.
        [Test]
        public void Given_ATransitionGivenUpBesideABoundaryThatHasShownItsContentSince_When_TheTransitionsReadResolves_Then_ItsUpdateIsShown()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(TwoBoundaryHostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            mounted.Act();
            s_otherSource.TrySetResult(5);
            mounted.Act();

            // Act
            s_sources[0].TrySetResult(7);
            mounted.Act();

            // Assert
            Assert.That(Texts(mounted), Is.EqualTo("value:7|other:5"));
        }

        // GREEN_ON_BASE(characterization): the base already keeps the update; leaving the lanes of the given-up render out of HeldUpdates in FiberWorkLoop.RestoreLanes reddens it.
        // The test renderer passes it too.
        [Test]
        public void Given_ATransitionWhoseLaterSliceSuspendsARevealedPrimary_When_TheResourceResolves_Then_TheNewContentIsShown()
        {
            // Arrange
            s_slicedTarget = TestNode.Container();
            using var mounted = TestRenderer.Create(V.Component(SlicedHostRender, key: "host"));
            mounted.Act();
            mounted.Host.Passes.AsksPerSlice = 1;
            s_start.Invoke(() => s_setKey.Invoke(1));
            while (!s_hostFiber.HasPendingReconcileWorkForTest() && mounted.Step())
            {
            }
            var readInTheFirstSlice = s_sources.Count != 0;
            for (var slices = 0; slices < 100 && s_hostFiber.HasPendingReconcileWorkForTest() && s_sources.Count == 0; slices++)
            {
                mounted.Step();
            }
            var keptWhileSuspended = !readInTheFirstSlice && s_sources.Count == 1
                && s_slicedTarget.DisplayedTexts("|") == "value:0";

            s_readerKeys.Clear();

            // Act — the retry reads the key's resource again, and that read is settled too
            for (var settled = 0; settled < 3 && settled < s_sources.Count; settled++)
            {
                mounted.Act(() => s_sources[settled].TrySetResult(7));
            }

            // Assert — the retry renders the key the transition wrote, and never the one it replaced on the way. A pass
            // that did not suspend in a later slice with the primary kept, or that never shows the resolved content,
            // reads as a key no render can hold.
            var keys = keptWhileSuspended && s_slicedTarget.DisplayedTexts("|") == "value:7"
                ? string.Join(",", s_readerKeys.Distinct())
                : "-1";
            Assert.That(keys, Is.EqualTo("1"));
        }

        // GREEN_ON_BASE(characterization): the merge base already shows the fallback when an urgent update
        // suspends a revealed primary; what this pins is that only a transition's render declines.
        // The test renderer passes it too.
        [Test]
        public void Given_ARevealedPrimary_When_AnUrgentUpdateSuspendsIt_Then_TheFallbackIsShown()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(HostRender, key: "host"));
            s_setKey.Invoke(1);

            // Act
            mounted.Act();

            // Assert
            Assert.That(Texts(mounted), Is.EqualTo("loading"));
        }

        // GREEN_ON_BASE(characterization): the merge base already shows the fallback for a boundary a transition
        // mounts that suspends; what this pins is that only a revealed primary is kept.
        // The test renderer passes it too.
        [Test]
        public void Given_ANoBoundaryYet_When_ATransitionMountsOneThatSuspends_Then_TheFallbackIsShown()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(NewBoundaryHostRender, key: "host"));
            s_start.Invoke(() => s_setShown.Invoke(1));

            // Act
            mounted.Act();

            // Assert
            Assert.That(Texts(mounted), Is.EqualTo("host|loading"));
        }

        private static List<VelvetTaskCompletionSource<int>> s_sources;
        private static StateUpdater<int> s_setTick;
        private static StateUpdater<int> s_setKey;
        private static StateUpdater<int> s_setShown;
        private static TransitionStarter s_start;
        private static ComponentFiber s_hostFiber;

        [Component]
        private static VNode HostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var (key, setKey) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ReaderRender, key, key: "reader") }),
            });
        }

        private static VelvetTaskCompletionSource<int> s_otherSource;

        // The first boundary's reader is the one a transition suspends; the second's is pending from the mount.
        [Component]
        private static VNode TwoBoundaryHostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var (key, setKey) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ReaderRender, key, key: "reader") }),
                V.Suspense(
                    fallback: V.Label(text: "other-loading"),
                    children: new VNode[] { V.Component(OtherReaderRender, key: "other") }),
            });
        }

        [Component]
        private static VNode OtherReaderRender()
        {
            var value = Hooks.Use<int>(_ =>
            {
                s_otherSource ??= new VelvetTaskCompletionSource<int>();
                return s_otherSource.Task;
            }, "other");
            return V.Label(text: "other:" + value);
        }

        // The transition mounts rows ahead of a Portal holding the boundary, so the slices park among the rows and
        // the boundary is reached in a later one; the case reads whether it was.
        private const int SlicedRows = 30;
        private static TestNode s_slicedTarget;
        private static readonly List<int> s_readerKeys = new();

        [Component]
        private static VNode SlicedHostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var (_, start) = Hooks.UseTransition();
            var (key, setKey) = Hooks.UseState(0);
            s_setKey = setKey;
            s_start = start;
            var rows = key == 0 ? 0 : SlicedRows;
            var children = new VNode[rows + 1];
            for (var i = 0; i < rows; i++) children[i] = V.Label(text: "row-" + i, key: "row-" + i);
            children[rows] = new PortalNode
            {
                HostTarget = s_slicedTarget,
                Key = "boundary",
                Children = new VNode[]
                {
                    V.Suspense(
                        fallback: V.Label(text: "loading"),
                        children: new VNode[] { V.Component(ReaderRender, key, key: "reader") }),
                },
            };
            return V.Fragment(children: children);
        }

        [Component]
        private static VNode TickHostRender()
        {
            var (key, setKey) = Hooks.UseState(0);
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_setTick = setTick;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Label(text: "tick:" + tick),
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ReaderRender, key, key: "reader") }),
            });
        }

        [Component]
        private static VNode OuterBoundaryRender()
            => V.Suspense(
                fallback: V.Label(text: "outer-loading"),
                children: new VNode[] { V.Component(HostRender, key: "host") });

        [Component]
        private static VNode BoundaryAboveOwnTransitionRender()
            => V.Suspense(
                fallback: V.Label(text: "loading"),
                children: new VNode[] { V.Component(OwnTransitionReaderRender, key: "own") });

        [Component]
        private static VNode OwnTransitionReaderRender()
        {
            var (key, setKey) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_start = start;
            return V.Component(ReaderRender, key, key: "reader");
        }

        [Component]
        private static VNode NewBoundaryHostRender()
        {
            var (shown, setShown) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setShown = setShown;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Label(text: "host"),
                shown == 1
                    ? V.Suspense(
                        fallback: V.Label(text: "loading"),
                        children: new VNode[] { V.Component(ReaderRender, 1, key: "reader") })
                    : null,
            });
        }

        [Component(IsErrorBoundary = true)]
        private static VNode ErrorBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "errors-fallback"));
            return V.Component(HostRender, key: "host");
        }

        [Component]
        private static VNode ProbedHostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var (key, setKey) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ProbedReaderRender, key, key: "reader") }),
            });
        }

        [Component]
        private static VNode ProbedReaderRender(int key)
        {
            EventLog.UseInsertionAndLayoutEffects("P", new object[] { 0 });
            var probedRef = EventLog.UseRefCallback<TestNode>("P");
            var value = Hooks.Use<int>(_ =>
            {
                if (key == 0) return VelvetTask.FromResult(0);
                var source = new VelvetTaskCompletionSource<int>();
                s_sources.Add(source);
                return source.Task;
            }, key);
            var probed = V.Div(children: new VNode[] { V.Label(text: "value:" + value) });
            probed.HostRef = probedRef;
            return probed;
        }

        [Component]
        private static VNode ReaderRender(int key)
        {
            s_readerKeys.Add(key);
            var value = Hooks.Use<int>(_ =>
            {
                if (key == 0) return VelvetTask.FromResult(0);
                var source = new VelvetTaskCompletionSource<int>();
                s_sources.Add(source);
                return source.Task;
            }, key);
            return V.Label(text: "value:" + value);
        }
    }
}
