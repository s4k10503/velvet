#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// Holds what a play is going to move at the value it has reached, from the commit that starts the play until its
    /// swap. What moves an element's values are UI Toolkit's transitions
    /// (<see cref="StyleTransitionInterpolation.Held"/>), the filter tween and the backdrop's.
    /// </summary>
    internal sealed class StyleTransitionHold
    {
        private static readonly StylePropertyName s_filter = new("filter");

        private readonly VisualElement _element;
        private readonly Moved _moved;
        private readonly ReconcilerContext? _context;
        private readonly StyleTransitionInterpolation.Held _transitions;
        private IVisualElementScheduledItem? _tick;
        private bool _seeded;
        private bool _reattached;
        private bool _ended;

        /// <summary>What a swap of classes changes.</summary>
        internal sealed class Moved
        {
            // Of a class that writes a custom property, or whose rules could not be read: what it changes is unknown.
            private bool _anything;
            private VisualElement? _element;
            private bool _paint;
            private StyleLonghandSet _longhands;

            // With the filter family's, which StyleArbitraryLonghands leaves out.
            internal StyleLonghandSet Longhands
                => Filter ? _longhands.Union(StyleLonghandSet.Of(StyleLonghand.Filter)) : _longhands;

            internal bool Filter { get; private set; }

            internal bool Backdrop { get; private set; }

            // The axes the swap keeps its translate and its scale to; of one class, those it writes alone.
            internal MotionLoneAxes Axes { get; set; }

            // Those of Longhands both poses give one value, which a style pass finds nothing to start a transition for.
            internal StyleLonghandSet Renewed { get; private set; }

            // The same of the filter and the backdrop, which no driver is handed.
            private bool RenewsFilter { get; set; }

            internal bool RenewsBackdrop { get; private set; }

            // One class of a pose, or of the element's own: what it writes, its value, and whether that is the value
            // the element has with no class writing it.
            private readonly struct Token
            {
                public Token(VisualElement element, string cls, bool plain)
                {
                    Class = cls;
                    Writes = By(element, cls);
                    Axis = Writes.Axes.Translate ?? Writes.Axes.Scale;
                    Value = KeyOf(element, cls);
                    IsUnset = Moved.IsUnset(cls, plain);
                }

                public readonly string Class;
                public readonly Moved Writes;
                // The axis of the translate or the scale it writes alone.
                public readonly ArbitraryProperty? Axis;
                public readonly string Value;
                public readonly bool IsUnset;
            }

            // The values a swap of from for to changes. resting: every class the element rests with.
            internal static Moved Between(VisualElement element, string[] from, string[] to, IEnumerable<string> resting)
                => Swapped(element, from, to, resting, restarted: null);

            // Between, with what to gives the value it had, as a play in place of an unfinished one takes it over, besides
            // what a pin holds.
            internal static Moved Replacing(VisualElement element, string[] from, string[] to, IEnumerable<string> resting,
                StyleLonghandSet pinned)
                => Swapped(element, from, to, resting, restarted: Except(null, pinned));

            private static Moved Swapped(VisualElement element, string[] from, string[] to, IEnumerable<string> resting,
                StyleLonghandSet? restarted)
            {
                var plain = element.GetType() == typeof(VisualElement) || element is SkewPick.VisualElement;
                var (before, after) = (Read(element, from, plain), Read(element, to, plain));
                var under = Read(element, resting, plain).FindAll(own => !before.Exists(cls => cls.Class == own.Class)
                    && !after.Exists(cls => cls.Class == own.Class));
                // A class whose writes are unknown may change what no other class of the two poses writes.
                var unknown = Differ(before, after, under, static cls => cls._anything);
                bool Changes(System.Func<Moved, bool> writes)
                    => (restarted != null && after.Exists(cls => writes(cls.Writes))) || Swaps(writes);
                bool Restarts(StyleLonghand longhand) => restarted?.Contains(longhand) == true;
                bool Swaps(System.Func<Moved, bool> writes)
                    => before.Exists(cls => writes(cls.Writes)) || after.Exists(cls => writes(cls.Writes))
                        ? Differ(before, after, under, writes)
                        : unknown;

                var moved = new Moved
                {
                    _element = element,
                    _paint = Changes(static cls => cls._paint),
                    Filter = Changes(static cls => cls.Filter),
                    Backdrop = Changes(static cls => cls.Backdrop),
                };
                moved.RenewsFilter = moved.Filter && !Swaps(static cls => cls.Filter);
                moved.RenewsBackdrop = moved.Backdrop && !Swaps(static cls => cls.Backdrop);
                for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                {
                    var longhand = (StyleLonghand)i;
                    if (MotionAtOnce.Longhands.Contains(longhand)) continue;
                    var swaps = Swaps(cls => cls._longhands.Contains(longhand));
                    if (swaps || (Restarts(longhand) && after.Exists(cls => cls.Writes._longhands.Contains(longhand))))
                    {
                        moved._longhands = moved._longhands.Union(StyleLonghandSet.Of(longhand));
                        if (!swaps) moved.Renewed = moved.Renewed.Union(StyleLonghandSet.Of(longhand));
                    }
                }
                // Whether the swap changes the longhand where what writes its other axis alone is left out.
                bool Slides(StyleLonghand longhand, ArbitraryProperty other)
                {
                    List<Token> Leaving(List<Token> tokens) => tokens.FindAll(cls => cls.Axis != other);
                    if (Restarts(longhand) && Leaving(after).Exists(cls => cls.Writes._longhands.Contains(longhand))) return true;
                    return Differ(Leaving(before), Leaving(after), Leaving(under), cls => cls._longhands.Contains(longhand));
                }
                ArbitraryProperty? Lone(StyleLonghand longhand, ArbitraryProperty x, ArbitraryProperty y)
                {
                    if (!moved._longhands.Contains(longhand)) return null;
                    var (slidesX, slidesY) = (Slides(longhand, y), Slides(longhand, x));
                    return slidesX == slidesY ? null : slidesX ? x : y;
                }
                moved.Axes = new MotionLoneAxes(
                    Lone(StyleLonghand.Translate, ArbitraryProperty.TranslateX, ArbitraryProperty.TranslateY),
                    Lone(StyleLonghand.Scale, ArbitraryProperty.ScaleX, ArbitraryProperty.ScaleY));
                return moved;
            }

            // Whether the two name the same values.
            internal static bool Same(VisualElement element, string[] from, string[] to)
            {
                var (before, after) = (new HashSet<string>(), new HashSet<string>());
                foreach (var cls in MotionPresetClasses.Expand(from)) before.Add(KeyOf(element, cls));
                foreach (var cls in MotionPresetClasses.Expand(to)) after.Add(KeyOf(element, cls));
                return before.SetEquals(after);
            }

            // The classes of either pose the other does not give the same value, a preset's given one by one.
            internal static (string[] From, string[] To) DifferingClasses(VisualElement element, string[] from, string[] to)
            {
                (from, to) = (MotionPresetClasses.Expand(from), MotionPresetClasses.Expand(to));
                var (before, after) = (System.Array.ConvertAll(from, cls => KeyOf(element, cls)),
                    System.Array.ConvertAll(to, cls => KeyOf(element, cls)));
                return (System.Array.FindAll(from, cls => System.Array.IndexOf(after, KeyOf(element, cls)) < 0),
                    System.Array.FindAll(to, cls => System.Array.IndexOf(before, KeyOf(element, cls)) < 0));
            }

            // One key for a stylesheet class and the inline spelling Outranking gives it.
            private static string KeyOf(VisualElement element, string cls)
                => FiberNodePatcher.ValueKey(MotionPropertyClassParser.InlineSpelling(element, cls) ?? cls);

            // Skips a class under a variant prefix, such as hover:scale-105, and one a play sets as it starts.
            private static List<Token> Read(VisualElement element, IEnumerable<string> classes, bool plain)
            {
                var tokens = new List<Token>();
                foreach (var cls in MotionPresetClasses.Expand(new List<string>(classes).ToArray()))
                {
                    if (cls.Length > 0 && !StyleVariantClass.IsVariant(cls) && !MotionAtOnce.Lands(element, cls))
                    {
                        tokens.Add(new Token(element, cls, plain));
                    }
                }
                return tokens;
            }

            private static bool Differ(List<Token> before, List<Token> after, List<Token> under,
                System.Func<Moved, bool> writes)
            {
                var (from, to) = (before.FindAll(cls => writes(cls.Writes)), after.FindAll(cls => writes(cls.Writes)));
                if (from.TrueForAll(cls => to.Exists(other => other.Value == cls.Value))
                    && to.TrueForAll(cls => from.Exists(other => other.Value == cls.Value)))
                {
                    return false;
                }
                return !from.TrueForAll(static cls => cls.IsUnset) || !to.TrueForAll(static cls => cls.IsUnset)
                    || under.Exists(cls => writes(cls.Writes) && !cls.IsUnset);
            }

            // plain: a VisualElement and not a control, whose own stylesheet, a Button's or a TextField's, gives it a
            // padding, margin, radius, border or minimum size that a zero stands over.
            private static bool IsUnset(string cls, bool plain)
            {
                var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
                if (StyleBackdropClass.IsBackdropClass(core))
                {
                    return StyleBackdropClass.TryExtract(new[] { core }, out var spec)
                        && System.Array.TrueForAll(spec!.Ops, IsNeutral);
                }
                var parsed = StyleArbitraryValueResolver.TryParse(core, out var style);
                if (!parsed)
                {
                    parsed = MotionPropertyClassParser.TryParse(core, out style);
                }
                if (parsed && style.Expression != null)
                {
                    return false;
                }
                if (MotionSpringClassParser.TryParseAxisValue(core, out var axis, out var value))
                {
                    return value == (axis is SpringAxis.Opacity or SpringAxis.Scale ? 1f : 0f);
                }
                if (!parsed)
                {
                    return false;
                }
                if (plain && style.Value == 0f && !style.Auto && IsZeroWithNoClass(StyleArbitraryLonghands.Of(style.Property)))
                {
                    return true;
                }
                return style.Property == ArbitraryProperty.BackgroundColor ? style.Color.a == 0f
                    : s_unset.TryGetValue(style.Property, out var unset) && style.Value == unset;
            }

            // A minimum size with no class is auto, which holds a plain element to no minimum, as zero does.
            private static readonly StyleLonghandSet s_zero = StyleArbitraryLonghands.Of(ArbitraryProperty.Padding)
                .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.Margin))
                .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.BorderRadius))
                .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.BorderWidth))
                .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.MinWidth))
                .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.MinHeight));

            private static bool IsZeroWithNoClass(StyleLonghandSet longhands)
                => !longhands.IsEmpty && s_zero.Union(longhands) == s_zero;

            private static bool IsNeutral(BackdropOp op)
                => op.Function != BackdropFunction.DropShadow && op.Measured == null
                    && op.Amount == BackdropFilterSteps.Neutral(op.Function).A;

            // Leaves out a property whose value with no class depends on the element, or is not a number.
            private static readonly Dictionary<ArbitraryProperty, float> s_unset = new()
            {
                [ArbitraryProperty.ScaleX] = 1f, [ArbitraryProperty.ScaleY] = 1f,
                [ArbitraryProperty.TranslateX] = 0f, [ArbitraryProperty.TranslateY] = 0f, [ArbitraryProperty.Translate] = 0f,
                [ArbitraryProperty.FilterBrightness] = 1f, [ArbitraryProperty.FilterContrast] = 1f,
                [ArbitraryProperty.FilterSaturate] = 1f, [ArbitraryProperty.FilterBlur] = 0f,
                [ArbitraryProperty.FilterGrayscale] = 0f, [ArbitraryProperty.FilterHueRotate] = 0f,
                [ArbitraryProperty.FilterInvert] = 0f, [ArbitraryProperty.FilterSepia] = 0f,
            };

            // Whether one of classes writes one of longhands through its stylesheet rules alone.
            internal static bool AnyRuleWrites(VisualElement element, IEnumerable<string> classes, StyleLonghandSet longhands)
            {
                foreach (var cls in classes)
                {
                    if (FiberNodePatcher.LonghandsOf(new[] { cls }).IsEmpty && By(element, cls)._longhands.Overlaps(longhands))
                    {
                        return true;
                    }
                }
                return false;
            }

            internal void Take(StyleLonghandSet longhands) => _longhands = _longhands.Union(longhands);

            // The longhands cls writes, null where it writes more than longhands.
            internal static StyleLonghandSet? LonghandsAlone(VisualElement element, string cls)
                => By(element, cls) is { _anything: false, _paint: false, Filter: false, Backdrop: false } writes
                    ? writes._longhands : null;

            // The classes of resting an exit to exit swaps out: those it names a value of, as motion.dev leaves the values
            // an exit omits at the ones its `animate` gives. exit: each class inline where one it narrows is
            // (StyleSpacingPrecedence.InlineNarrowerPose), and spelled by Outranking.
            internal static string[] GivingWay(VisualElement? element, string[] resting, string[] exit)
                => System.Array.FindAll(resting, cls => System.Array.IndexOf(exit, cls) >= 0 || GivesWay(element, cls, exit));

            // exit, each class spelled so that what it writes shows over the classes of resting beside it: important and
            // inline where one of those it meets is important, a class of the sheets with no inline spelling staying as it is for want
            // of an important rule; and inline over an application's, which can write more than the exit names.
            internal static string[] Outranking(VisualElement? element, string[] resting, string[] exit)
            {
                var ranked = System.Array.FindAll(resting, IsImportant);
                var sheets = System.Array.FindAll(resting, IsKnownToSheetsAlone);
                if (ranked.Length + sheets.Length == 0) return exit;
                return System.Array.ConvertAll(exit, cls =>
                {
                    if (IsKnownToSheetsAlone(cls)) return cls;
                    var written = By(element, cls);
                    var important = System.Array.Exists(ranked, own => written.Meets(By(element, own)));
                    var inline = important || System.Array.Exists(sheets, own => !written.Shared(By(element, own)).IsEmpty)
                        ? MotionPropertyClassParser.InlineSpelling(element, cls) : null;
                    return (important && !IsImportant(cls) && TakesImportance(Payload(cls), inline) ? "!" : "") + (inline ?? cls);
                });
            }

            private static bool TakesImportance(string token, string? inline)
            {
                if (inline != null || StyleThemeClass.OwnsPlainToken(token)) return true;
                return StyleVariantPayload.IsImportanceAware(token);
            }

            private static bool IsImportant(string cls)
            {
                StyleArbitraryValueResolver.StripImportant(cls, out var important);
                return important;
            }

            private static bool GivesWay(VisualElement? element, string cls, string[] exit)
            {
                var token = Payload(cls);
                var own = By(element, token);
                // MotionPoseSheets.RankExit shows the exit's over it.
                var ranked = MotionPoseSheets.Builds && IsKnownToSheetsAlone(token) && !own._anything;
                var taken = StyleLonghandSet.Empty;
                foreach (var named in exit)
                {
                    var over = Payload(named);
                    var other = By(element, over);
                    var shared = other.Shared(own);
                    if (ranked && IsKnownToSheetsAlone(over) && !other._anything)
                    {
                        taken = taken.Union(shared);
                        continue;
                    }
                    if (own.MeetsBeyondLonghands(other) || SharesPaint(token, over)
                        || (!shared.IsEmpty && !Narrows(over, token)))
                    {
                        return true;
                    }
                    taken = taken.Union(Except(shared, own.BothAxesOverOneOf(other)));
                }
                return !taken.IsEmpty && taken == own._longhands && !own._anything && !own.Filter;
            }

            private bool Meets(Moved other)
                => MeetsBeyondLonghands(other) || (_paint && other._paint) || !Shared(other).IsEmpty;

            private bool MeetsBeyondLonghands(Moved other)
                => (_anything && other._anything) || (Filter && other.Filter) || (Backdrop && other.Backdrop);

            // The translate and the scale this writes both axes of and other writes one of.
            private StyleLonghandSet BothAxesOverOneOf(Moved other)
            {
                var both = StyleLonghandSet.Empty;
                if (Axes.Translate == null && other.Axes.Translate != null) both = both.Union(StyleLonghandSet.Of(StyleLonghand.Translate));
                if (Axes.Scale == null && other.Axes.Scale != null) both = both.Union(StyleLonghandSet.Of(StyleLonghand.Scale));
                return both;
            }

            // Of the gate tokens, those of a paint layer alone: of the others a class pass reads the exit's over a resting one.
            private static bool SharesPaint(string token, string over)
            {
                var (layers, drawn) = (FiberPaintLeases.Named(new[] { token }), FiberPaintLeases.Named(new[] { over }));
                var (axis, across) = (SkewAxis(token), SkewAxis(over));
                return (layers & drawn) != 0 && (axis == null || across == null || axis == across);
            }

            private static string Payload(string cls)
            {
                var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
                return core.Substring(StyleSpacingPrecedence.VariantsLength(core));
            }

            // Whether over, beside token on one element, is the one shown where the two meet.
            private static bool Narrows(string over, string token)
                => !IsKnownToSheetsAlone(over)
                    && (IsKnownToSheetsAlone(token)
                        ? FiberNodePatcher.IsInlineResolved(over)
                        : StyleRuleOrder.CompareUtilities(over, token) > 0
                            && (FiberNodePatcher.IsInlineResolved(over) || !FiberNodePatcher.IsInlineResolved(token)));

            private static char? SkewAxis(string token)
            {
                var name = token.StartsWith("-", System.StringComparison.Ordinal) ? token.Substring(1) : token;
                return name.StartsWith("skew-x-", System.StringComparison.Ordinal) ? 'x'
                    : name.StartsWith("skew-y-", System.StringComparison.Ordinal) ? 'y' : null;
            }

            internal static bool IsKnownToSheetsAlone(string cls) => !string.IsNullOrEmpty(cls) && By(null, cls)._anything;

            internal static StyleLonghandSet WrittenBy(VisualElement element, IEnumerable<string> classes)
            {
                var written = new Moved();
                foreach (var cls in classes) written.Add(By(element, cls));
                return written.Longhands;
            }

            // The one translate axis classes write, null where they write both or neither.
            internal static ArbitraryProperty? TranslateAxisOf(VisualElement element, IEnumerable<string> classes)
            {
                ArbitraryProperty? axis = null;
                foreach (var cls in classes)
                {
                    var written = By(element, cls);
                    if (!written._longhands.Contains(StyleLonghand.Translate)) continue;
                    var one = written.Axes.Translate;
                    if (one == null || (axis ?? one) != one) return null;
                    axis = one;
                }
                return axis;
            }

            private static Moved By(VisualElement? element, string cls)
            {
                var written = new Moved { _element = element };
                foreach (var part in MotionPresetClasses.Expand(new[] { cls })) written.Add(part);
                if (StyleArbitraryValueResolver.TryParse(StyleArbitraryValueResolver.StripImportant(cls, out _), out var style))
                {
                    written.Axes = new MotionLoneAxes(
                        style.Property is ArbitraryProperty.TranslateX or ArbitraryProperty.TranslateY ? style.Property : null,
                        style.Property is ArbitraryProperty.ScaleX or ArbitraryProperty.ScaleY ? style.Property : null);
                }
                return written;
            }

            // The longhands of other the swap changes, less a translate or a scale of which each keeps to another axis.
            private StyleLonghandSet Shared(Moved other)
            {
                static bool Apart(ArbitraryProperty? axis, ArbitraryProperty? written)
                    => axis != null && written != null && axis != written;
                var shared = Except(other._longhands, Except(other._longhands, _longhands));
                if (Apart(Axes.Translate, other.Axes.Translate)) shared = Except(shared, StyleLonghandSet.Of(StyleLonghand.Translate));
                if (Apart(Axes.Scale, other.Axes.Scale)) shared = Except(shared, StyleLonghandSet.Of(StyleLonghand.Scale));
                return shared;
            }

            internal void Add(Moved other)
            {
                _anything |= other._anything;
                _paint |= other._paint;
                _longhands = _longhands.Union(other._longhands);
                Filter |= other.Filter;
                Backdrop |= other.Backdrop;
            }

            internal Moved Without(StyleLonghandSet longhands)
                => new()
                {
                    _element = _element, _anything = _anything, _paint = _paint, _longhands = Except(_longhands, longhands),
                    Filter = Filter, Backdrop = Backdrop, Renewed = Except(Renewed, longhands),
                    RenewsFilter = RenewsFilter, RenewsBackdrop = RenewsBackdrop,
                };

            // Every other longhand; not the filter, whose tween a detach leaves running.
            internal Moved Rest() => new() { _longhands = Except(null, _longhands) };

            internal static StyleLonghandSet Except(StyleLonghandSet? all, StyleLonghandSet longhands)
            {
                var left = StyleLonghandSet.Empty;
                for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                {
                    var longhand = (StyleLonghand)i;
                    if (all?.Contains(longhand) != false && !longhands.Contains(longhand))
                    {
                        left = left.Union(StyleLonghandSet.Of(longhand));
                    }
                }
                return left;
            }

            internal bool Overlaps(string cls)
            {
                var other = By(_element, cls);
                return other._anything || !Shared(other).IsEmpty || (_paint && other._paint)
                    || (Filter && other.Filter) || (Backdrop && other.Backdrop);
            }

            // Whether cls writes values the swap changes beside ones it leaves, which of those changed and which not; none
            // where it changes more of it than longhands, and a filter of a class only stylesheets know.
            internal bool Splits(string cls, out (StyleLonghandSet Longhands, bool Filter) changed,
                out (StyleLonghandSet Longhands, bool Filter) left)
            {
                var other = By(_element, cls);
                changed = (Shared(other), Filter && other.Filter);
                left = (Except(other._longhands, changed.Longhands), other.Filter && !Filter);
                return !other._anything && !other._paint && !other.Backdrop && (!other.Filter || IsKnownToSheetsAlone(cls))
                    && (changed.Filter || !changed.Longhands.IsEmpty) && (left.Filter || !left.Longhands.IsEmpty);
            }

            private void Add(string cls)
            {
                // The engine's and Velvet's own marks, which no play swaps.
                if (cls.StartsWith("unity-", System.StringComparison.Ordinal) || cls.StartsWith("velvet-", System.StringComparison.Ordinal))
                {
                    return;
                }
                var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
                if (StyleZIndexClass.IsZIndexClass(core))
                {
                    return;
                }
                var longhands = FiberNodePatcher.LonghandsOf(new[] { cls });
                _longhands = _longhands.Union(longhands);
                if (StyleBackdropClass.IsBackdropClass(core))
                {
                    Backdrop = true;
                }
                else if (longhands.IsEmpty && StyleVariantPayload.IsVariantGateToken(core))
                {
                    _paint = true;
                }
                else if (longhands.IsEmpty && FiberNodePatcher.IsInlineResolved(cls)
                    && StyleArbitraryValueResolver.TryParseComposed(core, out _))
                {
                    // StyleArbitraryLonghands gives the filter family none.
                    Filter = true;
                }
                else if (longhands.IsEmpty)
                {
                    if (_element == null || !StyleSheetClassRules.TryRead(_element, cls, out var writes))
                    {
                        _anything = true;
                        return;
                    }
                    _longhands = _longhands.Union(writes.Longhands);
                    Filter |= writes.Filter;
                    _anything |= writes.Variables;
                }
            }

            internal IEnumerable<StylePropertyName> Properties() => Named(_longhands, Filter);

            internal IEnumerable<StylePropertyName> RenewedProperties() => Named(Renewed, RenewsFilter);

            private static List<StylePropertyName> Named(StyleLonghandSet longhands, bool filter)
            {
                var names = new List<StylePropertyName>();
                for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                {
                    if (longhands.Contains((StyleLonghand)i))
                    {
                        names.Add(new StylePropertyName(StyleUtilityProperties.UssName((StyleLonghand)i)));
                    }
                }
                if (filter) names.Add(s_filter);
                return names;
            }
        }

        private StyleTransitionHold(VisualElement element, Moved moved, ReconcilerContext? context)
        {
            _element = element;
            _moved = moved;
            _context = context;
            _transitions = new StyleTransitionInterpolation.Held(element, moved.Properties());
        }

        // As StyleTransitionInterpolation.Held.EndReversals, of what a play is about to move.
        internal static void EndReversals(VisualElement element, Moved moved, ReconcilerContext? context)
        {
            new StyleTransitionInterpolation.Held(element, moved.Properties()).EndReversals();
            if (moved.Filter) StyleFilterTransitionDriver.EndReversal(element);
            if (moved.Backdrop) context?.Host.Paint.BackdropBindings.GetValueOrDefault(element)?.Layer.EndReversal();
        }

        // element: attached to a panel.
        internal static StyleTransitionHold Begin(VisualElement element, Moved moved, ReconcilerContext? context)
        {
            var hold = new StyleTransitionHold(element, moved, context);
            hold.Hold();
            // The commit can still start one: the reconciler lands the inline values an enter's swap owed once the exit
            // is under way (FiberNodePatcher.LandInlineHold).
            hold.HoldAfterThePass();
            element.RegisterCallback<AttachToPanelEvent>(hold.OnAttached);
            // A style pass starts one too, which UI Toolkit first moves at the animation update after this.
            hold._tick = PanelHostContent.TreeOf(element)!.schedule.Execute(hold.Hold).Every(0);
            return hold;
        }

        // Takes every transition the element runs, but those of moved, across a detach the commit makes, which ends them:
        // PopLayout moves the exiting element.
        internal static void Carry(VisualElement element, Moved moved, ReconcilerContext? context)
        {
            if (context == null)
            {
                return;
            }
            var carried = new StyleTransitionInterpolation.Held(element, moved.Rest().Properties());
            carried.Hold();
            var reattached = false;
            void OnAttached(AttachToPanelEvent evt) => reattached = true;
            element.RegisterCallback<AttachToPanelEvent>(OnAttached);
            context.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(() =>
            {
                element.UnregisterCallback<AttachToPanelEvent>(OnAttached);
                if (reattached && carried.Restore())
                {
                    StyleAnimationScheduler.MarkStyled(element);
                }
                carried.Resume();
            }, null, null));
        }

        // The longhands of the transitions the interrupted play had running.
        internal StyleLonghandSet Interrupted()
        {
            var held = StyleLonghandSet.Empty;
            for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
            {
                if (_transitions.HoldsFromTheStart(new StylePropertyName(StyleUtilityProperties.UssName((StyleLonghand)i))))
                {
                    held = held.Union(StyleLonghandSet.Of((StyleLonghand)i));
                }
            }
            return held;
        }

        private void Hold()
        {
            if (_ended)
            {
                return;
            }
            RestoreIfReattached();
            _transitions.Hold();
            if (_moved.Filter) StyleFilterTransitionDriver.Hold(_element, _seeded);
            if (_moved.Backdrop) Layer?.Hold(_seeded);
            _seeded = true;
        }

        private void RestoreIfReattached()
        {
            if (!_reattached)
            {
                return;
            }
            _reattached = false;
            if (_transitions.Restore())
            {
                // The style pass of an element UI Toolkit takes for a new one puts its resting values over them.
                StyleAnimationScheduler.MarkStyled(_element);
            }
        }

        private BackdropFilterLayer? Layer
            => _context?.Host.Paint.BackdropBindings.GetValueOrDefault(_element)?.Layer;

        // A keyed reorder takes the element off the panel and puts it back, which ends the transitions it had.
        private void OnAttached(AttachToPanelEvent evt)
        {
            _reattached = true;
            HoldAfterThePass();
        }

        private void HoldAfterThePass()
            => _context?.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(Hold, null, null));

        // The play's swap has run: what it moves goes on from the value held, and what it left where it was heading runs
        // on to there, once a style pass has told the two apart: on the play's own timing where the play names it.
        internal void EndAtSwap(VisualElement? host)
        {
            Stop();
            if (host == null) Resume();
            else host.schedule.Execute(() =>
            {
                Restart();
                Resume();
            });
        }

        private void Restart()
        {
            foreach (var property in _moved.RenewedProperties())
            {
                _transitions.Restart(property);
                if (property == s_filter) StyleFilterTransitionDriver.Restart(_element);
            }
            if (_moved.RenewsBackdrop) Layer?.Restart();
        }

        // The play was cancelled: everything runs on to where it was heading. Returns the milliseconds that takes.
        internal float End()
        {
            Stop();
            RestoreIfReattached();
            return Resume() * 1000f;
        }

        private void Stop()
        {
            _ended = true;
            _tick?.Pause();
            _element.UnregisterCallback<AttachToPanelEvent>(OnAttached);
        }

        private float Resume()
            => System.Math.Max(_transitions.Resume(), System.Math.Max(StyleFilterTransitionDriver.Resume(_element), Layer?.Resume() ?? 0f));
    }
}
