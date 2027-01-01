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
            _context.Host.Styling.StructuralVariants[held] = new();
            _context.Host.Styling.HasClassVariants[held] = new();
            _context.Host.Styling.AttributeVariants[held] = new();
            _context.Host.Styling.DataAttributes[held] = new();
            _context.Host.Styling.SupportsVariants[held] = new();
            _context.Host.Styling.CustomPropertyClasses[held] = new();
            _context.Host.Motion.MotionChildLabel[held] = "a";
            _context.Host.LayoutId.ElementToLayoutId[held] = "a";
            _context.Host.Paint.SkewDriven[held] = default;
            _context.Host.Styling.TextRawText[held] = "a";
            _context.Host.Styling.TextRendered[held] = ("a", "a");
            _context.Host.Styling.TextNodeElements[held] = true;
            _context.Host.Styling.TextWhitespaceOwned[held] = true;
            _context.Host.Styling.ChildVariantOwners[held] = null!;
            _context.Host.Styling.ChildBoxOwners[held] = null!;
            _context.Host.Styling.ChildDividerOwners[held] = null!;
            _context.Host.VariantGates.VariantGateClasses[held] = null!;
            _context.Host.ZLayers.StackingArrivals[held] = true;
            _context.Host.ZLayers.StackingParents[held] = true;
            _context.Host.Motion.MotionInlineExits[held] = null!;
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
                        _context.Host.Styling.TextRawText[element] = "a";
                        _context.Host.Styling.TextRendered[element] = ("a", "a");
                        _context.Host.Styling.TextNodeElements[element] = true;
                    }
                }
                var cost = WindowCost.Of(() =>
                {
                    foreach (var element in elements) _context.ClearElementSideTables(element.AsInstance());
                });
                if (_context.Host.Styling.TextRawText.Count != 1)
                {
                    throw new System.InvalidOperationException($"expected one entry left, saw {_context.Host.Styling.TextRawText.Count}");
                }
                if (i < WarmupCount) continue;
                Measure.Custom(time, cost.Milliseconds);
                Measure.Custom(allocation, cost.AllocationBlocks);
            }
        }
    }
}
