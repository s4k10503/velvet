#nullable enable

namespace Velvet
{
    // The parts one instance's update is written in, its children's writes between the first and the second.
    internal enum HostUpdateStep : byte
    {
        BeforeChildren,
        AfterChildren,

        // What reads descendants whose own updates the pass recorded.
        Tail,
    }

    // What a host is handed to write an update or finish a creation: the instance, the nodes it was diffed between, and
    // what the host itself kept in the walk. A creation has no old node, and a tail whose nodes did not change neither.
    internal readonly struct HostUpdate
    {
        internal HostUpdate(HostInstance instance, VNode? oldNode, VNode? newNode, object? payload = null)
        {
            Instance = instance;
            OldNode = oldNode;
            NewNode = newNode;
            Payload = payload;
        }

        internal HostInstance Instance { get; }
        internal VNode? OldNode { get; }
        internal VNode? NewNode { get; }
        internal object? Payload { get; }
    }
}
