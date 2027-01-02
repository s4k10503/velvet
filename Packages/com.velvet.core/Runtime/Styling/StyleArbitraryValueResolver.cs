using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{

    // Parses utility-class arbitrary-value syntax (e.g. h-[15%], min-w-[60px], -mt-[20px],
    // text-[#fff], bg-[#1e1e1e]) and applies the result as an inline style. Resolved to inline (not USS
    // classes) because an arbitrary bracket value is unbounded — there is no USS selector that could be
    // pre-declared for it. text-[...] is overloaded: a color value sets the text color, otherwise the
    // value is a font size. bg-[#color] sets the background color (the bg-[addr:...] image
    // form is handled by StyleBackgroundImageResolver).
    internal static class StyleArbitraryValueResolver
    {
        // Strips the important modifier and reports whether it was present: a leading '!' on a utility without a
        // variant (!bg-red-500), one after the variants (hover:!bg-red-500) or a trailing '!' (bg-red-500!). The
        // bare core is returned so the caller routes it normally; when important, the caller elevates the
        // (inline-resolvable) utility to the Important
        // layer so it wins conflicts. A class-only utility (no inline form) cannot be elevated in UI Toolkit,
        // so its '!' is accepted but inert. Returns the input unchanged when no modifier is present.
        //
        // Scope: this is wired into the per-class dispatch (USS-class + inline-layer utilities). Of the
        // array-scanned subsystem utilities, the font, text-effect, z-*, gap-* and divide-* families strip
        // the bang themselves and let an important token win over the element's plain ones
        // (StyleFontClass.TryExtract, StyleTextEffectClass.Parse, StyleZIndexClass.TryExtract,
        // StyleGridClass.ExtractGaps, StyleDivideClass.TryExtract).
        public static string StripImportant(string className, out bool important)
        {
            important = false;
            if (string.IsNullOrEmpty(className))
            {
                return className;
            }

            var bangAtAnEnd = className[0] == '!' || className[className.Length - 1] == '!';
            if (!bangAtAnEnd && className.IndexOf(":!", StringComparison.Ordinal) < 0)
            {
                return className;
            }
            if (s_importantCores.TryGetValue(className, out var known))
            {
                important = true;
                return known;
            }

            var bang = bangAtAnEnd ? BangAtAnEnd(className) : BangBehindVariants(className);
            if (bang < 0)
            {
                return className;
            }
            important = true;
            var core = className.Remove(bang, 1);
            if (s_importantCores.Count >= MaxImportantCores)
            {
                s_importantCores.Clear();
            }
            s_importantCores.Add(className, core);
            return core;
        }

        // The cores StripImportant has cut, by the token as written: several readers of one patch strip the same
        // tokens, and a core depends on nothing but its token's text. Emptied when full, so a stream of distinct
        // tokens neither grows it without limit nor keeps the tokens in use from being held again.
        private const int MaxImportantCores = 1024;

        private static readonly Dictionary<string, string> s_importantCores = new(StringComparer.Ordinal);

        // Where the bang ImportantCore leaves out stands, or -1 where it leaves the token whole.
        private static int BangAtAnEnd(string className)
        {
            if (ImportantCore(className.AsSpan()).Length == className.Length)
            {
                return -1;
            }
            return className[0] == '!' ? 0 : className.Length - 1;
        }

        // Tailwind's spelling behind variants (hover:!w-4), whose bang opens the utility after the last variant; -1
        // where none stands there. An empty last variant (:!w-4) names no variant, so Tailwind generates no rule for
        // the token either.
        private static int BangBehindVariants(string className)
        {
            var variants = StyleSpacingPrecedence.VariantsLength(className);
            return variants > 1 && variants < className.Length && className[variants] == '!'
                && className[variants - 2] != ':'
                ? variants
                : -1;
        }

        // StripImportant's core without the copy, for a reader comparing it against names and prefixes holding no
        // colon. Where StripImportant removes a bang from behind variants (hover:!w-4), no slice of the token is the
        // core, so the token comes back as written: both open with the same variants, which leaves neither equal to
        // such a name and each opening with such a prefix exactly when those variants do.
        internal static ReadOnlySpan<char> ImportantCore(ReadOnlySpan<char> className)
        {
            if (className.Length == 0)
            {
                return className;
            }
            if (className[0] == '!')
            {
                // Ahead of variants (!hover:w-4) the bang makes a candidate Tailwind generates no rule for, so the
                // token is left whole and not important.
                return StyleSpacingPrecedence.VariantsLength(className) > 0 ? className : className.Slice(1);
            }
            return className[className.Length - 1] == '!' ? className.Slice(0, className.Length - 1) : className;
        }

        // True when a class token encodes an inline value (resolved to inline style) rather than a plain
        // USS class: a bracketed arbitrary value (w-[120px]), the color-opacity modifier (bg-black/50),
        // or a static-scale name a USS selector cannot spell (-mt-2, translate-x-1/2). Plain classes — the
        // overwhelming majority — are added to the USS class list verbatim and skip the resolvers. The
        // caller strips the important bang first; an empty token resolves to false.
        public static bool IsInlineResolved(string core)
        {
            if (s_plainClasses.Contains(core))
            {
                return false;
            }
            if (core.IndexOf('[') >= 0 || StyleColorValueParser.HasColorOpacityModifier(core) || MayBeStaticScale(core)
                || StyleColorValueParser.IsColourKeywordUtility(core))
            {
                return true;
            }
            if (s_plainClasses.Count < MaxPlainClasses)
            {
                s_plainClasses.Add(core);
            }
            return false;
        }

        // The tokens IsInlineResolved has answered false for: the same token reaches it on every element that carries
        // it, and MayBeStaticScale is a run of prefix scans. Bounded so a stream of distinct tokens cannot grow it
        // without limit; past the bound a token is answered by the scans as before.
        private const int MaxPlainClasses = 4096;

        private static readonly HashSet<string> s_plainClasses = new(StringComparer.Ordinal);

        // TryParse for a token that becomes a layer: a logical radius takes the property of its own that Tailwind's
        // order ranks it by (StyleLogicalUtilities.AsLayer), where TryParse reads it as the physical property it
        // resolves to. Every other token is as TryParse leaves it.
        internal static bool TryParseLayer(string className, out ArbitraryStyle result)
        {
            if (!TryParseComposed(className, out result))
            {
                return false;
            }
            result = StyleLogicalUtilities.AsLayer(className, in result);
            return true;
        }

        // TryParseLayer for a reader that orders tokens without applying them (StyleInlineSheetOrder, StyleFamilyOrder):
        // a filter-[name] naming nothing registered stays unwarned, for the pass that applies the token to report.
        internal static bool TryParseLayerQuietly(string className, out ArbitraryStyle result)
        {
            var was = StyleFilterValueParser.QuietUnregistered;
            StyleFilterValueParser.QuietUnregistered = true;
            try
            {
                return TryParseLayer(className, out result);
            }
            finally
            {
                StyleFilterValueParser.QuietUnregistered = was;
            }
        }

        // TryParse, where a value the browser rejects in a family Tailwind composes through one declaration is a
        // layer of its own (ArbitraryStyle.Rejected) rather than no layer: it has to hold the property at its rank,
        // as the rejected value does in the browser, for the family's composer to see it.
        internal static bool TryParseComposed(string className, out ArbitraryStyle result)
        {
            if (StyleCompositeRejection.TryReadRejected(className, out var property))
            {
                result = ArbitraryStyle.RejectedIn(property);
                return true;
            }
            return TryParse(className, out result);
        }

        // Parses using IndexOf + string operations rather than regex — a per-class hot path.
        public static bool TryParse(string className, out ArbitraryStyle result)
        {
            result = default;
            if (className == null)
            {
                return false;
            }

            if (StyleBorderSideColor.TryParse(className, out result)
                || StyleLogicalUtilities.TryParse(className, out result)
                || StyleColorValueParser.TryParseColourKeywordUtility(className, out result))
            {
                return true;
            }

            // Color opacity modifier: {bg|text|border}-<color>/<N> applies alpha N% to the resolved base
            // color (bg-red-500/50, text-black/75, border-white/10, bg-[#fff]/50). Detected before the
            // bracket parsing below because the palette form carries no '[' at all. A leading '-' never
            // applies to a color, so the negated form is skipped.
            if (className.Length > 0 && className[0] != '-'
                && StyleColorValueParser.TryParseColorOpacityModifier(className, out result))
            {
                return true;
            }

            // text-<size>/<leading> and text-[<length>]/<leading> set the font-size here because no USS rule can spell the suffix;
            // StyleTextEffectClass reads the same token for its line height.
            if (StyleNamedTextSize.TryParseSlashFontSize(className, out result))
            {
                return true;
            }

            // The drop-shadow family takes a modifier after its bracket, which the bracket path below rejects.
            if (StyleFilterValueParser.TryParseDropShadow(className, out result))
            {
                return true;
            }

            var negate = className.Length > 0 && className[0] == '-';
            var offset = negate ? 1 : 0;

            // Non-bracket static-scale names that have no USS class (-mt-2, -rotate-6,
            // translate-x-1/2, -translate-x-6) resolve to the same property machinery as the bracket forms.
            // Named filter presets (blur-sm, contrast-125, hue-rotate-90, ...) are non-bracket too, parsed first.
            if (className.IndexOf('[') < 0)
            {
                return TryParsePreset(className, out result);
            }

            var bracketStart = className.IndexOf('[', offset);
            if (bracketStart < offset + 2)
            {
                return false; // prefix is at least 2 chars (e.g. "h-").
            }

            if (className.Length < bracketStart + 2 || className[className.Length - 1] != ']')
            {
                return false;
            }

            var prefix = className.Substring(offset, bracketStart - offset);

            // Zero-alloc via Span.
            var valueSpan = className.AsSpan(bracketStart + 1, className.Length - bracketStart - 2);
            if (valueSpan.Length == 0)
            {
                return false;
            }

            // filter-[name:args] and bg-[addr:key] are Velvet's own colon forms, not type hints.
            string? hint = null;
            var ownColon = prefix == "filter-" || (prefix == "bg-" && valueSpan.StartsWith("addr:".AsSpan(), StringComparison.Ordinal));
            if (!ownColon && !TrySplitTypeHint(valueSpan, out hint, out valueSpan))
            {
                return false;
            }

            return TryParseBracketValue(prefix, valueSpan, negate, hint, out result);
        }

        // Tailwind's type hint: a run of a-z and '-' closed by ':' at the start of a bracket (`[length:2PX]`). It
        // replaces the type tests of a utility that has them and is dropped by every other, which writes the value
        // after it. An empty run is no hint and the value after the colon is kept (`[:10px]`). False when no value
        // is left, which Tailwind reads as no utility.
        internal static bool TrySplitTypeHint(ReadOnlySpan<char> inner, out string? hint, out ReadOnlySpan<char> value)
        {
            hint = null;
            value = inner;
            for (var i = 0; i < inner.Length; i++)
            {
                var c = inner[i];
                if (c == ':')
                {
                    hint = i > 0 ? inner.Slice(0, i).ToString() : null;
                    value = inner.Slice(i + 1);
                    return !value.Trim("_ ".AsSpan()).IsEmpty;
                }
                if (c != '-' && (c < 'a' || c > 'z'))
                {
                    break;
                }
            }
            return true;
        }

        // The type hint in a class's bracket, or null when it has none.
        internal static string? TypeHintOf(string cls)
        {
            var open = cls.IndexOf('[');
            var close = cls.LastIndexOf(']');
            return open >= 0 && close > open && TrySplitTypeHint(cls.AsSpan(open + 1, close - open - 1), out var hint, out _)
                ? hint
                : null;
        }

        // WithoutTypeHint as a Try: false where the hint is malformed. The drop keeps the class through its first '[' and
        // from its last ']' on, so a parser can test its family's prefix before it. It can allocate where the bracket opens
        // with a run TrySplitTypeHint reads up to a ':', and does for the empty run of the variant has-[:checked]:.
        internal static bool TryDropTypeHint(string cls, out string plain)
        {
            var dropped = WithoutTypeHint(cls);
            plain = dropped ?? cls;
            return dropped != null;
        }

        // A class whose bracket is written through by Tailwind, with its type hint dropped: `gap-[length:8px]` is
        // `gap-[8px]`. Null when the hint is malformed, which Tailwind reads as no utility.
        internal static string? WithoutTypeHint(string cls)
        {
            var open = cls.IndexOf('[');
            var close = cls.LastIndexOf(']');
            if (open < 0 || close <= open)
            {
                return cls;
            }
            if (!TrySplitTypeHint(cls.AsSpan(open + 1, close - open - 1), out var hint, out var value))
            {
                return null;
            }
            return value.Length == close - open - 1 ? cls : string.Concat(cls.Substring(0, open + 1), value.ToString(), cls.Substring(close));
        }

        private static bool TryParseBracketValue(
            string prefix, ReadOnlySpan<char> valueSpan, bool negate, string? hint, out ArbitraryStyle result)
        {
            result = default;

            // ease-[<easing function>] (transition-timing-function) is a curve, not a length.
            if (!negate && prefix == "ease-")
            {
                if (StyleEaseCurve.TryParse(valueSpan, out var function))
                {
                    var (v1, v2, v3, v4) = function.ToLayer();
                    result = new ArbitraryStyle(ArbitraryProperty.TransitionTimingFunction, v1, v2, v3, v4);
                    return true;
                }
                return false;
            }

            // duration-[<time>] (transition-duration) carries a TIME value, not a length, so it is parsed here
            // before the generic length path and applied out-of-band (a StyleList<TimeValue>, like the filter list).
            if (!negate && prefix == "duration-")
            {
                if (TryParseDurationSeconds(valueSpan, out var seconds))
                {
                    result = new ArbitraryStyle(ArbitraryProperty.TransitionDuration, seconds, LengthUnit.Pixel);
                    return true;
                }
                return false;
            }

            {
                var position = StyleBackgroundPositionValueParser.TryParseBackgroundShorthandBracket(
                    prefix, valueSpan, negate, hint, out result);
                if (position.HasValue) return position.Value;
            }

            // Color-capable prefixes (text-/bg-/border-): a non-null result is returned as-is; null means
            // not claimed as a color → fall through to the length-based path (text-/border- with a non-color
            // value). bg- is color-only, so a non-color bg- value rejects (false) and the call site falls
            // through to StyleBackgroundImageResolver.
            {
                var color = StyleColorValueParser.TryParseColorPrefix(prefix, valueSpan, negate, hint, out result);
                if (color.HasValue) return color.Value;
            }

            // StyleTransformValueParser owns which prefixes it claims and why; they resolve before the
            // length path so it can answer for them.
            {
                var transform = StyleTransformValueParser.TryParseTransformValue(prefix, valueSpan, negate, out result);
                if (transform.HasValue) return transform.Value;
            }

            // aspect-[w/h] (or a bare decimal) — a ratio, not a length. A negative ratio is meaningless and
            // a zero denominator is rejected so the class falls through as unrecognized.
            if (!negate && prefix == "aspect-")
            {
                if (!TryParseRatio(valueSpan, out var ratio))
                {
                    return false;
                }
                result = new ArbitraryStyle(ArbitraryProperty.AspectRatio, ratio, LengthUnit.Pixel);
                return true;
            }

            // Filter functions (blur / grayscale / invert / sepia / contrast / hue-rotate / brightness /
            // saturate), routed here (not through TryGetProperty) so all filter-* utilities share the one
            // compose-and-apply path (ApplyCombinedFilter writes a single list).
            {
                var filter = StyleFilterValueParser.TryParseFilterValue(prefix, valueSpan, negate, out result);
                if (filter.HasValue) return filter.Value;
            }

            // filter-[name:args] resolves a VelvetFilters-registered custom filter; it shares the same
            // ApplyCombinedFilter compose-and-apply path as the built-ins above, appended after them.
            {
                var custom = StyleFilterValueParser.TryParseCustomFilter(prefix, valueSpan, negate, out result);
                if (custom.HasValue) return custom.Value;
            }

            {
                var slice = TryParseSliceValue(prefix, valueSpan, negate, out result);
                if (slice.HasValue) return slice.Value;
            }

            {
                var position = StyleBackgroundPositionValueParser.TryParseBackgroundPositionValue(
                    prefix, valueSpan, negate, out result);
                if (position.HasValue) return position.Value;
            }

            return TryParseLengthBracket(prefix, valueSpan, negate, hint, out result);
        }

        private static bool TryParseLengthBracket(
            string prefix, ReadOnlySpan<char> valueSpan, bool negate, string? hint, out ArbitraryStyle result)
        {
            result = default;
            if (!TryGetProperty(prefix, out var property)
                || !TailwindReadsAsLength(property, valueSpan, hint))
            {
                return false;
            }

            if (TryParseKeywordLength(property, valueSpan, negate, out result))
            {
                return true;
            }

            if (!negate && valueSpan.SequenceEqual("auto".AsSpan()) && TakesAuto(property))
            {
                result = ArbitraryStyle.AutoLength(property);
                return true;
            }

            if (!TryParseValue(valueSpan, out var value, out var unit))
            {
                return TryParseRelativeLength(property, valueSpan, negate, out result);
            }

            // A font size or a letter spacing in percent is a multiple of a font size, so it is measured as an em
            // is (RelativeLengthPanelTests holds the measured result) rather than written as a percent length.
            if (IsPercentOfFont(property, unit))
            {
                return TryParseRelativeLength(property, valueSpan, negate, out result);
            }

            // FloatSetters write a StyleFloat, which carries no unit, and none of their longhands takes a
            // percentage in CSS.
            if (unit == LengthUnit.Percent && FloatSetters.ContainsKey(property))
            {
                return false;
            }

            // CSS declines a literal below the property's range, where a math function is clamped into it.
            if (!negate && value < MinimumOf(property) && !IsMathFunction(valueSpan))
            {
                return false;
            }

            // A fractional border width is measured on the element, which snaps it to its device pixels.
            if (IsBorderWidth(property) && value != (float)Math.Floor(value)
                && StyleLengthExpression.TryParse(valueSpan, out var snapped))
            {
                result = new ArbitraryStyle(property, snapped!.AtLeast(0f));
                return true;
            }

            if (negate)
            {
                value = -value;
            }

            result = new ArbitraryStyle(property, ClampMathResult(valueSpan, value, MinimumOf(property)), unit);
            return true;
        }

        private static bool IsMathFunction(ReadOnlySpan<char> text)
            => StyleLengthExpression.OpensMathFunction(text.Trim("_ ".AsSpan()));

        // A math function's result outside the range its property takes is clamped into it, as CSS clamps a
        // top-level calculation; a literal is returned as written, for the caller to judge.
        internal static float ClampMathResult(ReadOnlySpan<char> text, float value, float min, float max = float.MaxValue)
            => IsMathFunction(text) ? Math.Clamp(value, min, max) : value;

        // The least value property takes in CSS: zero for a size, a padding, a radius, a border width and a font
        // size, and no bound for the rest.
        private static float MinimumOf(ArbitraryProperty property)
            => property is >= ArbitraryProperty.Width and <= ArbitraryProperty.MaxHeight
                or >= ArbitraryProperty.PaddingTop and <= ArbitraryProperty.PaddingY
                or >= ArbitraryProperty.BorderRadius and <= ArbitraryProperty.BorderLeftWidth
                or ArbitraryProperty.FontSize or ArbitraryProperty.Size or ArbitraryProperty.FlexBasis
                ? 0f
                : -float.MaxValue;

        // Where Tailwind reads a bracket as either a length or a colour, whether its type tests take this one for
        // the length; a value they do not is written as a colour, which a browser discards. Every other property
        // here takes the bracket as written.
        // A type hint replaces the tests: StyleColorValueParser.HintSelectsNonColour names the hints that pick
        // the length.
        private static bool TailwindReadsAsLength(ArbitraryProperty property, ReadOnlySpan<char> value, string? hint)
        {
            if (IsBorderWidth(property))
            {
                return hint != null
                    ? StyleColorValueParser.HintSelectsNonColour("border", hint)
                    : TailwindDataTypes.IsLength(value) || TailwindDataTypes.IsNumber(value)
                        || TailwindDataTypes.IsLineWidthKeyword(value);
            }
            if (property == ArbitraryProperty.FontSize)
            {
                return hint != null
                    ? StyleColorValueParser.HintSelectsNonColour("text", hint)
                    : TailwindDataTypes.IsLength(value) || TailwindDataTypes.IsPercentage(value)
                        || TailwindDataTypes.IsFontSizeKeyword(value);
            }
            return true;
        }

        private static bool IsPercentOfFont(ArbitraryProperty property, LengthUnit unit)
            => unit == LengthUnit.Percent
                && (property == ArbitraryProperty.FontSize || property == ArbitraryProperty.LetterSpacing);

        private static bool IsBorderWidth(ArbitraryProperty property)
            => property is ArbitraryProperty.BorderWidth or ArbitraryProperty.BorderTopWidth
                or ArbitraryProperty.BorderRightWidth or ArbitraryProperty.BorderBottomWidth
                or ArbitraryProperty.BorderLeftWidth;

        // A <line-width> keyword (thin, medium, thick) or a font-size keyword, where Tailwind's type tests hand one
        // to border-width or font-size. The sizes are a browser's, measured; BareNumberBracketTests pins them.
        private static bool TryParseKeywordLength(
            ArbitraryProperty property, ReadOnlySpan<char> valueSpan, bool negate, out ArbitraryStyle result)
        {
            result = default;
            if (negate)
            {
                return false;
            }
            var keyword = valueSpan.ToString();
            if (IsBorderWidth(property) && s_lineWidthKeywords.TryGetValue(keyword, out var width))
            {
                result = new ArbitraryStyle(property, width, LengthUnit.Pixel);
                return true;
            }
            if (property != ArbitraryProperty.FontSize)
            {
                return false;
            }
            if (s_absoluteFontSizes.TryGetValue(keyword, out var size))
            {
                result = new ArbitraryStyle(property, size, LengthUnit.Pixel);
                return true;
            }
            return keyword switch
            {
                "larger" => TryParseRelativeLength(property, "1.2em".AsSpan(), false, out result),
                "smaller" => TryParseRelativeLength(property, "calc(1em/1.2)".AsSpan(), false, out result),
                _ => false,
            };
        }

        private static readonly Dictionary<string, float> s_lineWidthKeywords = new()
        {
            ["thin"] = 1f, ["medium"] = 3f, ["thick"] = 5f,
        };

        private static readonly Dictionary<string, float> s_absoluteFontSizes = new()
        {
            ["xx-small"] = 9f, ["x-small"] = 10f, ["small"] = 13f, ["medium"] = 16f, ["large"] = 18f,
            ["x-large"] = 24f, ["xx-large"] = 32f, ["xxx-large"] = 48f,
        };

        // A length only an element can measure — a font-relative or viewport unit, or a math function mixing a
        // percentage with a pixel length — is carried unresolved to ApplyInline: for the properties PropertySetters
        // writes, whose setters name the axis their percentage is taken of, and without a percentage for a border
        // width, which takes none, and a radius, whose percentage UI Toolkit takes of one side where CSS takes it
        // of each.
        private static bool TryParseRelativeLength(
            ArbitraryProperty property, ReadOnlySpan<char> valueSpan, bool negate, out ArbitraryStyle result)
        {
            result = default;
            var measurable = PropertySetters.ContainsKey(property) || IsBorderWidth(property) || RadiusCornersOf.ContainsKey(property);
            if (!measurable || !StyleLengthExpression.TryParse(valueSpan, out var expression)
                || (!PropertySetters.ContainsKey(property) && expression!.ReadsPercentage)
                || (!negate && MinimumOf(property) == 0f && !IsMathFunction(valueSpan) && valueSpan.Trim("_ ".AsSpan())[0] == '-'))
            {
                return false;
            }
            result = new ArbitraryStyle(property, negate ? expression!.Negated() : expression!.AtLeast(MinimumOf(property)));
            return true;
        }

        #region Static-scale utility names (no bracket)

        // The spacing steps the bundled stylesheets declare, mirroring --space-* in _tokens.uss (1 unit = 4px; the
        // suffix uses '-' where CSS writes '.', e.g. mt-2-5 -> 10px). Any other multiple of 0.25 is
        // StyleSpacingMultiplier's, through TryGetSpacingPx. Negative margins (-mt-2) and negative
        // px translates (-translate-x-6) route here because a USS selector cannot start with '-'.
        private static readonly Dictionary<string, float> s_spacingScale = new()
        {
            ["0"] = 0f, ["px"] = 1f, ["0-5"] = 2f, ["1"] = 4f, ["1-5"] = 6f, ["2"] = 8f,
            ["2-5"] = 10f, ["3"] = 12f, ["3-5"] = 14f, ["4"] = 16f, ["5"] = 20f, ["6"] = 24f,
            ["7"] = 28f, ["8"] = 32f, ["9"] = 36f, ["10"] = 40f, ["11"] = 44f, ["12"] = 48f, ["14"] = 56f,
            ["16"] = 64f, ["20"] = 80f, ["24"] = 96f, ["28"] = 112f, ["32"] = 128f, ["36"] = 144f, ["40"] = 160f,
            ["44"] = 176f, ["48"] = 192f, ["52"] = 208f, ["56"] = 224f, ["60"] = 240f, ["64"] = 256f,
            ["72"] = 288f, ["80"] = 320f, ["96"] = 384f,
        };

        // Single source for the spacing scale: the --space-* steps above, then any other canonical multiple of
        // 0.25 (StyleSpacingMultiplier). Shared so gap-* / space-* parsing (StyleGapClass) resolves the same
        // values as mt-* / p-* here, instead of holding a second copy that could drift.
        internal static bool TryGetSpacingPx(string suffix, out float px)
            => s_spacingScale.TryGetValue(suffix, out px) || StyleSpacingMultiplier.TryParse(suffix.AsSpan(), out px);

        // TryGetSpacingPx over a slice, for the per-class gates that must not allocate.
        private static bool TryGetSpacingPx(ReadOnlySpan<char> suffix, out float px)
        {
            if (StyleSpacingMultiplier.TryParse(suffix, out px))
            {
                return true;
            }
            foreach (var step in s_spacingScale)
            {
                if (suffix.SequenceEqual(step.Key.AsSpan()))
                {
                    px = step.Value;
                    return true;
                }
            }
            px = 0f;
            return false;
        }

        // The utilities that take a spacing step. A step with a USS rule (mt-2, w-4, mt-1-5) stays a class, so
        // only the others resolve inline here: mt-13, p-4.5, and every negated one, which no selector can spell.
        // Of these families Tailwind negates the margin and position ones. A prefix that could be taken for a
        // longer one (inset- for inset-x-) is not told apart by order: TryParseSpacingStep skips a row whose
        // suffix is not a step.
        private static readonly (string Prefix, ArbitraryProperty Property, bool Negatable)[] s_spacingFamilies =
        {
            ("p-", ArbitraryProperty.Padding, false),
            ("px-", ArbitraryProperty.PaddingX, false),
            ("py-", ArbitraryProperty.PaddingY, false),
            ("pt-", ArbitraryProperty.PaddingTop, false),
            ("pr-", ArbitraryProperty.PaddingRight, false),
            ("pb-", ArbitraryProperty.PaddingBottom, false),
            ("pl-", ArbitraryProperty.PaddingLeft, false),
            ("m-", ArbitraryProperty.Margin, true),
            ("mx-", ArbitraryProperty.MarginX, true),
            ("my-", ArbitraryProperty.MarginY, true),
            ("mt-", ArbitraryProperty.MarginTop, true),
            ("mr-", ArbitraryProperty.MarginRight, true),
            ("mb-", ArbitraryProperty.MarginBottom, true),
            ("ml-", ArbitraryProperty.MarginLeft, true),
            ("w-", ArbitraryProperty.Width, false),
            ("h-", ArbitraryProperty.Height, false),
            ("size-", ArbitraryProperty.Size, false),
            ("min-w-", ArbitraryProperty.MinWidth, false),
            ("min-h-", ArbitraryProperty.MinHeight, false),
            ("max-w-", ArbitraryProperty.MaxWidth, false),
            ("max-h-", ArbitraryProperty.MaxHeight, false),
            ("basis-", ArbitraryProperty.FlexBasis, false),
            ("top-", ArbitraryProperty.Top, true),
            ("right-", ArbitraryProperty.Right, true),
            ("bottom-", ArbitraryProperty.Bottom, true),
            ("left-", ArbitraryProperty.Left, true),
            ("inset-x-", ArbitraryProperty.InsetX, true),
            ("inset-y-", ArbitraryProperty.InsetY, true),
            ("inset-", ArbitraryProperty.Inset, true),
        };

        // The families' properties, to tell a spacing utility from another inline one.
        private static readonly HashSet<ArbitraryProperty> s_spacingProperties = BuildSpacingProperties();

        private static HashSet<ArbitraryProperty> BuildSpacingProperties()
        {
            var properties = new HashSet<ArbitraryProperty>();
            foreach (var (_, property, _) in s_spacingFamilies)
            {
                properties.Add(property);
            }
            return properties;
        }

        internal static bool IsSpacingProperty(ArbitraryProperty property) => s_spacingProperties.Contains(property);

        // The families whose longhand takes `auto`: CSS gives padding none, and a maximum's unbounded value is none,
        // which the setters write as StyleKeyword.None.
        private static bool TakesAuto(ArbitraryProperty property)
            => IsSpacingProperty(property) && !IsPaddingProperty(property)
                && property is not (ArbitraryProperty.MaxWidth or ArbitraryProperty.MaxHeight);

        private static bool IsPaddingProperty(ArbitraryProperty property)
            => property is ArbitraryProperty.Padding or ArbitraryProperty.PaddingX or ArbitraryProperty.PaddingY
                or ArbitraryProperty.PaddingTop or ArbitraryProperty.PaddingRight
                or ArbitraryProperty.PaddingBottom or ArbitraryProperty.PaddingLeft;

        // True when text begins with the prefix of a spacing family, ignoring a leading minus: the cheap test that
        // a token can be a spacing utility, which allocates nothing.
        internal static bool StartsWithSpacingPrefix(string text)
        {
            var body = text.AsSpan(text.Length > 0 && text[0] == '-' ? 1 : 0);
            foreach (var (prefix, _, _) in s_spacingFamilies)
            {
                if (body.StartsWith(prefix.AsSpan()))
                {
                    return true;
                }
            }
            return false;
        }

        // True when text begins with `rounded`, the start of every radius utility: the cheap test that a token can
        // be one, which allocates nothing.
        internal static bool StartsWithRadiusPrefix(string text)
            => text.StartsWith(RadiusUtilityName, StringComparison.Ordinal);

        // The families StyleSpacingPrecedence orders: spacing, size, inset, radius, and the flex shorthand with the
        // two factors it contains besides the basis.
        internal static bool IsSpacingRadiusOrFlexProperty(ArbitraryProperty property)
            => IsSpacingProperty(property) || RadiusCornersOf.ContainsKey(property)
                || property is ArbitraryProperty.Flex or ArbitraryProperty.FlexGrow or ArbitraryProperty.FlexShrink;

        // True when text begins with the prefix of a flex shorthand or factor utility: the cheap test that a token
        // can be one, which allocates nothing.
        internal static bool StartsWithFlexPrefix(string text)
            => text.StartsWith("flex-", StringComparison.Ordinal) || text.StartsWith("grow", StringComparison.Ordinal)
                || text.StartsWith("shrink", StringComparison.Ordinal);

        // The flex factor classes and the bracket token each equals. FlexFactorClassMirrorTests holds the values
        // against _layout.uss.
        private static readonly (string Class, ArbitraryProperty Property, string InlineForm)[] s_flexFactorClasses =
        {
            ("grow", ArbitraryProperty.FlexGrow, "grow-[1]"),
            ("grow-0", ArbitraryProperty.FlexGrow, "grow-[0]"),
            ("shrink", ArbitraryProperty.FlexShrink, "shrink-[1]"),
            ("shrink-0", ArbitraryProperty.FlexShrink, "shrink-[0]"),
        };

        internal static bool IsRadiusProperty(ArbitraryProperty property) => RadiusCornersOf.ContainsKey(property);

        private const string RadiusUtilityName = "rounded";

        // A stylesheet class of a spacing or radius family and the inline token that resolves to the same thing: a
        // step becomes its pixel bracket, `auto` the bracket keyword and `full` a hundred percent. Whether the
        // sheets declare a spacing class is read from StyleUtilityProperties, which is generated from them, so only
        // a name with a rule counts: the sheets declare `-auto` for margins, size, width, height and basis and
        // `-full` for sizes and basis, and nothing else in these families. A radius class is read off the radius
        // scale instead (TryReadRadiusClass); RadiusPrecedenceTests checks that the sheets declare a rule for every
        // step of every family, and the magnitudes are pinned by StyleUtilitiesUssTests and CornerRadiusFitPanelTests.
        // A flex factor class is read off s_flexFactorClasses. The flex shorthand's own classes (flex-1, flex-none)
        // are not read: each writes all three longhands, and Tailwind emits the shorthand ahead of the longhands, so
        // StyleSpacingPrecedence never finds one the narrower of a pair.
        internal static bool TryReadStylesheetClass(string cls, out ArbitraryProperty property, out string inlineForm)
        {
            property = default;
            inlineForm = string.Empty;
            if (TryReadSpacingStep(cls, out var step, out var backed) && backed)
            {
                property = step.Property;
                inlineForm = SpacingPrefixOf(property) + "[" + step.Value.ToString("R", CultureInfo.InvariantCulture) + "px]";
                return true;
            }
            if (TryReadRadiusClass(cls, out property, out inlineForm))
            {
                return true;
            }
            foreach (var (name, factorProperty, form) in s_flexFactorClasses)
            {
                if (cls == name)
                {
                    property = factorProperty;
                    inlineForm = form;
                    return true;
                }
            }
            // MUTANT_SURVIVES(equivalent, boundary): the shortest name read here is a family prefix of two characters and `auto` or `full`, six in all, so a bound of 4 turns away only names none of the loop's rows match.
            if (cls.Length < 4 || !StyleUtilityProperties.TryGet(cls, out _))
            {
                return false;
            }
            foreach (var (prefix, familyProperty, _) in s_spacingFamilies)
            {
                if (!cls.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }
                var name = cls.AsSpan(prefix.Length);
                // MUTANT_SURVIVES(unreachable, clause removed): the guard above admits only a class the sheets declare, and they declare no padding or maximum `-auto` class, which SpacingPrecedenceTests pins.
                if (name.SequenceEqual("auto".AsSpan()) && TakesAuto(familyProperty))
                {
                    property = familyProperty;
                    inlineForm = prefix + "[auto]";
                    return true;
                }
                if (name.SequenceEqual("full".AsSpan()))
                {
                    property = familyProperty;
                    inlineForm = prefix + "[100%]";
                    return true;
                }
            }
            return false;
        }

        // A rounded-* class on the scale StyleShadowClass mirrors, read as the radius property it writes and the
        // bracket token that equals it. The prefix table is walked rather than a family list kept beside it, and a
        // class is told from a longer family's by its suffix, which only a scale step or full passes.
        private static bool TryReadRadiusClass(string cls, out ArbitraryProperty property, out string inlineForm)
        {
            property = default;
            inlineForm = string.Empty;
            if (!StartsWithRadiusPrefix(cls))
            {
                return false;
            }
            foreach (var entry in s_prefixProperties)
            {
                // The bare utility (rounded-t) is the prefix without its trailing '-'.
                var bare = cls.Length == entry.Key.Length - 1 && entry.Key.StartsWith(cls, StringComparison.Ordinal);
                if (!bare && !cls.StartsWith(entry.Key, StringComparison.Ordinal))
                {
                    continue;
                }
                var suffix = bare ? string.Empty : cls.Substring(entry.Key.Length);
                if (suffix.Length == 0 && !bare)
                {
                    continue;
                }
                if (StyleLogicalUtilities.TryGetRadiusPx(suffix, out var px))
                {
                    property = entry.Value;
                    inlineForm = entry.Key + "[" + px.ToString("R", CultureInfo.InvariantCulture) + "px]";
                    return true;
                }
            }
            return false;
        }

        // The prefix (with its trailing '-') whose utility writes property.
        private static string SpacingPrefixOf(ArbitraryProperty property)
        {
            foreach (var (familyPrefix, familyProperty, _) in s_spacingFamilies)
            {
                if (familyProperty == property)
                {
                    return familyPrefix;
                }
            }
            return string.Empty;
        }

        // A step the bundled stylesheets declare no rule for, which resolves inline.
        private static bool TryParseSpacingStep(string cls, out ArbitraryStyle result)
            => TryReadSpacingStep(cls, out result, out var stylesheetBacked) && !stylesheetBacked;

        // Any step of a spacing family, and whether the stylesheets declare a class for it: only a positive
        // step on the --space-* table is one.
        internal static bool TryReadSpacingStep(string cls, out ArbitraryStyle result, out bool stylesheetBacked)
        {
            result = default;
            // MUTANT_SURVIVES(equivalent, literal): both callers read stylesheetBacked only when this returns true, and every return of true assigns it first.
            stylesheetBacked = false;
            if (cls.Length < 3)
            {
                return false;
            }
            // A step ends in a digit, or in the x of px, which turns most class names away before any prefix is
            // compared.
            var last = cls[cls.Length - 1];
            if (last != 'x' && (last < '0' || last > '9'))
            {
                return false;
            }
            var negate = cls[0] == '-';
            var body = cls.AsSpan(negate ? 1 : 0);
            foreach (var (prefix, property, negatable) in s_spacingFamilies)
            {
                if (!body.StartsWith(prefix.AsSpan()) || (negate && !negatable))
                {
                    continue;
                }
                var suffix = body.Slice(prefix.Length);
                if (!TryGetSpacingPx(suffix, out var px))
                {
                    continue;
                }
                stylesheetBacked = !negate && SuffixInKeys(suffix, s_spacingScale);
                result = new ArbitraryStyle(property, negate ? -px : px, LengthUnit.Pixel);
                return true;
            }
            return false;
        }

        // The rotate preset (degrees). Only the NEGATIVE form routes here: positive rotate-N has a
        // static USS class, while the -rotate-N name has none (USS spells negatives as .rotate-nN).
        private static readonly Dictionary<string, float> s_rotateScale = new()
        {
            ["0"] = 0f, ["1"] = 1f, ["2"] = 2f, ["3"] = 3f, ["6"] = 6f,
            ["12"] = 12f, ["45"] = 45f, ["90"] = 90f, ["180"] = 180f,
        };

        // A scale preset's factor from its bare value, which Tailwind reads as a whole-number percent spelled without a
        // leading zero (scale-33 -> 0.33, scale-07 no utility). Shared with MotionSpringClassParser's uniform-scale
        // recognition so the two cannot read one class differently.
        internal static bool TryGetAxisScale(ReadOnlySpan<char> suffix, out float scale)
        {
            var parsed = TryParseWhole(suffix, out var percent);
            scale = percent / 100f;
            return parsed;
        }

        // Single source for the rotate preset's magnitude (degrees), keyed by the UNSIGNED suffix — shared so
        // MotionSpringClassParser's rotate-N / rotate-nN recognition resolves the SAME magnitude table instead
        // of hand-expanding a second ±copy, mirroring TryGetSpacingPx's precedent. The caller negates the
        // result itself for the "-n"-suffixed (negative) form.
        internal static bool TryGetRotateScale(string suffix, out float degrees) => s_rotateScale.TryGetValue(suffix, out degrees);

        // Cheap dispatch gate: true when cls is a static-scale utility with NO static USS class, so
        // the reconciler must route it to TryParseStaticScale instead of the class list. That set is exactly
        // the names a USS selector cannot spell — any '-'-prefixed margin/rotate/translate/scale name, the
        // '/'-bearing translate, sizing and position fractions, the positive per-axis translate/scale
        // presets (no USS class — a per-axis rule would clobber the other axis via the shorthand), and a
        // spacing step the bundled sheets declare no rule for (mt-13, p-4.5, -top-4). Other
        // positive non-slash names (mt-2, rotate-6) keep their USS classes and are intentionally NOT claimed here.
        internal static bool MayBeStaticScale(string cls)
        {
            if (string.IsNullOrEmpty(cls))
            {
                return false;
            }
            // Named filter presets (blur-sm, contrast-125, hue-rotate-90, ...) are non-bracket resolver tokens
            // too, so the one dispatch gate also claims them (incl. the negated -hue-rotate-N).
            if (StyleFilterValueParser.IsFilterPreset(cls) || s_trackingEm.ContainsKey(cls))
            {
                return true;
            }
            // Logical-direction utilities (ms-4, start-1/2, rounded-ss-lg) and per-side border colors
            // (border-b-red-500) have no USS class at all.
            if (IsFractionToken(cls) || StyleLogicalUtilities.TryParse(cls, out _)
                || StyleBorderSideColor.TryParse(cls, out _) || TryParseSpacingStep(cls, out _))
            {
                return true;
            }
            if (cls[0] == '-')
            {
                return IsNegatedStaticScale(cls.AsSpan(1));
            }
            // Positive per-axis translate presets (translate-x-4, translate-y-2, translate-x-1/2, translate-x-full)
            // have no USS class: a .translate-x-N rule writes the whole `translate: x y` shorthand and clobbers
            // the other axis, so they route to the TranslateX/Y merge (like scale-x/y). The negative forms
            // (-translate-x-4) are already claimed by the '-' branch above.
            if (cls.StartsWith("translate-x-", StringComparison.Ordinal)
                || cls.StartsWith("translate-y-", StringComparison.Ordinal))
            {
                if (cls.IndexOf('/') >= 0)
                {
                    return true;
                }
                var suffix = cls.AsSpan("translate-x-".Length); // the x and y prefixes share a length
                return suffix.SequenceEqual("full".AsSpan()) || TryGetSpacingPx(suffix, out _);
            }
            // The presets writing both axes (translate-4, translate-1/2, translate-full, translate-px) have no USS
            // class either, and merge with the axis layers the same way.
            if (cls.StartsWith("translate-", StringComparison.Ordinal))
            {
                var suffix = cls.AsSpan("translate-".Length);
                return cls.IndexOf('/') >= 0 || suffix.SequenceEqual("full".AsSpan()) || TryGetSpacingPx(suffix, out _);
            }
            // The bracket form (scale-x-[..]) is claimed by the dispatch's '[' check, not here.
            if (ScalePresetAxis(cls.AsSpan()) != null)
            {
                return IsInlineScalePreset(cls);
            }
            return TryGetFlexFactorPreset(cls, out _, out _) || TryGetFlexPreset(cls, out _);
        }

        // A negated name no selector can spell, by its body: a margin, rotate, translate or scale preset. A negated
        // skew is none of them, StyleSkewClass owning it.
        private static bool IsNegatedStaticScale(ReadOnlySpan<char> body)
            => IsMarginName(body) || body.StartsWith("rotate-") || body.StartsWith("translate-") || IsScalePreset(body);

        // Whether body is a scale preset, uniform or per-axis, with a bare value Tailwind reads.
        private static bool IsScalePreset(ReadOnlySpan<char> body)
            => ScalePresetAxis(body) is { } axis
                && TryGetAxisScale(body.Slice(axis == ArbitraryProperty.ScaleBoth ? "scale-".Length : "scale-x-".Length), out _);

        // A positive scale preset no USS class spells: every per-axis one, since a .scale-x-N rule would write the
        // whole `scale` and clobber the other axis, and a uniform one the bundled sheet declares no class for
        // (scale-33, beside the sheet's scale-50).
        private static bool IsInlineScalePreset(string cls)
            => IsScalePreset(cls.AsSpan())
                && (ScalePresetAxis(cls.AsSpan()) != ArbitraryProperty.ScaleBoth || !StyleUtilityProperties.TryGet(cls, out _));

        // The physical margin utilities, whose negated names no selector can spell. -max-w-4 and -min-h-4 start
        // with the same letter and are not margins.
        private static bool IsMarginName(ReadOnlySpan<char> body)
            => body.StartsWith("m-") || body.StartsWith("mx-") || body.StartsWith("my-") || body.StartsWith("mt-")
                || body.StartsWith("mr-") || body.StartsWith("mb-") || body.StartsWith("ml-");

        // Tailwind v4's tracking scale, in em of the element's own font size. No stylesheet declares these
        // classes: letter-spacing has no em unit in USS, so the scale is measured on the element like a bracketed
        // tracking-[0.025em] (RelativeLengthAxis.OwnFont).
        private static readonly Dictionary<string, string> s_trackingEm = new(StringComparer.Ordinal)
        {
            ["tracking-tighter"] = "-0.05em",
            ["tracking-tight"] = "-0.025em",
            ["tracking-normal"] = "0em",
            ["tracking-wide"] = "0.025em",
            ["tracking-wider"] = "0.05em",
            ["tracking-widest"] = "0.1em",
        };

        // The non-bracket names: a filter preset, a tracking preset, or one of the static scales.
        private static bool TryParsePreset(string className, out ArbitraryStyle result)
        {
            if (StyleFilterValueParser.TryParseFilterPreset(className, out result))
            {
                return true;
            }
            if (TryParseTrackingPreset(className, out result))
            {
                return true;
            }
            return TryParseStaticScale(className, out result);
        }

        private static bool TryParseTrackingPreset(string className, out ArbitraryStyle result)
        {
            result = default;
            if (!s_trackingEm.TryGetValue(className, out var length))
            {
                return false;
            }
            // Zero is zero at any font size, so it lands without waiting for a measurement.
            if (className == "tracking-normal")
            {
                result = new ArbitraryStyle(ArbitraryProperty.LetterSpacing, 0f, LengthUnit.Pixel);
                return true;
            }
            if (!StyleLengthExpression.TryParse(length.AsSpan(), out var expression))
            {
                return false;
            }
            result = new ArbitraryStyle(ArbitraryProperty.LetterSpacing, expression!);
            return true;
        }

        // grow-<N> / shrink-<N>: Tailwind's bare factor, a whole number spelled without a sign or a leading
        // zero. grow-0 and shrink-0 are USS classes, so zero is left to the class list.
        private static bool TryGetFlexFactorPreset(string cls, out ArbitraryProperty property, out float factor)
        {
            factor = 0f;
            int prefixLength;
            if (cls.StartsWith("grow-", StringComparison.Ordinal))
            {
                property = ArbitraryProperty.FlexGrow;
                prefixLength = "grow-".Length;
            }
            else if (cls.StartsWith("shrink-", StringComparison.Ordinal))
            {
                property = ArbitraryProperty.FlexShrink;
                prefixLength = "shrink-".Length;
            }
            else
            {
                property = default;
                return false;
            }
            if (!TryParseWhole(cls.AsSpan(prefixLength), out var whole))
            {
                return false;
            }
            factor = whole;
            return whole != 0;
        }

        // flex-<N> / flex-<a>/<b>: Tailwind's `flex: <N>` (grow N, shrink 1, basis 0%) and
        // `flex: calc(<a>/<b> * 100%)` (grow 1, shrink 1, that basis). flex-1 is a USS class, so it is left to
        // the class list.
        private static bool TryGetFlexPreset(string cls, out ArbitraryStyle result)
        {
            result = default;
            if (!cls.StartsWith("flex-", StringComparison.Ordinal))
            {
                return false;
            }
            var body = cls.AsSpan("flex-".Length);
            var slash = body.IndexOf('/');
            if (slash == -1)
            {
                if (!TryParseWhole(body, out var grow))
                {
                    return false;
                }
                result = ArbitraryStyle.Flex(grow, 1f, 0f, LengthUnit.Percent);
                return grow != 1;
            }
            if (!TryParseWhole(body.Slice(0, slash), out var numerator))
            {
                return false;
            }
            if (!TryParseWhole(body.Slice(slash + 1), out var denominator))
            {
                return false;
            }
            result = ArbitraryStyle.Flex(1f, 1f, 100f * numerator / denominator, LengthUnit.Percent);
            return denominator != 0;
        }

        // A whole number spelled as Tailwind's bare values are: digits only, no sign, no leading zero.
        internal static bool TryParseWhole(ReadOnlySpan<char> digits, out int whole)
        {
            whole = 0;
            if (digits.Length > 1 && digits[0] == '0')
            {
                return false;
            }
            return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out whole);
        }

        // True when the suffix span matches one of the preset table's keys. Allocation-free: the Dictionary
        // KeyCollection enumerates as a struct and the compare is span-based, so this stays usable on the
        // per-class hot gates that claim translate/scale presets for the per-axis merge path.
        private static bool SuffixInKeys(ReadOnlySpan<char> suffix, Dictionary<string, float> table)
        {
            foreach (var key in table.Keys)
            {
                if (suffix.SequenceEqual(key.AsSpan()))
                {
                    return true;
                }
            }
            return false;
        }

        // Parses the non-bracket static-scale forms that have no USS class: the sizing and position fractions
        // (w-1/2, -left-1/2), negative margins on the preset scale (-mt-2 -> MarginTop -8px), the negative
        // rotate preset (-rotate-6 -> -6deg), and the translate fraction / negative px translate
        // (translate-x-1/2 -> 50%, -translate-x-6 -> -24px).
        // Returns false for anything else, so positive USS-backed names fall through to the class list.
        private static bool TryParseStaticScale(string className, out ArbitraryStyle result)
        {
            result = default;
            if (string.IsNullOrEmpty(className))
            {
                return false;
            }
            if (TryParseFraction(className, out result))
            {
                return true;
            }
            if (TryGetFlexFactorPreset(className, out var factorProperty, out var factor))
            {
                result = new ArbitraryStyle(factorProperty, factor, LengthUnit.Pixel);
                return true;
            }
            if (TryGetFlexPreset(className, out result))
            {
                return true;
            }
            if (TryParseSpacingStep(className, out result))
            {
                return true;
            }
            var negate = className[0] == '-';
            var body = negate ? className.Substring(1) : className;

            if (negate)
            {
                var negated = TryParseNegatedPreset(body, out result);
                if (negated.HasValue)
                {
                    return negated.Value;
                }
            }

            var scale = TryParseScalePreset(body, negate, out result);
            if (scale.HasValue)
            {
                return scale.Value;
            }

            return TryParseTranslatePreset(body, negate, out result);
        }

        // The negated rotate preset, whose table carries the magnitude and takes its sign from the name (see
        // s_rotateScale for why only the negated name routes here). Null when body is not a rotate.
        private static bool? TryParseNegatedPreset(string body, out ArbitraryStyle result)
        {
            result = default;
            if (body.StartsWith("rotate-", StringComparison.Ordinal))
            {
                if (!s_rotateScale.TryGetValue(body.Substring("rotate-".Length), out var deg))
                {
                    return false;
                }
                result = new ArbitraryStyle(ArbitraryProperty.Rotate, -deg, LengthUnit.Pixel);
                return true;
            }
            return null;
        }

        // The scale presets no USS class spells: a per-axis one, routed to the same ScaleX/ScaleY merge as the
        // bracket form so the axes compose onto one inline `scale`, and a uniform one the bundled sheet has no class
        // for or a negated one, scale-33 and -scale-50 writing both axes' variables as the sheet's scale-<n> classes
        // do. Null when body is one of those classes, or names no scale.
        private static bool? TryParseScalePreset(string body, bool negate, out ArbitraryStyle result)
        {
            result = default;
            var axis = ScalePresetAxis(body);
            if (axis == null || (axis == ArbitraryProperty.ScaleBoth && !negate && StyleUtilityProperties.TryGet(body, out _)))
            {
                return null;
            }
            var prefix = axis == ArbitraryProperty.ScaleBoth ? "scale-".Length : "scale-x-".Length;
            if (!TryGetAxisScale(body.AsSpan(prefix), out var factor))
            {
                return false;
            }
            result = new ArbitraryStyle(axis.Value, negate ? -factor : factor, LengthUnit.Pixel);
            return true;
        }

        // The scale property a preset body writes ("scale-x-" and "scale-y-" share a length); null for no scale.
        private static ArbitraryProperty? ScalePresetAxis(ReadOnlySpan<char> body)
            => body.StartsWith("scale-x-".AsSpan()) ? ArbitraryProperty.ScaleX
                : body.StartsWith("scale-y-".AsSpan()) ? ArbitraryProperty.ScaleY
                : body.StartsWith("scale-".AsSpan()) ? ArbitraryProperty.ScaleBoth
                : null;

        private static bool TryParseTranslatePreset(string body, bool negate, out ArbitraryStyle result)
        {
            result = default;
            var isX = body.StartsWith("translate-x-", StringComparison.Ordinal);
            var isY = !isX && body.StartsWith("translate-y-", StringComparison.Ordinal);
            if (!isX && !isY && !body.StartsWith("translate-", StringComparison.Ordinal))
            {
                return false;
            }

            // the x and y prefixes share a length
            var suffix = body.Substring(isX || isY ? "translate-x-".Length : "translate-".Length);
            var property = isX ? ArbitraryProperty.TranslateX : isY ? ArbitraryProperty.TranslateY : ArbitraryProperty.Translate;
            // The slash form (percent of the element's own size), translate-x-full (100%) and the spacing-scale
            // presets route to the same TranslateX/Y merge so an x and a y preset compose instead of clobbering
            // via the `translate` shorthand.
            if (TryParseFractionPercent(suffix, out var pct))
            {
                result = new ArbitraryStyle(property, negate ? -pct : pct, LengthUnit.Percent);
                return true;
            }
            if (suffix == "full")
            {
                result = new ArbitraryStyle(property, negate ? -100f : 100f, LengthUnit.Percent);
                return true;
            }
            // Both signs route here now: a positive .translate-x-N USS class would write the whole
            // `translate` shorthand and clobber the other axis, so positives merge through TranslateX/Y too.
            if (TryGetSpacingPx(suffix, out var px))
            {
                result = new ArbitraryStyle(property, negate ? -px : px, LengthUnit.Pixel);
                return true;
            }
            return false;
        }

        private static readonly Dictionary<string, ArbitraryProperty> s_sliceInsetPrefixes = new()
        {
            ["slice-"] = ArbitraryProperty.Slice,
            ["slice-x-"] = ArbitraryProperty.SliceX,
            ["slice-y-"] = ArbitraryProperty.SliceY,
            ["slice-t-"] = ArbitraryProperty.SliceTop,
            ["slice-r-"] = ArbitraryProperty.SliceRight,
            ["slice-b-"] = ArbitraryProperty.SliceBottom,
            ["slice-l-"] = ArbitraryProperty.SliceLeft,
        };

        // Null when prefix names neither family.
        private static bool? TryParseSliceValue(
            string prefix, ReadOnlySpan<char> value, bool negate, out ArbitraryStyle result)
        {
            result = default;
            if (prefix == "slice-scale-")
            {
                if (negate || !TryParseFloat(value, out var factor) || (factor = ClampMathResult(value, factor, 0f)) < 0f)
                {
                    return false;
                }
                result = new ArbitraryStyle(ArbitraryProperty.SliceScale, factor, LengthUnit.Pixel);
                return true;
            }
            if (!s_sliceInsetPrefixes.TryGetValue(prefix, out var property))
            {
                return null;
            }
            if (negate)
            {
                return false;
            }
            if (property == ArbitraryProperty.Slice)
            {
                return TryParseSliceShorthand(value, out result);
            }
            if (!TryParseSliceInset(value, out var inset, out var percent))
            {
                return false;
            }
            result = new ArbitraryStyle(property, inset, 0f, 0f, 0f, percent ? 1 : 0);
            return true;
        }

        // border-image-slice's one to four values, '_' standing for the space between them: one sets every edge,
        // two the vertical then the horizontal pair, three the top, the horizontal pair and the bottom, and four
        // the top, right, bottom and left. The fill keyword may stand before or after them; UI Toolkit draws a
        // sliced background's centre whether or not it is given, so it is read and dropped.
        private static bool TryParseSliceShorthand(ReadOnlySpan<char> value, out ArbitraryStyle result)
        {
            result = default;
            value = WithoutFill(value);
            Span<float> insets = stackalloc float[4];
            Span<bool> percents = stackalloc bool[4];
            var count = 0;
            while (true)
            {
                var gap = value.IndexOf('_');
                // MUTANT_SURVIVES(equivalent, boundary): at a gap of 0 the part is empty or starts with '_', and
                // neither parses as an inset.
                var part = gap < 0 ? value : value.Slice(0, gap);
                if (count == insets.Length || !TryParseSliceInset(part, out insets[count], out percents[count]))
                {
                    return false;
                }
                count++;
                // MUTANT_SURVIVES(equivalent, boundary): a gap of 0 left an empty part, which returned above.
                if (gap < 0)
                {
                    break;
                }
                value = value.Slice(gap + 1);
            }
            // The given value each of the right, bottom and left edges takes when fewer than four are given.
            var right = count > 1 ? 1 : 0;
            var bottom = count > 2 ? 2 : 0;
            var left = count > 3 ? 3 : right;
            var percentEdges = (percents[0] ? 1 : 0) | (percents[right] ? 2 : 0) | (percents[bottom] ? 4 : 0)
                | (percents[left] ? 8 : 0);
            result = new ArbitraryStyle(ArbitraryProperty.Slice, insets[0], insets[right], insets[bottom], insets[left],
                percentEdges);
            return true;
        }

        private static ReadOnlySpan<char> WithoutFill(ReadOnlySpan<char> value)
        {
            if (value.StartsWith("fill_".AsSpan()))
            {
                return value.Slice("fill_".Length);
            }
            return value.EndsWith("_fill".AsSpan()) ? value.Slice(0, value.Length - "_fill".Length) : value;
        }

        // A whole, non-negative number of pixels, bare as border-image-slice writes it or with px, or a
        // non-negative percentage of the image's size.
        private static bool TryParseSliceInset(ReadOnlySpan<char> value, out float inset, out bool percent)
        {
            percent = value.EndsWith("%".AsSpan());
            if (percent)
            {
                return TryParseFloat(value.Slice(0, value.Length - 1), out inset) && inset >= 0f;
            }
            var digits = value.EndsWith("px".AsSpan(), StringComparison.OrdinalIgnoreCase) ? value.Slice(0, value.Length - 2) : value;
            var whole = int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var pixels);
            inset = pixels;
            return whole;
        }

        // Parses a duration-[..] time value to SECONDS. Accepts "<n>ms" / "<n>s" (duration-[400ms] /
        // duration-[.4s]) and a math function coming to a time; a bare number is rejected (a unit is required on
        // arbitrary durations).
        private static bool TryParseDurationSeconds(ReadOnlySpan<char> value, out float seconds)
        {
            if (StyleLengthExpression.OpensMathFunction(value))
            {
                var parsed = StyleLengthExpression.TryParseTime(value, out var ms);
                seconds = Math.Max(0f, ms / 1000f);
                return parsed;
            }
            seconds = 0f;
            float scale;
            ReadOnlySpan<char> num;
            if (value.EndsWith("ms".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                num = value.Slice(0, value.Length - 2);
                scale = 0.001f;
            }
            else if (value.EndsWith("s".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                num = value.Slice(0, value.Length - 1);
                scale = 1f;
            }
            else
            {
                return false;
            }
            if (!TryParseCssFloat(num, out var v) || v < 0f)
            {
                return false;
            }
            seconds = v * scale;
            return true;
        }

        // The fraction families (w-1/2, min-h-1/3, basis-3/4, left-1/2, inset-x-1/4) resolve to an inline percent,
        // for any a/b of non-negative integers as in Tailwind (left-3/2 is 150%). Only a position offset takes a
        // sign (-left-1/2) and the `full` (left-full, -left-full) and `auto` keywords, as in Tailwind.
        // The inset-x-/inset-y- rows precede inset-, because the first row whose prefix matches decides.
        private static readonly (string Prefix, ArbitraryProperty Property, bool Position)[] s_fractionFamilies =
        {
            ("w-", ArbitraryProperty.Width, false),
            ("h-", ArbitraryProperty.Height, false),
            ("size-", ArbitraryProperty.Size, false),
            ("min-w-", ArbitraryProperty.MinWidth, false),
            ("min-h-", ArbitraryProperty.MinHeight, false),
            ("max-w-", ArbitraryProperty.MaxWidth, false),
            ("max-h-", ArbitraryProperty.MaxHeight, false),
            ("basis-", ArbitraryProperty.FlexBasis, false),
            ("top-", ArbitraryProperty.Top, true),
            ("right-", ArbitraryProperty.Right, true),
            ("bottom-", ArbitraryProperty.Bottom, true),
            ("left-", ArbitraryProperty.Left, true),
            ("inset-x-", ArbitraryProperty.InsetX, true),
            ("inset-y-", ArbitraryProperty.InsetY, true),
            ("inset-", ArbitraryProperty.Inset, true),
        };

        // -1 when cls names no fraction family, or negates one that takes no sign.
        private static int FractionFamilyOf(string cls)
        {
            var negate = cls[0] == '-';
            var body = cls.AsSpan(negate ? 1 : 0);
            for (var i = 0; i < s_fractionFamilies.Length; i++)
            {
                if (body.StartsWith(s_fractionFamilies[i].Prefix.AsSpan()))
                {
                    return negate && !s_fractionFamilies[i].Position ? -1 : i;
                }
            }
            return -1;
        }

        // The sizing `*-full` and `*-auto` classes are USS rules, so only a position family's keywords are claimed,
        // and `-auto` only unnegated, as TryParseFraction reads it.
        private static bool IsFractionToken(string cls)
        {
            var family = FractionFamilyOf(cls);
            return family >= 0
                && (cls.IndexOf('/') >= 0
                    || (s_fractionFamilies[family].Position
                        && (cls.EndsWith("-full", StringComparison.Ordinal)
                            || (cls[0] != '-' && cls.EndsWith("-auto", StringComparison.Ordinal)))));
        }

        // Digits only with no sign or leading zero, as Tailwind's isPositiveInteger reads a fraction's halves.
        private static bool TryParseFractionPart(string text, out int value)
        {
            value = 0;
            if (text.Length == 0 || text.Length > 9 || (text.Length > 1 && text[0] == '0'))
            {
                return false;
            }
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9')
                {
                    return false;
                }
                value = value * 10 + (text[i] - '0');
            }
            return true;
        }

        // A zero denominator does not parse: no percent stands for it.
        internal static bool TryParseFractionPercent(string frac, out float percent)
        {
            percent = 0f;
            var slash = frac.IndexOf('/');
            if (slash < 0
                || !TryParseFractionPart(frac.Substring(0, slash), out var n)
                || !TryParseFractionPart(frac.Substring(slash + 1), out var d)
                || d == 0)
            {
                return false;
            }
            percent = 100f * n / d;
            return true;
        }

        // `auto` is never negated, as in Tailwind, which has no -top-auto.
        private static bool TryParseFraction(string className, out ArbitraryStyle result)
        {
            result = default;
            var family = FractionFamilyOf(className);
            if (family < 0)
            {
                return false;
            }
            var (prefix, property, position) = s_fractionFamilies[family];
            var negate = className[0] == '-';
            var frac = className.Substring((negate ? 1 : 0) + prefix.Length);
            float percent;
            if (position && frac == "auto" && !negate)
            {
                result = ArbitraryStyle.AutoLength(property);
                return true;
            }
            if (position && frac == "full")
            {
                percent = 100f;
            }
            else if (!TryParseFractionPercent(frac, out percent))
            {
                return false;
            }
            result = new ArbitraryStyle(property, negate ? -percent : percent, LengthUnit.Percent);
            return true;
        }

        #endregion

        #region Delegate Table

        // Single source of truth for Apply / Clear. Shorthands hold multiple setters. Each setter names the axis
        // CSS takes a percentage of for the longhand it writes, which a relative length (StyleLengthExpression)
        // resolves against — so a vertical padding or margin edge reads the parent's width, as in CSS.
        private static readonly Dictionary<ArbitraryProperty, LengthSetter[]> PropertySetters = new()
        {
            [ArbitraryProperty.Width] = new[] { Across((s, v) => s.width = v) },
            [ArbitraryProperty.Height] = new[] { Down((s, v) => s.height = v) },
            [ArbitraryProperty.MinWidth] = new[] { new LengthSetter((s, v) => s.minWidth = v, RelativeLengthAxis.Width, null) },
            [ArbitraryProperty.MinHeight] = new[] { new LengthSetter((s, v) => s.minHeight = v, RelativeLengthAxis.Height, null) },
            [ArbitraryProperty.MaxWidth] = new[] { new LengthSetter((s, v) => s.maxWidth = v, RelativeLengthAxis.Width, StyleKeyword.None) },
            [ArbitraryProperty.MaxHeight] = new[] { new LengthSetter((s, v) => s.maxHeight = v, RelativeLengthAxis.Height, StyleKeyword.None) },
            [ArbitraryProperty.Top] = new[] { Down((s, v) => s.top = v) },
            [ArbitraryProperty.Right] = new[] { Across((s, v) => s.right = v) },
            [ArbitraryProperty.Bottom] = new[] { Down((s, v) => s.bottom = v) },
            [ArbitraryProperty.Left] = new[] { Across((s, v) => s.left = v) },
            [ArbitraryProperty.Inset] = new[]
            {
                Down((s, v) => s.top = v), Across((s, v) => s.right = v),
                Down((s, v) => s.bottom = v), Across((s, v) => s.left = v),
            },
            [ArbitraryProperty.InsetX] = new[] { Across((s, v) => s.left = v), Across((s, v) => s.right = v) },
            [ArbitraryProperty.InsetY] = new[] { Down((s, v) => s.top = v), Down((s, v) => s.bottom = v) },
            [ArbitraryProperty.PaddingTop] = new[] { Edge((s, v) => s.paddingTop = v) },
            [ArbitraryProperty.PaddingRight] = new[] { Edge((s, v) => s.paddingRight = v) },
            [ArbitraryProperty.PaddingBottom] = new[] { Edge((s, v) => s.paddingBottom = v) },
            [ArbitraryProperty.PaddingLeft] = new[] { Edge((s, v) => s.paddingLeft = v) },
            [ArbitraryProperty.Padding] = new[]
            {
                Edge((s, v) => s.paddingTop = v), Edge((s, v) => s.paddingRight = v),
                Edge((s, v) => s.paddingBottom = v), Edge((s, v) => s.paddingLeft = v),
            },
            [ArbitraryProperty.PaddingX] = new[] { Edge((s, v) => s.paddingLeft = v), Edge((s, v) => s.paddingRight = v) },
            [ArbitraryProperty.PaddingY] = new[] { Edge((s, v) => s.paddingTop = v), Edge((s, v) => s.paddingBottom = v) },
            [ArbitraryProperty.MarginTop] = new[] { Edge((s, v) => s.marginTop = v) },
            [ArbitraryProperty.MarginRight] = new[] { Edge((s, v) => s.marginRight = v) },
            [ArbitraryProperty.MarginBottom] = new[] { Edge((s, v) => s.marginBottom = v) },
            [ArbitraryProperty.MarginLeft] = new[] { Edge((s, v) => s.marginLeft = v) },
            [ArbitraryProperty.Margin] = new[]
            {
                Edge((s, v) => s.marginTop = v), Edge((s, v) => s.marginRight = v),
                Edge((s, v) => s.marginBottom = v), Edge((s, v) => s.marginLeft = v),
            },
            [ArbitraryProperty.MarginX] = new[] { Edge((s, v) => s.marginLeft = v), Edge((s, v) => s.marginRight = v) },
            [ArbitraryProperty.MarginY] = new[] { Edge((s, v) => s.marginTop = v), Edge((s, v) => s.marginBottom = v) },
            [ArbitraryProperty.FontSize] = new[] { new LengthSetter((s, v) => s.fontSize = v, RelativeLengthAxis.ParentFont, StyleKeyword.Null) },
            [ArbitraryProperty.LetterSpacing] = new[] { new LengthSetter((s, v) => s.letterSpacing = v, RelativeLengthAxis.OwnFont, StyleKeyword.Null) },
            // size-[..] fans out to width + height (same dual-setter shape as Inset).
            [ArbitraryProperty.Size] = new[] { Across((s, v) => s.width = v), Down((s, v) => s.height = v) },
            [ArbitraryProperty.FlexBasis] = new[] { new LengthSetter((s, v) => s.flexBasis = v, RelativeLengthAxis.MainAxis, StyleKeyword.Auto) },
        };

        private readonly struct LengthSetter
        {
            public readonly Action<IStyle, StyleLength> Set;
            public readonly RelativeLengthAxis Axis;
            // What a percentage of an indefinite size writes: auto where the longhand takes it, none on a maximum.
            // Null on a minimum, a padding or a margin, whose percentage is then taken as zero and the rest of the
            // length kept, which is what CSS gives such a percentage while it sizes the parent.
            public readonly StyleKeyword? Indefinite;

            public LengthSetter(Action<IStyle, StyleLength> set, RelativeLengthAxis axis, StyleKeyword? indefinite)
            {
                Set = set;
                Axis = axis;
                Indefinite = indefinite;
            }
        }

        private static LengthSetter Across(Action<IStyle, StyleLength> set) => new(set, RelativeLengthAxis.Width, StyleKeyword.Auto);

        private static LengthSetter Down(Action<IStyle, StyleLength> set) => new(set, RelativeLengthAxis.Height, StyleKeyword.Auto);

        private static LengthSetter Edge(Action<IStyle, StyleLength> set) => new(set, RelativeLengthAxis.Width, null);

        // The corner radii are not written here but handed to CornerRadiusFit, which owns those four slots.
        private static readonly Dictionary<ArbitraryProperty, RadiusCorners> RadiusCornersOf = new()
        {
            [ArbitraryProperty.BorderRadius] = RadiusCorners.All,
            [ArbitraryProperty.BorderTopRadius] = RadiusCorners.TopLeft | RadiusCorners.TopRight,
            [ArbitraryProperty.BorderRightRadius] = RadiusCorners.TopRight | RadiusCorners.BottomRight,
            [ArbitraryProperty.BorderBottomRadius] = RadiusCorners.BottomLeft | RadiusCorners.BottomRight,
            [ArbitraryProperty.BorderLeftRadius] = RadiusCorners.TopLeft | RadiusCorners.BottomLeft,
            [ArbitraryProperty.BorderTopLeftRadius] = RadiusCorners.TopLeft,
            [ArbitraryProperty.BorderTopRightRadius] = RadiusCorners.TopRight,
            [ArbitraryProperty.BorderBottomLeftRadius] = RadiusCorners.BottomLeft,
            [ArbitraryProperty.BorderBottomRightRadius] = RadiusCorners.BottomRight,
            [ArbitraryProperty.BorderStartRadius] = RadiusCorners.TopLeft | RadiusCorners.BottomLeft,
            [ArbitraryProperty.BorderEndRadius] = RadiusCorners.TopRight | RadiusCorners.BottomRight,
            [ArbitraryProperty.BorderStartStartRadius] = RadiusCorners.TopLeft,
            [ArbitraryProperty.BorderStartEndRadius] = RadiusCorners.TopRight,
            [ArbitraryProperty.BorderEndStartRadius] = RadiusCorners.BottomLeft,
            [ArbitraryProperty.BorderEndEndRadius] = RadiusCorners.BottomRight,
        };

        // Color-valued counterpart to PropertySetters. Color properties take a
        // StyleColor rather than a StyleLength.
        private static readonly Dictionary<ArbitraryProperty, Action<IStyle, StyleColor>[]> ColorSetters = new()
        {
            [ArbitraryProperty.TextColor] = new Action<IStyle, StyleColor>[] { (s, v) => s.color = v },
            [ArbitraryProperty.BackgroundColor] = new Action<IStyle, StyleColor>[] { (s, v) => s.backgroundColor = v },
            [ArbitraryProperty.BorderColor] = new Action<IStyle, StyleColor>[]
            {
                (s, v) => s.borderTopColor = v, (s, v) => s.borderRightColor = v,
                (s, v) => s.borderBottomColor = v, (s, v) => s.borderLeftColor = v,
            },
            [ArbitraryProperty.BorderTopColor] = new Action<IStyle, StyleColor>[] { (s, v) => s.borderTopColor = v },
            [ArbitraryProperty.BorderRightColor] = new Action<IStyle, StyleColor>[] { (s, v) => s.borderRightColor = v },
            [ArbitraryProperty.BorderBottomColor] = new Action<IStyle, StyleColor>[] { (s, v) => s.borderBottomColor = v },
            [ArbitraryProperty.BorderLeftColor] = new Action<IStyle, StyleColor>[] { (s, v) => s.borderLeftColor = v },
            [ArbitraryProperty.BorderXColor] = new Action<IStyle, StyleColor>[]
            {
                (s, v) => s.borderLeftColor = v, (s, v) => s.borderRightColor = v,
            },
            [ArbitraryProperty.BorderYColor] = new Action<IStyle, StyleColor>[]
            {
                (s, v) => s.borderTopColor = v, (s, v) => s.borderBottomColor = v,
            },
            [ArbitraryProperty.BorderInlineStartColor] = new Action<IStyle, StyleColor>[] { (s, v) => s.borderLeftColor = v },
            [ArbitraryProperty.BorderInlineEndColor] = new Action<IStyle, StyleColor>[] { (s, v) => s.borderRightColor = v },
            [ArbitraryProperty.BorderBlockStartColor] = new Action<IStyle, StyleColor>[] { (s, v) => s.borderTopColor = v },
            [ArbitraryProperty.BorderBlockEndColor] = new Action<IStyle, StyleColor>[] { (s, v) => s.borderBottomColor = v },
        };

        // Where each of ColorSetters' setters reads the value it inherits: the same longhand, read off the parent.
        private static readonly Dictionary<ArbitraryProperty, Func<IResolvedStyle, Color>[]> ColorSources = new()
        {
            [ArbitraryProperty.TextColor] = new Func<IResolvedStyle, Color>[] { s => s.color },
            [ArbitraryProperty.BackgroundColor] = new Func<IResolvedStyle, Color>[] { s => s.backgroundColor },
            [ArbitraryProperty.BorderColor] = new Func<IResolvedStyle, Color>[]
            {
                s => s.borderTopColor, s => s.borderRightColor, s => s.borderBottomColor, s => s.borderLeftColor,
            },
            [ArbitraryProperty.BorderTopColor] = new Func<IResolvedStyle, Color>[] { s => s.borderTopColor },
            [ArbitraryProperty.BorderRightColor] = new Func<IResolvedStyle, Color>[] { s => s.borderRightColor },
            [ArbitraryProperty.BorderBottomColor] = new Func<IResolvedStyle, Color>[] { s => s.borderBottomColor },
            [ArbitraryProperty.BorderLeftColor] = new Func<IResolvedStyle, Color>[] { s => s.borderLeftColor },
            [ArbitraryProperty.BorderXColor] = new Func<IResolvedStyle, Color>[] { s => s.borderLeftColor, s => s.borderRightColor },
            [ArbitraryProperty.BorderYColor] = new Func<IResolvedStyle, Color>[] { s => s.borderTopColor, s => s.borderBottomColor },
            [ArbitraryProperty.BorderInlineStartColor] = new Func<IResolvedStyle, Color>[] { s => s.borderLeftColor },
            [ArbitraryProperty.BorderInlineEndColor] = new Func<IResolvedStyle, Color>[] { s => s.borderRightColor },
            [ArbitraryProperty.BorderBlockStartColor] = new Func<IResolvedStyle, Color>[] { s => s.borderTopColor },
            [ArbitraryProperty.BorderBlockEndColor] = new Func<IResolvedStyle, Color>[] { s => s.borderBottomColor },
        };

        // The border edge each of ColorSources' readers reads, null for a reader of the text or background colour.
        private static readonly Dictionary<ArbitraryProperty, DivideEdge?[]> ColorEdges = new()
        {
            [ArbitraryProperty.BorderColor] = new DivideEdge?[] { DivideEdge.Top, DivideEdge.Right, DivideEdge.Bottom, DivideEdge.Left },
            [ArbitraryProperty.BorderTopColor] = new DivideEdge?[] { DivideEdge.Top },
            [ArbitraryProperty.BorderRightColor] = new DivideEdge?[] { DivideEdge.Right },
            [ArbitraryProperty.BorderBottomColor] = new DivideEdge?[] { DivideEdge.Bottom },
            [ArbitraryProperty.BorderLeftColor] = new DivideEdge?[] { DivideEdge.Left },
            [ArbitraryProperty.BorderXColor] = new DivideEdge?[] { DivideEdge.Left, DivideEdge.Right },
            [ArbitraryProperty.BorderYColor] = new DivideEdge?[] { DivideEdge.Top, DivideEdge.Bottom },
            [ArbitraryProperty.BorderInlineStartColor] = new DivideEdge?[] { DivideEdge.Left },
            [ArbitraryProperty.BorderInlineEndColor] = new DivideEdge?[] { DivideEdge.Right },
            [ArbitraryProperty.BorderBlockStartColor] = new DivideEdge?[] { DivideEdge.Top },
            [ArbitraryProperty.BorderBlockEndColor] = new DivideEdge?[] { DivideEdge.Bottom },
        };

        // What parent paints for the colour a setter writes: the colour a face that holds the slot shows in place of the
        // sentinel in the slot's inline value, else its resolved colour. Asked of the inline slot first, since a colour
        // transition animates the sentinel's own write and the resolved slot is then neither value.
        internal static Color ParentColor(VisualElement parent, ArbitraryProperty property, int index)
        {
            if (property != ArbitraryProperty.TextColor)
            {
                DivideEdge? edge = ColorEdges.TryGetValue(property, out var edges) ? edges[index] : null;
                if (HeldFaceColor(parent, edge, out var shown))
                {
                    return shown;
                }
            }
            return ColorSources[property][index](parent.resolvedStyle);
        }

        // The colour slot of a projected face an edge is: the background (null), then top, right, bottom and left.
        private static int SlotOf(DivideEdge? edge) => edge is { } border ? BorderSlotOf(border) : 0;

#pragma warning disable CS8524 // no discard arm: a new edge has to say which colour slot it is
        private static int BorderSlotOf(DivideEdge edge) => edge switch
        {
            DivideEdge.Top => 1,
            DivideEdge.Right => 2,
            DivideEdge.Bottom => 3,
            DivideEdge.Left => 4,
        };
#pragma warning restore CS8524

        // The colour a silhouette face, a dashed divider's mask or a projected corner face shows on element's background
        // (edge null) or border edge in place of the sentinel it writes to the slot; false where none holds it.
        private static bool HeldFaceColor(VisualElement element, DivideEdge? edge, out Color color)
        {
            // A face leaves an edge a divider masks to the divider, so the divider's colour is asked first.
            if (edge is { } masked && DivideDashPainter.ColorUnderMask(element, masked) is { } under)
            {
                color = under;
                return true;
            }
            if (SilhouetteFaceStash.TryReadFace(element, edge, out color, out _))
            {
                return true;
            }
            var slot = SlotOf(edge);
            if (ProjectedCornerFace.Drawn(element, slot) is { } drawn)
            {
                color = drawn;
                return true;
            }
            return false;
        }

        // A colour read off a live source, which ColorReferenceWatch writes again as the source moves. currentcolor is
        // the element's own text colour, except on the text colour itself, where CSS reads it as the inherited one.
        // inherit is the parent's value of the same longhand; the parent is the one the element is laid out in, past
        // a clip-path wrapper (ClipPathLayoutBox), whose own colours mirror the element's rather than the parent's.
        private static void WriteReferencedColor(VisualElement element, in ArbitraryStyle style,
            Action<IStyle, StyleColor>[] setters)
        {
            var cs = element.style;
            for (var i = 0; i < setters.Length; i++)
            {
                if (TryReferencedColor(element, style, i, out var color))
                {
                    setters[i](cs, new StyleColor(color));
                }
            }
        }

        // The colour the reference at the index-th setter of style's property comes to now; false while it has no
        // source yet, a parent the element is not laid out in.
        private static bool TryReferencedColor(VisualElement element, in ArbitraryStyle style, int index, out Color color)
        {
            var fromParent = style.Reference == ColorReference.Inherit || style.Property == ArbitraryProperty.TextColor;
            var parent = ClipPathLayoutBox.Of(element).hierarchy.parent;
            if (!fromParent)
            {
                color = element.resolvedStyle.color;
            }
            else if (parent == null)
            {
                color = default;
                return false;
            }
            else if (style.Reference == ColorReference.Inherit && IsBorderColor(style.Property)
                && BorderKeepsCurrentColor(parent, style.Property, out var parentAlpha))
            {
                // currentcolor inherits as the keyword, so it reads against this element's own text colour.
                color = element.resolvedStyle.color;
                color.a *= parentAlpha;
            }
            else
            {
                color = ParentColor(parent, style.Property, index);
            }
            color.a *= style.Color.a;
            return true;
        }

        // The colour a layer comes to on element: its reference read now, or the colour it carries.
        internal static Color ColorOf(VisualElement element, in ArbitraryStyle layer)
            => layer.Reference != ColorReference.None && TryReferencedColor(element, layer, 0, out var read) ? read : layer.Color;

        private static bool IsBorderColor(ArbitraryProperty property)
            => property != ArbitraryProperty.TextColor && property != ArbitraryProperty.BackgroundColor;

        // Whether element's border colour at property is named currentcolor by its winning layer (or, through an
        // inherit, its parent's). alpha is the modifier of the currentcolor layer it comes from. Anything else is a
        // colour the parent paints, which an inherit reads off its resolved style.
        private static bool BorderKeepsCurrentColor(VisualElement element, ArbitraryProperty property, out float alpha)
        {
            alpha = 1f;
            if (s_layers.TryGetValue(element, out var map)
                && (TryWinningLayer(map, property, out var own) || TryWinningLayer(map, ArbitraryProperty.BorderColor, out own)))
            {
                if (own.Reference == ColorReference.Inherit)
                {
                    var up = ClipPathLayoutBox.Of(element).hierarchy.parent;
                    return up != null && BorderKeepsCurrentColor(up, property, out alpha);
                }
                alpha = own.Reference == ColorReference.Current ? own.Color.a : 1f;
                return own.Reference == ColorReference.Current;
            }
            return false;
        }

        // Float-valued counterpart to PropertySetters. Border widths are
        // StyleFloat (pixels) rather than StyleLength; the value's unit
        // is ignored (percent border widths are not meaningful).
        private static readonly Dictionary<ArbitraryProperty, Action<IStyle, StyleFloat>[]> FloatSetters = new()
        {
            [ArbitraryProperty.BorderWidth] = new Action<IStyle, StyleFloat>[]
            {
                (s, v) => s.borderTopWidth = v, (s, v) => s.borderRightWidth = v,
                (s, v) => s.borderBottomWidth = v, (s, v) => s.borderLeftWidth = v,
            },
            [ArbitraryProperty.BorderTopWidth] = new Action<IStyle, StyleFloat>[] { (s, v) => s.borderTopWidth = v },
            [ArbitraryProperty.BorderRightWidth] = new Action<IStyle, StyleFloat>[] { (s, v) => s.borderRightWidth = v },
            [ArbitraryProperty.BorderBottomWidth] = new Action<IStyle, StyleFloat>[] { (s, v) => s.borderBottomWidth = v },
            [ArbitraryProperty.BorderLeftWidth] = new Action<IStyle, StyleFloat>[] { (s, v) => s.borderLeftWidth = v },
            // grow-[..] / shrink-[..] are unitless factors.
            [ArbitraryProperty.FlexGrow] = new Action<IStyle, StyleFloat>[] { (s, v) => s.flexGrow = v },
            [ArbitraryProperty.FlexShrink] = new Action<IStyle, StyleFloat>[] { (s, v) => s.flexShrink = v },
            [ArbitraryProperty.SliceScale] = new Action<IStyle, StyleFloat>[] { (s, v) => s.unitySliceScale = v },
        };

        // Integer-valued counterpart to PropertySetters: the nine-slice insets. Slice is here for ClearInline;
        // ApplyInline writes its four edges from the payload itself.
        private static readonly Dictionary<ArbitraryProperty, Action<IStyle, StyleInt>[]> IntSetters = new()
        {
            [ArbitraryProperty.Slice] = new Action<IStyle, StyleInt>[]
            {
                (s, v) => s.unitySliceTop = v, (s, v) => s.unitySliceRight = v,
                (s, v) => s.unitySliceBottom = v, (s, v) => s.unitySliceLeft = v,
            },
            [ArbitraryProperty.SliceX] = new Action<IStyle, StyleInt>[] { (s, v) => s.unitySliceLeft = v, (s, v) => s.unitySliceRight = v },
            [ArbitraryProperty.SliceY] = new Action<IStyle, StyleInt>[] { (s, v) => s.unitySliceTop = v, (s, v) => s.unitySliceBottom = v },
            [ArbitraryProperty.SliceTop] = new Action<IStyle, StyleInt>[] { (s, v) => s.unitySliceTop = v },
            [ArbitraryProperty.SliceRight] = new Action<IStyle, StyleInt>[] { (s, v) => s.unitySliceRight = v },
            [ArbitraryProperty.SliceBottom] = new Action<IStyle, StyleInt>[] { (s, v) => s.unitySliceBottom = v },
            [ArbitraryProperty.SliceLeft] = new Action<IStyle, StyleInt>[] { (s, v) => s.unitySliceLeft = v },
        };

        #endregion

        // Per-element, per-property stack of arbitrary-value layers keyed by priority (ascending). A
        // ConditionalWeakTable auto-drops entries when an element is GC'd; pooled (reused) elements are scrubbed
        // explicitly via ClearAll so no layer ghosts across reuse.
        private sealed class LayerMap : Dictionary<ArbitraryProperty, SortedList<long, ArbitraryStyle>>,
            StyleClassProjection.ILayerHost
        {
            // Per-NAME priority stacks for filter-[name:args] custom filters, in first-application
            // order. Unlike every other arbitrary property, a custom filter cannot share the single
            // FilterCustom slot in the base dictionary above — "dissolve" and "glow" (or a base and a
            // hover layer of the SAME name) would clobber each other. A LIST of (name, stack) entries
            // rather than a dictionary: the entry index IS the compose slot, and lookups are linear (an
            // element realistically carries a handful of names). An entry whose stack has EMPTIED is
            // kept as a tombstone rather than removed — the class-diff path updates a changed token by
            // clearing the old value and applying the new one, and dropping the entry in between would
            // re-slot the name to the end, visibly reordering two co-applied custom filters on the first
            // argument change. Compose skips empty stacks; ClearAll drops the whole map, so tombstones
            // die with the rest of the element's layer state. Lazily allocated: most elements never
            // apply a custom filter.
            public List<(string Name, SortedList<long, ArbitraryStyle> Stack)>? Customs;

            // Whether the filter last composed from this map was dropped for a name no live definition answers.
            public bool FilterChainDropped;

            // The class-list half of the same cascade (StyleClassProjection). It lives here because the two
            // halves decide one outcome together — an inline layer a USS class outranks has to stop
            // painting, and a class an inline layer outranks has to stop counting — and because sharing this
            // map's lifetime means ClearAll scrubs both at once, so no element can reach the pool carrying
            // half a verdict. Null until some payload above the base priority needs one.
            public StyleClassProjection.Model? Projection;

            // Per property, the priority below which every layer is fully overridden by a USS class and must
            // not be written inline. Absent means nothing is masked. Lazily allocated: only an element mixing
            // a bracket value with a variant-applied class ever gets one.
            public Dictionary<ArbitraryProperty, long>? Floors;

            // See WrittenSizeExpressions. Allocated by the first width, height or maximum written.
            public StyleArbitraryValueResolver.WrittenSize[]? WrittenSizes;

            // Per property, the longhands its winning layer writes that a class claims at a key above the layer's.
            // Absent means no class does.
            public Dictionary<ArbitraryProperty, StyleLonghandSet>? Claims;

            // The slots a gap, grid or divide manipulator holds on this element — see Hold. Lazily
            // allocated: only an element one of them writes to gets one.
            public StyleHeldSlots? Holds;

            // What a per-frame driver last wrote, by property, until ReleaseDriven — see ApplyDriven. Lazily
            // allocated: only an element a driver writes through ApplyDriven gets one.
            public Dictionary<ArbitraryProperty, DrivenWrite>? Driven;

            // The containers that re-apply when a class of this element's own changes — see
            // StyleChildOwnership. Lazily allocated: only a claimed child gets one.
            public List<IChildClassWatcher>? Watchers;

            // Set while a winning layer holds a relative length (ArbitraryStyle.Expression) — see
            // ReresolveRelativeLengths.
            public RelativeLengthPoll? RelativePoll;

            // Set while a winning layer reads its colour off a live source (ArbitraryStyle.Reference) — see
            // ReresolveColorReferences.
            public ColorReferenceWatch? ColorWatch;

            // What each writer of the background image last asked for — see BackgroundImageSources. Lazily
            // allocated: only an element something writes a background image to gets one.
            public BackgroundImageSources? BackgroundImage;

            // Watches the image a percentage inset was resolved against — see WatchShownImage. Lazily allocated:
            // only an element holding a percentage inset gets one.
            public ShownImageWatch? ImageWatch;

            private readonly Dictionary<(ArbitraryProperty Property, long Priority), long> _arrivals = new();
            private long _nextArrival;

            public void RecordArrival(ArbitraryProperty property, long priority)
            {
                if (_nextArrival == long.MaxValue)
                {
                    // Keep every live layer's relative age, including layers hidden below a winner.
                    // Compact only at the boundary so ordinary Apply never scans the other layers.
                    var arrivals = new List<KeyValuePair<(ArbitraryProperty, long), long>>(_arrivals);
                    arrivals.Sort((a, z) => a.Value.CompareTo(z.Value));
                    _nextArrival = 0;
                    foreach (var arrival in arrivals)
                    {
                        _arrivals[arrival.Key] = ++_nextArrival;
                    }
                }
                _arrivals[(property, priority)] = ++_nextArrival;
            }

            public long ArrivalOf(ArbitraryProperty property, long priority)
                => _arrivals[(property, priority)];

            public void RemoveArrival(ArbitraryProperty property, long priority)
                => _arrivals.Remove((property, priority));

            public bool HasLayers => Count + (Customs?.Count ?? 0) > 0;

            public void CollectLayers(List<StyleClassProjection.InlineLayer> into)
                => CollectLayerPriorities(this, into);

            public void ApplyFloors(VisualElement element, Dictionary<ArbitraryProperty, long> floors)
                => ApplyProjectionFloors(element, this, floors);
        }

        private static readonly ConditionalWeakTable<VisualElement, LayerMap> s_layers = new();

        // The element's class projection, created (with its layer map) on demand.
        internal static StyleClassProjection.Model GetOrCreateProjection(VisualElement element)
        {
            var map = s_layers.GetValue(element, static _ => new LayerMap());
            return map.Projection ??= new StyleClassProjection.Model(map) { Ruled = MotionPoseSheets.Holds(element) };
        }

        // The element's class projection, or null when nothing has needed one.
        internal static StyleClassProjection.Model? TryGetProjection(VisualElement element)
            => element != null && s_layers.TryGetValue(element, out var map) ? map.Projection : null;

        internal static bool HasImportantInlineOutside(VisualElement element, ArbitraryProperty slot,
            HashSet<ArbitraryProperty> swapped)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                return false;
            }
            var written = StyleArbitraryLonghands.Of(slot);
            foreach (var pair in map)
            {
                if (!HoldsMotionSlot(pair.Key, slot, written))
                {
                    continue;
                }
                foreach (var priority in pair.Value.Keys)
                {
                    var swappedBase = swapped.Contains(pair.Key)
                        && priority <= StyleLayerPriority.WithRule(
                            StyleLayerPriority.ImportantOf(StyleLayerPriority.Base), int.MaxValue);
                    if ((priority & StyleLayerPriority.Important) != 0 && !swappedBase)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // A translate axis is held by its own layers and the both-axis ones, which share its longhand with the other
        // axis's layers; every other slot by the layers writing its longhands.
        private static bool HoldsMotionSlot(ArbitraryProperty property, ArbitraryProperty slot, StyleLonghandSet written)
        {
            if (slot != ArbitraryProperty.TranslateX && slot != ArbitraryProperty.TranslateY)
            {
                return StyleArbitraryLonghands.Of(property).Overlaps(written);
            }
            return property == slot || property == ArbitraryProperty.Translate;
        }

        // The top layer of property on element that a swap does not write: a layer of a property the swap writes
        // counts only under a variant, which the swap's own classes never carry.
        internal static bool TryRestingLayer(VisualElement element, ArbitraryProperty property,
            HashSet<ArbitraryProperty> swapped, out ArbitraryStyle style, out long key)
        {
            style = default;
            key = 0;
            if (!s_layers.TryGetValue(element, out var map))
            {
                return false;
            }
            if (!TryWinningKey(map, property, out style, out key))
            {
                return false;
            }
            return !swapped.Contains(property) || StyleLayerPriority.UnderVariant(key);
        }

        // Whether the element's own important declaration, a layer or a class, writes one of longhands: what an animation
        // does not override.
        internal static bool HoldsImportant(VisualElement element, StyleLonghandSet longhands)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                return false;
            }
            foreach (var pair in map)
            {
                if (StyleArbitraryLonghands.Of(pair.Key).Overlaps(longhands) && HoldsImportantKey(pair.Value.Keys))
                {
                    return true;
                }
            }
            return HoldsImportantClaim(map.Projection, longhands);
        }

        private static bool HoldsImportantKey(IList<long> keys)
        {
            foreach (var key in keys)
            {
                if ((key & StyleLayerPriority.Important) != 0) return true;
            }
            return false;
        }

        private static bool HoldsImportantClaim(StyleClassProjection.Model? projection, StyleLonghandSet longhands)
        {
            if (projection == null)
            {
                return false;
            }
            foreach (var longhand in s_longhands)
            {
                if (longhands.Contains(longhand) && (projection.ClaimOf(longhand) & StyleLayerPriority.Important) != 0)
                {
                    return true;
                }
            }
            return false;
        }

        // Whether a layer on element writes the longhand inline.
        internal static bool HoldsInline(VisualElement element, StyleLonghand longhand)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                return false;
            }
            foreach (var pair in map)
            {
                if (pair.Value.Count > 0 && StyleArbitraryLonghands.Of(pair.Key).Contains(longhand))
                {
                    return true;
                }
            }
            return false;
        }

        // Whether a gesture channel's layer (StyleLayerPriority.Gesture) holds a motion slot on element.
        internal static bool HoldsGestureLayer(VisualElement element, ArbitraryProperty slot)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                return false;
            }
            var written = StyleArbitraryLonghands.Of(slot);
            foreach (var pair in map)
            {
                if (!HoldsMotionSlot(pair.Key, slot, written))
                {
                    continue;
                }
                foreach (var key in pair.Value.Keys)
                {
                    if (StyleLayerPriority.IsGesture(key))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // Whether a gesture channel sets one of longhands on element, by a layer or by a class.
        internal static bool HoldsGesture(VisualElement element, StyleLonghandSet longhands)
        {
            if (!s_layers.TryGetValue(element, out var map)) return false;
            foreach (var pair in map)
            {
                if (!StyleArbitraryLonghands.Of(pair.Key).Overlaps(longhands)) continue;
                foreach (var key in pair.Value.Keys)
                {
                    if (StyleLayerPriority.IsGesture(key)) return true;
                }
            }
            return map.Projection?.HoldsGesture(longhands) == true;
        }

        // Whether a layer holding slot, as HoldsMotionSlot reads it, is in force under a variant.
        internal static bool HoldsVariantLayer(VisualElement element, ArbitraryProperty slot)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                return false;
            }
            var written = StyleArbitraryLonghands.Of(slot);
            foreach (var pair in map)
            {
                if (!HoldsMotionSlot(pair.Key, slot, written))
                {
                    continue;
                }
                foreach (var key in pair.Value.Keys)
                {
                    if (StyleLayerPriority.UnderVariant(key))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        // Reports every registered layer as (property, priority) so the projection can rank inline layers
        // against USS classes. The name-keyed custom-filter stacks are not reported: a registered name is
        // not an ArbitraryProperty, and the whole filter family is held out of the comparison anyway (see
        // StyleArbitraryLonghands), so there would be nothing to rank it against.
        private static void CollectLayerPriorities(LayerMap map, List<StyleClassProjection.InlineLayer> into)
        {
            foreach (var pair in map)
            {
                var priorities = pair.Value.Keys;
                for (var i = 0; i < priorities.Count; i++)
                {
                    into.Add(new StyleClassProjection.InlineLayer(pair.Key, priorities[i]));
                }
            }
            if (map.Customs == null) return;
            foreach (var (_, stack) in map.Customs)
            {
                foreach (var priority in stack.Keys) into.Add(new StyleClassProjection.InlineLayer(ArbitraryProperty.FilterCustom, priority));
            }
        }

        // Installs the projection's verdict about which inline layers a USS class has overridden, and
        // re-resolves the properties whose verdict changed. Re-resolving is what actually removes the inline
        // value that was hiding the winning class, or restores it once the class stops winning.
        private static void ApplyProjectionFloors(
            VisualElement element, LayerMap map, Dictionary<ArbitraryProperty, long> floors)
        {
            var previous = map.Floors;
            if (!SameFloors(previous, floors))
            {
                map.Floors = floors.Count == 0 ? null : new Dictionary<ArbitraryProperty, long>(floors);
                ResolveMoved(element, map, previous, map.Floors);
            }
            // After the floors, which decide the winning layers the claims are measured against.
            var previousClaims = map.Claims;
            map.Claims = ClaimsAbove(map);
            ResolveMoved(element, map, previousClaims, map.Claims);
        }

        // Re-resolves every property whose entry differs between previous and current, an absent map
        // standing for an empty one.
        private static void ResolveMoved<T>(VisualElement element, LayerMap map,
            Dictionary<ArbitraryProperty, T>? previous, Dictionary<ArbitraryProperty, T>? current)
            where T : IEquatable<T>
        {
            if (current != null)
            {
                foreach (var pair in current)
                {
                    if (previous == null || !previous.TryGetValue(pair.Key, out var was) || !was.Equals(pair.Value))
                    {
                        ResolveUndriven(element, pair.Key, map);
                    }
                }
            }
            if (previous == null)
            {
                return;
            }
            foreach (var property in previous.Keys)
            {
                if (current == null || !current.ContainsKey(property))
                {
                    ResolveUndriven(element, property, map);
                }
            }
        }

        // A class claim moving under a transform or an opacity a Motion driver writes inline leaves the driver's
        // value standing; the property is resolved again once the driver lets it go (ReapplyLayeredValues).
        private static void ResolveUndriven(VisualElement element, ArbitraryProperty property, LayerMap map)
        {
            if (!StyleAnimateDriver.PlayDrives(element, AxisSlot(property)))
            {
                ResolveAndApply(element, property, map);
            }
        }

        private static MotionTransitionSlots AxisSlot(ArbitraryProperty property)
        {
            if (property == ArbitraryProperty.Opacity) return MotionTransitionSlots.Opacity;
            if (property == ArbitraryProperty.Rotate) return MotionTransitionSlots.Rotate;
            if (property == ArbitraryProperty.Scale || property == ArbitraryProperty.ScaleX
                || property == ArbitraryProperty.ScaleY) return MotionTransitionSlots.Scale;
            if (property == ArbitraryProperty.Translate || property == ArbitraryProperty.TranslateX
                || property == ArbitraryProperty.TranslateY) return MotionTransitionSlots.Translate;
            return MotionTransitionSlots.None;
        }

        // A class claiming only some of what a winning layer writes changes no floor, so the floors alone would
        // never re-resolve that layer for ClearClaimedLonghands to give the class its longhands; a change in
        // which longhands are claimed does. Null when no class claims anything above a winning layer.
        private static Dictionary<ArbitraryProperty, StyleLonghandSet>? ClaimsAbove(LayerMap map)
        {
            if (map.Projection == null)
            {
                return null;
            }
            Dictionary<ArbitraryProperty, StyleLonghandSet>? claims = null;
            foreach (var pair in map)
            {
                if (!TryWinningLayer(map, pair.Key, out _))
                {
                    continue;
                }
                var top = pair.Value.Keys[pair.Value.Count - 1];
                var written = StyleArbitraryLonghands.Of(pair.Key);
                var claimed = StyleLonghandSet.Empty;
                foreach (var longhand in s_longhands)
                {
                    if (written.Contains(longhand) && map.Projection.ClaimOf(longhand) > top)
                    {
                        claimed = claimed.Union(StyleLonghandSet.Of(longhand));
                    }
                }
                if (!claimed.IsEmpty)
                {
                    (claims ??= new Dictionary<ArbitraryProperty, StyleLonghandSet>())[pair.Key] = claimed;
                }
            }
            return claims;
        }

        private static bool SameFloors(Dictionary<ArbitraryProperty, long>? previous, Dictionary<ArbitraryProperty, long> floors)
        {
            var previousCount = previous?.Count ?? 0;
            if (previousCount != floors.Count)
            {
                return false;
            }
            foreach (var pair in floors)
            {
                if (!previous!.TryGetValue(pair.Key, out var was) || was != pair.Value)
                {
                    return false;
                }
            }
            return true;
        }

        // The highest-priority layer for property, unless a USS class has overridden it. A floor records the
        // highest priority a class beat, and layers die from the bottom up, so the top layer sitting at or
        // below the floor means every layer does.
        private static bool TryWinningLayer(LayerMap map, ArbitraryProperty property, out ArbitraryStyle style)
            => TryWinningKey(map, property, out style, out _);

        // TryWinningLayer, with the winning layer's key.
        private static bool TryWinningKey(LayerMap map, ArbitraryProperty property, out ArbitraryStyle style, out long key)
        {
            style = default;
            key = 0;
            if (!map.TryGetValue(property, out var layers) || layers.Count == 0)
            {
                return false;
            }
            var top = layers.Count - 1;
            if (map.Floors != null && map.Floors.TryGetValue(property, out var floor) && layers.Keys[top] <= floor)
            {
                return false;
            }
            style = layers.Values[top];
            key = layers.Keys[top];
            return true;
        }

        // Registers style at priority for its property and applies the
        // winning (highest-priority) layer inline. Base utilities use StyleLayerPriority.Base
        // (the default); variant manipulators pass their state's priority so a variant layers OVER the base.
        public static void Apply(VisualElement element, in ArbitraryStyle style, long priority = StyleLayerPriority.Base)
        {
            var map = s_layers.GetValue(element, static _ => new LayerMap());
            if (style.Property == ArbitraryProperty.FilterCustom)
            {
                if (FindCustomStack(map, style.Custom!.Name) == null)
                {
                    AddCustomFilterHost(style.Custom.Name, element);
                }
                ApplyCustomFilterLayer(map, style, priority);
            }
            else
            {
                if (!map.TryGetValue(style.Property, out var layers))
                {
                    layers = new SortedList<long, ArbitraryStyle>();
                    map[style.Property] = layers;
                }
                layers[priority] = style;
                map.RecordArrival(style.Property, priority);
            }
            ResolveAndApply(element, style.Property, map);
            Reproject(element, map);
        }

        // Re-runs the class verdict after a layer changed. A new layer can outrank a class that was winning,
        // and a departing one can hand a property back to a class that was suppressed, so the two halves have
        // to be re-derived together. Nothing to do on the vast majority of elements, which never build a
        // projection at all.
        private static void Reproject(VisualElement element, LayerMap map)
        {
            if (map.Projection != null)
            {
                var previousUniform = UniformScaleClassFallback(element);
                StyleClassProjection.OnInlineLayersChanged(element, map.Projection);
                RefreshScaleClassFallback(element, map, previousUniform);
                AuthoredTransform.Resync(element);
            }
        }

        // Per registered name, the elements holding a layer stack under it: a registration change re-resolves
        // those and no others. An element joins a name when its map first holds that name's stack and leaves when
        // ClearAll drops the map, so it is listed once per name. One the collector took without a ClearAll is
        // pruned when its name next grows past twice the size it had at the last prune, or is re-resolved.
        private static readonly Dictionary<string, (List<WeakReference<VisualElement>> Hosts, int Pruned)> s_customFilterHosts = new();

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCustomFilterHosts() => s_customFilterHosts.Clear();
#endif

        private static void AddCustomFilterHost(string name, VisualElement element)
        {
            if (!s_customFilterHosts.TryGetValue(name, out var entry))
            {
                entry = (new List<WeakReference<VisualElement>>(), 0);
            }
            if (entry.Hosts.Count >= 2 * Math.Max(entry.Pruned, 8))
            {
                entry.Hosts.RemoveAll(host => !host.TryGetTarget(out _));
                entry.Pruned = entry.Hosts.Count;
            }
            entry.Hosts.Add(new WeakReference<VisualElement>(element));
            s_customFilterHosts[name] = entry;
        }

        private static void RemoveCustomFilterHosts(VisualElement element, LayerMap map)
        {
            if (map.Customs == null)
            {
                return;
            }
            foreach (var (name, _) in map.Customs)
            {
                if (s_customFilterHosts.TryGetValue(name, out var entry))
                {
                    entry.Hosts.RemoveAll(host => !host.TryGetTarget(out var held) || held == element);
                }
            }
        }

        // Parses every filter-[name:args] layer held under name again against what VelvetFilters now has
        // registered under it, and recomposes each element holding one.
        internal static void ReresolveCustomFilter(string name)
        {
            if (!s_customFilterHosts.TryGetValue(name, out var entry))
            {
                return;
            }
            var hosts = entry.Hosts;
            for (var i = hosts.Count - 1; i >= 0; i--)
            {
                if (!hosts[i].TryGetTarget(out var element) || !s_layers.TryGetValue(element, out var map))
                {
                    hosts.RemoveAt(i);
                    continue;
                }
                var stack = FindCustomStack(map, name);
                if (stack == null || stack.Count == 0)
                {
                    continue;
                }
                for (var k = 0; k < stack.Count; k++)
                {
                    StyleFilterValueParser.TryParseCustomFilter("filter-", stack.Values[k].Custom!.Token.AsSpan(), false, out var style);
                    stack[stack.Keys[k]] = style;
                }
                ApplyCombinedFilter(element, map);
            }
            entry.Pruned = hosts.Count;
            s_customFilterHosts[name] = entry;
        }

        // Registers a filter-[name:args] layer at priority under its own per-name stack (LayerMap.Customs),
        // appending a new entry on the name's first application so the compose order in
        // ApplyCombinedFilter is stable first-application order. A later re-apply — including one after
        // the stack emptied (its tombstone keeps the entry) — reuses the existing entry, preserving the
        // name's original compose slot.
        private static void ApplyCustomFilterLayer(LayerMap map, in ArbitraryStyle style, long priority)
        {
            var name = style.Custom!.Name;
            var stack = FindCustomStack(map, name);
            if (stack == null)
            {
                stack = new SortedList<long, ArbitraryStyle>();
                (map.Customs ??= new List<(string, SortedList<long, ArbitraryStyle>)>()).Add((name, stack));
            }
            stack[priority] = style;
        }

        // The custom filter layer stack registered under name, or null when the name has never been
        // applied to this element. Linear scan by design: see LayerMap.Customs.
        private static SortedList<long, ArbitraryStyle>? FindCustomStack(LayerMap map, string name)
        {
            var customs = map.Customs;
            if (customs == null)
            {
                return null;
            }
            for (var i = 0; i < customs.Count; i++)
            {
                if (customs[i].Name == name)
                {
                    return customs[i].Stack;
                }
            }
            return null;
        }

        // Removes the layer at priority for property and re-applies the
        // next-highest surviving layer (or clears the inline style when none remain). This is what makes a
        // variant turning off fall back to a still-active variant or the base value instead of wiping the
        // property — and what keeps the two translate axes independent.
        // NB FilterCustom layers are name-keyed (LayerMap.Customs) and only clearable through the
        // ArbitraryStyle-aware overload below, which carries the name; the property dictionary this
        // overload operates on never holds them.
        public static void Clear(VisualElement element, ArbitraryProperty property, long priority = StyleLayerPriority.Base)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                ClearInline(element, property);
                return;
            }
            RemoveLayer(map, property, priority);
            ResolveAndApply(element, property, map);
            ReleaseUnusedShownImageWatch(element, map);
            Reproject(element, map);
        }

        // Drops the layer at priority for property without resolving the property again, for a caller that
        // applies a layer for the same property next: the inline value stays what it was until that layer
        // lands. Not for FilterCustom, whose layers are name-keyed (see Clear).
        internal static void Withdraw(VisualElement element, ArbitraryProperty property, long priority)
        {
            if (s_layers.TryGetValue(element, out var map))
            {
                RemoveLayer(map, property, priority);
                ReleaseUnusedShownImageWatch(element, map);
            }
        }

        private static void RemoveLayer(LayerMap map, ArbitraryProperty property, long priority)
        {
            if (map.TryGetValue(property, out var layers))
            {
                layers.Remove(priority);
                map.RemoveArrival(property, priority);
                if (layers.Count == 0) map.Remove(property);
            }
        }

        // Clears the layer an ArbitraryStyle applied, using the parsed value itself rather than just its
        // property. The only case this matters today is FilterCustom, whose value carries the NAME that
        // keys the layer stack to remove — and the name is ALL it reads (never the definition or the
        // arguments); every other property clears exactly like the (property, priority) overload.
        public static void Clear(VisualElement element, in ArbitraryStyle style, long priority = StyleLayerPriority.Base)
        {
            if (style.Property != ArbitraryProperty.FilterCustom)
            {
                Clear(element, style.Property, priority);
                return;
            }
            if (!s_layers.TryGetValue(element, out var map))
            {
                ClearInline(element, style.Property);
                return;
            }
            // The entry is intentionally KEPT when its stack empties (a tombstone holding the name's
            // compose slot): see LayerMap.Customs.
            FindCustomStack(map, style.Custom!.Name)?.Remove(priority);
            ResolveAndApply(element, ArbitraryProperty.FilterCustom, map);
            Reproject(element, map);
        }

        // Re-asserts the winning layer for EVERY property this element still has layers registered for.
        //
        // The release path of a per-frame driver (MotionSpringDriver / BezierTweenDriver) needs this because
        // ClearInline nulls whole shorthand fan-outs — a driven `padding` channel owns all four edges — while an
        // authored longhand (pt-[2px]) is registered against ONE of those edges. Nulling the four and stopping
        // would leave that edge on whatever the driver last wrote, permanently: the layer map still records the
        // authored value, so nothing else re-applies it, and the next unrelated variant release on that property
        // would resurrect it out of nowhere. Re-asserting the whole map instead of the driven properties alone is
        // what makes that correct regardless of which shorthand overlapped which longhand.
        //
        // Reads the map without mutating it, so a driver that never registered a layer leaves it untouched and
        // the recorded cascade stays exactly what the class diff put there. A slot another live driver writes
        // other than through ApplyDriven can be taken back for a frame here, and that driver's next tick re-asserts
        // it; one written through ApplyDriven is written back by the resolve itself (RewriteDriven).
        //
        // The filter family is exempt, for the same reason the class-diff reapply exempts it: re-resolving a
        // filter property runs the combined-filter path, whose tail hands the composed list to the filter
        // transition driver and restarts its tween — so a spring settling beside an in-flight blur would reset
        // that blur to a fresh full duration, and a settle during teardown would start a tick on an element on
        // its way to the pool. No per-frame driver here ever writes `filter` (StyleFilterTransitionDriver owns
        // it), so this family holds nothing of theirs to restore.
        internal static void ReapplyLayeredValues(VisualElement element)
        {
            if (element == null || !s_layers.TryGetValue(element, out var map))
            {
                return;
            }
            foreach (var property in map.Keys)
            {
                if (property == ArbitraryProperty.FilterCustom || IsFilter(property))
                {
                    continue;
                }
                ResolveAndApply(element, property, map);
            }
            // A hold on a slot no layer writes is re-asserted here too: a driver's release nulled it.
            ReassertHolds(element, map, AllSlots);
        }

        private const int AllSlots = -1;

        // The form of ReapplyLayeredValues above for the properties writing one of longhands, for a driver that
        // hands back some of its slots and keeps writing the rest, which a whole-map pass would take back for a
        // frame.
        internal static void ReapplyLayeredValues(VisualElement element, StyleLonghandSet longhands)
        {
            if (element == null || !s_layers.TryGetValue(element, out var map))
            {
                return;
            }
            foreach (var property in map.Keys)
            {
                if (property != ArbitraryProperty.FilterCustom && !IsFilter(property)
                    && StyleArbitraryLonghands.Of(property).Overlaps(longhands))
                {
                    ResolveAndApply(element, property, map);
                }
            }
            ReassertHolds(element, map, AllSlots);
        }

        // A gap, grid or divide manipulator's own write to a slot it owns. Not a layer — HasLayer and the class
        // projection see none of it — but every layer resolve that writes a held slot writes the held value
        // back after it, so a layer that changes once the manipulator has written — a [&>*]: payload turned
        // off — cannot take the slot from it. Yield makes the exception.
        internal static void Hold(VisualElement element, HeldSlot slot, StyleLength value) => Hold(element, slot, value, 0f);

        // The form for a gap's margin, gap being the part of value the gap contributes rather than a space rule:
        // CSS spaces a flex or grid item by its gap and its own margin together, so a driver's margin adds to
        // that part where it replaces the rest.
        internal static void Hold(VisualElement element, HeldSlot slot, StyleLength value, float gap)
        {
            var map = MapOf(element);
            (map.Holds ??= new StyleHeldSlots()).Set(slot, value, gap);
            Reassert(element, map, slot);
        }

        // A flex gap's write, which value shows while the element declares no margin of its own on slot. CSS adds
        // a flex container's gap to its item's own margin, so while a class or a layer of the element's own writes
        // the slot it shows that declaration's value plus gap instead, and follows the declaration as it changes.
        internal static void HoldGap(VisualElement element, HeldSlot slot, StyleLength value, float gap)
        {
            var map = MapOf(element);
            (map.Holds ??= new StyleHeldSlots()).SetGap(slot, value, gap);
            Reassert(element, map, slot);
        }

        // HoldGap on a size slot of a wrapping gap container, which a definite size of the element's own grows by the
        // gap its negative margin takes back. False, holding nothing, where the element declares no size there that
        // can be measured now, or where another manipulator holds the slot (mine says this caller already does).
        internal static bool HoldSizeGap(VisualElement element, HeldSlot slot, float gap, bool mine)
        {
            var map = MapOf(element);
            if (!mine && map.Holds != null && map.Holds.IsHeld(slot))
            {
                return false;
            }
            if (!TryAddToOwn(element, map, slot, gap, out var length) || length.keyword != StyleKeyword.Undefined)
            {
                return false;
            }
            HoldGap(element, slot, length, gap);
            return true;
        }

        internal static void Hold(VisualElement element, HeldSlot slot, StyleFloat value)
        {
            var map = MapOf(element);
            (map.Holds ??= new StyleHeldSlots()).Set(slot, value);
            Reassert(element, map, slot);
        }

        internal static void Hold(VisualElement element, HeldSlot slot, StyleColor value)
        {
            var map = MapOf(element);
            (map.Holds ??= new StyleHeldSlots()).Set(slot, value);
            Reassert(element, map, slot);
        }

        // A slot a driver writes stays the driver's under a hold just taken, so the driver's value goes back over
        // what the previous hold left there: a mask, or the driven margin without the new gap.
        private static void Reassert(VisualElement element, LayerMap map, HeldSlot slot)
        {
            WriteHolds(element, map, StyleHeldSlots.Bit(slot));
            if (map.Holds!.IsDriven(slot))
            {
                RewriteDriven(element, map, StyleLonghandSet.Of(HeldSlotGroups.LonghandOf(slot)));
            }
            FitHeldWidth(element, map);
        }

        // Holds the slot at the sentinel for whatever paints it in the engine's place, as a dashed divider paints
        // its edge: a mask the slot keeps through a drive (ApplyDriven).
        internal static void Mask(VisualElement element, HeldSlot slot)
        {
            var holds = MapOf(element).Holds ??= new StyleHeldSlots();
            holds.Set(slot, new StyleColor(SilhouetteFace.SuppressedColor));
            holds.SetMask(slot);
            holds.Reassert(element.style, StyleHeldSlots.Bit(slot));
        }

        // A per-frame driver's write, which owns what it writes until ReleaseDriven: inline, so every hold and every
        // declaration of the element's own stands down for it and comes back on the release, but a mask and the
        // important ones — an important layer or class DrivenWrite does not exempt, an important divide's hold —
        // which keep what they win, as !important outranks an animation in CSS.
        internal static void ApplyDriven(VisualElement element, in ArbitraryStyle style, bool exit = false)
        {
            // Recorded from the first write, holds or none: a mount's from-pose is written before the container
            // that holds the slot first applies.
            var map = MapOf(element);
            var driven = map.Driven ??= new Dictionary<ArbitraryProperty, DrivenWrite>();
            if (!driven.TryGetValue(style.Property, out var write))
            {
                write = new DrivenWrite(StyleArbitraryLonghands.Of(style.Property));
                write.Capture(map);
                driven.Add(style.Property, write);
            }
            else if (write.Reversing)
            {
                write.Capture(map);
                write.Reversing = false;
            }
            write.Style = style;
            write.Exit = exit;
            var slots = HeldSlotGroups.SlotsOf(style.Property);
            if (slots != 0)
            {
                (map.Holds ??= new StyleHeldSlots()).Drive(slots);
            }
            WriteDriven(element, map, write);
            DivideDashPainter.Drive(element, slots, style.Color);
            // A face a silhouette layer repaints takes the driven colour, its sentinel staying in the slot.
            SilhouetteFaceStash.Retake(element);
        }

        // Ends a driver's ownership of property and nulls what it wrote. The caller re-asserts the element's own
        // layers and holds over the property afterwards (ReapplyLayeredValues). keepsLayered leaves a property a layer
        // holds for that to overwrite: a transition is lost through the unset value between the two, as in
        // FiberNodePatcher.RemoveOutgoingClass.
        internal static void ReleaseDriven(VisualElement element, ArbitraryProperty property, bool keepsLayered = false)
        {
            var slots = HeldSlotGroups.SlotsOf(property);
            DivideDashPainter.Drive(element, slots, null);
            if (s_layers.TryGetValue(element, out var map))
            {
                map.Holds?.Release(slots);
                map.Driven?.Remove(property);
            }
            if (!keepsLayered || !HasLayer(element, property))
            {
                ClearInline(element, property);
            }
            SilhouetteFaceStash.Retake(element);
        }

        // A reversal hand-off: the play now heads back to the pose it left, so that pose's important declarations
        // are its own. The reconciler writes the pose's inline tokens back only after the scheduler hands the play
        // over (RestoreInlineAfterExit follows CancelExit), so every write re-reads them until the play's own next
        // frame (ApplyDriven).
        internal static void Redrive(VisualElement element)
        {
            s_layers.TryGetValue(element, out var map);
            if (map?.Driven == null)
            {
                return;
            }
            foreach (var write in map.Driven.Values)
            {
                write.Reversing = true;
                WriteDriven(element, map, write);
            }
        }

        // Writes what a driver last wrote back over any of longhands a layer or a hold has just written.
        private static void RewriteDriven(VisualElement element, LayerMap map, StyleLonghandSet longhands)
        {
            if (map.Driven == null)
            {
                return;
            }
            foreach (var write in map.Driven.Values)
            {
                if (StyleArbitraryLonghands.Of(write.Style.Property).Overlaps(longhands))
                {
                    WriteDriven(element, map, write);
                }
            }
        }

        private static void WriteDriven(VisualElement element, LayerMap map, DrivenWrite write)
        {
            if (write.Reversing)
            {
                write.Capture(map);
            }
            ApplyInline(element, write.Style);
            YieldToImportant(element, map, write);
            WriteOverHolds(element, map, write);
        }

        // A driver's write, and the important layers and class claims of the element's own it found on its
        // longhands when its play first wrote, or at a reversal's hand-off (Redrive), which YieldToImportant does
        // not give way to: a play's own important pose is among them, since StyleAnimationScheduler adds the pose's
        // classes before the play's first write, and giving way to it would hold the element at the pose's end
        // value for the whole play.
        private sealed class DrivenWrite
        {
            public ArbitraryStyle Style;

            // Set by Redrive until the play's next frame.
            public bool Reversing;

            // Whether an exit writes this, which a gesture channel does not outrank.
            public bool Exit;

            private readonly StyleLonghandSet _longhands;
            private readonly List<(ArbitraryProperty Property, long Key)> _layers = new();
            private readonly Dictionary<StyleLonghand, long> _claims = new();

            public DrivenWrite(StyleLonghandSet longhands) => _longhands = longhands;

            public void Capture(LayerMap map)
            {
                var longhands = _longhands;
                _layers.Clear();
                _claims.Clear();
                foreach (var pair in map)
                {
                    if (!StyleArbitraryLonghands.Of(pair.Key).Overlaps(longhands))
                    {
                        continue;
                    }
                    foreach (var key in pair.Value.Keys)
                    {
                        if ((key & StyleLayerPriority.Important) != 0)
                        {
                            _layers.Add((pair.Key, key));
                        }
                    }
                }
                if (map.Projection == null)
                {
                    return;
                }
                foreach (var longhand in s_longhands)
                {
                    var claim = map.Projection.ClaimOf(longhand);
                    if (longhands.Contains(longhand) && (claim & StyleLayerPriority.Important) != 0)
                    {
                        _claims[longhand] = claim;
                    }
                }
            }

            // A gesture channel's layer or class outranks every drive but an exit's, whenever it arrived: a play
            // leaves a value a gesture state sets alone, as Framer Motion protects it from the element's animate and
            // variants and not from its exit.
            public bool Outranks(ArbitraryProperty property, long key)
                => (!Exit && StyleLayerPriority.IsGesture(key))
                    || ((key & StyleLayerPriority.Important) != 0 && !_layers.Contains((property, key)));

            public bool Outranks(StyleLonghand longhand, long claim)
            {
                var known = _claims.TryGetValue(longhand, out var found);
                return (!Exit && StyleLayerPriority.IsGesture(claim))
                    || ((claim & StyleLayerPriority.Important) != 0 && (!known || claim > found));
            }
        }

        // Reused by every YieldToImportant: it resolves nothing re-entrantly.
        private static readonly List<(long Key, ArbitraryStyle Style)> s_importantWinners = new();

        // Writes back, over a driver's write, what an important declaration of the element's own outranking it wins
        // there (DrivenWrite.Outranks): an important layer's value, or the class an important claim names, by
        // clearing the inline value over it. Between the two the higher key wins, as ResolveSharedLonghands orders
        // them.
        private static void YieldToImportant(VisualElement element, LayerMap map, DrivenWrite write)
        {
            var longhands = StyleArbitraryLonghands.Of(write.Style.Property);
            s_importantWinners.Clear();
            foreach (var pair in map)
            {
                if (pair.Key == ArbitraryProperty.FilterCustom || IsFilter(pair.Key)
                    || !StyleArbitraryLonghands.Of(pair.Key).Overlaps(longhands))
                {
                    continue;
                }
                if (!TryWinningLayer(map, pair.Key, out var style))
                {
                    continue;
                }
                var key = pair.Value.Keys[pair.Value.Count - 1];
                if (write.Outranks(pair.Key, key))
                {
                    s_importantWinners.Add((key, style));
                }
            }
            s_importantWinners.Sort((a, z) => a.Key.CompareTo(z.Key));
            foreach (var (_, style) in s_importantWinners)
            {
                ApplyInline(element, style);
            }
            if (map.Projection == null)
            {
                return;
            }
            foreach (var longhand in s_longhands)
            {
                var claim = map.Projection.ClaimOf(longhand);
                if (!longhands.Contains(longhand) || !write.Outranks(longhand, claim)
                    || OutrankedOn(longhand, claim, s_importantWinners))
                {
                    continue;
                }
                if (s_soleWriters.TryGetValue(longhand, out var sole))
                {
                    ClearInline(element, sole);
                }
            }
        }

        // What the element shows on slot under write before a gap adds to it: the value of an important
        // declaration of the element's own outranking write (DrivenWrite.Outranks), the higher keyed of a layer
        // and a class claim, else the driven value. NaN where it cannot be measured.
        private static float OwnPixels(VisualElement element, LayerMap map, HeldSlot slot, DrivenWrite write)
        {
            var longhand = HeldSlotGroups.LonghandOf(slot);
            var found = TryLayeredWinner(map, slot, out var winner, out var rank);
            var layered = found && write.Outranks(winner.Property, rank);
            var projection = map.Projection;
            var claim = projection?.ClaimOf(longhand) ?? long.MinValue;
            if (projection != null && write.Outranks(longhand, claim) && (!layered || claim > rank))
            {
                return ClaimedPixels(element, projection, longhand, AxisOf(slot));
            }
            return Pixels(element, layered ? winner : write.Style, AxisOf(slot));
        }

        // The pixels the class claiming longhand writes, read as its inline form (TryReadStylesheetClass), so a
        // spacing step takes Velvet's scale as the other rewrites of a stylesheet class do.
        private static float ClaimedPixels(VisualElement element, StyleClassProjection.Model projection,
            StyleLonghand longhand, RelativeLengthAxis axis)
        {
            var claimant = projection.ClaimantOf(longhand);
            if (claimant == null)
            {
                return float.NaN;
            }
            if (!TryReadStylesheetClass(StripImportant(claimant, out _), out _, out var inlineForm))
            {
                return float.NaN;
            }
            return TryParse(inlineForm, out var style) ? Pixels(element, style, axis) : float.NaN;
        }

        // Whether an important declaration of the element's own outranking write wins slot.
        private static bool ImportantWins(LayerMap map, HeldSlot slot, DrivenWrite write)
            => TryLayeredWinner(map, slot, out var winner, out var rank) && write.Outranks(winner.Property, rank)
                || map.Projection != null && write.Outranks(HeldSlotGroups.LonghandOf(slot),
                    map.Projection.ClaimOf(HeldSlotGroups.LonghandOf(slot)));

        // Whether a driver writes slot and an important declaration of the element's own outranking it wins there,
        // so a dashed divider paints the slot in what the slot shows.
        internal static bool ImportantWinsOverDriven(VisualElement element, HeldSlot slot)
        {
            if (!s_layers.TryGetValue(element, out var map) || map.Driven == null)
            {
                return false;
            }
            foreach (var write in map.Driven.Values)
            {
                if ((HeldSlotGroups.SlotsOf(write.Style.Property) & StyleHeldSlots.Bit(slot)) != 0
                    && ImportantWins(map, slot, write))
                {
                    return true;
                }
            }
            return false;
        }

        // Puts back the masks and important holds a driver's write covered, adds a gap to the value a driven
        // margin shows (Hold's gap form), and fits a held width around it (FitHeldWidth).
        private static void WriteOverHolds(VisualElement element, LayerMap map, DrivenWrite write)
        {
            var holds = map.Holds;
            if (holds == null)
            {
                return;
            }
            var slots = HeldSlotGroups.SlotsOf(write.Style.Property);
            ReassertHolds(element, map, slots);
            foreach (var slot in HeldSlotGroups.EverySlot)
            {
                var gap = (slots & StyleHeldSlots.Bit(slot)) != 0 ? holds.DrivenGap(slot) : 0f;
                var own = gap != 0f ? OwnPixels(element, map, slot, write) : float.NaN;
                if (!float.IsNaN(own))
                {
                    WriteLayered(element, slot, new ArbitraryStyle(write.Style.Property, own + gap, LengthUnit.Pixel));
                }
            }
            FitHeldWidth(element, map);
        }

        private static readonly HeldSlot[] s_rowMargins = { HeldSlot.MarginLeft, HeldSlot.MarginRight };

        // A held width that does not compose is a grid column's, which already gives up the part of the child's held margins a space
        // rule writes (StyleHeldSlots.OwnPart): a driven margin replaces that part, so the width gives up what the
        // driven margin shows there instead and the child moves inside its column rather than wrapping out of it.
        private static void FitHeldWidth(VisualElement element, LayerMap map)
        {
            var holds = map.Holds;
            if (holds == null || map.Driven == null || !holds.IsHeld(HeldSlot.Width) || holds.IsDriven(HeldSlot.Width)
                || holds.Composing(StyleHeldSlots.Bit(HeldSlot.Width)) != 0)
            {
                return;
            }
            var width = holds.Length(HeldSlot.Width);
            var fitted = false;
            foreach (var slot in s_rowMargins)
            {
                var write = holds.IsHeld(slot) ? DrivenWriteOn(map, slot) : null;
                var own = write != null ? OwnPixels(element, map, slot, write) : float.NaN;
                if (!float.IsNaN(own))
                {
                    width -= own - holds.OwnPart(slot);
                    fitted = true;
                }
            }
            if (fitted)
            {
                element.style.width = width;
            }
        }

        private static DrivenWrite? DrivenWriteOn(LayerMap map, HeldSlot slot)
        {
            foreach (var write in map.Driven!.Values)
            {
                if ((HeldSlotGroups.SlotsOf(write.Style.Property) & StyleHeldSlots.Bit(slot)) != 0)
                {
                    return write;
                }
            }
            return null;
        }

        // A percentage is taken of the parent's content width, which CompositeWidgetSpacingDirectionPanelTests
        // pins against the engine's own reading of a margin percentage, and of its height for a vertical size slot
        // (AxisOf). NaN until the parent is laid out, and for a keyword or an expression, which name no number here.
        private static float Pixels(VisualElement element, in ArbitraryStyle length,
            RelativeLengthAxis axis = RelativeLengthAxis.Width)
        {
            if (length.Auto || length.Expression != null)
            {
                return float.NaN;
            }
            if (length.Unit == LengthUnit.Pixel)
            {
                return length.Value;
            }
            var parent = element.hierarchy.parent;
            if (parent == null)
            {
                return float.NaN;
            }
            var basis = axis == RelativeLengthAxis.Height ? parent.contentRect.height : parent.contentRect.width;
            return length.Value / 100f * basis;
        }

        // Makes the hold just taken on slot give way to a layer of the element's own: while one writes the slot,
        // that layer's value stands, and the held one returns once the last such layer goes. That is how a
        // zero-specificity Tailwind write (space, divide) gives way to the element's own arbitrary value for as
        // long as it has one. With importantOnly it gives way to an important layer alone, which is how an
        // important divide still yields to a child's own important declaration. The next Hold on the slot takes
        // the yield back.
        internal static void Yield(VisualElement element, HeldSlot slot, bool importantOnly = false)
        {
            var map = s_layers.GetValue(element, static _ => new LayerMap());
            map.Holds?.SetYield(slot, importantOnly);
            ReassertHolds(element, map, StyleHeldSlots.Bit(slot));
        }

        // Writes every held slot among slots back onto the element, except a yielding one a layer of the
        // element's own writes, which takes that layer's value instead.
        private static void ReassertHolds(VisualElement element, LayerMap map, int slots)
        {
            var holds = map.Holds;
            if (holds == null)
            {
                return;
            }
            var yielded = 0;
            foreach (var slot in HeldSlotGroups.EverySlot)
            {
                if (!holds.Yields(slot))
                {
                    continue;
                }
                if (!TryLayeredWinner(map, slot, out var winner, out var rank, ignorePreflight: true)
                    || (holds.YieldsOnlyToImportant(slot) && (rank & StyleLayerPriority.Important) == 0))
                {
                    continue;
                }
                WriteLayered(element, slot, winner);
                yielded |= StyleHeldSlots.Bit(slot);
            }
            WriteHolds(element, map, slots & ~yielded);
            FitHeldWidth(element, map);
            // A dashed divider paints its color from these layers rather than from the slot it holds, so a layer
            // moving under a held color slot has to repaint the element.
            if (holds.HoldsAny(slots & s_colorSlots))
            {
                FaceBorderOverlay.RepaintWith(element);
            }
        }

        // Writes every held slot among slots back onto the element, a gap's (HoldGap) as the declaration of the
        // element's own it adds to where one writes the slot and can be measured.
        private static void WriteHolds(VisualElement element, LayerMap map, int slots)
        {
            var holds = map.Holds!;
            var composing = holds.Composing(slots);
            var composed = 0;
            foreach (var slot in HeldSlotGroups.EverySlot)
            {
                var bit = StyleHeldSlots.Bit(slot);
                if ((composing & bit) == 0)
                {
                    continue;
                }
                if (TryAddToOwn(element, map, slot, holds.GapOf(slot), out var length))
                {
                    StyleHeldSlots.WriteLength(element.style, slot, length);
                    composed |= bit;
                }
            }
            holds.Reassert(element.style, slots & ~composed);
        }

        // The declaration of the element's own on slot plus gap: an `auto` margin stays `auto`, and the slot is not
        // composed while the declaration cannot be measured — a percentage before the parent is laid out.
        private static bool TryAddToOwn(VisualElement element, LayerMap map, HeldSlot slot, float gap,
            out StyleLength length)
        {
            length = default;
            if (!TryOwnLength(element, map, slot, out var own) || own.Keyword != StyleKeyword.Undefined)
            {
                return false;
            }
            if (own.Auto)
            {
                length = new StyleLength(StyleKeyword.Auto);
                return true;
            }
            var pixels = float.NaN;
            if (own.Expression == null)
            {
                pixels = Pixels(element, own, AxisOf(slot));
            }
            else if (StyleRelativeLengths.TryResolve(element, own.Expression, AxisOf(slot), null, out var resolved))
            {
                pixels = resolved.value.value;
            }
            if (float.IsNaN(pixels))
            {
                return false;
            }
            length = new StyleLength(pixels + gap);
            return true;
        }

        // What the element's own declarations put on slot: the class claiming its longhand where that class
        // outranks the winning layer, else that layer. A clip wrapper's are its element's: every length slot is one
        // the element's layers write onto the wrapper (ClipPathLayoutBox.BoxFor).
        private static bool TryOwnLength(VisualElement element, LayerMap map, HeldSlot slot, out ArbitraryStyle own)
        {
            var owner = ClipPathLayoutBox.InnerOf(element);
            if (!ReferenceEquals(owner, element))
            {
                element = owner;
                map = MapOf(owner);
            }
            var layered = TryLayeredWinner(map, slot, out own, out var rank);
            var claimant = OwnClaimant(element, map, HeldSlotGroups.LonghandOf(slot), out var claim);
            if (claimant == null || layered && claim <= rank)
            {
                return layered;
            }
            if (!TryReadStylesheetClass(StripImportant(claimant, out _), out _, out var inlineForm))
            {
                return layered;
            }
            if (!TryParse(inlineForm, out var claimed))
            {
                return layered;
            }
            own = claimed;
            return true;
        }

        // The class of the element's own claiming longhand and the priority it claims it at: the projection's
        // answer, or, while no payload has built one, the ungated base class the stylesheets declare last.
        private static string? OwnClaimant(VisualElement element, LayerMap map, StyleLonghand longhand, out long claim)
        {
            claim = long.MinValue;
            if (map.Projection != null)
            {
                var claimant = map.Projection.ClaimantOf(longhand);
                claim = map.Projection.ClaimOf(longhand);
                return claimant;
            }
            string? best = null;
            foreach (var cls in element.GetClasses())
            {
                if (StyleUtilityProperties.TryGet(cls, out var rule) && rule.Gate == StyleUtilityGate.None
                    && rule.Properties.Contains(longhand)
                    && (best == null || rule.CascadePosition > StyleSpacingPrecedence.CascadePositionOf(best)))
                {
                    best = cls;
                }
            }
            if (best != null)
            {
                claim = StyleLayerPriority.Base;
            }
            return best;
        }

        private static readonly int s_colorSlots = StyleHeldSlots.Bit(HeldSlot.BorderTopColor)
            | StyleHeldSlots.Bit(HeldSlot.BorderRightColor) | StyleHeldSlots.Bit(HeldSlot.BorderBottomColor)
            | StyleHeldSlots.Bit(HeldSlot.BorderLeftColor);

        private static LayerMap MapOf(VisualElement element) => s_layers.GetValue(element, static _ => new LayerMap());

        // Gives a slot back to the cascade: drops any hold on it and writes what the element's own layers
        // resolve to there, or nothing when none does. Gap, grid and divide stop owning a slot through here
        // rather than by writing Null, which would erase a layer's value along with their own. Writes the slot
        // alone rather than re-resolving the winner's property.
        internal static void HandBack(VisualElement element, HeldSlot slot)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                StyleHeldSlots.WriteNull(element.style, slot);
                return;
            }
            map.Holds?.Drop(slot);
            // A driver writing the slot keeps it, over a mask the hold had there too; its release re-asserts what
            // is left.
            if (map.Holds != null && map.Holds.IsDriven(slot))
            {
                RewriteDriven(element, map, StyleLonghandSet.Of(HeldSlotGroups.LonghandOf(slot)));
                return;
            }
            var found = TryLayeredWinner(map, slot, out var winner, out var rank);
            if (found && rank != StyleLayerPriority.Preflight)
            {
                WriteLayered(element, slot, winner);
                return;
            }
            StyleHeldSlots.WriteNull(element.style, slot);
            // Preflight's colour is shown through the inline rule, which the null above has reverted.
            if (found)
            {
                BorderPreflight.Place(element, winner);
            }
        }

        // A held length slot takes a percentage of the parent's size on its axis (AxisOf) and stands in for an
        // indefinite one as PropertySetters' setter for its longhand does. A length that cannot be measured yet
        // leaves the slot as it is, as ApplyInline does.
        private static void WriteLayered(VisualElement element, HeldSlot slot, in ArbitraryStyle layer)
        {
            // A colour read off a live source carries only its alpha factor as a payload, so it is resolved here.
            var winner = layer;
            if (layer.Reference != ColorReference.None)
            {
                if (!TryReferencedColor(element, new ArbitraryStyle(PropertyOf(slot), layer.Color, layer.Reference), 0, out var referenced))
                {
                    return;
                }
                winner = new ArbitraryStyle(layer.Property, referenced);
            }
            var length = winner.ToStyleLength();
            if (winner.Expression == null || StyleRelativeLengths.TryResolve(element, winner.Expression,
                    AxisOf(slot), IndefiniteOf(slot), out length))
            {
                StyleHeldSlots.WriteLayered(element.style, slot, length, winner);
            }
        }

        // The single-edge border colour property a held colour slot writes.
        private static ArbitraryProperty PropertyOf(HeldSlot slot)
            => slot == HeldSlot.BorderTopColor ? ArbitraryProperty.BorderTopColor
                : slot == HeldSlot.BorderRightColor ? ArbitraryProperty.BorderRightColor
                : slot == HeldSlot.BorderBottomColor ? ArbitraryProperty.BorderBottomColor
                : ArbitraryProperty.BorderLeftColor;

        private static RelativeLengthAxis AxisOf(HeldSlot slot)
            => slot is HeldSlot.Height or HeldSlot.MinHeight or HeldSlot.MaxHeight
                ? RelativeLengthAxis.Height
                : RelativeLengthAxis.Width;

        // What PropertySetters writes for a percentage of an indefinite size on slot's longhand.
