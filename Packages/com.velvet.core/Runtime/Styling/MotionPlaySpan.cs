namespace Velvet
{
    // How long a variant play on a config runs from the end of its delay until it has finished, as Framer Motion's
    // animation promise measures it: every pass a play repeats and the waits between them, a
    // Spring's slowest channel deciding, and infinity for a play that repeats without end.
    internal static class MotionPlaySpan
    {
        // How long a BeforeChildren parent holds its children: its delay and the span of what plays, which is none for a
        // play with no channel, and nothing for one that changes nothing.
        public static double HeldBy(StyleTransitionConfig config, string[]? fromClasses, string[]? toClasses,
            MotionSlotContext? context = null)
            => HeldBy(config, fromClasses, toClasses, MotionSpringClassParser.Resolve(fromClasses, toClasses, context: context));

        public static double HeldBy(StyleTransitionConfig config, string[]? fromClasses, string[]? toClasses,
            MotionSpringClassParser.SpringPlan plan)
            => config.Type is not (TransitionType.Bezier or TransitionType.Spring) || !plan.IsEmpty
                    ? config.DelaySec + Of(config, plan)
                    : SameClasses(fromClasses, toClasses) ? 0.0
                    : System.Math.Max(0f, config.DelaySec
                        + StylePropertyTransition.EarliestAfterSec(config.PropertyOverrides, config.DelaySec));

        // HeldBy of values that follow a driven play (MotionFollowedValues) alone.
        internal static double FollowedSec(StyleTransitionConfig config, MotionBesideCurve.Values values)
            => config.DelaySec + TransitionsEndSec(config, values,
                (float)Of(config, new MotionSpringClassParser.SpringPlan { Paint = MotionFollowedValues.Measured }));

        internal static bool SameClasses(string[]? a, string[]? b)
            => new System.Collections.Generic.HashSet<string>(a ?? System.Array.Empty<string>()).SetEquals(b ?? System.Array.Empty<string>());

        // A Bezier play's passes, or where its slowest PropertyOverrides entry ends where that is later.
        internal static double BezierSpanSec(StyleTransitionConfig config)
            => System.Math.Max(MotionRepeat.Of(config).TotalSec(config.DurationSec), OverridesEndSec(config));

        // Where the slowest PropertyOverrides entry ends, from the end of the play's delay.
        internal static double OverridesEndSec(StyleTransitionConfig config)
        {
            var end = 0.0;
            foreach (var entry in config.PropertyOverrides ?? System.Array.Empty<StylePropertyTransition>())
            {
                end = System.Math.Max(end, entry.EndAfterSec(config.DelaySec));
            }
            return end;
        }

        // Where the slowest of values ends, from the end of the play's delay: on the entry that times it, or on durationSec.
        internal static double TransitionsEndSec(StyleTransitionConfig config, MotionBesideCurve.Values values, float durationSec)
        {
            var end = double.NegativeInfinity;
            for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
            {
                var longhand = StyleLonghandSet.Of((StyleLonghand)i);
                if (!values.Longhands.Overlaps(longhand)) continue;
                var entry = DrivenTweenTiming.LastNaming(config.PropertyOverrides, longhand);
                end = System.Math.Max(end, entry?.EndAfterSec(config.DelaySec) ?? durationSec);
            }
            return values.Unlisted ? System.Math.Max(end, durationSec) : end;
        }

        private static double BezierEndSec(StyleTransitionConfig config, MotionSpringClassParser.SpringPlan plan)
        {
            var state = BezierTweenDriver.WithOverrides(
                BezierTweenDriver.Create(plan,
                    config.BezierX1, config.BezierY1, config.BezierX2, config.BezierY2, config.DurationSec,
                    MotionRepeat.Of(config)),
                config.PropertyOverrides, config.DelaySec);
            return state == null ? 0.0 : state.EndSec + StylePropertyTransition.EarliestAfterSec(config.PropertyOverrides, config.DelaySec);
        }

        // context: what the play is planned against (StyleAnimationScheduler.SlotContext), so the span counts only
        // the channels the play has.
        public static double Of(StyleTransitionConfig config, string[]? fromClasses, string[]? toClasses,
            MotionSlotContext? context = null)
            => Of(config, MotionSpringClassParser.Resolve(fromClasses, toClasses, context: context));

        private static double Of(StyleTransitionConfig config, MotionSpringClassParser.SpringPlan plan)
        {
            switch (config.Type)
            {
                case TransitionType.Bezier:
                    // A zero duration lands the pose at once, as a play with no channel does, so its repeat delay
                    // never runs, but its entries run. The built state measures an entry's default spring over the
                    // channel's own travel.
                    return config.DurationSec > 0f || config.DurationSec == 0f && StylePropertyTransition.AnyAnimates(config.PropertyOverrides)
                        ? BezierEndSec(config, plan)
                        : OverridesEndSec(config);
                case TransitionType.Spring:
                    // An instant spring ends where its delay does, its entries aside.
                    if (config.SpringIsInstant)
                    {
                        return OverridesEndSec(config);
                    }
                    return !config.SpringIsInstant
                        && SpringIntegrator.AreValidParameters(config.Stiffness, config.Damping, config.Mass)
                        ? StylePropertyTransition.EarliestAfterSec(config.PropertyOverrides, config.DelaySec)
                        + MotionSpringDriver.SpanSec(
                            MotionSpringDriver.WithOverrides(
                                MotionSpringDriver.Create(plan,
                                    config.Stiffness, config.Damping, config.Mass, MotionRepeat.Of(config), config.SpringSettleSec,
                                    perValueDefaults: config.PerValueDefaults),
                                config.PropertyOverrides, config.DelaySec),
                            MotionRepeat.Of(config))
                        : 0.0;
                default:
                    return System.Math.Max(OverridesEndSec(config), StyleAnimationScheduler.TweensOnSwap(config)
                        ? MotionRepeat.Of(config).TotalSec(config.DurationSec)
                        : config.DurationSec);
            }
        }
    }
}
