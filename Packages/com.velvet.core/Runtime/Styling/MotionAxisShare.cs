#nullable enable
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // The one axis of the translate and of the scale a change keeps to; null for one it moves along both or neither.
    internal readonly struct MotionLoneAxes
    {
        public MotionLoneAxes(ArbitraryProperty? translate, ArbitraryProperty? scale) => (Translate, Scale) = (translate, scale);

        public ArbitraryProperty? Translate { get; }
        public ArbitraryProperty? Scale { get; }

        public IEnumerable<(ArbitraryProperty Axis, StyleLonghand Longhand)> All()
        {
            if (Translate is { } translate) yield return (translate, StyleLonghand.Translate);
            if (Scale is { } scale) yield return (scale, StyleLonghand.Scale);
        }

        public static ArbitraryProperty Other(ArbitraryProperty axis)
            => axis == ArbitraryProperty.TranslateX ? ArbitraryProperty.TranslateY
                : axis == ArbitraryProperty.TranslateY ? ArbitraryProperty.TranslateX
                : axis == ArbitraryProperty.ScaleX ? ArbitraryProperty.ScaleY
                : ArbitraryProperty.ScaleX;
    }

    // Two plays drawing one translate or one scale, an axis each: UI Toolkit keeps both axes in one inline style, so each
    // writes its own beside what the slot holds for the other.
    internal static class MotionAxisShare
    {
        public static void WriteTranslate(VisualElement element, IGestureMaskableState state, Length x, Length y)
        {
            if (state.LeavesTranslate is { } left)
            {
                var held = Translate(element);
                (x, y) = left == ArbitraryProperty.TranslateX ? (held.x, y) : (x, held.y);
            }
            element.style.translate = new Translate(x, y);
        }

        // Writes one axis beside what the element shows of the other.
        public static void WriteTranslate(VisualElement element, ArbitraryProperty axis, float value)
        {
            var held = Translate(element);
            element.style.translate = axis == ArbitraryProperty.TranslateX ? new Translate(value, held.y) : new Translate(held.x, value);
        }

        // A translate class of the sheet's leaves the slot empty.
        private static Translate Translate(VisualElement element)
        {
            var authored = element.style.translate;
            var shown = element.resolvedStyle.translate;
            return authored.keyword == StyleKeyword.Undefined ? authored.value : new Translate(shown.x, shown.y);
        }

        public static void WriteScale(VisualElement element, IGestureMaskableState state, float x, float y)
        {
            if (state.LeavesScale is { } left)
            {
                var held = Scale(element);
                (x, y) = left == ArbitraryProperty.ScaleX ? (held.x, y) : (x, held.y);
            }
            AuthoredTransform.SetScale(element, new Scale(new Vector2(x, y)));
        }

        // A scale class of the sheet's leaves the slot empty.
        public static Vector2 Scale(VisualElement element)
        {
            var authored = AuthoredTransform.Scale(element);
            return authored.keyword == StyleKeyword.Undefined ? authored.value.value : element.resolvedStyle.scale.value;
        }

        // Where a transition from one translate, or scale, to another takes axis, in the unit its ends share.
        public static (float From, float To, LengthUnit Unit) Way(VisualElement element, ArbitraryProperty axis, object? from,
            object? to)
        {
            if (from is Scale scaledFrom && to is Scale scaledTo)
            {
                var y = axis == ArbitraryProperty.ScaleY;
                return (y ? scaledFrom.value.y : scaledFrom.value.x, y ? scaledTo.value.y : scaledTo.value.x, LengthUnit.Pixel);
            }
            if (from is not Translate movedFrom || to is not Translate movedTo)
            {
                return default;
            }
            var alongY = axis == ArbitraryProperty.TranslateY;
            var (start, end) = alongY ? (movedFrom.y, movedTo.y) : (movedFrom.x, movedTo.x);
            if (start.unit == end.unit || end.value == 0f) return (start.value, end.value, start.unit);
            if (start.value == 0f) return (0f, end.value, end.unit);
            var size = alongY ? element.layout.height : element.layout.width;
            float Pixels(Length length) => length.unit == LengthUnit.Percent ? length.value / 100f * size : length.value;
            return (Pixels(start), Pixels(end), LengthUnit.Pixel);
        }

        // Where plan takes axis.
        public static (float From, float To, LengthUnit Unit) Way(ArbitraryProperty axis, MotionSpringClassParser.SpringPlan plan)
        {
            var (way, unit) = axis == ArbitraryProperty.TranslateX ? (plan.TranslateX, plan.TranslateXUnit)
                : axis == ArbitraryProperty.TranslateY ? (plan.TranslateY, plan.TranslateYUnit)
                : (axis == ArbitraryProperty.ScaleX ? plan.Scale : plan.ScaleY ?? plan.Scale, LengthUnit.Pixel);
            return way is { } moves ? (moves.from, moves.to, unit) : default;
        }

        // The plan that takes the axis beside still along way, and holds still where it is shown.
        public static MotionSpringClassParser.SpringPlan PlanOf(ArbitraryProperty still, MotionDrawnValues shown,
            (float From, float To, LengthUnit Unit) way)
        {
            static (float, float)? At((float Value, float Velocity)? value) => (value?.Value ?? 0f, value?.Value ?? 0f);
            var moves = (way.From, way.To);
            if (still == ArbitraryProperty.TranslateX)
            {
                return new()
                {
                    TranslateX = At(shown.TranslateX), TranslateXUnit = shown.TranslateXUnit,
                    TranslateY = moves, TranslateYUnit = way.Unit,
                };
            }
            if (still == ArbitraryProperty.TranslateY)
            {
                return new()
                {
                    TranslateX = moves, TranslateXUnit = way.Unit,
                    TranslateY = At(shown.TranslateY), TranslateYUnit = shown.TranslateYUnit,
                };
            }
            return still == ArbitraryProperty.ScaleX
                ? new() { Scale = At(shown.Scale), ScaleY = moves }
                : new() { Scale = moves, ScaleY = At(shown.YScale) };
        }

        // Has state leave to another play the axis of its translate or its scale.
        public static void Leave(IGestureMaskableState state, ArbitraryProperty axis)
        {
            // At rest, so that the play does not wait for what it does not draw.
            state.HoldAxis(axis, 0f, LengthUnit.Pixel);
            if (axis is ArbitraryProperty.TranslateX or ArbitraryProperty.TranslateY) state.LeavesTranslate = axis;
            else state.LeavesScale = axis;
        }

        // Has state, where it moves the other axis, leave each of axes that longhands takes from it. Returns the longhands
        // it gives up whole.
        public static StyleLonghandSet Leave(IGestureMaskableState state, StyleLonghandSet longhands, MotionLoneAxes axes)
        {
            foreach (var (axis, longhand) in axes.All())
            {
                if (longhands.Contains(longhand) && state.MovesAxis(MotionLoneAxes.Other(axis)))
                {
                    Leave(state, axis);
                    longhands = StyleTransitionHold.Moved.Except(longhands, StyleLonghandSet.Of(longhand));
                }
            }
            return longhands;
        }

        // Has state, a play of axes alone, leave the other axis of each that one of running moves.
        public static void Share(IGestureMaskableState state, MotionLoneAxes axes, IEnumerable<IGestureMaskableState> running)
        {
            foreach (var (axis, longhand) in axes.All())
            {
                var drawn = longhand == StyleLonghand.Translate ? state.Scalars.TranslateX : state.Scalars.Scale;
                var other = MotionLoneAxes.Other(axis);
                if (drawn != null && running.Any(play => play.MovesAxis(other))) Leave(state, other);
            }
        }

        // Gives state back the axes it leaves that a play which has ended drew, where that play brought them.
        public static void TakeBack(IGestureMaskableState state, MotionDrawnValues landed)
        {
            void Take(ArbitraryProperty? left, ArbitraryProperty axis, (float Value, float Velocity)? value, LengthUnit unit)
            {
                if (left == axis && value is { } drawn) state.HoldAxis(axis, drawn.Value, unit);
            }
            Take(state.LeavesTranslate, ArbitraryProperty.TranslateX, landed.TranslateX, landed.TranslateXUnit);
            Take(state.LeavesTranslate, ArbitraryProperty.TranslateY, landed.TranslateY, landed.TranslateYUnit);
            Take(state.LeavesScale, ArbitraryProperty.ScaleX, landed.Scale, LengthUnit.Pixel);
            Take(state.LeavesScale, ArbitraryProperty.ScaleY, landed.YScale, LengthUnit.Pixel);
        }
    }
}
