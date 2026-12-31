#nullable enable
using System.Collections.Generic;

namespace Velvet
{
    // The updates of the waves a suspend gave up, which wait as React's suspended lanes do: for a read one of those
    // waves stopped at to settle, or for any update made outside a render. Urgent and Normal render together, so they
    // wait together; a transition waits apart from them.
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
        // The updates of a hidden V.Activity whose render suspended. No other update has React render those again.
        private readonly Waiting _hidden = new();

        private Waiting Of(bool inTransition) => inTransition ? _transition : _urgent;

        internal void Hold(ComponentFiber fiber, FiberUpdatePriority lane)
        {
            var updates = Of(lane == FiberUpdatePriority.Transition).Updates;
            if (!updates.Contains((fiber, lane))) updates.Add((fiber, lane));
        }

        internal void HoldHidden(ComponentFiber fiber, FiberUpdatePriority lane)
        {
            if (!_hidden.Updates.Contains((fiber, lane))) _hidden.Updates.Add((fiber, lane));
        }

        internal void WaitFor(IFiberAsyncResource read, bool inTransition) => WaitFor(Of(inTransition), read);

        internal void WaitForHidden(IFiberAsyncResource read) => WaitFor(_hidden, read);

        private static void WaitFor(Waiting waiting, IFiberAsyncResource read)
        {
            waiting.DropDisposedReads();
            if (!waiting.Reads.Contains(read)) waiting.Reads.Add(read);
            if (!waiting.StoppedAt.Contains(read)) waiting.StoppedAt.Add(read);
        }

        internal bool Holds(ComponentFiber fiber) => Holds(_urgent, fiber) || Holds(_transition, fiber) || Holds(_hidden, fiber);

        internal bool HoldsUrgent(ComponentFiber fiber) => Holds(fiber, inTransition: false);

        internal bool Holds(ComponentFiber fiber, bool inTransition) => Holds(Of(inTransition), fiber);

        internal bool Holds(ComponentFiber fiber, FiberUpdatePriority lane)
            => Of(lane == FiberUpdatePriority.Transition).Updates.Contains((fiber, lane)) || _hidden.Updates.Contains((fiber, lane));

        private static bool Holds(Waiting waiting, ComponentFiber fiber)
        {
            foreach (var (held, _) in waiting.Updates)
            {
                if (ReferenceEquals(held, fiber)) return true;
            }
            return false;
        }

        // Whether a transition waits for a read of the fiber's.
        internal bool TransitionWaitsForAReadOf(ComponentFiber fiber)
        {
            foreach (var read in _transition.StoppedAt)
            {
                if (fiber.HoldsAsync(read)) return true;
            }
            return false;
        }

        internal void Release()
        {
            Release(_urgent);
            Release(_transition);
        }

        // Those of one hidden V.Activity, for a render of it that takes up all it holds.
        internal void ReleaseHidden(ComponentFiber activity, bool withItself = true)
        {
            var held = _hidden.Updates.FindAll(update => (withItself || !ReferenceEquals(update.Fiber, activity))
                && ReferenceEquals(HiddenActivities.InnermostHiding(update.Fiber), activity));
            if (held.Count == 0) return;
            _hidden.Updates.RemoveAll(held.Contains);
            foreach (var (fiber, lane) in held)
            {
                if (!fiber.IsDisposed && fiber.IsMounted) FiberWorkLoop.Enrol(fiber, lane);
            }
        }

        // Urgent and transition apart: a read retries the updates of the kind of render that stopped at it.
        internal void ReleaseSettled()
        {
            if (TakeSettled(_urgent)) Release(_urgent);
            if (TakeSettled(_transition)) Release(_transition);
            if (TakeSettled(_hidden)) Release(_hidden);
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
        internal void Settle(ComponentFiber fiber, bool transitionRender)
        {
            Settle(_urgent, fiber, !transitionRender);
            Settle(_transition, fiber, transitionRender);
            Settle(_hidden, fiber, rendered: true);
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
            Forget(_hidden.Updates, fiber);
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
