using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that a Portal whose child component changed its rows, or the slot a row stands in, on its own render
    /// takes the rows it holds off the target when it unmounts, and leaves there the row of a Portal behind it and a row
    /// other code put ahead; and that such a render patches its own rows where other code added or removed one ahead.
    /// </summary>
    [TestFixture]
    internal sealed class PortalRangeOwnRenderTests
    {
        public enum Neighbour { None, Mounted, EmptyUntilTheChange }

        [System.Flags]
        public enum Arranged
        {
            None = 0,
            RowAhead = 1,
            RowBehind = 2,
            PortalBehind = 4,
            OtherCodeFirst = 8,
            FlexTarget = 16,
        }

        private static VisualElement s_target;
        private static string s_before;
        private static string s_after;
        private static bool s_hasRowAhead;
        private static bool s_hasRowBehind;
        private static StateUpdater<bool> s_setChanged;
        private static StateUpdater<bool> s_setShown;
        private static StateUpdater<bool> s_setNeighbourHoldsRow;
        private static StateUpdater<bool> s_setLaterGrown;

        [SetUp]
        public void SetUp()
        {
            s_target = new VisualElement();
            s_hasRowAhead = true;
            s_hasRowBehind = true;
            FiberStrictMode.Enabled = false;
        }

        [Component]
        private static VNode Changing()
        {
            var (changed, setChanged) = Hooks.UseState(false);
            s_setChanged = setChanged;
            return V.Fragment((changed ? s_after : s_before).Split(' ').Select(Row).ToArray());
        }

        // "name" or "name:class".
        private static VNode Row(string row)
        {
            var parts = row.Split(':');
            return V.Div(className: parts.Length > 1 ? parts[1] : null, name: parts[0], key: parts[0]);
        }

        [Component]
        private static VNode Unmounting()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Fragment(shown
                ? V.Portal(s_target, new VNode[]
                {
                    s_hasRowAhead ? V.Div(name: "a", key: "a") : null,
                    V.Component(Changing, key: "changing"),
                    s_hasRowBehind ? V.Div(name: "b", key: "b") : null,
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

        [Component]
        private static VNode Later()
        {
            var (grown, setGrown) = Hooks.UseState(false);
            s_setLaterGrown = setGrown;
            return V.Fragment((grown ? "m0 m1" : "m0").Split(' ').Select(Row).ToArray());
        }

        private static string Names() => string.Join(" ", s_target.Children()
            .Where(row => !string.IsNullOrEmpty(row.name)).Select(row => row.name));

        [Component]
        private static VNode Nested()
            => V.Portal(s_target, new VNode[]
            {
                V.Div(name: "shell", key: "shell", children: new VNode[] { V.Component(Changing, key: "changing") }),
            }, key: "nested");

        // GREEN_ON_BASE(characterization): rows other code puts on the target do not move those inside an element.
        [Test]
        public void Given_AnotherWritersRowPutAheadOfAPortal_When_AComponentInsideItsElementRenders_Then_TheElementHoldsItsRows()
        {
            // Arrange
            s_before = "k0";
            s_after = "k0 k1";
            using var mounted = V.Mount(new VisualElement(), V.Component(Nested, key: "nested"));
            mounted.DrainForTest();
            s_target.Insert(0, new VisualElement { name = "other-code" });

            // Act
            s_setChanged.Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(" ", s_target[1].Children().Select(row => row.name)), Is.EqualTo("k0 k1"));
        }

        // GREEN_ON_BASE(refactor): the rows and arrangements are the ones this method already ran.
        // otherCodeAt is the index other code puts a row at ahead of the change, or -1 for none.
        [TestCase("k0", "k0 k1", false, Neighbour.Mounted, -1, "neighbour", TestName = "{m}(AddedBetweenItsEnds)")]
        [TestCase("k0 k1", "k0", false, Neighbour.None, -1, "", TestName = "{m}(TakenFromBetweenItsEnds)")]
        [TestCase("k1", "k0 k1", true, Neighbour.None, -1, "", TestName = "{m}(AddedAheadOfItsOnlyRow)")]
        [TestCase("k0", "k0 k1", false, Neighbour.EmptyUntilTheChange, -1, "neighbour", TestName = "{m}(AddedAheadOfAnEmptyPortal)")]
        [TestCase("k0", "k0 k1", false, Neighbour.Mounted, 0, "other-code neighbour", TestName = "{m}(AddedBehindOtherCodesRow)")]
        public void Given_APortalWhoseChildChangedItsRowsOnItsOwnRender_When_ThePortalUnmounts_Then_OnlyTheRowsOfOthersAreLeft(
            string before, string after, bool isAlone, Neighbour neighbour, int otherCodeAt, string expected)
        {
            // Arrange
            s_before = before;
            s_after = after;
            s_hasRowAhead = !isAlone;
            s_hasRowBehind = !isAlone;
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

        [TestCase("k0", "k0:z-10", Arranged.None, "", TestName = "{m}(GainsZAlone)")]
        [TestCase("k0", "k0:z-10", Arranged.RowAhead | Arranged.PortalBehind, "neighbour",
            TestName = "{m}(GainsZAsTheLastRow)")]
        [TestCase("k0", "k0:z-10", Arranged.RowBehind | Arranged.OtherCodeFirst, "other-code",
            TestName = "{m}(GainsZAsTheFirstRow)")]
        [TestCase("k0:z-10", "k0", Arranged.OtherCodeFirst, "other-code", TestName = "{m}(LosesZ)")]
        [TestCase("k0", "k0:order-1", Arranged.FlexTarget, "", TestName = "{m}(GainsOrder)")]
        [TestCase("k0", "k0 k1:order-1", Arranged.OtherCodeFirst, "other-code", TestName = "{m}(AddsARowThatKeepsItsSlot)")]
        [TestCase("k0", "k0:z-0", Arranged.RowBehind | Arranged.OtherCodeFirst, "other-code", TestName = "{m}(IsLifted)")]
        [TestCase("k0:z-0", "k0", Arranged.RowBehind | Arranged.OtherCodeFirst, "other-code",
            TestName = "{m}(IsNoLongerLifted)")]
        public void Given_APortalWhoseChildChangedWhatStandsInASlot_When_ThePortalUnmounts_Then_OnlyTheRowsOfOthersAreLeft(
            string before, string after, Arranged arranged, string expected)
        {
            // Arrange
            s_before = before;
            s_after = after;
            s_hasRowAhead = arranged.HasFlag(Arranged.RowAhead);
            s_hasRowBehind = arranged.HasFlag(Arranged.RowBehind);
            if (arranged.HasFlag(Arranged.FlexTarget)) s_target.AddToClassList("flex");
            using var mounted = V.Mount(new VisualElement(), V.Fragment(
                V.Component(Unmounting, key: "unmounting"),
                arranged.HasFlag(Arranged.PortalBehind) ? V.Component(Behind, true, key: "behind") : null));
            mounted.DrainForTest();
            if (arranged.HasFlag(Arranged.OtherCodeFirst))
            {
                s_target.Insert(0, new VisualElement { name = "other-code" });
            }
            s_setChanged.Invoke(true);
            mounted.DrainForTest();

            // Act
            s_setShown.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(Names(), Is.EqualTo(expected));
        }

        [Test]
        public void Given_AnotherWritersRowPutAheadOfAPortal_When_ItsChildRendersOnItsOwn_Then_TheChildPatchesItsOwnRows()
        {
            // Arrange
            s_before = "k0";
            s_after = "k0 k1";
            using var mounted = V.Mount(new VisualElement(), V.Component(Unmounting, key: "unmounting"));
            mounted.DrainForTest();
            s_target.Insert(0, new VisualElement { name = "other-code" });

            // Act
            s_setChanged.Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(Names(), Is.EqualTo("other-code a k0 k1 b"));
        }

        [Test]
        public void Given_AnotherWritersRowTakenFromAheadOfAPortal_When_ItsChildRendersOnItsOwn_Then_TheChildPatchesItsOwnRows()
        {
            // Arrange
            s_before = "k0";
            s_after = "k0 k1";
            var otherCode = new VisualElement { name = "other-code" };
            s_target.Add(otherCode);
            using var mounted = V.Mount(new VisualElement(), V.Component(Unmounting, key: "unmounting"));
            mounted.DrainForTest();
            otherCode.RemoveFromHierarchy();

            // Act
            s_setChanged.Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(Names(), Is.EqualTo("a k0 k1 b"));
        }

        [Test]
        public void Given_APortalBehindAnotherThatCaughtUp_When_ItsChildRendersOnItsOwn_Then_TheChildPatchesItsOwnRows()
        {
            // Arrange
            s_before = "k0";
            s_after = "k0 k1";
            using var mounted = V.Mount(new VisualElement(), V.Fragment(
                V.Component(Unmounting, key: "unmounting"),
                V.Portal(s_target, new VNode[] { V.Component(Later, key: "later") }, key: "behind")));
            mounted.DrainForTest();
            s_target.Insert(0, new VisualElement { name = "other-code" });
            s_setChanged.Invoke(true);
            mounted.DrainForTest();

            // Act
            s_setLaterGrown.Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(Names(), Is.EqualTo("other-code a k0 k1 b m0 m1"));
        }
    }
}
