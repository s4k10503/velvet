using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what renders when a <c>V.Suspense</c> is retried for a read that resolved, or falls back for one that
    /// suspended: as React schedules that work on the Suspense itself, the component returning it and what that
    /// component renders outside the Suspense do not render for it, while an update of their own still renders them.
    /// </summary>
    [TestFixture]
    internal sealed class SuspenseRetryRenderTests
    {
        private static VelvetTaskCompletionSource<int> s_read;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_read = null;
        }

        [Component]
        private static VNode Outside()
        {
            EventLog.UseRender("C");
            return V.Label(text: "outside");
        }

        [Component]
        private static VNode Inside()
        {
            EventLog.UseRender("D");
            return V.Label(text: "inside");
        }

        [Component]
        private static VNode Reader()
        {
            EventLog.UseRender("R");
            var (key, _) = EventLog.UseState("Key", 0);
            var value = Hooks.Use(() => (s_read = new VelvetTaskCompletionSource<int>()).Task, key);
            return V.Label(text: "read:" + value);
        }

        [Component]
        private static VNode Boundary()
        {
            EventLog.UseRender("P");
            return V.Div(children: new VNode[]
            {
                V.Component(Outside, key: "c"),
                V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[] { V.Component(Reader, key: "r") }),
            });
        }

        [Component]
        private static VNode BoundaryOverASiblingOfTheReader()
            => V.Div(children: new VNode[]
            {
                V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[]
                {
                    V.Component(Inside, key: "d"),
                    V.Component(Reader, key: "r"),
                }),
            });

        [Component]
        private static VNode ReaderOf(Titled props)
        {
            var value = Hooks.Use(
                () => (s_read = new VelvetTaskCompletionSource<int>()).Task, props.Title);
            return V.Label(text: "read:" + value);
        }

        // One update both mounts a component in the shown primary and suspends the reader after it.
        [Component]
        private static VNode GrowingBoundary()
        {
            var (step, _) = EventLog.UseState("Step", 0);
            return V.Div(children: new VNode[]
            {
                V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[]
                {
                    step > 0 ? V.Component(Inside, key: "d") : null,
                    V.Component(ReaderOf, new Titled("step" + step), key: "r"),
                }),
            });
        }

        private sealed record Titled(string Title);

        // One update mounts a Suspense of its own in the shown primary and suspends the reader after it.
        [Component]
        private static VNode NestingBoundary()
        {
            var (step, _) = EventLog.UseState("Step", 0);
            return V.Div(children: new VNode[]
            {
                V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[]
                {
                    step > 0
                        ? V.Suspense(
                            key: "inner",
                            fallback: V.Label(text: "inner loading"),
                            children: new VNode[] { V.Component(Inside, key: "d") })
                        : null,
                    V.Component(ReaderOf, new Titled("step" + step), key: "r"),
                }),
            });
        }

        [Component]
        private static VNode StatefulBoundary(Titled props)
        {
            var (label, _) = EventLog.UseState("Label", "a");
            return V.Div(children: new VNode[]
            {
                V.Label(name: "own", text: props.Title + label),
                V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[] { V.Component(Reader, key: "r") }),
            });
        }

        [Component]
        private static VNode TitlingParent()
        {
            var (title, _) = EventLog.UseState("Title", "x");
            return V.Component(StatefulBoundary, new Titled(title), key: "boundary");
        }

        private static void Drain(MountedTree mounted)
        {
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        private static void Resolve(MountedTree mounted)
        {
            s_read.TrySetResult(5);
            Drain(mounted);
        }

        [Test]
        public void Given_AReadPendingUnderASuspenseBesideAnotherComponent_When_ItResolves_Then_OnlyTheReaderRenders()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(_root, log.Provide(V.Component(Boundary)));
            Drain(mounted);
            log.Clear();

            // Act
            Resolve(mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("render:R"));
        }

        [Test]
        public void Given_AShownReaderBesideAnotherComponent_When_ItsOwnUpdateSuspends_Then_NothingOutsideTheSuspenseRenders()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(_root, log.Provide(V.Component(Boundary)));
            Drain(mounted);
            Resolve(mounted);
            log.Clear();

            // Act
            log.Setter<int>("Key").Invoke(1);
            Drain(mounted);

            // Assert
            Assert.That(log.ToString().Split(' ').Distinct(), Is.EqualTo(new[] { "render:R" }));
        }

        // GREEN_ON_BASE(characterization): the base renders the whole boundary again, the sibling with it.
        // What this pins is that a sibling mounted by a primary that was never committed renders for the retry: drop
        // the OweRenderToWhatWasNeverShown call and the retry bails on it.
        [Test]
        public void Given_ASiblingRenderedAheadOfAReadInAPrimaryNeverShown_When_TheReadResolves_Then_TheSiblingRendersAgain()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(_root, log.Provide(V.Component(BoundaryOverASiblingOfTheReader)));
            Drain(mounted);
            log.Clear();

            // Act
            Resolve(mounted);

            // Assert
            Assert.That(log.ToString(), Does.Contain("render:D"));
        }

        // GREEN_ON_BASE(characterization): the base renders the whole boundary again, the new component with it.
        // What this pins is that a component mounted by an attempt in a hidden primary renders for the reveal.
        // Having GeneralPathReconciler.ExpandNewSideSuspense keep the attempt where it gives it up reddens it.
        [Test]
        public void Given_AComponentMountedByAnAttemptThatSuspendsAShownPrimary_When_TheReadResolves_Then_ItRendersAgain()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(_root, log.Provide(V.Component(GrowingBoundary)));
            Drain(mounted);
            Resolve(mounted);
            log.Setter<int>("Step").Invoke(1);
            Drain(mounted);
            log.Clear();

            // Act
            Resolve(mounted);

            // Assert
            Assert.That(log.ToString(), Does.Contain("render:D"));
        }

        // GREEN_ON_BASE(characterization): the base renders the whole boundary again, the new Suspense with it.
        // What this pins is that a component mounted under a Suspense of its own inside a hidden primary renders for
        // the reveal. Having GeneralPathReconciler.ExpandNewSideSuspense keep the attempt where it gives it up reddens
        // it.
        [Test]
        public void Given_AComponentMountedInANewSuspenseByAnAttemptThatSuspendsAShownPrimary_When_TheReadResolves_Then_ItRendersAgain()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(_root, log.Provide(V.Component(NestingBoundary)));
            Drain(mounted);
            Resolve(mounted);
            log.Setter<int>("Step").Invoke(1);
            Drain(mounted);
            log.Clear();

            // Act
            Resolve(mounted);

            // Assert
            Assert.That(log.ToString(), Does.Contain("render:D"));
        }

        // GREEN_ON_BASE(characterization): the base renders the boundary's body for every retry.
        // What this pins is that an update queued ahead of the retry still renders it.
        [Test]
        public void Given_AnUpdateOfTheBoundarysOwnQueuedAheadOfTheRetry_When_Drained_Then_TheBoundaryShowsTheUpdate()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(_root, log.Provide(V.Component(StatefulBoundary, new Titled("x"))));
            Drain(mounted);

            // Act
            log.Setter<string>("Label").Invoke("b");
            Resolve(mounted);

            // Assert
            Assert.That(_root.Q<Label>("own").text, Is.EqualTo("xb"));
        }

        // GREEN_ON_BASE(characterization): the base renders the boundary's body for every retry.
        // What this pins is that an update queued behind the retry still renders it.
        [Test]
        public void Given_AnUpdateOfTheBoundarysOwnQueuedBehindTheRetry_When_Drained_Then_TheBoundaryShowsTheUpdate()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(_root, log.Provide(V.Component(StatefulBoundary, new Titled("x"))));
            Drain(mounted);

            // Act
            s_read.TrySetResult(5);
            log.Setter<string>("Label").Invoke("b");
            Drain(mounted);

            // Assert
            Assert.That(_root.Q<Label>("own").text, Is.EqualTo("xb"));
        }

        // GREEN_ON_BASE(characterization): the base renders the boundary's body for every retry.
        // What this pins is that new props reaching a boundary that owes a retry still render it.
        [Test]
        public void Given_NewPropsFromAParentBehindTheRetry_When_Drained_Then_TheBoundaryShowsThem()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(_root, log.Provide(V.Component(TitlingParent)));
            Drain(mounted);

            // Act
            s_read.TrySetResult(5);
            log.Setter<string>("Title").Invoke("y");
            Drain(mounted);

            // Assert
            Assert.That(_root.Q<Label>("own").text, Is.EqualTo("ya"));
        }
    }
}
