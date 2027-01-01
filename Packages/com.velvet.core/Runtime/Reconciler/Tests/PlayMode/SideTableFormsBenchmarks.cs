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
        public void TearDown() => SideTableForm.Form = 2;

        private static void Alternate(Action<int, bool> round)
        {
            for (var i = -3; i < Rounds; i++)
            {
                for (var k = 0; k < 3; k++) round((i + k + 3) % 3, i >= 0);
            }
        }

        private static void Take(bool measured, string name, int form, WindowCost cost)
        {
            if (!measured) return;
            var suffix = form == 0 ? ".old" : form == 1 ? ".dense" : ".chain";
            Measure.Custom(new SampleGroup(name + suffix + ".Time", SampleUnit.Millisecond), cost.Milliseconds);
            Measure.Custom(new SampleGroup(name + suffix + ".GC", SampleUnit.Undefined), cost.AllocationBlocks);
        }

        [Test, Performance]
        public void KeyedRows() => Alternate((form, measured) =>
        {
            SideTableForm.Form = form;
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
                Take(measured && takes, name, form, cost);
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
            Alternate((form, measured) =>
            {
                SideTableForm.Form = form;
                var context = new ReconcilerContext();
                Pass(context, elements, form, false);
                Pass(context, elements, form, measured);
                context.MarkDisposed();
            });
        }

        private static void Pass(ReconcilerContext context, List<VisualElement> elements, int form, bool takes)
        {
                    var styling = context.Host.Styling;
                    Take(takes, "EnterThree", form, WindowCost.Of(() =>
                    {
                        foreach (var element in elements)
                        {
                            styling.TextRawText[element] = "a";
                            styling.TextRendered[element] = ("a", "a");
                            styling.TextNodeElements[element] = true;
                        }
                    }));
                    var found = 0;
                    Take(takes, "ReadOneHeldOneNot", form, WindowCost.Of(() =>
                    {
                        foreach (var element in elements)
                        {
                            if (styling.TextRawText.TryGetValue(element, out _)) found++;
                            if (styling.HasClassVariants.TryGetValue(element, out _)) found++;
                        }
                    }));
                    if (found != Elements) throw new InvalidOperationException("read " + found);
                    Take(takes, "SweepThree", form, WindowCost.Of(() =>
                    {
                        foreach (var element in elements) context.ClearElementSideTables(element);
                    }));
                    Take(takes, "SweepNone", form, WindowCost.Of(() =>
                    {
                        foreach (var element in elements) context.ClearElementSideTables(element);
                    }));
        }
    }
}
