#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The walk's part of creating one node: the host makes the instance and finishes it (HostConfig.CreateInstance,
    // HostConfig.FinishCreate), and between the two this renders what the node holds under the scopes and context the
    // node hands it, and queues its ref.
    internal sealed class NodeCreateWalk
    {
        private readonly ReconcilerContext _ctx;
        private readonly FiberNodePatcher _patcher;
        private readonly PortalWalk _portals;
        private readonly FiberElementCleaner _cleaner;
        private IReconcilerHost _host = null!;

        public NodeCreateWalk(ReconcilerContext ctx, FiberNodePatcher patcher, PortalWalk portals, FiberElementCleaner cleaner)
        {
            _ctx = ctx;
            _patcher = patcher;
            _portals = portals;
            _cleaner = cleaner;
        }

        internal void SetHost(IReconcilerHost host)
        {
            if (_host != null)
            {
                throw new System.InvalidOperationException("[NodeCreateWalk] SetHost called twice");
            }
            _host = host;
        }

        // Returns the row that stands for the node in its parent's child list, which no parent holds yet.
        // The component is read where the instance is created rather than where its insert is recorded: the general walk
        // records the insert once its container's walk has emitted every leaf (GeneralPathReconciler.FinalizeGeneralCommit),
        // after the component that rendered the instance has come off the stack.
        public HostInstance CreateElement(VNode? node)
        {
            if (node == null)
            {
                throw new ArgumentNullException(nameof(node));
            }

            var owner = _ctx.FiberStack.Current;
            var made = _ctx.HostConfig.CreateInstance(node, owner);
            RenderInto(made, node);
            var row = Finish(made);
            _ctx.RecordElementNode(made.Instance, node);
#if UNITY_EDITOR
            _ctx.StrictMounts.NoteCreated(_ctx, row.Element(), owner);
#endif
            if (_ctx.WaveRecords && owner != null)
            {
                _ctx.Pass.Owners[row] = (owner, _ctx.CurrentPortalPlaceholder, _ctx.Pass.PlaceBehindRecorded);
            }
            return row;
        }

        private void RenderInto(in HostUpdate made, VNode node)
        {
            switch (node)
            {
                case BaseElementNode element:
                    RenderElement(made, element);
                    break;
                case PortalNode portal:
                    MountPortal(made.Instance, portal);
                    break;
                case WorldSpaceNode worldSpace:
                    StagePortal(made.Instance, worldSpace, worldSpace.Children, target: default, targetId: null);
                    break;
                case ComponentNode component:
                    // Reached from a VirtualList item and nothing else: the item renderer's
                    // return goes to IReconcilerBridge.CreateElementForController unexpanded, while a reconcile
                    // rules a ComponentNode out on both of its paths — the fast one runs only where
                    // GeneralPathReconciler.NeedsExpansion found none, and the general one expands each one it
                    // reaches, a Memo's resolved inner and an AnimatePresence keyed entry included.
                    _patcher.HandleComponentMount(made.Instance.Element(), component);
                    break;
                case ContextProviderNode provider:
                    // Reached the one way the component above is.
                    RenderUnderProvider(made, provider);
                    break;
            }
        }

        private void RenderElement(in HostUpdate made, BaseElementNode node)
        {
            // As NodePatchWalk.PatchElement records it for a presence child that keeps its element.
            if (node is MotionNode && ReferenceEquals(node, _ctx.PresenceAnchorMotion))
            {
                _ctx.PresenceAnchorMotionElement = made.Instance;
                _ctx.PresenceAnchorCreated = true;
            }
            // An element that declares no children has nothing to reconcile into it.
            if (node.Children is { Length: > 0 } children)
            {
                var host = _ctx.HostConfig;
                host.EnterChildren(made);
                try
                {
                    // The same path is used on patch (NodePatchWalk), so that the rows a first render lays out and those a
                    // patch does stay the same ones: a component, a Provider and a Fragment are expanded in place.
                    ReconcileNewChildren(made.Instance, host.ContainerOf(made.Instance), children);
                }
                finally
                {
                    host.ExitChildren(made);
                }
            }
            _ctx.SyncRefCallback(made.Instance, node.HostRef);
        }

        private void RenderUnderProvider(in HostUpdate made, ContextProviderNode provider)
        {
            if (provider.Children == null) return;
            provider.PushContext(_ctx.ComponentContextStack);
            try
            {
                ReconcileNewChildren(made.Instance, made.Instance, provider.Children);
            }
            finally
            {
                provider.PopContext(_ctx.ComponentContextStack);
            }
        }

        // A boundary whose output the render under way is expanding can catch what a callback of the instance threw
        // (IHostCallbacks.Fail). No caller holds the instance once that catch unwinds, so it is released first, with what
        // was rendered into it and its queued ref.
        private HostInstance Finish(in HostUpdate made)
        {
            try
            {
                return _ctx.HostConfig.FinishCreate(made);
            }
            catch (BoundaryCaughtSignal)
            {
                _cleaner.CleanupElement(made.Instance.Element());
                throw;
            }
        }

        // A throw out of the children of an element being created reaches no caller holding the element, so
        // what those children left against it — a ref setup the next drain would run, a fiber mounted under
        // it — is released before the throw goes on. AbandonOnSuspend owns what a suspend does.
        private void ReconcileNewChildren(HostInstance instance, HostInstance container, VNode?[] children)
        {
            _ctx.ChildLists.MarkCreated(container);
            _ctx.ChildLists.MarkCreated(instance);
            try
            {
                _host.ReconcileChildren(container.Element(), Array.Empty<VNode>(), children);
            }
            catch (FiberSuspendSignal)
            {
                AbandonOnSuspend(instance, instance);
                throw;
            }
            catch
            {
                _cleaner.CleanupElement(instance.Element());
                throw;
            }
        }

        private void MountPortal(HostInstance placeholder, PortalNode portalNode)
        {
            // TargetId, Layer and HostTarget are a one-of triple; a hand-built node violating
            // that has no meaningful routing, so it warns and mounts an inert placeholder rather
            // than silently picking a side.
            var hasTargetId = !string.IsNullOrEmpty(portalNode.TargetId);
            var hasLayer = portalNode.Layer != null;
            var hasElement = portalNode.HostTarget != null;
            var kinds = (hasTargetId ? 1 : 0) + (hasLayer ? 1 : 0) + (hasElement ? 1 : 0);
            if (kinds != 1)
            {
                FiberLogger.LogWarning("Portal",
                    "A PortalNode must set exactly one of TargetId, Layer or TargetElement (they are a one-of triple). Children will not be rendered.");
                return;
            }

            // A layer's target is made where the pass places its children (ChildReconciler.PlacePortalMounts), once the
            // placeholder is attached and the declaring panel is therefore known. The other two are asked for here,
            // which keeps an unregistered id's warning a mount-time signal.
            var target = hasLayer ? default : _ctx.HostConfig.FindPortalTarget(placeholder, portalNode);
            if (!hasLayer && target.IsNone)
            {
                PortalWalk.ReportUnregistered(portalNode);
                _ctx.PortalState[placeholder] = new PortalRecord(
                    Container: null, Target: default, portalNode.TargetId, _ctx.FiberStack.Current, _ctx.PortalState.NextOrder());
                return;
            }

            StagePortal(placeholder, portalNode, portalNode.Children, target, portalNode.TargetId);
        }

        // The mount of a Portal or a WorldSpace: a hidden placeholder holds the node's tree position, and the children
        // render here, in tree order and under the context of that position, into the PortalContainer that
        // ChildReconciler.PlacePortalMounts empties into the target. Queued ahead of the children's walk, whose own
        // Portals and relocated elements then find their parents on the target.
        private void StagePortal(HostInstance placeholder, VNode node, VNode?[]? children, HostInstance target, string? targetId)
        {
            var staging = new PortalContainer(placeholder, node, target);
            _ctx.ChildLists.MarkCreated(placeholder);
            _ctx.ChildLists.MarkCreated(staging.AsInstance());
            _ctx.PortalState[placeholder] = new PortalRecord(
                staging, Target: default, targetId, _ctx.FiberStack.Current, _ctx.PortalState.NextOrder());
            _ctx.PendingHostPlaceholders.Add(placeholder);
            _ctx.PendingPortalMounts.Add((placeholder, default));
            using var host = _ctx.OpenChildVariantHost(_ctx.HostsChildVariant(target.ElementOrNull()));
            try
            {
                _portals.MountChildren(placeholder, staging, children ?? Array.Empty<VNode>());
            }
            catch (FiberSuspendSignal)
            {
                AbandonOnSuspend(placeholder, staging.AsInstance());
                throw;
            }
            catch
            {
                _cleaner.CleanupElement(placeholder.Element());
                throw;
            }
            ChildListWrites.RecordPortalEnd(placeholder, _ctx.FiberStack.Current);
        }

        // What a suspend out of an element being created leaves of it: no caller holds the element, so no Portal in it is
        // placed. With a Suspense primary open the rest is left as it is, and with none the pass is abandoned and the
        // retry creates the element again, so what was mounted under it is released but for the reader, whose resolve is
        // what asks for the retry. ElementCreationFailureTests holds the first of the two.
        private void AbandonOnSuspend(HostInstance element, HostInstance childContainer)
        {
            if (_ctx.SuspensePrimaryDepth == 0)
            {
                if (ChildListWrites.Undoable) _ctx.Pass.Unfinished.Add(element);
                _ctx.ComponentRegistry.DiscardSuspendedMountUnder(childContainer, _ctx.SuspendingReader);
                return;
            }
            // The attempt it was created in is taken back whole (PassSpan).
            if (_ctx.Pass.Span != null && ChildListWrites.Undoable) _ctx.Pass.Unfinished.Add(element);
            if (_ctx.PendingHostPlaceholders.Count == 0) return;
            foreach (var placeholder in new List<HostInstance>(_ctx.PendingHostPlaceholders))
            {
                if (!IsAtOrUnder(placeholder, element)) continue;
                _ctx.PendingHostPlaceholders.Remove(placeholder);
                _ctx.PortalState.Remove(placeholder);
            }
        }

        private bool IsAtOrUnder(HostInstance element, HostInstance ancestor)
        {
            for (var at = element; !at.IsNone; at = _ctx.ChildLists.ParentOf(at))
            {
                if (at == ancestor) return true;
            }
            return false;
        }
    }
}
