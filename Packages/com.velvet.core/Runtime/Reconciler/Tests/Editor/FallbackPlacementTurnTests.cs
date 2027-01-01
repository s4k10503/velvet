#nullable enable
using System;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the rows each effect and ref of a commit finds as a Suspense shows its fallback. React 19.2.3 places the
    /// fallback whole, behind the insertion effects in it and ahead of its refs and layout effects.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class FallbackPlacementTurnTests
    {
        private readonly EventLogRenderer _renderer;

        public FallbackPlacementTurnTests(EventLogRenderer renderer) => _renderer = renderer;

        private sealed class Rows
        {
            internal object? Box;

            public override string ToString()
                => "[" + (Box == null ? "none" : string.Concat(RenderedNode.RowNames(Box))) + "]";
        }

        private sealed class Gates
        {
            internal readonly VelvetTaskCompletionSource<int>[] Reads = { new(), new() };
        }

        private sealed record Named(string Name, Rows Rows, VNode?[] Children);

        [Component(Compiler = false)]
        private static VNode Look(Named props)
        {
            var log = EventLog.UseLog();
            void Note(string entry) => log.Add(entry + ":" + props.Name + props.Rows);
            Hooks.UseInsertionEffect(() =>
            {
                Note("ins");
                return () => Note("ins-x");
            }, Array.Empty<object>());
            Hooks.UseLayoutEffect(() =>
            {
                Note("lay");
                return () => Note("lay-x");
            }, Array.Empty<object>());
            var attach = Hooks.UseCallback<Func<object, Action>>(_ =>
            {
                Note("ref");
                return () => Note("ref-x");
            }, Array.Empty<object>());
            return V.Div(name: props.Name, refCallback: attach, children: props.Children);
        }

        private static VNode At(string name, Rows rows, params VNode?[] children)
            => V.Component(Look, new Named(name, rows, children), key: name);

        private sealed record Reading(Gates Gates, int Step);

        [Component(Compiler = false)]
        private static VNode Reader(Reading props)
        {
            Hooks.Use(() => props.Step == 0 ? VelvetTask.FromResult(0) : props.Gates.Reads[props.Step - 1].Task, props.Step);
            return V.Div(name: "R");
        }

        private static VNode Suspense(Gates gates, int step, Rows rows)
            => V.Suspense(fallback: At("F", rows, At("G", rows)), key: "s", children: new[]
            {
                At("A", rows), V.Component(Reader, new Reading(gates, step), key: "reader"),
            });

        private sealed record Hosted(Gates Gates, Rows Rows);

        private static VNode Box(Rows rows, VNode content)
            => V.Div(refCallback: Hooks.UseCallback<Func<object, Action>>(box =>
            {
                rows.Box = box;
                return () => { };
            }, rows), children: new[] { content });

        [Component(Compiler = false)]
        private static VNode SuspendsAtEachStep(Hosted props)
            => Box(props.Rows, Suspense(props.Gates, EventLog.UseState("Step", 0).value, props.Rows));

        [Component(Compiler = false)]
        private static VNode ReplacesItsContent(Hosted props)
        {
            EventLog.UseTransition("Replace");
            var step = EventLog.UseState("Step", 0).value;
            return Box(props.Rows, step == 0 ? At("O", props.Rows) : Suspense(props.Gates, step, props.Rows));
        }

        private static void Step(EventLog log, MountedEventLogTree mounted, int step)
        {
            log.Setter<int>("Step").Invoke(step);
            mounted.DrainForTest();
        }

        private const string TheHide = "lay-x:A[AR] ref-x:A[AR] ins:G[AR] ins:F[AR] ref:G[ARF] lay:G[ARF] ref:F[ARF] lay:F[ARF]";

        // GREEN_ON_BASE(characterization): the base places a fallback between the insertion effects in it and its refs as well.
        [Test]
        public void Given_ShownChildren_When_TheyAreHiddenBehindAFallback_Then_ItIsPlacedBetweenTheInsertionEffectsInItAndItsRefs()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(
                log.Provide(V.Component(SuspendsAtEachStep, new Hosted(new Gates(), new Rows()))));
            mounted.DrainForTest();
            log.Clear();

            // Act
            Step(log, mounted, 1);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(TheHide));
        }

        // GREEN_ON_BASE(characterization): the base places a fallback shown once more as it places the first as well.
        [Test]
        public void Given_ChildrenShownAgainBehindAFallback_When_TheyAreHiddenOnceMore_Then_ItIsPlacedBetweenTheInsertionEffectsInItAndItsRefs()
        {
            // Arrange
            var log = new EventLog();
            var gates = new Gates();
            using var mounted = _renderer.Mount(
                log.Provide(V.Component(SuspendsAtEachStep, new Hosted(gates, new Rows()))));
            mounted.DrainForTest();
            Step(log, mounted, 1);
            gates.Reads[0].TrySetResult(1);
            mounted.DrainForTest();
            log.Clear();

            // Act
            Step(log, mounted, 2);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(TheHide));
        }

        // GREEN_ON_BASE(characterization): the base places a fallback a transition shows behind its insertion effects as well.
        [Test]
        public void Given_AComponentInABox_When_ATransitionReplacesItByASuspenseThatShowsItsFallback_Then_TheFallbackIsPlacedBehindTheInsertionEffectsInIt()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(
                log.Provide(V.Component(ReplacesItsContent, new Hosted(new Gates(), new Rows()))));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Transition("Replace").Invoke(() => log.Setter<int>("Step").Invoke(1));
            mounted.DrainForTest();
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:O[O] lay-x:O[O] ref-x:O[O] ins:G[] ins:F[] "
                + "ref:G[F] lay:G[F] ref:F[F] lay:F[F]"));
        }
    }
}
