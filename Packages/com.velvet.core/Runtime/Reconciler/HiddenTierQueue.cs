#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The scheduler's last tier: the renders of what a hidden Activity holds. It starts only once no other tier has work
    // queued, and takes everything queued for it in one pass, as React renders its offscreen lane.
    internal sealed class HiddenTierQueue
    {
        private readonly IHostScheduler _host;
        private readonly VisualElement? _anchor;
        private readonly Func<bool> _otherTiersHoldWork;
        private readonly Action<List<ComponentFiber>> _render;
        private List<ComponentFiber> _queued = new();
        private bool _registered;
        private bool _putOff;

        internal HiddenTierQueue(IHostScheduler host, VisualElement? anchor, Func<bool> otherTiersHoldWork,
            Action<List<ComponentFiber>> render)
        {
            _host = host;
            _anchor = anchor;
            _otherTiersHoldWork = otherTiersHoldWork;
            _render = render;
        }

        internal void Enqueue(ComponentFiber fiber)
        {
            if (!_queued.Contains(fiber)) _queued.Add(fiber);
            Register();
        }

        // For a fiber a render that shows it took up, and one that unmounted.
        internal void Remove(ComponentFiber fiber) => _queued.Remove(fiber);

        // At the end of a callback of another tier. A pass put off is behind that callback in the host's next pass too, where
        // each frame brings the other tier an update, so it renders here instead.
        internal void DrainIfPutOff()
        {
            if (_putOff) Drain();
        }

        // Returns whether it rendered anything.
        internal bool Drain()
        {
            if (_queued.Count == 0) return false;
            _putOff = _otherTiersHoldWork();
            if (_putOff)
            {
                Register();
                return false;
            }
            // Into a list of its own, so what the render queues waits for a pass of its own.
            var due = _queued;
            _queued = new List<ComponentFiber>();
            _render(due);
            return true;
        }

        private void Register()
        {
            if (_registered || _anchor == null) return;
            _registered = true;
            _host.Schedule(_anchor, () =>
            {
                _registered = false;
                _host.Run(_anchor, this, static queue => queue.Drain());
            });
        }
    }
}
