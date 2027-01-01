#nullable enable
using System;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the order an error boundary reports what its children throw as its fallback takes their place, ref cleanups
    /// and layout effect cleanups alternating, as one <see cref="EventLog"/> string per case, each the sequence
    /// react-dom 19.2.3 produces for the same tree.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class SwapTakedownOrderEventLogTests
    {
        private readonly EventLogRenderer _renderer;

        public SwapTakedownOrderEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        private sealed class Scene
        {
            internal readonly VelvetTaskCompletionSource<int> Read = new();
            internal bool Armed;
            internal bool FallbackReads;
            internal bool UnderASuspense;
            internal bool ThrowsInAnEffect;

            internal void ThrowOnceArmed(string message)
            {
                if (Armed) throw new InvalidOperationException(message);
            }
        }

        private sealed record Named(Scene Scene, string Name);

        [Component]
        private static VNode ThrowsAsItsRefDetaches(Named props)
        {
            var attach = Hooks.UseCallback(
                (Func<object, Action>)(_ => () => props.Scene.ThrowOnceArmed("ref:" + props.Name)),
                Array.Empty<object>());
            return V.Div(refCallback: attach);
        }

        [Component]
        private static VNode ThrowsInItsLayoutCleanup(Named props)
        {
            Hooks.UseLayoutEffect(
                (Func<Action>)(() => () => props.Scene.ThrowOnceArmed("cleanup:" + props.Name)), Array.Empty<object>());
            return V.Div();
        }

        [Component]
        private static VNode? Fails(Scene scene)
        {
            var (fails, _) = EventLog.UseState("Fails", false);
            Hooks.UseLayoutEffect(() =>
            {
                if (fails && scene.ThrowsInAnEffect) throw new InvalidOperationException("layout");
                return (Action?)null;
            }, new object[] { fails });
            if (fails && !scene.ThrowsInAnEffect) throw new InvalidOperationException("render");
            return null;
        }

        [Component]
        private static VNode Fallback(Scene scene)
        {
            Hooks.Use(() => scene.FallbackReads ? scene.Read.Task : VelvetTask.FromResult(0), "read");
            return V.Div();
        }

        [Component(IsErrorBoundary = true, DisplayName = "Boundary")]
        private static VNode Boundary(Scene scene)
        {
            Hooks.UseFallback(_ => V.Component(Fallback, scene, key: "fallback"));
            return V.Fragment(
                V.Component(ThrowsAsItsRefDetaches, new Named(scene, "1"), key: "1"),
                V.Component(ThrowsInItsLayoutCleanup, new Named(scene, "2"), key: "2"),
                V.Component(ThrowsAsItsRefDetaches, new Named(scene, "3"), key: "3"),
                V.Component(ThrowsInItsLayoutCleanup, new Named(scene, "4"), key: "4"),
                V.Component(Fails, scene, key: "fails"));
        }

        [Component]
        private static VNode Host(Scene scene)
        {
            var boundary = V.Component(Boundary, scene, key: "boundary");
            return scene.UnderASuspense
                ? V.Suspense(fallback: V.Div(), children: new VNode[] { boundary })
                : boundary;
        }

        private string ReportsOf(Scene scene)
        {
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(Host, scene)), log.ReportingErrors());
            mounted.DrainForTest();
            log.Clear();
            scene.Armed = true;
            log.Setter<bool>("Fails").Invoke(true);
            mounted.DrainForTest();
            log.Add("|");
            scene.Read.TrySetResult(1);
            mounted.DrainForTest();
            scene.Armed = false;
            return log.ToString();
        }

        // GREEN_ON_BASE(characterization): the base reports what a deletion throws in this order as well.
        // Having CommitErrors.TakeHeld put the later of two captures of one place first reddens it.
        // Both renderers pass it.
        [Test]
        public void Given_ABoundaryOverChildrenThatThrowAsTheyAreRemoved_When_AChildsRenderThrows_Then_TheirErrorsAreReportedInTheOrderTheDeletionReachesThem()
        {
            // Arrange
            var scene = new Scene();

            // Act
            var reports = ReportsOf(scene);

            // Assert
            Assert.That(reports, Is.EqualTo(
                "caught:Boundary:render caught:Boundary:ref:1 caught:Boundary:cleanup:2 "
                + "caught:Boundary:ref:3 caught:Boundary:cleanup:4 |"));
        }

        // GREEN_ON_BASE(characterization): the base reports these in this order as well.
        // Having BoundaryRemounts.GiveUp and HiddenFiber.Undo put nothing back reddens it.
        // Both renderers pass it.
        [Test]
        public void Given_ABoundaryOverChildrenThatThrowAsTheyAreRemoved_When_ItsFallbackSuspendsWithNoSuspenseAbove_Then_TheRetryReportsTheirErrorsInTheSameOrder()
        {
            // Arrange
            var scene = new Scene { FallbackReads = true };

            // Act
            var reports = ReportsOf(scene);

            // Assert
            Assert.That(reports, Is.EqualTo(
                "| caught:Boundary:render caught:Boundary:ref:1 caught:Boundary:cleanup:2 "
                + "caught:Boundary:ref:3 caught:Boundary:cleanup:4"));
        }

        // The hide detaches the refs and runs the layout cleanups, so the retry has those errors to show the fallback for
        // and never renders the child that threw.
        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_ABoundaryUnderASuspenseOverChildrenThatThrowAsTheyAreHidden_When_AChildsRenderThrowsAndTheFallbackSuspends_Then_TheRevealReportsTheHidesErrors()
        {
            // Arrange
            var scene = new Scene { FallbackReads = true, UnderASuspense = true };

            // Act
            var reports = ReportsOf(scene);

            // Assert
            Assert.That(reports, Is.EqualTo(
                "| caught:Boundary:ref:1 caught:Boundary:cleanup:2 caught:Boundary:ref:3 caught:Boundary:cleanup:4"));
        }

        // GREEN_ON_BASE(characterization): the base reports these in this order as well.
        // Having BoundaryRemounts.GiveUp and HiddenFiber.Undo put nothing back reddens it.
        // Both renderers pass it.
        [Test]
        public void Given_ABoundaryUnderASuspenseOverChildrenThatThrowAsTheyAreHidden_When_ALayoutEffectThrowsAndTheFallbackSuspends_Then_TheRevealReportsThatErrorAheadOfTheHides()
        {
            // Arrange
            var scene = new Scene { FallbackReads = true, UnderASuspense = true, ThrowsInAnEffect = true };

            // Act
            var reports = ReportsOf(scene);

            // Assert
            Assert.That(reports, Is.EqualTo(
                "| caught:Boundary:layout caught:Boundary:ref:1 caught:Boundary:cleanup:2 "
                + "caught:Boundary:ref:3 caught:Boundary:cleanup:4"));
        }
    }
}
