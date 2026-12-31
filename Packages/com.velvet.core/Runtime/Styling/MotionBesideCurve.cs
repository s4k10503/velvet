#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// The spring or the cubic-bezier of a play whose poses move a value no driver reads: a driver moves what it reads, and
    /// UI Toolkit's transitions the rest along <see cref="Curve"/> for <see cref="DurationSec"/>.
    /// </summary>
    internal sealed class MotionBesideCurve
    {
        private readonly Func<MotionSpringClassParser.SpringPlan, MotionSpringState?>? _spring;
        private readonly Func<MotionSpringClassParser.SpringPlan, BezierTweenState?>? _bezier;

        internal float DurationSec { get; }

        internal EaseFunction Curve { get; }

        private MotionBesideCurve(float durationSec, EaseFunction curve,
            Func<MotionSpringClassParser.SpringPlan, MotionSpringState?>? spring,
            Func<MotionSpringClassParser.SpringPlan, BezierTweenState?>? bezier)
            => (DurationSec, Curve, _spring, _bezier) = (durationSec, curve, spring, bezier);

        internal MotionSpringState? Spring(MotionSpringClassParser.SpringPlan plan) => _spring?.Invoke(plan);

        internal BezierTweenState? Bezier(MotionSpringClassParser.SpringPlan plan) => _bezier?.Invoke(plan);

        // Null for a spring that moves nothing over time. create: the driver's state for a plan.
        internal static MotionBesideCurve? OfSpring((float Stiffness, float Damping, float Mass) spring, double? settleSec,
            bool perValueDefaults, Func<MotionSpringClassParser.SpringPlan, MotionSpringState?> create)
        {
            if (perValueDefaults)
            {
                return new MotionBesideCurve(MotionSpringDriver.DefaultEaseSec, MotionSpringDriver.DefaultEase, create, null);
            }
            if (settleSec <= 0.0 || !SpringIntegrator.AreValidParameters(spring.Stiffness, spring.Damping, spring.Mass))
            {
                return null;
            }
            var durationSec = settleSec is { } settle ? (float)settle : MotionSpringDriver.ProgressRestSec(spring);
            return new MotionBesideCurve(durationSec, EaseFunction.OfRun(
                t => t >= 1f ? 1f : MotionSpringDriver.ProgressAt(t * durationSec, spring)), create, null);
        }

        // Null for one of no duration.
        internal static MotionBesideCurve? OfBezier(BezierCurve curve, float durationSec,
            Func<MotionSpringClassParser.SpringPlan, BezierTweenState?> create)
            => durationSec > 0f ? new MotionBesideCurve(durationSec, curve, null, create) : null;

        // Values of UI Toolkit's transitions. Unlisted: whether there may be one besides those of Longhands.
        internal readonly struct Values
        {
            internal StyleLonghandSet Longhands { get; init; }

            internal bool Unlisted { get; init; }

            internal bool Any => !Longhands.IsEmpty || Unlisted;
        }

        // The values of moved, of a swap between the two poses, that UI Toolkit can transition and no driver reads.
        // awaitsPanel: the element is being mounted, and what its classes write is not known until it is on a panel.
        internal static Values Carried(VisualElement element, string[] fromClasses, string[] toClasses,
            StyleTransitionHold.Moved moved, bool awaitsPanel)
        {
            var unread = StyleLonghandSet.Empty;
            foreach (var classes in new[] { fromClasses, toClasses })
            {
                foreach (var cls in MotionPresetClasses.Expand(classes))
                {
                    if (cls.Length > 0 && !StyleVariantClass.IsVariant(cls) && !MotionAtOnce.Lands(element, cls)
                        && !MotionSpringClassParser.Reads(cls))
                    {
                        unread = unread.Union(StyleTransitionHold.Moved.WrittenBy(element, new[] { cls }));
                    }
                }
            }
            var others = StyleTransitionHold.Moved.Except(null, unread).Union(MotionAtOnce.Longhands).Union(s_shown);
            var carried = StyleTransitionHold.Moved.Except(moved.Longhands, others);
            return new Values
            {
                Longhands = moved.Filter ? carried.Union(StyleLonghandSet.Of(StyleLonghand.Filter)) : carried,
                Unlisted = moved.Backdrop
                    || awaitsPanel && (NamesUnread(fromClasses, toClasses) || NamesUnread(toClasses, fromClasses)),
            };
        }

        // Whether classes, and not others, names one only the sheets of a panel still to come can say what it writes of.
        private static bool NamesUnread(string[] classes, string[] others)
            => Array.Exists(classes, cls => Array.IndexOf(others, cls) < 0 && !StyleVariantClass.IsVariant(cls)
                && !MotionSpringClassParser.Reads(cls) && StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls));

        // MotionShownToEnd's.
        private static readonly StyleLonghandSet s_shown = StyleArbitraryLonghands.Of(ArbitraryProperty.Display)
            .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.Visibility));
    }
}
