using System;
using System.Collections.Generic;
using System.Linq;

namespace Velvet.TestUtilities.Rendering
{
    /// <summary>The frame clock of one tree, whose frames run when a test asks.</summary>
    internal sealed class TestFrameClock : IFrameClock
    {
        private readonly TestHostScheduler _scheduler;
        private readonly HostInstance _root;
        private readonly Func<HostInstance, bool> _isAttached;
        private readonly List<Subscription> _subscriptions = new();

        internal TestFrameClock(TestHostScheduler scheduler, HostInstance root, Func<HostInstance, bool> isAttached)
            => (_scheduler, _root, _isAttached) = (scheduler, root, isAttached);

        public IFrameSubscription Subscribe(HostInstance on, int priority, Action<float> onFrame, object? clock)
        {
            var subscription = new Subscription(this, on, priority, onFrame);
            _subscriptions.Add(subscription);
            return subscription;
        }

        /// <summary>
        /// Hands every subscription made before this call <paramref name="seconds"/>, but those disposed ahead of their
        /// turn and those whose instance is out of the tree.
        /// </summary>
        internal void Tick(float seconds)
            => _scheduler.Run(_root, (Clock: this, Seconds: seconds), static frame =>
            {
                // OrderBy keeps the subscription order among equals.
                foreach (var subscription in frame.Clock._subscriptions.OrderBy(subscription => subscription.Priority).ToList())
                {
                    if (frame.Clock._subscriptions.Contains(subscription) && frame.Clock._isAttached(subscription.On))
                    {
                        subscription.OnFrame(frame.Seconds);
                    }
                }
            });

        private sealed class Subscription : IFrameSubscription
        {
            private readonly TestFrameClock _clock;
            internal readonly HostInstance On;
            internal readonly Action<float> OnFrame;

            internal Subscription(TestFrameClock clock, HostInstance on, int priority, Action<float> onFrame)
                => (_clock, On, Priority, OnFrame) = (clock, on, priority, onFrame);

            public int Priority { get; set; }

            public void Dispose() => _clock._subscriptions.Remove(this);
        }
    }
}
