using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Background-position value parser for the arbitrary-value dispatch (StyleArbitraryValueResolver).
    // The dispatch calls in; this parser calls only the resolver's shared scalar grammar (TryParseValue),
    // never back into the dispatch or another parser.
    internal static class StyleBackgroundPositionValueParser
    {
        // bg-position-[<value>] is a pair value, not a length: true (result set) on success; false to
        // reject a matched-but-invalid value; null when not this prefix (fall through).
        internal static bool? TryParseBackgroundPositionValue(string prefix, ReadOnlySpan<char> valueSpan,
            bool negate, out ArbitraryStyle result)
        {
            result = default;
            if (prefix != "bg-position-")
            {
                return null;
            }
            return !negate && TryParsePosition(SplitWords(valueSpan), out result);
        }

        // bg-[<value>]: under a position or percentage type hint the value is the position. Untyped, Tailwind's
        // type tests take it for one where each word is a position keyword, a length or a percentage, so a bare 0,
        // which bg-position-[0] takes, is no position here.
        internal static bool? TryParseBackgroundShorthandBracket(string prefix, ReadOnlySpan<char> valueSpan,
            bool negate, string? hint, out ArbitraryStyle result)
        {
            result = default;
            if (prefix != "bg-" || negate)
            {
                return null;
            }
            var words = SplitWords(valueSpan);
            if (hint is "position" or "percentage")
            {
                return TryParsePosition(words, out result);
            }
            if (hint != null || !words.TrueForAll(IsTypedAsPosition))
            {
                return null;
            }
            return TryParsePosition(words, out result) ? true : null;
        }

        private static bool IsTypedAsPosition(string word)
            => word is "left" or "right" or "top" or "bottom" or "center"
                || TailwindDataTypes.IsLength(word.AsSpan()) || TailwindDataTypes.IsPercentage(word.AsSpan());

        // Words outside parentheses, so a math function's own spaces stay in its word. A run of underscores, or one
        // at either end, is the whitespace CSS collapses.
        private static List<string> SplitWords(ReadOnlySpan<char> valueSpan)
        {
            var words = StyleGradientClass.SplitTopLevel(valueSpan.ToString(), '_');
            words.RemoveAll(static word => word.Length == 0);
            return words;
        }

        private static bool TryParsePosition(List<string> words, out ArbitraryStyle result)
        {
            result = default;
            if (words.Count is < 1 or > 4)
            {
                return false;
            }
            var parts = new PositionComponent[words.Count];
            for (var i = 0; i < words.Count; i++)
            {
                if (!TryParseComponent(words[i].AsSpan(), out parts[i])) return false;
            }

            if (parts.Length == 1)
            {
                // A lone vertical keyword is the y, and CSS leaves the other axis at center.
                return parts[0].Axis == ComponentAxis.Vertical
                    ? TryPosition(s_center, parts[0], out result)
                    : TryPosition(parts[0], s_center, out result);
            }
            if (parts.Length > 2)
            {
                return TryParseEdgeOffsets(parts, out result);
            }

            var a = parts[0];
            var b = parts[1];
            if (a.Axis != ComponentAxis.Vertical && b.Axis != ComponentAxis.Horizontal)
            {
                return TryPosition(a, b, out result);
            }

            // The swapped order is CSS's keyword-only pair (top left); a length on either side of it is not.
            if (a.Axis == ComponentAxis.Length || b.Axis == ComponentAxis.Length
                || a.Axis == ComponentAxis.Horizontal || b.Axis == ComponentAxis.Vertical)
            {
                return false;
            }
            return TryPosition(b, a, out result);
        }

        // CSS's three- and four-value forms: two keywords in either order, each but center optionally followed by
        // its offset from that edge.
        private static bool TryParseEdgeOffsets(PositionComponent[] parts, out ArbitraryStyle result)
        {
            result = default;
            var edges = new List<PositionComponent>(2);
            for (var i = 0; i < parts.Length; i++)
            {
                var edge = parts[i];
                if (edge.Axis == ComponentAxis.Length) return false;
                if (i + 1 < parts.Length && parts[i + 1].Axis == ComponentAxis.Length)
                {
                    if (edge.Axis == ComponentAxis.Either) return false;
                    edge = edge.OffsetBy(parts[++i]);
                }
                edges.Add(edge);
            }
            if (edges.Count != 2) return false;

            var swapped = edges[0].Axis == ComponentAxis.Vertical || edges[1].Axis == ComponentAxis.Horizontal;
            var x = edges[swapped ? 1 : 0];
            var y = edges[swapped ? 0 : 1];
            return x.Axis != ComponentAxis.Vertical && y.Axis != ComponentAxis.Horizontal
                && TryPosition(x, y, out result);
        }

        private static readonly PositionComponent s_center =
            new(ComponentAxis.Either, BackgroundPositionKeyword.Center);

        private static bool TryPosition(PositionComponent x, PositionComponent y, out ArbitraryStyle result)
        {
            result = new ArbitraryStyle(ArbitraryProperty.BackgroundPosition,
                x.OnAxis(BackgroundPositionKeyword.Left), y.OnAxis(BackgroundPositionKeyword.Top),
                x.Expression, y.Expression);
            return true;
        }

        private enum ComponentAxis
        {
            Length,
            Either,
            Horizontal,
            Vertical,
        }

        private readonly struct PositionComponent
        {
            public PositionComponent(ComponentAxis axis, BackgroundPositionKeyword keyword, float value = 0f,
                LengthUnit unit = LengthUnit.Pixel, StyleLengthExpression? expression = null)
            {
                Axis = axis;
                Keyword = keyword;
                Value = value;
                Unit = unit;
                Expression = expression;
            }

            public ComponentAxis Axis { get; }
            public BackgroundPositionKeyword Keyword { get; }
            public float Value { get; }
            public LengthUnit Unit { get; }
            // An offset the element has to measure (em, a viewport unit), in place of Value and Unit.
            public StyleLengthExpression? Expression { get; }

            public PositionComponent OffsetBy(PositionComponent length)
                => new(Axis, Keyword, length.Value, length.Unit, length.Expression);

            // A length anchors to the axis's near edge; a keyword is its own anchor.
            public BackgroundPosition OnAxis(BackgroundPositionKeyword nearEdge)
                => new(Axis == ComponentAxis.Length ? nearEdge : Keyword, new Length(Value, Unit));
        }

        private static bool TryParseComponent(ReadOnlySpan<char> span, out PositionComponent component)
        {
            component = default;
            if (span.SequenceEqual("left".AsSpan()))
            {
                component = new PositionComponent(ComponentAxis.Horizontal, BackgroundPositionKeyword.Left);
                return true;
            }
            if (span.SequenceEqual("right".AsSpan()))
            {
                component = new PositionComponent(ComponentAxis.Horizontal, BackgroundPositionKeyword.Right);
                return true;
            }
            if (span.SequenceEqual("top".AsSpan()))
            {
                component = new PositionComponent(ComponentAxis.Vertical, BackgroundPositionKeyword.Top);
                return true;
            }
            if (span.SequenceEqual("bottom".AsSpan()))
            {
                component = new PositionComponent(ComponentAxis.Vertical, BackgroundPositionKeyword.Bottom);
                return true;
            }
            if (span.SequenceEqual("center".AsSpan()))
            {
                component = s_center;
                return true;
            }
            if (StyleArbitraryValueResolver.TryParseValue(span, out var value, out var unit))
            {
                component = new PositionComponent(ComponentAxis.Length, BackgroundPositionKeyword.Left, value, unit);
                return true;
            }
            // CSS takes a percentage here of the box less the image, which the element's measures do not hold.
            if (!StyleLengthExpression.TryParse(span, out var expression) || expression!.ReadsPercentage)
            {
                return false;
            }
            component = new PositionComponent(ComponentAxis.Length, BackgroundPositionKeyword.Left,
                expression: expression);
            return true;
        }
    }
}
