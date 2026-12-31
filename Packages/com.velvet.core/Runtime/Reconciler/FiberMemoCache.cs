using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Dependency-array cache for MemoNode.
    // Skips the Factory invocation and returns the cached VNode when the dependency array is unchanged, or
    // when the same node instance is expanded again.
    internal sealed class FiberMemoCache : IWalkLog
    {
        private sealed class Entry
        {
            internal MemoPosition Position;
            internal VisualElement? Container;
            internal object?[]? Deps;
            // The last two nodes handed in, on a hit as on a recompute. A pass hands in the node the committed tree
            // carries on its old side before its new side hands in the next, so that node is one of the two
            // whether or not the pass commits. PeekInner tells the entries one position holds apart by it.
            internal MemoNode Node = null!;
            internal MemoNode? PreviousNode;
            internal VNode Cached = null!;

            internal Entry Copy() => (Entry)MemberwiseClone();

            internal void CopyFrom(Entry other)
                => (Deps, Node, PreviousNode, Cached) = (other.Deps, other.Node, other.PreviousNode, other.Cached);
        }

        private readonly Dictionary<(MemoPosition Position, VisualElement? Container), Entry> _cache = new();

        // FiberContextSpine looks a Memo up here rather than by the key above: its descent restarts at
        // every host container without naming one, so it cannot supply the Container member. A position holds
        // an entry for each container its component writes a memo into there.
        private readonly Dictionary<MemoPosition, List<Entry>> _entriesByPosition = new();

        // An entry leaves when Velvet tears down any fiber or element its key names: one naming a pooled
        // element would otherwise answer for that element's next holder, and one naming a discarded element
        // would keep it.
        private readonly Dictionary<object, HashSet<Entry>> _entriesByReferent = new();

        // What the pass under way has done to the entries. Before is the entry as it stood, and null for one the pass filed.
        private List<(Entry Entry, Entry? Before, bool Dropped)> _written = new();
        private ReconcilePass? _pass;

        private void Writing(Entry entry, bool isNew = false, bool dropped = false)
        {
            if (ChildListWrites.UndoablePass is not { } recording) return;
            if (_pass == null)
            {
                _pass = recording;
                recording.Logs.Add(this);
            }
            _written.Add((entry, isNew ? null : entry.Copy(), dropped));
        }

        public void Restore()
        {
            for (var i = _written.Count - 1; i >= 0; i--)
            {
                var (entry, before, dropped) = _written[i];
                if (before == null)
                {
                    if (_cache.TryGetValue((entry.Position, entry.Container), out var held) && ReferenceEquals(held, entry)) Drop(entry);
                    continue;
                }
                entry.CopyFrom(before);
                if (dropped) File(entry);
            }
            Forget();
        }

        public void Forget()
        {
            _written.Clear();
            _pass = null;
        }

        public object Detach()
        {
            var held = _written;
            _written = new();
            _pass = null;
            return held;
        }

        public void Attach(object earlier, ReconcilePass pass)
        {
            var held = (List<(Entry Entry, Entry? Before, bool Dropped)>)earlier;
            held.AddRange(_written);
            _written = held;
            _pass = pass;
        }

        public VNode GetOrCompute(MemoPosition position, VisualElement? container, MemoNode memo)
        {
            if (_cache.TryGetValue((position, container), out var entry))
            {
                // Two hit conditions, because a null dependency array is "no dependency array" rather than "an
                // unchanged one": AreEqualDeps answers true for two nulls, which would cache such a node as an
                // empty array does. Once the deps arm stops answering for it, identity is what keeps the old-side
                // expansion off the Factory — GeneralPathReconciler.ExpandMemoInline reaches this method once
                // for the old tree and once for the new, and the old side carries the node the entry was last
                // handed wherever the render that handed it committed. Drop the identity arm and the factory-call
                // count in ReconcilerMemoTests' omitted-versus-empty case goes up by one per reconcile.
                if (ReferenceEquals(entry.Node, memo)
                    || (memo.Dependencies != null && ObjectIs.AreEqualDeps(entry.Deps, memo.Dependencies)))
                {
                    Writing(entry);
                    HandIn(entry, memo);
                    return entry.Cached;
                }
            }

            var result = memo.Factory();
            if (result == null)
            {
                throw new InvalidOperationException("MemoNode.Factory returned null.");
            }
            if (entry == null)
            {
                entry = new Entry { Position = position, Container = container };
                Writing(entry, isNew: true);
                File(entry);
            }
            else
            {
                Writing(entry);
            }
            HandIn(entry, memo);
            entry.Deps = memo.Dependencies;
            entry.Cached = result;
            return result;
        }

        private static void HandIn(Entry entry, MemoNode memo)
        {
            entry.PreviousNode = entry.Node;
            entry.Node = memo;
        }

        // Never invokes the Factory: a recompute from FiberContextSpine would run the user Factory and mutate
        // the cache outside a reconcile. The candidates are the entries at position that name node, or every
        // entry there where none does: a Portal's children are walked as they were when it mounted them, which
        // the nodes handed in since have overtaken. Null past the last candidate.
        public VNode? PeekInner(MemoPosition position, MemoNode node, int candidate)
        {
            if (!_entriesByPosition.TryGetValue(position, out var entries)) return null;
            var anyNamesNode = false;
            for (var i = 0; i < entries.Count; i++)
            {
                if (Names(entries[i], node))
                {
                    anyNamesNode = true;
                    break;
                }
            }
            for (var i = 0; i < entries.Count; i++)
            {
                if (anyNamesNode && !Names(entries[i], node)) continue;
                if (candidate-- == 0) return entries[i].Cached;
            }
            return null;
        }

        // What node resolves to at each place that names it.
        public IEnumerable<VNode> InnersOf(MemoNode node)
        {
            foreach (var entry in _cache.Values)
            {
                if (Names(entry, node)) yield return entry.Cached;
            }
        }

        private static bool Names(Entry entry, MemoNode node)
            => ReferenceEquals(entry.Node, node) || ReferenceEquals(entry.PreviousNode, node);

        public void Forget(ComponentFiber owner) => ForgetReferent(owner);

        public void Forget(VisualElement element) => ForgetReferent(element);

        // ComponentRegistry.Rehost, for the entries.
        internal void Rehost(VisualElement staging, VisualElement target)
        {
            if (!_entriesByReferent.TryGetValue(staging, out var entries)) return;
            foreach (var entry in new List<Entry>(entries))
            {
                Drop(entry);
                entry.Container = target;
                File(entry);
            }
        }

        private void ForgetReferent(object referent)
        {
            if (!_entriesByReferent.Remove(referent, out var entries)) return;
            foreach (var entry in entries)
            {
                Writing(entry, dropped: true);
                Drop(entry);
            }
        }

        private void File(Entry entry)
        {
            _cache[(entry.Position, entry.Container)] = entry;
            FileUnderPosition(entry);
            FileUnderReferent(entry.Position.Owner, entry);
            FileUnderReferent(entry.Position.PortalScope, entry);
            FileUnderReferent(entry.Container, entry);
        }

        private void Drop(Entry entry)
        {
            _cache.Remove((entry.Position, entry.Container));
            UnfileFromPosition(entry);
            UnfileFromReferent(entry.Position.Owner, entry);
            UnfileFromReferent(entry.Position.PortalScope, entry);
            UnfileFromReferent(entry.Container, entry);
        }

        private void FileUnderPosition(Entry entry)
        {
            if (!_entriesByPosition.TryGetValue(entry.Position, out var entries))
            {
                entries = new List<Entry>();
                _entriesByPosition[entry.Position] = entries;
            }
            entries.Add(entry);
        }

        private void UnfileFromPosition(Entry entry)
        {
            var entries = _entriesByPosition[entry.Position];
            entries.Remove(entry);
            if (entries.Count == 0) _entriesByPosition.Remove(entry.Position);
        }

        private void FileUnderReferent(object? referent, Entry entry)
        {
            if (referent == null) return;
            if (!_entriesByReferent.TryGetValue(referent, out var entries))
            {
                entries = new HashSet<Entry>();
                _entriesByReferent[referent] = entries;
            }
            entries.Add(entry);
        }

        // The referent ForgetReferent is dropping has already left the index, so it is not found here.
        private void UnfileFromReferent(object? referent, Entry entry)
        {
            if (referent == null) return;
            if (!_entriesByReferent.TryGetValue(referent, out var entries)) return;
            entries.Remove(entry);
            if (entries.Count == 0) _entriesByReferent.Remove(referent);
        }

        public void Clear()
        {
            _cache.Clear();
            _entriesByPosition.Clear();
            _entriesByReferent.Clear();
        }
    }
}
