using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what a time-sliced transition shows while it is parked behind its first row: a presence starts neither its
    /// exit nor its enter, a <c>V.VirtualList</c> shows the rows it showed before, and a <c>z-*</c> element painted out
    /// of its slot is laid out in it. React commits nothing of a render that has not completed.
    /// </summary>
    [TestFixture]
    internal sealed class ParkedPassHostWritesTests
    {
        private const string NeverParked = "never-parked";

        private static readonly StyleTransitionConfig s_config = new()
        {
            EnterFromClass = "test-enter-from",
            EnterToClass = "test-enter-to",
            ExitFromClass = "test-exit-from",
            ExitToClass = "test-exit-to",
            DurationSec = 0.3f,
        };

        private static ComponentFiber s_fiber;
        private static int s_version;
        private static VisualElement s_enteringContent;

        private HeadlessEditorPanelHost _host;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            s_fiber = null;
            s_version = 0;
            s_enteringContent = null;
        }

        [TearDown]
        public void TearDown()
        {
            _host?.Dispose();
            _host = null;
        }

        // Renders the next version in a transition that parks behind the first row.
        private static bool ParksOnTheNextVersion()
        {
            s_version++;
            s_fiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            s_fiber.FlushStateWithTinyBudgetForTest();
            return s_fiber.HasPendingReconcileWorkForTest();
        }

        private static VNode[] FirstAheadOfTwoRows(VNode first)
            => new[] { first, V.Div(key: "second"), V.Div(key: "third") };

        [Component(Compiler = false)]
        private static VNode LeavingPresenceRows()
        {
            s_fiber = FiberAmbientStack.Current;
            var children = s_version == 0
                ? new VNode[] { V.Motion(name: "item", key: "item", transition: s_config, enterOnMount: false) }
                : new VNode[0];
            return V.Fragment(FirstAheadOfTwoRows(
                V.Div(key: "first", children: new VNode[] { V.AnimatePresence(key: "presence", children: children) })));
        }

        // GREEN_ON_BASE(characterization): the base starts an exit where the pass that ends its child commits.
        // Have HostCommitQueue.WritePresence call write() at once and the exit reads `started` while the pass is parked.
        [Test]
        public void Given_APresenceChildATransitionRemoves_When_TheTransitionParksAndCompletes_Then_ItsExitStartsOnlyWithTheCommit()
        {
            // Arrange
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(LeavingPresenceRows));
            mounted.DrainForTest();
            var leaving = root.Q("item");
            string Exit() => leaving.ClassListContains("test-exit-from") ? "started" : "not-started";

            // Act
            var whileParked = ParksOnTheNextVersion() ? Exit() : NeverParked;
            s_fiber.DrainTimeSlicedReconcileForTest();

            // Assert
            Assert.That("parked:" + whileParked + " committed:" + Exit(),
                Is.EqualTo("parked:not-started committed:started"));
        }

        [Component(Compiler = false)]
        private static VNode EnteringPresenceRows()
        {
            s_fiber = FiberAmbientStack.Current;
            var children = s_version == 0
                ? new VNode[0]
                : new VNode[]
                {
                    V.Motion(name: "item", key: "item", transition: s_config,
                        children: new VNode[] { V.ScrollView(onCreated: element => s_enteringContent = element) }),
                };
            return V.Fragment(FirstAheadOfTwoRows(
                V.Div(key: "first", children: new VNode[] { V.AnimatePresence(key: "presence", children: children) })));
        }

        // The entering element is reached through its content, since the tree does not hold it while the pass is parked.
        // GREEN_ON_BASE(characterization): the base starts an enter where the pass that adds its child commits.
        // Have HostCommitQueue.WritePresence call write() at once and the enter reads `started` while the pass is parked.
        [Test]
        public void Given_APresenceChildATransitionAdds_When_TheTransitionParksAndCompletes_Then_ItsEnterStartsOnlyWithTheCommit()
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(), V.Component(EnteringPresenceRows));
            mounted.DrainForTest();
            string Enter() => s_enteringContent?.hierarchy.parent is not { } entering ? "never-created"
                : entering.ClassListContains("test-enter-from") ? "started" : "not-started";

            // Act
            var whileParked = ParksOnTheNextVersion() ? Enter() : NeverParked;
            s_fiber.DrainTimeSlicedReconcileForTest();

            // Assert
            Assert.That("parked:" + whileParked + " committed:" + Enter(),
                Is.EqualTo("parked:not-started committed:started"));
        }

        [Component(Compiler = false)]
        private static VNode ListRows()
        {
            s_fiber = FiberAmbientStack.Current;
            return V.Fragment(FirstAheadOfTwoRows(V.VirtualList(
                new[] { "a" + s_version, "b" + s_version }, item => item, itemHeight: 50f,
                renderer: item => V.Label(text: item), overscan: 0, key: "first")));
        }

        // GREEN_ON_BASE(characterization): the base keeps a list's rows as they were until the pass completes.
        // Have HostCommitQueue.QueueListWrite return default and the rows of version 1 leave while the pass is parked.
        [Test]
        public void Given_AVirtualListATransitionGivesNewItems_When_TheTransitionParksBehindIt_Then_ItStillShowsItsRows()
        {
            // Arrange — the list renders its first rows inside a pass, as after the geometry pass that gives it a viewport
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(ListRows));
            typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers[root.Q<ScrollView>()], 200f);
            s_version = 1;
            s_fiber.ScheduleRerenderForTest(FiberUpdatePriority.Normal);
            mounted.DrainForTest();

            // Act
            var whileParked = ParksOnTheNextVersion() ? root.DisplayedLabelTexts("|") : NeverParked;

            // Assert
            Assert.That(whileParked, Is.EqualTo("a1|b1"));
        }

        [Component(Compiler = false)]
        private static VNode RowsWithOneInFront()
        {
            s_fiber = FiberAmbientStack.Current;
            return V.Fragment(new VNode[]
            {
                V.Div(key: "first", name: "first", className: "z-10 w-[20px] h-[10px]"),
                V.Div(key: "second", className: "w-[30px] h-[10px]"),
                V.Div(key: "third", className: "w-[30px] h-[10px]"),
            });
        }

        // GREEN_ON_BASE(characterization): the base puts the layout list back in paint order behind the pass's writes.
        // Drop the RecordRealign line of HostCommitQueue.Realign and "first" is laid out where it paints, at 60.
        [Test]
        public void Given_AnInFlowChildPaintingInFrontOfItsLaterSiblings_When_ATransitionOverThemParks_Then_ItIsLaidOutInItsDeclaredPlace()
        {
            // Arrange
            VelvetStyleUtilities.AttachTo(_host.Root);
            using var mounted = V.Mount(_host.Root,
                V.Div(className: "flex flex-row w-[100px] h-[20px]", children: new VNode[] { V.Component(RowsWithOneInFront) }));
            EditorPanelTestHelpers.ForcePanelUpdate(_host.Panel);

            // Act
            var parked = ParksOnTheNextVersion();
            EditorPanelTestHelpers.ForcePanelUpdate(_host.Panel);

            // Assert — a pass that never parked reads as a place no row is laid out at
            Assert.That(parked ? _host.Root.Q("first").layout.x : -1f, Is.EqualTo(0f));
        }
    }
}
