using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine.UIElements;
using Velvet;

namespace Velvet.Tests
{
    // One line for each field of each object reachable from the context and each element of the tree. An object
    // is named by the same id in both readings and described once, so the order the graph is walked in does not
    // show in the comparison.
    internal sealed class ContextSnapshot
    {
        // Pools and counters that move with any render.
        // What a render stages or counts and nothing reads ahead of the next one writing it, and the flag of a
        // passive drain already asked of the host.
        private static readonly HashSet<string> s_skipped = new()
        {
            "BufferPool", "_emptied", "_freeUnits", "_freePending", "_durationPool", "_sliceStart", "PassiveEffectDrainScheduled", "Applied",
            "PresenceChildEmissionCount", "ZLayerCandidates", "PassesEnded", "_suspenseWork", "SuspenseAskedAt",
            "_stagedDependencies", "_isStagingDependencies", "_nextValue", "_nextBaseState", "_nextBaseQueue",
            "_kept", "_keptDependencies", "_keptError", "_keptSequence", "_keptRenderedPending",
            // What StyleThemeTokens.Scope has worked out of a class so far, which is the same whichever render asked.
            "ReadClasses", "Decided", "Routed",
            // The stylesheets a StyleThemeTokens.Scope was read from: assets, which no render writes.
            "SheetsRead",
        };

        private readonly ConditionalWeakTable<object, string> _ids = new();
        private readonly HashSet<string> _alsoSkipped;
        private int _next;

        internal ContextSnapshot(params string[] alsoSkipped) => _alsoSkipped = new HashSet<string>(alsoSkipped);

        internal List<string> Take(ReconcilerContext context, VisualElement root)
        {
            var lines = new List<string>();
            var reading = new Reading();
            reading.Add(context, Id(context), "the test");
            while (reading.Pending.Count > 0) Describe(reading.Pending.Dequeue(), reading, lines);
            Tree("tree", root, lines);
            return lines;
        }

        internal static string Difference(List<string> before, List<string> after)
        {
            var left = new Dictionary<string, int>();
            foreach (var line in before) left[line] = left.TryGetValue(line, out var count) ? count + 1 : 1;
            var text = new StringBuilder();
            foreach (var line in after)
            {
                if (left.TryGetValue(line, out var count) && count > 0) left[line] = count - 1;
                else text.Append("\n+ ").Append(line);
            }
            foreach (var (line, count) in left)
            {
                for (var i = 0; i < count; i++) text.Append("\n- ").Append(line);
            }
            return text.ToString();
        }

        private string Id(object value)
            => _ids.GetValue(value, _ => value.GetType().Name + "#" + _next++);

        private void Tree(string path, VisualElement element, List<string> lines)
        {
            lines.Add($"{path} {Id(element)} name={element.name} classes={string.Join(" ", element.GetClasses())}"
                + $" text={(element as TextElement)?.text} children={element.hierarchy.childCount}");
            for (var i = 0; i < element.hierarchy.childCount; i++) Tree($"{path}/{i}", element.hierarchy[i], lines);
        }

        private void Describe(object target, Reading reading, List<string> lines)
        {
            var name = Id(target);
            if (target is ElementSideTables tables)
            {
                DescribeTables(name, tables, reading, lines);
                return;
            }
            if (target is IEnumerable items)
            {
                DescribeItems(name, items, reading, lines);
                return;
            }
            for (var type = target.GetType(); type != null && type != typeof(object); type = type.BaseType)
            {
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public
                    | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    var member = field.Name.StartsWith("<", StringComparison.Ordinal)
                        ? field.Name.Substring(1, field.Name.IndexOf('>') - 1)
                        : field.Name;
                    if (s_skipped.Contains(member) || _alsoSkipped.Contains(member)) continue;
                    var owner = $"{name}.{member}";
                    lines.Add($"{reading.Named(name)}.{member} = {Value(field.GetValue(target), reading, owner)}");
                }
            }
        }

