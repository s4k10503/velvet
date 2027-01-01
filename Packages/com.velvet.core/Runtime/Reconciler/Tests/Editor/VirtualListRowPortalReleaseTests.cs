using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that the target of a <c>V.Portal</c> a component row of a <c>V.VirtualList</c> renders lets go of the row's
    /// content with the row: where the list renders new rows in place of all it had, where one row leaves, and where the
    /// list itself is removed.
    /// </summary>
    [TestFixture]
    internal sealed class VirtualListRowPortalReleaseTests
    {
        private static VisualElement s_target;
        private static string[] s_items;
        private static StateUpdater<int> s_render;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_target = new VisualElement();
            s_items = new[] { "a", "b" };
            s_render = default;
        }

        [Component(Compiler = false)]
        private static VNode PortalRow(string item)
            => V.Div(children: new VNode[]
            {
                V.Portal(s_target, new VNode[] { V.Label(text: item) }, key: "portal"),
            });

        // Shows no list where there are no items to name.
        [Component(Compiler = false)]
        private static VNode ListHost()
        {
            var (_, setRender) = Hooks.UseState(0);
            s_render = setRender;
            return V.Div(children: new VNode[]
            {
                s_items == null
                    ? null
                    : V.VirtualList(s_items, item => item, itemHeight: 10f,
                        renderer: item => V.Component(PortalRow, item, key: item), overscan: 0, key: "list"),
            });
        }

        private static void Render(MountedTree mounted)
        {
            s_render.Invoke(previous => previous + 1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        // Shows the rows of "a" and "b", rendered in the host's pass.
        private MountedTree MountShowingBothRows()
        {
            var mounted = V.Mount(_root, V.Component(ListHost));
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[_root.Q<ScrollView>()], 200f);
            Render(mounted);
            return mounted;
        }

        // GREEN_ON_BASE(characterization): the base releases a row's Portal with the row.
        // Drop the CleanupElement call of FiberElementCleaner.TearDownListRow and "a" and "b" stay in the target.
        [Test]
        public void Given_ComponentRowsHoldingPortals_When_TheListRendersNewRowsInTheirPlace_Then_TheTargetHoldsTheNewRowsContentAlone()
        {
            // Arrange
            using var mounted = MountShowingBothRows();

            // Act
            s_items = new[] { "c", "d" };
            Render(mounted);

            // Assert
            Assert.That(s_target.DisplayedLabelTexts("|"), Is.EqualTo("c|d"));
        }

        // GREEN_ON_BASE(characterization): the base releases a row's Portal with the row.
        // Drop the CleanupElement call of FiberElementCleaner.TearDownListRow and "a" stays in the target.
        [Test]
        public void Given_ComponentRowsHoldingPortals_When_OneRowLeavesTheList_Then_TheTargetHoldsTheOtherRowsContentAlone()
        {
            // Arrange
            using var mounted = MountShowingBothRows();

            // Act
            s_items = new[] { "b" };
            Render(mounted);

            // Assert
            Assert.That(s_target.DisplayedLabelTexts("|"), Is.EqualTo("b"));
        }

        // GREEN_ON_BASE(characterization): the base takes the rows of the Portals under a deleted element out of their target.
        // Have DeletionCommit.RemovePortalRowsUnder return at once and both rows' content stays.
        [Test]
        public void Given_ComponentRowsHoldingPortals_When_TheListIsRemoved_Then_TheTargetGoesFromTheirContentToNothing()
        {
            // Arrange
            using var mounted = MountShowingBothRows();
            var shown = s_target.childCount;

            // Act
            s_items = null;
            Render(mounted);

            // Assert
            Assert.That(shown + " then " + s_target.childCount, Is.EqualTo("2 then 0"));
        }

        // GREEN_ON_BASE(refactor): the base lets the target go from its element cleaner rather than through the host.
        // UIToolkitHost.ReleaseTarget doing nothing reddens it.
        [Test]
        public void Given_ComponentRowsHoldingPortals_When_TheListIsRemoved_Then_TheTargetKeepsNoBridge()
        {
            // Arrange
            using var mounted = MountShowingBothRows();
            var bridges = mounted.Root.Reconciler.HostContext().Host.Panels.SamePanelPortalBridges;
            var held = bridges.Count;

            // Act
            s_items = null;
            Render(mounted);

            // Assert
            Assert.That(held + " then " + bridges.Count, Is.EqualTo("1 then 0"));
        }
    }
}
