#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The part of a pass a Suspense records while it renders its primary. React commits nothing of a primary where it
    // suspends: one on screen is hidden as it stands, and the updates wait for the reveal. GiveUp
    // takes the part back as FiberWorkLoop.DiscardRecordedPass takes back a whole pass, in the same order, and leaves what
    // the pass had recorded ahead of it; Keep makes it the pass's own. Spans nest, as Suspenses do.
    internal sealed class PassSpan
    {
        private readonly ReconcilerContext _ctx;
        private readonly ReconcilePass _pass;
        private readonly PassSpan? _enclosing;
        private readonly FiberPassJournal.SpanStart _journal;
        private readonly HashSet<object> _keptBefore;
        private readonly List<(IWalkLog Log, object Held)> _logsBefore = new();
        private readonly Dictionary<HostInstance, (HostInstance[]? Rows, int? Marked)> _rows = new();
        private readonly Dictionary<HostInstance, (bool Had, HostInstance Parent)> _parents = new();
        private readonly HashSet<HostInstance> _placed = new();
        private readonly HashSet<HostInstance> _leftInPlace = new();
        private readonly Dictionary<HostInstance, PlacementUnit?> _units = new();
        private readonly Dictionary<HostInstance, bool> _hidesBefore;
        private readonly HashSet<HostInstance> _realignedBefore;
        private readonly int _ops, _patches, _teardowns, _beforeOps, _undo, _mounted, _unfinished, _failures, _heldCaptures, _anchors;
        private readonly int _layoutFibers, _drainFibers, _reports, _regions, _portals, _settles, _poolReturns;

        internal PassSpan(ReconcilerContext ctx)
        {
            UnityEngine.Debug.Assert(ChildListWrites.UndoablePass == ctx.Pass,
                "A span was opened outside a recording pass.");
            _ctx = ctx;
            _pass = ctx.Pass;
            _enclosing = _pass.Span;
            _pass.Span = this;
            _keptBefore = _pass.Kept;
            _pass.Kept = new HashSet<object>();
            foreach (var log in _pass.Logs) _logsBefore.Add((log, log.Detach()));
            _pass.Logs.Clear();
            _hidesBefore = new(_pass.HidesDecided);
            _realignedBefore = new(_pass.Realigned);
            _journal = _pass.Journal.OpenSpan();
            _ops = _pass.Ops.Count;
            _patches = _pass.Patches.Count;
            _teardowns = _pass.Teardowns.Count;
            _beforeOps = _pass.BeforeOps.Count;
            _undo = _pass.Undo.Count;
            _mounted = _pass.Mounted.Count;
            _unfinished = _pass.Unfinished.Count;
            _failures = _pass.Failures.Count;
            _heldCaptures = _pass.HeldCaptures.Count;
            _anchors = _pass.AnchorsRented;
            _layoutFibers = ctx.DeferredInlineLayoutEffectFibers.Count;
            _drainFibers = ctx.PendingDrainLayoutEffects.Count;
            _reports = ctx.PendingCaughtErrorReports.Count;
            _regions = ctx.WaveHasVariantRegions.Count;
            _portals = ctx.PendingPortalMounts.Count;
            _settles = ctx.PendingSettles.Count;
            _poolReturns = ctx.PendingPoolReturns.Count;
        }

        // The anchors rented since the span opened, whose ops go with it.
        internal HashSet<TurnAnchor> Anchors => _pass.AnchorsRentedSince(_anchors);

        internal bool TryKeep(HostInstance container) => !_rows.ContainsKey(container);

        internal void Keep(HostInstance container, HostInstance[]? rows, int? marked) => _rows.Add(container, (rows, marked));

        internal void KeepParent(HostInstance child, bool had, HostInstance parent) => _parents.TryAdd(child, (had, parent));

        internal void KeepPlaced(HostInstance row) => _placed.Add(row);

        internal void KeepLeftInPlace(HostInstance row) => _leftInPlace.Add(row);

        internal void KeepUnit(HostInstance row, PlacementUnit? unit) => _units.TryAdd(row, unit);

        internal void Keep()
        {
            _pass.Span = _enclosing;
            if (_enclosing != null)
            {
                foreach (var (container, before) in _rows) _enclosing._rows.TryAdd(container, before);
                foreach (var (child, before) in _parents) _enclosing._parents.TryAdd(child, before);
                _enclosing._placed.UnionWith(_placed);
                _enclosing._leftInPlace.UnionWith(_leftInPlace);
                foreach (var (row, before) in _units) _enclosing._units.TryAdd(row, before);
            }
            _keptBefore.UnionWith(_pass.Kept);
            _pass.Kept = _keptBefore;
            ReattachLogs();
            _pass.Journal.KeepSpan();
        }

        // created holds the elements the walk made for the primary and recorded no insert of. boundary renders the
        // Suspense, which a read carried from a component mounted here retries.
        internal void GiveUp(HashSet<HostInstance> created, ComponentFiber? boundary)
        {
            List<(ComponentFiber Fiber, FiberLanesBefore Before, bool ContextMarked)> lanes;
            var asked = new List<ComponentFiber>();
            var mounted = _pass.Mounted.GetRange(_mounted, _pass.Mounted.Count - _mounted);
            _pass.Discarding = true;
            try
            {
                _ctx.CarriedReads.Carry(mounted, inTransition: _ctx.ActivityGivenUp != null, boundary);
                _pass.TakeBackDownTo(_undo);
                ForgetWhatWaited(created);
                TakeBackTheOps(created);
                lanes = _pass.Journal.GiveUpSpan(_journal, asked);
                Release(created, mounted);
            }
            finally
            {
                _pass.RestoreLogs();
                ReattachLogs();
                _pass.Span = _enclosing;
                _pass.Kept = _keptBefore;
                _pass.Discarding = false;
            }
            FiberWorkLoop.RestoreLanes(_ctx, lanes, suspended: false);
            // A provider outside the primary compares equal by the reveal, so a consumer this attempt rendered or marked
            // would not be reached for the value it read.
            foreach (var fiber in asked)
            {
                if (!fiber.IsDisposed && fiber.IsMounted) fiber.RenderOwed = true;
            }
        }

        private void ForgetWhatWaited(HashSet<HostInstance> created)
        {
            while (_ctx.DeferredInlineLayoutEffectFibers.Count > _layoutFibers) _ctx.DeferredInlineLayoutEffectFibers.Pop();
            CutTo(_ctx.PendingDrainLayoutEffects, _drainFibers);
            CutTo(_ctx.PendingCaughtErrorReports, _reports);
            CutTo(_ctx.WaveHasVariantRegions, _regions);
            CutTo(_ctx.PendingSettles, _settles);
            for (var i = _portals; i < _ctx.PendingPortalMounts.Count; i++)
            {
                _ctx.PendingHostPlaceholders.Remove(_ctx.PendingPortalMounts[i].Placeholder);
            }
            CutTo(_ctx.PendingPortalMounts, _portals);
            // Ahead of the release, which returns to the pools what the span created.
            var returns = _ctx.PendingPoolReturns.ToArray();
            _ctx.PendingPoolReturns.Clear();
            for (var i = 0; i < _poolReturns; i++) _ctx.PendingPoolReturns.Enqueue(returns[i]);
            for (var i = _unfinished; i < _pass.Unfinished.Count; i++)
            {
                var unfinished = _pass.Unfinished[i];
                if (_ctx.HostConfig.ParentOf(unfinished).IsNone) created.Add(unfinished);
            }
        }

        private void TakeBackTheOps(HashSet<HostInstance> created)
        {
            _pass.Lists.CollectCreatedSince(_pass, _ops, created);
            CutTo(_pass.Ops, _ops);
            CutTo(_pass.Patches, _patches);
            CutTo(_pass.Teardowns, _teardowns);
            CutTo(_pass.BeforeOps, _beforeOps);
            CutTo(_pass.Mounted, _mounted);
            CutTo(_pass.Unfinished, _unfinished);
            CutTo(_pass.Failures, _failures);
            CutTo(_pass.HeldCaptures, _heldCaptures);
            foreach (var (container, (rows, _)) in _rows)
            {
                if (rows == null) _pass.Lists.NoteRowsOfOtherCodeIn(_pass, container);
            }
            foreach (var (child, (had, parent)) in _parents)
            {
                if (had) _pass.PendingParent[child] = parent;
                else _pass.PendingParent.Remove(child);
            }
            _pass.Placed.ExceptWith(_placed);
            _pass.LeftInPlace.UnionWith(_leftInPlace);
            _pass.LeftInPlace.ExceptWith(_placed);
            foreach (var (row, unit) in _units)
            {
                if (unit != null) _pass.PlacedIn[row] = unit;
                else _pass.PlacedIn.Remove(row);
            }
            foreach (var (container, (rows, marked)) in _rows) _pass.Lists.PutBackRows(_pass, container, rows, marked);
            _pass.HidesDecided.Clear();
            foreach (var (element, hidden) in _hidesBefore) _pass.HidesDecided[element] = hidden;
            _pass.Realigned.Clear();
            _pass.Realigned.UnionWith(_realignedBefore);
            foreach (var element in created)
            {
                if (element.Value is not VisualElement visual) continue;
                _ctx.PendingZLayerResorts.Remove(visual);
                _ctx.Host.Styling.TreeRestyleSeeds.Remove(visual);
            }
        }

        // With nothing recording, as a discarded pass releases what it created: what these write is their own.
        private void Release(HashSet<HostInstance> created, List<MountedInPass> mounted)
        {
            _pass.Lists.Suspend(_pass);
            try
            {
                _ctx.Root!.ReleaseDiscardedCreations(created);
                _ctx.ComponentRegistry.DisposeMounts(mounted);
            }
            finally
            {
                ChildListWrites.Reattach(_pass);
            }
        }

        private void ReattachLogs()
        {
            foreach (var (log, held) in _logsBefore)
            {
                log.Attach(held, _pass);
                _pass.Logs.Remove(log);
            }
            for (var i = 0; i < _logsBefore.Count; i++) _pass.Logs.Insert(i, _logsBefore[i].Log);
        }

        private static void CutTo<T>(List<T> list, int count)
        {
            if (list.Count > count) list.RemoveRange(count, list.Count - count);
        }
    }
}
