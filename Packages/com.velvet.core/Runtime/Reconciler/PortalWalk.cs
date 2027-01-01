#nullable enable
using System;

namespace Velvet
{
    // The walk's part of a Portal's children, which a WorldSpace's are too: they are reconciled into the Portal's own
    // container (PortalContainer) under the scopes of the placeholder, wherever the host shows them.
    internal sealed class PortalWalk
    {
        private readonly ReconcilerContext _ctx;
        private readonly IReconcilerHost _host;

        internal PortalWalk(ReconcilerContext ctx, IReconcilerHost host)
        {
            _ctx = ctx;
            _host = host;
        }

        internal void Patch(HostInstance placeholder, VNode oldNode, VNode newNode)
        {
            if (ContainerToPatch(placeholder, oldNode, newNode) is not { } container) return;
            ReconcileRows(placeholder, container, ChildrenOf(oldNode), ChildrenOf(newNode));
            // The target's other children count as siblings too, other Portals' among them.
            _ctx.HostCommit.UpdateRows(container.AsInstance());
        }

        private static VNode?[] ChildrenOf(VNode node)
            => (node is PortalNode portal ? portal.Children : ((WorldSpaceNode)node).Children) ?? Array.Empty<VNode>();

        // The container the patch reconciles into, null where nothing is patched, which has been logged. A Portal the pass
        // under way mounted is patched where its children are staged. One whose target the host now finds somewhere else
        // — an id registered again, or a held element that puts its children elsewhere — has its children released and
        // created into the new target rather than moved to it, which is what createPortal does when its container
        // changes: state, refs and effects under the Portal do not survive. One that mounted before its id was
        // registered gets its first container the same way.
        private PortalContainer? ContainerToPatch(HostInstance placeholder, VNode oldNode, VNode newNode)
        {
            var host = _ctx.HostConfig;
            var mounted = _ctx.PortalState.TryGetValue(placeholder, out var record);
            if (record.Container is { Staged: true } staging)
            {
                staging.Node = newNode;
                return staging;
            }
            var found = host.FindPortalTarget(placeholder, newNode);
            // An unregistered id names no target to move to, so the children keep being patched where they live rather
            // than being stranded.
            var staysPut = found.IsNone && !record.Target.IsNone && newNode is PortalNode { Layer: null };
            if (found.IsNone && !staysPut)
            {
                ReportNoTarget(newNode);
                return null;
            }
            var update = host.PrepareUpdate(placeholder, oldNode, newNode);
            if (!update.Instance.IsNone)
            {
                _ctx.HostCommit.UpdateBeforeChildren(update, _ctx.HostCommit.StagesUpdates(placeholder));
            }
            if (mounted && !staysPut && found != record.Target)
            {
                if (!record.Target.IsNone) _host.ReleasePortalRangeForRetarget(placeholder);
                return MoveOnto(placeholder, newNode, found);
            }
            if (record.Container == null)
            {
                FiberLogger.LogError("Portal", $"PortalState missing for placeholder targeting \"{NameOfTarget(newNode)}\". Patch skipped.");
            }
            return record.Container;
        }

        // No mount of the Portal opened this target, so its patch has the host open it. Where the patch leaves no
        // Portal on the target, nothing would close it.
        private PortalContainer MoveOnto(HostInstance placeholder, VNode node, HostInstance target)
        {
            var container = PortalContainer.On(placeholder, target);
            _ctx.PortalState[placeholder] = _ctx.PortalState[placeholder] with { Container = container, Target = target };
            if (!ChildListWrites.IsRecording) _ctx.HostConfig.OpenPortal(placeholder, node, target, near: default);
            else ChildListWrites.RecordWrite(() =>
            {
                if (_ctx.PortalState.HasPortalOn(target)) _ctx.HostConfig.OpenPortal(placeholder, node, target, near: default);
            });
            return container;
        }

        // A layer or a WorldSpace whose host was never made is one whose mount failed, which repeats here.
        private static void ReportNoTarget(VNode node)
        {
            switch (node)
            {
                case PortalNode { Layer: { } layer }:
                    FiberLogger.LogWarning("Portal", $"Layer host for \"{layer}\" is missing. Children will not be rendered.");
                    break;
                case PortalNode portal:
                    ReportUnregistered(portal);
                    break;
                default:
                    FiberLogger.LogError("WorldSpace", "Host record missing for a world-space placeholder. Patch skipped.");
                    break;
            }
        }

        internal static void ReportUnregistered(PortalNode node)
            => FiberLogger.LogWarning("Portal",
                $"Target \"{node.TargetId}\" is not registered. Its children mount once an element is registered under that id.");

        private static string NameOfTarget(VNode node)
            => node is PortalNode portal
                ? portal.Layer?.ToString() ?? portal.TargetId ?? "an element the caller holds"
                : "world-space";

