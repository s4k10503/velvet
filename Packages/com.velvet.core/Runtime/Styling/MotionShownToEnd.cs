using System;
using System.Collections.Generic;
using UnityEngine.UIElements;
#nullable enable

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

        // What of an element is to be seen: that it has a box, that it is visible.
        internal readonly record struct Seen(bool Box, bool Visible)
        {
            internal bool Of(ArbitraryProperty property) => property == ArbitraryProperty.Display ? Box : Visible;
        }

        // Read ahead of what ends the play that keeps element shown, whose inline value it drops.
        internal static Seen On(VisualElement element)
            => new(Shows(element, ArbitraryProperty.Display), Shows(element, ArbitraryProperty.Visibility));

        internal static Seen Under(VisualElement element, string[] classes)
            => new(!Hides(element, classes, ArbitraryProperty.Display), !Hides(element, classes, ArbitraryProperty.Visibility));

        // drives: whether a play of the element keeps the property already, whose inline value is no one else's then.
        internal static void Plan(VisualElement element, string[] toClasses, Seen seen, Func<ArbitraryProperty, bool> drives,
            ref MotionSpringClassParser.SpringPlan plan)
        {
            Add(ArbitraryProperty.Display, ref plan);
            Add(ArbitraryProperty.Visibility, ref plan);

            void Add(ArbitraryProperty property, ref MotionSpringClassParser.SpringPlan to)
            {
                if (Hides(element, toClasses, property) && seen.Of(property)
                    && (IsFree(element, property) || drives(property)))
                {
                    AddTo(ref to, property);
                }
            }
        }

        // Adds to a plan read for how long a play runs each of the two its poses change, which Framer mixes for the whole of
        // the play either way.
        internal static void Mix(VisualElement element, string[] fromClasses, string[] toClasses,
            ref MotionSpringClassParser.SpringPlan plan)
        {
            foreach (var property in s_properties)
            {
                if (Hides(element, fromClasses, property) != Hides(element, toClasses, property)
                    && plan.Lengths?.Exists(length => length.Property == property) != true)
                {
                    AddTo(ref plan, property);
                }
            }
        }

        private static void AddTo(ref MotionSpringClassParser.SpringPlan plan, ArbitraryProperty property)
            => (plan.Lengths ??= new List<MotionSpringClassParser.LengthChannelPlan>())
                .Add(new MotionSpringClassParser.LengthChannelPlan(property, 0f, Done, LengthUnit.Pixel));

        // Whether the sheets above an element, of which one off the panel has none yet, are to say if classes take it away.
        internal static bool AwaitsSheets(VisualElement element, string[] classes)
            => element.panel == null && Array.Exists(classes, StyleTransitionHold.Moved.IsKnownToSheetsAlone);

        // What of an element classes take away.
        internal static StyleLonghandSet TakenAway(VisualElement element, string[] classes)
        {
            var taken = StyleLonghandSet.Empty;
            foreach (var property in s_properties)
            {
                if (Hides(element, classes, property)) taken = taken.Union(StyleArbitraryLonghands.Of(property));
            }
            return taken;
        }

        // Has what was seen of element stay so over classes that take it away, and says whether it did.
        internal static bool Keep(VisualElement element, string[] classes, Seen seen)
        {
            var kept = false;
            foreach (var property in s_properties)
            {
                if (!Hides(element, classes, property) || !seen.Of(property) || !IsFree(element, property)) continue;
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
