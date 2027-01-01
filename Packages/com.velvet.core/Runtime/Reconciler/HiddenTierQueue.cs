#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Velvet
{
    // The scheduler's last tier: the renders of what a hidden Activity holds. It starts only once no other tier has work
    // queued, and takes everything queued for it in one pass, as React renders its offscreen lane.
    internal sealed class HiddenTierQueue
    {
        private readonly IHostScheduler _host;
        private readonly HostInstance _anchor;
        private readonly Func<bool> _otherTiersHoldWork;
        private readonly Func<bool> _holdsAPass;
        private readonly Action<List<ComponentFiber>> _render;
        private List<ComponentFiber> _queued = new();
        private bool _registered;
        private bool _putOff;
        // When what waits for the tier was first queued, 0 for nothing waiting. Kept through the passes other work throws
        // away: a frame runs one slice, so an update in each frame would throw away every pass of more.
        private long _pendingSince;
        private bool _rendering;

        internal HiddenTierQueue(IHostScheduler host, HostInstance anchor, Func<bool> otherTiersHoldWork, Func<bool> holdsAPass,
            Action<List<ComponentFiber>> render)
        {
            _host = host;
            _anchor = anchor;
            _otherTiersHoldWork = otherTiersHoldWork;
            _holdsAPass = holdsAPass;
            _render = render;
        }

        internal bool HasExpired => FiberLane.HasExpired(_pendingSince);

        internal void Enqueue(ComponentFiber fiber)
        {
            if (_pendingSince == 0) _pendingSince = Stopwatch.GetTimestamp();
            if (!_queued.Contains(fiber)) _queued.Add(fiber);
            Register();
        }

        // At the end of a pass that rendered everything due.
        internal void PassEnded() => _pendingSince = _queued.Count == 0 ? 0 : Stopwatch.GetTimestamp();

        // For a fiber a render that shows it took up, and one that unmounted.
        internal void Remove(ComponentFiber fiber)
        {
            _queued.Remove(fiber);
            ForgetIfIdle();
        }

        internal void ForgetIfIdle()
        {
            if (_queued.Count == 0 && !_rendering && !_holdsAPass()) _pendingSince = 0;
        }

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
            _rendering = true;
            try
            {
                _render(due);
            }
            catch
            {
                // The passive effects the render's entry runs can throw ahead of it.
                foreach (var fiber in due) Enqueue(fiber);
                throw;
            }
            finally
            {
                _rendering = false;
                ForgetIfIdle();
            }
            return true;
        }

        private void Register()
        {
            if (_registered || _anchor.IsNone) return;
            _registered = true;
            _host.Schedule(_anchor, () =>
            {
                _registered = false;
                _host.Run(_anchor, this, static queue => queue.Drain());
            });
        }
    }
}
