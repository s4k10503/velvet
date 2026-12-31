using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The commit-time effect phase — passive/layout/insertion effect running. After a reconcile
    // commits the host tree, this runs UseInsertionEffect -> UseLayoutEffect synchronously and schedules
    // UseEffect for the next frame boundary, in post-order (children before parents). Also owns effect
    // cleanup on unmount / orphaning and the deferred-inline / passive drains. Self-contained over
    // ComponentFiber + ReconcilerContext state; the imperative-handle commit it shares lives in
    // FiberHookCommit and is called back into here.
    internal static class FiberEffects
    {
        #region Effects

        // Runs insertion effects (Hooks.UseInsertionEffect) synchronously.
        // Insertion effects fire before layout effects of the same commit, so every commit site invokes this
        // immediately before the layout-effect cleanup pass. StrictMode runs them once, as React does (TurnEndOrderTests'
        // StrictMode case).
        private static void RunInsertionEffects(ComponentFiber fiber)
            => HookEffectExecutor.RunPendingEffects(fiber, fiber.PendingInsertionEffects);

        internal static void CleanupAllInsertionEffects(ComponentFiber fiber)
            => HookEffectExecutor.CleanupAll(fiber, fiber.InsertionEffects, fiber.PendingInsertionEffects);

        // Single-source-of-truth commit sequence invoked by every top-level commit entry
        // (Mount, FlushState, ContinueReconcile).
        // Bundles the deferred-descendants drain + this fiber's own insertion / handle / layout /
        // scheduled-passive sub-passes so the order is documented in one place and a future
        // sub-pass insertion (or a 2-phase separation of insertion vs layout across the entire
        // subtree, splitting DOM mutation from layout-effect commit) edits a single
        // site instead of three. Layout effects walk bottom-up so every
        // deferred descendant commits before this fiber's own layout effects.
        internal static void CommitSubtreeEffects(ComponentFiber fiber)
        {
            // Inside a wave (FiberWave), defer the effect commit to the wave's commit so all fibers' renders
            // (mutations) land before any layout effect runs (commit-phase order).
            var ctx = fiber.Reconciler?.Context;
            if (ctx is { DeferDrainLayoutEffects: true })
            {
                ctx.PendingDrainLayoutEffects.Add(fiber);
                return;
            }
            // A fiber without a reconciler has been unmounted.
            if (ctx == null) return;
            if (ctx.HeldRowLayoutEffects.Count > 0)
            {
                ctx.HeldRowLayoutEffects.Peek().Add(fiber);
                return;
            }
            CommitAsRoot(ctx, fiber);
        }

        private static void CommitAsRoot(ReconcilerContext ctx, ComponentFiber fiber)
        {
            var roots = ctx.BufferPool.RentCommitEntryList();
            roots.Add(fiber);
            try
            {
                CommitLayoutBatch(ctx, fiber, roots);
            }
            finally
            {
                ctx.BufferPool.ReturnCommitEntryList(roots);
            }
        }

        // Runs the effect commits deferred during a wave (see CommitSubtreeEffects) after every fiber in it has
        // rendered, as one commit, so the layout cleanups of every fiber the wave rendered run before any of their
        // setups. Called where the wave commits (FiberWave). The defer flag is cleared first so a layout effect that
        // triggers further work commits inline.
        internal static void FlushDeferredDrainLayoutEffects(ReconcilerContext ctx)
        {
            ctx.DeferDrainLayoutEffects = false;
            CommitDeferred(ctx, ctx.PendingDrainLayoutEffects);
        }

        // Runs the effect commits a range render held, once it has placed its rows. Each is scoped to its row, as
        // the commit of the row's own mount was: the pass that renders the list can hold fibers of its own whose
        // refs it has not attached yet. A row a failed or disposed range discarded is unmounted, which cleared its
        // pending lists, and CommitLayoutBatch runs no setup of an unmounted fiber, so it runs nothing. The range's
        // caller commits the stranded work after.
        internal static void CommitHeldRowLayoutEffects(ReconcilerContext ctx, List<ComponentFiber> held)
        {
            for (var i = 0; i < held.Count; i++) CommitAsRoot(ctx, held[i]);
        }

        private static void CommitDeferred(ReconcilerContext ctx, List<ComponentFiber> pending)
        {
            // Clear in a finally so an exception leaving the commit does not leave entries to accumulate / re-run on
            // the next drain.
            var roots = ctx.BufferPool.RentCommitEntryList();
            try
            {
                for (var i = 0; i < pending.Count; i++)
                {
                    if (pending[i].IsMounted) roots.Add(pending[i]);
                }
                CommitLayoutBatch(ctx, null, roots);
            }
            finally
            {
                pending.Clear();
                ctx.BufferPool.ReturnCommitEntryList(roots);
            }
            CommitStrandedLayoutWork(ctx);
        }

        // React disconnects the layout effects of a tree a Suspense hides — its imperative handles among them —
        // keeping its state, and reconnects them when the tree is revealed. While hidden, the fiber's layout work
        // is dropped from the commit (TakeBatch), a mount's included: one this render first mounted under the
        // Suspense has set nothing up for the cleanups below to take down, and the reveal sets it up.
        internal static void HideLayoutEffects(ComponentFiber fiber)
        {
            // Each pass that renders the boundary while it shows its fallback hides the fiber again, and must not
            // clear a ref another component has written since.
            if (fiber.LayoutEffectsHidden) return;
            fiber.LayoutEffectsHidden = true;
            FiberWorkLoop.RunAsMutationOrLayoutWork(
                fiber, static hidden => HookEffectExecutor.RunCleanups(hidden, hidden.LayoutEffects));
            if (fiber.ImperativeHandleSlots == null) return;
            foreach (var slot in fiber.ImperativeHandleSlots) slot.HandleRef?.Set(null);
        }

        // Queues every layout effect of a hidden fiber for the commit that reveals it, whatever its deps, has that
        // commit create every imperative handle again — from the last committed factory where the reveal does not
        // render the fiber — as React calls create() on reconnect. The passive work held while hidden is scheduled
        // with them, and the insertion effects a hidden fiber still has pending run in the same commit.
        internal static void ShowLayoutEffects(ComponentFiber fiber, ReconcilerContext ctx)
        {
            if (!fiber.LayoutEffectsHidden || !fiber.IsMounted || fiber.IsBeingDeleted || HiddenActivities.Hide(fiber)) return;
            fiber.LayoutEffectsHidden = false;
#if UNITY_EDITOR
            fiber.IsShownAgain = fiber.PassiveEffectsHidden;
#endif
            if (fiber.LayoutEffects != null) QueueAll(fiber.LayoutEffects, fiber.PendingLayoutEffects ??= new List<HookEffectSlot>());
            if (fiber.PassiveEffectsHidden)
            {
                fiber.PassiveEffectsHidden = false;
                if (PassiveEffectsOf(fiber) is { } effects) QueueAll(effects, fiber.PendingEffects ??= new List<HookEffectSlot>());
            }
            if (fiber.ImperativeHandleSlots != null)
            {
                foreach (var slot in fiber.ImperativeHandleSlots)
                {
                    if (slot.NextFactory == null)
                    {
                        slot.NextFactory = slot.Factory;
                        slot.NextHandleRef = slot.HandleRef;
                    }
                    slot.NextNeedsRecompute = true;
                }
            }
            ctx.DeferredInlineLayoutEffectFibers.Push((fiber, ctx.CurrentPass));
            ctx.DeferredStackHoldsAReveal = true;
            ScheduleRunEffects(fiber);
        }

        // In the order the component declares them, whichever of them its last render queued.
        private static void QueueAll(List<HookEffectSlot> effects, List<HookEffectSlot> pending)
        {
            foreach (var slot in effects) pending.Remove(slot);
            pending.InsertRange(0, effects);
        }

        // With the subscriptions of the store hooks and of UseMutation, and the registrations of UseBlocker.
        private static List<HookEffectSlot>? PassiveEffectsOf(ComponentFiber fiber)
        {
            if (fiber is { StoreSlots: null, BlockerSlots: null, MutationSlots: null }) return fiber.Effects;
            var effects = fiber.Effects == null ? new List<HookEffectSlot>() : new List<HookEffectSlot>(fiber.Effects);
            if (fiber.StoreSlots != null) effects.AddRange(fiber.StoreSlots.ConvertAll(static store => store.Subscribing));
            if (fiber.BlockerSlots != null) effects.AddRange(fiber.BlockerSlots.ConvertAll(static blocker => blocker.Registering));
            if (fiber.MutationSlots != null) effects.AddRange(fiber.MutationSlots.ConvertAll(static mutation => mutation.Subscribing));
            effects.Sort(static (first, second) => first.MadeAt.CompareTo(second.MadeAt));
            return effects;
        }

        // React disconnects the passive effects of a tree an Activity hides, behind the layout effects of that commit.
        internal static void DisconnectPassiveEffects(ComponentFiber fiber, ReconcilerContext ctx)
        {
            if (fiber.PassiveEffectsHidden) return;
            fiber.PassiveEffectsHidden = true;
            var cleanups = TakeCleanups(PassiveEffectsOf(fiber));
            if (cleanups == null) return;
            ctx.PendingPassiveDeletions.Add(new StagedDeletion(fiber, fiber.Parent, container: null, portal: null, cleanups));
            ArmPassiveDrain(ctx);
        }

        // Commits the inline fibers on the deferred stack and the pending caught-error reports where no commit
        // is on the stack to do it. An entry that commits, or that renders or runs effects, has to end with this
        // call: a follow-up commit its layout setups left waits here, and so does a fallback a boundary showed
        // where no commit of a live root reaches it. A boundary's catch calls it as well, which is what commits a
        // fallback shown from a frame callback. With a render, a reconcile, a wave (FiberWave), an effect commit or a
        // ref-setup drain on the stack it does nothing, and the call at the end of what encloses it does the work.
        // What a parked time-sliced pass pushed stays on the stack for the commit that completes the pass. An error a
        // commit captured (CommitErrors.Capture) is rendered here as well, once the commit that threw is over.
        internal static void CommitStrandedLayoutWork(ReconcilerContext ctx)
        {
            if (ctx.PassSuspended || IsCommitOnTheStack(ctx)) return;
            var commits = 0;
            while (true)
            {
                var stranded = HasStrandedWork(ctx);
                if (!stranded && !CanFlushCaptures(ctx)) break;
                // Bounded at React's nested-update limit, so a chain of stranded layout work that never settles ends in
                // this exception, as React's does, rather than a hang. A fallback whose layout effect throws back into
                // its own boundary is not such a chain: the immediate drain that renders the captured error stops it at
                // the same limit.
                if (commits++ == MaxFollowUpCommits)
                {
                    DropStrandedWork(ctx);
                    throw new InvalidOperationException(
                        "Maximum update depth exceeded. Layout effects kept leaving work for a follow-up commit, "
                        + $"{MaxFollowUpCommits} follow-up commits in a row. Velvet limits them, as React limits "
                        + "nested updates, to prevent infinite loops.");
                }
                if (stranded) CommitLayoutBatch(ctx, null, s_noRoots);
                else if (!FlushCaptures(ctx)) break;
            }
            // The completions a pass left to its commit (Reconciler.FinishPass).
            ctx.RunPendingCompletions();
            // What is left undelivered is held by a parked pass or names a boundary that is gone, which nothing
            // delivers.
            ctx.PendingCaughtErrorReports.RemoveAll(static report => !report.Boundary.IsMounted);
            CommitErrors.DropUnmounted(ctx);
        }

        // Errors a commit captured wait for the render of their boundary, which this renders as the commit that threw
        // is over. Inside a drain the drain's own passes render it, and a boundary the flush could not render stays
        // owed for the scheduler. One whose fallback has not committed (CatchUnreported) is not owed yet: its capture
        // waits for the render ReportCarriedCatch asks for.
        private static bool CanFlushCaptures(ReconcilerContext ctx)
            => CommitErrors.OldestOwed(ctx) != long.MaxValue && ctx.BatchScheduler.CanFlushImmediate;

        // False where no capture was taken, which a flush the scheduler holds back (a boundary hidden under a Suspense,
        // or in a detached host) leaves as it was. A boundary whose fallback has not committed is left out of what is owed,
        // so a window holding only such captures never reaches the flush.
        private static bool FlushCaptures(ReconcilerContext ctx)
        {
            var oldest = CommitErrors.OldestOwed(ctx);
            // A render a commit's own user code started left its boundary's captures where they were, with the
            // boundary no longer queued.
            foreach (var boundary in ctx.BoundariesOwedCaptures)
            {
                if (!boundary.IsDirty && !boundary.CatchUnreported) FiberWorkLoop.ScheduleRerender(boundary, FiberUpdatePriority.Urgent);
            }
            ctx.FlushingCaptures = true;
            try
            {
                ctx.BatchScheduler.FlushImmediateWork();
            }
            finally
            {
                ctx.FlushingCaptures = false;
            }
            return CommitErrors.OldestOwed(ctx) != oldest;
        }

        private const int MaxFollowUpCommits = 50;

        private static readonly List<ComponentFiber> s_noRoots = new();

        private static bool IsCommitOnTheStack(ReconcilerContext ctx)
            => FiberAmbientStack.Current != null
                || ctx.SharedReconcileDepth > 0
                || ctx.DeferDrainLayoutEffects
                || ctx.HeldRowLayoutEffects.Count > 0
                || ctx.EffectCommitDepth > 0
                || ctx.TeardownDepth > 0
                || ctx.IsDrainingRefAttaches
                || ctx.FlushingCaptures;

        private static bool HasStrandedWork(ReconcilerContext ctx)
        {
            // A ref setup a pass left to the layout commit, which no commit of an entry has taken.
            if (ctx.HasAttachableRefs()) return true;
            foreach (var entry in ctx.DeferredInlineLayoutEffectFibers)
            {
                if (!IsHeld(ctx, entry.Pass)) return true;
            }
            var reports = ctx.PendingCaughtErrorReports;
            for (var i = 0; i < reports.Count; i++)
            {
                if (IsDue(ctx, reports[i], null)) return true;
            }
            return false;
        }

        // Keeps what a parked pass holds and drops the rest, which the bound gave up on: left in place, it would
        // run the next entry to end with CommitStrandedLayoutWork into the same chain.
        private static void DropStrandedWork(ReconcilerContext ctx)
        {
            var stack = ctx.DeferredInlineLayoutEffectFibers;
            var held = new List<(ComponentFiber Fiber, Reconciler? Pass)>(stack.Count);
            while (stack.Count > 0)
            {
                var entry = stack.Pop();
                if (IsHeld(ctx, entry.Pass)) held.Add(entry);
            }
            for (var i = held.Count - 1; i >= 0; i--) stack.Push(held[i]);
            ctx.PendingCaughtErrorReports.RemoveAll(report => IsDue(ctx, report, null));
            ctx.DropAllCaptures();
        }

        // A parked pass holds back what it pushed, as DrainRefAttaches holds back the ref setups it queued: its
        // elements are not all in place, and the ref setups it queued have not run. While it is suspended it holds the
        // whole wave's, a completed render's beside the parked one and those a VirtualList row's own reconcile pushed.
        private static bool IsHeld(ReconcilerContext ctx, Reconciler? pass)
            => ctx.PassSuspended || pass is { HasPendingWork: true };

        // A boundary an ancestor boundary replaced before its report was delivered is gone before its fallback
        // commits, and its report is dropped with it.
        private static bool IsDue(
            ReconcilerContext ctx,
            (ComponentFiber Boundary, Exception Error, ErrorInfo Info, long Sequence) report,
            ComponentFiber? scope)
            => report.Boundary.IsMounted && !IsHiddenByAnActivity(report.Boundary) && !HasLayoutEffectsWaiting(ctx, report.Boundary)
                && IsInScope(report.Boundary, scope);

        // As its last commit left it, which can be ahead of the one showing it.
        private static bool IsHiddenByAnActivity(ComponentFiber fiber) => fiber.LayoutEffectsHidden && !fiber.IsOffscreen;

        // A boundary whose own entry still waits on the stack reports in the commit that takes the entry, after its
        // own layout effects: one a parked pass mounted or re-rendered, in the commit that completes the pass.
        private static bool HasLayoutEffectsWaiting(ReconcilerContext ctx, ComponentFiber boundary)
        {
            foreach (var entry in ctx.DeferredInlineLayoutEffectFibers)
            {
                if (ReferenceEquals(entry.Fiber, boundary)) return true;
            }
            return false;
        }

        // scope null is the whole tree. Otherwise it is the fiber being committed and what lies below it; what
        // lies elsewhere is another part of the tree, which the CommitStrandedLayoutWork ending the entry
        // commits after this commit.
        private static bool IsInScope(ComponentFiber fiber, ComponentFiber? scope)
        {
            if (scope == null) return true;
            for (ComponentFiber? f = fiber; f != null; f = f.Parent)
            {
                if (ReferenceEquals(f, scope)) return true;
            }
            return false;
        }

        // One layout commit over roots, the inline fibers on the deferred stack and the boundaries with a report
        // due, all within scope. It runs every layout-effect cleanup before any setup — a later fiber's cleanup
        // must not observe state an earlier fiber's setup wrote — and both passes in post-order: a child before
        // its parent, so a parent setup observes a child's already-committed imperative handle, and the fibers
        // under one parent in the order they rendered, a root or a boundary joining them at its position in the
        // tree. Insertion effects belong to the cleanup pass (the mutation phase), together with the cleanups of the
        // refs the commit replaces; imperative handles and layout setups to the setup pass, which attaches the
        // queued host refs where the walk reaches their elements (FiberRefPlacement). A boundary's reports are
        // delivered right after its own setups: after the layout effects of the fallback below it, before its
        // ancestors'.
        private static void CommitLayoutBatch(
            ReconcilerContext ctx, ComponentFiber? scope, List<ComponentFiber> roots)
        {
            UnityEngine.Debug.Assert(FiberExecutionContext.IsSet, "A layout commit ran with no entry on the stack.");
            ctx.EffectCommitDepth++;
            // A catch during this commit's own setups showed a fallback this commit has not laid out, so its
            // report waits for the follow-up commit that does.
            var reportCutoff = ctx.NextCaughtErrorSequence;
            List<ComponentFiber>? ordered = null;
#if UNITY_EDITOR
            var strictMark = ctx.StrictMounts.Mark;
#endif
            try
            {
                ordered = TakeBatch(ctx, scope, roots);
                RunCleanupPass(ctx, ordered, ctx.TakeRefAttaches(scope));
                RunLayoutSetups(ctx, ordered, ctx.TakeRefAttaches(scope), reportCutoff);
                // A setup that mounted more inline children, a boundary's fallback among them, pushed them onto
                // the stack: they are a follow-up commit, which CommitStrandedLayoutWork runs once every commit
                // the entry holds is done.
                for (var i = 0; i < roots.Count; i++)
                {
                    ScheduleRunEffects(roots[i]);
                }
                // Ahead of the ordering, which places what a parked pass held back among the rest, and of the test for
                // pending passive work below, which that is part of.
                StageReleasedPassiveEffects(ctx);
                StageInCommitOrder(ctx, ordered);
#if UNITY_EDITOR
                ctx.StrictMounts.Gather(ctx, strictMark,
                    ctx.DeferredInlineLayoutEffectFibers.Count == 0 && !ctx.HasAttachableRefs());
                if (!HasPassiveWork(ctx)) ctx.StrictMounts.Run(ctx);
#endif
            }
            finally
            {
                ctx.EffectCommitDepth--;
                StageReleasedPassiveEffects(ctx);
                if (ordered != null) ctx.BufferPool.ReturnCommitEntryList(ordered);
            }
        }

        // The cleanup pass: the batch's insertion effects and layout cleanups, and the cleanups of the refs the pass
        // that rides the commit replaces, each where React's mutation walk reaches its element
        // (FiberRefPlacement). A fiber a cleanup's catch unmounts in this pass has had its lists cleared by its
        // unmount, and a fiber or ref whose turn end the wave's writes ran (RunTurnEnd) has nothing left here.
        private static void RunCleanupPass(
            ReconcilerContext ctx, List<ComponentFiber> ordered, List<PendingRefAttach> refs)
        {
            if (refs.Count == 0)
            {
                for (var i = 0; i < ordered.Count; i++) RunFiberCleanups(ordered[i]);
                return;
            }
            var steps = FiberRefPlacement.Interleave(ctx, ordered, refs);
            for (var i = 0; i < steps.Count; i++)
            {
                if (steps[i].IsRef)
                {
                    ctx.DetachReplacedRef(steps[i].Ref.Element);
                    continue;
                }
                RunFiberCleanups(ordered[steps[i].FiberIndex]);
            }
        }

        private static void RunFiberCleanups(ComponentFiber fiber)
        {
            RunInsertionEffects(fiber);
            HookEffectExecutor.RunCleanups(fiber, fiber.PendingLayoutEffects);
        }

        // Whether the cleanup pass has work for the fiber, which a turn end recorded for it would run instead.
        internal static bool HasTurnEndWork(ComponentFiber fiber)
            // MUTANT_SURVIVES(equivalent, boundary): an empty list leaves a turn end nothing to run.
            => fiber.PendingInsertionEffects is { Count: > 0 } || fiber.PendingLayoutEffects is { Count: > 0 };

        // A fiber's turn end (ChildListWrites.RecordTurnEnd), where React's mutation phase reaches a function component
        // it updates or places: what the cleanup pass runs of the fiber, which then finds it run, at commit depth as
        // there. It passes over a fiber that pass would not take (TakeBatch), one the wave is deleting among them. A
        // render the pass journal holds promotes its effect factories where the journal closes, after the pass has
        // applied, so the insertion effects it is about to run are promoted here first.
        internal static void RunTurnEnd(ComponentFiber fiber)
        {
            // Not LayoutEffectsHidden, which the writes that reveal the fiber take off behind its turn.
            if (!fiber.IsMounted || fiber.IsBeingDeleted || fiber.IsOffscreen) return;
            var ctx = fiber.Reconciler!.Context;
            // MUTANT_SURVIVES(equivalent, boundary): with no insertion effect pending, what the promotion writes is what the
            // journal's close writes, and nothing between the two reads it.
            if (fiber.PendingInsertionEffects is { Count: > 0 } && ctx.Pass.Journal.Holds(fiber))
            {
                HookEffectExecutor.CommitEffectDeps(fiber.InsertionEffects);
            }
            ctx.EffectCommitDepth++;
            try
            {
                RunFiberCleanups(fiber);
            }
            finally
            {
                ctx.EffectCommitDepth--;
            }
        }

        // The setup pass: the batch's imperative handles and layout setups, and the ref setups, in the order
        // React's layout phase reaches them. Compacts the ref queue last, whether or not a setup ran, since a
        // write can leave holes in it without one.
        private static void RunLayoutSetups(
            ReconcilerContext ctx, List<ComponentFiber> ordered,
            List<PendingRefAttach> refs, long reportCutoff)
        {
            try
            {
                if (refs.Count == 0)
                {
                    for (var i = 0; i < ordered.Count; i++)
                    {
                        RunLayoutSetup(ctx, ordered[i], reportCutoff);
                    }
                    return;
                }
                RunInterleavedSetups(ctx, ordered, FiberRefPlacement.Interleave(ctx, ordered, refs), reportCutoff);
            }
            finally
            {
                ctx.CompactRefAttaches();
            }
        }

        private static void RunInterleavedSetups(
            ReconcilerContext ctx, List<ComponentFiber> ordered, List<LayoutStep> steps,
            long reportCutoff)
        {
            for (var i = 0; i < steps.Count; i++)
            {
                if (steps[i].IsRef)
                {
                    ctx.RunRefAttach(steps[i].Ref.Element);
                    continue;
                }
                RunLayoutSetup(ctx, ordered[steps[i].FiberIndex], reportCutoff);
            }
        }

        private static void RunLayoutSetup(ReconcilerContext ctx, ComponentFiber fiber, long reportCutoff)
        {
            // A setup's catch can unmount a fiber later in this pass, and a boundary unmounted that way
            // must not deliver the report it still holds.
            if (!fiber.IsMounted) return;
            if (IsHiddenByAnActivity(fiber))
            {
                fiber.HasCommitted = true;
                fiber.PendingLayoutEffects?.Clear();
                return;
            }
#if UNITY_EDITOR
            if (!fiber.IsOffscreen && (!fiber.HasCommitted || fiber.IsShownAgain)) ctx.StrictMounts.Reach(fiber);
            fiber.IsShownAgain = false;
#endif
            if (!fiber.IsOffscreen) fiber.HasCommitted = true;
            // After every cleanup of the commit, so what the insertion effects and layout cleanups wrote is in the
            // layout the setups read, and per fiber, so what an earlier setup wrote is in it too.
            if (FiberLayoutReflow.ReadsLayout(fiber)) FiberLayoutReflow.LayOutFor(ctx, fiber);
            HookEffectExecutor.RunFactoriesAndClear(fiber, fiber.PendingLayoutEffects, withImperativeHandles: true);
            DeliverCaughtErrors(ctx, fiber, reportCutoff);
        }

        // Takes the batch off the stack and orders it. The stack was populated in DFS pre-order during reconcile
        // (parent before children, siblings left-to-right); a naive LIFO drain would run sibling B before
        // sibling A. What the batch does not take goes back in its push order. An effect that synchronously
        // pushes MORE deferred fibers lands on the stack for a later batch, not this already-captured one.
        private static List<ComponentFiber> TakeBatch(
            ReconcilerContext ctx, ComponentFiber? scope, List<ComponentFiber> roots)
        {
            var stack = ctx.DeferredInlineLayoutEffectFibers;
            var bufferPool = ctx.BufferPool;
            var popped = bufferPool.RentDeferredEntryList();
            while (stack.Count > 0) popped.Add(stack.Pop());
            var taken = bufferPool.RentCommitEntryList();
            for (var i = popped.Count - 1; i >= 0; i--)
            {
                var entry = popped[i];
                // MUTANT_SURVIVES(equivalent, guard removed): a fiber no longer mounted runs nothing in a batch.
                // Its unmount cleared its effect lists and handles, the setup pass skips it, and detached, it
                // precedes and follows nothing, so InsertInTreeOrder places nothing around it.
                if (!entry.Fiber.IsMounted) continue;
                // A tree a Suspense hides commits none of the layout work its render queued, as React discards
                // that work; ShowLayoutEffects queues all of it again for the commit that reveals it.
                // One a V.Activity hides has its insertion effects run there all the same.
                if (entry.Fiber.LayoutEffectsHidden && entry.Fiber.IsOffscreen) continue;
                // A fiber this commit takes as a root has its own render committed here, so an entry a parked pass left
                // for it no longer holds its passive work back.
                if (IsHeld(ctx, entry.Pass) && HoldsFiber(roots, entry.Fiber)) continue;
                if (!IsHeld(ctx, entry.Pass) && IsInScope(entry.Fiber, scope))
                {
                    taken.Add(entry.Fiber);
                    continue;
                }
                stack.Push(entry);
            }

            // Dedup: the same fiber pushed twice (MountInline + a follow-up SubsumeFiberIntoThisPass bundled in
            // the same reconcile pass) must drain ONCE, at the place of its last push.
            var pushedSet = bufferPool.RentFiberSet();
            var deduped = bufferPool.RentCommitEntryList();
            for (var i = taken.Count - 1; i >= 0; i--)
            {
                if (pushedSet.Add(taken[i])) deduped.Add(taken[i]);
            }
            deduped.Reverse();

            // The roots and the boundaries with a report due join what was pushed at their positions in the tree:
            // a drain's roots arrive in the order it flushed them, a root can sit below another root among fibers
            // that were pushed, and a boundary that caught shows its fallback without rendering, so unless it
            // rendered as well nothing pushed it.
            LogicalElementTree? tree = null;
            for (var i = roots.Count - 1; i >= 0; i--)
            {
                if (pushedSet.Add(roots[i])) InsertInTreeOrder(ctx, deduped, roots[i], ref tree);
            }
            var reports = ctx.PendingCaughtErrorReports;
            for (var i = 0; i < reports.Count; i++)
            {
                if (IsDue(ctx, reports[i], scope) && pushedSet.Add(reports[i].Boundary))
                {
                    InsertInTreeOrder(ctx, deduped, reports[i].Boundary, ref tree);
                }
            }
            tree?.Return();

            var ordered = bufferPool.RentCommitEntryList();
            OrderByNearestStagedAncestorPostOrder(
                deduped, pushedSet, static f => f, ordered, bufferPool.CommitEntryPostOrder,
                byTree: ctx.DeferredStackHoldsAReveal ? ctx : null);
            if (stack.Count == 0) ctx.DeferredStackHoldsAReveal = false;
            bufferPool.ReturnFiberSet(pushedSet);
            bufferPool.ReturnDeferredEntryList(popped);
            bufferPool.ReturnCommitEntryList(taken);
            bufferPool.ReturnCommitEntryList(deduped);
            return ordered;
        }

        private static bool HoldsFiber(List<ComponentFiber> entries, ComponentFiber fiber)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (ReferenceEquals(entries[i], fiber)) return true;
            }
            return false;
        }

        // The entry goes ahead of the first fiber it precedes in the tree. Its ancestors and descendants it
        // precedes neither way, and the post-order walk groups each under the nearest fiber of the batch above
        // it wherever it sits.
        private static void InsertInTreeOrder(
            ReconcilerContext ctx, List<ComponentFiber> deduped, ComponentFiber entry, ref LogicalElementTree? tree)
        {
            var slot = deduped.Count;
            for (var i = 0; i < deduped.Count; i++)
            {
                if (!OutputPrecedes(ctx, entry, deduped[i], ref tree)) continue;
                slot = i;
                break;
            }
            deduped.Insert(slot, entry);
        }

        // PrecedesInTreeOrder, with two branches under one parent compared by where their output sits: a row a VirtualList
        // mounts for a scroll joins the end of its host's Child chain, behind what the host renders after the list. A tie
        // keeps the chain's order, as FiberBatchScheduler.OutputStartsAfter leaves it.
        private static bool OutputPrecedes(
            ReconcilerContext ctx, ComponentFiber a, ComponentFiber b, ref LogicalElementTree? tree)
        {
            if (!TryBranchesUnderOneParent(a, b, out var branchOfA, out var branchOfB)) return false;
            tree ??= LogicalElementTree.Rent(ctx);
            var place = tree.PlaceOf(branchOfA, out var behindLast);
            var otherPlace = tree.PlaceOf(branchOfB, out var otherBehindLast);
            if (place != null && otherPlace != null)
            {
                if (tree.PlaceComesAfter(otherPlace, otherBehindLast, place, behindLast)) return true;
                if (tree.PlaceComesAfter(place, behindLast, otherPlace, otherBehindLast)) return false;
            }
            return ComesFirstInTheChildChain(branchOfA, branchOfB);
        }

        // Of two branches under one parent, the one earlier in its child list precedes. A fiber and its ancestor
        // or descendant read false both ways, as do two fibers with no common ancestor, one of which is a staged
        // deletion's Start that has unmounted since: a drain's fiber never meets it, so that deletion runs ahead of the
        // fiber (RunStagedDeletions).
        internal static bool PrecedesInTreeOrder(ComponentFiber a, ComponentFiber b)
            => TryBranchesUnderOneParent(a, b, out var branchOfA, out var branchOfB)
                && ComesFirstInTheChildChain(branchOfA, branchOfB);

        private static bool ComesFirstInTheChildChain(ComponentFiber a, ComponentFiber b)
        {
            // Both are children of one parent, so the walk meets one of them.
            for (var sibling = a.Parent!.Child; !ReferenceEquals(sibling, b); sibling = sibling!.Sibling)
            {
                if (ReferenceEquals(sibling, a)) return true;
            }
            return false;
        }

        private static bool TryBranchesUnderOneParent(
            ComponentFiber a, ComponentFiber b, out ComponentFiber ofA, out ComponentFiber ofB)
        {
            for (ofA = a; ofA.Parent != null; ofA = ofA.Parent)
            {
                for (var x = b; x != null; x = x.Parent)
                {
                    if (!ReferenceEquals(x.Parent, ofA.Parent)) continue;
                    ofB = x;
                    return !ReferenceEquals(ofA, ofB);
                }
            }
            ofB = b;
            return false;
        }

        // reportCutoff excludes a report caught after the batch delivering it was collected. CaughtErrorHandlerTests
        // holds the order the reports are delivered in.
        private static void DeliverCaughtErrors(ReconcilerContext ctx, ComponentFiber boundary, long reportCutoff)
        {
            var reports = ctx.PendingCaughtErrorReports;
            List<(Exception Error, ErrorInfo Info)>? due = null;
            var kept = 0;
            for (var i = 0; i < reports.Count; i++)
            {
                var report = reports[i];
                if (ReferenceEquals(report.Boundary, boundary) && report.Sequence < reportCutoff
                    && !HasLayoutEffectsWaiting(ctx, boundary))
                {
                    due ??= new List<(Exception Error, ErrorInfo Info)>();
                    due.Add((report.Error, report.Info));
                    continue;
                }
                reports[kept++] = report;
            }
            reports.RemoveRange(kept, reports.Count - kept);
            if (due == null) return;
            for (var i = 0; i < due.Count; i++)
            {
                FiberErrorBoundary.ReportCaughtError(ctx, boundary, due[i].Error, due[i].Info);
            }
        }

        internal static void CleanupAllLayoutEffects(ComponentFiber fiber)
            => HookEffectExecutor.CleanupAll(fiber, fiber.LayoutEffects, fiber.PendingLayoutEffects);

        // The deletion walk runs this for the fiber in the order it reached it (DeletionCommit), and the fiber's unmount calls it too
        // (FiberRenderer.Unmount). Each CleanupAll empties the lists it runs, so whichever call comes second finds
        // nothing left.
        internal static void CleanUpDeleted(
            ComponentFiber fiber, VisualElement? container = null, VisualElement? portal = null)
        {
            FiberWorkLoop.RunAsMutationOrLayoutWork(fiber, static deleted =>
            {
                CleanupAllInsertionEffects(deleted);
                CleanupAllLayoutEffects(deleted);
            });
            StageDeletedPassiveCleanups(fiber, container, portal);
        }

        // Schedules RunEffects exactly once at the next frame boundary.
        // Does not schedule duplicates even when multiple renders run consecutively.
        internal static void ScheduleRunEffects(ComponentFiber fiber)
        {
            if (fiber.PendingEffects == null || fiber.PendingEffects.Count == 0) return;
            if (fiber.EffectFlushScheduled) return;
            if (fiber.MountPoint == null) return;
            fiber.EffectFlushScheduled = true;
            // Register the fiber into the context-level pending set and schedule a single tree-wide
            // drain (instead of one schedule.Execute(RunEffects) per fiber). The drain runs ALL
            // pending fibers' passive cleanups before ANY setup, both phases post-order
            // (child-before-parent) — the 2-phase passive commit. The per-fiber callback path
            // could only run a fiber's own cleanup+setup pair in scheduler order, never grouping
            // cleanups vs setups across fibers. Timing is unchanged: the drain still fires
            // asynchronously on the host scheduler (post-paint), not synchronously like layout effects.
            var context = fiber.Reconciler?.Context;
            if (context == null)
            {
                // No shared context (defensive): fall back to the standalone single-fiber drain.
                // MUTANT_SURVIVES(equivalent, line removed): only an unmounted fiber reaches here, and none is mounted again.
                // A fiber that has rendered loses its Reconciler only once Unmount has cleared IsMounted, and the runtime
                // mounts a fiber only from the call that created it, so the RunEffects scheduled here returns at its
                // IsMounted check; the flag the removal leaves set is read only above, and whichever way it reads,
                // nothing it gates runs an effect of an unmounted fiber.
                ScheduleStandaloneEffectRun(fiber.MountPoint, fiber);
                return;
            }
            if (context.PendingPassiveEffectFiberSet.Add(fiber))
            {
                context.PendingPassiveEffectFibers.Add(fiber);
                ChildListWrites.UndoablePass?.UndoPassiveEnrolment(new PassiveEnrolment(context, fiber));
            }
            ArmPassiveDrain(context);
        }

        internal readonly record struct PassiveEnrolment(ReconcilerContext Context, ComponentFiber Fiber)
        {
            internal void Undo()
            {
                Context.PendingPassiveEffectFiberSet.Remove(Fiber);
                Context.PendingPassiveEffectFibers.Remove(Fiber);
                Fiber.EffectFlushScheduled = false;
            }
        }

        // Kept out of ScheduleRunEffects, whose every call would otherwise build this closure
        // (RenderCommitAllocationTests).
        private static void ScheduleStandaloneEffectRun(VisualElement mountPoint, ComponentFiber fiber)
        {
            var host = HostSchedulers.For(fiber);
            host.Schedule(mountPoint, () => host.Run(fiber.MountPoint, fiber, RunScheduledEffects));
        }

        private static void RunScheduledEffects(ComponentFiber fiber)
        {
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.PassiveFlush, fiber, null, fiber,
                    static held => RunScheduledEffects(held));
                return;
            }
            FiberExecutionContext.Enter<ComponentFiber>(null, fiber, static run => RunEffects(run));
        }

        // The contexts that have staged passive work since the start of an entry last took them off, in the order each
        // staged it first. React keeps one root's passive effects pending and flushes them before it renders or commits
        // anything; here each context keeps its own, and an entry starts by running theirs
        // (FlushEveryContextsPendingPassiveWork).
        private static readonly List<ReconcilerContext> s_withPendingPassiveWork = new();

        // Ahead of the returns below, since a context with no anchor arms no drain and its work still waits for an entry.
        private static void ArmPassiveDrain(ReconcilerContext context)
        {
            if (!s_withPendingPassiveWork.Contains(context)) s_withPendingPassiveWork.Add(context);
            if (context.PassiveEffectDrainScheduled) return;
            // One drain serves the whole context and only that drain clears the latch below, so the
            // registration has to sit on a host outliving any single subtree: the batch scheduler's
            // tree-stable anchor, the same hazard SetAnchor exists for, one level out. Whichever fiber
            // stages first is the one that registers, and that is routinely a descendant.
            // PassiveEffectDrainHostTests fails if this moves back onto the staging fiber's MountPoint.
            var anchor = context.BatchScheduler.Anchor;
            // Armed only for a registration that actually happened: a context whose scheduler has no anchor
            // must not latch a drain nothing will run. That the production mount path sets the anchor before
            // any fiber stages — so this return is never on it — is held by PassiveEffectDrainArmingTests.
            if (anchor == null) return;
            context.PassiveEffectDrainScheduled = true;
            context.PassiveEffectDrainAnchor = anchor;
            context.HostScheduler.Schedule(anchor, context.PassiveEffectDrainCallback ??= PassiveEffectDrainCallback(context));
        }

        // Runs under the element the drain was armed on, which stays on the context when a dispose between the arming
        // and the run nulls the scheduler's anchor. One field serves every registration still waiting, since each
        // arming writes the same element: a context's anchor is set once.
        private static Action PassiveEffectDrainCallback(ReconcilerContext context)
            => () => context.HostScheduler.Run(
                context.PassiveEffectDrainAnchor, context, static ctx => DrainScheduledPassiveEffects(ctx));

        private static void DrainScheduledPassiveEffects(ReconcilerContext context)
        {
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.PassiveFlush, context, context.BatchScheduler, context,
                    static held => DrainScheduledPassiveEffects(held));
                return;
            }
            // The entry runs the drain as it starts (FiberExecutionContext.Enter).
            FiberExecutionContext.Enter(context.BatchScheduler, context, static _ => { });
        }

        // An exit with nothing to animate, whose child the pass that just ended removed, settles in the
        // passive-effect flush, after the effects that flush runs, as Framer Motion settles it after that commit.
        // A context with no scheduler anchor, a bare Reconciler, has no flush to wait for and completes at once.
        internal static void StagePassiveCompletion(ReconcilerContext context, Action complete)
        {
            if (context.BatchScheduler.Anchor == null)
            {
                complete();
                return;
            }
            context.PendingPassiveCompletions.Add(complete);
            ArmPassiveDrain(context);
        }

        // Run whether or not the presence's owner has unmounted since staging: an inner presence that leaves with
        // its enclosing child is gone by the flush, and Framer Motion still calls its onExitComplete.
        private static void RunPassiveCompletions(ReconcilerContext context)
        {
            if (context.PendingPassiveCompletions.Count == 0) return;
            var completions = context.PendingPassiveCompletions.ToArray();
            context.PendingPassiveCompletions.Clear();
            foreach (var complete in completions) complete();
        }

        // Tree-ordered, 2-phase passive (UseEffect) commit across every fiber staged in the current
        // batch. Phase 1 runs every pending fiber's effect cleanups; phase 2 runs every pending
        // fiber's effect setups. Both phases walk the staged fibers in post-order
        // (child-before-parent) so a child's passive effect commits before its parent's — mirroring
        // the layout-effect drain's ordering, but deferred to the post-paint scheduler tick rather
        // than committed synchronously. Reconstructs post-order from fiber.Parent ancestry
        // the same way TakeBatch does for the layout commit.
        private static void DrainPassiveEffects(ReconcilerContext context)
        {
            UnityEngine.Debug.Assert(FiberExecutionContext.IsSet, "A passive flush ran with no entry on the stack.");
            context.PassiveEffectDrainScheduled = false;
            // Snapshot and clear the staged set before running: an effect setup can synchronously
            // stage further passive effects (setState in a UseEffect), which must enqueue a NEW drain
            // rather than mutate the list we are iterating.
            if (!HasPassiveWork(context)) return;
            context.EffectCommitDepth++;
            context.PassiveDrainDepth++;
            FiberWorkLoop.SetTransitionsAside();
            try
            {
                RunPassivePhases(context);
#if UNITY_EDITOR
                context.StrictMounts.Run(context);
#endif
                RunPassiveCompletions(context);
            }
            finally
            {
                FiberWorkLoop.HandTransitionsBack();
                context.PassiveDrainDepth--;
                context.EffectCommitDepth--;
            }
            CommitStrandedLayoutWork(context);
            // React's passive flush ends by flushing sync work, so a store hook's forced re-render renders before
            // the drain returns rather than on a later tick. Inside an immediate drain, that drain's own passes do.
            if (context.EffectCommitDepth == 0) context.BatchScheduler.FlushSyncWorkAfterPassiveEffects();
        }

        // Runs where an entry starts (FiberExecutionContext.Enter), outside every render, commit and passive flush, since
        // those run inside an entry. It runs in the entry's own host pass rather than in a bracket of each context's
        // anchor, which placed a transition a forced re-render asks for one pass early (TransitionFrameSchedulingTests).
        // A context comes off the list before its work runs, and what that work stages puts it back behind the others.
        // What the work of the root the entry is for (owner) throws leaves the entry as its body's would, so the
        // nested-update error that root's own work reaches is thrown to that root's caller. What another root's work
        // throws is logged and stands that root down for the release, as an exception leaving its own entry does, and the
        // entry goes on: React captures what an effect throws for that effect's root, the nested-update error a setState
        // there raises among it, so none of it reaches the caller of another root's work.
        internal static void FlushEveryContextsPendingPassiveWork(FiberBatchScheduler? owner)
        {
            UnityEngine.Debug.Assert(!ChildListWrites.PassIsOpen, "Passive effects ran inside an open pass.");
            while (s_withPendingPassiveWork.Count > 0)
            {
                var context = s_withPendingPassiveWork[0];
                s_withPendingPassiveWork.RemoveAt(0);
                try
                {
                    FlushPendingPassiveEffectsWork(context);
                }
                catch (Exception thrown) when (context.BatchScheduler != owner)
                {
                    FiberExecutionContext.StandDown(context.BatchScheduler);
                    UnityEngine.Debug.LogException(thrown);
                }
            }
        }

        private static bool HasPassiveWork(ReconcilerContext context)
            => context.PendingPassiveEffectFibers.Count > 0 || context.PendingPassiveDeletions.Count > 0
                || context.PendingPassiveCompletions.Count > 0;

        private static void RunPassivePhases(ReconcilerContext context)
        {
            var ordered = context.BufferPool.RentFiberList();
            try
            {
                RunPassivePhases(context, ordered);
            }
            finally
            {
                context.BufferPool.ReturnFiberList(ordered);
            }
        }

        private static void RunPassivePhases(ReconcilerContext context, List<ComponentFiber> ordered)
        {
            OrderFibersPostOrder(context, context.PendingPassiveEffectFibers, ordered);
            context.PendingPassiveEffectFibers.Clear();
            context.PendingPassiveEffectFiberSet.Clear();
            // A tree a Suspense hides runs none of the passive work its render queued, as React commits none of
            // that render; ShowLayoutEffects schedules what is held for the reveal.
            RemoveHeldWhileHidden(context, ordered);
            RemoveHeldWhileParked(context, ordered);
            var deletions = context.PendingPassiveDeletions.Count == 0
                ? Array.Empty<StagedDeletion>()
                : context.PendingPassiveDeletions.ToArray();
            context.PendingPassiveDeletions.Clear();

            // Phase 1: all cleanups, post-order, the deleted components' among them. Clear EffectFlushScheduled here
            // so a cleanup that re-stages the same fiber re-arms scheduling cleanly.
            var nextDeletion = 0;
            for (var i = 0; i < ordered.Count; i++)
            {
                var fiber = ordered[i];
                fiber.EffectFlushScheduled = false;
                if (!fiber.IsMounted) continue;
                nextDeletion = RunStagedDeletions(context, deletions, nextDeletion, fiber);
                HookEffectExecutor.RunCleanups(fiber, fiber.PendingEffects);
            }
            RunStagedDeletions(context, deletions, nextDeletion, updated: null);

            // Phase 2: all setups, post-order, after every cleanup.
            for (var i = 0; i < ordered.Count; i++)
            {
                var fiber = ordered[i];
                if (!fiber.IsMounted)
                {
                    fiber.PendingEffects?.Clear();
                    continue;
                }
                HookEffectExecutor.RunFactoriesAndClear(fiber, fiber.PendingEffects);
            }
        }

        private static void RemoveHeldWhileHidden(ReconcilerContext context, List<ComponentFiber> ordered)
        {
            var kept = 0;
            for (var i = 0; i < ordered.Count; i++)
            {
                var fiber = ordered[i];
                if (!fiber.LayoutEffectsHidden)
                {
                    ordered[kept++] = fiber;
                    continue;
                }
                fiber.EffectFlushScheduled = false;
                if (!HoldsACleanup(fiber.PendingEffects)) continue;
                context.PassiveCleanupsHeldWhileHidden.Add(fiber);
                NoteHeldPassiveWork(context);
            }
            ordered.RemoveRange(kept, ordered.Count - kept);
        }

        private static void RemoveHeldWhileParked(ReconcilerContext context, List<ComponentFiber> ordered)
        {
            var kept = 0;
            for (var i = 0; i < ordered.Count; i++)
            {
                var fiber = ordered[i];
                if (HoldWhileParked(context, fiber)) continue;
                ordered[kept++] = fiber;
            }
            ordered.RemoveRange(kept, ordered.Count - kept);
        }

        // The passive work of a fiber a parked pass rendered waits with that fiber's layout work on the deferred
        // stack (IsHeld), until the commit that takes the entry stages it again.
        private static bool HoldWhileParked(ReconcilerContext context, ComponentFiber fiber)
        {
            foreach (var entry in context.DeferredInlineLayoutEffectFibers)
            {
                if (!ReferenceEquals(entry.Fiber, fiber) || !IsHeld(context, entry.Pass)) continue;
                context.PassiveEffectFibersHeldByParkedPass.Add(fiber);
                NoteHeldPassiveWork(context);
                return true;
            }
            return false;
        }

        // The passive drain runs fibers in the order they were staged (OrderFibersPostOrder), and the fibers of a
        // commit were staged as their passes rendered them, its roots in the order a drain flushed them
        // (CommitLayoutBatch). They move to the end of the staged list in the commit's own order, the tree's, as
        // React's commit walks the tree for its passive effects as for its layout effects; what earlier commits
        // staged stays ahead of them.
        private static void StageInCommitOrder(ReconcilerContext ctx, List<ComponentFiber> ordered)
        {
            var staged = ctx.PendingPassiveEffectFibers;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (!ctx.PendingPassiveEffectFiberSet.Contains(ordered[i])) continue;
                staged.Remove(ordered[i]);
                staged.Add(ordered[i]);
            }
        }

        // Runs when a layout commit ends, a throwing one included, since the commit that completes a pass is the one
        // that takes its entries off the deferred stack. A fiber whose entry is still there keeps waiting: the
        // commit that takes it is the one whose layout effects run first.
        private static void StageReleasedPassiveEffects(ReconcilerContext ctx)
        {
            var held = ctx.PassiveEffectFibersHeldByParkedPass;
            var kept = 0;
            for (var i = 0; i < held.Count; i++)
            {
                var fiber = held[i];
                if (HasLayoutEffectsWaiting(ctx, fiber))
                {
                    held[kept++] = fiber;
                    continue;
                }
                if (ctx.PendingPassiveEffectFiberSet.Add(fiber)) ctx.PendingPassiveEffectFibers.Add(fiber);
                ArmPassiveDrain(ctx);
            }
            held.RemoveRange(kept, held.Count - kept);
        }

        // What waited on the discarded pass's layout commit waits no longer; the fibers it mounted are gone.
        internal static void ReleaseHoldsOfDiscardedPass(ReconcilerContext ctx)
        {
            ctx.PassiveEffectFibersHeldByParkedPass.RemoveAll(static fiber => fiber.IsDisposed);
            StageReleasedPassiveEffects(ctx);
        }

        // Reconstructs a post-order (child-before-parent, left-to-right) sequence over an arbitrary
        // subset of fibers using fiber.Parent ancestry — the same grouping
        // TakeBatch performs for layout effects. A fiber whose
        // nearest staged ancestor is present is emitted before that ancestor; staged roots keep their
        // relative staging order (siblings are staged left-to-right during reconcile).
        private static void OrderFibersPostOrder(
            ReconcilerContext context, List<ComponentFiber> staged, List<ComponentFiber> result)
        {
            var bufferPool = context.BufferPool;
            var stagedSet = bufferPool.RentFiberSet();
            for (var i = 0; i < staged.Count; i++) stagedSet.Add(staged[i]);
            OrderByNearestStagedAncestorPostOrder(staged, stagedSet, static f => f, result, bufferPool.FiberPostOrder);
            bufferPool.ReturnFiberSet(stagedSet);
        }

        // The one post-order-by-nearest-staged-ancestor implementation shared by the layout-effect drain
        // and the passive-effect drain: each staged entry is
        // grouped under its NEAREST staged ancestor — non-staged intermediates are skipped, so wrapper-mount
        // subtrees whose middle ancestors did not stage collapse naturally — then an iterative post-order
        // DFS over the resulting forest emits children before their parent into result, roots in their
        // relative staging order. Iterative (stack-based, recursion-free) to prevent .NET stack overflow on
        // deep inline-mount chains (1k+ nested Provider / Memo subtrees); the same iterative pattern that
        // FiberTreeTraversal.Visit documented away. fiberOf must be a compiler-cached static lambda. The grouping
        // collections are one set per element type on the context rather than rented, since nothing this walk
        // calls can start another walk. With byTree the entries under one ancestor, none of which is another's ancestor, are
        // put in the tree's order first.
        private static void OrderByNearestStagedAncestorPostOrder<T>(
            List<T> staged, HashSet<ComponentFiber> stagedSet, Func<T, ComponentFiber> fiberOf, List<T> result,
            ReconcilerBufferPool.PostOrderBuffers<T> buffers, ReconcilerContext? byTree = null)
        {
            // A lone entry has no staged ancestor to be grouped under.
            if (staged.Count == 1)
            {
                result.Add(staged[0]);
                return;
            }
            var childrenByParent = buffers.ChildrenByParent;
            var roots = buffers.Roots;
            var workStack = buffers.Work;
            try
            {
                for (var i = 0; i < staged.Count; i++)
                {
                    var entry = staged[i];
                    var ancestor = fiberOf(entry).Parent;
                    while (ancestor != null && !stagedSet.Contains(ancestor)) ancestor = ancestor.Parent;
                    if (ancestor == null)
                    {
                        roots.Add(entry);
                    }
                    else
                    {
                        if (!childrenByParent.TryGetValue(ancestor, out var list))
                        {
                            list = buffers.RentChildList();
                            childrenByParent[ancestor] = list;
                        }
                        list.Add(entry);
                    }
                }

                if (byTree != null)
                {
                    SortByTree(byTree, roots, fiberOf);
                    foreach (var children in childrenByParent.Values) SortByTree(byTree, children, fiberOf);
                }

                for (var r = 0; r < roots.Count; r++)
                {
                    workStack.Push((0, roots[r]));
                    while (workStack.Count > 0)
                    {
                        var (childIndex, entry) = workStack.Pop();
                        if (childrenByParent.TryGetValue(fiberOf(entry), out var children)
                            && childIndex < children.Count)
                        {
                            // Resume the parent after this child's subtree completes, then descend.
                            workStack.Push((childIndex + 1, entry));
                            workStack.Push((0, children[childIndex]));
                            continue;
                        }
                        result.Add(entry);
                    }
                }
            }
            finally
            {
                buffers.Clear();
            }
        }

        // An insertion sort, which passes over a list already in order at one comparison an entry.
        private static void SortByTree<T>(ReconcilerContext ctx, List<T> entries, Func<T, ComponentFiber> fiberOf)
        {
            LogicalElementTree? tree = null;
            for (var i = 1; i < entries.Count; i++)
            {
                var entry = entries[i];
                var j = i - 1;
                while (j >= 0 && OutputPrecedes(ctx, fiberOf(entry), fiberOf(entries[j]), ref tree))
                {
                    entries[j + 1] = entries[j];
                    j--;
                }
                entries[j + 1] = entry;
            }
            tree?.Return();
        }

        // Runs async effects in 2-pass order (all cleanup → all effect) for a single fiber. Retained
        // for the no-shared-context fallback in ScheduleRunEffects and for the test
        // flush helper. Does nothing if already unmounted (a deleted fiber's cleanups run from StageDeletedPassiveCleanups).
        private static void RunEffects(ComponentFiber fiber)
        {
            UnityEngine.Debug.Assert(FiberExecutionContext.IsSet, "A passive flush ran with no entry on the stack.");
            fiber.EffectFlushScheduled = false;
            if (!fiber.IsMounted) return;
            HookEffectExecutor.RunPendingEffects(fiber, fiber.PendingEffects);
        }

        // A deleted component's UseEffect cleanups, taken off it where its deletion reached it. Start is the nearest
        // component outside the deletion, where the search for what a cleanup throws starts; Container is the element
        // whose children the deletion took the component's output out of, where one was named.
        internal readonly struct StagedDeletion
        {
            internal readonly ComponentFiber Fiber;
            internal readonly ComponentFiber? Start;
            internal readonly VisualElement? Container;
            // The placeholder of the Portal whose children the deleting reconcile was of, if it was one's.
            internal readonly VisualElement? Portal;
            internal readonly Action[] Cleanups;

            internal StagedDeletion(ComponentFiber fiber, ComponentFiber? start, VisualElement? container,
                VisualElement? portal, Action[] cleanups)
            {
                Fiber = fiber;
                Start = start;
                Container = container;
                Portal = portal;
                Cleanups = cleanups;
            }
        }

        // React runs a deleted component's passive cleanups in the passive phase after the commit's layout effects,
        // so they wait for the context's next passive drain (RunStagedDeletions). The delegates leave the fiber now: a
        // remount of it builds its effect list afresh.
        internal static void StageDeletedPassiveCleanups(
            ComponentFiber fiber, VisualElement? container, VisualElement? portal)
        {
            fiber.EffectFlushScheduled = false;
            fiber.PendingEffects?.Clear();
            var cleanups = TakeCleanups(fiber.Effects);
            fiber.Effects?.Clear();
            if (cleanups == null) return;
            var staged = new StagedDeletion(fiber, NearestAncestorLeftMounted(fiber), container, portal, cleanups);
            var context = fiber.Reconciler?.Context;
            if (context == null)
            {
                RunStagedDeletion(staged);
                return;
            }
            context.PendingPassiveDeletions.Add(staged);
            ArmPassiveDrain(context);
        }

        // Null where there are none.
        private static Action[]? TakeCleanups(List<HookEffectSlot>? effects)
        {
            var count = 0;
            if (effects != null)
            {
                foreach (var effect in effects)
                {
                    if (effect.Cleanup != null) count++;
                }
            }
            if (count == 0) return null;
            var cleanups = new Action[count];
            var next = 0;
            foreach (var effect in effects!)
            {
                if (effect.Cleanup == null) continue;
                cleanups[next++] = effect.Cleanup;
                effect.Cleanup = null;
            }
            return cleanups;
        }

        // Read now, while each fiber on the way still links to its parent: disposal detaches it, so the drain could not
        // pass over one disposed outside a marked deletion. The mount root is not passed over, as
        // ComponentBoundarySearch.PropagateFrom does not pass over it.
        private static ComponentFiber? NearestAncestorLeftMounted(ComponentFiber fiber)
        {
            var start = fiber.IsBeingDeleted ? fiber.NearestAncestorOutsideTheDeletion : fiber.Parent;
            while (start is { IsMountRoot: false } && (start.IsDisposed || start.IsBeingDeleted))
            {
                start = start.IsBeingDeleted ? start.NearestAncestorOutsideTheDeletion : start.Parent;
            }
            return start;
        }

        // From the first, each ahead of the first of the drain's updated fibers that does not come first
        // (UpdatedComesFirst). updated is null for the rest. Returns the index of the first left to run.
        private static int RunStagedDeletions(
            ReconcilerContext context, StagedDeletion[] staged, int from, ComponentFiber? updated)
        {
            for (; from < staged.Length; from++)
            {
                if (updated != null && UpdatedComesFirst(context, staged[from], updated)) break;
                RunStagedDeletion(staged[from]);
            }
            return from;
        }

        // The deletion's place is the element PlaceElement names, and otherwise Start. An updated fiber comes first
        // where its output comes before that element (one below Start), or where it precedes Start in tree order. A
        // Start that has unmounted since precedes no fiber of the drain, so its deletion runs ahead. The tree is read
        // afresh for each comparison, since a cleanup run between two of them can change it.
        private static bool UpdatedComesFirst(ReconcilerContext context, in StagedDeletion deletion, ComponentFiber updated)
        {
            var start = deletion.Start;
            if (start == null) return false;
            var tree = LogicalElementTree.Rent(context);
            var element = PlaceElement(context, tree, deletion, start);
            var updatedFirst = false;
            if (element == null || !IsBelow(updated, start))
            {
                updatedFirst = PrecedesInTreeOrder(updated, start);
            }
            else
            {
                var place = tree.PlaceOf(updated, out var behindLast);
                if (place != null)
                {
                    updatedFirst = tree.PlaceComesAfter(element, atEnd: false, place, behindLast)
                        || StandsInFrontOf(updated, element, place, behindLast);
                }
            }
            tree.Return();
            return updatedFirst;
        }

        // A fiber holding no rows stands in front of the row its slot holds, which is ahead of that row itself, though
        // PlaceOf names the two alike.
        private static bool StandsInFrontOf(
            ComponentFiber fiber, VisualElement element, VisualElement place, bool behindLast)
        {
            if (behindLast) return false;
            // MUTANT_SURVIVES(equivalent, clause removed): a fiber below start that holds rows does not start at an
            // element start rendered.
            return fiber.MountSlotCount == 0 && ReferenceEquals(place, element);
        }

        // What stands for React's parent of the deletion: the container where start's rows hold it, and for a child of
        // a Portal the Portal's placeholder, which stands where the Portal was declared. Null where neither lies under
        // the element start's rows are children of.
        private static VisualElement? PlaceElement(
            ReconcilerContext context, LogicalElementTree tree, in StagedDeletion deletion, ComponentFiber start)
        {
            var element = deletion.Container;
            if (element == null || !start.IsMounted || start.MountPoint == null) return null;
            var placeholder = deletion.Portal;
            if (placeholder != null && ReferenceEquals(TargetOfPortal(context, placeholder), element))
            {
                element = placeholder;
            }
            else
            {
                foreach (var portal in context.PortalState.Values)
                {
                    if (ReferenceEquals(portal.Target, element)) return null;
                }
            }
            var rowParent = tree.RowParentOf(start);
            if (ReferenceEquals(element, rowParent)) return null;
            for (var e = tree.ParentOf(element); e != null; e = tree.ParentOf(e))
            {
                if (ReferenceEquals(e, rowParent)) return element;
            }
            return null;
        }

        private static VisualElement? TargetOfPortal(ReconcilerContext context, VisualElement placeholder)
            => context.PortalState.TryGetValue(placeholder, out var portal) ? portal.Target : null;

        private static bool IsBelow(ComponentFiber fiber, ComponentFiber ancestor)
        {
            for (var f = fiber.Parent; f != null; f = f.Parent)
            {
                if (ReferenceEquals(f, ancestor)) return true;
            }
            return false;
        }

        // Where the owner of a context disposes it, as React flushes the passive effects of a root's unmount as its
        // commit ends, rather than at whichever entry next drains the context.
        internal static void RunStagedDeletions(ReconcilerContext context)
        {
            while (context.PendingPassiveDeletions.Count > 0)
            {
                var staged = context.PendingPassiveDeletions.ToArray();
                context.PendingPassiveDeletions.Clear();
                RunStagedDeletions(context, staged, 0, updated: null);
            }
        }

        // With no transition current, as React's passive flush runs them. What one throws is captured from Start, as
        // React's captureCommitPhaseError starts from the deletion's nearest mounted ancestor; a Start since deleted
        // passes the search on to the nearest component outside that deletion (ComponentBoundarySearch.PropagateFrom).
        private static void RunStagedDeletion(StagedDeletion staged)
        {
            FiberWorkLoop.SetTransitionsAside();
            try
            {
                foreach (var cleanup in staged.Cleanups)
                {
                    try
                    {
                        cleanup();
                    }
                    catch (Exception ex)
                    {
                        ComponentBoundarySearch.CaptureAt(staged.Start, staged.Fiber, ex);
                    }
                }
            }
            finally
            {
                FiberWorkLoop.HandTransitionsBack();
            }
        }

        // Whether any context owes a UseEffect cleanup: a deleted component's, or one whose deps changed, staged for the
        // next drain or kept from it for a hidden tree's reveal or a parked pass's commit. A context staging either is
        // on s_withPendingPassiveWork until an entry takes the list, and the drain each entry starts with empties the
        // staged lists, keeping what it holds back in the two that NoteHeldPassiveWork registers the context for. A
        // parked pass's cleanup is released only by a later layout commit of its context, so a root whose parked pass
        // does not resume, one whose element has left its panel, keeps this true until it is attached again or disposed.
        internal static bool AnyPassiveCleanupPending()
        {
            foreach (var context in s_withPendingPassiveWork)
            {
                if (context.PendingPassiveDeletions.Count > 0) return true;
                foreach (var fiber in context.PendingPassiveEffectFibers)
                {
                    if (HoldsACleanup(fiber.PendingEffects)) return true;
                }
            }
            for (var i = s_withHeldPassiveWork.Count - 1; i >= 0; i--)
            {
                var context = s_withHeldPassiveWork[i];
                if (!context.IsDisposed && HoldsAHeldCleanup(context)) return true;
                s_withHeldPassiveWork.RemoveAt(i);
            }
            return false;
        }

        // The contexts whose drain has held a cleanup back since a check last found none held there.
        private static readonly List<ReconcilerContext> s_withHeldPassiveWork = new();

        private static void NoteHeldPassiveWork(ReconcilerContext context)
        {
            if (!s_withHeldPassiveWork.Contains(context)) s_withHeldPassiveWork.Add(context);
        }

        private static bool HoldsAHeldCleanup(ReconcilerContext context)
        {
            context.PassiveCleanupsHeldWhileHidden.RemoveWhere(static fiber => !fiber.IsMounted || !HoldsACleanup(fiber.PendingEffects));
            if (context.PassiveCleanupsHeldWhileHidden.Count > 0) return true;
            foreach (var fiber in context.PassiveEffectFibersHeldByParkedPass)
            {
                if (fiber.IsMounted && HoldsACleanup(fiber.PendingEffects)) return true;
            }
            return false;
        }

        private static bool HoldsACleanup(List<HookEffectSlot>? pending)
        {
            if (pending == null) return false;
            foreach (var effect in pending)
            {
                if (effect.Cleanup != null) return true;
            }
            return false;
        }

        // Synchronously runs the 2-phase passive-effect drain (all cleanups before all setups, post-order) of the
        // contexts holding pending work, rootFiber's where it holds any, where the entry it opens starts
        // (FiberExecutionContext.Enter). Mirrors the production post-paint drain but fires immediately, so tests /
        // Editor tooling observe the passive ordering without waiting for the host scheduler.
        public static void FlushPendingPassiveEffects(ComponentFiber rootFiber)
        {
            var context = rootFiber?.Reconciler?.Context;
            if (context == null)
            {
                // No shared context (defensive): fall back to the single-fiber flush.
                if (rootFiber != null) RunScheduledEffects(rootFiber);
                return;
            }
            FlushPendingPassiveEffects(context);
        }

        internal static void FlushPendingPassiveEffects(ReconcilerContext context)
        {
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.PassiveFlush, context.BatchScheduler,
                    context.BatchScheduler, context, static held => FlushPendingPassiveEffects(held));
                return;
            }
            FiberExecutionContext.Enter(context.BatchScheduler, context, static _ => { });
        }

        internal static void FlushPendingPassiveEffectsWork(ReconcilerContext context)
        {
            // React refuses to flush passive effects inside a commit ("Cannot flush passive effects while already
            // rendering"), a passive flush being one. Reached from a layout commit or from an effect this context's
            // drain is running, what is pending is left to the drain its staging armed, or to the loop below where
            // that loop is the caller.
            if (context.EffectCommitDepth > 0) return;
            // An effect setup may setState and stage a fresh batch synchronously; drain until quiescent.
            // Bounded to surface a runaway effect-stages-effect loop as a test failure rather than a hang.
            var guard = 0;
            while (HasPassiveWork(context))
            {
                if (guard++ > 10000)
                {
                    throw new InvalidOperationException(
                        "FlushPendingPassiveEffects: passive effects kept re-staging without settling.");
                }
                DrainPassiveEffects(context);
            }
        }

        #endregion
    }
}
