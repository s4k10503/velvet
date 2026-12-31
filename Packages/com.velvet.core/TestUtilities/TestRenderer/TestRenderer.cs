using System;
using System.Linq;

namespace Velvet.TestUtilities.Rendering
{
    /// <summary>
    /// A renderer that names no UI Toolkit type: its host, the scheduler and the clock the tree runs on, and what a test
    /// drives them with. Each instance is a tree of its own, and shares no Portal target with another.
    /// </summary>
    internal sealed class TestRenderer
    {
        internal TestRenderer(EventLog log)
        {
            Host = new TestHost(log);
            Scheduler = new TestHostScheduler(TestHost.IsAttached);
            Clock = new TestFrameClock(Scheduler, new HostInstance(Host.Container), TestHost.IsAttached);
        }

        internal TestHost Host { get; }
        internal TestHostScheduler Scheduler { get; }
        internal TestFrameClock Clock { get; }

        /// <summary>The queue of the mounted tree, which a discrete event flushes.</summary>
        internal FiberBatchScheduler? Updates { get; set; }

        /// <inheritdoc cref="TestHostScheduler.Act"/>
        internal void Act(Action action) => Scheduler.Act(action);

        /// <inheritdoc cref="TestHostScheduler.Step"/>
        internal bool Step() => Scheduler.Step();

        /// <summary>
        /// Runs the handlers <paramref name="node"/> has under <paramref name="eventId"/>
        /// (<see cref="FiberEventBinding.EventId"/>) as one discrete event.
        /// </summary>
        internal void Dispatch(TestNode node, string eventId)
            => Dispatch(node, eventId, static binding => binding switch
            {
                ClickedBinding clicked => clicked.Handler,
                ClickedEventBinding { Handler: { } handler } => () => handler(new ClickedEvent()),
                _ => throw new NotSupportedException($"The test renderer has no event to hand a {binding.GetType().Name}."),
            });

        /// <summary>Hands <paramref name="value"/> to the change handlers of <paramref name="node"/> as one discrete event.</summary>
        internal void DispatchChange<T>(TestNode node, T value)
            => Dispatch(node, new ChangeEventBinding<T>().EventId,
                binding => binding is ChangeEventBinding<T> { Handler: { } handler } ? () => handler(value) : null);

        private void Dispatch(TestNode node, string eventId, Func<FiberEventBinding, Action?> handlerOf)
        {
            var handlers = node.Events.Where(binding => binding.EventId == eventId).Select(handlerOf).OfType<Action>().ToList();
            if (handlers.Count == 0) throw new InvalidOperationException($"{node.Label} handles no {eventId}.");
            FiberDiscreteEventScope.Run(() => handlers.ForEach(static handler => handler()), Updates);
        }

        /// <summary>The snapshot of what the container holds.</summary>
        public override string ToString() => Host.Container.ToString();
    }
}
