#nullable enable
using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    /// <summary>
    /// Specifies what putting a class list in rule order leaves an element to allocate where it is mounted, given other
    /// classes, and stripped of its classes and given them back.
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    internal sealed class RuleOrderAllocationTests : PanelTestBase
    {
        private const int Rows = 100;

        // What each allocates, rounded up over the rows; a block more for each class list put in order passes it.
        private const int BlocksOfALabel = 33;
        private const int BlocksOfAMount = 116;
        private const int BlocksOfAChange = 71;
        private const int BlocksOfARoundTrip = 133;

        private Reconciler _reconciler = null!;
        private VisualElement _root = null!;

        public override void SetUp()
        {
            base.SetUp();
            _reconciler = new Reconciler();
            _root = new VisualElement();
        }

        public override void TearDown()
        {
            _reconciler?.Dispose();
            base.TearDown();
        }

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
        public void Given_APanel_When_PlainLabelsMountOnIt_Then_EachAllocatesNoMoreThanItsOwnParts()
        {
            // Arrange
            _window.rootVisualElement.Add(_root);
            var labels = new VNode[Rows];
            for (var i = 0; i < Rows; i++) labels[i] = V.Label(text: "item");

            // Act
            var blocks = Blocks(Array.Empty<VNode>(), labels);

            // Assert
            Assert.That(blocks, Is.LessThan(BlocksOfALabel * Rows));
        }

        [Test]
        public void Given_NoRows_When_RowsOfVariantClassesMount_Then_EachAllocatesNoMoreThanItsOwnParts()
        {
            // Arrange
            var rows = Styled("red");

            // Act
            var blocks = Blocks(Array.Empty<VNode>(), rows);

            // Assert
            Assert.That(blocks, Is.LessThan(BlocksOfAMount * Rows));
        }

        [Test]
        public void Given_RowsOfVariantClasses_When_TheirClassesChange_Then_EachAllocatesNoMoreThanItsOwnParts()
        {
            // Arrange
            var (red, blue) = (Styled("red"), Styled("blue"));

            // Act
            var blocks = Blocks(red, blue);

            // Assert
            Assert.That(blocks, Is.LessThan(BlocksOfAChange * Rows));
        }

        [Test]
        public void Given_RowsOfVariantClasses_When_TheyAreStrippedAndRestored_Then_EachAllocatesNoMoreThanItsOwnParts()
        {
            // Arrange
            var (styled, bare) = (Styled("red"), Bare());
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), styled);
            Action roundTrip = () =>
            {
                _reconciler.Reconcile(_root, styled, bare);
                _reconciler.Reconcile(_root, bare, styled);
            };
            roundTrip();

            // Act
            var blocks = GCAllocationProbe.MedianBlocksDuring(roundTrip);

            // Assert
            Assert.That(blocks, Is.LessThan(BlocksOfARoundTrip * Rows));
        }

        // What going from one tree to the other allocates, once a round trip has filled the pools.
        private int Blocks(VNode[] from, VNode[] to)
        {
            Action back = () => _reconciler.Reconcile(_root, to, from);
            Action forth = () => _reconciler.Reconcile(_root, from, to);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), from);
            forth();
            return GCAllocationProbe.MedianBlocksDuring(back, forth);
        }

        private static VNode[] Styled(string tint)
        {
            var rows = new VNode[Rows];
            for (var i = 0; i < Rows; i++)
            {
                rows[i] = V.Div($"hover:bg-{tint}-500", V.Label(className: $"hover:text-{tint}-500", text: "cell"));
            }
            return rows;
        }

        private static VNode[] Bare()
        {
            var rows = new VNode[Rows];
            for (var i = 0; i < Rows; i++) rows[i] = V.Div("flex", V.Label(text: "cell"));
            return rows;
        }
    }
}
