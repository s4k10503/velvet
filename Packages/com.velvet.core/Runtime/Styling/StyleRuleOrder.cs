#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // The order Tailwind's compile.ts gives two rules whose variant families are the same: the variants' own
    // values first (Variants.compare orders a data- value, a has- argument, a group/peer name or an arbitrary
    // selector before another), then the first property the two differ on in Tailwind's property order, then
    // the rule setting more properties, then compare() over the whole candidate. A family-level rank
    // (StyleLayerPriority) decides first; this is what the rule position a key carries (WithRule) is filled
    // with, so it only ever separates rules of one rank.
    internal static class StyleRuleOrder
    {
        // Tailwind v4's property-order.ts (tailwindcss@fa81d697), kept to the properties a UI Toolkit longhand
        // maps to, the shorthand and logical properties s_shorthandIndexes, StyleLogicalUtilities and
        // StyleBorderSideColor place tokens by, line-height (see s_lineHeightIndex), a gradient's position variable
        // (see s_gradientDeclarations), and the transform variables
        // and transform itself (see TransformVariablesOf), in that file's order. Tailwind leaves a property it does
        // not list out of the sort, and so does PropertySortOf.
        private static readonly string[] s_tailwindPropertyOrder =
        {
            "visibility", "position", "inset", "inset-inline", "inset-block", "inset-inline-start",
            "inset-inline-end", "inset-block-start", "inset-block-end", "top", "right", "bottom", "left", "margin",
            "margin-inline", "margin-block", "margin-inline-start", "margin-inline-end",
            "margin-block-start", "margin-block-end", "margin-top", "margin-right",
            "margin-bottom", "margin-left", "display", "aspect-ratio", "height", "max-height", "min-height", "width",
            "max-width", "min-width", "flex", "flex-shrink", "flex-grow", "flex-basis", "transform-origin", "translate",
            "--tw-translate-x", "--tw-translate-y", "--tw-translate-z", "scale", "--tw-scale-x", "--tw-scale-y",
            "--tw-scale-z", "rotate", "--tw-rotate-x", "--tw-rotate-y", "--tw-rotate-z", "--tw-skew-x", "--tw-skew-y",
            "transform", "cursor", "flex-direction", "flex-wrap", "align-content", "align-items",
            "justify-content", "align-self", "overflow", "border-radius", "border-start-start-radius", "border-start-end-radius",
            "border-end-end-radius", "border-end-start-radius", "border-top-left-radius", "border-top-right-radius",
            "border-bottom-right-radius", "border-bottom-left-radius", "border-width", "border-inline-width",
            "border-block-width", "border-inline-start-width",
            "border-inline-end-width", "border-block-start-width", "border-block-end-width", "border-top-width",
            "border-right-width", "border-bottom-width", "border-left-width", "border-color", "border-inline-color",
            "border-block-color", "border-inline-start-color", "border-inline-end-color", "border-block-start-color",
            "border-block-end-color", "border-top-color",
            "border-right-color", "border-bottom-color", "border-left-color", "background-color", "background-image",
            "--tw-gradient-position", "background-size",
            "background-position", "background-repeat", "padding", "padding-inline", "padding-block", "padding-inline-start", "padding-inline-end",
            "padding-block-start", "padding-block-end", "padding-top", "padding-right", "padding-bottom",
            "padding-left", "text-align", "font-family", "font-size", "line-height", "letter-spacing", "text-overflow",
            "white-space", "color", "opacity", "filter", "transition-property", "transition-delay",
            "transition-duration", "transition-timing-function",
        };

        // The Tailwind property a utility that writes exactly these longhands declares, where Tailwind declares
        // one shorthand for them (m-4 declares margin, mx-4 margin-inline). Sorted by its longhands, m-4 would
        // follow ms-4, since margin-inline-start precedes margin-top; Tailwind emits margin ahead of both.
        private static readonly (StyleLonghandSet Set, int Index)[] s_shorthandIndexes = BuildShorthandIndexes();

        private static (StyleLonghandSet, int)[] BuildShorthandIndexes()
        {
            var sets = new (StyleLonghand[] Longhands, string Name)[]
            {
                (new[] { StyleLonghand.MarginTop, StyleLonghand.MarginRight, StyleLonghand.MarginBottom, StyleLonghand.MarginLeft }, "margin"),
                (new[] { StyleLonghand.MarginLeft, StyleLonghand.MarginRight }, "margin-inline"),
                (new[] { StyleLonghand.MarginTop, StyleLonghand.MarginBottom }, "margin-block"),
                (new[] { StyleLonghand.PaddingTop, StyleLonghand.PaddingRight, StyleLonghand.PaddingBottom, StyleLonghand.PaddingLeft }, "padding"),
                (new[] { StyleLonghand.PaddingLeft, StyleLonghand.PaddingRight }, "padding-inline"),
                (new[] { StyleLonghand.PaddingTop, StyleLonghand.PaddingBottom }, "padding-block"),
                (new[] { StyleLonghand.Top, StyleLonghand.Right, StyleLonghand.Bottom, StyleLonghand.Left }, "inset"),
                (new[] { StyleLonghand.Left, StyleLonghand.Right }, "inset-inline"),
                (new[] { StyleLonghand.Top, StyleLonghand.Bottom }, "inset-block"),
                (new[] { StyleLonghand.BorderTopLeftRadius, StyleLonghand.BorderTopRightRadius, StyleLonghand.BorderBottomRightRadius, StyleLonghand.BorderBottomLeftRadius }, "border-radius"),
                (new[] { StyleLonghand.BorderTopWidth, StyleLonghand.BorderRightWidth, StyleLonghand.BorderBottomWidth, StyleLonghand.BorderLeftWidth }, "border-width"),
                (new[] { StyleLonghand.BorderLeftWidth, StyleLonghand.BorderRightWidth }, "border-inline-width"),
                (new[] { StyleLonghand.BorderTopWidth, StyleLonghand.BorderBottomWidth }, "border-block-width"),
                (new[] { StyleLonghand.BorderTopColor, StyleLonghand.BorderRightColor, StyleLonghand.BorderBottomColor, StyleLonghand.BorderLeftColor }, "border-color"),
                (new[] { StyleLonghand.FlexGrow, StyleLonghand.FlexShrink, StyleLonghand.FlexBasis }, "flex"),
            };
            var indexes = new (StyleLonghandSet, int)[sets.Length];
            for (var i = 0; i < sets.Length; i++)
            {
                var set = StyleLonghandSet.Empty;
                foreach (var longhand in sets[i].Longhands)
                {
                    set = set.Union(StyleLonghandSet.Of(longhand));
                }
                indexes[i] = (set, Array.IndexOf(s_tailwindPropertyOrder, sets[i].Name));
            }
            return indexes;
        }

        // The CSS property a UI Toolkit longhand stands for where the two names differ.
        private static readonly Dictionary<string, string> s_cssNames = new(StringComparer.Ordinal)
        {
            ["-unity-text-align"] = "text-align",
            ["-unity-font-definition"] = "font-family",
            ["background-position-x"] = "background-position",
            ["background-position-y"] = "background-position",
        };

        private static readonly StyleLonghand[] s_longhands = (StyleLonghand[])Enum.GetValues(typeof(StyleLonghand));

        private static readonly int[] s_tailwindIndex = BuildTailwindIndex();

        // A named text size (text-lg) emits line-height beside font-size in Tailwind, and its USS rule writes
        // font-size alone, UI Toolkit having no line-height; the sort adds it back for them.
        private static readonly int s_lineHeightIndex = Array.IndexOf(s_tailwindPropertyOrder, "line-height");

        private const string GridUtility = "grid";

        private static int[] BuildTailwindIndex()
        {
            var index = new int[s_longhands.Length];
            for (var i = 0; i < s_longhands.Length; i++)
            {
                var uss = StyleUtilityProperties.UssName(s_longhands[i]);
                var css = s_cssNames.TryGetValue(uss, out var mapped) ? mapped : uss;
                index[i] = Array.IndexOf(s_tailwindPropertyOrder, css);
            }
            return index;
        }

        // The last array OrdinalOf ordered, with a copy of its tokens: the reconciler asks once per variant rule
        // of one class list, and a buffer reused for another list shows as a changed token.
        private static string[]? s_lastNames;
        private static string[]? s_lastTokens;
        private static int[] s_lastOrdinals = Array.Empty<int>();
        private static int[]? s_lastGenerals;
        private static StyleThemeTokens.Scope? s_lastTheme;

        // The place of classNames[index] in Tailwind's order among the tokens of classNames (see OrdinalsOf).
        public static int OrdinalOf(string[] classNames, int index)
        {
            Order(classNames);
            return s_lastOrdinals[index];
        }

        // The place of the second utility a theme class stands for (StyleThemeClass.General), on the scale OrdinalOf
        // gives and asked by the class's own place, which is what is returned where no class at that place has one.
        public static int GeneralOrdinalOf(string[] classNames, int ordinal)
        {
            Order(classNames);
            var index = Array.IndexOf(s_lastOrdinals, ordinal);
            return index >= 0 && s_lastGenerals != null && s_lastGenerals[index] >= 0 ? s_lastGenerals[index] : ordinal;
        }

        // The bits of a declaration (DeclarationOf) its place takes, above which the second utility's place sits.
        private const int DeclarationPlaceBits = 12;
        private const int DeclarationPlaceMask = (1 << DeclarationPlaceBits) - 1;

        // Set in the declaration of a class the pose of a Motion names, above the two places.
        private const int PosesRule = 1 << 26;

        private static string[] s_pose = Array.Empty<string>();

        // Has DeclarationOf tell the classes of pose from the element's own until it is disposed.
        internal static PoseScope Posing(string[] pose) => new(pose);

        internal readonly ref struct PoseScope
        {
            private readonly string[] _outer;

            internal PoseScope(string[] pose) => (_outer, s_pose) = (s_pose, pose);

            public void Dispose() => s_pose = _outer;
        }

        // Whether the declaration is of a class the pose of a Motion names.
        internal static bool IsPoses(int declaration) => declaration > 0 && (declaration & PosesRule) != 0;

        // The rule place a variant's payload is applied with: OrdinalOf, with GeneralOrdinalOf carried beside it. The
        // payload can land on another element ([&>*]:, a field's input box), whose own class list says nothing of either.
        public static int DeclarationOf(string[] classNames, int index)
        {
            Order(classNames);
            var place = Math.Min(s_lastOrdinals[index], DeclarationPlaceMask);
            var general = s_lastGenerals?[index] ?? -1;
            if (Array.IndexOf(s_pose, classNames[index]) >= 0) place |= PosesRule;
            return general < 0 ? place : place | (Math.Min(general, DeclarationPlaceMask) + 1) << DeclarationPlaceBits;
        }

        // The class's own place in a declaration.
        public static int PlaceIn(int declaration) => declaration < 0 ? declaration : declaration & DeclarationPlaceMask;

        // The place of the class's second utility in a declaration, its own place where the declaration holds none.
        public static int GeneralPlaceIn(int declaration)
        {
            if (declaration < 0) return declaration;
            var places = declaration & ~PosesRule;
            return places <= DeclarationPlaceMask ? places : (places >> DeclarationPlaceBits) - 1;
        }

        private static void Order(string[] classNames)
        {
            var theme = StyleThemeTokens.Current ?? s_lastTheme;
            if (ReferenceEquals(classNames, s_lastNames) && SameTokens(classNames, s_lastTokens!) && theme == s_lastTheme)
            {
                return;
            }
            s_lastOrdinals = OrdinalsOf(classNames, out s_lastGenerals);
            s_lastNames = classNames;
            s_lastTokens = (string[])classNames.Clone();
            s_lastTheme = StyleThemeTokens.Current;
        }

        private static bool SameTokens(string[] a, string[] z)
        {
            for (var i = 0; i < a.Length; i++)
            {
                if (!ReferenceEquals(a[i], z[i]))
                {
                    return false;
                }
            }
            return true;
        }

        // Each className index's place in Tailwind's order among the tokens of classNames, from 0; tokens that
        // compare equal share a place.
        public static int[] OrdinalsOf(string[] classNames) => OrdinalsOf(classNames, out _);

        // generals holds the place of each class's second utility (StyleThemeClass.General), -1 for a class without
        // one, and is null where none has.
        internal static int[] OrdinalsOf(string[] classNames, out int[]? generals)
        {
            var keys = new SortKey[classNames.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = SortKey.Of(classNames[i] ?? string.Empty);
            }
            List<int>? owners = null;
            for (var i = 0; i < classNames.Length; i++)
            {
                if (keys[i].General() is { } general)
                {
                    (owners ??= new List<int>()).Add(i);
                    Array.Resize(ref keys, classNames.Length + owners.Count);
                    keys[^1] = general;
                }
            }
            var sorted = new int[keys.Length];
            for (var i = 0; i < sorted.Length; i++)
            {
                sorted[i] = i;
            }
            Array.Sort(sorted, (a, z) => keys[a].CompareTo(keys[z]));

            var places = new int[sorted.Length];
            var place = 0;
            for (var i = 0; i < sorted.Length; i++)
            {
                if (i > 0 && keys[sorted[i - 1]].CompareTo(keys[sorted[i]]) != 0)
                {
                    place = i;
                }
                places[sorted[i]] = place;
            }
            generals = null;
            if (owners == null)
            {
                return places;
            }
            generals = new int[classNames.Length];
            Array.Fill(generals, -1);
            for (var i = 0; i < owners.Count; i++)
            {
                generals[owners[i]] = places[classNames.Length + i];
            }
            Array.Resize(ref places, classNames.Length);
            return places;
        }

        private readonly struct SortKey : IComparable<SortKey>
        {
            private readonly List<(long Rank, string Value)> _values;
            private readonly List<int> _properties;
            private readonly int _count;
            private readonly string _candidate;
            private readonly string _leaf;
            private readonly bool _general;

            private SortKey(List<(long, string)> values, List<int> properties, int count, string candidate, string leaf,
                bool general = false)
            {
                _leaf = leaf;
                _general = general;
                _values = values;
                _properties = properties;
                _count = count;
                _candidate = candidate;
            }

            public static SortKey Of(string token)
            {
                var values = new List<(long Rank, string Value)>();
                var leaf = PeelVariants(token, values);
                // Highest variant first, the order a bit set is compared in: by family bit, and within one family by
                // value, a greater value being a variant Tailwind registers later. A variant written twice is one
                // bit.
                values.Sort((a, z) =>
                {
                    var byFamily = StyleLayerPriority.VariantSetOf(z.Rank).CompareTo(StyleLayerPriority.VariantSetOf(a.Rank));
                    return byFamily != 0 ? byFamily : string.CompareOrdinal(z.Value, a.Value);
                });
                for (var i = values.Count - 1; i > 0; i--)
                {
                    if (values[i] == values[i - 1])
                    {
                        values.RemoveAt(i);
                    }
                }
                var (properties, count) = PropertySortOf(leaf);
                var candidate = string.Concat(token.Substring(0, token.Length - leaf.Length), TailwindSpellingOf(leaf));
                return new SortKey(values, properties, count, candidate, leaf);
            }

            // The key of the class's second utility, which Tailwind emits under the same candidate. It goes ahead of the
            // first where nothing else tells them apart, as for a gap, whose property this order does not name.
            public SortKey? General()
            {
                if (StyleThemeClass.General(StyleArbitraryValueResolver.StripImportant(_leaf, out _)) is not { } general)
                {
                    return null;
                }
                var (properties, count) = PropertySortOf(general);
                return new SortKey(_values, properties, count, _candidate, general, general: true);
            }

            public int CompareTo(SortKey other)
            {
                var byValue = CompareValues(_values, other._values);
                if (byValue != 0)
                {
                    return byValue;
                }
                var byProperty = CompareProperties(_properties, other._properties);
                if (byProperty != 0)
                {
                    return byProperty;
                }
                var byCount = other._count.CompareTo(_count);
                if (byCount != 0)
                {
                    return byCount;
                }
                var byCandidate = StyleCandidateOrder.Compare(_candidate, other._candidate);
                return byCandidate != 0 ? byCandidate : other._general.CompareTo(_general);
            }

            private static int CompareValues(List<(long Rank, string Value)> a, List<(long Rank, string Value)> z)
            {
                var length = Math.Min(a.Count, z.Count);
                for (var i = 0; i < length; i++)
                {
                    var byRank = StyleLayerPriority.VariantSetOf(a[i].Rank)
                        .CompareTo(StyleLayerPriority.VariantSetOf(z[i].Rank));
                    if (byRank != 0)
                    {
                        return byRank;
                    }
                    var byValue = string.CompareOrdinal(a[i].Value, z[i].Value);
                    if (byValue != 0)
                    {
                        return byValue;
                    }
                }
                return a.Count.CompareTo(z.Count);
            }

            // The first index the two differ on decides, the lower first; a list that runs out reads as past
            // every index.
            private static int CompareProperties(List<int> a, List<int> z)
            {
                var offset = 0;
                while (offset < a.Count && offset < z.Count && a[offset] == z[offset])
                {
                    offset++;
                }
                var aIndex = offset < a.Count ? a[offset] : int.MaxValue;
                var zIndex = offset < z.Count ? z[offset] : int.MaxValue;
                return aIndex.CompareTo(zIndex);
            }
        }

        // Strips every variant off token, recording each one's family rank and value, and returns the utility
        // left under them.
        private static string PeelVariants(string token, List<(long Rank, string Value)> values)
        {
            var rest = token;
            while (true)
            {
                if (StyleVariantClass.TryParse(rest, out var kind, out var name, out var payload))
                {
                    values.Add((StyleLayerPriority.ForVariant(kind, name), ValueOf(kind, name)));
                }
                else if (StyleHasVariantClass.TryParse(rest, out var hasKind, out var className, out payload))
                {
                    values.Add((StyleLayerPriority.Has, HasArgumentOf(hasKind, className)));
                }
                else if (StyleAttributeVariantClass.TryParse(rest, out var ns, out var key, out var value, out payload))
                {
                    values.Add((StyleLayerPriority.AttributeOf(ns), value == null ? key ?? string.Empty : key + "=" + value));
                }
                else if (StyleStructuralVariantClass.TryParse(rest, out var structural, out _, out payload))
                {
                    values.Add((StyleStructuralVariantClass.PriorityOf(rest, structural), SelectorOf(rest, payload)));
                }
                else if (StyleSupportsVariantClass.TryParse(rest, out var property, out var query, out payload))
                {
                    values.Add((StyleLayerPriority.Supports, property + ":" + query));
                }
                else if (StyleChildVariantClass.TryParse(rest, out payload))
                {
                    values.Add((StyleLayerPriority.ChildVariant, string.Empty));
                }
                else
                {
                    return rest;
                }
                rest = payload ?? string.Empty;
            }
        }

        // What a variant's rules of one rank are compared by: a container query's place among the others, else the
        // relational name as written.
        private static string ValueOf(StyleVariantKind kind, string? name)
            => kind == StyleVariantKind.Container ? StyleContainerQuery.OrderKeyOf(name) : name ?? string.Empty;

        // has-[.x] before has-[:checked] before has-[:focus]: the arguments as written, compared as strings.
#pragma warning disable CS8524 // no discard arm: a new has- kind has to state its argument
        private static string HasArgumentOf(StyleHasKind kind, string? className) => kind switch
        {
            StyleHasKind.Class => "." + className,
            StyleHasKind.Checked => ":checked",
            StyleHasKind.Focus => ":focus",
        };
#pragma warning restore CS8524

        // The text of the variant in front of payload: an arbitrary [&:…]: selector compares by that text, and
        // a named structural token's spelling orders the same way among its own kind.
        private static string SelectorOf(string token, string? payload)
            => token.Substring(0, Math.Max(0, token.Length - (payload?.Length ?? 0) - 1));

        // The bundled classes whose name is Velvet's own, with the Tailwind utility each stands for: Tailwind orders by
        // the name it gives the utility, so rotate-n6 sorts as -rotate-6 and the duration names as the steps they equal.
        // InlineSheetOrderTests holds the values against the sheets.
        private static readonly (string Name, string Tailwind)[] s_spelledOtherwise =
        {
            ("duration-fast", "duration-100"),
            ("duration-normal", "duration-150"),
            ("duration-slow", "duration-200"),
        };

        private const string NegatedRotatePrefix = "rotate-n";

        // utility as Tailwind spells it, its important modifier kept where it stood; utility itself when its name is
        // Tailwind's own.
        private static string TailwindSpellingOf(string utility)
        {
            var core = StyleArbitraryValueResolver.StripImportant(utility, out var important);
            var spelled = SpelledOtherwise(core);
            if (spelled == null)
            {
                return utility;
            }
            if (!important)
            {
                return spelled;
            }
            return utility[0] == '!' ? string.Concat("!", spelled) : string.Concat(spelled, "!");
        }

        private static string? SpelledOtherwise(string core)
        {
            foreach (var (name, tailwind) in s_spelledOtherwise)
            {
                if (core == name)
                {
                    return tailwind;
                }
            }
            return core.StartsWith(NegatedRotatePrefix, StringComparison.Ordinal)
                ? string.Concat("-rotate-", core.Substring(NegatedRotatePrefix.Length))
                : null;
        }

        internal static int TailwindIndexOf(string property) => Array.IndexOf(s_tailwindPropertyOrder, property);

        // Two utilities written without a variant, ordered as Tailwind emits them: negative when a is emitted
        // first, which leaves a property they share to z.
        internal static int CompareUtilities(string a, string z) => SortKey.Of(a).CompareTo(SortKey.Of(z));

        // Two utilities written without a variant ordered by candidate name, where Tailwind's sort ends for two that
        // declare the same properties. StyleFamilyOrder asks it of the families a C# resolver reads, whose tokens
        // carry no longhand the sort key could count.
        internal static int CompareCandidates(string a, string z)
            => StyleCandidateOrder.Compare(TailwindSpellingOf(a), TailwindSpellingOf(z));

        private static int? ShorthandIndexOf(StyleLonghandSet set)
        {
            foreach (var (shorthandSet, index) in s_shorthandIndexes)
            {
                if (shorthandSet == set)
                {
                    return index;
                }
            }
            return null;
        }

        private static readonly int[] s_translateVariables = IndexesOf("--tw-translate-x", "--tw-translate-y");
        private static readonly int[] s_translateXVariable = IndexesOf("--tw-translate-x");
        private static readonly int[] s_translateYVariable = IndexesOf("--tw-translate-y");
        private static readonly int[] s_scaleVariables = IndexesOf("--tw-scale-x", "--tw-scale-y", "--tw-scale-z");
        private static readonly int[] s_scaleXVariable = IndexesOf("--tw-scale-x");
        private static readonly int[] s_scaleYVariable = IndexesOf("--tw-scale-y");
        private static readonly int[] s_gradientDeclarations = IndexesOf("background-image", "--tw-gradient-position");
        private static readonly int[] s_skewDeclarations = IndexesOf("--tw-skew-x", "--tw-skew-y", "transform");
        private static readonly int[] s_skewXDeclarations = IndexesOf("--tw-skew-x", "transform");
        private static readonly int[] s_skewYDeclarations = IndexesOf("--tw-skew-y", "transform");

#pragma warning disable CS8524 // no discard arm: a new axis has to state what it declares
        private static int[] SkewDeclarationsOf(SkewAxis axis) => axis switch
        {
            SkewAxis.Both => s_skewDeclarations,
            SkewAxis.X => s_skewXDeclarations,
            SkewAxis.Y => s_skewYDeclarations,
        };
#pragma warning restore CS8524

        private static int[] IndexesOf(params string[] properties) => Array.ConvertAll(properties, TailwindIndexOf);

        // The property-order indexes a translate or scale utility declares beside the property its longhand maps to,
        // and every one a skew declares, a skew mapping to no longhand. Tailwind orders two utilities by the first
        // index they differ on, then puts the one with more declarations first: scale-100, with its three variables,
        // ahead of scale-x-50 and scale-[.5]; skew-6 ahead of -skew-x-12, whose --tw-skew-x is followed by transform
        // rather than --tw-skew-y, and ahead of flex-row, whose flex-direction property-order.ts lists after
        // transform. StyleRuleOrderTests pins these against what Tailwind emits.
        private static int[] TransformVariablesOf(string core, bool inline, ArbitraryProperty property, StyleLonghandSet set)
        {
            if (StyleSkewClass.IsSkewClass(core))
            {
                return SkewDeclarationsOf(StyleSkewClass.AxisOf(core));
            }
            if (set.Contains(StyleLonghand.Scale))
            {
                return !inline || property == ArbitraryProperty.ScaleBoth ? s_scaleVariables
                    : property == ArbitraryProperty.ScaleX ? s_scaleXVariable
                    : property == ArbitraryProperty.ScaleY ? s_scaleYVariable
                    : Array.Empty<int>();
            }
            if (inline && set.Contains(StyleLonghand.Translate))
            {
                return property == ArbitraryProperty.TranslateX ? s_translateXVariable
                    : property == ArbitraryProperty.TranslateY ? s_translateYVariable
                    : s_translateVariables;
            }
            return Array.Empty<int>();
        }

        // A named size (text-lg) and a slash size (text-lg/7, text-[14px]/6) declare line-height beside font-size.
        private static bool DeclaresLineHeight(StyleLonghandSet set, bool inline, string core)
            => set.Contains(StyleLonghand.FontSize)
                && (!inline || StyleNamedTextSize.TryParseSlashFontSize(core, out _));

        // The Tailwind property-order indexes of what the utility writes, ascending, and how many declarations
        // Tailwind counts for it: its longhands, plus the line-height a named or slash text size also declares, and the
        // alpha variable a shadow size's /N declares (StyleShadowClass.DeclaresAlpha), except where a variable beside
        // the property adds to them (TransformVariablesOf).
        private static (List<int> Order, int Count) PropertySortOf(string utility)
        {
            var core = StyleArbitraryValueResolver.StripImportant(utility, out _);
            // A custom-property reader sorts as the utility it resolves to, whose property is known before its value.
            core = StyleCustomProperties.SortableOf(core) ?? core;
            if (StyleGradientClass.IsActivatorToken(core))
            {
                return (new List<int>(s_gradientDeclarations), StyleFamilyOrder.GradientDeclarationCount(core));
            }
            var inline = false;
            var property = default(ArbitraryProperty);
            StyleLonghandSet set;
            if (StyleArbitraryValueResolver.IsInlineResolved(core)
                && StyleArbitraryValueResolver.TryParseComposed(core, out var style))
            {
                inline = true;
                property = style.Property;
                set = StyleArbitraryLonghands.Of(property);
            }
            else
            {
                set = StyleUtilityProperties.TryGet(core, out var rule) ? rule.Properties : StyleLonghandSet.Empty;
            }
            if (StyleBackgroundImageResolver.IsImageToken(core))
            {
                set = StyleLonghandSet.Of(StyleLonghand.BackgroundImage);
            }
            if (core == GridUtility)
            {
                // Sorts as the display utility it stands for, not by the direction and wrap its rule also writes to
                // realise the display. StyleSheetTailwindOrderTests pins where flex, grid and hidden fall.
                set = StyleLonghandSet.Of(StyleLonghand.Display);
            }
            var order = new List<int>();
            var count = 0;
            if (DeclaresLineHeight(set, inline, core))
            {
                // MUTANT_SURVIVES(equivalent): without this index, count still puts named sizes before a lone
                // font-size. RuleOrderCascadeBoundaryTests pins the font-size-only sets and adjacent line-height index.
                order.Add(s_lineHeightIndex);
                count++;
            }
            for (var i = 0; i < s_longhands.Length; i++)
            {
                if (!set.Contains(s_longhands[i]))
                {
                    continue;
                }
                count++;
                // MUTANT_SURVIVES(equivalent): removing the duplicate-index check leaves the object-fit sets
                // equal to one another; comparisons with other sets resolve before the repeated index.
                // RuleOrderCascadeBoundaryTests pins these property sets and the index aliases.
                if (s_tailwindIndex[i] >= 0 && !order.Contains(s_tailwindIndex[i]))
                {
                    order.Add(s_tailwindIndex[i]);
                }
            }
            // Tailwind places a per-side color or a logical token by the property it declares, not by the
            // physical edges the longhands above name.
            var side = inline ? StyleBorderSideColor.SortPropertyOf(core) : null;
            if (side != null)
            {
                order.Clear();
                order.Add(Array.IndexOf(s_tailwindPropertyOrder, side));
            }
            else if (inline && StyleLogicalUtilities.SortPropertiesOf(core) is { } logical)
            {
                order.Clear();
                foreach (var name in logical)
                {
                    order.Add(Array.IndexOf(s_tailwindPropertyOrder, name));
                }
            }
            else if (ShorthandIndexOf(set) is { } shorthand)
            {
                order.Clear();
                order.Add(shorthand);
            }
            var variables = TransformVariablesOf(core, inline, property, set);
            count += variables.Length;
            order.AddRange(variables);
            if (StyleShadowClass.DeclaresAlpha(core))
            {
                count++;
            }
            order.Sort();
            return (order, count);
        }
    }
}
