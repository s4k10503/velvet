#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // What an element's teardown does with an entry, and where in the teardown (FiberElementCleaner). Tables of one stage
    // are released in the order they are enrolled.
    internal enum TeardownStage
    {
        // The entry is dropped, which is the whole of its teardown.
        Dropped,
        Variants,
        Layout,
        Paint,
        Drivers,
        DragAndDrop,
    }

    // One record for each element that has an entry in the tables enrolled here: a chain naming each table that holds one
    // and where in it the entry is, so that an element's teardown visits those alone.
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

        private readonly List<(IElementSideTable Table, TeardownStage Stage)> _tables = new();
        // The first link of each element.
        private readonly Dictionary<VisualElement, int> _records = new();
        private Link[] _links = Array.Empty<Link>();
        private int _used;
        private int _free = -1;
        // How many entries the tables of each stage hold between them.
        private readonly int[] _entries = new int[(int)TeardownStage.DragAndDrop + 1];

        internal void Enroll(IElementSideTable table)
        {
            table.Enroll(this, _tables.Count);
            _tables.Add((table, TeardownStage.Dropped));
        }

        // release undoes what an entry holds on its element, ahead of the entry's removal.
        internal void Enroll<TValue>(ElementSideTable<TValue> table, TeardownStage stage,
            Action<ReconcilerContext, VisualElement, TValue> release)
        {
            table.Enroll(this, _tables.Count, release);
            _tables.Add((table, stage));
        }

        // The place of element's entry in the table, or -1.
        internal int Find(VisualElement element, int table)
        {
            if (!_records.TryGetValue(element, out var link)) return -1;
            for (; link >= 0; link = _links[link].Next)
            {
                if (_links[link].Table == table) return _links[link].Place;
            }
            return -1;
        }

        // Where element's entry in the table is, for the table to write, or -1 for one this call made. The reference holds
        // until the next entry is made or given up.
        internal ref int Enter(VisualElement element, int table)
        {
            var next = -1;
            var recorded = _records.TryGetValue(element, out var first);
            if (recorded)
            {
                for (var link = first; link >= 0; link = _links[link].Next)
                {
                    if (_links[link].Table == table) return ref _links[link].Place;
                }
                next = _links[first].Next;
            }
            var made = Make();
            _links[made] = new Link { Table = table, Place = -1, Next = next };
            if (recorded) _links[first].Next = made;
            else _records.Add(element, made);
            _entries[(int)_tables[table].Stage]++;
            return ref _links[made].Place;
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

        // Takes element's entry in the table out of its record, and returns where it is, or -1 where there is none.
        internal int Leave(VisualElement element, int table)
        {
            if (!_records.TryGetValue(element, out var link)) return -1;
            var before = -1;
            while (_links[link].Table != table)
            {
                before = link;
                link = _links[link].Next;
                if (link < 0) return -1;
            }
            var place = _links[link].Place;
            var next = _links[link].Next;
            if (before >= 0)
            {
                _links[before].Next = next;
            }
            else if (next >= 0)
            {
                _links[link] = _links[next];
                link = next;
            }
            else
            {
                _records.Remove(element);
            }
            Give(link);
            _entries[(int)_tables[table].Stage]--;
            return place;
        }

        // Drops the element's entry in each table whose teardown that is.
        internal void Sweep(VisualElement element)
        {
            if (!_records.TryGetValue(element, out var first)) return;
            for (var link = first; link >= 0; link = _links[link].Next)
            {
                var (table, stage) = _tables[_links[link].Table];
                if (stage != TeardownStage.Dropped) continue;
                table.Dropping(element);
                table.Drop(_links[link].Place);
                _links[link].Place = -1;
                _entries[(int)stage]--;
                table.Dropped(element);
            }
            var kept = -1;
            for (var link = first; link >= 0;)
            {
                var next = _links[link].Next;
                if (_links[link].Place < 0) Give(link);
                else (_links[link].Next, kept) = (kept, link);
                link = next;
            }
            if (kept >= 0) _records[element] = kept;
            else _records.Remove(element);
        }

        // Releases the element's entry in each table of the stage. The record is read again behind each release, since
        // one can write the element's other entries.
        internal void Release(ReconcilerContext ctx, VisualElement element, TeardownStage stage)
        {
            for (var table = Next(element, stage, -1, out var place); table >= 0; table = Next(element, stage, table, out place))
            {
                _tables[table].Table.Release(ctx, element, place);
            }
        }

        private int Next(VisualElement element, TeardownStage stage, int after, out int place)
        {
            (var next, place) = (-1, -1);
            if (_entries[(int)stage] == 0) return next;
            if (!_records.TryGetValue(element, out var link)) return next;
            for (; link >= 0; link = _links[link].Next)
            {
                var table = _links[link].Table;
                if (table > after && (next < 0 || table < next) && _tables[table].Stage == stage)
                {
                    (next, place) = (table, _links[link].Place);
                }
            }
            return next;
        }

        internal void Clear()
        {
            foreach (var (table, _) in _tables) table.DropAll();
            _records.Clear();
            (_used, _free) = (0, -1);
            Array.Clear(_entries, 0, _entries.Length);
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

        // For a table enrolled with a release.
        void Release(ReconcilerContext ctx, VisualElement element, int place);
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
        private Action<ReconcilerContext, VisualElement, TValue>? _release;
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

        // A table that holds nothing is asked for every element of a page that does not use what it is for.
        private int PlaceOf(VisualElement element) => Count == 0 ? -1 : Owner.Find(element, _index);

        public int Count => _used - _free.Count;

        public KeyView Keys => new(this);

        public ValueView Values => new(this);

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
            ref var place = ref Owner.Enter(element, _index);
            if (place < 0)
            {
                place = _free.Count > 0 ? _free.Pop() : Make();
                _keys[place] = element;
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
            value = default!;
            // Writing reads the entry, so it goes ahead of the taking out.
            if (_log != null || ChildListWrites.UndoablePass != null)
            {
                if (!ContainsKey(element)) return false;
                Writing(element);
            }
            var place = Take(element);
            if (place < 0) return false;
            value = _values[place];
            Drop(place);
            _log?.Wrote(element);
            return true;
        }

        private int Take(VisualElement element) => Count == 0 ? -1 : Owner.Leave(element, _index);

        private void Drop(int place)
        {
            _keys[place] = null;
            _values[place] = default!;
            _free.Push(place);
        }

        // For the end of the context, which leaves no pass to go back to.
        public void Clear()
        {
            foreach (var element in Keys) Owner.Leave(element, _index);
            DropAll();
        }

        private void DropAll()
        {
            Array.Clear(_keys, 0, _used);
            Array.Clear(_values, 0, _used);
            _free.Clear();
            _used = 0;
        }

        public bool ContainsKey(VisualElement element) => PlaceOf(element) >= 0;

        public bool TryGetValue(VisualElement element, out TValue value)
        {
            var place = PlaceOf(element);
            value = place >= 0 ? _values[place] : default!;
            return place >= 0;
        }

        public TValue? GetValueOrDefault(VisualElement element) => TryGetValue(element, out var value) ? value : default;

        void IElementSideTable.Enroll(ElementSideTables owner, int index) => (_owner, _index) = (owner, index);

        internal void Enroll(ElementSideTables owner, int index, Action<ReconcilerContext, VisualElement, TValue> release)
            => (_owner, _index, _release) = (owner, index, release);

        void IElementSideTable.Release(ReconcilerContext ctx, VisualElement element, int place)
        {
            _release!(ctx, element, _values[place]);
            Remove(element);
        }

        void IElementSideTable.Dropping(VisualElement element) => Writing(element);

        void IElementSideTable.Dropped(VisualElement element) => _log?.Wrote(element);

        void IElementSideTable.Drop(int place) => Drop(place);

        void IElementSideTable.DropAll() => DropAll();

        bool IWalkLogged<VisualElement, TValue>.Read(VisualElement element, out TValue value) => TryGetValue(element, out value);

        void IWalkLogged<VisualElement, TValue>.Write(VisualElement element, bool has, TValue value)
        {
            if (has) Put(element, value);
            else if (Take(element) is var place and >= 0) Drop(place);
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

        internal readonly struct ValueView : IEnumerable<TValue>
        {
            private readonly ElementSideTable<TValue> _table;

            internal ValueView(ElementSideTable<TValue> table) => _table = table;

            public ValueEnumerator GetEnumerator() => new(_table);

            IEnumerator<TValue> IEnumerable<TValue>.GetEnumerator() => GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        internal struct ValueEnumerator : IEnumerator<TValue>
        {
            private Enumerator _entries;

            internal ValueEnumerator(ElementSideTable<TValue> table) => _entries = table.GetEnumerator();

            public readonly TValue Current => _entries.Current.Value;

            readonly object? IEnumerator.Current => Current;

            public bool MoveNext() => _entries.MoveNext();

            public void Reset() => _entries.Reset();

            public readonly void Dispose()
            {
            }
        }
    }
}
