using System;
using System.Collections.Generic;

namespace Velvet
{
    // One fiber's render under a Suspense primary that retains what it had committed. Its hook state is committed
    // only if the Suspense shows the primary, so the two counts are the lengths of the fiber's pending-effect lists
    // before the render, which a render the Suspense discards is cut back to.
    internal readonly record struct SuspenseRender(
        ComponentFiber Fiber, int InsertionBefore, int PassiveBefore, bool Transition);

    // Commit-of-hooks helpers: promote a settled render attempt's staged hook state to the
    // committed baseline, and run the layout-phase imperative-handle commit. Extracted from the
    // render core (FiberRenderer.RenderAndReconcile calls the four Commit* helpers + the
    // render-phase rollback; FiberEffects / NotifyAsyncResourceCompleted run the imperative
    // handles after subtree commit).
    internal static class FiberHookCommit
    {
        // The settle of a render the Suspense shows.
        internal static void CommitSuspenseRender(SuspenseRender render)
        {
            FiberBeginWork.CommitSettledEffects(render.Fiber);
            DetachedHost.SettleCapturesOf(render.Fiber, kept: true);
        }

        // A render the Suspense does not show queues no effect and promotes no deps, so the next render compares
        // against what was last committed, and that next render is owed. The fiber is marked dirty with no lane
        // queued, so no flush renders it on its own and the walk that reveals the primary does.
        internal static void DiscardSuspenseRender(SuspenseRender render)
        {
            DiscardRenderedWork(render);
            render.Fiber.IsDirty = true;
        }

        // The effects a render queued, cut back to the lengths they had before it.
        internal static void DiscardRenderedWork(SuspenseRender render)
        {
            var fiber = render.Fiber;
            DetachedHost.SettleCapturesOf(fiber, kept: false);
            fiber.PendingLayoutEffects?.Clear();
            TruncateTo(fiber.PendingInsertionEffects, render.InsertionBefore);
            TruncateTo(fiber.PendingEffects, render.PassiveBefore);
        }

        // Rolls a discarded render-phase attempt's effect registrations back to the committed footprint.
        // Effect slots only grow during a render (RegisterEffect appends; LastDeps is never mutated), so
        // truncating the slot and pending lists to their committed lengths is sufficient to undo the attempt;
        // the settled attempt then re-registers from the committed baseline.
        internal static void DiscardRenderPhaseAttemptEffects(ComponentFiber fiber, in EffectFootprint committed)
        {
            TruncateTo(fiber.LayoutEffects, committed.LayoutEffects);
            TruncateTo(fiber.InsertionEffects, committed.InsertionEffects);
            TruncateTo(fiber.Effects, committed.Effects);
            TruncateTo(fiber.PendingLayoutEffects, committed.PendingLayoutEffects);
            TruncateTo(fiber.PendingInsertionEffects, committed.PendingInsertionEffects);
            TruncateTo(fiber.PendingEffects, committed.PendingEffects);
        }

        // The lengths of a fiber's six effect lists at one instant. Captured and restored as a unit because a
        // rollback that truncated some lists and not others would leave a discarded attempt's registrations
        // interleaved with the committed ones, which no later pass can tell apart.
        internal readonly struct EffectFootprint
        {
            internal int LayoutEffects { get; init; }
            internal int InsertionEffects { get; init; }
            internal int Effects { get; init; }
            internal int PendingLayoutEffects { get; init; }
            internal int PendingInsertionEffects { get; init; }
            internal int PendingEffects { get; init; }
        }

        internal static EffectFootprint CaptureEffectFootprint(ComponentFiber fiber) => new()
        {
            LayoutEffects = fiber.LayoutEffects?.Count ?? 0,
            InsertionEffects = fiber.InsertionEffects?.Count ?? 0,
            Effects = fiber.Effects?.Count ?? 0,
            PendingLayoutEffects = fiber.PendingLayoutEffects?.Count ?? 0,
            PendingInsertionEffects = fiber.PendingInsertionEffects?.Count ?? 0,
            PendingEffects = fiber.PendingEffects?.Count ?? 0,
        };

        internal static void TruncateTo(List<HookEffectSlot>? list, int count)
        {
            if (list != null && list.Count > count)
            {
                list.RemoveRange(count, list.Count - count);
            }
        }

        internal static void CommitStateSlots(List<HookStateSlot>? slots)
        {
            if (slots == null) return;
            for (var i = 0; i < slots.Count; i++)
            {
                slots[i].Commit();
            }
        }

