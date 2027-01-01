using NUnit.Framework;
using UnityEngine.UIElements;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that <see cref="HostCommitQueue.Remove"/> takes the element it names out of the parent wherever the
    /// element stands — first, in the middle or last — and takes nothing out where the element is not a child.
    /// </summary>
    [TestFixture]
    internal sealed class HostCommitQueueRemovalTests
    {
        private Reconciler _reconciler = null!;

        private HostCommitQueue Host => _reconciler.Context.HostCommit;

        [SetUp]
        public void SetUp() => _reconciler = HostReconciler.Create();

        [TearDown]
        public void TearDown() => _reconciler.Dispose();

        private static VisualElement ParentOf(params string[] names)
        {
            var parent = new VisualElement();
            foreach (var name in names) parent.Add(new VisualElement { name = name });
            return parent;
        }

        private static string Names(VisualElement parent)
        {
            var names = new string[parent.childCount];
            for (var i = 0; i < names.Length; i++) names[i] = parent[i].name;
            return string.Join(",", names);
        }

        [Test]
        public void Given_AMiddleChild_When_Removed_Then_ItIsTheOneThatLeaves()
        {
            // Arrange
            var parent = ParentOf("a", "b", "c");

            // Act
            Host.Remove(parent.AsInstance(), parent[1].AsInstance());

            // Assert
            Assert.That(Names(parent), Is.EqualTo("a,c"));
        }

        // GREEN_ON_BASE(refactor): each row is a case the base runs as a method of its own.
        [TestCase(0, "b,c,d", TestName = "Given_TheFirstChild_When_Removed_Then_ItIsTheOneThatLeaves")]
        [TestCase(3, "a,b,c", TestName = "Given_TheLastChild_When_Removed_Then_ItIsTheOneThatLeaves")]
        public void Given_AChild_When_Removed_Then_ItIsTheOneThatLeaves(int index, string expected)
        {
            // Arrange
            var parent = ParentOf("a", "b", "c", "d");

            // Act
            Host.Remove(parent.AsInstance(), parent[index].AsInstance());

            // Assert
            Assert.That(Names(parent), Is.EqualTo(expected));
        }

        [Test]
        public void Given_AnElementThatIsNotAChild_When_Removed_Then_EveryChildStays()
        {
            // Arrange
            var parent = ParentOf("a", "b", "c");

            // Act
            Host.Remove(parent.AsInstance(), new VisualElement { name = "x" }.AsInstance());

            // Assert
            Assert.That(Names(parent), Is.EqualTo("a,b,c"));
        }

        [Test]
        public void Given_AParentWithNoChildren_When_AnElementIsRemovedFromIt_Then_NothingThrows()
        {
            // Arrange
            var parent = new VisualElement();

            // Act + Assert
            Assert.That(() => Host.Remove(parent.AsInstance(), new VisualElement().AsInstance()), Throws.Nothing);
        }
    }
}
