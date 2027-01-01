#nullable enable
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// What a play sets as it starts, ahead of any delay, as Framer Motion sets a value it cannot animate: a keyword,
    /// a URL, a slant or a stacking order. Framer animates <c>display</c> and <c>visibility</c>, so those are not among them.
    /// </summary>
    internal static class MotionAtOnce
    {
        // UI Toolkit runs no transition of the last two.
        private static readonly StyleLonghand[] s_longhands = StyleTransitionBehavior.LandedAtOnce.Select(Named)
            .Concat(new[] { StyleLonghand.Cursor, StyleLonghand.UnityTextGenerator }).ToArray();

        internal static readonly StyleLonghandSet Longhands =
            s_longhands.Aggregate(StyleLonghandSet.Empty, static (all, longhand) => all.Union(StyleLonghandSet.Of(longhand)));

        private static StyleLonghand Named(string ussName)
            => Enumerable.Range(0, StyleUtilityProperties.LonghandCount).Select(static i => (StyleLonghand)i)
                .First(longhand => StyleUtilityProperties.UssName(longhand) == ussName);

        internal static bool Holds(StyleLonghandSet longhands)
            => !longhands.IsEmpty && longhands.Union(Longhands) == Longhands;

        // Whether all cls writes is set at once.
        internal static bool Lands(VisualElement element, string cls)
            => StyleZIndexClass.IsZIndexClass(StyleArbitraryValueResolver.StripImportant(cls, out _))
                || !Written(element, cls).IsEmpty;

        // The longhands of a class whose every one is set at once, none of any other.
        private static StyleLonghandSet Written(VisualElement element, string cls)
            => StyleArbitraryValueResolver.StripImportant(cls, out _) is "italic" or "not-italic"
                ? StyleLonghandSet.Of(StyleLonghand.UnityFontStyle)
                : StyleTransitionHold.Moved.LonghandsAlone(element, cls) is { } longhands && Holds(longhands) ? longhands
                : StyleLonghandSet.Empty;

        // What of a class only stylesheets know is set at once and what not, false where it is all one or cannot be shown apart.
        internal static bool Mixes(VisualElement element, string cls, out StyleLonghandSet atOnce, out StyleLonghandSet moved)
        {
            (atOnce, moved) = (StyleLonghandSet.Empty, StyleLonghandSet.Empty);
            if (!StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls) || !StyleSheetClassRules.TryRead(element, cls, out var writes)
                || writes.Variables)
            {
                return false;
            }
            moved = StyleTransitionHold.Moved.Except(writes.Longhands, Longhands);
            atOnce = StyleTransitionHold.Moved.Except(writes.Longhands, moved);
            return !atOnce.IsEmpty && (writes.Filter || !moved.IsEmpty) && MotionPoseSheets.Parts(element, cls, atOnce);
        }

        // Transition entries that keep UI Toolkit from moving what the two poses set at once on the play's "all" entry.
        internal static List<StylePropertyName>? Names(VisualElement element, string[] fromClasses, string[] toClasses)
        {
            var written = fromClasses.Concat(toClasses)
                .Aggregate(StyleLonghandSet.Empty, (all, cls) => all.Union(
                    Mixes(element, cls, out var atOnce, out _) ? atOnce : Written(element, cls)));
            return written.IsEmpty ? null
                : s_longhands.Append(StyleLonghand.UnityFontStyle).Where(longhand => written.Contains(longhand))
                    .Select(static longhand => new StylePropertyName(StyleUtilityProperties.UssName(longhand))).ToList();
        }
    }
}
