#nullable enable
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // Drawn values as the arbitrary-value classes that write them, for a play to start from.
    internal static class MotionPoseSpelling
    {
        internal static List<string> Of(MotionDrawnValues drawn)
        {
            var classes = new List<string>();
            Add("opacity-", drawn.Opacity, string.Empty);
            Add("translate-x-", drawn.TranslateX, Unit(drawn.TranslateXUnit));
            Add("translate-y-", drawn.TranslateY, Unit(drawn.TranslateYUnit));
            if (drawn.Scale is { } x && drawn.YScale is { } y && x.Value.Equals(y.Value)) Add("scale-", x, string.Empty);
            else
            {
                Add("scale-x-", drawn.Scale, string.Empty);
                Add("scale-y-", drawn.YScale, string.Empty);
            }
            Add("rotate-", drawn.Rotate, "deg");
            drawn.Colors?.ForEach(color => classes.Add(s_colors[color.Property] + "[" + Color(color.Color) + "]"));
            drawn.Lengths?.ForEach(length =>
            {
                if (StyleArbitraryValueResolver.TryGetPrefix(length.Property, out var prefix))
                {
                    classes.Add(prefix + "[" + Number(length.Value) + Unit(length.Unit) + "]");
                }
            });
            return classes;

            void Add(string prefix, (float Value, float Velocity)? value, string unit)
            {
                if (value is { } drawnValue) classes.Add(prefix + "[" + Number(drawnValue.Value) + unit + "]");
            }
        }

        internal static void AddSkew(List<string> classes, (float X, float Y) angles)
        {
            classes.Add("skew-x-[" + Number(angles.X) + "deg]");
            classes.Add("skew-y-[" + Number(angles.Y) + "deg]");
        }

        // Adds the filter element shows, and says whether every function of it has a class.
        internal static bool OfFilter(VisualElement element, List<string> classes)
        {
            var spelled = new List<string>();
            foreach (var function in element.resolvedStyle.filter)
            {
                if (Spelled(function) is not { } cls) return false;
                spelled.Add(cls);
            }
            classes.AddRange(spelled);
            return spelled.Count > 0;
        }

        private static string? Spelled(FilterFunction function)
        {
            if (function.type == FilterFunctionType.Custom && function.customDefinition == BuiltInFilterDefinitions.DropShadow)
            {
                return "drop-shadow-[" + Amount(function, 0) + "px_" + Amount(function, 1) + "px_" + Amount(function, 2) + "px_"
                    + Color(function.GetParameter(3).colorValue) + "]";
            }
            var (prefix, unit) = function.type switch
            {
                FilterFunctionType.Blur => ("blur-", "px"),
                FilterFunctionType.Contrast => ("contrast-", string.Empty),
                FilterFunctionType.Grayscale => ("grayscale-", string.Empty),
                FilterFunctionType.Invert => ("invert-", string.Empty),
                FilterFunctionType.Sepia => ("sepia-", string.Empty),
                FilterFunctionType.Custom when function.customDefinition == BuiltInFilterDefinitions.Brightness
                    => ("brightness-", string.Empty),
                FilterFunctionType.Custom when function.customDefinition == BuiltInFilterDefinitions.Saturate
                    => ("saturate-", string.Empty),
                FilterFunctionType.Custom when function.customDefinition == BuiltInFilterDefinitions.HueRotate
                    => ("hue-rotate-", "deg"),
                _ => (null, string.Empty),
            };
            return prefix == null ? null : prefix + "[" + Amount(function, 0) + unit + "]";
        }

        private static string Amount(FilterFunction function, int index) => Number(function.GetParameter(index).floatValue);

        private static string Color(Color color) => "#" + ColorUtility.ToHtmlStringRGBA(color);

        private static string Unit(LengthUnit unit) => unit == LengthUnit.Percent ? "%" : "px";

        private static string Number(float value) => value.ToString("0.######", CultureInfo.InvariantCulture);

        private static readonly Dictionary<ArbitraryProperty, string> s_colors = new()
        {
            [ArbitraryProperty.TextColor] = "text-", [ArbitraryProperty.BackgroundColor] = "bg-",
            [ArbitraryProperty.BorderColor] = "border-", [ArbitraryProperty.BorderTopColor] = "border-t-",
            [ArbitraryProperty.BorderRightColor] = "border-r-", [ArbitraryProperty.BorderBottomColor] = "border-b-",
            [ArbitraryProperty.BorderLeftColor] = "border-l-", [ArbitraryProperty.BorderXColor] = "border-x-",
            [ArbitraryProperty.BorderYColor] = "border-y-",
        };
    }
}
