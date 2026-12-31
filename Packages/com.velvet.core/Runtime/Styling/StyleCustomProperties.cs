using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine.UIElements;

namespace Velvet
{
    // CSS custom properties for the class tokens StyleCustomPropertyClass reads. A declaration is held per element
    // and per layer, as a variant payload's value is; a stylesheet's declarations are read from the engine. A
    // consumer is resolved on its element into the utility it would be with each var() replaced, split into its
    // sides where it is a shorthand holding several values, and applied as payloads at the consumer's own layer.
    // A var() that cannot be resolved, or whose result the utility's property rejects, is invalid at
    // computed-value time: a consumer writing a style property writes that property's unset value, and one a
    // class-driven pass paints writes the utility standing for what the browser draws (PaintedUnset).
    internal static partial class StyleCustomProperties
    {
        // Nesting of var() through fallbacks and declarations past this depth is declined rather than followed.
        private const int MaxDepth = 32;

        // The tick RelativeLengthPoll polls at.
        private const long TickMs = 16;

        private static readonly ConditionalWeakTable<VisualElement, Dictionary<string, SortedList<long, string>>> s_declared = new();
        private static readonly ConditionalWeakTable<VisualElement, Consumers> s_consumers = new();
        private static readonly EventCallback<AttachToPanelEvent> s_onAttach = OnAttach;

        // The class list a reconcile last applied to the element, which ranks its base-layer consumers against its
        // literal base utilities (Settle).
        private static readonly ConditionalWeakTable<VisualElement, string[]> s_classes = new();

        // Reused by every resolution: one runs alone and nothing it calls resolves re-entrantly.
        private static readonly StringBuilder s_built = new();
        private static readonly List<(VisualElement Element, string Name)> s_resolving = new();
        private static int s_depth;
        private static int s_held;
        private static readonly List<VisualElement> s_heldRoots = new();

        // The number of elements holding a consumer, so a declaration change on a tree with none walks nothing.
        private static int s_consumerElements;

        private static readonly Dictionary<string, string?> s_probes = new(StringComparer.Ordinal);

        private sealed class Consumers
        {
            public readonly List<Consumer> Entries = new();
            public ElementPoll? Poll;
            // The variable context the poll last resolved against. The engine hands an element a new context
            // whenever a variable in scope of it changes, so an unchanged one leaves nothing for the poll to do.
            public object? Context;
        }

        private sealed class Consumer
        {
            // The class token the consumer was bound for, which is what it leaves by: what a theme class reads as
            // changes with the sheets.
            public string Token { get; init; }
            // Whether this is the token's second utility (StyleThemeClass.General), and the rule place its token was
            // bound at, which that utility's own Declaration differs from.
            public bool General { get; init; }
            public int TokenDeclaration { get; init; }
            public readonly string Utility;
            public readonly long Priority;
            public readonly int Declaration;
            // The utility's place among the element's rules (StyleRuleOrder), for a base-layer consumer, which
            // ranks it against the element's other base utilities writing the same property.
            public readonly int Order;
            public readonly ReconcilerContext? Context;
            public readonly UtilityShape Shape;
            // The hint written into the resolved bracket where Tailwind types the value without testing it
            // (DefaultHint), and the hint the value is read with, written or so added.
            public readonly string? AddedHint;
            public readonly string? EffectiveHint;
            // The property the utility writes as an inline layer (WrittenProperty), which an unresolvable var()
            // writes the unset value of. Null for a utility that reads no var(), whose value is as written.
            public readonly ArbitraryProperty? Property;
            // For a utility a class-driven pass paints, the one standing for what an unresolvable var() computes
            // to (PaintedUnset).
            public readonly string? UnsetUtility;
            // The side utilities a shorthand splits into (StyleCustomPropertyClass.SidesOf).
            public readonly string[]? Sides;
            // Whether a modifier bracket reads a var(), whose value is a color-mix() percentage.
            public readonly bool ModifierReadsVariable;
            // Whether the utility reads a var(); one that does not applies a fixed payload and has nothing to watch.
            public readonly bool ReadsVariable;
            // A z-* reader, whose value restacks the element (TryVariableZ) rather than being applied as a payload.
            public readonly bool StacksZ;
            // An order-* reader, whose value reorders the element among its siblings (TryVariableOrder) the same way.
            public readonly bool StacksOrder;
            // A box-shadow utility whose bracket is its own, with the layers it writes resolved one at a time
            // (TryAppendShadowLayers). A theme class is not: Tailwind reads the colour variable into the layers of the
            // value its token holds, so a colour class reaches them, which is what the resolved text says.
            public readonly bool ShadowLayers;
            // An important consumer of a class-driven family whose tracked token keeps its bang
            // (StyleVariantPayload.IsImportanceAware): its payloads carry it, and so rank among the element's important
            // literals by the consumer's own place.
            public readonly bool KeepsBang;
            // A colour utility's bracket reading a var(), typed as something else, with an opacity modifier: read as a colour,
            // which the unset applies to where the value is none (StyleCustomPropertyClass.RetypesColour).
            public readonly bool RetypesColour;
            // A gradient stop's literal bracket of that kind holding no colour (StyleCustomPropertyClass.UnsetsLiteralStop).
            public readonly bool ForcesUnset;
            // Whether the unset the consumer writes discards the element's box-shadow, which an element off a panel does
            // not write: a variable a stylesheet declares is read only once the element is on one (Reresolve).
            public readonly bool DefersUnset;
            // Whether the unset has already waited the one read it waits where the styles could not be applied.
            public bool Waited;
            // The resolution the applied state came from, null when the last one resolved nothing.
            public string? Source;
            public bool Resolved;
            public string[]? Applied;
            public bool Unset;
            // The longhands the stylesheet classes emitted after the utility write, which it leaves to them.
            public StyleLonghandSet Covered;
            // The parent's value an inherited unset writes, once the element's own stylesheets are seen to give it
            // another (TrackInherited); null while no inline value stands for it.
            public ArbitraryStyle? Inherited;

