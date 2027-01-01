#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // The resources Hooks.Use started in components a discarded render mounted. The components go, and the render that
    // retries mounts them again: it takes the resources up at the same places, where starting them anew would suspend
    // it on reads that are never the ones that settled. A place is the components from one the discard kept down to the
    // reader, by position key and identity.
    internal sealed class CarriedReads
    {
        private sealed class Mount
        {
            internal object? PositionKey;
            internal object Identity = null!;
            // Where the node it was mounted from stands in the output of the component above it, by key or, of a child
            // with none, by index. Null where it is not found there, as a row of a list is not.
            internal List<(string? Key, int Index)>? Place;
            internal DetachedHostCapture? Under;
            internal bool InTransition;
            // The pass that carried it (FiberPassJournal.PassesEnded).
            internal int CarriedIn;
            // What the render that made it stopped at, where that render waits with its updates.
            internal IFiberAsyncResource[]? StoppedAt;
            internal AsyncReads Reads;
            internal ComponentFiber? Retries;
            internal List<Mount>? Below;

            internal bool IsEmpty => Reads.IsEmpty && Below is not { Count: > 0 };

            // As FiberAsyncResourceLanes.LetGo, of each read here and below.
            internal bool LetGo(FiberLaneSet lanes)
            {
                var unwanted = true;
                foreach (var read in Reads.All()) unwanted &= read.LetGo(lanes);
                if (Below == null) return unwanted;
                foreach (var mount in Below) unwanted &= mount.LetGo(lanes);
                return unwanted;
            }

            internal void Dispose()
            {
                Reads.Dispose();
                if (Below == null) return;
                foreach (var mount in Below) mount.Dispose();
            }
        }

        // What a mounted component read, with the component above it and where its node stands in that one's output, which
        // its disposal clears.
        private readonly record struct Taken(Mount Mount, ComponentFiber? Parent, ComponentNode? Node, VNode?[]? Tree);

        private readonly ReconcilerContext _ctx;
        private readonly Dictionary<ComponentFiber, List<Mount>> _below = new();
        // Of the components the pass mounted and then disposed, as a catch disposes the failed output: whether the pass
        // commits is known only as it ends.
        private readonly Dictionary<ComponentFiber, Taken> _dropped = new();
        private readonly Action _onSettled;

        internal CarriedReads(ReconcilerContext ctx)
        {
            _ctx = ctx;
            _onSettled = OnSettled;
        }

        // Called before the discard disposes the mounts, which would dispose what they read. retries is the component
        // rendering the Suspense that hides the primary they were mounted in, where the rest of the pass goes on. Where all
        // of it is discarded, what an earlier pass carried for such a component is carried for it again.
        internal void Carry(List<MountedInPass> mounted, bool inTransition, ComponentFiber? retries = null,
            IFiberAsyncResource[]? stoppedAt = null)
        {
            if (mounted.Count == 0) return;
            var mounts = new Dictionary<ComponentFiber, Taken>();
            foreach (var (fiber, positionKey, identity, under) in mounted)
            {
                if (mounts.ContainsKey(fiber)) continue;
                if (!_dropped.Remove(fiber, out var taken))
                {
                    if (fiber.IsDisposed) continue;
                    taken = Take(fiber);
                }
                var mount = taken.Mount;
                mount.PositionKey = positionKey;
                mount.Identity = identity;
                mount.Under = under;
                mount.InTransition = inTransition;
                mount.StoppedAt = stoppedAt;
                mount.CarriedIn = _ctx.Pass.Journal.PassesEnded;
                mount.Retries = retries ?? mount.Retries;
                if (mount.Retries is { } retriedBy) mount.Reads.BindTo(() => OnSettled(retriedBy));
                mounts.Add(fiber, taken);
            }
            foreach (var (fiber, _, _, _) in mounted)
            {
                if (!mounts.TryGetValue(fiber, out var taken) || taken.Parent == null) continue;
                if (!mounts.TryGetValue(taken.Parent, out var above)) continue;
                var siblings = above.Mount.Below ??= new List<Mount>();
                if (!siblings.Contains(taken.Mount)) siblings.Add(taken.Mount);
            }
            foreach (var (mount, parent, node, tree) in mounts.Values)
            {
                if (parent == null)
                {
                    mount.Reads.Dispose();
                    continue;
                }
                if (mounts.ContainsKey(parent) || !Prune(mount)) continue;
                if (!_below.TryGetValue(parent, out var kept)) _below[parent] = kept = new List<Mount>();
                mount.Place = PlaceOf(node, tree);
                kept.Add(mount);
            }
        }

        private Taken Take(ComponentFiber fiber)
        {
            _below.Remove(fiber, out var unclaimed);
            var mount = new Mount { Reads = fiber.TakeAsync(_onSettled), Retries = fiber.RetriedByItsReads, Below = unclaimed };
            return new Taken(mount, fiber.Parent, fiber.SourceNode, fiber.SourceTree);
        }

        // Called as a component is disposed. While a pass that can still be discarded renders, that is one the pass mounted
        // (ComponentRegistry.DisposeAndRemove).
        internal void Drop(ComponentFiber fiber)
        {
            if (ChildListWrites.Undoable) _dropped[fiber] = Take(fiber);
        }

        // Called where the pass commits.
        internal void DisposeDropped()
        {
            foreach (var taken in _dropped.Values) taken.Mount.Dispose();
            _dropped.Clear();
        }

        // Returns whether anything is left to carry.
        private static bool Prune(Mount mount)
        {
            mount.Below?.RemoveAll(static below => !Prune(below));
            return !mount.IsEmpty;
        }

        // Called ahead of the first render of a component mounted under parent.
        internal void Claim(ComponentFiber? parent, object? positionKey, object identity, ComponentFiber fiber)
        {
            if (parent == null || !_below.TryGetValue(parent, out var mounts)) return;
            for (var i = 0; i < mounts.Count; i++)
            {
                var mount = mounts[i];
                if (!Equals(mount.PositionKey, positionKey) || !Equals(mount.Identity, identity)) continue;
                mounts.RemoveAt(i);
                if (mounts.Count == 0) _below.Remove(parent);
                fiber.AdoptAsync(mount.Reads);
                fiber.RetriedByItsReads = mount.Retries;
                if (mount.Reads.SetAside is { Count: > 0 }) _ctx.Pass.Journal.LetReplacedReadsGoOnceShown(fiber);
                if (mount.Below is { Count: > 0 }) _below[fiber] = mount.Below;
                return;
            }
        }

        // A walk that stopped at a suspend reached none of the places behind it, so none of them is unclaimed by it.
        internal void KeepUnreached(ComponentFiber? boundary)
        {
            if (boundary == null || !_below.TryGetValue(boundary, out var mounts)) return;
            foreach (var mount in mounts) mount.CarriedIn = _ctx.Pass.Journal.PassesEnded;
        }

        // The same for a walk that skipped node, for the places a component of it can be mounted at.
        internal void KeepSkipped(ComponentFiber? rendered, VNode? node)
        {
            if (rendered == null) return;
            if (!_below.TryGetValue(rendered, out var mounts)) return;
            foreach (var mount in mounts)
            {
                if (Mounts(node, mount)) mount.CarriedIn = _ctx.Pass.Journal.PassesEnded;
            }
        }

        private bool Mounts(VNode? skipped, Mount mount)
        {
            if (mount.Place != null) return StandsUnder(skipped, _ctx.CurrentFiberTree, mount, depth: 0, within: false);
            if (ListAround(mount.Under) is not { } list) return MayMount(skipped, mount.Identity);
            return HoldsList(skipped, list)
                || (IsInARowOf(list, _ctx.ComponentContextStack.Frame.EnclosingCapture) && MayMount(skipped, mount.Identity));
        }

        // Innermost first, as a list in a row of another is rendered with that row.
        private static DetachedHost? ListAround(DetachedHostCapture? capture)
        {
            while (capture is { Host: { IsList: false } }) capture = capture.EnclosingCapture;
            return capture?.Host;
        }

        private static bool IsInARowOf(DetachedHost list, DetachedHostCapture? capture)
        {
            while (capture != null && !ReferenceEquals(capture.Host, list)) capture = capture.EnclosingCapture;
            return capture != null;
        }

        private bool HoldsList(VNode? node, DetachedHost list)
        {
            if (node is VirtualListNode) return IsNodeOf(list, node);
            foreach (var children in ChildrenAt(node))
            {
                foreach (var child in children)
                {
                    if (HoldsList(child, list)) return true;
                }
            }
            return false;
        }

        private bool IsNodeOf(DetachedHost list, VNode node)
        {
            foreach (var controller in _ctx.VirtualListControllers.Values)
            {
                if (ReferenceEquals(controller.DetachedHost, list)) return ReferenceEquals(controller.Node, node);
            }
            return false;
        }

        // The children of node, at each place of its own where it is a memo.
        private IEnumerable<VNode?[]> ChildrenAt(VNode? node)
        {
            if (node is not MemoNode memo)
            {
                yield return ChildrenOf(node) ?? Array.Empty<VNode?>();
                yield break;
            }
            foreach (var inner in _ctx.FiberMemoCache.InnersOf(memo)) yield return new VNode?[] { inner };
        }

        private static bool MayMount(VNode? node, object identity) => node switch
        {
            VirtualListNode or MemoNode => true,
            ComponentNode component => Equals(component.ResolvedIdentity, identity),
            _ => AnyMayMount(ChildrenOf(node), identity),
        };

        private static VNode?[]? ChildrenOf(VNode? node) => node switch
        {
            BaseElementNode element => element.Children,
            FragmentNode fragment => fragment.Children,
            ContextProviderNode provider => provider.Children,
            PortalNode portal => portal.Children,
            WorldSpaceNode panel => panel.Children,
            AnimatePresenceNode presence => presence.Children,
            SuspenseNode suspense => new[] { suspense.Fallback, V.Fragment(suspense.Children ?? Array.Empty<VNode?>()) },
            _ => null,
        };

        private List<(string? Key, int Index)>? PlaceOf(ComponentNode? node, VNode?[]? tree)
        {
            var place = new List<(string? Key, int Index)>();
            return node != null && FindPlace(tree, node, place) ? place : null;
        }

        private bool FindPlace(VNode?[]? nodes, VNode sought, List<(string? Key, int Index)> place)
        {
            for (var i = 0; i < (nodes?.Length ?? 0); i++)
            {
                place.Add((nodes![i]?.Key, i));
                if (ReferenceEquals(nodes[i], sought)) return true;
                foreach (var children in ChildrenAt(nodes[i]))
                {
                    if (FindPlace(children, sought, place)) return true;
                }
                place.RemoveAt(place.Count - 1);
            }
            return false;
        }

        private static VNode? ChildAt(VNode?[] nodes, string? key, int index)
        {
            if (key != null) return Array.Find(nodes, child => child?.Key == key);
            if (index >= nodes.Length) return null;
            return nodes[index]?.Key == null ? nodes[index] : null;
        }

        // Whether the place mount was at in an earlier output is at or below skipped, and mounts the same in nodes. A memo the
        // walk has yet to reach resolves to nothing here, and the walk mounts what it holds; one below skipped stands as it was.
        private bool StandsUnder(VNode? skipped, VNode?[]? nodes, Mount mount, int depth, bool within)
        {
            var (key, index) = mount.Place![depth];
            var node = ChildAt(nodes ?? Array.Empty<VNode?>(), key, index);
            if (node == null) return false;
            within |= ReferenceEquals(node, skipped);
            if (depth == mount.Place.Count - 1)
            {
                return within && node is ComponentNode component && Equals(component.ResolvedIdentity, mount.Identity);
            }
            if (within && node is MemoNode) return true;
            foreach (var children in ChildrenAt(node))
            {
                if (StandsUnder(skipped, children, mount, depth + 1, within)) return true;
            }
            return false;
        }

        private static bool AnyMayMount(VNode?[]? nodes, object identity)
        {
            if (nodes == null) return false;
            foreach (var node in nodes)
            {
                if (MayMount(node, identity)) return true;
            }
            return false;
        }

        // A committed render that did not mount a place again has no use for what was read there, but for what other lanes than
        // its own read, whose render is still to decide that, and what this very pass carried, whose retry is still to come.
        internal void DropUnclaimed(ComponentFiber rendered, FiberLaneSet lanes)
        {
            if (!_below.TryGetValue(rendered, out var mounts)) return;
            var background = lanes;
            background.RetainAll(FiberLane.BackgroundLanesOf(FiberLane.Hidden));
            for (var i = mounts.Count - 1; i >= 0; i--)
            {
                var mount = mounts[i];
                if (mount.CarriedIn == _ctx.Pass.Journal.PassesEnded) continue;
                if (mount.InTransition && (background.Count == 0 || !mount.LetGo(background))) continue;
                // What is still to be shown that stopped at the read mounts the place again.
                if (IsAwaited(mount))
                {
                    mount.InTransition = false;
                    continue;
                }
                mounts.RemoveAt(i);
                mount.Dispose();
            }
            if (mounts.Count == 0) _below.Remove(rendered);
        }

        private bool IsAwaited(Mount mount) => mount.StoppedAt != null && _ctx.HeldUpdates.AwaitAny(mount.StoppedAt);

        // The same for the mounts of an update that waited, where the component above the place bailed out.
        internal void DropUnwaited()
        {
            if (_below.Count == 0) return;
            List<Mount>? dropped = null;
            foreach (var mounts in _below.Values)
            {
                for (var i = mounts.Count - 1; i >= 0; i--)
                {
                    var mount = mounts[i];
                    if (mount.InTransition || mount.Retries != null || mount.StoppedAt == null
                        || mount.CarriedIn == _ctx.Pass.Journal.PassesEnded || IsAwaited(mount)) continue;
                    mounts.RemoveAt(i);
                    (dropped ??= new()).Add(mount);
                }
            }
            if (dropped == null) return;
            foreach (var parent in new List<ComponentFiber>(_below.Keys))
            {
                if (_below[parent].Count == 0) _below.Remove(parent);
            }
            foreach (var mount in dropped) mount.Dispose();
        }

        internal void DisposeBelow(ComponentFiber unmounted)
        {
            if (!_below.Remove(unmounted, out var mounts)) return;
            foreach (var mount in mounts) mount.Dispose();
        }

        private void OnSettled() => OnSettled(null);

        private void OnSettled(ComponentFiber? retries)
        {
            if (_ctx.IsDisposed) return;
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Resolve, retries ?? (object)this, _ctx.BatchScheduler,
                    (Reads: this, Retries: retries), static held => held.Reads.OnSettled(held.Retries));
                return;
            }
            FiberExecutionContext.Enter(_ctx.BatchScheduler, (Ctx: _ctx, Retries: retries), static settled =>
            {
                FiberWorkLoop.CompleteParkedPass(settled.Ctx);
                settled.Ctx.HeldUpdates.ReleaseSettled();
                if (settled.Retries is { IsDisposed: false, IsMounted: true } boundary) FiberWorkLoop.RetryForASettledRead(boundary);
            });
        }
    }

    // The resources a component's Hooks.Use slots hold, with the ones it set aside by slot.
    internal readonly record struct AsyncReads(
        List<IFiberAsyncResource>? Slots, Dictionary<int, IFiberAsyncResource>? Stashed,
        List<(int Index, IFiberAsyncResource Resource, bool Replaced)>? SetAside)
    {
        internal bool IsEmpty => Slots is not { Count: > 0 } && Stashed is not { Count: > 0 }
            && SetAside is not { Count: > 0 };

        internal IEnumerable<IFiberAsyncResource> All()
        {
            if (Slots != null)
            {
                foreach (var read in Slots) yield return read;
            }
            if (SetAside != null)
            {
                foreach (var aside in SetAside) yield return aside.Resource;
            }
            if (Stashed == null) yield break;
            foreach (var read in Stashed.Values) yield return read;
        }

        internal void BindTo(Action onCompleted)
        {
            foreach (var read in All()) read.OnCompleted = onCompleted;
        }

        internal void Dispose()
        {
            foreach (var read in All()) read.Dispose();
        }
    }

    // A component a pass mounted, with where it is registered (ComponentRegistry.RegisterFiber) and the detached children it
    // was rendered in.
    internal readonly record struct MountedInPass(
        ComponentFiber Fiber, object? PositionKey, object Identity, DetachedHostCapture? Under);
}
