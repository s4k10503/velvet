using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Within the Reconciler, manages creation / reuse / disposal of ComponentNode. Two mounting modes
    // each have their own table and their own key:
    //   inline-mounted: keyed by _inlineInstances' tuple, whose members are documented on it, and the
    //   fiber's rendered output occupies a sub-range of the container's children;
    //   wrapper-mounted: keyed by a dedicated wrapper VE unique to the fiber, with no slot key.
    //   Retained for Suspense mounts that require a single anchor for pending-fiber lookup.
    // Identity prefers ComponentNode.Identity, and falls back to
    // Body.Method (the function component's MethodInfo) when not specified.
    internal sealed class ComponentRegistry : IDisposable
    {
        // Inline-mounted fibers (function components emit no host node) anchor on their parent
        // ComponentFiber and on the container their output lands in. positionKey is the
        // tree-position scope key, identity is ComponentNode.ResolvedIdentity.
        // container carries the levels the parent fiber cannot: a host element gets no fiber of its
        // own here, so two sibling containers under one declaring component can tie on every other
        // member, and then one instance would answer for both positions. The walk position the
        // expansion carries was tried for this and cannot serve — it restarts at FiberKeying.WalkRoot
        // for each container, so it is equal at both call sites. Being the same value as
        // ComponentFiber.MountPoint is what keeps removal single: DisposeFibersUnder already selects
        // a leaving subtree's fibers by that containment, so no second path has to learn about this
        // member.
        // portalScope is the Portal placeholder a child level of that Portal's own children belongs to,
        // and null everywhere else. The declaring component's fiber is the parentFiber on both sides of
        // a Portal, so what it renders into the Portal and what it renders outside it agree on the rest
        // of the key; the scope is the whole of what separates them. It is part of the key rather than a
        // fallback the lookup tries second, so which of the two mounts first cannot decide which one owns
        // the shared spelling. ReconcilerContext.PortalChildKeyScope owns which levels carry it.
        private readonly Dictionary<(ComponentFiber? parentFiber, VisualElement? portalScope, VisualElement? container, object? positionKey, object identity), ComponentFiber> _inlineInstances = new();
        // O(1) reverse index inline fiber → its key, so disposal removes the entry without scanning.
        private readonly Dictionary<ComponentFiber, (ComponentFiber? parentFiber, VisualElement? portalScope, VisualElement? container, object? positionKey, object identity)> _inlineFiberToKey = new();
        // The inline fibers stamped with each Portal placeholder, in the order they were stamped, so the fibers a Portal
        // owns are read off its entry rather than found by testing every registered fiber. A list a fiber leaves by
        // its own node (_portalIndexNodes) rather than by a search, so what a Portal's teardown costs per fiber does
        // not grow with the fibers beside it.
        private readonly Dictionary<VisualElement, LinkedList<ComponentFiber>> _inlineFibersOfPortal = new();
        private readonly Dictionary<ComponentFiber, LinkedListNode<ComponentFiber>> _portalIndexNodes = new();
        // O(1) forward index parent fiber → its inline child fibers, so subtree disposal locates them
        // without scanning _inlineInstances (and without the re-entrant dictionary-mutation hazard when
        // FiberRenderer.Dispose recursively triggers disposal during descendant cleanup).
        private readonly Dictionary<ComponentFiber, HashSet<ComponentFiber>> _parentToInlineFibers = new();
        // How many inline fibers a parent holds at one Portal scope, position key and identity, whichever container
        // each reconciles into: FiberContextSpine finds a spine child by that key, and tells them apart by node and container.
        private readonly Dictionary<(ComponentFiber parentFiber, VisualElement? portalScope, object? positionKey, object identity), int>
            _inlineKeyCounts = new();
        // Inline fibers by the container their rows share, whatever fiber or Portal placed them there:
        // FiberCommitWork moves the starts of the ones a row-count change lands ahead of.
        private readonly Dictionary<VisualElement, InlineTenancy> _tenancies = new();
        // Interns the boxed position key that keys an unkeyed inline ComponentNode in _inlineInstances.
        // The walkers that derive these keys (ExpandInlineRecursive, the context spine-rewalk) reuse one
        // box per position instead of allocating a fresh box on every pass. Sharing is equality-safe
        // because position keys are only ever compared by content, never by reference. Cleared in
        // Dispose like the indexes.
        internal Dictionary<(long slotPath, int nodeIndex), object> InlinePositionKeyBoxes { get; } = new();
        // Explicit inline positions use SlotPath for the same outer-walk / isolated-render agreement, with
        // the user key replacing nodeIndex. Entry lifetime follows the fibers registered at that position.
        internal Dictionary<(long slotPath, string key), (object box, int registrations)> InlineExplicitPositionKeyBoxes { get; } = new();

        // Wrapper-mounted fibers (Velvet divergence: V.List items own a dedicated
        // wrapper VE) anchor on that VisualElement. identity disambiguates an identity swap on the same
        // wrapper (see RemoveIfDifferentIdentity).
        private readonly Dictionary<VisualElement, ComponentFiber> _wrapperIndex = new();
        private readonly Dictionary<ComponentFiber, (VisualElement wrapper, object identity)> _wrapperFiberInfo = new();
        private readonly ReconcilerContext _ctx;
        // Disposals a recorded teardown reaches while the pass applies its writes, held until the pass
        // ends: disposing a wrapper-mounted fiber reconciles its own rows, and a reconcile cannot begin
        // while another pass is applying. Drained by Reconciler.FinishPass through DrainDeferredDisposals.
        private readonly List<ComponentFiber> _deferredDisposals = new();
        private bool _drainingDeferredDisposals;

        internal ComponentRegistry(ReconcilerContext ctx)
        {
            _ctx = ctx;
        }

        // Where one GetOrCreate call anchors its fiber and where that fiber's output lands. Anchor,
        // PositionKey and PortalScope are the identity half — what the registry looks the fiber up by —
        // and SlotStart the placement half; MountPoint is both, which is why an inline fiber is not
        // found under a container it has left. IsInline selects which spelling is in
        // force, so the six are never meaningful apart. Taken by `in`: this runs once per Component per
        // reconcile.
        private readonly struct FiberMountSite
        {
            internal object? Anchor { get; init; }
            internal object? PositionKey { get; init; }
            internal VisualElement? MountPoint { get; init; }
            internal int SlotStart { get; init; }
            internal bool IsInline { get; init; }
            internal VisualElement? PortalScope { get; init; }
        }

        // Wrapper-mounted GetOrCreate. The fiber owns the entire wrapper's
        // children; slotKey is null and the wrapper is registered in
        // _wrapperIndex for pending-fiber lookup. slotStart is unused on this path.
        public ComponentFiber GetOrCreate(
            ComponentNode node,
            VisualElement wrapper)
        {
            var site = new FiberMountSite
            {
                Anchor = wrapper,
                PositionKey = null,
                MountPoint = wrapper,
                SlotStart = 0,
                IsInline = false,
            };
            return GetOrCreateCore(node, in site, out _);
        }

        // Fiber identity is anchored on parentFiber, mountPoint and tree position (positionKey) — the
        // _inlineInstances key owns which of those carries what. The fiber's rendered output occupies
        // the sub-range starting at slotStart of mountPoint.children.
        // On the existing-fiber path the fiber is synchronously re-rendered when props changed or it is
        // dirty (setState / context invalidation) so the caller observes the fresh
        // ComponentFiber.PreviousTree; otherwise the previous tree is reused (the bailout path).
        public (ComponentFiber Fiber, bool ReusedAsIs) GetOrCreateInline(
            ComponentNode node,
            ComponentFiber? parentFiber,
            object positionKey,
            VisualElement? mountPoint,
            int slotStart,
            VisualElement? portalScope)
        {
            if (positionKey == null) throw new ArgumentNullException(nameof(positionKey));
            var site = new FiberMountSite
            {
                Anchor = parentFiber,
                PositionKey = positionKey,
                MountPoint = mountPoint,
                SlotStart = slotStart,
                IsInline = true,
                PortalScope = portalScope,
            };
            var fiber = GetOrCreateCore(node, in site, out var reusedAsIs);
            return (fiber, reusedAsIs);
        }

        private ComponentFiber GetOrCreateCore(ComponentNode node, in FiberMountSite site, out bool reusedAsIs)
        {
            // MUTANT_SURVIVES(equivalent): an inline fiber CreateAndMountFiber makes has no committed leaf or child fiber yet.
            // MountInline leaves its output to the caller's expansion, and those are all a reused reading acts on:
            // GeneralPathReconciler.CommitLeaf leaves unpatched an old leaf whose key the fiber owns, and
            // ReconcileExistingFiber bails a child fiber registered under it. GetOrCreate discards the wrapper path's.
            reusedAsIs = false;
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (node.Body == null) throw new ArgumentException("ComponentNode.Body must not be null.", nameof(node));
            var identity = node.ResolvedIdentity;

            var existingFiber = site.IsInline
                ? LookupInline((ComponentFiber)site.Anchor!, site.PortalScope, site.MountPoint, site.PositionKey, identity)
                : LookupWrapper((VisualElement)site.Anchor!, identity);

            if (existingFiber != null)
            {
                return ReconcileExistingFiber(existingFiber, node, in site, out reusedAsIs);
            }

            return CreateAndMountFiber(node, identity, in site);
        }

        private ComponentFiber ReconcileExistingFiber(
            ComponentFiber existingFiber,
            ComponentNode node,
            in FiberMountSite site,
            out bool reusedAsIs)
        {
            // Context is read live from the cursor (ComponentContextStack) during
            // Render, so no per-fiber snapshot is pinned or merged here. The enclosing Providers
            // are already pushed on the live stack by the current expansion walk; an isolated
            // re-render reconstructs them via FiberContextSpine.
            // The forwarded ref is part of the component's identity, not its props: a memoized component
            // would otherwise bail on shallow-equal props and swallow a ref-instance change, so the new
            // ref never re-runs UseImperativeHandle. Capture the identity change before overwriting and
            // force a re-render below so RunImperativeHandleSlots adopts the new ref.
            var refChanged = !ReferenceEquals(existingFiber.ExternalRef, node.ExternalRef);
            var committed = FiberInputs.Of(existingFiber);
            // Ahead of the writes, since a render given up takes them back from a fiber that bailed or threw too.
            _ctx.Pass.Journal.RecordSubsumed(existingFiber, in committed);
            var renderedFromThisNode = ReferenceEquals(existingFiber.SourceNode, node);
            existingFiber.ExternalRef = node.ExternalRef;
            existingFiber.SourceNode = node;
            existingFiber.SourceTree = _ctx.CurrentFiberTree;
            // Only a memoized component bails a parent-driven re-render on shallow-equal props. Memoization is
            // opted into either by [Component(Memoize = true)] (node.Memoize) or by V.Memo (custom areEqual,
            // node.AreEqual).
            bool isMemoized = node.Memoize || node.AreEqual != null;
            bool propsChanged;
            if (isMemoized)
            {
                // Bail key: ComponentPropsComparer's shallow per-member comparison, or a custom
                // areEqual predicate supplied via V.Memo. That comparer owns why a record's own
                // Equals is the wrong key here.
                try
                {
                    // Props no commit has shown are not compared: React mounts such a component again rather than update it.
                    propsChanged = !renderedFromThisNode
                        && (!existingFiber.HasCommitted
                            || !PropsEqual(existingFiber.Props, node.Props, node.AreEqual));
                }
                catch (Exception exception)
                {
                    // React's component stack for it starts above the component, which has not begun to render.
                    ComponentBoundarySearch.PropagateException(
                        existingFiber, existingFiber.Parent, exception, isRenderError: true);
                    reusedAsIs = false;
                    return existingFiber;
                }
            }
            else
            {
                // A plain component bails only when reached with the node it last rendered from, as React bails an
                // element whose props object is the one it last rendered with — a node the parent's compiler cache
                // returned, say, or one in the committed output of a fiber that rendered nothing in this pass.
                propsChanged = !renderedFromThisNode || FiberPendingWork.HasOwn(existingFiber);
            }
            if (propsChanged || refChanged)
            {
                existingFiber.RenderBodyBesideRetry();
                // Body closes over the props, so a component whose props compared equal keeps both: a render of its own
                // is given the props it last rendered with.
                existingFiber.Body = node.Body;
                existingFiber.Props = node.Props;
            }
            if (propsChanged && isMemoized) existingFiber.InvalidateMemoCache();

            // A parked pass of the fiber's own renders a memoized component too, as it does a plain one. One reached after
            // a primary being hidden has suspended stays parked, for its resume (FiberWorkLoop.ContinueReconcile).
            var parked = existingFiber.Reconciler?.HasPendingWork == true && !_ctx.IsInHidingSuspensePrimary;
            reusedAsIs = !(propsChanged || parked || refChanged || OwesRender(existingFiber));
            // Rewritten even where the reconcile reaching the fiber names no Portal, which erases the stamp it
            // was given at creation. A reconcile of a fiber's own rows names the Portal they sit in
            // (FiberCommitWork.ReconcileRows), so an isolated re-render or a fallback swap inside a Portal keeps
            // the stamps below it, and a VirtualList's item loop names the Portal the list sits in
            // (Reconciler.BeginDetachedItemScope). An inline fiber left without one is the same fiber
            // DisposeInlineFibersOwnedByPortal already reaches through the parent index, and FiberCommitWork reads
            // the nearest stamp up its chain.
            RestampOwningPortal(existingFiber, _ctx.CurrentPortalPlaceholder);
            // Synchronously re-render when props changed or the fiber is dirty
            // (setState / async resolve / context invalidation) so the caller's parent walk
            // observes the fresh PreviousTree. The shared ReconcilerContext keeps the registry /
            // FiberStack consistent across the root and descendant Reconcilers, so a synchronous
            // render here does not collide with a subsequent FlushState pass: clearing IsDirty
            // makes the later traversal short-circuit while the rendered output is already committed.
            // MountSlotStart is deliberately not written here; ComponentFiber.MountSlotStart owns where it
            // is written instead.
            if (reusedAsIs) return existingFiber;
            _ctx.Remounts.RecordTreeBefore(existingFiber);
            // Subsumes the child into the parent's single batch pass: the re-render runs with the
            // child's latest state, satisfying the lanes pending before it at once (lane
            // coalescing), and the settle un-enrols those and drops the fiber from the batch
            // scheduler so a later drain does not redundantly re-render it or silently drop a
            // stranded higher-priority lane — merely clearing IsDirty would leave both behind.
            try
            {
                FiberRenderer.SubsumeFiberIntoThisPass(existingFiber);
            }
            catch (FiberSuspendSignal) when (_ctx.SuspensePrimaryDepth == 0)
            {
                // No Suspense on the walk catches this, so the pass is abandoned, and React discards its work
                // in progress: the fiber keeps what its last committed render was given, and the next pass
                // reaching it renders it again. A Suspense that catches it commits its fallback with the
                // pass, whose output gave the fiber these inputs.
                committed.WriteTo(existingFiber);
                if (!RowGoesOnPastASuspend(site.IsInline)) throw;
            }
            // As CreateAndMountFiber's: the row stays with the output it last committed.
            catch (FiberSuspendSignal) when (RowGoesOnPastASuspend(site.IsInline))
            {
            }
            return existingFiber;
        }

        // An inline component's suspend goes on to the walk that expands it, which decides this for itself.
        private bool RowGoesOnPastASuspend(bool isInline) => !isInline && _ctx.GoesOnPastASuspend();

        // Work a reached fiber renders for whatever the comparison of its inputs said (FiberPendingWork.IsPendingItself).
        private static bool OwesRender(ComponentFiber fiber)
            => fiber.IsDirty && !WaitsForATransition(fiber) || fiber.RenderOwed || fiber.RenderCount == 0;

        // React bails a component whose only pending lanes the render does not include.
        private static bool WaitsForATransition(ComponentFiber fiber)
            => fiber.RenderCount > 0 && fiber.LaneQueue.Count > 0
                && (FiberWorkLoop.IsLeftBehind(fiber) || !FiberLane.Renders(FiberWorkLoop.RenderLane, fiber.LaneQueue.Min))
                && !JoinsTheHiddenLanes(fiber);

        private static bool JoinsTheHiddenLanes(ComponentFiber fiber)
        {
            var hidden = FiberWorkLoop.HiddenLanes;
            if (hidden.Transitions == 0) return hidden.DeferredWork && !fiber.Lanes!.TransitionIsAnUpdate;
            return fiber.QueuedTransitions().First <= hidden.Transitions;
        }

        private ComponentFiber CreateAndMountFiber(ComponentNode node, object identity, in FiberMountSite site)
        {
            var isInline = site.IsInline;
            var fiber = FiberRenderer.CreateChild(node.Body, node.IsErrorBoundary);
            _ctx.FiberStack.Current?.AppendChild(fiber);
            fiber.BlocksInitialEnters = _ctx.ComponentContextStack.Get(MotionContext.EntersWithheld)
                || (_ctx.ComponentContextStack.Get(MotionContext.EntersBlocked)
                    ?? _ctx.FiberStack.Current?.BlocksInitialEnters) == true;
            fiber.ExternalRef = node.ExternalRef;
            fiber.Props = node.Props;
            // Written before the mount: the FiberSuspendSignal arm below registers the fiber and
            // rethrows, so a write placed after the try would not run for it.
            fiber.SourceNode = node;
            fiber.SourceTree = _ctx.CurrentFiberTree;
            _ctx.CarriedReads.Claim(fiber.Parent, site.PositionKey, identity, fiber);

            try
            {
                if (isInline)
                {
                    FiberRenderer.MountInline(fiber, site.MountPoint, site.SlotStart, _ctx);
                }
                else
                {
                    FiberRenderer.MountWork(fiber, site.MountPoint, _ctx);
                }
            }
            catch (FiberSuspendSignal)
            {
                RegisterFiber(in site, identity, fiber);
                // A Suspense keeping its committed primary takes a VirtualList row's suspend here, as
                // GeneralPathReconciler.ExpandComponentInline takes an inline one's: the row mounts with no output.
                // Its resolve asks for its render, which GeneralPathReconciler.SetPrimaryHidden asks for again when it
                // reveals the row, as for any dirty fiber.
                if (RowGoesOnPastASuspend(isInline)) return fiber;
                // A pass the signal abandons has committed nothing of this fiber, so the next pass reaching it
                // renders it rather than bailing on the props this mount was given. Under a Suspense that catches
                // the signal, the boundary's reveal renders it instead — see ReconcileExistingFiber.
                if (_ctx.SuspensePrimaryDepth == 0) fiber.IsDirty = true;
                throw;
            }
            catch { FiberRenderer.DisposeWork(fiber); throw; }
            // A first render that threw, where a boundary outside this walk took the error rather than unwinding the
            // walk: React discards a component whose first render threw, so it is not registered, and the hooks it
            // ran before the throw are released. One that suspended with nothing above it to catch the signal waits
            // for its read (FiberRenderer.RenderAndReconcile), holding it in a slot still pending.
            if (fiber.RenderCount == 0 && !ComponentBoundarySearch.HasPendingAsyncSlot(fiber))
            {
                FiberRenderer.DisposeWork(fiber);
                return fiber;
            }
            RegisterFiber(in site, identity, fiber);
            return fiber;
        }

        // Props-bail comparison, reached only for memoized nodes (see ReconcileExistingFiber's isMemoized gate).
        // With a custom areEqual predicate (V.Memo(component, props, areEqual)) the predicate decides equality;
        // otherwise ComponentPropsComparer decides. Both-null props (a memoized props-less
        // overload) are trivially equal, so such a component bails unless dirty.
        private static bool PropsEqual(object? prev, object? next, Func<object?, object?, bool>? areEqual)
        {
            if (areEqual != null)
            {
                return areEqual(prev, next);
            }
            return ComponentPropsComparer.ShallowEquals(prev, next);
        }

        private ComponentFiber? LookupInline(
            ComponentFiber? parentFiber, VisualElement? portalScope, VisualElement? container,
            object? positionKey, object identity)
            => _inlineInstances.TryGetValue((parentFiber, portalScope, container, positionKey, identity), out var fiber)
                ? fiber
                : null;

        private ComponentFiber? LookupWrapper(VisualElement? wrapper, object identity)
        {
            if (wrapper == null) return null;
            if (!_wrapperIndex.TryGetValue(wrapper, out var fiber)) return null;
            return _wrapperFiberInfo.TryGetValue(fiber, out var info) && Equals(info.identity, identity) ? fiber : null;
        }

        // The stamp is written here and at registration alone, which is what keeps _inlineFibersOfPortal equal to the
        // inline fibers carrying each placeholder.
        private void RestampOwningPortal(ComponentFiber fiber, VisualElement? placeholder)
        {
            if (ReferenceEquals(fiber.OwningPortalPlaceholder, placeholder)) return;
            if (ChildListWrites.Undoable) RestampOnDiscard(fiber, fiber.OwningPortalPlaceholder);
            WriteOwningPortal(fiber, placeholder);
        }

        // The journal does not take the stamp back: written there it would leave _inlineFibersOfPortal behind.
        private void RestampOnDiscard(ComponentFiber fiber, VisualElement? before)
            => ChildListWrites.OnDiscard(() => WriteOwningPortal(fiber, before));

        private void WriteOwningPortal(ComponentFiber fiber, VisualElement? placeholder)
        {
            var indexed = _inlineFiberToKey.ContainsKey(fiber);
            if (indexed) RemoveFromOwningPortalIndex(fiber);
            fiber.OwningPortalPlaceholder = placeholder;
            if (indexed) IndexUnderOwningPortal(fiber);
        }

        private void IndexUnderOwningPortal(ComponentFiber fiber)
        {
            var placeholder = fiber.OwningPortalPlaceholder;
            if (placeholder == null) return;
            if (!_inlineFibersOfPortal.TryGetValue(placeholder, out var owned))
            {
                _inlineFibersOfPortal[placeholder] = owned = new LinkedList<ComponentFiber>();
            }
            _portalIndexNodes[fiber] = owned.AddLast(fiber);
        }

        private void RemoveFromOwningPortalIndex(ComponentFiber fiber)
        {
            if (!_portalIndexNodes.Remove(fiber, out var node)) return;
            var owned = node.List!;
            owned.Remove(node);
            if (owned.Count == 0) _inlineFibersOfPortal.Remove(fiber.OwningPortalPlaceholder!);
        }

        private void RegisterFiber(in FiberMountSite site, object identity, ComponentFiber fiber)
        {
            var anchor = site.Anchor;
            if (ChildListWrites.Undoable) _ctx.Pass.Mounted.Add(new MountedInPass(fiber, site.PositionKey, identity, _ctx.ComponentContextStack.Frame.EnclosingCapture));
            // Written from the same source on both halves of GetOrCreate — see the carry half in
            // ReconcileExistingFiber for why one write cannot serve.
            fiber.OwningPortalPlaceholder = _ctx.CurrentPortalPlaceholder;
            if (site.IsInline)
            {
                var parentFiber = (ComponentFiber)anchor!;
                AddInline(fiber, (parentFiber, site.PortalScope, site.MountPoint, site.PositionKey, identity));
                // A discarded pass mounted it for nothing: none of its effects ran.
                ChildListWrites.UndoablePass?.UndoMount(new MountedInline(this, fiber));
            }
            else
            {
                var wrapper = (VisualElement)anchor!;
                _wrapperIndex[wrapper] = fiber;
                _wrapperFiberInfo[fiber] = (wrapper, identity);
            }
        }

        private void AddInline(
            ComponentFiber fiber,
            (ComponentFiber? parentFiber, VisualElement? portalScope, VisualElement? container, object? positionKey, object identity) key)
        {
            _inlineInstances[key] = fiber;
            _inlineFiberToKey[fiber] = key;
            IndexUnderOwningPortal(fiber);
            RetainExplicitPositionKey(key.positionKey);
            if (key.container != null)
            {
                if (!_tenancies.TryGetValue(key.container, out var tenancy))
                {
                    tenancy = new InlineTenancy(_ctx.Pass.Journal);
                    _tenancies[key.container] = tenancy;
                }
                tenancy.Fibers.Add(fiber);
            }
            // Top-level inline fibers (root components mounted with no enclosing component fiber)
            // have parentFiber == null. They are disposed via the reconcile orphan sweep and the
            // registry's full Dispose, not via parent-fiber cascade, so they are not grouped here.
            // _parentToInlineFibers is keyed by a non-null parent fiber for cascade disposal only.
            if (key.parentFiber == null) return;
            var counted = (key.parentFiber, key.portalScope, key.positionKey, key.identity);
            _inlineKeyCounts[counted] = _inlineKeyCounts.TryGetValue(counted, out var count) ? count + 1 : 1;
            if (!_parentToInlineFibers.TryGetValue(key.parentFiber, out var siblings))
            {
                siblings = new HashSet<ComponentFiber>();
                _parentToInlineFibers[key.parentFiber] = siblings;
            }
            siblings.Add(fiber);
        }

        // A Portal's children leave its staging container for the rows of its target that start at slotStart
        // (ChildReconciler.PlacePortalMounts): what is registered under the one is registered under the other.
        internal void Rehost(VisualElement staging, VisualElement target, int slotStart)
        {
            if (!_tenancies.Remove(staging, out var staged)) return;
            if (!_tenancies.TryGetValue(target, out var tenancy))
            {
                _tenancies[target] = tenancy = new InlineTenancy(_ctx.Pass.Journal);
            }
            foreach (var fiber in staged.Fibers)
            {
                var key = _inlineFiberToKey[fiber];
                _inlineInstances.Remove(key);
                key.container = target;
                _inlineInstances[key] = fiber;
                _inlineFiberToKey[fiber] = key;
                tenancy.Fibers.Add(fiber);
                fiber.MountPoint = target;
                fiber.MountSlotStart += slotStart;
            }
        }

        private void RetainExplicitPositionKey(object? positionKey)
        {
            if (positionKey is not ValueTuple<long, string> cacheKey)
            {
                return;
            }
            if (InlineExplicitPositionKeyBoxes.TryGetValue(cacheKey, out var entry))
            {
                InlineExplicitPositionKeyBoxes[cacheKey] = (entry.box, entry.registrations + 1);
                return;
            }
            InlineExplicitPositionKeyBoxes[cacheKey] = (positionKey, 1);
        }

        private void ReleaseExplicitPositionKey(object? positionKey)
        {
            if (positionKey is not ValueTuple<long, string> cacheKey
                || !InlineExplicitPositionKeyBoxes.TryGetValue(cacheKey, out var entry))
            {
                return;
            }
            if (entry.registrations <= 1)
            {
                InlineExplicitPositionKeyBoxes.Remove(cacheKey);
                return;
            }
            InlineExplicitPositionKeyBoxes[cacheKey] = (entry.box, entry.registrations - 1);
        }

        private void DisposeFiber(ComponentFiber fiber)
        {
            FiberRenderer.DisposeWork(fiber);
            // A wrapper-less Suspense makes the fiber rendering it the boundary. When that fiber
            // unmounts while still suspended, prune its boundary state so no dangling fiber
            // reference survives in the context-level Suspense registries (they are keyed by the
            // boundary fiber).
            _ctx.PruneSuspenseBoundaryState(fiber);
            // Same rationale for DOM-less AnimatePresence: the rendering fiber is the boundary that keys
            // its presence state, so prune it when the fiber unmounts (e.g. while a child is exiting).
            _ctx.PrunePresenceBoundaryState(fiber);
            _ctx.FiberMemoCache.Forget(fiber);
            DisposeHeldFallback(fiber);
        }

        // A deletion hides the fibers it disposes later where it decides (DeletionCommit), so no walk before the disposal
        // pairs a node with one. The disposal's own hide finds them gone.
        internal void HideFibers(List<ComponentFiber> fibers)
        {
            foreach (var fiber in fibers) Hide(fiber);
        }

        internal readonly record struct InlineEntry(
            ComponentFiber Fiber,
            (ComponentFiber? parentFiber, VisualElement? portalScope, VisualElement? container, object? positionKey, object identity) Key);

        // Hides the inline fibers below boundary that sit in container as its own rows do, appended to into.
        // BoundaryRemounts owns the calls. The ones mounted in an element of container, or by a Portal, stay registered,
        // for the deletion of that element or Portal to find them here.
        internal void HideBelow(
            ComponentFiber boundary, VisualElement? container, VisualElement? portal, List<InlineEntry> into)
        {
            if (container == null) return;
            if (!_tenancies.TryGetValue(container, out var tenancy)) return;
            var from = into.Count;
            foreach (var fiber in tenancy.Fibers)
            {
                if (ReferenceEquals(fiber, boundary) || !ReferenceEquals(fiber.OwningPortalPlaceholder, portal)) continue;
                if (BoundaryRemounts.IsAtOrBelow(fiber, boundary)) into.Add(new InlineEntry(fiber, _inlineFiberToKey[fiber]));
            }
            for (var i = from; i < into.Count; i++) Hide(into[i].Fiber);
        }

        // Returns whether the fiber is registered again, which one disposed while it was hidden is not.
        internal bool PutBack(in InlineEntry entry)
        {
            if (entry.Fiber.IsDisposed) return false;
            // The undo runs newest first and re-registers a fiber hidden since under the same key, so this one is out by then.
            ChildListWrites.UndoablePass?.UndoReturn(new ReturnedFiber(this, entry.Fiber));
            AddInline(entry.Fiber, entry.Key);
            return true;
        }

        internal readonly record struct ReturnedFiber(ComponentRegistry Registry, ComponentFiber Fiber)
        {
            internal void Undo() => Registry.Hide(Fiber);
        }

        internal void PutBackHeldFallback(ComponentFiber boundary)
        {
            var held = boundary.HeldFallback;
            if (held == null) return;
            boundary.HeldFallback = null;
            foreach (var entry in held) PutBack(entry);
        }

        internal void DisposeHeldFallback(ComponentFiber boundary)
        {
            var held = boundary.HeldFallback;
            if (held == null) return;
            boundary.HeldFallback = null;
            DisposeTogether(held.ConvertAll(static entry => entry.Fiber));
        }

        // Hiding before the fiber's own cascade waits for Unmount to stop reconciling its rows during the walk.
        private void Hide(ComponentFiber fiber)
        {
            if (_inlineFiberToKey.TryGetValue(fiber, out var key))
            {
                ChildListWrites.UndoablePass?.UndoHide(new HiddenFiber(this, fiber, key));
                RemoveFromOwningPortalIndex(fiber);
                _inlineFiberToKey.Remove(fiber);
                _inlineInstances.Remove(key);
                ReleaseExplicitPositionKey(key.positionKey);
                if (key.container != null && _tenancies.TryGetValue(key.container, out var tenancy))
                {
                    tenancy.Fibers.Remove(fiber);
                    if (tenancy.Fibers.Count == 0) _tenancies.Remove(key.container);
                }
                if (key.parentFiber != null)
                {
                    var counted = (key.parentFiber, key.portalScope, key.positionKey, key.identity);
                    if (_inlineKeyCounts.TryGetValue(counted, out var count) && count > 1) _inlineKeyCounts[counted] = count - 1;
                    else _inlineKeyCounts.Remove(counted);
                }
                if (key.parentFiber != null && _parentToInlineFibers.TryGetValue(key.parentFiber, out var siblings))
                {
                    siblings.Remove(fiber);
                    if (siblings.Count == 0) _parentToInlineFibers.Remove(key.parentFiber);
                }
                return;
            }
            if (_wrapperFiberInfo.TryGetValue(fiber, out var info))
            {
                ChildListWrites.UndoablePass?.UndoHide(new HiddenFiber(this, fiber, info));
                _wrapperFiberInfo.Remove(fiber);
                _wrapperIndex.Remove(info.wrapper);
            }
        }

        // A walk that hid a fiber for a deletion, and was then discarded, deleted nothing.
        internal readonly struct HiddenFiber
        {
            private readonly ComponentRegistry _registry;
            private readonly ComponentFiber _fiber;
            private readonly (ComponentFiber? parentFiber, VisualElement? portalScope, VisualElement? container, object? positionKey, object identity) _key;
            // The tenancy goes back as the object it was: the pass journal keys its shifted rows by it.
            private readonly InlineTenancy? _tenancy;
            // The element a wrapper-mounted fiber is anchored on, null for an inline one.
            private readonly VisualElement? _wrapper;

            internal HiddenFiber(ComponentRegistry registry, ComponentFiber fiber,
                (ComponentFiber? parentFiber, VisualElement? portalScope, VisualElement? container, object? positionKey, object identity) key)
            {
                (_registry, _fiber, _key, _wrapper) = (registry, fiber, key, null);
                _tenancy = null;
                if (key.container != null) registry._tenancies.TryGetValue(key.container, out _tenancy);
            }

            internal HiddenFiber(ComponentRegistry registry, ComponentFiber fiber, (VisualElement wrapper, object identity) info)
            {
                (_registry, _fiber, _wrapper, _tenancy) = (registry, fiber, info.wrapper, null);
                _key = (null, null, null, null, info.identity);
            }

            internal void Undo()
            {
                if (_fiber.IsDisposed) return;
                if (_wrapper != null)
                {
                    if (_registry._wrapperFiberInfo.ContainsKey(_fiber)) return;
                    _registry._wrapperIndex[_wrapper] = _fiber;
                    _registry._wrapperFiberInfo[_fiber] = (_wrapper, _key.identity);
                    return;
                }
                if (_registry._inlineFiberToKey.ContainsKey(_fiber)) return;
                if (_tenancy != null) _registry._tenancies.TryAdd(_key.container!, _tenancy);
                _registry.AddInline(_fiber, _key);
            }
        }

        // Disposes an inline-mounted fiber identified by reference and removes its registry entry.
        // Called by HostCommitQueue.DisposeOrphans when a container's per-call old/new fiber-set diff detects
        // an orphan (ComponentNode present on the old side but absent on the new side). The orphan
        // fiber's rendered VEs were already removed from anchor.children by the reconcile's
        // Remove ops; this method releases fiber-side resources (effects, ref cleanups, hook state).
        // The post-guard teardown triplet shared by the orphan-dispose paths. For inline-mounted orphans, the
        // parent reconcile has already settled the final state of anchor.children within this fiber's old slot
        // range — including reusing the orphan's emitted VEs in place when CanPatch=true (PatchNode rebound
        // them to the new owner). Letting Unmount run its own Reconcile(MountPoint, PreviousTree, []) would
        // then re-remove those VEs and pull the new owner's output out of the DOM, so the orphan's PreviousTree
        // is cleared first to suppress the DOM-side cleanup pass. Callers keep their own pre-guards (null /
        // already-disposed) — those differ per site and must stay outside this helper.
        private void DisposeFiberInternal(ComponentFiber fiber)
        {
            if (fiber.IsInlineMounted) fiber.PreviousTree = null;
            DisposeFiber(fiber);
            Hide(fiber);
        }

        // The children of parent that a Suspense keeps offscreen. FiberErrorBoundary.TakeQueuedReset owns the call.
        internal void DisposeOffscreenInlineChildren(ComponentFiber parent)
        {
            if (!_parentToInlineFibers.TryGetValue(parent, out var children)) return;
            List<ComponentFiber>? doomed = null;
            foreach (var child in children)
            {
                if (!child.IsDisposed && child.IsOffscreen) (doomed ??= new List<ComponentFiber>()).Add(child);
            }
            if (doomed == null) return;
            // Snapshotted first: DisposeFiberInternal removes each from the set this walk reads.
            DisposeTogether(doomed);
        }

        // A component a walk mounted itself has nothing committed for a discard to put back, and goes at once.
        internal void DisposeAndRemove(ComponentFiber fiber)
        {
            if (fiber == null) return;
            if (ChildListWrites.Undoable && !IsMountedInThePass(fiber))
            {
                DisposeTogether(new List<ComponentFiber> { fiber });
                return;
            }
            if (ChildListWrites.IsApplying)
            {
                _deferredDisposals.Add(fiber);
                return;
            }
            DisposeFiberInternal(fiber);
        }

        private bool IsMountedInThePass(ComponentFiber fiber)
        {
            foreach (var mounted in _ctx.Pass.Mounted)
            {
                if (ReferenceEquals(mounted.Fiber, fiber)) return true;
            }
            return false;
        }

        // Runs the disposals deferred while a pass applied, at the end of that pass, where a disposal's own
        // reconcile begins an ordinary pass of its own. An entry a disposal here defers again — a nested
        // pass ending inside the drain defers to this same drain — is picked up by the loop rather than by
        // a re-entrant call. An entry whose disposal throws stays out of the queue; the ones behind it stay
        // in it for the next pass end.
        internal void DrainDeferredDisposals()
        {
            if (_drainingDeferredDisposals) return;
            _drainingDeferredDisposals = true;
            try
            {
                while (_deferredDisposals.Count > 0)
                {
                    var fiber = _deferredDisposals[0];
                    _deferredDisposals.RemoveAt(0);
                    if (!fiber.IsDisposed) DisposeFiberInternal(fiber);
                }
            }
            finally
            {
                _drainingDeferredDisposals = false;
            }
        }

        internal InlineTenancy? TenancyOf(VisualElement container)
            => _tenancies.TryGetValue(container, out var tenancy) ? tenancy : null;

        // Inline-mounted lookup by tree-position key, without the create half and without re-rendering
        // anything: the old-side walk in GeneralPathReconciler reads the previously rendered
        // ComponentFiber.PreviousTree through it, and FiberContextSpine matches a spine child by it.
        internal ComponentFiber? TryGetFiberForInlineKey(
            ComponentFiber? parentFiber, object positionKey, object identity, VisualElement? portalScope,
            VisualElement? container)
        {
            return LookupInline(parentFiber, portalScope, container, positionKey, identity);
        }

        // Whether another inline child of fiber's parent is registered at fiber's Portal scope, position key and
        // identity in another container, and, where node is given, with node as the node it was last reached by.
        internal bool SharesInlineKeyElsewhere(ComponentFiber fiber, VNode? node)
        {
            if (!_inlineFiberToKey.TryGetValue(fiber, out var key) || key.parentFiber == null) return false;
            if (!_inlineKeyCounts.TryGetValue((key.parentFiber, key.portalScope, key.positionKey, key.identity), out var count)
                || count < 2 || !_parentToInlineFibers.TryGetValue(key.parentFiber, out var siblings))
            {
                return false;
            }
            foreach (var sibling in siblings)
            {
                if (ReferenceEquals(sibling, fiber) || !_inlineFiberToKey.TryGetValue(sibling, out var other)) continue;
                if (ReferenceEquals(other.container, key.container) || !ReferenceEquals(other.portalScope, key.portalScope)
                    || !Equals(other.positionKey, key.positionKey) || !Equals(other.identity, key.identity))
                {
                    continue;
                }
                if (node == null || ReferenceEquals(sibling.SourceNode, node)) return true;
            }
            return false;
        }

        // Returns the inline registration key under which fiber is registered, or false when it is not
        // an inline-mounted fiber (root / wrapper-mounted). Used by FiberContextSpine to recognize a
        // spine child while structurally walking an ancestor's output, so the Providers that
        // enclose that child can be re-pushed onto the live cursor for an isolated re-render. portalScope
        // is handed back rather than recomputed there: an isolated re-render pushes no Portal scope, so
        // the walk has nothing of its own to derive it from and a guess would look the child up under a
        // key it is not registered by.
        internal bool TryGetInlineKey(
            ComponentFiber fiber, out object? positionKey, out object? identity, out VisualElement? portalScope,
            out VisualElement? container)
        {
            if (fiber != null && _inlineFiberToKey.TryGetValue(fiber, out var key))
            {
                positionKey = key.positionKey;
                identity = key.identity;
                portalScope = key.portalScope;
                container = key.container;
                return true;
            }
            positionKey = null;
            identity = null;
            portalScope = null;
            container = null;
            return false;
        }

        // The fibers DisposeFibersUnder selects for roots, appended to into, which the first match creates. A
        // disposed fiber is still registered while a disposal cascade runs, and DisposeFibersUnder skips it.
        internal void CollectFibersUnder(HashSet<VisualElement> roots, ref List<ComponentFiber>? into)
        {
            foreach (var entry in _inlineFiberToKey)
            {
                var fiber = entry.Key;
                if (!IsInsideAny(fiber.MountPoint, roots)) continue;
                (into ??= new List<ComponentFiber>()).Add(fiber);
            }
            CollectWrapperFibersUnder(roots, ref into);
        }

        // Once a reconcile has placed a container's rows out of the order the components in them were created in
        // (ChildElementPlacement.ReorderToNewElementOrder), the components in those rows and the ones the walk placed
        // among them take the rows' order in their parents' child lists, as React's child list follows a keyed move.
        // FiberEffects orders a commit by those lists. A component outside the rows keeps its place, and two in one
        // row keep their order.
        internal void CommitChildOrderToRows(
            VisualElement container, List<(VisualElement? element, bool isExisting)> rows,
            List<(ComponentFiber Fiber, int FirstRow, int Rows)>? placements)
        {
            var rowOf = new Dictionary<VisualElement, int>();
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].element != null) rowOf[rows[i].element!] = i;
            }
            var byParent = new Dictionary<ComponentFiber, List<(ComponentFiber Fiber, int Row, int Rank)>>();
            if (placements != null)
            {
                // Ahead of the row at its first row, which it emitted before that row's leaf.
                foreach (var (fiber, firstRow, _) in placements) AddToRowOrder(byParent, fiber, firstRow, 0);
            }
            foreach (var fiber in _inlineFiberToKey.Keys)
            {
                AddToRowOrder(byParent, fiber, RowHolding(fiber.MountPoint, container, rowOf), 1);
            }
            foreach (var (fiber, info) in _wrapperFiberInfo)
            {
                AddToRowOrder(byParent, fiber, RowHolding(info.wrapper, container, rowOf), 1);
            }
            foreach (var (parent, members) in byParent)
            {
                if (members.Count < 2) continue;
                var siblings = new List<ComponentFiber>();
                var chainIndex = new Dictionary<ComponentFiber, int>();
                for (var sibling = parent.Child; sibling != null; sibling = sibling.Sibling)
                {
                    chainIndex[sibling] = siblings.Count;
                    siblings.Add(sibling);
                }
                members.Sort((a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row)
                    : a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank)
                    : chainIndex[a.Fiber].CompareTo(chainIndex[b.Fiber]));
                var included = new HashSet<ComponentFiber>();
                foreach (var member in members) included.Add(member.Fiber);
                var next = 0;
                for (var i = 0; i < siblings.Count; i++)
                {
                    if (included.Contains(siblings[i])) siblings[i] = members[next++].Fiber;
                }
                parent.CommitChildOrder(siblings);
            }
        }

        private static void AddToRowOrder(
            Dictionary<ComponentFiber, List<(ComponentFiber Fiber, int Row, int Rank)>> byParent,
            ComponentFiber fiber, int row, int rank)
        {
            if (row < 0 || fiber.Parent == null) return;
            if (!byParent.TryGetValue(fiber.Parent, out var members))
            {
                members = new List<(ComponentFiber Fiber, int Row, int Rank)>();
                byParent[fiber.Parent] = members;
            }
            members.Add((fiber, row, rank));
        }

        // The row of the container that holds anchor, or -1 for an anchor that is the container or outside it.
        private static int RowHolding(VisualElement? anchor, VisualElement container, Dictionary<VisualElement, int> rowOf)
        {
            for (var ve = anchor; ve != null && ve != container; ve = ChildListWrites.ParentOf(ve))
            {
                if (rowOf.TryGetValue(ve, out var row)) return row;
            }
            return -1;
        }

        // MUTANT_SURVIVES(equivalent): a caller reading true over an empty table collects nothing from it.
        internal bool HasWrapperMountedFibers => _wrapperFiberInfo.Count > 0;

        // The wrapper-mounted part of CollectFibersUnder.
        internal void CollectWrapperFibersUnder(HashSet<VisualElement> roots, ref List<ComponentFiber>? into)
        {
            foreach (var entry in _wrapperFiberInfo)
            {
                var fiber = entry.Key;
                if (!IsInsideAny(entry.Value.wrapper, roots)) continue;
                (into ??= new List<ComponentFiber>()).Add(fiber);
            }
        }

        // Disposes every fiber — inline-mounted or wrapper-mounted — whose anchor VE sits inside one of
        // orphanRoots (the root counts as inside itself). For inline fibers the anchor
        // is ComponentFiber.MountPoint; for wrapper-mounted fibers it is the wrapper VE
        // recorded in _wrapperFiberInfo. Used by the Suspense primary rollback path: a created
        // orphan container is dropped (GC) but its CreateElement step reconciled the container's children,
        // which may have registered inline AND/OR wrapper-mounted (an AnimatePresence child, etc.)
        // Component fibers under it. Those fibers' anchor VE becomes dangling once the orphan is
        // dropped: queued deferred layout effects would fire against a dead VE, and wrapper entries would
        // linger to confuse later identity checks. Disposing here releases registry entries, fires any
        // cleanup that has been registered (setups that never ran have none, since a suspended primary
        // subtree that never committed has no effects to clean up), and short-circuits the deferred layout-effect drain
        // via ComponentFiber.IsDisposed. Iterates snapshots because
        // FiberRenderer.Dispose mutates the registry through child cleanup cascades.
        internal void DisposeFibersUnder(HashSet<VisualElement> orphanRoots)
        {
            List<ComponentFiber>? snapshot = null;
            CollectFibersUnder(orphanRoots, ref snapshot);
            if (snapshot == null) return;
            DisposeTogether(snapshot);
        }

        // What a discarded pass mounted and no element it created holds: a component mounted into an element that stays.
        internal void DisposeMounts(List<MountedInPass> mounted)
        {
            foreach (var (fiber, _, _, _) in mounted)
            {
                if (!fiber.IsDisposed) DisposeFiberInternal(fiber);
            }
        }

        internal readonly record struct MountedInline(ComponentRegistry Registry, ComponentFiber Fiber)
        {
            internal void Undo()
            {
                if (!Fiber.IsDisposed) Registry.DisposeFiberInternal(Fiber);
            }
        }

        private void RecordDisposal(List<ComponentFiber> doomed)
            => ChildListWrites.RecordWrite(() => DisposeTogether(doomed));

        // One deletion: begun on every fiber of it before the first is disposed (ComponentFiber.BeginDeletion). A
        // fiber disposed by an earlier one's cascade is skipped.
        internal void DisposeTogether(List<ComponentFiber> doomed)
        {
            ComponentFiber.BeginDeletion(doomed);
            // A walk whose pass can still be discarded disposes nothing yet. The fibers leave the registry here, so
            // no render after this decision pairs a node with one.
            if (ChildListWrites.Undoable)
            {
                HideFibers(doomed);
                RecordDisposal(doomed);
                return;
            }
            if (ChildListWrites.IsApplying)
            {
                // Marked above, before any of them is disposed, as a synchronous disposal marks them; the
                // disposals themselves wait for the pass end (DrainDeferredDisposals).
                _deferredDisposals.AddRange(doomed);
                return;
            }
            for (var i = 0; i < doomed.Count; i++)
            {
                if (!doomed[i].IsDisposed) DisposeFiberInternal(doomed[i]);
            }
        }

        // A mount that suspended outside a Suspense expansion is abandoned and the retry creates root again, so
        // the fibers it registered under root are never reached. The reader and the fibers above it that mount under
        // root stay, the reader's resolve being what asks for the retry (FiberRenderer.NotifyAsyncResourceCompleted),
        // and are disposed there, a Suspense above the reader included; the rest go now. The chain skips a fiber an
        // inner element's call flagged, since that element is not attached under root yet.
        internal void DiscardSuspendedMountUnder(VisualElement root, ComponentFiber? reader)
        {
            if (reader == null) return;
            List<ComponentFiber>? mounted = null;
            CollectFibersInSubtree(root, ref mounted);
            if (!reader.MountDiscarded && (mounted == null || !mounted.Contains(reader))) return;
            for (var f = reader; f != null; f = f.Parent)
            {
                if (f.MountDiscarded) continue;
                if (mounted == null || !mounted.Contains(f)) break;
                f.MountDiscarded = true;
            }
            if (mounted == null) return;
            mounted.RemoveAll(f => f.MountDiscarded);
            DisposeTogether(mounted);
        }

        // Single-root form of DisposeFibersUnder(HashSet), selecting through CollectFibersInSubtree. Element teardown
        // disposes this selection when a subtree leaves the DOM (FiberElementCleaner.CleanupElement, which
        // DeletionCommit hands it to): an inline-mounted
        // fiber nested under a host element anchors on its PARENT FIBER (not the host VE), so Remove(VE) —
        // which only knows wrapper-mounted fibers — never reaches it, and the host's owning reconcile emits
        // that host as an opaque leaf, so the orphan sweep does not collect it either. When the host is torn
        // down out-of-band (type-swap, Portal unmount, VirtualList recycle, presence drop) neither path runs,
        // leaving the fiber to be re-paired as a zombie on a same-key re-entry. Disposing by MountPoint
        // containment here closes that gap. Nothing is walked when the registry holds no fibers.
        internal void DisposeFibersUnder(VisualElement root)
        {
            if (root == null) return;
            List<ComponentFiber>? snapshot = null;
            CollectFibersIn(root, ref snapshot);
            if (snapshot == null) return;
            DisposeTogether(snapshot);
        }

        // The selection DisposeFibersUnder(VisualElement) disposes, appended to into, which the first match creates.
        internal void CollectFibersIn(VisualElement root, ref List<ComponentFiber>? into)
        {
            if (_inlineFiberToKey.Count == 0 && _wrapperFiberInfo.Count == 0) return;
            CollectFibersInSubtree(root, ref into);
        }

        // The selection CollectFibersUnder makes for one root, read off the registry's indexes by container
        // rather than by testing every registered fiber's MountPoint against the root: a fiber is registered
        // under the element it mounts on (_tenancies for an inline one, _wrapperIndex for a wrapper-mounted
        // one), so the walk costs the size of the subtree the caller is tearing down anyway. A teardown of
        // many sibling subtrees stays linear in their total size instead of paying the whole registry for each.
        // A fiber whose disposal has cleared its MountPoint sits under no element, so it is not selected.
        private void CollectFibersInSubtree(VisualElement element, ref List<ComponentFiber>? into)
        {
            if (_tenancies.TryGetValue(element, out var tenancy))
            {
                foreach (var fiber in tenancy.Fibers)
                {
                    if (ReferenceEquals(fiber.MountPoint, element)) (into ??= new List<ComponentFiber>()).Add(fiber);
                }
            }
            if (_wrapperIndex.TryGetValue(element, out var wrapped) && ReferenceEquals(wrapped.MountPoint, element))
            {
                (into ??= new List<ComponentFiber>()).Add(wrapped);
            }
            for (var i = 0; i < ChildListWrites.HierarchyCount(element); i++)
            {
                CollectFibersInSubtree(ChildListWrites.HierarchyChild(element, i), ref into);
            }
        }

        // The containment form above cannot express this selection: the fiber is a sibling of the elements
        // a portal teardown removes rather than a descendant of any of them, so the parent-walk steps
        // straight past it (ComponentFiber.OwningPortalPlaceholder owns why the fiber is stamped rather
        // than located). Selecting by MountPoint alone would be wrong in the other direction — one target
        // carries the ranges of several Portals plus whatever rendered the target itself.
        // The selection DisposeInlineFibersOwnedByPortal disposes, appended to into, which the first match creates.
        internal void CollectInlineFibersOwnedByPortal(VisualElement placeholder, ref List<ComponentFiber>? into)
        {
            if (placeholder == null || !_inlineFibersOfPortal.TryGetValue(placeholder, out var stamped)) return;
            List<ComponentFiber>? doomed = null;
            foreach (var fiber in stamped)
            {
                if (fiber.IsDisposed) continue;
                (doomed ??= new List<ComponentFiber>()).Add(fiber);
            }
            if (doomed == null) return;
            // A fiber below them that carries no stamp is reached through the parent index: the registry key pins
            // a fiber to one parent for its whole life, which is what makes this select exactly the subtree that
            // goes with each already-doomed fiber.
            var reached = new HashSet<ComponentFiber>(doomed);
            for (var i = 0; i < doomed.Count; i++)
            {
                if (!_parentToInlineFibers.TryGetValue(doomed[i], out var children)) continue;
                foreach (var child in children)
                {
                    if (child.IsDisposed || !reached.Add(child)) continue;
                    doomed.Add(child);
                }
            }
            (into ??= new List<ComponentFiber>()).AddRange(doomed);
        }

        // FiberElementCleaner.CleanupPortal owns the call.
        internal void DisposeInlineFibersOwnedByPortal(VisualElement placeholder)
        {
            List<ComponentFiber>? doomed = null;
            CollectInlineFibersOwnedByPortal(placeholder, ref doomed);
            if (doomed == null) return;
            // Snapshotted first: DisposeFiberInternal mutates the dictionary this walk reads, through
            // its own child cleanup cascades as well as its own unregister.
            DisposeTogether(doomed);
        }

        private static bool IsInsideAny(VisualElement? mountPoint, HashSet<VisualElement> roots)
        {
            for (var ve = mountPoint; ve != null; ve = ChildListWrites.ParentOf(ve))
            {
                if (roots.Contains(ve)) return true;
            }
            return false;
        }

        // Disposes the wrapper-mounted fiber bound to wrapper when its identity
        // differs from newIdentity. Inline-mounted fibers anchor on their parent
        // fiber (not a VE) and are not eligible for identity-based eviction here.
        // Invariant: at most one fiber is bound per wrapper VE — _wrapperIndex[wrapper] is
        // overwritten on each register so the prior identity is evicted before a new one lands.
        public bool RemoveIfDifferentIdentity(VisualElement wrapper, object newIdentity)
        {
            if (!_wrapperIndex.TryGetValue(wrapper, out var fiber)) return false;
            if (!_wrapperFiberInfo.TryGetValue(fiber, out var info)) return false;
            if (Equals(info.identity, newIdentity)) return false;

            DisposeFiber(fiber);
            Hide(fiber);
            return true;
        }

        // Disposes the wrapper-mounted fiber bound to wrapper, if any. Inline-mounted
        // fibers anchor on their parent fiber (the host VE is not their anchor in the depth-first model),
        // so they are disposed by the reconcile orphan sweep (a ComponentNode present on the old side but
        // absent on the new side) via DisposeAndRemove, not by VE removal.
        // FiberRenderer.Dispose is idempotent.
        public void Remove(VisualElement wrapper)
        {
            if (_wrapperIndex.TryGetValue(wrapper, out var wrapperFiber))
            {
                if (ChildListWrites.IsApplying)
                {
                    _deferredDisposals.Add(wrapperFiber);
                    return;
                }
                DisposeFiber(wrapperFiber);
                Hide(wrapperFiber);
            }
        }

        public void Dispose()
        {
            var total = _inlineInstances.Count + _wrapperIndex.Count;
            if (total == 0)
            {
                _deferredDisposals.Clear();
                InlinePositionKeyBoxes.Clear();
                InlineExplicitPositionKeyBoxes.Clear();
                return;
            }
            // Snapshot the fiber set before any Dispose runs. FiberRenderer.Dispose may reach back
            // into the registry via descendant cleanup, which mutates these indexes; iterating a live
            // dictionary here would throw InvalidOperationException on the next MoveNext. Re-entrant
            // cleanup may have disposed some fibers already by the time the snapshot loop reaches them;
            // FiberRenderer.Dispose is idempotent (IsDisposed early-return), so the loop is safe
            // without an explicit ContainsKey guard.
            var snapshot = new ComponentFiber[total];
            _inlineInstances.Values.CopyTo(snapshot, 0);
            _wrapperIndex.Values.CopyTo(snapshot, _inlineInstances.Count);
            foreach (var fiber in snapshot)
            {
                FiberRenderer.DisposeWork(fiber);
            }
            // Bulk clear is intentional: any nested Remove during the snapshot loop has already
            // partially mutated the indexes, but the registry is going away wholesale so the
            // remaining entries (if any) are unreachable. Contract: every index defined on this
            // class must be cleared here. Adding a new index without updating this block leaks.
            _inlineInstances.Clear();
            _inlineFiberToKey.Clear();
            _inlineFibersOfPortal.Clear();
            _portalIndexNodes.Clear();
            _parentToInlineFibers.Clear();
            _inlineKeyCounts.Clear();
            _deferredDisposals.Clear();
            _tenancies.Clear();
            _wrapperIndex.Clear();
            _wrapperFiberInfo.Clear();
            InlinePositionKeyBoxes.Clear();
            InlineExplicitPositionKeyBoxes.Clear();
        }
    }

    // The inline fibers whose rows share one container, and a running total of the rows FiberCommitWork has
    // moved the recorded starts on that container for; FiberCommitWork.RowCountWindow owns why the total
    // is kept.
    internal sealed class InlineTenancy
    {
        internal readonly HashSet<ComponentFiber> Fibers = new();

        private readonly FiberPassJournal _journal;
        private int _shiftedRows;

        internal InlineTenancy(FiberPassJournal journal) => _journal = journal;

        internal int ShiftedRows
        {
            get => _shiftedRows;
            set
            {
                _journal.RecordShiftedRows(this);
                _shiftedRows = value;
            }
        }
    }
}
