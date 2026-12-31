#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // V.Activity. Its component emits no element of its own, so its children's rows sit in the container it is a child of,
    // where a hidden one keeps them with display: none. Only the hidden tier (HiddenTierQueue) renders the children of a
    // hidden one; every other walk takes them as they were last committed.
    internal sealed partial class GeneralPathReconciler
    {
        // Old side: where the children stand among what that side collects, for a new side that keeps them.
        private void ExpandCommittedActivity(
            InlineWalk walk, ComponentFiber activity, ComponentNode component, WalkPosition position, int nodeIndex)
        {
            var (row, fiber, reproduced, providers) = (walk.Result!.Count, walk.OldFibers.Count,
                _ctx.BoundariesReproduced, walk.Providers?.Count ?? 0);
            // MUTANT_SURVIVES(equivalent, literal): the old-side walk carries no Commit, so the bracket is not recorded either way.
            ExpandFiberPreviousTree(walk, activity, component, position, nodeIndex, brackets: false);
            _ctx.MarkActivityReproduced(activity, walk.Parent, new ReconcilerContext.CommittedPrimary(
                activity.PreviousTree ?? Array.Empty<VNode>(), activity.ActivityHidden, row..walk.Result!.Count,
                fiber..walk.OldFibers.Count, reproduced.._ctx.BoundariesReproduced,
                (walk.Providers?.Count ?? 0) - providers));
        }

        // A V.Activity a walk reached, and what GetOrCreateInline did for it.
        private readonly struct ReachedActivity
        {
            internal ComponentFiber Fiber { get; init; }
            internal bool ReusedAsIs { get; init; }
            internal ComponentNode Component { get; init; }
            internal WalkPosition Position { get; init; }
            internal int NodeIndex { get; init; }
        }

        private void ExpandIn(InlineWalk walk, in ReachedActivity reached)
            => ExpandRenderedOrReusedFiber(
                walk, reached.Fiber, reached.ReusedAsIs, reached.Component, reached.Position, reached.NodeIndex);

        private void ExpandActivity(InlineWalk walk, in ReachedActivity reached)
        {
            var activity = reached.Fiber;
            var commit = walk.Commit!;
            var from = commit.NewElements.Count;
            var committed = _ctx.TakeActivityReproduced(activity, walk.Parent);
            var wasHidden = activity.ActivityHidden;
            var hides = reached.Component.Props is Activity.Props { Mode: ActivityMode.Hidden };
            // Ahead of the write below, which they are found by.
            if (wasHidden && !hides) _ctx.HeldUpdates.ReleaseHidden(activity, withItself: false);
            _ctx.HoldsAnActivity = true;
            if (hides) _ctx.MayHideAnActivity = true;
            if (wasHidden != hides)
            {
                (commit.ActivitiesBefore ??= new()).Add((activity, wasHidden));
                activity.ActivityHidden = hides;
            }
            if (!hides)
            {
                ExpandIn(walk, in reached);
                if (wasHidden) ShowActivity(walk, activity, from);
                return;
            }
            if (_ctx.BatchScheduler.RendersHiddenTier)
            {
                ExpandInTheHiddenTier(walk, in reached, committed);
            }
            else
            {
                AdoptActivity(walk, activity, committed);
                if (!wasHidden)
                {
                    foreach (var fiber in HiddenActivities.AtOrBelow(activity)) AddOffscreenChange(commit, fiber, hidden: true);
                }
                var (rendersItself, justHid) = (!reached.ReusedAsIs, !wasHidden);
                AtTheKeptCommit(() =>
                {
                    if (justHid) activity.TransitionsAtTheHide = FiberWorkLoop.TransitionUpdates;
                    LeaveToTheHiddenTier(activity, rendersItself);
                });
            }
            HideActivityRows(walk, from, commit.NewElements.Count);
        }

        private void AtTheKeptCommit(Action kept)
        {
            if (!_ctx.Pass.Journal.RecordBodyWrite(kept, givenUp: null)) kept();
        }

        private static void LeaveToTheHiddenTier(ComponentFiber activity, bool rendersItself)
        {
            if (activity.IsDisposed || !activity.IsMounted) return;
            if (rendersItself) FiberWorkLoop.Enrol(activity, FiberUpdatePriority.Normal);
            ScheduleDirtyBelow(activity);
        }

        // What a flush dropped while a Suspense hid it, or left in another tier's queue.
        private static void ScheduleDirtyBelow(ComponentFiber activity)
        {
            if (activity.IsDisposed || !FiberPendingWork.Below(activity)) return;
            foreach (var fiber in HiddenActivities.AtOrBelow(activity))
            {
                if (fiber.IsDirty && fiber.IsMounted && !ReferenceEquals(fiber, activity)) FiberWorkLoop.ScheduleAgain(fiber);
            }
        }

        // As React's hidden Offscreen takes a suspend no Suspense inside it does: nothing of the render is committed, and
        // the children it last committed stay until the read settles.
        private void ExpandInTheHiddenTier(
            InlineWalk walk, in ReachedActivity reached, ReconcilerContext.CommittedPrimary? committed)
        {
            var activity = reached.Fiber;
            if (!_ctx.WaveCanBeGivenUp || !ChildListWrites.Undoable)
            {
                ExpandIn(walk, in reached);
                return;
            }
            var reads = new List<IFiberAsyncResource>();
            var attempt = new PrimaryAttempt(_ctx, walk);
            var fibersBefore = _ctx.BufferPool.RentFiberSet();
            var givenUp = false;
            try
            {
                fibersBefore.UnionWith(walk.NewFibers);
                if (!SuspendsInTheHiddenTier(walk, in reached, reads) || _ctx.IsAborted) return;
                (givenUp, _ctx.ActivityGivenUp) = (true, activity);
                attempt.GiveUp(fibersBefore, committedProviders: 0, boundaryFiber: null);
                activity.PreviousTree = committed?.Children ?? Array.Empty<VNode>();
                AdoptActivity(walk, activity, committed);
                AtTheKeptCommit(() => WaitFor(activity, reads));
            }
            finally
            {
                _ctx.ActivityGivenUp = null;
                if (!givenUp) attempt.Keep();
                _ctx.BufferPool.ReturnFiberSet(fibersBefore);
            }
        }

        private void WaitFor(ComponentFiber activity, List<IFiberAsyncResource> reads)
        {
            foreach (var read in reads) _ctx.HeldUpdates.WaitForHidden(activity, read);
            _ctx.HeldUpdates.HoldHidden(activity, activity, FiberUpdatePriority.Normal);
        }

        private bool SuspendsInTheHiddenTier(InlineWalk walk, in ReachedActivity reached, List<IFiberAsyncResource> reads)
        {
            _ctx.OpenSuspensePrimary(retains: true, givesUp: true, declines: false, reached.Fiber, reads);
            try
            {
                ExpandIn(walk, in reached);
            }
            catch (FiberSuspendSignal) when (!_ctx.GivenUpWaveStops)
            {
                _ctx.MarkSuspensePrimarySuspended();
            }
            catch
            {
                _ctx.CloseSuspensePrimary();
                throw;
            }
            return _ctx.CloseSuspensePrimary();
        }

        private void AdoptActivity(InlineWalk walk, ComponentFiber activity, ReconcilerContext.CommittedPrimary? committed)
        {
            _ctx.CarriedReads.KeepUnreached(activity);
            if (committed is not { } kept) return;
            AdoptRows(walk, kept);
            walk.NewProviderOrdinal += kept.Providers;
            for (var i = kept.Fibers.Start.Value; i < kept.Fibers.End.Value; i++)
            {
                if (IsHiddenByASuspenseIn(activity, walk.OldFibers[i])) walk.OffscreenPrimaries.Add(walk.OldFibers[i]);
            }
        }

        private static bool IsHiddenByASuspenseIn(ComponentFiber activity, ComponentFiber fiber)
            => fiber is { IsOffscreen: true, OffscreenUnder: { } boundary } && BoundaryRemounts.IsAtOrBelow(boundary, activity);

        private VisualElement RowAt(GeneralCommitState commit, int index)
        {
            // CommitLeaf records an element for every leaf it commits.
            var row = commit.NewElements[index].element!;
            return _ctx.ZLayerPlaceholders.TryGetValue(row, out var relocated) ? relocated : row;
        }

        private void HideActivityRows(InlineWalk walk, int from, int to)
        {
            var commit = walk.Commit!;
            var portals = new PortalsUnder(_ctx);
            for (var i = from; i < to; i++)
            {
                var row = RowAt(commit, i);
                walk.ActivityRows.Add(row);
                var staysHidden = SuspenseHiddenElements.IsHiddenInTheWalk(row)
                    && commit.DisplayChanges?.Exists(change => ReferenceEquals(change.Element, row)) != true;
                if (staysHidden) walk.HiddenPrimaryElements.Add(row);
                else AddWithPortalChildren(row, i, commit, walk, hidden: true, portals);
            }
        }

        // For a row of a sliced pass, which HideActivityRows takes from no walk.
        internal void HideNewRow(VisualElement? container, VisualElement row)
        {
            if (!HidesRowsIn(container)) return;
            if (_ctx.ZLayerPlaceholders.TryGetValue(row, out var relocated)) row = relocated;
            var changes = new List<(int Row, VisualElement Element, bool Hidden)>();
            foreach (var element in WithPortalChildren(row, hidden: true, new PortalsUnder(_ctx)))
            {
                changes.Add((0, element, true));
                _ctx.Pass.HidesDecided[element] = true;
            }
            if (ChildListWrites.IsRecording) ChildListWrites.RecordWrite(() => _ctx.HostCommit.ApplyOffscreenChanges(changes, null));
            else _ctx.HostCommit.ApplyOffscreenChanges(changes, null);
        }

        private void ShowActivity(InlineWalk walk, ComponentFiber activity, int from)
        {
            var commit = walk.Commit!;
            var portals = new PortalsUnder(_ctx);
            for (var i = from; i < commit.NewElements.Count; i++)
            {
                var row = RowAt(commit, i);
                if (!walk.HiddenPrimaryElements.Contains(row)) AddWithPortalChildren(row, i, commit, walk, hidden: false, portals);
            }
            foreach (var fiber in HiddenActivities.AtOrBelow(activity))
            {
                if (!fiber.IsOffscreen && !HiddenActivities.Hide(fiber)) AddOffscreenChange(commit, fiber, hidden: false);
            }
            AtTheKeptCommit(() => ScheduleDirtyBelow(activity));
        }

        // Whether the rows of the walk's container are the outermost ones of a hidden V.Activity.
        internal bool HidesRowsIn(VisualElement? container)
        {
            if (!_ctx.MayHideAnActivity || _ctx.FiberStack.Current is not { } owner) return false;
            if (_ctx.PortalChildKeyScopeHere is { } placeholder && IsTargetOf(placeholder, container)) return HiddenActivities.Hide(owner);
            for (var fiber = owner; fiber != null && ReferenceEquals(fiber.MountPoint, container); fiber = fiber.Parent)
            {
                if (fiber.ActivityHidden) return true;
                if (fiber.OwningPortalPlaceholder is { } portal && IsTargetOf(portal, container)
                    && !ReferenceEquals(fiber.Parent?.OwningPortalPlaceholder, portal)) return HiddenActivities.Hide(fiber);
            }
            return false;
        }

        private bool IsTargetOf(VisualElement placeholder, VisualElement? container)
            => _ctx.PortalState.TryGetValue(placeholder, out var portal) && ReferenceEquals(portal.Target, container);

        // Of a reveal of root: whether the Portal whose children it would show is declared in an element that stays hidden.
        private static bool StaysHiddenBelow(VisualElement placeholder, VisualElement root)
        {
            for (var at = placeholder; at != null && !ReferenceEquals(at, root); at = ChildListWrites.ParentOf(at))
            {
                if (SuspenseHiddenElements.IsHiddenInTheWalk(at)) return true;
            }
            return false;
        }

        private static void RestoreTheActivities(GeneralCommitState commit)
        {
            for (var i = commit.ActivitiesBefore?.Count ?? 0; i-- > 0;)
            {
                var (activity, hidden) = commit.ActivitiesBefore![i];
                activity.ActivityHidden = hidden;
            }
        }
    }
}
