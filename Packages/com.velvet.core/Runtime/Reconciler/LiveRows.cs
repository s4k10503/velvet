#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The host's row reads for the row model and the walk, which are still written on elements.
    internal static class LiveRows
    {
        private static readonly HostConfig s_host = UIToolkitHost.Instance;

        internal static int Count(VisualElement container) => s_host.RowCount(container.AsInstance());

        internal static VisualElement At(VisualElement container, int index)
            => s_host.RowAt(container.AsInstance(), index).Element();

        internal static VisualElement? ParentOf(VisualElement element) => s_host.ParentOf(element.AsInstance()).ElementOrNull();

        internal static ComponentFiber? OwnerOf(VisualElement? element) => OwnerOf(element.AsInstance());

        internal static ComponentFiber? OwnerOf(HostInstance instance) => instance.IsNone ? null : s_host.OwnerOf(instance);

        internal static int IndexOf(VisualElement container, VisualElement element)
        {
            var count = Count(container);
            for (var i = 0; i < count; i++)
            {
                if (ReferenceEquals(At(container, i), element)) return i;
            }
            return -1;
        }

        internal static IEnumerable<VisualElement> Of(VisualElement container)
        {
            for (var i = 0; i < Count(container); i++) yield return At(container, i);
        }
    }
}
