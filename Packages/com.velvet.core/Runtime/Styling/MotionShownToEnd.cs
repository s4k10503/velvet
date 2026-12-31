#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Keeps an element shown under a play to a pose that takes it away (hidden, invisible, a class of an application's own
    // giving display: none or visibility: hidden) until that play has done the whole of the value, as Framer Motion mixes
    // the two keywords. An element that shows nothing yet has nothing to keep: the pose it comes with shows it at once.
    internal static class MotionShownToEnd
    {
        private const float Done = 100f;

        internal static bool Keeps(ArbitraryProperty property)
            => property is ArbitraryProperty.Display or ArbitraryProperty.Visibility;

        // drives: whether a play of the element keeps the property already, whose inline value is no one else's then.
        // startsAs: the classes the play starts from, null for what the element shows.
        internal static void Plan(VisualElement element, string[] toClasses, Func<ArbitraryProperty, bool> drives,
            ref MotionSpringClassParser.SpringPlan plan, string[]? startsAs = null)
        {
            Add(ArbitraryProperty.Display, ref plan);
            Add(ArbitraryProperty.Visibility, ref plan);

            bool StartsShown(ArbitraryProperty property)
                => startsAs == null ? Shows(element, property) : !Hides(element, startsAs, property);

            void Add(ArbitraryProperty property, ref MotionSpringClassParser.SpringPlan to)
            {
                if (Hides(element, toClasses, property) && StartsShown(property)
                    && (IsFree(element, property) || drives(property)))
                {
                    (to.Lengths ??= new List<MotionSpringClassParser.LengthChannelPlan>())
                        .Add(new MotionSpringClassParser.LengthChannelPlan(property, 0f, Done, LengthUnit.Pixel));
                }
            }
        }

        internal static bool TakesBoxAway(VisualElement element, string[] toClasses)
            => Hides(element, toClasses, ArbitraryProperty.Display);

        // Shows element over classes that take it away, and says whether it did.
        internal static bool Keep(VisualElement element, string[] classes)
        {
            var kept = false;
            foreach (var property in s_properties)
            {
                if (!Hides(element, classes, property) || !Shows(element, property) || !IsFree(element, property)) continue;
                Write(element, property, 0f);
                kept = true;
            }
            return kept;
        }

        private static readonly ArbitraryProperty[] s_properties = { ArbitraryProperty.Display, ArbitraryProperty.Visibility };

        internal static void LetGo(VisualElement element)
        {
            foreach (var property in s_properties) TryClear(element, property);
        }

        private static bool Shows(VisualElement element, ArbitraryProperty property)
            => element.panel != null && (property == ArbitraryProperty.Display
                ? element.resolvedStyle.display == DisplayStyle.Flex
                : element.resolvedStyle.visibility == Visibility.Visible);

        private static bool IsFree(VisualElement element, ArbitraryProperty property)
            => (property == ArbitraryProperty.Display ? element.style.display.keyword : element.style.visibility.keyword)
                == StyleKeyword.Null;

        private static bool Hides(VisualElement element, string[] classes, ArbitraryProperty property)
        {
            var utility = property == ArbitraryProperty.Display ? "hidden" : "invisible";
            return Array.Exists(classes, Takes);

            bool Takes(string cls)
            {
                if (StyleArbitraryValueResolver.StripImportant(cls, out _) == utility) return true;
                StyleSheetClassRules.TryRead(element, cls, out var writes);
                return writes.Hides.Overlaps(StyleArbitraryLonghands.Of(property));
            }
        }

        internal static void Write(VisualElement element, ArbitraryProperty property, float percent)
        {
            if (percent >= Done) TryClear(element, property);
            else if (property == ArbitraryProperty.Display) SuspenseHiddenElements.Write(element, DisplayStyle.Flex);
            else element.style.visibility = Visibility.Visible;
        }

        internal static bool TryClear(VisualElement element, ArbitraryProperty property)
        {
            if (property == ArbitraryProperty.Display) SuspenseHiddenElements.Write(element, StyleKeyword.Null);
            else if (property == ArbitraryProperty.Visibility) element.style.visibility = StyleKeyword.Null;
            else return false;
            return true;
        }
    }
}
