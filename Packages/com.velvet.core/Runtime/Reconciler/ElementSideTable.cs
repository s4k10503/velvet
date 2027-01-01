#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // One record for each element that has an entry in the tables enrolled here: where in each table its entry is, and
    // which of them hold one, so that an element's teardown visits those alone.
    internal sealed class ElementSideTables
    {
        // One bit of a mask each.
        private const int Capacity = 64;

        private readonly List<IElementSideTable> _tables = new(Capacity);
        private readonly Dictionary<VisualElement, int> _records = new();
        private readonly Stack<int> _free = new();
        // Per record, a bit for each table that holds an entry, and a run of _tables.Count places, each one past the entry
        // in that table and zero where it holds none.
        private ulong[] _held = Array.Empty<ulong>();
        private int[] _places = Array.Empty<int>();
        private int _made;

        internal void Enroll(IElementSideTable table)
        {
            if (_tables.Count == Capacity)
            {
                throw new InvalidOperationException($"a context sweeps at most {Capacity} side tables");
            }
            if (_made > 0) throw new InvalidOperationException("a table is enrolled ahead of the first record");
            table.Enroll(this, _tables.Count);
            _tables.Add(table);
        }

        // The place of element's entry in the table, or -1.
        internal int Find(VisualElement element, int table)
            => _records.TryGetValue(element, out var record) ? _places[record * _tables.Count + table] - 1 : -1;

        internal void Mark(VisualElement element, int table, int place)
        {
            if (!_records.TryGetValue(element, out var record))
            {
                record = _free.Count > 0 ? _free.Pop() : Make();
                _records.Add(element, record);
            }
            _held[record] |= 1UL << table;
            _places[record * _tables.Count + table] = place + 1;
        }

        private int Make()
        {
            if (_made == _held.Length)
            {
                var records = Math.Max(16, _made * 2);
                Array.Resize(ref _held, records);
                Array.Resize(ref _places, records * _tables.Count);
            }
            return _made++;
        }

        // For an entry the table holds.
        internal void Unmark(VisualElement element, int table)
        {
            var record = _records[element];
            _places[record * _tables.Count + table] = 0;
            _held[record] &= ~(1UL << table);
            if (_held[record] == 0) Release(element, record);
        }

        private void Release(VisualElement element, int record)
        {
            _records.Remove(element);
            _free.Push(record);
        }

        internal void Sweep(VisualElement element)
        {
            if (!_records.TryGetValue(element, out var record)) return;
            var mask = _held[record];
            for (var i = 0; mask != 0; i++, mask >>= 1)
            {
                if ((mask & 1) == 0) continue;
                ref var place = ref _places[record * _tables.Count + i];
                _tables[i].Dropping(element);
                _tables[i].Drop(place - 1);
                place = 0;
                _tables[i].Dropped(element);
            }
            _held[record] = 0;
            Release(element, record);
        }

        internal void Clear()
        {
            foreach (var table in _tables) table.DropAll();
            _records.Clear();
            _free.Clear();
            Array.Clear(_held, 0, _made);
            Array.Clear(_places, 0, _made * _tables.Count);
            _made = 0;
        }
    }

    internal interface IElementSideTable
    {
        void Enroll(ElementSideTables owner, int index);

        // Around the write of a Drop, for the log of a walk that can be taken back.
        void Dropping(VisualElement element);

        void Dropped(VisualElement element);

        // Drop and DropAll leave the owner's record to the owner, which is what calls them.
        void Drop(int place);

        void DropAll();
    }

    // A table keyed by element whose entries are found through the record the ElementSideTables it is enrolled in keeps
    // for the element, so that no write site can leave an entry the sweep does not know of. One enrolled nowhere keeps
    // the records of its own. It logs what a walk writes into it, as a WalkTable does.
    //
    // An entry keeps its place until it goes, and a new one takes the last place given up, so an enumeration passes over
    // what is removed during it and nothing else.
    internal sealed class ElementSideTable<TValue> : IElementSideTable, IWalkLogged<VisualElement, TValue>,
        IEnumerable<KeyValuePair<VisualElement, TValue>>, IDictionary
    {
        private ElementSideTables? _owner;
        private int _index;
        // A place given up has a null key.
        private VisualElement?[] _keys = Array.Empty<VisualElement?>();
        private TValue[] _values = Array.Empty<TValue>();
        private readonly Stack<int> _free = new();
        private int _used;
        // Null until a walk writes the table, so that mounting a root makes no log for a table no walk writes.
        private WalkLog<VisualElement, TValue>? _log;

        private ElementSideTables Owner
        {
            get
            {
                if (_owner == null) new ElementSideTables().Enroll(this);
                return _owner!;
            }
        }

        public int Count => _used - _free.Count;

        public KeyView Keys => new(this);

        public TValue this[VisualElement element]
        {
            get => TryGetValue(element, out var value) ? value : throw new KeyNotFoundException();
            set
            {
                Writing(element);
                Put(element, value);
                _log?.Wrote(element);
            }
        }

        private void Writing(VisualElement element)
        {
            if (_log == null && ChildListWrites.UndoablePass == null) return;
            (_log ??= new WalkLog<VisualElement, TValue>(this)).Writing(element);
        }

        private void Put(VisualElement element, TValue value)
        {
            var place = Owner.Find(element, _index);
            if (place < 0)
            {
                place = _free.Count > 0 ? _free.Pop() : Make();
                _keys[place] = element;
                Owner.Mark(element, _index, place);
            }
            _values[place] = value;
        }

        private int Make()
        {
            if (_used == _keys.Length)
            {
                var places = Math.Max(4, _used * 2);
                Array.Resize(ref _keys, places);
                Array.Resize(ref _values, places);
            }
            return _used++;
        }

        public void Add(VisualElement element, TValue value)
        {
            if (!TryAdd(element, value)) throw new ArgumentException("the element has an entry already", nameof(element));
        }

        public bool TryAdd(VisualElement element, TValue value)
        {
            if (ContainsKey(element)) return false;
            this[element] = value;
            return true;
        }

        public bool Remove(VisualElement element) => Remove(element, out _);

        public bool Remove(VisualElement element, out TValue value)
        {
            var place = Owner.Find(element, _index);
            if (place < 0)
            {
                value = default!;
                return false;
            }
            value = _values[place];
            Writing(element);
            Give(element, place);
            _log?.Wrote(element);
            return true;
        }

        private void Give(VisualElement element, int place)
        {
            Drop(place);
            Owner.Unmark(element, _index);
        }

        private void Drop(int place)
        {
            _keys[place] = null;
            _values[place] = default!;
            _free.Push(place);
        }

        // For the end of the context, which leaves no pass to go back to.
        public void Clear()
        {
            foreach (var element in Keys) Owner.Unmark(element, _index);
            DropAll();
        }

        private void DropAll()
        {
            Array.Clear(_keys, 0, _used);
            Array.Clear(_values, 0, _used);
            _free.Clear();
            _used = 0;
        }

        public bool ContainsKey(VisualElement element) => Owner.Find(element, _index) >= 0;

        public bool TryGetValue(VisualElement element, out TValue value)
        {
            var place = Owner.Find(element, _index);
            value = place >= 0 ? _values[place] : default!;
            return place >= 0;
        }

        public TValue? GetValueOrDefault(VisualElement element) => TryGetValue(element, out var value) ? value : default;

        void IElementSideTable.Enroll(ElementSideTables owner, int index) => (_owner, _index) = (owner, index);

        void IElementSideTable.Dropping(VisualElement element) => Writing(element);

        void IElementSideTable.Dropped(VisualElement element) => _log?.Wrote(element);

        void IElementSideTable.Drop(int place) => Drop(place);

        void IElementSideTable.DropAll() => DropAll();

        bool IWalkLogged<VisualElement, TValue>.Read(VisualElement element, out TValue value) => TryGetValue(element, out value);

        void IWalkLogged<VisualElement, TValue>.Write(VisualElement element, bool has, TValue value)
        {
            if (has) Put(element, value);
            else if (Owner.Find(element, _index) is var place and >= 0) Give(element, place);
        }

        public Enumerator GetEnumerator() => new(this);

        IEnumerator<KeyValuePair<VisualElement, TValue>> IEnumerable<KeyValuePair<VisualElement, TValue>>.GetEnumerator()
            => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        // The non-generic view, for a reader that walks every table without knowing its value type: of the entries as
        // they stand, but for its writes.
        private IDictionary Copy
        {
            get
            {
                var copy = new Dictionary<VisualElement, TValue>();
                foreach (var (element, value) in this) copy.Add(element, value);
                return copy;
            }
        }

        object? IDictionary.this[object key]
        {
            get => TryGetValue((VisualElement)key, out var value) ? value : null;
            set => this[(VisualElement)key] = (TValue)value!;
        }

        bool IDictionary.Contains(object key) => ContainsKey((VisualElement)key);

        void IDictionary.Add(object key, object? value) => Add((VisualElement)key, (TValue)value!);

        void IDictionary.Remove(object key) => Remove((VisualElement)key);

        IDictionaryEnumerator IDictionary.GetEnumerator() => Copy.GetEnumerator();

        ICollection IDictionary.Keys => Copy.Keys;

        ICollection IDictionary.Values => Copy.Values;

        bool IDictionary.IsFixedSize => false;

        bool IDictionary.IsReadOnly => false;

        void ICollection.CopyTo(Array array, int index) => Copy.CopyTo(array, index);

        bool ICollection.IsSynchronized => false;

        object ICollection.SyncRoot => this;

        internal struct Enumerator : IEnumerator<KeyValuePair<VisualElement, TValue>>
        {
            private readonly ElementSideTable<TValue> _table;
            private int _place;

            internal Enumerator(ElementSideTable<TValue> table) => (_table, _place) = (table, -1);

            public readonly KeyValuePair<VisualElement, TValue> Current => new(_table._keys[_place]!, _table._values[_place]);

            readonly object IEnumerator.Current => Current;

            public bool MoveNext()
            {
                while (++_place < _table._used)
                {
                    if (_table._keys[_place] != null) return true;
                }
                return false;
            }

            public void Reset() => _place = -1;

            public readonly void Dispose()
            {
            }
        }

        internal readonly struct KeyView : IEnumerable<VisualElement>
        {
            private readonly ElementSideTable<TValue> _table;

            internal KeyView(ElementSideTable<TValue> table) => _table = table;

            public KeyEnumerator GetEnumerator() => new(_table);

            IEnumerator<VisualElement> IEnumerable<VisualElement>.GetEnumerator() => GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        internal struct KeyEnumerator : IEnumerator<VisualElement>
        {
            private Enumerator _entries;

            internal KeyEnumerator(ElementSideTable<TValue> table) => _entries = table.GetEnumerator();

            public readonly VisualElement Current => _entries.Current.Key;

            readonly object IEnumerator.Current => Current;

            public bool MoveNext() => _entries.MoveNext();

            public void Reset() => _entries.Reset();

            public readonly void Dispose()
            {
            }
        }
    }
}