            public Consumer(string utility, long priority, int declaration, int order, ReconcilerContext? context,
                bool themed = false)
            {
                Token = utility;
                TokenDeclaration = declaration;
                Utility = utility;
                Priority = priority;
                Declaration = declaration;
                Order = order;
                Context = context;
                Shape = UtilityShape.Of(utility);
                RetypesColour = StyleCustomPropertyClass.RetypesColour(utility);
                ForcesUnset = StyleCustomPropertyClass.UnsetsLiteralStop(utility);
                // MUTANT_SURVIVES(equivalent, clause removed): a forced-unset stop is a from-, via- or to- utility, which no inline layer parses, so the hint only picks a probe that finds no property either way, and TryBuild, the other reader, is never reached for it.
                AddedHint = RetypesColour || ForcesUnset ? "color" : DefaultHint(utility, Shape);
                EffectiveHint = RetypesColour || ForcesUnset ? "color" : Shape.Hint ?? AddedHint;
                Sides = StyleCustomPropertyClass.SidesOf(utility, Shape);
                StacksZ = StyleZIndexClass.VariableUtility(utility) != null;
                StacksOrder = StyleOrderClass.VariableUtility(utility) != null;
                ShadowLayers = !themed && Shape.MainOpen > 0 && Shape.Hint != "color"
                    && (utility.AsSpan(0, Shape.MainOpen).SequenceEqual("shadow-".AsSpan())
                        || utility.AsSpan(0, Shape.MainOpen).SequenceEqual("inset-shadow-".AsSpan()));
                var readsVariable = utility.IndexOf("var(", StringComparison.OrdinalIgnoreCase) >= 0;
                ReadsVariable = readsVariable;
                ModifierReadsVariable = Shape.HasModifier
                    && utility.IndexOf("var(", Math.Max(Shape.MainClose, 0), StringComparison.OrdinalIgnoreCase) >= 0;
                if (readsVariable || ForcesUnset)
                {
                    Property = WrittenProperty(utility, Shape, AddedHint, out _);
                    UnsetUtility = Property != null ? null
                        // MUTANT_SURVIVES(equivalent, boundary): UtilityShape.Of gives MainOpen as -1 or at least 1, never 0.
                        : Shape.MainOpen > 0
                            ? PaintedUnset(utility.Substring(utility[0] == '-' ? 1 : 0, Shape.MainOpen - (utility[0] == '-' ? 1 : 0)),
                                EffectiveHint)
                            : StyleShadowClass.UnsetOfSizeWithModifier(utility);
                    DefersUnset = UnsetUtility != null && s_discardingUnsets.Contains(UnsetUtility);
                }
                KeepsBang = (priority & StyleLayerPriority.Important) != 0 && Property == null
                    && StyleVariantPayload.IsImportanceAware(utility);
            }

            public long Key => StyleLayerPriority.WithRule(Priority, Declaration);

            // The layer the element's literal base utilities are applied at (ApplyClassToken), which this shares.
            public bool OnBaseLayer => (Key & ~StyleLayerPriority.Important) == StyleLayerPriority.Base;

            // Whether the payloads sit among the reconciled tokens by the consumer's place (PlaceOf). An important
            // consumer's follow them all unless they carry the bang, which is what lets them rank among the important ones.
            public bool Placed => Applied != null && OnBaseLayer && ((Priority & StyleLayerPriority.Important) == 0 || KeepsBang);
        }

