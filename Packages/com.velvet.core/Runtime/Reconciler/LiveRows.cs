#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The row reads of a UIToolkitHost, for the row model too: ChildListWrites is written on elements and is one for every
    // tree, since two trees can place rows into one container. Core code that has a context asks its HostConfig.
    internal static class LiveRows
    {
        internal static int Count(VisualElement container) => container.hierarchy.childCount;

        internal static VisualElement At(VisualElement container, int index) => container.hierarchy[index];

        internal static VisualElement? ParentOf(VisualElement element) => element.hierarchy.parent;

        // Null too where the application wrote a value of its own over the fiber FiberNodeFactory left.
        internal static ComponentFiber? OwnerOf(VisualElement element) => element.userData as ComponentFiber;

        internal static int IndexOf(VisualElement container, VisualElement element) => container.hierarchy.IndexOf(element);

        internal static IEnumerable<VisualElement> Of(VisualElement container) => container.hierarchy.Children();
    }
}
