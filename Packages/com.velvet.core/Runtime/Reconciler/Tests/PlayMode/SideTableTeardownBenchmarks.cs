using System.Collections.Generic;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    /// <summary>
    /// The side-table sweep an element's teardown makes (<c>ReconcilerContext.ClearElementSideTables</c>), alone, on a
    /// context whose tables other elements have entries in, as a page that styles by variants does. Each sample sweeps
    /// <c>ElementCount</c> elements: its time, and the GC.Alloc blocks it charged (<see cref="WindowCost"/>).
    /// <c>ElementsInNoTable</c> sweeps elements holding no entry, and <c>ElementsInThreeTables</c> elements each
    /// entered into three, outside the window.
    /// </summary>
    [TestFixture]
    internal sealed class SideTableTeardownBenchmarks
    {
        private const int ElementCount = 20000;

        private static readonly int WarmupCount = BenchmarkRun.Warmup(3);
        private static readonly int MeasurementCount = BenchmarkRun.Measurements(10);

        private ReconcilerContext _context = null!;

        [SetUp]
        public void SetUp()
        {
            _context = new ReconcilerContext();
            var held = new VisualElement();
            _context.StructuralVariants[held] = new();
            _context.HasClassVariants[held] = new();
            _context.AttributeVariants[held] = new();
            _context.DataAttributes[held] = new();
            _context.SupportsVariants[held] = new();
            _context.CustomPropertyClasses[held] = new();
            _context.MotionChildLabel[held] = "a";
            _context.ElementToLayoutId[held] = "a";
            _context.SkewDriven[held] = default;
            _context.TextRawText[held] = "a";
            _context.TextRendered[held] = ("a", "a");
            _context.TextNodeElements[held] = true;
            _context.TextWhitespaceOwned[held] = true;
            _context.ChildVariantOwners[held] = null!;
            _context.Host.Styling.ChildBoxOwners[held] = null!;
            _context.Host.Styling.ChildDividerOwners[held] = null!;
            _context.VariantGateClasses[held] = null!;
            _context.StackingArrivals[held] = true;
            _context.StackingParents[held] = true;
            _context.MotionInlineExits[held] = null!;
        }

        [TearDown]
        public void TearDown() => _context.MarkDisposed();

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers; its check holds what the base does.
        [Test, Performance]
        public void ElementsInNoTable() => Run(entered: false);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers; its check holds what the base does.
        [Test, Performance]
        public void ElementsInThreeTables() => Run(entered: true);

        private void Run(bool entered)
        {
            var elements = new List<VisualElement>(ElementCount);
            for (var i = 0; i < ElementCount; i++) elements.Add(new VisualElement());
            var time = new SampleGroup("Sweep.Time", SampleUnit.Millisecond);
            var allocation = new SampleGroup("Sweep.GC", SampleUnit.Undefined);

            for (var i = 0; i < WarmupCount + MeasurementCount; i++)
            {
                if (entered)
                {
                    foreach (var element in elements)
                    {
                        _context.TextRawText[element] = "a";
                        _context.TextRendered[element] = ("a", "a");
                        _context.TextNodeElements[element] = true;
                    }
                }
                var cost = WindowCost.Of(() =>
                {
                    foreach (var element in elements) _context.ClearElementSideTables(element);
                });
                if (_context.TextRawText.Count != 1)
                {
                    throw new System.InvalidOperationException($"expected one entry left, saw {_context.TextRawText.Count}");
                }
                if (i < WarmupCount) continue;
                Measure.Custom(time, cost.Milliseconds);
                Measure.Custom(allocation, cost.AllocationBlocks);
            }
        }
    }
}
