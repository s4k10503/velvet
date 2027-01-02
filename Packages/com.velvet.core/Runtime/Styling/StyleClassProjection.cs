using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The class-list half of an element's cascade model: which utility class every priority layer wants, and
    // which of those may sit on the live class list at once.
    //
    // Bundled utilities are single-class selectors, so two of them tie on specificity and USS breaks the tie
    // by declaration order — which has nothing to do with which one the author meant to win. Applying a
    // variant payload later cannot change that. So the winner is decided here instead, per USS longhand,
    // from the priority the payload's manipulator already computes, and the losers are taken off the element.
    //
    // The verdict is RECOMPUTED from the whole model on every change rather than bookkept as a stack of
    // removals to undo. Restoring a payload that turns off is then structural: it falls out of the model no
    // longer holding that layer, whatever else is active at the time.
    //
    // A class whose property set is wholly CONTAINED in what higher priorities claim is suppressed. One that
    // merely OVERLAPS it survives while it still owns something nothing above claims, and the bundled
    // stylesheets declare every utility before the narrower ones its set contains, so `size-8 md:w-4` resolves the
    // width correctly on source order alone. A side radius overlapping another (`rounded-l` and `rounded-t` share
    // one corner) is the one shape of overlap the bundled sheets have outside the anim-* presets, and it is
    // replaced by the per-corner classes of the corners it still owns (StyleCornerRemainder).
    //
    // A class with no entry in StyleUtilityProperties — a user's own, or one of the families Velvet realises
    // in C# rather than in USS — has an empty property set until a probe reads its rule. On a Motion the rules are read
    // from the stylesheets and ranked by MotionPoseSheets, and the class stays on the element (Model.Ruled).
    internal static class StyleClassProjection
    {
        // The base priority takes the model-free path until some payload above it exists: two base classes
        // tie by declaration order with or without a model, so building one for the overwhelming majority of
        // elements (a class list with no variant, no important modifier and no bracket value) would buy
        // nothing.
        public static void Add(VisualElement element, string cls, long priority)
        {
            var model = StyleArbitraryValueResolver.TryGetProjection(element, out var previousUniform);
            AddToModel(element, cls, priority, model);
            StyleArbitraryValueResolver.NotifyClassesChanged(element, previousUniform);
        }

        private static void AddToModel(VisualElement element, string cls, long priority, Model? model)
        {
            CornerRadiusFit.TrackClass(element, cls);
            StyleTransitionBehavior.TrackClass(element, cls);
            if (model == null)
            {
                if (priority == StyleLayerPriority.Base)
                {
                    element.AddToClassList(cls);
                    return;
                }
                model = StyleArbitraryValueResolver.GetOrCreateProjection(element);
                model.SeedBaseLayer(element);
            }
            model.Add(element, cls, priority);
        }

        public static void Remove(VisualElement element, string cls, long priority)
        {
            var model = StyleArbitraryValueResolver.TryGetProjection(element, out var previousUniform);
            RemoveFromModel(element, cls, priority, model);
            CornerRadiusFit.NoteClassWrite(element);
            StyleArbitraryValueResolver.NotifyClassesChanged(element, previousUniform);
        }

        private static void RemoveFromModel(VisualElement element, string cls, long priority, Model? model)
        {
            if (model != null)
            {
                model.Remove(element, cls, priority);
                return;
            }
            // No model means no payload above the base priority was ever applied, so an off-toggle from one
            // is spurious and must not touch the class list. Several families (structural, has-[.class]:,
            // data-/aria-, supports-) issue an unconditional off for a rule that never matched, and the class
            // it names may be the author's own literal token.
            if (priority == StyleLayerPriority.Base)
            {
                element.RemoveFromClassList(cls);
            }
        }

        internal static bool HoldsUnderVariant(VisualElement element, string cls)
            => StyleArbitraryValueResolver.TryGetProjection(element)?.HoldsUnderVariant(cls) == true;

        internal static bool Suppresses(VisualElement element, string cls)
            => StyleArbitraryValueResolver.TryGetProjection(element)?.Suppresses(cls) == true;

        // A class its own writer (StyleAnimationClassUtils) puts on and takes off the live list, rather than a
        // payload. The model ranks it at priority while it is on, so a payload above still outranks it and a
        // play's class outranks the element's own, and a payload's removal leaves it on. The writer's removal
        // takes it off whatever else wants it, a variant payload in force aside (RawReleased). The base priority
        // takes the model-free path, as Add's does.
        public static void RawAdded(VisualElement element, string cls, long priority)
        {
            var model = StyleArbitraryValueResolver.TryGetProjection(element);
            if (model == null)
            {
                if (priority == StyleLayerPriority.Base)
                {
                    return;
                }
                model = StyleArbitraryValueResolver.GetOrCreateProjection(element);
                model.SeedBaseLayer(element);
            }
            model.RawAdded(element, cls, priority);
            AuthoredTransform.Resync(element);
        }

        // The removal half of RawAdded. It also forgets the class at the base priority, where a seed adopted it
        // if the model was built while the class was on.
        public static void RawRemoved(VisualElement element, string cls)
        {
            StyleArbitraryValueResolver.TryGetProjection(element)?.RawRemoved(element, cls);
            AuthoredTransform.Resync(element);
        }

        // The writer's removal of a class a variant payload in force still holds, which stays on the list: only
        // the rank a play gave it above the base goes.
        public static void RawReleased(VisualElement element, string cls)
        {
            StyleArbitraryValueResolver.TryGetProjection(element)?.RawReleased(element, cls);
            AuthoredTransform.Resync(element);
        }

        // Ranks a class a play ranked above the base as the element's own from now on, at priority, the base one or the
        // important one of the base. A class the play's rank no
        // longer holds — taken off since, or never ranked — is left alone, so a rank never outlives its class.
        public static void RawRested(VisualElement element, string cls, long priority)
        {
            StyleArbitraryValueResolver.TryGetProjection(element)?.RawRested(element, cls, priority);
            AuthoredTransform.Resync(element);
        }

        // Whether cls is element's own while the projection keeps it off the live class list: declared by its
        // className, or put on by a play (RawAdded).
        internal static bool SuppressesOwnClass(VisualElement element, string cls)
            => StyleArbitraryValueResolver.TryGetProjection(element)?.SuppressesOwnClass(cls) == true;

        // Whether cls sits on element's live class list only because a variant payload put it there.
        internal static bool IsHeldOnlyByPayload(VisualElement element, string cls)
            => StyleArbitraryValueResolver.TryGetProjection(element)?.HeldOnlyByPayload(cls) == true;

        // Called by StyleArbitraryValueResolver, because an inline layer both outranks the classes below it
        // and can itself be outranked by a class above it.
        internal static void OnInlineLayersChanged(VisualElement element, Model model) => model.Recompute(element);

        // The inline half of the cascade, seen from the class half. Implemented by the layer map the model is
        // stored on, so a recompute reaches it directly rather than resolving the element through the weak
        // table once per question — three lookups per toggle on a list that toggles every row.
        internal interface ILayerHost
        {
            bool HasLayers { get; }

            void CollectLayers(List<InlineLayer> into);

            void ApplyFloors(VisualElement element, Dictionary<ArbitraryProperty, long> floors);
        }

        private static readonly int s_gateCount = System.Enum.GetValues(typeof(StyleUtilityGate)).Length;

        // Stand-ins handed to readers when the lazily allocated field is still null. Never mutated.
        private static readonly List<InlineLayer> s_noInlineLayers = new();
        private static readonly Dictionary<ArbitraryProperty, long> s_noFloors = new();

        // One element's layers. Lives on the arbitrary-value LayerMap (see
        // StyleArbitraryValueResolver.GetOrCreateProjection) so the class half and the inline half of the
        // cascade share one lifetime and are scrubbed by one call.
        internal sealed class Model
        {
            private readonly ILayerHost _host;
            private readonly List<Entry> _entries = new();
            private readonly StyleLonghandSet[] _claimed = new StyleLonghandSet[s_gateCount];
            // Classes this model took off the element. Nothing else may be re-added: a class another
            // subsystem removed from the live list (the animation scheduler, the presence exit) must stay
            // gone even while the model still records the layer that asked for it.
            private HashSet<string>? _suppressed;
            private List<InlineLayer>? _inline;
            private Dictionary<ArbitraryProperty, long>? _floors;
            private Dictionary<string, bool>? _verdict;
            // The per-corner classes standing in for a side radius a higher layer took one corner of
            // (StyleCornerRemainder), by the class they stand in for; and the ones this put on the element.
            private Dictionary<string, string[]>? _remainderOf;
            private HashSet<string>? _remainders;
            private int _deadCount;
            private TransformPart _claimedParts;
            // Of Ruled: the classes a stylesheet of an application's gives, and what of each rank their rules that match show
            // over the inline layers, with what the walk has come to of that.
            private readonly HashSet<string> _ruled = new();
            private Dictionary<long, StyleLonghandSet>? _shown;
            private StyleLonghandSet _claimedByRules;

            // Whether MotionPoseSheets ranks the classes of an application's here: none is taken off the element, nor takes
            // another off.
            public bool Ruled { get; set; }

            public Model(ILayerHost host) => _host = host;

            private List<InlineLayer> Inline => _inline ?? s_noInlineLayers;

            // Adopts what is already on the element as the base layer. The model is not built until a payload
            // above the base priority arrives, which is long after the reconciler wrote the base classes
            // straight onto the element — without this the arriving payload would find nothing to outrank.
            //
            // Classes carrying no USS rule are seeded too, though they can neither claim a property nor lose
            // one: recording them is what lets a payload naming a class the element ALREADY carries
            // (`gap-4` beside `md:gap-4`) leave that class behind when the payload turns off.
            public void SeedBaseLayer(VisualElement element)
            {
                foreach (var cls in element.GetClasses())
                {
                    var (properties, gate) = RuleOf(element, cls, request: false);
                    _entries.Add(new Entry(cls, StyleLayerPriority.Base, properties, gate));
                }
            }

            public void Add(VisualElement element, string cls, long priority)
            {
                if (priority == StyleLayerPriority.Base)
                {
                    }
                if (IndexOf(cls, priority) < 0)
                {
                    var (properties, gate) = RuleOf(element, cls, request: priority != StyleLayerPriority.Base && !Ruled);
                    _entries.Add(new Entry(cls, priority, properties, gate));
                    if (priority != StyleLayerPriority.Base && !Ruled && !properties.IsEmpty && !StyleUtilityProperties.TryGet(cls, out _))
                    {
                        AskForTheRest(element);
                    }
                }
                Recompute(element);
                if (IsAlive(cls))
                {
                    element.AddToClassList(cls);
                }
            }

            public void Remove(VisualElement element, string cls, long priority)
            {
                var index = IndexOf(cls, priority);
                if (index >= 0)
                {
                    _entries.RemoveAt(index);
                }
                // The className dropping a class takes it off whatever a play wants, as a class attribute the
                // render rewrites does; a payload is no class of the element's, so its going leaves a play's.
                var declared = IsBase(priority);
                var leaves = !Holds(cls) && (declared || IndexOfRaw(cls, null) < 0);
                if (leaves)
                {
                    DropRaw(cls);
                }
                Recompute(element);
                // The last layer wanting this class is gone, so it leaves whether or not it was suppressed —
                // and the suppression marker leaves with it, or a re-add would find the class already
                // "restored" and never put it back.
                if (leaves)
                {
                    element.RemoveFromClassList(cls);
                    _suppressed?.Remove(cls);
                }
            }

            // What a class writes and under which gate: the bundled table's answer, else the properties a probe read
            // off the application's own rule (StyleUserClassProperties), empty until it has. Only a variant payload of
            // a class of the application's own sends a probe out (request), and Learn and AskForTheRest send the rest.
            private static (StyleLonghandSet Properties, int Gate) RuleOf(VisualElement element, string cls, bool request)
            {
                if (StyleUtilityProperties.TryGet(cls, out var rule))
                {
                    return (rule.Properties, (int)rule.Gate);
                }
                var learned = StyleLonghandSet.Empty;
                if (request)
                {
                    StyleUserClassProperties.TryGet(element, cls, out learned);
                }
                else
                {
                    StyleUserClassProperties.TryGetKnown(element, cls, out learned);
                }
                return (learned, (int)StyleUtilityGate.None);
            }

            // Reads the other classes of the application's own on the element, which a payload of one that sets
            // something is ranked against.
            private void AskForTheRest(VisualElement element)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    if (!_entries[i].Properties.IsEmpty)
                    {
                        continue;
                    }
                    var known = StyleUserClassProperties.TryGet(element, _entries[i].Class, out var found);
                    if (known)
                    {
                        _entries[i] = _entries[i].WithProperties(found);
                    }
                }
            }

            // Gives the entries of cls the properties a probe has now read for it, and ranks again.
            public void Learn(VisualElement element, string cls, StyleLonghandSet properties)
            {
                var learned = false;
                for (var i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].Class == cls && _entries[i].Properties.IsEmpty)
                    {
                        _entries[i] = _entries[i].WithProperties(properties);
                        learned = true;
                    }
                }
                if (learned && !properties.IsEmpty)
                {
                    AskForTheRest(element);
                }
                if (learned)
                {
                    Recompute(element);
                }
            }

            // A ranking-only entry: its writer puts the class on the live list, and the entry keeps it there only
            // against a payload's removal (Holds skips it). It lives only while the class is on that list or
            // suppressed by this model: RawRemoved drops it, and so does the className's Remove once nothing else
            // holds the class.
            public void RawAdded(VisualElement element, string cls, long priority)
            {
                // A class put on at the base priority rests there, so a play that ranked it higher has ended.
                if (IsBase(priority))
                {
                    DropRaisedRaw(cls);
                }
                // MUTANT_SURVIVES(equivalent, boundary): IndexOfRaw answers -1 or an index, and at index 0 the mutant
                // adds a second ranking-only entry to the same slot, which ranks as the first does and is dropped with
                // it.
                if (IndexOfRaw(cls, priority) < 0)
                {
                    var (properties, gate) = RuleOf(element, cls, request: false);
                    _entries.Add(new Entry(cls, priority, properties, gate, rankOnly: true));
                }
                Recompute(element);
            }

            // The writer's removal stands whatever else wants the class, so its suppression goes with it: a raw
            // add that finds the class still marked suppressed would leave it on the list however it ranks.
            public void RawRemoved(VisualElement element, string cls)
            {
                DropRaw(cls);
                _suppressed?.Remove(cls);
                Recompute(element);
            }

            public void RawReleased(VisualElement element, string cls)
            {
                if (DropRaisedRaw(cls))
                {
                    Recompute(element);
                }
            }

            public void RawRested(VisualElement element, string cls, long priority)
            {
                if (DropRaisedRaw(cls))
                {
                    RawAdded(element, cls, priority);
                }
            }

            private static bool IsBase(long priority)
                => priority == StyleLayerPriority.Base || priority == StyleLayerPriority.ImportantOf(StyleLayerPriority.Base);

            // Drops cls's ranking-only entries above the base priority, reporting whether there were any.
            private bool DropRaisedRaw(string cls)
            {
                var dropped = false;
                for (var i = _entries.Count - 1; i >= 0; i--)
                {
                    if (_entries[i].Class == cls && _entries[i].RankOnly
                        && _entries[i].Priority != StyleLayerPriority.Base)
                    {
                        _entries.RemoveAt(i);
                        dropped = true;
                    }
                }
                return dropped;
            }

            // Drops cls's ranking-only entries and its base ones: a seed adopts a raw class at the base priority if the model is
            // built while the class is on, and the className lists an important one at the other.
            private void DropRaw(string cls)
            {
                for (var i = _entries.Count - 1; i >= 0; i--)
                {
                    var entry = _entries[i];
                    if (entry.Class == cls && (entry.RankOnly || IsBase(entry.Priority)))
                    {
                        _entries.RemoveAt(i);
                    }
                }
            }

            public void Recompute(VisualElement element)
            {
                _ruled.Clear();
                if (Ruled) ReadRules(element);
                Judge(element);
                ApplyClassVerdict(element);
                _host.ApplyFloors(element, _floors ?? s_noFloors);
                if (Ruled) MotionPoseSheets.Follow(element);
            }

            private void ReadRules(VisualElement element)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    var cls = _entries[i].Class;
                    if (!StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls)) continue;
                    _ruled.Add(cls);
                    _entries[i] = _entries[i].WithProperties(MotionPoseSheets.WrittenBy(element, cls));
                }
            }

            // For MotionPoseSheets: what the rules of each rank that match show now of what an inline layer may write.
            public void ShowRules(VisualElement element, Dictionary<long, StyleLonghandSet>? shown)
            {
                if (Same(_shown, shown)) return;
                _shown = shown;
                Judge(element);
                _host.ApplyFloors(element, _floors ?? s_noFloors);
            }

            private static bool Same(Dictionary<long, StyleLonghandSet>? a, Dictionary<long, StyleLonghandSet>? b)
            {
                if ((a?.Count ?? 0) != (b?.Count ?? 0)) return false;
                if (a == null || b == null) return true;
                foreach (var pair in a)
                {
                    if (!b.TryGetValue(pair.Key, out var other) || other != pair.Value) return false;
                }
                return true;
            }

            // The classes on the element, each at the highest rank that holds it.
            public Dictionary<string, long> TopRanks()
            {
                var ranks = new Dictionary<string, long>();
                foreach (var entry in _entries)
                {
                    if (!entry.Dead) ranks[entry.Class] = System.Math.Max(entry.Priority, ranks.GetValueOrDefault(entry.Class, long.MinValue));
                }
                return ranks;
            }

            // What the inline layers under priority write, preflight's aside (BorderPreflight).
            public StyleLonghandSet InlineBelow(long priority)
            {
                var below = StyleLonghandSet.Empty;
                foreach (var layer in Inline)
                {
                    if (layer.Priority < priority && layer.Priority != StyleLayerPriority.Preflight)
                    {
                        below = below.Union(StyleArbitraryLonghands.OverRules(layer.Property));
                    }
                }
                return below;
            }

            private void Judge(VisualElement element)
            {
                CollectInlineLayers(element);
                for (var i = 0; i < _entries.Count; i++)
                {
                    _entries[i] = _entries[i].WithDead(false);
                }
                for (var i = 0; i < _claimed.Length; i++)
                {
                    _claimed[i] = StyleLonghandSet.Empty;
                }
                _floors?.Clear();
                _remainderOf?.Clear();
                _deadCount = 0;
                _claimedParts = TransformPart.None;
                _claimedByRules = StyleLonghandSet.Empty;

                var cutoff = long.MaxValue;
                while (TryNextBand(cutoff, out var priority))
                {
                    JudgeBand(priority);
                    ClaimBand(priority);
                    cutoff = priority;
                }
            }

            private void CollectInlineLayers(VisualElement element)
            {
                _inline?.Clear();
                if (_host.HasLayers)
                {
                    _host.CollectLayers(_inline ??= new List<InlineLayer>());
                }
            }

            private bool TryNextBand(long cutoff, out long priority)
            {
                priority = long.MinValue;
                var found = false;
                foreach (var entry in _entries)
                {
                    if (entry.Priority < cutoff && (!found || entry.Priority > priority))
                    {
                        priority = entry.Priority;
                        found = true;
                    }
                }
                foreach (var layer in Inline)
                {
                    if (layer.Priority < cutoff && (!found || layer.Priority > priority))
                    {
                        priority = layer.Priority;
                        found = true;
                    }
                }
                if (_shown == null) return found;
                foreach (var key in _shown.Keys)
                {
                    if (key < cutoff && (!found || key > priority)) (priority, found) = (key, true);
                }
                return found;
            }

            // Ties WITHIN the band are deliberately left alone. A band is one rule's key, so only a token written
            // twice behind one variant, payloads carrying no rule place, or two base classes reach one; the
            // stylesheet decides them.
            private void JudgeBand(long priority)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    var entry = _entries[i];
                    if (_ruled.Contains(entry.Class)) continue;
                    if (entry.Priority == priority && !entry.Properties.IsEmpty
                        && IsSubset(entry.Properties, _claimed[entry.Gate]))
                    {
                        _entries[i] = entry.WithDead(true);
                        _deadCount++;
                    }
                    else if (entry.Priority == priority && _claimed[entry.Gate].Overlaps(entry.Properties))
                    {
                        var taken = StyleCornerRemainder.TryOf(entry.Class, entry.Properties, _claimed[entry.Gate],
                            out var corners);
                        if (taken)
                        {
                            (_remainderOf ??= new Dictionary<string, string[]>())[entry.Class] = corners;
                            _entries[i] = entry.WithDead(true);
                            _deadCount++;
                        }
                    }
                }
                var inline = Inline;
                for (var i = 0; i < inline.Count; i++)
                {
                    var layer = inline[i];
                    var properties = StyleArbitraryLonghands.OverRules(layer.Property);
                    var parts = TransformParts.Of(layer.Property);
                    if (layer.Priority != priority || properties.IsEmpty
                        || (parts.Supplies == TransformPart.None
                            ? !IsSubset(properties, _claimed[(int)StyleUtilityGate.None].Union(_claimedByRules))
                            : !parts.FallsUnder(_claimedParts)))
                    {
                        continue;
                    }
                    // A property's layers die from the bottom up (the claims a lower layer faces are a
                    // superset of the ones above it), so the highest dead priority is the whole floor.
                    _floors ??= new Dictionary<ArbitraryProperty, long>();
                    _floors[layer.Property] = _floors.TryGetValue(layer.Property, out var floor) && floor > priority
                        ? floor
                        : priority;
                }
            }

            // A dead layer's properties are by definition already claimed, so claiming the whole band rather
            // than only its survivors gives the same set for less work.
            private void ClaimBand(long priority)
            {
                var none = (int)StyleUtilityGate.None;
                if (_shown != null)
                {
                    var shown = _shown.GetValueOrDefault(priority, StyleLonghandSet.Empty);
                    _claimedByRules = _claimedByRules.Union(shown);
                    _claimedParts |= TransformParts.OfClass(shown);
                }
                foreach (var entry in _entries)
                {
                    if (entry.Priority == priority && !_ruled.Contains(entry.Class))
                    {
                        _claimed[entry.Gate] = _claimed[entry.Gate].Union(entry.Properties);
                        if (entry.Gate == none)
                        {
                            _claimedParts |= TransformParts.OfClass(entry.Properties);
                        }
                    }
                }
                foreach (var layer in Inline)
                {
                    if (layer.Priority == priority)
                    {
                        _claimed[none] = _claimed[none].Union(StyleArbitraryLonghands.Of(layer.Property));
                        _claimedParts |= TransformParts.Of(layer.Property).Writes;
                    }
                }
            }

            // A restored class is APPENDED to the live class list, not returned to where it was. Whether
            // that can move an answer is two questions LiveClassListOrderTests holds together: which
            // readers decide an answer from the order at all, and whether any class one of those decides
            // FROM carries a rule this path could suppress.
            //
            // Skipped outright unless something is suppressed or has just become so — the state most
            // elements carrying a model are never in, and the one that turns a class-list toggle into work
            // proportional to the whole class list.
            private void ApplyClassVerdict(VisualElement element)
            {
                if (_deadCount == 0 && (_suppressed == null || _suppressed.Count == 0)
                    && (_remainders == null || _remainders.Count == 0))
                {
                    return;
                }
                // One aliveness per distinct class, folded in a single pass. A class the model holds at two
                // priorities is alive if EITHER layer survived, so the two entries cannot be judged apart.
                var verdict = _verdict ??= new Dictionary<string, bool>();
                verdict.Clear();
                foreach (var entry in _entries)
                {
                    verdict[entry.Class] = !entry.Dead
                        || (verdict.TryGetValue(entry.Class, out var alive) && alive);
                }
                foreach (var pair in verdict)
                {
                    if (pair.Value)
                    {
                        if (_suppressed != null && _suppressed.Remove(pair.Key))
                        {
                            element.AddToClassList(pair.Key);
                        }
                    }
                    else if ((_suppressed ??= new HashSet<string>()).Add(pair.Key))
                    {
                        element.RemoveFromClassList(pair.Key);
                    }
                }
                SettleRemainders(element, verdict);
            }

            // Puts the per-corner classes of every side radius the verdict took a corner of on the element, and takes
            // off the ones no longer wanted.
            private void SettleRemainders(VisualElement element, Dictionary<string, bool> verdict)
            {
                var wanted = s_scratchWanted;
                wanted.Clear();
                if (_remainderOf != null)
                {
                    foreach (var pair in _remainderOf)
                    {
                        var known = verdict.TryGetValue(pair.Key, out var alive);
                        if (known)
                        {
                            if (!alive)
                            {
                                wanted.UnionWith(pair.Value);
                            }
                        }
                    }
                }
                if (_remainders != null)
                {
                    foreach (var cls in _remainders)
                    {
                        if (!wanted.Contains(cls))
                        {
                            s_scratchDropped.Add(cls);
                        }
                    }
                    foreach (var cls in s_scratchDropped)
                    {
                        _remainders.Remove(cls);
                        element.RemoveFromClassList(cls);
                    }
                    s_scratchDropped.Clear();
                }
                foreach (var cls in wanted)
                {
                    // A per-corner class the element already carries is its own, and stays when no longer wanted.
                    if (_remainders?.Contains(cls) != true && !element.ClassListContains(cls))
                    {
                        (_remainders ??= new HashSet<string>()).Add(cls);
                        element.AddToClassList(cls);
                    }
                }
            }

            private static readonly HashSet<string> s_scratchWanted = new();
            private static readonly List<string> s_scratchDropped = new();

            private static bool IsSubset(StyleLonghandSet a, StyleLonghandSet b) => b.Union(a) == b;

            private bool IsAlive(string cls)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Class == cls && !entry.Dead)
                    {
                        return true;
                    }
                }
                return false;
            }

            private bool Holds(string cls) => FirstIndexOf(cls) >= 0;

            // The highest key of a class on the element that writes longhand unconditionally, or the lowest key
            // when none does: what an inline writer of it has to outrank.
            public long ClaimOf(StyleLonghand longhand)
            {
                var index = ClaimIndex(longhand);
                return index < 0 ? long.MinValue : _entries[index].Priority;
            }

            // The class whose key ClaimOf answers, or null where no class claims longhand.
            public string? ClaimantOf(StyleLonghand longhand)
            {
                var index = ClaimIndex(longhand);
                return index < 0 ? null : _entries[index].Class;
            }

            // Between two classes of one priority, the one the stylesheet declares later, as the cascade settles it
            // whatever order they arrived in.
            private int ClaimIndex(StyleLonghand longhand)
            {
                var index = -1;
                var claim = long.MinValue;
                for (var i = 0; i < _entries.Count; i++)
                {
                    var entry = _entries[i];
                    if (entry.Dead || entry.Gate != (int)StyleUtilityGate.None || !entry.Properties.Contains(longhand)
                        || (_ruled.Contains(entry.Class) && !Shows(entry.Priority, longhand)))
                    {
                        continue;
                    }
                    if (entry.Priority > claim || (entry.Priority == claim
                        && StyleSpacingPrecedence.CascadePositionOf(entry.Class)
                            > StyleSpacingPrecedence.CascadePositionOf(_entries[index].Class)))
                    {
                        claim = entry.Priority;
                        index = i;
                    }
                }
                return index;
            }

            private bool Shows(long priority, StyleLonghand longhand)
                => _shown?.GetValueOrDefault(priority, StyleLonghandSet.Empty).Contains(longhand) == true;

            // The class `rank` accepts at the highest key the element holds it at, whether or not a layer above
            // took its longhands, and of those at that key the one `rank` places highest; null for none. A rank
            // below zero declines the class.
            public string? Strongest(System.Func<string, int> rank)
            {
                string? strongest = null;
                var key = long.MinValue;
                var place = -1;
                foreach (var entry in _entries)
                {
                    if (entry.Priority < key)
                    {
                        continue;
                    }
                    var entryPlace = rank(entry.Class);
                    if (entryPlace >= 0 && (entry.Priority > key || entryPlace > place))
                    {
                        strongest = entry.Class;
                        key = entry.Priority;
                        place = entryPlace;
                    }
                }
                return strongest;
            }

            // Whether a variant payload holds cls, alive and writing any of longhands. A play's ranking-only entry
            // is no payload, whatever rank it carries.
            public bool HoldsUnderVariant(string cls, StyleLonghandSet longhands)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Class == cls && !entry.Dead && !entry.RankOnly
                        && StyleLayerPriority.UnderVariant(entry.Priority) && entry.Properties.Overlaps(longhands))
                    {
                        return true;
                    }
                }
                return false;
            }

            // Whether a gesture channel's class (StyleLayerPriority.Gesture) is on, writing any of longhands.
            public bool HoldsGesture(StyleLonghandSet longhands)
            {
                foreach (var entry in _entries)
                {
                    if (!entry.Dead && !entry.RankOnly && StyleLayerPriority.IsGesture(entry.Priority)
                        && entry.Properties.Overlaps(longhands))
                    {
                        return true;
                    }
                }
                return false;
            }

            public bool HoldsUnderVariant(string cls)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Class == cls && !entry.Dead && !entry.RankOnly
                        && StyleLayerPriority.UnderVariant(entry.Priority))
                    {
                        return true;
                    }
                }
                return false;
            }

            public bool HasImportantClass(string cls)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Class == cls && !entry.Dead && (entry.Priority & StyleLayerPriority.Important) != 0)
                    {
                        return true;
                    }
                }
                return false;
            }

            public bool Suppresses(string cls) => _suppressed?.Contains(cls) == true;

            public bool SuppressesOwnClass(string cls) => _suppressed?.Contains(cls) == true && IsOwn(cls);

            public bool HeldOnlyByPayload(string cls) => Holds(cls) && !IsOwn(cls);

            // A payload's class is not the element's own, so only a base entry counts, important or not, and a
            // play's ranking-only one at whatever rank the play holds it: a class written onto the element is in
            // its class attribute however the cascade ranks it.
            private bool IsOwn(string cls)
            {
                foreach (var entry in _entries)
                {
                    if (entry.Class == cls && (entry.RankOnly || IsBase(entry.Priority)))
                    {
                        return true;
                    }
                }
                return false;
            }

            private int FirstIndexOf(string cls)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].Class == cls && !_entries[i].RankOnly)
                    {
                        return i;
                    }
                }
                return -1;
            }

            // A play's ranking-only entries count: each holds its class at the play's key.
            public long? HighestKey(string cls)
            {
                long? highest = null;
                foreach (var entry in _entries)
                {
                    // MUTANT_SURVIVES(equivalent, boundary): at an equal key the reassignment leaves the same value.
                    if (entry.Class == cls && (highest == null || entry.Priority > highest))
                    {
                        highest = entry.Priority;
                    }
                }
                return highest;
            }

            // A payload's or the className's slot, never a play's ranking-only entry at the same key.
            private int IndexOf(string cls, long priority)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    // MUTANT_SURVIVES(equivalent): only the base key holds both kinds, and Add and Remove both read
                    // here, so the mutant lets a resting play's entry stand for the declared one at both ends: Add
                    // records none of its own, and Remove takes the play's, which leaves the class as taking the
                    // declared one would.
                    if (_entries[i].Priority == priority && _entries[i].Class == cls && !_entries[i].RankOnly)
                    {
                        return i;
                    }
                }
                return -1;
            }

            // cls's ranking-only entry at priority, or at any priority when priority is null.
            private int IndexOfRaw(string cls, long? priority)
            {
                for (var i = 0; i < _entries.Count; i++)
                {
                    var entry = _entries[i];
                    if (entry.RankOnly && entry.Class == cls && (priority == null || entry.Priority == priority))
                    {
                        return i;
                    }
                }
                return -1;
            }
        }

        // One class at one priority. A (priority, class) pair is a single slot, matching the inline layer
        // map: two payloads of the same priority naming the same class share it.
        private readonly struct Entry
        {
            // MUTANT_SURVIVES(equivalent): every entry is added on a path that recomputes before anything reads
            // it, and Recompute writes each entry's Dead.
            public Entry(string cls, long priority, StyleLonghandSet properties, int gate, bool dead = false,
                bool rankOnly = false)
            {
                Class = cls;
                Priority = priority;
                Properties = properties;
                Gate = gate;
                Dead = dead;
                RankOnly = rankOnly;
            }

            public string Class { get; }

            public long Priority { get; }

            public StyleLonghandSet Properties { get; }

            // A rule gated on a pseudo-class carries one more simple selector than a bare utility, so it
            // never contends with an ungated one; the gate partitions the claims.
            public int Gate { get; }

            public bool Dead { get; }

            // Added by Model.RawAdded: see there.
            public bool RankOnly { get; }

            public Entry WithDead(bool dead) => new Entry(Class, Priority, Properties, Gate, dead, RankOnly);

            public Entry WithProperties(StyleLonghandSet properties) => new Entry(Class, Priority, properties, Gate, Dead, RankOnly);
        }

        // One registered arbitrary-value layer, as the projection sees it.
        internal readonly struct InlineLayer
        {
            public InlineLayer(ArbitraryProperty property, long priority)
            {
                Property = property;
                Priority = priority;
            }

            public ArbitraryProperty Property { get; }

            public long Priority { get; }
        }

        // Tailwind composes translate and scale from per-axis variables written beside one declaration, so a layer
        // of either falls to what takes the variables it supplies rather than to whatever writes the longhand the
        // axes share: hover:translate-x-2 leaves translate-8's y. scale-[…] is the exception, declaring scale itself
        // with no variable, so it falls to any scale declaration above it and overrides the axes below it.
        [System.Flags]
        private enum TransformPart
        {
            None = 0,
            TranslateX = 1,
            TranslateY = 2,
            ScaleX = 4,
            ScaleY = 8,
            ScaleDeclared = 16,
            ScaleBracket = 32,
        }

        private readonly struct TransformParts
        {
            private TransformParts(TransformPart supplies, TransformPart overriddenBy, TransformPart writes)
            {
                Supplies = supplies;
                OverriddenBy = overriddenBy;
                Writes = writes;
            }

            // None for a property outside both families, which is judged by its longhands.
            public TransformPart Supplies { get; }

            public TransformPart OverriddenBy { get; }

            public TransformPart Writes { get; }

            public bool FallsUnder(TransformPart claimed)
                => (Supplies & ~claimed) == TransformPart.None || (OverriddenBy & claimed) != TransformPart.None;

            public static TransformParts Of(ArbitraryProperty property)
                => s_parts.TryGetValue(property, out var parts) ? parts : default;

            private static readonly Dictionary<ArbitraryProperty, TransformParts> s_parts = new()
            {
                [ArbitraryProperty.TranslateX] = Axis(TransformPart.TranslateX),
                [ArbitraryProperty.TranslateY] = Axis(TransformPart.TranslateY),
                [ArbitraryProperty.Translate] = Axis(TransformPart.TranslateX | TransformPart.TranslateY),
                [ArbitraryProperty.ScaleX] = new(TransformPart.ScaleX, TransformPart.ScaleBracket,
                    TransformPart.ScaleX | TransformPart.ScaleDeclared),
                [ArbitraryProperty.ScaleY] = new(TransformPart.ScaleY, TransformPart.ScaleBracket,
                    TransformPart.ScaleY | TransformPart.ScaleDeclared),
                [ArbitraryProperty.ScaleBoth] = new(TransformPart.ScaleX | TransformPart.ScaleY, TransformPart.ScaleBracket,
                    TransformPart.ScaleX | TransformPart.ScaleY | TransformPart.ScaleDeclared),
                [ArbitraryProperty.Scale] = new(TransformPart.ScaleBracket, TransformPart.ScaleDeclared,
                    TransformPart.ScaleBracket | TransformPart.ScaleDeclared),
            };

            // A bundled class writing either longhand writes every variable of it, as a uniform scale-<n> does.
            public static TransformPart OfClass(StyleLonghandSet properties)
                => (properties.Contains(StyleLonghand.Translate)
                        ? TransformPart.TranslateX | TransformPart.TranslateY
                        : TransformPart.None)
                    | (properties.Contains(StyleLonghand.Scale)
                        ? TransformPart.ScaleX | TransformPart.ScaleY | TransformPart.ScaleDeclared
                        : TransformPart.None);

            private static TransformParts Axis(TransformPart parts) => new(parts, TransformPart.None, parts);
        }
    }
}
