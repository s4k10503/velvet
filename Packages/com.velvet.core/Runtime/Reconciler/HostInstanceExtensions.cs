#nullable enable
using UnityEngine.UIElements;

namespace Velvet
{
    // The UI Toolkit host's side of a HostInstance: the element it stands for.
    internal static class HostInstanceExtensions
    {
        internal static HostInstance AsInstance(this VisualElement? element) => new(element);

        internal static VisualElement Element(this HostInstance instance) => (VisualElement)instance.Value!;

        // Null too on a host whose instances are no elements.
        internal static VisualElement? ElementOrNull(this HostInstance instance) => instance.Value as VisualElement;
    }
}
