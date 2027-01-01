#nullable enable
using System.Runtime.CompilerServices;

namespace Velvet
{
    // The instances a Suspense (GeneralPathReconciler.SetPrimaryHidden) or a V.Activity (HideActivityRows) keeps hidden,
    // which the host shows as hidden (HostConfig.SetHidden). Held weakly: an instance dropped while hidden leaves with its entry, and the host forgets one
    // it hands out again.
    internal static class HiddenInstances
    {
        private static readonly object s_marked = new();
        private static readonly ConditionalWeakTable<object, object> s_hidden = new();

        // The instances SuspenseOffscreenCommit hides once the cleanups ahead of its hide have run. Forget drops the
        // hold of one the host took back meanwhile, so the hide does not reach the instance's next consumer.
        private static readonly ConditionalWeakTable<object, object> s_heldForHide = new();

        internal static bool IsHidden(HostInstance instance) => s_hidden.TryGetValue(instance.Value!, out _);

        // As the walk under way leaves it, which the commit has still to write.
        internal static bool IsHiddenInTheWalk(HostInstance instance)
            => ChildListWrites.HideDecided(instance) ?? IsHidden(instance);

        internal static void HoldForHide(HostInstance instance) => s_heldForHide.GetValue(instance.Value!, _ => s_marked);

        internal static bool IsHeldForHide(HostInstance instance) => s_heldForHide.TryGetValue(instance.Value!, out _);

        internal static void HideHeld(HostConfig host, HostInstance instance)
        {
            if (!s_heldForHide.Remove(instance.Value!) || IsHidden(instance)) return;
            s_hidden.Add(instance.Value!, s_marked);
            host.SetHidden(instance, true);
        }

        internal static void Reveal(HostConfig host, HostInstance instance)
        {
            // MUTANT_SURVIVES(unreachable, line removed): Reveal's one caller, SuspenseOffscreenCommit.Show, reveals after its own HideHeld took every hold it placed, so a hold here is an enclosing commit's, and the commit a hide's cleanup nests is an error boundary's swap, which unmounts the rows it replaces rather than revealing one.
            s_heldForHide.Remove(instance.Value!);
            if (s_hidden.Remove(instance.Value!)) host.SetHidden(instance, false);
        }

        internal static void Forget(HostInstance instance)
        {
            s_hidden.Remove(instance.Value!);
            s_heldForHide.Remove(instance.Value!);
        }
    }
}
