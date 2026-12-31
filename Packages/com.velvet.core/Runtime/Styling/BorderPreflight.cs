#nullable enable
using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // Tailwind's preflight gives every element `border-color: currentcolor`, below every rule an author writes. An
    // element with a border width therefore holds a currentcolor layer per side in its layer map at
    // StyleLayerPriority.Preflight, which every other layer outranks and whose colour ColorReferenceWatch follows.
    // The width comes from a border-width utility in its classes, from a divide on its parent (SetDivided), or from a
    // rule of a non-default stylesheet that sets one, which an element with a class or a name of its own listens for
    // and any other element is asked about on attach.
    //
    // A layer's colour is shown through the element's inline rule (PreflightInlineRule), which outranks every
    // stylesheet rule and not an inline value, so a side is held back while a rule of a stylesheet that is not a
    // default one (control themes are, and CSS preflight overrides user-agent styles) matches the element and sets
    // that side's border colour, whatever the rule's selector. An inline colour of the element's own stands over the
    // layer whatever its value, as an inline style outranks preflight in CSS, and the layer then lets go of the side so
    // that what reads the layers sees a side the layer does not colour. The rules that match are asked of
    // the engine's own matcher (MatchedRulesExtractor) when the element's classes are applied and each time the
    // element is restyled with a different set of matched rules, which is what a class, a pseudo-state or a
    // stylesheet changing does. The restyle event reaches the element through the marker class ColorReferenceWatch
    // documents.
    internal static class BorderPreflight
    {
        [Flags]
        private enum Sides
        {
            None = 0,
            Top = 1,
            Right = 2,
            Bottom = 4,
            Left = 8,
            All = Top | Right | Bottom | Left,
        }

        [Flags]
        private enum Reasons
        {
            None = 0,
            Classes = 1,
            Divided = 2,
            Rule = 4,
            // Listening only: a rule might give the element a width later, which the matcher is asked about.
            Candidate = 8,
            // A width a child-scoped variant puts on this element (*:border, a field's input box).
            Scoped = 16,
            // A width the element's code wrote inline.
            Inline = 32,
            Layered = Classes | Divided | Rule | Scoped | Inline,
        }

        private sealed class State
        {
            public Reasons Reasons;
            public Sides Held;
            public Sides Claimed;
            public bool Resyncing;
            // Whether a colour has landed on the element yet; only the first lands without a transition.
            public bool Landed;
            // The child-variant manipulators that give this element a width.
            public System.Collections.Generic.HashSet<object>? ScopedBy;
            // The key the engine cached the element's matched rules under when they were last asked.
            public long? Matched;
            // The colour each side's inline value last had while a layer of Velvet's other than preflight's wrote it, to
            // tell a write that is not; NaN while preflight's layer is the one standing, which writes no inline value.
            public readonly Color[] Seen = { NoColour, NoColour, NoColour, NoColour };
            // The inline rule the layers' colours are shown through.
            public PreflightInlineRule? Rule;
            // The sides an inline colour of the element's own stands on, which the guard waits to see cleared.
            public Sides Yielded;
            // Checks every frame that the colours shown are still there and that a yielded side has not been cleared.
            public IVisualElementScheduledItem? Guard;
            // Whether the element has left the panel with its layers and rule let go.
            public bool Detached;
        }

        // Whether Place is clearing a slot of its own, which it shows the colour on next.
        private static bool s_placing;

        private static readonly Color NoColour = new(float.NaN, float.NaN, float.NaN, float.NaN);

        private static readonly ConditionalWeakTable<VisualElement, State> s_states = new();

        private static readonly ConstructorInfo? s_construct = EngineMember.MatchedRulesExtractorConstruct.ResolveConstructor();
        private static readonly PropertyInfo? s_values = EngineMember.StylePropertyValues.ResolveProperty();
        private static readonly PropertyInfo? s_valueKind = EngineMember.StyleValueHandleKind.ResolveProperty();
        private static readonly MethodInfo? s_readFloat = EngineMember.StyleSheetReadFloat.ResolveMethod();
        private static readonly MethodInfo? s_readDimension = EngineMember.StyleSheetReadDimension.ResolveMethod();
        private static readonly FieldInfo? s_dimensionValue = EngineMember.DimensionValue.ResolveField();
        private static readonly MethodInfo? s_readKeyword = EngineMember.StyleSheetReadKeyword.ResolveMethod();
        private static readonly PropertyInfo? s_typeName = EngineMember.ElementTypeName.ResolveProperty();
        private static readonly MethodInfo? s_find = EngineMember.MatchedRulesExtractorFind.ResolveMethod();
        private static readonly MethodInfo? s_clear = EngineMember.MatchedRulesExtractorClear.ResolveMethod();
        private static readonly FieldInfo? s_records = EngineMember.MatchedRulesExtractorRecords.ResolveField();
        private static readonly FieldInfo? s_recordSheet = EngineMember.SelectorMatchRecordSheet.ResolveField();
        private static readonly FieldInfo? s_recordSelector = EngineMember.SelectorMatchRecordSelector.ResolveField();
        private static readonly PropertyInfo? s_rule = EngineMember.StyleComplexSelectorRule.ResolveProperty();
        private static readonly PropertyInfo? s_isDefault = EngineMember.StyleSheetIsDefault.ResolveProperty();
        private static readonly PropertyInfo? s_properties = EngineMember.StyleRuleProperties.ResolveProperty();
        private static readonly PropertyInfo? s_propertyName = EngineMember.StylePropertyName.ResolveProperty();

        // Without the matcher a rule that sets a border colour cannot be told from none, and a layer would then
        // outrank it; so nothing is written.
        private static object? s_extractor = CreateExtractor();

        private static object? CreateExtractor()
        {
            if (s_construct == null || s_find == null || s_clear == null || s_records == null || s_recordSheet == null || s_recordSelector == null
                || s_rule == null || s_isDefault == null || s_properties == null || s_propertyName == null)
            {
                return null;
            }
            try
            {
                return s_construct.Invoke(new object[] { new Func<StyleSheet, string>(_ => string.Empty) });
            }
            catch (Exception exception) when (exception is TargetInvocationException or MemberAccessException)
            {
                return null;
            }
        }

        // Nothing is written here: the text colour a layer reads is the element's own only once it has had its first
        // style pass, and the restyle event that follows the attach is what asks.
        private static readonly EventCallback<AttachToPanelEvent, VisualElement> s_onAttached = (_, element) =>
        {
            if (!s_states.TryGetValue(element, out var state))
            {
                return;
            }
            if ((state.Reasons & Reasons.Classes) != 0)
            {
                SnappedBorderSheets.FollowRootOf(element);
            }
            // An element that left the panel and came back (a keyed move) shows its colours again at once.
            if (state.Detached)
            {
                state.Detached = false;
                Resync(element, ask: true);
            }
            // A panel without the bundled stylesheet sends no restyle event (the marker class has no rule there), so the
            // element is asked once after its first style pass.
            element.schedule.Execute(() => Resync(element, ask: true)).ExecuteLater(FirstPassMs);
        };

        // The layers and the inline rule are let go with the panel, so a sheet of an element nothing tears down is not kept.
        private static readonly EventCallback<DetachFromPanelEvent, VisualElement> s_onDetached = (_, element) =>
        {
            if (s_states.TryGetValue(element, out var state))
            {
                state.Detached = true;
                DropLayers(element, state);
                state.Rule?.Release(element);
                state.Rule = null;
            }
        };

        private const long FirstPassMs = 32;

        // An element is asked when it attaches, and again on a reparent, whether a rule setting a border width names it.
        private static readonly EventCallback<AttachToPanelEvent, VisualElement> s_onCandidateAttached = (_, element) =>
        {
            WatchSheets(element);
            LookForRule(element);
        };

        private static readonly EventCallback<CustomStyleResolvedEvent, VisualElement> s_onResolved = (_, element) =>
        {
            // A restyle that moves no rule (a colour inherited from above, say) asks nothing of the matcher.
            var hash = StyleCascade.RulesHash(element);
            Resync(element, ask: !(s_states.TryGetValue(element, out var state) && hash is { } known && known == state.Matched));
        };

        private static readonly ArbitraryProperty[] s_sideProperties =
        {
            ArbitraryProperty.BorderTopColor,
            ArbitraryProperty.BorderRightColor,
            ArbitraryProperty.BorderBottomColor,
            ArbitraryProperty.BorderLeftColor,
        };

        // classNames is the class list the element's passes resolved; classesChanged is whether it differs from the
        // list before the pass.
        internal static void OnClassesResolved(VisualElement element, string[] classNames, bool classesChanged)
        {
            if (s_extractor == null)
            {
                return;
            }
            if (HasOwnBorderWidth(element, classNames))
            {
                if (!Add(element, Reasons.Classes) && classesChanged)
                {
                    Resync(element, ask: true);
                }
                return;
            }
            Remove(element, Reasons.Classes);
            if (!classesChanged)
            {
                return;
            }
            element.RegisterCallback(s_onCandidateAttached, element);
            if (element.panel != null)
            {
                LookForRule(element);
            }
        }

        // The children a child-scoped variant gives a border width, counted by the manipulators that give it.
        internal static void SetScoped(VisualElement child, object owner, bool widthGiven)
        {
            if (s_extractor == null)
            {
                return;
            }
            if (widthGiven)
            {
                Add(child, Reasons.Scoped);
                s_states.TryGetValue(child, out var state);
                (state!.ScopedBy ??= new System.Collections.Generic.HashSet<object>()).Add(owner);
                return;
            }
            if (!s_states.TryGetValue(child, out var held) || held.ScopedBy == null)
            {
                return;
            }
            held.ScopedBy.Remove(owner);
            if (held.ScopedBy.Count == 0)
            {
                Remove(child, Reasons.Scoped);
            }
        }

        // Whether an inline colour stands on a side the layer holds, which the layer then lets go of. Asked before the
        // colour watch writes the side again, which it leaves alone when it is.
        internal static bool YieldsToInline(VisualElement element, ArbitraryProperty property)
        {
            for (var i = 0; i < s_sideProperties.Length; i++)
            {
                if (s_sideProperties[i] != property || !s_states.TryGetValue(element, out var state)
                    || (state.Held & (Sides)(1 << i)) == 0)
                {
                    continue;
                }
                var inline = InlineColor(element, i);
                if (inline.keyword != StyleKeyword.Undefined || SilhouetteFace.IsSentinel(inline.value) || inline.value == state.Seen[i])
                {
                    return false;
                }
                LetGo(element, state, i);
                state.Yielded |= (Sides)(1 << i);
                WatchOver(element, state);
                return true;
            }
            return false;
        }

        // Records the inline colours of the sides property writes that a layer other than preflight's wrote, after the
        // resolver wrote them; where preflight's layer is the one standing, no inline value is Velvet's.
        internal static void NoteWritten(VisualElement element, ArbitraryProperty property)
        {
            if (!s_states.TryGetValue(element, out var state))
            {
                return;
            }
            for (var i = 0; i < s_sideProperties.Length; i++)
            {
                if (!WritesSide(property, i))
                {
                    continue;
                }
                var inline = InlineColor(element, i);
                state.Seen[i] = RestsOnPreflight(element, i) ? NoColour
                    : inline.keyword == StyleKeyword.Undefined ? inline.value : state.Seen[i];
            }
        }

        // Whether property is, or contains, the colour of side index (top, right, bottom, left).
        private static bool WritesSide(ArbitraryProperty property, int index)
            => property == ArbitraryProperty.BorderColor || property == s_sideProperties[index]
                || (property == ArbitraryProperty.BorderXColor && index is 1 or 3)
                || (property == ArbitraryProperty.BorderYColor && index is 0 or 2)
                || (property == ArbitraryProperty.BorderInlineStartColor && index == 3)
                || (property == ArbitraryProperty.BorderInlineEndColor && index == 1)
                || (property == ArbitraryProperty.BorderBlockStartColor && index == 0)
                || (property == ArbitraryProperty.BorderBlockEndColor && index == 2);

        // Whether the layer standing on side, which no other layer outranks, is preflight's.
        private static bool RestsOnPreflight(VisualElement owner, int side)
        {
            var shared = side is 1 or 3 ? ArbitraryProperty.BorderXColor : ArbitraryProperty.BorderYColor;
            return StyleArbitraryValueResolver.TryRestingLayer(owner, s_sideProperties[side], s_noSwap, out _, out var key)
                && key == StyleLayerPriority.Preflight
                && !StyleArbitraryValueResolver.HasLayer(owner, ArbitraryProperty.BorderColor)
                && !StyleArbitraryValueResolver.HasLayer(owner, shared);
        }

        private static readonly System.Collections.Generic.HashSet<ArbitraryProperty> s_noSwap = new();

        // The child of a divide, which draws the divider as its border on one edge and so has a width to draw a colour on.
        internal static void SetDivided(VisualElement child, bool divided)
        {
            if (s_extractor == null)
            {
                return;
            }
            if (divided)
            {
                Add(child, Reasons.Divided);
            }
            else
            {
                Remove(child, Reasons.Divided);
            }
        }

        // Withdraws what the element holds and stops listening.
        internal static void Release(VisualElement element)
        {
            if (!s_states.TryGetValue(element, out var state))
            {
                return;
            }
            var held = state.Held;
            state.Held = Sides.None;
            for (var i = 0; i < s_sideProperties.Length; i++)
            {
                if ((held & (Sides)(1 << i)) != 0)
                {
                    StyleArbitraryValueResolver.Withdraw(element, s_sideProperties[i], StyleLayerPriority.Preflight);
                }
            }
            Forget(element);
        }

        // Stops listening and lets go of the inline rule, for a teardown that drops the layer map itself.
        internal static void Forget(VisualElement element)
        {
            if (s_states.TryGetValue(element, out var state))
            {
                s_states.Remove(element);
                element.UnregisterCallback(s_onAttached);
                element.UnregisterCallback(s_onDetached);
                element.UnregisterCallback(s_onResolved);
                ColorReferenceWatch.Unmark(element);
                state.Guard?.Pause();
                state.Guard = null;
                for (var i = 0; i < s_sideProperties.Length; i++)
                {
                    SilhouetteFaceStash.NoteLetGo(element, i);
                }
                state.Rule?.Release(element);
                state.Rule = null;
            }
        }

        // The colour the layers show on side (0 to 3, top to left), where no inline value stands over it.
        internal static bool TryShown(VisualElement element, int side, out Color colour)
        {
            colour = default;
            return s_states.TryGetValue(element, out var state) && state.Rule != null && state.Rule.TryColour(side, out colour)
                && InlineColor(element, side).keyword == StyleKeyword.Null;
        }

        // Whether the computed style of element has lost a colour its layers show.
        internal static bool Lost(VisualElement element)
            => s_states.TryGetValue(element, out var state) && state.Rule != null && state.Rule.Lost(element);

        // Shows again a colour the computed style of element has lost, for a write of Velvet's that cleared the slot.
        internal static void Reassert(VisualElement element)
        {
            if (!s_placing && s_states.TryGetValue(element, out var state))
            {
                state.Rule?.Reassert(element);
            }
        }

        // Shows the colour of the layer on side of element, which the resolver has just decided the side comes to.
        internal static void Place(VisualElement element, in ArbitraryStyle layer)
        {
            var side = Array.IndexOf(s_sideProperties, layer.Property);
            if (side < 0 || !s_states.TryGetValue(element, out var state) || state.Rule == null)
            {
                return;
            }
            // A colour a layer of Velvet's wrote there and has since given the side up from is not the element's own. It goes
            // straight to the text colour: cleared on its own it would run a transition to what the rules give, and the
            // colour shown would run another from there.
            var inline = InlineColor(element, side);
            var colour = StyleArbitraryValueResolver.ColorOf(element, layer);
            if (inline.keyword == StyleKeyword.Undefined && !SilhouetteFace.IsSentinel(inline.value) && inline.value == state.Seen[side])
            {
                var hold = new StyleRelativeLengths.TransitionHold(element);
                s_placing = true;
                try
                {
                    StyleArbitraryValueResolver.ClearInline(element, layer.Property);
                    // MUTANT_SURVIVES(equivalent): the resolve placing the side records it or writes it again after this.
                    // NoteWritten records it where the side's own property was resolved; elsewhere a connected layer of
                    // Velvet's, keyed above preflight's, writes the inline value again. Left set, Seen keeps that value,
                    // which decides whether preflight's layer stays under the inline value shown, not the colour shown.
                    state.Seen[side] = NoColour;
                    state.Rule.Show(element, side, colour);
                }
                finally
                {
                    s_placing = false;
                    hold.Release();
                }
                SilhouetteFaceStash.NotePreflight(element, side, colour);
                return;
            }
            state.Seen[side] = NoColour;
            state.Rule.Show(element, side, colour);
            SilhouetteFaceStash.NotePreflight(element, side, colour);
        }

        // Whether the element was asked for its rules in doing so.
        private static bool Add(VisualElement element, Reasons reason)
        {
            if (!s_states.TryGetValue(element, out var state))
            {
                state = new State();
                s_states.Add(element, state);
                ColorReferenceWatch.Mark(element);
                element.RegisterCallback(s_onAttached, element);
                element.RegisterCallback(s_onDetached, element);
                element.RegisterCallback(s_onResolved, element);
                state.Reasons = reason;
                Resync(element, ask: true);
                return true;
            }
            if ((state.Reasons & reason) == 0)
            {
                state.Reasons |= reason;
                Resync(element, ask: true);
                return true;
            }
            return false;
        }

        private static void Remove(VisualElement element, Reasons reason)
        {
            if (!s_states.TryGetValue(element, out var state) || (state.Reasons & reason) == 0)
            {
                return;
            }
            state.Reasons &= ~reason;
            if (state.Reasons == Reasons.None)
            {
                Release(element);
            }
            else if ((state.Reasons & Reasons.Layered) == 0)
            {
                DropLayers(element, state);
            }
        }

        // How often a panel's watch compares the stylesheets of the ancestors it was asked to watch (WatchSheets).
        private const long SheetTickMs = 16;

        // An ancestor of an attached element, and the stylesheets it had when last looked at.
        private sealed class Ancestor
        {
            public readonly WeakReference<VisualElement> Element;
            public int Fingerprint;

            public Ancestor(VisualElement element, int fingerprint)
                => (Element, Fingerprint) = (new WeakReference<VisualElement>(element), fingerprint);
        }

        private sealed class SheetWatch
        {
            public readonly System.Collections.Generic.List<Ancestor> Ancestors = new();
            public readonly ConditionalWeakTable<VisualElement, Ancestor> Known = new();
            public PanelTicker.Poll Poll = null!;
        }

        private static readonly ConditionalWeakTable<IPanel, SheetWatch> s_sheetWatches = new();
        private static readonly System.Collections.Generic.List<WeakReference<IPanel>> s_watchedPanels = new();

        // One poll per panel (PanelTicker) compares the stylesheets of the ancestors of the elements that attached on it,
        // and asks the elements under an ancestor again once its stylesheets change. It runs from the first element
        // that attaches until a disposal leaves nothing on the panel for Velvet to render into (StopWatchingSheetsExceptOn). It also has
        // RadiusWatchSheets attach the watch sheets of an ancestor again once its stylesheets change, for
        // CornerRadiusFit.
        internal static void WatchSheets(VisualElement element, bool self = false)
        {
            var panel = element.panel;
            if (panel == null)
            {
                return;
            }
            if (!s_sheetWatches.TryGetValue(panel, out var watch))
            {
                watch = new SheetWatch();
                s_sheetWatches.Add(panel, watch);
                s_watchedPanels.Add(new WeakReference<IPanel>(panel));
                StartPoll(panel, watch);
            }
            for (var ancestor = self ? element : element.hierarchy.parent; ancestor != null && !watch.Known.TryGetValue(ancestor, out _);
                 ancestor = ancestor.hierarchy.parent)
            {
                var entry = new Ancestor(ancestor, SheetsOf(ancestor));
                watch.Known.Add(ancestor, entry);
                watch.Ancestors.Add(entry);
            }
        }

        // Kept out of WatchSheets for the reason StyleRelativeLengths.StartPoll is kept out of SyncPoll.
        private static void StartPoll(IPanel panel, SheetWatch watch)
            => watch.Poll = PanelTicker.Start(panel, () => TickSheets(panel, watch), SheetTickMs, onChange: true);

        // Forgets the ancestors watched on every panel but these. An element that attaches to one later has them watched
        // again.
        internal static void StopWatchingSheetsExceptOn(System.Collections.Generic.HashSet<IPanel?> panels)
        {
            for (var i = s_watchedPanels.Count - 1; i >= 0; i--)
            {
                if (s_watchedPanels[i].TryGetTarget(out var panel))
                {
                    if (panels.Contains(panel))
                    {
                        continue;
                    }
                    StopWatchingSheets(panel);
                }
                // MUTANT_SURVIVES(equivalent, line removed): an entry kept has the next disposal ask about its panel once
                // more, and the answer is the same for each entry a panel has.
                s_watchedPanels.RemoveAt(i);
            }
        }

        private static void StopWatchingSheets(IPanel panel)
        {
            if (s_sheetWatches.TryGetValue(panel, out var watch))
            {
                watch.Poll.Stop();
                foreach (var entry in watch.Ancestors)
                {
                    if (entry.Element.TryGetTarget(out var ancestor))
                    {
                        CornerRadiusFit.ForgetSheetsRead(ancestor);
                    }
                }
                s_sheetWatches.Remove(panel);
            }
        }

        // The stylesheets an element holds, not counting the one Velvet swaps for the panel's scale.
        private static int SheetsOf(VisualElement element)
        {
            var hash = 0;
            for (var i = 0; i < element.styleSheets.count; i++)
            {
                var sheet = element.styleSheets[i];
                if (MarkerSheets.IsMarker(sheet))
                {
                    continue;
                }

                if (!SnappedBorderSheets.IsSnapped(sheet) && !RadiusWatchSheets.IsWatch(sheet))
                {
                    // The content hash too, which an edit of the sheet in place moves.
                    hash = unchecked((hash * 31) + sheet.GetHashCode() + sheet.contentHash);
                }
            }
            return hash;
        }

        private static void TickSheets(IPanel panel, SheetWatch watch)
        {
            System.Collections.Generic.List<VisualElement>? changed = null;
            for (var i = watch.Ancestors.Count - 1; i >= 0; i--)
            {
                var entry = watch.Ancestors[i];
                if (!entry.Element.TryGetTarget(out var element) || element.panel != panel)
                {
                    watch.Ancestors.RemoveAt(i);
                    if (element != null)
                    {
                        watch.Known.Remove(element);
                        CornerRadiusFit.ForgetSheetsRead(element);
                    }
                    continue;
                }
                var fingerprint = SheetsOf(element);
                if (fingerprint != entry.Fingerprint)
                {
                    entry.Fingerprint = fingerprint;
                    (changed ??= new()).Add(element);
                }
            }
            if (changed != null)
            {
                foreach (var element in changed)
                {
                    // One ancestor failing leaves the others to be read.
                    try
                    {
                        RadiusWatchSheets.EnsureOn(element);
                    }
                    catch (System.Exception exception)
                    {
                        UnityEngine.Debug.LogException(exception);
                    }
                    AskAgain(element);
                }
            }
        }

        private static void AskAgain(VisualElement element)
        {
            LookForRule(element);
            for (var i = 0; i < element.hierarchy.childCount; i++)
            {
                AskAgain(element.hierarchy[i]);
            }
        }

        private static void LookForRule(VisualElement element)
        {
            if (element.panel == null)
            {
                return;
            }
            if (DeclaresWidth(element))
            {
                Add(element, Reasons.Candidate);
            }
            else
            {
                Remove(element, Reasons.Candidate);
            }
        }

        private static bool DeclaresWidth(VisualElement element)
        {
            for (var root = element; root != null; root = root.hierarchy.parent)
            {
                for (var i = 0; i < root.styleSheets.count; i++)
                {
                    var names = WidthNames.Of(root.styleSheets[i]);
                    if (names.Wildcard || names.Ids.Contains(element.name) || (names.Types.Count > 0 && s_typeName != null && names.Types.Contains((string)s_typeName.GetValue(element))))
                    {
                        return true;
                    }
                    foreach (var cls in names.Classes)
                    {
                        if (element.ClassListContains(cls))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        // The classes and ids the selectors of a stylesheet's border-width rules name, not counting the bundled
        // utilities' own, which a class token already decides.
        private sealed class WidthNames
        {
            public readonly System.Collections.Generic.HashSet<string> Classes = new();
            public readonly System.Collections.Generic.HashSet<string> Ids = new();
            public readonly System.Collections.Generic.HashSet<string> Types = new();
            public bool Wildcard;
            private int _hash;
            private int _ownHash;
            private int _checkedAt;
            private const int ReHashMs = 250;

            private static readonly ConditionalWeakTable<StyleSheet, WidthNames> s_names = new();
            private static readonly WidthNames s_none = new();

            private static int HashOf(StyleSheet sheet)
            {
                var hash = sheet.contentHash;
                foreach (var imported in VelvetStyleUtilities.ImportsOf(sheet))
                {
                    hash = unchecked((hash * 31) + HashOf(imported));
                }
                return hash;
            }

            // Read again once the sheet or a sheet it imports has a different content hash, as a reimport gives it.
            public static WidthNames Of(StyleSheet sheet)
            {
                if (VelvetStyleUtilities.IsUtilities(sheet))
                {
                    return s_none;
                }
                var now = Environment.TickCount;
                var cached = s_names.TryGetValue(sheet, out var known);
                // The imports are hashed again only after a while: the sheet's own hash is what a reimport changes first.
                if (cached && known!._ownHash == sheet.contentHash && unchecked(now - known._checkedAt) < ReHashMs)
                {
                    return known;
                }
                var hash = HashOf(sheet);
                if (cached && known!._hash == hash)
                {
                    (known._ownHash, known._checkedAt) = (sheet.contentHash, now);
                    return known;
                }
                var names = new WidthNames { _hash = hash, _ownHash = sheet.contentHash, _checkedAt = now };
                names.Add(sheet);
                s_names.Remove(sheet);
                s_names.Add(sheet, names);
                return names;
            }

            private static readonly PropertyInfo? s_rules = EngineMember.StyleSheetRules.ResolveProperty();
            private static readonly PropertyInfo? s_ruleSelectors = EngineMember.StyleRuleComplexSelectors.ResolveProperty();
            private static readonly PropertyInfo? s_simple = EngineMember.StyleComplexSelectorSelectors.ResolveProperty();
            private static readonly PropertyInfo? s_parts = EngineMember.StyleSelectorParts.ResolveProperty();
            private static readonly PropertyInfo? s_partValue = EngineMember.StyleSelectorPartValue.ResolveProperty();
            private static readonly PropertyInfo? s_partType = EngineMember.StyleSelectorPartType.ResolveProperty();

            private void Add(StyleSheet sheet)
            {
                if (VelvetStyleUtilities.IsUtilities(sheet) || SnappedBorderSheets.IsSnapped(sheet) || RadiusWatchSheets.IsWatch(sheet)
                    || (s_isDefault != null && (bool)s_isDefault.GetValue(sheet)) || s_rules == null
                    || s_ruleSelectors == null || s_simple == null || s_parts == null || s_partValue == null
                    || s_partType == null)
                {
                    return;
                }
                foreach (var imported in VelvetStyleUtilities.ImportsOf(sheet))
                {
                    Add(imported);
                }
                foreach (var rule in (Array)s_rules.GetValue(sheet))
                {
                    if (SetsWidth(sheet, rule))
                    {
                        AddNames(rule);
                    }
                }
            }

            private static bool SetsWidth(StyleSheet sheet, object rule)
            {
                foreach (var property in (Array)s_properties!.GetValue(rule))
                {
                    if (IsWidth((string)s_propertyName!.GetValue(property)) && !IsZero(sheet, property))
                    {
                        return true;
                    }
                }
                return false;
            }

            private void AddNames(object rule)
            {
                foreach (var complex in (Array)s_ruleSelectors!.GetValue(rule))
                {
                    foreach (var simple in (Array)s_simple!.GetValue(complex))
                    {
                        AddParts((Array)s_parts!.GetValue(simple));
                    }
                }
            }

            private void AddParts(Array parts)
            {
                foreach (var part in parts)
                {
                    var kind = Convert.ToInt32(s_partType!.GetValue(part));
                    var value = (string)s_partValue!.GetValue(part);
                    // StyleSelectorType.Wildcard, Type, Class and ID.
                    if (kind == 1)
                    {
                        Wildcard = true;
                    }
                    else if (kind == 2)
                    {
                        Types.Add(value);
                    }
                    else if (kind == 3)
                    {
                        Classes.Add(value);
                    }
                    else if (kind == 6)
                    {
                        Ids.Add(value);
                    }
                }
            }
        }

        private static void Resync(VisualElement element, bool ask)
        {
            if (element.panel == null || !s_states.TryGetValue(element, out var state) || state.Resyncing)
            {
                return;
            }
            state.Resyncing = true;
            try
            {
                if (ask)
                {
                    state.Matched = StyleCascade.RulesHash(element);
                    var matched = Matches(element);
                    state.Claimed = matched.Claimed;
                    if ((state.Reasons & Reasons.Classes) != 0)
                    {
                        SnappedBorderSheets.FollowRootOf(element);
                    }
                    state.Reasons = matched.SetsWidth ? state.Reasons | Reasons.Rule : state.Reasons & ~Reasons.Rule;
                }
                state.Reasons = HasInlineWidth(element) ? state.Reasons | Reasons.Inline : state.Reasons & ~Reasons.Inline;
                if ((state.Reasons & Reasons.Layered) == 0)
                {
                    DropLayers(element, state);
                    state.Yielded = Sides.None;
                    WatchOver(element, state);
                    if (state.Reasons == Reasons.None)
                    {
                        Forget(element);
                    }
                    return;
                }
                for (var i = 0; i < s_sideProperties.Length; i++)
                {
                    SyncSide(element, state, i);
                }
                // Set after every side, so that the sides one pass shows first all land without a transition.
                state.Landed |= state.Held != Sides.None;
                state.Rule?.Reassert(element);
                WatchOver(element, state);
            }
            finally
            {
                state.Resyncing = false;
            }
        }

        // Watches the sides an inline colour of the element's own stands on for its being cleared, which raises no event
        // and shows the layer again. Runs only while such a side exists; the colours shown are kept by the colour watch
        // (Lost) and by the writes of Velvet's that clear them (Reassert).
        private static void WatchOver(VisualElement element, State state)
        {
            if (state.Yielded == Sides.None)
            {
                state.Guard?.Pause();
                return;
            }
            var guard = state.Guard ??= element.schedule.Execute(() => Guard(element)).Every(StyleAnimateDriver.TickMs);
            if (!guard.isActive)
            {
                guard.Resume();
            }
        }

        private static void Guard(VisualElement element)
        {
            if (!s_states.TryGetValue(element, out var state) || state.Resyncing)
            {
                return;
            }
            var cleared = false;
            for (var i = 0; i < s_sideProperties.Length; i++)
            {
                var side = (Sides)(1 << i);
                if ((state.Yielded & side) != 0 && InlineColor(element, i).keyword == StyleKeyword.Null)
                {
                    state.Yielded &= ~side;
                    cleared = true;
                }
            }
            if (cleared)
            {
                Resync(element, ask: false);
            }
        }

        private static bool HasInlineWidth(VisualElement element)
        {
            var style = element.style;
            return IsSet(style.borderTopWidth) || IsSet(style.borderRightWidth) || IsSet(style.borderBottomWidth)
                || IsSet(style.borderLeftWidth);

            static bool IsSet(StyleFloat width) => width.keyword == StyleKeyword.Undefined && width.value > 0f;
        }

        private static void DropLayers(VisualElement element, State state)
        {
            for (var i = 0; i < s_sideProperties.Length; i++)
            {
                if ((state.Held & (Sides)(1 << i)) != 0)
                {
                    LetGo(element, state, i);
                }
            }
            state.Landed = false;
        }

        // Takes the layer off side i, and the colour out of the inline rule. The layer is the lowest one, so no other
        // layer's winner changes with it.
        private static void LetGo(VisualElement element, State state, int i)
        {
            StyleArbitraryValueResolver.Withdraw(element, s_sideProperties[i], StyleLayerPriority.Preflight);
            state.Held &= ~(Sides)(1 << i);
            state.Rule?.Hide(element, i);
            SilhouetteFaceStash.NoteLetGo(element, i);
        }

        private static void SyncSide(VisualElement element, State state, int index)
        {
            var side = (Sides)(1 << index);
            var inline = InlineColor(element, index);
            // A silhouette face's or a dashed divider's sentinel holds no colour of its own.
            var foreign = inline.keyword == StyleKeyword.Undefined && !SilhouetteFace.IsSentinel(inline.value);
            if ((state.Held & side) != 0)
            {
                // Every write of a layer of Velvet's is recorded (NoteWritten), so a different value is another writer's.
                if ((foreign && inline.value != state.Seen[index]) || (state.Claimed & side) != 0)
                {
                    LetGo(element, state, index);
                    if ((state.Claimed & side) == 0)
                    {
                        state.Yielded |= side;
                    }
                }
                return;
            }
            if ((state.Claimed & side) != 0)
            {
                state.Yielded &= ~side;
                return;
            }
            if (foreign)
            {
                state.Yielded |= side;
                return;
            }
            var rule = state.Rule ??= PreflightInlineRule.Attach(element);
            if (rule == null || rule.Blocked(index))
            {
                return;
            }
            state.Yielded &= ~side;
            // CSS runs no transition from a colour the element never showed; one it has shown transitions back to it.
            var hold = state.Landed ? default(StyleRelativeLengths.TransitionHold?) : new StyleRelativeLengths.TransitionHold(element);
            try
            {
                StyleArbitraryValueResolver.Apply(element,
                    new ArbitraryStyle(s_sideProperties[index], Color.white, ColorReference.Current), StyleLayerPriority.Preflight);
            }
            finally
            {
                hold?.Release();
            }
            state.Held |= side;
            // A face that took the slot's colour before the layer was shown, or whose sentinel a colour of another layer
            // written over while the layer was applied, takes the colour the slot holds now.
            SilhouetteFaceStash.Retake(element);
        }

        private static StyleColor InlineColor(VisualElement element, int index) => index switch
        {
            0 => element.style.borderTopColor,
            1 => element.style.borderRightColor,
            2 => element.style.borderBottomColor,
            _ => element.style.borderLeftColor,
        };

        private readonly struct Match
        {
            public readonly Sides Claimed;
            public readonly bool SetsWidth;

            public Match(Sides claimed, bool setsWidth) => (Claimed, SetsWidth) = (claimed, setsWidth);
        }

        // The sides a rule of a non-default stylesheet matching element sets the border colour of, and whether one sets
        // a border width.
        private static Match Matches(VisualElement element)
        {
            var claimed = Sides.None;
            var width = false;
            foreach (var (sheet, property, name) in AuthorProperties(element))
            {
                claimed |= SidesOf(name);
                width |= IsWidth(name) && !IsZero(sheet, property);
            }
            return new Match(claimed, width);
        }

        // Whether a rule of a non-default stylesheet matching element sets a property named in names; null where the
        // matcher cannot be built. DefaultFamilyRoots asks it of the font properties.
        internal static bool? AuthorRuleSets(VisualElement element, string[] names)
        {
            if (s_extractor == null) return null;

            foreach (var (_, _, name) in AuthorProperties(element))
            {
                if (Array.IndexOf(names, name) >= 0) return true;
            }
            return false;
        }

        // A sheet is read once, since reading the engine's flag boxes it on every call; a sheet read before the engine marked it a
        // default one is read as an author's, which only lets a caller ask the matcher what it would have skipped.
        private static readonly ConditionalWeakTable<StyleSheet, object> s_defaultSheets = new();

        private static bool IsDefaultSheet(StyleSheet sheet)
        {
            if (!s_defaultSheets.TryGetValue(sheet, out var known))
            {
                known = (bool)s_isDefault!.GetValue(sheet);
                s_defaultSheets.Add(sheet, known);
            }

            return (bool)known;
        }

        // Whether a stylesheet other than a default one is attached to element or to an element above it, which is where the
        // matcher reads the rules it can find from; null where the matcher cannot be built. Lets a caller skip AuthorRuleSets,
        // which allocates, where no rule of an author could match.
        internal static bool? HasAuthorSheet(VisualElement element)
        {
            if (s_extractor == null) return null;

            for (var link = element; link != null; link = link.hierarchy.parent)
            {
                for (var i = 0; i < link.styleSheets.count; i++)
                {
                    if (!IsDefaultSheet(link.styleSheets[i])) return true;
                }
            }
            return false;
        }

        // Which font properties a rule of a non-default stylesheet matching element sets, from one run of the matcher: 1 for
        // -unity-font-definition and 2 for the legacy -unity-font; null where the matcher cannot be built.
        internal static int? AuthorRuleFonts(VisualElement element)
        {
            if (s_extractor == null) return null;

            var found = 0;
            foreach (var (_, _, name) in AuthorProperties(element))
            {
                if (name == "-unity-font-definition")
                {
                    found |= 1;
                }
                else if (name == "-unity-font")
                {
                    found |= 2;
                }
            }
            return found;
        }

        // AuthorRuleFonts over the rules of every stylesheet, a default one's included.
        internal static int? RuleFonts(VisualElement element)
        {
            if (s_extractor == null) return null;

            var found = 0;
            foreach (var (_, _, name) in AuthorProperties(element, includeDefault: true))
            {
                if (name == "-unity-font-definition")
                {
                    found |= 1;
                }
                else if (name == "-unity-font")
                {
                    found |= 2;
                }
            }
            return found;
        }

        // Each property of each rule of a non-default stylesheet matching element (of any, where includeDefault), with the
        // sheet the rule sits in and the property's name. The matcher is cleared again however the walk ends.
        internal static System.Collections.Generic.IEnumerable<(object Sheet, object Property, string Name)>
            AuthorProperties(VisualElement element, bool includeDefault = false)
        {
            s_clear!.Invoke(s_extractor, null);
            s_find!.Invoke(s_extractor, new object[] { element });
            try
            {
                foreach (var record in (IList)s_records!.GetValue(s_extractor))
                {
                    var sheet = s_recordSheet!.GetValue(record);
                    if (!includeDefault && (bool)s_isDefault!.GetValue(sheet))
                    {
                        continue;
                    }
                    var rule = s_rule!.GetValue(s_recordSelector!.GetValue(record));
                    foreach (var property in (Array)s_properties!.GetValue(rule))
                    {
                        yield return (sheet, property, (string)s_propertyName!.GetValue(property));
                    }
                }
            }
            finally
            {
                // MUTANT_SURVIVES(equivalent, line removed): every walk clears the matcher before it asks, so one left
                // holding records is cleared by the next; clearing it here only lets go of them sooner.
                s_clear.Invoke(s_extractor, null);
            }
        }

        internal static bool CanMatch => s_extractor != null;

        // Whether the declaration is the inherit or unset keyword, which leaves an inherited property inherited. False
        // where it cannot be read.
        internal static bool IsInheritKeyword(object sheet, object property)
        {
            if (s_values == null || s_valueKind == null || s_readKeyword == null)
            {
                return false;
            }
            var values = (Array)s_values.GetValue(property);
            if (values.Length != 1 || s_valueKind.GetValue(values.GetValue(0)).ToString() != "Keyword")
            {
                return false;
            }
            var keyword = s_readKeyword.Invoke(sheet, new[] { values.GetValue(0) }).ToString();
            return keyword == "Inherit" || keyword == "Unset";
        }

        // Whether every value of property reads as zero or initial, which draws no border.
        private static bool IsZero(object? sheet, object property)
        {
            if (s_values == null || s_valueKind == null || s_readFloat == null || s_readDimension == null
                || s_dimensionValue == null || s_readKeyword == null || sheet == null)
            {
                return false;
            }
            var values = (Array)s_values.GetValue(property);
            if (values.Length == 0)
            {
                return false;
            }
            foreach (var handle in values)
            {
                if (!IsZeroValue(sheet, handle))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsZeroValue(object sheet, object handle)
        {
            var args = new[] { handle };
            switch (s_valueKind!.GetValue(handle).ToString())
            {
                case "Float":
                    return (float)s_readFloat!.Invoke(sheet, args) == 0f;
                case "Dimension":
                    return (float)s_dimensionValue!.GetValue(s_readDimension!.Invoke(sheet, args)) == 0f;
                case "Keyword":
                    return s_readKeyword!.Invoke(sheet, args).ToString() == "Initial";
                default:
                    return false;
            }
        }

        private static bool IsWidth(string property)
            => property is "border-width" or "border-top-width" or "border-right-width" or "border-bottom-width"
                or "border-left-width";

        private static Sides SidesOf(string property) => property switch
        {
            "border-color" => Sides.All,
            "border-top-color" => Sides.Top,
            "border-right-color" => Sides.Right,
            "border-bottom-color" => Sides.Bottom,
            "border-left-color" => Sides.Left,
            _ => Sides.None,
        };

        // The element's own classes with a border width, not counting those a child-scoped variant gives to a child nor
        // those a field's surface takes for its input box.
        private static bool HasOwnBorderWidth(VisualElement element, string[] classNames)
        {
            var control = StyleInputBoxSurface.IsControl(element);
            for (var i = 0; i < classNames.Length; i++)
            {
                var token = classNames[i];
                if (IsBorderWidthToken(token) && !StyleChildVariantClass.IsChildVariant(token)
                    && !(control && StyleInputBoxSurface.IsSurfaceToken(token)))
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool HasBorderWidth(string[] classNames)
        {
            for (var i = 0; i < classNames.Length; i++)
            {
                if (IsBorderWidthToken(classNames[i]))
                {
                    return true;
                }
            }
            return false;
        }

        // A bundled or bare-number width (border, border-2, border-x-4, border-s-2) or a bracketed one (border-[3px],
        // border-t-[0.5rem]), under any variants and the important marker. A zero width draws nothing.
        internal static bool IsBorderWidthToken(string token)
        {
            var core = token.AsSpan();
            var colon = core.LastIndexOf(':');
            if (colon >= 0)
            {
                core = core.Slice(colon + 1);
            }
            core = core.TrimStart('!').TrimEnd('!');
            if (!core.StartsWith("border".AsSpan(), StringComparison.Ordinal))
            {
                return false;
            }
            var rest = core.Slice("border".Length);
            if (rest.Length == 0)
            {
                return true;
            }
            if (rest[0] != '-')
            {
                return false;
            }
            rest = rest.Slice(1);
            var side = SideLength(rest);
            if (side > 0)
            {
                rest = rest.Length == side ? ReadOnlySpan<char>.Empty : rest.Slice(side + 1);
                if (rest.Length == 0)
                {
                    return true;
                }
            }
            if (rest.Length > 0 && rest[0] == '[')
            {
                return StyleArbitraryValueResolver.TryParseLayer(core.ToString(), out var style) ? IsWidth(style.Property)
                    : rest.Length > 1 && (char.IsDigit(rest[1]) || rest[1] == '.');
            }
            // A theme colour named by the number takes the class over: border-2 beside --color-2 is no width.
            return IsNonZeroNumber(rest)
                && !(StyleThemeTokens.Current is { DecidesClasses: true } && StyleThemeClass.OwnsPlainToken(core.ToString()));
        }

        // The length of the side suffix rest begins with (x y t r b l, or the logical s e bs be), or 0.
        private static int SideLength(ReadOnlySpan<char> rest)
        {
            foreach (var side in s_sideSuffixes)
            {
                if (rest.StartsWith(side.AsSpan(), StringComparison.Ordinal)
                    && (rest.Length == side.Length || rest[side.Length] == '-'))
                {
                    return side.Length;
                }
            }
            return 0;
        }

        private static readonly string[] s_sideSuffixes = { "bs", "be", "x", "y", "t", "r", "b", "l", "s", "e" };

        private static bool IsWidth(ArbitraryProperty property)
            => property is ArbitraryProperty.BorderWidth or ArbitraryProperty.BorderTopWidth
                or ArbitraryProperty.BorderRightWidth or ArbitraryProperty.BorderBottomWidth
                or ArbitraryProperty.BorderLeftWidth;

        private static bool IsNonZeroNumber(ReadOnlySpan<char> text)
        {
            var nonZero = false;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9')
                {
                    return false;
                }
                nonZero |= text[i] != '0';
            }
            return nonZero;
        }
    }
}
