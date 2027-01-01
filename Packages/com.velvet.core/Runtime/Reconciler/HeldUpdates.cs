#nullable enable
using System.Collections.Generic;

namespace Velvet
{
    // The updates of the waves a suspend gave up, which wait as React's suspended lanes do: for a read one of those
    // waves stopped at to settle, or for any update made outside a render. Urgent and Normal render together, so they
    // wait together; transitions wait apart from them, and deferred values apart from both.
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

            // A disposed read never settles.
            internal void DropDisposedReads() => Reads.RemoveAll(static read => read.OnCompleted == null);
        }

        private readonly Waiting _urgent = new();
        private readonly Waiting _transition = new();
        private readonly Waiting _deferred = new();

        private Waiting Of(FiberUpdatePriority lane) => lane switch
        {
            FiberUpdatePriority.DeferredValue => _deferred,
            FiberUpdatePriority.Transition => _transition,
            FiberUpdatePriority.Urgent or FiberUpdatePriority.Normal => _urgent,
            _ => throw new System.ArgumentOutOfRangeException(nameof(lane), lane, null),
        };

        // Whether the updates of one lane wait with the other's.
        internal static bool WaitTogether(FiberUpdatePriority a, FiberUpdatePriority b)
            => a == b || (a < FiberUpdatePriority.Transition && b < FiberUpdatePriority.Transition);

        internal void Hold(ComponentFiber fiber, FiberUpdatePriority lane)
        {
            var updates = Of(lane).Updates;
            if (!updates.Contains((fiber, lane))) updates.Add((fiber, lane));
        }

        internal void WaitFor(IFiberAsyncResource read, FiberUpdatePriority lane)
        {
            var waiting = Of(lane);
            waiting.DropDisposedReads();
            if (!waiting.Reads.Contains(read)) waiting.Reads.Add(read);
            if (!waiting.StoppedAt.Contains(read)) waiting.StoppedAt.Add(read);
        }

        internal bool Holds(ComponentFiber fiber) => Holds(_urgent, fiber) || Holds(_transition, fiber) || Holds(_deferred, fiber);

        internal bool HoldsUrgent(ComponentFiber fiber) => HoldsBeside(fiber, FiberUpdatePriority.Normal);

        // An update of the fiber's in any lane that waits with this one.
        internal bool HoldsBeside(ComponentFiber fiber, FiberUpdatePriority lane) => Holds(Of(lane), fiber);

        internal bool Holds(ComponentFiber fiber, FiberUpdatePriority lane)
            => Of(lane).Updates.Contains((fiber, lane));

        private static bool Holds(Waiting waiting, ComponentFiber fiber)
        {
            foreach (var (held, _) in waiting.Updates)
            {
                if (ReferenceEquals(held, fiber)) return true;
            }
            return false;
        }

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

        // Each kind apart: a read retries the updates of the kind of render that stopped at it.
        internal void ReleaseSettled()
        {
            if (TakeSettled(_urgent)) Release(_urgent);
            if (TakeSettled(_transition)) Release(_transition);
            if (TakeSettled(_deferred)) Release(_deferred);
        }

        private static bool TakeSettled(Waiting waiting)
            => waiting.Reads.RemoveAll(static read => read.Status != FiberAsyncResourceStatus.Pending) > 0;

        private static void Release(Waiting waiting)
        {
            waiting.StoppedAt.Clear();
            if (waiting.Updates.Count == 0) return;
            var updates = waiting.Updates.ToArray();
            waiting.Updates.Clear();
            foreach (var (fiber, lane) in updates)
            {
                if (!fiber.IsDisposed && fiber.IsMounted) FiberWorkLoop.Enrol(fiber, lane);
            }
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
                }
            }
            if (waiting.Updates.Count == 0) waiting.StoppedAt.Clear();
        }

        internal void Forget(ComponentFiber fiber)
        {
            Forget(_urgent.Updates, fiber);
            Forget(_transition.Updates, fiber);
            Forget(_deferred.Updates, fiber);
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
