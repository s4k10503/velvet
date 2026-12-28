#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;

namespace Velvet
{
    // State a walk writes ahead of its commit, held against the pass so that a discarded one takes it back. The pass
    // lists each log the first time the walk writes through it (ChildListWrites.Undoable), and lets it go where its
    // ops begin to apply. A discard restores the logs last, once the elements and the fibers the walk created have been
    // released, since their release reads the entries the walk made for them.
    //
    // A write made while the pass that lists the log is not recording, between two slices of it, belongs to the tree on
    // screen: it changes what a discard goes back to.
    internal interface IWalkLog
    {
        void Restore();

        void Forget();

        // Hands over what the log holds and starts it again, for a span of the pass that can be taken back on its own
        // (PassSpan), and takes it back as what came before anything logged since.
        object Detach();

        void Attach(object earlier, ReconcilePass pass);
    }

    // The keyed half: what a table held at each key as the walk came to write it.
    internal sealed class WalkLog<TKey, TValue> : IWalkLog where TKey : notnull
    {
        private readonly IWalkLogged<TKey, TValue> _table;
        private List<(TKey Key, bool Had, TValue Value)> _before = new();
        // An empty list for the next Detach to start again with.
        private List<(TKey Key, bool Had, TValue Value)>? _spare;
        private ReconcilePass? _pass;

        internal WalkLog(IWalkLogged<TKey, TValue> table) => _table = table;

        // Ahead of the write of key.
        internal void Writing(TKey key)
        {
            var recording = ChildListWrites.UndoablePass;
            if (recording == null || _pass != null && !ReferenceEquals(_pass, recording)) return;
            if (_pass == null)
            {
                _pass = recording;
                recording.Logs.Add(this);
            }
            var had = _table.Read(key, out var value);
            _before.Add((key, had, value));
        }

        // Behind the write of key, for one no recording walk made.
        internal void Wrote(TKey key)
        {
            if (_pass == null || _pass.Discarding || ReferenceEquals(_pass, ChildListWrites.UndoablePass)) return;
            for (var i = 0; i < _before.Count; i++)
            {
                if (!EqualityComparer<TKey>.Default.Equals(_before[i].Key, key)) continue;
                var had = _table.Read(key, out var value);
                _before[i] = (key, had, value);
                return;
            }
        }

        public void Restore()
        {
            for (var i = _before.Count - 1; i >= 0; i--)
            {
                var (key, had, value) = _before[i];
                _table.Write(key, had, value);
            }
            Forget();
        }

        public void Forget()
        {
            _before.Clear();
            _pass = null;
        }

        public object Detach()
        {
            var held = _before;
            (_before, _spare) = (_spare ?? new(), null);
            _pass = null;
            return held;
        }

        public void Attach(object earlier, ReconcilePass pass)
        {
            var held = (List<(TKey Key, bool Had, TValue Value)>)earlier;
            held.AddRange(_before);
            _before.Clear();
            (_before, _spare) = (held, _before);
            _pass = pass;
        }
    }

    internal interface IWalkLogged<TKey, TValue>
    {
        bool Read(TKey key, out TValue value);

        // Puts value at key, or takes the key out where it had none.
        void Write(TKey key, bool has, TValue value);
    }

    // The whole of a small collection, copied as the walk comes to change it first.
    internal sealed class WalkCopy<T> : IWalkLog
    {
        private readonly ICollection<T> _live;
        private List<T> _before = new();
        // An empty list for the next Detach to start again with.
        private List<T>? _spare;
        private ReconcilePass? _pass;

        internal WalkCopy(ICollection<T> live) => _live = live;

        internal void Writing()
        {
            if (_pass != null || ChildListWrites.UndoablePass is not { } recording) return;
            _pass = recording;
            recording.Logs.Add(this);
            _before.AddRange(_live);
        }

        public void Restore()
        {
            _live.Clear();
            foreach (var item in _before) _live.Add(item);
            Forget();
        }

        public void Forget()
        {
            _before.Clear();
            _pass = null;
        }

        public object Detach()
        {
            var held = _before;
            (_before, _spare) = (_spare ?? new(), null);
            _pass = null;
            return held;
        }

        public void Attach(object earlier, ReconcilePass pass)
        {
            _before.Clear();
            (_before, _spare) = ((List<T>)earlier, _before);
            _pass = pass;
        }
    }

    // A dictionary that logs what a walk writes into it.
    internal class WalkTable<TKey, TValue> : IWalkLogged<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>, IDictionary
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
