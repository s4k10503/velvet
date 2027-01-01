#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The tables an element's teardown sweeps, and for each element the ones holding an entry for it, so that the
    // sweep visits those alone.
    internal sealed class OldSideTables
    {
        // One bit of a mask each.
        private const int Capacity = 64;

        private readonly List<IOldSideTable> _tables = new(Capacity);
        private readonly Dictionary<VisualElement, ulong> _held = new();

        internal void Enroll(IOldSideTable table)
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

    internal interface IOldSideTable
    {
        void Enroll(OldSideTables owner, ulong bit);

        // Drop and DropAll leave the owner's record to the owner, which is what calls them.
        void Drop(VisualElement element);

        void DropAll();
    }

    // A table keyed by element that tells the OldSideTables it is enrolled in of each element it takes in or
    // gives up, so that no write site can leave an entry the sweep does not know of. One enrolled nowhere is a
    // WalkTable alone.
    internal sealed class OldSideTable<TValue> : OldWalkTable<VisualElement, TValue>, IOldSideTable
    {
        private OldSideTables? _owner;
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

        void IOldSideTable.Enroll(OldSideTables owner, ulong bit)
        {
            _owner = owner;
            _bit = bit;
        }

        void IOldSideTable.Drop(VisualElement element) => Drop(element);

        void IOldSideTable.DropAll() => base.Clear();
    }

    // A dictionary that logs what a walk writes into it.
    internal class OldWalkTable<TKey, TValue> : IWalkLogged<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>, IDictionary
        where TKey : notnull
    {
        private readonly Dictionary<TKey, TValue> _map = new();
        // Null until a walk writes the table, so that mounting a root makes no log for a table no walk writes.
        private WalkLog<TKey, TValue>? _log;

        private void Writing(TKey key)
        {
            if (_log == null && ChildListWrites.UndoablePass == null) return;
            (_log ??= new WalkLog<TKey, TValue>(this)).Writing(key);
        }

        public int Count => _map.Count;

        public Dictionary<TKey, TValue>.KeyCollection Keys => _map.Keys;

        public Dictionary<TKey, TValue>.ValueCollection Values => _map.Values;

        public TValue this[TKey key]
        {
            get => _map[key];
            set
            {
                Writing(key);
                Put(key, value);
                _log?.Wrote(key);
            }
        }

        // Called as a key comes into the table and as one leaves it, but for Drop and Clear.
        protected virtual void Added(TKey key)
        {
        }

        protected virtual void Removed(TKey key)
        {
        }

        // Called as the value at a key changes, the default standing for none, but for Drop and Clear.
        protected virtual void ValueChanged(TValue before, TValue after)
        {
        }

        private void Put(TKey key, TValue value)
        {
            var had = _map.TryGetValue(key, out var before);
            _map[key] = value;
            ValueChanged(before!, value);
            if (!had) Added(key);
        }

        public void Add(TKey key, TValue value)
        {
            if (!TryAdd(key, value)) throw new ArgumentException("the key has an entry already", nameof(key));
        }

        public bool TryAdd(TKey key, TValue value)
        {
            if (_map.ContainsKey(key)) return false;
            this[key] = value;
            return true;
        }

        public bool Remove(TKey key) => Remove(key, out _);

        public bool Remove(TKey key, out TValue value)
        {
            if (!_map.ContainsKey(key))
            {
                value = default!;
                return false;
            }
            Writing(key);
            _map.Remove(key, out value!);
            ValueChanged(value, default!);
            Removed(key);
            _log?.Wrote(key);
            return true;
        }

        protected void Drop(TKey key)
        {
            Writing(key);
            _map.Remove(key);
            _log?.Wrote(key);
        }

        // For the end of the context, which leaves no pass to go back to.
        public virtual void Clear() => _map.Clear();

        public bool ContainsKey(TKey key) => _map.ContainsKey(key);

        public bool ContainsValue(TValue value) => _map.ContainsValue(value);

        public bool TryGetValue(TKey key, out TValue value) => _map.TryGetValue(key, out value!);

        public Dictionary<TKey, TValue>.Enumerator GetEnumerator() => _map.GetEnumerator();

        bool IWalkLogged<TKey, TValue>.Read(TKey key, out TValue value) => _map.TryGetValue(key, out value!);

        void IWalkLogged<TKey, TValue>.Write(TKey key, bool has, TValue value)
        {
            if (has) Put(key, value);
            else if (_map.Remove(key, out var before))
            {
                ValueChanged(before, default!);
                Removed(key);
            }
        }

        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => _map.Keys;

        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => _map.Values;

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator()
            => _map.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => _map.GetEnumerator();

        // The non-generic view, for a reader that walks every table without knowing its value type.
        object? IDictionary.this[object key]
        {
            get => ((IDictionary)_map)[key];
            set => this[(TKey)key] = (TValue)value!;
        }

        bool IDictionary.Contains(object key) => ((IDictionary)_map).Contains(key);

        void IDictionary.Add(object key, object? value) => Add((TKey)key, (TValue)value!);

        void IDictionary.Remove(object key) => Remove((TKey)key);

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
