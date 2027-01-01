using System;
using System.Linq;

namespace Velvet.TestUtilities.Rendering
{
    /// <summary>
    /// A tree on a renderer that names no UI Toolkit type: its host, and what a test drives it with. Each is a tree of its
    /// own, and shares no Portal target with another. Disposing it unmounts the tree.
    /// </summary>
    internal sealed class TestRenderer : IDisposable
    {
        private readonly MountedTree _tree;
        private readonly IHostCallbacks _core;

        private TestRenderer(MountedTree tree, TestHost host, IHostCallbacks core) => (_tree, Host, _core) = (tree, host, core);

        /// <summary>
        /// Mounts <paramref name="tree"/> and renders it once. Its passive effects wait for the first <see cref="Act"/>.
        /// </summary>
        internal static TestRenderer Create(VNode tree, MountOptions? options = null, EventLog? log = null)
        {
            TestHost? host = null;
            IHostCallbacks? core = null;
            var mounted = V.Mount(callbacks =>
            {
                core = callbacks;
                return host = new TestHost(log ?? new EventLog());
            }, tree, options ?? new MountOptions());
            return new TestRenderer(mounted, host!, core!);
        }

        /// <summary>
        /// Mounts <paramref name="root"/> on a host of its own and renders it, as <see cref="FiberRenderer.Mount"/> does on
        /// an element: for a case that mounts one root again, which the handle of a tree cannot.
        /// </summary>
        internal static void MountRoot(ComponentFiber root)
        {
            FiberRenderer.SetupRoot(root, static _ => new TestHost(new EventLog()), null, null);
            FiberExecutionContext.Enter(root.Reconciler!.Context.BatchScheduler, root,
                static mounted => FiberRenderer.RenderMountedWork(mounted, opensWave: true));
        }

        internal TestHost Host { get; }

        internal MountedTree Tree => _tree;

        /// <inheritdoc cref="TestHostScheduler.Act"/>
        internal void Act(Action? action = null) => Host.Passes.Act(action);

        /// <inheritdoc cref="TestHostScheduler.Step"/>
        internal bool Step() => Host.Passes.Step();

        public void Dispose() => _tree.Dispose();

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
            _core.RunDiscrete(() => handlers.ForEach(static handler => handler()));
        }

        /// <summary>The snapshot of what the container holds.</summary>
        public override string ToString() => Host.Root.ToString();
    }
}
