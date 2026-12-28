using System;
using System.Collections.Generic;
using System.Text;

namespace Velvet
{
    // The class tokens StyleCustomProperties resolves on an element: a custom property declaration (`[--gap:12px]`),
    // an arbitrary property (`[width:var(--w)]`), a utility reading a custom property, through var() in a bracket
    // (`w-[calc(var(--w)*2)]`, `bg-red-500/[var(--a)]`) or through Tailwind v4's parenthesised shorthand
    // (`bg-(--brand)`, `text-(length:--size)`, `bg-red-500/(--a)`), and a shorthand utility holding more than one
    // value (`p-[1px_2px]`), which only the element can split into its sides, and a theme class (`bg-brand`), which
    // StyleThemeClass reads as the bracketed utility reading the theme variable.
    internal static class StyleCustomPropertyClass
    {
        // Tailwind's arbitrary properties written as the utility that writes the same property, with the type
        // hint that pins the utility to it: `[color:…]` is `text-[color:…]`, never the font size `text-` also
        // writes. A property absent here is not one Velvet can write from a class.
        private static readonly Dictionary<string, string> s_propertyUtilities = new(StringComparer.Ordinal)
        {
            ["width"] = "w-", ["height"] = "h-",
            ["min-width"] = "min-w-", ["min-height"] = "min-h-", ["max-width"] = "max-w-", ["max-height"] = "max-h-",
            ["flex-basis"] = "basis-", ["flex-grow"] = "grow-", ["flex-shrink"] = "shrink-",
            ["top"] = "top-", ["right"] = "right-", ["bottom"] = "bottom-", ["left"] = "left-", ["inset"] = "inset-",
            ["padding"] = "p-", ["padding-top"] = "pt-", ["padding-right"] = "pr-", ["padding-bottom"] = "pb-",
            ["padding-left"] = "pl-",
            ["margin"] = "m-", ["margin-top"] = "mt-", ["margin-right"] = "mr-", ["margin-bottom"] = "mb-",
            ["margin-left"] = "ml-",
            ["gap"] = "gap-", ["row-gap"] = "gap-y-", ["column-gap"] = "gap-x-",
            ["border-radius"] = "rounded-",
            ["border-width"] = "border-[length:", ["border-color"] = "border-[color:",
            ["background-color"] = "bg-[color:", ["color"] = "text-[color:", ["font-size"] = "text-[length:",
            ["font-weight"] = "font-[weight:", ["font-family"] = "font-[family-name:", ["line-height"] = "leading-",
            ["outline-color"] = "outline-[color:",
            ["letter-spacing"] = "tracking-", ["opacity"] = "opacity-", ["rotate"] = "rotate-",
            ["aspect-ratio"] = "aspect-", ["transition-duration"] = "duration-",
            ["transition-timing-function"] = "ease-",
        };

        // The shorthand utilities whose bracket may hold one value per side, with the utilities of those sides in
        // CSS's top, right, bottom, left order (corners from the top left for a radius; row then column for gap).
        // A border's are keyed with the hint that picks its width or its colour.
        private static readonly Dictionary<string, string[]> s_sides = new(StringComparer.Ordinal)
        {
            ["p-"] = new[] { "pt-", "pr-", "pb-", "pl-" },
            ["m-"] = new[] { "mt-", "mr-", "mb-", "ml-" },
            ["inset-"] = new[] { "top-", "right-", "bottom-", "left-" },
            ["rounded-"] = new[] { "rounded-tl-", "rounded-tr-", "rounded-br-", "rounded-bl-" },
            ["border-length"] = new[] { "border-t-", "border-r-", "border-b-", "border-l-" },
            ["border-color"] = new[] { "border-t-", "border-r-", "border-b-", "border-l-" },
            ["gap-"] = new[] { "gap-y-", "gap-x-" },
        };

        private static readonly Dictionary<string, string> s_normalized = new(StringComparer.Ordinal);

        // A token StyleCustomProperties owns rather than the class list or the arbitrary-value layers. The caller
        // has stripped the important bang and ruled out a variant.
        public static bool IsCustomPropertyToken(string core)
            => !string.IsNullOrEmpty(core)
                && (((core[0] == '[' || core.IndexOf('(') >= 0 || core.IndexOf('_') >= 0 || core.IndexOf("]/", StringComparison.Ordinal) >= 0)
                    && (IsArbitraryProperty(core, out _, out _) || Consumer(core) != null))
                || StyleThemeClass.Normalize(core) != null || StyleThemeClass.IsClearedBundled(core));

