#nullable enable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
// Below 6.5 the enum is nested in UIDocument; Test ▸ newest-editor-compile compiles the side above it.
#if !UNITY_6000_5_OR_NEWER
using WorldSpaceSizeMode = UnityEngine.UIElements.UIDocument.WorldSpaceSizeMode;
#endif

namespace Velvet
{
    internal sealed class PanelHostContent : VisualElement
    {
        internal PanelHostContent()
        {
            name = "velvet-host-content";
            pickingMode = PickingMode.Ignore;
            AddToClassList("unity-ui-document__root");
        }

        // Not through ChildListWrites, which records a write made during a walk: the caller reads the panel this puts the
        // element on, and an aborted pass would leave it out of the root for good.
        internal void MoveTo(VisualElement documentRoot) => documentRoot.Add(this);

        // The top of the tree element stands in, null while it is on no panel. What has to run on after a host's panel is
        // replaced is scheduled and keyed on this: the host's children leave the panel's visual tree there.
        internal static VisualElement? TreeOf(VisualElement element)
        {
            if (element.panel == null) return null;
            for (var a = element; a != null; a = a.hierarchy.parent)
            {
                if (a is PanelHostContent) return a;
            }
            return element.panel.visualTree;
        }
    }

    // A framework-owned host panel backing a layer portal or a world-space node. The UIDocument is
    // the stored handle the GameObject derives from; Settings outlives a document its scene took. BaseOrder is the
    // sorting base the host was anchored to, recorded so a portal declared INSIDE this host anchors
    // to the SAME base instead of compounding this host's own layer offset on top.
    // DeclaringResolved is false while the host was configured from defaults because no declaring
    // panel settings were resolvable yet; the passes that touch the host keep re-syncing through
    // PanelHostFactory.SyncDeclaring (late resolution and runtime drift alike). Held in
    // PanelState.LayerHosts / WorldSpaceBindings; destroyed by FiberElementCleaner
    // (world-space, behind its placeholder) and the reconciler dispose sweep.
    internal sealed class PanelHostRecord
    {
        // What the host's portals render into, a child of the document's root. The document builds a new root where
        // the engine drops the panel, and dies with its scene; this element is moved to the root that follows, so what
        // stands in it stays mounted.
        public readonly PanelHostContent Content = new();

        // Replaced where a scene unload killed the one before it.
        public UIDocument Document = null!;

        // The document root holding Content.
        public VisualElement? Root;
        public float BaseOrder;
        public bool DeclaringResolved;
        public IPanel? DeclaringPanel;

        // Lets go of the hold Root takes on FiberCrossPanelEventDispatcher's listeners, which the event manager keeps
        // for as long as its reconciler lives.
        public System.Action? ReleaseBridge;

        // The holds Content takes.
        public System.Action? ReleaseContent;

        public GameObject? Host => Document != null ? Document.gameObject : null;
        public PanelSettings? Settings;
    }

    // Creates and destroys the framework-owned host panels behind V.Portal(layer:) and
    // V.WorldSpace. A host is an ordinary UIDocument-driven runtime panel whose base settings
    // (theme, scaling, text settings, target display) copy the panel the portal was DECLARED on, so
    // layer and world-space UI resolves the same styles as the tree it logically belongs to. A layer
    // host also copies its target texture (CopyTargetTexture).
    internal static class PanelHostFactory
    {
        // Layer sorting relative to the resolved sorting base. The gaps leave room for user panels
        // to slot between the framework layers without colliding with them.
        private const float BackgroundSortingOffset = -100f;
        private const float OverlaySortingOffset = 100f;
        private const float TopmostSortingOffset = 200f;

#pragma warning disable CS8524 // no discard arm: a new layer has to declare its own offset
        private static float SortingOffset(UILayer layer) => layer switch
        {
            UILayer.Background => BackgroundSortingOffset,
            UILayer.Overlay => OverlaySortingOffset,
            UILayer.Topmost => TopmostSortingOffset,
        };
#pragma warning restore CS8524

        // One empty theme shared by every host whose declaring panel resolves none, and by a
        // VelvetPreviewPanel built without a theme: panel creation warns loudly about a
        // missing theme, and per-panel instances would pile up one ScriptableObject per panel for
        // identical default styling. Never destroyed (no panel owns it); HideAndDontSave keeps it out
        // of scenes and saves, and a domain reload simply recreates it on demand.
        private static ThemeStyleSheet? s_sharedEmptyTheme;

        internal static ThemeStyleSheet SharedEmptyTheme
        {
            get
            {
                if (s_sharedEmptyTheme == null)
                {
                    s_sharedEmptyTheme = ScriptableObject.CreateInstance<ThemeStyleSheet>();
                    s_sharedEmptyTheme.name = "VelvetSharedEmptyTheme";
                    s_sharedEmptyTheme.hideFlags = HideFlags.HideAndDontSave;
                }
                return s_sharedEmptyTheme;
            }
        }

