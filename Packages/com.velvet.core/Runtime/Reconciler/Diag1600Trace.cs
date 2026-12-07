using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Velvet
{
    // Temporary trace for diagnosing a deletion that vanishes between the walk and the apply.
    // Enabled only by the diagnostic cases that read it; every production caller passes through Add.
    internal static class Diag1600Trace
    {
        internal static bool Enabled;
        internal static readonly List<string> Entries = new();

        internal static void Add(string entry)
        {
            if (Enabled) Entries.Add(entry);
        }

        internal static int Id(object? value) => value == null ? 0 : RuntimeHelpers.GetHashCode(value);

        internal static string FiberSteps(List<PreOrderTeardown.Step> steps)
        {
            var ids = new List<string>();
            foreach (var step in steps)
            {
                if (step.Fiber != null) ids.Add(Id(step.Fiber).ToString());
            }
            return string.Join(",", ids);
        }
    }
}
