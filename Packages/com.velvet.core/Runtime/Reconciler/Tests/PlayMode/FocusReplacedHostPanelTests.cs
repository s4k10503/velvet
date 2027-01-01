using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

#if UNITY_EDITOR
namespace Velvet.Tests
{
    /// <summary>
    /// A host document that stays disabled through a panel update comes back with a new root in a new panel. What the
    /// host's first root carried (the focus navigator, the chained ring, the event bridge, the default family and the
    /// viewport of the declaring panel) reaches what stands on the new root and panel too, and the portal's children
    /// move there still mounted, with no patch of the portal.
    /// </summary>
    internal sealed class FocusReplacedHostPanelTests
    {
        private static PanelFocusOrder s_order;

        private GameObject _panelGo;
        private PanelSettings _settings;
        private MountedTree _mounted;

        [Component]
        private static VNode LayerHost() => V.Div(children: new VNode[]
        {
            V.Button(name: "main1"),
            V.Portal(UILayer.Overlay, key: "portal", focusOrder: s_order, children: new VNode[]
            {
                V.Button(name: "p1"),
                V.Button(name: "p2"),
            }),
        });

        private static VNode s_cachedPortal;

        [Component(Compiler = false)]
        private static VNode CachedPortalHost()
        {
            var (_, setPass) = Hooks.UseState(0);
            s_setPass = setPass;
            return V.Div(children: new VNode[] { s_cachedPortal });
        }

        private static StateUpdater<int> s_setPass;
        private static bool s_pointerDownReached;

        // Re-renders on demand, which is the patch that moves the portal's children into the host's new root.
        [Component(Compiler = false)]
        private static VNode RerenderableLayerHost()
        {
            var (_, setPass) = Hooks.UseState(0);
            s_setPass = setPass;
            return LayerHost();
        }

        [Component]
        private static VNode WorldSpaceHost() => V.WorldSpace(Vector3.zero, panelSize: new Vector2(400f, 400f), children: new VNode[]
        {
            V.Button(name: "ws1"),
        });

        [UnitySetUp]
        public IEnumerator UnitySetUp()
        {
            s_pointerDownReached = false;
            _panelGo = new GameObject("ReplacedHostMainPanel");
            var doc = _panelGo.AddComponent<UIDocument>();
            _settings = TestPanelSettings.Create();
            _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            doc.panelSettings = _settings;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator UnityTearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            if (_panelGo != null) Object.Destroy(_panelGo);
            if (_settings != null) Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator MountLayerHost(PanelFocusOrder order)
        {
            s_order = order;
            _mounted = V.Mount(_panelGo.GetComponent<UIDocument>().rootVisualElement, V.Component(LayerHost, key: "root"));
            yield return null;
            yield return null;
        }

        private ReconcilerContext Context => _mounted.Root.Reconciler.HostContext();

        private UIDocument LayerDocument => Context.Host.Panels.LayerHosts[UILayer.Overlay].Document;

        private UIDocument WorldSpaceDocument => Context.Host.Panels.WorldSpaceBindings.Values.Single().Document;

        // Disables the document for two frames, enough for the engine to drop its panel, and enables it again.
        private static IEnumerator ReplaceRoot(UIDocument document)
        {
            document.enabled = false;
            yield return null;
            yield return null;
            document.enabled = true;
            yield return null;
            yield return null;
        }

        private static bool Replaced(VisualElement root, VisualElement oldRoot, IPanel oldPanel)
            => !ReferenceEquals(root, oldRoot) && root.panel != null && !ReferenceEquals(root.panel, oldPanel);

        private static bool TableHolds(System.Type owner, string field, VisualElement key)
        {
            var table = owner.GetField(field, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            return (bool)table.GetType().GetMethod("TryGetValue").Invoke(table, new object[] { key, null });
        }

        private bool NavigatorIsOn(VisualElement root)
            => root.panel != null && Context.Host.Focus.NavigatorAttachments.ContainsKey(root.panel.visualTree);

        // GREEN_ON_BASE(characterization): the base already attaches the navigator to a host's first panel.
        [UnityTest]
        public IEnumerator Given_AnIsolatedLayerHost_When_Mounted_Then_TheNavigatorIsAttachedToItsPanel()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Isolated);

            // Act
            var attached = NavigatorIsOn(LayerDocument.rootVisualElement);

            // Assert
            Assert.That(attached, Is.True);
        }

