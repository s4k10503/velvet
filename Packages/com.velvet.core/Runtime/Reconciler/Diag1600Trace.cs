using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Velvet
{
    // Temporary trace for diagnosing a deletion that vanishes between the walk and the apply.
    // Enabled only by the diagnostic cases that read it; every production caller passes through Add.
    // Diagnostic CI re-trigger marker.
    internal static class Diag1600Trace
    {
        internal static bool Enabled;
        internal static readonly List<string> Entries = new();

        internal static void Add(string entry)
        {
            if (Enabled) Entries.Add(entry);
        }

        internal static int Id(object? value) => value == null ? 0 : RuntimeHelpers.GetHashCode(value);

        private static int s_nextLifecycle;
        private static readonly Dictionary<object, int> s_lifecycleByInstance = new();

        internal static int BeginLifecycle(object value)
        {
            var lifecycle = ++s_nextLifecycle;
            s_lifecycleByInstance[value] = lifecycle;
            return lifecycle;
        }

        internal static int LifecycleOf(object value) =>
            s_lifecycleByInstance.TryGetValue(value, out var lifecycle) ? lifecycle : 0;

        internal static int Count<T>(System.Collections.Generic.ICollection<T>? values) => values?.Count ?? -1;

        internal static int StepsCount(List<PreOrderTeardown.Step>? steps) => steps?.Count ?? -1;

        internal static string FiberSteps(List<PreOrderTeardown.Step>? steps)
        {
            if (steps == null) return "null";
            var ids = new List<string>();
            foreach (var step in steps)
            {
                if (step.Fiber != null) ids.Add(Id(step.Fiber).ToString());
            }
            return string.Join(",", ids);
        }
    }
}
