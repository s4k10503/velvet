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
            internal bool InTransition;
            // The pass that carried it (FiberPassJournal.PassesEnded).
            internal int CarriedIn;
            internal AsyncReads Reads;
            internal ComponentFiber? Retries;
            internal List<Mount>? Below;

            internal bool IsEmpty => Reads.IsEmpty && Below is not { Count: > 0 };

            internal void Dispose()
            {
                Reads.Dispose();
                if (Below == null) return;
                foreach (var mount in Below) mount.Dispose();
            }
        }

        private readonly ReconcilerContext _ctx;
        private readonly Dictionary<ComponentFiber, List<Mount>> _below = new();
        private readonly Action _onSettled;

        internal CarriedReads(ReconcilerContext ctx)
        {
            _ctx = ctx;
            _onSettled = OnSettled;
        }

        // Called before the discard disposes the mounts, which would dispose what they read. retries is the component
        // rendering the Suspense that hides the primary they were mounted in, where the rest of the pass goes on. Where all
        // of it is discarded, what an earlier pass carried for such a component is carried for it again.
        internal void Carry(List<MountedInPass> mounted, bool inTransition, ComponentFiber? retries = null)
        {
            if (mounted.Count == 0) return;
            var mounts = new Dictionary<ComponentFiber, Mount>();
            foreach (var (fiber, positionKey, identity) in mounted)
            {
                if (fiber.IsDisposed || mounts.ContainsKey(fiber)) continue;
                _below.Remove(fiber, out var unclaimed);
                var retriedBy = retries ?? fiber.RetriedByItsReads;
                mounts.Add(fiber, new Mount
                {
                    PositionKey = positionKey,
                    Identity = identity,
                    InTransition = inTransition,
                    CarriedIn = _ctx.Pass.Journal.PassesEnded,
                    Reads = fiber.TakeAsync(retriedBy == null ? _onSettled : () => OnSettled(retriedBy)),
                    Retries = retriedBy,
                    Below = unclaimed,
                });
            }
            foreach (var (fiber, _, _) in mounted)
            {
                if (!mounts.TryGetValue(fiber, out var mount) || fiber.Parent == null) continue;
                if (!mounts.TryGetValue(fiber.Parent, out var above)) continue;
                var siblings = above.Below ??= new List<Mount>();
                if (!siblings.Contains(mount)) siblings.Add(mount);
            }
            foreach (var (fiber, mount) in mounts)
            {
                if (fiber.Parent == null)
                {
                    mount.Reads.Dispose();
                    continue;
                }
                if (mounts.ContainsKey(fiber.Parent) || !Prune(mount)) continue;
                if (!_below.TryGetValue(fiber.Parent, out var kept)) _below[fiber.Parent] = kept = new List<Mount>();
                kept.Add(mount);
            }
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
        internal void KeepUnreached(ComponentFiber boundary)
        {
            if (!_below.TryGetValue(boundary, out var mounts)) return;
            foreach (var mount in mounts) mount.CarriedIn = _ctx.Pass.Journal.PassesEnded;
        }

        // The same for a walk that skipped node, for the places a component of it can be mounted at.
        internal void KeepSkipped(ComponentFiber? rendered, VNode? node)
        {
            if (rendered == null) return;
            if (!_below.TryGetValue(rendered, out var mounts)) return;
            foreach (var mount in mounts)
            {
                if (MayMount(node, mount.Identity)) mount.CarriedIn = _ctx.Pass.Journal.PassesEnded;
            }
        }

        // A list's rows and a memo's inner are not in the tree, so either counts as mounting it.
        private static bool MayMount(VNode? node, object identity) => node switch
        {
            VirtualListNode or MemoNode => true,
            ComponentNode component => Equals(component.ResolvedIdentity, identity),
            BaseElementNode element => AnyMayMount(element.Children, identity),
            FragmentNode fragment => AnyMayMount(fragment.Children, identity),
            ContextProviderNode provider => AnyMayMount(provider.Children, identity),
            PortalNode portal => AnyMayMount(portal.Children, identity),
            WorldSpaceNode panel => AnyMayMount(panel.Children, identity),
            AnimatePresenceNode presence => AnyMayMount(presence.Children, identity),
            SuspenseNode suspense => AnyMayMount(suspense.Children, identity) || MayMount(suspense.Fallback, identity),
            _ => false,
        };

        private static bool AnyMayMount(VNode?[]? nodes, object identity)
        {
            if (nodes == null) return false;
            foreach (var node in nodes)
            {
                if (MayMount(node, identity)) return true;
            }
            return false;
        }

        // A committed render that did not mount a place again has no use for what was read there, but for a transition's,
        // which a render of another lane does not decide, and one this very pass carried, whose retry is still to come.
        internal void DropUnclaimed(ComponentFiber rendered, bool inTransition)
        {
            if (!_below.TryGetValue(rendered, out var mounts)) return;
            for (var i = mounts.Count - 1; i >= 0; i--)
            {
                if (mounts[i].InTransition && !inTransition || mounts[i].CarriedIn == _ctx.Pass.Journal.PassesEnded) continue;
                var mount = mounts[i];
                mounts.RemoveAt(i);
                mount.Dispose();
            }
            if (mounts.Count == 0) _below.Remove(rendered);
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
                if (settled.Retries is { IsDisposed: false, IsMounted: true } boundary) FiberWorkLoop.RequestSuspenseRetry(boundary, SuspendedPrimary.Stops);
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

        internal void BindTo(Action onCompleted)
        {
            if (Slots != null)
            {
                foreach (var read in Slots) read.OnCompleted = onCompleted;
            }
            if (SetAside != null)
            {
                foreach (var aside in SetAside) aside.Resource.OnCompleted = onCompleted;
            }
            if (Stashed == null) return;
            foreach (var read in Stashed.Values) read.OnCompleted = onCompleted;
        }

        internal void Dispose()
        {
            if (Slots != null)
            {
                foreach (var read in Slots) read.Dispose();
            }
            if (SetAside != null)
            {
                foreach (var aside in SetAside) aside.Resource.Dispose();
            }
            if (Stashed == null) return;
            foreach (var read in Stashed.Values) read.Dispose();
        }
    }

    // A component a pass mounted, with where it is registered (ComponentRegistry.RegisterFiber).
    internal readonly record struct MountedInPass(ComponentFiber Fiber, object? PositionKey, object Identity);
}
