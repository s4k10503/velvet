using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;
// Same split as PanelHostFactory's.
#if !UNITY_6000_5_OR_NEWER
using WorldSpaceSizeMode = UnityEngine.UIElements.UIDocument.WorldSpaceSizeMode;
#endif

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the contract of <c>V.Portal(layer:)</c> and <c>V.WorldSpace</c>:
    /// <list type="bullet">
    /// <item>A layer portal lazily creates ONE framework-owned host panel per layer per reconciler
    /// (screen-space overlay, sorted Background &lt; Overlay &lt; Topmost) and mounts its children
    /// there; two portals on one layer share the host; context crosses the boundary like every
    /// portal; teardown removes the children, and disposing the tree destroys the hosts.</item>
    /// <item>A WorldSpace node creates a per-instance world-space host (render mode WorldSpace,
    /// transform-positioned, fixed virtual panel size), follows position patches, mounts children
    /// inside, and destroys the host on unmount.</item>
    /// <item>A deferred mount that cannot resolve where it goes is reported on its own: the portals and
    /// <c>z-*</c> placements queued behind it in the same pass still land, and the render that queued it
    /// still commits.</item>
    /// <item>A <c>z-*</c> placement resolves no target and sits outside that containment: an application
    /// throw from the insert that lands its element escapes the render pass, so an Error Boundary above
    /// the component whose update began that pass shows its fallback, and an element that pass took out of the back
    /// band is still removed.</item>
    /// </list>
    /// Host accounting reads through Resources.FindObjectsOfTypeAll, which sees hidden objects.
    /// </summary>
    internal sealed class PortalLayersTests
    {
        private HeadlessEditorPanelHost _host;
        private MountedTree _mounted;
        private HashSet<EntityId> _baselineDocs;
        private HashSet<EntityId> _baselineSettings;

        private static StateUpdater<bool> s_setFlag;
        private static string s_observedContext;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            _baselineDocs = DocIds();
            _baselineSettings = SettingsIds();
        }

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            _host?.Dispose();
            _host = null;
            FiberPortalRegistry.Unregister("late-target");
        }

        private static HashSet<EntityId> DocIds()
        {
            var ids = new HashSet<EntityId>();
            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                ids.Add(doc.GetEntityId());
            }
            return ids;
        }

        private static HashSet<EntityId> SettingsIds()
        {
            var ids = new HashSet<EntityId>();
            foreach (var settings in Resources.FindObjectsOfTypeAll<PanelSettings>())
            {
                ids.Add(settings.GetEntityId());
            }
            return ids;
        }

        // The framework-created hosts are the UIDocuments that did not exist at fixture setup.
        private List<UIDocument> NewDocs()
        {
            var created = new List<UIDocument>();
            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (!_baselineDocs.Contains(doc.GetEntityId()))
                {
                    created.Add(doc);
                }
            }
            return created;
        }

        // The settings are created unattached and assigned to the document only later, so a host abandoned
        // before that assignment leaves settings no document reaches.
        private List<PanelSettings> NewSettings()
        {
            var created = new List<PanelSettings>();
            foreach (var settings in Resources.FindObjectsOfTypeAll<PanelSettings>())
            {
                if (!_baselineSettings.Contains(settings.GetEntityId()))
                {
                    created.Add(settings);
                }
            }
            return created;
        }

        private void MountAndLayout(VNode node, MountOptions options = null)
        {
            _mounted = V.Mount(_host.Root, node, options ?? new MountOptions());
            EditorPanelTestHelpers.ForcePanelUpdate(_host.Panel);
        }

        private void FlushAndLayout()
        {
            _mounted.FlushStateForTest();
            EditorPanelTestHelpers.ForcePanelUpdate(_host.Panel);
        }

        #region Layer portals

        [Test]
        public void Given_ALayerPortal_When_Mounted_Then_AFrameworkHostPanelExists()
        {
            // Arrange & Act
            MountAndLayout(V.Div(children: new VNode[]
            {
                V.Portal(UILayer.Overlay, children: new VNode[]
                {
                    V.Div(name: "inside", className: "w-[10px] h-[10px]"),
                }),
            }));

            // Assert — exactly one framework host was created for the layer.
            Assert.That(NewDocs().Count, Is.EqualTo(1));
        }

        [Test]
        public void Given_ALayerPortal_When_Mounted_Then_ChildrenAttachUnderTheHostPanel()
        {
            // Arrange & Act
            MountAndLayout(V.Div(children: new VNode[]
            {
                V.Portal(UILayer.Overlay, children: new VNode[]
                {
                    V.Div(name: "inside", className: "w-[10px] h-[10px]"),
                }),
            }));

            // Assert — the child lives under the layer host's root, not under the main mount.
            var docs = NewDocs();
            Assume.That(docs.Count, Is.EqualTo(1), "Precondition: the layer host exists");
            Assert.That((docs[0].rootVisualElement.Q<VisualElement>("inside") != null,
                    _host.Root.Q<VisualElement>("inside") == null),
                Is.EqualTo((true, true)));
        }

        [Test]
        public void Given_TwoPortalsOnOneLayer_When_Mounted_Then_TheyShareOneHost()
        {
            // Arrange & Act
            MountAndLayout(V.Div(children: new VNode[]
            {
                V.Portal(UILayer.Topmost, key: "a", children: new VNode[] { V.Div(name: "a1") }),
                V.Portal(UILayer.Topmost, key: "b", children: new VNode[] { V.Div(name: "b1") }),
            }));

            // Assert — one host, both children present under it.
            var docs = NewDocs();
            Assume.That(docs.Count, Is.EqualTo(1), "Precondition: a single shared host exists");
            var root = docs[0].rootVisualElement;
            Assert.That((root.Q<VisualElement>("a1") != null, root.Q<VisualElement>("b1") != null),
                Is.EqualTo((true, true)));
        }

        // RaiseLayerHost's ordering constraint, from the far side: a host whose record never reached
        // ReconcilerContext.LayerHosts is one no destroy sweep iterates to.
        // GREEN_ON_BASE(refactor): the host-parts accounting this case pins is the base's own. What changed
        // is the route to it: V.Portal now refuses the layer at construction, so the node is assembled directly.
        [Test]
        public void Given_APortalOnALayerNamingNoOffset_When_ItsHostIsAttempted_Then_NoHostPartsAreLeftBehind()
        {
            // Arrange — the throw is logged rather than raised out of V.Mount, so the mount completes and
            // the assertion below is reached.
            ExpectUnnamedLayerReport();

            // Act
            MountAndLayout(V.Div(children: new VNode[]
            {
                PortalOnAnUnnamedLayer(null, V.Div(name: "inside")),
            }));

            // Assert
            Assert.That((NewDocs().Count, NewSettings().Count), Is.EqualTo((0, 0)));
        }

        // Assembled rather than built through V.Portal, which refuses this layer at construction: the drain
        // sees such a layer from a caller that assembles the node itself.
        private static PortalNode PortalOnAnUnnamedLayer(string? key, params VNode[] children) => new()
        {
            Key = key,
            Layer = (UILayer)99,
            Children = children,
        };

        // What a layer naming no offset reports: FiberLogger.LogException's tag line, then the throw.
        private static void ExpectUnnamedLayerReport()
        {
            LogAssert.Expect(LogType.Error, new Regex(@"^\[Portal\] An exception occurred"));
            LogAssert.Expect(LogType.Exception, new Regex("SwitchExpressionException"));
        }

        // Anywhere this reconciler renders: the main panel, or any host it created.
        private bool RenderedAnywhere(string elementName)
        {
            if (_host.Root.Q<VisualElement>(elementName) != null) return true;
            foreach (var doc in NewDocs())
            {
                if (doc.rootVisualElement != null && doc.rootVisualElement.Q<VisualElement>(elementName) != null)
                {
                    return true;
                }
            }
            return false;
        }

        // GREEN_ON_BASE(refactor): the drain containment this case pins is the base's own. What changed is
        // the route to it: V.Portal now refuses the layer at construction, so the node is assembled directly.
        [Test]
        public void Given_APortalOnANamedLayerQueuedBehindOneNamingNoOffset_When_Mounted_Then_ItStillReachesItsHost()
        {
            // Arrange
            ExpectUnnamedLayerReport();

            // Act
            MountAndLayout(V.Div(name: "queue-root", children: new VNode[]
            {
                PortalOnAnUnnamedLayer("unnamed", V.Div(name: "unnamed-child")),
                V.Portal(UILayer.Overlay, key: "named", children: new VNode[] { V.Div(name: "named-child") }),
            }));

            // Assert — the offending portal holds its slot and is the only one that loses its children.
            Assert.That((_host.Root.Q<VisualElement>("queue-root").childCount,
                    RenderedAnywhere("unnamed-child"), RenderedAnywhere("named-child")),
                Is.EqualTo((2, false, true)));
        }

        // GREEN_ON_BASE(refactor): the drain containment this case pins is the base's own. What changed is
        // the route to it: V.Portal now refuses the layer at construction, so the node is assembled directly.
        [Test]
        public void Given_AZLayerPlacementQueuedBehindAPortalNamingNoOffset_When_Mounted_Then_ItStillLands()
        {
            // Arrange — a z-* placement shares the deferred-mount queue with every Portal of the pass.
            ExpectUnnamedLayerReport();

            // Act
            MountAndLayout(V.Div(name: "queue-root", children: new VNode[]
            {
                PortalOnAnUnnamedLayer("unnamed", V.Div(name: "unnamed-child")),
                V.Div(name: "stacked", className: "absolute z-10"),
            }));

            // Assert — the count carries the offending portal's own slot, so a case arranged without it fails
            // here rather than only on the report expected above.
            Assert.That((_host.Root.Q<VisualElement>("queue-root").childCount,
                    RenderedAnywhere("stacked"), RenderedAnywhere("unnamed-child")),
                Is.EqualTo((3, true, false)));
        }

        private static StateUpdater<int> s_bumpUnnamed;

        [Component]
        private static VNode UnnamedLayerHost()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_bumpUnnamed = setTick;
            return V.Div(name: "unnamed-root", children: new VNode[]
            {
                V.Label(text: "tick=" + tick),
                tick == 0
                    ? null
                    : PortalOnAnUnnamedLayer("unnamed", V.Div(name: "unnamed-child")),
            });
        }

        [Test]
        public void Given_APortalOnALayerNamingNoOffset_When_ItsDeclarerRendersAgain_Then_NoSecondPlaceholderIsAppended()
        {
            // Arrange — the portal has to arrive on an update, so the pass whose drain fails is the
            // declaring fiber's own: that fiber's committed tree must carry the placeholder the failed
            // mount left behind, or every later render diffs it as absent and appends another one.
            MountAndLayout(V.Component(UnnamedLayerHost, key: "root"));
            ExpectUnnamedLayerReport();

            // Act
            s_bumpUnnamed.Invoke(v => v + 1);
            FlushAndLayout();
            s_bumpUnnamed.Invoke(v => v + 1);
            FlushAndLayout();

            // Assert — the label carries the re-render the count is read after.
            var root = _host.Root.Q<VisualElement>("unnamed-root");
            Assert.That((root.childCount, ((Label)root[0]).text, RenderedAnywhere("unnamed-child")),
                Is.EqualTo((2, "tick=2", false)));
        }

        private static int s_attachRuns;
        private static bool s_attachedRelocated;

        // Stands in for a V.Custom&lt;T&gt; whose element registers a panel-attach callback: the insert a
        // z-* placement performs is what runs it.
        internal sealed class LayerAttachThrower : VisualElement
        {
            public LayerAttachThrower()
            {
                RegisterCallback<AttachToPanelEvent>(_ =>
                {
                    s_attachRuns++;
                    s_attachedRelocated = parent != null && FiberZLayerCoordinator.IsRelocatedReal(this);
                    throw new System.InvalidOperationException("attach callback");
                });
            }
        }

        private static StateUpdater<bool> s_showStacked;

        [Component]
        private static VNode StackedArrivalHost()
        {
            var (show, setShow) = Hooks.UseState(false);
            s_showStacked = setShow;
            return V.Div(name: "queue-root", className: "relative", children: new VNode[]
            {
                show ? V.Custom<LayerAttachThrower>(className: "absolute z-10", name: "stacked") : null,
            });
        }

        // GREEN_ON_BASE(characterization): the boundary a z placement's application throw already reached,
        // which the containment beside it must leave alone; it is the commit before this one that reddens.
        [Test]
        public void Given_AnAttachCallbackThatThrows_When_ADeferredZPlacementLandsItsElement_Then_TheBoundaryAboveShowsItsFallback()
        {
            // Arrange — the element arrives on an update, so the pass is the declaring fiber's own and the
            // boundary above it is reachable. A z-10 element's arrival in its parent is queued
            // (FiberZLayerCoordinator.OnCreated), so the only insert this element ever sees is the drain's.
            s_attachRuns = 0;
            s_attachedRelocated = false;
            MountAndLayout(V.ErrorBoundary(
                fallback: _ => V.Div(name: "fallback"),
                children: new VNode[] { V.Component(StackedArrivalHost, key: "host") }), CaughtErrors.Unlogged);

            // Act
            s_showStacked.Invoke(true);
            FlushAndLayout();

            // Assert — the relocation term is what fails when the arrangement stops being a z placement, so the
            // fallback cannot stand in for an ordinary mount's own throw reaching the same boundary.
            Assert.That((s_attachRuns, s_attachedRelocated,
                    _host.Root.Q<VisualElement>("fallback") != null),
                Is.EqualTo((1, true, true)));
        }

        private static StateUpdater<bool> s_swapStacked;
        private static bool? s_behindAtUnmount;

        // A field, so every render hands the element the same callback and only the unmount runs its cleanup.
        private static readonly System.Func<VisualElement, System.Action> s_recordBehindAtUnmount =
            element => () => s_behindAtUnmount = HoldsBehind(element);

        [Component]
        private static VNode StackedSwapHost()
        {
            var (swapped, setSwapped) = Hooks.UseState(false);
            s_swapStacked = setSwapped;
            return V.Div(name: "swap-root", className: "relative", refCallback: s_recordBehindAtUnmount,
                children: new VNode[]
            {
                swapped ? null : V.Div(name: "behind", className: "absolute -z-10", key: "behind"),
                swapped
                    ? V.Custom<LayerAttachThrower>(className: "absolute z-10", name: "stacked", key: "stacked")
                    : null,
            });
        }

        [Test]
        public void Given_AnAttachCallbackThatThrows_When_ADeferredZPlacementLandsInThePassThatEmptiedTheBackBand_Then_TheDepartedElementIsStillRemoved()
        {
            // Arrange — the back band's only element leaves in the same pass the front placement throws from. It
            // stays in its parent past its placeholder's removal, until the pass ends. No boundary takes the
            // throw, so the root unmounts the tree in a pass of its own; the stacking parent's ref cleanup reads
            // its children as that unmount removes it, ahead of that pass's own end. The expected exception fails
            // the case when the arrangement stops throwing from that placement.
            s_behindAtUnmount = null;
            MountAndLayout(V.Component(StackedSwapHost, key: "host"));
            var heldBehindInTheBackBand = ZBandProbe.InBand(_host.Root.Q<VisualElement>("behind"), front: false);
            LogAssert.Expect(LogType.Exception, new Regex("attach callback"));

            // Act
            s_swapStacked.Invoke(true);
            FlushAndLayout();

            // Assert — null where the mount put nothing in the back band, or where the tree never unmounted
            Assert.That(heldBehindInTheBackBand ? s_behindAtUnmount : null, Is.False);
        }

        private static bool HoldsBehind(VisualElement parent)
        {
            foreach (var child in parent.Children())
            {
                if (child.name == "behind") return true;
            }
            return false;
        }

        // GREEN_ON_BASE(characterization): the base sorts these two layers the same way, so the case
        // answers alike on either side. What this commit changes is the verdict a missing host draws,
        // not the order the base already produces.
        [Test]
        public void Given_DifferentLayers_When_Mounted_Then_SortingOrdersThePanels()
        {
            // Arrange & Act
            MountAndLayout(V.Div(children: new VNode[]
            {
                V.Portal(UILayer.Background, key: "bg", children: new VNode[] { V.Div(name: "bg1") }),
                V.Portal(UILayer.Topmost, key: "top", children: new VNode[] { V.Div(name: "top1") }),
            }));

            // Assert — both hosts exist, and the background layer's panel sorts below the topmost layer's.
            float? background = null, topmost = null;
            foreach (var doc in NewDocs())
            {
                if (doc.rootVisualElement.Q<VisualElement>("bg1") != null) background = doc.panelSettings.sortingOrder;
                if (doc.rootVisualElement.Q<VisualElement>("top1") != null) topmost = doc.panelSettings.sortingOrder;
            }
            Assert.That((background.HasValue && topmost.HasValue, background < topmost),
                Is.EqualTo((true, true)));
        }

        private static readonly ComponentContext<string> s_stringContext = ComponentContext<string>.Create();

        [Component]
        private static VNode ContextReader()
        {
            s_observedContext = Hooks.UseContext(s_stringContext);
            return V.Div(name: "reader");
        }

        [Test]
        public void Given_AProviderAboveALayerPortal_When_TheChildReads_Then_ContextCrossesTheBoundary()
        {
            // Arrange & Act — the portal child is on another panel, but the LOGICAL tree carries context.
            s_observedContext = null;
            MountAndLayout(V.Provider(s_stringContext, value: "crossed", children: new VNode[]
            {
                V.Portal(UILayer.Overlay, children: new VNode[]
                {
                    V.Component(ContextReader, key: "r"),
                }),
            }));

            // Assert
            Assert.That(s_observedContext, Is.EqualTo("crossed"));
        }

        [Component]
        private static VNode ConditionalLayerHost()
        {
            var (removed, setRemoved) = Hooks.UseState(false);
            s_setFlag = setRemoved;
            return V.Div(children: new VNode[]
            {
                removed ? null : V.Portal(UILayer.Overlay, key: "p", children: new VNode[]
                {
                    V.Div(name: "inside"),
                }),
            });
        }

        [Test]
        public void Given_AConditionalRemoval_When_ThePortalLeavesTheTree_Then_ChildrenLeaveTheHost()
        {
            // Arrange
            MountAndLayout(V.Component(ConditionalLayerHost, key: "root"));
            var docs = NewDocs();
            Assume.That(docs.Count == 1 && docs[0].rootVisualElement.Q<VisualElement>("inside") != null,
                Is.True, "Precondition: the child is mounted on the layer host");

            // Act
            s_setFlag.Invoke(true);
            FlushAndLayout();

            // Assert
            Assert.That(docs[0].rootVisualElement.Q<VisualElement>("inside"), Is.Null);
        }

        [Test]
        public void Given_TreeDisposal_When_TheReconcilerTearsDown_Then_TheLayerHostsAreDestroyed()
        {
            // Arrange
            MountAndLayout(V.Div(children: new VNode[]
            {
                V.Portal(UILayer.Overlay, children: new VNode[] { V.Div(name: "inside") }),
            }));
            Assume.That(NewDocs().Count, Is.EqualTo(1), "Precondition: the layer host exists");

            // Act
            _mounted.Dispose();
            _mounted = null;

            // Assert
            Assert.That(NewDocs().Count, Is.EqualTo(0));
        }

        private static StateUpdater<int> s_bump;
        private static StateUpdater<bool> s_setRemoved2;

        [Component]
        private static VNode LatePortalHost()
        {
            var (_, bump) = Hooks.UseState(0);
            var (removed, setRemoved) = Hooks.UseState(false);
            s_bump = bump;
            s_setRemoved2 = setRemoved;
            return V.Div(children: new VNode[]
            {
                removed ? null : V.Portal("late-target", key: "p", children: new VNode[]
                {
                    V.Div(name: "inside"),
                }),
            });
        }

        [Test]
        public void Given_ATargetRegisteredAfterMount_When_Patched_Then_TheMountHeals()
        {
            // Arrange — a portal mounted before its id exists warns and stays empty; registering the id
            // must let the next patch mount the children instead of leaving the portal dead forever.
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("late-target"));
            MountAndLayout(V.Component(LatePortalHost, key: "root"));
            var target = new VisualElement();
            FiberPortalRegistry.Register("late-target", target);

            // Act — an unrelated state bump re-renders the host and patches the portal.
            s_bump.Invoke(v => v + 1);
            FlushAndLayout();

            // Assert
            Assert.That(target.childCount, Is.EqualTo(1));
        }

        [Test]
        public void Given_AHealedLateMount_When_ThePortalUnmounts_Then_TheChildrenAreRemoved()
        {
            // Arrange — the recorded target must follow the heal, or the eventual cleanup skips the
            // live children entirely (elements and effect cleanups leak on the healed target).
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("late-target"));
            MountAndLayout(V.Component(LatePortalHost, key: "root"));
            var target = new VisualElement();
            FiberPortalRegistry.Register("late-target", target);
            s_bump.Invoke(v => v + 1);
            FlushAndLayout();
            Assume.That(target.childCount, Is.EqualTo(1),
                "Precondition: the patch after registration healed the mount");

            // Act
            s_setRemoved2.Invoke(true);
            FlushAndLayout();

            // Assert
            Assert.That(target.childCount, Is.EqualTo(0));
        }

        #endregion

        #region World space

        [Test]
        public void Given_AWorldSpaceNode_When_Mounted_Then_AWorldSpaceHostExistsAtThePosition()
        {
            // Arrange & Act
            MountAndLayout(V.Div(children: new VNode[]
            {
                V.WorldSpace(new Vector3(1f, 2f, 3f), children: new VNode[] { V.Div(name: "ws1") }),
            }));

            // Assert — a dedicated world-space host at the requested transform.
            var docs = NewDocs();
            Assume.That(docs.Count, Is.EqualTo(1), "Precondition: the world-space host exists");
            Assert.That((docs[0].panelSettings.renderMode, docs[0].transform.position),
                Is.EqualTo((PanelRenderMode.WorldSpace, new Vector3(1f, 2f, 3f))));
        }

        [Test]
        public void Given_AWorldSpaceNode_When_Mounted_Then_ChildrenAttachInsideThePanel()
        {
            // Arrange & Act
            MountAndLayout(V.Div(children: new VNode[]
            {
                V.WorldSpace(Vector3.zero, children: new VNode[] { V.Div(name: "ws1") }),
            }));

            // Assert
            var docs = NewDocs();
            Assume.That(docs.Count, Is.EqualTo(1), "Precondition: the world-space host exists");
            Assert.That(docs[0].rootVisualElement.Q<VisualElement>("ws1"), Is.Not.Null);
        }

        [Test]
        public void Given_AWorldSpaceNode_When_Mounted_Then_ThePanelSizeApplies()
        {
            // Arrange & Act
            MountAndLayout(V.Div(children: new VNode[]
            {
                V.WorldSpace(Vector3.zero, panelSize: new Vector2(640f, 480f),
                    children: new VNode[] { V.Div(name: "ws1") }),
            }));

            // Assert
            var docs = NewDocs();
            Assume.That(docs.Count, Is.EqualTo(1), "Precondition: the world-space host exists");
            Assert.That(docs[0].worldSpaceSize, Is.EqualTo(new Vector2(640f, 480f)));
        }

        [Component]
        private static VNode MovingWorldSpaceHost()
        {
            var (moved, setMoved) = Hooks.UseState(false);
            s_setFlag = setMoved;
            return V.WorldSpace(moved ? new Vector3(5f, 0f, 0f) : Vector3.zero,
                key: "ws", children: new VNode[] { V.Div(name: "ws1") });
        }

        [Test]
        public void Given_APositionPatch_When_Repatched_Then_TheHostTransformFollows()
        {
            // Arrange
            MountAndLayout(V.Component(MovingWorldSpaceHost, key: "root"));
            var docs = NewDocs();
            Assume.That(docs.Count, Is.EqualTo(1), "Precondition: the world-space host exists");

            // Act
            s_setFlag.Invoke(true);
            FlushAndLayout();

            // Assert
            Assert.That(docs[0].transform.position, Is.EqualTo(new Vector3(5f, 0f, 0f)));
        }

        // GREEN_ON_BASE(characterization): the base mounts a world-space host's children into the root its document built again.
        // Drop `FollowRoot(record, ctx);` from PanelHostFactory.SyncDeclaring and the child stays in the old root.
        [Test]
        public void Given_AWorldSpaceHostWhoseDocumentBuiltANewRoot_When_Repatched_Then_TheChildStandsInTheNewRoot()
        {
            // Arrange — disabling and enabling the document builds its root again; the child is in the old one.
            MountAndLayout(V.Component(MovingWorldSpaceHost, key: "root"));
            var document = NewDocs()[0];
            var oldRoot = document.rootVisualElement;
            document.enabled = false;
            document.enabled = true;
            var newRoot = document.rootVisualElement;

            // Act
            s_setFlag.Invoke(true);
            FlushAndLayout();

            // Assert — a root that was not built again reads as no child, which the reading below reports as a failure.
            Assert.That(ReferenceEquals(oldRoot, newRoot) ? null : newRoot.Q<VisualElement>("ws1"), Is.Not.Null);
        }

        // GREEN_ON_BASE(characterization): the base takes a world-space host's children out of the root its document replaced.
        // Drop `FollowRoot(record, ctx);` from PanelHostFactory.SyncDeclaring and the child stays there.
        [Test]
        public void Given_AWorldSpaceHostWhoseDocumentBuiltANewRoot_When_Repatched_Then_TheChildLeavesTheOldRoot()
        {
            // Arrange — disabling and enabling the document builds its root again; the child is in the old one.
            MountAndLayout(V.Component(MovingWorldSpaceHost, key: "root"));
            var document = NewDocs()[0];
            var oldRoot = document.rootVisualElement;
            document.enabled = false;
            document.enabled = true;
            var newRoot = document.rootVisualElement;

            // Act
            s_setFlag.Invoke(true);
            FlushAndLayout();

            // Assert — a word for where the child stands: "moved" once only the new root holds it, and a root that
            // was not built again holds it in both reads.
            var standing = newRoot.Q<VisualElement>("ws1") == null ? "missing"
                : oldRoot.Q<VisualElement>("ws1") == null ? "moved" : "kept";
            Assert.That(standing, Is.EqualTo("moved"));
        }

        [Component]
        private static VNode ConditionalWorldSpaceHost()
        {
            var (removed, setRemoved) = Hooks.UseState(false);
            s_setFlag = setRemoved;
            return V.Div(children: new VNode[]
            {
                removed ? null : V.WorldSpace(Vector3.zero, key: "ws",
                    children: new VNode[] { V.Div(name: "ws1") }),
            });
        }

        [Test]
        public void Given_AConditionalRemoval_When_TheWorldSpaceLeavesTheTree_Then_TheHostIsDestroyed()
        {
            // Arrange
            MountAndLayout(V.Component(ConditionalWorldSpaceHost, key: "root"));
            Assume.That(NewDocs().Count, Is.EqualTo(1), "Precondition: the world-space host exists");

            // Act
            s_setFlag.Invoke(true);
            FlushAndLayout();

            // Assert
            Assert.That(NewDocs().Count, Is.EqualTo(0));
        }

        [Test]
        public void Given_AConditionalRemoval_When_TheWorldSpaceLeavesTheTree_Then_ItsRootCarriesNoBridge()
        {
            // Arrange
            MountAndLayout(V.Component(ConditionalWorldSpaceHost, key: "root"));
            var events = _mounted.Root.Reconciler!.Context.Host.Elements.EventManager;
            var root = NewDocs()[0].rootVisualElement;
            var bridgedWhileMounted = events.IsBridgeAnchor(root);

            // Act
            s_setFlag.Invoke(true);
            FlushAndLayout();

            // Assert — the mounted reading is folded in, since a root that never carried a bridge would
            // otherwise satisfy the released reading on its own.
            Assert.That((bridgedWhileMounted, events.IsBridgeAnchor(root)), Is.EqualTo((true, false)));
        }

        // GREEN_ON_BASE(refactor): the enum is respelled for 6.5 and later, and at the floor it names the
        // same member the base's assertion named.
        [Test]
        public void Given_APanelSizeMatchingTheDocumentDefault_When_Mounted_Then_FixedSizingStillApplies()
        {
            // Arrange — the size settings are driven after the attach with a mode round-trip, so the
            // fixed sizing derives even when the requested size equals the document's own default (a
            // plain value write would read as no-change and never re-derive).
            Vector2 documentDefault;
            var probeGo = new GameObject("ws-default-probe");
            try
            {
                documentDefault = probeGo.AddComponent<UIDocument>().worldSpaceSize;
            }
            finally
            {
                Object.DestroyImmediate(probeGo);
            }

            // Act
            MountAndLayout(V.Div(children: new VNode[]
            {
                V.WorldSpace(Vector3.zero, panelSize: documentDefault,
                    children: new VNode[] { V.Div(name: "ws1") }),
            }));

            // Assert — the mode landed on Fixed with the requested (default-equal) size.
            var docs = NewDocs();
            Assume.That(docs.Count, Is.EqualTo(1), "Precondition: the world-space host exists");
            Assert.That((docs[0].worldSpaceSizeMode, docs[0].worldSpaceSize),
                Is.EqualTo((WorldSpaceSizeMode.Fixed, documentDefault)));
        }

        #endregion

        #region Host resilience

        [Component]
        private static VNode SlidingWorldSpaceHost()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_bumpStep = setStep;
            return V.Div(children: new VNode[]
            {
                V.WorldSpace(new Vector3(step, 0f, 0f), key: "ws",
                    children: new VNode[] { V.Div(name: "ws-live") }),
            });
        }

        private static StateUpdater<int> s_bumpStep;

        [Test]
        public void Given_AHostKilledExternally_When_TheWorldSpacePatches_Then_TheChildrenMountIntoAFreshHost()
        {
            // Arrange — a scene unload can destroy the host GameObject while the owning fiber tree survives.
            MountAndLayout(V.Component(SlidingWorldSpaceHost, key: "root"));
            var docs = NewDocs();
            Assume.That(docs.Count, Is.EqualTo(1), "Precondition: the world-space host exists");
            Object.DestroyImmediate(docs[0].gameObject);

            // Act
            s_bumpStep.Invoke(s => s + 1);
            FlushAndLayout();
            s_bumpStep.Invoke(s => s + 1);
            FlushAndLayout();

            // Assert — one live host holds the child once, and the second patch left it there.
            var live = NewDocs();
            Assert.That((live.Count, live.Count == 1 ? live[0].rootVisualElement.Query<VisualElement>("ws-live").ToList().Count : -1),
                Is.EqualTo((1, 1)));
        }

        [Component]
        private static VNode SlidingLayerHost()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_bumpStep = setStep;
            return V.Div(children: new VNode[]
            {
                V.Portal(UILayer.Overlay, children: new VNode[] { V.Div(name: "layer-live", className: $"w-[{10 + step}px]") }),
            });
        }

        [Test]
        public void Given_ALayerHostKilledExternally_When_ThePortalPatches_Then_TheChildrenMountIntoAFreshHost()
        {
            // Arrange
            MountAndLayout(V.Component(SlidingLayerHost, key: "root"));
            var docs = NewDocs();
            Assume.That(docs.Count, Is.EqualTo(1), "Precondition: the layer host exists");
            Object.DestroyImmediate(docs[0].gameObject);

            // Act
            s_bumpStep.Invoke(s => s + 1);
            FlushAndLayout();
            s_bumpStep.Invoke(s => s + 1);
            FlushAndLayout();

            // Assert — one live host holds the child once, and the second patch left it there.
            var live = NewDocs();
            Assert.That((live.Count, live.Count == 1 ? live[0].rootVisualElement.Query<VisualElement>("layer-live").ToList().Count : -1),
                Is.EqualTo((1, 1)));
        }

        #endregion

        #region State across a host's replacement

        private static StateUpdater<int> s_setCount;
        private static StateUpdater<int> s_setOffset;
        private static int s_counterMounts;

        [Component]
        private static VNode HostedCounter()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_setCount = setCount;
            Hooks.UseEffect(() =>
            {
                s_counterMounts++;
                return () => { };
            }, System.Array.Empty<object>());
            return V.Label(name: "counter", text: count.ToString());
        }

        [Component]
        private static VNode CounterInAHost(bool worldSpace)
        {
            var (offset, setOffset) = Hooks.UseState(0);
            s_setOffset = setOffset;
            var children = new VNode[] { V.Component(HostedCounter, key: "counter"), V.Label(name: "offset", text: offset.ToString()) };
            return V.Div(children: new VNode[]
            {
                worldSpace
                    ? V.WorldSpace(new Vector3(offset, 0f, 0f), key: "host", children: children)
                    : V.Portal(UILayer.Overlay, key: "host", children: children),
            });
        }

        private UIDocument MountCounterAtOne(bool worldSpace)
        {
            s_counterMounts = 0;
            MountAndLayout(V.Component(CounterInAHost, worldSpace, key: "root"));
            s_setCount.Invoke(1);
            FlushAndLayout();
            return NewDocs()[0];
        }

        private static string TextIn(UIDocument document, string name)
            => document.rootVisualElement?.Q<Label>(name)?.text;

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AStatefulComponentInAHost_When_TheHostsDocumentBuildsANewRootAndTheHostIsPatched_Then_ItKeepsItsState(
            bool worldSpace)
        {
            // Arrange
            var document = MountCounterAtOne(worldSpace);
            var oldRoot = document.rootVisualElement;

            // Act
            document.enabled = false;
            document.enabled = true;
            s_setOffset.Invoke(1);
            FlushAndLayout();

            // Assert — null where the document kept its root.
            Assert.That(ReferenceEquals(oldRoot, document.rootVisualElement) ? null : TextIn(document, "counter"),
                Is.EqualTo("1"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AStatefulComponentInAHost_When_TheHostIsKilledExternallyAndPatched_Then_ItKeepsItsState(
            bool worldSpace)
        {
            // Arrange — a scene unload can destroy the host GameObject while the owning fiber tree survives.
            Object.DestroyImmediate(MountCounterAtOne(worldSpace).gameObject);

            // Act
            s_setOffset.Invoke(1);
            FlushAndLayout();

            // Assert
            Assert.That(TextIn(NewDocs()[0], "counter"), Is.EqualTo("1"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AHostWhoseDocumentIsDisabled_When_ItIsPatchedAndTheDocumentComesBack_Then_ItShowsThePatch(
            bool worldSpace)
        {
            // Arrange — a disabled document has no root.
            var document = MountCounterAtOne(worldSpace);
            document.enabled = false;

            // Act — the second patch is what follows the document to its new root, with no frame to do it here.
            s_setOffset.Invoke(1);
            FlushAndLayout();
            document.enabled = true;
            s_setOffset.Invoke(2);
            FlushAndLayout();

            // Assert
            Assert.That(TextIn(document, "offset"), Is.EqualTo("2"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AHostKilledExternally_When_ItIsPatched_Then_OnlyTheNewHostsPanelSettingsRemain(bool worldSpace)
        {
            // Arrange
            Object.DestroyImmediate(MountCounterAtOne(worldSpace).gameObject);

            // Act
            s_setOffset.Invoke(1);
            FlushAndLayout();

            // Assert
            Assert.That(NewSettings(), Is.EqualTo(new[] { NewDocs()[0].panelSettings }));
        }

        [Test]
        public void Given_AComponentInAHost_When_TheHostIsKilledExternallyAndPatched_Then_ItsMountEffectDoesNotRunAgain()
        {
            // Arrange
            Object.DestroyImmediate(MountCounterAtOne(worldSpace: false).gameObject);

            // Act
            s_setOffset.Invoke(1);
            FlushAndLayout();

            // Assert
            Assert.That(s_counterMounts, Is.EqualTo(1));
        }

        #endregion

        #region Error boundary interplay

        [Component]
        private static VNode ThrowingChild() =>
            throw new System.InvalidOperationException("boundary portal boom");

        [Component(IsErrorBoundary = true)]
        private static VNode BoundaryWithPortalFallback()
        {
            Hooks.UseFallback(_ => V.Div(children: new VNode[]
            {
                V.Portal(UILayer.Topmost, children: new VNode[] { V.Div(name: "boundary-toast") }),
                V.Div(name: "fallback-body"),
            }));
            return V.Component(ThrowingChild, key: "child");
        }

        [Test]
        public void Given_AFallbackContainingALayerPortal_When_TheBoundaryCatches_Then_ThePortalMounts()
        {
            // Arrange — the abort that ends the failed pass must not also discard the deferred mount
            // the boundary's own fallback just enqueued: that enqueue belongs to a LIVE placeholder.
            // Act
            MountAndLayout(V.Component(BoundaryWithPortalFallback, key: "root"), CaughtErrors.Unlogged);

            // Assert — the fallback's toast reached the Topmost layer host.
            VisualElement toast = null;
            foreach (var doc in NewDocs())
            {
                toast ??= doc.rootVisualElement?.Q<VisualElement>("boundary-toast");
            }
            Assert.That(toast, Is.Not.Null);
        }

        [Component(IsErrorBoundary = true)]
        private static VNode PortalThenThrowerBoundary()
        {
            Hooks.UseFallback(_ => V.Div(name: "plain-fallback"));
            return V.Div(children: new VNode[]
            {
                V.Portal(UILayer.Overlay, children: new VNode[] { V.Div(name: "victim-content") }),
                V.Component(ThrowingChild, key: "child"),
            });
        }

        [Test]
        public void Given_AFailedSubtreeWithALayerPortal_When_TheBoundaryCatches_Then_ThatPortalNeverMounts()
        {
            // Arrange — the failed subtree enqueued a portal before its sibling threw; the boundary's
            // rollback detaches that placeholder, so the drain must skip the dead enqueue instead of
            // mounting content for a subtree that no longer exists.
            // Act
            MountAndLayout(V.Component(PortalThenThrowerBoundary, key: "root"), CaughtErrors.Unlogged);

            // Assert — no layer host carries the failed subtree's content.
            VisualElement victim = null;
            foreach (var doc in NewDocs())
            {
                victim ??= doc.rootVisualElement?.Q<VisualElement>("victim-content");
            }
            Assert.That(victim, Is.Null);
        }

        #endregion
    }
}
