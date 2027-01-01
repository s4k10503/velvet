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
        // GREEN_ON_BASE(refactor): the base finds the same container, from a method that asks no reconciler.
        // Change `ve = _ctx.ChildLists.ParentOf(ve)` to `ve = default` in IsInsideOrphan and only the mount point itself
        // is tested.
        [Test]
        public void Given_AMountPointInsideADroppedContainer_When_TheContainersAreSearched_Then_ItIsInsideOne()
        {
            // Arrange
            var orphan = new VisualElement();
            var mountPoint = new VisualElement();
            orphan.Add(mountPoint);
            using var reconciler = HostReconciler.Create();
            const BindingFlags members = BindingFlags.NonPublic | BindingFlags.Instance;
            var childPass = typeof(Reconciler).GetProperty("ChildPass", members)!.GetValue(reconciler);
            var general = typeof(ChildReconciler).GetField("_general", members)!.GetValue(childPass);
            var method = typeof(GeneralPathReconciler).GetMethod("IsInsideOrphan", members | BindingFlags.Static)!;

            // Act
            var inside = (bool)method.Invoke(general, new object[] { mountPoint.AsInstance(), new HashSet<HostInstance> { orphan.AsInstance() } })!;

            // Assert
            Assert.That(inside, Is.True);
        }
    }
}
