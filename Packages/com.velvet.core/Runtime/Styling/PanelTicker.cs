#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;
using UnityEngine.UIElements.Experimental;

namespace Velvet
{
    // The polls Velvet keeps on a panel, run once a frame while a poll is started: one at an interval by an item of the
    // panel's scheduler, and one that waits for a change by an animation of the panel, which runs after the whole
    // scheduler pass. A render, an effect or a driver writes from an item of its own, on either side of any other.
    internal sealed class PanelTicker
    {
        // How long a poll that waits for a change goes unrun on a panel that reports none. An edit of a stylesheet in
        // place moves its content hash and not the panel's version.
        internal const long RecheckMs = 250;

        private static readonly ConditionalWeakTable<IPanel, PanelTicker> s_tickers = new();

        private readonly VisualElement _root;
        private readonly List<Poll> _polls = new();

        // Null where the panel's version cannot be read, and then every poll runs at its interval.
        private readonly Func<uint>? _version;

        // A panel laid over another takes that panel's scale, whose change does not move this one's version.
        private uint _scaleMoves;
        private float _scale;
        private IVisualElementScheduledItem? _item;
        private ValueAnimation<float>? _afterItems;
        private long _now;

        private PanelTicker(IPanel panel)
        {
            _root = panel.visualTree;
            var version = EngineMember.PanelVersion.ResolveGetterOn<Func<uint>>(panel);
            _version = version == null ? null : () => version() + _scaleMoves;
            _scale = _root.scaledPixelsPerPoint;
        }

        internal sealed class Poll
        {
            private readonly Action _run;
            private readonly long _everyMs;
            private readonly bool _onChange;
            private readonly bool _rechecks;
            private long? _ranAt;
            private uint? _seen;
            private bool _settled;

            internal bool WaitsForChange => _onChange;

            internal bool Stopped { get; private set; }

            internal Poll(Action run, long everyMs, bool onChange, bool rechecks)
                => (_run, _everyMs, _onChange, _rechecks) = (run, everyMs, onChange, rechecks);

            internal void Stop() => Stopped = true;

            internal void Tick(long now, Func<uint>? version)
            {
                if (RanWithin(_everyMs, now) || (_onChange && Rests(now, version)))
                {
                    return;
                }
                _ranAt = now;
                _run();
                // Read after the run, whose own writes move the version.
                _seen = version?.Invoke();
            }

            // A clock set back leaves the last run ahead of it, which then counts as no run.
            private bool RanWithin(long ms, long now) => now >= _ranAt && now - _ranAt < ms;

            // A change is run for twice: a style pass that follows the first run moves the rules an element matched
            // without moving the version again.
            private bool Rests(long now, Func<uint>? version)
            {
                var still = version != null && _seen == version();
                if (still && _settled)
                {
                    return !_rechecks || RanWithin(RecheckMs, now);
                }
                _settled = still;
                return false;
            }
        }

        // Runs run on panel's scheduler at most once in everyMs until the poll is stopped. With onChange,
        // only while the panel changes, and, unless rechecks is false, every RecheckMs besides.
        internal static Poll Start(IPanel panel, Action run, long everyMs, bool onChange, bool rechecks = true)
        {
            var ticker = s_tickers.GetValue(panel, static key => new PanelTicker(key));
            var poll = new Poll(run, everyMs, onChange, rechecks);
            ticker._polls.Add(poll);
            ticker._item ??= ticker._root.schedule.Execute(ticker.Tick).Every(0);
            ticker._item.Resume();
            return poll;
        }

        private void Tick(TimerState state)
        {
            _polls.RemoveAll(static poll => poll.Stopped);
            if (_polls.Count == 0)
            {
                _item!.Pause();
                _afterItems?.Stop();
                return;
            }
            _now = state.now;
            Run(waitingForChange: false);
            _afterItems ??= _root.experimental.animation.Start(0f, 1f, int.MaxValue, (_, _) => AfterItems()).KeepAlive();
            if (!_afterItems.isRunning)
            {
                _afterItems.Start();
            }
        }

        private void AfterItems()
        {
            var scale = _root.scaledPixelsPerPoint;
            if (scale != _scale)
            {
                _scale = scale;
                _scaleMoves++;
            }
            Run(waitingForChange: true);
        }

        private void Run(bool waitingForChange)
        {
            // A poll started by one of these runs from the next frame on, as an item scheduled during a pass does.
            var count = _polls.Count;
            for (var i = 0; i < count; i++)
            {
                if (!_polls[i].Stopped && _polls[i].WaitsForChange == waitingForChange)
                {
                    _polls[i].Tick(_now, _version);
                }
            }
        }
    }
}
