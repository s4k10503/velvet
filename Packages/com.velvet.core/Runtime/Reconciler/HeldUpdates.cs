#nullable enable
using System.Collections.Generic;

namespace Velvet
{
    // The updates of the waves a suspend gave up, which wait as React's suspended lanes do: for a read one of those
    // waves stopped at to settle, for any update made outside a render, or for a commit. Urgent and Normal render
    // together, so they wait together; transitions wait apart from them, and deferred values apart from both.
    internal sealed class HeldUpdates
    {
        private sealed class Waiting
        {
            internal readonly List<(ComponentFiber Fiber, FiberUpdatePriority Lane)> Updates = new();
            // Kept when the updates are released, as React keeps a listener on each promise a render stopped at: one
            // that settles retries whatever its lanes wait for by then.
            internal readonly List<IFiberAsyncResource> Reads = new();

            // The reads the updates waiting now stopped at.
            internal readonly List<IFiberAsyncResource> StoppedAt = new();

            // The updates asked for again and not rendered yet, and the reads they had stopped at.
            private readonly List<(ComponentFiber Fiber, FiberUpdatePriority Lane)> _retried = new();
            private readonly List<IFiberAsyncResource> _retriedAt = new();

            internal void Retry(ComponentFiber fiber, FiberUpdatePriority lane)
            {
                ForgetRendered();
                _retried.Add((fiber, lane));
                foreach (var read in StoppedAt)
                {
                    if (!_retriedAt.Contains(read)) _retriedAt.Add(read);
                }
            }

            internal bool WaitsFor(IFiberAsyncResource read)
            {
                ForgetRendered();
                return (Updates.Count > 0 && StoppedAt.Contains(read)) || _retriedAt.Contains(read);
            }

            private void ForgetRendered()
            {
                _retried.RemoveAll(static retried =>
                    retried.Fiber.IsDisposed || !retried.Fiber.IsMounted || !retried.Fiber.LaneQueue.Contains(retried.Lane));
                if (_retried.Count == 0) _retriedAt.Clear();
            }

            // A disposed read never settles.
            internal void DropDisposedReads() => Reads.RemoveAll(static read => read.OnCompleted == null);
        }

        private readonly Waiting _urgent = new();
        private readonly Waiting _transition = new();
        private readonly Waiting _deferred = new();
        // The updates of each hidden V.Activity whose render suspended. React renders those again for a read it stopped at
        // or an update inside it.
        private readonly Dictionary<ComponentFiber, Waiting> _hidden = new();

        private Waiting Of(FiberUpdatePriority lane) => lane switch
        {
            FiberUpdatePriority.DeferredValue => _deferred,
            FiberUpdatePriority.Transition => _transition,
            FiberUpdatePriority.Urgent or FiberUpdatePriority.Normal or FiberLane.Hidden => _urgent,
            _ => throw new System.ArgumentOutOfRangeException(nameof(lane), lane, null),
        };

        // Whether the updates of one lane wait with the other's.
        internal static bool WaitTogether(FiberUpdatePriority a, FiberUpdatePriority b)
            => a == b || (!FiberLane.IsOfATransition(a) && !FiberLane.IsOfATransition(b));

        internal void Hold(ComponentFiber fiber, FiberUpdatePriority lane)
        {
            var updates = Of(lane).Updates;
            if (!updates.Contains((fiber, lane))) updates.Add((fiber, lane));
        }

        internal void HoldHidden(ComponentFiber activity, ComponentFiber fiber, FiberUpdatePriority lane)
        {
            var updates = OfHidden(activity).Updates;
            if (!updates.Contains((fiber, lane))) updates.Add((fiber, lane));
        }

        private Waiting OfHidden(ComponentFiber activity)
        {
            if (!_hidden.TryGetValue(activity, out var waiting)) _hidden.Add(activity, waiting = new Waiting());
            return waiting;
        }

        internal IFiberAsyncResource[] ReadsStoppedAtIn(FiberUpdatePriority lane) => Of(lane).StoppedAt.ToArray();

        internal void WaitFor(IFiberAsyncResource read, FiberUpdatePriority lane) => WaitFor(Of(lane), read);

        internal void WaitForHidden(ComponentFiber activity, IFiberAsyncResource read) => WaitFor(OfHidden(activity), read);

        private static void WaitFor(Waiting waiting, IFiberAsyncResource read)
        {
            waiting.DropDisposedReads();
            if (!waiting.Reads.Contains(read)) waiting.Reads.Add(read);
            if (!waiting.StoppedAt.Contains(read)) waiting.StoppedAt.Add(read);
        }

        internal bool Holds(ComponentFiber fiber) => Holds(_urgent, fiber) || Holds(_transition, fiber) || Holds(_deferred, fiber)
            || HoldsHidden(fiber);

        private bool HoldsHidden(ComponentFiber fiber)
        {
            foreach (var waiting in _hidden.Values)
            {
                if (Holds(waiting, fiber)) return true;
            }
            return false;
        }

        internal bool HoldsUrgent(ComponentFiber fiber) => HoldsBeside(fiber, FiberUpdatePriority.Normal);

        // An update of the fiber's in any lane that waits with this one.
        internal bool HoldsBeside(ComponentFiber fiber, FiberUpdatePriority lane) => Holds(Of(lane), fiber);

