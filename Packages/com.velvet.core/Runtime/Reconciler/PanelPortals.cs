#nullable enable
using UnityEngine.UIElements;

namespace Velvet
{
    // UI Toolkit's part of a Portal and of a WorldSpace: the elements their rows go to, and the host panels it makes for a
    // layer and for a WorldSpace.
    internal sealed class PanelPortals
    {
        private readonly ReconcilerContext _ctx;

        internal PanelPortals(ReconcilerContext ctx)
        {
            _ctx = ctx;
        }

        internal static bool IsPortal(VNode? node) => node is PortalNode or WorldSpaceNode;

        internal VisualElement? Find(VisualElement placeholder, VNode node)
            => node switch
            {
                PortalNode { Layer: { } layer } => _ctx.Host.Panels.LayerHosts.TryGetValue(layer, out var host) ? host.Content : null,
                PortalNode { TargetElement: { } held } => FiberNodePatcher.GetChildContainer(held),
                PortalNode { TargetId: { } id } => FiberPortalRegistry.Get(id) is { } registered
                    ? FiberNodePatcher.GetChildContainer(registered)
                    : null,
                _ => _ctx.Host.Panels.WorldSpaceBindings.TryGetValue(placeholder, out var record) ? record.Content : null,
            };

        internal VisualElement Open(VisualElement placeholder, VNode node, VisualElement? found, IPanel? panel)
        {
            if (found != null)
            {
                _ctx.Host.Panels.BindPortalTarget(found);
                return found;
            }
            return node is PortalNode portal
                ? OpenLayer(placeholder, panel, portal, portal.Layer!.Value)
                : OpenWorldSpace(placeholder, panel, (WorldSpaceNode)node);
        }

        private VisualElement OpenLayer(VisualElement placeholder, IPanel? panel, PortalNode node, UILayer layer)
        {
            if (!_ctx.Host.Panels.LayerHosts.TryGetValue(layer, out var layerHost) || layerHost.Document == null)
            {
                layerHost = PanelHostFactory.RaiseLayerHost(layer, panel, _ctx);
            }
            else
            {
                // Recurring re-sync point for late declaring resolution and runtime
                // drift (see SyncDeclaring).
                PanelHostFactory.SyncDeclaring(layerHost, layer, panel, _ctx);
            }
            return Join(placeholder, layerHost, node.FocusOrder);
        }

        private VisualElement OpenWorldSpace(VisualElement placeholder, IPanel? panel, WorldSpaceNode node)
        {
            var record = new PanelHostRecord();
            PanelHostFactory.RaiseWorldSpaceHost(record, node, panel, _ctx);
            _ctx.Host.Panels.WorldSpaceBindings[placeholder] = record;
            return Join(placeholder, record, node.FocusOrder);
        }

        private VisualElement Join(VisualElement placeholder, PanelHostRecord host, PanelFocusOrder focusOrder)
        {
            Carry(placeholder, host);
            FiberFocusNavigator.ConfigurePortalFocusOrder(placeholder, host, focusOrder, _ctx);
            return host.Content;
        }

        // The host of a WorldSpace goes only once the removals of its root's rows have run (WorldSpaceHostRemovalTests). A
        // pass that records those removals applies them after this, so while one is open the host waits for ReleaseRetired.
        // Layer hosts are deliberately NOT torn down here: they are shared per layer and persist until reconciler
        // disposal.
        internal void Close(VisualElement placeholder)
        {
            if (!_ctx.Host.Panels.WorldSpaceBindings.Remove(placeholder, out var record)) return;
            // Focus, if the host held any, was already rescued (ElementTeardown.RescueFocusFromWorldSpaceHost).
            if (ChildListWrites.PassIsOpen)
            {
                _ctx.Host.Panels.RetiredWorldSpaceHosts.Enqueue(record);
                return;
            }
            PanelHostFactory.Destroy(record);
        }

        // Runs from Reconciler.FinishPass, where the pass's recorded writes have applied, and from the reconciler's
        // dispose sweep.
        internal static void ReleaseRetired(ReconcilerContext ctx)
        {
            var retired = ctx.Host.Panels.RetiredWorldSpaceHosts;
            while (retired.Count > 0)
            {
                PanelHostFactory.Destroy(retired.Dequeue());
            }
        }