        // Whether StyleCustomProperties binds something for core: a token it owns, or a class a theme variable gives a
        // utility beside its own rule (StyleThemeClass.General), which stays on the class list.
        public static bool IsBound(string core)
            => !string.IsNullOrEmpty(core) && (IsCustomPropertyToken(core) || StyleThemeClass.General(core) != null);

        // Whether core, with its important bang removed, is a token Consumer reads. A reader names its custom property as
        // `var(` or as the parenthesised shorthand's `--`, so a token holding neither is none and costs no normalizing.
        internal static bool IsConsumer(string core)
            // MUTANT_SURVIVES(unreachable, boundary): both callers pass a class opening with `font-` or with a box-shadow root, so no core opens with `var(` or `--`. A core opening with `var(` reads none regardless, its parenthesis at index 3 following an `r`, which TryShorthandGroup refuses.
            => (core.IndexOf("var(", StringComparison.OrdinalIgnoreCase) >= 0
                    || core.IndexOf("--", StringComparison.Ordinal) >= 0)
                && Consumer(core) != null;

        // `[--name:value]`: the name as written and the value as Tailwind writes it into the declaration, with `_`
        // read as a space outside a var() name and a url().
        public static bool TryDeclaration(string core, out string name, out string value)
        {
            name = value = string.Empty;
            if (!IsArbitraryProperty(core, out var property, out var raw) || !property.StartsWith("--", StringComparison.Ordinal)
                || property.Length < 3)
            {
                return false;
            }
            name = property;
            value = Decode(raw);
            return true;
        }

        // Whether Consumer or IsCustomPropertyToken could answer for the core StripImportant hands on for className, asked
        // of className as written. The bracket, parenthesis or underscore both look for survives the bang's removal;
        // without one they read a theme class or a cleared bundled one, whose shape MayBeFamilyShapedAsWritten answers for
        // a class with no ':' (it reads past the last).
        internal static bool MayBeCustomPropertyClassAsWritten(string className)
            => className.IndexOfAny(s_readerChars) >= 0 || StyleThemeClass.MayBeFamilyShapedAsWritten(className);

        private static readonly char[] s_readerChars = { '[', '(', '_', ':' };

        // The utility a consumer token is read as: the token with each parenthesised var() shorthand written as
        // the bracket it stands for, or the utility an arbitrary property maps to. Null for any other token, and
        // for an arbitrary property Velvet has no utility for.
        public static string? Consumer(string core)
        {
            if (string.IsNullOrEmpty(core))
            {
                return null;
            }
            // MUTANT_SURVIVES(equivalent, boundary): a core opening with `(` reads nothing either way, since WithShorthandsExpanded refuses a parenthesis at index 0 and StyleThemeClass.Normalize refuses any core holding one.
            if (core[0] != '[' && core.IndexOf('(') < 0 && core.IndexOf('_') < 0 && core.IndexOf("]/", StringComparison.Ordinal) < 0)
            {
                return StyleThemeClass.Normalize(core);
            }
            if (s_normalized.TryGetValue(core, out var cached))
            {
                return cached;
            }
            // Only a consumer is kept, so a tree writing ever-new bracket values that read nothing grows nothing.
            var normalized = Normalize(core);
            if (normalized != null)
            {
                s_normalized[core] = normalized;
            }
            return normalized;
        }

        private static string? Normalize(string core)
        {
            if (IsArbitraryProperty(core, out var property, out var raw))
            {
                if (property.StartsWith("--", StringComparison.Ordinal)
                    || !s_propertyUtilities.TryGetValue(property, out var utility))
                {
                    return null;
                }
                return utility.EndsWith(":", StringComparison.Ordinal) ? utility + raw + "]" : utility + "[" + raw + "]";
            }
            var expanded = WithShorthandsExpanded(core);
            if (expanded == null)
            {
                return null;
            }
            var open = expanded.IndexOf('[');
            if (open < 2 || (expanded[open - 1] != '-' && expanded[open - 1] != '/') || !EndsInBracketOrNumericModifier(expanded))
            {
                return null;
            }
            var shape = UtilityShape.Of(expanded);
            // MUTANT_SURVIVES(equivalent, boundary): the character at `open` is the bracket, so `var(` cannot begin there.
            return expanded.IndexOf("var(", open, StringComparison.OrdinalIgnoreCase) > open || UnsetsLiteralStop(expanded)
                || (SidesOf(expanded, shape) != null && HoldsSeveralValues(expanded, shape))
                ? expanded
                : null;
        }

