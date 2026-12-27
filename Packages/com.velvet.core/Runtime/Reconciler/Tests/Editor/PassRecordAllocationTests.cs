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

        // What mounting one row allocates besides the record, rounded up over the rows; a block more for each row passes it.
        private const int BlocksOfAMount = 20;
        private const int BlocksOfAMountWithAnEffect = 25;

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

        [Test]
        public void Given_NoRows_When_AnUpdateMountsComponents_Then_TheRecordOfTheirMountsAllocatesNothing()
        {
            // Arrange
            MountHost(static i => V.Component(Plain, key: "r" + i));

            // Act
            var blocks = GCAllocationProbe.MedianBlocksDuring(HideRows, ShowRows);

            // Assert
            Assert.That(blocks, Is.LessThan(BlocksOfAMount * Rows));
        }

        [Test]
        public void Given_NoRows_When_AnUpdateMountsComponentsWithAnEffect_Then_TheRecordOfTheirRunsAllocatesNothing()
        {
            // Arrange
            MountHost(static i => V.Component(WithEffect, key: "r" + i));

            // Act
            var blocks = GCAllocationProbe.MedianBlocksDuring(HideRows, ShowRows);

            // Assert
            Assert.That(blocks, Is.LessThan(BlocksOfAMountWithAnEffect * Rows));
        }

        [Test]
        public void Given_NoRows_When_AnUpdateMountsComponentsWithALayoutEffect_Then_ThePlanOfTheirPlacesAllocatesNothing()
        {
            // Arrange
            MountHost(static i => V.Component(WithLayoutEffect, key: "r" + i));

            // Act
            var blocks = GCAllocationProbe.MedianBlocksDuring(HideRows, ShowRows);

            // Assert
            Assert.That(blocks, Is.LessThan(BlocksOfAMountWithAnEffect * Rows));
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
        private static VNode WithEffect()
        {
            Hooks.UseEffect((Func<Action?>)(static () => null), Array.Empty<object>());
            return V.Div();
        }

        [Component]
        private static VNode WithLayoutEffect()
        {
            Hooks.UseLayoutEffect((Func<Action?>)(static () => null), Array.Empty<object>());
            return V.Div();
        }
    }
}
