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
            internal readonly List<IFiberAsyncResource> Reads = new();
        }

        private readonly Waiting _urgent = new();
        private readonly Waiting _transition = new();

        private Waiting Of(bool inTransition) => inTransition ? _transition : _urgent;

        internal void Hold(ComponentFiber fiber, FiberUpdatePriority lane)
        {
            var updates = Of(lane == FiberUpdatePriority.Transition).Updates;
            if (!updates.Contains((fiber, lane))) updates.Add((fiber, lane));
        }

        internal void WaitFor(IFiberAsyncResource read, bool inTransition)
        {
            var reads = Of(inTransition).Reads;
            if (!reads.Contains(read)) reads.Add(read);
        }

        internal bool Holds(ComponentFiber fiber) => Holds(_urgent, fiber) || Holds(_transition, fiber);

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
            foreach (var read in _transition.Reads)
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

        // A read that settles retries only the updates that wait for it.
        internal void ReleaseSettled()
        {
            if (AnySettled(_urgent)) Release(_urgent);
            if (AnySettled(_transition)) Release(_transition);
        }

        private static bool AnySettled(Waiting waiting)
        {
            foreach (var read in waiting.Reads)
            {
                if (read.Status != FiberAsyncResourceStatus.Pending) return true;
            }
            return false;
        }

        private static void Release(Waiting waiting)
        {
            waiting.Reads.Clear();
            if (waiting.Updates.Count == 0) return;
            var updates = waiting.Updates.ToArray();
            waiting.Updates.Clear();
            foreach (var (fiber, lane) in updates)
            {
                if (!fiber.IsDisposed && fiber.IsMounted) FiberWorkLoop.Enrol(fiber, lane);
            }
        }

        internal void Forget(ComponentFiber fiber)
        {
            _urgent.Updates.RemoveAll(update => ReferenceEquals(update.Fiber, fiber));
            _transition.Updates.RemoveAll(update => ReferenceEquals(update.Fiber, fiber));
        }
    }
}
