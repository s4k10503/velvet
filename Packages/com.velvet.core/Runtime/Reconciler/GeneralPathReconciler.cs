#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The general (inline-expansion + live-context commit) reconcile path. When a child container holds a
    // ComponentNode / Provider / Fragment / Suspense / Memo / AnimatePresence (anything wrapper-less or
    // rendering), the flat Indexed/Keyed fast path cannot apply: this collaborator walks the new tree once
    // under live context, expanding transparent nodes inline into the parent's slot range, rendering each
    // Component in-scope of its ancestor Providers, and committing each emitted host leaf (CreateElement /
    // PatchNode) before the removals and the reorder run in FinalizeGeneralCommit. The old side is
    // reproduced structurally (no render) so the diff matches the previously committed leaf order. Suspense
    // and AnimatePresence are expanded wrapper-less here, including their suspend/rollback and enter/exit
    // ghost machinery — the ghost-leak-sensitive core. Identity keys + patch-compatibility resolve through
    // the shared ReconcileKeying; the AnimatePresence variant-exit resolution lives here (TryResolveVariantExit).
    internal sealed partial class GeneralPathReconciler
    {
        private readonly ReconcilerContext _ctx;
        private readonly FiberNodePatcher _patcher;
        private readonly NodePatchWalk _patchWalk;
        private readonly NodeCreateWalk _createWalk;
        private readonly FiberElementCleaner _cleaner;
        // Shared with the keyed/indexed fast path.
        private readonly ChildElementPlacement _placement;
        // Shared identity-key resolution (same instance the fast path uses).
        private readonly ReconcileKeying _keying;

        public GeneralPathReconciler(ReconcilerContext ctx, NodePatchWalk patchWalk,
            NodeCreateWalk createWalk, FiberElementCleaner cleaner, ChildElementPlacement placement,
            ReconcileKeying keying)
        {
            _ctx = ctx;
            _patcher = patchWalk.Patcher;
            _patchWalk = patchWalk;
            _createWalk = createWalk;
            _cleaner = cleaner;
            _placement = placement;
            _keying = keying;
        }

        #region Commit

        // Per-call state for the general (expansion) reconcile path. The new-side live-context walk
        // commits each emitted leaf — CreateElement / PatchNode while the enclosing
        // Providers are still pushed on the live ComponentContextStack — so an element
        // descendant (and any Component nested inside it) renders in-scope of its ancestor Providers
        // without a pre-captured snapshot. The committed VEs are recorded here in new order and the
        // post-walk FinalizeGeneralCommit performs the removals and the reorder
        // (neither needs live context). This is a depth-first descent that reconciles + renders
        // each node under live context, then places its host element on the way back up; the
        // flat fast path (pure-leaf containers) keeps the time-sliced Indexed/Keyed machinery.
        internal sealed class GeneralCommitState
        {
            public HostInstance Parent;
            public int SlotStart;
            // See ChildElementPlacement.PlacementRange.
            public int FirstOp;
            public VNode?[]? OldNodes;
            // The key each OldNodes entry was emitted under, index-aligned with it and owned by the fiber
            // OldOwners names from the map build on.
            public List<ChildKey> OldKeys = null!;
            public Dictionary<ChildKey, (int index, VNode? node)> OldKeyMap = null!;
            // The old leaves a new leaf has taken, patched or replaced, by index: two leaves sharing a key can
            // both be taken. FinalizeGeneralCommit narrows it to the ones patched.
            public HashSet<int> UsedOldIndices = null!;
            public HashSet<ChildKey> NewKeys = null!;
            public List<(HostInstance element, bool isExisting)> NewElements = null!;
            // The fiber whose output emitted each OldNodes entry, index-aligned with it.
            public List<ComponentFiber?> OldOwners = null!;
            // The position each OldNodes entry was walked at in this container's walk, zero where it sat at the root of a
            // fiber's tree or of the container's children: which construct, if any, the leaf sat in.
            public List<long> OldTurns = null!;
            // One entry per NewElements entry (parallel list), truncated with it when a speculative subtree
            // (Suspense primary) rolls back: the old leaf it took (-1 for none), and whether it and every entry
            // before it took the old leaf at their own index.
            public List<CommittedLeaf> Committed = null!;
            // The component fibers whose expansion this walk completed, each with the NewElements index its
            // rows begin at and how many it emitted. FinalizeGeneralCommit writes them onto the fiber where it
            // places the rows. RollbackCommitTo leaves the entries of a suspended primary's fibers in place, so
            // those fibers are written the rows they had before the rollback.
            public List<(ComponentFiber Fiber, int FirstRow, int Rows)> Placements = null!;
            // The last unit this walk opened, for ChildElementPlacement to say which of them it moves.
            public PlacementUnit? LastUnit;

            // For a span of rows taken back from row on. The units open now stand around it, and hold what the walk emits
            // in its place.
            public void ForgetUnitsFrom(int row, PlacementUnit? around)
            {
                while (LastUnit != null && LastUnit.FirstRow >= row && !ReferenceEquals(LastUnit, around)) LastUnit = LastUnit.Earlier;
            }

            // The fibers of the component nodes this walk met after an abort and did not render.
            public HashSet<ComponentFiber>? SkippedByAbort;
            // Where the fibers and constructs this container's walk reached begin among the pass's recorded writes, which the
            // deletions under them run at. Keyed by the position inside this walk, which restarts for each container.
            public Dictionary<TurnKey, TurnAnchor> Anchors = null!;
            // The container's own turn, where what none of the walk's fibers kept runs; null where no pass records.
            public TurnAnchor? ContainerAnchor;
            // Whether the walk records the begins of its turns: only its own TakeDownTheDeletion reads them, and a container
            // with nothing on its old side deletes nothing.
            public bool RecordsTurns;
            // The construct each construct of the old side sat in, as the position it was walked at, zero for the fiber's own
            // root, so a deletion whose construct the new side dropped can climb to one it kept.
            public Dictionary<TurnKey, OldConstruct> OldTurnParents = null!;
            // What the Suspenses and the Activities of this walk hid or revealed, in walk order, applied once
            // FinalizeGeneralCommit has placed what the walk emitted: React disconnects and reconnects them in its commit,
            // and a walk that rolls back or stops leaves on screen what was there.
            public List<OffscreenTurn>? OffscreenTurns;
            // The record each Suspense of this walk replaced, oldest first, put back where the walk throws.
            public List<(ComponentFiber? Boundary, HostInstance Container, HostInstance PortalScope, long Position,
                ReconcilerContext.SuspenseFallbackRecord? Before)>? RecordsBefore;
            // The offscreen state each fiber a Suspense of this walk hid or revealed had before, oldest first, put
            // back where the walk throws: the next walk reads it to decide which fibers it hides or reveals, and
            // OffscreenTurns, which would have hidden or shown their effects to match, is never applied.
            public List<(ComponentFiber Fiber, bool IsOffscreen, HostInstance HiddenUnder,
                ComponentFiber? OffscreenUnder)>? OffscreenBefore;
            // Whether each V.Activity of this walk was hidden before it changed, oldest first, put back where the walk
            // throws, as OffscreenBefore is.
            public List<(ComponentFiber Activity, bool Hidden)>? ActivitiesBefore;
            // Which element an old leaf is, read before the walk and again where a drain wrote into the container
            // (OldSlotOccupants.ResolveAgain).
            public OldSlotOccupants OldOccupants = null!;
            // What a presence's removals of this walk keep until the removals run: the put-back of the presence's
            // per-key records and the unstaging of the settles it staged, applied where the walk throws or an abort
            // skips the removals, since the next walk reads those records to find the leaves still on screen and
            // stages those settles again.
            public List<Action>? PutBackRemovals;
            // What a presence's drops of this walk dispose once the walk is known to commit, ahead of the removals:
            // the fibers under a dropped ghost's anchor, which an abort leaves standing with the leaves.
            public List<Action>? BeforeRemovals;
        }

        // The changes that fall at one place among the pass's recorded writes, where its mutation phase makes them.
        internal sealed class OffscreenTurn
        {
            // The fibers hidden (true) or revealed (false).
            internal List<(ComponentFiber Fiber, bool Hidden)>? Fibers;
            // The outermost elements hidden (true) or revealed (false), each with its NewElements row. RollbackCommitTo
            // drops those of the rows it takes back, whose elements can be in the pool by the time this is applied.
            internal List<(int Row, HostInstance Element, bool Hidden)>? Elements;
            // How many ops the pass had recorded behind this, and what its op runs. Zero and null where the walk records none.
            internal int End;
            internal Action? Apply;
        }

        // A construct of the old side, or a component, which has turn 0: the position of the construct it sat in, where its
        // rows began among the old leaves, and its place among all of these, each ahead of what it holds.
        internal readonly record struct OldConstruct(long Enclosing, int FirstRow, int Order);

        internal readonly record struct CommittedLeaf(int OldIndex, bool Linear, ChildKey Key);

        // The three tables whose contents are meaningful only within one Reconcile call: they are rented
        // together at its start and returned together at its end, and the orphan diff (old \ new) is valid
        // only over a matched pair. Scoping them as one value is what keeps a sibling fiber's re-render —
        // which reconciles under a different parent and slot range — from falsely orphaning fibers it never
        // walked. Taken by `in`, since a reconcile pass must not allocate to hand them over.
        internal readonly struct InlinePairing
        {
            internal List<ComponentFiber> OldFibers { get; init; }
            internal HashSet<ComponentFiber> NewFibers { get; init; }
            internal ProviderPairTable OldProviders { get; init; }
            internal List<ComponentFiber?> OldOwners { get; init; }
            internal List<ChildKey> OldKeys { get; init; }
            internal List<long> OldTurns { get; init; }
            internal Dictionary<TurnKey, OldConstruct> OldTurnParents { get; init; }
        }

        // Reconcile entry for a container whose new children require inline expansion (NeedsExpansion
        // names the kinds), or whose old side reached a descendant fiber — ChildReconciler's call site
        // gives why that second one cannot take the time-sliced diff, and neither can this: nothing
        // here reads a frame budget, so a pass that enters here runs to completion. The new tree
        // is walked once under live context: Providers push (and stay pushed through the subtree),
        // Components render, and each emitted host leaf is matched against oldNodes
        // and committed via CommitLeaf while the live stack still reflects its ancestor
        // Providers. Removals and the reorder run afterwards in FinalizeGeneralCommit.
        // Returns whether the removal pass ran, which an abort raised anywhere earlier in the pass skips.
        internal bool ReconcileGeneral(
            HostInstance parent,
            VNode?[] oldNodes,
            VNode?[] newChildren,
            int slotStart,
            in InlinePairing pairing)
        {
            var oldFibers = pairing.OldFibers;
            var newFibers = pairing.NewFibers;
            var oldProviders = pairing.OldProviders;
            var pool = _ctx.BufferPool;
            var commit = new GeneralCommitState
            {
                Parent = parent,
                SlotStart = slotStart,
                FirstOp = _ctx.Pass.Ops.Count,
                OldNodes = oldNodes,
                OldKeys = pairing.OldKeys,
                OldKeyMap = pool.RentOldKeyMap(),
                UsedOldIndices = pool.RentOrphanedIndexSet(),
                NewKeys = pool.RentKeySet(),
                NewElements = pool.RentElementList(),
                OldOwners = pairing.OldOwners,
                OldTurns = pairing.OldTurns,
                Committed = new List<CommittedLeaf>(),
                Placements = pool.RentPlacementList(),
                OldOccupants = pool.RentOldSlotOccupants(),
                Anchors = pool.RentAnchorTable(),
                OldTurnParents = pairing.OldTurnParents,
            };
            var owner = _ctx.FiberStack.Current;
            var remountsFrom = _ctx.Remounts.Here;
            var replacedFromAbove = false;
            var removalsRan = false;
            DeletionCommit? deletion = null;
            try
            {
                commit.RecordsTurns = oldNodes.Length > 0 || oldFibers.Count > 0;
                commit.ContainerAnchor = RecordTurn(commit, owner, 0, parent);
                if (!parent.IsNone) commit.OldOccupants.Resolve(parent, slotStart, oldNodes.Length, int.MaxValue, _patcher);
                _ctx.OpenOldInstances.Add(commit.OldOccupants);
                if (commit.OldKeys.Count == 0)
                {
                    for (var i = 0; i < oldNodes.Length; i++) commit.OldKeys.Add(_keying.ReconcileKey(oldNodes[i], i));
                }
                for (var i = 0; i < oldNodes.Length; i++)
                {
                    commit.OldKeys[i] = commit.OldKeys[i].OwnedBy(commit.OldOwners[i]);
                    commit.OldKeyMap[commit.OldKeys[i]] = (i, oldNodes[i]);
                }

                // Live-context walk: emit + commit each new leaf under its ancestor Providers.
                var prevFlag = _ctx.ContextValueChanged;
                var walk = pool.RentInlineWalk();
                walk.IsNewSide = true;
                walk.Parent = parent;
                walk.SlotStart = slotStart;
                walk.OldFibers = oldFibers;
                walk.NewFibers = newFibers;
                walk.OldProvidersForPairing = oldProviders;
                walk.Commit = commit;
                try
                {
                    ExpandInlineRecursive(walk, newChildren, FiberKeying.WalkRoot);
                    // Behind the reveals of the walk, which leave its rows hidden all the same.
                    if (HidesRowsIn(parent)) HideActivityRows(walk, 0, commit.NewElements.Count);
                }
                catch (Exception exception)
                {
                    // Nothing this walk created is placed before FinalizeGeneralCommit, so a throw out of it — a
                    // failure, or a suspend no Suspense span of this walk caught — leaves those elements to no
                    // caller: they go the way a suspended span's do.
                    RollbackCommitTo(commit, 0, fibersBefore: null, newFibers);
                    RestoreWhatTheSuspensesWrote(commit);
                    // A boundary above discards everything this walk rendered, so the components it mounted go
                    // too, where a suspended span keeps them for the retry.
                    if (exception is BoundaryCaughtSignal signal)
                    {
                        replacedFromAbove = true;
                        _ctx.Remounts.PutBackTreesSince(remountsFrom);
                        DisposingFailedOutputOf(signal.Boundary, () => DisposeFibersMountedBy(oldFibers, newFibers));
                    }
                    throw;
                }
                finally
                {
                    _ctx.ContextValueChanged = prevFlag;
                    pool.ReturnInlineWalk(walk);
                }

                // Ahead of the cleanups, which must not reach a fiber this keeps.
                if (_ctx.IsAborted)
                {
                    _ctx.Remounts.GiveUpSince(remountsFrom, keepsReads: true);
                    KeepFibersTheStoppedWalkLeft(
                        oldFibers, newFibers, commit.SkippedByAbort, OwnerKeepsItsNewTree(owner) ? owner : null);
                }
                deletion = TakeDownTheDeletion(commit, oldFibers, newFibers, owner);
                removalsRan = !_ctx.IsAborted;
                if (removalsRan)
                {
                    _ctx.Remounts.CommitSince(remountsFrom);
                    if (commit.BeforeRemovals != null) foreach (var dispose in commit.BeforeRemovals) dispose();
                    FinalizeGeneralCommit(commit, deletion);
                    ApplyOffscreenChanges(commit);
                }
                else
                {
                    RollbackCommitTo(commit, 0, fibersBefore: null, newFibers);
                    // The fibers KeepFibersTheStoppedWalkLeft kept stand as the screen does, which is what this
                    // puts their offscreen state back to.
                    RestoreWhatTheSuspensesWrote(commit);
                }
                // A deferred deletion disposes its fibers where it tears down.
                for (var group = deletion; group != null; group = group.NextGroup)
                {
                    if (!group.DefersTeardown) _ctx.HostCommit.DisposeOrphans(group.OldFibers!, newFibers);
                }
                return removalsRan;
            }
            finally
            {
                var completing = deletion;
                for (DeletionCommit? next; completing != null; completing = next)
                {
                    next = completing.NextGroup;
                    completing.Complete();
                }
                // Whether the walk threw or an abort skipped the removals, a completion that waits on them has nothing
                // to follow.
                if (!removalsRan)
                {
                    _ctx.DropCompletionsRemovedBy(commit);
                    if (commit.PutBackRemovals != null)
                    {
                        for (var i = commit.PutBackRemovals.Count - 1; i >= 0; i--) commit.PutBackRemovals[i]();
                    }
                }
                _ctx.Remounts.GiveUpSince(remountsFrom, keepsReads: !replacedFromAbove);
                _ctx.Remounts.End(remountsFrom);
                pool.ReturnAnchorTable(commit.Anchors);
                pool.ReturnPlacementList(commit.Placements);
                pool.Return(commit.OldKeyMap);
                pool.ReturnOrphanedIndexSet(commit.UsedOldIndices);
                pool.ReturnKeySet(commit.NewKeys);
                pool.Return(commit.NewElements);
                var open = _ctx.OpenOldInstances.LastIndexOf(commit.OldOccupants);
                if (open >= 0) _ctx.OpenOldInstances.RemoveAt(open);
                pool.ReturnOldSlotOccupants(commit.OldOccupants);
            }
        }

        // Of the old fibers a stopped walk left out of newFibers, a dropped one goes and the rest stay. A
        // fiber is dropped where the tree its parent holds now, which the next render diffs from, was read by
        // this walk and gave it no node. That is so for a parent this walk reached, and for the container's
        // owner unless the owner's own render is the pass the abort discards. A node met after the abort is
        // skipped rather than rendered, so those are recorded and count as met. A dropped fiber's descendants
        // go with it. Kept fibers join newFibers so the cleanups and the sweep pass over them.
        private static void KeepFibersTheStoppedWalkLeft(
            List<ComponentFiber> oldFibers,
            HashSet<ComponentFiber> newFibers,
            HashSet<ComponentFiber>? skippedByAbort,
            ComponentFiber? ownerWithStandingTree)
        {
            List<ComponentFiber>? kept = null;
            HashSet<ComponentFiber>? dropped = null;
            // oldFibers lists a component after its own descendants, so walking it backwards meets each
            // parent before its children.
            for (var i = oldFibers.Count - 1; i >= 0; i--)
            {
                var fiber = oldFibers[i];
                if (newFibers.Contains(fiber)) continue;
                var parent = fiber.Parent;
                var parentTreeStands = parent != null
                    && (newFibers.Contains(parent) || ReferenceEquals(parent, ownerWithStandingTree));
                var droppedHere = parent != null
                    && (dropped?.Contains(parent) == true
                        || (parentTreeStands && skippedByAbort?.Contains(fiber) != true));
                if (droppedHere) (dropped ??= new HashSet<ComponentFiber>()).Add(fiber);
                else (kept ??= new List<ComponentFiber>()).Add(fiber);
            }
            if (kept == null) return;
            foreach (var fiber in kept) newFibers.Add(fiber);
        }

        // FiberRenderer discards an aborted render's tree by the flag the top-level pass sets, so the owner
        // whose own render is that pass loses the tree it rendered; an owner rendered inline in an enclosing
        // walk has already committed the one it holds.
        private bool OwnerKeepsItsNewTree(ComponentFiber? owner)
            => owner != null && !ReferenceEquals(owner.Reconciler, _ctx.CurrentPass);

        // Matches one emitted new leaf against the old leaves and commits it in place under the live
        // context: an existing element of the same identity is patched (its children reconcile via
        // NodePatchWalk while ancestor Providers are still pushed), otherwise a fresh element is
        // created (its children reconcile via CreateElement under the same live context). The
        // element is recorded in GeneralCommitState.NewElements in new order; its final
        // placement is decided by FinalizeGeneralCommit. Existing elements stay at their
        // old DOM position (PatchNode preserves parent child order), created elements are orphans.
        //
        // The key is owned by the fiber the walk has reached. A Component's subtree is expanded away before the
        // leaves are matched, so without the owner the diff sees two plain elements at one position and patches
        // the departing component's element into the arriving one. What the departing body left inside it then
        // has to leave through the diff, and an AnimatePresence's committed leaves reach an old side only from
        // ReconcilerContext.PresenceStates, keyed on the boundary fiber that rendered them: the reused element's
        // children reconcile under the arriving fiber, so that lookup misses and those leaves are absent from
        // the old side the removal pass reads.
        //
        // reusedByOwner is whether the fiber that emitted the leaf rendered nothing in this pass and no pending work
        // needs this leaf patched. An element node it hands back is then the very instance it committed, which ChildReconciler's indexed and keyed passes
        // already treat as diff-free: patching it onto its own element would reconcile every descendant against
        // itself. The element keeps the slot the old leaf held, so the placement after the walk still moves it.
        private void CommitLeaf(
            VNode? node, GeneralCommitState commit, ChildKey emittedKey, bool reusedByOwner,
            (long SlotPath, int NodeIndex) place)
        {
            // A walk a catch on the aborting path stopped commits no further leaf: a leaf matched by slot would
            // patch whatever the fallback's reconcile left at that slot.
            if (_ctx.IsAborted) return;
            var key = emittedKey.OwnedBy(_ctx.FiberStack.Current);
            var oldNodes = commit.OldNodes!;

            if (commit.NewKeys.Contains(key))
            {
                FiberLogger.LogWarning("GeneralPathReconciler",
                    $"Duplicate key detected among new siblings: {key}. " +
                    "Both siblings render; give each sibling a unique key.");
            }
            var ordinal = commit.NewElements.Count;
            var linear = ordinal == 0 || commit.Committed[ordinal - 1].Linear;
            var oldIndex = MatchOldLeaf(commit, key, ordinal, linear);
            if (oldIndex >= 0)
            {
                var oldNode = oldNodes[oldIndex];
                var existingDom = commit.OldOccupants.Occupant(oldIndex);
                if (reusedByOwner && !_ctx.PatchesEveryNode && ReferenceEquals(oldNode, node) && node is ElementNode
                    && _ctx.HostConfig.SlotOwnerOf(existingDom) == existingDom
                    && !_ctx.StackingFacts.ContainsKey(existingDom.Element()))
                {
                    commit.NewElements.Add((existingDom, true));
                }
                else if (ReconcileKeying.CanPatch(oldNode, node))
                {
                    existingDom = _patchWalk.PatchNode(commit.OldOccupants.Resolved(oldIndex), oldNode, node);
                    if (_ctx.IsAborted) return;
                    commit.NewElements.Add((existingDom, true));
                }
                else
                {
                    commit.NewElements.Add((_createWalk.CreateElement(node), false));
                }
                commit.UsedOldIndices.Add(oldIndex);
            }
            else
            {
                var newElement = _createWalk.CreateElement(node);
                commit.NewElements.Add((newElement, false));
            }
            // Claimed with the Committed entry rather than at the check above, because RollbackCommitTo takes back
            // only the keys of Committed entries, which a leaf whose create or patch throws never reaches.
            commit.NewKeys.Add(key);
            commit.Committed.Add(new CommittedLeaf(oldIndex, linear && oldIndex == ordinal, key));
            if (node is BaseElementNode { Children: { Length: > 0 } }) RecordWalkPlace(commit, place);
        }

        // React's reconcileChildrenArray: while each leaf so far took the old leaf at its own index, a leaf
        // whose key that old leaf carries takes it too, so siblings repeating a key in an unchanged order keep
        // their elements. After the first that does not, a key resolves to its last old leaf, and to none once
        // that leaf is taken.
        //
        // Old leaf i is committed at parent.children[slotStart + i] (the previous render placed leaves in
        // expansion order; patches stay in place and creates are orphans, so the bound holds throughout the
        // walk). The slot check degrades a stale oldNodes/DOM mismatch (e.g. after a prior aborted/suspended
        // commit) to a fresh create instead of throwing IndexOutOfRange — the time-sliced keyed path asserts
        // this invariant; the general path can be re-entered mid-suspend so it guards defensively.
        private int MatchOldLeaf(GeneralCommitState commit, ChildKey key, int ordinal, bool linear)
        {
            int oldIndex;
            if (linear && ordinal < commit.OldKeys.Count && commit.OldKeys[ordinal].Equals(key)
                && !commit.UsedOldIndices.Contains(ordinal))
            {
                oldIndex = ordinal;
            }
            else if (commit.OldKeyMap.TryGetValue(key, out var old) && !commit.UsedOldIndices.Contains(old.index))
            {
                oldIndex = old.index;
            }
            else
            {
                return -1;
            }
            return _ctx.ChildLists.TryGetPhysical(commit.Parent, commit.SlotStart + oldIndex, out _) ? oldIndex : -1;
        }

        // The position a node at position was walked at, which names the construct it sits in; zero where position is the
        // root of a fiber's tree or of the container's children.
        private static long TurnAt(WalkPosition position)
            => position.SlotPath == FiberKeying.RootSlotPath ? 0 : position.SlotPath;

        // Emits one expanded leaf under the key its position gives it: commits it in place under live context
        // (general path) or collects it into the flat structural result (old-side / fast-path expansion),
        // recording beside it that key and the fiber the walk had reached. One method writes all three, so
        // neither KeysOut nor OwnersOut can fall behind Result.
        //
        // An unkeyed leaf is keyed by its slot under the SlotPath FiberKeying.ComponentChild restarts, not by a
        // count of the leaves emitted before it. With the owner the key carries, that matches a component's
        // elements within its own output, so a component matched by key finds them again wherever its siblings
        // moved it, and what an earlier sibling emits moves none of them.
        private void Emit(InlineWalk walk, VNode? node, WalkPosition position, int nodeIndex)
        {
            var key = ReconcileKeying.ScopedKey(node, position.Scope, nodeIndex, position.SlotPath);
            if (walk.Commit != null)
            {
                // A fiber below the owner with work pending is rendered by the patch of the node that holds it.
                CommitLeaf(node, walk.Commit, key,
                    walk.ReusedOwner != null && ReferenceEquals(walk.ReusedOwner, _ctx.FiberStack.Current)
                        && !(walk.ReusedOwnerPendingBelow && FiberPendingWork.MayHoldFiber(node)),
                    (position.SlotPath, nodeIndex));
            }
            else if (node != null)
            {
                walk.Result!.Add(node);
                walk.KeysOut?.Add(key);
            }
            // MUTANT_SURVIVES(unreachable): no caller reaches this method with a null node.
            // Both call sites sit under a switch whose first arm is `case null: continue;`.
            if (walk.OwnersOut != null && node != null)
            {
                walk.OwnersOut.Add(_ctx.FiberStack.Current);
                walk.TurnsOut?.Add(TurnAt(position));
            }
        }

        // Writes where this walk committed the leaf added last to commit, for ReconcilerContext.WalkPlaces.
        private void RecordWalkPlace(GeneralCommitState commit, (long SlotPath, int NodeIndex) place)
        {
            _ctx.WalkPlaces[_ctx.HostConfig.NodeInstanceOf(commit.NewElements[commit.NewElements.Count - 1].element).Element()] = place;
        }

        // Rolls a speculative subtree's commits back to preCount entries. A
        // created orphan element (isExisting == false) was never placed and is not reached by
        // FinalizeGeneralCommit, so its poolable leaves are reclaimed via
        // FiberElementCleaner.ReturnRolledBackOrphan; a patched existing element's key
        // is un-used so FinalizeGeneralCommit removes it (the discarded subtree — a
        // suspended Suspense primary the boundary never committed — is replaced by the fallback). A container orphan (e.g.
        // V.Div) is dropped (GC) — its DOM was never placed — but Velvet inline-expands a
        // ComponentNode in its children into a registered fiber whose MountPoint is the orphan
        // container, so the fiber would linger in ComponentRegistry with effects
        // queued against a dead VE. The fibers added during this speculative span that mounted
        // onto a created orphan VE are disposed here so their effect cleanup fires and the
        // registry entry is freed; a later resolve recreates them cleanly. Fibers mounted onto the
        // parent's children directly (wrapper-less inline at the suspended slot, not nested under
        // a created container) are retained — those slots are re-filled by the fallback / by the
        // later resolve's re-expansion, which reuses the retained subtree.
        private void RollbackCommitTo(GeneralCommitState commit, int preCount,
            HashSet<ComponentFiber>? fibersBefore = null,
            HashSet<ComponentFiber>? newFibers = null)
        {
            var orphanContainers = CollectOrphanContainers(commit, preCount);
            if (orphanContainers != null)
            {
                if (newFibers != null)
                {
                    List<ComponentFiber>? drop = null;
                    foreach (var f in newFibers)
                    {
                        if (fibersBefore != null && fibersBefore.Contains(f)) continue;
                        if (f == null || f.MountPoint.IsNone) continue;
                        if (IsInsideOrphan(f.MountHost, orphanContainers))
                        {
                            (drop ??= new List<ComponentFiber>()).Add(f);
                        }
                    }
                    if (drop != null)
                    {
                        foreach (var f in drop) newFibers.Remove(f);
                    }
                }
                _ctx.ComponentRegistry.DisposeFibersUnder(orphanContainers);
            }
            // The rolled-back leaves' keys leave NewKeys, so a boundary's fallback leaf carrying one of them is not
            // reported as a duplicate. What they put in UsedOldIndices stays: a Suspense primary's leaves are keyed
            // under its own scope (FiberKeying.SuspenseSubtree), which no later leaf of the walk carries, a
            // boundary's catch marks every old row of its output taken anyway (ForgetOldRowsOf), and the other
            // rollbacks end the walk.
            for (var i = commit.NewElements.Count - 1; i >= preCount; i--)
            {
                commit.NewKeys.Remove(commit.Committed[i].Key);
                var (element, isExisting) = commit.NewElements[i];
                if (!isExisting)
                {
                    _cleaner.ReturnRolledBackOrphan(element.ElementOrNull());
                }
            }
            commit.NewElements.RemoveRange(preCount, commit.NewElements.Count - preCount);
            commit.Committed.RemoveRange(preCount, commit.Committed.Count - preCount);
            commit.OffscreenTurns?.ForEach(turn => turn.Elements?.RemoveAll(change => change.Row >= preCount));
            commit.ForgetUnitsFrom(preCount, _ctx.Pass.Around);
        }

        // A created container orphan (e.g. V.Div) reconciled its declared children during CreateElement, so
        // a Component child of that container is registered in ComponentRegistry with its MountPoint
        // pointing into the (about-to-be-dropped) orphan subtree — including fibers that were registered by
        // an INNER ReconcileChildren call and therefore are NOT in the rolling-back scope's `newFibers` set.
        // The caller disposes every inline fiber whose MountPoint sits inside the returned range so its
        // effect cleanup runs and the deferred layout-effect drain short-circuits via IsDisposed.
        // Every created orphan enters the set, with no attempt to exclude the ones that cannot hold a fiber.
        // Excluding by element type was wrong twice over — a subclass and the type itself both reach here via
        // V.Custom<T>, which declares children for any T — and the question is unanswerable from the element
        // in any case, since what decides it is whether the NODE declared children. The set is a containment
        // filter, so a surplus member costs a hash entry and changes nothing: a leaf holding no fiber
        // contributes no fiber to dispose. The exact-type dispatch in FiberElementCleaner.ReturnToPool asks a
        // different question — may this element enter the shared pool — and stays a type test.
        private static HashSet<HostInstance>? CollectOrphanContainers(GeneralCommitState commit, int preCount)
        {
            HashSet<HostInstance>? orphanContainers = null;
            for (var i = preCount; i < commit.NewElements.Count; i++)
            {
                var (element, isExisting) = commit.NewElements[i];
                if (isExisting || element.IsNone) continue;
                (orphanContainers ??= new HashSet<HostInstance>()).Add(element);
            }
            return orphanContainers;
        }

        private bool IsInsideOrphan(
            HostInstance mountPoint,
            HashSet<HostInstance> orphanContainers)
        {
            for (var ve = mountPoint; !ve.IsNone; ve = _ctx.ChildLists.ParentOf(ve))
            {
                if (orphanContainers.Contains(ve)) return true;
            }
            return false;
        }

        // One pass buckets the placements by parent, then each parent with two or more is walked once, so the
        // cost is the placements plus the child chains of those parents.
        private void CommitComponentOrder(List<(ComponentFiber Fiber, int FirstRow, int Rows)> placements)
        {
            // MUTANT_SURVIVES(equivalent): with fewer than two placements no parent gets two, so the loops below
            // reorder nothing.
            if (placements.Count < 2) return;
            var pool = _ctx.BufferPool;
            var byParent = pool.RentFiberBuckets();
            var placed = pool.RentFiberSet();
            var siblings = pool.RentFiberList();
            try
            {
                foreach (var (fiber, _, _) in placements)
                {
                    // A primary a Suspense keeps hidden keeps its rows, so its components take their order too.
                    if (fiber.Parent == null || !placed.Add(fiber)) continue;
                    if (!byParent.TryGetValue(fiber.Parent, out var ordered))
                    {
                        ordered = pool.RentFiberList();
                        byParent[fiber.Parent] = ordered;
                    }
                    ordered.Add(fiber);
                }
                foreach (var (parent, ordered) in byParent)
                {
                    // MUTANT_SURVIVES(equivalent): a single fiber replaces its own position, so CommitChildOrder
                    // would write back the chain it was handed.
                    if (ordered.Count < 2) continue;
                    siblings.Clear();
                    for (var sibling = parent.Child; sibling != null; sibling = sibling.Sibling)
                        siblings.Add(sibling);
                    // A child of parent is in placed exactly when it is in ordered, since each fiber has one parent.
                    var next = 0;
                    for (var i = 0; i < siblings.Count; i++)
                        if (placed.Contains(siblings[i])) siblings[i] = ordered[next++];
                    parent.CommitChildOrder(siblings);
                }
            }
            finally
            {
                foreach (var ordered in byParent.Values) pool.ReturnFiberList(ordered);
                pool.ReturnFiberBuckets(byParent);
                pool.ReturnFiberList(siblings);
                pool.ReturnFiberSet(placed);
            }
        }

        // An old leaf stays only where a new leaf patched it; one replaced goes with the rest.
        private static void MarkPatchedOldLeaves(GeneralCommitState commit)
        {
            var patched = commit.UsedOldIndices;
            patched.Clear();
            for (var j = 0; j < commit.NewElements.Count; j++)
            {
                if (commit.NewElements[j].isExisting) patched.Add(commit.Committed[j].OldIndex);
            }
        }

        // What the walk deletes — the old leaves it removes and the fibers its old side reached and its new side did
        // not — taken down in React's order ahead of the removals (DeletionCommit), which FinalizeGeneralCommit runs
        // over the leaves each deletion names. Where they wait for the apply, React runs the deletions of a fiber at the
        // fiber's own turn, ahead of its children's, so they are split by the turn each belongs to (AnchorOf), and each
        // group's teardown runs where its turn's op applies. Where they do not wait, or all belong to one turn, one
        // deletion takes them in tree order. A walk an abort stopped removes no leaf, and still takes down the orphans
        // KeepFibersTheStoppedWalkLeft let go. Null where nothing is deleted.
        private DeletionCommit? TakeDownTheDeletion(
            GeneralCommitState commit, List<ComponentFiber> oldFibers, HashSet<ComponentFiber> newFibers,
            ComponentFiber? containersOwner)
        {
            var oldLength = commit.OldNodes!.Length;
            if (!_ctx.IsAborted) MarkPatchedOldLeaves(commit);
            var any = false;
            var mixed = false;
            TurnAnchor? only = null;
            // MUTANT_SURVIVES(equivalent, boundary): past the last old leaf Occupant reads null, which is skipped.
            for (var i = 0; !_ctx.IsAborted && i < oldLength; i++)
            {
                // A leaf whose slot was empty when the walk read the old instances has none to remove.
                if (commit.OldOccupants.Occupant(i).IsNone || commit.UsedOldIndices.Contains(i)) continue;
                NoteTurn(AnchorOf(commit, commit.OldOwners[i], commit.OldTurns[i], newFibers, containersOwner), ref any, ref mixed, ref only);
            }
            foreach (var fiber in oldFibers)
            {
                if (newFibers.Contains(fiber)) continue;
                NoteTurn(AnchorOf(commit, fiber.Parent, fiber.EnclosingTurn, newFibers, containersOwner), ref any, ref mixed, ref only);
            }
            if (!any) return null;
            var whole = _ctx.HostCommit.BeginDeletion(commit.Parent, commit.SlotStart, commit.OldOccupants, mixed ? null : only);
            // MUTANT_SURVIVES(equivalent, boundary): past the last old leaf Occupant reads null, which is skipped.
            for (var i = 0; !_ctx.IsAborted && i < oldLength; i++)
            {
                var row = commit.OldOccupants.Occupant(i);
                if (!row.IsNone && !commit.UsedOldIndices.Contains(i)) whole.AddRemovedRow(i, row, commit.OldOwners[i]);
            }
            whole.Collect(oldFibers, newFibers);
            var deferred = ChildListWrites.IsRecording;
            if (!mixed || !deferred)
            {
                whole.Order(oldLength);
                whole.Settle(deferred);
                return whole;
            }
            whole.End();
            return SplitByTurn(commit, oldFibers, newFibers, containersOwner, oldLength);
        }

        private static void NoteTurn(TurnAnchor? anchor, ref bool any, ref bool mixed, ref TurnAnchor? only)
        {
            if (!any)
            {
                any = true;
                only = anchor;
            }
            else if (!ReferenceEquals(only, anchor))
            {
                mixed = true;
            }
        }

        // One deletion for each turn the walk's deletions belong to, chained through NextGroup in turn order, outer
        // turn before inner: the chain is the order FinalizeGeneralCommit records the groups' removals in, and
        // React commits a fiber's deletions ahead of its children's. Each takes its own rows and orphans, and
        // queues its teardown at its own turn.
        private DeletionCommit SplitByTurn(
            GeneralCommitState commit, List<ComponentFiber> oldFibers, HashSet<ComponentFiber> newFibers,
            ComponentFiber? containersOwner, int oldLength)
        {
            var byTurn = _ctx.BufferPool.RentGroupTable();
            DeletionCommit? head = null;
            DeletionCommit? tail = null;
            try
            {
                // MUTANT_SURVIVES(equivalent, boundary): past the last old leaf Occupant reads null, which is skipped.
                for (var i = 0; !_ctx.IsAborted && i < oldLength; i++)
                {
                    var row = commit.OldOccupants.Occupant(i);
                    if (row.IsNone || commit.UsedOldIndices.Contains(i)) continue;
                    var anchor = AnchorOf(commit, commit.OldOwners[i], commit.OldTurns[i], newFibers, containersOwner);
                    GroupAt(commit, byTurn, anchor, ref head, ref tail).AddRemovedRow(i, row, commit.OldOwners[i]);
                }
                foreach (var fiber in oldFibers)
                {
                    if (newFibers.Contains(fiber)) continue;
                    var anchor = AnchorOf(commit, fiber.Parent, fiber.EnclosingTurn, newFibers, containersOwner);
                    GroupAt(commit, byTurn, anchor, ref head, ref tail).OwnOldFibers.Add(fiber);
                }
            }
            finally
            {
                _ctx.BufferPool.ReturnGroupTable(byTurn);
            }
            head = ChainInTurnOrder(head!);
            for (var group = head; group != null; group = group.NextGroup)
            {
                group.BuildPlan(group.OwnOldFibers, newFibers, oldLength);
                group.Settle(true);
            }
            return head;
        }

        // The groups were chained in the order the walk first met each turn, which is the old leaves' order, not
        // the turns': a leaf of an inner turn can stand ahead of a leaf of the outer one. Relink them by where
        // each turn begins among the recorded ops, keeping the first-met order between turns that begin at the
        // same place.
        private static DeletionCommit ChainInTurnOrder(DeletionCommit head)
        {
            var groups = new List<DeletionCommit>();
            for (var group = head; group != null; group = group.NextGroup) groups.Add(group);
            for (var i = 1; i < groups.Count; i++)
            {
                var moving = groups[i];
                var at = i;
                while (at > 0 && groups[at - 1].TurnBeginIndex > moving.TurnBeginIndex)
                {
                    groups[at] = groups[at - 1];
                    at--;
                }
                groups[at] = moving;
            }
            for (var i = 0; i < groups.Count; i++) groups[i].NextGroup = i + 1 < groups.Count ? groups[i + 1] : null;
            return groups[0];
        }

        private DeletionCommit GroupAt(
            GeneralCommitState commit, Dictionary<TurnAnchor, DeletionCommit> byTurn, TurnAnchor? anchor,
            ref DeletionCommit? head, ref DeletionCommit? tail)
        {
            // A walk that defers records its writes, which gives every deletion of it an anchor.
            if (byTurn.TryGetValue(anchor!, out var group)) return group;
            group = _ctx.HostCommit.BeginDeletion(commit.Parent, commit.SlotStart, commit.OldOccupants, anchor);
            byTurn[anchor!] = group;
            if (tail == null) head = group;
            else tail.NextGroup = group;
            tail = group;
            return group;
        }

        // The turn a deletion under fiber, inside the construct at turn of its tree, runs at: the nearest fiber or construct
        // above it that the new side kept, which is the one whose begin this walk recorded, and the container's own where it
        // kept none. React makes a fiber of a Provider, a Suspense (and its Offscreen), and a Fragment, which the walk's
        // FiberStack does not, so a leaf names the construct it sat in by the position it was walked at
        // (GeneralCommitState.OldTurns), and a fiber by the position of its component node (ComponentFiber.EnclosingTurn).
        // A construct the new side dropped is climbed out of to the one it sat in (GeneralCommitState.OldTurnParents).
        // Both positions are inside the container being walked, whose positions restart at its root.
        private static TurnAnchor? AnchorOf(
            GeneralCommitState commit, ComponentFiber? fiber, long turn, HashSet<ComponentFiber> newFibers,
            ComponentFiber? containersOwner)
        {
            while (true)
            {
                if (turn != 0)
                {
                    var key = new TurnKey(fiber, turn);
                    if (commit.Anchors.TryGetValue(key, out var kept)) return kept;
                    turn = commit.OldTurnParents.TryGetValue(key, out var construct) ? construct.Enclosing : 0;
                    continue;
                }
                if (fiber == null || ReferenceEquals(fiber, containersOwner)) return commit.ContainerAnchor;
                if (newFibers.Contains(fiber))
                {
                    if (commit.Anchors.TryGetValue(new TurnKey(fiber, 0), out var own)) return own;
                }
                turn = fiber.EnclosingTurn;
                fiber = fiber.Parent;
            }
        }

        // Records where the turn of fiber, or of the construct of its tree at turn, begins among the pass's recorded writes.
        // container is the walk's own, whose children the turn is, null for a turn inside the walk.
        private static TurnAnchor? RecordTurn(
            GeneralCommitState commit, ComponentFiber? fiber, long turn, HostInstance container = default)
        {
            if (!commit.RecordsTurns) return null;
            var anchor = ChildListWrites.RecordTurnBegin(turn == 0 && container.IsNone ? fiber : null, container);
            if (anchor != null) commit.Anchors[new TurnKey(fiber, turn)] = anchor;
            return anchor;
        }

        // Removes old leaves not reused by the walk, then re-places the committed elements into
        // [slotStart, slotStart + NewElements.Count) (ChildElementPlacement). Mirrors the removal and reorder tail of
        // ReconcileKeyedSync with linearEnd == 0: all matching happened in CommitLeaf, and the leaves it
        // matched linearly are placed with the rest rather than ahead of them.
        private void FinalizeGeneralCommit(GeneralCommitState commit, DeletionCommit? deletions)
        {
            var parent = commit.Parent;
            var slotStart = commit.SlotStart;
            var oldNodes = commit.OldNodes!;
            var newElements = commit.NewElements;

            // Removal of the leaves each deletion took down, each deletion's in tree order
            // (DeletedSiblingDetachOrderTests).
            for (var deletion = deletions; deletion != null; deletion = deletion.NextGroup)
            {
                var removed = deletion.RemovedRows;
                var deferred = deletion.DefersTeardown;
                for (var i = 0; i < removed.Count; i++)
                {
                    var old = commit.OldOccupants.Occupant(removed[i].Index);
                    if (old.IsNone) continue;
                    if (deferred) deletion.AddCleanup(parent, old, _ctx.HostCommit.OwnerOfARemoval(removed[i].Owner));
                    else _ctx.HostCommit.Remove(parent, old, deletion.Plan, removed[i].Owner);
                }
            }
            // The teardowns are queued ahead of the removals, which they clean up before they apply, as a cleanup runs ahead
            // of its removal where the deletion is immediate.
            for (var deletion = deletions; deletion != null; deletion = deletion.NextGroup) deletion.Queue();
            // Over the post-removal positions, from slotStart for the reason above.
            var range = new ChildElementPlacement.PlacementRange
            {
                SlotStart = slotStart,
                ScanStart = slotStart,
                OldLen = oldNodes.Length,
                LogicalNewLen = newElements.Count,
                FirstOp = commit.FirstOp,
            };
            var reordered = _placement.Reorder(parent, newElements, in range, commit.Committed, commit.LastUnit);

            CommitComponentOrder(commit.Placements);
            if (reordered) _ctx.ComponentRegistry.CommitChildOrderToRows(parent, newElements, commit.Placements);
            foreach (var (fiber, firstRow, rows) in commit.Placements)
            {
                _ctx.HostCommit.PlaceRows(fiber, slotStart + firstRow, rows);
            }
        }

        #endregion

        #region Inline expansion

        // Rented from ReconcilerBufferPool once per outer walk and returned at that walk's exit, never
        // per recursion.
        //
        // Do NOT hold a single cached instance on this class: the walk re-enters itself through the commit
        // (CommitLeaf -> PatchNode -> ReconcileChildren -> ChildReconciler.Reconcile -> back here), so the
        // nested walk would overwrite the outer one's fields mid-descent.
        //
        // Do NOT fold this into GeneralCommitState either: the old-side structural walk runs with a null
        // Commit and still needs every other field here.
        //
        // Providers is read only on the old-side branch and OldProvidersForPairing only on the new-side
        // branch, and no recursion flips IsNewSide — so one copy of each per walk is exact. ReconcileGeneral
        // cannot break that by construction: it always walks the new side and has no old-side Providers
        // parameter to hand over. ExpandInlineForReconcile takes both tables from its caller, so that is the
        // entry carrying the runtime check.
        internal sealed class InlineWalk
        {
            // Flat structural output (old-side / fast-path expansion). Null on the general commit path,
            // where Commit is what receives each emitted leaf instead.
            public List<VNode>? Result;
            public bool IsNewSide;
            public HostInstance Parent;
            public int SlotStart;
            public List<ComponentFiber> OldFibers = null!;
            public HashSet<ComponentFiber> NewFibers = null!;
            // Filled by a Suspense expansion that suspended and read by every enclosing one in this walk,
            // which leaves those fibers' marks alone: NewFibers is one set for the whole walk, so an
            // enclosing delta contains a nested Suspense's primary subtree, and an enclosing Suspense
            // resolving is not the inner one resolving. Held on the walk rather than rented per expansion,
            // since the enclosing loop reads it after the inner one has returned its own buffers.
            public readonly HashSet<ComponentFiber> OffscreenPrimaries = new();
            // The elements a Suspense of this walk hid, which an enclosing one revealing in the same walk leaves
            // hidden. Held on the walk for the reason OffscreenPrimaries is.
            public readonly HashSet<HostInstance> HiddenPrimaryElements = new();
            // Those a hidden V.Activity keeps hidden, inside which the reveal of an enclosing Suspense still releases what
            // that Suspense hid.
            public readonly HashSet<HostInstance> ActivityRows = new();
            // The fiber the walk had reached as each leaf was emitted, index-aligned with Result. Filled
            // only where the caller hands a list in, which is the old side: the new side reads the live
            // FiberStack at the match instead.
            public List<ComponentFiber?>? OwnersOut;
            // The key each leaf was emitted under, index-aligned with Result, on the same terms as OwnersOut.
            public List<ChildKey>? KeysOut;
            // The turn each leaf was emitted at (GeneralCommitState.OldTurns), on the same terms as OwnersOut.
            public List<long>? TurnsOut;
            // The constructs and components of the old side, and the position the walk is at, which it reads for them
            // (GeneralCommitState.OldTurnParents).
            public Dictionary<TurnKey, OldConstruct>? ParentsOut;
            public long CurrentTurn;
            public ProviderPairTable? Providers;
            public ProviderPairTable? OldProvidersForPairing;
            public GeneralCommitState? Commit;
            // The fiber whose previous tree is being walked because it rendered nothing in this pass: a leaf it
            // emits is the node it committed, which CommitLeaf does not patch onto its own element unless pending
            // work may sit in it. Null while the walk is inside a fiber that rendered.
            public ComponentFiber? ReusedOwner;
            // Whether a fiber below ReusedOwner had work pending where the walk entered it.
            public bool ReusedOwnerPendingBelow;
            // Above zero inside a Suspense or an AnimatePresence, which keep a record of their own committed
            // leaves; a leaf there is patched as it was before ReusedOwner existed.
            public int ReuseSuspended;
            // Expansion-order position of the next new-side Provider, the fallback pairing for a Provider
            // whose structural position has no counterpart on the old side. Monotonic for the whole walk:
            // nothing rewinds it, including a Suspense rollback that discards a primary subtree it has
            // already advanced through — while the old side counts only the branches the boundary's record says
            // are in the container.
            public int NewProviderOrdinal;

            // A component's own output continues in this walk and restarts SlotPath, so the parent is part
            // of the count: a nested component that repeats its parent's key is not a sibling of it.
            private readonly Dictionary<(ComponentFiber? parent, long slotPath, string key, object identity), int>
                _componentKeyClaims = new();

            internal int ClaimComponentOccurrence(
                ComponentFiber? parent, long slotPath, string key, object identity)
            {
                var id = (parent, slotPath, key, identity);
                _componentKeyClaims.TryGetValue(id, out var seen);
                _componentKeyClaims[id] = seen + 1;
                return seen;
            }

            // The failed output and the fallback are walked under one component position. Claims the failed
            // output took must not make a fallback child a repeat of a child the failed output already counted.
            internal Dictionary<(ComponentFiber? parent, long slotPath, string key, object identity), int>?
                CopyComponentKeyClaims()
                => _componentKeyClaims.Count == 0 ? null : new(_componentKeyClaims);

            internal void RestoreComponentKeyClaims(
                Dictionary<(ComponentFiber? parent, long slotPath, string key, object identity), int>? snapshot)
            {
                _componentKeyClaims.Clear();
                if (snapshot == null) return;
                foreach (var entry in snapshot) _componentKeyClaims[entry.Key] = entry.Value;
            }

            // Every field a walk may set is scrubbed here: a stale reference surviving into the next
            // rent would silently splice one walk's destination or fiber accumulators into another's.
            public void Clear()
            {
                Result = null;
                IsNewSide = false;
                Parent = default;
                SlotStart = 0;
                OldFibers = null!;
                NewFibers = null!;
                OwnersOut = null;
                KeysOut = null;
                // MUTANT_SURVIVES(equivalent, line removed): ExpandInlineForReconcile assigns it on every rent, and the walk ReconcileGeneral rents reads it only behind OwnersOut, which is reset.
                TurnsOut = null;
                // MUTANT_SURVIVES(equivalent, line removed): ExpandInlineForReconcile assigns it on every rent, and only an old-side walk reads it.
                ParentsOut = null;
                // MUTANT_SURVIVES(equivalent, line removed): EnterTurn's finally puts the enclosing turn back on every exit, so a returned walk is at zero.
                CurrentTurn = 0;
                Providers = null;
                OldProvidersForPairing = null;
                Commit = null;
                ReusedOwner = null;
                // MUTANT_SURVIVES(equivalent, line removed): read only beside ReusedOwner, which every write of it sets.
                ReusedOwnerPendingBelow = false;
                ReuseSuspended = 0;
                NewProviderOrdinal = 0;
                OffscreenPrimaries.Clear();
                HiddenPrimaryElements.Clear();
                ActivityRows.Clear();
                _componentKeyClaims.Clear();
            }
        }

        // The old side's Providers, recorded two ways so the new side can prefer the precise pairing without
        // losing the one it replaces.
        //
        // ByPosition is the primary: a Provider is compared against whatever held its structural position last
        // render, which is unaffected by Providers appearing or disappearing elsewhere in the walk.
        //
        // InWalkOrder is the fallback, and is exactly the pairing that predates ByPosition. A structural
        // position is not stable across everything: an unkeyed Provider's own contribution is its sibling
        // index, so `cond ? new[]{ p } : new[]{ banner, p }` moves it even though the Provider sequence itself
        // never changed. Falling back to walk order there keeps that case pairing as it always did, and makes
        // the whole scheme monotone — a position hit can only be more accurate than the ordinal it replaces,
        // and a position miss is never worse than the behavior it replaced. An explicit key on the Provider
        // pins its OWN contribution through such a shift, but not the levels above it: an unkeyed Fragment or
        // Component that moves takes the key's subtree with it.
        internal sealed class ProviderPairTable
        {
            private readonly Dictionary<ProviderPairKey, ContextProviderNode> _byPosition = new();
            private readonly List<ContextProviderNode> _inWalkOrder = new();

            public void Record(ProviderPairKey key, ContextProviderNode provider)
            {
                // Two Providers DO share a position when siblings share one explicit key: a key replaces the
                // node index, so the pair is genuinely indistinguishable here (and, far more remotely, on a
                // path hash collision). Keeping the first is what walk order would have done; the second then
                // pairs by walk order instead, and its consumers are re-notified every reconcile while the two
                // values differ. Unlike the duplicate-key guards in the leaf and ComponentNode branches, this
                // one does not warn: the duplicate is only visible from the OLD side here, whereas those warn
                // where the repeated sibling is emitted.
                _byPosition.TryAdd(key, provider);
                _inWalkOrder.Add(provider);
            }

            public ContextProviderNode? Match(ProviderPairKey key, int walkOrdinal)
            {
                if (_byPosition.TryGetValue(key, out var atPosition)) return atPosition;
                return walkOrdinal < _inWalkOrder.Count ? _inWalkOrder[walkOrdinal] : null;
            }

            public int Count => _inWalkOrder.Count;

            public void Clear()
            {
                _byPosition.Clear();
                _inWalkOrder.Clear();
            }
        }

        // A node type that forces the live-context inline-expansion slow path: a ComponentNode renders, a
        // Provider/Fragment is transparent, a Suspense/Memo/AnimatePresence expands inline (wrapper-less),
        // and a null is filtered. Both the fast/slow routing in NeedsExpansion and the early-out inside
        // ExpandInlineForReconcile gate on this single predicate, so the two cannot drift out of lockstep.
        private static bool RequiresInlineExpansion(VNode? n)
            => n is FragmentNode or ContextProviderNode or ComponentNode or SuspenseNode or MemoNode or AnimatePresenceNode or null;

        // Whether nodes contains a node type that requires the inline-expansion walk. When false the
        // container is a flat list of host leaves and takes the fast path (the time-sliced Indexed/Keyed diff).
        internal static bool NeedsExpansion(VNode?[] nodes)
        {
            if (nodes == null) return false;
            foreach (var n in nodes)
            {
                if (RequiresInlineExpansion(n))
                {
                    return true;
                }
            }
            return false;
        }

        // Expansion variant invoked by Reconcile that inlines wrapper-less node types
        // (ContextProviderNode, FragmentNode) into the flat VNode array consumed by the
        // Indexed/Keyed reconciler. Old-side (isNewSide=false) is structural:
        // it walks the input tree without pushing context onto the live stack, recording each Provider under
        // its ProviderPairKey. New-side (isNewSide=true) pushes each Provider's value onto the stack, then —
        // while the value is still pushed — pairs against the old Provider that held the same position via
        // oldProvidersForPairing and dispatches NotifyContextChanged when the
        // value changed; finally pops. The push → notify → recurse → pop order guarantees the
        // propagated snapshot includes the new value.
        internal VNode?[] ExpandInlineForReconcile(
            VNode?[] nodes,
            bool isNewSide,
            HostInstance parent,
            int slotStart,
            List<ComponentFiber> oldFibers,
            HashSet<ComponentFiber> newFibers,
            ProviderPairTable? providers = null,
            ProviderPairTable? oldProvidersForPairing = null,
            List<ComponentFiber?>? owners = null,
            List<ChildKey>? keys = null,
            List<long>? turns = null,
            Dictionary<TurnKey, OldConstruct>? turnParents = null)
        {
            AssertProviderTableMatchesSide(isNewSide, providers, oldProvidersForPairing);

            if (nodes == null || nodes.Length == 0) return Array.Empty<VNode>();

            // Fast path: no inline expansion required. ComponentNode is always expanded inline
            // (function components emit no DOM element), so its presence forces
            // the slow path even when no Fragment / Provider exists. SuspenseNode is expanded inline
            // too (wrapper-less: its children/fallback are spliced into the parent's slot range), so a
            // top-level Suspense — e.g. a boundary fiber whose body is just <Suspense> being re-rendered
            // through its own Reconcile — must take the slow path; otherwise the Suspense is treated as
            // an opaque leaf and never swaps fallback↔children.
            var needsExpand = false;
            foreach (var n in nodes)
            {
                if (RequiresInlineExpansion(n))
                {
                    needsExpand = true;
                    break;
                }
            }
            if (!needsExpand)
            {
                // Nothing on this branch descends into a fiber, so every leaf belongs to the fiber the
                // walk entered under.
                if (owners != null)
                {
                    // MUTANT_SURVIVES(equivalent): nothing indexes this list past the array returned here.
                    // OldKeyMap is built over that array alone, so an entry beyond its last slot is never
                    // reached.
                    for (var i = 0; i < nodes.Length; i++)
                    {
                        owners.Add(_ctx.FiberStack.Current);
                        turns?.Add(0);
                    }
                }
                // keys stays empty: no wrapper scoped these leaves, so each one's key is its own, which a caller
                // derives from the array returned where it needs one.
                return nodes;
            }

            var buffer = _ctx.BufferPool.RentNodeList();
            var prevFlag = _ctx.ContextValueChanged;
            var walk = _ctx.BufferPool.RentInlineWalk();
            walk.Result = buffer;
            walk.IsNewSide = isNewSide;
            walk.Parent = parent;
            walk.SlotStart = slotStart;
            walk.OldFibers = oldFibers;
            walk.NewFibers = newFibers;
            walk.OwnersOut = owners;
            walk.KeysOut = keys;
            walk.TurnsOut = turns;
            walk.ParentsOut = turnParents;
            walk.Providers = providers;
            walk.OldProvidersForPairing = oldProvidersForPairing;
            try
            {
                ExpandInlineRecursive(walk, nodes, FiberKeying.WalkRoot);
                return buffer.Count == 0 ? Array.Empty<VNode>() : buffer.ToArray();
            }
            finally
            {
                if (isNewSide) _ctx.ContextValueChanged = prevFlag;
                _ctx.BufferPool.ReturnNodeList(buffer);
                _ctx.BufferPool.ReturnInlineWalk(walk);
            }
        }

        // The walk keeps one Providers / OldProvidersForPairing pair for its whole descent, which is exact
        // only because each table is consumed on exactly one side (Providers collects old-side Providers;
        // OldProvidersForPairing is read when a new-side Provider pushes) and no recursion flips the side.
        // A caller that hands in the off-side table is expressing an intent this walk silently drops, so
        // fail loudly here rather than at the far end of a diff that quietly used the wrong Providers.
        // Checked ahead of the empty-input and flat-leaf early-outs: the caller's intent is just as wrong
        // when the container happens to hold nothing that needs expanding.
        private static void AssertProviderTableMatchesSide(
            bool isNewSide,
            ProviderPairTable? providers,
            ProviderPairTable? oldProvidersForPairing)
        {
            UnityEngine.Debug.Assert(
                isNewSide ? providers == null : oldProvidersForPairing == null,
                "[Velvet] GeneralPathReconciler.ExpandInlineForReconcile: the new side only reads "
                + "oldProvidersForPairing and the old side only fills providers; the table for the other "
                + "side is never consumed.");
        }

        // Walks the nodes of one array, which are a turn of their own where position says they sit in a construct: the new
        // side records where it begins (a Memo's inner, which React makes no fiber of, is the exception), and the old side
        // records the position it sat in.
        private void ExpandInlineRecursive(
            InlineWalk walk,
            VNode?[] nodes,
            WalkPosition position,
            bool isConstruct = true,
            bool mounts = true)
        {
            var enclosing = EnterTurn(walk, TurnAt(position), isConstruct, mounts, out var unit);
            try
            {
                ExpandInlineNodes(walk, nodes, position);
            }
            finally
            {
                walk.CurrentTurn = enclosing;
                CloseUnit(walk, unit);
            }
        }

        // Makes turn the one the walk is in, returning the one it was in, which the caller puts back.
        // unit is what the construct is placed as, which the caller closes. mounts is false for one whose children React
        // places each by itself though the construct was not there.
        private long EnterTurn(InlineWalk walk, long turn, bool isConstruct, bool mounts, out PlacementUnit? unit)
        {
            unit = null;
            var enclosing = walk.CurrentTurn;
            walk.CurrentTurn = turn;
            if (turn == 0) return enclosing;
            if (!walk.IsNewSide)
            {
                RecordOld(walk, new TurnKey(_ctx.FiberStack.Current, turn), enclosing);
            }
            else if (isConstruct && walk.Commit != null)
            {
                var owner = _ctx.FiberStack.Current;
                var wasThere = walk.Commit.OldTurnParents.TryGetValue(new TurnKey(owner, turn), out var old);
                unit = OpenUnit(walk, owner, isConstruct: true, isNew: mounts && !wasThere, wasThere ? old : null);
                RecordTurn(walk.Commit, owner, turn);
            }
            return enclosing;
        }

        private static void RecordOld(InlineWalk walk, TurnKey key, long enclosing)
        {
            if (walk.ParentsOut is { } olds) olds[key] = new OldConstruct(enclosing, walk.Result!.Count, olds.Count);
        }

        private void ExpandInlineNodes(
            InlineWalk walk,
            VNode?[] nodes,
            WalkPosition position)
        {
            var isNewSide = walk.IsNewSide;

            for (var nodeIndex = 0; nodeIndex < nodes.Length; nodeIndex++)
            {
                var node = nodes[nodeIndex];
                switch (node)
                {
                    case null:
                        continue;
                    case FragmentNode fragment:
                        if (fragment.Children != null)
                        {
                            var childPosition = FiberKeying.FragmentChild(
                                position, fragment.Key, nodeIndex);
                            // React makes no fiber of an unkeyed Fragment that is an only child.
                            ExpandInlineRecursive(walk, fragment.Children, childPosition,
                                mounts: nodes.Length > 1 || fragment.Key != null);
                        }
                        break;
                    case ContextProviderNode provider when !isNewSide:
                    {
                        // Recorded BEFORE the descent, so the walk order the new side counts in places an
                        // enclosing Provider ahead of the ones it wraps.
                        walk.Providers?.Record(
                            FiberKeying.ProviderPosition(
                                _ctx.FiberStack.Current, position, provider.Key, nodeIndex),
                            provider);
                        if (provider.Children != null)
                        {
                            var childPosition = FiberKeying.ProviderChild(
                                position, provider.Key, nodeIndex);
                            ExpandInlineRecursive(walk, provider.Children, childPosition);
                        }
                        break;
                    }
                    case ContextProviderNode provider:
                        ExpandNewSideProvider(walk, provider, position, nodeIndex);
                        break;
                    case ComponentNode component:
                        ExpandComponentInline(walk, component, position, nodeIndex);
                        break;
                    case MemoNode memo:
                        // Memo emits no DOM: resolve its inner via the dep cache and
                        // expand it inline so a Suspense / Component / Provider inner is handled
                        // wrapper-less in the parent's slot range. The inner renders in live context
                        // (the enclosing Provider is still pushed on the new side), so no pre-captured
                        // snapshot is needed.
                        ExpandMemoInline(walk, memo, position, nodeIndex);
                        break;
                    case SuspenseNode suspense:
                        walk.ReuseSuspended++;
                        var enclosingTurn = EnterTurn(walk, FiberKeying.SuspenseAt(position, suspense.Key, nodeIndex), isConstruct: true, mounts: true, out var suspenseUnit);
                        try
                        {
                            ExpandSuspenseInline(walk, suspense, position, nodeIndex);
                        }
                        finally
                        {
                            walk.ReuseSuspended--;
                            walk.CurrentTurn = enclosingTurn;
                            CloseUnit(walk, suspenseUnit);
                        }
                        break;
                    case AnimatePresenceNode presence:
                        // DOM-less: AnimatePresence emits no wrapper. Its keyed children expand directly
                        // into the parent's slot range (so the parent's flex / wrap / gap reach them), with
                        // enter / exit / stagger played on each keyed child's anchor element. Old/new sides
                        // are reproduced from the per-boundary presence state, mirroring ExpandSuspenseInline.
                        walk.ReuseSuspended++;
                        try
                        {
                            ExpandAnimatePresenceInline(walk, presence, position, nodeIndex);
                        }
                        finally
                        {
                            walk.ReuseSuspended--;
                        }
                        break;
                    case BaseElementNode:
                        // Regular element: CreateElement / PatchNode reconciles its children via the
                        // host's ReconcileChildren during this walk's commit, so descendant Components
                        // render in-scope of their ancestor Providers without a pre-captured snapshot.
                        Emit(walk, node, position, nodeIndex);
                        break;
                    default:
                        Emit(walk, node, position, nodeIndex);
                        break;
                }
            }
        }

        // New side: push value first so the notification snapshot includes it.
        private void ExpandNewSideProvider(
            InlineWalk walk,
            ContextProviderNode provider,
            WalkPosition position,
            int nodeIndex)
        {
            provider.PushContext(_ctx.ComponentContextStack);
            try
            {
                var pairKey = FiberKeying.ProviderPosition(
                    _ctx.FiberStack.Current, position, provider.Key, nodeIndex);
                // Neither a structural position nor a walk-order counterpart means this Provider
                // is mounting here: its consumers mount with it and read the live cursor, so
                // there is nothing to notify.
                var oldProvider = walk.OldProvidersForPairing?.Match(
                    pairKey, walk.NewProviderOrdinal);
                walk.NewProviderOrdinal++;
                if (oldProvider != null && provider.HasValueChanged(oldProvider))
                {
                    NotifyContextValueChange(provider);
                }
                if (provider.Children != null)
                {
                    var childPosition = FiberKeying.ProviderChild(
                        position, provider.Key, nodeIndex);
                    ExpandInlineRecursive(walk, provider.Children, childPosition);
                }
            }
            finally
            {
                provider.PopContext(_ctx.ComponentContextStack);
            }
        }

        private void ExpandComponentInline(
            InlineWalk walk,
            ComponentNode component,
            WalkPosition position,
            int nodeIndex)
        {
            var identity = component.ResolvedIdentity;
            var occurrence = component.Key is { } explicitKey
                ? walk.ClaimComponentOccurrence(_ctx.FiberStack.Current, position.SlotPath, explicitKey, identity)
                : 0;
            var slotKey = FiberKeying.ResolveInlineComponentPosition(
                occurrence, position, component.Key, nodeIndex,
                _ctx.ComponentRegistry.InlinePositionKeyBoxes,
                _ctx.ComponentRegistry.InlineExplicitPositionKeyBoxes);
            // Read the Portal scope member of this component's registry key before ExpandFiberPreviousTree
            // pushes the component fiber. ReconcilerContext.PortalChildKeyScope owns that boundary.
            var portalScope = _ctx.PortalChildKeyScopeHere;
            var commit = walk.Commit;
            // Error-boundary behavior: once a sibling earlier in this
            // expansion has aborted via TryCatch.SetAborted, subsequent inline
            // ComponentNode mounts must not run their Body — otherwise their fiber
            // becomes registered with the new key but state never bound to the user
            // tree, blocking proper re-mount on the next normal render.
            if (_ctx.IsAborted)
            {
                var skipped = commit == null ? null : _ctx.ComponentRegistry.TryGetFiberForInlineKey(
                    _ctx.FiberStack.Current, slotKey, identity, portalScope, walk.Parent);
                if (skipped != null) (commit!.SkippedByAbort ??= new HashSet<ComponentFiber>()).Add(skipped);
                return;
            }
            var result = walk.Result;
            if (walk.IsNewSide)
            {
                // Direct, live-context descent: the component renders
                // in-scope of its ancestor Providers, still pushed on the live
                // ComponentContextStack during this walk. UseContext reads that live cursor,
                // so no per-fiber snapshot is captured here. An isolated re-render later
                // reconstructs the enclosing Providers via FiberContextSpine.
                var parentFiber = _ctx.FiberStack.Current;
                // The fiber's output occupies parent.children from this slot; the
                // emitted-leaf count so far maps 1:1 to parent's slot range. The general
                // (commit) path commits leaves into NewElements; the structural (collect)
                // path accumulates them in result.
                var emittedCount = commit != null ? commit.NewElements.Count : result!.Count;
                var currentSlotStart = walk.SlotStart + emittedCount;
                if (occurrence > 0)
                {
                    FiberLogger.LogWarning("GeneralPathReconciler",
                        $"Duplicate component key detected among siblings: '{component.Key}'. " +
                        "Both siblings render; give each sibling a unique key.");
                }
                ComponentFiber fiber;
                var reusedAsIs = false;
                var treesFrom = _ctx.Remounts.Here.Trees;
                try
                {
                    (fiber, reusedAsIs) = _ctx.ComponentRegistry.GetOrCreateInline(
                        component, parentFiber, slotKey, walk.Parent, currentSlotStart, portalScope);
                }
                catch (BoundaryCaughtSignal)
                {
                    // An existing component whose render threw into a boundary this walk is expanding is part of
                    // the failed output, which the boundary disposes with the fibers it added (ExpandBoundaryInline);
                    // one the old side never reached would otherwise stay registered and render, and throw, again.
                    var failed = _ctx.ComponentRegistry.TryGetFiberForInlineKey(
                        parentFiber, slotKey, identity, portalScope, walk.Parent);
                    if (failed != null) walk.NewFibers.Add(failed);
                    throw;
                }
                catch (FiberSuspendSignal)
                {
                    // The component whose render suspended stays in the new tree, which a Suspense above keeps
                    // offscreen with its state, as React keeps it: left out of the walk's fibers, the pass's orphan
                    // sweep would dispose it, and with it the read that is to reveal it.
                    var suspended = _ctx.ComponentRegistry.TryGetFiberForInlineKey(
                        parentFiber, slotKey, identity, portalScope, walk.Parent);
                    if (suspended != null) walk.NewFibers.Add(suspended);
                    // A Suspense keeping its committed primary needs every leaf of it committed to hide them, so the
                    // walk goes on, and this component's rows are the output it last committed.
                    if (suspended == null || !_ctx.GoesOnPastASuspend()) throw;
                    fiber = suspended;
                }
                walk.NewFibers.Add(fiber);
                fiber.EnclosingTurn = TurnAt(position);
                fiber.SuspenseFallbackOf = _ctx.SuspenseFallbackOwner;
                var preCount = emittedCount;
                if (component.Props is Activity.Props) ExpandActivity(walk, new ReachedActivity
                {
                    Fiber = fiber, ReusedAsIs = reusedAsIs, Component = component, Position = position, NodeIndex = nodeIndex,
                });
                else if (fiber.IsErrorBoundary) ExpandBoundaryInline(walk, fiber, component, position, nodeIndex, treesFrom);
                else ExpandRenderedOrReusedFiber(walk, fiber, reusedAsIs, component, position, nodeIndex);
                if (commit != null) commit.Placements.Add((fiber, preCount, commit.NewElements.Count - preCount));
            }
            else
            {
                // Old-side (structural) walk: look up the previously rendered fiber by the
                // same registry key the new side registered under. FiberStack.Push mirrors the new
                // side so nested old-side components resolve against the same parent fiber they were
                // registered with; without the symmetric push the lookup parent would
                // diverge and the diff would treat reused fibers as orphans.
                var fiber = _ctx.ComponentRegistry.TryGetFiberForInlineKey(_ctx.FiberStack.Current, slotKey, identity, portalScope, walk.Parent);
                if (fiber != null)
                {
                    RecordOld(walk, new TurnKey(fiber, 0), walk.CurrentTurn);
                    if (component.Props is Activity.Props) ExpandCommittedActivity(walk, fiber, component, position, nodeIndex);
                    // MUTANT_SURVIVES(equivalent, literal): the old-side walk carries no Commit, so the bracket is not recorded either way.
                    else ExpandFiberPreviousTree(walk, fiber, component, position, nodeIndex, brackets: false);
                    // Post-order add: a directly-nested component must precede its
                    // parent in oldFibers so the orphan sweep's forward walk tears the
                    // subtree down bottom-up — a descendant's effect cleanups complete
                    // before an ancestor's, matching the commit-phase deletion order.
                    walk.OldFibers.Add(fiber);
                }
            }
        }

        private void ExpandRenderedOrReusedFiber(
            InlineWalk walk,
            ComponentFiber fiber,
            bool reusedAsIs,
            ComponentNode component,
            WalkPosition position,
            int nodeIndex)
        {
            var enclosingReusedOwner = walk.ReusedOwner;
            var enclosingPendingBelow = walk.ReusedOwnerPendingBelow;
            // A walk for a retry looks for the Suspense, which holds no fiber with work pending where it never committed its
            // children.
            var walkedAsIs = !reusedAsIs && fiber.WalkedCommittedOutput;
            fiber.WalkedCommittedOutput = false;
            walk.ReusedOwner = RendersNothingHere(walk, reusedAsIs || walkedAsIs) ? fiber : null;
            walk.ReusedOwnerPendingBelow = walk.ReusedOwner != null && (walkedAsIs || FiberPendingWork.Below(fiber));
            try
            {
                ExpandFiberPreviousTree(walk, fiber, component, position, nodeIndex, brackets: !reusedAsIs);
            }
            finally
            {
                walk.ReusedOwner = enclosingReusedOwner;
                walk.ReusedOwnerPendingBelow = enclosingPendingBelow;
            }
        }

        private static bool RendersNothingHere(InlineWalk walk, bool reusedAsIs)
            => reusedAsIs && walk.ReuseSuspended == 0;

        // A render error below the boundary is caught here, as ExpandSuspenseInline catches a suspend, so the
        // walk goes on to the boundary's siblings. What the failed output committed is taken back, and the
        // fibers it added leave the walk: an old one is left to the orphan cleanups and the sweep, and a new
        // one, which neither reaches, is disposed here. The fallback is then expanded in the same rows, and the
        // catch is reported once it has rendered.
        //
        // An output that is the boundary's fallback already mounts afresh too, where the rows the boundary shows are
        // not that fallback's (ComponentFiber.RemountsFallback).
        private void ExpandBoundaryInline(
            InlineWalk walk,
            ComponentFiber boundary,
            ComponentNode component,
            WalkPosition position,
            int nodeIndex,
            int treesFrom)
        {
            var commit = walk.Commit!;
            var preCount = commit.NewElements.Count;
            var completionsBefore = _ctx.PendingCompletions.Count;
            var fibersBefore = _ctx.BufferPool.RentFiberSet();
            fibersBefore.UnionWith(walk.NewFibers);
            var claimsBefore = walk.CopyComponentKeyClaims();
            var shownRecords = _ctx.RecordsOf(boundary);
            BoundaryCaughtSignal? caught = null;
            BoundaryRemounts.Remount? remount = null;
            try
            {
                if (boundary.RemountsFallback) remount = OpenRemount(walk, boundary, shownRecords, treesFrom);
                boundary.CatchesInTheWalk = true;
                try
                {
                    ExpandFiberPreviousTree(walk, boundary, component, position, nodeIndex, brackets: true);
                }
                catch (BoundaryCaughtSignal signal) when (ReferenceEquals(signal.Boundary, boundary))
                {
                    caught = signal;
                }
                finally
                {
                    boundary.CatchesInTheWalk = false;
                }
                if (caught == null)
                {
                    if (boundary.CaughtError == null) _ctx.ComponentRegistry.DisposeHeldFallback(boundary);
                    FiberErrorBoundary.ReportCarriedCatch(boundary);
                    return;
                }

                var takedownFrom = FiberErrorBoundary.CapturesSoFar(_ctx);
                RollbackCommitTo(commit, preCount, fibersBefore, walk.NewFibers);
                _ctx.PendingCompletions.RemoveRange(
                    completionsBefore, _ctx.PendingCompletions.Count - completionsBefore);
                DisposingFailedOutputOf(boundary, () => DropFibersTheFailedOutputAdded(walk, fibersBefore));
                // A boundary above that caught an error out of the disposal has replaced this one with its fallback.
                if (IsReplaced(boundary)) return;
                walk.RestoreComponentKeyClaims(claimsBefore);
                if (remount == null) remount = OpenRemount(walk, boundary, shownRecords, treesFrom);
                else
                {
                    // Every record keyed on the boundary since Open is the failed fallback's, which committed nothing.
                    _ctx.RestoreRecordsOf(boundary, default);
                    _ctx.Remounts.TakeFallbackDown(remount, keepsReads: false);
                }
                boundary.IsShowingFallback = true;
                boundary.FallbackContentFailed = false;
                try
                {
                    ExpandBracketedFiberTree(walk, boundary, caught.FallbackTree, component, position, nodeIndex);
                }
                catch (BoundaryCaughtSignal above)
                {
                    FiberErrorBoundary.HandTheSwapsCapturesTo(above, _ctx, boundary, takedownFrom);
                    throw;
                }
                catch (FiberSuspendSignal) when (_ctx.SuspensePrimaryDepth == 0)
                {
                    FiberErrorBoundary.HoldTheCatch(boundary, caught);
                    throw;
                }
                finally
                {
                    boundary.IsShowingFallback = false;
                }
                // An ancestor boundary that caught the fallback's own error on the aborting path has replaced this
                // one, and the original error goes no further, as PropagateException stops at such a boundary.
                if (IsReplaced(boundary)) return;
                // Published only once the fallback has expanded: a catch on the aborting path during that
                // expansion reconciles this boundary's rows from the tree they still hold, the one it showed.
                boundary.PreviousTree = caught.FallbackTree;
                DetachedHost.CommitCapturesOf(boundary, caught.FallbackTree);
                if (boundary.FallbackContentFailed)
                {
                    // The fallback's own error went to the boundaries above and none caught it in this walk;
                    // the original error goes after it.
                    FiberErrorBoundary.PassOnTheCaughtError(boundary, caught);
                    return;
                }
                FiberErrorBoundary.RecordCatch(_ctx, boundary, caught.Error, caught.Info);
            }
            catch (Exception exception) when (!ReferenceEquals(exception, caught))
            {
                var above = exception as BoundaryCaughtSignal;
                // Here rather than where the walk ends, since a Suspense or a boundary of this same walk can take the
                // exception and go on.
                if (remount != null) _ctx.Remounts.GiveUp(remount, keepsReads: above == null);
                // A catch above replaces this boundary too, so what the swaps below it took down goes on with that catch.
                if (caught != null) above?.Carry(caught);
                throw;
            }
            finally
            {
                if (caught != null) FiberErrorBoundary.CaptureWhatItCarries(caught);
                // MUTANT_SURVIVES(equivalent): a set not handed back is never read again, and the next rent
                // makes a new one.
                _ctx.BufferPool.ReturnFiberSet(fibersBefore);
            }
        }

        private static bool IsReplaced(ComponentFiber boundary) => boundary.IsDisposed || boundary.IsBeingDeleted;

        private BoundaryRemounts.Remount OpenRemount(
            InlineWalk walk, ComponentFiber boundary, ReconcilerContext.BoundaryRecords shownRecords, int treesFrom)
        {
            var commit = walk.Commit!;
            ForgetOldRowsOf(commit, boundary);
            return _ctx.Remounts.Open(boundary, walk, commit.RecordsBefore ??= new(), shownRecords, treesFrom);
        }

        // An error out of the disposal of what a boundary's failed output mounted is the boundary's own, captured as one
        // out of its fallback swap is (FiberErrorBoundary.TryCatch), which queues it rather than raising
        // an abort that would release the elements around it.
        private static void DisposingFailedOutputOf(ComponentFiber boundary, Action dispose)
        {
            boundary.IsShowingFallback = true;
            try
            {
                dispose();
            }
            finally
            {
                boundary.IsShowingFallback = false;
            }
        }

        // React unmounts a boundary's children before it renders the fallback, so no old row of the boundary is
        // matched by a fallback row: each is marked taken, which both arms of MatchOldLeaf decline, so it goes in
        // the removal pass, and one the failed output patched in place leaves with what that patch wrote.
        private static void ForgetOldRowsOf(GeneralCommitState commit, ComponentFiber boundary)
        {
            for (var i = 0; i < commit.OldOwners.Count; i++)
            {
                for (var owner = commit.OldOwners[i]; owner != null; owner = owner.Parent)
                {
                    if (!ReferenceEquals(owner, boundary)) continue;
                    commit.UsedOldIndices.Add(i);
                    break;
                }
            }
        }

        private void DisposeFibersMountedBy(List<ComponentFiber> oldFibers, HashSet<ComponentFiber> newFibers)
        {
            var old = new HashSet<ComponentFiber>(oldFibers);
            List<ComponentFiber>? mounted = null;
            foreach (var fiber in newFibers)
            {
                if (!old.Contains(fiber)) (mounted ??= new List<ComponentFiber>()).Add(fiber);
            }
            if (mounted == null) return;
            ComponentFiber.BeginDeletion(mounted);
            foreach (var fiber in mounted) _ctx.ComponentRegistry.DisposeAndRemove(fiber);
        }

        private void DropFibersTheFailedOutputAdded(InlineWalk walk, HashSet<ComponentFiber> fibersBefore)
        {
            List<ComponentFiber>? added = null;
            foreach (var fiber in walk.NewFibers)
            {
                if (!fibersBefore.Contains(fiber)) (added ??= new List<ComponentFiber>()).Add(fiber);
            }
            if (added == null) return;
            var old = new HashSet<ComponentFiber>(walk.OldFibers);
            ComponentFiber.BeginDeletion(added.FindAll(fiber => !old.Contains(fiber)));
            foreach (var fiber in added)
            {
                walk.NewFibers.Remove(fiber);
                if (!old.Contains(fiber)) _ctx.ComponentRegistry.DisposeAndRemove(fiber);
            }
        }

        // FiberKeying.ComponentChild restarts SlotPath here, so the descendants' slotKeys are scoped to
        // THIS fiber's body output. Otherwise the same descendant would compute different slotKeys when the
        // enclosing fiber re-renders independently (setState) vs when its outer parent re-renders. A
        // registry lookup mismatch would dispose the descendant fiber and reset its state.
        //
        // FiberStack.Push around the recursion is required so that nested inline ComponentNodes encountered
        // while walking fiber.PreviousTree are appended as children of THIS fiber, not the outer caller's
        // current fiber. Without it, a Parent → Child component chain would link Child.Parent to the outer
        // root fiber (the caller's Current), bypassing the Parent fiber entirely and breaking ErrorBoundary
        // search / context propagation walks. The same invariant applies here: a fiber stays the current
        // work-in-progress while its children are created from its body output.
        //
        // Both sides of the walk descend identically; only how they obtained the fiber differs.
        private void ExpandFiberPreviousTree(
            InlineWalk walk,
            ComponentFiber fiber,
            ComponentNode component,
            WalkPosition position,
            int nodeIndex,
            bool brackets)
        {
            if (brackets)
            {
                ExpandBracketedFiberTree(walk, fiber, fiber.PreviousTree, component, position, nodeIndex);
                return;
            }
            var unit = OpenUnit(walk, fiber, isConstruct: false, isNew: false, OldOf(walk, fiber));
            try
            {
                ExpandFiberTree(walk, fiber, fiber.PreviousTree, component, position, nodeIndex);
            }
            finally
            {
                CloseUnit(walk, unit);
            }
        }

        // The rows of a container the pass creates are in it already, which leaves no turn in it anything to place.
        private PlacementUnit? OpenUnit(InlineWalk walk, ComponentFiber? fiber, bool isConstruct, bool isNew, OldConstruct? old)
        {
            if (walk.Commit is not { } commit || walk.Parent.IsNone || !_ctx.WaveRecords || !ChildListWrites.IsRecording) return null;
            var parent = walk.Parent;
            if (_ctx.ChildLists.HostOf(parent) is { IsNone: false, Value: not PortalContainer } host && ChildListWrites.IsCreatedByThePass(host)) return null;
            var pass = _ctx.Pass;
            var unit = pass.RentUnit();
            unit.Outer = pass.Around;
            unit.Container = _ctx.ChildLists.ContentOf(parent);
            unit.Fiber = fiber;
            unit.IsNew = isNew;
            unit.IsConstruct = isConstruct;
            unit.OldFirstRow = old?.FirstRow ?? -1;
            unit.OldOrder = old?.Order ?? -1;
            unit.FirstRow = commit.NewElements.Count;
            unit.Behind = unit.FirstRow > 0 ? commit.NewElements[unit.FirstRow - 1].element : default;
            unit.Earlier = commit.LastUnit;
            commit.LastUnit = unit;
            pass.Around = unit;
            return unit;
        }

        private static OldConstruct? OldOf(InlineWalk walk, ComponentFiber fiber)
        {
            if (walk.Commit is not { } commit) return null;
            return commit.OldTurnParents.TryGetValue(new TurnKey(fiber, 0), out var old) ? old : null;
        }

        private void CloseUnit(InlineWalk walk, PlacementUnit? unit)
        {
            if (unit == null) return;
            unit.Rows = walk.Commit!.NewElements.Count - unit.FirstRow;
            _ctx.Pass.Around = unit.Outer;
        }

        // Brackets the expansion of a rendered fiber's output on the new side: the teardown of what the fiber deletes is
        // queued right after the begin (DeletionCommit.Queue), and the end, recorded once the expansion has returned, is
        // where a wave that runs turn ends runs its insertion effects and layout cleanups (ChildListWrites.RecordTurnEnd).
        // A container with nothing on its old side records no begin, and a fiber mounting into it still has an end. A
        // fiber reused as it was is not bracketed, whatever the patches of its leaves record, and a walk with no Commit
        // records neither.
        private void ExpandBracketedFiberTree(
            InlineWalk walk,
            ComponentFiber fiber,
            VNode?[]? tree,
            ComponentNode component,
            WalkPosition position,
            int nodeIndex)
        {
            if (walk.Commit == null)
            {
                ExpandFiberTree(walk, fiber, tree, component, position, nodeIndex);
                return;
            }
            var unit = OpenUnit(walk, fiber, isConstruct: false, isNew: !fiber.HasCommitted, OldOf(walk, fiber));
            try
            {
                RecordTurn(walk.Commit, fiber, 0);
                ExpandFiberTree(walk, fiber, tree, component, position, nodeIndex);
                ChildListWrites.RecordTurnEnd(fiber);
            }
            finally
            {
                CloseUnit(walk, unit);
            }
        }

        private void ExpandFiberTree(
            InlineWalk walk,
            ComponentFiber fiber,
            VNode?[]? tree,
            ComponentNode component,
            WalkPosition position,
            int nodeIndex)
        {
            // Ahead of the empty-tree return: a fiber rendering nothing now can render a presence later.
            if (_ctx.EnclosingPresenceChild is { } enclosingChild)
            {
                fiber.EnclosingPresence = enclosingChild.State;
                fiber.EnclosingPresenceKey = enclosingChild.Key;
            }

            // MUTANT_SURVIVES(equivalent, clause removed): an empty tree sets and restores the walk's fiber and tree
            // around a descent that expands no node.
            if (tree == null || tree.Length == 0) return;

            _ctx.FiberStack.Push(fiber);
            // Moved with the FiberStack push, for the same reason: what this descent stamps onto its children
            // belongs to THIS fiber's output, not the outer caller's.
            var enclosingFiberTree = _ctx.CurrentFiberTree;
            _ctx.CurrentFiberTree = tree;
            var enclosingFrame = _ctx.ComponentContextStack.EnterFrame(null);
            try
            {
                var componentPosition = FiberKeying.ComponentChild(position, component.Key, nodeIndex);
                ExpandInlineRecursive(walk, tree, componentPosition);
            }
            finally
            {
                _ctx.ComponentContextStack.ExitFrame(enclosingFrame);
                _ctx.CurrentFiberTree = enclosingFiberTree;
                _ctx.FiberStack.Pop();
            }
        }

        // Inline-expands a MemoNode. A memo component emits no DOM — it resolves to
        // an inner element that is reconciled like any other child. The dep cache is keyed by where the
        // memo is written — not a per-pass visitation counter —
        // so the old-side and new-side expansion passes resolve to aligned cache entries: the old
        // side runs first (ExpandInlineForReconcile expands old before new) and reads
        // the previously cached inner, while the new side recomputes only when the dependency array
        // changed. The resolved inner is expanded recursively so a Suspense / Component / Provider
        // inner is handled wrapper-less in the parent's slot range.
        private void ExpandMemoInline(
            InlineWalk walk,
            MemoNode memo,
            WalkPosition position,
            int nodeIndex)
        {
            var innerPosition = FiberKeying.MemoInner(position, memo.Key, nodeIndex);
            var memoPosition = FiberKeying.MemoAt(
                _ctx.FiberStack.Current, _ctx.PortalChildKeyScopeHere, memo.Key, position, innerPosition);
            var inner = _ctx.FiberMemoCache.GetOrCompute(memoPosition, walk.Parent, memo);
            if (inner == null) return;
            // Recurse under this memo's own position, not the parent's: an inner Component's slot key
            // and a nested Memo's own position both extend it, and MemoScope and WalkPathKind own what
            // then keeps either off an unkeyed Component's at the same node index.
            ExpandInlineRecursive(walk, new[] { inner }, innerPosition, isConstruct: false);
        }

        // Bumps the propagation generation (only on the first change of this reconcile pass to
        // dedup nested Providers covering the same key) and walks the fiber subtree under
        // FiberStack.Current to schedule context-dependent consumers for re-render.
        // Each consumer re-reads the new value LIVE from the cursor on its re-render: this walk only
        // marks consumers dirty; the value is read at render time, so no
        // snapshot is propagated here.
        internal void NotifyContextValueChange(ContextProviderNode newProvider)
        {
            if (!_ctx.ContextValueChanged)
            {
                // int.MinValue collides with the no-dedup sentinel used by NotifyContextChanged.
                _ctx.ContextPropagationGeneration = _ctx.ContextPropagationGeneration == int.MaxValue
                    ? 1
                    : _ctx.ContextPropagationGeneration + 1;
            }
            _ctx.ContextValueChanged = true;

            var fiberRoot = _ctx.FiberStack.Current;
            UnityEngine.Debug.Assert(fiberRoot != null,
                "[Velvet] GeneralPathReconciler.NotifyContextValueChange: FiberStack.Current is null. " +
                "Context live propagation is skipped for this provider.");
            if (fiberRoot != null)
            {
                FiberTreeTraversal.NotifyContextChanged(
                    fiberRoot, newProvider.ContextKey, _ctx.ContextPropagationGeneration);
            }
        }

        #endregion

        #region Suspense

        // A reused (bailed-out) child does not re-throw FiberSuspendSignal, so an unrelated parent
        // re-render would otherwise reveal an empty primary while a descendant is still loading. The scan
        // is scoped to the children added during this expansion (not the whole boundary subtree) so an
        // async sibling outside the Suspense does not keep the boundary suspended.
        //
        // A nested Suspense owns its own descendants' suspension, so its pending primary must not keep the outer
        // boundary suspended. Every nested Suspense of the delta has been expanded by now, and one that suspended
        // put the fibers of its primary in OffscreenPrimaries, so those are skipped: a nested Suspense the same
        // component renders has the outer one's boundary fiber, which no search up the fibers tells apart. A
        // pending fiber in a nested Suspense's fallback is the outer one's to wait on, as React's is. The delta
        // already contains every fiber in this Suspense's primary subtree, so a per-fiber own-slot check covers
        // descendants without re-walking.
        private static bool AnyPrimaryChildStillPending(
            InlineWalk walk, HashSet<ComponentFiber> fibersBefore, ComponentFiber? boundary)
        {
            // A hidden V.Activity among the children takes the suspends inside it.
            var hiddenBy = HiddenActivities.InnermostHiding(boundary);
            foreach (var fiber in walk.NewFibers)
            {
                if (fibersBefore.Contains(fiber)) continue;
                if (fiber.IsSuspenseBoundary) continue;
                if (walk.OffscreenPrimaries.Contains(fiber)) continue;
                if (ComponentBoundarySearch.HasPendingAsyncSlot(fiber)
                    && ReferenceEquals(HiddenActivities.InnermostHiding(fiber), hiddenBy)) return true;
            }

            return false;
        }

        // Wrapper-less Suspense expansion. The Suspense emits no container
        // VisualElement: its children are expanded inline into result so they sit
        // directly in the parent's slot range and, on the new side, render in-scope of any enclosing
        // Provider (no pre-captured snapshot needed). The fiber rendering this Suspense
        // (FiberStack.Current) becomes the boundary so a descendant's
        // FiberSuspendSignal routes here via FindSuspenseBoundaryAbove. If a
        // descendant suspends during the new-side render of the primary, the walk takes that render back
        // (PrimaryAttempt), what it mounted included, and expands the fallback, behind the primary its last commit left
        // where there is one (AdoptCommittedPrimary). The children-vs-fallback decision is
        // recorded via ReconcilerContext.SetSuspenseFallbackShown so the old-side structural walk
        // reproduces the committed subtree for the diff.
        // Primary and fallback children use distinct fragment scopes so their fibers never collide.
        private void ExpandSuspenseInline(
            InlineWalk walk,
            SuspenseNode suspense,
            WalkPosition position,
            int nodeIndex)
        {
            var boundaryFiber = _ctx.FiberStack.Current;
            var suspenseKey = FiberKeying.SuspenseKey(position.Scope, suspense.Key, nodeIndex);
            var suspenseAt = FiberKeying.SuspenseAt(position, suspense.Key, nodeIndex);
            var primaryPosition = FiberKeying.SuspenseSubtree(
                position, suspenseKey, suspense.Key, nodeIndex, isFallback: false);
            var fallbackPosition = FiberKeying.SuspenseSubtree(
                position, suspenseKey, suspense.Key, nodeIndex, isFallback: true);

            if (walk.IsNewSide && _ctx.IsAborted)
            {
                // Nothing under a boundary the stopped walk meets renders, so no branch can be decided here: a
                // primary that renders nothing reads as settled. The branch the old side showed is walked
                // instead, which records its components as skipped, and the recorded choice stays as it was.
                ExpandCommittedSuspenseBranch(walk, suspense, boundaryFiber, suspenseAt, primaryPosition, fallbackPosition);
            }
            else if (walk.IsNewSide)
            {
                ExpandNewSideSuspense(walk, suspense, boundaryFiber, suspenseAt, primaryPosition, fallbackPosition);
            }
            else if (ExpandCommittedSuspenseBranch(walk, suspense, boundaryFiber, suspenseAt, primaryPosition, fallbackPosition))
            {
                _ctx.MarkSuspenseReproduced(boundaryFiber, walk.Parent, _ctx.PortalChildKeyScopeHere, suspenseAt);
            }
        }

        private void ExpandNewSideSuspense(
            InlineWalk walk, SuspenseNode suspense, ComponentFiber? boundaryFiber, long suspenseAt,
            WalkPosition primaryPosition, WalkPosition fallbackPosition)
        {
            var commit = walk.Commit;
            if (boundaryFiber != null) boundaryFiber.IsSuspenseBoundary = true;
            var portalScope = _ctx.PortalChildKeyScopeHere;
            // A primary the boundary has committed is kept, hidden; one it has not committed is discarded.
            var committed = _ctx.TakeSuspensePrimaryReproduced(boundaryFiber, walk.Parent, portalScope, suspenseAt);
            var recorded = _ctx.SuspenseRecordAt(boundaryFiber, walk.Parent, portalScope, suspenseAt);
            if (LeavesThePrimaryWaiting(suspense, boundaryFiber, in recorded))
            {
                KeepShowingTheFallback(walk, suspense, boundaryFiber, committed, fallbackPosition);
                RecordSuspenseDecision(walk, boundaryFiber, portalScope, suspenseAt, recorded);
                return;
            }
            var retains = RetainsPrimary(commit, committed, out var declines);
            // Snapshot the fiber set so the post-expansion pending check can be scoped to THIS
            // Suspense's own primary children (the fibers newly added during its expansion).
            var fibersBefore = _ctx.BufferPool.RentFiberSet();
            fibersBefore.UnionWith(walk.NewFibers);
            var primary = new OpenPrimary(_ctx, walk, boundaryFiber, committed, fibersBefore)
            {
                Waited = recorded ?? default,
                Declines = declines,
            };
            var began = _ctx.CountSuspenseWork();
            var attemptedAt = 0;
            var attempt = retains || (!declines && CanGiveUpAMount(commit, boundaryFiber)) ? new PrimaryAttempt(_ctx, walk) : null;
            bool suspended;
            bool hides;
            try
            {
                suspended = ExpandSuspensePrimary(
                    in primary, suspense.Children, retains, givesUp: attempt != null, primaryPosition, out var stopped);
                if (suspended && declines) DeclineRevealedSuspense(in primary);
                suspended = suspended || AnyStillPending(in primary);
                if (stopped) _ctx.CarriedReads.KeepUnreached(boundaryFiber);
                // Where the walk has been aborted, its end takes everything back, this primary with it.
                hides = suspended && retains && !_ctx.IsAborted;
                if (suspended && attempt != null && !_ctx.IsAborted)
                {
                    var given = attempt;
                    attempt = null;
                    given.GiveUp(fibersBefore, committed?.Providers ?? 0, boundaryFiber);
                    attemptedAt = began;
                    if (hides) HideCommittedPrimary(walk, primary.Committed!.Value, primary.Rows, boundaryFiber);
                }
                else
                {
                    TakeRenderedPrimary(in primary, suspended);
                }
                if (suspended) OweARetry(in primary, stopped);
                if (suspended)
                {
                    primary.Claimed.GiveBack();
                    ExpandSuspenseFallback(walk, suspense.Fallback, fallbackPosition, boundaryFiber);
                }
            }
            finally
            {
                attempt?.Keep();
                _ctx.BufferPool.ReturnFiberSet(fibersBefore);
            }
            RecordSuspenseDecision(walk, boundaryFiber, portalScope, suspenseAt,
                suspended ? FallbackRecordOf(suspense, in primary, hides, attemptedAt) : null);
        }

        // As React bails a Suspense it is handed again: its children are not tried again where nothing has asked for them
        // since the attempt that suspended.
        private bool LeavesThePrimaryWaiting(
            SuspenseNode suspense, ComponentFiber? boundaryFiber, in ReconcilerContext.SuspenseFallbackRecord? recorded)
            => ReferenceEquals(recorded?.Node, suspense)
                && recorded?.AttemptedAt > (boundaryFiber?.SuspenseAskedAt ?? 0)
                // Kept apart from React on purpose: it does not try children it has never shown again for a new Provider
                // value, so its fallback stays until the read they waited for settles. Trying them shows them sooner.
                && !_ctx.ContextValueChanged;

        private void KeepShowingTheFallback(InlineWalk walk, SuspenseNode suspense, ComponentFiber? boundaryFiber,
            ReconcilerContext.CommittedPrimary? committed, WalkPosition fallbackPosition)
        {
            _ctx.CarriedReads.KeepSkipped(boundaryFiber, suspense);
            if (committed is { } hidden)
            {
                HideCommittedPrimary(walk, hidden, RowsOf(walk), boundaryFiber);
                // The old side counted the Providers of the committed primary.
                walk.NewProviderOrdinal += hidden.Providers;
            }
            ExpandSuspenseFallback(walk, suspense.Fallback, fallbackPosition, boundaryFiber);
        }

        private ReconcilerContext.SuspenseFallbackRecord FallbackRecordOf(
            SuspenseNode suspense, in OpenPrimary primary, bool hides, int attemptedAt)
            => new(suspense, hides)
            {
                AttemptedAt = attemptedAt,
                Primary = hides ? primary.Committed!.Value.Children : null,
                Lanes = LanesWith(in primary),
            };

        // Hidden children one of which holds a transition that waits for the async actions put a deferred value off anew, though
        // an earlier attempt rendered it, for an update to show them ahead of what that value reads.
        private HiddenLanes LanesOfAnAttempt(in OpenPrimary primary)
        {
            var lanes = LanesWith(in primary);
            return lanes.DeferredWork && FiberWorkLoop.AnyHiddenByWaitsForActions(primary.Boundary)
                ? lanes with { DeferredWork = false } : lanes;
        }

        // What the render in progress leaves the hidden children to have been rendered in.
        private HiddenLanes LanesWith(in OpenPrimary primary)
        {
            var lanes = FiberWorkLoop.HiddenLanes.Joined(primary.Waited.Lanes);
            return lanes.Joined(new HiddenLanes(
                FiberWorkLoop.IsRenderingTransitionUpdates ? FiberWorkLoop.TransitionUpdates : 0,
                FiberWorkLoop.RenderLane == FiberUpdatePriority.DeferredValue));
        }

        // The Suspense a walk is expanding, and where the walk stood ahead of its children. FibersBefore is the pool's.
        // Waited is what it recorded where it already shows its fallback.
        private readonly struct OpenPrimary
        {
            internal readonly InlineWalk Walk;
            internal readonly ComponentFiber? Boundary;
            internal readonly ReconcilerContext.CommittedPrimary? Committed;
            internal readonly HashSet<ComponentFiber> FibersBefore;
            internal ReconcilerContext.SuspenseFallbackRecord Waited { get; init; }
            internal bool Declines { get; init; }
            internal readonly int Rows, Reports, Ops, RetriesOwed, DeferredRendersAsked;
            internal readonly PlaysClaimed Claimed;

            internal OpenPrimary(ReconcilerContext ctx, InlineWalk walk, ComponentFiber? boundary,
                ReconcilerContext.CommittedPrimary? committed, HashSet<ComponentFiber> fibersBefore)
            {
                (Walk, Boundary, Committed, FibersBefore) = (walk, boundary, committed, fibersBefore);
                Waited = default;
                Declines = false;
                Rows = RowsOf(walk);
                Reports = ctx.PendingCaughtErrorReports.Count;
                Ops = ChildListWrites.OpsRecorded;
                RetriesOwed = ctx.RetriesOwed.Count;
                DeferredRendersAsked = FiberWorkLoop.DeferredRendersAsked;
                Claimed = new PlaysClaimed(ctx);
            }
        }

        // What a primary's Motions claim of the plays around it: their returns from an exit, and their slots and ends in the
        // stagger they take part in.
        private readonly struct PlaysClaimed
        {
            private readonly ReconcilerContext _ctx;
            private readonly Dictionary<VisualElement, FiberNodePatcher.ReturnPlay>? _returns;
            private readonly MotionOrchestrationFrame? _stagger;
            private readonly MotionOrchestrationFrame.Mark _staggerAt;

            internal PlaysClaimed(ReconcilerContext ctx)
            {
                _ctx = ctx;
                _returns = ctx.PresenceReturns?.Copy();
                _stagger = ctx.ComponentContextStack.Get(MotionContext.Orchestration);
                _staggerAt = _stagger?.Here ?? default;
            }

            internal void GiveBack()
            {
                if (_returns != null) _ctx.PresenceReturns!.PutBack(_returns);
                _stagger?.BackTo(in _staggerAt);
            }
        }

        private static int RowsOf(InlineWalk walk) => walk.Commit != null ? walk.Commit.NewElements.Count : walk.Result!.Count;

        // A component mounted in an attempt that is given up leaves what it read to the boundary's retry (CarriedReads),
        // so one with no component to retry keeps what it mounted.
        private static bool CanGiveUpAMount(GeneralCommitState? commit, ComponentFiber? boundary)
            => commit != null && boundary != null && ChildListWrites.Undoable;

        private bool AnyStillPending(in OpenPrimary primary)
            => !(primary.Declines && _ctx.SuspendDiscardsWave)
                && (AnyPrimaryChildStillPending(primary.Walk, primary.FibersBefore, primary.Boundary)
                    || AnyRowStillPending(primary.Walk, primary.Walk.Commit!, primary.Rows, RowsOf(primary.Walk)));

        private void HideCommittedPrimary(
            InlineWalk walk, ReconcilerContext.CommittedPrimary committed, int from, ComponentFiber? boundaryFiber)
        {
            var end = AdoptCommittedPrimary(walk, committed, boundaryFiber);
            SetPrimaryHidden(walk, walk.Commit!, from, end, boundaryFiber, hidden: true);
        }

        private void TakeRenderedPrimary(in OpenPrimary primary, bool suspended)
        {
            // Mark THIS Suspense's primary children (the fibers added during the children
            // expansion) as offscreen iff suspended. The offscreen guard in FlushState defers
            // their lane flush while suspended, to the render that reveals them. The
            // fallback subtree is expanded below, so this marking never reaches it and this Suspense
            // leaves it flushable; what marks a nested Suspense's fallback subtree is the
            // enclosing expansion, whose own fallback occupies that slot too.
            //
            // A nested Suspense that suspended has already answered for the fibers it created, and
            // this delta contains them, so its answer stands.
            var end = RowsOf(primary.Walk);
            MarkPrimaryOffscreen(primary.Walk, primary.FibersBefore, suspended, primary.Boundary);
            if (suspended) DiscardPrimary(in primary);
            else if (primary.Committed is { Hidden: true })
            {
                SetPrimaryHidden(primary.Walk, primary.Walk.Commit!, primary.Rows, end, primary.Boundary, hidden: false);
            }
        }

        // Behind the attempt's give-up, which hands the children back the lanes it took. A Suspense inside this one's
        // children is rendered again with them, so what it was owed is this one's.
        private void OweARetry(in OpenPrimary primary, bool stopped)
        {
            if (primary.Boundary is not { } boundary) return;
            var owed = _ctx.RetriesOwed;
            FiberWorkLoop.TakeTheReadBehindTheTransitions(boundary);
            var held = FiberPendingWork.TakeHiddenLanesBelow(boundary, LanesWith(in primary));
            if (FiberWorkLoop.DeferredRendersAsked != primary.DeferredRendersAsked) held.Add(FiberUpdatePriority.DeferredValue);
            stopped |= owed.Count > primary.RetriesOwed;
            owed.RemoveRange(primary.RetriesOwed, owed.Count - primary.RetriesOwed);
            if (held.Count == 0 && stopped && _ctx.SuspendedPrimaryHere == SuspendedPrimary.StopsThenRendersOn) held.Add(FiberUpdatePriority.Normal);
            for (var lane = FiberUpdatePriority.Normal; lane <= FiberUpdatePriority.DeferredValue; lane++)
            {
                if (!held.Contains(lane)) continue;
                if (_ctx.DeferDrainLayoutEffects) owed.Add((boundary, lane));
                else FiberWorkLoop.RequestOwedRetry(boundary, lane);
            }
        }

        private void DiscardPrimary(in OpenPrimary primary)
        {
            var walk = primary.Walk;
            ChildListWrites.HoldTurnEndsSince(primary.Ops);
            ForgetCatchesOfTheDiscardedPrimary(primary.Reports, primary.FibersBefore, walk.NewFibers);
            if (walk.Commit is not { } commit)
            {
                if (walk.Result!.Count > primary.Rows) walk.Result.RemoveRange(primary.Rows, walk.Result.Count - primary.Rows);
                return;
            }
            OweRenderToWhatWasNeverShown(primary.FibersBefore, walk.NewFibers);
            RollbackCommitTo(commit, primary.Rows, primary.FibersBefore, walk.NewFibers);
        }

        // What a discarded primary mounted and kept was never committed, so the retry renders it rather than bailing on
        // the node that attempt gave it, as React renders such a primary afresh. The reader that suspended is left
        // out: its read's completion renders it, and owed a render it would suspend the walk again while still pending.
        private void OweRenderToWhatWasNeverShown(
            HashSet<ComponentFiber> fibersBefore, HashSet<ComponentFiber> newFibers)
        {
            foreach (var fiber in newFibers)
            {
                if (!fibersBefore.Contains(fiber) && !ReferenceEquals(fiber, _ctx.SuspendingReader))
                {
                    fiber.RenderOwed = true;
                }
            }
        }

        // A transition render that suspends where the boundary shows its primary gives the pass up whole rather than
        // hide that primary, so it declines to keep the primary and never reaches the fallback.
        private static bool RetainsPrimary(
            GeneralCommitState? commit, ReconcilerContext.CommittedPrimary? committed, out bool declines)
        {
            declines = commit != null && committed is { Hidden: false } && FiberWorkLoop.IsRenderingTransitionLane;
            return !declines && commit != null && committed != null;
        }

        // One render of a primary, with where the walk stood ahead of it. PassSpan owns what the
        // render wrote outside the walk.
        private sealed class PrimaryAttempt
        {
            private readonly ReconcilerContext _ctx;
            private readonly InlineWalk _walk;
            private readonly GeneralCommitState _commit;
            private readonly PassSpan _span;
            private readonly Dictionary<(ComponentFiber? parent, long slotPath, string key, object identity), int>? _claims;
            private readonly BoundaryRemounts.Mark _remounts;
            private readonly HashSet<ComponentFiber> _offscreenPrimaries;
            private readonly HashSet<HostInstance> _hiddenElements;
            private readonly int _rows, _placements, _providers, _offscreenTurns, _offscreenFibers, _records, _offscreenBefore, _activitiesBefore, _putBacks, _drops;
            private readonly bool _contextValueChanged;

            internal PrimaryAttempt(ReconcilerContext ctx, InlineWalk walk)
            {
                _ctx = ctx;
                _walk = walk;
                _commit = walk.Commit!;
                _claims = walk.CopyComponentKeyClaims();
                _remounts = ctx.Remounts.Here;
                _offscreenPrimaries = new(walk.OffscreenPrimaries);
                _hiddenElements = new(walk.HiddenPrimaryElements);
                _rows = _commit.NewElements.Count;
                _placements = _commit.Placements.Count;
                _providers = walk.NewProviderOrdinal;
                _offscreenTurns = _commit.OffscreenTurns?.Count ?? 0;
                _offscreenFibers = _offscreenTurns == 0 ? 0 : _commit.OffscreenTurns![^1].Fibers?.Count ?? 0;
                _records = _commit.RecordsBefore?.Count ?? 0;
                _offscreenBefore = _commit.OffscreenBefore?.Count ?? 0;
                _activitiesBefore = _commit.ActivitiesBefore?.Count ?? 0;
                _putBacks = _commit.PutBackRemovals?.Count ?? 0;
                _drops = _commit.BeforeRemovals?.Count ?? 0;
                _contextValueChanged = ctx.ContextValueChanged;
                _span = new PassSpan(ctx);
            }

            internal void Keep() => _span.Keep();

            internal void GiveUp(
                HashSet<ComponentFiber> fibersBefore, int committedProviders, ComponentFiber? boundaryFiber)
            {
                _ctx.Remounts.GiveUpSince(_remounts, keepsReads: true);
                _ctx.Remounts.End(_remounts);
                for (var i = (_commit.PutBackRemovals?.Count ?? 0) - 1; i >= _putBacks; i--) _commit.PutBackRemovals![i]();
                CutTo(_commit.PutBackRemovals, _putBacks);
                CutTo(_commit.BeforeRemovals, _drops);
                var anchors = _span.Anchors;
                foreach (var key in new List<TurnKey>(_commit.Anchors.Keys))
                {
                    if (anchors.Contains(_commit.Anchors[key])) _commit.Anchors.Remove(key);
                }
                CutTo(_commit.OffscreenTurns, _offscreenTurns);
                _span.GiveUp(TakeBackTheRows(), boundaryFiber);
                // The rows a patch of the attempt relocated stand at their slots again.
                foreach (var open in _ctx.OpenOldInstances) open.ResolveAgain();
                CutTo(_commit.Placements, _placements);
                if (_offscreenTurns > 0) CutTo(_commit.OffscreenTurns![^1].Fibers, _offscreenFibers);
                CutTo(_commit.RecordsBefore, _records);
                CutTo(_commit.OffscreenBefore, _offscreenBefore);
                CutTo(_commit.ActivitiesBefore, _activitiesBefore);
                _commit.OffscreenTurns?.ForEach(turn => turn.Elements?.RemoveAll(change => change.Row >= _rows));
                _walk.NewFibers.IntersectWith(fibersBefore);
                _walk.OffscreenPrimaries.IntersectWith(_offscreenPrimaries);
                _walk.HiddenPrimaryElements.IntersectWith(_hiddenElements);
                _walk.RestoreComponentKeyClaims(_claims);
                // The old side counted the Providers of the committed primary, which is the one that stays.
                _walk.NewProviderOrdinal = _providers + committedProviders;
                _ctx.ContextValueChanged = _contextValueChanged;
            }

            // Returns the rows the attempt created.
            private HashSet<HostInstance> TakeBackTheRows()
            {
                var created = new HashSet<HostInstance>();
                for (var i = _rows; i < _commit.NewElements.Count; i++)
                {
                    _commit.NewKeys.Remove(_commit.Committed[i].Key);
                    var (element, isExisting) = _commit.NewElements[i];
                    if (!isExisting && !element.IsNone) created.Add(element);
                }
                CutTo(_commit.NewElements, _rows);
                CutTo(_commit.Committed, _rows);
                _commit.ForgetUnitsFrom(_rows, _ctx.Pass.Around);
                return created;
            }

            private static void CutTo<T>(List<T>? list, int count)
            {
                if (list != null && list.Count > count) list.RemoveRange(count, list.Count - count);
            }
        }

        // Takes the primary as its last commit left it into the walk, rows and fibers, where the attempt to render it again
        // was given up, and marks its fibers offscreen. One this Suspense or one inside the primary hides already keeps its
        // marks; one hidden with an element holding this walk's container is hidden by a Suspense around this one, whose
        // reveal leaves it to this one. Returns where its rows end.
        private int AdoptCommittedPrimary(
            InlineWalk walk, ReconcilerContext.CommittedPrimary committed, ComponentFiber? boundaryFiber)
        {
            var commit = walk.Commit!;
            AdoptRows(walk, committed);
            for (var i = committed.Fibers.Start.Value; i < committed.Fibers.End.Value; i++)
            {
                var fiber = walk.OldFibers[i];
                var wasOffscreen = fiber.IsOffscreen;
                if (!wasOffscreen || !fiber.HiddenUnder.IsNone) SetOffscreen(commit, fiber, true, hiddenUnder: default, boundaryFiber);
                if (!wasOffscreen) AddOffscreenChange(commit, fiber, hidden: true);
                walk.OffscreenPrimaries.Add(fiber);
            }
            return commit.NewElements.Count;
        }

        private void AdoptRows(InlineWalk walk, ReconcilerContext.CommittedPrimary committed)
        {
            var commit = walk.Commit!;
            var from = commit.NewElements.Count;
            for (var i = committed.Rows.Start.Value; i < committed.Rows.End.Value; i++)
            {
                var ordinal = commit.NewElements.Count;
                var linear = (ordinal == 0 || commit.Committed[ordinal - 1].Linear) && i == ordinal;
                commit.NewElements.Add((commit.OldOccupants.Occupant(i), true));
                commit.UsedOldIndices.Add(i);
                commit.NewKeys.Add(commit.OldKeys[i]);
                commit.Committed.Add(new CommittedLeaf(i, linear, commit.OldKeys[i]));
            }
            for (var i = committed.Fibers.Start.Value; i < committed.Fibers.End.Value; i++)
            {
                var fiber = walk.OldFibers[i];
                walk.NewFibers.Add(fiber);
                commit.Placements.Add((
                    fiber, from + fiber.MountSlotStart - commit.SlotStart - committed.Rows.Start.Value, fiber.MountSlotCount));
            }
            _ctx.MarkReRendered(committed);
        }

        // Unwinds the primary this walk expanded as a discarded one is, then raises the suspend to the pass that owns
        // the walk instead of expanding the fallback.
        private void DeclineRevealedSuspense(in OpenPrimary primary)
        {
            var walk = primary.Walk;
            ForgetCatchesOfTheDiscardedPrimary(primary.Reports, primary.FibersBefore, walk.NewFibers);
            RollbackCommitTo(walk.Commit!, primary.Rows, primary.FibersBefore, walk.NewFibers);
            _ctx.SuspendDeclinedByRevealedBoundary = true;
            throw FiberSuspendSignal.Instance;
        }

        private void ExpandSuspenseFallback(
            InlineWalk walk, VNode? fallback, WalkPosition fallbackPosition, ComponentFiber? boundaryFiber)
        {
            if (fallback == null) return;
            var enclosingFallbackOwner = _ctx.EnterSuspenseFallback(boundaryFiber);
            try
            {
                ExpandInlineRecursive(walk, new[] { fallback }, fallbackPosition);
            }
            finally
            {
                _ctx.LeaveSuspenseFallback(enclosingFallbackOwner);
            }
        }

        // Returns whether the primary suspended: at this expansion, which stopped it, or where HoldSuspendInPrimary held it.
        private bool ExpandSuspensePrimary(
            in OpenPrimary primary, VNode?[]? children, bool retains, bool givesUp, WalkPosition primaryPosition,
            out bool stopped)
        {
            _ctx.OpenSuspensePrimary(retains, givesUp, primary.Declines, _ctx.FiberStack.Current);
            var enclosingLanes = FiberWorkLoop.HiddenLanes;
            FiberWorkLoop.HiddenLanes = primary.Committed is { Hidden: true } ? LanesOfAnAttempt(in primary) : enclosingLanes.Joined(primary.Waited.Lanes);
            stopped = false;
            bool suspended;
            try
            {
                // The Offscreen a Suspense keeps its primary in mounts with the Suspense.
                ExpandInlineRecursive(primary.Walk, children ?? Array.Empty<VNode>(), primaryPosition, mounts: false);
            }
            catch (FiberSuspendSignal) when (!_ctx.GivenUpWaveStops)
            {
                stopped = true;
                _ctx.MarkSuspensePrimarySuspended();
            }
            finally
            {
                FiberWorkLoop.HiddenLanes = enclosingLanes;
                suspended = _ctx.CloseSuspensePrimary();
            }
            return suspended;
        }

        // Records this Suspense's decision under its own position key, null being its children shown. FlushState's
        // offscreen guard reads the boundary-level answer derived from those keys, so a sibling Suspense expanded
        // later in this same walk cannot clear it.
        private void RecordSuspenseDecision(InlineWalk walk, ComponentFiber? boundaryFiber, HostInstance portalScope,
            long suspenseAt, ReconcilerContext.SuspenseFallbackRecord? record)
        {
            _ctx.MarkSuspenseReRendered(boundaryFiber, walk.Parent, portalScope, suspenseAt);
            // A walk that throws puts the record back (ReconcileGeneral), since its removal pass never runs.
            if (walk.Commit != null)
            {
                (walk.Commit.RecordsBefore ??= new()).Add((boundaryFiber, walk.Parent, portalScope, suspenseAt,
                    _ctx.SuspenseRecordAt(boundaryFiber, walk.Parent, portalScope, suspenseAt)));
            }
            _ctx.SetSuspenseFallbackShown(boundaryFiber, walk.Parent, portalScope, suspenseAt, record);
        }

        // A catch a boundary the Suspense's own walk reached in the primary took is discarded with the render the
        // primary suspends in, as React discards a capture with the render that suspended: that boundary reports
        // nothing for it and renders its children again rather than the fallback it would otherwise keep
        // (FiberErrorBoundary.OutputOf). A boundary inside a host element of the primary is expanded by that
        // element's own reconcile, which this walk does not reach; the rollback disposes it with its element.
        private void ForgetCatchesOfTheDiscardedPrimary(
            int reportsBefore, HashSet<ComponentFiber> fibersBefore, HashSet<ComponentFiber> newFibers)
        {
            var reports = _ctx.PendingCaughtErrorReports;
            for (var i = reports.Count - 1; i >= reportsBefore; i--)
            {
                var boundary = reports[i].Boundary;
                if (fibersBefore.Contains(boundary) || !newFibers.Contains(boundary)) continue;
                var report = reports[i];
                reports.RemoveAt(i);
                if (boundary.CatchReportedFromCarry)
                {
                    // The catch was made outside this walk, before the fallback suspended: React keeps it, and
                    // reports it from the commit that reveals the fallback. The last of the boundary's reports is of
                    // the error it holds (RecordCatch), and those before it are carried ahead of it again.
                    if (!boundary.CatchUnreported) boundary.CatchUnreported = true;
                    else (boundary.CarriedEarlierCaptures ??= new()).Insert(0, (report.Error, report.Info));
                }
                else
                {
                    boundary.CaughtError = null;
                }
                // A memoized boundary would otherwise bail on the retry and expand the fallback it holds.
                FiberWorkLoop.RequestRenderFromHook(boundary);
            }
        }

        private void MarkPrimaryOffscreen(
            InlineWalk walk, HashSet<ComponentFiber> fibersBefore, bool suspended, ComponentFiber? boundaryFiber)
        {
            foreach (var f in walk.NewFibers)
            {
                if (fibersBefore.Contains(f)) continue;
                if (!walk.OffscreenPrimaries.Contains(f))
                {
                    // This Suspense is the innermost over a fiber its own walk mounted. A new-side walk always
                    // carries a commit: only ReconcileGeneral starts one.
                    SetOffscreen(walk.Commit!, f, suspended, hiddenUnder: default, suspended ? boundaryFiber : null);
                    AddOffscreenChange(walk.Commit!, f, suspended);
                }
                if (suspended) walk.OffscreenPrimaries.Add(f);
            }
        }

        private static void AddOffscreenChange(GeneralCommitState commit, ComponentFiber fiber, bool hidden)
            => (OffscreenTurnHere(commit).Fibers ??= new()).Add((fiber, hidden));

        private static OffscreenTurn OffscreenTurnHere(GeneralCommitState commit)
        {
            var turns = commit.OffscreenTurns ??= new();
            var last = turns.Count == 0 ? null : turns[^1];
            if (last != null && last.End == ChildListWrites.OpsRecorded) return last;
            var turn = new OffscreenTurn();
            turns.Add(turn);
            if (!ChildListWrites.IsRecording) return turn;
            ChildListWrites.RecordWrite(() => turn.Apply?.Invoke());
            turn.End = ChildListWrites.OpsRecorded;
            return turn;
        }

        // React hides a committed primary by setting display: none on its outermost host elements and reveals it by
        // taking that off again; the elements below them, and their state, are left alone. A Portal's children are
        // the outermost host elements of its subtree, so they are hidden and revealed beside its placeholder. An
        // element a nested Suspense of this walk hid stays hidden when an enclosing one reveals, since that one
        // still shows its fallback.
        //
        // The fibers mounted inside those elements were mounted by the elements' own reconciles, so this walk's
        // fiber delta, which MarkPrimaryOffscreen reads, does not hold them; they go offscreen and come back with
        // the element that holds them. The innermost Suspense hiding a fiber is the one that reveals it.
        private void SetPrimaryHidden(
            InlineWalk walk, GeneralCommitState commit, int from, int to, ComponentFiber? boundaryFiber, bool hidden)
        {
            var portals = new PortalsUnder(_ctx);
            var roots = portals.Roots;
            for (var i = from; i < to; i++)
            {
                var row = RowAt(commit, i);
                if (!hidden && walk.HiddenPrimaryElements.Contains(row))
                {
                    if (!walk.ActivityRows.Contains(row)) continue;
                    portals.Roots.Add(row);
                    portals.Under(row);
                    continue;
                }
                AddWithPortalChildren(row, i, commit, walk, hidden, portals);
            }
            foreach (var (fiber, placeholder) in HeldFibers(portals))
            {
                if (hidden)
                {
                    // Already offscreen through the walk of a Suspense it is a child of, or inside an element
                    // hidden at or below these: that Suspense is the innermost. Its OffscreenUnder stays too, since
                    // FiberRenderer.NotifyAsyncResourceCompleted routes a resolved read by it between passes.
                    if (fiber.IsOffscreen && (fiber.HiddenUnder.IsNone || IsAtOrUnder(fiber.HiddenUnder, roots))) continue;
                    var wasOffscreen = fiber.IsOffscreen;
                    SetOffscreen(commit, fiber, true, _ctx.HostConfig.NodeInstanceOf(HolderFor(fiber, placeholder, roots)), boundaryFiber);
                    if (!wasOffscreen) AddOffscreenChange(commit, fiber, hidden: true);
                }
                else if (IsRevealedWith(fiber, roots, walk, boundaryFiber))
                {
                    SetOffscreen(commit, fiber, false, hiddenUnder: default, offscreenUnder: null);
                    AddOffscreenChange(commit, fiber, hidden: false);
                    // FlushState deferred this fiber's update while it was hidden and left nothing scheduled, and the walk
                    // revealing it renders no update of a transition it is not itself rendering.
                    if (fiber.IsDirty) FiberWorkLoop.ScheduleAgain(fiber);
                }
            }
        }

        // The Portal placeholders at or under an element, read off the element's subtree in the order the Portals
        // mounted, so a hide or a reveal costs what the elements it holds are rather than every Portal placed.
        private sealed class PortalsUnder
        {
            private readonly ReconcilerContext _ctx;
            private readonly HashSet<HostInstance> _met = new();

            internal HashSet<HostInstance> Roots { get; } = new();

            internal PortalsUnder(ReconcilerContext ctx) => _ctx = ctx;

            // The placed ones, which are the ones whose rows a hide reaches.
            internal List<HostInstance>? Under(HostInstance element)
            {
                if (_ctx.PortalState.Count == 0) return null;
                List<HostInstance>? under = null;
                Meet(element, ref under);
                under?.Sort(_ctx.PortalState.ByOrder);
                return under;
            }

            // Every placeholder Under has met, placed or not, which is what the fibers a Portal owns are found by.
            internal List<HostInstance> Met()
            {
                var met = new List<HostInstance>(_met);
                met.Sort(_ctx.PortalState.ByOrder);
                return met;
            }

            private void Meet(HostInstance element, ref List<HostInstance>? under)
            {
                if (_ctx.PortalState.TryGetValue(element, out var slots))
                {
                    _met.Add(element);
                    if (slots.Container != null) (under ??= new List<HostInstance>()).Add(element);
                }
                var count = _ctx.ChildLists.HierarchyCount(element);
                for (var i = 0; i < count; i++)
                {
                    Meet(_ctx.ChildLists.HierarchyChild(element, i), ref under);
                }
            }
        }

        private void AddWithPortalChildren(HostInstance element, int row,
            GeneralCommitState commit, InlineWalk walk, bool hidden, PortalsUnder portals)
        {
            var turn = OffscreenTurnHere(commit);
            var found = new List<HostInstance>();
            AddWithPortalChildren(element, hidden, portals, found);
            foreach (var root in found)
            {
                if (hidden) walk.HiddenPrimaryElements.Add(root);
                (turn.Elements ??= new()).Add((row, root, hidden));
            }
        }

        private void AddWithPortalChildren(HostInstance element, bool hidden, PortalsUnder portals, List<HostInstance> into)
        {
            var roots = portals.Roots;
            roots.Add(element);
            into.Add(element);
            var candidates = portals.Under(element);
            if (candidates == null) return;
            foreach (var placeholder in candidates)
            {
                if (HolderOf(placeholder, roots) != element || (!hidden && StaysHiddenBelow(placeholder, element))) continue;
                foreach (var held in _ctx.ChildLists.RowsOf(_ctx.PortalState[placeholder].Container))
                {
                    // A relocated row is hidden or revealed as the element it stands for, as SetPrimaryHidden takes a
                    // row of the walk's own.
                    AddWithPortalChildren(_ctx.HostConfig.SlotOwnerOf(held), hidden, portals, into);
                }
            }
        }

        // A VirtualList row is among no walk's fibers, and HoldSuspendInPrimary leaves the one it held with the output
        // it last committed, so a row under the primary's elements still waiting on a read is found here.
        private bool AnyRowStillPending(InlineWalk walk, GeneralCommitState commit, int from, int to)
        {
            // MUTANT_SURVIVES(equivalent, guard removed): with no wrapper-mounted fiber the collection finds none.
            if (!_ctx.ComponentRegistry.HasWrapperMountedFibers) return false;
            var roots = ElementsIn(commit, from, to);
            List<ComponentFiber>? rows = new();
            _ctx.ComponentRegistry.CollectWrapperFibersUnder(roots, ref rows);
            foreach (var row in rows!)
            {
                if (HiddenByANestedSuspense(walk, row.MountPoint, roots)) continue;
                if (ComponentBoundarySearch.HasPendingAsyncSlot(row)) return true;
            }
            return false;
        }

        // A nested Suspense waiting on a row has hidden an element holding it by the time the enclosing one asks: one
        // in this walk hid rows of the range, which the enclosing Suspense has not hidden yet itself, and one in a
        // host element's own reconcile below them decided its hide when that reconcile ended. Told by element
        // rather than by boundary fiber, since one component can render both Suspenses.
        // The walk up meets one of roots: the only caller passes rows CollectWrapperFibersUnder found under them.
        private bool HiddenByANestedSuspense(InlineWalk walk, HostInstance mount, HashSet<HostInstance> roots)
        {
            for (var ve = mount; ; ve = _ctx.ChildLists.ParentOf(ve))
            {
                if (roots.Contains(ve)) return walk.HiddenPrimaryElements.Contains(ve);
                if (SuspenseHiddenElements.IsHiddenInTheWalk(ve.Element())) return true;
            }
        }

        // The fibers the roots hold: those mounted inside them, and those mounted at a Portal's target by a Portal
        // among them, which sit beside the portal's elements rather than inside them. Each of the second kind comes
        // with its placeholder, which is what the hide records it under.
        private List<(ComponentFiber Fiber, HostInstance Placeholder)> HeldFibers(PortalsUnder portals)
        {
            var roots = portals.Roots;
            var held = new List<(ComponentFiber, HostInstance)>();
            var seen = new HashSet<ComponentFiber>();
            List<ComponentFiber>? found = null;
            _ctx.ComponentRegistry.CollectFibersUnder(roots, ref found);
            if (found != null)
            {
                foreach (var fiber in found)
                {
                    if (seen.Add(fiber)) held.Add((fiber, default));
                }
            }
            // Under met each one at or under a root, whichever element of the roots it sits under.
            foreach (var placeholder in portals.Met())
            {
                AddOwnedBy(placeholder);
            }
            return held;

            void AddOwnedBy(HostInstance portal)
            {
                List<ComponentFiber>? owned = null;
                _ctx.ComponentRegistry.CollectInlineFibersOwnedByPortal(portal, ref owned);
                if (owned == null) return;
                foreach (var fiber in owned)
                {
                    if (seen.Add(fiber)) held.Add((fiber, portal));
                }
            }
        }

        // The element a reveal of these roots finds the fiber by. A fiber mounted at a Portal's target is not inside
        // any element of the portal, so its holder is the one the portal's placeholder sits under.
        private HostInstance HolderFor(ComponentFiber fiber, HostInstance placeholder, HashSet<HostInstance> roots)
        {
            var holder = HolderOf(fiber.MountHost, roots);
            return holder.IsNone && !placeholder.IsNone ? HolderOf(placeholder, roots) : holder;
        }

        private bool IsRevealedWith(
            ComponentFiber fiber, HashSet<HostInstance> roots, InlineWalk walk, ComponentFiber? boundaryFiber)
        {
            if (fiber.HiddenUnder.IsNone) return false;
            var row = _ctx.HostConfig.SlotOwnerOf(_ctx.HostConfig.RowOf(fiber.HiddenUnder));
            return roots.Contains(row)
                && (!walk.ActivityRows.Contains(row) || ReferenceEquals(fiber.OffscreenUnder, boundaryFiber));
        }

        private static void SetOffscreen(GeneralCommitState commit, ComponentFiber fiber, bool offscreen,
            HostInstance hiddenUnder, ComponentFiber? offscreenUnder)
        {
            (commit.OffscreenBefore ??= new()).Add((fiber, fiber.IsOffscreen, fiber.HiddenUnder, fiber.OffscreenUnder));
            if (ChildListWrites.Undoable) RestoreOffscreenOnDiscard(fiber);
            fiber.IsOffscreen = offscreen;
            fiber.HiddenUnder = hiddenUnder;
            fiber.OffscreenUnder = offscreenUnder;
        }

        private static void RestoreOffscreenOnDiscard(ComponentFiber fiber)
        {
            var (offscreen, hiddenUnder, offscreenUnder) = (fiber.IsOffscreen, fiber.HiddenUnder, fiber.OffscreenUnder);
            ChildListWrites.OnDiscard(() =>
            {
                fiber.IsOffscreen = offscreen;
                fiber.HiddenUnder = hiddenUnder;
                fiber.OffscreenUnder = offscreenUnder;
            });
        }

        // For a walk whose removal pass does not run, so nothing those writes describe reached the screen.
        private void RestoreWhatTheSuspensesWrote(GeneralCommitState commit)
        {
            RestoreTheActivities(commit);
            for (var i = commit.OffscreenBefore?.Count ?? 0; i-- > 0;)
            {
                var (fiber, offscreen, hiddenUnder, offscreenUnder) = commit.OffscreenBefore![i];
                fiber.IsOffscreen = offscreen;
                fiber.HiddenUnder = hiddenUnder;
                fiber.OffscreenUnder = offscreenUnder;
            }
            for (var i = commit.RecordsBefore?.Count ?? 0; i-- > 0;)
            {
                var (boundary, container, portalScope, position, before) = commit.RecordsBefore![i];
                _ctx.SetSuspenseFallbackShown(boundary, container, portalScope, position, before);
            }
        }

        private HashSet<HostInstance> ElementsIn(GeneralCommitState commit, int from, int to)
        {
            var elements = new HashSet<HostInstance>();
            for (var i = from; i < to; i++)
            {
                elements.Add(RowAt(commit, i));
            }
            return elements;
        }

        private bool IsAtOrUnder(HostInstance element, HashSet<HostInstance> roots)
            => !HolderOf(element, roots).IsNone;

        private HostInstance HolderOf(HostInstance element, HashSet<HostInstance> roots)
        {
            for (var ve = element; !ve.IsNone; ve = _ctx.ChildLists.ParentOf(ve))
            {
                if (roots.Contains(ve)) return ve;
            }
            return default;
        }

        private void ApplyOffscreenChanges(GeneralCommitState commit)
        {
            if (commit.OffscreenTurns is not { } turns) return;
            if (turns.Count > 1) LeaveTheRevealsToTheLast(turns);
            var hides = turns.Exists(static turn => turn.Elements?.Exists(static change => change.Hidden) == true);
            foreach (var turn in turns)
            {
                var ends = turn != turns[^1] ? OffscreenEnd.Later : hides ? OffscreenEnd.AfterHides : OffscreenEnd.Here;
                if (turn.End == 0)
                {
                    _ctx.HostCommit.ApplyOffscreenChanges(turn.Elements, turn.Fibers, ends);
                    continue;
                }
                turn.Apply = () => _ctx.HostCommit.ApplyOffscreenChanges(turn.Elements, turn.Fibers, ends);
                if (turn.Elements == null) continue;
                foreach (var (_, element, hidden) in turn.Elements) _ctx.Pass.HidesDecided[element] = hidden;
            }
        }

        // The Motions, the refs and the layoutIds of what the walk reveals follow every hide of it. An element ends as its
        // last entry leaves it: a Suspense can reveal one that the Suspense enclosing it, deciding later in the walk, hides.
        private static void LeaveTheRevealsToTheLast(List<OffscreenTurn> turns)
        {
            var deciding = new Dictionary<HostInstance, (OffscreenTurn Turn, int Index, bool Hidden)>();
            foreach (var turn in turns)
            {
                for (var i = 0; i < (turn.Elements?.Count ?? 0); i++)
                {
                    var (_, element, hidden) = turn.Elements![i];
                    // Where two hide it with no reveal between them, the first does.
                    if (!hidden || !deciding.GetValueOrDefault(element).Hidden) deciding[element] = (turn, i, hidden);
                }
            }
            if (deciding.Count == 0) return;
            var reveals = new List<(int Row, HostInstance Element, bool Hidden)>();
            foreach (var turn in turns)
            {
                if (turn.Elements is not { } changes) continue;
                turn.Elements = new();
                for (var i = 0; i < changes.Count; i++)
                {
                    var entry = deciding[changes[i].Element];
                    if (entry.Turn == turn && entry.Index == i) (changes[i].Hidden ? turn.Elements : reveals).Add(changes[i]);
                }
            }
            (turns[^1].Elements ??= new()).AddRange(reveals);
        }

        // Walks what the boundary's record says is in the container — the fallback, behind the primary where that
        // is kept hidden, or else the primary — and says whether the fallback is shown.
        private bool ExpandCommittedSuspenseBranch(
            InlineWalk walk,
            SuspenseNode suspense,
            ComponentFiber? boundaryFiber,
            long suspenseAt,
            WalkPosition primaryPosition,
            WalkPosition fallbackPosition)
        {
            var portalScope = _ctx.PortalChildKeyScopeHere;
            var record = _ctx.SuspenseRecordAt(boundaryFiber, walk.Parent, portalScope, suspenseAt);
            var primary = record is { } shown ? shown.Primary : suspense.Children ?? Array.Empty<VNode>();
            if (primary != null)
            {
                var (row, fiber, reproduced, providers) = (walk.Result?.Count ?? 0, walk.OldFibers.Count,
                    _ctx.BoundariesReproduced, walk.Providers?.Count ?? 0);
                ExpandInlineRecursive(walk, primary, primaryPosition);
                if (!walk.IsNewSide)
                {
                    _ctx.MarkSuspensePrimaryReproduced(boundaryFiber, walk.Parent, portalScope, suspenseAt,
                        new ReconcilerContext.CommittedPrimary(primary, Hidden: record != null, row..walk.Result!.Count,
                            fiber..walk.OldFibers.Count, reproduced.._ctx.BoundariesReproduced,
                            (walk.Providers?.Count ?? 0) - providers));
                }
            }
            if (record == null) return false;
            if (suspense.Fallback != null) ExpandInlineRecursive(walk, new[] { suspense.Fallback }, fallbackPosition);
            return true;
        }

        #endregion

        #region AnimatePresence

        // Wrapper-less AnimatePresence expansion (by design: AnimatePresence emits
        // no host element of its own). Its keyed children expand directly into the parent's slot range, so the
        // parent's flex / wrap / gap reach them. Per-boundary state
        // (ReconcilerContext.PresenceBoundaryState, keyed by (boundary fiber, position key)
        // like Suspense) records the leaf composition committed to the DOM so the old-side structural walk
        // reproduces it for the diff. The new side emits the current children plus still-exiting "ghost"
        // children (kept mounted until the exits they play finish or their Motions leave the tree), then plays
        // enter / exit / stagger on each keyed child's <em>anchor</em> (its first emitted element), and a
        // removed child's exit on the descendant Motions CollectDescendantExits finds as well — element create
        // / patch / remove / reorder are handled by the surrounding general-commit machinery (CommitLeaf /
        // FinalizeGeneralCommit), matched by key. Exit is reconcile-driven: when a child's last exit completes,
        // the key is flagged and the boundary re-rendered; the next render stops emitting that child so the
        // diff removes its leaves (no out-of-band DOM mutation that would shift sibling slots).

        // Everything one expansion pass writes as it walks its entries, in one place so a PlayExit
        // completion — which can fire either synchronously (see the completion comment in
        // ExpandAnimatePresenceInline) or long after this pass's own stack frames are gone — always observes
        // the same mutable cell. Must be a reference type: C# forbids a lambda from capturing a ref
        // parameter, so none of this can be threaded through the entry walkers as `ref`.
        private sealed class PresencePassTally
        {
            // Stagger ordinals: exits count only the ghosts that actually animate, enters count every child
            // emitted, so the two advance independently.
            public int ExitIndex;
            public int VisualIndex;
            public int AnimatedExitCount;
        }

        // One AnimatePresence boundary's expansion, as every per-entry step of it sees it: where the walk
        // emits, which boundary state it reconciles against, the three key sets the plan was built from, the
        // two flags decided once for the whole pass, and the tally the entries write to. Taken by `in` — a
        // pass runs per reconcile of a presence boundary, so bundling it must not allocate.
        private readonly struct PresenceExpansion
        {
            // A new-side walk, so its Commit is set: ReconcileGeneral starts every one, and the one caller of
            // ExpandInlineForReconcile walks the old side.
            internal InlineWalk Walk { get; init; }
            internal WalkPosition Position { get; init; }
            internal ReconcilerContext.PresenceBoundaryState State { get; init; }
            internal ComponentFiber? BoundaryFiber { get; init; }
            internal AnimatePresenceNode Presence { get; init; }
            internal List<(string key, VNode node)> PrevCommitted { get; init; }
            internal List<(string key, VNode node)> NextCommitted { get; init; }
            internal List<(string key, VNode node)> NewKeyed { get; init; }
            internal bool BlockEnters { get; init; }
            internal bool FirstRender { get; init; }
            internal PresencePassTally Tally { get; init; }
        }

        // Old side: reproduce the committed leaf composition (including exiting ghosts) so the diff's old
        // leaves match the live DOM. No state mutation, no animation.
        private void ReproduceCommittedPresence(
            InlineWalk walk,
            (ComponentFiber? boundary, HostInstance parent, long presenceKey) stateKey,
            WalkPosition presencePosition)
        {
            if (!_ctx.PresenceStates.TryGetValue(stateKey, out var oldState)) return;

            foreach (var (key, node) in oldState.Committed)
            {
                var site = new PresenceChildSite { Walk = walk, Position = presencePosition };
                EmitPresenceChildAsAnchor(in site, node, FiberNodeFactory.FindFirstMotionDescendant(node), key, out _, out _);
            }
        }

        // mode="wait": while any previously-committed child absent from the new children is still exiting, the
        // presence renders the exiting children alone, as Framer Motion does until their exits complete
        // (ExpandPresenceEnterEntry withholds the rest). The exit's completion already re-renders the boundary;
        // on that render no ghost remains, so the withheld children emit and enter. A key re-added mid-exit is
        // present, so it is not one of the exiting children; a removal with nothing to animate is.
        private static bool ShouldBlockPresenceEnters(
            AnimatePresenceNode presence,
            List<(string key, VNode node)> prevCommitted,
            HashSet<string> newKeySet,
            ReconcilerContext.PresenceBoundaryState state)
        {
            if (presence.Mode != AnimatePresenceMode.Wait) return false;

            foreach (var (key, _) in prevCommitted)
            {
                if (!newKeySet.Contains(key) && !state.ExitComplete.Contains(key)) return true;
            }
            return false;
        }

        // Committed emission order: the current children in new order, with each previously
        // committed key now absent spliced back at the index it held among its previous
        // siblings. An exiting child must hold its slot among unchanged neighbors for the
        // whole exit (only a popLayout-style mode pulls it out of flow); appending ghosts
        // after every current child instead yanked a non-last exiting item behind its later
        // siblings — and physically reordered the DOM — the instant its exit began.
        // Finished ghosts are dropped by the per-entry walk over the result.
        private static void BuildPresenceEmissionPlan(
            List<(string key, VNode node)> newKeyed,
            List<(string key, VNode node)> prevCommitted,
            HashSet<string> newKeySet,
            List<(string key, VNode node)> plan)
        {
            foreach (var entry in newKeyed) plan.Add(entry);
            var previousIndex = 0;
            foreach (var (key, node) in prevCommitted)
            {
                if (!newKeySet.Contains(key))
                {
                    plan.Insert(previousIndex < plan.Count ? previousIndex : plan.Count, (key, node));
                }
                previousIndex++;
            }
        }

        // staggerDirection sweeps last-to-first over the children that actually animate-exit this render (a
        // no-op for the default forward direction, but needed to reverse), so the total has to be known
        // before the first exit is dispatched.
        private int CountAnimatedExits(
            List<(string key, VNode node)> prevCommitted,
            HashSet<string> newKeySet,
            ReconcilerContext.PresenceBoundaryState state,
            bool staggers)
        {
            var exitCount = 0;
            foreach (var (key, node) in prevCommitted)
            {
                if (newKeySet.Contains(key) || state.ExitComplete.Contains(key)) continue;
                if (RemovalPlaysExit(state, key, node, staggers))
                {
                    exitCount++;
                }
            }
            return exitCount;
        }

        private void ExpandAnimatePresenceInline(
            InlineWalk walk,
            AnimatePresenceNode presence,
            WalkPosition position,
            int nodeIndex)
        {
            var parent = walk.Parent;
            var commit = walk.Commit;
            var boundaryFiber = _ctx.FiberStack.Current;
            var presencePosition = FiberKeying.Presence(position, presence.Key, nodeIndex);
            // Parent is part of the key so an AnimatePresence nested inside a real element does not collide
            // with an outer one at the same fiber and index. See ReconcilerContext.PresenceStates.
            var stateKey = (boundaryFiber, parent, presencePosition.SlotPath);

            if (!walk.IsNewSide)
            {
                _ctx.MarkPresenceReproduced(stateKey);
                ReproduceCommittedPresence(walk, stateKey, presencePosition);
                return;
            }

            var firstRender = !_ctx.PresenceStates.TryGetValue(stateKey, out var state);
            if (firstRender)
            {
                state = _ctx.RegisterPresenceState(stateKey);
            }
            ReconcilerContext.KeepForDiscard(state!);
            if (!_ctx.CurrentPortalPlaceholder.IsNone)
            {
                _ctx.SetPresenceOwningPortal(state!, _ctx.CurrentPortalPlaceholder);
            }

            // Every child counts as removed while the enclosing child is leaving, so each takes the ghost path below.
            var leaving = ReadEnclosingPresence(state!, presence, walk.Parent, commit != null);
            var givenKeyed = FiberNodeFactory.BuildKeyedMapCopy(_ctx.BufferPool, presence.Children);
            var newKeyed = leaving ? _ctx.BufferPool.RentKeyedList() : givenKeyed;
            var newKeySet = _ctx.BufferPool.RentPresenceKeySet();
            var prevCommitted = _ctx.BufferPool.RentKeyedList();
            var nextCommitted = _ctx.BufferPool.RentKeyedList();
            var plan = _ctx.BufferPool.RentKeyedList();
            try
            {
                foreach (var entry in state.Committed) prevCommitted.Add(entry);
                foreach (var (key, _) in newKeyed) newKeySet.Add(key);
                // Presence is judged per key given, not per map key: a previous repeat whose key some child still
                // holds is not leaving, so it is dropped without an exit.
                foreach (var (key, node) in prevCommitted)
                {
                    if (node.Key is { } given && given != key && newKeySet.Contains(given)) newKeySet.Add(key);
                }

                var blockEnters = ShouldBlockPresenceEnters(presence, prevCommitted, newKeySet, state);
                BuildPresenceEmissionPlan(newKeyed, prevCommitted, newKeySet, plan);
                var exitCount = CountAnimatedExits(prevCommitted, newKeySet, state, presence.StaggersChildren);

                // An exit's completion callback normally runs long after this method has returned (a tween's
                // scheduled timeout, a spring's settled tick). A child's exit wait whose last slot is an inner
                // presence that stops propagating inside this pass's re-emission of that child completes from inside
                // the expansion
                // (AnimatePresencePropagateTests.Given_PropagateTurnedOffThenOnMidExit_When_TheInnerPresenceIsWaitedOn_Then_TheOuterChildLeavesOnce),
                // and so does a play that completes inside its PlayExit call where no pass is recording the start.
                // Either reaches the completion before this pass has finished building nextCommitted for every
                // other key and before its own state.ExitComplete.Clear() further down. Running such a
                // completion's bookkeeping immediately would have that same Clear() wipe the ExitComplete entry
                // it just added, so the re-render it schedules finds the ghost "not complete" again, replays
                // PlayExit, and repeats forever. state.Expanding tracks whether this pass is under way; a
                // completion that fires meanwhile is queued on the state and, once the pass's bookkeeping has
                // run, staged to settle after this walk's commit, as Framer Motion settles an exit whose value it
                // cannot animate: its promise resolves with nothing to wait on (ExitSettlePhase). A start the
                // commit runs stages its own (DispatchPresenceExits). A genuinely async completion finds Expanding
                // already false and runs immediately, unchanged.
                state.Expanding = true;
                var tally = new PresencePassTally { AnimatedExitCount = exitCount };
                var pass = new PresenceExpansion
                {
                    Walk = walk,
                    Position = presencePosition,
                    State = state,
                    BoundaryFiber = boundaryFiber,
                    Presence = presence,
                    PrevCommitted = prevCommitted,
                    NextCommitted = nextCommitted,
                    NewKeyed = newKeyed,
                    BlockEnters = blockEnters,
                    FirstRender = firstRender,
                    Tally = tally,
                };

                foreach (var (key, node) in plan)
                {
                    if (!newKeySet.Contains(key))
                    {
                        ExpandPresenceGhostEntry(in pass, key, node);
                        continue;
                    }

                    ExpandPresenceEnterEntry(in pass, key, node);
                }

                if (commit != null)
                {
                    if (leaving && !firstRender) MountNewChildrenLeaving(in pass, givenKeyed);
                    RecordGivenKeys(state, givenKeyed);
                }

                // 3) Commit the new composition for the next old-side reproduction. Exit-complete keys were
                //    not re-emitted this render (their leaves are being removed), so drop them.
                state.Committed.Clear();
                foreach (var entry in nextCommitted) state.Committed.Add(entry);
                state.Node = presence;
                state.ExitComplete.Clear();

                // This pass's own bookkeeping has settled — a completion queued above is staged now, so its
                // ExitComplete.Add lands after the Clear() just above.
                state.Expanding = false;
                if (state.DeferredCompletions is { } deferred)
                {
                    state.DeferredCompletions = null;
                    foreach (var (key, settle) in deferred)
                    {
                        // A completion fired while this presence expanded: an exit that resolved without animating.
                        var pending = new ReconcilerContext.PendingSettle(settle, ReconcilerContext.ExitSettlePhase.Promise);
                        state.PendingSettles[key] = pending;
                        StagePendingSettle(state, pass.Walk.Commit!, boundaryFiber, key, pending);
                    }
                }

                // Marked here rather than beside stateKey above, so an expansion that unwound is not
                // counted as having rendered this presence again.
                _ctx.MarkPresenceReRendered(stateKey);
            }
            finally
            {
                state!.Expanding = false;
                if (!ReferenceEquals(newKeyed, givenKeyed)) _ctx.BufferPool.Return(givenKeyed);
                _ctx.BufferPool.Return(newKeyed);
                _ctx.BufferPool.ReturnPresenceKeySet(newKeySet);
                _ctx.BufferPool.Return(prevCommitted);
                _ctx.BufferPool.Return(nextCommitted);
                _ctx.BufferPool.Return(plan);
            }
        }

        // The keys the expansion was given, kept to tell a key added since the last one.
        private static void RecordGivenKeys(
            ReconcilerContext.PresenceBoundaryState state, List<(string key, VNode node)> given)
        {
            state.PropKeys.Clear();
            foreach (var (key, _) in given) state.PropKeys.Add(key);
        }

        // A key given to this presence since its last expansion, while its enclosing child is leaving, mounts as
        // Framer's PresenceChild mounts it: not present, so already leaving.
        private void MountNewChildrenLeaving(in PresenceExpansion pass, List<(string key, VNode node)> given)
        {
            foreach (var (key, node) in given)
            {
                if (pass.State.PropKeys.Contains(key) || PresenceContainsKey(pass.PrevCommitted, key)) continue;
                MountChildLeaving(in pass, key, node);
            }
        }

        // The child mounts at its initial pose with no enter, and plays its exit from there as a ghost does, so it
        // counts in the enclosing child's wait while the presence's exits are running. A child that places nothing
        // mounts all the same, effects and all, as Framer's PresenceChild mounts it with isPresent false.
        private void MountChildLeaving(in PresenceExpansion pass, string key, VNode node)
        {
            var state = pass.State;
            var motion = FiberNodeFactory.FindFirstMotionDescendant(node);
            var site = new PresenceChildSite
            {
                Walk = pass.Walk, Position = pass.Position, State = state, Absent = true, SuppressInitial = true,
                MountsLeaving = true,
            };
            var anchor = EmitPresenceChildAsAnchor(in site, node, motion, key, out var motionElement, out _);
            state.LeavingMounts.Add(key);
            if (!motionElement.IsNone) state.MotionElements[key] = motionElement;
            state.Exiting.Add(key);
            pass.NextCommitted.Add((key, node));
            if (anchor.IsNone)
            {
                SettlePlacingNothing(in pass, key);
                return;
            }
            state.ExitAnchors[key] = anchor;
            if (StartPresenceExit(in pass, key, node, anchor, motionElement, motion)) pass.Tally.ExitIndex++;
        }

        // Framer's usePresence(propagate): whether the enclosing presence's keyed child this presence sits in is
        // leaving, in which case it treats every child of its own as not present. The emission around this
        // expansion says so itself. A presence mounted in a render of its own has none around it, and takes the
        // child its host element sits in, else the one its fiber or an ancestor fiber was last expanded inside;
        // a re-render later on reads what was last recorded. Without propagate the enclosing child is not
        // consulted, and a slot held in its exit wait is given up, as Framer unregisters when subscribe turns
        // false. Records are written only by a committing expansion.
        private bool ReadEnclosingPresence(
            ReconcilerContext.PresenceBoundaryState state,
            AnimatePresenceNode presence,
            HostInstance host,
            bool commits)
        {
            var emitting = _ctx.EnclosingPresenceChild;
            if (!emitting.HasValue && presence.Propagate && state.Enclosing == null && !host.IsNone)
            {
                emitting = NearestPresenceChild(_ctx.PresenceChildOf(host), FiberPresenceChild());
            }
            var leaving = presence.Propagate
                && (emitting.HasValue
                    ? !emitting.Value.IsPresent
                    : state.Enclosing != null && state.Enclosing.IsLeaving(state.EnclosingKey!));
            if (!commits) return leaving;

            if (emitting.HasValue)
            {
                state.Enclosing = emitting.Value.State;
                state.EnclosingKey = emitting.Value.Key;
            }
            state.Propagate = presence.Propagate;
            state.ExitedForEnclosing = leaving;
            if (!presence.Propagate) state.Registration?.Complete();
            return leaving;
        }

        // Of the child the host element sits in and the one the fiber was last expanded inside, the one nested in the
        // other: a fiber record naming a child below the host's is the nearer, and anything else leaves the host's.
        private static ReconcilerContext.PresenceChildContext? NearestPresenceChild(
            ReconcilerContext.PresenceChildContext? byHost,
            ReconcilerContext.PresenceChildContext? byFiber)
        {
            if (!byHost.HasValue || !byFiber.HasValue) return byHost ?? byFiber;
            for (var state = byFiber.Value.State; state != null; state = state.Enclosing)
            {
                if (ReferenceEquals(state.Enclosing, byHost.Value.State) && state.EnclosingKey == byHost.Value.Key)
                {
                    return byFiber;
                }
            }
            return byHost;
        }

        // The presence child the current fiber, else the nearest ancestor fiber that has one, was last expanded inside.
        private ReconcilerContext.PresenceChildContext? FiberPresenceChild()
        {
            for (var fiber = _ctx.FiberStack.Current; fiber != null; fiber = fiber.Parent)
            {
                if (fiber.EnclosingPresence != null)
                {
                    return new ReconcilerContext.PresenceChildContext(
                        fiber.EnclosingPresence, fiber.EnclosingPresenceKey!,
                        !fiber.EnclosingPresence.IsLeaving(fiber.EnclosingPresenceKey!));
                }
            }
            return null;
        }

        // Ghost branch of the per-plan-entry walk: a previously-committed key now absent from the new
        // children, spliced into the plan at its old position (see ExpandAnimatePresenceInline). A finished
        // exit is dropped (not emitted → the diff removes its leaves); otherwise the child stays mounted in its
        // old slot and its exit is started once, even when that exit has nothing to animate.
        private void ExpandPresenceGhostEntry(in PresenceExpansion pass, string key, VNode node)
        {
            var walk = pass.Walk;
            var state = pass.State;
            var commit = walk.Commit;
            // Once removed, a key coming back, mid-exit or later, is not the child Framer's PresenceChild held
            // initial: false for.
            state.InitialBlocked.Remove(key);
            if (state.ExitComplete.Contains(key))
            {
                DropExitedGhost(in pass, key, node);
                return;
            }

            var ghostMotionNode = FiberNodeFactory.FindFirstMotionDescendant(node);
            var site = new PresenceChildSite
            {
                Walk = walk, Position = pass.Position, State = state, Absent = true,
                MountsLeaving = state.LeavingMounts.Contains(key),
            };
            var ghostAnchor = EmitPresenceChildAsAnchor(in site, node, ghostMotionNode, key, out var ghostMotionElement, out _);
            // A ghost reproduces the SAME committed node on both diff sides, so the patch that
            // would re-record the Motion's element bails on reference equality — fall back to
            // the per-key memo the live emissions kept (see PresenceBoundaryState.MotionElements).
            if (commit != null)
            {
                if (!ghostMotionElement.IsNone) state.MotionElements[key!] = ghostMotionElement;
                else state.MotionElements.TryGetValue(key!, out ghostMotionElement);
            }

            // Track the live ghost anchor so the drop path (exit complete) can dispose the subtree
            // fibers under it — see DisposeExitedGhostFibers.
            if (commit != null && !ghostAnchor.IsNone) state.ExitAnchors[key] = ghostAnchor;

            if (commit != null && state.Exiting.Add(key))
            {
                if (!ghostAnchor.IsNone)
                {
                    // The stagger ordinal counts only the exits that animate, as CountAnimatedExits does.
                    if (StartPresenceExit(in pass, key, node, ghostAnchor, ghostMotionElement, ghostMotionNode))
                    {
                        pass.Tally.ExitIndex++;
                    }
                }
                else
                {
                    SettlePlacingNothing(in pass, key);
                }
            }
            else if (commit != null)
            {
                RestagePendingSettle(in pass, key);
            }

            pass.NextCommitted.Add((key, node));
        }

        // StartPresenceExit needs the anchor a child that placed nothing lacks; its exit settles as one with nothing
        // to animate does.
        private void SettlePlacingNothing(in PresenceExpansion pass, string key)
        {
            var state = pass.State;
            var presence = pass.Presence;
            var boundary = pass.BoundaryFiber;
            SettleAfterTheRemovingCommit(in pass, key, () => CompletePresenceExit(
                    state, key, boundary, presence.OnExitComplete, HoldsAMotion(state, key)),
                QuietExitPhase(state, key));
        }

        // Framer Motion completes an exit that animates nothing after the commit that removed the child, never
        // inside it: PresenceChild's effect for a child holding no motion component, the exit's promise for one
        // that does. So the child stays on screen for that commit and leaves on the render the completion asks
        // for. The walk's commit takes the completion back where its removals never run (StagePendingSettle).
        private void SettleAfterTheRemovingCommit(
            in PresenceExpansion pass, string key, Action settle, ReconcilerContext.ExitSettlePhase phase)
        {
            var pending = new ReconcilerContext.PendingSettle(settle, phase);
            pass.State.PendingSettles[key] = pending;
            StagePendingSettle(pass.State, pass.Walk.Commit!, pass.BoundaryFiber, key, pending);
        }

        // Where the walk's removals never run, the settle waits for the next walk to stage it again rather than the
        // exit starting over: a restarted exit would pin a PopLayout child and relegate its layoutIds a second time.
        // A settle two walks staged runs once, since whichever runs first takes it.
        private void StagePendingSettle(
            ReconcilerContext.PresenceBoundaryState state,
            GeneralCommitState commit,
            ComponentFiber? boundary,
            string key,
            ReconcilerContext.PendingSettle pending)
            => _ctx.CompleteAfterTheRemovals(() =>
            {
                // A key that came back and left again before the flush is another exit, which this one must not settle.
                if (!TakeIfStillPending(state, key, pending)) return;
                pending.Settle();
            }, boundary, removedBy: commit, pending.Phase);

        private static bool TakeIfStillPending(
            ReconcilerContext.PresenceBoundaryState state, string key, ReconcilerContext.PendingSettle pending)
            => ((ICollection<KeyValuePair<string, ReconcilerContext.PendingSettle>>)state.PendingSettles)
                .Remove(new KeyValuePair<string, ReconcilerContext.PendingSettle>(key, pending));

        // Every walk emitting the ghost while its settle is pending stages it, so one a walk that never committed took
        // back is staged again by the next.
        private void RestagePendingSettle(in PresenceExpansion pass, string key)
        {
            if (pass.State.PendingSettles.TryGetValue(key, out var pending))
            {
                StagePendingSettle(pass.State, pass.Walk.Commit!, pass.BoundaryFiber, key, pending);
            }
        }

        // A finished exit's ghost leaves the committed set and is not emitted, so the diff removes its leaves. A walk
        // whose removals never run puts back what this took, as the next walk reproduces the leaves still on screen
        // from it and drops the ghost then.
        private void DropExitedGhost(in PresenceExpansion pass, string key, VNode node)
        {
            var state = pass.State;
            var commit = pass.Walk.Commit!;
            // Once the exit detached the ghost's element, the old-side reproduction can no longer
            // recurse into the ghost's subtree (the Motion's PreviousTree was cleared), so its
            // inline fibers escape the orphan sweep. Dispose them explicitly via the tracked anchor
            // before the diff removes the leaves — otherwise a same-key re-entry would re-pair the
            // undisposed fiber as a zombie whose local state updates no longer re-render. Only once the walk
            // commits: an abort leaves the leaves on screen, and the next walk drops them.
            DisposeGhostFibersOnceCommitted(commit, state, key);
            NotePresenceRemovalPutBack(commit, state, key, node);
            (commit.PutBackRemovals ??= new List<Action>()).Add(() => state.ExitComplete.Add(key));
            RemovePresenceCommittedEntry(state.Committed, key);
            // The key's leaves are leaving the DOM for good — its memoized Motion element
            // must retire with them, or a pooled element could be resurrected as a later
            // dispatch target.
            RetirePresenceKeyEntries(state, key);
        }

        // Whether key's child holds a V.Motion, its anchor or one below up to an inner presence's children, as any
        // Motion under Framer Motion's PresenceChild registers for its exit whether or not it animates. Reads the
        // elements as CollectDescendantExits does, which owns the roots and the Portals it follows.
        private bool HoldsAMotion(ReconcilerContext.PresenceBoundaryState state, string key)
        {
            if (state.ChildRoots.TryGetValue(key, out var roots))
            {
                foreach (var root in roots)
                {
                    var owned = ReferenceEquals(_ctx.PresenceChildRoots.GetValueOrDefault(root.Element()).Roots, roots);
                    if (owned && HoldsAMotionUnder(root, roots)) return true;
                }
            }
            return false;
        }

        private bool HoldsAMotionUnder(HostInstance element, List<HostInstance> roots)
        {
            if (WalkedAs(element, roots) is not { } walked) return false;
            if (_ctx.MotionNodes.ContainsKey(walked)) return true;
            foreach (var child in WalkedBelow(_ctx, walked))
            {
                if (HoldsAMotionUnder(child.AsInstance(), roots)) return true;
            }
            return false;
        }

        // The element a walk under a key's roots reads in element's place, null where it is another presence child's.
        private VisualElement? WalkedAs(HostInstance element, List<HostInstance> roots)
        {
            var walked = _ctx.HostConfig.SlotOwnerOf(element).Element();
            var owner = _ctx.PresenceChildRoots.GetValueOrDefault(walked).Roots;
            return owner != null && !ReferenceEquals(owner, roots) ? null : walked;
        }

        // What such a walk goes on to from walked, a Portal's own rows among it.
        internal static IEnumerable<VisualElement> WalkedBelow(ReconcilerContext ctx, VisualElement walked)
        {
            if (ctx.PortalState.TryGetValue(walked.AsInstance(), out var portal))
            {
                foreach (var row in ctx.ChildLists.RowsOf(portal.Container)) yield return row.Element();
                yield break;
            }
            for (var i = 0; i < ChildListWrites.HierarchyCount(walked); i++)
            {
                // A relocated element is reached through its placeholder, which the walk follows already.
                var child = ChildListWrites.HierarchyChild(walked, i);
                if (!FiberZLayerCoordinator.IsRelocatedReal(child)) yield return child;
            }
        }

        // Records what a removal of this walk is about to take from the presence's state, so a walk whose removals
        // never run gives the next walk the committed child it still has on screen. Each caller takes the entry out of
        // state.Committed before the walk records another removal, since the put-backs insert in reverse order: an
        // entry after this one, its index read with this one still listed, would go back one place too far.
        private static void NotePresenceRemovalPutBack(
            GeneralCommitState commit, ReconcilerContext.PresenceBoundaryState state, string key, VNode node)
        {
            var index = state.Committed.FindIndex(entry => entry.key == key);
            var records = new[]
            {
                KeepRecord(state.MotionElements, key),
                KeepRecord(state.ChildRoots, key),
                KeepRecord(state.ExitWaits, key),
                KeepRecord(state.LeavingMounts, key),
            };
            (commit.PutBackRemovals ??= new List<Action>()).Add(() =>
            {
                if (index >= 0)
                {
                    state.Committed.Insert(Math.Min(index, state.Committed.Count), (key, node));
                }
                foreach (var record in records) record();
            });
        }

        // Writes back what map held for key when this was taken, and nothing when it held none.
        private static Action KeepRecord<T>(Dictionary<string, T> map, string key)
            => map.TryGetValue(key, out var value) ? () => map[key] = value : static () => { };

        private static Action KeepRecord(HashSet<string> set, string key)
            => set.Contains(key) ? () => set.Add(key) : static () => { };

        // Whether removing key plays an exit at all: its anchor's, a descendant Motion's, or the removal of a
        // propagating presence inside it that still holds children, which is when Framer's inner presence
        // registers with the child and so settles it through its own exit path.
        private bool RemovalPlaysExit(ReconcilerContext.PresenceBoundaryState state, string key, VNode node,
            bool staggers)
        {
            var anchor = FiberNodeFactory.FindFirstMotionDescendant(node);
            return ExitPlays(anchor, state.MotionElements.GetValueOrDefault(key).ElementOrNull(), staggers)
                || CollectDescendantExits(state, key, anchor, into: null, staggers) > 0
                || PropagatingPresenceHoldsChildren(state, key);
        }

        private static bool IsPropagatingPresenceOf(
            ReconcilerContext.PresenceBoundaryState inner,
            ReconcilerContext.PresenceBoundaryState outer,
            string key)
            => inner.Propagate && ReferenceEquals(inner.Enclosing, outer) && inner.EnclosingKey == key;

        // Read before the removal's emission, which is what puts that presence's children through the ghost path.
        private bool PropagatingPresenceHoldsChildren(ReconcilerContext.PresenceBoundaryState outer, string key)
        {
            if (_ctx.PresenceStates.Count < 2) return false;
            foreach (var inner in _ctx.PresenceStates.Values)
            {
                if (IsPropagatingPresenceOf(inner, outer, key) && inner.Committed.Count > 0) return true;
            }
            return false;
        }

        // Whether the child being emitted is leaving and holds a propagating presence. Such a presence has to
        // expand again for the child to take its exits, so a container inside the child reconciles through the
        // expansion walk even when its nodes are the identical instances on both sides, which the flat diff
        // skips unread.
        internal bool EmitsLeavingChildHoldingPropagatingPresence()
        {
            var emitting = _ctx.EnclosingPresenceChild;
            if (emitting == null || emitting.Value.IsPresent || _ctx.PresenceStates.Count < 2) return false;
            foreach (var inner in _ctx.PresenceStates.Values)
            {
                if (IsPropagatingPresenceOf(inner, emitting.Value.State, emitting.Value.Key)) return true;
            }
            return false;
        }

        // The propagating presences inside key's child whose exits are running for its removal, the ones the
        // child's exit waits on. A presence that has not expanded for this removal, or has nothing left running,
        // holds nothing.
        private List<ReconcilerContext.PresenceBoundaryState>? PresencesRunningExitsUnder(
            ReconcilerContext.PresenceBoundaryState outer, string key)
        {
            List<ReconcilerContext.PresenceBoundaryState>? running = null;
            if (_ctx.PresenceStates.Count < 2) return running;
            foreach (var inner in _ctx.PresenceStates.Values)
            {
                if (IsPropagatingPresenceOf(inner, outer, key) && inner.ExitedForEnclosing && inner.Exiting.Count > 0)
                {
                    (running ??= new List<ReconcilerContext.PresenceBoundaryState>()).Add(inner);
                }
            }
            return running;
        }

        // Walks down from the elements key's last committing emission placed, through z-managed placeholders
        // and portals, and counts the Motions there, the anchor aside, whose exit plays — however deep, behind a
        // component, a memo or a Suspense, up to an inner presence's children — adding each one's exit to into
        // when it is given. The anchor's own exit is StartPresenceExit's, but its exit label and orchestration
        // still reach its descendants.
        private int CollectDescendantExits(
            ReconcilerContext.PresenceBoundaryState state,
            string key,
            MotionNode? anchor,
            List<ReconcilerContext.PresenceDescendantExit>? into,
            bool staggers,
            AnchorExitStart? anchorStart = null)
        {
            if (!state.ChildRoots.TryGetValue(key, out var roots)) return 0;
            var walk = new DescendantExitWalk { Roots = roots, Anchor = anchor, Into = into, AnchorStart = anchorStart, Staggers = staggers };
            var count = 0;
            foreach (var root in roots)
            {
                // A root the key no longer owns left the tree, and a pooled element can be serving another
                // mount by now.
                if (ReferenceEquals(_ctx.PresenceChildRoots.GetValueOrDefault(root.Element()).Roots, roots)
                    && !SuspenseHiddenElements.IsAtOrUnderHidden(root.Element()))
                {
                    count += CollectDescendantExitsUnder(root, null, null, in walk);
                }
            }
            return count;
        }

        // What every step of one CollectDescendantExits walk reads unchanged.
        private readonly struct DescendantExitWalk
        {
            internal List<HostInstance> Roots { get; init; }
            internal MotionNode? Anchor { get; init; }
            internal List<ReconcilerContext.PresenceDescendantExit>? Into { get; init; }

            // Where the walk leaves the second the anchor's own exit starts at, which it learns once the exits of
            // the Motions below the anchor have been collected.
            internal AnchorExitStart? AnchorStart { get; init; }

            // Whether the presence delays the exits of its children, which one of no duration waits out.
            internal bool Staggers { get; init; }
        }

        private sealed class AnchorExitStart
        {
            internal OrchestrationStart Start;
        }

        // inheritedExit is the exit label an ancestor Motion hands down and frame the orchestration an
        // ancestor's exit pose opened; CollectOwnExit says how a Motion reads and passes on each.
        private int CollectDescendantExitsUnder(
            HostInstance element,
            string? inheritedExit,
            MotionOrchestrationFrame? frame,
            in DescendantExitWalk walk)
        {
            element = _ctx.HostConfig.SlotOwnerOf(element);
            // React detaches a hidden child's ref, and motion.dev unmounts the Motion with it: it neither takes a slot nor
            // holds the removal.
            if (SuspenseHiddenElements.IsHiddenInTheWalk(element.Element())) return 0;
            // React unmounts the Motions a V.Activity hides from the variant tree above it.
            if (_ctx.HoldsAnActivity && HiddenActivities.Hide(element.Element().userData as ComponentFiber)) return 0;
            // The top of another presence child: an inner presence's, whose Motions are that presence's to exit.
            var owner = _ctx.PresenceChildRoots.GetValueOrDefault(element.Element()).Roots;
            if (owner != null && !ReferenceEquals(owner, walk.Roots))
            {
                return 0;
            }
            if (_ctx.PortalState.TryGetValue(element, out var portal))
            {
                return CollectPortalExits(portal, inheritedExit, frame, in walk);
            }

            var count = 0;
            var ambientFrame = frame;
            var own = default(OwnExit);
            if (_ctx.MotionNodes.TryGetValue(element.Element(), out var motion))
            {
                count += CollectOwnExit(element, motion, ref inheritedExit, ref frame, in walk, out own);
            }
            for (var i = 0; i < _ctx.ChildLists.HierarchyCount(element); i++)
            {
                // A relocated element is reached through its placeholder, which the walk follows already.
                var child = _ctx.ChildLists.HierarchyChild(element, i);
                if (FiberZLayerCoordinator.IsRelocatedReal(child.Element())) continue;
                count += CollectDescendantExitsUnder(child, inheritedExit, frame, in walk);
            }
            FinishOwnExit(in own, ambientFrame, frame, in walk);
            return count;
        }

        // What CollectOwnExit leaves for FinishOwnExit, which runs once the Motions below have been collected: the Motion,
        // the slot it claimed, where its exit sits in the walk's list (-1 when it adds none) and how long that exit
        // runs.
        private readonly struct OwnExit
        {
            internal MotionNode? Motion { get; init; }
            internal OrchestrationStart Claimed { get; init; }
            internal int EntryIndex { get; init; }
            internal OrchestrationSec SpanSec { get; init; }
        }

        // The half of a Motion's exit orchestration that follows the Motions below it: an exit that waits for them
        // (TransitionWhen.AfterChildren) starts once their exits have ended, and a variant child reports when its own
        // ends to the frame it claimed from.
        private static void FinishOwnExit(in OwnExit own, MotionOrchestrationFrame? ambientFrame,
            MotionOrchestrationFrame? ownFrame, in DescendantExitWalk walk)
        {
            if (own.Motion == null)
            {
                return;
            }
            var start = MotionOrchestrationWait.PlayStart(ownFrame, own.Claimed);
            if (own.EntryIndex >= 0)
            {
                walk.Into![own.EntryIndex] = walk.Into[own.EntryIndex] with { Start = start };
            }
            if (ReferenceEquals(own.Motion, walk.Anchor) && walk.AnchorStart != null)
            {
                walk.AnchorStart.Start = start;
            }
            if (MotionVariantResolver.IsVariantChild(own.Motion))
            {
                MotionOrchestrationWait.ReportEnd(ambientFrame, ownFrame,
                    own.EntryIndex >= 0 ? start.Sec + own.SpanSec : default);
            }
        }

        // A portal's children sit in its target, not under the placeholder the walk reached.
        private int CollectPortalExits(
            PortalRecord portal,
            string? inheritedExit,
            MotionOrchestrationFrame? frame,
            in DescendantExitWalk walk)
        {
            var count = 0;
            foreach (var row in _ctx.ChildLists.RowsOf(portal.Container))
            {
                count += CollectDescendantExitsUnder(row, inheritedExit, frame, in walk);
            }
            return count;
        }

        // One Motion's exit, returning 1 when it plays, and what it hands its descendants in place of
        // inheritedExit and frame. A Motion naming none of its labels exits to the inherited label, the way an
        // animate label propagates, and one naming any hands down only its own exit. A variant child claims the
        // frame's next slot, whether or not it plays an exit. own is what FinishOwnExit needs of it.
        private int CollectOwnExit(
            HostInstance element,
            MotionNode motion,
            ref string? inheritedExit,
            ref MotionOrchestrationFrame? frame,
            in DescendantExitWalk walk,
            out OwnExit own)
        {
            var label = MotionVariantResolver.IsControlling(motion) ? motion.Exit : inheritedExit;
            StyleTransitionConfig? exitTransition = null;
            StyleTransitionConfig? played = null;
            string? exitPoseClass = null;
            var claims = MotionVariantResolver.IsVariantChild(motion) && frame != null;
            var claimed = claims ? frame!.ClaimNextChildDelaySec() : default;
            var reportsEnd = frame is { TracksEnds: true };
            var plays = 0;
            var entryIndex = -1;
            if (label != null)
            {
                MotionVariant pose = default;
                var hasPose = motion.Variants != null && motion.Variants.TryGetValue(label, out pose);
                // A label naming no pose plays the classic exit when the Motion names it itself, as an
                // anchor's does; an inherited one names nothing this Motion can play.
                exitTransition = hasPose ? motion.PoseTransition(pose.Transition)
                    : motion.Exit != null ? motion.Transition : null;
                exitPoseClass = hasPose ? pose.ClassName : null;
                played = hasPose ? ExitFrom(element.Element(), exitTransition, exitPoseClass) : exitTransition;
                var unheld = DescendantExitPlays(played, element.Element(), hasPose, walk.Staggers);
                if (!ReferenceEquals(motion, walk.Anchor)
                    && (unheld || (walk.Into != null && DescendantExitPlays(played, element.Element(), hasPose, held: true))))
                {
                    plays = 1;
                    entryIndex = walk.Into?.Count ?? -1;
                    walk.Into?.Add(new ReconcilerContext.PresenceDescendantExit(element.Element(), played!,
                        RestoresResting: hasPose, OnlyHeld: !unheld));
                }
            }
            inheritedExit = label;
            var spanSec = default(OrchestrationSec);
            // A count reads no delay, so it opens no frame and measures no span.
            if (walk.Into != null)
            {
                var fromClasses = exitPoseClass != null && played != null ? played.ExitFromClasses
                    : V.ParseClassNames(RestingVariantClass(element.Element()));
                var toClasses = V.ParseClassNames(exitPoseClass);
                frame = FiberNodePatcher.ResolveChildOrchestration(motion, exitTransition,
                    childLabelChanged: label != null, frame, claimed, fromClasses, toClasses, element.ElementOrNull(),
                    _ctx.StyleAnimationScheduler);
                spanSec = reportsEnd && entryIndex >= 0 && exitTransition != null
                    ? MotionOrchestrationWait.HeldSec(exitTransition, fromClasses, toClasses, element.ElementOrNull(),
                        _ctx.StyleAnimationScheduler)
                    : default;
            }
            own = new OwnExit
            {
                Motion = motion, Claimed = claimed, EntryIndex = entryIndex, SpanSec = spanSec,
            };
            return plays;
        }

        // ExitBetween for the pose the element rests at now.
        private StyleTransitionConfig? ExitFrom(VisualElement element, StyleTransitionConfig? transition, string? exitClass)
        {
            if (transition == null) return null;
            using var themeScope = StyleThemeTokens.Use(_ctx, element);
            return ExitBetween(transition, element, RestingVariantClass(element), exitClass);
        }

        // The variant classes the element rests at now: its exit swaps from these.
        private string RestingVariantClass(VisualElement element)
            => _ctx.MotionAppliedClasses.TryGetValue(element, out var applied)
                ? string.Join(" ", applied.VariantClasses)
                : string.Empty;

        // Starts one ghost's exit animation: the enter cancellations and the PopLayout pin that must precede
        // it, then the reconcile-driven completion that flags the finished exit and re-renders the boundary.
        // Returns whether any exit plays.
        private bool StartPresenceExit(
            in PresenceExpansion pass,
            string key,
            VNode node,
            HostInstance ghostAnchor,
            HostInstance ghostMotionElement,
            MotionNode? ghostMotionNode)
        {
            var presence = pass.Presence;
            CancelEnterAheadOfThePatches(ghostAnchor);
            // A wrapped Motion's variant enter ran on its own element, not the anchor —
            // cancel there too (idempotent when both are the same element).
            if (!ghostMotionElement.IsNone && ghostMotionElement != ghostAnchor)
            {
                CancelEnterAheadOfThePatches(ghostMotionElement);
            }
            if (PopsOutOfFlow(presence, node))
            {
                var pinsGhost = ghostMotionElement == ghostAnchor || node is ElementNode;
                PinExitingGhost(pass.BoundaryFiber, ghostAnchor, pinsGhost);
            }
            var capturedKey = key;
            var capturedState = pass.State;
            var capturedBoundary = pass.BoundaryFiber;
            var capturedOnExitComplete = presence.OnExitComplete;
            // An exit that plays is a V.Motion's; DispatchPresenceExits says whether one does. A quiet exit reads the
            // child when it settles: the walk that staged it may have been aborted and its roots recorded again since.
            var playsAnExit = true;
            void RunExitComplete()
                => CompletePresenceExit(capturedState, capturedKey, capturedBoundary, capturedOnExitComplete,
                    playsAnExit || HoldsAMotion(capturedState, capturedKey));
            // The child is removed once its exits have played and each lead its layoutIds passed to has landed; the second
            // wait is the relegation's own, which is what counts those leads. A key coming back drops its landings (MotionLayoutIdDriver.Present), and a landing reported after its presence was
            // retired completes nothing.
            var waits = 2;
            void Settle()
            {
                if (--waits == 0) RunExitComplete();
            }
            var serial = _ctx.CleanupSerial;
            ChildListWrites.BeforeTheOps(() =>
            {
                if (!_ctx.CleanedSince(ghostAnchor, serial))
                {
                    waits += MotionLayoutIdDriver.Relegate(ghostAnchor.Element(), _ctx, () =>
                    {
                        if (_ctx.PresenceStates.ContainsValue(capturedState)) Settle();
                    });
                }
                Settle();
            });
            if (DispatchPresenceExits(in pass, key, ghostAnchor, ghostMotionElement, ghostMotionNode, Settle)) return true;
            playsAnExit = false;
            return false;
        }

        private void CancelEnterAheadOfThePatches(HostInstance element)
        {
            var serial = _ctx.CleanupSerial;
            ChildListWrites.BeforeTheOps(() =>
            {
                if (!_ctx.CleanedSince(element, serial)) _ctx.StyleAnimationScheduler.CancelEnter(element.Element(), runsOn: true);
            });
        }

        // Measures where the ghost stands and queues the pin there; an anchor with no finite layout exits in flow.
        private void PinExitingGhost(ComponentFiber? boundary, HostInstance ghostAnchor, bool pinsGhost)
        {
            if (!PresencePopLayoutPin.TryMeasure(ghostAnchor.Element(), out var pinned)) return;
            _ctx.HostCommit.WritePresence(boundary, ghostAnchor, () =>
            {
                _ctx.StyleAnimationScheduler.GiveUp(ClipPathLayoutBox.InnerOf(ghostAnchor.Element()), PresencePopLayoutPin.Longhands);
                PresencePopLayoutPin.Pin(ghostAnchor.Element(), pinned);
                if (pinsGhost) FiberZLayerCoordinator.PinGhost(_ctx, ghostAnchor.Element());
            });
        }

        // Reconcile-driven removal: flag the finished exit and re-render the boundary; the next render stops
        // emitting this child and the diff removes its leaves.
        private void CompletePresenceExit(
            ReconcilerContext.PresenceBoundaryState state,
            string key,
            ComponentFiber? boundary,
            Action? onExitComplete,
            bool fromAMotion)
        {
            if (_ctx.WaitsForTheParkedPass(state,
                () => CompletePresenceExit(state, key, boundary, onExitComplete, fromAMotion))) return;
            // A key no longer exiting had its exit ended without completing: cancelled by its return, or withheld
            // under mode="wait" with the exit still running.
            if (!state.Exiting.Remove(key)) return;
            state.ExitComplete.Add(key);
            // A disposed boundary has no ghost left to drop, and ScheduleRerender has no disposed guard of its own
            // (unlike the public RequestRenderFromHook), so scheduling would pin a
            // disposed fiber dirty in the batch scheduler forever. A presence with no boundary fiber was expanded by
            // a Reconciler.Reconcile call made outside every component render, and the caller's next one drops the
            // ghost.
            if (boundary != null && !boundary.IsDisposed)
            {
                // The boundary's own hook inputs are unchanged (the exit finished out of band,
                // not via a state update), so an auto-memoized boundary would return its cached
                // VNode and the reconciler would bail — the AnimatePresence would never re-expand
                // and the finished ghost would linger forever. Invalidate the memo so the
                // re-render re-walks the children and the ghost-drop runs, mirroring the Suspense
                // reveal path (InvalidateMemoCache + FiberWorkLoop.RequestRenderFromHook).
                boundary.InvalidateMemoCache();
                FiberWorkLoop.ScheduleRerender(boundary, FiberUpdatePriority.Normal);
            }
            // onExitComplete completes once the exiting set drains (the last in-flight exit finished), after
            // the re-render that drops the ghosts is asked for, as Framer Motion's AnimatePresence forces its
            // render before calling it. An exit ended without completing returned above, so it never triggers it.
            if (state.Exiting.Count == 0)
            {
                // Framer's safeToRemove, which runs ahead of the presence's own onExitComplete.
                state.Registration?.Complete();
                _ctx.CompleteExitAfterThePass(onExitComplete, boundary, fromAMotion);
            }
        }

        // Plays one ghost's exits — its anchor's and its descendants' — under one wait that runs
        // runExitComplete once the last has completed or left the tree. Returns whether any exit plays.
        private bool DispatchPresenceExits(
            in PresenceExpansion pass,
            string key,
            HostInstance ghostAnchor,
            HostInstance ghostMotionElement,
            MotionNode? ghostMotionNode,
            Action runExitComplete)
        {
            var tally = pass.Tally;
            var state = pass.State;
            // `exit`: when the resolved Motion declares an exit variant label, animate from the
            // resting variants[animate] to variants[exit]; otherwise use the transition's
            // ExitFrom/ExitTo. The variant swap targets the Motion's OWN element (where the
            // resting variant classes live), which for a wrapped Motion is not the anchor —
            // without a resolved element the variant path is unavailable and the classic,
            // anchor-targeted transition plays instead.
            // A child mounted already leaving rests at its initial pose, which is where its exit starts from.
            StyleTransitionConfig? variantExit = null;
            if (!ghostMotionElement.IsNone)
            {
                using var themeScope = StyleThemeTokens.Use(_ctx, ghostMotionElement.ElementOrNull());
                variantExit = TryResolveVariantExit(ghostMotionNode,
                    state.LeavingMounts.Contains(key) ? RestingVariantClass(ghostMotionElement.Element()) : null, ghostMotionElement);
            }
            var exitTransition = variantExit ?? ghostMotionNode?.Transition;
            var exitTarget = variantExit != null ? ghostMotionElement : ClassicTarget(ghostAnchor.Element(), ghostMotionElement.ElementOrNull()).AsInstance();
            // See the completion comment in ExpandAnimatePresenceInline: a completion that fires while this
            // presence is expanding, from inside one of the PlayExit calls below or from an inner presence settling
            // during an expansion of its own, is queued instead of run inline. One that fires from inside the start
            // below as the commit runs it (a play that animates nothing completes in its Play call) is staged as
            // those are: run inline it would settle ahead of that commit's layout effects.
            var starting = false;
            var walkCommit = pass.Walk.Commit;
            var boundaryFiber = pass.BoundaryFiber;
            void Settled()
            {
                if (state.Expanding) (state.DeferredCompletions ??= new()).Add((key, runExitComplete));
                else if (starting && walkCommit != null)
                {
                    var pending = new ReconcilerContext.PendingSettle(runExitComplete,
                        ReconcilerContext.ExitSettlePhase.Promise);
                    state.PendingSettles[key] = pending;
                    StagePendingSettle(state, walkCommit, boundaryFiber, key, pending);
                }
                else runExitComplete();
            }

            var staggers = pass.Presence.StaggersChildren;
            var descendants = new List<ReconcilerContext.PresenceDescendantExit>();
            var anchorStart = new AnchorExitStart();
            CollectDescendantExits(state, key, ghostMotionNode, descendants, staggers, anchorStart);
            var inners = PresencesRunningExitsUnder(state, key);
            var anchorPlays = AnchorExitPlays(ghostMotionNode, ghostMotionElement.ElementOrNull(), descendants, staggers,
                anchorStart.Start, besideInners: inners != null);
            if (PlaysNoExit(in pass, anchorPlays || descendants.Count > 0 || inners != null))
            {
                SettleAfterTheRemovingCommit(in pass, key, Settled, QuietExitPhase(state, key));
                return false;
            }

            ReconcilerContext.PresenceExitWait? wait = null;
            // Every exit is counted before the first play starts, so a completion one of them fires
            // synchronously cannot settle the wait while the rest are still to start.
            var exitWait = new ReconcilerContext.PresenceExitWait(anchorPlays, descendants, inners, Settled,
                tornDown => SettleExitWaitByTeardown(state, wait!, ghostAnchor, runExitComplete, tornDown.AsInstance()))
            {
                AnchorExit = variantExit,
            };
            wait = exitWait;
            state.ExitWaits[key] = exitWait;
            foreach (var exit in descendants)
            {
                CancelEnterAheadOfThePatches(exit.Element.AsInstance());
                _ctx.PresenceDescendantExitWaits[exit.Element] = exitWait;
            }

            var staggerSec = pass.Presence.StaggerDelaySec(tally.ExitIndex, tally.AnimatedExitCount);
            // A spring or bezier exit reads the element's inline translate as PlayExit starts it and holds an axis
            // neither pose names there, so PlayExit lands a hold on this element itself. A tween exit writes its
            // transition in PlayExit, so a hold landed after moves on it where the exit plays on this element, as the
            // resting USS classes the enter's cancel put back do. The hold lands whether or not the anchor plays an exit,
            // since the enter StartPresenceExit cancelled never reaches the swap that would release it, and the
            // descendants' holds land on the same terms.
            var landsInExit = LandsInExit(exitTransition, anchorPlays, onElement: exitTarget == ghostMotionElement);
            var landsBeforeExit = LandsBeforeExit(exitTransition, landsInExit);
            var landsAfterExit = landsBeforeExit ? default : ghostMotionElement;
            _ctx.HostCommit.WritePresence(boundaryFiber, exitTarget, () =>
            {
                starting = true;
                try
                {
                    if (landsBeforeExit && !ghostMotionElement.IsNone)
                    {
                        _patcher.LandInlineHold(ghostMotionElement.Element());
                    }
                    if (anchorPlays)
                    {
                        var onExitSwap = variantExit != null
                            ? _patcher.PlanInlineExit(ghostMotionElement.Element(), ghostMotionNode!.ClassNames, variantExit.ExitFromClasses,
                                variantExit.ExitToClasses)
                            : null;
                        // For a variant exit the From classes ARE the resting variants[animate]; if this exit is
                        // cancelled (the key is re-added before it finishes) the element must return to that resting
                        // variant rather than be left without it (interrupt handling).
                        _ctx.StyleAnimationScheduler.PlayExit(exitTarget.ElementOrNull(), exitTransition, exitWait.CompleteAnchor,
                            restoreFromOnCancel: variantExit != null, additionalDelaySec: staggerSec + anchorStart.Start.SlotSec,
                            onSwap: onExitSwap, waitSec: anchorStart.Start.WaitSec,
                            landInline: _patcher.TakeInlineHold(exitTarget.Element(), landsInExit));
                    }
                    if (!landsAfterExit.IsNone)
                    {
                        _patcher.LandInlineHold(landsAfterExit.Element());
                    }
                    foreach (var exit in descendants)
                    {
                        PlayDescendantExit(exit, exitWait, staggerSec);
                    }
                }
                finally
                {
                    starting = false;
                }
            });
            return true;
        }

        // Whether a child's anchor plays an exit. An exit that lands at once plays behind a wait or beside another of the
        // child's, as motion.dev sets its values there and then; where nothing of the child plays, descendants is emptied.
        private bool AnchorExitPlays(MotionNode? motion, VisualElement? element,
            List<ReconcilerContext.PresenceDescendantExit> descendants, bool staggers, float startSec, bool besideInners)
        {
            var plays = ExitPlays(motion, element, staggers || startSec != 0f);
            if (plays || besideInners || descendants.Exists(static exit => !exit.OnlyHeld || exit.Start != 0f))
            {
                return plays || ExitPlays(motion, element, held: true);
            }
            descendants.Clear();
            return false;
        }

        // Framer Motion plays no exit in a hidden Activity either, but keeps the child, which enters again at the show.
        private static bool PlaysNoExit(in PresenceExpansion pass, bool plays)
            => !plays || HiddenActivities.Hide(pass.BoundaryFiber);

        private static bool LandsInExit(StyleTransitionConfig? exit, bool plays, bool onElement)
            => plays && onElement && exit != null && !StyleAnimationScheduler.TweensOnSwap(exit);

        private static bool LandsBeforeExit(StyleTransitionConfig? exit, bool landsInExit)
            => !landsInExit && (exit == null || LandsInExit(exit, plays: true, onElement: true));

        // A torn-down descendant settles the wait from inside FiberElementCleaner, which unmounting the whole
        // presence reaches as well, and so does an inner presence retired while the wait holds a slot for it
        // (tornDown is null then, and ghostAnchor is the only element to read a panel from). Where an element has
        // a panel the settle waits for the next frame, so a key that comes back before it (ReleaseDescendantExits
        // drops the wait) completes nothing. A presence retired in between settles its exits itself
        // (ReconcilerContext.SettleExitsOf), which the wait allows because the deferred check has not spent it
        // (PresenceExitWait.TrySettle). With no panel the check runs at the teardown itself.
        private void SettleExitWaitByTeardown(
            ReconcilerContext.PresenceBoundaryState state,
            ReconcilerContext.PresenceExitWait wait,
            HostInstance ghostAnchor,
            Action runExitComplete,
            HostInstance tornDown)
        {
            void SettleIfStillExiting()
            {
                if (_ctx.WaitsForTheParkedPass(state, SettleIfStillExiting)) return;
                if (_ctx.PresenceStates.ContainsValue(state) && state.ExitWaits.ContainsValue(wait) && wait.TrySettle())
                {
                    runExitComplete();
                }
            }
            var tree = (!tornDown.IsNone ? PanelHostContent.TreeOf(tornDown.Element()) : null) ?? PanelHostContent.TreeOf(ghostAnchor.Element());
            if (tree != null) tree.schedule.Execute(SettleIfStillExiting);
            else SettleIfStillExiting();
        }

        // Lands the descendant's hold, and writes its exit pose's inline values at the swap, on the anchor's terms
        // (DispatchPresenceExits).
        private void PlayDescendantExit(ReconcilerContext.PresenceDescendantExit exit,
            ReconcilerContext.PresenceExitWait wait, float staggerSec)
        {
            var element = exit.Element;
            var landsInExit = LandsInExit(exit.Config, plays: true, onElement: true);
            var onExitSwap = exit.RestoresResting
                ? _patcher.PlanInlineExit(element, _ctx.MotionNodes.GetValueOrDefault(element)?.ClassNames,
                    exit.Config.ExitFromClasses, exit.Config.ExitToClasses)
                : null;
            _ctx.StyleAnimationScheduler.PlayExit(element, exit.Config, () => wait.CompleteDescendant(element),
                restoreFromOnCancel: exit.RestoresResting, additionalDelaySec: staggerSec + exit.Start.SlotSec,
                waitSec: exit.Start.WaitSec,
                onSwap: onExitSwap, landInline: _patcher.TakeInlineHold(element, landsInExit));
            if (!landsInExit)
            {
                _patcher.LandInlineHold(element);
            }
        }

        // Live branch of the per-plan-entry walk: the key is present in the new children (a genuine re-entry
        // whose exit was cancelled or already completed, or a first-time add). Emits the child, reconciles
        // exit/enter bookkeeping against its previous ghost state (if any), and dispatches its enter animation.
        private void ExpandPresenceEnterEntry(in PresenceExpansion pass, string key, VNode node)
        {
            var walk = pass.Walk;
            var state = pass.State;
            var presence = pass.Presence;
            var prevCommitted = pass.PrevCommitted;
            var commit = walk.Commit;
            // Under mode="wait" with exits in flight, Framer Motion renders the exiting children alone, so a present
            // child is withheld too: one already committed leaves now, and the render after the exits comes back
            // with it as a new child. The linear prevCommitted scan is bounded: wait-mode targets single-child
            // swaps, so prevCommitted holds ~1 entry.
            if (pass.BlockEnters)
            {
                if (PresenceContainsKey(prevCommitted, key)) WithholdCommittedChild(in pass, key);
                return;
            }

            // Resolved BEFORE emission (not just once): shared by the PopLayout restore below (it needs
            // the re-added node's OWN class list, not the ghost's pre-pin one), the enter dispatch
            // further down, and — via EmitPresenceChildAsAnchor — FiberNodeFactory's standalone-enter
            // gate, so CreateElement can tell this SAME node (which the dispatch below is about to
            // explicitly animate) apart from every OTHER Motion the emission below might create.
            var motion = FiberNodeFactory.FindFirstMotionDescendant(node);
            state.LeavingMounts.Remove(key);
            var restore = RestorePinnedReentry(in pass, key, node, motion);
            var site = LiveEntrySite(in pass, key);
            var anchor = EmitPresenceReentry(in site, (node, key), motion, restore, out var motionElement,
                out var anchorEmission);
            // Same memo discipline as the ghost path: record when this emission resolved the
            // element (create or genuine patch), fall back to the memo when a no-op re-render's
            // reference-equal patch bailed before recording.
            if (commit != null)
            {
                if (!motionElement.IsNone) state.MotionElements[key!] = motionElement;
                else state.MotionElements.TryGetValue(key!, out motionElement);
            }

            if (commit != null && !anchor.IsNone)
            {
                var wasExiting = state.Exiting.Remove(key);
                state.PendingSettles.Remove(key);
                var wasExitComplete = state.ExitComplete.Remove(key);
                if (wasExiting || wasExitComplete)
                {
                    RetireReplacedGhostNode(state, prevCommitted, key, node);
                }
                // The key is present again. If a completed exit's ghost was still awaiting its drop and the
                // re-entry mounted a FRESH element (the detached ghost can't be reproduced, so the new
                // anchor differs), its inline fibers escaped the orphan sweep exactly as on the normal drop
                // path — dispose them via the tracked anchor before re-pairing, else this same-render
                // re-entry resurrects them as a zombie. A cancel-exit instead reproduces the SAME still-
                // attached element (anchor == the stale one), so just drop the now-current reference.
                var freshReplacement =
                    state.ExitAnchors.TryGetValue(key, out var staleAnchor) && staleAnchor != anchor;
                if (freshReplacement)
                {
                    DisposeExitedGhostFibers(state, key);
                }
                else
                {
                    state.ExitAnchors.Remove(key!);
                }
                // A cancelled exit's reversal returns the same element to rest; a new one enters.
                var returning = new PresenceReturn(wasExiting && !anchorEmission.Created)
                {
                    Play = site.Returns?.Of(motionElement.ElementOrNull()),
                };
                if (wasExiting)
                {
                    // Behind the patches of this emission, whose classes a cancelled exit's reversal returns to.
                    _ctx.HostCommit.WritePresence(pass.BoundaryFiber, anchor, () =>
                    {
                        returning.Shown = _ctx.StyleAnimationScheduler.DrawnByExit(ClassicTarget(anchor.Element(), motionElement.ElementOrNull()));
                        CancelInterruptedPresenceExit(anchor, motionElement, motion, returning);
                    });
                    ChildListWrites.BeforeTheOps(() => MotionLayoutIdDriver.Present(anchor.Element(), _ctx));
                }
                else if (wasExitComplete)
                {
                    RestoreReentryNotQueued(pass.BoundaryFiber, restore, anchor, motionElement, motion);
                }
                if (wasExiting || wasExitComplete)
                {
                    ReleaseDescendantExits(pass.BoundaryFiber, state, key, site.Returns);
                }

                var isEnter = wasExiting || wasExitComplete || Remounted(anchorEmission, state, key)
                    || !PresenceContainsKey(prevCommitted, key);
                // The create path already played, or withheld, the enter of an anchor inheriting its labels.
                if (isEnter && !anchorEmission.EnterHandled)
                {
                    PlayPresenceEnter(in pass, motion, anchor, motionElement, returning, anchorEmission.EnterStart);
                }
            }

            pass.NextCommitted.Add((key, node));
            pass.Tally.VisualIndex++;
        }

        // A committed child mode="wait" does not render while exits run leaves as an unmounted one does, with no
        // exit of its own. Whatever exit it was still running ends with its elements, which the commit removes, so
        // nothing here cancels one: a walk whose removals never run puts the rest back, and the next walk reads an
        // exit that is still running.
        private void WithholdCommittedChild(in PresenceExpansion pass, string key)
        {
            var state = pass.State;
            var commit = pass.Walk.Commit!;
            var node = FindPresenceCommittedNode(pass.PrevCommitted, key)!;
            NotePresenceRemovalPutBack(commit, state, key, node);
            var wasExiting = state.Exiting.Remove(key);
            var wasExitComplete = state.ExitComplete.Remove(key);
            state.PendingSettles.Remove(key, out ReconcilerContext.PendingSettle? pending);
            var initialBlocked = state.InitialBlocked.Remove(key);
            (commit.PutBackRemovals ??= new List<Action>()).Add(() =>
            {
                if (wasExiting) state.Exiting.Add(key);
                if (wasExitComplete) state.ExitComplete.Add(key);
                if (initialBlocked) state.InitialBlocked.Add(key);
                if (pending != null) state.PendingSettles[key] = pending;
            });
            DisposeGhostFibersOnceCommitted(commit, state, key);
            RemovePresenceCommittedEntry(state.Committed, key);
            RetirePresenceKeyEntries(state, key);
        }

        // A live key whose anchor was created again under the same key — a type flip — remounts with an enter, as a
        // Framer PresenceChild's new child does, unless the key still withholds its first render's.
        private static bool Remounted(in AnchorEmission emission, ReconcilerContext.PresenceBoundaryState state, string key)
            => emission.Created && !state.InitialBlocked.Contains(key);

        // Where a live keyed child is emitted, and the stagger slot PlayPresenceEnter plays its enter in. A child
        // present at the first render under initial: false keeps withholding mount enters for as long as it
        // stays, as Framer's PresenceChild keeps the initial: false it was created with.
        private static PresenceChildSite LiveEntrySite(in PresenceExpansion pass, string key)
        {
            if (pass.FirstRender && !pass.Presence.Initial)
            {
                pass.State.InitialBlocked.Add(key);
            }
            return new PresenceChildSite
            {
                Walk = pass.Walk,
                Position = pass.Position,
                State = pass.State,
                SuppressInitial = pass.State.InitialBlocked.Contains(key),
                AnchorEnterDelaySec = pass.Presence.StaggerDelaySec(pass.Tally.VisualIndex, pass.NewKeyed.Count),
                Returns = pass.State.Exiting.Contains(key) && !HiddenActivities.Hide(pass.BoundaryFiber) ? new ReconcilerContext.PresenceReturnPlays() : null,
            };
        }

        // The re-entry replaces the ghost's node in the committed set. prevCommitted is a copy, so the caller's loop
        // over it is unaffected.
        private static void RetireReplacedGhostNode(
            ReconcilerContext.PresenceBoundaryState state,
            List<(string key, VNode node)> prevCommitted,
            string key,
            VNode node)
        {
            var ghostNode = FindPresenceCommittedNode(prevCommitted, key);
            if (ghostNode == null || ReferenceEquals(ghostNode, node)) return;

            RemovePresenceCommittedEntry(state.Committed, key);
        }

        // Returns a PopLayout ghost to the flow as its key comes back. Queued ahead of the re-added child's
        // emission, so the patches that emission records apply over what this writes.
        private PinnedRestore? RestorePinnedReentry(
            in PresenceExpansion pass, string key, VNode node, MotionNode? motion)
        {
            var state = pass.State;
            var completed = state.ExitComplete.Contains(key);
            if (pass.Walk.Commit == null || !(completed || state.Exiting.Contains(key))
                || !PopsOutOfFlow(pass.Presence, node))
            {
                return null;
            }
            // A ghost that left the tree is not the element this re-entry mounts.
            if (!state.ExitAnchors.TryGetValue(key, out var ghost)) return null;
            if (_ctx.ChildLists.ParentOf(ghost).IsNone) return null;
            var restore = new PinnedRestore(ghost);
            var classNames = (node as BaseElementNode)?.ClassNames;
            var motionElement = state.MotionElements.GetValueOrDefault(key);
            _ctx.HostCommit.WritePresence(pass.BoundaryFiber, ghost, () =>
            {
                if (restore.Abandoned) return;
                _ctx.StyleAnimationScheduler.CarryRunning(ghost.Element());
                FiberZLayerCoordinator.UnpinGhost(_ctx, ghost.Element());
                // The ghost's OWN class list, not motion's: the pin went on this keyed child's top-level element,
                // which for a Div wrapping a Motion (the z-managed shape) has a different class list.
                PresencePopLayoutPin.Restore(ghost.Element(), classNames);
                // Behind the restore, which clears slots a resting pose writes.
                if (completed) RestoreAfterCompletedPresenceExit(ghost, motionElement, motion);
            });
            return restore;
        }

        // A completed exit's re-entry that RestorePinnedReentry has not queued the restore of.
        private void RestoreReentryNotQueued(
            ComponentFiber? boundary, PinnedRestore? restore, HostInstance anchor, HostInstance motionElement, MotionNode? motion)
        {
            if (restore != null && restore.Ghost == anchor) return;
            _ctx.HostCommit.WritePresence(boundary, anchor,
                () => RestoreAfterCompletedPresenceExit(anchor, motionElement, motion));
        }

        private HostInstance EmitPresenceReentry(
            in PresenceChildSite site, (VNode Node, string Key) child, MotionNode? motion, PinnedRestore? restore,
            out HostInstance motionElement, out AnchorEmission anchorEmission)
        {
            try
            {
                return EmitPresenceChildAsAnchor(in site, child.Node, motion, child.Key, out motionElement, out anchorEmission);
            }
            catch
            {
                // A re-entry that unwinds leaves its ghost exiting, and pinned.
                if (restore != null) restore.Abandoned = true;
                throw;
            }
        }

        // A re-entry's half of the descendant exits StartPresenceExit started. A variant exit returns to the
        // resting pose the re-added child's reconcile recorded, as CancelInterruptedPresenceExit's does for the
        // anchor: one still playing through its cancel, one that completed by hand, since nothing is left to
        // cancel. Either way the resting inline values are written back over the exit's. A descendant that left
        // the tree is not touched.
        private void ReleaseDescendantExits(
            ComponentFiber? boundary, ReconcilerContext.PresenceBoundaryState state, string key,
            ReconcilerContext.PresenceReturnPlays? returns)
        {
            if (!state.ExitWaits.Remove(key, out var wait)) return;
            foreach (var registration in wait.Registrations) registration.Release();
            for (var i = 0; i < wait.Descendants.Count; i++)
            {
                var index = i;
                var element = wait.Descendants[i].Element;
                if (wait.StatusOf(i) == ReconcilerContext.PresenceExitWait.DescendantStatus.Gone) continue;
                _ctx.HostCommit.WritePresence(boundary, element.AsInstance(), () => ReleaseDescendantExit(boundary, wait, index, returns));
            }
        }

        private void ReleaseDescendantExit(ComponentFiber? boundary, ReconcilerContext.PresenceExitWait wait, int index,
            ReconcilerContext.PresenceReturnPlays? returns)
        {
            var exit = wait.Descendants[index];
            var element = exit.Element;
            var baseClasses = _ctx.MotionNodes.GetValueOrDefault(element)?.ClassNames;
            // Not where an exit started since holds the element.
            if (ReferenceEquals(_ctx.PresenceDescendantExitWaits.GetValueOrDefault(element), wait))
            {
                _ctx.PresenceDescendantExitWaits.Remove(element);
            }
            switch (wait.StatusOf(index))
            {
                case ReconcilerContext.PresenceExitWait.DescendantStatus.Gone:
                    break;
                case ReconcilerContext.PresenceExitWait.DescendantStatus.Playing:
                    var resting = _patcher.RestingClassSet(element, baseClasses);
                    _ctx.StyleAnimationScheduler.CancelExit(element, resting.VariantClasses, resting.Merged);
                    _patcher.RestoreInlineAfterExit(element, baseClasses);
                    PlayDescendantReturn(boundary, element, returns);
                    break;
                default:
                    StyleAnimationClassUtils.RemoveClasses(element, exit.Config.ExitToClasses, ctx: _ctx);
                    var restored = exit.RestoresResting
                        ? _patcher.RestingClassSet(element, baseClasses).VariantClasses
                        : Array.Empty<string>();
                    StyleAnimationClassUtils.AddClasses(element, restored, ctx: _ctx);
                    _patcher.RestoreInlineAfterExit(element, baseClasses);
                    PlayDescendantReturn(boundary, element, returns);
                    break;
            }
        }

        private void PlayDescendantReturn(ComponentFiber? boundary, VisualElement element,
            ReconcilerContext.PresenceReturnPlays? returns)
        {
            if (returns?.Of(element) is not { } play) return;
            _patcher.PlayReturn(element, play, _ctx.EnterCompletion(_ctx.MotionNodes[element], boundary));
        }

        // Everything the presence keeps per key besides its committed entry.
        private static void RetirePresenceKeyEntries(ReconcilerContext.PresenceBoundaryState state, string key)
        {
            state.MotionElements.Remove(key);
            state.ChildRoots.Remove(key);
            state.ExitWaits.Remove(key);
            state.LeavingMounts.Remove(key);
        }

        private void CancelInterruptedPresenceExit(
            HostInstance anchor,
            HostInstance motionElement,
            MotionNode? motion,
            PresenceReturn returning)
        {
            // The re-added node was reconciled onto the element before this runs, so the variant exit's cancel
            // restores the resting classes that reconcile recorded rather than the ones the exit started from.
            MotionAppliedClassSet? resting = !motionElement.IsNone
                ? _patcher.RestingClassSet(motionElement.Element(), motion?.ClassNames)
                : null;
            var anchorResting = anchor == motionElement ? resting : null;
            // The anchor's exit can have completed while the wait still holds for its descendants. Read before the
            // cancels below, after which no exit reads as pending either way.
            var scheduler = _ctx.StyleAnimationScheduler;
            var completed = motion != null && !scheduler.IsExiting(anchor.Element())
                && (motionElement.IsNone || !scheduler.IsExiting(motionElement.Element()));
            // Without a Motion of its own the key plays no exit on its anchor, and that anchor can be the element
            // of an inner presence's child that is exiting for its own reasons (the key rendering nothing but
            // that presence), which a cancel here would strand mid-exit.
            if (motion != null)
            {
                _ctx.StyleAnimationScheduler.CancelExit(anchor.Element(), anchorResting?.VariantClasses, anchorResting?.Merged);
            }
            // A wrapped Motion's variant exit ran on its own element, not the anchor — the
            // cancel (whose reversal restores the resting variant) must land there too.
            if (!motionElement.IsNone && motionElement != anchor)
            {
                _ctx.StyleAnimationScheduler.CancelExit(motionElement.Element(), resting?.VariantClasses, resting?.Merged);
            }
            if (!motionElement.IsNone)
            {
                _patcher.RestoreInlineAfterExit(motionElement.Element(), motion?.ClassNames);
            }
            if (completed) RestoreAfterCompletedPresenceExit(anchor, motionElement, motion);
            if (returning.Play is { } play)
            {
                _patcher.PlayReturn(motionElement.Element(), play, returning.OnComplete);
            }
        }

        // A COMPLETED exit's re-entry (the drop render was preempted, or the wait still held for descendants)
        // reproduces a still-attached element that nothing downstream un-parks: there is no pending animation left
        // to cancel, so a cancel restores nothing. Reverse the exit-time mutations here so the enter branches start
        // from the same state a fresh mount would.
        private void RestoreAfterCompletedPresenceExit(
            HostInstance anchor,
            HostInstance motionElement,
            MotionNode? motion)
        {
            using var themeScope = StyleThemeTokens.Use(_ctx, anchor.ElementOrNull());
            var completedExit = TryResolveVariantExit(motion, element: motionElement);
            if (completedExit == null)
            {
                // A completed classic exit leaves its to classes on the anchor it played on.
                if (motion?.Transition != null)
                {
                    StyleAnimationClassUtils.RemoveClasses(ClassicTarget(anchor.Element(), motionElement.ElementOrNull()), motion.Transition.ExitToClasses,
                        ctx: _ctx);
                }
                return;
            }
            if (motionElement.IsNone) return;

            // The completed swap left the element AT variants[exit] with the resting
            // variants[animate] stripped; the no-initial enter branch plays nothing
            // and the class diff cannot help (MotionAppliedClasses still records the
            // resting set as applied). Resolved from the RE-ADDED node's variants — the
            // ghost node is already retired, so the exact applied arrays are gone; a
            // re-add that also changed the variants map may leave the old exit class
            // behind, or skip this restoration entirely when the exit label no longer
            // resolves — the same staleness any heuristic over the new declaration has.
            StyleAnimationClassUtils.RemoveClasses(motionElement.Element(), completedExit.ExitToClasses, ctx: _ctx);
            StyleAnimationClassUtils.AddClasses(motionElement.Element(), completedExit.ExitFromClasses, ctx: _ctx);
            _patcher.RestoreInlineAfterExit(motionElement.Element(), motion?.ClassNames);
        }

        // A child back from an exit cancelled mid-way, and what that exit drew (DrawnByExit), read where the commit
        // cancels it.
        private sealed class PresenceReturn
        {
            internal PresenceReturn(bool interrupted) => Interrupted = interrupted;

            internal bool Interrupted { get; }
            internal MotionDrawnValues? Shown { get; set; }

            // The variant Motion's return from its exit pose, and what completes with it.
            internal FiberNodePatcher.ReturnPlay? Play { get; init; }
            internal Action? OnComplete { get; set; }
        }

        private void PlayPresenceEnter(
            in PresenceExpansion pass,
            MotionNode? motion,
            HostInstance anchor,
            HostInstance motionElement,
            PresenceReturn returning,
            OrchestrationStart start)
        {
            if (ResolveEnterTransition(motion) != null)
            {
                var presence = pass.Presence;
                // The Initial flag only suppresses the enter animation on the AnimatePresence's
                // very first mount; later additions always animate.
                if ((!pass.FirstRender || presence.Initial) && motion?.EnterOnMount != false
                    && !_ctx.ComponentContextStack.Get(MotionContext.EntersWithheld))
                {
                    DispatchPresenceEnter(in pass, motion, anchor, motionElement, returning, start);
                }
                else
                {
                    _ctx.CompleteEnterAfterThePass(motion, pass.BoundaryFiber);
                }
            }
        }

        // Contained so the emission or the pass end this runs inside keeps its bookkeeping, and uncaught as Framer
        // Motion's onAnimationComplete is, which a promise calls.
        internal static void InvokeEnterComplete(MotionNode motion)
        {
            try
            {
                motion.OnEnterComplete?.Invoke();
            }
            catch (Exception ex)
            {
                ComponentBoundarySearch.ReportUncaught(ex);
            }
        }

        // The routes ReconcilerContext.CompleteExitAfterThePass argues.
        internal static void InvokeExitComplete(Action onExitComplete, ComponentFiber? owner, bool fromAMotion)
        {
            try
            {
                onExitComplete();
            }
            catch (Exception ex)
            {
                if (fromAMotion) ComponentBoundarySearch.ReportUncaught(ex);
                else ComponentBoundarySearch.PropagateFromOwner(owner, ex);
            }
        }

        // A variant Motion (carrying variants and an animate label, its own or inherited) manages its resting state
        // through variant classes: variants[animate] is applied at mount and restored by CancelExit on an
        // exit-cancel. So it only ever plays a VARIANT enter (when an initial label resolves) and must NOT fall through to the classic
        // preset enter — the default StyleTransition.Fade would replay a fade-in on top of the resting variant
        // on every add / interrupt. The variant swap targets the Motion's OWN element (where those resting
        // classes live), which for a wrapped Motion is not the anchor; without a resolved element the variant
        // path is unavailable and the classic enter plays on the anchor.
        //
        // A cancelled exit reproduces the SAME still-attached element — not a first mount — so `initial` does
        // not reapply, which would re-seed the declared initial pose (a jump): the Motion goes from the pose its exit
        // showed to its animate one (PlayReturn). A classic enter does replay, without that jump (PlayEnter).
        private void DispatchPresenceEnter(
            in PresenceExpansion pass,
            MotionNode motion,
            HostInstance anchor,
            HostInstance motionElement,
            PresenceReturn returning,
            OrchestrationStart start)
        {
            // Resolved as FiberNodeFactory.ResolveMountEnter resolves them, so an anchor inheriting its labels from
            // the Motion above the presence is a variant Motion here too.
            var stack = _ctx.ComponentContextStack;
            var animateLabel = MotionVariantResolver.LabelForChildren(motion, stack.Get(MotionContext.ActiveLabel));
            var initialLabel = MotionVariantResolver.InitialLabel(motion, stack.Get(MotionContext.InitialLabel));
            var isVariantMotion = !motionElement.IsNone && motion.Variants != null && animateLabel != null;
            if (isVariantMotion && !returning.Interrupted
                && TryResolveVariantEnter(motion, initialLabel, animateLabel, out var fromClasses, out var toClasses,
                    out var enterTransition)
                && enterTransition != null)
            {
                // `initial`: enter from variants[initial] to variants[animate] (kept as the persistent
                // resting state).
                // The enter cancels the pose swap a label change started in this render, whatever its transition,
                // and with it the onSwap that would write the swap's held inline values, so they land first.
                // Resolved here rather than in the commit, while the Motion context that decides it is on the stack.
                var playback = MotionVariantResolver.PlaybackForChildren(motion, stack.Get(MotionContext.Playback));
                var completion = _ctx.EnterCompletion(motion, pass.BoundaryFiber);
                WriteEnter(motionElement.Element(), new ActivityMotions.Entry
                {
                    Owner = pass.BoundaryFiber, Enters = true, InitialLabel = initialLabel,
                    PresenceDelaySec = pass.Presence.StaggerDelaySec(pass.Tally.VisualIndex, pass.NewKeyed.Count),
                }, () =>
                    MotionOrchestrationWait.PlayOnceMeasured(_ctx, motionElement.Element(), start, measured =>
                    {
                        _patcher.LandInlineHold(motionElement.Element());
                        var onSwap = _patcher.HoldInlineForEnter(motionElement.Element(), motion.ClassNames, fromClasses!,
                            enterTransition, measured);
                        _ctx.StyleAnimationScheduler.PlayVariantEnter(motionElement.ElementOrNull(), fromClasses, toClasses,
                            enterTransition, completion, measured.SlotSec, onSwap, playback: playback,
                            waitSec: measured.WaitSec);
                    }));
            }
            else if (isVariantMotion && returning.Play != null)
            {
                returning.OnComplete = _ctx.EnterCompletion(motion, pass.BoundaryFiber);
            }
            else if (isVariantMotion)
            {
                // Variant Motion without `initial`, or one whose exit had not moved it: rest at the animate pose.
                _ctx.CompleteEnterAfterThePass(motion, pass.BoundaryFiber);
            }
            else
            {
                // As for the variant enter above; of the classic enters, only one that moves classes cancels it.
                var target = ClassicTarget(anchor.Element(), motionElement.ElementOrNull());
                var owner = pass.BoundaryFiber;
                void PlayFrom(PresenceReturn left, OrchestrationStart at)
                {
                    // A V.Activity plays this again after later renders of the Motion.
                    var current = motionElement.ElementOrNull() is { } element ? _ctx.MotionNodes.GetValueOrDefault(element) ?? motion : motion;
                    if (current.Transition != null
                        && StyleAnimationScheduler.MovesClassicEnter(current.Transition, at.Sec))
                    {
                        _patcher.LandInlineHold(target);
                    }
                    _ctx.StyleAnimationScheduler.PlayEnter(target, current.Transition,
                        _ctx.EnterCompletion(current, owner), at.Sec, fromShown: left.Interrupted,
                        shown: left.Shown);
                }
                WriteEnter(target, new ActivityMotions.Entry
                {
                    Owner = pass.BoundaryFiber, Enters = true,
                    PresetOf = motionElement.ElementOrNull(),
                    Classic = () => PlayFrom(new PresenceReturn(interrupted: false), start),
                }, () => PlayFrom(returning, start));
            }
        }

        private void WriteEnter(VisualElement element, ActivityMotions.Entry entry, Action play)
            => _ctx.HostCommit.WritePresence(entry.Owner, element.AsInstance(), () =>
            {
                if (_ctx.HoldsAnActivity) _ctx.Motions!.Enter(element, entry, play);
                else play();
            });

        // Where a classic enter or exit plays: the keyed child's anchor, which holds the Motion or is it, unless the
        // Motion's element sits outside it, as when the child places another element ahead of its Motion.
        private static VisualElement ClassicTarget(VisualElement anchor, VisualElement? motionElement)
            => motionElement != null && !anchor.Contains(motionElement) ? motionElement : anchor;

        private static bool PresenceContainsKey(
            List<(string key, VNode node)> list, string? key)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].key == key) return true;
            }
            return false;
        }

        private static VNode? FindPresenceCommittedNode(
            List<(string key, VNode node)> list, string? key)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].key == key) return list[i].node;
            }
            return null;
        }

        private static void RemovePresenceCommittedEntry(
            List<(string key, VNode node)> list, string? key)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].key == key)
                {
                    list.RemoveAt(i);
                    return;
                }
            }
        }

        // A keyed Fragment exits in flow, as under Framer's popLayout: its PopChild pins only an HTML element the
        // child's ref resolves to, which a Fragment's never does.
        private static bool PopsOutOfFlow(AnimatePresenceNode presence, VNode node)
            => presence.Mode == AnimatePresenceMode.PopLayout && node is not FragmentNode;

        // DisposeExitedGhostFibers for a walk, once it is known to commit; one whose removals never run puts the
        // anchor back.
        private void DisposeGhostFibersOnceCommitted(
            GeneralCommitState commit, ReconcilerContext.PresenceBoundaryState state, string key)
        {
            if (!state.ExitAnchors.Remove(key, out var anchor)) return;
            (commit.BeforeRemovals ??= new List<Action>()).Add(
                () => _ctx.ComponentRegistry.DisposeFibersUnder(new HashSet<HostInstance> { anchor }));
            (commit.PutBackRemovals ??= new List<Action>()).Add(() => state.ExitAnchors[key] = anchor);
        }

        // Disposes the inline/wrapper fibers mounted under an exit-completed ghost's anchor element. Needed
        // because a Motion whose exit detached its element clears its PreviousTree, so the old-side
        // reproduction stops recursing into the ghost's subtree and the orphan sweep (oldFibers \ newFibers)
        // no longer sees those fibers — they would leak and be re-paired as a zombie on a same-key re-entry.
        private void DisposeExitedGhostFibers(ReconcilerContext.PresenceBoundaryState state, string? key)
        {
            if (!state.ExitAnchors.TryGetValue(key!, out var anchor))
            {
                return;
            }

            state.ExitAnchors.Remove(key!);
            if (anchor.IsNone)
            {
                return;
            }

            // A child drop is infrequent (one per finished exit), so the single-element set alloc is fine.
            _ctx.ComponentRegistry.DisposeFibersUnder(new HashSet<HostInstance> { anchor });
        }

        // Expands one keyed AnimatePresence child into the parent's slot range via ExpandInlineRecursive,
        // under a render-stable per-child scope. Returns the child's anchor element — the first element it
        // emitted into GeneralCommitState.NewElements — for enter / exit animation, or null on
        // the structural (old-side) walk or when the child emitted nothing.
        private HostInstance EmitPresenceChild(
            InlineWalk walk,
            VNode? node,
            string? key,
            WalkPosition presencePosition,
            ReconcilerContext.PresenceBoundaryState? state)
        {
            var commit = walk.Commit;
            var startIdx = commit != null ? commit.NewElements.Count : walk.Result!.Count;
            var emission = ++_ctx.PresenceChildEmissionCount;
            var childPosition = FiberKeying.PresenceChild(presencePosition, key);
            ExpandInlineRecursive(walk, new[] { node }, childPosition);

            if (commit != null)
            {
                RecordPresenceChildRoots(commit, startIdx, state!, key!, emission);
            }

            if (commit != null && commit.NewElements.Count > startIdx)
            {
                var committed = commit.NewElements[startIdx].element;
                // A z-managed keyed child's first committed element is its PLACEHOLDER — the real content
                // joins its parent at the post-pass drain (FiberZLayerCoordinator), which has not run yet at
                // this exact synchronous point — and every caller of this method dispatches enter/exit
                // animation and PopLayout pinning against the returned anchor, so resolving through the
                // registry here means the REAL element is what tweens (and what PresencePopLayoutPin.Pin
                // pins) instead of a zero-size proxy. FiberZLayerCoordinator.OnCreated registers the pair the
                // instant the placeholder is created, so a brand-new mount resolves here too.
                return _ctx.HostConfig.SlotOwnerOf(committed);
            }
            return default;
        }

        // Wraps EmitPresenceChild with ReconcilerContext.PresenceAnchorMotion bookkeeping: anchorMotion is
        // whichever MotionNode this keyed child's enter/exit is dispatched against (this method's caller's own
        // FindFirstMotionDescendant resolution — null when the child has none, e.g. a plain Div wrapper), and
        // recording it for the exact dynamic extent of the expansion below lets NodeCreateWalk.CreateElement
        // tell that ONE node apart from every OTHER Motion the expansion creates (nested deeper, sitting under
        // a non-anchor wrapper, or a later sibling keyed child) — only the anchor must skip its own standalone
        // enter (this class already plays it explicitly), everything else keeps its normal mount behavior.
        // Saved and RESTORED (not just cleared) around the call so a nested AnimatePresence inside this keyed
        // child's own subtree — which sets its own anchor for ITS keyed children — does not leave the outer
        // anchor cleared once its own expansion returns and this child's subtree keeps unwinding.
        // anchorMotionElement: the anchor Motion's own live element, as recorded by CreateElement /
        // NodePatchWalk.PatchElement during this very expansion — the target the caller's variant enter/exit
        // classes must land on (the resting variant classes live there, not on a wrapper anchor). Null when the
        // emission did not reach the Motion (or there is none); callers fall back to the classic, anchor-targeted
        // transition then.
        private HostInstance EmitPresenceChildAsAnchor(
            in PresenceChildSite site,
            VNode? node,
            MotionNode? anchorMotion,
            string? key,
            out HostInstance anchorMotionElement,
            out AnchorEmission anchorEmission)
        {
            var previousAnchor = _ctx.PresenceAnchorMotion;
            var previousAnchorEnterHandled = _ctx.PresenceAnchorEnterHandled;
            var previousAnchorCreated = _ctx.PresenceAnchorCreated;
            var previousAnchorElement = _ctx.PresenceAnchorMotionElement;
            var previousAnchorEnterDelaySec = _ctx.PresenceAnchorEnterDelaySec;
            var previousAnchorEnterStart = _ctx.PresenceAnchorEnterStart;
            var previousEnclosing = _ctx.EnclosingPresenceChild;
            var previousMountsLeaving = _ctx.PresenceMountsLeaving;
            _ctx.PresenceMountsLeaving = site.MountsLeaving;
            var previousReturns = _ctx.PresenceReturns;
            _ctx.PresenceReturns = site.Absent ? null : site.Returns ?? previousReturns;
            if (site.State != null && key != null)
            {
                _ctx.EnclosingPresenceChild = new ReconcilerContext.PresenceChildContext(site.State, key, !site.Absent);
            }
            _ctx.PresenceAnchorMotion = anchorMotion;
            _ctx.PresenceAnchorMotionElement = default;
            _ctx.ComponentContextStack.Push(MotionContext.EntersBlocked, site.SuppressInitial);
            _ctx.PresenceAnchorEnterDelaySec = site.AnchorEnterDelaySec;
            _ctx.PresenceAnchorEnterStart = new OrchestrationStart(default, OrchestrationSec.Of(site.AnchorEnterDelaySec));
            _ctx.PresenceAnchorEnterHandled = false;
            _ctx.PresenceAnchorCreated = false;
            try
            {
                var emitted = EmitPresenceChild(site.Walk, node, key, site.Position, site.State);
                anchorMotionElement = _ctx.PresenceAnchorMotionElement;
                anchorEmission = new AnchorEmission
                {
                    EnterHandled = _ctx.PresenceAnchorEnterHandled,
                    Created = _ctx.PresenceAnchorCreated,
                    EnterStart = _ctx.PresenceAnchorEnterStart,
                };
                return emitted;
            }
            finally
            {
                _ctx.PresenceAnchorMotion = previousAnchor;
                _ctx.PresenceAnchorMotionElement = previousAnchorElement;
                _ctx.ComponentContextStack.Pop(MotionContext.EntersBlocked);
                _ctx.PresenceAnchorEnterDelaySec = previousAnchorEnterDelaySec;
                _ctx.PresenceAnchorEnterStart = previousAnchorEnterStart;
                _ctx.PresenceAnchorEnterHandled = previousAnchorEnterHandled;
                _ctx.PresenceAnchorCreated = previousAnchorCreated;
                _ctx.EnclosingPresenceChild = previousEnclosing;
                _ctx.PresenceMountsLeaving = previousMountsLeaving;
                _ctx.PresenceReturns = previousReturns;
            }
        }

        // What the create path reported about the anchor Motion during one emission: whether it played or withheld
        // the anchor's enter itself, and whether it created the anchor's element rather than patching it.
        private readonly struct AnchorEmission
        {
            internal bool EnterHandled { get; init; }
            internal bool Created { get; init; }

            // When the anchor's own enter starts (ReconcilerContext.PresenceAnchorEnterStart).
            internal OrchestrationStart EnterStart { get; init; }
        }

        // The restore RestorePinnedReentry queued, and the ghost it is for.
        private sealed class PinnedRestore
        {
            internal PinnedRestore(HostInstance ghost) => Ghost = ghost;
            internal HostInstance Ghost { get; }
            internal bool Abandoned { get; set; }
        }

        // Where a keyed child is emitted and on what terms: the state its roots are recorded in (null on the
        // old side, which commits nothing) and whether its Motions' mount enters are suppressed.
        private readonly struct PresenceChildSite
        {
            internal InlineWalk Walk { get; init; }
            internal WalkPosition Position { get; init; }
            internal ReconcilerContext.PresenceBoundaryState? State { get; init; }
            internal bool SuppressInitial { get; init; }
            internal float AnchorEnterDelaySec { get; init; }

            // The key is leaving: a presence expanding inside its subtree reads that as its enclosing child
            // not being present.
            internal bool Absent { get; init; }

            // Where a key back from an exit under way records its Motions' returns; null for any other.
            internal ReconcilerContext.PresenceReturnPlays? Returns { get; init; }

            // The key was mounted already leaving, so its Motions rest at their initial pose.
            internal bool MountsLeaving { get; init; }
        }

        // Records the top-level elements this emission of key placed as the key's roots. An element an inner
        // presence claimed during this same emission — a keyed child whose own top is an AnimatePresence — stays
        // the inner child's and is no root of this one: what is under it is that presence's to exit. A claim
        // left by an earlier emission is overwritten, since this emission is what now places the element.
        private void RecordPresenceChildRoots(
            GeneralCommitState commit,
            int startIdx,
            ReconcilerContext.PresenceBoundaryState state,
            string key,
            long emission)
        {
            if (!state.ChildRoots.TryGetValue(key, out var roots))
            {
                roots = new List<HostInstance>();
                state.ChildRoots[key] = roots;
            }
            roots.Clear();
            for (var i = startIdx; i < commit.NewElements.Count; i++)
            {
                var root = _ctx.HostConfig.SlotOwnerOf(commit.NewElements[i].element);
                // MUTANT_SURVIVES(equivalent, boundary): no claim carries this emission's number before this loop
                // writes it, so a claim equal to it is never read.
                if (_ctx.PresenceChildRoots.GetValueOrDefault(root.Element()).Emission > emission) continue;
                _ctx.PresenceChildRoots[root.Element()] = new ReconcilerContext.PresenceChildRootOwner(roots, emission, state, key);
                roots.Add(root);
            }
        }

        // Resolves the from/to class arrays for an `initial` variant enter: fromClasses =
        // variants[Initial], toClasses = variants[Animate]. Returns false (no
        // variant-initial enter; caller falls back to the classic transition) unless the Motion sets its own
        // Initial + Animate + Variants, the initial label names a pose, and the enter has a transition. A pose applying no class starts the
        // enter from the Motion's own classes, as a Framer `initial` naming no value starts each animated value
        // from the one it already has. Internal (not private): FiberNodeFactory calls this too, to play the same
        // variant enter on a standalone Motion (outside any AnimatePresence) at element-creation time.
        // transition is what the enter plays on: the TARGET variant's own (variants[Animate]) when it declares
        // one, else the Motion's — the enter's destination pose is what an enter's timing belongs to, the same
        // way the exit resolution below reads variants[Exit] rather than the resting pose it leaves.
        internal static bool TryResolveVariantInitial(MotionNode? motion, out string[]? fromClasses,
            out string[]? toClasses, out StyleTransitionConfig? transition)
            => TryResolveVariantEnter(motion, motion?.Initial, motion?.Animate, out fromClasses, out toClasses,
                out transition);

        // TryResolveVariantInitial on the labels a Motion resolves, own or inherited.
        internal static bool TryResolveVariantEnter(MotionNode? motion, string? initialLabel, string? animateLabel,
            out string[]? fromClasses, out string[]? toClasses, out StyleTransitionConfig? transition)
        {
            fromClasses = null;
            toClasses = null;
            transition = null;
            if (animateLabel == null || motion?.Variants == null)
            {
                return false;
            }

            // A Motion naming no initial label starts from the values it has, so its enter runs from no pose to the
            // animate one: a Motion whose animate pose applies nothing has nothing to run.
            MotionVariant from = default;
            if (initialLabel != null ? !motion.Variants.TryGetValue(initialLabel, out from)
                : !motion.Variants.TryGetValue(animateLabel, out var target) || string.IsNullOrEmpty(target.ClassName))
            {
                return false;
            }

            motion.Variants.TryGetValue(animateLabel, out var to);
            fromClasses = V.ParseClassNames(from.ClassName ?? string.Empty);
            toClasses = V.ParseClassNames(to.ClassName ?? string.Empty);
            transition = motion.PoseTransition(to.Transition);
            return transition != null;
        }

        // PlayPresenceEnter's gate reads this rather than the Motion's own transition because that gate
        // skips the whole enter, OnEnterComplete included, and a Motion's only timing can sit on the pose.
        internal static StyleTransitionConfig? ResolveEnterTransition(MotionNode? motion)
            => TryResolveVariantInitial(motion, out _, out _, out var transition) ? transition : motion?.Transition;

        // element: motion's, null where none is known.
        private bool ExitPlays(MotionNode? motion, VisualElement? element, bool held)
        {
            if (SuspenseHiddenElements.IsAtOrUnderHidden(element)) return false;
            if (!TryResolveExitVariant(motion, out _, out var exitClass, out var pose))
            {
                return ClassicExitPlays(motion?.Transition, held);
            }
            return element == null
                ? V.ParseClassNames(exitClass).Length > 0 && pose?.PlaysExit(toAPose: true, held) == true
                : PoseExitPlays(ExitFrom(element, pose, exitClass), element, held);
        }

        private bool DescendantExitPlays(StyleTransitionConfig? transition, VisualElement element, bool toAPose, bool held)
            => toAPose ? PoseExitPlays(transition, element, held) : ClassicExitPlays(transition, held);

        private static bool ClassicExitPlays(StyleTransitionConfig? transition, bool held)
            => transition?.PlaysExit(NamesExitClasses(transition), held) == true;

        // transition: ExitBetween's.
        private bool PoseExitPlays(StyleTransitionConfig? transition, VisualElement element, bool held)
            => transition != null && NamesExitClasses(transition) && transition.PlaysExit(toAPose: true, held)
                && !StandsAtExit(transition, element);

        // As motion.dev animates no value that is where its target is and not on its way.
        private bool StandsAtExit(StyleTransitionConfig transition, VisualElement element)
        {
            using var themeScope = StyleThemeTokens.Use(_ctx, element);
            return StyleTransitionHold.Moved.Same(element, transition.ExitFromClasses, transition.ExitToClasses)
                && _ctx.StyleAnimationScheduler.IsAtRest(element)
                && !ScopedValues.Away(element, FiberNodePatcher.LonghandsOf(MotionPresetClasses.Expand(transition.ExitToClasses)));
        }

        private static bool NamesExitClasses(StyleTransitionConfig transition)
            => transition.ExitFromClasses.Length + transition.ExitToClasses.Length > 0;

        // A child holding a motion component settles in the Promise phase whether its exit names no target or one
        // the config reaches instantly; ReconcilerContext.ExitSettlePhase owns the order.
        private ReconcilerContext.ExitSettlePhase QuietExitPhase(ReconcilerContext.PresenceBoundaryState state, string key)
            => HoldsAMotion(state, key) ? ReconcilerContext.ExitSettlePhase.Promise : ReconcilerContext.ExitSettlePhase.Effect;

        // The exit-variant preconditions, in one place so the gates above and TryResolveVariantExit below
        // cannot drift apart on which configurations count as a variant exit.
        private static bool TryResolveExitVariant(MotionNode? motion, out string restingClass,
            out string exitClass, out StyleTransitionConfig? transition)
        {
            restingClass = string.Empty;
            exitClass = string.Empty;
            transition = null;
            if (motion?.Exit == null || motion.Animate == null || motion.Variants == null
                || !motion.Variants.TryGetValue(motion.Exit, out var exit))
            {
                return false;
            }

            motion.Variants.TryGetValue(motion.Animate, out var resting);
            restingClass = resting.ClassName ?? string.Empty;
            exitClass = exit.ClassName ?? string.Empty;
            transition = motion.PoseTransition(exit.Transition);
            return true;
        }

        // Builds the exit transition for an `exit` variant: the element animates from its resting
        // variants[Animate] (ExitFromClass) to variants[Exit] (ExitToClass), on the timing
        // MotionNode.PoseTransition gives that pose, before unmount. Returns null (caller falls back to the classic
        // transition) unless the Motion sets its own Exit + Animate + Variants, the exit label names a pose,
        // and a transition resolves for it. The caller supplies the element the swap targets — the Motion's
        // own, so a wrapped Motion's exit variant animates the same element its resting variant classes
        // live on. restingOverride stands in for variants[Animate] as the pose the exit starts from, for an
        // element resting at another.
        internal static StyleTransitionConfig? TryResolveVariantExit(MotionNode? motion, string? restingOverride = null,
            HostInstance element = default)
        {
            if (!TryResolveExitVariant(motion, out var restingClass, out var exitClass, out var transition)
                || transition == null)
            {
                return null;
            }

            // WithExitClasses copies every timing/spring/per-property-override knob (including Type/Stiffness/
            // Damping/Mass, so a spring-configured Motion's variant EXIT is also spring-driven and hands off to
            // a reversal spring on an exit-cancel instead of silently falling back to a tween) and replaces
            // only the exit class pair — a single source for that knob list instead of hand-copying it here.
            return ExitBetween(transition, element.ElementOrNull(), restingOverride ?? restingClass, exitClass);
        }

        // transition playing an exit from what it moves of the resting pose; the rest of that pose stays on element.
        private static StyleTransitionConfig ExitBetween(StyleTransitionConfig transition, VisualElement? element,
            string restingClass, string? exitClass)
        {
            var resting = V.ParseClassNames(restingClass);
            var exit = StyleSpacingPrecedence.InlineNarrowerPose(resting,
                StyleTransitionHold.Moved.Outranking(element, resting, V.ParseClassNames(exitClass)));
            return transition.WithExitClasses(
                string.Join(" ", StyleTransitionHold.Moved.GivingWay(element, resting, exit)), string.Join(" ", exit));
        }

        #endregion
    }
}