#pragma warning disable CS8524 // no discard arm: a new held slot has to say what its indefinite percentage is
        private static StyleKeyword? IndefiniteOf(HeldSlot slot) => slot switch
        {
            HeldSlot.Width or HeldSlot.Height => StyleKeyword.Auto,
            HeldSlot.MaxWidth or HeldSlot.MaxHeight => StyleKeyword.None,
            HeldSlot.MinWidth or HeldSlot.MinHeight => null,
            HeldSlot.MarginTop or HeldSlot.MarginRight or HeldSlot.MarginBottom or HeldSlot.MarginLeft => null,
            HeldSlot.BorderTopWidth or HeldSlot.BorderRightWidth or HeldSlot.BorderBottomWidth
                or HeldSlot.BorderLeftWidth => null,
            HeldSlot.BorderTopColor or HeldSlot.BorderRightColor or HeldSlot.BorderBottomColor
                or HeldSlot.BorderLeftColor => null,
        };
#pragma warning restore CS8524

        internal static bool IsDriven(VisualElement element, HeldSlot slot)
            => s_layers.TryGetValue(element, out var map) && map.Holds != null && map.Holds.IsDriven(slot);

        // Writes back what a hold or a per-frame driver keeps on the four border color slots, which a face
        // layer's release has just nulled along with its own suppression.
        internal static void ReassertBorderColors(VisualElement element)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                return;
            }
            ReassertHolds(element, map, s_colorSlots);
            RewriteDriven(element, map, StyleArbitraryLonghands.Of(ArbitraryProperty.BorderColor));
            BorderPreflight.Reassert(element);
        }

        // The color a hold keeps on slot, or null where none is held there.
        internal static Color? HeldColor(VisualElement element, HeldSlot slot)
            => s_layers.TryGetValue(element, out var map) ? map.Holds?.ColorOf(slot) : null;

        // Drops the hold on slot and leaves what is written there, which code outside Velvet wrote over it.
        internal static void LetGo(VisualElement element, HeldSlot slot)
        {
            if (s_layers.TryGetValue(element, out var map))
            {
                map.Holds?.Drop(slot);
            }
        }

        // Whether what element shows inline on slot is a container's rather than a value of its own: a mask, or a
        // hold giving way to a plain declaration of the element's own (Yield), with no layer of its own over it.
        internal static bool HoldsForContainer(VisualElement element, HeldSlot slot)
            => s_layers.TryGetValue(element, out var map) && map.Holds != null && map.Holds.HoldsForContainer(slot)
                && !TryLayeredWinner(map, slot, out _, out _, ignorePreflight: true);

        // Hands slot back when a gap, grid or divide manipulator holds it on element, and leaves it alone
        // otherwise: an inline value nothing here wrote is not this layer's to clear.
        internal static void HandBackIfHeld(VisualElement element, HeldSlot slot)
        {
            s_layers.TryGetValue(element, out var map);
            var holds = map?.Holds;
            if (holds != null && holds.IsHeld(slot))
            {
                HandBack(element, slot);
            }
        }

        // Whether the highest priority an ungated class of the element's own claims on slot's longhand lies in
        // the important band. Inline layers are not consulted.
        internal static bool DeclaresImportantOwn(VisualElement element, HeldSlot slot)
            => TryGetProjection(element) is { } model
                && (model.ClaimOf(HeldSlotGroups.LonghandOf(slot)) & StyleLayerPriority.Important) != 0;

        // Whether a utility on element's class list sets slot through an ungated bundled USS rule. Tailwind
        // writes space and divide at zero specificity, so such a class of the element's own wins over them
        // there; an arbitrary value's layer does the same through a yielding Hold.
        internal static bool DeclaresOwn(VisualElement element, HeldSlot slot)
        {
            var longhand = HeldSlotGroups.LonghandOf(slot);
            // As a list, whose enumerator is not boxed: a dashed divider asks this on each read of its colour.
            foreach (var cls in element.GetClasses() as List<string> ?? new List<string>(element.GetClasses()))
            {
                if (!StyleUtilityProperties.TryGet(cls, out var rule))
                {
                    continue;
                }
                if (rule.Gate == StyleUtilityGate.None && rule.Properties.Contains(longhand))
                {
                    return true;
                }
            }
            return false;
        }

        internal static void Watch(VisualElement element, IChildClassWatcher watcher)
        {
            var watchers = s_layers.GetValue(element, static _ => new LayerMap()).Watchers ??= new List<IChildClassWatcher>();
            if (!watchers.Contains(watcher))
            {
                watchers.Add(watcher);
            }
        }

        internal static void Unwatch(VisualElement element, IChildClassWatcher watcher)
        {
            s_layers.TryGetValue(element, out var map);
            map?.Watchers?.Remove(watcher);
        }

        // UniformScaleClassFallback and TryGetProjection read one element's layer map, so a caller needing both
        // reads the table once.
        internal static StyleClassProjection.Model? TryGetProjection(VisualElement element, out float? uniformScale)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                uniformScale = null;
                return null;
            }
            uniformScale = UniformScaleClassFallback(element, map);
            return map.Projection;
        }

        internal static float? UniformScaleClassFallback(VisualElement element)
            => s_layers.TryGetValue(element, out var map) ? UniformScaleClassFallback(element, map) : null;

        private static float? UniformScaleClassFallback(VisualElement element, LayerMap map)
        {
            return
                // MUTANT_SURVIVES(equivalent, clause removed): removing the outer axis-presence clause leaves writes unchanged: the three current callers add no axis before refresh, which rejects that capture.
                (map.ContainsKey(ArbitraryProperty.ScaleX) || map.ContainsKey(ArbitraryProperty.ScaleY))
                ? UniformScaleFromClasses(element)
                : null;
        }

        // Re-applies every container watching element after its class list changed. A copy is walked, because a
        // re-apply can claim or release the element and so edit the list.
        internal static void NotifyClassesChanged(VisualElement element, float? previousUniform = null)
        {
            AuthoredTransform.Resync(element);
            s_layers.TryGetValue(element, out var map);
            if (map != null)
            {
                RefreshScaleClassFallback(element, map, previousUniform);
            }
            var watchers = map?.Watchers;
            if (watchers == null)
            {
                return;
            }
            foreach (var watcher in watchers.ToArray())
            {
                watcher.Reapply();
            }
        }

        // Hands back every slot held on element. For an element the reconciler removes: its claim is dropped
        // with the rest of its side tables, so the container that holds a slot on it cannot release it later.
        internal static void HandBackAll(VisualElement element)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                return;
            }
            var holds = map.Holds;
            if (holds == null)
            {
                return;
            }
            foreach (var slot in HeldSlotGroups.EverySlot)
            {
                if (holds.IsHeld(slot))
                {
                    HandBack(element, slot);
                }
            }
        }

        // What the element's own layers resolve slot to, ignoring any hold on it: the value HandBack would
        // leave there. Null when no layer writes it.
        internal static ArbitraryStyle? ResolveLayered(VisualElement element, HeldSlot slot)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                return null;
            }
            return TryLayeredWinner(map, slot, out var winner) ? winner : null;
        }

        // The form of ResolveLayered above that answers what a hold yielding on slot gives way to (Yield): with
        // importantOnly, an important layer alone.
        internal static ArbitraryStyle? ResolveLayered(VisualElement element, HeldSlot slot, bool importantOnly,
            bool ignorePreflight = false)
        {
            if (!s_layers.TryGetValue(element, out var map)
                || !TryLayeredWinner(map, slot, out var winner, out var rank, ignorePreflight))
            {
                return null;
            }
            return importantOnly && (rank & StyleLayerPriority.Important) == 0 ? null : winner;
        }

        private static bool TryLayeredWinner(LayerMap map, HeldSlot slot, out ArbitraryStyle winner)
            => TryLayeredWinner(map, slot, out winner, out _);

        private static bool TryLayeredWinner(LayerMap map, HeldSlot slot, out ArbitraryStyle winner, out long rank)
            => TryLayeredWinner(map, slot, out winner, out rank, ignorePreflight: false);

        // ignorePreflight leaves out the layer of Tailwind's preflight, which a hold of a container does not give way to:
        // it sits below every rule an author writes.
        private static bool TryLayeredWinner(LayerMap map, HeldSlot slot, out ArbitraryStyle winner, out long rank,
            bool ignorePreflight)
        {
            winner = default;
            rank = long.MinValue;
            var best = long.MinValue;
            var latest = long.MinValue;
            var found = false;
            foreach (var writer in HeldSlotGroups.WritersOf(slot))
            {
                if (!TryWinningLayer(map, writer, out var style))
                {
                    continue;
                }
                var layers = map[writer];
                var priority = layers.Keys[layers.Count - 1];
                if (ignorePreflight && priority == StyleLayerPriority.Preflight)
                {
                    continue;
                }
                var arrival = map.ArrivalOf(writer, priority);
                // MUTANT_SURVIVES(equivalent, boundary): live arrivals are positive and unique, including after compaction; distinct writers cannot tie each other or the initial MinValue sentinel.
                var isNewerArrival = arrival > latest;
                var byCascade = found ? StyleSpacingPrecedence.CompareCascade(writer, winner.Property) : 0;
                if (priority > best || priority == best && (byCascade > 0 || byCascade == 0 && isNewerArrival))
                {
                    winner = style;
                    rank = priority;
                    best = priority;
                    latest = arrival;
                    found = true;
                }
            }
            return found;
        }

        // Whether any layer is registered for property. Uncontaminated for a caller asking about a slot it
        // writes directly rather than through Apply — no manipulator registers a layer.
        internal static bool HasLayer(VisualElement element, ArbitraryProperty property)
            => element != null
                && s_layers.TryGetValue(element, out var map)
                && map.TryGetValue(property, out var layers)
                && layers.Count > 0;

        // HasLayer, except that a layer whose winning value is the `auto` keyword does not count: it holds the
        // property at the value an unset one has.
        internal static bool HasStandingLayer(VisualElement element, ArbitraryProperty property)
        {
            if (!HasLayer(element, property))
            {
                return false;
            }
            return !AutoLayerWins(element, property);
        }

        // The length expressions WriteLength last wrote into an element's width, height, maximum width and maximum
        // height, each with the pixels it resolved to, cleared by ClearInline. A writer that bypasses both (the
        // Motion driver, a style write of the element's own, a clip-path wrapper taking the write) leaves the record
        // behind, so a reader takes an expression only while the inline slot still holds the pixels recorded with it.
        internal readonly struct SizeExpressions
        {
            public SizeExpressions(StyleLengthExpression? specified, StyleLengthExpression? maximum)
            {
                Specified = specified;
                Maximum = maximum;
            }

            public StyleLengthExpression? Specified { get; }

            public StyleLengthExpression? Maximum { get; }

            public bool ReadsPercentage => (Specified?.ReadsPercentage ?? false) || (Maximum?.ReadsPercentage ?? false);
        }

        internal static SizeExpressions WrittenSizeExpressions(VisualElement element, bool horizontal)
        {
            if (!s_layers.TryGetValue(element, out var map) || map.WrittenSizes == null)
            {
                return default;
            }
            var sizes = map.WrittenSizes;
            var style = element.style;
            return horizontal
                ? new SizeExpressions(
                    StillHeld(sizes[(int)SizeSlot.Width], style.width), StillHeld(sizes[(int)SizeSlot.MaxWidth], style.maxWidth))
                : new SizeExpressions(
                    StillHeld(sizes[(int)SizeSlot.Height], style.height), StillHeld(sizes[(int)SizeSlot.MaxHeight], style.maxHeight));
        }

        // The pixels compared are the same float WriteLength handed the setter, so equality is exact.
        private static StyleLengthExpression? StillHeld(in WrittenSize written, StyleLength inline)
            => written.Expression != null && inline.keyword == StyleKeyword.Undefined
                && inline.value.unit == LengthUnit.Pixel && inline.value.value == written.Pixels
                ? written.Expression
                : null;

        internal struct WrittenSize
        {
            public StyleLengthExpression? Expression;
            public float Pixels;
        }

        private enum SizeSlot
        {
            Width,
            Height,
            MaxWidth,
            MaxHeight,
        }

        private static readonly StyleLonghand[] s_sizeLonghands =
        {
            StyleLonghand.Width, StyleLonghand.Height, StyleLonghand.MaxWidth, StyleLonghand.MaxHeight,
        };

        // The slot a property's setter at index writes among the four, or -1 for a property that writes none of them.
        // Read off the longhands the property writes (StyleArbitraryLonghands), taking them in SizeSlot order, which is
        // the order the setters of `size` are listed in, so a new property is decided by what it writes.
        private static int SizeSlotOf(ArbitraryProperty property, int index)
        {
            var longhands = StyleArbitraryLonghands.Of(property);
            var seen = 0;
            for (var slot = 0; slot < s_sizeLonghands.Length; slot++)
            {
                if (longhands.Contains(s_sizeLonghands[slot]) && seen++ == index)
                {
                    return slot;
                }
            }
            return -1;
        }

        // Records an expression with its pixels; a plain length records nothing and drops what an earlier
        // expression left, which allocates no record where none was ever made.
        private static void NoteSizeWritten(
            VisualElement element, ArbitraryProperty property, int index, StyleLengthExpression? expression, float pixels)
        {
            var slot = SizeSlotOf(property, index);
            if (slot < 0)
            {
                return;
            }
            if (expression == null)
            {
                if (s_layers.TryGetValue(element, out var held) && held.WrittenSizes != null)
                {
                    held.WrittenSizes[slot] = new WrittenSize { Expression = null, Pixels = pixels };
                }
                return;
            }
            var map = s_layers.GetValue(element, static _ => new LayerMap());
            map.WrittenSizes ??= new WrittenSize[4];
            map.WrittenSizes[slot] = new WrittenSize { Expression = expression, Pixels = pixels };
        }

        // Whether the layer that holds property over the element's classes is the `auto` keyword.
        internal static bool AutoLayerWins(VisualElement element, ArbitraryProperty property)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                return false;
            }
            if (!TryWinningLayer(map, property, out var winner))
            {
                return false;
            }
            return winner.Auto;
        }

        // The element's own writers of the background image: a StyleOverrides member, the bg-[addr:…] utilities and a
        // gradient. None is an ArbitraryProperty layer, since a StyleBackground is no ArbitraryStyle payload, so they
        // are ranked here by the same keys (StyleLayerPriority).
        internal sealed class BackgroundImageSources
        {
            public StyleBackground? Override;
            // By layer key, the strongest last.
            public readonly SortedList<long, StyleBackground> Images = new();
            public StyleBackground? Gradient;
            public long GradientKey;
            // What ResolveBackgroundImage last wrote, to tell an inline image a refCallback wrote since.
            public StyleBackground? Written;

            // An image wins a tie with a gradient: Tailwind emits a rule declaring background-image alone after one
            // that declares gradient variables beside it.
            private bool GradientOverImages
                => Gradient != null && (Images.Count == 0 || GradientKey > Images.Keys[Images.Count - 1]);

            public bool ShowsGradient => GradientOverImages && !OverrideOver(GradientKey);

            public StyleBackground Winner()
            {
                if (ShowsGradient)
                {
                    return Gradient!.Value;
                }
                var top = Images.Count - 1;
                if (!GradientOverImages && top >= 0 && !OverrideOver(Images.Keys[top]))
                {
                    return Images.Values[top];
                }
                return Override ?? new StyleBackground(StyleKeyword.Null);
            }

            private bool OverrideOver(long key) => Override != null && StyleLayerPriority.InlineStyle > key;
        }

        // Whether the inline background image is still the one these writers last put there.
        internal static bool ShowsOwnBackground(VisualElement element)
            => s_layers.TryGetValue(element, out var map) && map.BackgroundImage?.Written is { } written
                && element.style.backgroundImage.Equals(written);

        // Whether the element's gradient is the image showing, over an override's and the image utilities'.
        internal static bool ShowsGradient(VisualElement element)
            => s_layers.TryGetValue(element, out var map) && map.BackgroundImage is { ShowsGradient: true };

        // A StyleOverrides.BackgroundImage, or null when the node declares none.
        internal static void WriteBackgroundImageOverride(VisualElement element, StyleBackground? value)
        {
            var sources = BackgroundImageSourcesOf(element, out var map);
            sources.Override = value is { keyword: not StyleKeyword.Null } ? value : null;
            ResolveBackgroundImage(element, map, sources);
        }

        internal static void WriteBackgroundImageLayer(VisualElement element, StyleBackground value, long key)
        {
            var sources = BackgroundImageSourcesOf(element, out var map);
            sources.Images[key] = value;
            ResolveBackgroundImage(element, map, sources);
        }

        internal static void ClearBackgroundImageLayer(VisualElement element, long key)
        {
            if (s_layers.TryGetValue(element, out var map) && map.BackgroundImage is { } sources
                && sources.Images.Remove(key))
            {
                ResolveBackgroundImage(element, map, sources);
            }
        }

        // A gradient's bake, or null when the gradient lets go of the image.
        internal static void WriteGradientImage(VisualElement element, StyleBackground? value, long key)
        {
            var sources = BackgroundImageSourcesOf(element, out var map);
            sources.Gradient = value;
            sources.GradientKey = key;
            ResolveBackgroundImage(element, map, sources);
        }

        private static BackgroundImageSources BackgroundImageSourcesOf(VisualElement element, out LayerMap map)
        {
            map = s_layers.GetValue(element, static _ => new LayerMap());
            return map.BackgroundImage ??= new BackgroundImageSources();
        }

        private static void ResolveBackgroundImage(VisualElement element, LayerMap map, BackgroundImageSources sources)
        {
            var winner = sources.Winner();
            element.style.backgroundImage = winner;
            sources.Written = winner;
            // Resolved now rather than after the next style pass: NineSlicePercentPanelTests pins that an element
            // the panel has styled lets go of a withdrawn inline image in its resolved style at once.
            ReresolvePercentSlices(element, map);
        }

        internal sealed class ShownImageWatch
        {
            public Background Seen;
        }

        // Static, so registering one again is a no-op; each looks the element's current layer map up rather than
        // holding one.
        private static readonly EventCallback<GeometryChangedEvent> s_recheckOnGeometry =
            evt => RecheckShownImage((VisualElement)evt.currentTarget);

        private static readonly EventCallback<CustomStyleResolvedEvent> s_recheckOnStyle =
            evt => RecheckShownImage((VisualElement)evt.currentTarget);

        internal const string ShownImageMarkerClass = "velvet-slice-percent";

        // An image Velvet does not write — a stylesheet's, or one a refCallback set — reaches the resolved style
        // or the inline slot without passing through ResolveBackgroundImage, so a percentage inset is checked
        // again whenever the element is restyled or its geometry changes. The restyle arrives only through the
        // marker class's custom property in _backgrounds.uss, the way LeadingLengthProbe's does.
        private static void WatchShownImage(VisualElement element)
        {
            var map = s_layers.GetValue(element, static _ => new LayerMap());
            if (map.ImageWatch is { } watching)
            {
                watching.Seen = ShownImage(element);
                return;
            }
            map.ImageWatch = new ShownImageWatch { Seen = ShownImage(element) };
            element.AddToClassList(ShownImageMarkerClass);
            element.RegisterCallback(s_recheckOnGeometry);
            element.RegisterCallback(s_recheckOnStyle);
        }

        // The watch and its marker go with the last percentage inset layer, wherever it sat in the stack.
        private static void ReleaseUnusedShownImageWatch(VisualElement element, LayerMap map)
        {
            if (map.ImageWatch == null || Array.Exists(s_sliceInsetProperties,
                    property => map.TryGetValue(property, out var layers)
                        && System.Linq.Enumerable.Any(layers.Values, layer => layer.PercentEdges != 0)))
            {
                return;
            }
            map.ImageWatch = null;
            ReleaseShownImageWatch(element);
        }

        // The cleaner's, ahead of ClearAll, which drops the watch with the rest of the layer map. The marker class and
        // the two callbacks are written only by WatchShownImage, in the same step that records the watch, so an
        // element whose layer map holds none has nothing to take off.
        internal static void ReleaseShownImageWatchOf(VisualElement element)
        {
            if (!s_layers.TryGetValue(element, out var map) || map.ImageWatch == null)
            {
                return;
            }
            map.ImageWatch = null;
            ReleaseShownImageWatch(element);
        }

        private static void ReleaseShownImageWatch(VisualElement element)
        {
            element.RemoveFromClassList(ShownImageMarkerClass);
            // MUTANT_SURVIVES(equivalent, line removed): a callback left registered finds no watch and returns.
            element.UnregisterCallback(s_recheckOnGeometry);
            // MUTANT_SURVIVES(equivalent, line removed): the style callback returns the same way.
            element.UnregisterCallback(s_recheckOnStyle);
        }

        private static void RecheckShownImage(VisualElement element)
        {
            if (!s_layers.TryGetValue(element, out var map) || map.ImageWatch is not { } watch
                || ShownImage(element).Equals(watch.Seen))
            {
                return;
            }
            ReresolvePercentSlices(element, map);
        }

        // A percentage inset is of the background image's size, so the slice properties are written again once
        // the image changes; one holding no percentage writes what it wrote before.
        private static void ReresolvePercentSlices(VisualElement element, LayerMap map)
        {
            foreach (var property in s_sliceInsetProperties)
            {
                if (map.ContainsKey(property))
                {
                    ResolveAndApply(element, property, map);
                }
            }
        }

        // The single-value slice properties whose insets are of the image's width.
        private static readonly HashSet<ArbitraryProperty> s_horizontalSlices = new()
        {
            ArbitraryProperty.SliceX, ArbitraryProperty.SliceLeft, ArbitraryProperty.SliceRight,
        };

        private static readonly ArbitraryProperty[] s_sliceInsetProperties =
        {
            ArbitraryProperty.Slice, ArbitraryProperty.SliceX, ArbitraryProperty.SliceY, ArbitraryProperty.SliceTop,
            ArbitraryProperty.SliceRight, ArbitraryProperty.SliceBottom, ArbitraryProperty.SliceLeft,
        };

        // The background image's size, which a percentage inset is of: the inline image, else the resolved one.
        // Zero when there is none.
        private static Vector2 BackgroundImagePixels(VisualElement element)
        {
            var image = ShownImage(element);
            if (image.texture != null)
            {
                return new Vector2(image.texture.width, image.texture.height);
            }
            if (image.sprite != null)
            {
                return image.sprite.rect.size;
            }
            if (image.vectorImage != null)
            {
                return new Vector2(image.vectorImage.width, image.vectorImage.height);
            }
            return image.renderTexture != null
                ? new Vector2(image.renderTexture.width, image.renderTexture.height)
                : Vector2.zero;
        }

        private static Background ShownImage(VisualElement element)
            => element.style.backgroundImage.keyword == StyleKeyword.Undefined
                ? element.style.backgroundImage.value
                : element.resolvedStyle.backgroundImage;

        // One inset as written: the keyword of a keyword value, else the value, resolved against the image's
        // width (horizontal) or height when it is a percentage. A percentage past 100 is read as 100, as
        // border-image-slice reads an inset larger than the image.
        private static StyleInt SliceInset(VisualElement element, in ArbitraryStyle style, float value, int edge,
            bool horizontal)
        {
            if (style.Keyword != StyleKeyword.Undefined)
            {
                return new StyleInt(style.Keyword);
            }
            if ((style.PercentEdges & (1 << edge)) == 0)
            {
                return new StyleInt((int)value);
            }
            WatchShownImage(element);
            var pixels = BackgroundImagePixels(element);
            return new StyleInt(Mathf.RoundToInt(Mathf.Min(value, 100f) / 100f * (horizontal ? pixels.x : pixels.y)));
        }

        // Through the pan loop's gate, which holds the slot while a pan runs.
        private static void WriteRepeat(VisualElement element, in ArbitraryStyle style)
            => StyleAnimateDriver.WriteBackgroundRepeat(element, style.Keyword == StyleKeyword.Undefined
                ? new StyleBackgroundRepeat(new BackgroundRepeat((Repeat)style.Value, (Repeat)style.Value2))
                : new StyleBackgroundRepeat(style.Keyword));

        private static void WriteSliceType(VisualElement element, in ArbitraryStyle style)
            => element.style.unitySliceType = style.Keyword == StyleKeyword.Undefined
                ? new StyleEnum<SliceType>((SliceType)style.Value)
                : new StyleEnum<SliceType>(style.Keyword);

        // Drops all arbitrary-value layers tracked for element. Called when the element is
        // cleaned up / returned to a pool so a later reuse does not inherit a prior consumer's layers.
        public static void ClearAll(VisualElement element)
        {
            if (element != null) PanelScaleWatch.Untrack(element, s_resnapBorderWidths);
            if (element != null) BorderPreflight.Forget(element);
            if (element != null) StyleCustomProperties.Release(element);
            if (element != null) StyleThemeTokens.Unfollow(element);
            if (element != null && s_layers.TryGetValue(element, out var map))
            {
                map.RelativePoll?.Stop();
                map.ColorWatch?.Stop();
                RemoveCustomFilterHosts(element, map);
            }
            if (element != null) s_layers.Remove(element);
            // What the fit records the radius layers as declaring goes with them, as does the record of a play's.
            if (element != null) CornerRadiusFit.Release(element);
            if (element != null) StyleAnimationClassUtils.ForgetShownLayers(element);
        }

        // Resolves an inline-value class token to inline style — arbitrary value first, then background
        // image. When neither resolver claims it, the token is added to the USS class list unless
        // addToClassListFallback is false (the reapply path passes false: an inline-classified token that
        // no resolver owns — e.g. font-[..], owned by StyleFontResolver — must never enter the class list).
        // The caller must have confirmed IsInlineResolved(core) and stripped the important bang; priority
        // is the layer the bang selects (Important when present, Base otherwise). Mirror of ClearClassToken.
        public static void ApplyClassToken(VisualElement element, string core, long priority, bool addToClassListFallback = true)
        {
            if (TryParseLayer(core, out var style))
            {
                Apply(element, in style, priority);
            }
            else if (StyleBackgroundImageResolver.TryParse(core, out var texture))
            {
                StyleBackgroundImageResolver.Apply(element, texture, priority);
            }
            else if (addToClassListFallback)
            {
                element.AddToClassList(StyleClipPathClass.LiveClassName(core, (priority & StyleLayerPriority.Important) != 0));
            }
        }

        // Clears the inline style an inline-value class token applied (see ApplyClassToken), falling back
        // to removing it from the USS class list when neither resolver claims it.
        public static void ClearClassToken(VisualElement element, string core, long priority)
        {
            if (TryParseLayer(core, out var style))
            {
                Clear(element, in style, priority);
            }
            else if (StyleBackgroundImageResolver.TryParse(core, out _))
            {
                StyleBackgroundImageResolver.Clear(element, priority);
            }
            else
            {
                element.RemoveFromClassList(StyleClipPathClass.LiveClassName(core, (priority & StyleLayerPriority.Important) != 0));
            }
        }

        // True for tokens whose resolved property lands in the composed filter family, named presets included.
        // Purely syntactic, so the class-diff reapply's skip decision does not pay the parse it is avoiding.
        internal static bool IsFilterFamilyToken(string core) => StyleFilterValueParser.IsFilterLeaf(core);

        // Applies the winning layer for a property. Translate and scale are special: their axis layers share
        // one inline `translate` / `scale`, so their winners must be composed before that write.
        private static void ResolveAndApply(VisualElement element, ArbitraryProperty property, LayerMap map)
        {
            ResolveAndApplyCore(element, property, map);
            if (property >= ArbitraryProperty.BorderColor && property <= ArbitraryProperty.BorderBlockEndColor)
            {
                BorderPreflight.NoteWritten(element, property);
            }
        }

        // The properties written as a transition list rather than through the setter tables.
        private static bool TryApplyTransitionTiming(VisualElement element, ArbitraryProperty property, LayerMap map)
        {
            switch (property)
            {
                case ArbitraryProperty.TransitionDuration:
                    ApplyTransitionDuration(element, map);
                    return true;
                case ArbitraryProperty.TransitionTimingFunction:
                    ApplyTransitionTimingFunction(element, map);
                    return true;
                default:
                    return false;
            }
        }

        private static void ResolveAndApplyCore(VisualElement element, ArbitraryProperty property, LayerMap map)
        {
            if (!IsFilter(property) && property != ArbitraryProperty.FilterCustom
                && TryWinningLayer(map, property, out var measured) && measured.Measured)
            {
                map.RelativePoll ??= StartRelativePoll(element, map);
            }
            if (property == ArbitraryProperty.TranslateX || property == ArbitraryProperty.TranslateY
                || property == ArbitraryProperty.Translate)
            {
                ApplyCombinedTranslate(element, map);
                return;
            }
            if (property == ArbitraryProperty.Scale || property == ArbitraryProperty.ScaleBoth
                || property == ArbitraryProperty.ScaleX || property == ArbitraryProperty.ScaleY)
            {
                ApplyCombinedScale(element, map);
                return;
            }
            if (property == ArbitraryProperty.FilterCustom || IsFilter(property))
            {
                if (FilterMeasures(map))
                {
                    map.RelativePoll ??= StartRelativePoll(element, map);
                }
                ApplyCombinedFilter(element, map);
                return;
            }
            if (TryApplyTransitionTiming(element, property, map))
            {
                return;
            }
            if (!TryWinningLayer(map, property, out var winner))
            {
                ClearInline(element, property);
            }
            else
            {
                WatchColorReference(element, map, winner);
            }
            var rewritten = ResolveSharedLonghands(element, property, map, out var written);
            RewriteDriven(element, map, written);
            ReassertHolds(element, map, HeldSlotGroups.SlotsOf(property) | rewritten);
            // A write the clip wrapper took (ClipPathLayoutBox.BoxFor) goes back under what is held there.
            var box = ClipPathLayoutBox.Of(element);
            if (ReferenceEquals(box, element))
            {
                return;
            }
            if (s_layers.TryGetValue(box, out var boxMap))
            {
                ReassertHolds(box, boxMap, HeldSlotGroups.SlotsOf(property));
            }
        }

        // A winner naming current or inherit follows what it names, which the watch re-reads.
        private static void WatchColorReference(VisualElement element, LayerMap map, ArbitraryStyle winner)
        {
            if (winner.Reference != ColorReference.None)
            {
                map.ColorWatch ??= new ColorReferenceWatch(element, ReresolveColorReferences);
            }
        }

        private static RelativeLengthPoll StartRelativePoll(VisualElement element, LayerMap map)
            => new(element, ReresolveRelativeLengths, () => BackgroundRoomReading(element, map));

        // The room a background-position percentage is of moves with the image, its size and its repeat, none of which
        // the poll's own capture reads.
        private static int BackgroundRoomReading(VisualElement element, LayerMap map)
        {
            if (!TryWinningLayer(map, ArbitraryProperty.BackgroundPosition, out var position))
            {
                return 0;
            }
            var x = position.Expression is { ReadsPercentage: true } ? BackgroundTile.Room(element, false) : 0f;
            var y = position.Expression2 is { ReadsPercentage: true } ? BackgroundTile.Room(element, true) : 0f;
            return HashCode.Combine(x, y);
        }

        // Reused by every tick: a tick runs alone and resolves nothing re-entrantly.
        private static readonly List<ArbitraryProperty> s_relativeWinners = new();

        // The poll's tick: re-resolves every property a relative length wins once what it measures has moved, and
        // stops the poll once none wins.
        private static void ReresolveRelativeLengths(VisualElement element)
        {
            // MUTANT_SURVIVES(unreachable): a ticking poll always finds its element's map holding a poll.
            // Every poll is stopped where its map lets go of it: by ClearAll, and below once no relative length wins.
            if (!s_layers.TryGetValue(element, out var map) || map.RelativePoll == null)
            {
                return;
            }
            s_relativeWinners.Clear();
            foreach (var property in map.Keys)
            {
                if (!IsFilter(property) && TryWinningLayer(map, property, out var style) && style.Measured)
                {
                    s_relativeWinners.Add(property);
                }
            }
            var filter = FilterMeasures(map);
            if (s_relativeWinners.Count == 0 && !filter)
            {
                map.RelativePoll.Stop();
                map.RelativePoll = null;
                return;
            }
            if (!map.RelativePoll.Moved())
            {
                return;
            }
            var hold = new StyleRelativeLengths.TransitionHold(element);
            try
            {
                foreach (var property in s_relativeWinners)
                {
                    ResolveAndApply(element, property, map);
                }
            }
            finally
            {
                hold.Release();
            }
            // Composed once for every filter layer, and landed at once as the lengths above are.
            if (filter)
            {
                using (StyleFilterEngineWrite.WithoutTransition())
                {
                    ApplyCombinedFilter(element, map);
                }
            }
        }

        // The watch's tick for colours read off a live source: re-writes each property such a colour wins once the
        // colours it reads have moved, and stops the watch once none wins.
        private static void ReresolveColorReferences(VisualElement element)
        {
            // MUTANT_SURVIVES(unreachable): a ticking watch always finds its element's map holding a watch.
            if (!s_layers.TryGetValue(element, out var map) || map.ColorWatch == null)
            {
                return;
            }
            s_relativeWinners.Clear();
            foreach (var property in map.Keys)
            {
                if (TryWinningLayer(map, property, out var style) && style.Reference != ColorReference.None)
                {
                    s_relativeWinners.Add(property);
                }
            }
            if (s_relativeWinners.Count == 0)
            {
                map.ColorWatch.Stop();
                map.ColorWatch = null;
                return;
            }
            if (!map.ColorWatch.Moved() && !BorderPreflight.Lost(element))
            {
                return;
            }
            // Written colours notify the elements reading them (ColorReferenceWatch.NotifyWritten), which re-enter here.
            var winners = s_relativeWinners.ToArray();
            var textColour = false;
            foreach (var property in winners)
            {
                if (!BorderPreflight.YieldsToInline(element, property))
                {
                    ResolveAndApply(element, property, map);
                    textColour |= property == ArbitraryProperty.TextColor;
                }
            }
            // A face the element itself holds in these slots has had its sentinel written over.
            SilhouetteFaceStash.Retake(element);
            // Of the colours a reference writes, the text colour is the one children inherit.
            if (textColour && ReferenceEquals(ColorReferenceWatch.Restyled, element))
            {
                InheritedStyleHash.Refresh(element);
            }
        }

        // Settles every longhand property shares with another property's layers (m-[4px] beside mt-[8px] and
        // mx-[8px]): each ends on its highest-keyed writer, or on the class claiming it above that writer.
        // Returns the held slots written, which the caller reasserts with its own, and every longhand written.
        private static int ResolveSharedLonghands(VisualElement element, ArbitraryProperty property, LayerMap map,
            out StyleLonghandSet written)
        {
            written = StyleArbitraryLonghands.Of(property);
            var writers = ConnectedWriters(property, map);
            if (writers == null)
            {
                // Nothing else writes what this property writes, the common case: only its own winner is left.
                if (!TryWinningKey(map, property, out var own, out var ownKey))
                {
                    return 0;
                }
                ApplyWinner(element, own, ownKey);
                ClearClaimedLonghands(element, map, own.Property, map[property].Keys[map[property].Count - 1]);
                return 0;
            }

            writers.Sort((a, z) =>
            {
                var byKey = a.Key.CompareTo(z.Key);
                if (byKey != 0)
                {
                    return byKey;
                }
                var byCascade = StyleSpacingPrecedence.CompareCascade(a.Style.Property, z.Style.Property);
                return byCascade != 0 ? byCascade : map.ArrivalOf(a.Style.Property, a.Key)
                    .CompareTo(map.ArrivalOf(z.Style.Property, z.Key));
            });
            var slots = 0;
            foreach (var (key, style) in writers)
            {
                ApplyWinner(element, style, key);
                slots |= HeldSlotGroups.SlotsOf(style.Property);
                written = written.Union(StyleArbitraryLonghands.Of(style.Property));
            }
            foreach (var (key, style) in writers)
            {
                ClearClaimedLonghands(element, map, style.Property, key, writers);
            }
            return slots;
        }

        // Writes the layer that won a property at key. Preflight's is shown through the element's inline rule, which an
        // inline value stands over, and no inline value of the element's own is written over.
        private static void ApplyWinner(VisualElement element, in ArbitraryStyle style, long key)
        {
            if (key == StyleLayerPriority.Preflight)
            {
                BorderPreflight.Place(element, style);
                return;
            }
            ApplyInline(element, style);
        }

        // The winning layer of every property connected to property through a shared longhand, however many
        // steps away — a writer re-written can reach a longhand property never touches — with its key; null
        // when nothing else shares one.
        private static readonly HashSet<ArbitraryProperty> s_remainingWriters = new();

        private static List<(long Key, ArbitraryStyle Style)>? ConnectedWriters(ArbitraryProperty property,
            LayerMap map)
        {
            var reached = StyleArbitraryLonghands.Of(property);
            // One set reused across calls, filled through the key collection's own enumerator: a property nothing
            // else shares a longhand with — a StyleOverrides colour beside unrelated layers — allocates nothing.
            var remaining = s_remainingWriters;
            // MUTANT_SURVIVES(equivalent): a member left by an earlier call is either a key of this map, added again
            // here, or sits unremoved through every pass, and a pass compares the count only against its own start.
            remaining.Clear();
            foreach (var key in map.Keys)
            {
                remaining.Add(key);
            }
            remaining.Remove(property);
            HashSet<ArbitraryProperty>? taken = null;
            // MUTANT_SURVIVES(equivalent, boundary): each productive pass consumes a candidate;
            // an extra pass cannot add a writer after the map-sized closure has finished.
            for (var pass = 0; pass < map.Count; pass++)
            {
                var previousCount = remaining.Count;
                foreach (var pair in map)
                {
                    var longhands = StyleArbitraryLonghands.Of(pair.Key);
                    if (!longhands.Overlaps(reached) || !remaining.Remove(pair.Key))
                    {
                        continue;
                    }
                    (taken ??= new HashSet<ArbitraryProperty>()).Add(pair.Key);
                    reached = reached.Union(longhands);
                }
                if (remaining.Count == previousCount)
                {
                    break;
                }
            }
            if (taken == null)
            {
                return null;
            }
            taken.Add(property);
            var writers = new List<(long Key, ArbitraryStyle Style)>();
            foreach (var connected in taken)
            {
                if (TryWinningLayer(map, connected, out var style))
                {
                    writers.Add((map[connected].Keys[map[connected].Count - 1], style));
                }
            }
            return writers;
        }

        // A class the projection could not floor a writer under, because it claims only some of what the writer
        // writes (md:pt-6 beside p-[12px]), still outranks that writer on the longhands it claims. Each such
        // longhand the writer ended up owning is cleared, so the class shows through.
        private static void ClearClaimedLonghands(VisualElement element, LayerMap map, ArbitraryProperty writer,
            long key, List<(long Key, ArbitraryStyle Style)>? others = null)
        {
            if (map.Projection == null)
            {
                return;
            }
            var written = StyleArbitraryLonghands.Of(writer);
            foreach (var longhand in s_longhands)
            {
                if (written.Contains(longhand) && map.Projection.ClaimOf(longhand) > key
                    && !OutrankedOn(longhand, key, others) && s_soleWriters.TryGetValue(longhand, out var sole))
                {
                    ClearInline(element, sole);
                }
            }
        }

        // Whether another writer holds longhand above key, in which case the longhand is that one's to answer for.
        private static bool OutrankedOn(StyleLonghand longhand, long key, List<(long Key, ArbitraryStyle Style)>? others)
        {
            if (others == null)
            {
                return false;
            }
            foreach (var (otherKey, style) in others)
            {
                if (otherKey > key && StyleArbitraryLonghands.Of(style.Property).Contains(longhand))
                {
                    return true;
                }
            }
            return false;
        }

        private static readonly StyleLonghand[] s_longhands = (StyleLonghand[])Enum.GetValues(typeof(StyleLonghand));

        // The property writing a longhand and nothing else, where one does: clearing that longhand alone goes
        // through it.
        private static readonly Dictionary<StyleLonghand, ArbitraryProperty> s_soleWriters = BuildSoleWriters();

        private static Dictionary<StyleLonghand, ArbitraryProperty> BuildSoleWriters()
        {
            var sole = new Dictionary<StyleLonghand, ArbitraryProperty>();
            foreach (ArbitraryProperty property in Enum.GetValues(typeof(ArbitraryProperty)))
            {
                var longhands = StyleArbitraryLonghands.Of(property);
                foreach (var longhand in s_longhands)
                {
                    if (longhands == StyleLonghandSet.Of(longhand) && !sole.ContainsKey(longhand))
                    {
                        sole.Add(longhand, property);
                    }
                }
            }
            return sole;
        }

        private static void ApplyCombinedTranslate(VisualElement element, LayerMap map)
        {
            var hasX = TryWinningAxis(map, ArbitraryProperty.TranslateX, out var xw);
            var hasY = TryWinningAxis(map, ArbitraryProperty.TranslateY, out var yw);
            if (!hasX && !hasY)
            {
                element.style.translate = StyleKeyword.Null;
                return;
            }
            // Both axes are written by one translate declaration, which a rejected value holding either one makes
            // invalid, leaving no translation.
            if ((hasX && xw.Rejected) || (hasY && yw.Rejected))
            {
                element.style.translate = new StyleTranslate(StyleKeyword.None);
                return;
            }
            // A keyword axis is an axis at its initial value, which translates by nothing. A translate's percentage is
            // of the element's own box.
            if (!TryAxisLength(element, hasX && xw.Keyword == StyleKeyword.Undefined, xw, element.layout.width, out var x)
                || !TryAxisLength(element, hasY && yw.Keyword == StyleKeyword.Undefined, yw, element.layout.height, out var y))
            {
                return;
            }
            element.style.translate = new Translate(x, y);
        }

        // One axis of a translate: none, the length written, or what the element measures it to, false until it can.
        private static bool TryAxisLength(VisualElement element, bool has, in ArbitraryStyle winner, float box, out Length length)
        {
            if (!has || winner.Expression == null)
            {
                length = has ? new Length(winner.Value, winner.Unit) : new Length(0f);
                return true;
            }
            var measured = StyleRelativeLengths.TryMeasure(element, winner.Expression, box, out var px);
            length = new Length(px);
            return measured;
        }

        // The layer holding one translate axis: the winning layer of the axis or of Translate, which writes both,
        // whichever has the higher key, the axis on a tie (see ArbitraryProperty.Translate).
        private static bool TryWinningAxis(LayerMap map, ArbitraryProperty axis, out ArbitraryStyle style)
        {
            var hasAxis = TryWinningKey(map, axis, out style, out var axisKey);
            if (TryWinningKey(map, ArbitraryProperty.Translate, out var both, out var bothKey) && (!hasAxis || bothKey > axisKey))
            {
                style = both;
                return true;
            }
            return hasAxis;
        }

        // The layer holding one scale axis, as TryWinningAxis picks for translate: the axis's own or a negated uniform
        // preset writing both (ArbitraryProperty.ScaleBoth), whichever has the higher key, the axis on a tie.
        private static bool TryWinningScaleAxis(LayerMap map, ArbitraryProperty axis, out ArbitraryStyle style, out long key)
        {
            var hasAxis = TryWinningKey(map, axis, out style, out key);
            if (TryWinningKey(map, ArbitraryProperty.ScaleBoth, out var both, out var bothKey) && (!hasAxis || bothKey > key))
            {
                style = both;
                key = bothKey;
                return true;
            }
            return hasAxis;
        }

        private static void ApplyCombinedScale(VisualElement element, LayerMap map)
        {
            var hasX = TryWinningScaleAxis(map, ArbitraryProperty.ScaleX, out var xw, out _);
            var hasY = TryWinningScaleAxis(map, ArbitraryProperty.ScaleY, out var yw, out _);
            if (!hasX && !hasY && !TryWinningLayer(map, ArbitraryProperty.Scale, out _))
            {
                AuthoredTransform.SetScale(element, StyleKeyword.Null);
                return;
            }
            if (TryDrawnScaleBracket(map, out var uw))
            {
                // A keyword is scale at its initial value, which scales by one.
                var factor = uw.Keyword == StyleKeyword.Undefined ? uw.Value : 1f;
                AuthoredTransform.SetScale(element, new Scale(new Vector2(factor, factor)));
                return;
            }
            // As for translate, over the scale declaration the axes share; a uniform scale-<n> writes that same
            // declaration, so none of it is drawn.
            if ((hasX && xw.Rejected) || (hasY && yw.Rejected))
            {
                AuthoredTransform.SetScale(element, new StyleScale(StyleKeyword.None));
                return;
            }
            var uniform = UniformScaleFromClasses(element);
            // A keyword axis is an axis at its initial value, which scales by one.
            var x = hasX ? (xw.Keyword == StyleKeyword.Undefined ? xw.Value : 1f) : uniform;
            var y = hasY ? (yw.Keyword == StyleKeyword.Undefined ? yw.Value : 1f) : uniform;
            AuthoredTransform.SetScale(element, new Scale(new Vector2(x, y)));
        }

        // scale-[…] declares scale itself rather than the axis variables, and Tailwind emits it after an axis utility
        // of the same rank, so at or above every axis layer it is drawn alone; below one, the axis utility's
        // declaration replaces it and it supplies neither axis.
        private static bool TryDrawnScaleBracket(LayerMap map, out ArbitraryStyle bracket)
        {
            var hasX = TryWinningScaleAxis(map, ArbitraryProperty.ScaleX, out _, out var xKey);
            var hasY = TryWinningScaleAxis(map, ArbitraryProperty.ScaleY, out _, out var yKey);
            return TryWinningKey(map, ArbitraryProperty.Scale, out bracket, out var bracketKey)
                && (!hasX || bracketKey >= xKey) && (!hasY || bracketKey >= yKey);
        }

        private static void RefreshScaleClassFallback(VisualElement element, LayerMap map, float? previousUniform)
        {
            if (previousUniform.HasValue && !TryDrawnScaleBracket(map, out _)
                && TryWinningScaleAxis(map, ArbitraryProperty.ScaleX, out _, out _)
                    != TryWinningScaleAxis(map, ArbitraryProperty.ScaleY, out _, out _)
                && previousUniform.Value != UniformScaleFromClasses(element))
            {
                ApplyCombinedScale(element, map);
            }
        }

        // A uniform scale-<n> writes both axes' variables; a scale-x-* or scale-y-* layer above it takes one axis, and
        // the projection then takes the class off the element, so the other axis is read from the class the
        // projection holds highest rather than from the live list. Two held at one key settle by the stylesheet's
        // order, as the live list does below.
        private static float UniformScaleFromClasses(VisualElement element)
        {
            if (TryGetProjection(element)?.Strongest(UniformScalePlace) is { } held)
            {
                TryGetUniformScalePreset(held, out var strongest);
                return strongest;
            }
            var uniform = 1f;
            var position = -1;
            foreach (var cls in element.GetClasses())
            {
                if (TryGetUniformScalePreset(cls, out var scale)
                    // MUTANT_SURVIVES(equivalent, boundary): each recognized uniform preset has a distinct generated cascade position; a tie repeats the same factor.
                    && StyleUtilityProperties.TryGet(cls, out var rule) && rule.CascadePosition > position)
                {
                    uniform = scale;
                    position = rule.CascadePosition;
                }
            }
            return uniform;
        }

        private static int UniformScalePlace(string cls)
        {
            if (!TryGetUniformScalePreset(cls, out _))
            {
                return -1;
            }
            return StyleUtilityProperties.TryGet(cls, out var rule) ? rule.CascadePosition : -1;
        }

        private static bool TryGetUniformScalePreset(string cls, out float scale)
        {
            scale = 1f;
            return cls.StartsWith("scale-", StringComparison.Ordinal)
                && TryGetAxisScale(cls.AsSpan("scale-".Length), out scale);
        }

        // transition-duration is a StyleList<TimeValue> (not a StyleLength), so the winning duration-[..] layer
        // is written out-of-band as a single-element list. The stored Value is in SECONDS. No null layer -> clear.
        private static void ApplyTransitionDuration(VisualElement element, LayerMap map)
        {
            StyleList<TimeValue> duration = StyleKeyword.Null;
            if (TryWinningLayer(map, ArbitraryProperty.TransitionDuration, out var winner))
            {
                duration = winner.Keyword == StyleKeyword.Undefined
                    ? new List<TimeValue> { new TimeValue(winner.Value, TimeUnit.Second) }
                    : new StyleList<TimeValue>(winner.Keyword);
            }
            element.style.transitionDuration = duration;
            var box = ClipPathLayoutBox.Of(element);
            if (box != element)
            {
                box.style.transitionDuration = duration;
            }
            if (duration.keyword != StyleKeyword.Null)
            {
                StyleTransitionBehavior.Watch(element);
                StyleTransitionBehavior.Watch(box);
            }
        }

        // transition-timing-function is a StyleList<EasingFunction>, which names a keyword and not a curve: the winning
        // ease-[..] layer leaves the keyword nearest its curve and hands the curve itself to StyleEaseCurve, which has
        // the engine ease the transition along it. No winning layer clears both.
        private static void ApplyTransitionTimingFunction(VisualElement element, LayerMap map)
        {
            StyleList<EasingFunction> timing = StyleKeyword.Null;
            EaseFunction? curve = null;
            var mode = EasingMode.Ease;
            if (TryWinningLayer(map, ArbitraryProperty.TransitionTimingFunction, out var winner))
            {
                if (winner.Keyword == StyleKeyword.Undefined)
                {
                    curve = EaseFunction.FromLayer(winner.Value, winner.Value2, winner.Value3, winner.Value4);
                    mode = StyleEaseCurve.NearestMode(curve.Value);
                    timing = new List<EasingFunction> { new EasingFunction(mode) };
                }
                else
                {
                    timing = new StyleList<EasingFunction>(winner.Keyword);
                }
            }
            element.style.transitionTimingFunction = timing;
            StyleEaseCurve.SetLayer(element, curve, mode);
        }

        private static bool IsFilter(ArbitraryProperty p) => s_filterSet.Contains(p);

        internal static bool ComposesFilter(ArbitraryProperty p) => p == ArbitraryProperty.FilterCustom || IsFilter(p);

        // The layers of a filter property, or null where it has none or a rule outranks them all.
        private static SortedList<long, ArbitraryStyle>? FilterLayers(LayerMap map, ArbitraryProperty property)
        {
            if (!map.TryGetValue(property, out var layers) || layers.Count == 0) return null;
            return layers.Keys[layers.Count - 1] > FilterFloor(map, property) ? layers : null;
        }

        private static long FilterFloor(LayerMap map, ArbitraryProperty property)
            => map.Floors?.TryGetValue(property, out var floor) == true ? floor : long.MinValue;

        // CSS composes filter functions left-to-right into one `filter` property; UITK matches (one
        // StyleList<FilterFunction>). Each filter-* utility is its own layer, so they are gathered here in a
        // fixed canonical order (the standard CSS filter order) into a single list — a missing one is just
        // skipped. An empty result clears the inline filter.
        private static readonly ArbitraryProperty[] s_filterOrder =
        {
            ArbitraryProperty.FilterBlur,
            ArbitraryProperty.FilterBrightness,
            ArbitraryProperty.FilterContrast,
            ArbitraryProperty.FilterGrayscale,
            ArbitraryProperty.FilterHueRotate,
            ArbitraryProperty.FilterInvert,
            ArbitraryProperty.FilterSaturate,
            ArbitraryProperty.FilterSepia,
        };

        // s_filterOrder's members plus the drop-shadow pair, whose two stacks AppendDropShadows reads together
        // rather than one function per property. Declared after s_filterOrder so the textual static-init order
        // is satisfied.
        private static readonly HashSet<ArbitraryProperty> s_filterSet = new(s_filterOrder)
        {
            ArbitraryProperty.FilterDropShadow,
            ArbitraryProperty.FilterDropShadowColor,
        };

        // Writes the filter the element's layers compose, variant layers included, or clears it where none remain.
        internal static void RecomposeFilter(VisualElement element)
        {
            if (s_layers.TryGetValue(element, out var map))
            {
                ApplyCombinedFilter(element, map);
            }
            else
            {
                StyleFilterEngineWrite.Write(element, null);
            }
        }

        // CSS interpolates a filter list holding a url() discretely, so a change into or out of a dropped chain is
        // written at once rather than handed to either animator.
        private static void ApplyCombinedFilter(VisualElement element, LayerMap map)
        {
            var wasDropped = map.FilterChainDropped;
            var functions = ComposeFilter(element, map, out var dropped);
            map.FilterChainDropped = dropped;
            if (wasDropped || dropped)
            {
                using (StyleFilterEngineWrite.WithoutTransition())
                {
                    WriteComposedFilter(element, functions);
                }
                return;
            }
            if (LeavesFilterToARule(map))
            {
                StyleFilterTransitionDriver.GiveWay(element);
                return;
            }
            WriteComposedFilter(element, functions);
        }

        // Whether the element has filter utilities and a rule outranks every one.
        private static bool LeavesFilterToARule(LayerMap map)
        {
            var outranked = false;
            foreach (var property in s_filterSet)
            {
                if (!map.TryGetValue(property, out var layers)) continue;
                if (layers.Count == 0) continue;
                if (FilterLayers(map, property) != null) return false;
                outranked = true;
            }
            if (map.Customs == null) return outranked;
            var floor = FilterFloor(map, ArbitraryProperty.FilterCustom);
            foreach (var (_, stack) in map.Customs)
            {
                var top = TopAcceptedLayer(stack);
                if (top < 0) continue;
                if (stack.Keys[top] > floor) return false;
                outranked = true;
            }
            return outranked;
        }

        private static void WriteComposedFilter(VisualElement element, List<FilterFunction>? functions)
        {
            // Velvet's filter tween owns the write when it runs; it reads the current inline list as its
            // from-side, so it must run BEFORE the instant write below (never observing its own write).
            if (!StyleFilterTransitionDriver.TryStartOrRedirect(element, functions))
            {
                StyleFilterEngineWrite.Write(element, functions);
            }
        }

        private static bool HoldsRejectedFilter(LayerMap map)
        {
            foreach (var prop in s_filterOrder)
            {
                if (HoldsRejected(map, prop))
                {
                    return true;
                }
            }
            return HoldsRejected(map, ArbitraryProperty.FilterDropShadow)
                || (HoldsRejected(map, ArbitraryProperty.FilterDropShadowColor) && ReadsDropShadowColour(map));
        }

        // Whether the drop shadow drawn reads --tw-drop-shadow-color, as AppendDropShadows decides it.
        private static bool ReadsDropShadowColour(LayerMap map)
        {
            if (FilterLayers(map, ArbitraryProperty.FilterDropShadow) is not { } sizes) return false;
            if (FilterLayers(map, ArbitraryProperty.FilterDropShadowColor) is not { } colors) return false;
            var top = sizes.Values[sizes.Count - 1].DropShadow;
            if (top == null)
            {
                return false;
            }
            return (!top.Literal || ColourWrites(sizes, colors)) && SizeVariable(sizes) != null;
        }

        // A colour at or above the size's rank replaces the colours a literal size writes.
        private static bool ColourWrites(SortedList<long, ArbitraryStyle> sizes, SortedList<long, ArbitraryStyle> colors)
            => StyleLayerPriority.RankOf(colors.Keys[colors.Count - 1]) >= StyleLayerPriority.RankOf(sizes.Keys[sizes.Count - 1]);

        private static bool HoldsRejected(LayerMap map, ArbitraryProperty property)
        {
            var layers = FilterLayers(map, property);
            return layers?.Values[layers.Count - 1].Rejected == true;
        }

        private static List<FilterFunction>? ComposeFilter(VisualElement element, LayerMap map, out bool dropped)
        {
            dropped = false;
            List<FilterFunction>? functions = null;
            // The built-in functions and the drop shadow are one filter declaration, which a rejected value
            // holding any of them makes invalid; a filter-[name:…] custom is a declaration of its own.
            if (!HoldsRejectedFilter(map))
            {
                foreach (var prop in s_filterOrder)
                {
                    if (FilterLayers(map, prop) is not { } layers) continue;
                    // A keyword layer is the function at its initial value, which Tailwind composes as no function.
                    var winner = layers.Values[layers.Count - 1];
                    if (winner.Keyword == StyleKeyword.Undefined && TryMeasureFilter(element, winner, out var value)
                        && BuildFilter(prop, value) is { } fn)
                    {
                        (functions ??= new List<FilterFunction>()).Add(fn);
                    }
                }
                AppendDropShadows(element, map, ref functions);
            }
            // Customs compose AFTER every built-in, in first-application order — each entry contributing
            // its own highest-priority (winning) layer, the same "last entry in the ascending-by-priority
            // SortedList wins" rule the built-ins use above, just keyed by name instead of by
            // ArbitraryProperty. An empty stack is a tombstone holding its name's compose slot (see
            // LayerMap.Customs). A layer whose registration refuses its arguments is an invalid declaration's,
            // which CSS drops at parse time, so the layer under it wins. A winning layer with no definition
            // names no live filter — never registered, unregistered, or DESTROYED since it was applied, which
            // compares equal to null — and CSS ignores the whole chain when a url() names no filter.
            if (map.Customs == null)
            {
                return functions;
            }
            var floor = FilterFloor(map, ArbitraryProperty.FilterCustom);
            foreach (var (_, stack) in map.Customs)
            {
                var top = TopAcceptedLayer(stack);
                if (top < 0)
                {
                    continue;
                }
                if (stack.Keys[top] <= floor) continue;
                var custom = stack.Values[top].Custom!;
                if (custom.Definition == null)
                {
                    dropped = true;
                    return null;
                }
                (functions ??= new List<FilterFunction>()).Add(BuildCustomFilter(custom));
            }
            return functions;
        }

        // A filter amount, a length the element measures taken as it measures now and clamped at 0, as CSS clamps a
        // math function to the range blur() takes. False until the element can be measured: the function is left out
        // until RelativeLengthPoll finds it laid out.
        private static bool TryMeasureFilter(VisualElement element, in ArbitraryStyle layer, out float value)
        {
            value = layer.Value;
            if (layer.Expression == null)
            {
                return true;
            }
            if (!StyleRelativeLengths.TryMeasure(element, layer.Expression, out value))
            {
                return false;
            }
            value = Mathf.Max(0f, value);
            return true;
        }

        // The offsets and deviation of a shadow, those the element measures taken as it measures now, the deviation
        // clamped at 0. False until the element can be measured, which leaves the shadow out.
        private static bool TryMeasureShadow(VisualElement element, in DropShadowLayer shadow, out float x, out float y,
            out float deviation)
        {
            (x, y, deviation) = (shadow.X, shadow.Y, shadow.Deviation);
            if (shadow.Measured is not { } measured)
            {
                return true;
            }
            if ((measured[0] != null && !StyleRelativeLengths.TryMeasure(element, measured[0]!, out x))
                || (measured[1] != null && !StyleRelativeLengths.TryMeasure(element, measured[1]!, out y))
                || (measured[2] != null && !StyleRelativeLengths.TryMeasure(element, measured[2]!, out deviation)))
            {
                return false;
            }
            deviation = Mathf.Max(0f, deviation);
            return true;
        }

        // Whether a filter layer holds a length the element measures, which RelativeLengthPoll measures again.
        private static bool FilterMeasures(LayerMap map)
        {
            if (FilterLayers(map, ArbitraryProperty.FilterBlur) is { } blurs)
            {
                if (blurs.Values[blurs.Count - 1].Expression != null) return true;
            }
            if (FilterLayers(map, ArbitraryProperty.FilterDropShadow) is not { } sizes) return false;
            // Indexed, as the poll asks this on every tick.
            for (var i = 0; i < sizes.Count; i++)
            {
                if (sizes.Values[i].DropShadow is { Measured: true })
                {
                    return true;
                }
            }
            return false;
        }

        private static int TopAcceptedLayer(SortedList<long, ArbitraryStyle> stack)
        {
            for (var i = stack.Count - 1; i >= 0; i--)
            {
                if (!stack.Values[i].Custom!.Rejected)
                {
                    return i;
                }
            }
            return -1;
        }

        // Tailwind's drop-shadow utilities write variables rather than the filter. A size writes
        // --tw-drop-shadow-size, its colours reading --tw-drop-shadow-color, and a colour writes that colour, scaled by
        // the --tw-drop-shadow-alpha a size's modifier writes. --tw-drop-shadow, which the filter reads, is written by
        // all of them: a literal size writes its own shadows, none writes an empty one, and every other token
        // var(--tw-drop-shadow-size), which none leaves to the size under it. At one rank the colour's rule sorts
        // after the others and wins, so the comparison reads ranks alone, never the rule's place in a key.
        private static void AppendDropShadows(VisualElement element, LayerMap map, ref List<FilterFunction>? functions)
        {
            if (FilterLayers(map, ArbitraryProperty.FilterDropShadow) is not { } sizes) return;
            var definition = BuiltInFilterDefinitions.DropShadow;
            if (definition == null || sizes.Values[sizes.Count - 1].DropShadow is not { } top)
            {
                return;
            }
            Color? variable = null;
            var colorWrites = false;
            // A keyword colour is --tw-drop-shadow-color left without a value, so each shadow takes its fallback.
            var colors = FilterLayers(map, ArbitraryProperty.FilterDropShadowColor);
            if (colors?.Values[colors.Count - 1].Keyword == StyleKeyword.Undefined)
            {
                var color = colors.Values[colors.Count - 1].Color;
                color.a *= AlphaVariable(sizes) ?? 1f;
                variable = color;
                colorWrites = ColourWrites(sizes, colors);
            }
            var literal = top.Literal && !colorWrites;
            var size = literal ? top : SizeVariable(sizes);
            if (size == null)
            {
                return;
            }
            foreach (var shadow in size.Shadows)
            {
                var color = shadow.Color;
                if (!literal)
                {
                    if (variable != null)
                    {
                        color = variable.Value;
                    }
                    else if (size.Alpha != null)
                    {
                        color.a = size.Alpha.Value;
                    }
                }
                if (float.IsNaN(color.r))
                {
                    var current = element.resolvedStyle.color;
                    current.a *= color.a;
                    color = current;
                }
                if (!TryMeasureShadow(element, shadow, out var x, out var y, out var deviation))
                {
                    continue;
                }
                var function = new FilterFunction(definition!);
                function.AddParameter(new FilterParameter(x));
                function.AddParameter(new FilterParameter(y));
                function.AddParameter(new FilterParameter(deviation));
                function.AddParameter(new FilterParameter(color));
                (functions ??= new List<FilterFunction>()).Add(function);
            }
        }

        // The highest layer writing --tw-drop-shadow-size, which none does not.
        private static DropShadowValue? SizeVariable(SortedList<long, ArbitraryStyle> sizes)
        {
            for (var i = sizes.Count - 1; i >= 0; i--)
            {
                if (sizes.Values[i].DropShadow is { Shadows: { Length: > 0 } } size)
                {
                    return size;
                }
            }
            return null;
        }

        // The highest layer declaring a modifier: a size without one leaves --tw-drop-shadow-alpha alone.
        private static float? AlphaVariable(SortedList<long, ArbitraryStyle> sizes)
        {
            for (var i = sizes.Count - 1; i >= 0; i--)
            {
                if (sizes.Values[i].DropShadow?.Alpha is { } alpha)
                {
                    return alpha;
                }
            }
            return null;
        }

        // Builds the FilterFunction for a filter-[name:args] custom filter. The public
        // FilterFunctionDefinition ctor sets type = Custom and customDefinition in one step. Args always
        // carries the FULL declared parameter count — the explicit segments plus a tail padded from the
        // declaration's defaults at parse time — because this public construction path performs none of
        // the padding the engine's USS parser does: an under-filled function stops binding at its
        // parameterCount at render time, leaving whatever value the shared material-property state still
        // holds from a previous draw where the declared default should be.
        private static FilterFunction BuildCustomFilter(CustomFilterValue custom)
        {
            var fn = new FilterFunction(custom.Definition);
            foreach (var arg in custom.Args)
            {
                fn.AddParameter(arg);
            }
            return fn;
        }

        // Null only when a built-in custom-filter shader (brightness/saturate/hue-rotate) is unavailable in the
        // build; the caller drops that layer. Every other branch always returns a value.
        private static FilterFunction? BuildFilter(ArbitraryProperty prop, float value)
        {
            // brightness, saturate and hue-rotate render through a first-party custom-filter shader
            // (BuiltInFilterDefinitions) as a FilterFunctionType.Custom function carrying the raw CSS amount. A null
            // definition (shader stripped from the build) drops the layer, the same degrade the bake shaders take
            // when their shader is missing.
            switch (prop)
            {
                case ArbitraryProperty.FilterBrightness:
                    return BuiltInFilterDefinitions.Amount(BuiltInFilterDefinitions.Brightness, value);
                case ArbitraryProperty.FilterSaturate:
                    return BuiltInFilterDefinitions.Amount(BuiltInFilterDefinitions.Saturate, value);
                case ArbitraryProperty.FilterHueRotate:
                    return BuiltInFilterDefinitions.Amount(BuiltInFilterDefinitions.HueRotate, value);
            }

            // This method's domain is s_filterOrder, which ApplyCombinedFilter — its only caller —
            // iterates, so naming the ArbitraryProperty members outside that array would map each to a
            // filter type it is not. What the throw buys over the Sepia it replaces: a filter added to
            // s_filterOrder with no arm here reports, rather than rendering as sepia.
            var type = prop switch
            {
                ArbitraryProperty.FilterBlur => FilterFunctionType.Blur,
                ArbitraryProperty.FilterContrast => FilterFunctionType.Contrast,
                ArbitraryProperty.FilterGrayscale => FilterFunctionType.Grayscale,
                ArbitraryProperty.FilterInvert => FilterFunctionType.Invert,
                ArbitraryProperty.FilterSepia => FilterFunctionType.Sepia,
                _ => throw new ArgumentOutOfRangeException(nameof(prop), prop, "not a built-in filter"),
            };
            // Only the single-arg ctor + AddParameter are public (the (type,value) ctors are internal).
            var fn = new FilterFunction(type);
            fn.AddParameter(new FilterParameter(value));
            return fn;
        }

        // Writes a colour result, or the colour it reads off a live source, and tells the watches reading the element.
        private static void WriteColor(VisualElement element, in ArbitraryStyle style, Action<IStyle, StyleColor>[] setters)
        {
            if (style.Reference != ColorReference.None)
            {
                WriteReferencedColor(element, style, setters);
            }
            else
            {
                var color = style.Keyword == StyleKeyword.Undefined
                    ? new StyleColor(style.Color)
                    : new StyleColor(style.Keyword);
                var cs = element.style;
                foreach (var setter in setters)
                {
                    setter(cs, color);
                }
            }
            ColorReferenceWatch.NotifyWritten(element);
        }

        // Writes a single ArbitraryStyle to the element's inline style (no layering), fanning a shorthand out to
        // every slot it owns (padding → four edges, border-color → four sides, size → width + height). A value
        // that places or sizes a clipped element goes to its clip wrapper instead (ClipPathLayoutBox.StyleFor).
        // Class-diff callers must go through Apply / Clear instead so per-property layering is respected, and a
        // per-frame driver through ApplyDriven / ReleaseDriven.
        internal static void ApplyInline(VisualElement element, in ArbitraryStyle style)
        {
            // Transform properties (scale / translate / rotate / transform-origin) are not StyleLength and
            // are written through their dedicated UITK style properties.
            switch (style.Property)
            {
                // Among transform properties, scale (uniform + per-axis) and both translate axes are composed
                // by ResolveAndApply's combined appliers and never reach here; what lands is every transform
                // property written in one go — rotate, transform-origin — plus aspect-ratio, the four-edge Slice and
                // the flex shorthand's three longhands.
                case ArbitraryProperty.Rotate:
                case ArbitraryProperty.TransformOrigin:
                    WriteTransform(element, style);
                    return;
                // opacity-[..] is a unitless factor (0..1), written through the slot a layoutId crossfade shares.
                case ArbitraryProperty.Opacity:
                    MotionOpacity.WriteTransitioned(element, style.Keyword == StyleKeyword.Undefined ? style.Value : 1f);
                    return;
                case ArbitraryProperty.Slice:
                {
                    var slices = element.style;
                    slices.unitySliceTop = SliceInset(element, style, style.Value, 0, horizontal: false);
                    slices.unitySliceRight = SliceInset(element, style, style.Value2, 1, horizontal: true);
                    slices.unitySliceBottom = SliceInset(element, style, style.Value3, 2, horizontal: false);
                    slices.unitySliceLeft = SliceInset(element, style, style.Value4, 3, horizontal: true);
                    return;
                }
                case ArbitraryProperty.BackgroundRepeat:
                    WriteRepeat(element, style);
                    return;
                case ArbitraryProperty.BackgroundPosition:
                    WriteBackgroundPosition(element, style);
                    return;
                case ArbitraryProperty.SliceType:
                    WriteSliceType(element, style);
                    return;
                case ArbitraryProperty.Flex:
                    WriteFlex(element, style);
                    return;
                case ArbitraryProperty.Display:
                case ArbitraryProperty.Visibility:
                    MotionShownToEnd.Write(element, style.Property, style.Value);
                    return;
                case ArbitraryProperty.AspectRatio:
                    ClipPathLayoutBox.StyleFor(element, style.Property).aspectRatio = style.Keyword == StyleKeyword.Undefined
                        ? new StyleRatio(style.Value)
                        : new StyleRatio(style.Keyword);
                    return;
            }

            if (ColorSetters.TryGetValue(style.Property, out var colorSetters))
            {
                WriteColor(element, style, colorSetters);
                return;
            }

            if (IntSetters.TryGetValue(style.Property, out var intSetters))
            {
                var inset = SliceInset(element, style, style.Value, 0, s_horizontalSlices.Contains(style.Property));
                var ins = element.style;
                foreach (var setter in intSetters)
                {
                    setter(ins, inset);
                }
                return;
            }

            if (TryWriteBorderOrRadius(element, style))
            {
                return;
            }

            if (!PropertySetters.TryGetValue(style.Property, out var setters))
            {
                return;
            }

            WriteLength(element, ClipPathLayoutBox.BoxFor(element, style.Property).style, style, setters);
        }

        // A border width or a corner radius, whose pixels the element settles itself: it measures an expression, and
        // snaps a border width to the panel's device pixels. False for any other property.
        private static bool TryWriteBorderOrRadius(VisualElement element, in ArbitraryStyle style)
        {
            if (FloatSetters.TryGetValue(style.Property, out var floatSetters))
            {
                WriteBorderWidth(element, style, floatSetters);
                return true;
            }
            if (RadiusCornersOf.TryGetValue(style.Property, out var corners))
            {
                if (TryMeasuredValue(element, style, out var radius))
                {
                    CornerRadiusFit.SetInline(element, corners, new Length(radius, style.Expression == null ? style.Unit : LengthUnit.Pixel));
                }
                return true;
            }
            return false;
        }

        private static void WriteBorderWidth(VisualElement element, in ArbitraryStyle style, Action<IStyle, StyleFloat>[] setters)
        {
            if (!TryMeasuredValue(element, style, out var measured))
            {
                return;
            }
            if (style.Expression == null && style.Keyword == StyleKeyword.Undefined && IsBorderWidth(style.Property))
            {
                PanelScaleWatch.Track(element, s_resnapBorderWidths, s_resnapBorderWidths);
            }
            var width = style.Keyword == StyleKeyword.Undefined
                ? new StyleFloat(measured)
                : new StyleFloat(style.Keyword);
            var fs = ClipPathLayoutBox.StyleFor(element, style.Property);
            foreach (var setter in setters)
            {
                setter(fs, width);
            }
        }

        // A keyword is written to each of the three longhands the shorthand sets.
        private static void WriteFlex(VisualElement element, in ArbitraryStyle style)
        {
            var flex = ClipPathLayoutBox.StyleFor(element, style.Property);
            if (style.Keyword != StyleKeyword.Undefined)
            {
                flex.flexGrow = style.Keyword;
                flex.flexShrink = style.Keyword;
                flex.flexBasis = style.Keyword;
                return;
            }
            flex.flexGrow = style.Value;
            flex.flexShrink = style.Value3;
            // The basis is written as basis-[…] writes its own, a measured length included.
            WriteLength(element, flex, FlexBasisOf(style), PropertySetters[ArbitraryProperty.FlexBasis]);
        }

        // A Flex result's basis as the FlexBasis result basis-[…] parses to.
        private static ArbitraryStyle FlexBasisOf(in ArbitraryStyle flex)
            => flex.Expression != null ? new ArbitraryStyle(ArbitraryProperty.FlexBasis, flex.Expression)
                : float.IsNaN(flex.Value2) ? ArbitraryStyle.AutoLength(ArbitraryProperty.FlexBasis)
                : new ArbitraryStyle(ArbitraryProperty.FlexBasis, flex.Value2, flex.Unit2);

        private static void WriteTransform(VisualElement element, in ArbitraryStyle style)
        {
            if (style.Property == ArbitraryProperty.Rotate)
            {
                AuthoredTransform.SetRotate(element, style.Keyword == StyleKeyword.Undefined
                    ? new Rotate(new Angle(style.Value, AngleUnit.Degree))
                    : new StyleRotate(style.Keyword));
                return;
            }
            WriteTransformOrigin(element, style);
        }

        // A border width written in pixels is snapped to the panel's device pixels, so it is written again when the
        // element attaches and when the panel's scale changes (PanelScaleWatch), through the layers so that the class
        // holding the width is still the one that wins.
        private static void ResnapBorderWidths(VisualElement element)
        {
            if (!s_layers.TryGetValue(element, out var map))
            {
                return;
            }
            foreach (var written in new List<ArbitraryProperty>(map.Keys))
            {
                if (IsBorderWidth(written))
                {
                    ResolveAndApply(element, written, map);
                }
            }
        }

        private static readonly Action<VisualElement> s_resnapBorderWidths = ResnapBorderWidths;

        // The value written, or what the element measures its expression to, which takes no percentage; false
        // until the element can.
        private static bool TryMeasuredValue(VisualElement element, in ArbitraryStyle style, out float value)
        {
            value = style.Value;
            if (style.Expression == null)
            {
                // A whole-pixel border width is snapped as a fractional one is: at a panel scale that is no whole
                // number the browser takes the width down to the device-pixel grid.
                value = IsBorderWidth(style.Property) ? StyleRelativeLengths.SnapAsBorderWidth(element, value) : value;
                return true;
            }
            var measured = StyleRelativeLengths.TryMeasure(element, style.Expression, 0f, out value);
            // A border width is snapped to device pixels, as the browser snaps one. A width the parse left in
            // pixels is whole, which a whole-number panel scale leaves as it is.
            value = IsBorderWidth(style.Property) ? StyleRelativeLengths.SnapAsBorderWidth(element, value) : value;
            return measured;
        }

        private static void WriteBackgroundPosition(VisualElement element, in ArbitraryStyle style)
        {
            // The keyword layer is an unresolved var()'s initial, written as CSS's 0% 0% rather than as the engine's
            // Initial keyword.
            if (style.Keyword != StyleKeyword.Undefined)
            {
                StyleAnimateDriver.WriteBackgroundPosition(element, new BackgroundPosition(BackgroundPositionKeyword.Left),
                    new BackgroundPosition(BackgroundPositionKeyword.Top));
                return;
            }
            var x = new Length(style.Value, style.Unit);
            var y = new Length(style.Value2, style.Unit2);
            if (style.Expression != null)
            {
                if (!TryMeasurePositionOffset(element, style.Expression, vertical: false, out var measured)) return;
                x = new Length(measured);
            }
            if (style.Expression2 != null)
            {
                if (!TryMeasurePositionOffset(element, style.Expression2, vertical: true, out var measured)) return;
                y = new Length(measured);
            }
            StyleAnimateDriver.WriteBackgroundPosition(element,
                new BackgroundPosition(style.PositionXKeyword, x), new BackgroundPosition(style.PositionYKeyword, y));
        }

        // A percentage in a math function here is of the box less the image (BackgroundTile.Room), and no offset is
        // measured before the element has been laid out.
        private static bool TryMeasurePositionOffset(VisualElement element, StyleLengthExpression offset, bool vertical,
            out float pixels)
        {
            pixels = 0f;
            return !float.IsNaN(element.layout.width) && StyleRelativeLengths.TryMeasure(element, offset,
                offset.ReadsPercentage ? BackgroundTile.Room(element, vertical) : 0f, out pixels);
        }

        // A transform origin the element measures takes its percentages of the element's own box.
        private static void WriteTransformOrigin(VisualElement element, in ArbitraryStyle style)
        {
            if (style.Keyword != StyleKeyword.Undefined)
            {
                element.style.transformOrigin = new StyleTransformOrigin(style.Keyword);
                return;
            }
            if (style.Expression == null)
            {
                element.style.transformOrigin = new TransformOrigin(
                    new Length(style.Value, style.Unit), new Length(style.Value2, style.Unit2), style.Value3);
                return;
            }
            if (StyleRelativeLengths.TryMeasure(element, style.Expression, element.layout.width, out var x)
                && StyleRelativeLengths.TryMeasure(element, style.Expression2!, element.layout.height, out var y))
            {
                element.style.transformOrigin = new TransformOrigin(new Length(x), new Length(y), style.Value3);
            }
        }

        // A relative length is measured per setter, since each carries its own axis and its own stand-in for an
        // indefinite one; a length that cannot be measured yet leaves that slot as it is.
        private static void WriteLength(VisualElement element, IStyle target, in ArbitraryStyle style, LengthSetter[] setters)
        {
            if (style.Expression != null)
            {
                for (var i = 0; i < setters.Length; i++)
                {
                    var setter = setters[i];
                    if (StyleRelativeLengths.TryResolve(element, style.Expression, setter.Axis, setter.Indefinite, out var resolved))
                    {
                        setter.Set(target, resolved);
                        NoteSizeWritten(element, style.Property, i, style.Expression,
                            resolved.keyword == StyleKeyword.Undefined ? resolved.value.value : float.NaN);
                    }
                }
                return;
            }
            var length = style.ToStyleLength();
            for (var i = 0; i < setters.Length; i++)
            {
                setters[i].Set(target, length);
                NoteSizeWritten(element, style.Property, i, null, 0f);
            }
        }

        // Clears the inline style for the given property (StyleKeyword.Null reverts to the USS default), fanning
        // out to the same slot set ApplyInline writes. Class-diff callers go through Clear so a surviving
        // lower-priority layer is re-applied; the layer-bypassing form pairs with the ApplyInline above.
        internal static void ClearInline(VisualElement element, ArbitraryProperty property)
        {
            if (MotionShownToEnd.TryClear(element, property) || TryClearDedicatedSlot(element, property))
            {
                return;
            }

            if (ColorSetters.TryGetValue(property, out var colorSetters))
            {
                var nullColor = new StyleColor(StyleKeyword.Null);
                var cs = element.style;
                foreach (var setter in colorSetters)
                {
                    setter(cs, nullColor);
                }
                if (property >= ArbitraryProperty.BorderColor && property <= ArbitraryProperty.BorderBlockEndColor)
                {
                    BorderPreflight.Reassert(element);
                }
                ColorReferenceWatch.NotifyWritten(element);
                return;
            }

            if (IntSetters.TryGetValue(property, out var intSetters))
            {
                var nullInt = new StyleInt(StyleKeyword.Null);
                var ins = element.style;
                foreach (var setter in intSetters)
                {
                    setter(ins, nullInt);
                }
                return;
            }

            if (FloatSetters.TryGetValue(property, out var floatSetters))
            {
                var nullFloat = new StyleFloat(StyleKeyword.Null);
                var fs = ClipPathLayoutBox.StyleFor(element, property);
                foreach (var setter in floatSetters)
                {
                    setter(fs, nullFloat);
                }
                return;
            }

            if (RadiusCornersOf.TryGetValue(property, out var corners))
            {
                CornerRadiusFit.ClearInline(element, corners);
                return;
            }

            if (!PropertySetters.TryGetValue(property, out var setters))
            {
                return;
            }

            var nullStyle = new StyleLength(StyleKeyword.Null);
            var s = ClipPathLayoutBox.StyleFor(element, property);
            foreach (var setter in setters)
            {
                setter.Set(s, nullStyle);
            }
            for (var i = 0; i < setters.Length; i++)
            {
                NoteSizeWritten(element, property, i, null, 0f);
            }
        }

        // The properties written through a UITK style property of their own rather than through the setter
        // tables.
        private static bool TryClearDedicatedSlot(VisualElement element, ArbitraryProperty property)
        {
            switch (property)
            {
                case ArbitraryProperty.Rotate:
                    AuthoredTransform.SetRotate(element, StyleKeyword.Null);
                    return true;
                case ArbitraryProperty.TransformOrigin:
                    element.style.transformOrigin = StyleKeyword.Null;
                    return true;
                case ArbitraryProperty.BackgroundPosition:
                    StyleAnimateDriver.WriteBackgroundPosition(element, StyleKeyword.Null, StyleKeyword.Null);
                    return true;
                case ArbitraryProperty.Opacity:
                    MotionOpacity.WriteTransitioned(element, StyleKeyword.Null);
                    // MUTANT_SURVIVES(equivalent): opacity has no entry in the fallback setter tables ClearInline reads.
                    return true;
                case ArbitraryProperty.AspectRatio:
                    ClipPathLayoutBox.StyleFor(element, property).aspectRatio = StyleKeyword.Null;
                    return true;
                case ArbitraryProperty.Flex:
                {
                    var flex = ClipPathLayoutBox.StyleFor(element, property);
                    flex.flexGrow = StyleKeyword.Null;
                    flex.flexShrink = StyleKeyword.Null;
                    flex.flexBasis = StyleKeyword.Null;
                    // MUTANT_SURVIVES(equivalent, literal): the flex shorthand has no entry in the fallback setter tables ClearInline reads.
                    return true;
                }
                // translate and scale are each a single shorthand for both axes (and scale composes the uniform
                // + per-axis layers), so clearing any one reverts the whole property. In the class-diff reconcile
                // path the survivors are restored by FiberNodePatcher.ReapplyArbitraryValues; a direct Clear (or a
                // variant-payload toggle) of one drops the others until the next full re-apply — combine them in a
                // single combined translate/scale when that matters.
                case ArbitraryProperty.TranslateX:
                case ArbitraryProperty.TranslateY:
                case ArbitraryProperty.Translate:
                    element.style.translate = StyleKeyword.Null;
                    return true;
                case ArbitraryProperty.Scale:
                case ArbitraryProperty.ScaleBoth:
                case ArbitraryProperty.ScaleX:
                case ArbitraryProperty.ScaleY:
                    AuthoredTransform.SetScale(element, StyleKeyword.Null);
                    return true;
                case ArbitraryProperty.TransitionDuration:
                    element.style.transitionDuration = StyleKeyword.Null;
                    return true;
                case ArbitraryProperty.TransitionTimingFunction:
                    element.style.transitionTimingFunction = StyleKeyword.Null;
                    StyleEaseCurve.SetLayer(element, null, EasingMode.Ease);
                    return true;
                case ArbitraryProperty.BackgroundRepeat:
                    StyleAnimateDriver.WriteBackgroundRepeat(element, StyleKeyword.Null);
                    // MUTANT_SURVIVES(equivalent): background repeat has no entry in the fallback setter tables ClearInline reads.
                    return true;
                case ArbitraryProperty.SliceType:
                    element.style.unitySliceType = StyleKeyword.Null;
                    // MUTANT_SURVIVES(equivalent): slice type has no entry in the fallback setter tables ClearInline reads.
                    return true;
            }

            // Like the axes above, all filter-* utilities share the one inline `filter` list, so clearing any
            // reverts the whole property; the surviving filters are restored by ReapplyArbitraryValues.
            if (property == ArbitraryProperty.FilterCustom || IsFilter(property))
            {
                if (!StyleFilterTransitionDriver.TryStartOrRedirect(element, null))
                {
                    StyleFilterEngineWrite.Write(element, null);
                }
                return true;
            }
            return false;
        }

        // prefix includes the trailing '-' (e.g. "h-", "min-h-", "mt-", "rounded-").
        private static readonly Dictionary<string, ArbitraryProperty> s_prefixProperties = new()
        {
            ["w-"] = ArbitraryProperty.Width,
            ["h-"] = ArbitraryProperty.Height,
            ["min-w-"] = ArbitraryProperty.MinWidth,
            ["min-h-"] = ArbitraryProperty.MinHeight,
            ["max-w-"] = ArbitraryProperty.MaxWidth,
            ["max-h-"] = ArbitraryProperty.MaxHeight,
            ["size-"] = ArbitraryProperty.Size,
            ["basis-"] = ArbitraryProperty.FlexBasis,

            ["top-"] = ArbitraryProperty.Top,
            ["right-"] = ArbitraryProperty.Right,
            ["bottom-"] = ArbitraryProperty.Bottom,
            ["left-"] = ArbitraryProperty.Left,
            ["inset-"] = ArbitraryProperty.Inset,
            ["inset-x-"] = ArbitraryProperty.InsetX,
            ["inset-y-"] = ArbitraryProperty.InsetY,

            ["pt-"] = ArbitraryProperty.PaddingTop,
            ["pr-"] = ArbitraryProperty.PaddingRight,
            ["pb-"] = ArbitraryProperty.PaddingBottom,
            ["pl-"] = ArbitraryProperty.PaddingLeft,
            ["p-"] = ArbitraryProperty.Padding,
            ["px-"] = ArbitraryProperty.PaddingX,
            ["py-"] = ArbitraryProperty.PaddingY,

            ["mt-"] = ArbitraryProperty.MarginTop,
            ["mr-"] = ArbitraryProperty.MarginRight,
            ["mb-"] = ArbitraryProperty.MarginBottom,
            ["ml-"] = ArbitraryProperty.MarginLeft,
            ["m-"] = ArbitraryProperty.Margin,
            ["mx-"] = ArbitraryProperty.MarginX,
            ["my-"] = ArbitraryProperty.MarginY,

            ["rounded-"] = ArbitraryProperty.BorderRadius,
            ["rounded-t-"] = ArbitraryProperty.BorderTopRadius,
            ["rounded-r-"] = ArbitraryProperty.BorderRightRadius,
            ["rounded-b-"] = ArbitraryProperty.BorderBottomRadius,
            ["rounded-l-"] = ArbitraryProperty.BorderLeftRadius,
            ["rounded-tl-"] = ArbitraryProperty.BorderTopLeftRadius,
            ["rounded-tr-"] = ArbitraryProperty.BorderTopRightRadius,
            ["rounded-bl-"] = ArbitraryProperty.BorderBottomLeftRadius,
            ["rounded-br-"] = ArbitraryProperty.BorderBottomRightRadius,

            // A color value is claimed earlier, for `border-` in TryParseBracketValue and for a side in
            // StyleBorderSideColor; here it is the width form.
            ["border-"] = ArbitraryProperty.BorderWidth,
            ["border-t-"] = ArbitraryProperty.BorderTopWidth,
            ["border-r-"] = ArbitraryProperty.BorderRightWidth,
            ["border-b-"] = ArbitraryProperty.BorderBottomWidth,
            ["border-l-"] = ArbitraryProperty.BorderLeftWidth,

            ["text-"] = ArbitraryProperty.FontSize,
            ["tracking-"] = ArbitraryProperty.LetterSpacing,

            // The transform prefixes (scale- / rotate- / translate-x- / translate-y-) are absent on purpose:
            // TryParseBracketValue intercepts them before this table so all four share the Apply/Clear switch.
        };

        // The prefix that writes property as a bracketed length.
        internal static bool TryGetPrefix(ArbitraryProperty property, out string prefix)
            => s_propertyPrefixes.TryGetValue(property, out prefix);

        private static readonly Dictionary<ArbitraryProperty, string> s_propertyPrefixes =
            s_prefixProperties.ToDictionary(static pair => pair.Value, static pair => pair.Key);

        // Single source for the utility-prefix → target-property mapping, shared so a non-bracket preset
        // recognizer (MotionPropertyClassParser, which pairs a prefix with the numeric scale its USS family
        // uses) resolves the SAME prefix table instead of holding a second copy that could drift — mirroring
        // TryGetSpacingPx's precedent. Which numeric SCALE a prefix's suffix is read against is deliberately
        // not encoded here: this table is shared by families on different scales (spacing, radius, border
        // width), and only the caller knows which family it is claiming.
        internal static bool TryGetProperty(string prefix, out ArbitraryProperty property)
        {
            property = default;
            return prefix != null && s_prefixProperties.TryGetValue(prefix, out property);
        }

        // Whether a keyword layer (ArbitraryStyle.Keyword) for property writes what that keyword computes to: the
        // keyword itself, or what it computes to in a value Velvet composes — a corner radius of 0, a scale of 1, a
        // translate of 0, an opacity of 1, and a filter without that function or that drop-shadow colour.
        internal static bool WritesKeyword(ArbitraryProperty property)
            => property is ArbitraryProperty.Opacity or ArbitraryProperty.Rotate or ArbitraryProperty.TransformOrigin
                    or ArbitraryProperty.AspectRatio or ArbitraryProperty.TransitionDuration
                    or ArbitraryProperty.TransitionTimingFunction
                    or ArbitraryProperty.TranslateX or ArbitraryProperty.TranslateY or ArbitraryProperty.Translate
                    or ArbitraryProperty.Scale or ArbitraryProperty.ScaleX or ArbitraryProperty.ScaleY
                    or ArbitraryProperty.Flex or ArbitraryProperty.BackgroundPosition
                || IsFilter(property)
                || ColorSetters.ContainsKey(property) || FloatSetters.ContainsKey(property)
                || PropertySetters.ContainsKey(property) || RadiusCornersOf.ContainsKey(property);

        // Strips the enclosing brackets off a bracketed JIT arbitrary-value token (`[value]`), optionally
        // after a fixed literal prefix that precedes the '[' (prefixLength chars — e.g. 2 for "z-" in
        // "z-[10]", 0 for a bare "[value]" token). Rejects an empty value ("z-[]" / "[]"): every call
        // site's downstream parse (a color, a number, a unit-suffixed length) already fails on an empty
        // string, so accepting it here would only defer the identical rejection to each call site instead
        // of making it once, here. Span-based so a caller already holding a slice (the common shape on
        // this per-class hot path) pays no extra allocation; a caller holding a string gets the same for
        // free via the implicit span conversion.
        internal static bool TryStripBrackets(ReadOnlySpan<char> token, int prefixLength, out ReadOnlySpan<char> inner)
        {
            if (token.Length < prefixLength + 3 || token[prefixLength] != '[' || token[token.Length - 1] != ']')
            {
                inner = default;
                return false;
            }
            inner = token.Slice(prefixLength + 1, token.Length - prefixLength - 2);
            return true;
        }

        // Parses a bracketed JIT arbitrary value (`[..]`) that must resolve to a non-negative pixel length —
        // the contract shared by gap-[..], divide-*-[..], and ring-[..], where a percentage is meaningless.
        // Takes the whole suffix incl. brackets; returns false for a non-`[..]` token or any non-px / negative
        // value. Span-based so callers pass an existing slice with no extra allocation.
        internal static bool TryParseArbitraryPixels(ReadOnlySpan<char> suffix, out float px)
        {
            px = 0f;
            if (!TryStripBrackets(suffix, 0, out var inner))
            {
                return false;
            }
            if (TryParseValue(inner, out var value, out var unit)
                && unit == LengthUnit.Pixel && (value = ClampMathResult(inner, value, 0f)) >= 0f)
            {
                px = value;
                return true;
            }
            return false;
        }

        // Parses a <length-percentage> token: a '%' suffix is percent; a 'px', 'rem', an absolute unit (in, cm,
        // mm, pt, pc, Q) or no suffix is pixel (a bare number is a length only as 0, and rem is converted at the fixed
        // 1rem = 16px scale because UI Toolkit has no rem unit and no document root to resolve a relative font
        // size against). A calc() / min() / max() / clamp() is read when it comes to one pixel length or one
        // percentage whatever it is measured against; one that needs an element to measure against is declined
        // here, and TryParseBracketValue keeps it for the properties that can measure it.
        // InvariantCulture, finite values only. Internal so other utility parsers (clip-path) share THE
        // length grammar instead of re-implementing it.
        internal static bool TryParseValue(ReadOnlySpan<char> valueStr, out float value, out LengthUnit unit)
        {
            value = 0;
            unit = LengthUnit.Pixel;
            // A `_` at either end is the space a browser trims from the declaration Tailwind writes.
            valueStr = valueStr.Trim("_ ".AsSpan());

            bool parsed;
            if (valueStr.Length > 0 && valueStr[valueStr.Length - 1] == '%')
            {
                unit = LengthUnit.Percent;
                parsed = TryParseCssFloat(valueStr.Slice(0, valueStr.Length - 1), out value);
            }
            else if (valueStr.EndsWith("rem".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                // 1rem resolves to a fixed 16px (UI Toolkit has no rem unit), so the parsed head is
                // scaled and emitted as a pixel length rather than carried as a distinct unit.
                parsed = TryParseCssFloat(valueStr.Slice(0, valueStr.Length - 3), out value);
                value *= 16f;
            }
            else if (valueStr.EndsWith("px".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                unit = LengthUnit.Pixel;
                parsed = TryParseCssFloat(valueStr.Slice(0, valueStr.Length - 2), out value);
            }
            else if (TryFindAbsoluteUnit(valueStr, out var unitLength, out var pixelsPerUnit))
            {
                parsed = TryParseCssFloat(valueStr.Slice(0, valueStr.Length - unitLength), out value);
                value *= pixelsPerUnit;
            }
            else
            {
                // A bare number is a length only as 0: the browser rejects the declaration Tailwind writes for
                // any other.
                parsed = (TryParseCssFloat(valueStr, out value) && value == 0f)
                    || (StyleLengthExpression.OpensMathFunction(valueStr) && StyleLengthExpression.TryParse(valueStr, out var expression)
                        && expression!.TryFoldConstant(out value, out unit));
            }

            // A unit's factor can carry a literal past the range too.
            value = Math.Clamp(value, -float.MaxValue, float.MaxValue);
            return parsed && !float.IsNaN(value);
        }

        // CSS's absolute length units at their fixed ratio to a pixel (96 per inch).
        private static readonly (string Suffix, float Pixels)[] s_absoluteUnits =
        {
            ("in", 96f), ("cm", 96f / 2.54f), ("mm", 96f / 25.4f), ("pt", 96f / 72f), ("pc", 16f), ("Q", 96f / 101.6f),
        };

        // TryParseArbitraryPixels where Tailwind reads the bracket as either a length or a colour (ring-, ring-offset-):
        // its length test, or a hint the table names for root, decides, and hands `2PX` or a bare `2` to the colour branch.
        internal static bool TryParseInferredArbitraryPixels(string root, ReadOnlySpan<char> suffix, out float px)
        {
            px = 0f;
            if (!TryStripBrackets(suffix, 0, out var inner) || !TrySplitTypeHint(inner, out var hint, out inner))
            {
                return false;
            }
            return (hint != null ? StyleColorValueParser.HintSelectsNonColour(root, hint) : TailwindDataTypes.IsLength(inner)) && TryParsePixels(inner, out px);
        }

        // A bracketed length only an element can measure (a font-relative or viewport unit), where
        // TryParseArbitraryPixels reads a pixel length: never a percentage, and never a negative literal unless
        // allowNegative, nor below zero then.
        internal static bool TryParseMeasuredPixels(ReadOnlySpan<char> suffix, out StyleLengthExpression? expression,
            bool allowNegative = false)
        {
            expression = null;
            if (!TryStripBrackets(suffix, 0, out var inner) || !StyleLengthExpression.TryParse(inner, out var parsed)
                || parsed!.ReadsPercentage || (!allowNegative && !IsMathFunction(inner) && inner.Trim("_ ".AsSpan())[0] == '-'))
            {
                return false;
            }
            expression = allowNegative ? parsed : parsed.AtLeast(0f);
            return true;
        }

        // A non-negative pixel length, the grammar TryParseArbitraryPixels reads inside its bracket.
        internal static bool TryParsePixels(ReadOnlySpan<char> inner, out float px)
        {
            var parsed = TryParseValue(inner, out px, out var unit) && unit == LengthUnit.Pixel
                && (px = ClampMathResult(inner, px, 0f)) >= 0f;
            px = parsed ? px : 0f;
            return parsed;
        }

        // A border-[…] width as TryParseBracketValue reads it, for a reader that has to agree with the width applied.
        internal static bool TryParseBorderWidthPixels(ReadOnlySpan<char> suffix, out float px)
        {
            px = 0f;
            if (!TryStripBrackets(suffix, 0, out var inner) || !TrySplitTypeHint(inner, out var hint, out inner)
                || !TailwindReadsAsLength(ArbitraryProperty.BorderWidth, inner, hint))
            {
                return false;
            }
            if (s_lineWidthKeywords.TryGetValue(inner.ToString(), out px))
            {
                return true;
            }
            return TryParsePixels(inner, out px);
        }

        // The pixels in one of the absolute units, for StyleLengthExpression's dimensions.
        internal static bool TryGetAbsoluteUnitPixels(ReadOnlySpan<char> unit, out float pixels)
        {
            foreach (var (suffix, perUnit) in s_absoluteUnits)
            {
                if (unit.Equals(suffix.AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    pixels = perUnit;
                    return true;
                }
            }
            pixels = 0f;
            return false;
        }

        private static bool TryFindAbsoluteUnit(ReadOnlySpan<char> valueStr, out int length, out float pixels)
        {
            foreach (var (suffix, perUnit) in s_absoluteUnits)
            {
                if (valueStr.EndsWith(suffix.AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    length = suffix.Length;
                    pixels = perUnit;
                    return true;
                }
            }
            length = 0;
            pixels = 0f;
            return false;
        }

        // Parses a unitless finite float (used by scale-[..]), or a math function coming to a number. A trailing
        // unit is rejected.
        // Internal so the extracted transform/filter parsers share the one float grammar.
        internal static bool TryParseFloat(ReadOnlySpan<char> valueStr, out float value)
        {
            if (StyleLengthExpression.OpensMathFunction(valueStr))
            {
                return StyleLengthExpression.TryParseNumber(valueStr, out value);
            }
            return TryParseCssFloat(valueStr, out value);
        }

        // A <number> or a <percentage> as a number (50% is 0.5), literal or a math function coming to either: the
        // grammar scale, opacity and the filter amounts take.
        internal static bool TryParseNumberOrPercentage(ReadOnlySpan<char> valueStr, out float value)
        {
            if (StyleLengthExpression.OpensMathFunction(valueStr))
            {
                var parsed = StyleLengthExpression.TryParseNumberOrPercentage(valueStr, out value, out var percent);
                value = percent ? value / 100f : value;
                return parsed;
            }
            if (valueStr.Length > 1 && valueStr[valueStr.Length - 1] == '%')
            {
                var parsed = TryParseCssFloat(valueStr.Slice(0, valueStr.Length - 1), out value);
                value /= 100f;
                return parsed;
            }
            return TryParseCssFloat(valueStr, out value);
        }

        // A finite float, where a literal CSS number past a float's range is the largest float of its sign, as
        // Chromium reads one, whether the parser declined it or returned an infinity; a spelled-out "Infinity" or
        // "NaN" is no CSS number and is declined.
        internal static bool TryParseCssFloat(ReadOnlySpan<char> text, out float value)
        {
            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value))
            {
                return true;
            }
            var end = TailwindDataTypes.NumberEnd(text.ToString(), withExponent: true);
            value = end > 0 && end == text.Length ? (text[0] == '-' ? -float.MaxValue : float.MaxValue) : 0f;
            return end > 0 && end == text.Length;
        }

        // Parses an aspect ratio (used by aspect-[..]): either a "w/h" fraction or a bare
        // decimal. A zero/negative denominator or a non-finite result is rejected (returns false).
        private static bool TryParseRatio(ReadOnlySpan<char> valueStr, out float ratio)
        {
            ratio = 0f;
            var slash = valueStr.IndexOf('/');
            if (slash < 0)
            {
                return TryParseFloat(valueStr, out ratio) && ratio > 0f;
            }
            if (!float.TryParse(valueStr.Slice(0, slash), NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
                || !float.TryParse(valueStr.Slice(slash + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var h)
                || h == 0f)
            {
                return false;
            }
            ratio = w / h;
            return float.IsFinite(ratio) && ratio > 0f;
        }

        // Parses an angle (used by rotate-[..]) and normalizes it to degrees. Accepts the
        // deg / rad / grad / turn suffixes in any case, and a math function coming to an angle; a bare number is
        // degrees, which each caller narrows to what its CSS property takes (IsUnitlessAngle).
        // Internal so the extracted transform/filter parsers share the one angle grammar.
        internal static bool TryParseAngleDegrees(ReadOnlySpan<char> valueStr, out float degrees)
        {
            if (StyleLengthExpression.OpensMathFunction(valueStr))
            {
                return StyleLengthExpression.TryParseAngle(valueStr, out degrees);
            }
            degrees = 0f;

            var factor = 1f;
            var numeric = valueStr;
            if (valueStr.EndsWith("deg".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                numeric = valueStr.Slice(0, valueStr.Length - 3);
            }
            else if (valueStr.EndsWith("grad".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                numeric = valueStr.Slice(0, valueStr.Length - 4);
                factor = 0.9f; // 400 grad = 360 deg
            }
            else if (valueStr.EndsWith("rad".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                numeric = valueStr.Slice(0, valueStr.Length - 3);
                factor = Mathf.Rad2Deg;
            }
            else if (valueStr.EndsWith("turn".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                numeric = valueStr.Slice(0, valueStr.Length - 4);
                factor = 360f;
            }

            if (!TryParseCssFloat(numeric, out var raw))
            {
                return false;
            }

            degrees = Math.Clamp(raw * factor, -float.MaxValue, float.MaxValue);
            return true;
        }

        // Whether an angle TryParseAngleDegrees accepted was a bare number, which is never empty.
        internal static bool IsUnitlessAngle(ReadOnlySpan<char> valueStr)
            => !char.IsLetter(valueStr[valueStr.Length - 1]) && valueStr[valueStr.Length - 1] != ')';
    }
}
