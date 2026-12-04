using System;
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
            if (negate)
            {
                return false;
            }

            // Words outside parentheses, so a math function's own spaces stay in its word.
            var parts = StyleGradientClass.SplitTopLevel(valueSpan.ToString(), '_');
            if (parts.Count == 1)
            {
                if (!TryParseComponent(parts[0].AsSpan(), out var only)) return false;
                // A lone vertical keyword is the y, and CSS leaves the other axis at center.
                return only.Axis == ComponentAxis.Vertical
                    ? TryPosition(s_center, only, out result)
                    : TryPosition(only, s_center, out result);
            }
            if (parts.Count != 2
                || !TryParseComponent(parts[0].AsSpan(), out var a)
                || !TryParseComponent(parts[1].AsSpan(), out var b))
            {
                return false;
            }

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

        private static readonly PositionComponent s_center =
            new(ComponentAxis.Either, BackgroundPositionKeyword.Center, 0f, LengthUnit.Pixel);

        private static bool TryPosition(PositionComponent x, PositionComponent y, out ArbitraryStyle result)
        {
            result = new ArbitraryStyle(ArbitraryProperty.BackgroundPosition,
                x.OnAxis(BackgroundPositionKeyword.Left), y.OnAxis(BackgroundPositionKeyword.Top));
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
            public PositionComponent(ComponentAxis axis, BackgroundPositionKeyword keyword, float value,
                LengthUnit unit)
            {
                Axis = axis;
                Keyword = keyword;
                Value = value;
                Unit = unit;
            }

            public ComponentAxis Axis { get; }
            public BackgroundPositionKeyword Keyword { get; }
            public float Value { get; }
            public LengthUnit Unit { get; }

            // A length anchors to the axis's near edge; a keyword is its own anchor, with no offset.
            public BackgroundPosition OnAxis(BackgroundPositionKeyword nearEdge)
                => Axis == ComponentAxis.Length
                    ? new BackgroundPosition(nearEdge, new Length(Value, Unit))
                    : new BackgroundPosition(Keyword, new Length(0f));
        }

        private static bool TryParseComponent(ReadOnlySpan<char> span, out PositionComponent component)
        {
            component = default;
            if (span.SequenceEqual("left".AsSpan()))
            {
                component = new PositionComponent(ComponentAxis.Horizontal, BackgroundPositionKeyword.Left, 0f, LengthUnit.Pixel);
                return true;
            }
            if (span.SequenceEqual("right".AsSpan()))
            {
                component = new PositionComponent(ComponentAxis.Horizontal, BackgroundPositionKeyword.Right, 0f, LengthUnit.Pixel);
                return true;
            }
            if (span.SequenceEqual("top".AsSpan()))
            {
                component = new PositionComponent(ComponentAxis.Vertical, BackgroundPositionKeyword.Top, 0f, LengthUnit.Pixel);
                return true;
            }
            if (span.SequenceEqual("bottom".AsSpan()))
            {
                component = new PositionComponent(ComponentAxis.Vertical, BackgroundPositionKeyword.Bottom, 0f, LengthUnit.Pixel);
                return true;
            }
            if (span.SequenceEqual("center".AsSpan()))
            {
                component = s_center;
                return true;
            }
            // A percentage or a pixel length; a unit the engine would have to measure against the element
            // or its font is declined, as the slice insets decline one.
            if (!StyleArbitraryValueResolver.TryParseValue(span, out var value, out var unit)
                || unit != LengthUnit.Percent && unit != LengthUnit.Pixel)
            {
                return false;
            }
            component = new PositionComponent(ComponentAxis.Length, BackgroundPositionKeyword.Left, value, unit);
            return true;
        }
    }
}
