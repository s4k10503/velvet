using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that a parent re-render which removes a whole list of inline components does work on the
    /// container proportional to the list, not to its square.
    /// <list type="bullet">
    /// <item>Each removed row is found at its slot from the one removed before it rather than from the first
    /// child, which the container's child reads count.</item>
    /// <item>The fibers a removed row holds are selected from the row's own subtree rather than by testing every
    /// registered fiber against it, which the lookups of the rows in the registry's table of containers count.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class KeyedListClearScalingTests
    {
        private sealed class CountingBox : VisualElement
        {
            public int Reads;

            public override VisualElement contentContainer
            {
                get
                {
                    Reads++;
                    return this;
                }
            }
        }

        // Counts the lookups of a row, and not those of the box, which the rows' own fibers ask for as they leave.
        private sealed class CountedRows : IEqualityComparer<HostInstance>
        {
            public int Lookups;

            public bool Equals(HostInstance left, HostInstance right) => left == right;

            public int GetHashCode(HostInstance instance)
            {
                if (instance.Value is Label) Lookups++;
                return instance.GetHashCode();
            }
        }

        private static CountedRows CountRowLookups(ComponentRegistry registry)
        {
            var counted = new CountedRows();
            var field = typeof(ComponentRegistry).GetField("_tenancies", BindingFlags.Instance | BindingFlags.NonPublic)!;
            field.SetValue(registry, new Dictionary<HostInstance, InlineTenancy>(
                (Dictionary<HostInstance, InlineTenancy>)field.GetValue(registry), counted));
            return counted;
        }

        private static int s_rows;
        private static StateUpdater<int> s_setTick;

        [Component(Compiler = false)]
        private static VNode List()
        {
            var (_, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            var children = new VNode[s_rows];
            for (var i = 0; i < s_rows; i++) children[i] = V.Component(Row, i, key: "k" + i);
            return V.Custom<CountingBox>(name: "box", children: children);
        }

        [Component(Compiler = false)]
        private static VNode Row(int i) => V.Label(name: "r" + i, key: "r");

        private static (int Reads, int RowLookups) CountsWhileTheListIsCleared(int rows)
        {
            s_rows = rows;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(List));
            var box = root.Q<CountingBox>("box");
            box.Reads = 0;
            var rowsAskedFor = CountRowLookups(mounted.Root.Reconciler.Context.ComponentRegistry);
            s_rows = 0;
            s_setTick.Invoke(t => t + 1);
            mounted.FlushStateForTest();
            return (box.Reads, rowsAskedFor.Lookups);
        }

        // A pass that counted nothing leaves no ratio, so it fails rather than passing as linear.
        private static double Growth(int atN, int at2N) => atN > 0 ? (double)at2N / atN : double.PositiveInfinity;

        [Test]
        public void Given_AListOfInlineComponents_When_ItIsClearedAtTwiceTheLength_Then_TheContainerReadsGrowLessThanTwoAndAHalfTimes()
        {
            // Arrange
            var atN = CountsWhileTheListIsCleared(100).Reads;

            // Act
            var at2N = CountsWhileTheListIsCleared(200).Reads;

            // Assert — doubling the list doubles a linear count and quadruples a quadratic one; the bound sits between.
            Assert.That(Growth(atN, at2N), Is.LessThan(2.5));
        }

        // GREEN_ON_BASE(characterization): the base already selects a row's fibers from its own subtree. Selecting them in
        // ComponentRegistry.CollectFibersIn through CollectFibersUnder instead reddens it.
        [Test]
        public void Given_AListOfInlineComponents_When_ItIsClearedAtTwiceTheLength_Then_TheRowsAreLookedUpLessThanTwoAndAHalfTimesAsOften()
        {
            // Arrange
            var atN = CountsWhileTheListIsCleared(100).RowLookups;

            // Act
            var at2N = CountsWhileTheListIsCleared(200).RowLookups;

            // Assert — same bound as above. A scan of every registered fiber looks no row up, and leaves no ratio.
            Assert.That(Growth(atN, at2N), Is.LessThan(2.5));
        }
    }
}
