using System;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins when the effects of a component inside a hidden <c>V.Suspense</c> primary commit, as one
    /// <see cref="EventLog"/> string per case, each the sequence react-reconciler 19.1 produces for the same tree: what a
    /// render made while the primary was hidden, the first one or one for a changed prop, commits with the reveal, behind
    /// the fallback's removal. The renders are not logged, and the fallback's probes register no passive effect, for the
    /// reason <see cref="DeletionCommitOrderEventLogTests"/> gives.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class SuspenseHiddenUpdateCommitOrderEventLogTests
    {
        private readonly EventLogRenderer _renderer;

        public SuspenseHiddenUpdateCommitOrderEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        private sealed class Gate
        {
            internal VelvetTaskCompletionSource<int> Source;
        }

        private sealed record HostProps(Gate Gate, bool StartsBlocked);

        private sealed record ReaderProps(Gate Gate, bool Blocked);

        [Component]
        private static VNode Primary(int value)
        {
            EventLog.UseEffects("X", new object[] { value });
            return V.Div(refCallback: EventLog.UseRefCallback<object>("X"));
        }

        [Component]
        private static VNode Fallback()
        {
            EventLog.UseInsertionAndLayoutEffects("F", Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<object>("F"));
        }

        [Component]
        private static VNode Reader(ReaderProps props)
        {
            var value = Hooks.Use(() => props.Blocked
                ? (props.Gate.Source = new VelvetTaskCompletionSource<int>()).Task
                : VelvetTask.FromResult(0), props.Blocked);
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode Host(HostProps props)
        {
            var (blocked, _) = EventLog.UseState("Blocked", props.StartsBlocked);
            var (value, _) = EventLog.UseState("Value", 0);
            return V.Suspense(
                fallback: V.Component(Fallback, key: "f"),
                children: new VNode[]
                {
                    V.Component(Primary, value, key: "x"),
                    V.Component(Reader, new ReaderProps(props.Gate, blocked), key: "reader"),
                });
        }

        private static void Resolve(Gate gate, MountedEventLogTree mounted)
        {
            gate.Source.TrySetResult(5);
            mounted.DrainForTest();
        }

        // GREEN_ON_BASE(characterization): the base commits nothing of a hidden primary until its reveal.
        // Have FiberEffects.RemoveHeldWhileHidden return at once and `eff:X` runs ahead of `reveal`.
        // Both renderers pass it.
        [Test]
        public void Given_APrimaryHiddenSinceItsMount_When_TheReadResolves_Then_ItsFirstEffectsCommitBehindTheFallbacksRemoval()
        {
            // Arrange
            var log = new EventLog();
            var gate = new Gate();
            using var mounted = _renderer.Mount(log.Provide(V.Component(Host, new HostProps(gate, StartsBlocked: true))));
            mounted.DrainForTest();
            log.Add("reveal");

            // Act
            Resolve(gate, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "ins:F ref:F lay:F reveal ins-x:F lay-x:F ref-x:F ins:X ref:X lay:X eff:X"));
        }

        // GREEN_ON_BASE(characterization): the base commits a hidden primary's update with its reveal.
        // Having GeneralPathReconciler.ExpandNewSideSuspense keep the attempt where it gives it up reddens it.
        // Both renderers pass it.
        [Test]
        public void Given_AHiddenPrimaryWhosePropChanges_When_TheReadResolves_Then_TheUpdatesEffectsCommitBehindTheFallbacksRemoval()
        {
            // Arrange
            var log = new EventLog();
            var gate = new Gate();
            using var mounted = _renderer.Mount(log.Provide(V.Component(Host, new HostProps(gate, StartsBlocked: false))));
            mounted.DrainForTest();
            log.Setter<bool>("Blocked").Invoke(true);
            mounted.DrainForTest();
            log.Clear();
            log.Setter<int>("Value").Invoke(1);
            mounted.DrainForTest();
            log.Add("reveal");

            // Act
            Resolve(gate, mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "reveal ins-x:F lay-x:F ref-x:F ins-x:X ins:X ref:X lay:X eff-x:X eff:X"));
        }
    }
}