        // One screen-space host panel for a UILayer, sorted around the resolved base order: the one the layer has, or
        // a new one. A record whose GameObject a scene unload killed takes the new document, so the portals already in
        // it stay mounted.
        public static PanelHostRecord RaiseLayerHost(UILayer layer, IPanel? declaringPanel, ReconcilerContext ctx)
        {
            // Ahead of the parts it is applied to: a layer naming no offset throws here, and the record
            // goes into PanelState.LayerHosts only at the end.
            var offset = SortingOffset(layer);
            if (!ctx.Host.Panels.LayerHosts.TryGetValue(layer, out var record)) record = new PanelHostRecord();
            var (declaring, baseOrder) = ResolveDeclaring(declaringPanel, ctx);
            var settings = CreateHostParts(record, $"VelvetLayer-{layer}", declaring);
            if (declaring != null)
            {
                CopyTargetTexture(declaring, settings);
            }
            settings.sortingOrder = baseOrder + offset;
            Open(record, settings, declaringPanel, declaring != null, baseOrder, ctx);
            ctx.Host.Panels.LayerHosts[layer] = record;
            return record;
        }

        // One world-space host panel for a V.WorldSpace instance: render mode WorldSpace, a fixed
        // virtual panel resolution, and the node's transform on the host GameObject (a root
        // world-space document follows its GameObject transform). record is a new one, or one whose GameObject a scene
        // unload killed.
        public static void RaiseWorldSpaceHost(
            PanelHostRecord record, WorldSpaceNode node, IPanel? declaringPanel, ReconcilerContext ctx)
        {
            var (declaring, baseOrder) = ResolveDeclaring(declaringPanel, ctx);
            var settings = CreateHostParts(record, "VelvetWorldSpace", declaring);
            settings.renderMode = PanelRenderMode.WorldSpace;
            record.Document.transform.SetPositionAndRotation(node.Position, node.Rotation);
            Open(record, settings, declaringPanel, declaring != null, baseOrder, ctx);
            // The document derives its root sizing from (settings, size mode, size) but only
            // re-derives on a VALUE change, and the attach itself never re-runs it — so both size
            // settings are driven after the attach, with the mode round-tripped so the fixed
            // sizing is derived exactly once against the live world-space settings even when the
            // requested size equals the document's own defaults.
            record.Document.worldSpaceSizeMode = WorldSpaceSizeMode.Dynamic;
            record.Document.worldSpaceSize = node.PanelSize;
            record.Document.worldSpaceSizeMode = WorldSpaceSizeMode.Fixed;
        }

        private static void Open(PanelHostRecord record, PanelSettings settings, IPanel? declaringPanel,
            bool declaringResolved, float baseOrder, ReconcilerContext ctx)
        {
            record.BaseOrder = baseOrder;
            record.DeclaringResolved = declaringResolved;
            AttachDocument(record.Document, settings);
            record.DeclaringPanel = declaringPanel;
            ApplyRootSetup(record, record.Root, ctx);
            if (record.ReleaseContent == null)
            {
                record.ReleaseContent = DefaultFamilyRoots.Hold(record.Content).Dispose;
                record.ReleaseContent += StyleTransitionBehavior.Hold(record.Content).Dispose;
            }
            PanelHostRootWatch.Watch(record, ctx);
        }

        // Moves the host onto the root its document has now, where that is another one than Root and is on a panel.
        internal static void FollowRoot(PanelHostRecord record, ReconcilerContext ctx)
        {
            var root = record.Document != null ? record.Document.rootVisualElement : null;
            if (root?.panel == null) return;
            if (!ReferenceEquals(root, record.Root)) ApplyRootSetup(record, record.Root, ctx);
        }

        // What a host's root carries, applied to the first root and again to each root the document builds after it,
        // so a rebuilt root is set up as the first was. previousRoot is the root being replaced, null for the first.
        internal static void ApplyRootSetup(PanelHostRecord record, VisualElement? previousRoot, ReconcilerContext ctx)
        {
            var root = record.Document.rootVisualElement;
            record.Root = root;
            RecordDeclaringRoot(record, record.DeclaringPanel);
            record.ReleaseBridge?.Invoke();
            record.ReleaseBridge = FiberCrossPanelEventDispatcher.AttachBridge(root, ctx);
            FiberFocusNavigator.EnsureAttached(root, ctx);
            if (previousRoot != null)
            {
                FiberFocusNavigator.RekeyChainedHost(previousRoot, root, ctx);
            }
            VelvetStyleUtilities.PinBox(root);
            // After the setup above, which what the move attaches to the new panel reads.
            record.Content.MoveTo(root);
            if (previousRoot == null) return;
            ctx.Host.Styling.RelationalTreeWatch.Watch(root.panel);
            // It holds the root its panel had, which no pointer event reaches any more.
            var drag = ctx.Host.DragAndDrop.ActiveDrag;
            if (drag != null && record.Content.Contains(drag.Source)) drag.CancelForTeardown();
        }

