#nullable enable
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    [TestFixture]
    internal sealed class SideTableFormsBenchmarks
    {
        private const int Rounds = 24;
        private const int Elements = 20000;

        [TearDown]
        public void TearDown() => SideTableForm.Old = false;

        private static void Alternate(Action<bool, bool> round)
        {
            for (var i = -2; i < Rounds; i++)
            {
                round(i % 2 == 0, i >= 0);
                round(i % 2 != 0, i >= 0);
            }
        }

        private static void Take(bool measured, string name, bool old, WindowCost cost)
        {
            if (!measured) return;
            var form = old ? ".old" : ".new";
            Measure.Custom(new SampleGroup(name + form + ".Time", SampleUnit.Millisecond), cost.Milliseconds);
            Measure.Custom(new SampleGroup(name + form + ".GC", SampleUnit.Undefined), cost.AllocationBlocks);
        }

        [Test, Performance]
        public void KeyedRows() => Alternate((old, measured) =>
        {
            SideTableForm.Old = old;
            KeyedBenchmarkApp.Reset();
            using var mounted = V.Mount(new VisualElement(), V.Component(KeyedBenchmarkApp.RenderApp));
            mounted.FlushStateForTest();
            void Act(string name, KeyedAction action, bool takes)
            {
                var cost = WindowCost.Of(() =>
                {
                    KeyedBenchmarkApp.Dispatch(action);
                    mounted.FlushStateForTest();
                });
                Take(measured && takes, name, old, cost);
            }
            KeyedAction Run() => new(KeyedActionKind.Run, Count: 1000);
            Act("Create", Run(), false);
            for (var i = 0; i < 2; i++)
            {
                Act("Clear", new KeyedAction(KeyedActionKind.Clear), true);
                Act("Create", Run(), true);
                Act("Replace", Run(), true);
                Act("Update", new KeyedAction(KeyedActionKind.Update), true);
            }
        });

        [Test, Performance]
        public void Tables()
        {
            var elements = new List<VisualElement>(Elements);
            for (var i = 0; i < Elements; i++) elements.Add(new VisualElement());
            Alternate((old, measured) =>
            {
                SideTableForm.Old = old;
                var context = new ReconcilerContext();
                Pass(context, elements, old, false);
                Pass(context, elements, old, measured);
                context.MarkDisposed();
            });
        }

        private static void Pass(ReconcilerContext context, List<VisualElement> elements, bool old, bool takes)
        {
                    var styling = context.Host.Styling;
                    Take(takes, "EnterThree", old, WindowCost.Of(() =>
                    {
                        foreach (var element in elements)
                        {
                            styling.TextRawText[element] = "a";
                            styling.TextRendered[element] = ("a", "a");
                            styling.TextNodeElements[element] = true;
                        }
                    }));
                    var found = 0;
                    Take(takes, "ReadOneHeldOneNot", old, WindowCost.Of(() =>
                    {
                        foreach (var element in elements)
                        {
                            if (styling.TextRawText.TryGetValue(element, out _)) found++;
                            if (styling.HasClassVariants.TryGetValue(element, out _)) found++;
                        }
                    }));
                    if (found != Elements) throw new InvalidOperationException("read " + found);
                    Take(takes, "SweepThree", old, WindowCost.Of(() =>
                    {
                        foreach (var element in elements) context.ClearElementSideTables(element);
                    }));
                    Take(takes, "SweepNone", old, WindowCost.Of(() =>
                    {
                        foreach (var element in elements) context.ClearElementSideTables(element);
                    }));
        }
    }
}
