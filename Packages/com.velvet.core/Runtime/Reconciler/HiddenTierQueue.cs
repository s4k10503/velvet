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

        internal HiddenTierQueue(IHostScheduler host, VisualElement? anchor, Func<bool> otherTiersHoldWork,
            Action<List<ComponentFiber>> render)
        {
            _host = host;
            _anchor = anchor;
            _otherTiersHoldWork = otherTiersHoldWork;
            _render = render;
        }

        internal bool Contains(ComponentFiber fiber) => _queued.Contains(fiber);

        internal void Enqueue(ComponentFiber fiber)
        {
            if (!_queued.Contains(fiber)) _queued.Add(fiber);
            Register();
        }

        // For a fiber a render that shows it took up, and one that unmounted.
        internal void Remove(ComponentFiber fiber) => _queued.Remove(fiber);

        // Returns whether it rendered anything.
        internal bool Drain()
        {
            if (_queued.Count == 0) return false;
            if (_otherTiersHoldWork())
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
