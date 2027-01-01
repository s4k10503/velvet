#nullable enable
using System.Collections.Generic;

namespace Velvet
{
    // Per-element bookkeeping for the class-driven passes a variant payload can change, held in
    // VariantGates.VariantGateClasses. An entry is opened by whichever comes first: the reconcile pass
    // that sees the element DECLARE a gated payload (FiberNodePatcher.RecordVariantGateSource), the create or
    // patch that sees a gesture or drag channel or a play's classes carry one (VariantGates.ExpectGatePayload,
    // ExpectPlayGates), a create or patch under a [&>*]: container (ChildVariantHostDepth), or the toggle
    // itself for an element none of those named — a play on an element ExpectPlayGates did not reach. It outlives an emptied token set,
    // because the array it holds is what the NEXT toggle will need and no reconcile need ever run again to
    // re-record it.
    internal sealed class VariantGateState
    {
        // One slot per (token, priority) pair a variant currently has applied — the same slot model
        // StyleClassProjection keeps for the live class list, so the two agree on when a token is still
        // wanted. The projection decides which CLASSES may sit on the element; it cannot decide which of two
        // same-family tokens a class-driven pass reads, because that is settled by the order of the composed
        // array. This list carries that ranking.
        // Priority is the layer key, which carries the applying rule's place among its element's rules
        // (StyleLayerPriority.WithRule), so two rules asserting the same token hold a slot each, as they do in
        // the projection. Declaration is that same place, kept per slot to break a tie inside one priority.
        private readonly List<(string Token, long Priority, int Declaration)> _entries = new();

        private List<(string Token, long Priority, int Declaration)> _ranked = new();
        private List<(string Token, long Priority, int Declaration)> _rankedBefore = new();
        private readonly List<string> _tokens = new();

        // Each applied gate token once, weakest first. Empty means the element declares one but has none lit,
        // which is what puts it back on the cheap reconciled-array path.
        // These are appended to the reconciled array to form the class source the passes read, and every
        // family there resolves last-token-wins — so ascending is what makes the strongest payload win.
        public List<string> Tokens => _tokens;

        // Gate tokens of the reconciled array a play has taken off the element (StyleAnimationClassUtils), which
        // the composed source leaves out until the play puts them back.
        public List<string> Withheld { get; } = new();

        // Gate tokens of the reconciled array the project's theme gives another meaning or none
        // (StyleThemeClass.CollectReplacedGates).
        private readonly List<string> _replaced = new();

        // Called in the theme scope of the pass that records classNames as the reconciled array.
        public void ReadReplaced(string[] classNames)
        {
            _replaced.Clear();
            StyleThemeClass.CollectReplacedGates(classNames, _replaced);
        }

        // What the composed source leaves out of the reconciled array.
        public List<string> LeftOut
        {
            get
            {
                if (_replaced.Count == 0 || Withheld.Count == 0)
                {
                    return _replaced.Count == 0 ? Withheld : _replaced;
                }
                var both = new List<string>(Withheld);
                both.AddRange(_replaced);
                return both;
            }
        }

        // Whether the composed source differs from the reconciled array.
        public bool Composes => _tokens.Count != 0 || Withheld.Count != 0 || _replaced.Count != 0;

        // Withholds or restores one reconciled token, reporting whether that changed anything.
        public bool Withhold(string token, bool on)
        {
            var index = Withheld.IndexOf(token);
            if (on == index >= 0)
            {
                return false;
            }
            if (on)
            {
                Withheld.Add(token);
            }
            else
            {
                Withheld.RemoveAt(index);
            }
            return true;
        }

        // Records / drops one applied payload, reporting whether Tokens changed as a sequence or one of them in the
        // priority it stands at (StrongestKey) — which is what decides whether the caller re-derives the gated
        // passes. A token a STRONGER live layer still asserts survives the drop and reports no change; two layers at
        // one priority share a slot, exactly as they do in the projection, so the second one to leave is what
        // drops it there and here alike.
        public bool Track(string cls, long priority, int declaration, bool on)
        {
            var index = IndexOf(cls, priority);
            if (on)
            {
                if (index >= 0)
                {
                    // A slot the key already names: a re-apply keeps the later position and an idempotent one
                    // leaves it alone.
                    if (declaration <= _entries[index].Declaration)
                    {
                        return false;
                    }
                    _entries[index] = (cls, priority, declaration);
                }
                else
                {
                    _entries.Add((cls, priority, declaration));
                }
            }
            else
            {
                // declaration is not consulted here: the slot is keyed by (token, priority), and the priority
                // already names the rule. Callers pass it anyway, to keep their clear and evaluate loops the
                // same call.
                if (index < 0)
                {
                    return false;
                }
                _entries.RemoveAt(index);
            }
            return Reorder();
        }

