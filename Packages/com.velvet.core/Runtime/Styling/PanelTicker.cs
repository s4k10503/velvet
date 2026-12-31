#nullable enable
using System;
using System.Collections;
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

        // The panel's native transitions, one entry for each type of value, with the step of each. Null where the engine's
        // members do not resolve.
        private readonly IList? _transitions;
        private readonly List<Action<double>?> _transitionSteps = new();
        private readonly Func<double>? _clock;

        // A panel laid over another takes that panel's scale, whose change does not move this one's version.
        private uint _scaleMoves;
        private float _scale;
        private IVisualElementScheduledItem? _item;
        private ValueAnimation<float>? _afterPass;
        private long _now;
        private long _frameMs;
        private long _started;

        private PanelTicker(IPanel panel)
        {
            _root = panel.visualTree;
            var version = EngineMember.PanelVersion.ResolveGetterOn<Func<uint>>(panel);
            _version = version == null ? null : () => version() + _scaleMoves;
            _scale = _root.scaledPixelsPerPoint;
            _clock = EngineMember.PanelClockSeconds.ResolveMethodOn<Func<double>>(panel);
            var transitions = EngineMember.PanelStyleAnimationSystem.ResolveGetterOn<Func<object>>(panel)?.Invoke();
            _transitions = transitions == null ? null
                : EngineMember.AnimationSystemAllValues.ResolveField()?.GetValue(transitions) as IList;
        }

        internal sealed class Poll
        {
            private readonly Action _run;
            private readonly long _everyMs;
            private readonly bool _onChange;
            private readonly bool _rechecks;
            private readonly long _firstRecheckMs;
            private long? _ranAt;
            private long _recheckAt;
            private uint? _seen;
            private bool _settled;
            private bool _again;

            internal bool WaitsForChange => _onChange;

            internal bool Stopped { get; private set; }

            internal Poll(Action run, long everyMs, bool onChange, bool rechecks, long firstRecheckMs)
                => (_run, _everyMs, _onChange, _rechecks, _firstRecheckMs) =
                    (run, everyMs, onChange, rechecks, firstRecheckMs);

            internal void Stop() => Stopped = true;

            // Has a poll that waits for a change run on the next frame too, for a run whose value moves with time: the
            // version is read after the run, so what a run writes does not count as a change.
            internal void RunAgain() => _again = true;

            internal void Tick(long now, Func<uint>? version)
            {
                if (RanWithin(_everyMs, now) || (_onChange && Rests(now, version)))
                {
                    return;
                }
                _ranAt = now;
                _again = false;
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
                var still = !_again && version != null && _seen == version();
                if (still && _settled)
                {
                    if (!_rechecks || (now >= _ranAt && now < _recheckAt))
                    {
                        return true;
                    }
                    // Not RecheckMs from now, which after a stall would be one time for all of them.
                    _recheckAt = now + RecheckMs - (now - _recheckAt) % RecheckMs;
                    return false;
                }
                _settled = still;
                _recheckAt = now + _firstRecheckMs;
                return false;
            }
        }

        // Runs run on panel's scheduler at most once in everyMs until the poll is stopped. With onChange,
        // only while the panel changes, and, unless rechecks is false, every RecheckMs besides.
        internal static Poll Start(IPanel panel, Action run, long everyMs, bool onChange, bool rechecks = true)
        {
            var ticker = s_tickers.GetValue(panel, static key => new PanelTicker(key));
            // Polls that come to rest together recheck on different frames: 97 has no factor in common with RecheckMs, so
            // that many polls started in a row each get a millisecond of their own.
            var poll = new Poll(run, everyMs, onChange, rechecks, RecheckMs - ticker._started++ * 97 % RecheckMs);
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
                _afterPass?.Stop();
                return;
            }
            _now = state.now;
            _frameMs = state.deltaTime;
            Run(waitingForChange: false);
            _afterPass ??= _root.experimental.animation.Start(0f, 1f, int.MaxValue, (_, _) => RunWaiting()).KeepAlive();
            if (!_afterPass.isRunning)
            {
                _afterPass.Start();
            }
            // UI Toolkit steps the transitions after its animations, so the polls would read their values a frame late.
            // Not from the animation: this sends transition events, and a handler that stops an animation there makes the
            // engine's loop over them throw.
            StepTransitions();
        }

        // Entry by entry rather than through the animation system's own Update, which also moves the time a transition
        // started later in this pass begins at: a play and the drivers beside it count on that being the last frame's.
        private void StepTransitions()
        {
            if (_transitions == null || _clock == null)
            {
                return;
            }
            var now = _clock();
            for (var i = 0; i < _transitions.Count; i++)
            {
                if (i == _transitionSteps.Count)
                {
                    _transitionSteps.Add(EngineMember.AnimationValuesUpdate.ResolveMethodOn<Action<double>>(_transitions[i]));
                }
                _transitionSteps[i]?.Invoke(now);
            }
        }

        private void RunWaiting()
        {
            var scale = _root.scaledPixelsPerPoint;
            if (scale != _scale)
            {
                _scale = scale;
                _scaleMoves++;
            }
            Run(waitingForChange: true);
            // A pass cut short before the ticker's item leaves the next run at the same time.
            _frameMs = 0;
        }

        // The panel's time at the ticker's last run, 0 before the first.
        internal static long NowMs(IPanel panel) => s_tickers.TryGetValue(panel, out var ticker) ? ticker._now : 0;

        // The time to carry a value over in a poll that waits for a change, which may have rested before this run.
        internal static float FrameSec(IPanel panel)
            => s_tickers.TryGetValue(panel, out var ticker) ? ticker._frameMs / 1000f : 0f;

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
