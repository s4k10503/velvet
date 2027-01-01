using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace Velvet.TestUtilities.Rendering
{
    /// <summary>
    /// The host scheduler of one tree, whose passes run when a test asks. A callback waits while the instance it was
    /// registered on is out of the tree.
    /// </summary>
    internal sealed class TestHostScheduler : IHostScheduler
    {
        private const int MaxPasses = 1000;

        private static readonly FieldInfo s_handoffs =
            typeof(VelvetMainThread).GetField("_pending", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(VelvetMainThread).FullName, "_pending");

        private readonly Func<HostInstance, bool> _isAttached;
        private readonly List<(HostInstance On, Action Callback)> _waiting = new();
        private int _asked;
        private int _brackets;
        private object? _served;
        private int _acts;
        private bool _inPass;

        internal TestHostScheduler(Func<HostInstance, bool> isAttached) => _isAttached = isAttached;

        /// <summary>The time in milliseconds, which only a test moves.</summary>
        public double Now { get; set; }

        /// <summary>
        /// How many times a render that may stop part way is asked before it does: 0 for never. The time it took and
        /// the budget it was given count for nothing.
        /// </summary>
        internal int AsksPerSlice { get; set; }

        public bool ShouldYield(double sliceStart, double budget)
        {
            if (AsksPerSlice == 0 || ++_asked < AsksPerSlice) return false;
            _asked = 0;
            return true;
        }

        public int CurrentPass { get; private set; }

        public void Schedule(HostInstance on, Action callback)
        {
            if (!on.IsNone) _waiting.Add((on, callback));
        }

        // A number no earlier bracket had: FiberBatchScheduler takes an admission it made under the same one for its own.
        public HostPass Enter(HostInstance on)
        {
            var outer = new HostPass(CurrentPass, _served);
            CurrentPass = ++_brackets;
            _served = Serves(on) ? this : null;
            return outer;
        }

        public void Exit(HostPass outer) => (CurrentPass, _served) = (outer.Id, outer.Host);

        public void Run<T>(HostInstance on, T state, Action<T> body)
        {
            var outer = Enter(on);
            try
            {
                body(state);
            }
            finally
            {
                Exit(outer);
            }
        }

        public bool InPassOf(HostInstance on) => _served != null && Serves(on);

        public bool RunsAlongside(HostInstance on, HostInstance beside) => Serves(on) || !Serves(beside);

        /// <summary>
        /// Runs the callbacks registered before this call, in that order. One registered while it runs waits for the next
        /// pass, and what one throws leaves those behind it registered.
        /// </summary>
        /// <returns>Whether any ran.</returns>
        /// <exception cref="InvalidOperationException">A pass is running.</exception>
        internal bool RunPass()
        {
            if (_inPass) throw new InvalidOperationException("A pass was asked for inside another.");
            _inPass = true;
            try
            {
                return RunWaiting();
            }
            finally
            {
                _inPass = false;
            }
        }

        private bool RunWaiting()
        {
            var ran = false;
            var at = 0;
            for (var left = _waiting.Count; left > 0; left--)
            {
                var (on, callback) = _waiting[at];
                if (!Serves(on))
                {
                    at++;
                    continue;
                }
                _waiting.RemoveAt(at);
                ran = true;
                callback();
            }
            return ran;
        }

        /// <summary>
        /// Runs <paramref name="action"/>, then the passes and what was handed to the main thread, until neither
        /// holds anything that can run. A nested call leaves that to the outermost one, as React's <c>act</c> does. It
        /// runs no frame of a <see cref="TestFrameClock"/>.
        /// </summary>
        internal void Act(Action? action = null)
        {
            _acts++;
            try
            {
                action?.Invoke();
                if (_acts > 1) return;
                for (var passes = 0; Step(); passes++)
                {
                    if (passes == MaxPasses) throw new InvalidOperationException($"The tree still had work after {MaxPasses} passes.");
                }
            }
            finally
            {
                _acts--;
            }
        }

        /// <summary>
        /// Runs what was handed to the main thread, then one pass, which takes a parked render
        /// one slice further (<see cref="AsksPerSlice"/>).
        /// </summary>
        /// <returns>Whether there was anything to run.</returns>
        internal bool Step()
        {
            var handedOff = ((ICollection)s_handoffs.GetValue(null)).Count > 0;
            VelvetMainThread.RunHandoffs();
            return RunPass() || handedOff;
        }

        private bool Serves(HostInstance on) => !on.IsNone && _isAttached(on);
    }
}
