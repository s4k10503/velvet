using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Bridge interface that decouples FiberVirtualListController from Reconciler.
    internal interface IReconcilerBridge
    {
        // The controller keeps rows, not what holds their slots: CreateElementForController and
        // PatchNodeForController return the row's outermost element (a shadow-* / clip-path-* row's structural
        // WRAPPER), and SlotOccupantForController answers what holds its slot at the time it is asked.
        VisualElement CreateElementForController(VNode node);
        // turn: FiberElementCleaner.CleanupListRow's.
        void CleanupElementForController(VisualElement row, TurnAnchor? turn = null);
        VisualElement SlotOccupantForController(VisualElement row);

        // A row the item loop creates or patches attaches its refs and commits its layout work once the controller
        // has placed it in the list, rather than where the row was created, for the reason
        // Reconciler.FinishTopLevelPass gives — and this is the seam that reaches it, because the item loop also
        // runs outside any reconcile pass (BeginDetachedItemScope names when). Hold opens a list of its own for one
        // range render, which Commit closes, running the held commits, each attaching the refs of the elements its
        // row owns; a row the range discarded, because the range threw or the list was disposed while it rendered,
        // is unmounted by then and runs nothing. Which queued ref entries a commit takes, and when none, is
        // ReconcilerContext.TakeRefAttaches's own, and inside a drain the rows' layout work is the drain's, which
        // commits it at the drain's end.
        void HoldRowLayoutEffects();
        void CommitHeldRowLayoutEffects();

        // The bridge context's scheduler, which owns the controller's range as an entry (FiberExecutionContext).
        FiberBatchScheduler SchedulerForController { get; }

        // A range rendered outside a reconcile pass has no enclosing entry to end with
        // FiberEffects.CommitStrandedLayoutWork, so the controller calls this where a range render returns.
        void CommitStrandedLayoutWorkForController();

        // Patches a row previously returned by CreateElementForController or by this method. Returns the row's
        // outermost element now — a class-driven wrap/unwrap during the patch swaps it, so the controller must
        // store this return value, not its stale pre-patch reference.
        VisualElement PatchNodeForController(VisualElement row, VNode oldNode, VNode newNode);

        // The controller's writes of the visible container's rows, routed through the commit queue, which owns
        // when each is recorded rather than made at once (HostCommitQueue).
        void RemoveRowForController(VisualElement container, VisualElement row);
        void InsertRowAtSlotForController(VisualElement container, int slot, VisualElement row);
        void ClearRowsForController(VisualElement container);

        void CompleteParkedPassForController();

        // HostCommitQueue.WriteAtCommit.
        void WriteForController(VisualElement element, System.Action write);

        // Called before the controller's rewrite of the container's rows, which leaves standing what holds no slot
        // of its own.
        void BeginRowPlacementForController(VisualElement container);

        // Called after it: no walk reconciles the container, so this is its post-children structural pass.
        void EndRowPlacementForController(VisualElement container);

        // Bracket a range rendered outside a pass, for which alone Begin returns true: Begin before its first row is
        // built, End once the buffers name the rows placed, and Commit once the rows' held layout work is released.
        // End returns whether a suspend gave the range up.
        bool BeginRangeForController(ComponentFiber? host);
        bool EndRangeForController(VisualElement container);
        void CommitRangeForController();

        // Inside a pass this does nothing, so that no has- element reads a tree the pass has not finished. Outside one it
        // does for a range's container what the end of a flush does for the flush's region (FiberWave.RefreshHasVariants).
        void RefreshHasVariantsForController(VisualElement container);

        // Brackets a controller's item create/patch loop so the items inherit the context that encloses the
        // V.VirtualList. Items a scroll or a geometry change renders mount outside any reconcile pass, where the
        // context cursor is empty and FiberStack.Current is null — which would give each item fiber a null
        // parent and hence its own fresh, empty ReconcilerContext. Begin pushes the host fiber that rendered
        // the list onto FiberStack (so item fibers parent under it and share its context), puts what encloses the
        // list onto the live cursor where no walk has, and enters a frame naming detachedHost; End unwinds them
        // and stamps the item fibers created within the scope with a DetachedMountContext so an isolated
        // re-render can rebuild the same context via FiberContextSpine. host may be null (no enclosing host
        // captured); then no stamping occurs. Nothing is entered without a detachedHost (a unit test driving the
        // controller directly). The returned token must be passed back to End (carries the pre-scope child set
        // for stamping; supports nested VirtualLists).
        // outsidePass is whether the range opened its bracket (BeginRangeForController). enclosingPortal is the Portal
        // placeholder the list was created under, which the items are stamped with outside a pass.
        object? BeginDetachedItemScope(
            ComponentFiber? host, DetachedHost? detachedHost, VisualElement? enclosingPortal, bool outsidePass);

        // Stamps the item fibers newly added under host since the last call with a DetachedMountContext whose
        // DescendantNodes is THIS item's rendered vnode and whose Row is the row's own — so an isolated re-render
        // can rebuild not just the list's enclosing context but also any Provider the renderer placed above the
        // item's consumer (the VirtualList parallel to Portal's children). Call once per item, after
        // its create/patch; the per-item set diff stamps only the fibers that create or patch added. No-op when host
        // is null.
        void StampDetachedItemFibers(ComponentFiber? host, DetachedRow row, VNode itemVnode, object? scopeToken);

        void EndDetachedItemScope(ComponentFiber? host, object? scopeToken);
    }
}