        // Ranks each distinct token by its HIGHEST asserted priority, so a token two layers assert sits where
        // the stronger one puts it, and breaks a tie within a band by that layer's declaration position.
        // A stable insertion sort, so a token neither key separates keeps arrival order.
        //
        // What was verified, enumerated over StyleLayerPriority rather than summarised: the structural ranks,
        // Supports, Aria and Data have one side-table supplier each; the responsive ranks and Dark have the
        // conditional manipulator; the group/peer ranks have the relational one; the element-state ranks have
        // the state manipulator; Has has BOTH the has-[.class]: side table and the event-driven manipulator;
        // and ChildVariant has the child-combinator manipulator alone. All of those declare a position. The
        // important band is those priorities with one more bit set, so it partitions identically.
        //
        // A stacked payload ranks at every part it carries (see StyleLayerPriority.Stack), so one gated by the
        // child-combinator manipulator keeps that variant in its rank and never ties a payload the child declares
        // itself. Between two payloads with no position, NoDeclaration being the weakest rank leaves arrival
        // order to decide.
        // Quadratic on a handful of tokens, and only on a toggle; the per-patch composition just reads it.
        private bool Reorder()
        {
            (_ranked, _rankedBefore) = (_rankedBefore, _ranked);
            BuildRanked();
            for (var i = 1; i < _ranked.Count; i++)
            {
                var item = _ranked[i];
                var at = i;
                while (at > 0 && Outranks(_ranked[at - 1], item))
                {
                    _ranked[at] = _ranked[at - 1];
                    at--;
                }
                _ranked[at] = item;
            }

            if (SameRanks(_ranked, _rankedBefore))
            {
                return false;
            }
            _tokens.Clear();
            foreach (var ranked in _ranked)
            {
                _tokens.Add(ranked.Token);
            }
            return true;
        }

        // The key of the strongest applied token claims accepts, or the base one where it accepts none.
        public long StrongestKey(System.Func<string, bool> claims)
        {
            for (var i = _ranked.Count - 1; i >= 0; i--)
            {
                if (claims(_ranked[i].Token))
                {
                    return _ranked[i].Priority;
                }
            }
            return StyleLayerPriority.Base;
        }

        private static bool Outranks((string Token, long Priority, int Declaration) a,
            (string Token, long Priority, int Declaration) b)
            => a.Priority > b.Priority || (a.Priority == b.Priority && a.Declaration > b.Declaration);

        // Each distinct token at the strongest priority any layer asserts it at, carrying that same layer's
        // declaration — the tie-break has to come from the rule that WINS the token, not from a weaker one
        // that also names it.
        private void BuildRanked()
        {
            _ranked.Clear();
            foreach (var entry in _entries)
            {
                if (RankOf(entry.Token) < 0)
                {
                    _ranked.Add(StrongestOf(entry.Token));
                }
            }
        }

        private (string Token, long Priority, int Declaration) StrongestOf(string cls)
        {
            var strongest = (Token: cls, Priority: long.MinValue, Declaration: StyleVariantPayload.NoDeclaration);
            foreach (var entry in _entries)
            {
                if (entry.Token == cls && entry.Priority > strongest.Priority)
                {
                    strongest = entry;
                }
            }
            return strongest;
        }

        private int RankOf(string cls)
        {
            for (var i = 0; i < _ranked.Count; i++)
            {
                if (_ranked[i].Token == cls)
                {
                    return i;
                }
            }
            return -1;
        }

        private int IndexOf(string cls, long priority)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Priority == priority && _entries[i].Token == cls)
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool SameRanks(List<(string Token, long Priority, int Declaration)> a,
            List<(string Token, long Priority, int Declaration)> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }
            for (var i = 0; i < a.Count; i++)
            {
                if (a[i].Token != b[i].Token || a[i].Priority != b[i].Priority)
                {
                    return false;
                }
            }
            return true;
        }

        // The class array this element's last reconcile pass was given — the only source carrying the tokens
        // no class list can hold (variant tokens, and the bracket / static-scale values that resolve to
        // inline style), which is why the resolved array is built ON it rather than from the live list alone.
        //
        public string[]? Reconciled;

        // The array the passes were last given. Returned again, by reference, whenever the freshly composed
        // one matches it token for token — so a tracked element allocates only on a real change, and the
        // paint layers' "did the classes change" question is answered by a reference compare.
        public string[]? Resolved;

        // Whether a pass of this element's own has resolved it, which is what lets the re-sync run the
        // wrapper-less paint tail. An element made or patched under a [&>*]: container is recorded as it is
        // made, so the container's payload paints at mount for it; False for an element nothing but a toggle
        // has ever named, for which the re-sync drives the layout gates alone until its next patch.
        public bool PaintTail;
    }
}