        // Applies (on) or withdraws one token StyleCustomPropertyClass.IsBound accepts, at the
        // priority and rule place a payload carries (StyleVariantPayload.Apply). order is the token's place among
        // the element's rules, for a token on the base layer.
        public static void Toggle(VisualElement target, string core, bool on, long priority, int declaration,
            ReconcilerContext? context, int order = StyleVariantPayload.NoDeclaration)
        {
            if (StyleCustomPropertyClass.TryDeclaration(core, out var name, out var value))
            {
                if (Declare(target, name, value, StyleLayerPriority.WithRule(priority, declaration), on))
                {
                    if (s_held > 0)
                    {
                        if (!s_heldRoots.Contains(target))
                        {
                            s_heldRoots.Add(target);
                        }
                    }
                    else
                    {
                        ReresolveSubtree(target);
                    }
                }
                return;
            }
            if (!on)
            {
                Unbind(target, core, priority, declaration);
                return;
            }
            // MUTANT_SURVIVES(equivalent, boundary): themed gates only a shadow utility. A core opening with `[` is an arbitrary property, whose utility no entry of s_propertyUtilities writes as a shadow; one opening with `(` is never bound, as WithShorthandsExpanded refuses a parenthesis at index 0.
            var themed = core.IndexOf('[') < 0 && core.IndexOf('(') < 0;
            if (StyleThemeClass.General(core) is { } general)
            {
                Bind(target, new Consumer(general, priority, StyleRuleOrder.GeneralPlaceIn(declaration), order,
                    context, themed) { Token = core, General = true, TokenDeclaration = declaration });
            }
            if (StyleCustomPropertyClass.Consumer(core) is { } utility)
            {
                Bind(target, new Consumer(utility, priority, declaration, order, context, themed: themed) { Token = core });
            }
        }

        // The consumer's place among the element's rules: Order, or for a second utility its own place in the class
        // list Order was read from.
        private static int OrderOf(VisualElement target, Consumer consumer)
            => consumer.General && s_classes.TryGetValue(target, out var classes)
                ? StyleRuleOrder.GeneralOrdinalOf(classes, consumer.Order)
                : consumer.Order;

        // Holds the consumers a declaration change reaches until ReleaseHeld, so a set of toggles that replaces one
        // declaration with another resolves them against the result rather than against the step between.
        public static void Hold() => s_held++;

        public static void ReleaseHeld()
        {
            if (--s_held > 0)
            {
                return;
            }
            var roots = s_heldRoots.ToArray();
            s_heldRoots.Clear();
            foreach (var root in roots)
            {
                ReresolveSubtree(root);
            }
        }

        // Drops everything held for element without writing to it, for an element whose styles are being cleared.
        public static void Release(VisualElement element)
        {
            s_declared.Remove(element);
            s_classes.Remove(element);
            if (s_consumers.TryGetValue(element, out var consumers))
            {
                if (consumers.Poll != null)
                {
                    Unwatch(element, consumers);
                }
                s_consumers.Remove(element);
            }
        }

        // Records the class list a reconcile applied to element, for Settle and for a play that reads the theme classes
        // the element rests on (MotionSlotContext.RestingClasses).
        public static void RecordClasses(VisualElement element, string[] classNames)
        {
            s_classes.Remove(element);
            s_classes.Add(element, classNames);
        }

        internal static string[] RecordedClasses(VisualElement element)
            => s_classes.TryGetValue(element, out var classes) ? classes : Array.Empty<string>();

        // The place among the element's rules (StyleRuleOrder) of the base-layer reader whose resolved payload is
        // token, or -1 where no such reader applies it. A payload a class-driven pass reads from the composed class
        // array is put there by this place rather than after the reconciled tokens, so it ranks against the
        // element's literal utilities as Tailwind orders them. An important reader whose payload carries no bang stays after
        // them.
        public static int PlaceOf(VisualElement element, string token)
        {
            if (!s_consumers.TryGetValue(element, out var consumers))
            {
                return -1;
            }
            foreach (var consumer in consumers.Entries)
            {
                if (consumer.Placed && Array.IndexOf(consumer.Applied!, token) >= 0)
                {
                    return OrderOf(element, consumer);
                }
            }
            return -1;
        }

        public static bool AnyPlaced(VisualElement element)
        {
            if (!s_consumers.TryGetValue(element, out var consumers))
            {
                return false;
            }
            foreach (var consumer in consumers.Entries)
            {
                if (consumer.Placed)
                {
                    return true;
                }
            }
            return false;
        }

        // A parseable stand-in for a consumer token, read in place of it where the rule order sorts the element's
        // tokens by the property they write: the utility with a value of the type Tailwind gives it. Null for any
        // other token, and for a consumer no such value parses for.
        public static string? SortableOf(string core)
        {
            if (StyleCustomPropertyClass.Consumer(core) is not { } utility)
            {
                return null;
            }
            if (!s_probes.TryGetValue(utility, out var probe))
            {
                var shape = UtilityShape.Of(utility);
                WrittenProperty(utility, shape, DefaultHint(utility, shape), out probe, keywordOnly: false);
                s_probes[utility] = probe;
            }
            return probe;
        }

