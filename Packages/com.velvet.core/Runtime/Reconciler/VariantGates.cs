#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The gate tokens variants and plays have toggled onto each element, and what composes its class source from them.
    internal sealed class VariantGates
    {
        private readonly ReconcilerContext _ctx;

        internal VariantGates(ReconcilerContext ctx) => _ctx = ctx;

        // Elements a VARIANT currently has a gate token toggled onto, keyed by that element. A gate token is
        // one whose mere presence in a class array decides what a class-driven pass builds; the families are
        // enumerated once, in StyleVariantPayload.IsVariantGateToken. Those
        // passes are configured from the RECONCILED class array, which never carries such a token: `md:grid`
        // is a variant token, and the bare `grid` it resolves to is written straight onto the live class list
        // by the conditional manipulator without passing back through the reconciler. An entry here marks the
        // element as one whose passes must read a class source that APPENDS the tokens recorded below to that
        // array (see FiberNodePatcher.ResolveVariantClasses), so `gap-4 md:grid md:grid-cols-3` lays out as a
        // spaced grid above the breakpoint and as a gapped flex row below it, and `md:shadow-lg` paints a
        // shadow. Only the gate tokens are tracked, so an ordinary `hover:bg-red` element never gets an entry
        // and never pays the composition. Written by StyleVariantPayload.Apply for EVERY variant family (state
        // / conditional / relational / child / stacked / has-), since any of them can carry such a payload.
        public ElementSideTable<VariantGateState> VariantGateClasses { get; } = new();

        // Hook to re-run every class-driven pass a variant payload can change (the layout manipulators and
        // the paint layers) against the element's current class source, set by FiberNodePatcher.
        // StyleVariantPayload.Apply invokes it after a variant toggles one of the gate tokens above: that
        // toggle happens outside any reconcile pass (a breakpoint crossing, a theme flip, a pointer state
        // change), so nothing else would re-run those passes. Null until the patcher wires it.
        public System.Action<VisualElement> VariantGatedReSync { get; set; } = null!;

        // A class channel that is not a variant (whileHoverClass, a drag's class) carrying a gate token needs the
        // element's class source recorded as a declared variant payload does (FiberNodePatcher.RecordVariantGateSource),
        // so a toggle re-derives its paints. Called ahead of the create path's paint resolution.
        internal void ExpectGatePayload(VisualElement element, string[] payloads)
        {
            if (StyleVariantPayload.CarriesGatePayload(payloads))
            {
                VariantGateClasses.TryAdd(element, new VariantGateState());
            }
        }

        // A play's class (StyleAnimationClassUtils) as the composed class source sees it: a gate token the play
        // shows ranks at the play's priority, one a play takes off that the reconciled array names is withheld
        // from it, and any add restores a withheld token. A class put on at the base priority rests there, so it
        // is the reconciled array's again. Returns whether the composition changed.
        internal bool TrackPlayGate(VisualElement element, string token, long priority, bool on, bool important = false)
        {
            if (!StyleVariantPayload.IsVariantGateToken(token))
            {
                return false;
            }
            if (on)
            {
                var shown = priority != StyleLayerPriority.Base
                    && TrackVariantGateClass(element,
                        important && StyleVariantPayload.IsImportanceAware(token) ? "!" + token : token, priority,
                        StyleVariantPayload.NoDeclaration, on: true);
                return RestoreWithheld(element, token) | shown;
            }
            var hidden = UntrackPlayGate(element, token);
            return (VariantGateClasses.TryGetValue(element, out var state) && state.Reconciled != null
                    && ReconciledNames(state.Reconciled, token) && state.Withhold(token, on: true))
                | hidden;
        }

        // A play's class that came to rest: the reconciled array carries it from now on.
        internal bool RestPlayGate(VisualElement element, string token)
            => StyleVariantPayload.IsVariantGateToken(token) && UntrackPlayGate(element, token);

        // Drops the slot a play's class holds, at whichever of the two play bands it was shown in.
        private bool UntrackPlayGate(VisualElement element, string token)
            => Untrack(element, token, StyleLayerPriority.Animation) | Untrack(element, token, StyleLayerPriority.Exit);

        private bool Untrack(VisualElement element, string token, long priority)
            => TrackVariantGateClass(element, token, priority, StyleVariantPayload.NoDeclaration, on: false)
                | TrackVariantGateClass(element, "!" + token, priority, StyleVariantPayload.NoDeclaration, on: false);

        private bool RestoreWithheld(VisualElement element, string token)
            => VariantGateClasses.TryGetValue(element, out var state) && state.Withhold(token, on: false);

        private static bool ReconciledNames(string[] reconciled, string token)
        {
            foreach (var cls in reconciled)
            {
                if (!string.IsNullOrEmpty(cls) && StyleArbitraryValueResolver.StripImportant(cls, out _) == token)
                {
                    return true;
                }
            }
            return false;
        }

        // ExpectGatePayload for the classes a play can show on element: a Motion's poses and transitions, and the
        // classes of the transition of the presence child being emitted, whose classic play can land on an
        // element of that child's ahead of its Motion.
        internal void ExpectPlayGates(VisualElement element, MotionNode? motion)
        {
            if (motion != null)
            {
                ExpectTransitionGates(element, motion.Transition);
                if (motion.Variants != null)
                {
                    foreach (var variant in motion.Variants.Values)
                    {
                        ExpectGatePayload(element, V.ParseClassNames(variant.ClassName));
                        ExpectTransitionGates(element, variant.Transition);
                    }
                }
            }
            ExpectTransitionGates(element, _ctx.PresenceAnchorMotion?.Transition);
        }

        private void ExpectTransitionGates(VisualElement element, StyleTransitionConfig? transition)
        {
            if (transition == null)
            {
                return;
            }
            ExpectGatePayload(element, transition.EnterFromClasses);
            ExpectGatePayload(element, transition.EnterToClasses);
            ExpectGatePayload(element, transition.ExitFromClasses);
            ExpectGatePayload(element, transition.ExitToClasses);
        }

        // Records / drops one variant-applied gate token for target at the priority its payload was applied
        // at — the same one StyleClassProjection layers the class itself at, so the token set and the class
        // list rank and expire together — plus, for the rules that carry one, the rule place (see
        // VariantDeclarations) that settles a tie inside that priority. Returns true when the composed order actually changed, so the
        // caller signals a re-derive exactly once per real change: a manipulator may re-assert an
        // already-applied payload, and an off-toggle for a payload that was never on is a no-op, either of
        // which would drift a count.
        internal bool TrackVariantGateClass(VisualElement target, string cls, long priority, int declaration,
            bool on)
        {
            if (on)
            {
                if (!VariantGateClasses.TryGetValue(target, out var state))
                {
                    state = new VariantGateState();
                    VariantGateClasses[target] = state;
                }
                return state.Track(cls, priority, declaration, on: true);
            }

            // The entry stays behind once its last token leaves: an empty token set is already what puts the
            // element back on the cheap reconciled-array path, and the recorded array is what the NEXT toggle
            // composes from — dropping it would leave a payload that turns on again with nothing to build on,
            // since no reconcile need ever run in between to re-record it.
            return VariantGateClasses.TryGetValue(target, out var current)
                && current.Track(cls, priority, declaration, on: false);
        }
    }
}
