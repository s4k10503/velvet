namespace Velvet.Tests
{
    // Reads and writes the time a pending transition's expiry counts from.
    internal static class TransitionExpiry
    {
        // Makes the transition pending on fiber read as queued that many seconds ago.
        internal static void Age(ComponentFiber fiber, int seconds)
            => Stamp(fiber, PanelHostScheduler.Instance.Now - seconds * 1000.0);

        internal static void Stamp(ComponentFiber fiber, double time) => fiber.EnsureLanes().TransitionPendingSince = time;

        // Zero where nothing is pending.
        internal static double Read(ComponentFiber fiber) => fiber.Lanes?.TransitionPendingSince ?? 0;
    }
}
