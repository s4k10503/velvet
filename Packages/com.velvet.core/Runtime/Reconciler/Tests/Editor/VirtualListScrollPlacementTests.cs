using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what a <see cref="V.VirtualList{T}"/> range rendered from a scroll, outside any reconcile pass,
    /// places before the scroll returns: the children of each row that is a <c>V.Portal</c> mount in its target, in
    /// the rows' order, a Component row between them included, and in the order a pass mounts them where a Component
    /// row renders a Portal of its own. A Portal a range that failed had built mounts nothing when the range renders
    /// again. A child of such a Portal that suspends with no Suspense above the list — a Portal row's own, or one a row
    /// holds, alone in the range or ahead of a Component row — leaves the rows shown before the scroll in place, and the
    /// range the scroll asked for is shown once the read settles. A range a scroll asks
    /// for while a root renders or commits, its own root's included, renders once that has ended, before control
    /// returns where no exception left the list's root's own work there, and asked for more often than the
    /// nested-update limit throws nothing; a ScrollToItem made there still reaches its item once the content is laid
    /// out. What a range's rows mount, the updates their layout effects make and the fallback a row's boundary shows
    /// for an error one throws render before the scroll that rendered them returns. A list its host renders again
    /// places its new rows inside that render, where the host's layout effect reads them, and a row that render
    /// brings in reads the container's rows in its own layout effect, where that effect runs only once the pass
    /// has placed the row. A component rendered after the list in the same pass reads the rows the pass has not
    /// replaced yet.
    /// </summary>
    [TestFixture]
    internal sealed class VirtualListScrollPlacementTests
    {
        private VisualElement _root;
        private static VisualElement s_target;
        private static int s_refusals;
        private static VelvetTaskCompletionSource<string> s_resource;
        // The suspending list's items, "plain" a plain row, "c" a Component row and any other a Portal round PendingRead, held by a row of its
        // own where s_portalHeld.
        private static string[] s_suspendingRows;
        private static bool s_portalHeld;
        private static readonly List<string> s_readsStarted = new();
        private static TransitionStarter s_start;
        private static StateUpdater<bool> s_setReads;
        private static ComponentFiber s_sliced;
        private static VisualElement s_secondTarget;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            FiberStrictMode.Enabled = false;
            (s_target, s_refusals, s_resource, s_suspendingRows, s_portalHeld) =
                (new VisualElement(), 0, new VelvetTaskCompletionSource<string>(), new[] { "a" }, false);
            (s_otherList, s_written, s_rowRead, s_renderedInside, s_rowRenders, s_scrollTargets) =
                (null, null, null, null, 0, new[] { 49, 50 });
            s_readsStarted.Clear();
            s_secondTarget = new VisualElement();
            s_rowsSeenByRow = null;
            s_rowElementsSeenByRow = null;
            s_rowsSeenInRender = null;
            s_kicksServed = 0;
            s_onKick = null;
        }

        [Component]
        private static VNode ComponentRow(string item) => V.Div(name: item, className: "row");

        [Component(Compiler = false)]
        private static VNode PortalComponentRow(string item) => V.Portal(s_target, new VNode[] { V.Label(text: item, name: item) });

        [Component(Compiler = false)]
        private static VNode PendingRead() => V.Label(name: "pending", text: Hooks.Use(_ => s_resource.Task));

        [Component(Compiler = false)]
        private static VNode SuspendingPortalListHost()
        {
            return V.VirtualList(
                items: s_suspendingRows,
                keySelector: item => item,
                itemHeight: 10f,
                renderer: item => item == "c" ? V.Component(ComponentRow, item, key: item)
                    : item == "plain" ? V.Div(name: item, className: "row")
                    : s_portalHeld ? V.Div(name: item, className: "row", children: new VNode[] { SuspendingPortal() })
                    : SuspendingPortal(),
                overscan: 0);
        }

        [Component(Compiler = false)]
        private static VNode ReadingRow(string item)
        {
            var read = Hooks.Use(_ =>
            {
                s_readsStarted.Add(item);
                return s_resource.Task;
            });
            return V.Div(name: item, className: "row", children: new VNode[] { V.Label(text: read) });
        }

        [Component(Compiler = false)]
        private static VNode RowAroundAReader(string item)
            => V.Div(name: item, className: "row", children: new VNode[] { V.Component(PendingRead) });

        private static VNode ListOfReaders(float itemHeight = 10f) => V.VirtualList(
            items: s_suspendingRows,
            keySelector: item => item,
            itemHeight: itemHeight,
            renderer: item => item == "plain" ? V.Div(name: item, className: "row")
                : item == "around" ? V.Component(RowAroundAReader, item, key: item)
                : V.Component(ReadingRow, item, key: item),
            overscan: 0,
            key: "list");

        [Component(Compiler = false)]
        private static VNode ListOfReadersHost() => ListOfReaders();

        [Component]
        private static VNode CompiledListOfReadersHost()
        {
            var (itemHeight, _) = Hooks.UseState(10f);
            return ListOfReaders(itemHeight);
        }

        [Component(Compiler = false)]
        private static VNode ReadsForever(bool reads)
        {
            Hooks.Use(_ => reads ? new VelvetTaskCompletionSource<int>().Task : VelvetTask.FromResult(0), reads);
            return V.Label();
        }

        [Component(Compiler = false)]
        private static VNode ListOfReadersBesideATransition()
        {
            var (reads, setReads) = Hooks.UseState(false);
            (_, s_start) = Hooks.UseTransition();
            s_setReads = setReads;
            return V.Div(children: new VNode[] { ListOfReaders(), V.Component(ReadsForever, reads, key: "reads") });
        }

        private sealed record StartedRead(string Name, bool Reads);

        [Component(Compiler = false)]
        private static VNode StartsARead(StartedRead props)
        {
            Hooks.Use(_ =>
            {
                if (!props.Reads) return VelvetTask.FromResult("");
                s_readsStarted.Add(props.Name);
                return s_resource.Task;
            }, props.Reads);
            return V.Label();
        }

        [Component(Compiler = false)]
        private static VNode RowAroundAStartedRead(bool reads) => V.Div(className: "row", children: new VNode[]
        {
            V.Component(StartsARead, new StartedRead("row", reads)),
        });

        [Component(Compiler = false)]
        private static VNode ThrowsOnce(bool throws) => throws ? throw new InvalidOperationException("thrown") : V.Label();

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode CatchesWhatThrows(bool throws)
        {
            Hooks.UseFallback(static _ => V.Label());
            return V.Component(ThrowsOnce, throws);
        }

        // Two of the rows are Portals, since a component among them would leave the render in one slice.
        [Component(Compiler = false)]
        private static VNode SlicedHostOfAList()
        {
            s_sliced = FiberAmbientStack.Current;
            var (reads, setReads) = Hooks.UseState(false);
            (_, s_start) = Hooks.UseTransition();
            s_setReads = setReads;
            var rows = new VNode[41];
            for (var i = 0; i < rows.Length; i++) rows[i] = V.Label(text: "row-" + i + reads);
            rows[20] = V.VirtualList(new[] { "a" }, item => item, itemHeight: 10f,
                renderer: item => V.Component(RowAroundAStartedRead, reads, key: item), overscan: 0);
            rows[25] = V.Portal(s_target, new VNode[] { V.Component(CatchesWhatThrows, reads) });
            rows[30] = V.Portal(s_secondTarget, new VNode[] { V.Component(StartsARead, new StartedRead("behind", reads)) });
            return V.Fragment(children: rows);
        }

        private static VNode SuspendingPortal() => V.Portal(s_target, new VNode[] { V.Component(PendingRead) });

        private ScrollView List => _root.Q<ScrollView>();

        [Test]
        public void Given_APortalRowAheadOfAComponentRowThatRendersAPortalToTheSameTarget_When_AScrollBringsThemIntoTheRange_Then_TheirChildrenMountInTheRowsOrder()
        {
            // Arrange — the list renders no range until a scroll asks for one.
            using var mounted = V.Mount(_root, V.Div(children: new VNode[]
            {
                V.VirtualList(
                    items: new[] { "b", "c" },
                    keySelector: item => item,
                    itemHeight: 10f,
                    renderer: item => item == "c"
                        ? V.Component(PortalComponentRow, item, key: item)
                        : V.Portal(s_target, new VNode[] { V.Label(text: item, name: item) }),
                    overscan: 0),
            }));
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[List];

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            Assert.That(string.Join(",", s_target.Children().Select(child => child.name)), Is.EqualTo("b,c"));
        }

        [Test]
        public void Given_ARangeThatFailedAfterBuildingARowHoldingAPortal_When_TheRangeIsRenderedAgain_Then_ThePortalsChildrenMountOnce()
        {
            // Arrange — the renderer refuses "b" once, after "a" has been built around a Portal.
            s_refusals = 1;
            using var mounted = V.Mount(_root, V.Div(children: new VNode[]
            {
                V.VirtualList(
                    items: new[] { "a", "b" },
                    keySelector: item => item,
                    itemHeight: 10f,
                    renderer: item => item == "b" && s_refusals-- > 0
                        ? throw new InvalidOperationException("row refused")
                        : item == "a"
                            ? V.Div(name: item, children: new VNode[] { V.Portal(s_target, new VNode[] { V.Label(text: item) }) })
                            : V.Div(name: item),
                    overscan: 0),
            }));
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[List];
            try
            {
                controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);
            }
            catch (InvalidOperationException)
            {
            }

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            Assert.That(s_target.childCount, Is.EqualTo(1));
        }

        // Shows the first row alone, a plain one, as a one-row viewport at the top does.
        private (MountedTree Mounted, FiberVirtualListController Controller) MountShowingThePlainRow(params string[] rows)
        {
            return MountShowingThePlainRow(V.Component(SuspendingPortalListHost, key: "host"), rows);
        }

        private (MountedTree Mounted, FiberVirtualListController Controller) MountShowingThePlainRow(VNode host, params string[] rows)
        {
            s_suspendingRows = rows;
            var mounted = V.Mount(_root, host);
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[List];
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 10f);
            return (mounted, controller);
        }

        private string RowNames
            => string.Join(",", List.contentContainer.ElementAt(1).Query<VisualElement>(className: "row").ToList().Select(row => row.name));

        // Where the scroller and the viewport stand, which a render of the list's host reads its range from.
        private void ScrollerAt(FiberVirtualListController controller, float value, float viewportHeight)
        {
            List.verticalScroller.highValue = 1000f;
            List.verticalScroller.value = value;
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(controller, viewportHeight);
        }

        [Test]
        public void Given_APortalRowWhoseChildSuspends_When_AScrollBringsThemIntoTheRange_Then_TheRowsShownBeforeStay()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            var (mounted, controller) = MountShowingThePlainRow("plain", "a");

            // Act
            controller.UpdateVisibleRange(scrollY: 10f, viewportHeight: 200f);

            // Assert
            Assert.That(RowNames, Is.EqualTo("plain"));
            mounted.Dispose();
        }

        [Test]
        public void Given_APortalRowWhoseChildSuspendsAheadOfAComponentRow_When_AScrollBringsThemIntoTheRange_Then_TheRowsShownBeforeStay()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            var (mounted, controller) = MountShowingThePlainRow("plain", "b", "c");

            // Act
            controller.UpdateVisibleRange(scrollY: 10f, viewportHeight: 200f);

            // Assert
            Assert.That(RowNames, Is.EqualTo("plain"));
            mounted.Dispose();
        }

        [Test]
        public void Given_ARowHoldingAPortalWhoseChildSuspendsAheadOfAComponentRow_When_AScrollBringsThemIntoTheRange_Then_TheRowsShownBeforeStay()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalHeld = true;
            var (mounted, controller) = MountShowingThePlainRow("plain", "b", "c");

            // Act
            controller.UpdateVisibleRange(scrollY: 10f, viewportHeight: 200f);

            // Assert
            Assert.That(RowNames, Is.EqualTo("plain"));
            mounted.Dispose();
        }

        // GREEN_ON_BASE(characterization): the base ends with the range the scroll asked for as well.
        [Test]
        public void Given_AScrollThatSuspendedInAPortalRow_When_TheReadSettles_Then_TheRangeItAskedForIsShown()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            s_portalHeld = true;
            var (mounted, controller) = MountShowingThePlainRow("plain", "b", "c");
            ScrollerAt(controller, value: 10f, viewportHeight: 200f);
            controller.UpdateVisibleRange(scrollY: 10f, viewportHeight: 200f);

            // Act
            s_resource.TrySetResult("read");
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(RowNames, Is.EqualTo("b,c"));
            mounted.Dispose();
        }

        // GREEN_ON_BASE(characterization): the base stops the range at the row; naming the reader as the owner in FiberRenderer.GivesTheWaveUp reddens it.
        [TestCase(true)]
        [TestCase(false)]
        public void Given_AScrollThatBroughtInARowWhoseChildReads_When_TheReadSettles_Then_TheRangeItAskedForIsShown(bool compiled)
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            var (mounted, controller) = MountShowingThePlainRow(compiled
                ? V.Component(CompiledListOfReadersHost, key: "host")
                : V.Component(ListOfReadersHost, key: "host"), "plain", "around");
            ScrollerAt(controller, value: 10f, viewportHeight: 200f);
            controller.UpdateVisibleRange(scrollY: 10f, viewportHeight: 200f);

            // Act
            s_resource.TrySetResult("read");
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(RowNames, Is.EqualTo("around"));
            mounted.Dispose();
        }

        [Test]
        public void Given_RowsThatRead_When_AScrollBringsThemIntoTheRange_Then_TheReadOfEachStarts()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            var (mounted, controller) = MountShowingThePlainRow(V.Component(ListOfReadersHost, key: "host"), "plain", "a", "b");

            // Act
            controller.UpdateVisibleRange(scrollY: 10f, viewportHeight: 200f);

            // Assert
            Assert.That(string.Join(",", s_readsStarted), Is.EqualTo("a,b"));
            mounted.Dispose();
        }

        [Test]
        public void Given_ARowWhoseChildReadsInALaterSlice_When_ABoundaryBehindTheListCatches_Then_TheReadBehindBothStarts()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(SlicedHostOfAList, key: "host"));
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[List];
            ScrollerAt(controller, value: 0f, viewportHeight: 10f);
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 10f);
            s_start.Invoke(() => s_setReads.Invoke(true));
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_sliced.FlushStateWithTinyBudgetForTest();
            for (var slices = 0; slices < 100 && s_sliced.HasPendingReconcileWorkForTest(); slices++)
            {
                FiberWorkLoop.ContinueReconcile(s_sliced);
            }

            // Assert
            Assert.That(string.Join(",", s_readsStarted), Is.EqualTo("row,behind"));
        }

        [Test]
        public void Given_AListWhoseOwnersTransitionWaitsForARead_When_ARowAScrollBroughtInSettles_Then_TheRangeIsShown()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            var (mounted, controller) = MountShowingThePlainRow(
                V.Component(ListOfReadersBesideATransition, key: "host"), "plain", "a");
            s_start.Invoke(() => s_setReads.Invoke(true));
            mounted.FlushStateForTest();
            mounted.FlushStateForTest();
            ScrollerAt(controller, value: 10f, viewportHeight: 200f);
            controller.UpdateVisibleRange(scrollY: 10f, viewportHeight: 200f);

            // Act
            s_resource.TrySetResult("read");
            mounted.FlushStateForTest();

            // Assert
            Assert.That(RowNames, Is.EqualTo("a"));
            mounted.Dispose();
        }

        [Test]
        public void Given_VirtualListRowsThatArePortalsAroundAComponentRow_When_AScrollBringsThemIntoTheRange_Then_TheirChildrenMountInTheTarget()
        {
            // Arrange — the list renders no range until a scroll asks for one. "c" is a Component, whose render
            // outside a pass is a top-level pass of its own.
            using var mounted = V.Mount(_root, V.Div(children: new VNode[]
            {
                V.VirtualList(
                    items: new[] { "a", "b", "c", "d" },
                    keySelector: item => item,
                    itemHeight: 10f,
                    renderer: item => item switch
                    {
                        "b" or "d" => V.Portal(s_target, new VNode[] { V.Label(text: item, name: item) }),
                        "c" => V.Component(ComponentRow, item, key: item),
                        _ => V.Div(name: item),
                    },
                    overscan: 0),
            }));
            var controller = mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[List];

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 200f);

            // Assert
            Assert.That(string.Join(",", s_target.Children().Select(child => child.name)), Is.EqualTo("b,d"));
        }

        private static Ref<VirtualListHandle> s_otherList;
        private static string s_written;
        private static string s_rowRead;
        private static string s_renderedInside;
        private static int s_rowRenders;
        private static int[] s_scrollTargets;

        // A list of another root, 100 items 50 tall, mounted on a panel so that a scroller's change reaches it, with the
        // 200-tall viewport its GeometryChangedEvent would record. Item 50's row records what it read where it rendered.
        private static MountedTree MountAnotherRootsList(HeadlessEditorPanelHost host)
        {
            s_otherList = new Ref<VirtualListHandle>();
            var items = Enumerable.Range(0, 100).Select(i => "item-" + i).ToArray();
            var mounted = V.Mount(host.Root, V.VirtualList(items, item => item, itemHeight: 50f, renderer: item =>
            {
                if (item == "item-50")
                {
                    s_rowRenders++;
                    s_rowRead = s_written;
                }
                return V.Label(text: item);
            }, overscan: 0, listRef: s_otherList));
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[host.Root.Q<ScrollView>()], 200f);
            s_written = "before the owner's commit";
            return mounted;
        }

        // Scrolls the other root's list to each target, items 49 and 50 unless a case sets others, the last one item 50,
        // from inside its own walk, and writes in its layout effect.
        [Component]
        private static VNode ScrollsAnotherRootsList()
        {
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                s_written = "written by the owner's commit";
                return null;
            }), Array.Empty<object>());
            return V.ScrollView(onCreated: _ =>
            {
                foreach (var target in s_scrollTargets) s_otherList.Current.ScrollToItem(target, VirtualListAlign.Start);
                s_renderedInside = "renders:" + s_rowRenders;
            });
        }

        [Test]
        public void Given_AnotherRootsListScrolledFromAWalk_When_TheScrollReturns_Then_ItsRowHasNotRendered()
        {
            // Arrange
            using var host = new HeadlessEditorPanelHost();
            using var other = MountAnotherRootsList(host);

            // Act
            using var owner = V.Mount(new VisualElement(), V.Component(ScrollsAnotherRootsList));

            // Assert
            Assert.That(s_renderedInside, Is.EqualTo("renders:0"));
        }

        [Test]
        public void Given_AnotherRootsListScrolledFromAWalk_When_TheOwnersMountReturns_Then_ItsRowHasRenderedReadingTheOwnersCommit()
        {
            // Arrange
            using var host = new HeadlessEditorPanelHost();
            using var other = MountAnotherRootsList(host);

            // Act
            using var owner = V.Mount(new VisualElement(), V.Component(ScrollsAnotherRootsList));

            // Assert — null where the row never rendered.
            Assert.That(s_rowRead, Is.EqualTo("written by the owner's commit"));
        }

        private static string s_rowsSeenInLayout;
        private static StateUpdater<int> s_setVersion;
        private static ScrollView s_ownList;

        // Renders a list whose items change with its version, and reads the list's rows in its layout effect.
        [Component]
        private static VNode ListHostReadingItsRows()
        {
            var (version, setVersion) = Hooks.UseState(0);
            s_setVersion = setVersion;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                s_rowsSeenInLayout = s_ownList == null
                    ? null
                    : string.Join(",", s_ownList.contentContainer.ElementAt(1).Children().Cast<Label>().Select(row => row.text));
                return null;
            }), new object[] { version });
            return V.VirtualList(new[] { "a" + version, "b" + version }, item => item, itemHeight: 50f,
                renderer: item => V.Label(text: item), overscan: 0);
        }

        // GREEN_ON_BASE(characterization): the base renders the range of a list its host renders again inside that render.
        // Holding a range asked for from outside that render leaves this one as it was.
        [Test]
        public void Given_AListItsHostRendersAgainWithAViewport_When_TheHostsLayoutEffectRuns_Then_ItReadsTheNewRows()
        {
            // Arrange
            s_ownList = null;
            using var mounted = V.Mount(_root, V.Component(ListHostReadingItsRows, key: "host"));
            s_ownList = List;
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[List], 200f);
            s_setVersion.Invoke(1);

            // Act
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_rowsSeenInLayout, Is.EqualTo("a1,b1"));
        }

        private static string s_rowsSeenByRow;
        private static VisualElement[] s_rowElementsSeenByRow;

        // Reads the rows standing in its list's visible container in its layout effect.
        [Component]
        private static VNode RowReadingItsContainerRows(string item)
        {
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                s_rowElementsSeenByRow = s_ownList?.contentContainer.ElementAt(1).Children().ToArray();
                s_rowsSeenByRow = s_ownList == null
                    ? null
                    : string.Join(",", s_ownList.contentContainer.ElementAt(1).Query<Label>().ToList().Select(row => row.text));
                return null;
            }), Array.Empty<object>());
            return V.Label(name: item, text: item);
        }

        // Renders a list whose items change with its version, each item a row that reads its container as it mounts.
        [Component]
        private static VNode ListHostWithRowsReadingTheirContainer()
        {
            var (version, setVersion) = Hooks.UseState(0);
            s_setVersion = setVersion;
            return V.VirtualList(new[] { "a" + version, "b" + version }, item => item, itemHeight: 50f,
                renderer: item => V.Component<string>(RowReadingItsContainerRows, item, key: item), overscan: 0);
        }

        // GREEN_ON_BASE(characterization): the base already places a re-rendered list's new rows before a new row's layout effect reads its container.
        [Test]
        public void Given_AListItsHostRendersAgainWithAViewport_When_ANewRowsLayoutEffectRuns_Then_ItReadsTheNewRows()
        {
            // Arrange
            s_ownList = null;
            using var mounted = V.Mount(_root, V.Component(ListHostWithRowsReadingTheirContainer, key: "host"));
            s_ownList = List;
            SetViewport(mounted, List, 200f);
            s_setVersion.Invoke(1);

            // Act
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_rowsSeenByRow, Is.EqualTo("a1,b1"));
        }

        private static string s_rowsSeenInRender;

        // Reads the rows standing in its list's visible container as it renders.
        [Component]
        private static VNode RenderReadingListRows(int version)
        {
            s_rowsSeenInRender = s_ownList == null
                ? null
                : string.Join(",", s_ownList.contentContainer.ElementAt(1).Children().Cast<Label>().Select(row => row.text));
            return V.Label(text: version.ToString());
        }

        // Renders a list whose items change with its version, and after it a component that reads the list's rows.
        [Component]
        private static VNode ListHostWithAReaderAfterTheList()
        {
            var (version, setVersion) = Hooks.UseState(0);
            s_setVersion = setVersion;
            return V.Div(children: new VNode[]
            {
                V.VirtualList(new[] { "a" + version, "b" + version }, item => item, itemHeight: 50f,
                    renderer: item => V.Label(name: item, text: item), overscan: 0),
                V.Component<int>(RenderReadingListRows, version, key: "reader"),
            });
        }

        [Test]
        public void Given_AListItsHostRendersAgain_When_AComponentAfterTheListRenders_Then_ItReadsTheRowsStillShown()
        {
            // Arrange
            s_ownList = null;
            using var mounted = V.Mount(_root, V.Component(ListHostWithAReaderAfterTheList, key: "host"));
            s_ownList = List;
            SetViewport(mounted, List, 200f);
            s_setVersion.Invoke(1);
            mounted.FlushStateForTest();
            s_setVersion.Invoke(2);

            // Act
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_rowsSeenInRender, Is.EqualTo("a1,b1"));
        }

        [Component]
        private static VNode ListHostThatEmptiesBeforeAReader()
        {
            var (version, setVersion) = Hooks.UseState(0);
            s_setVersion = setVersion;
            return V.Div(children: new VNode[]
            {
                V.VirtualList(version < 2 ? new[] { "a" + version, "b" + version } : Array.Empty<string>(), item => item,
                    itemHeight: 50f, renderer: item => V.Label(name: item, text: item), overscan: 0),
                V.Component<int>(RenderReadingListRows, version, key: "reader"),
            });
        }

        [Test]
        public void Given_AListItsHostRendersEmpty_When_AComponentAfterTheListRenders_Then_ItReadsTheRowsStillShown()
        {
            // Arrange
            s_ownList = null;
            using var mounted = V.Mount(_root, V.Component(ListHostThatEmptiesBeforeAReader, key: "host"));
            s_ownList = List;
            SetViewport(mounted, List, 200f);
            s_setVersion.Invoke(1);
            mounted.FlushStateForTest();
            s_setVersion.Invoke(2);

            // Act
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_rowsSeenInRender, Is.EqualTo("a1,b1"));
        }

        private static VNode[] ListWithRowsReadingTheirContainer(int version)
            => new VNode[]
            {
                V.VirtualList(new[] { "a" + version, "b" + version }, item => item, itemHeight: 50f,
                    renderer: item => V.Component<string>(RowReadingItsContainerRows, item, key: item), overscan: 0),
            };

        // A bare Reconcile records its writes with no wave to hold the rows' effects back. The rows are compared as
        // elements, since a row's own label is not under it yet as its layout effect runs.
        // GREEN_ON_BASE(characterization): the base places a list's new rows at once, ahead of their layout effects.
        [Test]
        public void Given_APassOutsideAWave_When_ANewRowsLayoutEffectRuns_Then_ItFindsTheNewRowsInTheList()
        {
            // Arrange
            s_ownList = null;
            using var reconciler = HostReconciler.Create();
            var empty = ListWithRowsReadingTheirContainer(0);
            reconciler.Reconcile(_root, Array.Empty<VNode>(), empty);
            s_ownList = List;
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(reconciler.HostContext().Host.Elements.VirtualListControllers[List], 200f);
            var first = ListWithRowsReadingTheirContainer(1);
            reconciler.Reconcile(_root, empty, first);

            // Act
            reconciler.Reconcile(_root, first, ListWithRowsReadingTheirContainer(2));

            // Assert
            Assert.That(s_rowElementsSeenByRow, Is.EqualTo(List.contentContainer.ElementAt(1).Children().ToArray()));
        }

        // GREEN_ON_BASE(characterization): the base renders each scroll's range where the scroll is made, so nothing
        // waits to be counted against the nested-update limit.
        [Test]
        public void Given_AnotherRootsListScrolledMoreTimesThanTheNestedUpdateLimitFromAWalk_When_TheOwnersMountReturns_Then_NothingIsThrown()
        {
            // Arrange — sixty scrolls, each to a further item, then item 50.
            using var host = new HeadlessEditorPanelHost();
            using var other = MountAnotherRootsList(host);
            s_scrollTargets = Enumerable.Range(1, 60).Append(50).ToArray();
            Exception thrown = null;

            // Act
            try
            {
                using var owner = V.Mount(new VisualElement(), V.Component(ScrollsAnotherRootsList));
            }
            catch (Exception exception)
            {
                thrown = exception;
            }

            // Assert
            Assert.That(thrown, Is.Null);
        }

        private static void SetViewport(MountedTree mounted, ScrollView scrollView, float height)
            => typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView], height);

        private static FiberVirtualListController ControllerOf(MountedTree mounted, ScrollView scrollView)
            => mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView];

        private static readonly string[] HundredItems = Enumerable.Range(0, 100).Select(i => "item-" + i).ToArray();

        private static Ref<VirtualListHandle> s_ownListRef;
        private static StateUpdater<int> s_setCount;

        // Appends items as its count grows, and scrolls the last of them to the viewport's end in its layout effect.
        [Component]
        private static VNode AppendsAndScrollsToItsLastItem()
        {
            var (count, setCount) = Hooks.UseState(3);
            s_setCount = setCount;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (count > 3) s_ownListRef.Current.ScrollToItem(count - 1, VirtualListAlign.End);
                return null;
            }), new object[] { count });
            return V.VirtualList(HundredItems.Take(count).ToArray(), item => item, itemHeight: 50f,
                renderer: item => V.Label(text: item), overscan: 0, listRef: s_ownListRef);
        }

        // GREEN_ON_BASE(characterization): the base runs the scroll's callback where the scroller changes, target kept.
        // Holding the whole callback instead would replay it as a scroll the list did not make, cancelling the target.
        [Test]
        public void Given_AHostThatAppendsAndScrollsToItsLastItemInALayoutEffect_When_TheContentIsNextLaidOut_Then_TheListReachesThatItem()
        {
            // Arrange — on a panel, so that the scroller's change reaches the list. The scroller's range is the one the
            // content's last layout left, short of the ten items the drain's render appends.
            using var host = new HeadlessEditorPanelHost();
            s_ownListRef = new Ref<VirtualListHandle>();
            using var mounted = V.Mount(host.Root, V.Component(AppendsAndScrollsToItsLastItem));
            var scrollView = host.Root.Q<ScrollView>();
            SetViewport(mounted, scrollView, 200f);
            scrollView.verticalScroller.highValue = 100f;
            s_setCount.Invoke(10);
            mounted.DrainForTest();

            // Act
            scrollView.verticalScroller.highValue = 300f;
            using var evt = GeometryChangedEvent.GetPooled(UnityEngine.Rect.zero, UnityEngine.Rect.zero);
            scrollView.contentContainer.SimulateEvent(evt);

            // Assert
            Assert.That(scrollView.verticalScroller.value, Is.EqualTo(300f));
        }

        // Sets its own state once from its layout effect, as a row measuring itself does.
        [Component]
        private static VNode SetsItsStateOnMount(string item)
        {
            var (tick, setTick) = Hooks.UseState(0);
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick == 0) setTick.Invoke(1);
                return null;
            }), Array.Empty<object>());
            return V.Label(name: item, text: item + ":" + tick);
        }

        // React renders an update a layout effect makes where the commit ends, whatever else is waiting then.
        [Test]
        public void Given_ARowWhoseLayoutEffectSetsItsState_When_AScrollRendersTheRow_Then_TheUpdateHasRenderedWhenTheScrollReturns()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.VirtualList(HundredItems, item => item, itemHeight: 50f,
                renderer: item => V.Component<string>(SetsItsStateOnMount, item, key: item), overscan: 0));
            var scrollView = _root.Q<ScrollView>();
            SetViewport(mounted, scrollView, 200f);

            // Act
            ControllerOf(mounted, scrollView).UpdateVisibleRange(2500f, 200f);

            // Assert — null where the row did not render
            Assert.That(_root.Q<Label>("item-50")?.text, Is.EqualTo("item-50:1"));
        }

        [Component]
        private static VNode ThrowsFromItsLayoutEffect(string item)
        {
            Hooks.UseLayoutEffect((Func<Action>)(() => throw new InvalidOperationException("row " + item)),
                Array.Empty<object>());
            return V.Label(name: item, text: item);
        }

        // GREEN_ON_BASE(characterization): the base rendered the fallback where the range's commit ended, as this does.
        // FiberEffects.CommitStrandedLayoutWork renders the errors a commit captured once that commit is over, and the
        // range calls it as it returns.
        [Test]
        public void Given_ARowWhoseLayoutEffectThrowsIntoItsOwnBoundary_When_AScrollRendersTheRow_Then_TheFallbackIsShownWhenTheScrollReturns()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.VirtualList(HundredItems, item => item, itemHeight: 50f,
                renderer: item => V.ErrorBoundary(_ => V.Label(name: "fallback-" + item, text: "fallback"),
                    new VNode[] { V.Component<string>(ThrowsFromItsLayoutEffect, item, key: "row") }, key: item),
                overscan: 0), CaughtErrors.Unlogged);
            var scrollView = _root.Q<ScrollView>();
            SetViewport(mounted, scrollView, 200f);

            // Act
            ControllerOf(mounted, scrollView).UpdateVisibleRange(2500f, 200f);

            // Assert
            Assert.That(_root.Q<Label>("fallback-item-50"), Is.Not.Null);
        }

        private sealed class Count : Store<int>
        {
            public Count() : base(0) { }

            public void Set(int value) => SetState(_ => value);

            protected override void ResetCore() => SetState(_ => 0);
        }

        private static Count s_count;
        private static int s_countRead;
        private static bool s_rowThrowsOnce;

        // What leaves an entry here: a handle factory's exception reaches the root instead.
        private static BoundaryCaughtSignal Escape()
            => new(null, Array.Empty<VNode>(), null, new InvalidOperationException("render failed"),
                new ErrorInfo(string.Empty));

        [Component]
        private static VNode ThrowsOnceAsItRenders(string item)
        {
            if (s_rowThrowsOnce)
            {
                s_rowThrowsOnce = false;
                throw Escape();
            }
            return V.Label(name: item, text: item);
        }

        [Component]
        private static VNode ReadsTheCountBesideAList()
        {
            s_countRead = Hooks.UseStore(s_count, value => value);
            return V.VirtualList(HundredItems, item => item, itemHeight: 50f,
                renderer: item => V.Component<string>(ThrowsOnceAsItRenders, item, key: item), overscan: 0);
        }

        // GREEN_ON_BASE(refactor): the row's exception now leaves its render, since a handle factory's reaches the root.
        // The store's change leaves the reader's root owing the sync lane, and the scroll's entry, which a row's throw
        // leaves, ends without flushing it; the next root's entry to end does.
        [Test]
        public void Given_AStoreReaderWhoseScrollThrewOutOfItsRange_When_AnotherRootsClickEnds_Then_TheReaderHasRenderedTheChange()
        {
            // Arrange
            s_count = new Count();
            s_rowThrowsOnce = false;
            using var mounted = V.Mount(_root, V.Component(ReadsTheCountBesideAList));
            mounted.FlushEffectsForTest();
            var scrollView = _root.Q<ScrollView>();
            SetViewport(mounted, scrollView, 200f);
            var other = new VisualElement();
            using var idle = V.Mount(other, V.Button(name: "idle", onClick: () => { }));
            s_count.Set(1);
            s_rowThrowsOnce = true;
            try
            {
                ControllerOf(mounted, scrollView).UpdateVisibleRange(2500f, 200f);
            }
            catch (BoundaryCaughtSignal)
            {
            }

            // Act
            other.Q<Button>("idle").SimulateClick();

            // Assert
            Assert.That(s_countRead, Is.EqualTo(1));
        }

        [Component]
        private static VNode EffectChild()
        {
            Hooks.UseEffect(() => (Action)null, Array.Empty<object>());
            return V.Label(text: "child");
        }

        [Component]
        private static VNode FailsFromItsEffect()
        {
            Hooks.UseEffect((Func<Action>)(() => throw new InvalidOperationException("effect failed")), Array.Empty<object>());
            return V.Label(text: "child");
        }

        private static StateUpdater<int> s_setScrollThrower;
        private static StateUpdater<int> s_setSiblingThrower;

        [Component]
        private static VNode ScrollsItsList(bool childsEffectFails)
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setScrollThrower = setTick;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick > 0) s_ownListRef.Current.ScrollToItem(50, VirtualListAlign.Start);
                return null;
            }), new object[] { tick });
            var list = V.VirtualList(HundredItems, item => item, itemHeight: 50f,
                renderer: item => V.Label(name: item, text: item), overscan: 0, listRef: s_ownListRef, key: "list");
            var child = childsEffectFails
                ? V.ErrorBoundary(_ => V.Label(text: "fallback"), new VNode[] { V.Component(FailsFromItsEffect) }, key: "child")
                : V.Component(EffectChild, key: "child");
            return V.Div(children: tick > 0 ? new VNode[] { child, list } : new VNode[] { list });
        }

        private static StateUpdater<int> s_kick;
        private static int s_kicksServed;
        private static Action s_onKick;

        // Rendered after the scroller in the drain's pass, whose commit still runs as the exception leaves the drain. A
        // render that throws leaves nothing of its own queued, so it queues itself again through the kicker.
        [Component]
        private static VNode ThrowsOnEveryUpdate()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setSiblingThrower = setTick;
            if (tick > 0)
            {
                s_kick.Invoke(s_kicksServed + 1);
                throw Escape();
            }
            return V.Label(text: "thrower");
        }

        // Each kick it renders updates the thrower once, in the drain after the one the thrower's render threw in.
        [Component]
        private static VNode Kicker()
        {
            var (kicks, setKicks) = Hooks.UseState(0);
            s_kick = setKicks;
            if (kicks > s_kicksServed)
            {
                s_kicksServed = kicks;
                if (s_onKick != null) s_onKick();
                else s_setSiblingThrower.Invoke(value => value + 1);
            }
            return V.Label(text: "kicker");
        }

        private static StateUpdater<int> s_setStepper;

        // Scrolls its list to the twentieth item past the last one on every update it commits.
        [Component]
        private static VNode ScrollsTwentyItemsFurtherEachUpdate()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setStepper = setTick;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick > 0) s_ownListRef.Current.ScrollToItem(20 * tick, VirtualListAlign.Start);
                return null;
            }), new object[] { tick });
            return V.VirtualList(HundredItems, item => item, itemHeight: 50f,
                renderer: item => V.Label(name: item, text: item), overscan: 0, listRef: s_ownListRef, key: "list");
        }

        // Three drains in a row, each committing a scroll to item 20, 40 and then 60 while the thrower beside the list
        // throws, with no panel pass between them: the third reaches the bound.
        private static MountedTree ThreeThrowingDrainsThatEachScroll(HeadlessEditorPanelHost host)
        {
            s_ownListRef = new Ref<VirtualListHandle>();
            s_onKick = () =>
            {
                s_setStepper.Invoke(value => value + 1);
                s_setSiblingThrower.Invoke(value => value + 1);
            };
            var mounted = V.Mount(host.Root, V.Div(children: new VNode[]
            {
                V.Component(ScrollsTwentyItemsFurtherEachUpdate, key: "stepper"),
                V.Component(ThrowsOnEveryUpdate, key: "thrower"),
                V.Component(Kicker, key: "kicker"),
            }));
            var scrollView = host.Root.Q<ScrollView>();
            SetViewport(mounted, scrollView, 200f);
            scrollView.verticalScroller.highValue = 4800f;
            var scheduler = mounted.GetSchedulerForTest();
            s_setStepper.Invoke(1);
            s_setSiblingThrower.Invoke(1);
            for (var i = 0; i < 3; i++)
            {
                try
                {
                    scheduler.DrainImmediateForTest();
                }
                catch (BoundaryCaughtSignal)
                {
                }
            }
            return mounted;
        }

        private static void RunAPanelPass(HeadlessEditorPanelHost host)
        {
            try
            {
                EditorPanelTestHelpers.DriveSchedulerOnce(host.Panel);
            }
            catch (TargetInvocationException)
            {
            }
        }

        // GREEN_ON_BASE(characterization): the base hands no droppable range on once the bound is reached.
        // Taking out RunInNextFrame's return for droppable work at the bound reddens this.
        [Test]
        public void Given_ARangeAskedForByTheDrainThatReachesTheBound_When_ThePanelRunsAPass_Then_ItDoesNotRender()
        {
            // Arrange — the bound drops the kicker's queued update once
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error,
                new System.Text.RegularExpressions.Regex("in a row threw"));
            using var host = new HeadlessEditorPanelHost();
            using var mounted = ThreeThrowingDrainsThatEachScroll(host);

            // Act
            RunAPanelPass(host);

            // Assert — present where the release handed the range on at the bound
            Assert.That(host.Root.Q<Label>("item-60"), Is.Null);
        }

        private static VNode ScrollerAndThrower(bool childsEffectFails)
            => V.Div(children: new VNode[]
            {
                V.Component(ScrollsItsList, childsEffectFails, key: "scroller"),
                V.Component(ThrowsOnEveryUpdate, key: "thrower"),
                V.Component(Kicker, key: "kicker"),
            });

        private static int ThrowingDrainsOf(FiberBatchScheduler scheduler)
            => (int)typeof(FiberBatchScheduler)
                .GetField("_consecutiveThrowingDrains", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(scheduler)!;

        // GREEN_ON_BASE(characterization): the base drains the root once where its drain throws after holding a range.
        // The throw is now a sibling's render rather than a handle factory, which reaches the root on the branch.
        // Here the drain that throws holds the range and leaves the child it mounted with its effect pending. Have
        // FiberExecutionContext.End leave a scheduler unmarked when its entry throws, and the release drains the root
        // again: this reddens.
        [Test]
        public void Given_ADrainThatThrowsAfterHoldingARangeOfItsOwnList_When_TheReleaseReachesTheRange_Then_ItsRootHasThrownOnce()
        {
            // Arrange — on a panel, so that the scroller's change reaches the list
            using var host = new HeadlessEditorPanelHost();
            s_ownListRef = new Ref<VirtualListHandle>();
            using var mounted = V.Mount(host.Root, ScrollerAndThrower(false));
            var scrollView = host.Root.Q<ScrollView>();
            SetViewport(mounted, scrollView, 200f);
            scrollView.verticalScroller.highValue = 4800f;
            var scheduler = mounted.GetSchedulerForTest();
            s_setScrollThrower.Invoke(1);
            s_setSiblingThrower.Invoke(1);

            // Act
            try
            {
                scheduler.DrainImmediateForTest();
            }
            catch (BoundaryCaughtSignal)
            {
            }

            // Assert — 2 where the release drained the root again
            Assert.That(ThrowingDrainsOf(scheduler), Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): the base drains the root once where its drain throws after holding a range.
        // The throw is now a sibling's render rather than a handle factory, which reaches the root on the branch.
        // Have FiberExecutionContext.End leave a scheduler unmarked when its entry throws, and the release drains the root
        // again: this reddens.
        [Test]
        public void Given_ADrainThatThrowsAfterHoldingARangeAndMountingAChildWhoseEffectFailsIntoABoundary_When_TheReleaseReachesTheRange_Then_ItsRootHasThrownOnce()
        {
            // Arrange — on a panel, so that the scroller's change reaches the list
            using var host = new HeadlessEditorPanelHost();
            s_ownListRef = new Ref<VirtualListHandle>();
            using var mounted = V.Mount(host.Root, ScrollerAndThrower(true), CaughtErrors.Unlogged);
            var scrollView = host.Root.Q<ScrollView>();
            SetViewport(mounted, scrollView, 200f);
            scrollView.verticalScroller.highValue = 4800f;
            var scheduler = mounted.GetSchedulerForTest();
            s_setScrollThrower.Invoke(1);
            s_setSiblingThrower.Invoke(1);

            // Act
            try
            {
                scheduler.DrainImmediateForTest();
            }
            catch (BoundaryCaughtSignal)
            {
            }

            // Assert — 2 where rendering the boundary's capture drained the root again
            Assert.That(ThrowingDrainsOf(scheduler), Is.EqualTo(1));
        }

        private static readonly System.Collections.Generic.List<MountedTree> s_thumbs = new();

        [TearDown]
        public void DisposeTheThumbs()
        {
            foreach (var thumb in s_thumbs) thumb.Dispose();
            s_thumbs.Clear();
        }

        // GREEN_ON_BASE(characterization): the base rendered the root where the row's ref mounted it, inside the range.
        [Test]
        public void Given_ARowRefThatMountsARoot_When_TheListScrollsOutsideEveryEntry_Then_TheRootHasRenderedWhenTheScrollReturns()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.VirtualList(HundredItems, item => item, itemHeight: 50f,
                renderer: item => V.Div(name: item, refCallback: element =>
                {
                    s_thumbs.Add(V.Mount(element, V.Label(text: "thumb")));
                    return () => { };
                }), overscan: 0));
            var scrollView = _root.Q<ScrollView>();
            SetViewport(mounted, scrollView, 200f);

            // Act
            ControllerOf(mounted, scrollView).UpdateVisibleRange(2500f, 200f);

            // Assert — -1 where the row did not render
            Assert.That(_root.Q<VisualElement>("item-50")?.childCount ?? -1, Is.EqualTo(1));
        }

        private static StateUpdater<bool> s_setScrolled;
        private static string s_rowAfterTheScroll;

        // Scrolls its own list to item 50 from its layout effect once asked, and records whether that row was in the list
        // when ScrollToItem returned.
        [Component]
        private static VNode ScrollsItsOwnList()
        {
            var (scrolled, setScrolled) = Hooks.UseState(false);
            s_setScrolled = setScrolled;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (!scrolled) return null;
                s_ownListRef.Current.ScrollToItem(50, VirtualListAlign.Start);
                s_rowAfterTheScroll = s_ownListRef.Current.Element.Q<Label>("item-50") == null ? "absent" : "present";
                return null;
            }), new object[] { scrolled });
            return V.VirtualList(HundredItems, item => item, itemHeight: 50f,
                renderer: item => V.Label(name: item, text: item), overscan: 0, listRef: s_ownListRef);
        }

        private MountedTree MountAListThatScrollsItself(HeadlessEditorPanelHost host)
        {
            s_ownListRef = new Ref<VirtualListHandle>();
            s_rowAfterTheScroll = null;
            var mounted = V.Mount(host.Root, V.Component(ScrollsItsOwnList));
            var scrollView = host.Root.Q<ScrollView>();
            SetViewport(mounted, scrollView, 200f);
            scrollView.verticalScroller.highValue = 4800f;
            s_setScrolled.Invoke(true);
            return mounted;
        }

        // React's list renders a scrollToItem made in a layout effect as a state update, once that commit has ended.
        [Test]
        public void Given_AListsOwnLayoutEffectThatScrollsIt_When_ScrollToItemReturns_Then_TheNewRowsHaveNotRendered()
        {
            // Arrange
            using var host = new HeadlessEditorPanelHost();
            using var mounted = MountAListThatScrollsItself(host);

            // Act
            mounted.DrainForTest();

            // Assert
            Assert.That(s_rowAfterTheScroll, Is.EqualTo("absent"));
        }

        // GREEN_ON_BASE(characterization): the base rendered the range where the scroll was made, inside the drain.
        // The row is in the list by the time the drain returns either way.
        [Test]
        public void Given_AListsOwnLayoutEffectThatScrollsIt_When_TheDrainReturns_Then_TheNewRowsHaveRendered()
        {
            // Arrange
            using var host = new HeadlessEditorPanelHost();
            using var mounted = MountAListThatScrollsItself(host);

            // Act
            mounted.DrainForTest();

            // Assert
            Assert.That(host.Root.Q<Label>("item-50"), Is.Not.Null);
        }

        private static readonly System.Collections.Generic.List<string> s_rangeLog = new();

        // Logs each item the list renders, and logs once item-10's row, as it is created, has scrolled the list to item 50.
        private static MountedTree MountAListWhoseRowScrollsIt(HeadlessEditorPanelHost host)
        {
            s_ownListRef = new Ref<VirtualListHandle>();
            var mounted = V.Mount(host.Root, V.VirtualList(HundredItems, item => item, itemHeight: 50f, renderer: item =>
            {
                s_rangeLog.Add(item);
                return V.TextField(name: item, onCreated: item != "item-10" ? null : _ =>
                {
                    s_ownListRef.Current.ScrollToItem(50, VirtualListAlign.Start);
                    s_rangeLog.Add("scrolled");
                });
            }, overscan: 0, listRef: s_ownListRef));
            var scrollView = host.Root.Q<ScrollView>();
            SetViewport(mounted, scrollView, 200f);
            scrollView.verticalScroller.highValue = 4800f;
            s_rangeLog.Clear();
            return mounted;
        }

        [Test]
        public void Given_ARowWhoseOnCreatedScrollsItsOwnList_When_TheRangeRenders_Then_TheSecondRangeRendersAfterTheFirstEnds()
        {
            // Arrange — on a panel, so that the scroller's change reaches the list
            using var host = new HeadlessEditorPanelHost();
            using var mounted = MountAListWhoseRowScrollsIt(host);

            // Act
            ControllerOf(mounted, host.Root.Q<ScrollView>()).UpdateVisibleRange(500f, 200f);

            // Assert
            Assert.That(string.Join(",", s_rangeLog),
                Is.EqualTo("item-10,scrolled,item-11,item-12,item-13,item-50,item-51,item-52,item-53"));
        }
    }

    /// <summary>
    /// Specifies where the ring band of a <see cref="V.VirtualList{T}"/> row stands once a range rendered from a scroll
    /// has placed the rows again: directly after its row, for a row in its slot and for one a <c>z-*</c> class
    /// relocated.
    /// </summary>
    /// <remarks>
    /// A row put back in the list has its band put beside it by its attach callback, which only a panel raises, so the
    /// fixture takes a real one. <c>ring-2</c> is realised from C#, so no stylesheet is attached.
    /// </remarks>
    [TestFixture]
    internal sealed class VirtualListRowBandPanelTests : PanelTestBase
    {
        private VisualElement MountRows(string bClasses)
        {
            _mounted = V.Mount(_window.rootVisualElement, V.VirtualList(
                items: new[] { "a", "b", "c" },
                keySelector: item => item,
                itemHeight: 10f,
                renderer: item => V.Div(name: item, className: item == "b" ? $"ring-2 {bClasses}" : "ring-2"),
                overscan: 0,
                name: "vlist",
                className: "h-[200px]"));
            ForcePanelUpdate(_window.rootVisualElement.panel);
            return _window.rootVisualElement.Q<ScrollView>("vlist").contentContainer.ElementAt(1);
        }

        private void ScrollToTheFirstTwoRows()
        {
            var scrollView = _window.rootVisualElement.Q<ScrollView>("vlist");
            _mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView].UpdateVisibleRange(scrollY: 0f, viewportHeight: 15f);
            ForcePanelUpdate(_window.rootVisualElement.panel);
        }

        // Physical index of the row's ring band less the row's own: 1 where the band stands directly after it.
        private int BandOffset(VisualElement rows, string name)
        {
            var row = _window.rootVisualElement.Q<VisualElement>(name);
            return row == null || !_mounted.Root.Reconciler.HostContext().Host.Paint.RingBindings.TryGetValue(row, out var ring)
                ? int.MinValue
                : rows.IndexOf(ring.Overlay) - rows.IndexOf(row);
        }

        // GREEN_ON_BASE(characterization): the base empties the row container and adds the rows back at its end.
        // Each band follows its row there, since the row's attach puts the band directly after it; inserting each
        // row back at its logical slot instead puts it ahead of the band the row before it left there.
        [Test]
        public void Given_RingedVirtualListRows_When_AScrollRendersTheRangeAgain_Then_TheFirstRowsBandStandsDirectlyAfterIt()
        {
            // Arrange
            var rows = MountRows("");

            // Act
            ScrollToTheFirstTwoRows();

            // Assert
            Assert.That(BandOffset(rows, "a"), Is.EqualTo(1));
        }

        [Test]
        public void Given_ARingedVirtualListRowWithAZIndex_When_AScrollRendersTheRangeAgain_Then_ItsBandStandsDirectlyAfterIt()
        {
            // Arrange
            var rows = MountRows("relative z-10");

            // Act
            ScrollToTheFirstTwoRows();

            // Assert
            Assert.That(BandOffset(rows, "b"), Is.EqualTo(1));
        }
    }
}
