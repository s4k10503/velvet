#nullable enable
using System;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    /// <summary>
    /// An update that replaces ref callbacks, which the commit places by reading the order of their elements
    /// (<see cref="LogicalElementTree"/>). Each sample is one update of a container of <c>RowCount</c> labels and the
    /// drain that commits it: its time, and the GC.Alloc blocks it charged (<see cref="WindowCost"/>).
    /// <para>
    /// <c>EveryRow</c> gives each label a new callback, <c>EveryRelocatedRow</c> does so where a z-index relocates each,
    /// and <c>OneRowAmongRelocated</c> gives one of the relocated labels a new callback and the rest none.
    /// </para>
    /// <para>
    /// After every update, measured or not, the attaches are counted, and a number other than the callbacks given throws.
    /// </para>
    /// </summary>
    [TestFixture]
    internal sealed class RefPlacementBenchmarks
    {
        private const int RowCount = 1000;

        private static readonly int WarmupCount = BenchmarkRun.Warmup(3);
        private static readonly int MeasurementCount = BenchmarkRun.Measurements(10);

        private MountedTree _mounted = null!;

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null!;
        }

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers; its check holds what the base does.
        [Test, Performance]
        public void EveryRow() => Run(relocated: false, refs: RowCount);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers; its check holds what the base does.
        [Test, Performance]
        public void EveryRelocatedRow() => Run(relocated: true, refs: RowCount);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers; its check holds what the base does.
        [Test, Performance]
        public void OneRowAmongRelocated() => Run(relocated: true, refs: 1);

        private void Run(bool relocated, int refs)
        {
            RefPlacementApp.ClassName = relocated ? "absolute z-10" : null;
            RefPlacementApp.Rows = RowCount;
            RefPlacementApp.Refs = refs;
            _mounted = V.Mount(new VisualElement(), V.Component(RefPlacementApp.Render));
            var time = new SampleGroup("Update.Time", SampleUnit.Millisecond);
            var allocation = new SampleGroup("Update.GC", SampleUnit.Undefined);

            for (var i = 1; i <= WarmupCount + MeasurementCount; i++)
            {
                RefPlacementApp.Attached = 0;
                var version = i;
                var cost = WindowCost.Of(() =>
                {
                    RefPlacementApp.Set.Invoke(version);
                    _mounted.DrainForTest();
                });
                if (RefPlacementApp.Attached != refs)
                {
                    throw new InvalidOperationException($"expected {refs} attaches, saw {RefPlacementApp.Attached}");
                }
                if (i <= WarmupCount) continue;
                Measure.Custom(time, cost.Milliseconds);
                Measure.Custom(allocation, cost.AllocationBlocks);
            }
        }
    }

    internal static class RefPlacementApp
    {
        internal static string? ClassName;
        internal static int Rows;
        internal static int Refs;
        internal static int Attached;
        internal static StateUpdater<int> Set;

        [Component(Compiler = false)]
        internal static VNode Render()
        {
            var (version, set) = Hooks.UseState(0);
            Set = set;
            var rows = new VNode[Rows];
            for (var i = 0; i < rows.Length; i++)
            {
                // Captures what this render read, so each render makes a callback of its own.
                Func<VisualElement, Action>? attach = i >= Refs ? null : _ =>
                {
                    Attached += version >= 0 ? 1 : 0;
                    return () => { };
                };
                rows[i] = V.Label(text: "r", key: "r" + i, className: ClassName, refCallback: attach);
            }
            return V.Div(children: rows);
        }
    }
}
