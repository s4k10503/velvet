using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    /// <summary>
    /// Specifies what putting a class list in rule order allocates besides the sort key of each class.
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    internal sealed class RuleOrderAllocationTests
    {
        // The keys, the indexes sorted by them, the comparison and what it captures, and the places.
        private const int BlocksOfAnOrder = 5;

        // GREEN_ON_BASE(characterization): the probe counts a known array whatever the order does.
        [Test]
        public void Given_ADelegateAllocatingAKnownArray_When_Probed_Then_TheProbeCountsIt()
        {
            // Act
            var blocks = GCAllocationCanary.BlocksForKnownArray();

            // Assert
            Assert.That(blocks, Is.GreaterThan(0));
        }

        // GREEN_ON_BASE(characterization): the base keeps the keys in an array already. Collecting them in a List reddens it.
        [Test]
        public void Given_AClassList_When_PutInOrder_Then_ItAllocatesNoListBesidesItsClasses()
        {
            // Arrange
            var one = new[] { "flex" };
            var two = new[] { "flex", "flex" };

            // Act
            var besidesTheClasses = 2 * BlocksOf(one) - BlocksOf(two);

            // Assert
            Assert.That(besidesTheClasses, Is.EqualTo(BlocksOfAnOrder));
        }

        private static int BlocksOf(string[] classNames)
        {
            StyleRuleOrder.OrdinalsOf(classNames);
            return GCAllocationProbe.MedianBlocksDuring(() => StyleRuleOrder.OrdinalsOf(classNames));
        }
    }
}
