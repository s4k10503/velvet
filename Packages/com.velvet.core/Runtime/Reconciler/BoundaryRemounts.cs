#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // React reconciles a boundary's fallback against none of the children it replaces
    // (forceUnmountCurrentAndReconcile), and keeps those children as they were where the render is given up. A walk
    // that expands a boundary does both here: Open takes what the boundary shows in the walk's container out of reach
    // of the fallback, and the walk then commits the remount or gives it up. Giving up takes the fallback's fibers out
    // before it puts back the ones Open hid, since the two can hold the same registry key.
    //
    // The walk decides rather than the pass: a container whose removals have run shows the fallback whatever the rest
    // of the pass comes to, and a resumed slice runs walks with no render of its pass on the stack.
    internal sealed class BoundaryRemounts
    {
        internal sealed class Remount
        {
            internal ComponentFiber Boundary = null!;
            internal VisualElement? Container;
            internal VisualElement? Portal;
            internal HashSet<ComponentFiber> NewFibers = null!;
            internal readonly List<ComponentRegistry.InlineEntry> Hidden = new();
            // The hidden fibers the old side of the walk did not reach, which no deletion of it holds.
            internal List<ComponentFiber>? Unwalked;
            internal ReconcilerContext.TakenRecords Records;
            internal List<(ComponentFiber? Boundary, VisualElement? Container, VisualElement? PortalScope, long Position,
                ReconcilerContext.SuspenseFallbackRecord? Before)> SuspenseRecordsBefore = null!;
            internal int SuspenseRecordsFrom;
            internal int TreesFrom;
            internal bool IsDecided;
        }

        // Where a walk starts in the two lists below, which it cuts back to as it ends.
        internal readonly record struct Mark(int Remounts, int Trees);

        private readonly ReconcilerContext _ctx;
        private readonly List<Remount> _remounts = new();
        // The output each inline fiber held before a render of a walk still undecided replaced it, oldest first. An
        // entry with no fiber has been put back.
        private readonly List<(ComponentFiber? Fiber, VNode?[]? Tree)> _treesBefore = new();

        internal BoundaryRemounts(ReconcilerContext ctx) => _ctx = ctx;

        internal Mark Here => new(_remounts.Count, _treesBefore.Count);

        internal void RecordTreeBefore(ComponentFiber fiber) => _treesBefore.Add((fiber, fiber.PreviousTree));

        // shown is what RecordsOf read before the boundary's output expanded, and treesFrom the mark taken before the
        // boundary itself rendered.
        internal Remount Open(
            ComponentFiber boundary, GeneralPathReconciler.InlineWalk walk,
            List<(ComponentFiber? Boundary, VisualElement? Container, VisualElement? PortalScope, long Position,
                ReconcilerContext.SuspenseFallbackRecord? Before)> suspenseRecordsBefore,
            ReconcilerContext.BoundaryRecords shown, int treesFrom)
        {
            boundary.RemountsFallback = false;
            _ctx.RestoreRecordsOf(boundary, shown);
            var remount = new Remount
            {
                Boundary = boundary,
                Container = walk.Parent,
                Portal = _ctx.CurrentPortalPlaceholder,
                NewFibers = walk.NewFibers,
                Records = _ctx.TakeRecordsOf(boundary),
                SuspenseRecordsBefore = suspenseRecordsBefore,
                SuspenseRecordsFrom = suspenseRecordsBefore.Count,
                TreesFrom = treesFrom,
            };
            HideInto(remount, remount.Hidden);
            if (remount.Hidden.Count > 0)
            {
                var walked = new HashSet<ComponentFiber>(walk.OldFibers);
                foreach (var entry in remount.Hidden)
                {
                    if (!walked.Contains(entry.Fiber)) (remount.Unwalked ??= new()).Add(entry.Fiber);
                }
            }
            _ctx.ComponentRegistry.PutBackHeldFallback(boundary);
            _remounts.Add(remount);
            return remount;
        }

        private void HideInto(Remount remount, List<ComponentRegistry.InlineEntry> into)
            => _ctx.ComponentRegistry.HideBelow(remount.Boundary, remount.Container, remount.Portal, into);

        // Takes down what is registered below the boundary in the container, all of it a fallback's since Open. The
        // fibers a retry's reads resolve through are held on the boundary instead where keepsReads says a retry is
        // coming: Hooks.Use keeps its resource on the fiber, so a fallback mounting another would start the read over.
        internal void TakeFallbackDown(Remount remount, bool keepsReads)
        {
            var fresh = new List<ComponentRegistry.InlineEntry>();
            HideInto(remount, fresh);
            var leaving = new List<ComponentFiber>();
            foreach (var entry in fresh)
            {
                if (keepsReads && HoldsARead(entry.Fiber))
                {
                    (remount.Boundary.HeldFallback ??= new()).Add(entry);
                    continue;
                }
                remount.NewFibers.Remove(entry.Fiber);
                leaving.Add(entry.Fiber);
            }
            if (leaving.Count > 0) _ctx.ComponentRegistry.DisposeTogether(leaving);
        }

        private static bool HoldsARead(ComponentFiber fiber)
        {
            if (fiber.AsyncSlots.Count > 0) return true;
            for (var child = fiber.Child; child != null; child = child.Sibling)
            {
                if (HoldsARead(child)) return true;
            }
            return false;
        }

        internal void GiveUp(Remount remount, bool keepsReads)
        {
            if (remount.IsDecided) return;
            var boundary = remount.Boundary;
            if (boundary.IsDisposed)
            {
                Commit(remount);
                return;
            }
            remount.IsDecided = true;
            TakeFallbackDown(remount, keepsReads);
            foreach (var entry in remount.Hidden)
            {
                // Kept, so that a walk an abort stopped does not read it as one its parent's output dropped
                // (GeneralPathReconciler.KeepFibersTheStoppedWalkLeft).
                if (_ctx.ComponentRegistry.PutBack(entry) && keepsReads) remount.NewFibers.Add(entry.Fiber);
            }
            PutBackTrees(remount.TreesFrom, boundary, remount.Container, owesRender: true);
            _ctx.PutBackRecordsOf(boundary, remount.Records);
            // What the fallback replaced is the state Open took out, so putting it back would undo the line above.
            for (var i = remount.SuspenseRecordsBefore.Count - 1; i >= remount.SuspenseRecordsFrom; i--)
            {
                if (ReferenceEquals(remount.SuspenseRecordsBefore[i].Boundary, boundary)) remount.SuspenseRecordsBefore.RemoveAt(i);
            }
            boundary.RenderOwed = true;
            boundary.RemountsFallback = boundary.CaughtError != null;
        }

        private void Commit(Remount remount)
        {
            if (remount.IsDecided) return;
            remount.IsDecided = true;
            _ctx.RetireRecords(remount.Records);
            if (remount.Unwalked != null) _ctx.ComponentRegistry.DisposeTogether(remount.Unwalked);
        }

        // Where the walk is about to remove its rows, after which the screen follows the outputs it rendered.
        internal void CommitSince(Mark mark)
        {
            for (var i = mark.Remounts; i < _remounts.Count; i++) Commit(_remounts[i]);
            _treesBefore.RemoveRange(mark.Trees, _treesBefore.Count - mark.Trees);
        }

        // Where the walk has thrown or stopped, newest first, so that a boundary below another is put back below one
        // that stands again.
        internal void GiveUpSince(Mark mark, bool keepsReads)
        {
            for (var i = _remounts.Count - 1; i >= mark.Remounts; i--) GiveUp(_remounts[i], keepsReads);
        }

        // A boundary whose rows are about to be unmounted from outside the walks on the stack: the unmount reads its
        // old side from the registry and from each fiber's output, which the undecided walks have moved past what the
        // screen holds.
        internal void GiveUpBelow(ComponentFiber top)
        {
            for (var i = _remounts.Count - 1; i >= 0; i--)
            {
                if (IsAtOrBelow(_remounts[i].Boundary, top)) GiveUp(_remounts[i], keepsReads: false);
            }
            PutBackTrees(0, top, container: null, owesRender: false);
        }

        // Where a boundary above the walk has caught: it unmounts everything the walk reached.
        internal void PutBackTreesSince(Mark mark) => PutBackTrees(mark.Trees, top: null, container: null, owesRender: false);

        internal void End(Mark mark)
        {
            _remounts.RemoveRange(mark.Remounts, _remounts.Count - mark.Remounts);
            if (_treesBefore.Count > mark.Trees) _treesBefore.RemoveRange(mark.Trees, _treesBefore.Count - mark.Trees);
        }

        // Newest first, so a fiber rendered twice ends at the output it held before the first. owesRender is for the
        // fibers that stand: one whose inputs were not taken back with its output would otherwise bail on them.
        private void PutBackTrees(int from, ComponentFiber? top, VisualElement? container, bool owesRender)
        {
            for (var i = _treesBefore.Count - 1; i >= from; i--)
            {
                var (fiber, tree) = _treesBefore[i];
                if (fiber == null || (top != null && !IsAtOrBelow(fiber, top))) continue;
                if (container != null && !ReferenceEquals(fiber.MountPoint, container)) continue;
                _treesBefore[i] = default;
                if (fiber.IsDisposed) continue;
                fiber.PreviousTree = tree;
                if (owesRender) fiber.RenderOwed = true;
            }
        }

        internal static bool IsAtOrBelow(ComponentFiber fiber, ComponentFiber top)
        {
            for (ComponentFiber? at = fiber; at != null; at = at.Parent)
            {
                if (ReferenceEquals(at, top)) return true;
            }
            return false;
        }
    }
}
