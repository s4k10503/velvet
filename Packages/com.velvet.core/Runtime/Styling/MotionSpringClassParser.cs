using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>The style channel a spring transition can drive — see <see cref="MotionSpringClassParser"/>.</summary>
    internal enum SpringAxis
    {
        Opacity,
        TranslateX,
        TranslateY,
        Scale,
        Rotate,
    }

    /// <summary>
    /// Resolves class-defined targets into a spring or bezier plan. A supplied <see cref="MotionSlotContext"/>
    /// provides the element's current value when the from-side has no compatible value and identifies
    /// resting inline holders the swap leaves in place.
    /// </summary>
    /// <remarks>
    /// Scope: <see cref="SpringAxis.Opacity"/> and the transform trio (translate x/y in PIXELS, uniform scale,
    /// rotate degrees) are recognized here — matching the utilities <c>_effects.uss</c> / <c>_transforms.uss</c>
    /// define plus their arbitrary-value/spacing-scale equivalents in <see cref="StyleArbitraryValueResolver"/>.
    /// The color- and length-valued properties are recognized by <see cref="MotionPropertyClassParser"/> and
    /// carried in the same plan (see <see cref="SpringPlan.Colors"/> / <see cref="SpringPlan.Lengths"/>). A class
    /// neither parser reads a magnitude from (anything outside the property parser's own documented scope) is
    /// not animated, and where it is the token the cascade lets hold a slot, that slot is not animated from the
    /// other tokens on its side either — see <see cref="Claim"/>.
    /// </remarks>
    internal static class MotionSpringClassParser
    {
        /// <summary>One property-valued channel: which property to write, and the color it interpolates between.</summary>
        internal readonly struct ColorChannelPlan
        {
            public readonly ArbitraryProperty Property;
            public readonly Color From;
            public readonly Color To;

            public ColorChannelPlan(ArbitraryProperty property, Color from, Color to)
            {
                Property = property;
                From = from;
                To = to;
            }
        }

        /// <summary>
        /// One length-valued channel: which property to write, the magnitudes it interpolates between, and the
        /// unit the target carries; <see cref="MotionSlotContext"/> converts compatible current values into it.
        /// </summary>
        internal readonly struct LengthChannelPlan
        {
            public readonly ArbitraryProperty Property;
            public readonly float From;
            public readonly float To;
            public readonly LengthUnit Unit;

            public LengthChannelPlan(ArbitraryProperty property, float from, float to, LengthUnit unit)
            {
                Property = property;
                From = from;
                To = to;
                Unit = unit;
            }
        }

        /// <summary>
        /// A resolved (from, to) pair per channel; null when neither side of the swap named that channel (out of
        /// scope for this play). The five fixed axes have identity values to fall back on off-panel; the property
        /// channels need a compatible explicit or current start and an effective to-side target.
        /// </summary>
        internal struct SpringPlan
        {
            public (float from, float to)? Opacity;
            public (float from, float to)? TranslateX;
            public (float from, float to)? TranslateY;
            public (float from, float to)? Scale;
            // The y factor of a scale that differs per axis, Scale being its x factor; null for a uniform scale.
            public (float from, float to)? ScaleY;
            public (float from, float to)? Rotate;
            // Skew angles in degrees, which no style slot holds: a skew-* class is composed into the rotate and scale
            // slots (AuthoredTransform), so these channels write the element's skew angles instead (FiberSkewApplier.Drive).
            public (float from, float to)? SkewX;
            public (float from, float to)? SkewY;
            public List<ColorChannelPlan>? Colors;
            public List<LengthChannelPlan>? Lengths;
            // The one translate axis the swap names, and where it lands, when it names one alone.
            public (SpringAxis Axis, float To)? LoneTranslate;
            // The unit each translate channel's values are in. A channel's two ends share it.
            public LengthUnit TranslateXUnit;
            public LengthUnit TranslateYUnit;

            // The longhands one end of which is in pixels and the other a percentage of the parent, neither of them 0.
            public StyleLonghandSet Converts;

            // The play's hold on the paint layers, drawn along one progress of its own.
            public IMotionPaintLease? Paint;

            public bool IsEmpty => Opacity == null && TranslateX == null && TranslateY == null
                && Scale == null && Rotate == null && SkewX == null && SkewY == null && Colors == null && Lengths == null
                && Paint == null;
        }

        // Mirrors _effects.uss's fixed opacity scale exactly (a class outside this exact set has no matching
        // USS rule, so accepting it here would let the spring settle on a value the cleared inline style would
        // then NOT reproduce from the cascade).
        private static readonly Dictionary<string, float> s_opacity = new()
        {
            ["opacity-0"] = 0f, ["opacity-5"] = 0.05f, ["opacity-10"] = 0.1f, ["opacity-15"] = 0.15f,
            ["opacity-20"] = 0.2f, ["opacity-25"] = 0.25f, ["opacity-30"] = 0.3f, ["opacity-35"] = 0.35f,
            ["opacity-40"] = 0.4f, ["opacity-45"] = 0.45f, ["opacity-50"] = 0.5f, ["opacity-55"] = 0.55f,
            ["opacity-60"] = 0.6f, ["opacity-65"] = 0.65f, ["opacity-70"] = 0.7f, ["opacity-75"] = 0.75f,
            ["opacity-80"] = 0.8f, ["opacity-85"] = 0.85f, ["opacity-90"] = 0.9f, ["opacity-95"] = 0.95f,
            ["opacity-100"] = 1f,
        };

        /// <summary>
        /// Resolves a single class token to the spring channel it touches. Tries the static literal tables
        /// first (classes with a REAL static USS rule, so <see cref="StyleArbitraryValueResolver"/>
        /// deliberately does not parse them) — the opacity scale here, and the uniform scale / rotate
        /// magnitude shared from <see cref="StyleArbitraryValueResolver"/>'s own preset tables (single-sourced
        /// rather than a second hand-copied dictionary) — then falls back to
        /// <see cref="StyleArbitraryValueResolver.TryParse"/> for the bracket/spacing-scale forms that have no
        /// USS class at all (<c>translate-x-4</c>, <c>-rotate-6</c>, <c>opacity-[.5]</c>, …). A per-axis
        /// scale-x-/scale-y- is read per axis by <c>PairScaleAxes</c> instead.
        /// </summary>
        internal static bool TryParseAxisValue(string className, out SpringAxis axis, out float value)
            => TryParseAxisReading(className, out axis, out value, out var unit) && unit == LengthUnit.Pixel;

        // TryParseAxisValue, with the unit a translate is written in: the fractions and the full keyword read as
        // percentages of the element's own size.
        private static bool TryParseAxisReading(string className, out SpringAxis axis, out float value,
            out LengthUnit unit)
        {
            axis = default;
            value = 0f;
            unit = LengthUnit.Pixel;
            if (string.IsNullOrEmpty(className))
            {
                return false;
            }

            var core = StyleArbitraryValueResolver.StripImportant(className, out _);

            if (s_opacity.TryGetValue(core, out value))
            {
                axis = SpringAxis.Opacity;
                return true;
            }
            // Uniform scale-N, its bare value read as the resolver reads a scale preset's.
            if (core.StartsWith("scale-", System.StringComparison.Ordinal)
                && StyleArbitraryValueResolver.TryGetAxisScale(core.AsSpan("scale-".Length), out value))
            {
                axis = SpringAxis.Scale;
                return true;
            }
            // rotate-N / rotate-nN: the magnitude table is shared with the resolver's own negative-rotate
            // preset (which only ever stores the unsigned form, negating the negative "-rotate-N" spelling
            // itself); the sign here is decided by which of the two class spellings this token used.
            if (core.StartsWith("rotate-", System.StringComparison.Ordinal))
            {
                var suffix = core.Substring("rotate-".Length);
                var negated = suffix.StartsWith("n", System.StringComparison.Ordinal);
                var magnitude = negated ? suffix.Substring(1) : suffix;
                if (StyleArbitraryValueResolver.TryGetRotateScale(magnitude, out var degrees))
                {
                    axis = SpringAxis.Rotate;
                    value = negated ? -degrees : degrees;
                    return true;
                }
            }

            if (StyleArbitraryValueResolver.TryParse(core, out var arbitrary))
            {
                switch (arbitrary.Property)
                {
                    case ArbitraryProperty.Opacity:
                        axis = SpringAxis.Opacity;
                        value = arbitrary.Value;
                        return true;
                    case ArbitraryProperty.Scale:
                    case ArbitraryProperty.ScaleBoth:
                        axis = SpringAxis.Scale;
                        value = arbitrary.Value;
                        return true;
                    case ArbitraryProperty.Rotate:
                        axis = SpringAxis.Rotate;
                        value = arbitrary.Value;
                        return true;
                    case ArbitraryProperty.TranslateX when ReadsAsTranslate(arbitrary):
                        axis = SpringAxis.TranslateX;
                        value = arbitrary.Value;
                        unit = arbitrary.Unit;
                        return true;
                    case ArbitraryProperty.TranslateY when ReadsAsTranslate(arbitrary):
                        axis = SpringAxis.TranslateY;
                        value = arbitrary.Value;
                        unit = arbitrary.Unit;
                        return true;
                }
            }

            return false;
        }

        private static bool ReadsAsTranslate(in ArbitraryStyle arbitrary) => arbitrary.Expression == null;

        // A translate only the element can put a number on, as calc(100% + 16px).
        internal static bool TryParseMeasuredTranslate(string className, out ArbitraryStyle translate)
            => StyleArbitraryValueResolver.TryParse(StyleArbitraryValueResolver.StripImportant(className, out _), out translate)
                && translate.Expression != null
                && translate.Property is ArbitraryProperty.TranslateX or ArbitraryProperty.TranslateY or ArbitraryProperty.Translate;

        private static bool TryParseBothTranslateAxes(string className, out float value, out LengthUnit unit)
        {
            var core = StyleArbitraryValueResolver.StripImportant(className, out _);
            var parsed = StyleArbitraryValueResolver.TryParse(core, out var arbitrary)
                && arbitrary.Property == ArbitraryProperty.Translate && ReadsAsTranslate(arbitrary);
            value = parsed ? arbitrary.Value : 0f;
            unit = parsed ? arbitrary.Unit : LengthUnit.Pixel;
            return parsed;
        }

        /// <summary>
        /// Builds the spring plan for a from/to class-array swap — see <see cref="PairAxis"/> for the five fixed
        /// axes and <see cref="PairProperties"/> for the property channels. <paramref name="context"/>, when the
        /// element is attached to a panel, includes resting holders for the delta's slots and supplies the
        /// start where no explicit from-side value wins; one read off a panel includes only the element's own
        /// important holders. Translate x/y compose onto one
        /// inline style, so naming one axis forces a channel for the other, which rests at <paramref
        /// name="restingTranslateX"/> / <paramref name="restingTranslateY"/> — the element's own inline translate,
        /// read by the caller before the swap lands.
        /// </summary>
        internal static SpringPlan Resolve(string[]? fromClasses, string[]? toClasses,
            float restingTranslateX = 0f, float restingTranslateY = 0f, MotionSlotContext? context = null)
            => ResolveResting(fromClasses, toClasses,
                new Translate(new Length(restingTranslateX), new Length(restingTranslateY)), context);

        /// <summary>Resolve with the resting translate in the units the element holds it in.</summary>
        internal static SpringPlan ResolveResting(string[]? fromClasses, string[]? toClasses, Translate restingTranslate,
            MotionSlotContext? context = null)
        {
            using var themeScope = context != null ? context.UseTheme() : StyleThemeTokens.Use(null);
            var fromTokens = Tokens(fromClasses, context);
            var toTokens = Tokens(toClasses, context);
            var written = WrittenBy(fromTokens).Union(WrittenBy(toTokens));
            var from = Scan(fromTokens, context, written);
            var to = Scan(toTokens, context, written, context?.Uncovered);

            var reading = context is { Attached: true } ? context : null;
            var plan = new SpringPlan();
            PairProperties(in from, in to, reading, context, ref plan);
            plan.Opacity = PairAxis(in from, in to, ArbitraryProperty.Opacity, reading, context, out _);
            PairTranslate(in from, in to, restingTranslate, reading, context, ref plan);
            plan.Scale = PairAxis(in from, in to, ArbitraryProperty.Scale, reading, context, out _);
            plan.Rotate = PairAxis(in from, in to, ArbitraryProperty.Rotate, reading, context, out _);
            PairScaleAxes(fromTokens, toTokens, context, reading, ref plan);
            PairSkew(fromClasses, toClasses, context, ref plan);
            return plan;
        }

        // Whether the plan of a swap has a number for where slot, a translate axis, the scale or the rotation, ends.
        internal static bool ReadsEnd(string[] fromClasses, string[] toClasses, ArbitraryProperty slot, MotionSlotContext context)
        {
            using var themeScope = context.UseTheme();
            var toTokens = Tokens(toClasses, context);
            var to = Scan(toTokens, context, WrittenBy(Tokens(fromClasses, context)).Union(WrittenBy(toTokens)));
            if (slot == ArbitraryProperty.Scale)
            {
                TryReadScale(toTokens, context, out var scale);
                if (scale.PerAxis) return !scale.Rejected;
            }
            var rejected = slot != ArbitraryProperty.Rotate && slot != ArbitraryProperty.Scale && to.RejectedTranslate;
            return !rejected && !to.HeldUnread(slot);
        }

        // The classes of one side as the element's theme reads them. The place each carries is the one in Tailwind's
        // order, not the position written: two inline tokens of one property settle as the mounted element settles them
        // (StyleInlineSheetOrder).
        private static List<MotionPoseToken> Tokens(string[]? classes, MotionSlotContext? context)
        {
            var tokens = new List<MotionPoseToken>();
            if (classes == null)
            {
                return tokens;
            }
            var places = StyleRuleOrder.OrdinalsOf(classes, out var generals);
            for (var i = 0; i < classes.Length; i++)
            {
                if (string.IsNullOrEmpty(classes[i]))
                {
                    continue;
                }
                if (context == null)
                {
                    tokens.Add(new MotionPoseToken(classes[i], classes[i], places[i]));
                }
                else
                {
                    context.AddTokens(classes[i], places[i], generals?[i] ?? places[i], tokens);
                }
            }
            return tokens;
        }

        // The skew channels of a swap. An axis neither side writes rests where it is; one a side writes runs between
        // that side's angle and the other side's, which is the element's resting angle (MotionSlotContext.RestingSkew)
        // for an exit's from-side, zero where an exit's other side does not write it, and for a to-side of any other play
        // that does not, what the element's own classes give (MotionSlotContext.OwnSkew). An enter that
        // goes on from what is shown starts from that angle instead (MotionSlotContext.ShownSkew).
        private static void PairSkew(string[]? fromClasses, string[]? toClasses, MotionSlotContext? context,
            ref SpringPlan plan)
        {
            if (!StyleSkewClass.HasSkewClass(fromClasses) && !StyleSkewClass.HasSkewClass(toClasses))
            {
                return;
            }
            var written = (From: StyleSkewClass.WrittenAngles(fromClasses), To: StyleSkewClass.WrittenAngles(toClasses));
            var resting = context?.RestingSkew ?? default;
            var own = context?.OwnSkew ?? default;
            var exit = context?.ForExit == true;
            var shown = context?.ShownSkew;
            plan.SkewX = exit ? PairExitSkewAxis(written.From.X, written.To.X, resting.X)
                : PairSkewAxis(shown?.X, written.From.X, written.To.X, own.X);
            plan.SkewY = exit ? PairExitSkewAxis(written.From.Y, written.To.Y, resting.Y)
                : PairSkewAxis(shown?.Y, written.From.Y, written.To.Y, own.Y);
        }

        private static (float from, float to)? PairSkewAxis(float? shown, float? from, float? to, float own)
            => from == null && to == null ? null : Moving(shown ?? from ?? 0f, to ?? own);

        private static (float from, float to)? PairExitSkewAxis(float? from, float? to, float resting)
            => from == null && to == null ? null : Moving(resting, to ?? 0f);

        private static (float from, float to)? Moving(float start, float end) => start == end ? null : (start, end);

        // What the channels of `plan` write.
        internal static StyleLonghandSet Longhands(SpringPlan plan)
        {
            var longhands = StyleLonghandSet.Empty;
            void Add(StyleLonghandSet written) => longhands = longhands.Union(written);
            if (plan.Opacity != null) Add(StyleLonghandSet.Of(StyleLonghand.Opacity));
            if (plan.TranslateX != null || plan.TranslateY != null) Add(StyleLonghandSet.Of(StyleLonghand.Translate));
            if (plan.Scale != null) Add(StyleLonghandSet.Of(StyleLonghand.Scale));
            if (plan.Rotate != null) Add(StyleLonghandSet.Of(StyleLonghand.Rotate));
            plan.Colors?.ForEach(color => Add(StyleArbitraryLonghands.Of(color.Property)));
            plan.Lengths?.ForEach(length => Add(StyleArbitraryLonghands.Of(length.Property)));
            return longhands;
        }

        // `plan` with the channels that write none of `longhands` left out, or whole where that leaves nothing to play.
        internal static SpringPlan Only(SpringPlan plan, StyleLonghandSet longhands)
            => Keeping(plan, longhands) is { IsEmpty: false } kept ? kept : plan;

        // `plan` with the channels that write none of `longhands` left out; those of its skew and its paint layers stay.
        internal static SpringPlan Keeping(SpringPlan plan, StyleLonghandSet longhands)
        {
            if (!longhands.Contains(StyleLonghand.Opacity)) plan.Opacity = null;
            if (!longhands.Contains(StyleLonghand.Translate)) (plan.TranslateX, plan.TranslateY) = (null, null);
            if (!longhands.Contains(StyleLonghand.Scale)) (plan.Scale, plan.ScaleY) = (null, null);
            if (!longhands.Contains(StyleLonghand.Rotate)) plan.Rotate = null;
            plan.Colors = plan.Colors?.FindAll(color => longhands.Overlaps(StyleArbitraryLonghands.Of(color.Property)));
            plan.Lengths = plan.Lengths?.FindAll(length => longhands.Overlaps(StyleArbitraryLonghands.Of(length.Property)));
            if (plan.Colors is { Count: 0 }) plan.Colors = null;
            if (plan.Lengths is { Count: 0 }) plan.Lengths = null;
            return plan;
        }

        // `plan`, each channel `start` also holds starting from `start`'s value rather than its own from-side.
        internal static SpringPlan StartingFrom(SpringPlan plan, SpringPlan start)
        {
            plan.Opacity = StartingFrom(plan.Opacity, start.Opacity);
            if (plan.TranslateXUnit == start.TranslateXUnit) plan.TranslateX = StartingFrom(plan.TranslateX, start.TranslateX);
            if (plan.TranslateYUnit == start.TranslateYUnit) plan.TranslateY = StartingFrom(plan.TranslateY, start.TranslateY);
            plan.Scale = StartingFrom(plan.Scale, start.Scale);
            plan.ScaleY = StartingFrom(plan.ScaleY, start.ScaleY ?? start.Scale);
            plan.Rotate = StartingFrom(plan.Rotate, start.Rotate);
            StartingFrom(plan.Colors, start.Colors, static (p, s) => p.Property == s.Property,
                static (p, s) => new ColorChannelPlan(p.Property, s.From, p.To));
            StartingFrom(plan.Lengths, start.Lengths, static (p, s) => p.Property == s.Property && p.Unit == s.Unit,
                static (p, s) => new LengthChannelPlan(p.Property, s.From, p.To, p.Unit));
            return plan;
        }

        private static (float from, float to)? StartingFrom((float from, float to)? channel, (float from, float to)? start)
            => channel == null || start == null ? channel : (start.Value.from, channel.Value.to);

        private static void StartingFrom<T>(List<T>? plan, List<T>? start, Func<T, T, bool> matches,
            Func<T, T, T> startingFrom)
        {
            if (plan == null || start == null)
            {
                return;
            }
            for (var i = 0; i < plan.Count; i++)
            {
                var channel = plan[i];
                var held = start.FindIndex(s => matches(channel, s));
                if (held >= 0) plan[i] = startingFrom(channel, start[held]);
            }
        }

        // A `start` for StartingFrom: each channel a driver's play has, holding the value given for it, so a play
        // whose channels have all been released reads as empty.
        internal static SpringPlan Holding<TColor, TLength>((float? opacity, float? translateX, float? translateY,
                float? scale, float? rotate) axes, List<TColor>? colors, Converter<TColor, ColorChannelPlan> color,
            List<TLength>? lengths, Converter<TLength, LengthChannelPlan> length)
            => new()
            {
                Opacity = Holding(axes.opacity),
                TranslateX = Holding(axes.translateX),
                TranslateY = Holding(axes.translateY),
                Scale = Holding(axes.scale),
                Rotate = Holding(axes.rotate),
                Colors = colors is { Count: > 0 } ? colors.ConvertAll(color) : null,
                Lengths = lengths is { Count: > 0 } ? lengths.ConvertAll(length) : null,
            };

        private static (float from, float to)? Holding(float? value) => value is { } v ? (v, v) : null;

        // basis: what a percentage is converted by, a context that reads no value among them.
        private static (float from, float to)? PairAxis(in SideScan from, in SideScan to,
            ArbitraryProperty axis, MotionSlotContext? context, MotionSlotContext? basis, out LengthUnit unit)
        {
            var identity = axis is ArbitraryProperty.Opacity or ArbitraryProperty.Scale ? 1f : 0f;
            unit = LengthUnit.Pixel;
            var fromValue = from.ValueOf(axis);
            var toValue = to.ValueOf(axis);
            if ((!fromValue.HasValue && !toValue.HasValue) || to.HeldUnread(axis))
            {
                return null;
            }
            var end = new ArbitraryStyle(axis, toValue ?? identity, toValue.HasValue ? to.UnitOf(axis) : from.UnitOf(axis));
            unit = end.Unit;
            if (fromValue.HasValue && HoldsExplicitStart(context, from.WasSwapped(axis), axis))
            {
                var named = new ArbitraryStyle(axis, fromValue.Value, from.UnitOf(axis));
                if (ShareUnit(axis, ref named, ref end, basis))
                {
                    unit = end.Unit;
                    return (named.Value, end.Value);
                }
                if (context is not { FromRest: true })
                {
                    // Two lengths no size converts share no space to move through, so the axis lands with the swap.
                    return (end.Value, end.Value);
                }
            }
            if (context != null && !(context.FromRest && !fromValue.HasValue && context.NativeTransitionRunning(axis)
                && !from.HeldUnread(axis)))
            {
                var shownIn = fromValue.HasValue ? from.UnitOf(axis) : LengthUnit.Pixel;
                if (!context.TryReadMove(axis, shownIn, ref end, out var current)) return null;
                unit = end.Unit;
                return (current.Value, end.Value);
            }
            return from.HeldUnread(axis) ? null : (identity, end.Value);
        }

        // Brings the two ends of a move to one unit: the one they share, the other's for a zero, and pixels for any other
        // two, where Framer measures both as the play starts. False, with both left as they are, where no size converts them.
        internal static bool ShareUnit(ArbitraryProperty slot, ref ArbitraryStyle start, ref ArbitraryStyle end,
            MotionSlotContext? basis)
        {
            var unit = start.Unit == end.Unit || start.Value == 0f ? end.Unit : end.Value == 0f ? start.Unit : LengthUnit.Pixel;
            if (!TryIn(start, out var from) || !TryIn(end, out var to))
            {
                return false;
            }
            (start, end) = (new ArbitraryStyle(slot, from, unit), new ArbitraryStyle(slot, to, unit));
            return true;

            bool TryIn(ArbitraryStyle value, out float converted)
            {
                converted = value.Value;
                return value.Unit == unit || value.Value == 0f
                    || basis?.TryInUnit(slot, value.Value, value.Unit, unit, out converted) == true;
            }
        }

        // A slot a running play, a native transition or a gesture has starts from the value on screen; the swapped-out
        // class value is where that slot rests, not where it is.
        private static bool HoldsExplicitStart(MotionSlotContext? context, bool swapped, ArbitraryProperty slot)
            => context == null
                || (swapped && (context.FromRest || !StartsFromShown(context, slot)));

        private static bool StartsFromShown(MotionSlotContext context, ArbitraryProperty slot)
            => context.DrivenByLivePlay(slot) || context.NativeTransitionRunning(slot) || context.TakesFromGesture(slot);

        private readonly struct SideScan
        {
            public float? Opacity { get; init; }
            public float? TranslateX { get; init; }
            public float? TranslateY { get; init; }
            public float? Scale { get; init; }
            public float? Rotate { get; init; }
            public LengthUnit TranslateXUnit { get; init; }
            public LengthUnit TranslateYUnit { get; init; }
            public Dictionary<ArbitraryProperty, ArbitraryStyle>? Properties { get; init; }
            // The longhands held by a token no magnitude is read from, and those held by a -auto length.
            public StyleLonghandSet UnreadProperties { get; init; }
            public StyleLonghandSet AutoProperties { get; init; }
            public int SwappedAxes { get; init; }
            public StyleLonghandSet SwappedProperties { get; init; }

            public bool WasSwapped(ArbitraryProperty axis) => (SwappedAxes & (1 << s_slotIndex[(int)axis])) != 0;

            // One bit per axis, at the axis's position in s_slots, for an axis held by an unreadable token.
            public int UnreadAxes { get; init; }

            public float? ValueOf(ArbitraryProperty axis) => axis switch
            {
                ArbitraryProperty.Opacity => Opacity,
                ArbitraryProperty.TranslateX => TranslateX,
                ArbitraryProperty.TranslateY => TranslateY,
                ArbitraryProperty.Scale => Scale,
                ArbitraryProperty.Rotate => Rotate,
                _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, null),
            };

            public LengthUnit UnitOf(ArbitraryProperty axis)
                => axis == ArbitraryProperty.TranslateX ? TranslateXUnit
                    : axis == ArbitraryProperty.TranslateY ? TranslateYUnit : LengthUnit.Pixel;

            public bool HeldUnread(ArbitraryProperty axis) => (UnreadAxes & (1 << s_slotIndex[(int)axis])) != 0;

            // A rejected value holding either translate axis, which leaves the element no translation at all.
            public bool RejectedTranslate { get; init; }
        }

        // Translate x/y are independent springs but always compose onto ONE inline `translate` (UI Toolkit has
        // no separate translateX/translateY style), so once either axis is in scope the other gets a channel
        // too. An axis with no channel of its own — forced into the plan only because its sibling needed one —
        // pins at the element's own resting value, so a base translate-y-* class the swap never touches does not
        // get stomped to 0 for the swap's duration.
        private static void PairTranslate(in SideScan from, in SideScan to, Translate resting,
            MotionSlotContext? context, MotionSlotContext? basis, ref SpringPlan plan)
        {
            // The resolver draws no translation where the to-side holds a rejected value on either axis, so neither
            // axis gets a channel and the swap lands at once. A rejected scale-x-/scale-y- needs no such rule: it
            // holds the one scale channel unread.
            if (to.RejectedTranslate)
            {
                return;
            }
            var x = PairAxis(in from, in to, ArbitraryProperty.TranslateX, context, basis, out var xUnit);
            var y = PairAxis(in from, in to, ArbitraryProperty.TranslateY, context, basis, out var yUnit);
            if (x == null && y == null)
            {
                return;
            }
            plan.TranslateX = x ?? (resting.x.value, resting.x.value);
            plan.TranslateY = y ?? (resting.y.value, resting.y.value);
            plan.TranslateXUnit = x != null ? xUnit : resting.x.unit;
            plan.TranslateYUnit = y != null ? yUnit : resting.y.unit;
            // Read off the swap's classes rather than off x and y, which a resting translate class also fills.
            var swapped = new SideScan { SwappedAxes = from.SwappedAxes | to.SwappedAxes };
            var (swapsX, swapsY) = (swapped.WasSwapped(ArbitraryProperty.TranslateX),
                swapped.WasSwapped(ArbitraryProperty.TranslateY));
            plan.LoneTranslate = swapsX == swapsY ? null
                : swapsX ? (SpringAxis.TranslateX, plan.TranslateX.Value.to)
                : (SpringAxis.TranslateY, plan.TranslateY.Value.to);
        }

        /// <summary>
        /// Turns the two sides' property tables into channels. A slot the to-side reads a value for becomes a
        /// channel, starting from the from-side's value, else from what the element shows now, in the unit
        /// <see cref="ShareUnit"/> gives. Unlike the five fixed axes there is no identity value to stand in where neither exists —
        /// "no background color declared" is not the same statement as "transparent" — so such a slot falls back
        /// to the plain class swap, which lands it instantly, as does a slot only the from-side reads.
        /// </summary>
        private static void PairProperties(in SideScan fromSide, in SideScan toSide, MotionSlotContext? context,
            MotionSlotContext? basis, ref SpringPlan plan)
        {
            var fromProperties = fromSide.Properties;
            var toProperties = toSide.Properties;
            PairRestingTargets(in fromSide, in toSide, context, ref plan);
            if (toProperties == null)
            {
                return;
            }
            foreach (var (property, target) in toProperties)
            {
                var to = target;
                var isColor = MotionPropertyClassParser.IsColor(property);
                ArbitraryStyle from = default;
                var hasFrom = fromProperties != null && fromProperties.TryGetValue(property, out from)
                    && HoldsExplicitStart(context, fromSide.SwappedProperties.Overlaps(StyleArbitraryLonghands.Of(property)), property)
                    && (isColor || ShareUnit(property, ref from, ref to, basis));
                var left = fromProperties?.TryGetValue(property, out var named) == true ? named : (ArbitraryStyle?)null;
                var shownIn = left?.Unit ?? LengthUnit.Pixel;
                if (!hasFrom && (context == null || !context.TryReadMove(property, shownIn, ref to, out from)))
                {
                    continue;
                }
                if (isColor)
                {
                    (plan.Colors ??= new List<ColorChannelPlan>())
                        .Add(new ColorChannelPlan(property, from.Color, to.Color));
                    continue;
                }
                (plan.Lengths ??= new List<LengthChannelPlan>())
                    .Add(new LengthChannelPlan(property, from.Value, to.Value, to.Unit));
                if (left is { } leaves) NoteConverted(property, leaves, target, ref plan);
                NoteConverted(property, from, target, ref plan);
            }
        }

        // A slot only the from-side reads, or one the to-side leaves to a -auto length, heads for what the element shows
        // on it now, where that differs from the from-side's value: an element that already carries the pose it plays
        // into shows that pose's value, where one still showing the from-side would read its own back and
        // stand still. Without a panel to read, or a unit to read it in, the slot lands with the swap.
        private static void PairRestingTargets(in SideScan fromSide, in SideScan toSide, MotionSlotContext? context,
            ref SpringPlan plan)
        {
            if (context is not { CarriesTarget: true } || fromSide.Properties == null)
            {
                return;
            }
            foreach (var (property, from) in fromSide.Properties)
            {
                var longhands = StyleArbitraryLonghands.Of(property);
                var named = toSide.Properties != null && toSide.Properties.ContainsKey(property);
                if (named || toSide.UnreadProperties.Overlaps(longhands)
                    || !context.TryReadResting(property, from.Unit, out var resting) || SameValue(property, from, resting))
                {
                    continue;
                }
                if (MotionPropertyClassParser.IsColor(property))
                {
                    (plan.Colors ??= new List<ColorChannelPlan>()).Add(new ColorChannelPlan(property, from.Color, resting.Color));
                    continue;
                }
                (plan.Lengths ??= new List<LengthChannelPlan>())
                    .Add(new LengthChannelPlan(property, from.Value, resting.Value, from.Unit));
                NoteConverted(property, from, new ArbitraryStyle(property, resting.Value, LengthUnit.Pixel), ref plan);
            }
        }

        private static void NoteConverted(ArbitraryProperty property, in ArbitraryStyle start, in ArbitraryStyle end,
            ref SpringPlan plan)
        {
            if (start.Unit != end.Unit && start.Value != 0f && end.Value != 0f)
            {
                plan.Converts = plan.Converts.Union(StyleArbitraryLonghands.Of(property));
            }
        }

        private static bool SameValue(ArbitraryProperty property, ArbitraryStyle a, ArbitraryStyle b)
            => MotionPropertyClassParser.IsColor(property) ? a.Color == b.Color : Mathf.Abs(a.Value - b.Value) < 0.01f;

        #region Per-axis scale

        // What one side's scale tokens give each axis, as the resolver's ApplyCombinedScale draws them: an axis
        // layer (scale-x-*, scale-y-*, a negated or unlisted scale-<n>) takes its axis over the sheet's scale-<n>
        // class, which the other axis falls back on; a scale-[…] at or above every axis layer is drawn alone.
        private struct ScaleReading
        {
            public float X;
            public float Y;
            public bool Swapped;
            public bool PerAxis;
            public bool Rejected;
        }

        private struct ScaleHolder
        {
            public long Key;
            public float Value;
            public bool Swapped;
        }

        // The holders of one side's scale layers, collected a token at a time. A holder of equal rank replaces the one
        // before it, resting classes being collected first, as Claim does.
        private sealed class ScaleHolders
        {
            private readonly StyleLonghandSet _importantClasses;
            private ScaleHolder _x = Empty, _y = Empty, _both = Empty, _sheetX = Empty, _sheetY = Empty,
                _bracket = Empty;
            public bool PerAxis;
            public bool Rejected;

            public ScaleHolders(StyleLonghandSet importantClasses) => _importantClasses = importantClasses;

            private static ScaleHolder Empty => new() { Key = -1 };

            public void Add(string cls, string reads, int index, bool swapped)
            {
                if (string.IsNullOrEmpty(cls) || !TryRank(cls, index, out var token)
                    || !token.Written.Contains(StyleLonghand.Scale)
                    || (!token.Important && IsSubset(token.Written, _importantClasses)))
                {
                    return;
                }
                if (!token.Inline)
                {
                    AddSheet(reads, token.Precedence, swapped);
                    return;
                }
                var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
                if (!StyleArbitraryValueResolver.TryParseLayer(core, out var layer))
                {
                    return;
                }
                if (layer.Rejected)
                {
                    Rejected = true;
                    return;
                }
                AddLayer(layer.Property, new ScaleHolder
                {
                    Key = token.Precedence, Value = layer.Keyword == StyleKeyword.Undefined ? layer.Value : 1f,
                    Swapped = swapped,
                });
            }

            private void AddSheet(string cls, long key, bool swapped)
            {
                var both = TryParseAxisValue(cls, out var axis, out var factor) && axis == SpringAxis.Scale;
                var (x, y) = (both, both);
                // An application's class of two factors.
                if (!both && StyleArbitraryValueResolver.TryParseLayer(cls, out var layer))
                {
                    factor = layer.Value;
                    (x, y) = (layer.Property == ArbitraryProperty.ScaleX, layer.Property == ArbitraryProperty.ScaleY);
                    PerAxis |= x || y;
                }
                var held = new ScaleHolder { Key = key, Value = factor, Swapped = swapped };
                if (x && key >= _sheetX.Key) _sheetX = held;
                if (y && key >= _sheetY.Key) _sheetY = held;
            }

            private void AddLayer(ArbitraryProperty property, ScaleHolder held)
            {
                PerAxis |= property is ArbitraryProperty.ScaleX or ArbitraryProperty.ScaleY;
                switch (property)
                {
                    case ArbitraryProperty.ScaleX when held.Key >= _x.Key: _x = held; break;
                    case ArbitraryProperty.ScaleY when held.Key >= _y.Key: _y = held; break;
                    case ArbitraryProperty.ScaleBoth when held.Key >= _both.Key: _both = held; break;
                    case ArbitraryProperty.Scale when held.Key >= _bracket.Key: _bracket = held; break;
                }
            }

            public bool Any => _x.Key >= 0 || _y.Key >= 0 || _both.Key >= 0 || _sheetX.Key >= 0 || _sheetY.Key >= 0
                || _bracket.Key >= 0
                || Rejected;

            public ScaleReading Read()
            {
                var xLayer = _both.Key > _x.Key ? _both : _x;
                var yLayer = _both.Key > _y.Key ? _both : _y;
                var reading = new ScaleReading { PerAxis = PerAxis, Rejected = Rejected };
                // MUTANT_SURVIVES(unreachable, boundary): _bracket is set only from an inline scale-[…] layer, keyed at AxisScaleRank or above, so its key is -1 or far above 0 and never 0.
                if (_bracket.Key >= 0 && (xLayer.Key < 0 || _bracket.Key >= xLayer.Key)
                    && (yLayer.Key < 0 || _bracket.Key >= yLayer.Key))
                {
                    (reading.X, reading.Y, reading.Swapped) = (_bracket.Value, _bracket.Value, _bracket.Swapped);
                    return reading;
                }
                var xHolder = xLayer.Key >= 0 ? xLayer : _sheetX;
                var yHolder = yLayer.Key >= 0 ? yLayer : _sheetY;
                reading.X = xHolder.Key >= 0 ? xHolder.Value : 1f;
                reading.Y = yHolder.Key >= 0 ? yHolder.Value : 1f;
                // MUTANT_SURVIVES(unreachable, boundary): a holder is an inline axis layer, keyed at AxisScaleRank or above, or the sheet holder, keyed by a scale utility's cascade position, and position 0 is bg-amber-50's, which writes no scale; so no key is 0.
                reading.Swapped = (xHolder.Key >= 0 && xHolder.Swapped) || (yHolder.Key >= 0 && yHolder.Swapped);
                return reading;
            }
        }

        private static bool TryReadScale(List<MotionPoseToken> swapTokens, MotionSlotContext? context, out ScaleReading reading)
        {
            var holders = new ScaleHolders(CollectImportantClasses(swapTokens, context));
            if (context != null)
            {
                var resting = new List<MotionPoseToken>();
                foreach (var cls in context.PlannedResting())
                {
                    if (context.TakesResting || cls.StartsWith("!", StringComparison.Ordinal))
                    {
                        holders.Add(cls, cls, 0, swapped: false);
                        resting.Clear();
                        if (context.TakesResting) context.AddTransform(cls, 0, resting);
                        foreach (var token in resting) holders.Add(token.Class, token.Reads, 0, swapped: false);
                    }
                }
            }
            foreach (var token in swapTokens)
            {
                holders.Add(token.Class, token.Reads, token.Place, swapped: true);
            }
            reading = holders.Any ? holders.Read() : default;
            return holders.Any;
        }

        // Replaces the uniform scale channel with an x and a y one where a side names an axis of its own, or an exit takes
        // the scale from a gesture that has the axes apart. The sides
        // are read here rather than through the slot claims, which keep one winner per slot.
        private static void PairScaleAxes(List<MotionPoseToken> fromTokens, List<MotionPoseToken> toTokens,
            MotionSlotContext? context, MotionSlotContext? reading, ref SpringPlan plan)
        {
            var hasFrom = TryReadScale(fromTokens, context, out var from);
            var hasTo = TryReadScale(toTokens, context, out var to);
            if (!(from.PerAxis || to.PerAxis || TakesUneven(reading, from.Swapped || to.Swapped)))
            {
                return;
            }
            plan.Scale = null;
            plan.ScaleY = null;
            if (from.Rejected || to.Rejected
                || (context != null && (context.HoldsGesture(ArbitraryProperty.Scale)
                    || context.HasImportantInlineOutsideSwap(ArbitraryProperty.Scale)
                    || (!context.TakesFromGesture(ArbitraryProperty.Scale)
                        && context.HoldsRestingVariant(ArbitraryProperty.Scale)))))
            {
                return;
            }
            var target = hasTo ? new Vector2(to.X, to.Y) : Vector2.one;
            Vector2 start;
            if (hasFrom && HoldsExplicitStart(reading, from.Swapped, ArbitraryProperty.Scale))
            {
                start = new Vector2(from.X, from.Y);
            }
            else if (reading != null)
            {
                if (!reading.TryReadScaleAxes(out start))
                {
                    return;
                }
            }
            else
            {
                start = Vector2.one;
            }
            plan.Scale = (start.x, target.x);
            if (start.x != start.y || target.x != target.y)
            {
                plan.ScaleY = (start.y, target.y);
            }
        }

        private static bool TakesUneven(MotionSlotContext? reading, bool swapped)
        {
            if (reading == null || !swapped || !reading.TakesFromGesture(ArbitraryProperty.Scale)) return false;
            return reading.TryReadScaleAxes(out var shown) && shown.x != shown.y;
        }

        #endregion

        #region Which token holds each slot

        // The slots a side's tokens contend for: the five axes, and every drivable property no other drivable
        // property writes a strict part of. A shorthand is spread over the longhand slots it writes, so a
        // shorthand and its own longhand contend slot by slot rather than as two channels driving one slot.
        private static readonly ArbitraryProperty[] s_slots = BuildSlots();

        // The position of each property in s_slots, or -1 for a property that is not a slot.
        private static readonly int[] s_slotIndex = BuildSlotIndex();

        // The claims of the side being scanned, indexed like s_slots. Shared across calls, so Resolve must not run
        // on two threads at once; it scans one side at a time and copies what it needs out before the next scan
        // clears this.
        private static readonly SlotClaim[] s_claims = new SlotClaim[s_slots.Length];

        // MotionSlotCascadeTests pins the ordering between inline, stylesheet and per-axis scale holders.
        private const long InlineRank = 1L << 40;
        private const long ImportantRank = 1L << 45;
        // scale-[…] shares the per-axis band, so it and the axis utilities order by importance and then Tailwind's
        // order, as the resolver's TryDrawnScaleBracket decides which scale is drawn.
        private const long AxisScaleRank = 1L << 50;

        // The token holding one slot on one side: its precedence, and what it reads as when a magnitude can be
        // read from it at all. An unreadable holder still holds the slot, so a token it outranks is not used.
        private struct SlotClaim
        {
            public bool Claimed;
            public long Precedence;
            public bool Readable;
            public bool Swapped;
            public bool Rejected;
            // Held by a -auto length, which has no magnitude but is not a token the cascade cannot read.
            public bool Auto;
            public ArbitraryStyle Value;

            public bool GivesWayTo(long rank) => !Claimed || Precedence < rank;
        }

        private static ArbitraryProperty[] BuildSlots()
        {
            var slots = new List<ArbitraryProperty>
            {
                ArbitraryProperty.Opacity, ArbitraryProperty.TranslateX, ArbitraryProperty.TranslateY,
                ArbitraryProperty.Scale, ArbitraryProperty.Rotate,
            };
            var drivable = new List<ArbitraryProperty>();
            foreach (ArbitraryProperty property in Enum.GetValues(typeof(ArbitraryProperty)))
            {
                if (MotionPropertyClassParser.IsDrivable(property))
                {
                    drivable.Add(property);
                }
            }
            foreach (var property in drivable)
            {
                var written = StyleArbitraryLonghands.Of(property);
                var minimal = true;
                foreach (var other in drivable)
                {
                    var part = StyleArbitraryLonghands.Of(other);
                    // MUTANT_SURVIVES(equivalent, clause removed): removing part != written cannot admit an equal mask;
                    // MotionSlotCascadeTests pins distinct nonempty masks for the drivable properties.
                    if (other != property && part != written && IsSubset(part, written))
                    {
                        minimal = false;
                        break;
                    }
                }
                if (minimal)
                {
                    slots.Add(property);
                }
            }
            return slots.ToArray();
        }

        private static int[] BuildSlotIndex()
        {
            var index = new int[Enum.GetValues(typeof(ArbitraryProperty)).Length];
            Array.Fill(index, -1);
            for (var i = 0; i < s_slots.Length; i++)
            {
                index[(int)s_slots[i]] = i;
            }
            return index;
        }

        private static bool IsSubset(StyleLonghandSet part, StyleLonghandSet whole) => part.Union(whole) == whole;

        private static StyleLonghandSet WrittenBy(List<MotionPoseToken> tokens)
        {
            var written = StyleLonghandSet.Empty;
            foreach (var token in tokens)
            {
                if (TryRank(token.Class, token.Place, out var ranked))
                {
                    written = written.Union(ranked.Written);
                }
            }
            return written;
        }

        private static SideScan Scan(List<MotionPoseToken> tokens, MotionSlotContext? context, StyleLonghandSet written,
            string[]? uncovered = null)
        {
            var claims = s_claims;
            Array.Clear(claims, 0, claims.Length);
            var importantClasses = CollectImportantClasses(tokens, context);
            if (context != null)
            {
                ClaimResting(context, claims, in importantClasses, tokens, uncovered);
            }
            foreach (var token in tokens)
            {
                Claim(token, claims, in importantClasses, swapped: true, context);
            }

            var swappedAxes = 0;
            var swappedProperties = StyleLonghandSet.Empty;
            for (var i = 0; i < claims.Length; i++)
            {
                var longhands = StyleArbitraryLonghands.Of(s_slots[i]);
                if (!longhands.Overlaps(written)) claims[i] = default;
                else if (claims[i].Readable && claims[i].Swapped)
                {
                    if (i < AxisSlotCount) swappedAxes |= 1 << i;
                    else swappedProperties = swappedProperties.Union(longhands);
                }
            }
            Dictionary<ArbitraryProperty, ArbitraryStyle>? properties = null;
            for (var i = AxisSlotCount; i < claims.Length; i++)
            {
                if (claims[i].Readable)
                {
                    (properties ??= new Dictionary<ArbitraryProperty, ArbitraryStyle>())[s_slots[i]] = claims[i].Value;
                }
            }
            var rejectedTranslate = (claims[s_slotIndex[(int)ArbitraryProperty.TranslateX]].Rejected
                || claims[s_slotIndex[(int)ArbitraryProperty.TranslateY]].Rejected);
            var unreadAxes = 0;
            // MUTANT_SURVIVES(equivalent, boundary): <= adds only bit 5, while HeldUnread reads axis bits 0..4.
            // The nonempty drivable map has a minimal property after those axes, so claims[5] exists.
            for (var i = 0; i < AxisSlotCount; i++)
            {
                if (claims[i].Claimed && !claims[i].Readable)
                {
                    unreadAxes |= 1 << i;
                }
            }
            return new SideScan
            {
                Opacity = AxisValue(claims, ArbitraryProperty.Opacity),
                TranslateX = AxisValue(claims, ArbitraryProperty.TranslateX),
                TranslateY = AxisValue(claims, ArbitraryProperty.TranslateY),
                Scale = AxisValue(claims, ArbitraryProperty.Scale),
                Rotate = AxisValue(claims, ArbitraryProperty.Rotate),
                TranslateXUnit = AxisUnit(claims, ArbitraryProperty.TranslateX),
                TranslateYUnit = AxisUnit(claims, ArbitraryProperty.TranslateY),
                Properties = properties,
                UnreadProperties = HeldLonghands(claims, auto: false),
                AutoProperties = HeldLonghands(claims, auto: true),
                SwappedAxes = swappedAxes,
                SwappedProperties = swappedProperties,
                UnreadAxes = unreadAxes,
                RejectedTranslate = rejectedTranslate,
            };
        }

        // MotionSlotContextTests pins resting holders against swapped stylesheet and inline tokens.
        private static void ClaimResting(MotionSlotContext context, SlotClaim[] claims, in StyleLonghandSet importantClasses,
            List<MotionPoseToken> pose, string[]? uncovered)
        {
            var poses = context.PosesOverOwn();
            ClaimRestingClasses(context, claims, in importantClasses, pose, uncovered);
            var left = poses == null ? StyleLonghandSet.Empty
                : FiberNodePatcher.LonghandsOf(Array.ConvertAll(poses, StyleVariantPayload.PayloadOf));
            for (var i = 0; i < claims.Length; i++)
            {
                if (context.HasImportantInlineOutsideSwap(s_slots[i]) || context.HoldsGesture(s_slots[i]))
                {
                    claims[i] = new SlotClaim { Claimed = true, Precedence = long.MaxValue };
                    continue;
                }
                if (!context.Attached)
                {
                    continue;
                }
                var under = poses == null || StyleArbitraryLonghands.Of(s_slots[i]).Overlaps(left) ? 0 : UnderPoses;
                if (claims[i].GivesWayTo(RestingInlineRank + under) // MUTANT_SURVIVES(equivalent, clause removed): the mask contains only stylesheet contributors, whose higher ranks win the final claim. Resting contributors precede this pass; side-array contributors overwrite it before Scan copies the claims.
                    && !IsSubset(StyleArbitraryLonghands.Of(s_slots[i]), importantClasses)
                    && context.HoldsInlineOutsideSwap(s_slots[i]))
                {
                    claims[i] = new SlotClaim { Claimed = true, Precedence = RestingInlineRank + under };
                }
                if (claims[i].GivesWayTo(RestingAxisTranslateRank + under)
                    && !IsSubset(StyleArbitraryLonghands.Of(s_slots[i]), importantClasses)
                    && context.HoldsRestingAxisTranslate(s_slots[i]))
                {
                    claims[i] = new SlotClaim { Claimed = true, Precedence = RestingAxisTranslateRank + under };
                }
                var variantRank = RestingVariantRank(s_slots[i]);
                if (claims[i].GivesWayTo(variantRank + under)
                    && !IsSubset(StyleArbitraryLonghands.Of(s_slots[i]), importantClasses)
                    && context.HoldsRestingVariant(s_slots[i]))
                {
                    claims[i] = new SlotClaim { Claimed = true, Precedence = variantRank + under };
                }
                ClaimRestingRejected(context, claims, i, variantRank, under);
            }
        }

        private static void ClaimRestingClasses(MotionSlotContext context, SlotClaim[] claims,
            in StyleLonghandSet importantClasses, List<MotionPoseToken> pose, string[]? uncovered)
        {
            var resting = new List<MotionPoseToken>();
            var posed = pose.ConvertAll(token => token.Class).ToArray();
            var poses = context.PosesOverOwn();
            var rests = new List<string>(context.PlannedResting());
            if (uncovered != null) rests.AddRange(uncovered);
            var own = rests.ToArray();
            foreach (var cls in StyleSpacingPrecedence.WithoutOverriddenBase(own, posed))
            {
                if (!context.TakesResting && !cls.StartsWith("!", StringComparison.Ordinal)) continue;
                resting.Clear();
                context.AddTokens(cls, 0, 0, resting);
                var under = poses != null && Array.IndexOf(poses, cls) < 0 ? UnderPoses : 0;
                foreach (var token in resting)
                {
                    Claim(token, claims, in importantClasses, context: context, under: under);
                }
            }
        }

        // A resting holder of a value the browser rejects, claimed at the rank the claims above give its kind of holder,
        // so a token of the swap that outranks it still takes the slot.
        private static void ClaimRestingRejected(MotionSlotContext context, SlotClaim[] claims, int i, long variantRank,
            long under)
        {
            var slot = s_slots[i];
            long key;
            long rank;
            if (slot == ArbitraryProperty.TranslateX || slot == ArbitraryProperty.TranslateY)
            {
                if (!context.TryRestingTranslateHolder(slot, out var holder, out key, out var axisLayer) || !holder.Rejected)
                {
                    return;
                }
                rank = axisLayer ? RestingAxisTranslateRank : RestingInlineRank;
            }
            else if (slot == ArbitraryProperty.Scale)
            {
                if (!context.TryRestingRejectedScaleAxis(out key))
                {
                    return;
                }
                rank = RestingInlineRank;
            }
            else
            {
                return;
            }
            rank = (StyleLayerPriority.UnderVariant(key) ? variantRank : rank) + under;
            if (!claims[i].Claimed || claims[i].Precedence <= rank)
            {
                claims[i] = new SlotClaim { Claimed = true, Precedence = rank, Rejected = true };
            }
        }

        // Added to the rank of a resting holder of the element's own beside a pose of its Motion's (MotionPoseRanks): less
        // than every token of a pose has, and in the order the holders have among themselves.
        private const long UnderPoses = -(1L << 55);

        private const long RestingInlineRank = InlineRank - 1;

        // A resting translate-x-* or translate-y-* holds its axis over a both-axis translate the swap writes at the
        // same importance, as the resolver's TryWinningAxis gives the axis a tie; it still yields to an important one.
        private const long RestingAxisTranslateRank = InlineRank + (1L << 30);

        // A resting holder under a variant outranks every plain token of the swap, which sit in the scale band or
        // below the inline band's spacing and place offsets by slot, and yields to an important one.
        private static long RestingVariantRank(ArbitraryProperty slot)
            => (slot == ArbitraryProperty.Scale ? AxisScaleRank : InlineRank) + (1L << 31);

        // The five axes lead s_slots.
        private const int AxisSlotCount = 5;

        private static float? AxisValue(SlotClaim[] claims, ArbitraryProperty axis)
        {
            var claim = claims[s_slotIndex[(int)axis]];
            return claim.Readable ? claim.Value.Value : null;
        }

        // The longhands of the property slots a token holds that no magnitude is read from, the -auto lengths apart.
        private static StyleLonghandSet HeldLonghands(SlotClaim[] claims, bool auto)
        {
            var held = StyleLonghandSet.Empty;
            for (var i = AxisSlotCount; i < claims.Length; i++)
            {
                if (claims[i].Claimed && !claims[i].Readable && claims[i].Auto == auto)
                {
                    held = held.Union(StyleArbitraryLonghands.Of(s_slots[i]));
                }
            }
            return held;
        }

        private static LengthUnit AxisUnit(SlotClaim[] claims, ArbitraryProperty axis)
        {
            var claim = claims[s_slotIndex[(int)axis]];
            return claim.Readable ? claim.Value.Unit : LengthUnit.Pixel;
        }

        private static StyleLonghandSet CollectImportantClasses(List<MotionPoseToken> tokens, MotionSlotContext? context)
        {
            var written = StyleLonghandSet.Empty;
            foreach (var pose in tokens)
            {
                if (!TryRank(pose.Class, pose.Place, out var token) || !token.Important || token.Inline)
                {
                    continue;
                }
                written = written.Union(token.Written);
            }
            if (context != null)
            {
                foreach (var cls in context.PlannedResting())
                {
                    if (TryRank(cls, 0, out var token) && token.Important && !token.Inline)
                    {
                        written = written.Union(token.Written);
                    }
                }
            }
            return written;
        }

        private static void Claim(MotionPoseToken pose, SlotClaim[] claims,
            in StyleLonghandSet importantClasses, bool swapped = false, MotionSlotContext? context = null, long under = 0)
        {
            if (string.IsNullOrEmpty(pose.Class)
                || !TryRank(pose.Class, pose.Place, out var token))
            {
                return;
            }
            if (!token.Important && IsSubset(token.Written, importantClasses))
            {
                return;
            }
            var read = ReadToken(pose.Reads, context);
            for (var i = 0; i < claims.Length; i++)
            {
                var slot = s_slots[i];
                var slotLonghands = StyleArbitraryLonghands.Of(slot);
                var writes = token.TranslateAxis is { } sole ? slot == sole : slotLonghands.Overlaps(token.Written);
                if (!writes || (claims[i].Claimed && claims[i].Precedence > token.Precedence + under))
                {
                    continue;
                }
                claims[i] = new SlotClaim
                {
                    Claimed = true, Precedence = token.Precedence + under, Swapped = swapped, Rejected = token.Rejected,
                    Auto = i >= AxisSlotCount && IsSubset(slotLonghands, read.AutoLonghands),
                };
                // MUTANT_SURVIVES(equivalent, clause removed): deleting the slot comparison changes no admitted write.
                // Axis-readable opacity/scale/rotate tokens write one axis; per-axis translates set TranslateAxis.
                if ((read.HasAxisValue && slot == AxisSlot(read.Axis)) || read.BothTranslateAxes)
                {
                    claims[i].Readable = true;
                    claims[i].Value = read.BothTranslateAxes
                        ? new ArbitraryStyle(slot, slot == ArbitraryProperty.TranslateY ? read.BothY : read.BothX, read.BothUnit)
                        : new ArbitraryStyle(slot, read.AxisValue, read.AxisUnit);
                }
                else if (read.HasProperty && i >= AxisSlotCount
                    && IsSubset(slotLonghands, StyleArbitraryLonghands.Of(read.Property.Property)))
                {
                    claims[i].Readable = true;
                    claims[i].Value = MotionPropertyClassParser.IsColor(slot)
                        ? new ArbitraryStyle(slot, read.Property.Color)
                        : new ArbitraryStyle(slot, read.Property.Value, read.Property.Unit);
                }
            }
        }

        // What a class reads as: an axis value, both translate axes at once, a color or length, or a -auto length.
        private struct TokenReading
        {
            public bool HasAxisValue;
            public SpringAxis Axis;
            public float AxisValue;
            public LengthUnit AxisUnit;
            // TryRank leaves a both-axis translate's TranslateAxis unset, so the token writes exactly the two translate slots.
            public bool BothTranslateAxes;
            public float BothX;
            public float BothY;
            public LengthUnit BothUnit;
            public bool HasProperty;
            public ArbitraryStyle Property;
            public StyleLonghandSet AutoLonghands;
        }

        // Whether a driver moves what className writes, or leaves it as it does a -auto length.
        internal static bool Reads(string className)
        {
            var read = ReadToken(className, null);
            if (read.HasAxisValue || read.BothTranslateAxes || read.HasProperty || !read.AutoLonghands.IsEmpty) return true;
            if (MotionPropertyClassParser.IsThemeColor(className)) return true;
            if (FiberPaintLeases.Named(new[] { className }) != FiberPaintLeases.Layer.None) return true;
            var core = StyleArbitraryValueResolver.StripImportant(className, out _);
            if (!StyleArbitraryValueResolver.TryParse(core, out var style)) return false;
            return style.Property is ArbitraryProperty.Opacity or ArbitraryProperty.Rotate or ArbitraryProperty.Scale
                or ArbitraryProperty.ScaleX or ArbitraryProperty.ScaleY or ArbitraryProperty.Translate
                or ArbitraryProperty.TranslateX or ArbitraryProperty.TranslateY;
        }

        private static TokenReading ReadToken(string className, MotionSlotContext? context)
        {
            var read = new TokenReading();
            read.HasAxisValue = TryParseAxisReading(className, out read.Axis, out read.AxisValue, out read.AxisUnit);
            read.BothTranslateAxes = TryParseBothTranslateAxes(className, out read.BothX, out read.BothUnit);
            read.BothY = read.BothX;
            if (context != null && TryParseMeasuredTranslate(className, out var measured))
            {
                Measure(measured, context, ref read);
            }
            read.HasProperty = !read.HasAxisValue && (MotionPropertyClassParser.TryParse(className, out read.Property)
                || (context != null && MotionPropertyClassParser.TryParseThemeColor(className, context, out read.Property)));
            read.AutoLonghands = read.HasAxisValue || read.HasProperty ? StyleLonghandSet.Empty : AutoLonghands(className);
            return read;
        }

        // A translate measured on the element reads as the pixels it comes to now.
        private static void Measure(in ArbitraryStyle translate, MotionSlotContext context, ref TokenReading read)
        {
            if (translate.Property == ArbitraryProperty.Translate)
            {
                read.BothTranslateAxes =
                    context.TryMeasureTranslate(ArbitraryProperty.TranslateX, translate.Expression!, out read.BothX)
                    && context.TryMeasureTranslate(ArbitraryProperty.TranslateY, translate.Expression!, out read.BothY);
                return;
            }
            read.Axis = translate.Property == ArbitraryProperty.TranslateX ? SpringAxis.TranslateX : SpringAxis.TranslateY;
            read.HasAxisValue = context.TryMeasureTranslate(translate.Property, translate.Expression!, out read.AxisValue);
        }

        // The longhands a -auto length writes, none for any other class.
        private static StyleLonghandSet AutoLonghands(string className)
            => MotionPropertyClassParser.TryParseAuto(className, out var property)
                ? StyleArbitraryLonghands.Of(property)
                : StyleLonghandSet.Empty;

        private readonly struct RankedToken
        {
            public long Precedence { get; init; }
            public StyleLonghandSet Written { get; init; }
            public ArbitraryProperty? TranslateAxis { get; init; }
            public bool Important { get; init; }
            public bool Inline { get; init; }
            public bool Rejected { get; init; }
        }

        // Two inline spacing utilities tie as the resolver orders them, shorthand before longhand, whichever is
        // written last (StyleSpacingPrecedence); a class list holds far fewer tokens than the shift leaves room for.
        private static long SpacingOrder(ArbitraryProperty property)
            => (StyleSpacingPrecedence.RankOf(property) + 1L) << 20;

        private static bool TryRank(string className, int index, out RankedToken token)
        {
            var core = StyleArbitraryValueResolver.StripImportant(className, out var important);
            if (StyleArbitraryValueResolver.IsInlineResolved(core) && StyleArbitraryValueResolver.TryParseLayer(core, out var inline))
            {
                var declaresScale = inline.Property
                    is ArbitraryProperty.Scale or ArbitraryProperty.ScaleBoth or ArbitraryProperty.ScaleX
                        or ArbitraryProperty.ScaleY;
                token = new RankedToken
                {
                    Precedence = (declaresScale ? AxisScaleRank : InlineRank) + (important ? ImportantRank : 0)
                        + SpacingOrder(inline.Property) + index,
                    Written = StyleArbitraryLonghands.Of(inline.Property),
                    TranslateAxis = inline.Property is ArbitraryProperty.TranslateX or ArbitraryProperty.TranslateY
                        ? inline.Property : null,
                    Important = important,
                    Inline = true,
                    Rejected = inline.Rejected,
                };
                return true;
            }
            if (StyleUtilityProperties.TryGet(core, out var rule) && rule.Gate == StyleUtilityGate.None)
            {
                token = new RankedToken
                {
                    Precedence = rule.CascadePosition + (important ? ImportantRank : 0),
                    Written = rule.Properties,
                    Important = important,
                };
                return true;
            }
            token = default;
            return false;
        }

#pragma warning disable CS8524 // no discard arm: a new axis has to name its slot
        private static ArbitraryProperty AxisSlot(SpringAxis axis) => axis switch
        {
            SpringAxis.Opacity => ArbitraryProperty.Opacity,
            SpringAxis.TranslateX => ArbitraryProperty.TranslateX,
            SpringAxis.TranslateY => ArbitraryProperty.TranslateY,
            SpringAxis.Scale => ArbitraryProperty.Scale,
            SpringAxis.Rotate => ArbitraryProperty.Rotate,
        };
#pragma warning restore CS8524

        #endregion
    }
}
