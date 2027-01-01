#nullable enable
using UnityEngine.UIElements;

namespace Velvet
{
    // A side table of the core's own, keyed by what the host made, whatever that is. Its entries leave with an element's
    // teardown, as ElementSideTable's do; an instance of another host has no teardown that sweeps.
    internal sealed class InstanceSideTable<TValue> : WalkTable<HostInstance, TValue>, IElementSideTable
    {
        private ElementSideTables? _owner;
        private ulong _bit;

        protected override void Added(HostInstance instance)
        {
            if (instance.ElementOrNull() is { } element) _owner?.Mark(element, _bit);
        }

        protected override void Removed(HostInstance instance)
        {
            if (instance.ElementOrNull() is { } element) _owner?.Unmark(element, _bit);
        }

        public override void Clear()
        {
            foreach (var instance in Keys) Removed(instance);
            base.Clear();
        }

        void IElementSideTable.Enroll(ElementSideTables owner, ulong bit)
        {
            _owner = owner;
            _bit = bit;
        }

        void IElementSideTable.Drop(VisualElement element) => Drop(element.AsInstance());

        void IElementSideTable.DropAll() => base.Clear();
    }
}