        // The elements recorded and the tables each is in, whose own items are its values there. Where a record and a place
        // are kept is storage, which an element put back can find elsewhere.
        private void DescribeTables(string name, ElementSideTables tables, Reading reading, List<string> lines)
        {
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            var enrolled = (List<(IElementSideTable Table, TeardownStage Stage)>)typeof(ElementSideTables).GetField("_tables", members)!.GetValue(tables)!;
            var records = (IDictionary)typeof(ElementSideTables).GetField("_records", members)!.GetValue(tables)!;
            foreach (var (table, _) in enrolled) lines.Add($"{reading.Named(name)} enrolls {Value(table, reading, name)}");
            foreach (VisualElement element in records.Keys)
            {
                var held = new StringBuilder();
                for (var i = 0; i < enrolled.Count; i++)
                {
                    if (tables.Find(element, i) >= 0) held.Append(' ').Append(Id(enrolled[i].Table));
                }
                lines.Add($"{reading.Named(name)}[{Id(element)}] ={held}");
            }
        }

        private void DescribeItems(string name, IEnumerable items, Reading reading, List<string> lines)
        {
            var read = new List<object>();
            try
            {
                foreach (var item in items) read.Add(item);
            }
            catch (NullReferenceException)
            {
                // A struct view over an array that was never made has no items to read.
                lines.Add($"{name} = empty view");
                return;
            }
            var ordered = items is IList;
            for (var i = 0; i < read.Count; i++)
            {
                var place = ordered ? i.ToString() : "";
                lines.Add($"{reading.Named(name)}[{place}] = {Value(read[i], reading, name)}");
            }
        }

        // The text a value compares by; an object with fields or items of its own is queued to be described.
        // owner names where the value was first read from, so a difference in an object says who holds it.
        private string Value(object value, Reading reading, string owner)
        {
            if (value == null) return "null";
            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string || value is decimal) return value.ToString();
            if (value is VisualElement || value is Delegate || value is UnityEngine.Object) return Id(value);
            if (type.IsValueType) return Struct(value, reading, owner);
            if (LinkedListText(value, type, reading, owner) is { } links) return links;
            // A render swaps the list it stages with the one it committed, and putting it back swaps no list again.
            if (value is List<ContextDependency> reads) return ItemsText(reads, reading, owner);
            if (IsEmptyLog(value, type)) return "null";
            // Made by the first capture and kept once empty.
            if (value is List<DetachedHostCapture> { Count: 0 }) return "null";
            if (value is IEnumerable || type.Assembly == typeof(ReconcilerContext).Assembly)
            {
                reading.Add(value, Id(value), owner);
            }
            return Id(value);
        }

        // A log is made by the first write a walk makes through it and kept once empty.
        private static bool IsEmptyLog(object value, Type type)
        {
            if (!type.IsGenericType) return false;
            var open = type.GetGenericTypeDefinition().Name;
            if (open != "WalkLog`2" && open != "UndoLog`1") return false;
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
            {
                if (field.GetValue(value) is IList { Count: > 0 }) return false;
                if (field.FieldType == typeof(ReconcilePass) && field.GetValue(value) != null) return false;
            }
            return true;
        }

        // A linked list is read by its items in place: putting a member back makes a node, and with the last one a list.
        private string LinkedListText(object value, Type type, Reading reading, string owner)
        {
            if (!type.IsGenericType) return null;
            var open = type.GetGenericTypeDefinition();
            if (open == typeof(LinkedListNode<>)) return $"node of {Value(type.GetProperty("Value")!.GetValue(value), reading, owner)}";
            return open == typeof(LinkedList<>) ? ItemsText((IEnumerable)value, reading, owner) : null;
        }

        private string ItemsText(IEnumerable items, Reading reading, string owner)
        {
            var text = new StringBuilder("[");
            foreach (var item in items) text.Append(Value(item, reading, owner)).Append(';');
            return text.Append(']').ToString();
        }

        private string Struct(object value, Reading reading, string owner)
        {
            var type = value.GetType();
            var text = new StringBuilder("(");
            if (value is IEnumerable items)
            {
                try
                {
                    foreach (var item in items) text.Append(Value(item, reading, owner)).Append(';');
                }
                catch (NullReferenceException)
                {
                    text.Append("empty view");
                }
            }
            else
            {
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    text.Append(Value(field.GetValue(value), reading, owner)).Append(';');
                }
            }
            return text.Append(')').ToString();
        }

        private sealed class Reading
        {
            private readonly Dictionary<string, string> _owners = new();

            internal Queue<object> Pending { get; } = new();

            internal void Add(object target, string id, string owner)
            {
                if (_owners.TryAdd(id, owner)) Pending.Enqueue(target);
            }

            internal string Named(string id) => $"{id}(of {_owners[id]})";
        }
    }
}