        // The host's breakpoints answer the declaring panel's width: StyleResponsiveScope owns why.
        private static void RecordDeclaringRoot(PanelHostRecord record, IPanel? declaringPanel)
        {
            var panel = record.Root?.panel;
            if (declaringPanel != null && panel != null)
            {
                StyleResponsiveScope.RecordDeclaringRoot(panel.visualTree, declaringPanel.visualTree);
            }
        }

        // Late resolution and runtime drift, handled at one recurring re-sync point: a host created
        // while the declaring panel was unresolvable (a headless mount, a panel that gained settings
        // later) keeps defaults until the first resolution lands here, and an already-resolved host
        // re-copies whenever the declaring panel's settings were mutated at runtime (a theme swap, a
        // scale change) — the copy is a snapshot, so the passes that touch the host re-check it.
        // Layer hosts also re-anchor their sorting; world-space callers pass null (their panels
        // depth-sort in the scene, not by sorting order).
        public static void SyncDeclaring(PanelHostRecord record, UILayer? layer, IPanel? declaringPanel, ReconcilerContext ctx)
        {
            record.DeclaringPanel = declaringPanel ?? record.DeclaringPanel;
            FollowRoot(record, ctx);
            RecordDeclaringRoot(record, declaringPanel);
            var (declaring, baseOrder) = ResolveDeclaring(declaringPanel, ctx);
            var settings = record.Settings;
            if (declaring == null || settings == null)
            {
                return;
            }
            // Compare-and-assign inside the copy: one field list serves both drift detection and the
            // re-copy (twin lists would drift apart), and untouched fields never re-dirty the panel.
            var copied = CopyDeclaringSettings(declaring, settings);
            if (layer != null)
            {
                copied |= CopyTargetTexture(declaring, settings);
            }
            var rebased = !record.DeclaringResolved || record.BaseOrder != baseOrder;
            record.BaseOrder = baseOrder;
            record.DeclaringResolved = true;
            if ((copied || rebased) && layer is { } resolvedLayer)
            {
                settings.sortingOrder = baseOrder + SortingOffset(resolvedLayer);
            }
        }

        // The shared skeleton: the hidden GameObject + document + a runtime PanelSettings carrying
        // the declaring panel's base configuration. The settings are returned unattached — callers
        // finish configuring them first, then AttachDocument assigns them (the assignment is what
        // creates the backing panel, so it must see the final configuration).
        private static PanelSettings CreateHostParts(PanelHostRecord record, string name, PanelSettings? declaring)
        {
            var hostObject = new GameObject(name);
            VelvetObjectUtil.HideFrameworkSceneObject(hostObject);
            var document = hostObject.AddComponent<UIDocument>();
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            if (declaring != null)
            {
                CopyDeclaringSettings(declaring, settings);
            }
            if (settings.themeStyleSheet == null)
            {
                // No resolvable theme (a headless declaring panel, or one whose settings carry
                // none): panel creation warns loudly about a missing theme, so hand it the shared
                // empty one — default styling, quiet creation.
                settings.themeStyleSheet = SharedEmptyTheme;
            }
            // The settings of a document a scene unload killed are in no scene.
            if (record.Settings != null) VelvetObjectUtil.Destroy(record.Settings);
            record.Document = document;
            record.Settings = settings;
            return settings;
        }

        // Assigning panelSettings is the attach: it inserts the document's root into the settings'
        // (lazily created) panel. Kept last so the panel comes up with the finished configuration.
        private static void AttachDocument(UIDocument document, PanelSettings settings)
            => document.panelSettings = settings;

        // The base configuration a host copies from the panel its portal was declared on, written
        // compare-and-assign so the return value doubles as the drift signal. The shared empty theme
        // stands in when the declaring panel carries none — writing a null theme through would
        // re-trigger the loud missing-theme warning on the live panel.
        private static bool CopyDeclaringSettings(PanelSettings from, PanelSettings to)
        {
            var changed = false;
            var theme = from.themeStyleSheet != null ? from.themeStyleSheet : SharedEmptyTheme;
            if (to.themeStyleSheet != theme)
            {
                to.themeStyleSheet = theme;
                changed = true;
            }
            if (to.scaleMode != from.scaleMode)
            {
                to.scaleMode = from.scaleMode;
                changed = true;
            }
            if (to.scale != from.scale)
            {
                to.scale = from.scale;
                changed = true;
            }
            if (to.referenceResolution != from.referenceResolution)
            {
                to.referenceResolution = from.referenceResolution;
                changed = true;
            }
            if (to.screenMatchMode != from.screenMatchMode)
            {
                to.screenMatchMode = from.screenMatchMode;
                changed = true;
            }
            if (to.match != from.match)
            {
                to.match = from.match;
                changed = true;
            }
            if (to.referenceDpi != from.referenceDpi)
            {
                to.referenceDpi = from.referenceDpi;
                changed = true;
            }
            if (to.fallbackDpi != from.fallbackDpi)
            {
                to.fallbackDpi = from.fallbackDpi;
                changed = true;
            }
            if (to.textSettings != from.textSettings)
            {
                to.textSettings = from.textSettings;
                changed = true;
            }
            if (to.targetDisplay != from.targetDisplay)
            {
                to.targetDisplay = from.targetDisplay;
                changed = true;
            }
            return changed;
        }

