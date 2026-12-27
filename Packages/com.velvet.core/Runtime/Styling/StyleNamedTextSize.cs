using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Tailwind's text-<size> scale: each size is paired with the line height its --text-<size>--line-height
    // declares. The font size itself is _tokens.uss's and the .text-<size> rules write it; the pixel sizes
    // here serve the text-<size>/<leading> form, which has no rule to carry them. NamedTextSizeSheetTests
    // fails when the sizes or their order stop matching the sheets.
    internal static class StyleNamedTextSize
    {
        private const string Prefix = "text-";

        // The rank of a slash token, above every named size: its font size is inline, which outranks the
        // .text-<size> rules.
        public const int SlashRank = 1000;

        // Line heights are the em multipliers Tailwind spells as calc(<rem> / <font-size rem>).
        private readonly struct SizeEntry
        {
            public readonly string Name;
            public readonly float FontSizePx;
            public readonly float LineHeightEm;

            public SizeEntry(string name, float fontSizePx, float lineHeightEm)
            {
                Name = name;
                FontSizePx = fontSizePx;
                LineHeightEm = lineHeightEm;
            }
        }

        private static readonly SizeEntry[] s_sizes =
        {
            new("xs", 12f, 1f / 0.75f),
            new("sm", 14f, 1.25f / 0.875f),
            new("base", 16f, 1.5f / 1f),
            new("lg", 18f, 1.75f / 1.125f),
            new("xl", 20f, 1.75f / 1.25f),
            new("2xl", 24f, 2f / 1.5f),
            new("3xl", 30f, 2.25f / 1.875f),
            new("4xl", 36f, 2.5f / 2.25f),
            new("5xl", 48f, 1f),
            new("6xl", 60f, 1f),
            new("7xl", 72f, 1f),
            new("8xl", 96f, 1f),
            new("9xl", 128f, 1f),
        };

        // The place of each size's rule in _typography.uss, where the later rule wins the font size. The sheet
        // declares them in Tailwind's order, so the sizes sorted by StyleCandidateOrder; NamedTextSizeSheetTests
        // reads the sheet against these ranks.
        private static readonly int[] s_ranks = RankInTailwindOrder();

        private static int[] RankInTailwindOrder()
        {
            var ascending = new int[s_sizes.Length];
            for (var i = 0; i < ascending.Length; i++)
            {
                ascending[i] = i;
            }
            Array.Sort(ascending, (a, z) => StyleCandidateOrder.Compare(s_sizes[a].Name, s_sizes[z].Name));
            var ranks = new int[ascending.Length];
            for (var rank = 0; rank < ascending.Length; rank++)
            {
                ranks[ascending[rank]] = rank;
            }
            return ranks;
        }

        // The pair of every named size, for the cache of their formatted tags.
        public static IEnumerable<LeadingValue> PairedLineHeights()
        {
            foreach (var entry in s_sizes)
            {
                yield return new LeadingValue(LeadingUnit.Em, entry.LineHeightEm);
            }
        }

        // The line height a text-<size>, text-<size>/<leading> or text-[<length>]/<leading> token sets, and its
        // rank among the size tokens of one element (the highest rank is the one whose font size shows). The
        // slash form's leading reads as the leading-* utility of the same suffix (text-sm/6 == leading-6), short of what
        // StyleThemeClass.SlashLeading leaves out, and a suffix that is no leading-* value leaves the token
        // unrecognised. A bracket size alone pairs nothing.
        public static bool TryParseLineHeight(string core, out LeadingValue lineHeight, out int rank)
        {
            lineHeight = default;
            var read = TryRead(core, out _, out var pairedEm, out rank, out var suffixAt);
            if (suffixAt == -1 && TryThemedLineHeight(core, out lineHeight))
            {
                // A size a sheet declares sets its font size inline, as the slash form does.
                rank = read ? rank : SlashRank;
                return true;
            }
            if (!read)
            {
                return false;
            }
            if (suffixAt == -1)
            {
                lineHeight = new LeadingValue(LeadingUnit.Em, pairedEm);
                return true;
            }
            rank = SlashRank;
            return TryParseSlashLeading(core.Substring(suffixAt), out lineHeight);
        }

        // A theme variable is read on the element in hand. A caller asking only whether the token is a text size holds
        // none, and gets true with no line height; one that resolves to nothing there is the property's unset value.
        private static bool TryParseSlashLeading(string suffix, out LeadingValue lineHeight)
        {
            lineHeight = default;
            // leading-px is a utility of its own rather than a value of the scale the slash reads.
            if (suffix == "px")
            {
                return false;
            }
            if (StyleThemeClass.SlashLeading(suffix, out var cleared) is not { } themed)
            {
                return !cleared && StyleTextEffectClass.TryParseLeading("leading-" + suffix, out lineHeight);
            }
            if (!ReadsVariable(themed))
            {
                return StyleTextEffectClass.TryParseLeading(themed, out lineHeight);
            }
            if (StyleThemeTokens.Element is not { } element)
            {
                return true;
            }
            var resolved = StyleCustomProperties.ResolveUtility(StyleThemeTokens.ContextOf(element), element, themed);
            return StyleTextEffectClass.TryParseLeading(resolved.Length == 1 ? resolved[0] : "leading-[unset]", out lineHeight);
        }

        private static bool ReadsVariable(string utility) => utility.IndexOf("var(", StringComparison.Ordinal) >= 0;

        // The line height a sheet's `--text-<name>--line-height` gives text-<name>: for a size it declares as
        // `--text-<name>`, and for a built-in whose pairing it redeclares.
        private static bool TryThemedLineHeight(string core, out LeadingValue lineHeight)
        {
            lineHeight = default;
            if (core == null || !core.StartsWith(Prefix, StringComparison.Ordinal) || core.IndexOf('/') >= 0
                || core.IndexOf('[') >= 0 || StyleThemeTokens.Current is not { } scope)
            {
                return false;
            }
            if (!scope.LineHeightClasses.Contains(core))
            {
                return false;
            }
            var name = core.Substring(Prefix.Length);
            if (!scope.TryGetText("--text-" + name + "--line-height", out var text)
                || !(scope.Project.Contains("--text-" + name) || IsBuiltIn(name)))
            {
                return false;
            }
            text = text.Trim();
            if (float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ratio))
            {
                lineHeight = new LeadingValue(LeadingUnit.Em, ratio);
                return true;
            }
            if (!StyleArbitraryValueResolver.TryParseArbitraryPixels(("[" + text + "]").AsSpan(), out var px))
            {
                return false;
            }
            lineHeight = new LeadingValue(LeadingUnit.Pixel, px);
            return true;
        }

        // Whether core is a text size whose line height a sheet declares, or whose slash reads a theme variable, so what
        // the line height reads from the cascade is worth following once the element's variables are known.
        internal static bool HasThemedLineHeight(string core)
        {
            if (core == null || !core.StartsWith(Prefix, StringComparison.Ordinal) || StyleThemeTokens.Current is not { } scope)
            {
                return false;
            }
            return core.IndexOf('/') < 0
                ? scope.LineHeightClasses.Contains(core)
                : TryRead(core, out _, out _, out _, out var suffixAt)
                    && StyleThemeClass.SlashLeading(core.Substring(suffixAt), out _) is { } themed && ReadsVariable(themed);
        }

        private const string LineHeightVariable = "--" + Prefix;
        private const string LineHeightSuffix = "--line-height";

        // The text-<name> class whose line height a `--text-<name>--line-height` variable declares, null for any other
        // variable. A scope keeps these so a reader asks by the class rather than building the variable's name per read,
        // which ThemeTokenLineHeightLookupTests pins.
        internal static string? LineHeightClassOf(string variable)
            => variable.Length >= LineHeightVariable.Length + LineHeightSuffix.Length
                && variable.StartsWith(LineHeightVariable, StringComparison.Ordinal)
                // MUTANT_SURVIVES(equivalent, clause removed): Refresh hands this only names Values holds, and ReadDeclaration lets a --text- name into Values only where it ends in --line-height.
                && variable.EndsWith(LineHeightSuffix, StringComparison.Ordinal)
                    ? string.Concat(Prefix, variable.Substring(LineHeightVariable.Length,
                        variable.Length - LineHeightVariable.Length - LineHeightSuffix.Length))
                    : null;

        private static bool IsBuiltIn(string name)
        {
            foreach (var entry in s_sizes)
            {
                if (entry.Name == name)
                {
                    return true;
                }
            }
            return false;
        }

        // The font size of a slash token, the form no USS rule writes.
        public static bool TryParseSlashFontSize(string core, out ArbitraryStyle fontSize)
        {
            fontSize = default;
            if (!TryRead(core, out var size, out _, out _, out var suffixAt) || suffixAt == -1)
            {
                return false;
            }
            if (!TryParseSlashLeading(core.Substring(suffixAt), out _))
            {
                return false;
            }
            fontSize = size;
            return true;
        }

        // Reads the size part of a token: a named size (its font size, paired line height and rank, with an
        // optional /<suffix>) or a bracket size, which only counts with a suffix. suffixAt is where the suffix
        // starts, or -1 when the token has none.
        private static bool TryRead(string core, out ArbitraryStyle size, out float pairedEm, out int rank,
            out int suffixAt)
        {
            size = default;
            pairedEm = 0f;
            rank = -1;
            suffixAt = -1;
            if (core == null || !core.StartsWith(Prefix, StringComparison.Ordinal))
            {
                return false;
            }
            if (core.StartsWith("text-[", StringComparison.Ordinal))
            {
                var close = core.IndexOf("]/", StringComparison.Ordinal);
                if (close == -1)
                {
                    return false;
                }
                var sizeText = core.Substring(0, close + 1);
                if (!StyleArbitraryValueResolver.TryParse(sizeText, out size) || size.Property != ArbitraryProperty.FontSize)
                {
                    return false;
                }
                suffixAt = close + 2;
                return true;
            }
            var slash = core.IndexOf('/');
            var nameLength = (slash == -1 ? core.Length : slash) - Prefix.Length;
            for (var i = 0; i < s_sizes.Length; i++)
            {
                var entry = s_sizes[i];
                if (entry.Name.Length != nameLength
                    || string.CompareOrdinal(core, Prefix.Length, entry.Name, 0, nameLength) != 0)
                {
                    continue;
                }
                size = new ArbitraryStyle(ArbitraryProperty.FontSize, entry.FontSizePx, LengthUnit.Pixel);
                pairedEm = entry.LineHeightEm;
                rank = s_ranks[i];
                suffixAt = slash == -1 ? -1 : slash + 1;
                return true;
            }
            return false;
        }
    }
}
