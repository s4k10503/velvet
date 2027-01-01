#nullable enable
using System;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what a <c>V.Suspense</c> showing its children commits where a render of them suspends, as one
    /// <see cref="EventLog"/> string per case, each the sequence react-reconciler 19.2 produces for the same tree: the
    /// hide commits nothing that render made, and the reveal commits it. The fallback's probes register no passive
    /// effect, for the reason <see cref="DeletionCommitOrderEventLogTests"/> gives.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class SuspenseGivenUpPrimaryOrderEventLogTests
    {
        private readonly EventLogRenderer _renderer;

        public SuspenseGivenUpPrimaryOrderEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        private enum Shape
        {
            MixedRows,
            BoundaryWhoseFallbackReads,
            BoundaryWhoseFallbackReadsAfterAnEffectThrew,
            BoundaryAheadOfAReader,
            RowsInsideAndBesideElements,
        }

        private sealed class Gate
        {
            internal VelvetTaskCompletionSource<int> Source = new();
        }

        private sealed record HostProps(Gate Gate, Shape Shape);

        private sealed record ReaderProps(Gate Gate, bool Reads);

        private sealed record BoundaryProps(HostProps Host, int Step);

        private sealed record Named(string Name, int Value);

        [Component]
        private static VNode Row(Named props)
        {
            EventLog.UseEffects(props.Name, new object[] { props.Value });
            return V.Div(refCallback: EventLog.UseRefCallback<object>(props.Name));
        }

        [Component]
        private static VNode Fallback(string name)
        {
            EventLog.UseInsertionAndLayoutEffects(name, Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>(name));
        }

        [Component]
        private static VNode? Reader(ReaderProps props)
        {
            Hooks.Use(() => props.Reads ? props.Gate.Source.Task : VelvetTask.FromResult(0), props.Reads);
            return null;
        }

        [Component]
        private static VNode? ReaderOnItsOwnUpdate(Gate gate)
        {
            var (reads, _) = EventLog.UseState("Reads", false);
            Hooks.Use(() => reads ? gate.Source.Task : VelvetTask.FromResult(0), reads);
            return null;
        }

        [Component]
        private static VNode? Throws(bool throws)
        {
            if (throws) throw new InvalidOperationException("render");
            return null;
        }

        [Component]
        private static VNode? ThrowsInALayoutEffect(int step)
        {
            Hooks.UseLayoutEffect(() =>
            {
                if (step == 1) throw new InvalidOperationException("layout");
                return (Action?)null;
            }, new object[] { step });
            return null;
        }

        [Component]
        private static VNode Counter()
        {
            var (count, _) = EventLog.UseState("Count", 0);
            EventLog.UseCommit("Count", count);
            return V.Label(text: count.ToString());
        }

        [Component(IsErrorBoundary = true, DisplayName = "Boundary")]
        private static VNode Boundary(BoundaryProps props)
        {
            var (gate, shape) = props.Host;
            Hooks.UseFallback(_ => shape == Shape.BoundaryAheadOfAReader
                ? V.Component(Fallback, "G", key: "g")
                : V.Fragment(
                    V.Component(Fallback, "G", key: "g"),
                    V.Component(Reader, new ReaderProps(gate, true), key: "reads")));
            return shape switch
            {
                Shape.BoundaryAheadOfAReader => V.Fragment(
                    V.Component(Counter, key: "count"), V.Component(Throws, props.Step == 1, key: "throws")),
                Shape.BoundaryWhoseFallbackReads => V.Fragment(
                    V.Component(Row, new Named("R", 0), key: "r"), V.Component(Throws, props.Step == 1, key: "throws")),
                _ => V.Fragment(
                    V.Component(Row, new Named("R", 0), key: "r"),
                    V.Component(ThrowsInALayoutEffect, props.Step, key: "throws")),
            };
        }

        [Component]
        private static VNode Host(HostProps props)
        {
            var (step, _) = EventLog.UseState("Step", 0);
            var boundary = V.Component(Boundary, new BoundaryProps(props, step), key: "boundary");
            var children = props.Shape switch
            {
                Shape.MixedRows => new VNode?[]
                {
                    V.Component(Row, new Named("U", step), key: "u"),
                    step == 0 ? V.Component(Row, new Named("D", 0), key: "d") : null,
                    step == 0 ? null : V.Component(Row, new Named("N", 0), key: "n"),
                    V.Component(Reader, new ReaderProps(props.Gate, step > 0), key: "reader"),
                },
                Shape.BoundaryAheadOfAReader => new VNode?[]
                {
                    boundary, V.Component(Reader, new ReaderProps(props.Gate, step > 0), key: "reader"),
                },
                Shape.RowsInsideAndBesideElements => new VNode?[]
                {
                    V.Div(key: "a", children: new VNode[] { V.Component(Row, new Named("A", 0), key: "a") }),
                    V.Component(Row, new Named("B", 0), key: "b"),
                    V.Div(key: "c", children: new VNode[] { V.Component(Row, new Named("C", 0), key: "c") }),
                    V.Component(ReaderOnItsOwnUpdate, props.Gate, key: "reader"),
                },
                _ => new VNode?[] { boundary },
            };
            return V.Suspense(fallback: V.Component(Fallback, "F", key: "f"), children: children);
        }

        private MountedEventLogTree MountShown(EventLog log, Gate gate, Shape shape)
        {
            var mounted = _renderer.Mount(
                log.Provide(V.Component(Host, new HostProps(gate, shape))), log.ReportingErrors());
            mounted.DrainForTest();
            return mounted;
        }

        private static void Step(EventLog log, MountedEventLogTree mounted, int step)
        {
            log.Setter<int>("Step").Invoke(step);
            mounted.DrainForTest();
        }

        private static void Resolve(Gate gate, MountedEventLogTree mounted)
        {
            gate.Source.TrySetResult(5);
            mounted.DrainForTest();
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_AShownPrimaryWhoseRenderUpdatesRemovesAndMountsRows_When_ItSuspends_Then_TheHideCommitsNoneOfThat()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, new Gate(), Shape.MixedRows);
            log.Clear();

            // Act
            Step(log, mounted, 1);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:U ref-x:U lay-x:D ref-x:D ins:F ref:F lay:F"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_AHiddenPrimaryWhoseRenderUpdatedRemovedAndMountedRows_When_TheReadResolves_Then_TheRevealCommitsAllOfThat()
        {
            // Arrange
            var log = new EventLog();
            var gate = new Gate();
            using var mounted = MountShown(log, gate, Shape.MixedRows);
            Step(log, mounted, 1);
            log.Clear();

            // Act
            Resolve(gate, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "ins-x:F lay-x:F ref-x:F ins-x:D ins-x:U ins:U ins:N ref:U lay:U ref:N lay:N eff-x:D eff-x:U eff:U eff:N"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_AHiddenPrimaryNoRenderChanged_When_TheReadResolves_Then_TheRevealSetsItsRowsUpInTreeOrder()
        {
            // Arrange
            var log = new EventLog();
            var gate = new Gate();
            using var mounted = MountShown(log, gate, Shape.RowsInsideAndBesideElements);
            log.Setter<bool>("Reads").Invoke(true);
            mounted.DrainForTest();
            log.Clear();

            // Act
            Resolve(gate, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "ins-x:F lay-x:F ref-x:F ref:A lay:A ref:B lay:B ref:C lay:C"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_ABoundaryInAShownPrimaryCatchingARenderError_When_ItsFallbackSuspends_Then_ItsRowsAreHiddenAndNotUnmounted()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, new Gate(), Shape.BoundaryWhoseFallbackReads);
            log.Clear();

            // Act
            Step(log, mounted, 1);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("lay-x:R ref-x:R ins:F ref:F lay:F"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_ABoundaryWhoseFallbackSuspendedInAShownPrimary_When_TheReadResolves_Then_TheRevealUnmountsItsRowsAndReportsTheCatch()
        {
            // Arrange
            var log = new EventLog();
            var gate = new Gate();
            using var mounted = MountShown(log, gate, Shape.BoundaryWhoseFallbackReads);
            Step(log, mounted, 1);
            log.Clear();

            // Act
            Resolve(gate, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "ins-x:F lay-x:F ref-x:F ins-x:R ins:G ref:G lay:G caught:Boundary:render eff-x:R"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_ABoundaryWhoseFallbackForALayoutErrorSuspendedInAShownPrimary_When_TheReadResolves_Then_ItReportsThatOneError()
        {
            // Arrange
            var log = new EventLog();
            var gate = new Gate();
            using var mounted = MountShown(log, gate, Shape.BoundaryWhoseFallbackReadsAfterAnEffectThrew);
            Step(log, mounted, 1);
            log.Clear();

            // Act
            Resolve(gate, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "ins-x:F lay-x:F ref-x:F ins-x:R ins:G ref:G lay:G caught:Boundary:layout eff-x:R"));
        }

        // GREEN_ON_BASE(characterization): the base drops a catch of the primary it discards as well.
        // Having GeneralPathReconciler.ExpandNewSideSuspense keep the attempt where it gives it up reddens it.
        // Both renderers pass it.
        [Test]
        public void Given_ABoundaryCatchingAheadOfAReaderInAShownPrimary_When_TheReaderSuspends_Then_TheHideDoesNotReportTheCatch()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountShown(log, new Gate(), Shape.BoundaryAheadOfAReader);
            log.Clear();

            // Act
            Step(log, mounted, 1);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins:F ref:F lay:F"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on both renderers.
        [Test]
        public void Given_AStatefulChildOfABoundaryThatCaughtInAGivenUpRender_When_TheNextRenderThrowsNoLongerAndTheReadResolves_Then_TheChildKeepsItsState()
        {
            // Arrange
            var log = new EventLog();
            var gate = new Gate();
            using var mounted = MountShown(log, gate, Shape.BoundaryAheadOfAReader);
            log.Setter<int>("Count").Invoke(7);
            mounted.DrainForTest();
            Step(log, mounted, 1);
            Step(log, mounted, 2);
            log.Clear();

            // Act
            Resolve(gate, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:F lay-x:F ref-x:F commit:Count=7"));
        }
    }
}
