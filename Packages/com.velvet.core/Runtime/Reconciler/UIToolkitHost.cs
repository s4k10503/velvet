#nullable enable

namespace Velvet
{
    internal sealed class UIToolkitHost : HostConfig
    {
        internal static readonly UIToolkitHost Instance = new();

        private UIToolkitHost()
        {
        }

        internal override int RowCount(HostInstance parent) => parent.Element().hierarchy.childCount;

        internal override HostInstance RowAt(HostInstance parent, int index) => parent.Element().hierarchy[index].AsInstance();

        internal override HostInstance ParentOf(HostInstance instance) => instance.Element().hierarchy.parent.AsInstance();

        // Null too where the application wrote a value of its own over the fiber FiberNodeFactory left.
        internal override ComponentFiber? OwnerOf(HostInstance instance) => instance.Element().userData as ComponentFiber;
    }
}
