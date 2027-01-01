#nullable enable
using System;

namespace Velvet
{
    // The per-frame tick Hooks.UseFrame subscribes to, on the root context. A subscription ticks while on is
    // attached to whatever the implementation ticks on, in (priority, subscription order), with the frame's delta in
    // seconds. The clock runs its ticks inside a bracket of the host's scheduler (IHostScheduler.Enter), which is what
    // puts a request made from inside one on the next pass. The UI Toolkit implementation is PanelFrameClock.
    internal interface IFrameClock
    {
        IFrameSubscription Subscribe(HostInstance on, int priority, Action<float> onFrame);
    }

    internal interface IFrameSubscription : IDisposable
    {
        // Applied live: the next tick orders by it without moving the subscription among its equals.
        int Priority { get; set; }
    }
}
