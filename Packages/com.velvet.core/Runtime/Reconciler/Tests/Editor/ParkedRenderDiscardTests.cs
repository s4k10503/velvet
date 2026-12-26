using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that discarding a parked render leaves the reconciler's tables, the fibers registered under them and the
    /// element tree as they were before it parked. The comparison reads every field by reflection, so a table a later
    /// change makes the walk write is compared without being named here.
    /// </summary>
    [TestFixture]
    internal sealed class ParkedRenderDiscardTests
    {
        private const int RowCount = 9;
        private const int GrownRowCount = 12;
        private const int SliceCount = 11;

        private static ComponentFiber s_rows;
        private static StateUpdater<int> s_setRows;
        private static TransitionStarter s_startRows;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_rows = null;
        }

        [Test]
        public void Given_AParkedRenderThatPatchedAndAddedRows_When_ItIsDiscarded_Then_NothingItDidRemains()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            mounted.FlushEffectsForTest();
            s_startRows.Invoke(() => s_setRows.Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var context = s_rows.Reconciler.Context;
            var snapshot = new Snapshot();
            var before = snapshot.Take(context, _root);
            s_rows.FlushStateWithTinyBudgetForTest();
            for (var i = 1; i < SliceCount && s_rows.HasPendingReconcileWorkForTest(); i++)
            {
                FiberWorkLoop.ContinueReconcile(s_rows);
            }
            var parked = s_rows.HasPendingReconcileWorkForTest();

            // Act
            FiberWorkLoop.DiscardParkedPass(context);

            // Assert — the sentinel where the slices did not leave the render parked
            var after = snapshot.Take(context, _root);
            Assert.That(parked ? Snapshot.Difference(before, after) : "the render did not park", Is.Empty);
        }

        [Component(Compiler = false)]
        private static VNode AppRender() => V.Div(children: new VNode[] { V.Component(RowsRender, key: "rows") });

        // A top-level Fragment of host nodes takes the reconciler's time-sliceable fast path.
        [Component(Compiler = false)]
        private static VNode RowsRender()
        {
            s_rows = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setRows = setTick;
            s_startRows = start;
            var rows = new VNode[tick == 0 ? RowCount : GrownRowCount];
            for (var i = 0; i < rows.Length; i++)
            {
                rows[i] = V.Div(
                    className: tick == 0 ? "hover:opacity-50" : "first:opacity-50 hover:opacity-75",
                    children: new VNode[] { V.Component(CellRender, key: "cell") });
            }
            return V.Fragment(children: rows);
        }

        [Component(Compiler = false)]
        private static VNode CellRender()
        {
            var (value, _) = Hooks.UseState(0);
            Hooks.UseEffect((Func<Action>)(() => null), Array.Empty<object>());
            return V.Label(text: $"cell {value}");
        }

        // One line for each value reachable from the context and the tree, so two readings compare as line sets.
        private sealed class Snapshot
        {
            private const int MaxDepth = 6;

            // Pools and counters that move with any render.
            private static readonly HashSet<string> s_skipped = new() { "BufferPool" };

            private readonly ConditionalWeakTable<object, string> _ids = new();
            private int _next;

            internal List<string> Take(ReconcilerContext context, VisualElement root)
            {
                var lines = new List<string>();
                var seen = new HashSet<object>(ReferenceComparer.Instance);
                Describe("ctx", context, 0, seen, lines);
                Tree("tree", root, lines);
                return lines;
            }

            internal static string Difference(List<string> before, List<string> after)
            {
                var text = new StringBuilder();
                var left = before.ToList();
                foreach (var line in after)
                {
                    if (!left.Remove(line)) text.Append("\n+ ").Append(line);
                }
                foreach (var line in left) text.Append("\n- ").Append(line);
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

            private void Describe(string path, object value, int depth, HashSet<object> seen, List<string> lines)
            {
                if (value == null)
                {
                    lines.Add($"{path} = null");
                    return;
                }
                var type = value.GetType();
                if (type.IsPrimitive || type.IsEnum || value is string || value is decimal)
                {
                    lines.Add($"{path} = {value}");
                    return;
                }
                if (value is VisualElement || value is Delegate || value is UnityEngine.Object || depth >= MaxDepth)
                {
                    lines.Add($"{path} = {Id(value)}");
                    return;
                }
                if (!type.IsValueType && !seen.Add(value))
                {
                    lines.Add($"{path} = seen {Id(value)}");
                    return;
                }
                if (value is IEnumerable enumerable)
                {
                    DescribeItems(path, enumerable, depth, seen, lines);
                    return;
                }
                if (type.Assembly != typeof(ReconcilerContext).Assembly && !IsTuple(type))
                {
                    lines.Add($"{path} = {Id(value)}");
                    return;
                }
                if (!type.IsValueType) lines.Add($"{path} = {Id(value)}");
                DescribeFields(path, value, depth, seen, lines);
            }

            private static bool IsTuple(Type type)
                => type.IsGenericType && type.FullName.StartsWith("System.ValueTuple", StringComparison.Ordinal);

            private void DescribeItems(string path, IEnumerable items, int depth, HashSet<object> seen, List<string> lines)
            {
                var read = new List<object>();
                try
                {
                    foreach (var item in items) read.Add(item);
                }
                catch (NullReferenceException)
                {
                    // A struct view over an array that was never made has no items to read.
                    lines.Add($"{path} = empty view");
                    return;
                }
                foreach (var item in read)
                {
                    var type = item?.GetType();
                    var key = type is { IsGenericType: true } && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
                        ? type.GetProperty("Key").GetValue(item) : null;
                    Describe(key != null ? $"{path}[{Name(key)}]" : $"{path}[]",
                        key != null ? type.GetProperty("Value").GetValue(item) : item,
                        depth + 1, seen, lines);
                }
                lines.Add($"{path}.count = {read.Count}");
            }

            private void DescribeFields(string path, object value, int depth, HashSet<object> seen, List<string> lines)
            {
                for (var declaring = value.GetType(); declaring != null && declaring != typeof(object); declaring = declaring.BaseType)
                {
                    foreach (var field in declaring.GetFields(BindingFlags.Instance | BindingFlags.Public
                        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        var name = field.Name.StartsWith("<", StringComparison.Ordinal)
                            ? field.Name.Substring(1, field.Name.IndexOf('>') - 1)
                            : field.Name;
                        if (s_skipped.Contains(name)) continue;
                        Describe($"{path}.{name}", field.GetValue(value), depth + 1, seen, lines);
                    }
                }
            }

            private string Name(object key)
                => key.GetType().IsPrimitive || key is string || key.GetType().IsEnum ? key.ToString()
                    : key.GetType().IsValueType ? key.ToString() : Id(key);

            private sealed class ReferenceComparer : IEqualityComparer<object>
            {
                internal static readonly ReferenceComparer Instance = new();

                public new bool Equals(object x, object y) => ReferenceEquals(x, y);

                public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
            }
        }
    }
}
