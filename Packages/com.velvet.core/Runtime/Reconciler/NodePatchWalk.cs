#nullable enable
using System;

namespace Velvet
{
    // The walk's part of patching one node: the host writes the instance itself in steps (HostUpdateStep), and between
    // them this reconciles the node's children under the scopes and context the node hands them, beside the
    // bookkeeping those reconciles keep in the walk.
    internal sealed class NodePatchWalk
    {
        private readonly ReconcilerContext _ctx;
        private readonly FiberNodePatcher _patcher;
        private IReconcilerHost _host = null!;

        public NodePatchWalk(ReconcilerContext ctx, FiberNodePatcher patcher)
        {
            _ctx = ctx;
            _patcher = patcher;
        }

        internal FiberNodePatcher Patcher => _patcher;

        internal void SetHost(IReconcilerHost host)
        {
            if (_host != null)
            {
                throw new System.InvalidOperationException("[NodePatchWalk] SetHost called twice");
            }
            _host = host;
        }

        // Applies the oldNode → newNode diff to the existing element.
        // Contract (important): a patch must not modify the childCount or child order of element's parent.
        // Reconciling the child container (children of element itself) is not subject to this constraint, but
        // removing/inserting the element from its parent is forbidden. The diff inserts new leaves by slot, so a
        // patch that moved the slots would have a later insert land in the wrong place. New VNode types must preserve
        // this contract.
        // Returns what occupies the element's slot as the patch leaves it, before a z-layer relocation the pass settles
        // later: that one is settled where the pass applies its recorded writes
        // (FiberZLayerCoordinator.SettlePatched), and the slot keeps the occupant it held before the patch until then.
        internal HostInstance PatchNode(HostInstance element, VNode? oldNode, VNode? newNode)
        {
            var instance = _ctx.HostConfig.NodeInstanceOf(element);
            switch (newNode)
            {
                case BaseElementNode node when oldNode is BaseElementNode:
                    PatchElement(instance, oldNode, node);
                    break;
                case TextNode when oldNode is TextNode:
                    PatchText(instance, oldNode, newNode);
                    break;
                case VirtualListNode when oldNode is VirtualListNode:
                    PatchList(instance, oldNode, newNode);
                    break;
                // AnimatePresence is DOM-less (inline-expanded by ChildReconciler), so it is never a
                // patchable leaf — no case here.
                case PortalNode when oldNode is PortalNode:
                case WorldSpaceNode when oldNode is WorldSpaceNode:
                    PatchPortal(instance, oldNode, newNode);
                    break;
                case ContextProviderNode node when oldNode is ContextProviderNode oldProvider:
                    ReconcileUnderProvider(instance, oldProvider, node);
                    _ctx.HostCommit.UpdateRows(instance);
                    break;
                case ComponentNode node when oldNode is ComponentNode:
                    _patcher.HandleComponentMount(instance.Element(), node);
                    break;
            }
            _ctx.RecordElementNode(instance, newNode);
            return _ctx.HostConfig.RowOf(instance);
        }

        private void PatchText(HostInstance instance, VNode oldNode, VNode newNode)
        {
            var staged = _ctx.HostCommit.StagesUpdates(instance);
            var update = _ctx.HostConfig.PrepareUpdate(instance, oldNode, newNode);
            if (!update.Instance.IsNone) _ctx.HostCommit.UpdateBeforeChildren(update, staged);
        }

        // Its update is all behind its rows.
        private void PatchList(HostInstance instance, VNode oldNode, VNode newNode)
        {
            var update = _ctx.HostConfig.PrepareUpdate(instance, oldNode, newNode);
            if (update.Instance.IsNone) return;
            _ctx.HostConfig.RenderOwnRows(update, RowsToRender(oldNode, newNode));
            _ctx.HostCommit.UpdateAfterChildren(update, _ctx.HostCommit.StagesUpdates(instance));
        }

        // A list handed back by instance does not ask its renderer for new rows, as React bails an element it is handed
        // again. With nothing owed below it renders no row: a row that reads a changed context is scheduled as every
        // consumer is (GeneralPathReconciler.NotifyContextValueChange). With work owed below, or where
        // the walk patches every node (ReconcilerContext.PatchesEveryNode), its rows are patched with the nodes they were rendered from, so that a
        // row owed a render that no flush gives it, or a Motion's play back, is reached.
        private OwnRows RowsToRender(VNode oldNode, VNode newNode)
        {
            if (!ReferenceEquals(oldNode, newNode)) return OwnRows.Render;
            return !_ctx.PatchesEveryNode && _host.NothingOwedBelow() ? OwnRows.Keep : OwnRows.Revisit;
        }

