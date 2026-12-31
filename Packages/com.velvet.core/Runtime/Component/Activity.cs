#nullable enable

namespace Velvet
{
    internal static class Activity
    {
        public sealed record Props(ActivityMode Mode, VNode?[] Children);

        [Component(Compiler = false)]
        public static VNode Render(Props props)
        {
            var fiber = FiberAmbientStack.Current!;
            // Its children wait for the hidden tier, and it shows until then what it last rendered.
            return props.Mode == ActivityMode.Hidden && !fiber.Reconciler!.Context.BatchScheduler.RendersHiddenTier
                ? V.Fragment(fiber.PreviousTree)
                : V.Fragment(props.Children);
        }
    }
}