        internal bool Holds(ComponentFiber fiber, FiberUpdatePriority lane)
            => Of(lane).Updates.Contains((fiber, lane)) || HoldsHidden(fiber, lane);

        private bool HoldsHidden(ComponentFiber fiber, FiberUpdatePriority lane)
        {
            foreach (var waiting in _hidden.Values)
            {
                if (waiting.Updates.Contains((fiber, lane))) return true;
            }
            return false;
        }

        private static bool Holds(Waiting waiting, ComponentFiber fiber)
        {
            foreach (var (held, _) in waiting.Updates)
            {
                if (ReferenceEquals(held, fiber)) return true;
            }
            return false;
        }

        // Whether an update is still to render that stopped at one of the reads.
        internal bool AwaitAny(IFiberAsyncResource[] reads) => System.Array.Exists(reads, Await);

        private bool Await(IFiberAsyncResource read)
            => _urgent.WaitsFor(read) || _transition.WaitsFor(read) || _deferred.WaitsFor(read);

        internal bool HoldsATransition => _transition.Updates.Count > 0;

        // Whether a transition or a deferred value waits for a read of the fiber's.
        internal bool TransitionWaitsForAReadOf(ComponentFiber fiber)
            => StoppedAtAReadOf(fiber, _transition) || StoppedAtAReadOf(fiber, _deferred);

        private static bool StoppedAtAReadOf(ComponentFiber fiber, Waiting waiting)
        {
            foreach (var read in waiting.StoppedAt)
            {
                if (fiber.HoldsAsync(read)) return true;
            }
            return false;
        }

        internal void Release()
        {
            Release(_urgent);
            Release(_transition);
            Release(_deferred);
        }

        // Those of one hidden V.Activity, for a render of it that takes up all it holds.
        internal void ReleaseHidden(ComponentFiber activity, bool withItself = true)
        {
            if (!_hidden.TryGetValue(activity, out var waiting)) return;
            var own = withItself ? new() : waiting.Updates.FindAll(update => ReferenceEquals(update.Fiber, activity));
            waiting.Updates.RemoveAll(own.Contains);
            Release(waiting);
            waiting.Updates.AddRange(own);
        }

        // Each kind apart: a read retries the updates of the kind of render that stopped at it.
        internal void ReleaseSettled()
        {
            if (TakeSettled(_urgent)) Release(_urgent);
            if (TakeSettled(_transition)) Release(_transition);
            if (TakeSettled(_deferred)) Release(_deferred);
            foreach (var waiting in _hidden.Values)
            {
                if (TakeSettled(waiting)) Release(waiting);
            }
        }

        private static bool TakeSettled(Waiting waiting)
            => waiting.Reads.RemoveAll(static read => read.Status != FiberAsyncResourceStatus.Pending) > 0;

        private static void Release(Waiting waiting)
        {
            if (waiting.Updates.Count > 0)
            {
                var updates = waiting.Updates.ToArray();
                waiting.Updates.Clear();
                foreach (var (fiber, lane) in updates)
                {
                    if (fiber.IsDisposed || !fiber.IsMounted) continue;
                    FiberWorkLoop.Enrol(fiber, lane);
                    waiting.Retry(fiber, lane);
                }
            }
            waiting.StoppedAt.Clear();
        }

        // Called for a render that is kept: what it rendered waits no longer, and what it left for a lane now queued
        // renders there.
        internal void Settle(ComponentFiber fiber, FiberLaneSet rendered)
        {
            var transition = rendered.Contains(FiberUpdatePriority.Transition);
            var deferred = rendered.Contains(FiberUpdatePriority.DeferredValue);
            Settle(_urgent, fiber, !transition && !deferred);
            Settle(_transition, fiber, transition);
            // A transition's render took the value itself.
            Settle(_deferred, fiber, transition || deferred);
            foreach (var waiting in _hidden.Values) Settle(waiting, fiber, rendered: true);
        }

        private static void Settle(Waiting waiting, ComponentFiber fiber, bool rendered)
        {
            if (waiting.Updates.Count == 0) return;
            for (var i = waiting.Updates.Count - 1; i >= 0; i--)
            {
                var (held, lane) = waiting.Updates[i];
                if (ReferenceEquals(held, fiber) && (rendered || fiber.LaneQueue.Contains(lane)))
                {
                    waiting.Updates.RemoveAt(i);
                    if (fiber.LaneQueue.Contains(lane)) waiting.Retry(fiber, lane);
                }
            }
            if (waiting.Updates.Count == 0) waiting.StoppedAt.Clear();
        }

        internal void Forget(ComponentFiber fiber)
        {
            Forget(_urgent.Updates, fiber);
            Forget(_transition.Updates, fiber);
            Forget(_deferred.Updates, fiber);
            _hidden.Remove(fiber);
            foreach (var waiting in _hidden.Values) Forget(waiting.Updates, fiber);
        }

        private static void Forget(List<(ComponentFiber Fiber, FiberUpdatePriority Lane)> updates, ComponentFiber fiber)
        {
            for (var i = updates.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(updates[i].Fiber, fiber)) updates.RemoveAt(i);
            }
        }
    }
}
