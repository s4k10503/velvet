using System.Diagnostics;
using System.Reflection;

namespace Velvet.Tests
{
    // Reads and writes the timestamp a pending transition's expiry counts from, reflected so a fixture using it
    // compiles and runs against a tree without the field, which reads as no timestamp there.
    internal static class TransitionExpiry
    {
        // Makes the transition pending on fiber read as queued that many seconds ago.
        internal static void Age(ComponentFiber fiber, int seconds)
            => Field()?.SetValue(Lanes(fiber), Stopwatch.GetTimestamp() - seconds * Stopwatch.Frequency);

        internal static void Stamp(ComponentFiber fiber, long timestamp) => Field()?.SetValue(Lanes(fiber), timestamp);

        internal static long Read(ComponentFiber fiber) => (long?)Field()?.GetValue(Lanes(fiber)) ?? 0;

        private static FieldInfo Field()
            => typeof(ComponentFiber).Assembly.GetType("Velvet.LaneState")
                .GetField("TransitionPendingSince", BindingFlags.Instance | BindingFlags.Public);

        private static object Lanes(ComponentFiber fiber)
            => typeof(ComponentFiber).GetMethod("EnsureLanes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Invoke(fiber, null);
    }
}
