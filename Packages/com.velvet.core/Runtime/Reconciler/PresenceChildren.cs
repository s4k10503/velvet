#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // The keys an AnimatePresence tracks its children by, and the Motion each of them carries.
    internal static class PresenceChildren
    {
        // The reserved key prefix for unkeyed children.
        private const string AutoKeyPrefix = "__ap_auto_";

        // Converts a children array into a keyed list, copying into a list rented from the pool.
        // The returned list must be returned via
        // ReconcilerBufferPool.Return after use.
        // Nested AnimatePresence does not corrupt this list because BufferPool provides recursion safety.
        internal static List<(string key, VNode node)> BuildKeyedMapCopy(ReconcilerBufferPool pool, VNode?[] children)
        {
            var result = pool.RentKeyedList();
            if (children == null)
            {
                return result;
            }

            var indexByKey = pool.RentIndexByKeyMap();
            try
            {
                var autoIndex = 0;
                foreach (var child in children)
                {
                    if (child == null)
                    {
                        continue;
                    }

                    if (child.Key != null && child.Key.StartsWith(AutoKeyPrefix))
                    {
                        FiberLogger.LogWarning("FiberNodeFactory",
                            $"Key \"{child.Key}\" uses reserved prefix \"{AutoKeyPrefix}\". This may conflict with auto-generated keys.");
                    }
                    var mapKey = PresenceChildMapKey(child.Key, ref autoIndex, indexByKey, out var firstChoice);
                    if (mapKey != firstChoice)
                    {
                        FiberLogger.LogWarning("FiberNodeFactory",
                            $"Duplicate key \"{firstChoice}\" detected. Both children render; give each child a unique key.");
                    }
                    result.Add((mapKey, child));
                }
                return result;
            }
            finally
            {
                pool.ReturnIndexByKeyMap(indexByKey);
            }
        }

        // The first occurrence keeps the key it was given. A later one is stored under a map key of its own,
        // numbered among the repeats of that key: on one shared key the extra child is removed on the
        // reconcile that drops it, rather than tracked as its own exit, and numbering by repeat rather than
        // by position keeps a repeat's key when an unrelated sibling is inserted ahead of it. Each key taken
        // holds the number of repeats it has had, and a spelling already taken, by a key given earlier or by
        // an earlier repeat, is skipped, so no repeat shares a map key with another child.
        // FiberContextSpine.PushPresenceChildren calls this same method.
        internal static string PresenceChildMapKey(
            string? childKey, ref int autoIndex, Dictionary<string, int> taken, out string firstChoice)
        {
            firstChoice = childKey ?? $"{AutoKeyPrefix}{autoIndex++}";
            if (taken.TryAdd(firstChoice, 0)) return firstChoice;
            var repeats = taken[firstChoice];
            // MUTANT_SURVIVES(equivalent, boundary): firstChoice is taken but is no candidate, so at most
            // Count - 1 candidates are taken and Count attempts always find a free one; one more changes nothing.
            for (var attempt = 0; attempt < taken.Count; attempt++)
            {
                var repeat = $"{AutoKeyPrefix}dup{++repeats}_{firstChoice}";
                if (!taken.TryAdd(repeat, 0)) continue;
                taken[firstChoice] = repeats;
                return repeat;
            }
            throw new InvalidOperationException($"No free map key for a repeat of \"{firstChoice}\".");
        }

        // Walks node and returns the first MotionNode descendant
        // reachable through transparent wrappers — ContextProviderNode, FragmentNode, and a z-managed
        // ElementNode. Returns the node itself when it is already a MotionNode, or
        // null when no MotionNode exists in this transparent-wrapper chain. Used by
        // AnimatePresence's else-branch
        // (Initial=false) where no warning should be emitted — so a Provider-wrapped Motion
        // contributes its transition / OnEnterComplete to the keyed entry: AnimatePresence tracks
        // the outer wrapper element while transitions remain on the inner motion components.
        internal static MotionNode? FindFirstMotionDescendant(VNode? node)
        {
            if (node == null) return null;
            if (node is MotionNode motion)
            {
                return motion;
            }
            // The transparent wrappers whose children can carry the Motion: a Provider, a Fragment, or a
            // z-managed ElementNode. The z-managed case is a narrow, deliberate carve-out that keeps a Motion
            // wrapped in a z-managed Div anchoring the presence. An ORDINARY (non-z) ElementNode is
            // deliberately NOT walked into: unlike Provider/Fragment it emits its own real DOM element, so
            // silently treating any Motion nested anywhere inside it as the presence anchor would surprise a
            // caller who wrapped a Motion in a plain structural Div for unrelated styling reasons.
            // The expansion treats a Component, a Memo and a Suspense as transparent too, and this walk still
            // stops at each: the first two hold a render function rather than children, and which of a
            // Suspense's two branches is emitted is settled inside the expansion this walk runs ahead of.
            var children = node switch
            {
                ContextProviderNode provider => provider.Children,
                FragmentNode fragment => fragment.Children,
                ElementNode elementNode when StyleZIndexClass.TryClassify(elementNode.ClassNames, out _)
                    => elementNode.Children,
                _ => null,
            };
            if (children != null)
            {
                foreach (var child in children)
                {
                    var found = FindFirstMotionDescendant(child);
                    if (found != null) return found;
                }
            }
            return null;
        }
    }
}