        // A layer host draws where the panel its portal was declared on draws: into that panel's target
        // texture when it has one, sorted around it there as it is on the screen. A world-space host
        // draws in the scene instead, so it never takes this.
        private static bool CopyTargetTexture(PanelSettings from, PanelSettings to)
        {
            if (to.targetTexture == from.targetTexture)
            {
                return false;
            }
            to.targetTexture = from.targetTexture;
            return true;
        }

        // Resolves the declaring panel's own PanelSettings plus the sorting BASE that portals
        // declared on that panel anchor to. Resolution goes through the public UIDocument surface
        // (the document whose live root sits on the panel; FindObjectsOfTypeAll sees hidden
        // documents). When that document is one of OUR host records, the record's stored BaseOrder
        // is reused as the base — a Background portal declared inside a Topmost host must still
        // sort against the ORIGINAL panel rather than compound the Topmost offset. Successful
        // resolutions are cached per declaring panel (one scan per distinct panel per reconciler);
        // failures are remembered only for the current top-level pass, so a panel that gains a
        // driving document later still resolves on a later pass (the late-declaring upgrade path).
        private static (PanelSettings? Settings, float BaseOrder) ResolveDeclaring(IPanel? declaringPanel, ReconcilerContext ctx)
        {
            if (declaringPanel == null)
            {
                return (null, 0f);
            }
            if (ctx.Host.Panels.DeclaringSettingsCache.TryGetValue(declaringPanel, out var cachedDocument)
                && cachedDocument != null && cachedDocument.panelSettings != null)
            {
                // Only the document lookup is cached; the settings and the sorting base are re-read
                // live so a runtime sortingOrder change (or a nested host re-anchoring) reaches
                // later syncs. A cached document killed externally falls through to a fresh scan.
                return (cachedDocument.panelSettings, DeriveBaseOrder(cachedDocument, ctx));
            }
            if (ctx.Host.Panels.DeclaringResolveMisses.Contains(declaringPanel))
            {
                return (null, 0f);
            }
            foreach (var document in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (document == null
                    || document.rootVisualElement?.panel != declaringPanel
                    || document.panelSettings == null)
                {
                    continue;
                }
                ctx.Host.Panels.DeclaringSettingsCache[declaringPanel] = document;
                return (document.panelSettings, DeriveBaseOrder(document, ctx));
            }
            ctx.Host.Panels.DeclaringResolveMisses.Add(declaringPanel);
            return (null, 0f);
        }

        // The sorting base portals declared on this document anchor to: one of OUR host records
        // anchors to that record's own live base (a Background portal declared inside a Topmost host
        // must sort against the ORIGINAL panel rather than compound the Topmost offset), and a plain
        // user panel anchors to its settings' current sortingOrder.
        private static float DeriveBaseOrder(UIDocument document, ReconcilerContext ctx)
        {
            foreach (var record in ctx.Host.Panels.LayerHosts.Values)
            {
                if (record.Document == document)
                {
                    return record.BaseOrder;
                }
            }
            foreach (var record in ctx.Host.Panels.WorldSpaceBindings.Values)
            {
                if (record.Document == document)
                {
                    return record.BaseOrder;
                }
            }
            return document.panelSettings.sortingOrder;
        }

        // Destroys everything a record owns: the host GameObject (detaching the document from its
        // panel) and the runtime-created assets. Null-tolerant so a partially dead record
        // (scene unload) still releases the rest.
        public static void Destroy(PanelHostRecord record)
        {
            // Cleared once released, so the record gives up its holds at most once and never one a portal on
            // the same root holds.
            record.ReleaseBridge?.Invoke();
            record.ReleaseBridge = null;
            record.ReleaseContent?.Invoke();
            record.ReleaseContent = null;
            var host = record.Host;
            if (host != null)
            {
                VelvetObjectUtil.Destroy(host);
            }
            if (record.Settings != null)
            {
                VelvetObjectUtil.Destroy(record.Settings);
            }
        }
    }
}
