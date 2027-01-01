using System.Collections.Generic;

namespace Velvet
{
    // The children of containers, each container read once while the cache is held, so a pass resolving many slots or
    // positions in one container reads it once rather than once per question. The slot-th entry of a container's list
    // is the child LogicalChildSlots.TryGetPhysical finds at that slot, and a child's index and slot are what
    // VisualElement.IndexOf and ChildListWrites.ToLogical give for it. Every answer is the container as the cache
    // first read it: a change made to its children while the cache is held, by a callback the pass runs, is not seen.
    internal sealed class RenderedChildrenCache
    {
        private readonly Dictionary<HostInstance, List<HostInstance>> _of = new();
        private readonly Dictionary<(HostInstance Container, HostInstance Child), (int Index, int Slot)> _positionOf = new();
        private readonly Stack<List<HostInstance>> _spare = new();
        private readonly List<HostInstance> _read = new();

        internal void Clear()
        {
            foreach (var list in _of.Values)
            {
                list.Clear();
                _spare.Push(list);
            }
            _of.Clear();
            _positionOf.Clear();
        }

        // The children that hold a logical slot, in slot order.
        internal List<HostInstance> Of(ChildListWrites lists, HostInstance container)
        {
            if (_of.TryGetValue(container, out var rendered)) return rendered;
            rendered = _spare.Count > 0 ? _spare.Pop() : new List<HostInstance>();
            var portal = container.Value as PortalContainer;
            if (portal != null)
            {
                lists.RowsOf(portal, _read);
                rendered.AddRange(_read);
            }
            else
            {
                lists.PhysicalRange(container, 0, lists.ChildCount(container), _read);
                lists.Rows(container, 0, int.MaxValue, rendered);
            }
            var slot = 0;
            for (var i = 0; i < _read.Count; i++)
            {
                var child = _read[i];
                _positionOf[(container, child)] = (i, slot);
                if (slot < rendered.Count && rendered[slot] == child) slot++;
            }
            _of[container] = rendered;
            _read.Clear();
            return rendered;
        }

        // container.IndexOf(child): -1 where container does not list the child.
        internal int IndexIn(ChildListWrites lists, HostInstance container, HostInstance child)
        {
            Of(lists, container);
            return _positionOf.TryGetValue((container, child), out var position) ? position.Index : -1;
        }

        // ChildListWrites.ToLogical(container, container.IndexOf(child)): 0 where container does not list the child.
        internal int SlotIn(ChildListWrites lists, HostInstance container, HostInstance child)
        {
            Of(lists, container);
            return _positionOf.TryGetValue((container, child), out var position) ? position.Slot : 0;
        }
    }
}
