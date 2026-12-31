#nullable enable

namespace Velvet
{
    // What the render core asks of the host it renders into. The UI Toolkit implementation is UIToolkitHost;
    // HostRowReadBoundaryTests fails when a core type it names reads a child list, a parent or an owner itself.
    internal abstract class HostConfig
    {
        // The children the host holds under parent, whoever put them there.
        internal abstract int RowCount(HostInstance parent);

        internal abstract HostInstance RowAt(HostInstance parent, int index);

        // None for an instance that is a child of nothing.
        internal abstract HostInstance ParentOf(HostInstance instance);

        // The fiber that was rendering where the core made the instance, null for one the application made.
        internal abstract ComponentFiber? OwnerOf(HostInstance instance);
    }
}