        private static bool Declare(VisualElement target, string name, string value, long key, bool on)
        {
            var declared = s_declared.GetValue(target, static _ => new Dictionary<string, SortedList<long, string>>());
            if (!declared.TryGetValue(name, out var layers))
            {
                if (!on)
                {
                    return false;
                }
                layers = new SortedList<long, string>();
                declared[name] = layers;
            }
            var before = layers.Count == 0 ? null : layers.Values[layers.Count - 1];
            if (on)
            {
                layers[key] = value;
            }
            else
            {
                layers.Remove(key);
            }
            var after = layers.Count == 0 ? null : layers.Values[layers.Count - 1];
            if (layers.Count == 0)
            {
                declared.Remove(name);
            }
            return !string.Equals(before, after, StringComparison.Ordinal);
        }

        private static void Bind(VisualElement target, Consumer consumer)
        {
            var consumers = s_consumers.GetValue(target, static _ => new Consumers());
            consumers.Entries.Add(consumer);
            if (consumer.ReadsVariable && consumers.Poll == null)
            {
                Watch(target, consumers);
            }
            Reresolve(target, consumer);
        }

        // Withdraws what one binding of token added.
        private static void Unbind(VisualElement target, string token, long priority, int declaration)
        {
            if (!s_consumers.TryGetValue(target, out var consumers))
            {
                return;
            }
            var entries = consumers.Entries;
            UnbindOne(target, entries, token, priority, declaration, general: false);
            UnbindOne(target, entries, token, priority, declaration, general: true);
            if (entries.Count == 0)
            {
                if (consumers.Poll != null)
                {
                    Unwatch(target, consumers);
                }
                s_consumers.Remove(target);
            }
        }

        private static void UnbindOne(VisualElement target, List<Consumer> entries, string token, long priority, int declaration,
            bool general)
        {
            var at = entries.FindLastIndex(consumer => consumer.Token == token && consumer.General == general
                && consumer.Priority == priority && consumer.TokenDeclaration == declaration);
            if (at < 0)
            {
                return;
            }
            var leaving = entries[at];
            entries.RemoveAt(at);
            Withdraw(target, leaving);
        }

        // Attaching to a panel is when the element first has the ancestors its declarations come from. A
        // stylesheet's declarations move at a style pass, where OnCustomStyle hears the element declaring them;
        // the scheduler's tick asks again for a context that changed on an element no walk has read yet, which
        // nothing listens to.
        private static void Watch(VisualElement target, Consumers consumers)
        {
            s_consumerElements++;
            target.RegisterCallback(s_onAttach);
            consumers.Poll = new ElementPoll(target, () => Poll(target), TickMs, onChange: true);
            consumers.Poll.Start();
        }

        private static void Unwatch(VisualElement target, Consumers consumers)
        {
            s_consumerElements--;
            target.UnregisterCallback(s_onAttach);
            consumers.Poll?.Stop();
            consumers.Poll = null;
        }

        // An inline layer is written here and now. A payload a class-driven pass reads waits for the element's next
        // scheduler tick: that pass may add or remove a sibling (a ring's overlay), and this runs inside the walk
        // the engine attaches the tree with.
        private static void OnAttach(AttachToPanelEvent evt)
        {
            var target = (VisualElement)evt.currentTarget;
            if (!s_consumers.TryGetValue(target, out var consumers))
            {
                return;
            }
            var deferred = false;
            foreach (var consumer in consumers.Entries.ToArray())
            {
                if (consumer.Property != null)
                {
                    Reresolve(target, consumer);
                }
                else
                {
                    deferred = true;
                }
            }
            if (deferred)
            {
                target.schedule.Execute(() => ReresolveAll(target));
            }
        }

        // The engine sends this from inside its style traversal, after the declaring element's variable context is
        // rebuilt and before its descendants' are, and a descendant's inline value is written here, ahead of the
        // traversal reaching it, rather than at the next scheduler tick. Each descendant still holds its previous
        // context then, so the one compared with the declaring element's (TryStylesheet) is that element's
        // previous one. A payload a class-driven pass reads waits for the scheduler, since that pass may add or
        // remove a sibling mid-traversal.
        private static void OnCustomStyle(CustomStyleResolvedEvent evt)
        {
            if (s_consumerElements <= 0 || evt.currentTarget is not VisualElement declaring)
            {
                return;
            }
            s_seen.TryGetValue(declaring, out var previous);
            (s_traversed, s_traversedPrevious) = (declaring, previous);
            try
            {
                ReresolveInlineSubtree(declaring);
            }
            finally
            {
                (s_traversed, s_traversedPrevious) = (null, null);
            }
            if (HoldsInheritedLayer(declaring))
            {
                InheritedStyleHash.Refresh(declaring);
            }
        }

