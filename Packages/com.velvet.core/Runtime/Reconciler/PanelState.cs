#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    internal readonly record struct SamePanelBridge(Action Release);

    // The panels one mounted tree shows on, and the targets its Portals hold on them.
    internal sealed class PanelState
    {
        private readonly ReconcilerContext _ctx;

        internal PanelState(ReconcilerContext ctx) => _ctx = ctx;

        // Guards FiberCrossPanelPointerRouter.AttachToMainPanel against attaching twice on the same
        // main panel — V.Mount is idempotent-safe to call from a component's own render (uncommon but
        // not disallowed) and the router's TrickleDown listeners must not stack.
        internal bool CrossPanelRouterAttached { get; set; }

        // The VisualElement V.Mount attached this context's root fiber to. Recorded so a framework
        // host panel (layer or world-space) that currently holds focus can hand it back here before
        // being torn down — the host's own FocusController is destroyed along with its GameObject
        // (world-space) or reused across children (layer), so without this, focus would either
        // dangle on a defunct panel or simply vanish, leaving keyboard input going nowhere until the
        // app author notices and refocuses something manually.
        internal VisualElement? MainPanelRoot { get; set; }

        // The element whose own and ancestors' stylesheets declare the theme tokens this mount reads (StyleThemeTokens).
        internal VisualElement? ThemeRoot { get; set; }

        // Framework-owned layer host panels (V.Portal(layer:)), one per UILayer, created lazily at
        // the first mount that needs the layer and shared by every portal on it. NOT a pure
        // side-table: each record owns a live GameObject plus runtime-created panel assets, torn
        // down by the reconciler dispose sweep. Hosts persist across child removals — a layer whose
        // last portal left keeps its (empty, cheap) host so toggling portals does not churn panels.
        public Dictionary<UILayer, PanelHostRecord> LayerHosts { get; } = new();

        // Framework-owned world-space host panels (V.WorldSpace), one per placeholder. NOT a pure
        // side-table: each record owns a live GameObject plus runtime-created panel assets,
        // destroyed by FiberElementCleaner when the placeholder leaves the tree and swept at
        // reconciler disposal.
        public Dictionary<VisualElement, PanelHostRecord> WorldSpaceBindings { get; } = new();

        // World-space hosts whose placeholder was torn down while a pass was open, destroyed once the
        // pass's recorded removals have landed (PanelPortals.ReleaseRetired).
        internal Queue<PanelHostRecord> RetiredWorldSpaceHosts { get; } = new();

        // Same-panel portal targets as PortalRecord records them — the content container of the element a
        // registered id names (V.Portal(targetId:)) or the caller passed (V.Portal(target:)) — mapped to the
        // bridge each carries, whose Release lets go of the target's hold on FiberCrossPanelEventDispatcher's
        // synthetic-bubbling listeners and removes the missing-sheet watch. Doubles as the attach-once guard
        // BindPortalTarget checks, since multiple Portals — or repeated mounts of the same Portal — commonly resolve to the SAME target
        // and re-attaching would stack
        // duplicate callbacks. The guard is scoped to
        // this one context: a second, independently mounted reconciler whose own Portal resolves to the
        // same registered target attaches its own bridge through its own instance of this dictionary,
        // since it has no way to see this one. Harmless — each listener's walk attributes rows through its own
        // context's PortalState and invokes through that context's EventManager, so a row of the other
        // context's portal resolves to no placeholder here and reaches only physical ancestors, which the walk
        // leaves to native dispatch — just redundant scanning on every event that reaches the shared target.
        // Released by FiberElementCleaner.CleanupPortal once no live Portal resolves to the element any
        // more, and swept at Reconciler.Dispose for whatever the teardown order leaves behind. A target
        // the caller passed outright is routinely one Velvet itself rendered — an element reached
        // through a refCallback dies with the row that produced it — so an entry held past the last
        // Portal pins a dead element and its callbacks for the reconciler's whole life. The Dispose
        // sweep stays necessary on top: a target the app owns independently commonly outlives this
        // reconciler, so callbacks left attached past disposal would hold a closure over a dead
        // ReconcilerContext on still-live app UI — mirroring NavigatorAttachments' identical "panel
        // roots... can outlive this reconciler" teardown rationale.
        public Dictionary<VisualElement, SamePanelBridge> SamePanelPortalBridges { get; } = new();

        // The declaring panel's driving UIDocument per panel, filled by
        // PanelHostFactory.ResolveDeclaring so each distinct declaring panel costs one
        // FindObjectsOfTypeAll scan per reconciler instead of one per host mount. Only the document
        // lookup is cached — the settings and the sorting base are re-read live so runtime changes
        // propagate — and only successful resolutions land here (a miss must stay retryable for the
        // late-declaring upgrade).
        public Dictionary<IPanel, UIDocument> DeclaringSettingsCache { get; } = new();

        // Declaring panels whose resolution MISSED during the current top-level pass. A miss means a
        // full FindObjectsOfTypeAll scan found nothing, and every further host mount in the same
        // pass would repeat that scan for the same answer; the set clears at the top-level boundary
        // so a panel that gains a driving document later still resolves on the next pass (the
        // late-declaring upgrade path).
        public HashSet<IPanel> DeclaringResolveMisses { get; } = new();

        // For each Portal that starts rendering into an element it does not own: a mount, and a retarget or a heal of one
        // mounted before its id was registered (PanelPortals.Open).
        internal void BindPortalTarget(VisualElement target)
        {
            if (SamePanelPortalBridges.ContainsKey(target)) return;
            // Containment follows portal content into the target's panel, which the navigator must listen on.
            var releaseNavigatorHold = FiberFocusNavigator.HoldAttached(target, _ctx);
            // On the element whose contentContainer target is, where there is one, so that element's own
            // callbacks — a ScrollView's scroll — answer an event from the portal's children before the bridge
            // hands it to the declaring tree, as they answer one from the element's own children.
            var anchor = ContentOwnerOf(target) ?? target;
            var detachBridge = FiberCrossPanelEventDispatcher.AttachBridge(anchor, _ctx);
            var sheetWatch = VelvetStyleUtilities.WatchForMissingSheet(target);
            SamePanelPortalBridges[target] = new SamePanelBridge(() =>
            {
                detachBridge();
                sheetWatch.Dispose();
                releaseNavigatorHold?.Invoke();
            });
        }

        // The rows a same-panel portal has in its target, each held for the default family (DefaultFamilyRoots) and
        // for transition-behavior (StyleTransitionBehavior) in place of the target, which other code owns along with
        // its other children, as createPortal leaves body's alone.
        private readonly Dictionary<VisualElement, IDisposable> _portalRowFamilies = new();
        private readonly HashSet<VisualElement> _portalRows = new();
        private readonly List<VisualElement> _portalRowsLeft = new();
        private readonly List<HostInstance> _portalRowsRead = new();

        // Brings the held rows in line with the rows the portals hold now. Called where a pass has placed every row.
        internal void SyncPortalRowFamilies()
        {
            if (_ctx.PortalState.Count == 0 && _portalRowFamilies.Count == 0) return;

            _portalRows.Clear();
            foreach (var info in _ctx.PortalState.Values)
            {
                var target = info.Target;
                if (target.IsNone || !SamePanelPortalBridges.ContainsKey(target.Element())) continue;

                _portalRowsRead.Clear();
                _ctx.ChildLists.Rows(info.Container.AsInstance(), 0, int.MaxValue, _portalRowsRead);
                foreach (var row in _portalRowsRead)
                {
                    // A row FiberZLayerCoordinator relocates keeps only a placeholder in its slot.
                    _portalRows.Add(_ctx.HostConfig.SlotOwnerOf(row).Element());
                }
            }
            _portalRowsRead.Clear();

            _portalRowsLeft.Clear();
            foreach (var row in _portalRowFamilies.Keys)
            {
                if (!_portalRows.Contains(row)) _portalRowsLeft.Add(row);
            }
            foreach (var row in _portalRowsLeft)
            {
                _portalRowFamilies[row].Dispose();
                _portalRowFamilies.Remove(row);
            }
            foreach (var row in _portalRows)
            {
                if (!_portalRowFamilies.ContainsKey(row)) _portalRowFamilies[row] = new RowHolds(row);
            }
        }

        private sealed class RowHolds : IDisposable
        {
            private readonly IDisposable _family;
            private readonly IDisposable _transitionBehavior;

            public RowHolds(VisualElement row)
            {
                _family = DefaultFamilyRoots.Hold(row);
                _transitionBehavior = StyleTransitionBehavior.Hold(row);
            }

            public void Dispose()
            {
                _family.Dispose();
                _transitionBehavior.Dispose();
            }
        }

        // Every row's hold, given back when the reconciler is disposed.
        internal void ReleasePortalRowFamilies()
        {
            // MUTANT_SURVIVES(unreachable, line removed): no case leaves a row in the table by now, since the unmount
            // reconcile ahead of Dispose ends in a pass whose sync releases each row its cleanup took out of
            // PortalState; this is for a pass parked at Dispose, a shape no fixture builds.
            foreach (var hold in _portalRowFamilies.Values) hold.Dispose();
            // MUTANT_SURVIVES(equivalent, line removed): a disposed context runs no pass that reads the table.
            _portalRowFamilies.Clear();
        }

        // The Portal row is one of the rows of, or null for a row of its parent's own: the logical parent both the
        // synthetic-bubbling walk and the focus navigator read.
        internal VisualElement? PortalHoldingRow(VisualElement row)
        {
            var portals = _ctx.PortalState;
            if (portals.Count == 0 || ElementLists.PortalOf(row) is not { } portal) return null;
            return portals.TryGetValue(portal.Placeholder, out var held) && ReferenceEquals(held.Container, portal)
                ? portal.Placeholder.Element()
                : null;
        }

        // The ancestor whose contentContainer container is, or null where container is its own.
        private static VisualElement? ContentOwnerOf(VisualElement container)
        {
            var ancestor = ElementLists.Above(container);
            while (ancestor != null && !ReferenceEquals(ancestor.contentContainer, container))
            {
                ancestor = ElementLists.Above(ancestor);
            }
            return ancestor;
        }
    }
}