        // BaseElementNode children are inline-expanded by both the initial CreateElement chain (which routes through
        // ReconcileChildren) and this patch path. Keeping both passes on the same expansion strategy means
        // ComponentNode siblings under an ElementNode appear as direct VE children — never wrapped in the container
        // the wrapper-mount path uses, which would put an element between this container and each Component's
        // output.
        private void PatchElement(HostInstance instance, VNode oldNode, BaseElementNode node)
        {
            var host = _ctx.HostConfig;
            var staged = _ctx.HostCommit.StagesUpdates(instance);
            var update = host.PrepareUpdate(instance, oldNode, node);
            _ctx.HostCommit.UpdateBeforeChildren(update, staged);
            // Mirror the create path's anchor-element recording: a presence keyed child that REUSES its
            // element (a ghost's old-side reproduction, a cancelled exit's re-entry) reaches its Motion
            // through this patch, and the expansion still needs the Motion's own element to dispatch
            // variant enter/exit against, as soon as the emission holding this patch returns
            // (GeneralPathReconciler.EmitPresenceChildAsAnchor).
            if (node is MotionNode && ReferenceEquals(node, _ctx.PresenceAnchorMotion))
            {
                _ctx.PresenceAnchorMotionElement = instance;
            }
            host.EnterChildren(update);
            try
            {
                _host.ReconcileChildren(host.ContainerOf(instance).Element(),
                    ((BaseElementNode)oldNode).Children ?? Array.Empty<VNode>(), node.Children ?? Array.Empty<VNode>());
                // In the walk rather than with the update, since SyncRefCallback queues the setup under the fiber and
                // pass current at the call and sends a dropped ref's cleanup failure to that fiber's boundary, which a
                // call deferred past the walk would read as whatever is current then.
                _ctx.SyncRefCallback(instance, node.RefCallback);
            }
            finally
            {
                host.ExitChildren(update);
            }
            host.ChildrenReconciled(update);
            _ctx.HostCommit.UpdateAfterChildren(update, staged);
        }

        private void PatchPortal(HostInstance placeholder, VNode oldNode, VNode newNode)
        {
            var patch = _patcher.PreparePortal(placeholder, oldNode, newNode);
            if (patch.Container is not { } container) return;
            ReconcilePortalRows(ref patch);
            // The target's other children count as siblings too, other Portals' among them.
            _ctx.HostCommit.UpdateRows(container.AsInstance());
        }

        private void ReconcilePortalRows(ref FiberNodePatcher.PortalPatch patch)
        {
            var placeholder = patch.Element;
            var container = patch.Container!;
            // Restored rather than cleared: a Portal declared inside another Portal's children patches from
            // within this call, and what the outer one mounts after that returns is still the outer one's.
            var enclosingPortal = _ctx.CurrentPortalPlaceholder;
            _ctx.CurrentPortalPlaceholder = placeholder.AsInstance();
            var around = _ctx.Pass.EnterPortal(placeholder.AsInstance());
            var enclosingChildScope = _ctx.EnterPortalChildKeyScope(placeholder.AsInstance());
            _patcher.OpenPortalRows(ref patch);
            var detachedHost = DetachedHost.OfPlaceholder(placeholder.AsInstance(), _ctx.FiberStack.Current);
            detachedHost.Capture(_ctx, patch.NewChildren);
            var enclosingFrame = _ctx.ComponentContextStack.EnterFrame(detachedHost);
            var mounted = false;
            try
            {
                PointerEventsScope.NoteReconciledInto(_ctx, _ctx.ChildLists.HostOf(container.AsInstance()).Element());
                _host.ReconcileChildren(container, patch.OldChildren, patch.NewChildren);
                mounted = true;
            }
            finally
            {
                _ctx.ComponentContextStack.ExitFrame(enclosingFrame);
                _ctx.ExitPortalChildKeyScope(enclosingChildScope);
                _ctx.CurrentPortalPlaceholder = enclosingPortal;
                _ctx.Pass.Around = around;
                _patcher.ClosePortalRows(ref patch, mounted);
            }
        }

        // A Provider patched as a node of its own, which a VirtualList row's item node is
        // (FiberNodeFactory.CreateForContextProviderNode is reached the same way), where
        // GeneralPathReconciler.ExpandInlineRecursive's inline Provider expansion does not apply: the new value is
        // pushed, and a changed one propagated, before the children reconcile under it.
        private void ReconcileUnderProvider(HostInstance container, ContextProviderNode oldNode, ContextProviderNode newNode)
        {
            // Put back as GeneralPathReconciler puts it back around each walk. A VirtualList row's own patch reaches
            // this with no walk around it where the fast path reconciles the whole output of the component rendering
            // the list, or where a scroll renders the row, and the flag would otherwise outlive the pass and keep the
            // next pass's changed Provider from starting a propagation generation of its own
            // (FiberTreeTraversal.NotifyContextChanged).
            var enclosingValueChanged = _ctx.ContextValueChanged;
            newNode.PushContext(_ctx.ComponentContextStack);
            try
            {
                if (newNode.HasValueChanged(oldNode))
                {
                    _host.NotifyContextValueChange(newNode);
                }
                _host.ReconcileChildren(container.Element(), oldNode.Children ?? Array.Empty<VNode>(),
                    newNode.Children ?? Array.Empty<VNode>());
            }
            finally
            {
                newNode.PopContext(_ctx.ComponentContextStack);
                _ctx.ContextValueChanged = enclosingValueChanged;
            }
        }
    }
}