        [UnityTest]
        public IEnumerator Given_AnIsolatedLayerHostWhosePanelWasReplaced_When_NothingPatchesThePortal_Then_TheNavigatorIsAttachedToTheNewPanel()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Isolated);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;
            var replaced = Replaced(root, oldRoot, oldPanel);

            // Assert — false where the host kept its panel, which the navigator then already holds
            Assert.That(replaced && NavigatorIsOn(root), Is.True);
        }

        // GREEN_ON_BASE(characterization): the base already keys a chained host's root when the portal mounts.
        [UnityTest]
        public IEnumerator Given_AChainedLayerHost_When_Mounted_Then_ItsRootOwnsTheChainedRing()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Chained);

            // Act
            var owned = Context.Host.Focus.ChainedHostRoots.ContainsKey(LayerDocument.rootVisualElement);

            // Assert
            Assert.That(owned, Is.True);
        }

        [UnityTest]
        public IEnumerator Given_AChainedLayerHostWhosePanelWasReplaced_When_NothingPatchesThePortal_Then_ItsNewRootOwnsTheChainedRing()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Chained);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;

            // Assert — false where the host kept its panel
            Assert.That(Replaced(root, oldRoot, oldPanel) && Context.Host.Focus.ChainedHostRoots.ContainsKey(root), Is.True);
        }

        [UnityTest]
        public IEnumerator Given_ALayerHostWhosePanelWasReplaced_When_NothingPatchesThePortal_Then_ItsNewRootCarriesTheEventBridge()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Isolated);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;

            // Assert
            Assert.That(Replaced(root, oldRoot, oldPanel) && Context.Host.Elements.EventManager.IsBridgeAnchor(root), Is.True);
        }

        [UnityTest]
        public IEnumerator Given_ALayerHostWhosePanelWasReplaced_When_NothingPatchesThePortal_Then_ItsOldRootCarriesNoEventBridge()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Isolated);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);

            // Assert — true where the host kept its root, which then carries the bridge still
            Assert.That(Replaced(document.rootVisualElement, oldRoot, oldPanel) ? Context.Host.Elements.EventManager.IsBridgeAnchor(oldRoot) : true, Is.False);
        }

        // GREEN_ON_BASE(refactor): the element holding the portal's children is asked, which the base's root was itself.
        [UnityTest]
        public IEnumerator Given_ALayerHostWhosePanelWasReplaced_When_NothingPatchesThePortal_Then_ItsNewRootHoldsTheDefaultFamily()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Isolated);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;

            // Assert
            Assert.That(Replaced(root, oldRoot, oldPanel) && TableHolds(typeof(DefaultFamilyRoots), "s_roots", root.Q("p1").parent), Is.True);
        }

        [UnityTest]
        public IEnumerator Given_ALayerHostWhosePanelWasReplaced_When_NothingPatchesThePortal_Then_ItsNewPanelAnswersTheDeclaringPanelsViewport()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Isolated);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;

            // Assert
            Assert.That(Replaced(root, oldRoot, oldPanel) && TableHolds(typeof(StyleResponsiveScope), "s_declaringRoots", root.panel.visualTree), Is.True);
        }

        [UnityTest]
        public IEnumerator Given_ALayerHostWhosePanelWasReplaced_When_ThePortalPatchesAndAPointerDownBubblesToTheNewRoot_Then_TheEnclosingHandlerFires()
        {
            // Arrange
            var binding = new PointerDownBinding { Handler = _ => s_pointerDownReached = true };
            s_order = PanelFocusOrder.Isolated;
            _mounted = V.Mount(_panelGo.GetComponent<UIDocument>().rootVisualElement, V.Motion(
                name: "enclosing",
                events: new FiberEventBinding[] { binding },
                children: new VNode[] { V.Component(RerenderableLayerHost, key: "host") }));
            yield return null;
            yield return null;
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;
            yield return ReplaceRoot(document);
            s_setPass.Invoke(1);
            yield return null;
            yield return null;
            var root = document.rootVisualElement;
            var replaced = Replaced(root, oldRoot, oldPanel);
            var target = root.Q<VisualElement>("p1");

            // Act
            using var down = PointerDownEvent.GetPooled();
            root.SimulateBubbledEvent(down, target);

            // Assert
            Assert.That(replaced && s_pointerDownReached, Is.True);
        }

        [UnityTest]
        public IEnumerator Given_ALayerHostWhosePanelWasReplaced_When_NothingPatchesThePortal_Then_ItsNewRootHoldsThePortalsChildren()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Isolated);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;

            // Assert
            Assert.That(Replaced(root, oldRoot, oldPanel) && root.Q<VisualElement>("p1") != null, Is.True);
        }

        [UnityTest]
        public IEnumerator Given_APortalMountedAtTheRootOfATreeWhoseHostPanelWasReplaced_When_NothingPatchesIt_Then_ItsNewRootHoldsThePortalsChildren()
        {
            // Arrange
            _mounted = V.Mount(_panelGo.GetComponent<UIDocument>().rootVisualElement,
                V.Portal(UILayer.Overlay, key: "portal", children: new VNode[] { V.Button(name: "p1") }));
            yield return null;
            yield return null;
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;

            // Assert
            Assert.That(Replaced(root, oldRoot, oldPanel) && root.Q<VisualElement>("p1") != null, Is.True);
        }

        [UnityTest]
        public IEnumerator Given_APortalNodeTheDeclaringComponentReturnsAgain_When_ItsHostPanelWasReplaced_Then_ItsNewRootHoldsThePortalsChildren()
        {
            // Arrange
            s_cachedPortal = V.Portal(UILayer.Overlay, key: "portal", children: new VNode[] { V.Button(name: "p1") });
            _mounted = V.Mount(_panelGo.GetComponent<UIDocument>().rootVisualElement, V.Component(CachedPortalHost, key: "root"));
            yield return null;
            yield return null;
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;

            // Assert
            Assert.That(Replaced(root, oldRoot, oldPanel) && root.Q<VisualElement>("p1") != null, Is.True);
        }

        [UnityTest]
        public IEnumerator Given_AWorldSpaceHostWhosePanelWasReplaced_When_NothingPatchesIt_Then_ItsNewRootHoldsItsChildren()
        {
            // Arrange
            _mounted = V.Mount(_panelGo.GetComponent<UIDocument>().rootVisualElement, V.Component(WorldSpaceHost, key: "root"));
            yield return null;
            yield return null;
            var document = WorldSpaceDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;

            // Assert
            Assert.That(Replaced(root, oldRoot, oldPanel) && root.Q<VisualElement>("ws1") != null, Is.True);
        }

        [UnityTest]
        [TestCase(PanelFocusOrder.Appended, ExpectedResult = null,
            TestName = "Given_AnAppendedLayerHostWhosePanelWasReplaced_When_NothingPatchesAndTabDispatchesFromTheHostsLastFocusable_Then_FocusReturnsToTheDeclaringPanel")]
        [TestCase(PanelFocusOrder.Chained, ExpectedResult = null,
            TestName = "Given_AChainedLayerHostWhosePanelWasReplaced_When_NothingPatchesAndTabDispatchesFromTheHostsLastFocusable_Then_FocusReturnsToTheDeclaringPanel")]
        public IEnumerator Given_ALayerHostWhosePanelWasReplaced_When_NothingPatchesAndTabDispatchesFromTheHostsLastFocusable_Then_FocusReturnsToTheDeclaringPanel(
            PanelFocusOrder order)
        {
            // Arrange
            yield return MountLayerHost(order);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;
            yield return ReplaceRoot(document);
            yield return null;
            var root = document.rootVisualElement;
            var replaced = Replaced(root, oldRoot, oldPanel);
            var p2 = root.Q<VisualElement>("p2");
            var main1 = _panelGo.GetComponent<UIDocument>().rootVisualElement.Q<VisualElement>("main1");
            p2?.Focus();
            var held = p2 != null && p2.panel.focusController.focusedElement == p2;

            // Act
            using (var move = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Next))
            {
                var from = p2 ?? root;
                move.target = from;
                from.SendEvent(move);
            }
            yield return null;
            yield return null;
            yield return null;

            // Assert — null where the host kept its panel, or its p2 is missing or never took focus, which main1 can never be
            Assert.That(replaced && held ? main1.panel.focusController.focusedElement : null, Is.EqualTo(main1));
        }

        // GREEN_ON_BASE(refactor): the element holding the portal's children is asked, which the base's root was itself.
        [UnityTest]
        public IEnumerator Given_ALayerHostWhosePanelWasReplaced_When_NothingPatchesThePortal_Then_ItsNewRootCarriesTheDeclaringPanelsClass()
        {
            // Arrange
            _panelGo.GetComponent<UIDocument>().rootVisualElement.panel.visualTree.AddToClassList("carried-by-host");
            yield return MountLayerHost(PanelFocusOrder.Isolated);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;

            // Assert
            Assert.That(Replaced(root, oldRoot, oldPanel) && root.Q("p1").parent.ClassListContains("carried-by-host"), Is.True);
        }

        // GREEN_ON_BASE(characterization): the base follows the declaring panel's classes on the new root as well.
        // Drop the AttachToPanelEvent registration from VelvetStyleUtilities.CarryToHost and the class does not arrive.
        [UnityTest]
        public IEnumerator Given_ALayerHostWhosePanelWasReplaced_When_TheDeclaringPanelGainsAClassLater_Then_TheHostTakesIt()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Isolated);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;
            yield return ReplaceRoot(document);

            // Act
            _panelGo.GetComponent<UIDocument>().rootVisualElement.panel.visualTree.AddToClassList("arrives-later");
            yield return null;
            yield return null;
            var root = document.rootVisualElement;

            // Assert
            Assert.That(Replaced(root, oldRoot, oldPanel) && root.Q("p1").parent.ClassListContains("arrives-later"), Is.True);
        }

        private static StateUpdater<int> s_setCount;

        [Component]
        private static VNode HostedCounter()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_setCount = setCount;
            return V.Label(name: "counter", text: count.ToString());
        }

        [Component]
        private static VNode CounterInAHost(bool worldSpace)
        {
            var children = new VNode[] { V.Component(HostedCounter, key: "counter") };
            return worldSpace
                ? V.WorldSpace(Vector3.zero, children: children)
                : V.Portal(UILayer.Overlay, children: children);
        }

        [UnityTest]
        [TestCase(false, ExpectedResult = null)]
        [TestCase(true, ExpectedResult = null)]
        public IEnumerator Given_AStatefulComponentInAHost_When_TheEngineReplacesTheHostsPanel_Then_ItKeepsItsState(bool worldSpace)
        {
            // Arrange
            _mounted = V.Mount(_panelGo.GetComponent<UIDocument>().rootVisualElement,
                V.Component(CounterInAHost, worldSpace, key: "root"));
            yield return null;
            yield return null;
            s_setCount.Invoke(1);
            yield return null;
            yield return null;
            var document = worldSpace ? WorldSpaceDocument : LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;

            // Assert — null where the host kept its panel.
            Assert.That(Replaced(root, oldRoot, oldPanel) ? root.Q<Label>("counter")?.text : null, Is.EqualTo("1"));
        }

        // GREEN_ON_BASE(characterization): the base mounts the children again, which ends the press with its element.
        // Drop the CancelForTeardown from PanelHostFactory.ApplyRootSetup and the press stays open.
        [UnityTest]
        public IEnumerator Given_APressedDraggableInAHost_When_TheEngineReplacesTheHostsPanel_Then_ThePressIsDropped()
        {
            // Arrange
            _mounted = V.Mount(_panelGo.GetComponent<UIDocument>().rootVisualElement,
                V.Portal(UILayer.Overlay, children: new VNode[]
                {
                    V.DndContext(activation: new DragActivation(Distance: 40f), children: new VNode[]
                    {
                        V.Draggable("item", name: "item", className: "w-[50px] h-[50px]"),
                    }),
                }));
            yield return null;
            yield return null;
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;
            oldRoot.Q("item").SendPointerDownEvent(new Vector2(10f, 10f));
            var pressed = Context.Host.DragAndDrop.ActiveDrag != null;

            // Act
            yield return ReplaceRoot(document);

            // Assert — false where nothing was pressed or the host kept its panel.
            Assert.That(pressed && Replaced(document.rootVisualElement, oldRoot, oldPanel) && Context.Host.DragAndDrop.ActiveDrag == null, Is.True);
        }

        // GREEN_ON_BASE(characterization): the base's render of the portal into the new root watches its panel.
        // Drop `ctx.Host.Styling.RelationalTreeWatch.Watch(root.panel)` from PanelHostFactory.ApplyRootSetup and no one watches it.
        [UnityTest]
        public IEnumerator Given_ALayerHostWhosePanelWasReplaced_When_NothingPatchesThePortal_Then_ItsNewPanelIsWatchedForTreeChanges()
        {
            // Arrange
            yield return MountLayerHost(PanelFocusOrder.Isolated);
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;
            var watched = (IDictionary)typeof(RelationalTreeWatch).GetField("_watched", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(Context.Host.Styling.RelationalTreeWatch);

            // Assert
            Assert.That(Replaced(root, oldRoot, oldPanel) && watched.Contains(root.panel), Is.True);
        }

        private static StateUpdater<bool> s_setMoved;

        [Component]
        private static VNode HostedMover()
        {
            var (moved, setMoved) = Hooks.UseState(false);
            s_setMoved = setMoved;
            return V.Motion(name: "mover", layoutId: "mover",
                transition: new StyleTransitionConfig { Type = TransitionType.Spring, Stiffness = 80f, Damping = 10f, Mass = 1f },
                className: moved
                    ? "absolute left-[200px] top-[0px] w-[100px] h-[100px]"
                    : "absolute left-[0px] top-[0px] w-[100px] h-[100px]");
        }

        // GREEN_ON_BASE(characterization): the base mounts another element, which stands where it is laid out.
        // Return the panel's visual tree from PanelHostContent.TreeOf for a host's child too and the move stops partway.
        [UnityTest]
        public IEnumerator Given_ALayoutIdMoveInAHost_When_TheEngineReplacesTheHostsPanelPartway_Then_TheMoveEnds()
        {
            // Arrange
            VelvetStyleUtilities.AttachTo(_panelGo.GetComponent<UIDocument>().rootVisualElement);
            _mounted = V.Mount(_panelGo.GetComponent<UIDocument>().rootVisualElement,
                V.Portal(UILayer.Overlay, children: new VNode[] { V.Component(HostedMover, key: "mover") }));
            yield return null;
            yield return null;
            s_setMoved.Invoke(true);
            yield return null;
            yield return null;
            var document = LayerDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;
            var moving = Context.Host.LayoutId.LayoutIdProjections.Count == 1;

            // Act
            yield return ReplaceRoot(document);
            var replaced = Replaced(document.rootVisualElement, oldRoot, oldPanel);
            var deadline = Time.realtimeSinceStartupAsDouble + 5.0;
            while (Context.Host.LayoutId.LayoutIdProjections.Count > 0 && Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null;
            }

            // Assert — -1 where nothing was moving or the host kept its panel.
            Assert.That(moving && replaced ? Context.Host.LayoutId.LayoutIdProjections.Count : -1, Is.Zero);
        }

        [UnityTest]
        public IEnumerator Given_AWorldSpaceHostWhosePanelWasReplaced_When_NothingPatchesIt_Then_TheNavigatorIsAttachedToTheNewPanel()
        {
            // Arrange
            _mounted = V.Mount(_panelGo.GetComponent<UIDocument>().rootVisualElement, V.Component(WorldSpaceHost, key: "root"));
            yield return null;
            yield return null;
            var document = WorldSpaceDocument;
            var oldRoot = document.rootVisualElement;
            var oldPanel = oldRoot.panel;

            // Act
            yield return ReplaceRoot(document);
            var root = document.rootVisualElement;
            var replaced = Replaced(root, oldRoot, oldPanel);

            // Assert
            Assert.That(replaced && NavigatorIsOn(root), Is.True);
        }
    }
}
#endif