        private static bool HoldsInheritedLayer(VisualElement element)
        {
            if (!s_consumers.TryGetValue(element, out var consumers))
            {
                return false;
            }
            foreach (var consumer in consumers.Entries)
            {
                if (consumer.Property.HasValue && Inherits(consumer.Property.Value))
                {
                    return true;
                }
            }
            return false;
        }

        private static void ReresolveInlineSubtree(VisualElement root)
        {
            ReresolveInline(root);
            var children = root.hierarchy;
            for (var i = 0; i < children.childCount; i++)
            {
                ReresolveInlineSubtree(children[i]);
            }
        }

        // Brings the inline values root's readers write up to its variable context, ahead of the tick that would.
        internal static void ReresolveInline(VisualElement root)
        {
            if (s_consumers.TryGetValue(root, out var consumers))
            {
                var deferred = false;
                foreach (var consumer in consumers.Entries.ToArray())
                {
                    if (consumer.Property != null)
                    {
                        Reresolve(root, consumer);
                    }
                    else
                    {
                        deferred = true;
                    }
                }
                if (deferred)
                {
                    root.schedule.Execute(() => ReresolveAll(root));
                }
            }
        }

        private static void Poll(VisualElement target)
        {
            if (!s_consumers.TryGetValue(target, out var consumers))
            {
                return;
            }
            var entries = consumers.Entries;
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i].Unset && Inherits(entries[i].Property!.Value))
                {
                    TrackInherited(target, entries[i]);
                }
            }
            var context = s_variableContext?.GetValue(target);
            if (ReferenceEquals(context, consumers.Context))
            {
                return;
            }
            consumers.Context = context;
            ReresolveAll(target);
        }

        private static void ReresolveAll(VisualElement target)
        {
            if (!s_consumers.TryGetValue(target, out var consumers))
            {
                return;
            }
            // Indexed: this runs on every poll tick, and resolving a consumer binds or unbinds none.
            var entries = consumers.Entries;
            for (var i = 0; i < entries.Count; i++)
            {
                Reresolve(target, entries[i]);
            }
        }

        private static void ReresolveSubtree(VisualElement root)
        {
            if (s_consumerElements <= 0)
            {
                return;
            }
            ReresolveAll(root);
            var children = root.hierarchy;
            for (var i = 0; i < children.childCount; i++)
            {
                ReresolveSubtree(children[i]);
            }
        }

        private static void Reresolve(VisualElement target, Consumer consumer)
        {
            using var themeScope = StyleThemeTokens.Use(consumer.Context, target);
            s_built.Clear();
            var resolved = BuildResolved(target, consumer);
            if (DefersUnset(target, consumer, ref resolved))
            {
                return;
            }
            if (consumer.Resolved && (resolved ? consumer.Source != null && Matches(s_built, consumer.Source) : consumer.Source == null))
            {
                return;
            }
            var source = resolved ? s_built.ToString() : null;
            if (consumer.StacksZ || consumer.StacksOrder)
            {
                consumer.Source = source;
                consumer.Resolved = true;
                Restack(target, consumer);
                return;
            }
            var split = source == null ? null : Split(consumer, source);
            var payloads = Outranked(target, consumer, split);
            var unset = false;
            if (consumer.Property is { } property)
            {
                unset = payloads == null || !AllWrite(payloads, consumer.Sides == null || split!.Length == 1 ? property : null);
                payloads = LeftByClasses(target, consumer, property, payloads, ref unset);
            }
            else if (payloads == null)
            {
                payloads = UnsetPayloads(consumer, source != null);
            }
            payloads = WithBang(consumer, payloads);
            var current = IsCurrentBeforeUnset(target, consumer, resolved);
            Withdraw(target, consumer);
            consumer.Source = source;
            consumer.Resolved = true;
            consumer.Applied = payloads;
            consumer.Unset = unset;
            if (unset)
            {
                StyleArbitraryValueResolver.Apply(target, UnsetOf(consumer), consumer.Key);
            }
            else if (payloads != null)
            {
                StyleVariantPayload.Apply(target, payloads, true, consumer.Priority, consumer.Context,
                    declarations: Repeat(consumer.Declaration, payloads.Length));
            }
            SettleWritten(target, consumer, WrittenBy(consumer.Applied, unset ? consumer.Property : null));
            AcceptUnset(target, current);
        }

        // Whether consumer resolves: its var()s do, and a bracket read as a colour holds one.
        private static bool BuildResolved(VisualElement target, Consumer consumer)
        {
            if (consumer.ForcesUnset || !TryBuild(target, consumer, s_built))
            {
                return false;
            }
            if (!consumer.RetypesColour)
            {
                return true;
            }
            var built = s_built.ToString();
            var slash = StyleColorValueParser.ColorModifierSlashIndex(built, 0);
            // MUTANT_SURVIVES(equivalent, boundary): built opens with the utility's name, so a modifier's slash is never at index 0.
            if (slash >= 0 && StyleColorValueParser.ModifierOutside(built.AsSpan(slash + 1)))
            {
                return false;
            }
            var shape = UtilityShape.Of(built);
            return !StyleColorValueParser.RejectsAsColour(
                built.Substring(shape.BodyStart, shape.MainClose - shape.BodyStart).Replace('_', ' '));
        }

        // Whether the panel is as its last pass left it where consumer is about to write the unset that discards a
        // box-shadow: that write is then no change a later reader's pass has to run for, which each would otherwise repeat.
        private static bool IsCurrentBeforeUnset(VisualElement target, Consumer consumer, bool resolved)
            => !resolved && consumer.DefersUnset && FiberLayoutReflow.IsCurrent(target.panel);

        private static void AcceptUnset(VisualElement target, bool current)
        {
            if (current)
            {
                FiberLayoutReflow.Accept(target.panel);
            }
        }

        // Whether consumer, whose var() did not resolve, waits before it writes the unset that discards the box-shadow,
        // leaving the element as it was. On a panel the styles are applied first, which lays the element out as a ref
        // callback would read it, and the property is read again (resolved): a stylesheet's variable is known only after
        // the element's style pass, which a tick can come ahead of. Where that cannot run, the consumer waits one read,
        // the next tick's; off a panel it waits for the attach.
        private static bool DefersUnset(VisualElement target, Consumer consumer, ref bool resolved)
        {
            consumer.Waited &= !resolved;
            if (resolved || !consumer.DefersUnset || (consumer.Resolved && consumer.Source == null))
            {
                return false;
            }
            if (target.panel != null && FiberLayoutReflow.TryLayOut(target))
            {
                s_built.Clear();
                resolved = TryBuild(target, consumer, s_built);
                return false;
            }
            if (target.panel != null && consumer.Waited)
            {
                return false;
            }
            consumer.Waited = target.panel != null;
            if (consumer.Waited)
            {
                target.schedule.Execute(() => ReresolveAll(target));
            }
            Withdraw(target, consumer);
            consumer.Source = null;
            consumer.Resolved = false;
            return true;
        }

        private static string[]? WithBang(Consumer consumer, string[]? payloads)
            => consumer.KeepsBang && payloads != null ? Array.ConvertAll(payloads, payload => "!" + payload) : payloads;

        private static void Restack(VisualElement target, Consumer consumer)
        {
            if (consumer.Context == null)
            {
                return;
            }
            if (consumer.StacksZ)
            {
                if (TryVariableZ(target, out var z))
                {
                    FiberZLayerCoordinator.Restack(consumer.Context, target, z);
                }
            }
            else if (TryVariableOrder(target, out var order))
            {
                FiberZLayerCoordinator.Reorder(consumer.Context, target, order ?? 0);
            }
        }

        // Whether the z-* class that wins on element reads a custom property, and z the integer that resolves to,
        // null where it resolves to none: nothing, `auto` or a value that is no integer. False where a literal
        // z-* class wins, and where no class list is recorded for element.
        public static bool TryVariableZ(VisualElement element, out int? z)
        {
            z = null;
            if (!s_classes.TryGetValue(element, out var classes) || !StyleZIndexClass.TryExtract(classes, out _, out var winner)
                || winner == null
                || StyleZIndexClass.VariableUtility(StyleArbitraryValueResolver.StripImportant(winner, out _)) is not { } utility)
            {
                return false;
            }
            if (s_consumers.TryGetValue(element, out var consumers))
            {
                foreach (var consumer in consumers.Entries)
                {
                    if (consumer.Utility == utility && consumer.Source != null
                        && StyleZIndexClass.TryParse(consumer.Source, out var parsed))
                    {
                        z = parsed;
                        break;
                    }
                }
            }
            return true;
        }

        // TryVariableZ's order-* counterpart: order is the integer the winning order-* class's custom property
        // resolves to, null where it resolves to none, which leaves the element at order 0 as CSS's initial value.
        public static bool TryVariableOrder(VisualElement element, out int? order)
        {
            order = null;
            if (!s_classes.TryGetValue(element, out var classes) || !StyleOrderClass.TryExtract(classes, out _, out var winner)
                || winner == null
                || StyleOrderClass.VariableUtility(StyleArbitraryValueResolver.StripImportant(winner, out _)) is not { } utility)
            {
                return false;
            }
            if (s_consumers.TryGetValue(element, out var consumers))
            {
                foreach (var consumer in consumers.Entries)
                {
                    if (consumer.Utility == utility && consumer.Source != null
                        && StyleOrderClass.TryParse(consumer.Source, out var parsed))
                    {
                        order = parsed;
                        break;
                    }
                }
            }
            return true;
        }

        // A consumer on the base layer shares it with the literal base utilities writing the same property, so
        // whichever of them ranks last is put back once this one is gone.
        private static void Withdraw(VisualElement target, Consumer consumer)
        {
            var (applied, unset) = (consumer.Applied, consumer.Unset);
            consumer.Applied = null;
            consumer.Unset = false;
            consumer.Inherited = null;
            if (unset)
            {
                StyleArbitraryValueResolver.Clear(target, consumer.Property!.Value, consumer.Key);
            }
            else if (applied != null)
            {
                StyleVariantPayload.Apply(target, applied, false, consumer.Priority, consumer.Context,
                    declarations: Repeat(consumer.Declaration, applied.Length));
            }
            SettleWritten(target, consumer, WrittenBy(applied, unset ? consumer.Property : null));
        }

        private static List<ArbitraryProperty>? WrittenBy(string[]? payloads, ArbitraryProperty? unset)
        {
            List<ArbitraryProperty>? written = null;
            if (unset is { } property)
            {
                (written = new List<ArbitraryProperty>()).Add(property);
            }
            foreach (var payload in payloads ?? Array.Empty<string>())
            {
                if (StyleArbitraryValueResolver.TryParseLayer(payload, out var parsed))
                {
                    (written ??= new List<ArbitraryProperty>()).Add(parsed.Property);
                }
            }
            return written;
        }

        private static void SettleWritten(VisualElement target, Consumer consumer, List<ArbitraryProperty>? written)
        {
            if (written == null || !consumer.OnBaseLayer)
            {
                return;
            }
            foreach (var property in written)
            {
                Settle(target, property, consumer.Key);
            }
        }

        // The base layer holds one value per property, which every base utility writing it shares: re-applies the
        // one Tailwind emits last among the element's literal utilities and its consumers, so the order they were
        // applied in does not decide.
        private static void Settle(VisualElement target, ArbitraryProperty property, long key)
        {
            var best = -1;
            ArbitraryStyle? winner = null;
            if (s_classes.TryGetValue(target, out var classes))
            {
                for (var i = 0; i < classes.Length; i++)
                {
                    var raw = classes[i];
                    if (!FiberNodePatcher.IsInlineResolved(raw))
                    {
                        continue;
                    }
                    var core = StyleArbitraryValueResolver.StripImportant(raw, out var important);
                    if ((important ? StyleLayerPriority.ImportantOf(StyleLayerPriority.Base) : StyleLayerPriority.Base) != key
                        || !StyleArbitraryValueResolver.TryParseLayer(core, out var style) || style.Property != property)
                    {
                        continue;
                    }
                    var order = StyleRuleOrder.OrdinalOf(classes, i);
                    if (order >= best)
                    {
                        (best, winner) = (order, style);
                    }
                }
            }
            if (s_consumers.TryGetValue(target, out var consumers))
            {
                foreach (var consumer in consumers.Entries)
                {
                    if (consumer.Key != key)
                    {
                        continue;
                    }
                    var order = OrderOf(target, consumer);
                    if (order < best)
                    {
                        continue;
                    }
                    if (consumer.Unset && consumer.Property == property)
                    {
                        (best, winner) = (order, UnsetOf(consumer));
                        continue;
                    }
                    foreach (var payload in consumer.Applied ?? Array.Empty<string>())
                    {
                        if (StyleArbitraryValueResolver.TryParseLayer(payload, out var style) && style.Property == property)
                        {
                            (best, winner) = (order, style);
                        }
                    }
                }
            }
            if (winner is { } settled)
            {
                StyleArbitraryValueResolver.Apply(target, settled, key);
            }
        }

        // A split shorthand's sides each write a longhand, which the cascade at the shared base layer ranks above a
        // shorthand or axis utility of the same family whatever their rule order: a side another base utility
        // Tailwind emits later also writes is left to it.
        private static string[]? Outranked(VisualElement target, Consumer consumer, string[]? payloads)
        {
            if (payloads == null || payloads.Length < 2 || !consumer.OnBaseLayer)
            {
                return payloads;
            }
            var later = LaterLonghands(target, consumer);
            if (later.IsEmpty)
            {
                return payloads;
            }
            var kept = new List<string>(payloads.Length);
            foreach (var payload in payloads)
            {
                if (!StyleArbitraryValueResolver.TryParseLayer(payload, out var side)
                    || later.Union(StyleArbitraryLonghands.Of(side.Property)) != later)
                {
                    kept.Add(payload);
                }
            }
            return kept.ToArray();
        }

        // What consumer, writing property, applies once the stylesheet classes Tailwind emits after it have theirs: null
        // for the unset value.
        private static string[]? LeftByClasses(VisualElement target, Consumer consumer, ArbitraryProperty property,
            string[]? payloads, ref bool unset)
        {
            var covered = consumer.Covered = LaterClassLonghands(target, consumer);
            var written = StyleArbitraryLonghands.Of(property);
            if (!written.IsEmpty && covered.Union(written) == covered)
            {
                unset = false;
                return Array.Empty<string>();
            }
            if (unset || covered.IsEmpty)
            {
                return unset ? null : payloads;
            }
            var left = new List<string>(payloads!.Length);
            foreach (var payload in payloads)
            {
                left.AddRange(StyleInlineSheetOrder.LeftOf(payload, covered));
            }
            return left.ToArray();
        }

        // What the stylesheet classes of target's list that Tailwind ranks above consumer write: an inline value would
        // outrank them wherever they stand.
        private static StyleLonghandSet LaterClassLonghands(VisualElement target, Consumer consumer)
        {
            var later = StyleLonghandSet.Empty;
            if (!consumer.OnBaseLayer || !s_classes.TryGetValue(target, out var classes))
            {
                return later;
            }
            var own = OrderOf(target, consumer);
            var ownImportant = (consumer.Priority & StyleLayerPriority.Important) != 0;
            for (var i = 0; i < classes.Length; i++)
            {
                var core = StyleArbitraryValueResolver.StripImportant(classes[i], out var important);
                if (StyleUtilityProperties.TryGet(core, out var rule) && rule.Gate == StyleUtilityGate.None
                    && (important == ownImportant ? StyleRuleOrder.OrdinalOf(classes, i) > own : important)
                    && !StyleThemeClass.OwnsPlainToken(core))
                {
                    later = later.Union(rule.Properties);
                }
            }
            return later;
        }

        private static StyleLonghandSet LaterLonghands(VisualElement target, Consumer consumer)
        {
            var later = StyleLonghandSet.Empty;
            var own = OrderOf(target, consumer);
            if (s_classes.TryGetValue(target, out var classes))
            {
                for (var i = 0; i < classes.Length; i++)
                {
                    var core = StyleArbitraryValueResolver.StripImportant(classes[i], out var important);
                    if (FiberNodePatcher.IsInlineResolved(classes[i])
                        && (important ? StyleLayerPriority.ImportantOf(StyleLayerPriority.Base) : StyleLayerPriority.Base) == consumer.Key
                        && StyleRuleOrder.OrdinalOf(classes, i) > own
                        && StyleArbitraryValueResolver.TryParseLayer(core, out var style))
                    {
                        later = later.Union(StyleArbitraryLonghands.Of(style.Property));
                    }
                }
            }
            if (s_consumers.TryGetValue(target, out var consumers))
            {
                foreach (var other in consumers.Entries)
                {
                    if (other != consumer && other.Key == consumer.Key && OrderOf(target, other) > own)
                    {
                        foreach (var property in WrittenBy(other.Applied, other.Unset ? other.Property : null)
                            ?? new List<ArbitraryProperty>())
                        {
                            later = later.Union(StyleArbitraryLonghands.Of(property));
                        }
                    }
                }
            }
            return later;
        }

        // Resolves again, once a reconcile has applied element's class list, the consumers a class Tailwind emits after
        // them can take part of a value from: the split shorthands (Outranked), and one whose later classes moved.
        public static void RerankSplit(VisualElement element)
        {
            if (!s_consumers.TryGetValue(element, out var consumers))
            {
                return;
            }
            foreach (var consumer in consumers.Entries.ToArray())
            {
                using var themeScope = StyleThemeTokens.Use(consumer.Context, element);
                if (consumer.OnBaseLayer && (consumer.Sides != null
                    || (consumer.Property != null && LaterClassLonghands(element, consumer) != consumer.Covered)))
                {
                    consumer.Resolved = false;
                    Reresolve(element, consumer);
                }
            }
        }

        // Re-ranks element's base-layer consumers against the literal base utilities the reconciler has just
        // re-applied, for the properties writing one of longhands, or every one when longhands is null.
        public static void ReassertBase(VisualElement element, StyleLonghandSet? longhands)
        {
            if (!s_consumers.TryGetValue(element, out var consumers))
            {
                return;
            }
            using var themeScope = StyleThemeTokens.Use(null, element);
            foreach (var consumer in consumers.Entries.ToArray())
            {
                if (!consumer.OnBaseLayer)
                {
                    continue;
                }
                foreach (var property in WrittenBy(consumer.Applied, consumer.Unset ? consumer.Property : null)
                    ?? new List<ArbitraryProperty>())
                {
                    if (longhands is not { } affected || StyleArbitraryLonghands.Of(property).Overlaps(affected))
                    {
                        Settle(element, property, consumer.Key);
                    }
                }
            }
        }
    }
}
