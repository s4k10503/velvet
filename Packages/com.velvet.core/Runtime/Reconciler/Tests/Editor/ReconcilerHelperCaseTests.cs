using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace Velvet.Tests
{
    /// <summary>
    /// A small decision of the reconcile pass, reached directly: whether a mount point sits inside a dropped container.
    /// </summary>
    [TestFixture]
    internal sealed class ReconcilerHelperCaseTests
    {
        // GREEN_ON_BASE(refactor): no line of this case changed; the cases above it went with the code they read.
        // Change `ve = ChildListWrites.ParentOf(ve)` to `ve = null` in IsInsideOrphan and only the mount point itself
        // is tested.
        [Test]
        public void Given_AMountPointInsideADroppedContainer_When_TheContainersAreSearched_Then_ItIsInsideOne()
        {
            // Arrange
            var orphan = new VisualElement();
            var mountPoint = new VisualElement();
            orphan.Add(mountPoint);
            var method = typeof(GeneralPathReconciler).GetMethod("IsInsideOrphan", BindingFlags.NonPublic | BindingFlags.Static)!;

            // Act
            var inside = (bool)method.Invoke(null, new object[] { mountPoint, new HashSet<VisualElement> { orphan } })!;

            // Assert
            Assert.That(inside, Is.True);
        }
    }
}
