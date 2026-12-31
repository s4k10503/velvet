#nullable enable

namespace Velvet
{
    internal static class Activity
    {
        public sealed record Props(ActivityMode Mode, VNode?[] Children);

        [Component(Compiler = false)]
        public static VNode Render(Props props) => V.Fragment(props.Children);
    }
}
