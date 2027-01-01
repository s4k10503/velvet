#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // One record for each element, or each instance of a host that makes none, that has an entry in the tables enrolled
    // here: a chain naming each table that holds one and where in it the entry is, so that an element's teardown visits
    // those alone.
    internal sealed class ElementSideTables
    {
        private struct Link
        {
            internal int Table;
            // Where in the table the entry is, or -1 once Sweep has dropped it.
            internal int Place;
            // The next link of the element, or of those given up, or -1.
            internal int Next;
        }

        private readonly List<IElementSideTable> _tables = new();
        // The first link of each element, the same one for as long as it has an entry.
        private readonly Dictionary<object, int> _records = new();
        private Link[] _links = Array.Empty<Link>();
        private int _used;
        private int _free = -1;

        internal void Enroll(IElementSideTable table)
        {
            table.Enroll(this, _tables.Count);
            _tables.Add(table);
        }

        // The place of element's entry in the table, or -1.
        internal int Find(object element, int table)
        {
            if (!_records.TryGetValue(element, out var link)) return -1;
            for (; link >= 0; link = _links[link].Next)
            {
                if (_links[link].Table == table) return _links[link].Place;
            }
            return -1;
        }

        // For an entry the table has just taken in.
        internal void Mark(object element, int table, int place)
        {
            var made = Make();
            if (_records.TryGetValue(element, out var first))
            {
                _links[made] = new Link { Table = table, Place = place, Next = _links[first].Next };
                _links[first].Next = made;
                return;
            }
            _links[made] = new Link { Table = table, Place = place, Next = -1 };
            _records.Add(element, made);
        }

        private int Make()
        {
            if (_free >= 0)
            {
                var link = _free;
                _free = _links[link].Next;
                return link;
            }
            if (_used == _links.Length) Array.Resize(ref _links, Math.Max(16, _used * 2));
            return _used++;
        }

        private void Give(int link)
        {
            _links[link].Next = _free;
            _free = link;
        }

        // For an entry the table holds.
        internal void Unmark(object element, int table)
        {
            var link = _records[element];
            var next = _links[link].Next;
            if (_links[link].Table != table)
            {
                while (_links[next].Table != table) (link, next) = (next, _links[next].Next);
                _links[link].Next = _links[next].Next;
                Give(next);
            }
            else if (next >= 0)
            {
                _links[link] = _links[next];
                Give(next);
            }
            else
            {
                _records.Remove(element);
                Give(link);
            }
        }

        internal void Sweep(object element)
        {
            if (!_records.TryGetValue(element, out var first)) return;
            for (var link = first; link >= 0; link = _links[link].Next)
            {
                var table = _tables[_links[link].Table];
                table.Dropping(element);
                table.Drop(_links[link].Place);
                _links[link].Place = -1;
                table.Dropped(element);
            }
            _records.Remove(element);
            while (first >= 0)
            {
                var next = _links[first].Next;
                Give(first);
                first = next;
            }
        }

        internal void Clear()
        {
            foreach (var table in _tables) table.DropAll();
            _records.Clear();
            (_used, _free) = (0, -1);
        }
    }

    internal interface IElementSideTable
    {
        void Enroll(ElementSideTables owner, int index);

        // Around the write of a Drop, for the log of a walk that can be taken back.
        void Dropping(object element);

        void Dropped(object element);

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
    internal abstract class SideTable<TKey, TValue> : IElementSideTable, IWalkLogged<TKey, TValue>,
        IEnumerable<KeyValuePair<TKey, TValue>>, IDictionary where TKey : class
    {
        private ElementSideTables? _owner;
        private int _index;
        // A place given up has a null key.
        private TKey?[] _keys = Array.Empty<TKey?>();
        private TValue[] _values = Array.Empty<TValue>();
        private readonly Stack<int> _free = new();
        private int _used;
        // Null until a walk writes the table, so that mounting a root makes no log for a table no walk writes.
        private WalkLog<TKey, TValue>? _log;

        private ElementSideTables Owner
        {
            get
            {
                if (_owner == null) new ElementSideTables().Enroll(this);
                return _owner!;
            }
        }

        // A table that holds nothing is asked for every element of a page that does not use what it is for.
        private int PlaceOf(TKey element) => Count == 0 ? -1 : Owner.Find(element, _index);

        public int Count => _used - _free.Count;

        public KeyView Keys => new(this);

        public TValue this[TKey element]
        {
            get => TryGetValue(element, out var value) ? value : throw new KeyNotFoundException();
            set
            {
                Writing(element);
                Put(element, value);
                _log?.Wrote(element);
            }
        }

        private void Writing(TKey element)
        {
            if (_log == null && ChildListWrites.UndoablePass == null) return;
            (_log ??= new WalkLog<TKey, TValue>(this)).Writing(element);
        }

        private void Put(TKey element, TValue value)
        {
            var place = PlaceOf(element);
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

        public void Add(TKey element, TValue value)
        {
            if (!TryAdd(element, value)) throw new ArgumentException("the element has an entry already", nameof(element));
        }

        public bool TryAdd(TKey element, TValue value)
        {
            if (ContainsKey(element)) return false;
            this[element] = value;
            return true;
        }

        public bool Remove(TKey element) => Remove(element, out _);

        public bool Remove(TKey element, out TValue value)
        {
            var place = PlaceOf(element);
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

        private void Give(TKey element, int place)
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

        public bool ContainsKey(TKey element) => PlaceOf(element) >= 0;

        public bool TryGetValue(TKey element, out TValue value)
        {
            var place = PlaceOf(element);
            value = place >= 0 ? _values[place] : default!;
            return place >= 0;
        }

        public TValue? GetValueOrDefault(TKey element) => TryGetValue(element, out var value) ? value : default;

        void IElementSideTable.Enroll(ElementSideTables owner, int index) => (_owner, _index) = (owner, index);

        void IElementSideTable.Dropping(object element) => Writing((TKey)element);

        void IElementSideTable.Dropped(object element) => _log?.Wrote((TKey)element);

        void IElementSideTable.Drop(int place) => Drop(place);

        void IElementSideTable.DropAll() => DropAll();

        bool IWalkLogged<TKey, TValue>.Read(TKey element, out TValue value) => TryGetValue(element, out value);

        void IWalkLogged<TKey, TValue>.Write(TKey element, bool has, TValue value)
        {
            if (has) Put(element, value);
            else if (PlaceOf(element) is var place and >= 0) Give(element, place);
        }

        public Enumerator GetEnumerator() => new(this);

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator()
            => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        // The non-generic view, for a reader that walks every table without knowing its value type: of the entries as
        // they stand, but for its writes.
        private IDictionary Copy
        {
            get
            {
                var copy = new Dictionary<TKey, TValue>();
                foreach (var (element, value) in this) copy.Add(element, value);
                return copy;
            }
        }

        object? IDictionary.this[object key]
        {
            get => TryGetValue((TKey)key, out var value) ? value : null;
            set => this[(TKey)key] = (TValue)value!;
        }

        bool IDictionary.Contains(object key) => ContainsKey((TKey)key);

        void IDictionary.Add(object key, object? value) => Add((TKey)key, (TValue)value!);

        void IDictionary.Remove(object key) => Remove((TKey)key);

        IDictionaryEnumerator IDictionary.GetEnumerator() => Copy.GetEnumerator();

        ICollection IDictionary.Keys => Copy.Keys;

        ICollection IDictionary.Values => Copy.Values;

        bool IDictionary.IsFixedSize => false;

        bool IDictionary.IsReadOnly => false;

        void ICollection.CopyTo(Array array, int index) => Copy.CopyTo(array, index);

        bool ICollection.IsSynchronized => false;

        object ICollection.SyncRoot => this;

        internal struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
        {
            private readonly SideTable<TKey, TValue> _table;
            private int _place;

            internal Enumerator(SideTable<TKey, TValue> table) => (_table, _place) = (table, -1);

            public readonly KeyValuePair<TKey, TValue> Current => new(_table._keys[_place]!, _table._values[_place]);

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

        // No IEnumerable: handed on as one, a read of the keys would box the view and its enumerator.
        internal readonly struct KeyView
        {
            private readonly SideTable<TKey, TValue> _table;

            internal KeyView(SideTable<TKey, TValue> table) => _table = table;

            public KeyEnumerator GetEnumerator() => new(_table);
        }

        internal struct KeyEnumerator
        {
            private Enumerator _entries;

            internal KeyEnumerator(SideTable<TKey, TValue> table) => _entries = table.GetEnumerator();

            public readonly TKey Current => _entries.Current.Key;

            public bool MoveNext() => _entries.MoveNext();
        }
    }

    internal sealed class ElementSideTable<TValue> : SideTable<VisualElement, TValue>
    {
    }

    // A table of the core's own, keyed by what the host made, whatever that is.
    internal sealed class InstanceSideTable<TValue> : SideTable<object, TValue>
    {
        public TValue this[HostInstance instance]
        {
            set => this[instance.Value!] = value;
        }

        public bool TryAdd(HostInstance instance, TValue value) => TryAdd(instance.Value!, value);

        public bool Remove(HostInstance instance) => Remove(instance.Value!);

        public bool TryGetValue(HostInstance instance, out TValue value) => TryGetValue(instance.Value!, out value);
    }
}
