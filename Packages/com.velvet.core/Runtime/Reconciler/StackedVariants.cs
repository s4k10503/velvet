#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The manipulators of variants stacked on others, by element and by the outer variant that gates each.
    internal sealed class StackedVariants
    {
        private readonly ReconcilerContext _ctx;

        internal StackedVariants(ReconcilerContext ctx) => _ctx = ctx;

        // Stacked-variant manipulators (dark:hover:..., group-hover:focus:...), keyed by (target, outer owner,
        // inner kind, inner name, leaf) so each distinct stacked leaf gets its own gated manipulator and is torn
        // down with the element. The owner is the top-level manipulator instance (or a parent stacked
        // manipulator for a 3-deep stack), so two different outer variants stacking the same inner+leaf stay
        // distinct. innerName is the relational name of a NAMED inner (dark:group-hover/sidebar:bg-on) — "" for
        // every other inner — so two stacked named relationals (dark:group-hover/a / dark:group-hover/b) get
        // separate manipulators resolving their own source.
        public IReadOnlyDictionary<(VisualElement target, object owner, long outerPriority, StyleVariantKind inner, string innerName, string? leaf), StyleStackedVariantManipulator> StackedVariantManipulators => _stackedVariantManipulators;
        private readonly Dictionary<(VisualElement target, object owner, long outerPriority, StyleVariantKind inner, string innerName, string? leaf), StyleStackedVariantManipulator> _stackedVariantManipulators = new();

        // The same registrations grouped by target, so a settle on one element reads that element's entries
        // instead of copying the whole registry. Written only by AddStackedVariant, RemoveStackedVariant and
        // ClearStackedVariants, beside the registry above. A target's entry goes with its last registration, so
        // the index holds no element the registry has let go of. An entry carries its manipulator beside its
        // key so that reading a target's manipulators looks no key up in the registry.
        private readonly Dictionary<VisualElement, List<StackedVariantRegistration>> _stackedVariantsByTarget = new();

        private readonly struct StackedVariantRegistration
        {
            public readonly (VisualElement target, object owner, long outerPriority, StyleVariantKind inner, string innerName, string? leaf) Key;
            public readonly StyleStackedVariantManipulator Manipulator;

            public StackedVariantRegistration((VisualElement target, object owner, long outerPriority, StyleVariantKind inner, string innerName, string? leaf) key,
                StyleStackedVariantManipulator manipulator)
            {
                Key = key;
                Manipulator = manipulator;
            }
        }

        private void AddStackedVariant((VisualElement target, object owner, long outerPriority, StyleVariantKind inner, string innerName, string? leaf) key, StyleStackedVariantManipulator manipulator)
        {
            _stackedVariantManipulators[key] = manipulator;
            if (!_stackedVariantsByTarget.TryGetValue(key.target, out var registrations))
            {
                registrations = new List<StackedVariantRegistration>();
                _stackedVariantsByTarget[key.target] = registrations;
            }
            registrations.Add(new StackedVariantRegistration(key, manipulator));
        }

        private StyleStackedVariantManipulator? RemoveStackedVariant((VisualElement target, object owner, long outerPriority, StyleVariantKind inner, string innerName, string? leaf) key)
        {
            if (!_stackedVariantManipulators.Remove(key, out var removed))
            {
                return null;
            }
            var registrations = _stackedVariantsByTarget[key.target];
            // MUTANT_SURVIVES(unreachable, boundary): AddStackedVariant listed every manipulator the registry
            // holds under its key's target, so the loop finds removed and breaks before i reaches Count.
            for (var i = 0; i < registrations.Count; i++)
            {
                if (ReferenceEquals(registrations[i].Manipulator, removed))
                {
                    registrations.RemoveAt(i);
                    break;
                }
            }
            if (registrations.Count == 0)
            {
                _stackedVariantsByTarget.Remove(key.target);
            }
            return removed;
        }

        internal void ClearStackedVariants()
        {
            _stackedVariantManipulators.Clear();
            _stackedVariantsByTarget.Clear();
        }

        internal bool HasStackedVariantsOn(VisualElement target) => _stackedVariantsByTarget.ContainsKey(target);

        // A caller walks the copy rather than the index: a settle applies a payload, and a payload that is
        // itself a variant re-enters GateStackedVariant, which adds to and removes from the very list it would
        // be reading. StackedVariantEdgeTests pins the case.
        internal void CopyStackedVariantsOn(VisualElement target, List<StyleStackedVariantManipulator> into)
        {
            if (!_stackedVariantsByTarget.TryGetValue(target, out var registrations))
            {
                return;
            }
            foreach (var registration in registrations)
            {
                into.Add(registration.Manipulator);
            }
        }

        // Walks the whole registry over a pooled copy, for the reason CopyStackedVariantsOn gives.
        internal void ForEachStackedVariant<TState>(TState state,
            System.Action<StyleStackedVariantManipulator, TState> action)
        {
            if (_stackedVariantManipulators.Count == 0)
            {
                return;
            }
            var stacked = _ctx.BufferPool.RentStackedVariantList();
            try
            {
                foreach (var manipulator in _stackedVariantManipulators.Values)
                {
                    stacked.Add(manipulator);
                }
                foreach (var manipulator in stacked)
                {
                    action(manipulator, state);
                }
            }
            finally
            {
                _ctx.BufferPool.ReturnStackedVariantList(stacked);
            }
        }

        // Walked over a copy, each removed before it is detached and skipped once already gone: a detach closes
        // its leaf through GateStackedVariant, which can remove a registration listed after it.
        internal void DetachStackedVariants(VisualElement target)
        {
            if (!_stackedVariantsByTarget.TryGetValue(target, out var registrations))
            {
                return;
            }
            foreach (var registration in registrations.ToArray())
            {
                var removed = RemoveStackedVariant(registration.Key);
                if (removed != null)
                {
                    target.RemoveManipulator(removed);
                }
            }
        }

        // Detaches and forgets every stacked manipulator owner gated, and every one those gated in turn, for an
        // owner that is going away while its target stays: no call opens their gates again, and a retained one
        // would otherwise stay on the element, hooked, until unmount.
        internal void DropStackedVariants(object owner)
        {
            List<(VisualElement, object, long, StyleVariantKind, string, string?)>? owned = null;
            foreach (var kv in _stackedVariantManipulators)
            {
                if (ReferenceEquals(kv.Key.owner, owner))
                {
                    (owned ??= new List<(VisualElement, object, long, StyleVariantKind, string, string?)>()).Add(kv.Key);
                }
            }
            if (owned == null)
            {
                return;
            }
            foreach (var key in owned)
            {
                var dropped = RemoveStackedVariant(key);
                if (dropped != null)
                {
                    key.Item1.RemoveManipulator(dropped);
                    DropStackedVariants(dropped);
                }
            }
        }

        // Looks up/creates the stacked manipulator for this outer owner + inner variant + leaf and toggles its
        // outer gate. Called by StyleVariantPayload.Apply when a payload is itself a variant. A named inner
        // relational (group-hover/sidebar:) threads its name through so the nested manipulator resolves the
        // named source, not the unnamed group/peer.
        internal void GateStackedVariant(VisualElement target, object owner, string variantPayload,
            bool outerOn, long outerPriority, int declaration)
        {
            if (!StyleVariantClass.TryParse(variantPayload, out var innerKind, out var innerName, out var leafPayload))
            {
                return;
            }
            // outerPriority is part of the key because two sub-states of one owning manipulator (dark: + sm:
            // share the conditional manipulator; the six group/peer states share the relational one) have the
            // same owner instance and must NOT share a stacked manipulator or its single outer-gate bit.
            var key = (target, owner, outerPriority, innerKind, innerName ?? string.Empty, leafPayload);
            if (outerOn)
            {
                if (!_stackedVariantManipulators.TryGetValue(key, out var m))
                {
                    var innerPriority = StyleLayerPriority.ForVariant(innerKind, innerName);
                    var priority = StyleLayerPriority.Stack(outerPriority, innerPriority);
                    m = new StyleStackedVariantManipulator(_ctx, innerKind, innerName,
                        new string?[] { leafPayload }, priority, declaration);
                    m.SeedInner(_ctx.Host.Styling.VariantManipulators.TryGetValue(target, out var local)
                        ? local.Holds(innerKind)
                        : StyleVariantManipulator.LiveHolds(target, innerKind));
                    AddStackedVariant(key, m);
                    target.AddManipulator(m);
                }
                else
                {
                    // A retained manipulator was built at an earlier render, and the rule's place moves with the
                    // element's other rules; it takes the current one while its gate is still closed.
                    m.Redeclare(declaration);
                }
                m.SetOuterGate(true);
            }
            else if (_stackedVariantManipulators.TryGetValue(key, out var m))
            {
                // Outer gate closed: clear the leaf. Level-based inners (dark, responsive) are then
                // detached + dropped so their subscription (a stacked dark:'s process-wide
                // DarkModeChanged) is released immediately, not left until unmount — safe because a
                // re-created manipulator re-derives that ambient truth on attach. An EDGE-based
                // inner (hover/focus/active, element-local or relational) must stay attached with
                // just the gate closed: its pointer/focus signals fire only on state edges, so a
                // fresh instance cannot re-seed "pointer already over" and a continuously-held
                // hover would be lost across an outer close/reopen until a physical re-hover. Its
                // hooks are per-element (no process-wide leak) and unmount still sweeps it.
                m.SetOuterGate(false);
                if (!m.RetainsAcrossOuterClose)
                {
                    target.RemoveManipulator(m);
                    RemoveStackedVariant(key);
                    DropStackedVariants(m);
                }
            }
        }
    }
}
