using System;
using System.Collections;
using System.Collections.Generic;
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
    /// element tree as they were before it parked. The comparison reads fields by reflection, so a table a later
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

        [Test]
        public void Given_AParkedRenderThatRemovedAComponent_When_ItIsDiscarded_Then_NothingItDidRemains()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(DroppingAppRender));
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
        private static VNode DroppingAppRender()
            => V.Div(children: new VNode[] { V.Component(DroppingRowsRender, key: "rows") });

        // The first row loses its component in the update, which the first slice reaches.
        [Component(Compiler = false)]
        private static VNode DroppingRowsRender()
        {
            s_rows = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setRows = setTick;
            s_startRows = start;
            var rows = new VNode[tick == 0 ? RowCount : GrownRowCount];
            for (var i = 0; i < rows.Length; i++)
            {
                rows[i] = V.Div(children: tick != 0 && i == 0
                    ? Array.Empty<VNode>()
                    : new VNode[] { V.Component(CellRender, key: "cell") });
            }
            return V.Fragment(children: rows);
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

        // One line for each field of each object reachable from the context and each element of the tree. An object
        // is named by the same id in both readings and described once, so the order the graph is walked in does not
        // show in the comparison.
        private sealed class Snapshot
        {
            // Pools and counters that move with any render.
            // What a render stages or counts and nothing reads ahead of the next one writing it, and the flag of a
            // passive drain already asked of the host.
            private static readonly HashSet<string> s_skipped = new()
            {
                "BufferPool", "_stopwatch", "PassiveEffectDrainScheduled", "Applied",
                "_stagedDependencies", "_isStagingDependencies", "_nextValue", "_nextBaseState", "_nextBaseQueue",
                "_beforeValue", "_beforeBaseState", "_beforeBaseQueue",
            };

            private readonly ConditionalWeakTable<object, string> _ids = new();
            private int _next;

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
                        if (s_skipped.Contains(member)) continue;
                        var owner = $"{name}.{member}";
                        lines.Add($"{reading.Named(name)}.{member} = {Value(field.GetValue(target), reading, owner)}");
                    }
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
                if (value is IEnumerable || type.Assembly == typeof(ReconcilerContext).Assembly)
                {
                    reading.Add(value, Id(value), owner);
                }
                return Id(value);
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
}
