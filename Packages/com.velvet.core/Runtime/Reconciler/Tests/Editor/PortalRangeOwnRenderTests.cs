using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that a Portal whose child component changed its number of rows on its own render takes the rows it holds
    /// off the target when it unmounts, and leaves there the row of a Portal behind it and a row other code put ahead.
    /// </summary>
    [TestFixture]
    internal sealed class PortalRangeOwnRenderTests
    {
        public enum Neighbour { None, Mounted, EmptyUntilTheChange }

        private static VisualElement s_target;
        private static string s_before;
        private static string s_after;
        private static bool s_isAlone;
        private static StateUpdater<bool> s_setChanged;
        private static StateUpdater<bool> s_setShown;
        private static StateUpdater<bool> s_setNeighbourHoldsRow;

        [SetUp]
        public void SetUp()
        {
            s_target = new VisualElement();
            FiberStrictMode.Enabled = false;
        }

        [Component]
        private static VNode Changing()
        {
            var (changed, setChanged) = Hooks.UseState(false);
            s_setChanged = setChanged;
            return V.Fragment((changed ? s_after : s_before).Split(' ').Select(row => (VNode)V.Div(name: row, key: row)).ToArray());
        }

        [Component]
        private static VNode Unmounting()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Fragment(shown
                ? V.Portal(s_target, new VNode[]
                {
                    s_isAlone ? null : V.Div(name: "a", key: "a"),
                    V.Component(Changing, key: "changing"),
                    s_isAlone ? null : V.Div(name: "b", key: "b"),
                }, key: "portal")
                : null);
        }

        [Component]
        private static VNode Behind(bool startsWithARow)
        {
            var (holdsRow, setHoldsRow) = Hooks.UseState(startsWithARow);
            s_setNeighbourHoldsRow = setHoldsRow;
            return V.Portal(s_target, new VNode[] { holdsRow ? V.Div(name: "neighbour", key: "row") : null }, key: "behind");
        }

        // otherCodeAt is the index other code puts a row at ahead of the change, or -1 for none.
        [TestCase("k0", "k0 k1", false, Neighbour.Mounted, -1, "neighbour", TestName = "{m}(AddedBetweenItsEnds)")]
        [TestCase("k0 k1", "k0", false, Neighbour.None, -1, "", TestName = "{m}(TakenFromBetweenItsEnds)")]
        [TestCase("k1", "k0 k1", true, Neighbour.None, -1, "", TestName = "{m}(AddedAheadOfItsOnlyRow)")]
        [TestCase("k0", "k0 k1", false, Neighbour.EmptyUntilTheChange, -1, "neighbour", TestName = "{m}(AddedAheadOfAnEmptyPortal)")]
        [TestCase("k0", "k0 k1", false, Neighbour.Mounted, 0, "other-code neighbour", TestName = "{m}(AddedBehindOtherCodesRow)")]
        [TestCase("k0", "k0 k1", false, Neighbour.Mounted, 2, "neighbour", TestName = "{m}(AddedAheadOfOtherCodesRowInside)")]
        public void Given_APortalWhoseChildChangedItsRowsOnItsOwnRender_When_ThePortalUnmounts_Then_OnlyTheRowsOfOthersAreLeft(
            string before, string after, bool isAlone, Neighbour neighbour, int otherCodeAt, string expected)
        {
            // Arrange
            s_before = before;
            s_after = after;
            s_isAlone = isAlone;
            using var mounted = V.Mount(new VisualElement(), V.Fragment(
                V.Component(Unmounting, key: "unmounting"),
                neighbour == Neighbour.None ? null : V.Component(Behind, neighbour == Neighbour.Mounted, key: "behind")));
            mounted.DrainForTest();
            if (otherCodeAt >= 0) s_target.Insert(otherCodeAt, new VisualElement { name = "other-code" });
            s_setChanged.Invoke(true);
            mounted.DrainForTest();
            if (neighbour == Neighbour.EmptyUntilTheChange) s_setNeighbourHoldsRow.Invoke(true);
            mounted.DrainForTest();

            // Act
            s_setShown.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(" ", s_target.Children().Select(row => row.name)), Is.EqualTo(expected));
        }
    }
}
