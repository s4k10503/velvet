#nullable enable
using UnityEngine.UIElements;

namespace Velvet
{
    // The UI Toolkit host's side of a HostInstance: the element it stands for.
    internal static class HostInstanceExtensions
    {
        internal static HostInstance AsInstance(this VisualElement? element) => new(element);

        internal static VisualElement Element(this HostInstance instance) => (VisualElement)instance.Value!;

        internal static VisualElement? ElementOrNull(this HostInstance instance) => (VisualElement?)instance.Value;
    }
}