        // Whether utility closes with a bracket, or with the bracket and a numeric opacity modifier after it
        // (`shadow-[var(--x)]/50`), which only a utility Tailwind writes a rule for with one is read as having
        // (TakesOpacityModifier). The same class of any other utility is no class there and does nothing.
        private static bool EndsInBracketOrNumericModifier(string utility)
            => utility[utility.Length - 1] == ']'
                || (TryReadNumericModifier(utility, out var root, out var hint) && TakesOpacityModifier(root, hint));

        // The root and type hint of utility, a bracket closed by a numeric modifier.
        private static bool TryReadNumericModifier(string utility, out string root, out string? hint)
        {
            root = string.Empty;
            hint = null;
            var slash = utility.LastIndexOf('/');
            var open = utility.IndexOf('[');
            if (open < 2 || slash <= open + 1 || utility[slash - 1] != ']' || utility[open - 1] != '-')
            {
                // MUTANT_SURVIVES(equivalent, literal): the out values are then an empty root and no hint, and no caller reads that as a numeric modifier: TakesOpacityModifier finds the empty root neither a shadow root nor a colour root, RetypesColour requires a hint, and UnsetsLiteralStop requires a root of from, via or to.
                return false;
            }
            var number = utility.AsSpan(slash + 1);
            if (number.IsEmpty || !number.TrimStart("0123456789.".AsSpan()).IsEmpty)
            {
                return false;
            }
            root = utility.Substring(0, open - 1);
            StyleArbitraryValueResolver.TrySplitTypeHint(utility.AsSpan(open + 1, slash - open - 2), out hint, out _);
            return true;
        }

        // The roots Tailwind 4.3.3 writes a rule for an opacity modifier on that Velvet reads: those of a shadow under any
        // type hint, and those of a colour under a hint that is not a width's or a size's.
        private static readonly HashSet<string> s_shadowModifierRoots = new(StringComparer.Ordinal)
        {
            "shadow", "inset-shadow", "drop-shadow",
        };

        private static bool IsColourRoot(string root)
            => root is "caret" or "divide" || StyleColorValueParser.DefaultsToColour(root);

        private static bool TakesOpacityModifier(string root, string? hint)
            => s_shadowModifierRoots.Contains(root)
                || (IsColourRoot(root)
                    && !StyleColorValueParser.HintSelectsNonColour(StyleBorderSideColor.IsSideRoot(root) ? "border" : root, hint));

        // Whether utility is a colour utility's bracket reading a var() with an opacity modifier, typed as something other
        // than a colour or the utility's own width or size. Tailwind passes the var() through untyped, so whether it is a
        // colour is the value's to say, and the reader is read as a colour (a ring's, which discards the box-shadow where it
        // is none, are read as they are: StyleRingClass.ReadBoxShadowPart).
        internal static bool RetypesColour(string utility)
            // MUTANT_SURVIVES(equivalent, boundary): its only caller is the Consumer constructor, whose utility never opens with `var(`, as Normalize refuses a core that does.
            => utility.IndexOf("var(", StringComparison.OrdinalIgnoreCase) >= 0
                && TryReadNumericModifier(utility, out var root, out var hint) && hint != null && hint != "color"
                && !(root is "ring" or "ring-offset" or "inset-ring") && !s_shadowModifierRoots.Contains(root)
                && TakesOpacityModifier(root, hint);