        internal static void UndoStateCommits(List<HookStateSlot>? slots)
        {
            if (slots == null) return;
            for (var i = 0; i < slots.Count; i++)
            {
                slots[i].UndoCommit();
            }
        }

        internal static void CommitStoreSlots(List<HookStoreSlot>? slots)
        {
            if (slots == null) return;
            for (var i = 0; i < slots.Count; i++)
            {
                slots[i].Commit();
            }
        }

        internal static void CommitCallbackSlots(List<HookCallbackSlot>? slots)
        {
            if (slots == null) return;
            for (var i = 0; i < slots.Count; i++)
            {
                slots[i].Callback = slots[i].NextCallback;
                slots[i].LastDeps = slots[i].NextDeps;
            }
        }

        internal static void CommitMemoSlots(List<HookMemoSlot>? slots)
        {
            if (slots == null) return;
            for (var i = 0; i < slots.Count; i++)
            {
                slots[i].LastDeps = slots[i].NextDeps;
                slots[i].CachedResult = slots[i].NextCachedResult;
                slots[i].CachedValue = slots[i].NextCachedValue;
            }
        }

        internal static void CommitMemoValueSlots(List<HookMemoValueSlot>? slots)
        {
            if (slots == null) return;
            for (var i = 0; i < slots.Count; i++)
            {
                slots[i].Commit();
            }
        }

        // Layout-phase commit for UseImperativeHandle slots: adopts a swapped HandleRef, invokes the
        // staged factory (when deps changed), writes the resulting handle into the parent ref, and
        // advances LastDeps. All slot mutation lives here (not split across render-phase) so a
        // time-sliced or async-resumed render that arrives before this layout phase fires does not
        // observe stale-but-promoted LastDeps and silently skip its factory. Runs after subtree commit
        // so the factory observes the subtree's already-attached element / handle refs: imperative
        // handles run in the layout phase, after the DOM mutations + ref attach are committed for
        // the entire subtree.
        internal static void RunImperativeHandleSlots(ComponentFiber fiber)
        {
            var slots = fiber.ImperativeHandleSlots;
            if (slots == null) return;
            RunImperativeHandlesBefore(fiber, slots, 0, int.MaxValue);
        }

        // The handles declared ahead of the layout effect at the given index, from next on: React's
        // mountImperativeHandle is a layout effect, so a handle sets up at its place among them. Returns the
        // index of the first handle not run.
        internal static int RunImperativeHandlesBefore(
            ComponentFiber fiber, List<HookImperativeHandleSlot> slots, int next, int layoutEffectIndex)
        {
            while (next < slots.Count && slots[next].LayoutEffectsBefore <= layoutEffectIndex && !fiber.IsDisposed)
            {
                RunImperativeHandleSlot(fiber, slots[next++]);
            }
            return next;
        }

        private static void RunImperativeHandleSlot(ComponentFiber fiber, HookImperativeHandleSlot slot)
        {
            if (slot.NextFactory == null) return;
            // Adopt a swapped ref atomically with the write below: detach the previous parent ref,
            // point at the new one, then write the (recomputed or committed) handle in the same step.
            if (!ReferenceEquals(slot.HandleRef, slot.NextHandleRef))
            {
                slot.HandleRef?.Set(null);
                slot.HandleRef = slot.NextHandleRef;
            }
            var factory = slot.NextFactory;
            slot.LastDeps = slot.NextDeps;
            slot.Factory = factory;
            slot.NextFactory = null;
            if (slot.NextNeedsRecompute)
            {
                try
                {
                    slot.Handle = factory();
                }
                catch (Exception exception)
                {
                    // Handed to the boundaries as a layout effect's error is (HookEffectExecutor). The parent ref is
                    // emptied for the layout effects after it in this commit, as React's previous handle is destroyed
                    // before the create that threw (ImperativeHandleErrorTests).
                    slot.HandleRef?.Set(null);
                    ComponentBoundarySearch.PropagateException(fiber, exception);
                    return;
                }
            }
            slot.HandleRef?.Set(slot.Handle);
        }

        internal static void CommitBlockerSlots(List<HookBlockerSlot>? slots)
        {
            if (slots == null) return;
            for (var i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                slot.Commit();
                slot.LastDeps = slot.NextDeps;
            }
        }
    }
}
