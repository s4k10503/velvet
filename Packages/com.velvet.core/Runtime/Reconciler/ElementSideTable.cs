#nullable enable
using System;
using System.Collections;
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

    // A dictionary keyed by element that tells the ElementSideTables it is enrolled in of each element it takes in or
    // gives up, so that no write site can leave an entry the sweep does not know of. A table enrolled nowhere is a
    // dictionary alone.
    internal sealed class ElementSideTable<TValue> : IElementSideTable, IWalkLogged<VisualElement, TValue>,
        IReadOnlyDictionary<VisualElement, TValue>, IDictionary
    {
        private readonly Dictionary<VisualElement, TValue> _map = new();
        private readonly WalkLog<VisualElement, TValue> _log;
        private ElementSideTables? _owner;
        private ulong _bit;

        internal ElementSideTable() => _log = new WalkLog<VisualElement, TValue>(this);

        public int Count => _map.Count;

        public Dictionary<VisualElement, TValue>.KeyCollection Keys => _map.Keys;

        public Dictionary<VisualElement, TValue>.ValueCollection Values => _map.Values;

        public TValue this[VisualElement element]
        {
            get => _map[element];
            set
            {
                _log.Writing(element);
                Put(element, value);
                _log.Wrote(element);
            }
        }

        private void Put(VisualElement element, TValue value)
        {
            var count = _map.Count;
            _map[element] = value;
            if (_map.Count != count) _owner?.Mark(element, _bit);
        }

        public void Add(VisualElement element, TValue value)
        {
            if (!TryAdd(element, value)) throw new ArgumentException("the element has an entry already", nameof(element));
        }

        public bool TryAdd(VisualElement element, TValue value)
        {
            if (_map.ContainsKey(element)) return false;
            this[element] = value;
            return true;
        }

        public bool Remove(VisualElement element) => Remove(element, out _);

        public bool Remove(VisualElement element, out TValue value)
        {
            if (!_map.ContainsKey(element))
            {
                value = default!;
                return false;
            }
            _log.Writing(element);
            _map.Remove(element, out value!);
            _owner?.Unmark(element, _bit);
            _log.Wrote(element);
            return true;
        }

        bool IWalkLogged<VisualElement, TValue>.Read(VisualElement element, out TValue value)
            => _map.TryGetValue(element, out value!);

        void IWalkLogged<VisualElement, TValue>.Write(VisualElement element, bool has, TValue value)
        {
            if (has) Put(element, value);
            else if (_map.Remove(element)) _owner?.Unmark(element, _bit);
        }

        public void Clear()
        {
            if (_owner != null)
            {
                foreach (var element in _map.Keys) _owner.Unmark(element, _bit);
            }
            _map.Clear();
        }

        public bool ContainsKey(VisualElement element) => _map.ContainsKey(element);

        public bool TryGetValue(VisualElement element, out TValue value) => _map.TryGetValue(element, out value!);

        public Dictionary<VisualElement, TValue>.Enumerator GetEnumerator() => _map.GetEnumerator();

        void IElementSideTable.Enroll(ElementSideTables owner, ulong bit)
        {
            _owner = owner;
            _bit = bit;
        }

        void IElementSideTable.Drop(VisualElement element)
        {
            _log.Writing(element);
            _map.Remove(element);
            _log.Wrote(element);
        }

        void IElementSideTable.DropAll() => _map.Clear();

        IEnumerable<VisualElement> IReadOnlyDictionary<VisualElement, TValue>.Keys => _map.Keys;

        IEnumerable<TValue> IReadOnlyDictionary<VisualElement, TValue>.Values => _map.Values;

        IEnumerator<KeyValuePair<VisualElement, TValue>> IEnumerable<KeyValuePair<VisualElement, TValue>>.GetEnumerator()
            => _map.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => _map.GetEnumerator();

        // The non-generic view, for a reader that walks every table without knowing its value type.
        object? IDictionary.this[object key]
        {
            get => ((IDictionary)_map)[key];
            set => this[(VisualElement)key] = (TValue)value!;
        }

        bool IDictionary.Contains(object key) => ((IDictionary)_map).Contains(key);

        void IDictionary.Add(object key, object? value) => Add((VisualElement)key, (TValue)value!);

        void IDictionary.Remove(object key) => Remove((VisualElement)key);

        IDictionaryEnumerator IDictionary.GetEnumerator() => ((IDictionary)_map).GetEnumerator();

        ICollection IDictionary.Keys => _map.Keys;

        ICollection IDictionary.Values => _map.Values;

        bool IDictionary.IsFixedSize => false;

        bool IDictionary.IsReadOnly => false;

        void ICollection.CopyTo(Array array, int index) => ((ICollection)_map).CopyTo(array, index);

        bool ICollection.IsSynchronized => false;

        object ICollection.SyncRoot => ((ICollection)_map).SyncRoot;
    }
}