        // Whether utility is a gradient stop's bracket typed as something else, with an opacity modifier, holding no
        // colour: a stop colour is a registered custom property, which a value that is no colour leaves at its initial
        // value, where a background, a border, an outline, a text colour, a caret and a divider drop the declaration with its class.
        internal static bool UnsetsLiteralStop(string utility)
            => TryReadNumericModifier(utility, out var root, out var hint) && root is "from" or "via" or "to"
                && hint != null && hint != "color" && !StyleColorValueParser.HintSelectsNonColour(root, hint)
                // MUTANT_SURVIVES(equivalent, boundary): root is the prefix of utility before its bracket, and the statement reaches this line only where it is `from`, `via` or `to`, so utility opens with one of them and `var(` is never found at index 0.
                && utility.IndexOf("var(", StringComparison.OrdinalIgnoreCase) < 0
                && StyleColorValueParser.RejectsAsColour(StyleArbitraryValueResolver.WithoutTypeHint(utility) is { } plain
                    ? plain.Substring(plain.IndexOf('[') + 1, plain.LastIndexOf('/') - plain.IndexOf('[') - 2)
                    : string.Empty);

        // `prefix-(--x)`, `prefix-(hint:--x)` and a modifier's `/(--x)`, each written as the bracket Tailwind reads
        // it as (`[var(--x)]`, `[hint:var(--x)]`). The token as it is when it holds none; null when a parenthesised
        // part outside a bracket is not one.
        private static string? WithShorthandsExpanded(string core)
        {
            StringBuilder? rewritten = null;
            var copied = 0;
            var brackets = 0;
            for (var i = 0; i < core.Length; i++)
            {
                var c = core[i];
                brackets += c == '[' ? 1 : c == ']' ? -1 : 0;
                if (c != '(' || brackets != 0)
                {
                    continue;
                }
                if (!TryShorthandGroup(core, i, out var close, out var hint, out var reference))
                {
                    return null;
                }
                rewritten ??= new StringBuilder(core.Length + 8);
                rewritten.Append(core, copied, i - copied).Append('[');
                if (hint != null)
                {
                    rewritten.Append(hint).Append(':');
                }
                rewritten.Append("var(").Append(reference).Append(")]");
                copied = close + 1;
                i = close;
            }
            return rewritten == null ? core : rewritten.Append(core, copied, core.Length - copied).ToString();
        }

        // The parenthesised group opening at open: `(--x)` or `(hint:--x)` after a `-`, and `(--x)` after a
        // modifier's `/`, which Tailwind reads without a hint. A fallback may hold parentheses of its own
        // (`(--x,calc(1px*2))`), so the group closes at the parenthesis matching open.
        private static bool TryShorthandGroup(string core, int open, out int close, out string? hint, out string reference)
        {
            hint = null;
            reference = string.Empty;
            close = StyleCustomProperties.MatchingClose(core, open, core.Length);
            if (open < 2 || (core[open - 1] != '-' && core[open - 1] != '/') || close < 0)
            {
                return false;
            }
            var inner = core.Substring(open + 1, close - open - 1);
            var hintEnd = 0;
            while (hintEnd < inner.Length && (inner[hintEnd] == '-' || (inner[hintEnd] >= 'a' && inner[hintEnd] <= 'z')))
            {
                hintEnd++;
            }
            hint = hintEnd > 0 && hintEnd < inner.Length && inner[hintEnd] == ':' ? inner.Substring(0, hintEnd) : null;
            reference = hint == null ? inner : inner.Substring(hintEnd + 1);
            return (hint == null || core[open - 1] == '-') && reference.StartsWith("--", StringComparison.Ordinal)
                && reference.Length > 2;
        }

        // The side utilities a shorthand utility splits into, or null for any other utility.
        internal static string[]? SidesOf(string utility, in UtilityShape shape)
        {
            if (shape.MainOpen < 0 || shape.HasModifier)
            {
                return null;
            }
            var prefix = utility.Substring(0, shape.MainOpen);
            if (prefix == "border-")
            {
                prefix = shape.Hint is "length" or "line-width" ? "border-length" : shape.Hint == "color" ? "border-color" : prefix;
            }
            return s_sides.TryGetValue(prefix, out var sides) ? sides : null;
        }

        // Whether the main bracket holds a space outside any parenthesis.
        private static bool HoldsSeveralValues(string utility, in UtilityShape shape)
        {
            var depth = 0;
            var several = false;
            for (var i = shape.BodyStart; i < shape.MainClose && !several; i++)
            {
                depth += utility[i] == '(' ? 1 : utility[i] == ')' ? -1 : 0;
                several = depth == 0 && utility[i] == '_' && utility[i - 1] != '\\';
            }
            return several;
        }

