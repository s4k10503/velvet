#nullable enable
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    /// <summary>
    /// Specifies that what an update records to be able to give up its walk costs no allocation per row: not for a row it
    /// removes, nor for one it mounts.
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    internal sealed class PassRecordAllocationTests
    {
        private const int Rows = 100;

        // No more than the pool of labels keeps, so that mounting them builds no element.
        private const int PooledRows = 30;

        // Whole blocks for each row, so that a block a commit takes or spares once moves none of these.
        private const int BlocksOfAMount = 10;
        private const int BlocksOfAnEffect = 5;
        private const int BlocksOfALayoutEffect = 5;

        private static StateUpdater<int> s_setRows;
        private static Func<int, VNode> s_row = null!;
        private static object? s_made;

        private MountedTree _mounted = null!;

        [TearDown]
        public void TearDown() => _mounted?.Dispose();

        // GREEN_ON_BASE(characterization): the probe counts a known array whatever the reconciler does.
        [Test]
        public void Given_ADelegateAllocatingAKnownArray_When_Probed_Then_TheProbeCountsIt()
        {
            // Act
            var blocks = GCAllocationCanary.BlocksForKnownArray();

            // Assert
            Assert.That(blocks, Is.GreaterThan(0));
        }

        [Test]
        public void Given_ComponentRows_When_AnUpdateRemovesThem_Then_NoneOfThemAllocates()
        {
            // Arrange
            MountHost(static i => V.Component(Plain, key: "r" + i));

            // Act
            var blocks = GCAllocationProbe.MedianBlocksDuring(ShowRows, HideRows);

            // Assert
            Assert.That(blocks, Is.LessThan(Rows));
        }

        [Test]
        public void Given_ElementRows_When_AnUpdateRemovesThem_Then_NoneOfThemAllocates()
        {
            // Arrange
            MountHost(static i => V.Div(key: "r" + i));

            // Act
            var blocks = GCAllocationProbe.MedianBlocksDuring(ShowRows, HideRows);

            // Assert
            Assert.That(blocks, Is.LessThan(Rows));
        }

        // GREEN_ON_BASE(characterization): red where a mount records its undo in a delegate.
        [Test]
        public void Given_NoRows_When_AnUpdateMountsComponents_Then_TheRecordOfTheirMountsAllocatesNothing()
        {
            // Act
            var blocks = BlocksOfMounting(Nothing);

            // Assert
            Assert.That(blocks / PooledRows, Is.EqualTo(BlocksOfAMount));
        }

        // GREEN_ON_BASE(characterization): red where enrolling a passive effect records its undo in a delegate.
        [Test]
        public void Given_NoRows_When_AnUpdateMountsComponentsWithAnEffect_Then_TheRecordOfTheirRunsAllocatesNothing()
        {
            // Arrange
            var without = BlocksOfMounting(Nothing);

            // Act
            var blocks = BlocksOfMounting(NothingWithAnEffect);

            // Assert
            Assert.That((blocks - without) / PooledRows, Is.EqualTo(BlocksOfAnEffect));
        }

        // GREEN_ON_BASE(characterization): red where the plan makes a list for each component it places.
        [Test]
        public void Given_NoRows_When_AnUpdateMountsComponentsWithALayoutEffect_Then_ThePlanOfTheirPlacesAllocatesNothing()
        {
            // Arrange
            var without = BlocksOfMounting(JustALabel);

            // Act
            var blocks = BlocksOfMounting(LabelWithALayoutEffect);

            // Assert
            Assert.That((blocks - without) / PooledRows, Is.EqualTo(BlocksOfALayoutEffect));
        }

        [Test]
        public void Given_NoWalk_When_ATableAWalkMayWriteIsMade_Then_ItAllocatesItsDictionaryAndItself()
        {
            // Arrange
            var dictionary = GCAllocationProbe.MedianBlocksDuring(static () => s_made = new Dictionary<object, object>());

            // Act
            var table = GCAllocationProbe.MedianBlocksDuring(static () => s_made = new WalkTable<object, object>());

            // Assert
            Assert.That(table, Is.EqualTo(dictionary + 1));
        }

        // Rendered with the rows and without them once, so that what a first pass makes to keep is made.
        private void MountHost(Func<int, VNode> row)
        {
            s_row = row;
            _mounted = V.Mount(new VisualElement(), V.Component(Host, key: "host"));
            ShowRows();
            HideRows();
        }

        private int BlocksOfMounting(Func<VNode?> row)
        {
            _mounted?.Dispose();
            MountHost(i => V.Component(row, key: "r" + i));
            return GCAllocationProbe.MedianBlocksDuring(HideRows, () => Render(PooledRows));
        }

        private void ShowRows() => Render(Rows);

        private void HideRows() => Render(0);

        private void Render(int rows)
        {
            s_setRows.Invoke(rows);
            _mounted.DrainForTest();
        }

        [Component]
        private static VNode Host()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_setRows = setCount;
            var rows = new VNode[count];
            for (var i = 0; i < count; i++) rows[i] = s_row(i);
            return V.Div(children: rows);
        }

        [Component]
        private static VNode Plain() => V.Div();

        [Component]
        private static VNode? Nothing() => null;

        [Component]
        private static VNode? NothingWithAnEffect()
        {
            Hooks.UseEffect((Func<Action?>)(static () => null), Array.Empty<object>());
            return null;
        }

        [Component]
        private static VNode JustALabel() => V.Label();

        [Component]
        private static VNode LabelWithALayoutEffect()
        {
            Hooks.UseLayoutEffect((Func<Action?>)(static () => null), Array.Empty<object>());
            return V.Label();
        }
    }
}
