using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what a <see cref="V.VirtualList{T}"/> range rendered again does to the rows it keeps, as React leaves
    /// a keyed child where it is: a row that stays in view is not taken off the panel by a scroll, and focus inside it
    /// stays there. The rows a range brings in, and the rows a reorder of the items moves, stand in item order, and a
    /// row a scroll brings in after ringed rows stands after their bands, directly ahead of its own.
    /// </summary>
    [TestFixture]
    internal sealed class VirtualListKeptRowTests
    {
        private const float ItemHeight = 10f;
        private const int RowsInView = 5;

        private HeadlessEditorPanelHost _host;
        private MountedTree _mounted;

        private static string[] s_items;
        private static string s_rowClasses;
        private static StateUpdater<int> s_render;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            FiberStrictMode.Enabled = false;
            s_items = Enumerable.Range(0, 20).Select(index => index.ToString()).ToArray();
            s_rowClasses = null;
            s_render = default;
        }

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            _host?.Dispose();
            _host = null;
        }

        [Component]
        private static VNode ListHost()
        {
            var (_, setRender) = Hooks.UseState(0);
            s_render = setRender;
            return V.VirtualList(
                items: s_items,
                keySelector: item => item,
                itemHeight: ItemHeight,
                renderer: item => V.Div(name: "row-" + item, className: s_rowClasses,
                    children: new VNode[] { V.TextField(name: "field-" + item) }),
                overscan: 0,
                key: "list");
        }

        private void Mount() => _mounted = V.Mount(_host.Root, V.Component(ListHost, key: "host"));

        private FiberVirtualListController Controller
            => _mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[_host.Root.Q<ScrollView>()];

        private VisualElement Rows => _host.Root.Q<ScrollView>().contentContainer.ElementAt(1);

        // EditMode runs no layout, so the range is the one a scroll to scrollY would give a viewport five rows tall. No
        // layout pass is forced either: one that measured a viewport would have the list render the range its own
        // scroller names (FiberVirtualListController.OnGeometryChanged).
        private void ScrollTo(float scrollY)
            => Controller.UpdateVisibleRange(scrollY: scrollY, viewportHeight: RowsInView * ItemHeight);

        // The viewport a layout pass would have measured, so that each render of the host renders the list's range
        // inside its pass.
        private void GiveTheListAViewport()
            => typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(Controller, RowsInView * ItemHeight);

        private void Render()
        {
            s_render.Invoke(previous => previous + 1);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        private string Layout()
            => string.Join(",", Rows.Children().Select(child => child.ClassListContains(RingOverlay.MarkerClass) ? "ring" : child.name));

        [Test]
        public void Given_AVirtualListRowThatStaysInView_When_AScrollMovesTheRangeByOneRow_Then_TheRowIsNotDetachedFromThePanel()
        {
            // Arrange
            Mount();
            ScrollTo(0f);
            var detaches = 0;
            _host.Root.Q<VisualElement>("row-3").RegisterCallback<DetachFromPanelEvent>(_ => detaches++);

            // Act
            ScrollTo(ItemHeight);

            // Assert
            Assert.That(detaches, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): focus is back in the kept row by the time the base's scroll returns.
        // The base takes the row off the panel and puts it back within that call. A range that took the kept row out
        // and did not put it back is the cut that reddens this.
        [Test]
        public void Given_FocusInsideAVirtualListRowThatStaysInView_When_AScrollMovesTheRangeByOneRow_Then_TheFocusStaysThere()
        {
            // Arrange
            Mount();
            ScrollTo(0f);
            var field = _host.Root.Q<TextField>("field-3");
            ((TextElement)field.textEdition).Focus();

            // Act
            ScrollTo(ItemHeight);

            // Assert
            Assert.That(_host.Panel.focusController.focusedElement, Is.SameAs(field));
        }

        // GREEN_ON_BASE(characterization): the base adds every row of the range back in item order. Appending the row
        // a scroll back brings in, rather than putting it at its slot, is the cut that reddens this.
        [Test]
        public void Given_AVirtualListScrolledDownByOneRow_When_AScrollBringsTheFirstRowBack_Then_TheRowsStandInItemOrder()
        {
            // Arrange
            Mount();
            ScrollTo(ItemHeight);

            // Act
            ScrollTo(0f);

            // Assert
            Assert.That(Layout(), Is.EqualTo("row-0,row-1,row-2,row-3,row-4"));
        }

        // GREEN_ON_BASE(characterization): the base adds every row of the range back in item order. Leaving every row
        // the range keeps where it stood, the moved one included, is the cut that reddens this.
        [Test]
        public void Given_AVirtualListRowThatTheItemsMoveBehindTheNextRow_When_TheHostRendersTheReorderedItems_Then_TheRowsStandInItemOrder()
        {
            // Arrange
            Mount();
            GiveTheListAViewport();
            Render();
            s_items = new[] { "1", "0" }.Concat(Enumerable.Range(2, 18).Select(index => index.ToString())).ToArray();

            // Act
            Render();

            // Assert
            Assert.That(Layout(), Is.EqualTo("row-1,row-0,row-2,row-3,row-4"));
        }

        // GREEN_ON_BASE(characterization): the base adds every row back at the container's end and each row's attach
        // puts its band directly after it. Putting the row a scroll brings in at the physical index its slot number
        // names, rather than the one ChildListWrites.ToPhysical gives, is the cut that reddens this.
        [Test]
        public void Given_RingedVirtualListRows_When_AScrollBringsANewRowInAfterThem_Then_EachRowStandsDirectlyBeforeItsBand()
        {
            // Arrange — ring-2 is realised from C#, so no stylesheet is attached.
            s_rowClasses = "ring-2";
            Mount();
            ScrollTo(0f);

            // Act
            ScrollTo(ItemHeight);

            // Assert
            Assert.That(Layout(), Is.EqualTo("row-1,ring,row-2,ring,row-3,ring,row-4,ring,row-5,ring"));
        }
    }
}
