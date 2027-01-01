using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies <c>has-[…]:</c>, structural, <c>peer-</c> and <c>checked:</c> variants against a write the application
    /// makes through a ref after the mount — a class added to a descendant or to a peer, a toggle set without notifying,
    /// a child inserted ahead of a row — which no render of the tree makes. Each holds once the schedulers of the panels
    /// involved have run, as CSS selectors match the tree as it stands after a script's change.
    /// </summary>
    internal sealed class RefWriteVariantMatchTests : PanelTestBase
    {
        private static VisualElement s_ref;
        private static StateUpdater<bool> s_setLit;
        private static VisualElement s_portalTarget;
        private static StateUpdater<bool> s_setShown;
        private EditorWindow _second;

        public override void SetUp()
        {
            base.SetUp();
            (s_ref, s_setLit, s_portalTarget, s_setShown, _second) = (null, default, null, default, null);
        }

        public override void TearDown()
        {
            try
            {
                base.TearDown();
            }
            finally
            {
                if (_second != null)
                {
                    _second.Close();
                    Object.DestroyImmediate(_second);
                }
            }
        }

        private VisualElement Root => _window.rootVisualElement;

        // The poll's first run on a panel matches whatever stands, so each case runs it once before the write it is
        // about: the write has to reach a poll that has already run.
        private static void RunScheduler(params IPanel[] panels)
        {
            foreach (var panel in panels)
            {
                EditorPanelTestHelpers.DriveSchedulerOnce(panel);
            }
        }

        private static System.Action Capture(VisualElement element)
        {
            s_ref = element;
            return () => { };
        }

        private static VNode HasOnTree()
            => V.Div(name: "holder", className: "has-[.on]:bg-mark", children: new VNode[]
            {
                V.Div(name: "leaf", refCallback: Capture),
            });

        [Component(Compiler = false)]
        private static VNode LitLeafHolder()
        {
            var (lit, setLit) = Hooks.UseState(true);
            s_setLit = setLit;
            return V.Div(name: "holder", className: "has-[.on]:bg-mark", children: new VNode[]
            {
                V.Div(name: "leaf", className: lit ? "on" : null, refCallback: Capture),
            });
        }

        [Test]
        public void Given_AHasClassElement_When_TheApplicationAddsTheClassToItsChildThroughARef_Then_ItMatchesAfterTheSchedulerRuns()
        {
            // Arrange
            _mounted = V.Mount(Root, HasOnTree());
            RunScheduler(Root.panel);

            // Act
            s_ref.AddToClassList("on");
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);

            // Assert
            Assert.That(Root.Q<VisualElement>("holder").ClassListContains("bg-mark"), Is.True);
        }

        [Test]
        public void Given_AHasCheckedElement_When_TheApplicationSetsAToggleUnderItWithoutNotifying_Then_ItMatchesAfterTheSchedulerRuns()
        {
            // Arrange
            _mounted = V.Mount(Root, V.Div(name: "holder", className: "has-[:checked]:bg-mark", children: new VNode[]
            {
                V.Toggle(key: "toggle", value: false, refCallback: Capture),
            }));
            RunScheduler(Root.panel);

            // Act
            ((Toggle)s_ref).SetValueWithoutNotify(true);
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);

            // Assert
            Assert.That(Root.Q<VisualElement>("holder").ClassListContains("bg-mark"), Is.True);
        }

        [Test]
        public void Given_ARowMatchingFirst_When_TheApplicationInsertsANewFirstChildThroughARef_Then_ItStopsMatchingAfterTheSchedulerRuns()
        {
            // Arrange
            _mounted = V.Mount(Root, V.Div(name: "list", refCallback: Capture, children: new VNode[]
            {
                V.Div(key: "row", name: "row", className: "first:bg-mark"),
            }));
            var row = Root.Q<VisualElement>("row");
            var matchedAsFirst = row.ClassListContains("bg-mark");
            RunScheduler(Root.panel);

            // Act
            s_ref.Insert(0, new VisualElement());
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);

            // Assert — null where the row did not match first: before the insert.
            Assert.That(matchedAsFirst ? row.ClassListContains("bg-mark") : (bool?)null, Is.False);
        }

        [Test]
        public void Given_ASecondRowWithAFirstVariant_When_TheApplicationSortsItAheadThroughARef_Then_ItMatchesAfterTheSchedulerRuns()
        {
            // Arrange
            _mounted = V.Mount(Root, V.Div(name: "list", refCallback: Capture, children: new VNode[]
            {
                V.Div(key: "a", name: "a"),
                V.Div(key: "b", name: "b", className: "first:bg-mark"),
            }));
            var b = Root.Q<VisualElement>("b");
            var unmatchedAsSecond = !b.ClassListContains("bg-mark");
            RunScheduler(Root.panel);

            // Act
            s_ref.Sort((x, y) => -string.CompareOrdinal(x.name, y.name));
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);

            // Assert — null where the row matched first: while second.
            Assert.That(unmatchedAsSecond ? b.ClassListContains("bg-mark") : (bool?)null, Is.True);
        }

        [Test]
        public void Given_AHasClassElementWhoseRenderTookTheClassOffAfterAPoll_When_TheApplicationPutsTheClassBackThroughARef_Then_ItMatchesAfterTheSchedulerRuns()
        {
            // Arrange — the scheduler runs once while the child carries the class, then a render takes it off, with no
            // run between it and the write: a run there would match the render's result itself.
            _mounted = V.Mount(Root, V.Component(LitLeafHolder, key: "holder"));
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);
            s_setLit.Invoke(false);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            var holder = Root.Q<VisualElement>("holder");
            var clearedByTheRender = !holder.ClassListContains("bg-mark");

            // Act
            s_ref.AddToClassList("on");
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);

            // Assert — null where the render did not clear the match.
            Assert.That(clearedByTheRender ? holder.ClassListContains("bg-mark") : (bool?)null, Is.True);
        }

        [Test]
        public void Given_ATreeMountedIntoAnElementOnNoPanel_When_TheElementJoinsAPanelAndTheApplicationAddsTheClassThroughARef_Then_ItMatchesAfterTheSchedulerRuns()
        {
            // Arrange — the mount renders while its host is on no panel, and nothing renders once the host joins one.
            var host = new VisualElement();
            _mounted = V.Mount(host, HasOnTree());
            Root.Add(host);
            RunScheduler(Root.panel);

            // Act
            s_ref.AddToClassList("on");
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);

            // Assert
            Assert.That(host.Q<VisualElement>("holder").ClassListContains("bg-mark"), Is.True);
        }

        [Test]
        public void Given_AHasClassElementAPortalPutsOnAnotherPanel_When_TheApplicationAddsTheClassThroughARef_Then_ItMatchesAfterBothSchedulersRun()
        {
            // Arrange — the tree renders onto this window's panel and its Portal onto a second window's.
            _second = ScriptableObject.CreateInstance<SecondWindow>();
            _second.Show();
            s_portalTarget = _second.rootVisualElement;
            _mounted = V.Mount(Root, V.Div(name: "outside", children: new VNode[]
            {
                V.Portal(s_portalTarget, new VNode[] { HasOnTree() }),
            }));
            RunScheduler(Root.panel, s_portalTarget.panel);

            // Act — the panel the tree renders onto runs first.
            s_ref.AddToClassList("on");
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);
            EditorPanelTestHelpers.DriveSchedulerOnce(s_portalTarget.panel);

            // Assert
            Assert.That(s_portalTarget.Q<VisualElement>("holder").ClassListContains("bg-mark"), Is.True);
        }

        [Test]
        public void Given_ATreeMountedIntoAnElementOnAPanel_When_TheElementMovesToAnotherPanelAndTheApplicationAddsTheClassThroughARef_Then_ItMatchesAfterThatSchedulerRuns()
        {
            // Arrange — the mount renders on this window's panel, and nothing renders once the host moves to the second's.
            _second = ScriptableObject.CreateInstance<SecondWindow>();
            _second.Show();
            var host = new VisualElement();
            Root.Add(host);
            _mounted = V.Mount(host, HasOnTree());
            _second.rootVisualElement.Add(host);
            RunScheduler(host.panel);

            // Act
            s_ref.AddToClassList("on");
            EditorPanelTestHelpers.DriveSchedulerOnce(host.panel);

            // Assert
            Assert.That(host.Q<VisualElement>("holder").ClassListContains("bg-mark"), Is.True);
        }

        [Test]
        public void Given_APeerCheckedElementAfterACheckedToggle_When_TheApplicationAddsThePeerClassToTheToggleThroughARef_Then_ItMatchesAfterTheSchedulerRuns()
        {
            // Arrange
            _mounted = V.Mount(Root, V.Div(name: "row", children: new VNode[]
            {
                V.Toggle(key: "toggle", value: true, refCallback: Capture),
                V.Div(key: "consumer", name: "consumer", className: "peer-checked:bg-mark"),
            }));
            var consumer = Root.Q<VisualElement>("consumer");
            var unmatchedWithoutAPeer = !consumer.ClassListContains("bg-mark");
            RunScheduler(Root.panel);

            // Act
            s_ref.AddToClassList("peer");
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);

            // Assert — null where the element matched with no peer before it.
            Assert.That(unmatchedWithoutAPeer ? consumer.ClassListContains("bg-mark") : (bool?)null, Is.True);
        }

        [Test]
        public void Given_APeerCheckedElementAfterAPeerToggle_When_TheApplicationSetsTheToggleWithoutNotifying_Then_ItMatchesAfterTheSchedulerRuns()
        {
            // Arrange
            _mounted = V.Mount(Root, V.Div(name: "row", children: new VNode[]
            {
                V.Toggle(key: "toggle", className: "peer", value: false, refCallback: Capture),
                V.Div(key: "consumer", name: "consumer", className: "peer-checked:bg-mark"),
            }));
            RunScheduler(Root.panel);

            // Act
            ((Toggle)s_ref).SetValueWithoutNotify(true);
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);

            // Assert
            Assert.That(Root.Q<VisualElement>("consumer").ClassListContains("bg-mark"), Is.True);
        }

        [Test]
        public void Given_AToggleWithACheckedVariant_When_TheApplicationSetsItWithoutNotifying_Then_ItMatchesAfterTheSchedulerRuns()
        {
            // Arrange
            _mounted = V.Mount(Root, V.Toggle(key: "toggle", className: "checked:mark", value: false, refCallback: Capture));
            RunScheduler(Root.panel);

            // Act
            ((Toggle)s_ref).SetValueWithoutNotify(true);
            EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);

            // Assert
            Assert.That(s_ref.ClassListContains("mark"), Is.True);
        }

        [Component(Compiler = false)]
        private static VNode PortalToggle()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(name: "outside", children: shown
                ? new VNode[] { V.Portal(s_portalTarget, new VNode[] { HasOnTree() }) }
                : System.Array.Empty<VNode>());
        }

        // The one panel the watch holds, or null where it holds none or more than one.
        private IPanel SoleWatchedPanel()
        {
            var watch = _mounted.Root.Reconciler.HostContext().Host.Styling.RelationalTreeWatch;
            var watched = (System.Collections.IDictionary)typeof(RelationalTreeWatch)
                .GetField("_watched", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(watch);
            if (watched.Count != 1)
            {
                return null;
            }
            foreach (var panel in watched.Keys)
            {
                return (IPanel)panel;
            }
            return null;
        }

        // GREEN_ON_BASE(characterization): the base never watches a Portal target's panel, so it holds this window's
        // alone as well; deleting the loop in RelationalTreeWatch.SyncPanels that unwatches a panel no longer needed
        // reddens it.
        [Test]
        public void Given_APortalOntoAnotherPanel_When_ItUnmounts_Then_OnlyTheHostsPanelStaysWatched()
        {
            // Arrange
            _second = ScriptableObject.CreateInstance<SecondWindow>();
            _second.Show();
            s_portalTarget = _second.rootVisualElement;
            _mounted = V.Mount(Root, V.Component(PortalToggle, key: "owner"));

            // Act
            s_setShown.Invoke(false);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(SoleWatchedPanel(), Is.SameAs(Root.panel));
        }

        [Test]
        public void Given_ATreeMountedIntoAnElementOnAPanel_When_TheElementMovesToAnotherPanel_Then_OnlyItsNewPanelStaysWatched()
        {
            // Arrange
            _second = ScriptableObject.CreateInstance<SecondWindow>();
            _second.Show();
            var host = new VisualElement();
            Root.Add(host);
            _mounted = V.Mount(host, HasOnTree());

            // Act
            _second.rootVisualElement.Add(host);

            // Assert
            Assert.That(SoleWatchedPanel(), Is.SameAs(_second.rootVisualElement.panel));
        }

        private sealed class SecondWindow : EditorWindow { }
    }
}
