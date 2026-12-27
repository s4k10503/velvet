#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // The patches the parked diffs of one context have recorded and not written, each kept for the Reconciler whose diff
    // parked. A component's baseline is the tree its last render produced, whether or not the host shows it yet, so an
    // element's held patches are the distance between the two. They are written in the order they were recorded and
    // ahead of a later patch of the same element, whose diff starts from where they end: with the pass that completes
    // the diff, or with the commit of a component below it that renders again in the meantime (Exchange).
    internal sealed class HeldPatches
    {
        private struct Entry
        {
            internal Reconciler Holder;
            // The component whose output the patched element is part of.
            internal ComponentFiber? Owner;
            internal ReconcilePass.OpKind Kind;
            internal PendingPatch Patch;
            internal bool Released;
        }

        private readonly List<Entry> _entries = new();
        // The index of the first entry of each element that its last cleanup has not outdated.
        private readonly Dictionary<VisualElement, int> _liveFrom = new();

        // Takes the patches the pass recorded for diffs that are still parked out of its ops, and hands it the held ones
        // that are due (ReconcilePass.Released). Called where the walk has ended and nothing recorded has applied, so an
        // element a teardown cleans as the ops apply already has its held patches here to be outdated (NoteCleaned).
        // finishing is the reconciler whose render the pass is, where no wave divides it among several.
        internal void Exchange(ReconcilePass pass, Reconciler finishing)
        {
            if (pass.Segments.Count == 0)
            {
                EndRender(pass, 0, pass.Ops.Count, finishing, finishing.IsParked);
            }
            for (var i = 0; i < pass.Segments.Count; i++)
            {
                var (firstOp, root, parked) = pass.Segments[i];
                if (root?.Reconciler is not { } reconciler) continue;
                var end = i + 1 < pass.Segments.Count ? pass.Segments[i + 1].FirstOp : pass.Ops.Count;
                EndRender(pass, firstOp, end, reconciler, parked && reconciler.IsParked);
            }
            if (_entries.Count == 0) return;
            ReleaseCompleted(pass);
            HandOver(pass);
        }

        private void EndRender(ReconcilePass pass, int from, int to, Reconciler reconciler, bool parked)
        {
            if (parked) Hold(pass, from, to, reconciler);
            else if (_entries.Count > 0) ReleaseUnder(reconciler);
        }

        private void Hold(ReconcilePass pass, int from, int to, Reconciler holder)
        {
            for (var i = from; i < to; i++)
            {
                var op = pass.Ops[i];
                if (!ReconcilePass.IsPatch(op.Kind)) continue;
                // Emptied rather than removed: segments and places count ops from the head of the list.
                pass.Ops[i] = new ReconcilePass.Op { Kind = ReconcilePass.OpKind.Held, Ahead = op.Ahead };
                var patch = pass.Patches[op.Index];
                if (patch.Patcher.CleanedSince(patch)) continue;
                _liveFrom.TryAdd(patch.Element, _entries.Count);
                _entries.Add(new Entry { Holder = holder, Owner = op.Fiber, Kind = op.Kind, Patch = patch });
            }
        }

        // The render that ended releases its own held patches, and those that a diff parked above it recorded for what is
        // now its output: its diff compared against the tree they lead to.
        private void ReleaseUnder(Reconciler reconciler)
        {
            var root = reconciler.Owner;
            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry.Released) continue;
                var own = ReferenceEquals(entry.Holder, reconciler);
                if (!own && !(IsBelow(root, entry.Holder.Owner)
                    && (ReferenceEquals(entry.Owner, root) || IsBelow(entry.Owner, root)))) continue;
                entry.Released = true;
                _entries[i] = entry;
            }
        }

        // A parked diff can also be finished by the walk of a component above it. Its patches are then part of that
        // component's render, and wait on with it where that render parked in turn.
        private void ReleaseCompleted(ReconcilePass pass)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry.Released || entry.Holder.IsParked) continue;
                if (ParkedRenderAbove(pass, entry.Holder.Owner) is { } above) entry.Holder = above;
                else entry.Released = true;
                _entries[i] = entry;
            }
        }

        private static Reconciler? ParkedRenderAbove(ReconcilePass pass, ComponentFiber? fiber)
        {
            for (var i = pass.Segments.Count - 1; i >= 0; i--)
            {
                var (_, root, parked) = pass.Segments[i];
                if (!IsBelow(fiber, root)) continue;
                return parked && root!.Reconciler is { IsParked: true } reconciler ? reconciler : null;
            }
            return null;
        }

        private static bool IsBelow(ComponentFiber? fiber, ComponentFiber? ancestor)
        {
            if (ancestor == null) return false;
            for (var above = fiber?.Parent; above != null; above = above.Parent)
            {
                if (ReferenceEquals(above, ancestor)) return true;
            }
            return false;
        }

        private bool IsLive(int index) => _liveFrom[_entries[index].Patch.Element] <= index;

        private void HandOver(ReconcilePass pass)
        {
            var kept = 0;
            for (var i = 0; i < _entries.Count; i++)
            {
                if (!IsLive(i)) continue;
                var entry = _entries[i];
                if (entry.Released) pass.Released.Add((entry.Kind, entry.Patch, entry.Holder.Owner, entry.Owner));
                else _entries[kept++] = entry;
            }
            KeepFirst(kept);
        }

        private void KeepFirst(int kept)
        {
            _entries.RemoveRange(kept, _entries.Count - kept);
            _liveFrom.Clear();
            for (var i = 0; i < _entries.Count; i++) _liveFrom.TryAdd(_entries[i].Patch.Element, i);
        }

        // Writes what is held of element now, for a patch of it that writes as the walk runs.
        internal void Land(VisualElement element)
        {
            if (_entries.Count == 0 || !_liveFrom.ContainsKey(element)) return;
            var due = new List<Entry>();
            var kept = 0;
            for (var i = 0; i < _entries.Count; i++)
            {
                if (!IsLive(i)) continue;
                var entry = _entries[i];
                if (ReferenceEquals(entry.Patch.Element, element)) due.Add(entry);
                else _entries[kept++] = entry;
            }
            KeepFirst(kept);
            ExceptionDispatchInfo? first = null;
            foreach (var entry in due) Commit(entry.Kind, entry.Patch, entry.Owner ?? entry.Holder.Owner, ref first);
            first?.Throw();
        }

        // What a held write throws is filed under the component whose output the element is part of, as a throw in that
        // component's render would be, whichever render runs it. first keeps the earliest one no component takes.
        internal static void Commit(ReconcilePass.OpKind kind, in PendingPatch patch, ComponentFiber? owner,
            ref ExceptionDispatchInfo? first)
        {
            try
            {
                patch.Commit(kind);
            }
            catch (Exception exception)
            {
                if (owner != null) ChildListWrites.FileUnderTheOwner(owner, exception);
                else first ??= ExceptionDispatchInfo.Capture(exception);
            }
        }

        // A cleaned element can go to a pool and come back as another node's.
        internal void NoteCleaned(VisualElement element)
        {
            if (_entries.Count > 0 && _liveFrom.ContainsKey(element)) _liveFrom[element] = _entries.Count;
        }

        // For a component unmounted with its diff parked.
        internal void Drop(Reconciler holder)
        {
            if (_entries.Count == 0) return;
            var kept = 0;
            for (var i = 0; i < _entries.Count; i++)
            {
                if (IsLive(i) && !ReferenceEquals(_entries[i].Holder, holder)) _entries[kept++] = _entries[i];
            }
            KeepFirst(kept);
        }

        internal void Clear()
        {
            _entries.Clear();
            _liveFrom.Clear();
        }
    }
}