        // PanelState.SamePanelPortalBridges owns why a target is let go of at all.
        internal void ReleaseTarget(VisualElement target)
        {
            if (_ctx.Host.Panels.SamePanelPortalBridges.Remove(target, out var bridge)) bridge.Release();
        }

        private void Carry(VisualElement placeholder, PanelHostRecord host)
            => VelvetStyleUtilities.CarryToHost(_ctx.BatchScheduler.Anchor.ElementOrNull() ?? placeholder, host.Content);

        // A scene unload can kill a host's GameObject while the owning fiber tree survives (a persistent root
        // anchoring per-scene world-space UI). The host is given a new document here rather than with the writes, so that
        // the rows reconciled next are on a panel.
        internal HostUpdate PrepareUpdate(HostInstance instance, VNode oldNode, VNode newNode)
        {
            var placeholder = instance.Element();
            switch (newNode)
            {
                case PortalNode { Layer: { } layer }:
                    if (_ctx.Host.Panels.LayerHosts[layer].Document == null)
                    {
                        PanelHostFactory.RaiseLayerHost(layer, placeholder.panel, _ctx);
                    }
                    return new HostUpdate(instance, oldNode, newNode);
                case WorldSpaceNode newSpace:
                    var record = _ctx.Host.Panels.WorldSpaceBindings[placeholder];
                    if (record.Document == null)
                    {
                        PanelHostFactory.RaiseWorldSpaceHost(record, newSpace, placeholder.panel, _ctx);
                    }
                    return new HostUpdate(instance, oldNode, newNode);
                default:
                    return default;
            }
        }

        internal void CommitUpdate(in HostUpdate update)
        {
            var placeholder = update.Instance.Element();
            if (update.NewNode is WorldSpaceNode newSpace)
            {
                PlaceWorldSpaceHost(placeholder, (WorldSpaceNode)update.OldNode!, newSpace);
            }
            else SyncLayerHost(placeholder, (PortalNode)update.OldNode!, (PortalNode)update.NewNode!);
        }

        // The re-sync for late declaring resolution and runtime drift, and the focus order the node declares.
        private void SyncLayerHost(VisualElement placeholder, PortalNode oldNode, PortalNode newNode)
        {
            var layer = newNode.Layer!.Value;
            if (!_ctx.Host.Panels.LayerHosts.TryGetValue(layer, out var layerHost) || layerHost.Document == null)
            {
                return;
            }
            PanelHostFactory.SyncDeclaring(layerHost, layer, placeholder.panel, _ctx);
            Carry(placeholder, layerHost);
            if (oldNode.FocusOrder != newNode.FocusOrder)
            {
                FiberFocusNavigator.ConfigurePortalFocusOrder(placeholder, layerHost, newNode.FocusOrder, _ctx);
            }
        }

        // The host panel's placement, size and focus order as the node declares them, and the re-sync for late declaring
        // resolution and runtime drift (null layer: world-space panels depth-sort in the scene, not by sorting order).
        private void PlaceWorldSpaceHost(VisualElement placeholder, WorldSpaceNode oldNode, WorldSpaceNode newNode)
        {
            if (!_ctx.Host.Panels.WorldSpaceBindings.TryGetValue(placeholder, out var record) || record.Document == null)
            {
                return;
            }
            PanelHostFactory.SyncDeclaring(record, null, placeholder.panel, _ctx);
            Carry(placeholder, record);
            if (oldNode.Position != newNode.Position || oldNode.Rotation != newNode.Rotation)
            {
                record.Document.transform.SetPositionAndRotation(newNode.Position, newNode.Rotation);
            }
            if (oldNode.PanelSize != newNode.PanelSize)
            {
                record.Document.worldSpaceSize = newNode.PanelSize;
            }
            if (oldNode.FocusOrder != newNode.FocusOrder)
            {
                FiberFocusNavigator.ConfigurePortalFocusOrder(placeholder, record, newNode.FocusOrder, _ctx);
            }
        }
    }
}
