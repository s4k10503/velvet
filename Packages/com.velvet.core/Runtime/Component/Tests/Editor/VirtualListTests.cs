using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Velvet;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the contract of <see cref="V.VirtualList{T}"/>, which renders a large fixed-height collection
    /// into a ScrollView while keeping only the visible range in the DOM.
    /// <list type="bullet">
    /// <item>Reconciling a VirtualList produces a single ScrollView host.</item>
    /// <item>The host's contentContainer holds exactly two children: a total-height spacer sized to
    /// itemHeight times the item count, and a visible-items container.</item>
    /// <item>Changing the item count rescales the spacer to the new itemHeight times count.</item>
    /// <item>Reconciling the VirtualList away removes the host and disposes its controller.</item>
    /// <item>The visible range is firstVisible..lastVisible derived from scroll offset, viewport height, and
    /// itemHeight, widened by overscan on both sides and clamped to the collection bounds.</item>
    /// <item>An empty collection renders no visible items and tolerates range updates without throwing.</item>
    /// <item>An item whose <c>keySelector</c> returns a key holding the reconciler's scope delimiter renders
    /// with the rest of the range.</item>
    /// <item>A row still inside the range after a range change keeps the state on its fiber, and a key
    /// the renderer set on that row's own node does not change that: the selector's key is the identity
    /// the range diff runs on.</item>
    /// <item>An item's <c>refCallback</c> has run by the time a range update returns, though the update is
    /// driven from a scroll rather than from a reconcile pass, and so have the layout effects of a component
    /// inside an item. A component item mounted by its host's pass commits its own subtree only, leaving a
    /// component that pass mounted ahead of the list to commit once its ref is attached.</item>
    /// <item>The DSL rejects a null items / keySelector / renderer with <see cref="ArgumentNullException"/>, and a
    /// non-positive itemHeight with <see cref="ArgumentOutOfRangeException"/>.</item>
    /// <item>The type-erased item list admits a null element, since the source element type may itself.</item>
    /// <item>A null key is no key, as it is for <see cref="V.List{T}(IReadOnlyList{T}, Func{T, string},
    /// Func{T, VNode})"/>: the row renders alongside the rest, a range change or an update that keeps it
    /// in range reuses it by its item index so its fiber survives, one that scrolls it out runs its
    /// cleanup, and one scrolled away and back returns as a remount rather than as the element that was
    /// disposed.</item>
    /// <item>Of two items sharing a key, both render, and the second keeps its state across a range change
    /// that keeps it in range, one that takes the first out of the range, and one that brings the first
    /// back, the first then rendering afresh; each one's cleanup runs when both leave the range, and the
    /// second comes back as a new element; and where
    /// the first renders nothing, the second takes the key with no warning.</item>
    /// <item>An update that reorders and shrinks the list leaves each keyed row still in range with its
    /// state, wherever its item moved.</item>
    /// <item>A throw from the item renderer, or from an element's constructor while its row is created or
    /// patched, reaches the caller, and the range update it ends releases the rows it had placed and,
    /// separately, the prior rows it had not — the one whose create or patch threw among them — empties
    /// the visible container and leaves the tracked range naming nothing.</item>
    /// <item>An update to no items releases the rows the list showed and empties the visible container,
    /// and a row that comes back after the list went empty — by an update or in place — renders
    /// afresh.</item>
    /// <item>One node the renderer returns for several items gives each of them a row of its own, which a
    /// range change keeps or releases as it would a row built for its item alone, and the node keeps the
    /// key the renderer gave it.</item>
    /// <item>A row that fails half-built — an element, a Provider or a Motion scrolling in, or one building
    /// its children through the general walk — leaves the child it built before the failure with no ref
    /// set up, and a component it mounted there not left mounted.</item>
    /// <item>An error boundary above the list that catches a row's render during a range update ends the
    /// rendering of rows there, and leaves none of the rows that update built mounted.</item>
    /// <item>A row that is itself an error boundary, mounting in its host's pass, catches its child's render
    /// there without stopping the rest of that pass, and an enter its failed render queued completes nowhere
    /// while one the host queued ahead of it still completes. Where its fallback cannot be created, a boundary
    /// between the host and the list catches that failure, again without stopping the rest of the pass. A row
    /// that is not one leaves the abort of a boundary above it that caught on its own pass, and nothing later
    /// in that pass renders.</item>
    /// <item>An enter with nothing to play in a row rendered outside a pass completes before the range update
    /// returns.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class VirtualListTests : ReconcilerTestFixture
    {
        #region Host structure

        [Test]
        public void Given_VirtualList_When_Reconciled_Then_HostIsScrollView()
        {
            // Arrange
            var tree = Tree(CreateItems(10), itemHeight: 30f);

            // Act
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(Root.ElementAt(0), Is.InstanceOf<ScrollView>());
        }

        [Test]
        public void Given_VirtualList_When_Reconciled_Then_ContentContainerHoldsSpacerAndVisibleContainer()
        {
            // Arrange
            var tree = Tree(CreateItems(50), itemHeight: 25f);

            // Act
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), tree);

            // Assert
            var scrollView = (ScrollView)Root.ElementAt(0);
            Assert.That(scrollView.contentContainer.childCount, Is.EqualTo(2),
                "contentContainer holds the total-height spacer and the visible-items container");
        }

        [Test]
        public void Given_VirtualList_When_Reconciled_Then_SpacerHeightIsItemHeightTimesCount()
        {
            // Arrange
            const float itemHeight = 40f;
            const int itemCount = 100;
            var tree = Tree(CreateItems(itemCount), itemHeight);

            // Act
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), tree);

            // Assert
            var spacer = ((ScrollView)Root.ElementAt(0)).contentContainer.ElementAt(0);
            Assert.That(spacer.style.height.value.value, Is.EqualTo(itemHeight * itemCount).Within(0.1f));
        }

        [Test]
        public void Given_MountedVirtualList_When_ItemCountChanges_Then_SpacerHeightRescales()
        {
            // Arrange
            var tree1 = Tree(CreateItems(10), itemHeight: 30f);
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), tree1);
            var spacer = ((ScrollView)Root.ElementAt(0)).contentContainer.ElementAt(0);
            Assume.That(spacer.style.height.value.value, Is.EqualTo(300f).Within(0.1f),
                "Precondition: the spacer initially reflects 10 items");

            // Act
            var tree2 = Tree(CreateItems(20), itemHeight: 30f);
            Reconciler.Reconcile(Root, tree1, tree2);

            // Assert
            Assert.That(spacer.style.height.value.value, Is.EqualTo(600f).Within(0.1f));
        }

        [Test]
        public void Given_MountedVirtualList_When_ReconciledAway_Then_HostIsRemoved()
        {
            // Arrange
            var tree = Tree(CreateItems(10), itemHeight: 30f);
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), tree);
            Assume.That(Root.childCount, Is.EqualTo(1), "Precondition: the host mounted");

            // Act
            Reconciler.Reconcile(Root, tree, Array.Empty<VNode>());

            // Assert
            Assert.That(Root.childCount, Is.EqualTo(0));
        }

        #endregion

        #region Visible range

        [Test]
        public void Given_ViewportAtTop_When_RangeUpdated_Then_RendersVisibleWindowPlusOverscan()
        {
            // Arrange — viewport 200 / itemHeight 50 spans items 0..3, item 4 starting at its bottom edge; overscan 2
            // extends the tail to item 5.
            var node = V.VirtualList(
                items: CreateItems(100),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.Label(text: item.Name, key: item.Id),
                overscan: 2);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            Assert.That(visibleContainer.childCount, Is.EqualTo(6),
                "Items 0..3 are visible and overscan 2 adds items 4..5, for 6 rendered items");
        }

        [Test]
        public void Given_ScrolledDown_When_RangeUpdated_Then_StillRendersANonEmptyWindow()
        {
            // Arrange
            var node = V.VirtualList(
                items: CreateItems(100),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.Label(text: item.Name, key: item.Id),
                overscan: 2);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            Assume.That(visibleContainer.childCount, Is.GreaterThan(0), "Precondition: the top window rendered items");

            // Act
            controller.UpdateVisibleRange(scrollY: 500f, viewportHeight: 200f);

            // Assert
            Assert.That(visibleContainer.childCount, Is.GreaterThan(0),
                "A scrolled-down window still renders the items now in view");
        }

        // GREEN_ON_BASE(characterization): an item's ref attaches, which the base does at the moment it
        // creates the item. Moving ref setups to the end of a reconcile pass has to keep it, and this
        // range update is driven straight from a scroll, where there is no such pass to end.
        [Test]
        public void Given_AnItemCarryingARef_When_TheRangeIsRendered_Then_TheRefHoldsTheRenderedItem()
        {
            // Arrange
            VisualElement captured = null;
            var node = V.VirtualList(
                items: CreateItems(100),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.Label(text: item.Name, key: item.Id,
                    refCallback: element => { captured = element; return null; }),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 50f);

            // Assert — the last item the window rendered is the one the shared capture holds.
            Assert.That(captured, Is.SameAs(visibleContainer.ElementAt(visibleContainer.childCount - 1)));
        }

        private static int s_itemLayoutEffectRuns;

        private static StateUpdater<int> s_setRefHostTick;
        private static readonly Ref<Label> s_beforeListRef = new();
        private static string s_beforeListReading;

        [Component]
        private static VNode RefReadingLayoutRender()
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_beforeListReading = s_beforeListRef.Current != null ? "ref attached" : "ref null";
                return (Action)null;
            }, Array.Empty<object>());
            return V.Label(text: "before", refCallback: s_beforeListRef.SetElement);
        }

        [Component]
        private static VNode ComponentAheadOfListHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setRefHostTick = setTick;
            return V.Fragment(children: new VNode[]
            {
                tick > 0 ? V.Component(RefReadingLayoutRender, key: "before") : null,
                V.VirtualList(
                    items: tick > 0 ? new[] { "a" } : Array.Empty<string>(),
                    keySelector: item => item,
                    itemHeight: 50f,
                    renderer: item => V.Component(LayoutEffectItemRender, key: item),
                    overscan: 0,
                    key: "list"),
            });
        }

        [Test]
        public void Given_AHostWhosePassMountsAComponentAheadOfAVirtualListItem_When_TheItemCommitsItsOwnSubtree_Then_TheComponentsLayoutEffectWaitsForItsRef()
        {
            // Arrange — the viewport height a geometry pass would have left, so the host's re-render renders a
            // range; the item mounts through a mount of its own, whose commit is scoped to that item, before the
            // host's pass attaches the refs it queued.
            s_itemLayoutEffectRuns = 0;
            s_beforeListReading = "never ran";
            s_beforeListRef.Set(null);
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(ComponentAheadOfListHostRender, key: "host"));
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()], 50f);
            s_setRefHostTick.Invoke(1);

            // Act
            mounted.FlushStateForTest();

            // Assert — the item's run count is read beside the reading, because a host that rendered no item
            // commits nothing scoped and reaches the same reading with nothing about the scope measured.
            Assert.That($"{s_itemLayoutEffectRuns} | {s_beforeListReading}", Is.EqualTo("1 | ref attached"));
        }


        [Component]
        private static VNode LayoutEffectItemRender()
        {
            Hooks.UseLayoutEffect(() => { s_itemLayoutEffectRuns++; return (Action)null; }, Array.Empty<object>());
            return V.Label(text: "row");
        }

        [Test]
        public void Given_AnItemHoldingAComponentWithALayoutEffect_When_ARangeIsRenderedOutsideAPass_Then_TheLayoutEffectHasRunWhenTheUpdateReturns()
        {
            // Arrange — a headless mount measures no viewport, so the list renders no item until the range
            // update below.
            s_itemLayoutEffectRuns = 0;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.VirtualList(
                items: new[] { "a" },
                keySelector: item => item,
                itemHeight: 50f,
                renderer: item => V.Div(key: item, children: new VNode[] { V.Component(LayoutEffectItemRender, key: "row") }),
                overscan: 0));
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()];

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 50f);

            // Assert
            Assert.That(s_itemLayoutEffectRuns, Is.EqualTo(1));
        }

        [Test]
        public void Given_AKeySelectorReturningTheDelimiter_When_TheRangeIsRendered_Then_EveryItemRenders()
        {
            // Arrange — item 1's key holds the character VNode.Key refuses.
            var node = V.VirtualList(
                items: CreateItems(3),
                keySelector: item => item.Id == "item-1" ? "a\0b" : item.Id,
                itemHeight: 50f,
                renderer: item => V.Label(text: item.Name),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            Assert.That(
                string.Join(",", visibleContainer.Children().Cast<Label>().Select(label => label.text)),
                Is.EqualTo("Item 0,Item 1,Item 2"));
        }

        [Test]
        public void Given_EmptyCollection_When_RangeUpdated_Then_DoesNotThrow()
        {
            // Arrange
            var node = V.VirtualList(
                items: CreateItems(0),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.Label(text: item.Name, key: item.Id));
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);

            // Act + Assert
            Assert.DoesNotThrow(() => controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f));
        }

        [Test]
        public void Given_ClipPathItems_When_OverlappingRangeRepatchesThem_Then_ItemsAreNotDoubleWrapped()
        {
            // Arrange: item roots carrying a clip-path utility, so CreateElement returns the clip
            // WRAPPER and the controller stores it. The reuse path must patch the resolved INNER
            // and re-store the slot's current top-level element — patching the wrapper itself used
            // to double-wrap it and leak one extra ClipPathBinding per reused item.
            var node = V.VirtualList(
                items: CreateItems(100),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.Div(className: "clip-path-[polygon(50%_0%,100%_100%,0%_100%)]"),
                overscan: 2);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            Assume.That(visibleContainer.childCount, Is.GreaterThan(0), "Precondition: the top window rendered items");

            // Act: an overlapping window re-renders, routing the shared keys through the patch path.
            controller.UpdateVisibleRange(scrollY: 150f, viewportHeight: 200f);

            // Assert: exactly one clip binding per rendered item — no double-wrap residue.
            Assert.That(Reconciler.HostContext().Host.Paint.ClipPathBindings.Count, Is.EqualTo(visibleContainer.childCount));
        }

        // GREEN_ON_BASE(refactor): the update runs as an entry here, and the base replaces the row in the range that follows it.
        [Test]
        public void Given_MountedVirtualListItem_When_SameKeyRendersADifferentNodeType_Then_TheNewTypeIsCreatedInstead()
        {
            // Arrange: item 0 first renders as a Label under key "item-0".
            var node1 = V.VirtualList(
                items: CreateItems(10),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.Label(text: item.Name, key: item.Id),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node1, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            Assume.That(visibleContainer.ElementAt(0), Is.InstanceOf<Label>(), "Precondition: item 0 first renders as a Label");

            // Act: the same key now renders as a Div — a same-key type flip, applied via Update (not a fresh mount).
            // The range is supplied again afterwards, as the other tests do.
            var node2 = V.VirtualList(
                items: CreateItems(10),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.Div(key: item.Id),
                overscan: 0);
            FiberExecutionContextTestAccess.RunAsEntryForTest(() => controller.Update(node2));
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert: item 0 is a fresh VisualElement, not the old Label patched in place.
            Assert.That(visibleContainer.ElementAt(0), Is.Not.InstanceOf<Label>());
        }

        #endregion

        #region Row identity across a range change

        private static StateUpdater<string> s_keptRowMark;

        // The mark a row shows is that row's own hook state, which is what separates a row whose fiber
        // survived a range change from one rebuilt in its place: a rebuild runs UseState again and shows
        // the initial value, whichever element instance the pool hands the replacement.
        [Component]
        private static VNode MarkedRowRender(string id)
        {
            var (mark, setMark) = Hooks.UseState("a");
            if (id == "item-2")
            {
                s_keptRowMark = setMark;
            }
            return V.Label(name: "row-" + id, text: mark);
        }

        [Component]
        private static VNode RendererKeyedRowsHostRender()
            => V.VirtualList(
                items: CreateItems(10),
                keySelector: item => "sel-" + item.Id,
                itemHeight: 50f,
                renderer: item => V.Component(MarkedRowRender, item.Id, key: "ren-" + item.Id),
                overscan: 0);

        [Component]
        private static VNode UnkeyedRowsHostRender()
            => V.VirtualList(
                items: CreateItems(10),
                keySelector: item => "sel-" + item.Id,
                itemHeight: 50f,
                renderer: item => V.Component(MarkedRowRender, item.Id),
                overscan: 0);

        [Test]
        public void Given_ARendererKeyingItsOwnNode_When_ARangeChangeKeepsTheRowInRange_Then_TheRowKeepsItsState()
        {
            // Arrange — the renderer's key and the selector's are different strings, which is the whole
            // arrangement. Items 0..4 render, and item-2 is inside the window the Act moves to as well.
            s_keptRowMark = default;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(RendererKeyedRowsHostRender, key: "host"));
            var scrollView = root.Q<ScrollView>();
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView];
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var markSetterCaptured = !s_keptRowMark.Equals(default(StateUpdater<string>));
            s_keptRowMark.Invoke("b");
            mounted.FlushStateForTest();

            // Act — the window becomes items 1..5.
            controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 200f);

            // Assert — the name of the row now at the head of the window and the capture of the setter
            // travel with the mark, and they answer opposite failures. A range update that returned before
            // rendering leaves the mark reading as it was written, which would pass; a first window that
            // never rendered item-2 leaves the setter default, whose Invoke is a silent no-op, which would
            // fail in the words a lost row reuse fails in.
            Assert.That(
                scrollView.Q<Label>("row-item-2")?.text
                    + " under " + visibleContainer.Q<Label>()?.name
                    + " via a " + (markSetterCaptured ? "captured" : "default") + " setter",
                Is.EqualTo("b under row-item-1 via a captured setter"));
        }

        // GREEN_ON_BASE(characterization): the base reuses a row whose node the renderer left unkeyed.
        // The selector's key is the only one there is to index such a row under, so this is what says
        // the mark-writing arrangement answers on the base at all — and that the sibling case's red
        // there is the renderer's key rather than a mount that marked nothing.
        [Test]
        public void Given_ARendererLeavingTheKeyAlone_When_ARangeChangeKeepsTheRowInRange_Then_TheRowKeepsItsState()
        {
            // Arrange — the case above, with the renderer's key taken off.
            s_keptRowMark = default;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(UnkeyedRowsHostRender, key: "host"));
            var scrollView = root.Q<ScrollView>();
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView];
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var markSetterCaptured = !s_keptRowMark.Equals(default(StateUpdater<string>));
            s_keptRowMark.Invoke("b");
            mounted.FlushStateForTest();

            // Act — the window becomes items 1..5.
            controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 200f);

            // Assert — the head-of-window name and the setter's capture travel with the mark for the
            // reason the case above gives.
            Assert.That(
                scrollView.Q<Label>("row-item-2")?.text
                    + " under " + visibleContainer.Q<Label>()?.name
                    + " via a " + (markSetterCaptured ? "captured" : "default") + " setter",
                Is.EqualTo("b under row-item-1 via a captured setter"));
        }

        #endregion

        #region A key the selector left null

        [Component]
        private static VNode NullKeyedRowsHostRender() => NullKeyedRowsList();

        private static VirtualListNode NullKeyedRowsList()
            => V.VirtualList(
                items: CreateItems(10),
                keySelector: item => item.Id == "item-2" ? null : "sel-" + item.Id,
                itemHeight: 50f,
                renderer: item => V.Component(MarkedRowRender, item.Id, key: "ren-" + item.Id),
                overscan: 0);

        [Test]
        public void Given_AKeySelectorReturningNullForOneItem_When_TheRangeIsRendered_Then_ThatRowRendersWithTheRest()
        {
            // Arrange
            var node = V.VirtualList(
                items: CreateItems(10),
                keySelector: item => item.Id == "item-3" ? null : item.Id,
                itemHeight: 50f,
                renderer: item => V.Label(text: item.Name),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);

            // Assert — the texts in window order rather than a count, so a dropped row names itself.
            Assert.That(
                string.Join(",", visibleContainer.Children().Cast<Label>().Select(label => label.text)),
                Is.EqualTo("Item 0,Item 1,Item 2,Item 3,Item 4"));
        }

        [Test]
        public void Given_AKeySelectorReturningNullForOneItem_When_ARangeChangeKeepsThatRowInRange_Then_TheRowKeepsItsState()
        {
            // Arrange — the row-identity cases above, with item-2's selector key taken to null; it is
            // their mark-writing component that answers, for the reason stated above it. Two things
            // diverge from them. Where they pin which of two keys wins, this pins that a row with no key
            // is reused at all, and by which position: an index one row out finds no row, item-2 being
            // the only unkeyed one, and remounts it with its mark unwritten. And where the renderer-keying
            // one of the two arranges a renderer's key against a selector's string, this arranges it
            // against the selector's null — which has to be what the next range reads the row back by,
            // since a row read back by the renderer's string is found by no item index.
            s_keptRowMark = default;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(NullKeyedRowsHostRender, key: "host"));
            var scrollView = root.Q<ScrollView>();
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView];
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var markSetterCaptured = !s_keptRowMark.Equals(default(StateUpdater<string>));
            s_keptRowMark.Invoke("b");
            mounted.FlushStateForTest();

            // Act — the window becomes items 1..5.
            controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 200f);

            // Assert — the three terms for the reason the cases above give.
            Assert.That(
                scrollView.Q<Label>("row-item-2")?.text
                    + " under " + visibleContainer.Q<Label>()?.name
                    + " via a " + (markSetterCaptured ? "captured" : "default") + " setter",
                Is.EqualTo("b under row-item-1 via a captured setter"));
        }

        // GREEN_ON_BASE(characterization): the base keeps an unkeyed row through an update of the list too. Reading
        // _firstRenderedIndex for _bufferFirstItemIndex in FiberVirtualListController.IndexOldRenderedItems reddens it.
        [Test]
        public void Given_AKeySelectorReturningNullForOneItem_When_TheListIsUpdatedOverTheSameWindow_Then_TheRowKeepsItsState()
        {
            // Arrange — the scrolling case above, with the range left where it is. What differs is the
            // pass that follows Update: Update drops the tracked range to force a render while the render
            // buffers still hold every row, so this pass is where an unkeyed row's item index is read from
            // somewhere other than the tracked range.
            s_keptRowMark = default;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(NullKeyedRowsHostRender, key: "host"));
            var scrollView = root.Q<ScrollView>();
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView];
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var markSetterCaptured = !s_keptRowMark.Equals(default(StateUpdater<string>));
            s_keptRowMark.Invoke("b");
            mounted.FlushStateForTest();

            // Act
            FiberExecutionContextTestAccess.RunAsEntryForTest(() => controller.Update(NullKeyedRowsList()));
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert — the setter's capture rides along for the reason the scrolling case gives.
            Assert.That(
                scrollView.Q<Label>("row-item-2")?.text
                    + " via a " + (markSetterCaptured ? "captured" : "default") + " setter",
                Is.EqualTo("b via a captured setter"));
        }

        [Test]
        public void Given_EveryRowUnkeyed_When_ARangeChangeScrollsThemAllOutOfRange_Then_EachOnesCleanupRuns()
        {
            // Arrange
            var cleaned = new List<string>();
            var node = V.VirtualList(
                items: CreateItems(20),
                keySelector: item => (string)null,
                itemHeight: 50f,
                renderer: CleanupRecordingRenderer(cleaned, RecordedLabel),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);

            // Act — the window becomes items 10..14, sharing no item index with items 0..4.
            controller.UpdateVisibleRange(scrollY: 500f, viewportHeight: 250f);

            // Assert
            Assert.That(string.Join(",", cleaned.OrderBy(id => id, StringComparer.Ordinal)),
                Is.EqualTo("item-0,item-1,item-2,item-3,item-4"));
        }

        [Test]
        public void Given_AnUnkeyedRowScrolledAwayAndBack_When_ItReturns_Then_WhatWasTypedIntoItIsGone()
        {
            // Arrange — items 0..4, then 10..14, then 0..4 again. The sweep that takes item-2 out of range
            // disposes its row, so the one that comes back is a remount and starts from what its node
            // declares. The field is uncontrolled so that nothing but the element itself carries what was
            // typed: a disposed field put back on screen shows it, and a freshly created one — or one the
            // pool resets on its way back — does not.
            var node = V.VirtualList(
                items: CreateItems(20),
                keySelector: item => (string)null,
                itemHeight: 50f,
                renderer: item => V.TextField(name: "field-" + item.Id),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var typedInto = scrollView.Q<TextField>("field-item-2");
            typedInto.value = "typed";
            var typed = typedInto.value;
            controller.UpdateVisibleRange(scrollY: 500f, viewportHeight: 200f);

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert — what the first field took rides along: text that never landed in it would leave the
            // returning field empty whether or not it is the same one. A field that did not return at all
            // reads as absent rather than as empty.
            Assert.That(
                "[" + typed + "] typed, ["
                    + (scrollView.Q<TextField>("field-item-2")?.value ?? "no field") + "] shown on return",
                Is.EqualTo("[typed] typed, [] shown on return"));
        }

        // GREEN_ON_BASE(characterization): an empty item still leaves its sibling visible with the wider viewport.
        [Test]
        public void Given_TwoItemsSharingAKeyWhoseFirstRendersNothing_When_TheRangeIsRendered_Then_TheSecondRenders()
        {
            // Arrange — item-2 takes item-1's key, and item-1's renderer returns null.
            var node = V.VirtualList(
                items: CreateItems(5),
                keySelector: item => item.Id == "item-2" ? "item-1" : item.Id,
                itemHeight: 50f,
                renderer: item => item.Id == "item-1" ? null : V.Label(text: item.Name),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);

            // Assert
            Assert.That(
                string.Join(",", visibleContainer.Children().Cast<Label>().Select(label => label.text)),
                Is.EqualTo("Item 0,Item 2,Item 3,Item 4"));
        }

        // GREEN_ON_BASE(characterization): the base gives a key back when its item renders nothing too.
        // Drop `_reusedKeys.Remove(key)` from the controller and the second item reports its key as a
        // duplicate, which is what reddens this.
        [Test]
        public void Given_TwoItemsSharingAKeyWhoseFirstRendersNothing_When_TheRangeIsRendered_Then_NoDuplicateIsReported()
        {
            // Arrange — the case above.
            var node = V.VirtualList(
                items: CreateItems(5),
                keySelector: item => item.Id == "item-2" ? "item-1" : item.Id,
                itemHeight: 50f,
                renderer: item => item.Id == "item-1" ? null : V.Label(text: item.Name),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();
        }

        // GREEN_ON_BASE(characterization): the viewport adjustment must preserve the base's duplicate-key rendering.
        [Test]
        public void Given_TwoItemsSharingAKey_When_TheRangeIsRendered_Then_BothRender()
        {
            // Arrange — item-2 takes item-1's key, and both render something.
            var node = V.VirtualList(
                items: CreateItems(5),
                keySelector: item => item.Id == "item-2" ? "item-1" : item.Id,
                itemHeight: 50f,
                renderer: item => V.Label(text: item.Name),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning,
                new System.Text.RegularExpressions.Regex("Duplicate key detected: \"item-1\""));

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);

            // Assert
            Assert.That(
                string.Join(",", visibleContainer.Children().Cast<Label>().Select(label => label.text)),
                Is.EqualTo("Item 0,Item 1,Item 2,Item 3,Item 4"));
        }

        [Component]
        private static VNode SharedKeyRowsHostRender()
            => V.VirtualList(
                items: CreateItems(10),
                keySelector: item => item.Id == "item-2" ? "sel-item-1" : "sel-" + item.Id,
                itemHeight: 50f,
                renderer: item => V.Component(MarkedRowRender, item.Id),
                overscan: 0);

        [Test]
        public void Given_TwoItemsSharingAKey_When_ARangeChangeKeepsTheRepeatedOneInRange_Then_ItKeepsItsState()
        {
            // Arrange — the null-key case's arrangement, with item-2's key repeating item-1's rather than null.
            // Items 0..4 render, and item-2 is inside the window the Act moves to as well.
            s_keptRowMark = default;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(SharedKeyRowsHostRender, key: "host"));
            var scrollView = root.Q<ScrollView>();
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView];
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var markSetterCaptured = !s_keptRowMark.Equals(default(StateUpdater<string>));
            s_keptRowMark.Invoke("b");
            mounted.FlushStateForTest();

            // Act — the window becomes items 1..5.
            controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 200f);

            // Assert — the three terms for the reason the row-identity cases give.
            Assert.That(
                scrollView.Q<Label>("row-item-2")?.text
                    + " under " + visibleContainer.Q<Label>()?.name
                    + " via a " + (markSetterCaptured ? "captured" : "default") + " setter",
                Is.EqualTo("b under row-item-1 via a captured setter"));
        }

        private static readonly Dictionary<string, StateUpdater<string>> s_marksById = new();

        // MarkedRowRender for every row, with each row's setter kept by its id.
        [Component]
        private static VNode MarkedByIdRender(string id)
        {
            var (mark, setMark) = Hooks.UseState("a");
            s_marksById[id] = setMark;
            return V.Label(name: "row-" + id, text: mark);
        }

        [Component]
        private static VNode SharedKeyMarkedByIdHostRender()
            => V.VirtualList(
                items: CreateItems(10),
                keySelector: item => item.Id == "item-2" ? "sel-item-1" : "sel-" + item.Id,
                itemHeight: 50f,
                renderer: item => V.Component(MarkedByIdRender, item.Id),
                overscan: 0);

        // Mounts the list over items 0..4 and marks item-1 "x" and item-2 "b", so a row one of them takes from
        // the other shows the other's mark. Returns whether both setters were captured.
        private static bool MountAndMarkBothHolders(
            VisualElement root, out MountedTree mounted, out ScrollView scrollView,
            out FiberVirtualListController controller)
        {
            s_marksById.Clear();
            mounted = V.Mount(root, V.Component(SharedKeyMarkedByIdHostRender, key: "host"));
            scrollView = root.Q<ScrollView>();
            controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView];
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var captured = s_marksById.TryGetValue("item-1", out var first)
                & s_marksById.TryGetValue("item-2", out var second);
            if (captured)
            {
                first.Invoke("x");
                second.Invoke("b");
                mounted.FlushStateForTest();
            }
            return captured;
        }

        [Test]
        public void Given_TwoItemsSharingAKey_When_ARangeChangeTakesTheFirstOut_Then_TheSecondKeepsItsOwnState()
        {
            // Arrange
            var root = new VisualElement();
            var captured = MountAndMarkBothHolders(root, out var mounted, out var scrollView, out var controller);
            using var _ = mounted;

            // Act — the window becomes items 2..6, leaving item-1 out.
            controller.UpdateVisibleRange(scrollY: 100f, viewportHeight: 200f);

            // Assert
            Assert.That(
                scrollView.Q<Label>("row-item-2")?.text + " via " + (captured ? "captured" : "missing") + " setters",
                Is.EqualTo("b via captured setters"));
        }

        [Test]
        public void Given_TwoItemsSharingAKey_When_ARangeChangeBringsTheFirstBack_Then_EachShowsItsOwnState()
        {
            // Arrange — the case above, with item-1 already out of the range.
            var root = new VisualElement();
            var captured = MountAndMarkBothHolders(root, out var mounted, out var scrollView, out var controller);
            using var _ = mounted;
            controller.UpdateVisibleRange(scrollY: 100f, viewportHeight: 200f);

            // Act — the window becomes items 0..4 again.
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert — item-1 left the range, so it mounts afresh at "a"; item-2 kept its row throughout.
            Assert.That(
                scrollView.Q<Label>("row-item-1")?.text + "," + scrollView.Q<Label>("row-item-2")?.text
                    + " via " + (captured ? "captured" : "missing") + " setters",
                Is.EqualTo("a,b via captured setters"));
        }

        [Test]
        public void Given_TwoItemsSharingAKey_When_BothAreScrolledAwayAndBack_Then_TheSecondReturnsAsANewElement()
        {
            // Arrange — items 0..4, then 10..14, then 0..4 again, with item-2 taking item-1's key. The sweep
            // that takes both out of range disposes their rows. A plain element is never pooled, so the
            // returning row is the disposed one exactly when it is the same instance.
            var node = V.VirtualList(
                items: CreateItems(20),
                keySelector: item => item.Id == "item-2" ? "item-1" : item.Id,
                itemHeight: 50f,
                renderer: item => V.Div(name: "row-" + item.Id),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var first = scrollView.Q<VisualElement>("row-item-2");
            controller.UpdateVisibleRange(scrollY: 500f, viewportHeight: 200f);

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            var returned = scrollView.Q<VisualElement>("row-item-2");
            Assert.That(
                (first != null, returned != null, ReferenceEquals(returned, first)),
                Is.EqualTo((true, true, false)));
        }

        [Test]
        public void Given_TwoItemsSharingAKey_When_ARangeChangeScrollsBothOut_Then_EachOnesCleanupRuns()
        {
            // Arrange
            var cleaned = new List<string>();
            var node = V.VirtualList(
                items: CreateItems(20),
                keySelector: item => item.Id == "item-2" ? "item-1" : item.Id,
                itemHeight: 50f,
                renderer: CleanupRecordingRenderer(cleaned, RecordedLabel),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);

            // Act — the window becomes items 10..14, sharing no item with items 0..4.
            controller.UpdateVisibleRange(scrollY: 500f, viewportHeight: 250f);

            // Assert
            Assert.That(string.Join(",", cleaned.OrderBy(id => id, StringComparer.Ordinal)),
                Is.EqualTo("item-0,item-1,item-2,item-3,item-4"));
        }

        private static VirtualListNode MarkedByIdList(IReadOnlyList<TestItem> items)
            => V.VirtualList(
                items: items,
                keySelector: item => "sel-" + item.Id,
                itemHeight: 50f,
                renderer: item => V.Component(MarkedByIdRender, item.Id),
                overscan: 0);

        [Component]
        private static VNode FourMarkedRowsHostRender() => MarkedByIdList(CreateItems(4));

        // GREEN_ON_BASE(characterization): the base follows a key to whatever index its item moved to, in the range that
        // follows the update rather than in the update. Two perturbations of `StillReturnsKey` redden it: `<=` for `<` reads item-3's old index past the list
        // the update shrank, and dropping its key comparison leaves item-2's row with item-0, which the
        // update moved onto item-2's old index.
        [Test]
        public void Given_KeyedRowsInRange_When_AnUpdateReordersAndShrinksTheList_Then_EachMovedRowKeepsItsState()
        {
            // Arrange — items 0..3 render; item-2 is marked "b" and item-3 "d".
            s_marksById.Clear();
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(FourMarkedRowsHostRender, key: "host"));
            var scrollView = root.Q<ScrollView>();
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView];
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var captured = s_marksById.TryGetValue("item-2", out var second)
                & s_marksById.TryGetValue("item-3", out var third);
            if (captured)
            {
                second.Invoke("b");
                third.Invoke("d");
                mounted.FlushStateForTest();
            }
            var items = CreateItems(4);

            // Act — the list becomes item-3, item-2, item-0.
            FiberExecutionContextTestAccess.RunAsEntryForTest(
                () => controller.Update(MarkedByIdList(new[] { items[3], items[2], items[0] })));
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            Assert.That(
                scrollView.Q<Label>("row-item-3")?.text + "," + scrollView.Q<Label>("row-item-2")?.text
                    + " via " + (captured ? "captured" : "missing") + " setters",
                Is.EqualTo("d,b via captured setters"));
        }

        // The refCallback delegate is held per item across renders rather than rebuilt inside the
        // renderer. A patch handed a fresh delegate runs the cleanup the previous one returned, which would
        // put a row on the list with nothing having released it — and a failed pass never reaches the drain
        // that would install the replacement, so the release that followed would then record nothing and
        // the two errors would cancel.
        private static Func<TestItem, VNode> CleanupRecordingRenderer(
            List<string> cleaned, Func<TestItem, Func<VisualElement, Action>, VNode> row)
        {
            var attaches = new Dictionary<string, Func<VisualElement, Action>>();
            return item =>
            {
                if (!attaches.TryGetValue(item.Id, out var attach))
                {
                    var id = item.Id;
                    attach = _ => () => cleaned.Add(id);
                    attaches[id] = attach;
                }

                return row(item, attach);
            };
        }

        private static VNode RecordedLabel(TestItem item, Func<VisualElement, Action> attach)
            => V.Label(text: item.Name, refCallback: attach);

        #endregion

        #region A range update that throws

        private static VirtualListNode ThrowingRendererList(Func<TestItem, bool> poisoned, List<string> cleaned)
            => V.VirtualList(
                items: CreateItems(20),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: CleanupRecordingRenderer(cleaned, (item, attach) => poisoned(item)
                    ? throw new InvalidOperationException("item renderer refused " + item.Id)
                    : RecordedLabel(item, attach)),
                overscan: 0);

        // Div rows, so what a poisoned item returns can be an element that refuses construction or a Div
        // handed a child that does. refusingRow is given the item's own delegate so that a patch can find
        // it unchanged, for the reason CleanupRecordingRenderer gives.
        private static VirtualListNode RowRefusingList(
            Func<TestItem, string> keySelector,
            Func<TestItem, bool> poisoned,
            List<string> cleaned,
            Func<Func<VisualElement, Action>, VNode> refusingRow)
            => V.VirtualList(
                items: CreateItems(20),
                keySelector: keySelector,
                itemHeight: 50f,
                renderer: CleanupRecordingRenderer(cleaned, (item, attach) => poisoned(item)
                    ? refusingRow(attach)
                    : V.Div(refCallback: attach)),
                overscan: 0);

        private sealed class ConstructionRefusingElement : VisualElement
        {
            public ConstructionRefusingElement()
            {
                throw new InvalidOperationException("constructor refused");
            }
        }

        // GREEN_ON_BASE(characterization): renderer exceptions still reach the caller with the wider viewport.
        [Test]
        public void Given_ARendererThrowingOnOneItem_When_ARangeChangeReachesIt_Then_TheThrowReachesTheCaller()
        {
            // Arrange
            var poisoned = false;
            var node = ThrowingRendererList(item => poisoned && item.Id == "item-5", new List<string>());
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);
            poisoned = true;

            // Act + Assert — the window becomes items 1..5, whose last item the renderer refuses.
            Assert.Throws<InvalidOperationException>(
                () => controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 250f));
        }

        [Test]
        public void Given_ARendererThrowingOnTheRowScrollingIn_When_ThatRangeUpdateFails_Then_TheRowsThePassHadPlacedAreReleased()
        {
            // Arrange — the window grows from items 0..4 to items 0..5, so the failed pass has taken every
            // prior row into a slot of its own and left none behind: what it holds when the renderer
            // refuses item-5 is the five it placed, and nothing else. A window that changes size is also
            // the arm of the buffer allocation that does not alias, which the case below takes the other of.
            var poisoned = false;
            var cleaned = new List<string>();
            var node = ThrowingRendererList(item => poisoned && item.Id == "item-5", cleaned);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);
            poisoned = true;

            // Act — the throw is the characterization case's to pin; here it is only how the pass ends.
            try
            {
                controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 300f);
            }
            catch (InvalidOperationException)
            {
            }

            // Assert
            Assert.That(string.Join(",", cleaned.OrderBy(id => id, StringComparer.Ordinal)),
                Is.EqualTo("item-0,item-1,item-2,item-3,item-4"));
        }

        [Test]
        public void Given_ARendererThrowingOnTheFirstRowOfTheNewRange_When_ThatRangeUpdateFails_Then_TheRowsThePassNeverReachedAreReleased()
        {
            // Arrange — the renderer refuses the first item of the new window, so the pass fills no slot at
            // all and everything it holds is the five prior rows it had not got to. That splits this from
            // the case above, whose five are the placed ones: between them the two halves of the unwind
            // are asked for separately rather than in a sum either half alone could satisfy.
            var poisoned = false;
            var cleaned = new List<string>();
            var node = ThrowingRendererList(item => poisoned && item.Id == "item-1", cleaned);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);
            poisoned = true;

            // Act — the window becomes items 1..5, whose first item the renderer refuses.
            try
            {
                controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 250f);
            }
            catch (InvalidOperationException)
            {
            }

            // Assert
            Assert.That(string.Join(",", cleaned.OrderBy(id => id, StringComparer.Ordinal)),
                Is.EqualTo("item-0,item-1,item-2,item-3,item-4"));
        }

        [Test]
        public void Given_ARowWhoseReplacementRefusesConstruction_When_ThatRangeUpdateFails_Then_ThePriorRowIsReleased()
        {
            // Arrange — item-2's row turns from a Div into an element whose constructor throws, a type
            // flip, so the pass has looked up item-2's prior row and is creating its replacement when the
            // throw comes. The window becomes items 1..5, whose second row that is.
            var poisoned = false;
            var cleaned = new List<string>();
            var node = RowRefusingList(item => item.Id, item => poisoned && item.Id == "item-2", cleaned,
                _ => V.Custom<ConstructionRefusingElement>());
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            poisoned = true;
            var thrown = "nothing";

            // Act
            try
            {
                controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 200f);
            }
            catch (Exception exception)
            {
                thrown = exception.GetBaseException().Message;
            }

            // Assert — what reached the caller rides along: a replacement that constructs completes the
            // flip, and a completed flip releases the prior row by itself.
            Assert.That(
                "[" + thrown + "] thrown, item-2 released " + cleaned.Count(id => id == "item-2") + " time(s)",
                Is.EqualTo("[constructor refused] thrown, item-2 released 1 time(s)"));
        }

        [Test]
        public void Given_AReusedRowWhosePatchThrows_When_ThatRangeUpdateFails_Then_ThatRowIsReleased()
        {
            // Arrange — the case above, with item-2 kept a Div, so the pass reuses its prior row and
            // patches it: the patch hands it a child whose constructor throws.
            var poisoned = false;
            var cleaned = new List<string>();
            var node = RowRefusingList(item => item.Id, item => poisoned && item.Id == "item-2", cleaned,
                attach => V.Div(
                    refCallback: attach, children: new VNode[] { V.Custom<ConstructionRefusingElement>() }));
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            poisoned = true;
            var thrown = "nothing";

            // Act
            try
            {
                controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 200f);
            }
            catch (Exception exception)
            {
                thrown = exception.GetBaseException().Message;
            }

            // Assert — what reached the caller rides along: a child that constructs completes the patch,
            // and a completed patch keeps the row.
            Assert.That(
                "[" + thrown + "] thrown, item-2 released " + cleaned.Count(id => id == "item-2") + " time(s)",
                Is.EqualTo("[constructor refused] thrown, item-2 released 1 time(s)"));
        }

        [Test]
        public void Given_AnUnkeyedReusedRowWhosePatchThrows_When_ThatRangeUpdateFails_Then_ThatRowIsReleased()
        {
            // Arrange — the case above with every row unkeyed, so the prior row whose patch fails is one
            // the pass found by its item index rather than by a key.
            var poisoned = false;
            var cleaned = new List<string>();
            var node = RowRefusingList(item => (string)null, item => poisoned && item.Id == "item-2", cleaned,
                attach => V.Div(
                    refCallback: attach, children: new VNode[] { V.Custom<ConstructionRefusingElement>() }));
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            poisoned = true;
            var thrown = "nothing";

            // Act
            try
            {
                controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 200f);
            }
            catch (Exception exception)
            {
                thrown = exception.GetBaseException().Message;
            }

            // Assert — both terms for the reason the case above gives.
            Assert.That(
                "[" + thrown + "] thrown, item-2 released " + cleaned.Count(id => id == "item-2") + " time(s)",
                Is.EqualTo("[constructor refused] thrown, item-2 released 1 time(s)"));
        }

        // GREEN_ON_BASE(characterization): failed ranges keep the base's invalid indices after the viewport adjustment.
        [Test]
        public void Given_ARendererThrowingOnOneItem_When_ThatRangeUpdateFails_Then_TheControllerNamesNoRenderedRange()
        {
            // Arrange
            var poisoned = false;
            var node = ThrowingRendererList(item => poisoned && item.Id == "item-5", new List<string>());
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);
            poisoned = true;

            // Act — the throw is the characterization case's to pin; here it is only how the pass ends.
            try
            {
                controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 250f);
            }
            catch (InvalidOperationException)
            {
            }

            // Assert
            Assert.That(
                RenderedIndexForTest(controller, "_firstRenderedIndex")
                    + ".." + RenderedIndexForTest(controller, "_lastRenderedIndex"),
                Is.EqualTo("-1..-1"));
        }

        // GREEN_ON_BASE(characterization): failed ranges still clear the base's visible rows with the wider viewport.
        [Test]
        public void Given_ARendererThrowingOnOneItem_When_ThatRangeUpdateFails_Then_TheVisibleContainerShowsNoRows()
        {
            // Arrange
            var poisoned = false;
            var node = ThrowingRendererList(item => poisoned && item.Id == "item-5", new List<string>());
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);
            poisoned = true;

            // Act — the throw is the characterization case's to pin; here it is only how the pass ends.
            try
            {
                controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 250f);
            }
            catch (InvalidOperationException)
            {
            }

            // Assert — the rows are gone from the DOM, not merely released: a disposed element left in the
            // container is what the user goes on scrolling past.
            Assert.That(visibleContainer.childCount, Is.EqualTo(0));
        }

        private static int RenderedIndexForTest(FiberVirtualListController controller, string field)
            => (int)typeof(FiberVirtualListController)
                .GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(controller);

        #endregion

        #region A list that goes empty

        private static VirtualListNode LabelRowsList(int count, Func<TestItem, VNode> renderer)
            => V.VirtualList(
                items: CreateItems(count),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: renderer,
                overscan: 0);

        private static VirtualListNode TextFieldRowsList(int count)
            => V.VirtualList(
                items: CreateItems(count),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.TextField(name: "field-" + item.Id),
                overscan: 0);

        [Test]
        public void Given_ARenderedRange_When_TheListIsUpdatedToNoItems_Then_EachRowsCleanupRuns()
        {
            // Arrange
            var cleaned = new List<string>();
            var renderer = CleanupRecordingRenderer(cleaned, RecordedLabel);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, LabelRowsList(10, renderer), Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);

            // Act
            controller.Update(LabelRowsList(0, renderer));
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);

            // Assert
            Assert.That(string.Join(",", cleaned.OrderBy(id => id, StringComparer.Ordinal)),
                Is.EqualTo("item-0,item-1,item-2,item-3,item-4"));
        }

        [Test]
        public void Given_ARenderedRange_When_TheListIsUpdatedToNoItems_Then_TheVisibleContainerShowsNoRows()
        {
            // Arrange
            var renderer = CleanupRecordingRenderer(new List<string>(), RecordedLabel);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, LabelRowsList(10, renderer), Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Act
            controller.Update(LabelRowsList(0, renderer));
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            Assert.That(visibleContainer.childCount, Is.EqualTo(0));
        }

        [Test]
        public void Given_AListUpdatedToNoItemsAndBack_When_ARowReturns_Then_WhatWasTypedIntoItIsGone()
        {
            // Arrange — keyed rows, so a prior row left indexed would be found again by its key; the field
            // is uncontrolled for the reason the unkeyed scrolled-away-and-back case gives.
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, TextFieldRowsList(10), Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var typedInto = scrollView.Q<TextField>("field-item-2");
            typedInto.value = "typed";
            var typed = typedInto.value;
            controller.Update(TextFieldRowsList(0));
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Act — the items come back.
            controller.Update(TextFieldRowsList(10));
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert — what the first field took rides along, and an absent field reads as absent, for the
            // reasons that case gives.
            Assert.That(
                "[" + typed + "] typed, ["
                    + (scrollView.Q<TextField>("field-item-2")?.value ?? "no field") + "] shown on return",
                Is.EqualTo("[typed] typed, [] shown on return"));
        }

        [Test]
        public void Given_TheItemListEmptiedInPlace_When_ItIsRefilled_Then_WhatWasTypedIntoARowIsGone()
        {
            // Arrange — the case above through the other way into an empty list: the list the node holds is
            // cleared in place and the range re-supplied, which reaches the same branch with the tracked
            // range still naming the rows rather than dropped by an Update.
            var items = new List<TestItem>(CreateItems(10));
            var node = V.VirtualList(
                items: items,
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.TextField(name: "field-" + item.Id),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var typedInto = scrollView.Q<TextField>("field-item-2");
            typedInto.value = "typed";
            var typed = typedInto.value;
            items.Clear();
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Act
            items.AddRange(CreateItems(10));
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert — both terms for the reasons the unkeyed scrolled-away-and-back case gives.
            Assert.That(
                "[" + typed + "] typed, ["
                    + (scrollView.Q<TextField>("field-item-2")?.value ?? "no field") + "] shown on return",
                Is.EqualTo("[typed] typed, [] shown on return"));
        }

        #endregion

        #region One node returned for several items

        // Div rows, which nothing pools: a row reused across a range change and one rebuilt in its place are
        // then two instances whatever a pool holds.
        private static VirtualListNode OneNodeForEveryItemList(VNode shared)
            => V.VirtualList(
                items: CreateItems(10),
                keySelector: item => "sel-" + item.Id,
                itemHeight: 50f,
                renderer: _ => shared,
                overscan: 0);

        [Test]
        public void Given_ARendererReturningOneNodeForEveryItem_When_ARangeChangeKeepsARowInRange_Then_ThatRowKeepsItsElement()
        {
            // Arrange — items 0..4, item-2's row the third of them.
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, OneNodeForEveryItemList(V.Div()), Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            var itemTwoRow = visibleContainer.ElementAt(2);

            // Act — the window becomes items 1..5, item-2's row the second of them.
            controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 200f);

            // Assert
            Assert.That(visibleContainer.ElementAt(1), Is.SameAs(itemTwoRow));
        }

        [Test]
        public void Given_ARendererReturningOneNodeForEveryItem_When_ARangeChangeScrollsOneRowOut_Then_OnlyThatRowIsReleased()
        {
            // Arrange — one node, so one ref callback: what it counts is elements, each row's getting a setup
            // of its own and, when it leaves, a cleanup of its own.
            var setUp = 0;
            var cleanedUp = 0;
            var shared = V.Div(refCallback: _ =>
            {
                setUp++;
                return () => cleanedUp++;
            });
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, OneNodeForEveryItemList(shared), Reconciler);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);

            // Act — the window becomes items 1..5: item-0's row leaves and item-5's arrives.
            controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 250f);

            // Assert
            Assert.That(setUp + " set up, " + cleanedUp + " cleaned up", Is.EqualTo("6 set up, 1 cleaned up"));
        }

        [Test]
        public void Given_ARendererReturningANodeItKeyedItself_When_TheRangeIsRendered_Then_TheNodeStillCarriesThatKey()
        {
            // Arrange
            var shared = V.Div(key: "mine");
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, OneNodeForEveryItemList(shared), Reconciler);

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            Assert.That(shared.Key, Is.EqualTo("mine"));
        }

        #endregion

        #region A row that fails half-built

        // A row whose first child is built, carrying a ref, before its second child's constructor refuses.
        // What the cases built on it ask is what became of that first child's ref. A null among the
        // children sends them through the general walk (GeneralPathReconciler.NeedsExpansion) rather than
        // the indexed diff.
        private static VNode HalfBuiltRow(Func<VisualElement, Action> childRef, bool throughTheGeneralWalk)
            => V.Div(children: throughTheGeneralWalk
                ? new VNode[] { V.Label(refCallback: childRef), null, V.Custom<ConstructionRefusingElement>() }
                : new VNode[] { V.Label(refCallback: childRef), V.Custom<ConstructionRefusingElement>() });

        // Renders the window at firstScrollY, poisons the list, takes the update to failScrollY — which must
        // throw — then a further update that succeeds and runs the queued ref setups, then disposes the
        // controller. Returns what reached the caller beside what the child ref counted.
        private string HalfBuiltRowOutcome(
            Func<TestItem, bool> poisoned, Func<Func<VisualElement, Action>, VNode> halfBuiltRow,
            Func<TestItem, VNode> healthyRow, float firstScrollY, float failScrollY)
        {
            var isPoisoned = false;
            var setUp = 0;
            var cleanedUp = 0;
            Func<VisualElement, Action> childRef = _ =>
            {
                setUp++;
                return () => cleanedUp++;
            };
            var node = V.VirtualList(
                items: CreateItems(20),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => isPoisoned && poisoned(item) ? halfBuiltRow(childRef) : healthyRow(item),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            controller.UpdateVisibleRange(scrollY: firstScrollY, viewportHeight: 250f);
            isPoisoned = true;
            var thrown = "nothing";
            try
            {
                controller.UpdateVisibleRange(scrollY: failScrollY, viewportHeight: 250f);
            }
            catch (Exception exception)
            {
                thrown = exception.GetBaseException().Message;
            }

            isPoisoned = false;
            controller.UpdateVisibleRange(scrollY: 500f, viewportHeight: 200f);
            controller.Dispose();
            return "[" + thrown + "] thrown, child ref " + setUp + " set up, " + cleanedUp + " cleaned up";
        }

        [Test]
        public void Given_ARowScrollingInThatFailsHalfBuilt_When_TheListRendersOnAndIsDisposed_Then_TheChildItBuiltGetsNoRef()
        {
            // Arrange — items 0..4, then 1..5: item-5's row is new to the pass that builds it.
            // Act — inside the helper, which renders on past the failure and disposes the list.
            var outcome = HalfBuiltRowOutcome(
                poisoned: item => item.Id == "item-5",
                halfBuiltRow: childRef => HalfBuiltRow(childRef, throughTheGeneralWalk: false),
                healthyRow: _ => V.Div(),
                firstScrollY: 0f,
                failScrollY: 50f);

            // Assert — what reached the caller rides along: a row that builds completely is released with the
            // list, and the ref of a child it holds is cleaned up with it rather than never set up.
            Assert.That(outcome, Is.EqualTo("[constructor refused] thrown, child ref 0 set up, 0 cleaned up"));
        }

        [Test]
        public void Given_ARowThatFailsHalfBuiltInTheGeneralWalk_When_TheListRendersOnAndIsDisposed_Then_TheChildItBuiltGetsNoRef()
        {
            // Arrange — the scrolling-in case with the row's children taken through the general walk, which
            // places the child it built only once every sibling is built: the child is in no element when the
            // refusal comes.
            // Act — inside the helper.
            var outcome = HalfBuiltRowOutcome(
                poisoned: item => item.Id == "item-5",
                halfBuiltRow: childRef => HalfBuiltRow(childRef, throughTheGeneralWalk: true),
                healthyRow: _ => V.Div(),
                firstScrollY: 0f,
                failScrollY: 50f);

            // Assert — both terms for the reason the scrolling-in case gives.
            Assert.That(outcome, Is.EqualTo("[constructor refused] thrown, child ref 0 set up, 0 cleaned up"));
        }

        private static readonly ComponentContext<string> HalfBuiltRowContext = ComponentContext<string>.Create("default");

        [Test]
        public void Given_AProviderRowThatFailsHalfBuilt_When_TheListRendersOnAndIsDisposed_Then_TheChildItBuiltGetsNoRef()
        {
            // Arrange — the scrolling-in case with the row a Provider, whose anchor the factory builds on a
            // path of its own.
            // Act — inside the helper.
            var outcome = HalfBuiltRowOutcome(
                poisoned: item => item.Id == "item-5",
                halfBuiltRow: childRef => V.Provider(HalfBuiltRowContext, "row", new VNode[]
                {
                    V.Label(refCallback: childRef),
                    V.Custom<ConstructionRefusingElement>(),
                }),
                healthyRow: _ => V.Div(),
                firstScrollY: 0f,
                failScrollY: 50f);

            // Assert — both terms for the reason the scrolling-in case gives.
            Assert.That(outcome, Is.EqualTo("[constructor refused] thrown, child ref 0 set up, 0 cleaned up"));
        }

        [Test]
        public void Given_AMotionRowThatFailsHalfBuilt_When_TheListRendersOnAndIsDisposed_Then_TheChildItBuiltGetsNoRef()
        {
            // Arrange — the scrolling-in case with the row a Motion whose label reaches its children, the
            // factory's path for a Motion that pushes one around them.
            // Act — inside the helper.
            var outcome = HalfBuiltRowOutcome(
                poisoned: item => item.Id == "item-5",
                halfBuiltRow: childRef => V.Motion(animate: "shown", children: new VNode[]
                {
                    V.Label(refCallback: childRef),
                    V.Custom<ConstructionRefusingElement>(),
                }, enterOnMount: false),
                healthyRow: _ => V.Div(),
                firstScrollY: 0f,
                failScrollY: 50f);

            // Assert — both terms for the reason the scrolling-in case gives.
            Assert.That(outcome, Is.EqualTo("[constructor refused] thrown, child ref 0 set up, 0 cleaned up"));
        }

        private static readonly Dictionary<string, int> s_rowMounts = new();
        private static readonly Dictionary<string, int> s_rowUnmounts = new();
        private static readonly List<string> s_rowRenders = new();
        private static string s_refusingRowId;

        private static void ResetRowRecords()
        {
            s_rowMounts.Clear();
            s_rowUnmounts.Clear();
            s_rowRenders.Clear();
            s_refusingRowId = null;
        }

        private static void Count(Dictionary<string, int> counts, string id)
            => counts[id] = counts.TryGetValue(id, out var count) ? count + 1 : 1;

        // The rows whose mount effect has run more times than its cleanup, in item order.
        private static string LiveRows()
        {
            var live = s_rowMounts.Keys
                .Where(id => s_rowMounts[id] > (s_rowUnmounts.TryGetValue(id, out var unmounts) ? unmounts : 0))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();
            return live.Length == 0 ? "none" : string.Join(",", live);
        }

        [Component(Compiler = false)]
        private static VNode RecordedRowRender(string id)
        {
            s_rowRenders.Add(id);
            Hooks.UseEffect(() =>
            {
                Count(s_rowMounts, id);
                return () => Count(s_rowUnmounts, id);
            }, Array.Empty<object>());
            if (id == s_refusingRowId)
            {
                throw new InvalidOperationException("row refused " + id);
            }

            return V.Label(text: id);
        }

        [Component]
        private static VNode HalfBuiltComponentChildHostRender()
            => V.VirtualList(
                items: CreateItems(20),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => s_refusingRowId == item.Id
                    ? V.Div(children: new VNode[]
                    {
                        V.Component(RecordedRowRender, "child"),
                        V.Custom<ConstructionRefusingElement>(),
                    })
                    : V.Div(),
                overscan: 0);

        // GREEN_ON_BASE(characterization): the wider range must preserve the base's cleanup of a half-built row's child.
        [Test]
        public void Given_ARowThatFailsHalfBuiltAfterMountingAComponent_When_ItsEffectsFlush_Then_ThatComponentIsNotLeftMounted()
        {
            // Arrange — the scrolling-in case with the child the row builds first being a component, which
            // mounts a fiber under the row rather than queueing a ref.
            ResetRowRecords();
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(HalfBuiltComponentChildHostRender, key: "host"));
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()];
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 250f);
            s_refusingRowId = "item-5";
            var thrown = "nothing";
            try
            {
                controller.UpdateVisibleRange(scrollY: 50f, viewportHeight: 250f);
            }
            catch (Exception exception)
            {
                thrown = exception.GetBaseException().Message;
            }

            // Act
            mounted.FlushEffectsForTest();

            // Assert — the child's render rides along: a component that never rendered leaves nothing mounted
            // either way.
            Assert.That(
                "[" + thrown + "] thrown, child rendered " + s_rowRenders.Count(id => id == "child")
                    + " time(s), live: " + LiveRows(),
                Is.EqualTo("[constructor refused] thrown, child rendered 1 time(s), live: none"));
        }

        #endregion

        #region A row that is an error boundary

        private static Action<int> s_rowBoundaryHostSetTick;
        private static string s_throwingRowId;
        private static int s_rowEnterCompletions;

        [Test]
        public void Given_ARowThatIsAnErrorBoundary_When_ItCatchesItsChildsRenderInItsHostsPass_Then_TheRestOfThatPassCommits()
        {
            // Arrange — the viewport height a geometry pass would have left, so the host's re-render renders a
            // range; the row mounts through a mount of its own, inside the host's pass.
            s_throwingRowId = "fresh";
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(RowBoundaryListHostRender, key: "host"), CaughtErrors.Unlogged);
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()], 200f);

            // Act
            s_rowBoundaryHostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the row's fallback is read beside the label, since a row that never caught leaves the
            // pass to commit as well.
            Assert.That(
                $"{root.Q<Label>("tick")?.text} | {root.Query<Label>().ToList().Any(label => label.text == "row-fallback")}",
                Is.EqualTo("t1 | True"));
        }

        // GREEN_ON_BASE(characterization): the base commits the rest of the host's pass as React does here.
        // The row's failed fallback goes to the boundary above the list, and React commits the siblings of a boundary
        // that caught.
        [Test]
        public void Given_ARowBoundaryWhoseFallbackCannotBeCreated_When_ItMountsUnderABoundaryInItsHostsPass_Then_ThatBoundaryCatchesAndTheRestOfThePassCommits()
        {
            // Arrange — the case above, with a boundary between the host and the list, and a row fallback that cannot be
            // created.
            s_throwingRowId = "fresh";
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(RowFailureCatcherHostRender, key: "host"), CaughtErrors.Unlogged);
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()], 200f);
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error,
                new System.Text.RegularExpressions.Regex("reconciling the fallback UI threw"));
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error,
                new System.Text.RegularExpressions.Regex(@"\[ErrorBoundary\] An exception occurred"));
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Exception,
                new System.Text.RegularExpressions.Regex("constructor refused"));

            // Act
            s_rowFailureCatcherHostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the label is read only beside the boundary's fallback, which a pass where nothing caught does not
            // show.
            Assert.That(root.Q<Label>("catcher-fallback") != null ? root.Q<Label>("tick")?.text : null, Is.EqualTo("t1"));
        }

        // GREEN_ON_BASE(characterization): the merge base completes this enter inside the walk of the row.
        // An enter now completes with the pass that rendered it, and a row rendered outside one is what this pins.
        [Test]
        public void Given_AnEnterWithNothingToPlayInARow_When_ARangeIsRenderedOutsideAPass_Then_ItsCompletionHasRunWhenTheUpdateReturns()
        {
            // Arrange — a headless mount measures no viewport, so the list renders no row until the range
            // update below.
            s_rowEnterCompletions = 0;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.VirtualList(
                items: new[] { "a" },
                keySelector: item => item,
                itemHeight: 50f,
                renderer: item => V.Div(children: new VNode[]
                {
                    V.AnimatePresence(key: "presence", initial: false, children: new VNode[]
                    {
                        V.Motion(key: item, transition: StyleTransition.Fade, onEnterComplete: () => s_rowEnterCompletions++),
                    }),
                }),
                overscan: 0));
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()];

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            Assert.That(s_rowEnterCompletions, Is.EqualTo(1));
        }

        [Test]
        public void Given_ARowBoundaryWhoseFailedRenderQueuedAnEnter_When_ItCatchesInItsHostsPass_Then_OnlyTheHostsEnterCompletes()
        {
            // Arrange — the viewport height a geometry pass would have left, so the host's re-render renders a
            // range; that re-render first adds a presence whose enter plays nothing, ahead of the list.
            s_throwingRowId = "fresh";
            s_hostEnters = 0;
            s_rowEnters = 0;
            var root = new VisualElement();
            using var mounted = V.Mount(
                root, V.Component(EnterRowListHostRender, key: "host"), CaughtErrors.Unlogged);
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()], 200f);

            // Act
            s_enterRowHostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the host's count is read beside the row's, since dropping every queued enter reads 0 for
            // the row as well.
            Assert.That($"{s_hostEnters} | {s_rowEnters}", Is.EqualTo("1 | 0"));
        }

        // GREEN_ON_BASE(characterization): the merge base ends no abort where a component's reconcile returns.
        // Its pass stops at the row as well; what this pins is that a row that caught nothing leaves the abort an
        // ancestor raised.
        [Test]
        public void Given_ARowBelowABoundaryWhosePassItIs_When_TheRowsChildThrowsInThatPass_Then_NothingLaterInThePassRenders()
        {
            // Arrange — as above, with the boundary being the host itself, whose own update is the pass.
            s_throwingRowId = "fresh";
            s_outerSiblingRenders = 0;
            var root = new VisualElement();
            using var mounted = V.Mount(
                root, V.Component(OuterBoundaryListHostRender, key: "host"), CaughtErrors.Unlogged);
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()], 200f);

            // Act
            s_outerBoundarySetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — the fallback is read beside the count, since a boundary that never caught leaves the sibling
            // to render as well.
            Assert.That($"{root.Q<Label>("outer-fallback") != null} | {s_outerSiblingRenders}", Is.EqualTo("True | 1"));
        }

        private static Action<int> s_enterRowHostSetTick;
        private static int s_hostEnters;
        private static int s_rowEnters;

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode EnterRowBoundaryRender(string id)
        {
            Hooks.UseFallback(_ => V.Label(text: "row-fallback"));
            return V.Fragment(new VNode[]
            {
                V.AnimatePresence(key: "presence", initial: false, children: new VNode[]
                {
                    V.Motion(key: id, transition: StyleTransition.Fade, onEnterComplete: () => s_rowEnters++),
                }),
                V.Component(RowThrowerRender, id, key: "row"),
            });
        }

        [Component(Compiler = false)]
        private static VNode EnterRowListHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_enterRowHostSetTick = setTick;
            var items = tick == 0 ? CreateItems(1) : new[] { new TestItem { Id = "fresh", Name = "Fresh" } };
            return V.Div(children: new VNode[]
            {
                tick == 0
                    ? null
                    : V.AnimatePresence(key: "host-presence", initial: false, children: new VNode[]
                    {
                        V.Motion(key: "h", transition: StyleTransition.Fade, onEnterComplete: () => s_hostEnters++),
                    }),
                V.VirtualList(
                    items: items,
                    keySelector: item => item.Id,
                    itemHeight: 50f,
                    renderer: item => V.Component(EnterRowBoundaryRender, item.Id),
                    overscan: 0),
            });
        }

        private static Action<int> s_outerBoundarySetTick;
        private static int s_outerSiblingRenders;

        [Component(Compiler = false)]
        private static VNode RowWrapperRender(string id) => V.Component(RowThrowerRender, id, key: "row");

        [Component(Compiler = false)]
        private static VNode OuterSiblingRender()
        {
            s_outerSiblingRenders++;
            return V.Label(text: "sibling");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode OuterBoundaryListHostRender()
        {
            Hooks.UseFallback(_ => V.Label(name: "outer-fallback", text: "outer-fallback"));
            var (tick, setTick) = Hooks.UseState(0);
            s_outerBoundarySetTick = setTick;
            var items = tick == 0 ? CreateItems(1) : new[] { new TestItem { Id = "fresh", Name = "Fresh" } };
            return V.Div(children: new VNode[]
            {
                V.VirtualList(
                    items: items,
                    keySelector: item => item.Id,
                    itemHeight: 50f,
                    renderer: item => V.Component(RowWrapperRender, item.Id),
                    overscan: 0),
                V.Component(OuterSiblingRender, key: "sibling"),
            });
        }

        [Component(Compiler = false)]
        private static VNode RowThrowerRender(string id)
        {
            if (id == s_throwingRowId) throw new InvalidOperationException("row child refused " + id);
            return V.Label(text: id);
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode RowBoundaryRender(string id)
        {
            Hooks.UseFallback(_ => V.Label(text: "row-fallback"));
            return V.Component(RowThrowerRender, id, key: "row");
        }

        [Component(Compiler = false)]
        private static VNode RowBoundaryListHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_rowBoundaryHostSetTick = setTick;
            var items = tick == 0 ? CreateItems(1) : new[] { new TestItem { Id = "fresh", Name = "Fresh" } };
            return V.Div(children: new VNode[]
            {
                V.VirtualList(
                    items: items,
                    keySelector: item => item.Id,
                    itemHeight: 50f,
                    renderer: item => V.Component(RowBoundaryRender, item.Id),
                    overscan: 0),
                V.Label(name: "tick", text: "t" + tick),
            });
        }

        private static Action<int> s_rowFailureCatcherHostSetTick;

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode UncreatableFallbackRowRender(string id)
        {
            Hooks.UseFallback(_ => V.Custom<ConstructionRefusingElement>());
            return V.Component(RowThrowerRender, id, key: "row");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode RowFailureCatcherRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(name: "catcher-fallback", text: "catcher-fallback"));
            var items = tick == 0 ? CreateItems(1) : new[] { new TestItem { Id = "fresh", Name = "Fresh" } };
            return V.VirtualList(
                items: items,
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.Component(UncreatableFallbackRowRender, item.Id),
                overscan: 0);
        }

        [Component(Compiler = false)]
        private static VNode RowFailureCatcherHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_rowFailureCatcherHostSetTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(RowFailureCatcherRender, tick, key: "catcher"),
                V.Label(name: "tick", text: "t" + tick),
            });
        }

        #endregion

        #region A list its own range update disposes

        [Component]
        private static VNode BoundaryOverListRender()
            => V.ErrorBoundary(_ => V.Label(name: "fallback", text: "fallback"), new VNode[]
            {
                V.VirtualList(
                    items: CreateItems(20),
                    keySelector: item => item.Id,
                    itemHeight: 50f,
                    renderer: item => V.Component(RecordedRowRender, item.Id),
                    overscan: 0),
            });

        [Test]
        public void Given_AnErrorBoundaryAboveTheList_When_ARowsRenderThrowsIntoItDuringARangeUpdate_Then_NoRowIsLeftMounted()
        {
            // Arrange — the first window's third row throws from its render, which the boundary above the list
            // catches: its fallback takes the list out of the tree while the range update is still running.
            ResetRowRecords();
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(BoundaryOverListRender, key: "host"), CaughtErrors.Unlogged);
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()];
            s_refusingRowId = "item-2";

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            mounted.FlushEffectsForTest();

            // Assert — the fallback rides along: a boundary that did not take the list out leaves its rows
            // mounted rightly.
            Assert.That(
                (root.Q<Label>("fallback") != null ? "fallback shown" : "no fallback") + ", live: " + LiveRows(),
                Is.EqualTo("fallback shown, live: none"));
        }

        [Test]
        public void Given_AnErrorBoundaryAboveTheList_When_ARowsRenderThrowsIntoItDuringARangeUpdate_Then_NoLaterRowRenders()
        {
            // Arrange — the case above.
            ResetRowRecords();
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(BoundaryOverListRender, key: "host"), CaughtErrors.Unlogged);
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()];
            s_refusingRowId = "item-2";

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            Assert.That(string.Join(",", s_rowRenders), Is.EqualTo("item-0,item-1,item-2"));
        }

        #endregion

        #region Context inheritance

        private static readonly ComponentContext<string> ThemeContext = ComponentContext<string>.Create("default");
        private static string s_lastSeen;
        private static StateUpdater<int> s_itemSetCount;

        [Component]
        private static VNode ItemConsumerRender()
        {
            s_lastSeen = Hooks.UseContext(ThemeContext);
            return V.Label(text: s_lastSeen);
        }

        [Component]
        private static VNode RerenderItemConsumerRender()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_itemSetCount = setCount;
            s_lastSeen = Hooks.UseContext(ThemeContext);
            return V.Label(text: $"{s_lastSeen}{count}");
        }

        private static VNode VirtualListHost(Func<TestItem, VNode> renderer)
            => V.Provider(ThemeContext, "provided", new VNode[]
            {
                V.VirtualList(
                    items: CreateItems(100),
                    keySelector: item => item.Id,
                    itemHeight: 50f,
                    renderer: renderer,
                    overscan: 0),
            });

        [Component]
        private static VNode ItemHostRender() => VirtualListHost(item => V.Component(ItemConsumerRender, key: item.Id));

        [Component]
        private static VNode RerenderItemHostRender()
            => VirtualListHost(item => V.Component(RerenderItemConsumerRender, key: item.Id));

        [Test]
        public void Given_ProviderAboveVirtualList_When_ItemRenders_Then_ReadsProvidedValue()
        {
            // Arrange: a VirtualList enclosed by a Provider, whose item renderer reads that context. Items mount
            // through the controller (outside the reconcile pass); the controller restores the context the
            // Provider established at the list's tree position by parenting items under the host fiber.
            s_lastSeen = null;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(ItemHostRender, key: "host"));
            var scrollView = root.Q<ScrollView>();
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView];

            // Act: the visible range renders items (no live panel; drive the range directly).
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert: the item body read the Provider enclosing the VirtualList, not the context default.
            Assert.That(s_lastSeen, Is.EqualTo("provided"),
                "A VirtualList item inherits the context enclosing the list's tree position");
        }

        [Test]
        public void Given_VirtualListItem_When_ItemReRendersInIsolation_Then_StillReadsProvidedValue()
        {
            // Arrange: a VirtualList item that has mounted under an enclosing Provider.
            s_lastSeen = null;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(RerenderItemHostRender, key: "host"));
            var scrollView = root.Q<ScrollView>();
            mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView].UpdateVisibleRange(0f, 200f);
            Assume.That(s_lastSeen, Is.EqualTo("provided"), "Precondition: the item mounted under the provided context");

            // Act: an item re-renders on its own setState (no host / controller re-render).
            s_lastSeen = null;
            s_itemSetCount.Invoke(1);
            mounted.FlushStateForTest();

            // Assert: the spine rebuilds the enclosing Provider for the isolated re-render.
            Assert.That(s_lastSeen, Is.EqualTo("provided"),
                "An isolated re-render of a VirtualList item reconstructs the context enclosing the list");
        }

        [Test]
        public void Given_VirtualListItemsMounted_When_HostUnmounts_Then_DoesNotThrow()
        {
            // Arrange: items mounted under the host (item fibers parented under the host for context sharing).
            s_lastSeen = null;
            var root = new VisualElement();
            var mounted = V.Mount(root, V.Component(ItemHostRender, key: "host"));
            var scrollView = root.Q<ScrollView>();
            mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView].UpdateVisibleRange(0f, 200f);
            Assume.That(s_lastSeen, Is.EqualTo("provided"), "Precondition: items mounted under the host context");

            // Act + Assert: tearing down disposes items via both the VE-anchored sweep and the controller
            // cleanup; FiberRenderer.Dispose is idempotent, so the double path must not throw.
            Assert.DoesNotThrow(() => mounted.Dispose());
        }

        #endregion

        #region Provider placed INSIDE the item renderer (above the consumer)

        private static readonly ComponentContext<string> InnerContext = ComponentContext<string>.Create("inner-default");
        private static string s_innerSeen;
        private static StateUpdater<int> s_innerSetCount;

        [Component]
        private static VNode InnerProviderConsumerRender()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_innerSetCount = setCount;
            s_innerSeen = Hooks.UseContext(InnerContext);
            return V.Label(text: $"{s_innerSeen}{count}");
        }

        // The renderer's OWN top-level node is a Provider that encloses the consumer — mirroring Portal's drained
        // subtree, which IS reconstructed via DetachedMountContext.DescendantNodes.
        [Component]
        private static VNode InnerProviderItemHostRender()
            => V.VirtualList(
                items: CreateItems(100),
                keySelector: item => item.Id,
                itemHeight: 50f,
                renderer: item => V.Provider(InnerContext, "inner-provided", new VNode[]
                {
                    V.Component(InnerProviderConsumerRender, key: item.Id),
                }),
                overscan: 0);

        [Test]
        public void Given_AVirtualListItemRendererWithItsOwnProvider_When_TheConsumerReRendersInIsolation_Then_ItStillReadsThatProvider()
        {
            // Arrange: an item whose renderer wraps the consumer in its own Provider; on mount the consumer reads it.
            s_innerSeen = null;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(InnerProviderItemHostRender, key: "host"));
            var scrollView = root.Q<ScrollView>();
            mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView].UpdateVisibleRange(0f, 200f);
            Assume.That(s_innerSeen, Is.EqualTo("inner-provided"), "Precondition: the item read its own Provider on mount");

            // Act: the consumer re-renders on its own setState (no host / controller re-render).
            s_innerSeen = null;
            s_innerSetCount.Invoke(1);
            mounted.FlushStateForTest();

            // Assert: the spine reconstructs the Provider the renderer placed above the consumer (not the default).
            Assert.That(s_innerSeen, Is.EqualTo("inner-provided"),
                "An isolated re-render reconstructs a Provider the item renderer itself placed above the consumer");
        }

        #endregion

        #region DSL argument validation

        [Test]
        public void Given_NullItems_When_VirtualListBuilt_Then_ThrowsArgumentNullException()
        {
            // Act + Assert
            Assert.Throws<ArgumentNullException>(() =>
                V.VirtualList<TestItem>(
                    items: null,
                    keySelector: item => item.Id,
                    itemHeight: 30f,
                    renderer: item => V.Label(text: item.Name)));
        }

        [Test]
        public void Given_NullKeySelector_When_VirtualListBuilt_Then_ThrowsArgumentNullException()
        {
            // Act + Assert
            Assert.Throws<ArgumentNullException>(() =>
                V.VirtualList(
                    items: CreateItems(5),
                    keySelector: (Func<TestItem, string>)null,
                    itemHeight: 30f,
                    renderer: item => V.Label(text: item.Name)));
        }

        [Test]
        public void Given_NullRenderer_When_VirtualListBuilt_Then_ThrowsArgumentNullException()
        {
            // Act + Assert
            Assert.Throws<ArgumentNullException>(() =>
                V.VirtualList(
                    items: CreateItems(5),
                    keySelector: item => item.Id,
                    itemHeight: 30f,
                    renderer: (Func<TestItem, VNode>)null));
        }

        [Test]
        public void Given_ZeroItemHeight_When_VirtualListBuilt_Then_ThrowsArgumentOutOfRangeException()
        {
            // Act + Assert
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                V.VirtualList(
                    items: CreateItems(5),
                    keySelector: item => item.Id,
                    itemHeight: 0f,
                    renderer: item => V.Label(text: item.Name)));
        }

        [Test]
        public void Given_NegativeItemHeight_When_VirtualListBuilt_Then_ThrowsArgumentOutOfRangeException()
        {
            // Act + Assert
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                V.VirtualList(
                    items: CreateItems(5),
                    keySelector: item => item.Id,
                    itemHeight: -10f,
                    renderer: item => V.Label(text: item.Name)));
        }

        #endregion

        #region Type erasure

        [Test]
        public void Given_TheTypeErasedItemList_When_ItsAnnotationIsReadBackFromTheAssembly_Then_ItsElementAdmitsNull()
        {
            // Arrange
            var surface = PublicApiSurface.RenderShippedAssemblies();

            // Act
            var items = surface.FirstOrDefault(line =>
                line.StartsWith("[Velvet] property Velvet.VirtualListNode.Items:", StringComparison.Ordinal));

            // Assert — an element goes straight back to the caller's own selector and renderer, so a source
            // list of a nullable element type erases to a nullable element type.
            Assert.That(
                items,
                Is.EqualTo("[Velvet] property Velvet.VirtualListNode.Items: "
                    + "System.Collections.Generic.IReadOnlyList`1[System.Object?]"));
        }

        #endregion

        #region Helpers

        private static VNode[] Tree(IReadOnlyList<TestItem> items, float itemHeight) => new VNode[]
        {
            V.VirtualList(
                items: items,
                keySelector: item => item.Id,
                itemHeight: itemHeight,
                renderer: item => V.Label(text: item.Name, key: item.Id)),
        };

        private sealed class TestItem
        {
            public string Id { get; init; }
            public string Name { get; init; }
        }

        private static IReadOnlyList<TestItem> CreateItems(int count)
        {
            var items = new TestItem[count];
            for (var i = 0; i < count; i++)
            {
                items[i] = new TestItem { Id = $"item-{i}", Name = $"Item {i}" };
            }
            return items;
        }

        #endregion
    }
}
