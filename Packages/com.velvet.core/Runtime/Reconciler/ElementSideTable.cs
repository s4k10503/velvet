#nullable enable
using System.Collections;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    internal static class SideTableForm
    {
        internal static int Form = 2;
    }

    internal interface IElementSideTable
    {
        void Enroll(ElementSideTables owner);
    }

    internal sealed class ElementSideTables
    {
        internal readonly OldSideTables? Old = SideTableForm.Form == 0 ? new() : null;
        internal readonly DenseSideTables? Dense = SideTableForm.Form == 1 ? new() : null;
        internal readonly ChainSideTables? Chain = SideTableForm.Form == 2 ? new() : null;

        internal void Enroll(IElementSideTable table) => table.Enroll(this);

        internal void Sweep(VisualElement element)
        {
            Old?.Sweep(element);
            Dense?.Sweep(element);
            Chain?.Sweep(element);
        }

        internal void Clear()
        {
            Old?.Clear();
            Dense?.Clear();
            Chain?.Clear();
        }
    }

    internal abstract class TableForm<TValue>
    {
        internal abstract void Enroll(ElementSideTables owner);

        internal abstract int Count { get; }

        internal abstract IEnumerable<VisualElement> Keys { get; }

        internal abstract TValue Get(VisualElement element);

        internal abstract void Set(VisualElement element, TValue value);

        internal abstract bool TryAdd(VisualElement element, TValue value);

        internal abstract bool Remove(VisualElement element, out TValue value);

        internal abstract void Clear();

        internal abstract bool ContainsKey(VisualElement element);

        internal abstract bool TryGetValue(VisualElement element, out TValue value);

        internal abstract IDictionary View { get; }
    }

    internal sealed class OldForm<TValue> : TableForm<TValue>
    {
        private readonly OldSideTable<TValue> _table = new();

        internal override void Enroll(ElementSideTables owner) => owner.Old!.Enroll(_table);

        internal override int Count => _table.Count;

        internal override IEnumerable<VisualElement> Keys => _table.Keys;

        internal override TValue Get(VisualElement element) => _table[element];

        internal override void Set(VisualElement element, TValue value) => _table[element] = value;

        internal override bool TryAdd(VisualElement element, TValue value) => _table.TryAdd(element, value);

        internal override bool Remove(VisualElement element, out TValue value) => _table.Remove(element, out value);

        internal override void Clear() => _table.Clear();

        internal override bool ContainsKey(VisualElement element) => _table.ContainsKey(element);

        internal override bool TryGetValue(VisualElement element, out TValue value) => _table.TryGetValue(element, out value);

        internal override IDictionary View => _table;
    }

    internal sealed class DenseForm<TValue> : TableForm<TValue>
    {
        private readonly DenseSideTable<TValue> _table = new();

        internal override void Enroll(ElementSideTables owner) => owner.Dense!.Enroll(_table);

        internal override int Count => _table.Count;

        internal override IEnumerable<VisualElement> Keys => _table.Keys;

        internal override TValue Get(VisualElement element) => _table[element];

        internal override void Set(VisualElement element, TValue value) => _table[element] = value;

        internal override bool TryAdd(VisualElement element, TValue value) => _table.TryAdd(element, value);

        internal override bool Remove(VisualElement element, out TValue value) => _table.Remove(element, out value);

        internal override void Clear() => _table.Clear();

        internal override bool ContainsKey(VisualElement element) => _table.ContainsKey(element);

        internal override bool TryGetValue(VisualElement element, out TValue value) => _table.TryGetValue(element, out value);

        internal override IDictionary View => _table;
    }

    internal sealed class ChainForm<TValue> : TableForm<TValue>
    {
        private readonly ChainSideTable<TValue> _table = new();

        internal override void Enroll(ElementSideTables owner) => owner.Chain!.Enroll(_table);

        internal override int Count => _table.Count;

        internal override IEnumerable<VisualElement> Keys => _table.Keys;

        internal override TValue Get(VisualElement element) => _table[element];

        internal override void Set(VisualElement element, TValue value) => _table[element] = value;

        internal override bool TryAdd(VisualElement element, TValue value) => _table.TryAdd(element, value);

        internal override bool Remove(VisualElement element, out TValue value) => _table.Remove(element, out value);

        internal override void Clear() => _table.Clear();

        internal override bool ContainsKey(VisualElement element) => _table.ContainsKey(element);

        internal override bool TryGetValue(VisualElement element, out TValue value) => _table.TryGetValue(element, out value);

        internal override IDictionary View => _table;
    }

    internal sealed class ElementSideTable<TValue> : IElementSideTable, IEnumerable<KeyValuePair<VisualElement, TValue>>, IDictionary
    {
        private readonly TableForm<TValue> _form = SideTableForm.Form switch
        {
            0 => new OldForm<TValue>(),
            1 => new DenseForm<TValue>(),
            _ => new ChainForm<TValue>(),
        };

        void IElementSideTable.Enroll(ElementSideTables owner) => _form.Enroll(owner);

        public int Count => _form.Count;

        public IEnumerable<VisualElement> Keys => _form.Keys;

        public TValue this[VisualElement element]
        {
            get => _form.Get(element);
            set => _form.Set(element, value);
        }

        public void Add(VisualElement element, TValue value)
        {
            if (!TryAdd(element, value)) throw new System.ArgumentException("the element has an entry already", nameof(element));
        }

        public bool TryAdd(VisualElement element, TValue value) => _form.TryAdd(element, value);

        public bool Remove(VisualElement element) => _form.Remove(element, out _);

        public bool Remove(VisualElement element, out TValue value) => _form.Remove(element, out value);

        public void Clear() => _form.Clear();

        public bool ContainsKey(VisualElement element) => _form.ContainsKey(element);

        public bool TryGetValue(VisualElement element, out TValue value) => _form.TryGetValue(element, out value);

        public TValue? GetValueOrDefault(VisualElement element) => TryGetValue(element, out var value) ? value : default;

        public IEnumerator<KeyValuePair<VisualElement, TValue>> GetEnumerator()
            => ((IEnumerable<KeyValuePair<VisualElement, TValue>>)View).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private IDictionary View => _form.View;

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
