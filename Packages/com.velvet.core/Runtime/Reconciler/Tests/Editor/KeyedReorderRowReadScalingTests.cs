using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that re-placing a few children of a long container reads a number of its children that does not
    /// grow with the container: each child is found from the container's row model rather than by a table of every
    /// child or a scan from the front.
    /// </summary>
    [TestFixture]
    internal sealed class KeyedReorderRowReadScalingTests
    {
        private Reconciler _reconciler = null!;

        [SetUp]
        public void SetUp() => _reconciler = HostReconciler.Create();

        [TearDown]
        public void TearDown() => _reconciler.Dispose();

        private const int Moved = 8;

        // Rotates the last Moved children of a container of count children, the first of them to the end, and
        // returns the lookups in the row model that took. The model is built before the count starts, so what is counted is the
        // pass and not the model's first read.
        private int LookupsOfARotationAtTheEndOf(int count)
        {
            var parent = new VisualElement();
            var children = new VisualElement[count];
            for (var i = 0; i < count; i++)
            {
                children[i] = new VisualElement();
                parent.Add(children[i]);
            }
            var first = count - Moved;
            var newElements = new List<(HostInstance element, bool isExisting)>();
            for (var i = 1; i < Moved; i++) newElements.Add((children[first + i].AsInstance(), true));
            newElements.Add((children[first].AsInstance(), true));
            var anchors = new HashSet<int>();
            for (var i = 0; i < Moved - 1; i++) anchors.Add(i);
            var placement = new ChildElementPlacement(new ReconcilerBufferPool(), _reconciler.Context.HostCommit);
            ElementLists.PhysicalIndexOf(parent, children[0]);
            var lookups = RowModelAccess.CountLookups(parent);

            placement.ReorderToNewElementOrder(parent.AsInstance(), newElements, anchors, slotStart: first);

            return lookups.Count;
        }

        [Test]
        public void Given_ARotationOfTheLastChildren_When_TheContainerIsTwiceAsLong_Then_TheLookupsGrowLessThanOneAndAHalfTimes()
        {
            // Arrange
            var lookupsAtN = LookupsOfARotationAtTheEndOf(1000);

            // Act
            var lookupsAt2N = LookupsOfARotationAtTheEndOf(2000);

            // Assert — a pass that looked nothing up leaves no ratio, so it fails rather than passing as constant.
            var growth = lookupsAtN > 0 ? (double)lookupsAt2N / lookupsAtN : double.PositiveInfinity;
            Assert.That(growth, Is.LessThan(1.5));
        }
    }
}
