#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The tables an element's teardown sweeps, and for each element the ones holding an entry for it, so that the
    // sweep visits those alone.
    internal sealed class ElementSideTables
    {
        // One bit of a mask each.
        private const int Capacity = 64;

        private readonly List<IElementSideTable> _tables = new(Capacity);
        private readonly Dictionary<VisualElement, ulong> _held = new();

        internal void Enroll(IElementSideTable table)
        {
            if (_tables.Count == Capacity)
            {
                throw new InvalidOperationException($"a context sweeps at most {Capacity} side tables");
            }
            table.Enroll(this, 1UL << _tables.Count);
            _tables.Add(table);
        }

        internal void Mark(VisualElement element, ulong bit)
        {
            _held.TryGetValue(element, out var mask);
            _held[element] = mask | bit;
        }

        // Called only for an entry a table has just given up, which Mark recorded.
        internal void Unmark(VisualElement element, ulong bit)
        {
            var mask = _held[element] & ~bit;
            if (mask == 0) _held.Remove(element);
            else _held[element] = mask;
        }

        internal void Sweep(VisualElement element)
        {
            if (!_held.Remove(element, out var mask)) return;
            for (var i = 0; mask != 0; i++, mask >>= 1)
            {
                if ((mask & 1) != 0) _tables[i].Drop(element);
            }
        }

        internal void Clear()
        {
            foreach (var table in _tables) table.DropAll();
            _held.Clear();
        }
    }

    internal interface IElementSideTable
    {
        void Enroll(ElementSideTables owner, ulong bit);

        // Drop and DropAll leave the owner's record to the owner, which is what calls them.
        void Drop(VisualElement element);

        void DropAll();
    }

    // A table keyed by element that tells the ElementSideTables it is enrolled in of each element it takes in or
    // gives up, so that no write site can leave an entry the sweep does not know of. One enrolled nowhere is a
    // WalkTable alone.
    internal sealed class ElementSideTable<TValue> : WalkTable<VisualElement, TValue>, IElementSideTable
    {
        private ElementSideTables? _owner;
        private ulong _bit;

        protected override void Added(VisualElement element) => _owner?.Mark(element, _bit);

        protected override void Removed(VisualElement element) => _owner?.Unmark(element, _bit);

        public override void Clear()
        {
            if (_owner != null)
            {
                foreach (var element in Keys) _owner.Unmark(element, _bit);
            }
            base.Clear();
        }

        void IElementSideTable.Enroll(ElementSideTables owner, ulong bit)
        {
            _owner = owner;
            _bit = bit;
        }

        void IElementSideTable.Drop(VisualElement element) => Drop(element);

        void IElementSideTable.DropAll() => base.Clear();
    }
}
