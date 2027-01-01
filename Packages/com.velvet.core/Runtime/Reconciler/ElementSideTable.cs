#nullable enable
using System.Collections;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    internal static class SideTableForm
    {
        internal static bool Old;
    }

    internal interface IElementSideTable
    {
        void Enroll(ElementSideTables owner);
    }

    internal sealed class ElementSideTables
    {
        internal readonly OldSideTables? Old = SideTableForm.Old ? new() : null;
        internal readonly NewSideTables New = SideTableForm.Old ? null! : new();

        internal void Enroll(IElementSideTable table) => table.Enroll(this);

        internal void Sweep(VisualElement element)
        {
            if (Old != null) Old.Sweep(element);
            else New.Sweep(element);
        }

        internal void Clear()
        {
            if (Old != null) Old.Clear();
            else New.Clear();
        }
    }

    internal sealed class ElementSideTable<TValue> : IElementSideTable, IEnumerable<KeyValuePair<VisualElement, TValue>>, IDictionary
    {
        private readonly OldSideTable<TValue>? _old = SideTableForm.Old ? new() : null;
        private readonly NewSideTable<TValue> _new = SideTableForm.Old ? null! : new();

        void IElementSideTable.Enroll(ElementSideTables owner)
        {
            if (_old != null) owner.Old!.Enroll(_old);
            else owner.New.Enroll(_new);
        }

        public int Count => _old?.Count ?? _new.Count;

        public IEnumerable<VisualElement> Keys => _old != null ? _old.Keys : _new.Keys;

        public TValue this[VisualElement element]
        {
            get => _old != null ? _old[element] : _new[element];
            set
            {
                if (_old != null) _old[element] = value;
                else _new[element] = value;
            }
        }

        public void Add(VisualElement element, TValue value)
        {
            if (_old != null) _old.Add(element, value);
            else _new.Add(element, value);
        }

        public bool TryAdd(VisualElement element, TValue value) => _old?.TryAdd(element, value) ?? _new.TryAdd(element, value);

        public bool Remove(VisualElement element) => _old?.Remove(element) ?? _new.Remove(element);

        public bool Remove(VisualElement element, out TValue value)
            => _old != null ? _old.Remove(element, out value) : _new.Remove(element, out value);

        public void Clear()
        {
            if (_old != null) _old.Clear();
            else _new.Clear();
        }

        public bool ContainsKey(VisualElement element) => _old?.ContainsKey(element) ?? _new.ContainsKey(element);

        public bool TryGetValue(VisualElement element, out TValue value)
            => _old != null ? _old.TryGetValue(element, out value) : _new.TryGetValue(element, out value);

        public TValue? GetValueOrDefault(VisualElement element) => TryGetValue(element, out var value) ? value : default;

        public IEnumerator<KeyValuePair<VisualElement, TValue>> GetEnumerator()
            => ((IEnumerable<KeyValuePair<VisualElement, TValue>>)View).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private IDictionary View => _old != null ? _old : _new;

        object? IDictionary.this[object key]
        {
            get => View[key];
            set => View[key] = value;
        }

        bool IDictionary.Contains(object key) => View.Contains(key);

        void IDictionary.Add(object key, object? value) => View.Add(key, value);

        void IDictionary.Remove(object key) => View.Remove(key);

        IDictionaryEnumerator IDictionary.GetEnumerator() => View.GetEnumerator();

        ICollection IDictionary.Keys => View.Keys;

        ICollection IDictionary.Values => View.Values;

        bool IDictionary.IsFixedSize => false;

        bool IDictionary.IsReadOnly => false;

        void ICollection.CopyTo(System.Array array, int index) => View.CopyTo(array, index);

        bool ICollection.IsSynchronized => false;

        object ICollection.SyncRoot => this;
    }
}
