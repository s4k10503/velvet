using System;
using System.Linq;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    /// <summary>
    /// One update that reorders the keyed children of an element with no panel: shuffled or reversed, of plain elements
    /// and of components whose layout effect runs again with the move, at two lengths a reader compares for how the cost
    /// grows. The order the elements end in is compared with the one declared after every iteration, and a difference
    /// throws.
    /// </summary>
    [TestFixture]
    internal sealed class KeyedReorderBenchmarks
    {
        private static readonly int WarmupCount = BenchmarkRun.Warmup(2);
        private static readonly int MeasurementCount = BenchmarkRun.Measurements(10);

        private static StateUpdater<int[]> s_setOrder;
        private static bool s_observing;
        private static int s_turn;

        private sealed record RowProps(int Id, int Turn);

        [Component(Compiler = false)]
        private static VNode Row(RowProps props)
        {
            Hooks.UseLayoutEffect(() => () => { }, new object[] { props.Turn });
            return V.Div(name: props.Id.ToString());
        }

        [Component(Compiler = false)]
        private static VNode List(int[] first)
        {
            var (order, setOrder) = Hooks.UseState(first);
            s_setOrder = setOrder;
            s_turn++;
            return V.Fragment(order.Select(id => s_observing
                ? (VNode)V.Component(Row, new RowProps(id, s_turn), key: id.ToString())
                : (VNode)V.Div(name: id.ToString(), key: id.ToString())).ToArray());
        }

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers, so the base runs it green.
        [Test, Performance]
        public void Shuffle_OfElements([Values(1000, 2000)] int rows) => Run(rows, observing: false, Shuffled);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers, so the base runs it green.
        [Test, Performance]
        public void Shuffle_OfComponentsWithLayoutEffects([Values(1000, 2000)] int rows) => Run(rows, observing: true, Shuffled);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers, so the base runs it green.
        [Test, Performance]
        public void Reverse_OfComponentsWithLayoutEffects([Values(1000, 2000)] int rows)
            => Run(rows, observing: true, (order, _) => order.Reverse().ToArray());

        private static int[] Shuffled(int[] order, Random random)
        {
            var shuffled = (int[])order.Clone();
            for (var i = shuffled.Length - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
            }
            return shuffled;
        }

        private static void Run(int rows, bool observing, Func<int[], Random, int[]> reorder)
        {
            s_observing = observing;
            var random = new Random(1);
            var order = Enumerable.Range(0, rows).ToArray();
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(List, order));
            mounted.FlushStateForTest();
            var time = new SampleGroup("Op.Time", SampleUnit.Millisecond);
            var allocation = new SampleGroup("Op.GC", SampleUnit.Undefined);
            for (var i = 0; i < WarmupCount + MeasurementCount; i++)
            {
                var next = reorder(order, random);
                var cost = WindowCost.Of(() =>
                {
                    s_setOrder.Invoke(next);
                    mounted.FlushStateForTest();
                });
                order = next;
                if (!root.Children().Select(child => child.name).SequenceEqual(order.Select(id => id.ToString())))
                {
                    throw new InvalidOperationException("The elements do not stand in the order declared.");
                }
                if (i < WarmupCount) continue;
                Measure.Custom(time, cost.Milliseconds);
                Measure.Custom(allocation, cost.AllocationBlocks);
            }
        }
    }
}
