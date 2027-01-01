using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.UIElements;

namespace Velvet.Tests
{
    /// <summary>
    /// The row model's readers, reached by reflection from the cases that pin them.
    /// </summary>
    internal static class RowModelAccess
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly Func<HostInstance, ContainerRows?> PeekDelegate =
            (Func<HostInstance, ContainerRows?>)Delegate.CreateDelegate(
                typeof(Func<HostInstance, ContainerRows?>),
                typeof(ChildListWrites).GetMethod("Peek", BindingFlags.NonPublic | BindingFlags.Static)!);

        private static readonly Func<ContainerRows, int, int> ToPhysicalDelegate = Reader<int, int>("ToPhysical");
        private static readonly Func<ContainerRows, int, int> ToLogicalDelegate = Reader<int, int>("ToLogical");
        private static readonly Func<ContainerRows, HostInstance, int> PhysicalIndexOfDelegate =
            Reader<HostInstance, int>("PhysicalIndexOf");
        private static readonly Func<ContainerRows, HostInstance, int> SlotOfDelegate =
            Reader<HostInstance, int>("SlotOf");
        private static readonly MethodInfo TryGetPhysicalMethod =
            typeof(ContainerRows).GetMethod("TryGetPhysical", Private)!;

        private static readonly FieldInfo FirstBlockField = typeof(ContainerRows).GetField("_first", Private)!;
        private static readonly FieldInfo BlockListField = typeof(ContainerRows).GetField("_blocks", Private)!;
        private static readonly FieldInfo ElementTableField = typeof(ContainerRows).GetField("_owner", Private)!;
        private static readonly PropertyInfo BlockCountProperty = typeof(ContainerRows).GetProperty("BlockCount", Private)!;

        private static Func<ContainerRows, TArg, TResult> Reader<TArg, TResult>(string name)
            => (Func<ContainerRows, TArg, TResult>)Delegate.CreateDelegate(
                typeof(Func<ContainerRows, TArg, TResult>), typeof(ContainerRows).GetMethod(name, Private)!);

        internal static ContainerRows? Peek(VisualElement container) => PeekDelegate(container.AsInstance());

        internal static int ToPhysical(ContainerRows rows, int logical) => ToPhysicalDelegate(rows, logical);

        internal static int ToLogical(ContainerRows rows, int physical) => ToLogicalDelegate(rows, physical);

        internal static int PhysicalIndexOf(ContainerRows rows, VisualElement element)
            => PhysicalIndexOfDelegate(rows, element.AsInstance());

        internal static int SlotOf(ContainerRows rows, VisualElement element) => SlotOfDelegate(rows, element.AsInstance());

        internal static int ToPhysical(VisualElement container, int logical) => Lists.ToPhysical(container.AsInstance(), logical);

        internal static bool TryGetPhysical(VisualElement container, int logical, out int physical)
            => Lists.TryGetPhysical(container.AsInstance(), logical, out physical);

        internal static int ToLogical(VisualElement container, int physical) => Lists.ToLogical(container.AsInstance(), physical);

        internal static void RemoveAtForMove(VisualElement parent, int index) => Lists.RemoveAtForMove(parent.AsInstance(), index);

        private static ChildListWrites Lists => LiveRows.Instance.Writes;

        internal static int BlockCount(ContainerRows rows) => (int)BlockCountProperty.GetValue(rows)!;

        // What the array of the first block holds: its slots past the row count are what a removed row
        // must not leave a reference in.
        internal static VisualElement?[] FirstBlockElements(ContainerRows rows) => ElementsOf(FirstBlockField.GetValue(rows)!);

        internal static VisualElement?[] LastBlockElements(ContainerRows rows)
        {
            var blocks = (IList?)BlockListField.GetValue(rows);
            return ElementsOf(blocks == null ? FirstBlockField.GetValue(rows)! : blocks[blocks.Count - 1]!);
        }

        // Whether the model keeps the element-to-block table that only a container of several blocks needs.
        internal static bool HasElementTable(ContainerRows rows) => ElementTableField.GetValue(rows) != null;

        // Counts the lookups the model of container makes in that table from here on, until a write has it built again.
        internal static CountedLookups CountLookups(VisualElement container)
        {
            var lookups = new CountedLookups();
            var rows = Peek(container)!;
            var table = (IDictionary)ElementTableField.GetValue(rows)!;
            var counted = (IDictionary)Activator.CreateInstance(ElementTableField.FieldType, lookups)!;
            foreach (DictionaryEntry entry in table) counted.Add(entry.Key, entry.Value);
            lookups.Count = 0;
            ElementTableField.SetValue(rows, counted);
            return lookups;
        }

        internal sealed class CountedLookups : IEqualityComparer<HostInstance>
        {
            internal int Count;

            public bool Equals(HostInstance left, HostInstance right) => left == right;

            public int GetHashCode(HostInstance instance)
            {
                Count++;
                return instance.GetHashCode();
            }
        }

        private static VisualElement?[] ElementsOf(object block)
            => Array.ConvertAll((HostInstance[])block.GetType().GetField("Elements", Private)!.GetValue(block)!, row => row.ElementOrNull());

        internal static bool TryGetPhysical(ContainerRows rows, int logical, out int physical)
        {
            var arguments = new object[] { logical, 0 };
            var found = (bool)TryGetPhysicalMethod.Invoke(rows, arguments)!;
            physical = (int)arguments[1];
            return found;
        }
    }
}