        private void ReconcileRows(HostInstance placeholder, PortalContainer container, VNode?[] oldChildren, VNode?[] newChildren)
        {
            // Restored rather than cleared: a Portal declared inside another Portal's children patches from
            // within this call, and what the outer one mounts after that returns is still the outer one's.
            var enclosingPortal = _ctx.CurrentPortalPlaceholder;
            _ctx.CurrentPortalPlaceholder = placeholder;
            var around = _ctx.Pass.EnterPortal(placeholder);
            var enclosingChildScope = _ctx.EnterPortalChildKeyScope(placeholder);
            // Every patch stamps DetachedMountContext on the top-level children it creates, as
            // MountChildren stamps a mount's: a Portal or a world-space panel can mount
            // with ZERO top-level children (e.g. `V.Portal(id, children: isOpen ? real : Array.Empty<VNode>())`) and
            // gain its first ones on a LATER patch, and a Portal that heals onto a target registered after it
            // mounted creates them here. FiberStack.Current is the declaring fiber (RenderAndReconcile keeps it
            // pushed for the whole patch of its own returned tree), the parent those children register under.
            var declaringFiber = CaptureDeclaringChildFibers(out var appendedFrom);
            var detachedHost = DetachedHost.OfPlaceholder(placeholder, declaringFiber);
            detachedHost.Capture(_ctx, newChildren);
            var enclosingFrame = _ctx.ComponentContextStack.EnterFrame(detachedHost);
            try
            {
                if (_ctx.ChildLists.HostOf(container.AsInstance()).ElementOrNull() is { } target)
                {
                    PointerEventsScope.NoteReconciledInto(_ctx, target);
                }
                _host.ReconcileChildren(container.AsInstance(), oldChildren, newChildren);
                if (declaringFiber != null) StampNewTopLevelChildren(placeholder, declaringFiber, appendedFrom, newChildren);
            }
            finally
            {
                declaringFiber?.EndAppendLog();
                _ctx.ComponentContextStack.ExitFrame(enclosingFrame);
                _ctx.ExitPortalChildKeyScope(enclosingChildScope);
                _ctx.CurrentPortalPlaceholder = enclosingPortal;
                _ctx.Pass.Around = around;
            }
        }

        // Marks where declaringFiber's children stand, so StampNewTopLevelChildren can tell which ones the patch
        // added. Paired with EndAppendLog on the returned fiber.
        private ComponentFiber? CaptureDeclaringChildFibers(out int appendedFrom)
        {
            var declaringFiber = _ctx.FiberStack.Current;
            appendedFrom = declaringFiber?.BeginAppendLog() ?? 0;
            return declaringFiber;
        }

        // Stamps DetachedMountContext on every top-level child of declaringFiber appended since
        // appendedFrom — the fibers a reconcile of the Portal's or WorldSpace's children just created — with what an
        // isolated re-render of them needs to rebuild their enclosing Providers. One stamped already is a child of a
        // Portal or a list those children hold, whose own reconcile stamped it.
        private void StampNewTopLevelChildren(
            HostInstance placeholder, ComponentFiber declaringFiber, int appendedFrom, VNode?[]? descendantNodes)
        {
            DetachedMountContext? detached = null;
            foreach (var f in declaringFiber.AppendedSince(appendedFrom))
            {
                if (f.DetachedMountContext != null) continue;
                detached ??= new DetachedMountContext(
                    DetachedHost.OfPlaceholder(placeholder, declaringFiber), row: null, descendantNodes,
                    _ctx.ComponentContextStack, declaringFiber);
                f.DetachedMountContext = detached;
            }
        }

        // The mount of a Portal's children into their PortalContainer, under the scopes ReconcileRows
        // sets for a patch of them: the two have to agree, or a patch looks the children up under a key the mount did
        // not register them by.
        internal void MountChildren(HostInstance placeholder, PortalContainer staging, VNode?[] children)
        {
            var enclosingPortal = _ctx.CurrentPortalPlaceholder;
            _ctx.CurrentPortalPlaceholder = placeholder;
            var around = _ctx.Pass.EnterPortal(placeholder);
            var enclosingChildScope = _ctx.EnterPortalChildKeyScope(placeholder);
            var declaringFiber = CaptureDeclaringChildFibers(out var appendedFrom);
            var detachedHost = DetachedHost.OfPlaceholder(placeholder, declaringFiber);
            detachedHost.Capture(_ctx, children);
            var enclosingFrame = _ctx.ComponentContextStack.EnterFrame(detachedHost);
            // A layoutId Motion around the Portal is no ancestor of the children on their target.
            var enclosingLayoutIds = _ctx.Host.LayoutId.LayoutIdMotionDepth;
            _ctx.Host.LayoutId.LayoutIdMotionDepth = 0;
            try
            {
                _host.ReconcileChildren(staging.AsInstance(), Array.Empty<VNode>(), children);
                if (declaringFiber != null) StampNewTopLevelChildren(placeholder, declaringFiber, appendedFrom, children);
            }
            finally
            {
                _ctx.Host.LayoutId.LayoutIdMotionDepth = enclosingLayoutIds;
                declaringFiber?.EndAppendLog();
                _ctx.ComponentContextStack.ExitFrame(enclosingFrame);
                _ctx.ExitPortalChildKeyScope(enclosingChildScope);
                _ctx.CurrentPortalPlaceholder = enclosingPortal;
                _ctx.Pass.Around = around;
            }
        }
    }
}
