using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the children of an element a render holds once other code has put a child of its own among them: the update
    /// keeps, moves and removes what the render declared, and a child it gains goes ahead of the declared one behind it
    /// that stays, or to the end. The orders are React 19's.
    /// </summary>
    [TestFixture]
    internal sealed class OtherCodeRowTests
    {
        private static StateUpdater<string> s_set;

        [SetUp]
        public void SetUp()
        {
            s_set = default;
            FiberStrictMode.Enabled = false;
        }

        [Component]
        private static VNode Letters(string first)
        {
            var (letters, set) = Hooks.UseState(first);
            s_set = set;
            return V.Div(name: "container", children: letters.Select(letter => V.Div(name: letter.ToString(), key: letter.ToString())).ToArray());
        }

        private static string Names(VisualElement container) => string.Join("|", container.Children().Select(child => child.name));

        private static void Render(MountedTree mounted, string letters)
        {
            s_set.Invoke(letters);
            mounted.DrainForTest();
        }

        [TestCase("a", 1, "ab", "a|m|b")]
        [TestCase("", 0, "b", "m|b")]
        [TestCase("ab", 0, "abc", "m|a|b|c")]
        [TestCase("ab", 0, "b", "m|b")]
        [TestCase("abc", 1, "cab", "m|c|a|b")]
        [TestCase("ac", 1, "abc", "a|m|b|c")]
        [TestCase("abc", 1, "bc", "m|b|c")]
        [TestCase("abc", 3, "cba", "c|m|b|a")]
        public void Given_AChildOtherCodePutAmongARendersOwn_When_TheRenderChangesThem_Then_TheyStandWhereReactPutsThem(
            string before, int index, string after, string expected)
        {
            // Arrange
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(Letters, before));
            var container = root.Q("container");
            container.Insert(index, new VisualElement { name = "m" });

            // Act
            Render(mounted, after);

            // Assert
            Assert.That(Names(container), Is.EqualTo(expected));
        }

        [Test]
        public void Given_ChildrenOtherCodeAppendedBetweenRenders_When_TheRenderLosesOne_Then_TheOthersStayWhereTheyStood()
        {
            // Arrange
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(Letters, "a"));
            var container = root.Q("container");
            container.Add(new VisualElement { name = "m" });
            Render(mounted, "ab");
            container.Add(new VisualElement { name = "n" });
            Render(mounted, "abc");

            // Act
            Render(mounted, "ac");

            // Assert
            Assert.That(Names(container), Is.EqualTo("a|m|n|c"));
        }

        [Test]
        public void Given_AChildOtherCodeAppended_When_TheRenderDropsEveryOneOfItsOwnAndBringsThemBack_Then_TheyStandBehindIt()
        {
            // Arrange
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(Letters, "ab"));
            var container = root.Q("container");
            container.Add(new VisualElement { name = "m" });
            Render(mounted, "");

            // Act
            Render(mounted, "ab");

            // Assert
            Assert.That(Names(container), Is.EqualTo("m|a|b"));
        }
    }
}