        // `[property:value]`, the property a run of lower-case letters and hyphens or a custom property name, and
        // a value left after it.
        private static bool IsArbitraryProperty(string core, out string property, out string value)
        {
            property = value = string.Empty;
            if (core.Length < 5 || core[0] != '[' || core[core.Length - 1] != ']')
            {
                return false;
            }
            var colon = core.IndexOf(':');
            if (colon < 2 || colon > core.Length - 3)
            {
                return false;
            }
            var custom = core[1] == '-' && core[2] == '-';
            for (var i = 1; i < colon; i++)
            {
                var c = core[i];
                var allowed = c == '-' || (c >= 'a' && c <= 'z')
                    || (custom && ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_'));
                if (!allowed)
                {
                    return false;
                }
            }
            property = core.Substring(1, colon - 1);
            value = core.Substring(colon + 1, core.Length - colon - 2);
            return value.Trim('_', ' ').Length > 0;
        }

        // Tailwind's reading of a bracket: `\_` is an underscore and `_` a space, except in a var() name and inside
        // a url(), which keep theirs.
        internal static string Decode(string encoded)
        {
            if (encoded.IndexOf('_') < 0)
            {
                return encoded;
            }
            var decoded = new StringBuilder(encoded.Length);
            var keepUntil = -1;
            for (var i = 0; i < encoded.Length; i++)
            {
                if (i > keepUntil && OpensAt(encoded, i, "var(--"))
                {
                    keepUntil = IndexOfAny(encoded, i + 4, ",)");
                }
                else if (i > keepUntil && OpensAt(encoded, i, "url("))
                {
                    keepUntil = IndexOfAny(encoded, i + 4, ")");
                }
                var c = encoded[i];
                if (c == '\\' && i + 1 < encoded.Length && encoded[i + 1] == '_')
                {
                    decoded.Append('_');
                    i++;
                }
                else
                {
                    decoded.Append(c == '_' && i > keepUntil ? ' ' : c);
                }
            }
            return decoded.ToString();
        }

        private static bool OpensAt(string text, int at, string opening)
            => string.CompareOrdinal(text, at, opening, 0, opening.Length) == 0;

        private static int IndexOfAny(string text, int from, string set)
        {
            var at = text.IndexOfAny(set.ToCharArray(), from);
            return at < 0 ? text.Length : at;
        }
    }

    // Where a bracketed utility's parts sit: the bracket holding its value, the type hint opening that bracket, and
    // whether a modifier follows the value (`bg-[…]/50`) or is the only bracket (`bg-red-500/[…]`).
    internal readonly struct UtilityShape
    {
        // The value's bracket, opened after the utility's `-`, and the bracket closing it; -1 when the value is
        // not bracketed.
        public readonly int MainOpen;
        public readonly int MainClose;
        public readonly string? Hint;
        // Where the value starts, after the hint.
        public readonly int BodyStart;
        public readonly bool HasModifier;

        private UtilityShape(int mainOpen, int mainClose, string? hint, int bodyStart, bool hasModifier)
        {
            MainOpen = mainOpen;
            MainClose = mainClose;
            Hint = hint;
            BodyStart = bodyStart;
            HasModifier = hasModifier;
        }

        public static UtilityShape Of(string utility)
        {
            var open = utility.IndexOf('[');
            if (open < 1 || utility[open - 1] != '-')
            {
                return new UtilityShape(-1, -1, null, -1, true);
            }
            var depth = 0;
            var close = open;
            for (; close < utility.Length; close++)
            {
                depth += utility[close] == '[' ? 1 : utility[close] == ']' ? -1 : 0;
                if (depth == 0)
                {
                    break;
                }
            }
            if (close >= utility.Length)
            {
                return new UtilityShape(-1, -1, null, -1, true);
            }
            StyleArbitraryValueResolver.TrySplitTypeHint(utility.AsSpan(open + 1, close - open - 1), out var hint, out _);
            return new UtilityShape(open, close, hint, open + 1 + (hint == null ? 0 : hint.Length + 1),
                close < utility.Length - 1);
        }
    }
}
