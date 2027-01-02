using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // One class of a pose as a play reads it: the class that ranks it in the cascade, the class its value is read off,
    // which differs where the project declares the variable of a bundled rule again, and its rule place in the pose.
    internal readonly struct MotionPoseToken
    {
        public readonly string Class;
        public readonly string Reads;
        public readonly int Place;

        public MotionPoseToken(string cls, string reads, int place)
        {
            Class = cls;
            Reads = reads;
            Place = place;
        }
    }

    // Resolve before cancellation or class swaps remove starting values and ownership.
    internal sealed class MotionSlotContext
    {
        private readonly VisualElement _element;
        private readonly Func<ArbitraryProperty, bool> _drivenByRunningPlay;
        private Func<ArbitraryProperty, bool> _drivenByLivePlay;
        private readonly HashSet<string> _swapped = new(StringComparer.Ordinal);
        private readonly HashSet<ArbitraryProperty> _inlineBySwap = new();
        private readonly HashSet<ArbitraryProperty> _importantInlineBySwap = new();

        private readonly ReconcilerContext? _context;
        private readonly bool _unstyled;

        private MotionSlotContext(VisualElement element, Func<ArbitraryProperty, bool> drivenByRunningPlay,
            bool attached, ReconcilerContext? context)
        {
            _element = element;
            _context = context;
            _drivenByRunningPlay = drivenByRunningPlay;
            _drivenByLivePlay = drivenByRunningPlay;
            Attached = attached;
            _unstyled = StyleAnimationScheduler.StyleInitialized(element) == false;
        }

        // False for ReadImportant's: a play planned off a panel takes from it only the important declarations of the
        // element's own, and reads no current value and no other resting holder.
        public bool Attached { get; }

        // Whether the element already carries the pose a play heads for, so that what it shows is the target: every
        // class of the pose is on it and none that only the pose it leaves has. A class the element holds as an inline
        // value is on no class list and decides nothing.
        public bool CarriesTarget { get; private init; }

        private static bool CarriesPose(VisualElement element, string[]? pose, string[]? left)
        {
            var present = new HashSet<string>(element.GetClasses(), StringComparer.Ordinal);
            var carried = false;
            foreach (var core in ClassNames(pose))
            {
                if (!present.Contains(core)) return false;
                carried = true;
            }
            var posed = new HashSet<string>(ClassNames(pose), StringComparer.Ordinal);
            foreach (var core in ClassNames(left))
            {
                if (present.Contains(core) && !posed.Contains(core)) return false;
            }
            return carried;
        }

        // The classes the class list carries: StyleThemeClass.OwnsPlainToken names the theme classes it does not.
        private static IEnumerable<string> ClassNames(string[]? classes)
        {
            foreach (var cls in classes ?? Array.Empty<string>())
            {
                var core = StyleArbitraryValueResolver.StripImportant(cls ?? string.Empty, out _);
                if (core.Length > 0 && !StyleArbitraryValueResolver.IsInlineResolved(core)
                    && !StyleThemeClass.OwnsPlainToken(core)) yield return core;
            }
        }

        public static MotionSlotContext? Read(VisualElement element, string[]? fromClasses, string[]? toClasses,
            Func<ArbitraryProperty, bool> drivenByRunningPlay, Func<ArbitraryProperty, bool>? drivenByLivePlay = null,
            ReconcilerContext? theme = null)
        {
            if (element.panel == null)
            {
                return null;
            }
            using var themeScope = StyleThemeTokens.Use(theme, element);
            var context = new MotionSlotContext(element, drivenByRunningPlay, attached: true, theme)
            {
                CarriesTarget = CarriesPose(element, toClasses, fromClasses),
            };
            if (drivenByLivePlay != null) context._drivenByLivePlay = drivenByLivePlay;
            return Swapping(context, fromClasses, toClasses);
        }

        // An important declaration of the element's own holds its slot through a play on a panel or off one, as
        // !important outranks an animation in CSS.
        public static MotionSlotContext ReadImportant(VisualElement element, string[]? fromClasses, string[]? toClasses,
            ReconcilerContext? theme = null)
            => Swapping(new MotionSlotContext(element, static _ => false, attached: false, theme), fromClasses, toClasses);

        // The scope a pose's theme classes are read in (Tokens).
        public StyleThemeTokens.Restore UseTheme() => StyleThemeTokens.Use(_context, _element);

        /// <summary>
        /// What a play that waited for its element's first style pass is planned against in that pass, once its swap has
        /// landed: as ReadImportant, with every class of resting, the element's own (AllResting), to head for. The
        /// values the element resolves are left out, since a length among them is the last layout's.
        /// </summary>
        public static MotionSlotContext ReadLanded(VisualElement element, string[]? fromClasses, string[]? toClasses,
            ReconcilerContext? theme, string[] resting)
            => Swapping(new MotionSlotContext(element, static _ => false, attached: false, theme) { _landedOver = resting },
                fromClasses, toClasses);

        private string[]? _landedOver;

        // Whether the plan takes the slots a pose leaves to the element's own classes from those (ClaimResting).
        public bool TakesResting => Attached || _landedOver != null;

        // Adds what cls, a class of a pose or one resting on the element, stands for on the element's own theme. place is
        // its rule place among the pose's classes and general the one of its second utility (StyleRuleOrder). A class
        // the theme gives no other value is itself, and one it cleared is nothing.
        public void AddTokens(string cls, int place, int general, List<MotionPoseToken> into)
        {
            var core = StyleArbitraryValueResolver.StripImportant(cls, out var important);
            AwaitsStyles |= _unstyled && ReadsTheme(core);
            var replaced = StyleCustomProperties.TryResolveThemeClass(_context, _element, core, out var second, out var first);
            foreach (var payload in second)
            {
                Add(payload, general);
            }
            if (!replaced)
            {
                into.Add(new MotionPoseToken(cls, ReadsAs(cls, core), place));
            }
            foreach (var payload in first)
            {
                Add(payload, place);
            }
            if (!replaced) AddTransform(core, place, into);

            void Add(string payload, int at)
            {
                var token = important ? "!" + payload : payload;
                into.Add(new MotionPoseToken(token, token, at));
            }
        }

        // The scale and the rotation of an application's class, which a skew's driver moves with the angle: ranked as a
        // bundled class of the longhand is, and read as the bracket class that says the same.
        public void AddTransform(string cls, int place, List<MotionPoseToken> into)
        {
            if (!StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls)) return;
            AwaitsStyles |= _unstyled && _context?.StyleAnimationScheduler.Mounts(_element) == true;
            if (StyleSheetClassRules.TransformOf(_element, cls, "scale")?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                is { Length: 1 or 2 or 3 } scale)
            {
                if (scale.Length == 1 || scale[0] == scale[1]) Add("scale-150", "scale-[" + scale[0] + "]");
                else
                {
                    Add("scale-150", "scale-x-[" + scale[0] + "]");
                    Add("scale-150", "scale-y-[" + scale[1] + "]");
                }
            }
            if (StyleSheetClassRules.TransformOf(_element, cls, "rotate") is { } rotate && !rotate.Contains(' '))
            {
                Add("rotate-0", "rotate-[" + rotate + "]");
            }

            void Add(string ranked, string reads) => into.Add(new MotionPoseToken(ranked, reads, place));
        }

        // Whether the plan needs what only the element's next style pass gives, it having had none since it was attached,
        // or none at all: the value of a variable a class reads, or that of a resting class a play off the panel leaves
        // out (RestsOnUnplanned).
        public bool AwaitsStyles { get; private set; }

        // Whether the plan needs the size of an element no layout has given one: for a translate measured on it, or to
        // move between a translate in pixels and one in percent. Known ahead of the plan, and left to the next layout as
        // AwaitsStyles leaves a value to the next style pass.
        public bool AwaitsLayout { get; private set; }

        // What a translate's expression comes to on the element, in pixels; false where it cannot be measured yet.
        public bool TryMeasureTranslate(ArbitraryProperty axis, StyleLengthExpression expression, out float pixels)
        {
            var layout = Owner(axis).layout;
            return StyleRelativeLengths.TryMeasure(_element, expression,
                axis == ArbitraryProperty.TranslateX ? layout.width : layout.height, out pixels);
        }

        private bool ReadsSize(string[]? fromClasses, string[]? toClasses)
        {
            var units = new HashSet<(ArbitraryProperty Slot, LengthUnit Unit)>();
            var tokens = new List<MotionPoseToken>();
            foreach (var classes in new[] { fromClasses, toClasses })
            {
                foreach (var cls in classes ?? Array.Empty<string>())
                {
                    if (!string.IsNullOrEmpty(cls)) AddTokens(cls, 0, 0, tokens);
                }
            }
            foreach (var token in tokens)
            {
                if (MotionSpringClassParser.TryParseMeasuredTranslate(token.Reads, out _)) return true;
                if (StyleArbitraryValueResolver.TryParse(StyleArbitraryValueResolver.StripImportant(token.Reads, out _), out var style)
                    && style.Value != 0f && !MotionPropertyClassParser.IsColor(style.Property))
                {
                    units.Add((style.Property is ArbitraryProperty.TranslateY or ArbitraryProperty.Translate
                        ? ArbitraryProperty.TranslateX : style.Property, style.Unit));
                }
            }
            foreach (var (slot, unit) in units)
            {
                if (unit == LengthUnit.Percent && units.Contains((slot, LengthUnit.Pixel))) return true;
            }
            return false;
        }

        // Whether a class the element rests with shows a value a plan off the panel would miss: a variable's, beside the
        // axis or the edge a pose writes, or one the pose the play leaves covers and the one it heads for does not.
        private bool RestsOnUnplanned(string[]? fromClasses, string[]? toClasses)
        {
            var (from, to) = (Written(fromClasses), Written(toClasses));
            foreach (var cls in AllResting())
            {
                var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
                if (StyleVariantClass.IsVariant(core)) continue;
                var writes = Written(new[] { cls });
                if (writes.Overlaps(from.Union(to)) && ReadsTheme(core)) return true;
                for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                {
                    var longhand = (StyleLonghand)i;
                    if (writes.Contains(longhand) && from.Contains(longhand) && !to.Contains(longhand)) return true;
                }
            }
            return false;
        }

        private static StyleLonghandSet Written(string[]? classes)
            => classes is { Length: > 0 } ? FiberNodePatcher.LonghandsOf(classes) : StyleLonghandSet.Empty;

        private static bool ReadsTheme(string core)
            => ReadsVariable(StyleThemeClass.Normalize(core)) || ReadsVariable(StyleThemeClass.General(core))
                || StyleThemeClass.Redeclared(core) != null;

        private static bool ReadsVariable(string? utility) => utility != null && utility.Contains("var(");

        private string ReadsAs(string cls, string core)
            => StyleThemeClass.Redeclared(core) is { } redeclared
                && StyleCustomProperties.ResolveUtility(_context, _element, redeclared) is { Length: 1 } value
                ? value[0]
                : cls;

        private static MotionSlotContext Swapping(MotionSlotContext context, string[]? fromClasses, string[]? toClasses)
        {
            using var themeScope = context.UseTheme();
            context.NoteSwapped(fromClasses);
            context.NoteSwapped(toClasses);
            context.Uncovered = context._context?.StyleAnimationScheduler.UncoveredBy(context._element, toClasses)
                ?? context.Uncovered;
            context.AwaitsStyles |= context._unstyled && !context.AwaitsStyles
                && context.RestsOnUnplanned(fromClasses, toClasses);
            context.AwaitsLayout = context._landedOver == null && float.IsNaN(context._element.layout.width)
                && context.ReadsSize(fromClasses, toClasses);
            return context;
        }

        private void NoteSwapped(string[]? classes)
        {
            if (classes == null)
            {
                return;
            }
            var tokens = new List<MotionPoseToken>();
            foreach (var cls in classes)
            {
                if (string.IsNullOrEmpty(cls))
                {
                    continue;
                }
                _swapped.Add(StyleArbitraryValueResolver.StripImportant(cls, out var important));
                tokens.Clear();
                AddTokens(cls, 0, 0, tokens);
                foreach (var token in tokens)
                {
                    var core = StyleArbitraryValueResolver.StripImportant(token.Class, out _);
                    if (StyleArbitraryValueResolver.IsInlineResolved(core)
                        && StyleArbitraryValueResolver.TryParse(core, out var style))
                    {
                        _inlineBySwap.Add(style.Property);
                        if (important) _importantInlineBySwap.Add(style.Property);
                    }
                }
            }
        }

        // The classes the element rests on outside the swap: those on its class list, and those its theme writes inline.
        public IEnumerable<string> RestingClasses()
        {
            var resting = new List<string>();
            // While a swap holds the pose it leaves (MotionHeldInline), the list recorded has the base classes that pose
            // overrides left out of it.
            var written = _context != null && _context.MotionHeldInline.TryGetValue(_element, out var hold)
                ? hold.Target : StyleCustomProperties.RecordedClasses(_element);
            foreach (var cls in written)
            {
                var core = StyleArbitraryValueResolver.StripImportant(cls ?? string.Empty, out _);
                if (!_swapped.Contains(core) && StyleThemeClass.OwnsPlainToken(core)) resting.Add(cls!);
            }
            foreach (var cls in _element.GetClasses())
            {
                if (!_swapped.Contains(cls))
                {
                    resting.Add(StyleArbitraryValueResolver.TryGetProjection(_element)?.HasImportantClass(cls) == true
                        ? "!" + cls : cls);
                }
            }
            return resting;
        }

        // The element's own classes that rest on it again once the pose a play leaves is off it.
        public string[] Uncovered { get; private set; } = Array.Empty<string>();

        // The classes of the pose the Motion rests at that the swap leaves in place, null where no pose stands over the
        // element's own classes: on an element of no Motion with variants, as MotionPoseRanks ranks them.
        public string[]? PosesOverOwn()
        {
            if (_context?.MotionNodes.GetValueOrDefault(_element)?.Variants == null) return null;
            return Array.FindAll(_context.MotionAppliedClasses.GetValueOrDefault(_element).VariantClasses ?? Array.Empty<string>(),
                cls => !_swapped.Contains(StyleArbitraryValueResolver.StripImportant(cls, out _)));
        }

        // The resting classes a plan reads, besides what it reads off the element.
        public IEnumerable<string> PlannedResting() => _landedOver ?? RestingClasses();

        // RestingClasses with those the resolver writes inline, which a play on a panel reads off the element instead
        // (HoldsInlineOutsideSwap).
        public string[] AllResting()
        {
            var resting = new List<string>(RestingClasses());
            foreach (var cls in _context?.MotionAppliedClasses.GetValueOrDefault(_element).Merged ?? Array.Empty<string>())
            {
                var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
                if (!_swapped.Contains(core) && StyleArbitraryValueResolver.IsInlineResolved(core) && !resting.Contains(cls))
                {
                    resting.Add(cls);
                }
            }
            return resting.ToArray();
        }

        // Running-play frames are current-value samples instead of resting holders.
        public bool HoldsInlineOutsideSwap(ArbitraryProperty slot)
        {
            if (_drivenByRunningPlay(slot)) return false;
            var longhands = StyleArbitraryLonghands.Of(slot);
            var owner = Owner(slot);
            var style = owner.style;
            // A projected face's hidden slot holds none of the element's own (ProjectedCornerFace.InlineOf).
            var hasInline = slot == ArbitraryProperty.BorderColor
                ? HoldsBorderEdge(owner, DivideEdge.Top, ProjectedCornerFace.InlineOf(owner, 1, style.borderTopColor))
                    || HoldsBorderEdge(owner, DivideEdge.Right, ProjectedCornerFace.InlineOf(owner, 2, style.borderRightColor))
                    || HoldsBorderEdge(owner, DivideEdge.Bottom, ProjectedCornerFace.InlineOf(owner, 3, style.borderBottomColor))
                    || HoldsBorderEdge(owner, DivideEdge.Left, ProjectedCornerFace.InlineOf(owner, 4, style.borderLeftColor))
                : TryReadInline(slot, out _) && !HasRunningNativeTransition(slot) && OwnsInline(owner, longhands);
            if (!hasInline) return false;
            foreach (var property in _inlineBySwap)
            {
                if (StyleArbitraryLonghands.Of(property).Overlaps(longhands))
                {
                    return false;
                }
            }
            return true;
        }

        // A face's sentinel holds the edge only where the face took it from an inline value of the element's own.
        private static bool HoldsBorderEdge(VisualElement owner, DivideEdge edge, StyleColor inline)
        {
            var longhand = StyleLonghandOf(edge);
            return (SilhouetteFaceStash.TryReadFace(owner, edge, out _, out var faceInline)
                    ? faceInline
                    : inline.keyword == StyleKeyword.Undefined)
                && !HasRunningNativeTransition(owner, longhand) && OwnsInline(owner, StyleLonghandSet.Of(longhand));
        }

        // An inline value a container holds for the element (StyleArbitraryValueResolver.HoldsForContainer) is not
        // one of the element's own, so it holds no slot against the element's own classes, which it gives way to;
        // a dash mask over a color of the element's own still stands for that color.
        private static bool OwnsInline(VisualElement owner, StyleLonghandSet longhands)
        {
            foreach (var held in HeldSlotGroups.EverySlot)
            {
                if (longhands.Contains(HeldSlotGroups.LonghandOf(held))
                    && StyleArbitraryValueResolver.HoldsForContainer(owner, held)
                    && !DivideDashPainter.MasksOwnColor(owner, held))
                {
                    return false;
                }
            }
            return true;
        }

        // Read off the layers rather than the inline translate, which an axis utility and a both-axis one write alike.
        public bool HoldsRestingAxisTranslate(ArbitraryProperty slot)
        {
            if (slot != ArbitraryProperty.TranslateX && slot != ArbitraryProperty.TranslateY)
            {
                return false;
            }
            if (_drivenByRunningPlay(slot) || _inlineBySwap.Contains(slot))
            {
                return false;
            }
            return StyleArbitraryValueResolver.HasLayer(Owner(slot), slot);
        }

        public bool HasImportantInlineOutsideSwap(ArbitraryProperty slot)
            => StyleArbitraryValueResolver.HasImportantInlineOutside(_element, slot, _importantInlineBySwap);

        // The resting layer holding a translate axis, as the resolver's TryWinningAxis picks between the axis's own
        // and a both-axis one, the axis taking a tie; false where a running play drives the axis or none rests.
        public bool TryRestingTranslateHolder(ArbitraryProperty slot, out ArbitraryStyle holder, out long key,
            out bool axisLayer)
        {
            holder = default;
            key = 0;
            axisLayer = false;
            if (_drivenByRunningPlay(slot))
            {
                return false;
            }
            var owner = Owner(slot);
            var hasAxis = StyleArbitraryValueResolver.TryRestingLayer(owner, slot, _inlineBySwap, out var axis, out var axisKey);
            var hasBoth = StyleArbitraryValueResolver.TryRestingLayer(owner, ArbitraryProperty.Translate, _inlineBySwap,
                out var both, out var bothKey);
            axisLayer = hasAxis && (!hasBoth || axisKey >= bothKey);
            holder = axisLayer ? axis : both;
            key = axisLayer ? axisKey : bothKey;
            return hasAxis || hasBoth;
        }

        // The key of a resting scale-x-* or scale-y-* holding a value the browser rejects, which leaves the element no
        // scale unless a scale-[…] at or above it is drawn alone.
        public bool TryRestingRejectedScaleAxis(out long key)
        {
            key = 0;
            if (_drivenByRunningPlay(ArbitraryProperty.Scale))
            {
                return false;
            }
            var owner = Owner(ArbitraryProperty.Scale);
            foreach (var axis in s_scaleAxes)
            {
                if (StyleArbitraryValueResolver.TryRestingLayer(owner, axis, _inlineBySwap, out var style, out key)
                    && style.Rejected)
                {
                    return true;
                }
            }
            return false;
        }

        private static readonly ArbitraryProperty[] s_scaleAxes = { ArbitraryProperty.ScaleX, ArbitraryProperty.ScaleY };

        // A swap's tokens carry no variant, so a holder in force under one outranks them: the element draws it
        // whatever the swap writes, as it does a resting hover:scale-x-* that composes the scale.
        public bool HoldsRestingVariant(ArbitraryProperty slot)
        {
            if (_drivenByRunningPlay(slot))
            {
                return false;
            }
            var owner = Owner(slot);
            if (StyleArbitraryValueResolver.HoldsVariantLayer(owner, slot))
            {
                return true;
            }
            var projection = StyleArbitraryValueResolver.TryGetProjection(owner);
            if (projection == null)
            {
                return false;
            }
            var longhands = StyleArbitraryLonghands.Of(slot);
            foreach (var cls in owner.GetClasses())
            {
                if (!_swapped.Contains(cls) && projection.HoldsUnderVariant(cls, longhands))
                {
                    return true;
                }
            }
            return false;
        }

        // Whether the plan read through this is an exit's, which a gesture channel's value does not keep out.
        public bool ForExit { get; set; }

        // Whether the plan starts from the pose the element rests at though a transition still moves it there: an exit in
        // place of an unfinished enter is given what it shows apart from the plan, and returns to the rest if cancelled.
        public bool FromRest { get; set; }

        // The skew angles the element rests at, which a play's skew channels run toward or away from.
        public (float X, float Y) RestingSkew { get; set; }

        // The skew angles the element's own classes give it, which one of a pose gives way to as the pose goes.
        public (float X, float Y) OwnSkew { get; set; }

        // The skew angles the element shows, for a play that goes on from what is shown; null for any other.
        public (float X, float Y)? ShownSkew { get; set; }

        // A gesture channel holds slot: its value is protected from the swap, as Framer Motion keeps a value a gesture
        // state sets out of the element's animate and variants while the state is on.
        public bool HoldsGesture(ArbitraryProperty slot) => !ForExit && ShowsGesture(slot);

        // Whether an exit takes slot over from a gesture channel, whose value is then what it starts from.
        public bool TakesFromGesture(ArbitraryProperty slot) => ForExit && ShowsGesture(slot);

        private bool ShowsGesture(ArbitraryProperty slot)
        {
            var owner = Owner(slot);
            return StyleArbitraryValueResolver.HoldsGestureLayer(owner, slot)
                || StyleArbitraryValueResolver.TryGetProjection(owner)?.HoldsGesture(StyleArbitraryLonghands.Of(slot)) == true;
        }

        // Unlike the running-play predicate, a held play does not count: it rests at its start and the next play
        // takes that from StartFromHeld, in the held play's own unit.
        public bool DrivenByLivePlay(ArbitraryProperty slot) => _drivenByLivePlay(slot);

        public bool NativeTransitionRunning(ArbitraryProperty slot) => HasRunningNativeTransition(slot);

        // The rate per second a running native transition is moving the slot at, in `unit` for a length; null where
        // none is, where the slot is a color (whose magnitude reads as none), or where the engine does not give it up.
        public float? NativeVelocity(ArbitraryProperty slot, LengthUnit unit)
        {
            return TryFindRunningNative(slot, out var longhand)
                ? NativeTransitionVelocity.Of(Owner(slot), s_nativePropertyIds[(int)longhand]!,
                    value => NativeMagnitude(value, slot, unit))
                : null;
        }

        internal static float? NativeMagnitude(object value, ArbitraryProperty slot, LengthUnit unit)
        {
            switch (value)
            {
                case float number:
                    return number;
                case Length length:
                    return length.unit == unit ? length.value : null;
                case Translate translate:
                {
                    var axis = slot == ArbitraryProperty.TranslateX ? translate.x : translate.y;
                    return axis.unit == unit ? axis.value : null;
                }
                case Scale scale:
                    return scale.value.x;
                case Rotate rotate:
                    return rotate.angle.ToDegrees();
                default:
                    return null;
            }
        }

        // The colour custom property variable holds for the element: its own declaration, else the nearest ancestor's,
        // as inheritance settles it. False before the styles resolve.
        public bool TryReadThemeColor(string variable, out Color color)
        {
            var asColor = new CustomStyleProperty<Color>(variable);
            var asText = new CustomStyleProperty<string>(variable);
            color = default;
            var found = false;
            for (var holder = _element; holder != null && !found; holder = holder.hierarchy.parent)
            {
                found = holder.customStyle.TryGetValue(asColor, out color)
                    || (holder.customStyle.TryGetValue(asText, out var text) && TryParseColorText(text, out color));
            }
            return found;
        }

        // The spellings the bundled tokens declare a colour in: rgb(r, g, b), rgba(r, g, b, a) and #hex.
        private static bool TryParseColorText(string text, out Color color)
        {
            color = default;
            text = text.Trim();
            if (text.StartsWith("#", StringComparison.Ordinal))
            {
                return ColorUtility.TryParseHtmlString(text, out color);
            }
            var open = text.IndexOf('(');
            if (open < 0 || !text.EndsWith(")", StringComparison.Ordinal)
                || !(text.StartsWith("rgb", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
            var parts = text.Substring(open + 1, text.Length - open - 2).Split(',');
            if (parts.Length is not (3 or 4))
            {
                return false;
            }
            var channels = new float[4] { 0f, 0f, 0f, 1f };
            for (var i = 0; i < parts.Length; i++)
            {
                if (!float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out channels[i]))
                {
                    return false;
                }
            }
            color = new Color(channels[0] / 255f, channels[1] / 255f, channels[2] / 255f, channels[3]);
            return true;
        }

        /// <summary>
        /// What the element shows on <paramref name="slot"/> now, in <paramref name="unit"/>, for a slot only one side of
        /// a swap names: the value a play heads for when the element already carries the pose it plays into. False
        /// where a play or a native transition is moving the slot, or the value cannot be put in the unit.
        /// </summary>
        public bool TryReadResting(ArbitraryProperty slot, LengthUnit unit, out ArbitraryStyle value)
        {
            value = default;
            return !DrivenByLivePlay(slot) && !NativeTransitionRunning(slot) && TryReadResolved(slot, out value)
                && (MotionPropertyClassParser.IsColor(slot) || value.Unit == unit || TryConvert(slot, ref value, unit));
        }

        // The scale the element draws on each axis: its inline scale where that is set and no native transition is
        // moving it, else the resolved one.
        public bool TryReadScaleAxes(out Vector2 value)
        {
            var owner = Owner(ArbitraryProperty.Scale);
            var inline = AuthoredTransform.Scale(owner);
            if (inline.keyword == StyleKeyword.Undefined && !HasRunningNativeTransition(ArbitraryProperty.Scale))
            {
                value = inline.value.value;
                return true;
            }
            var resolved = AuthoredTransform.ResolvedScale(owner).value;
            value = new Vector2(resolved.x, resolved.y);
            return !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsInfinity(value.x) && !float.IsInfinity(value.y);
        }

        // What slot moves between as it leaves for target from what the element shows, in the unit the play moves it in
        // (MotionSpringClassParser.ShareUnit). shownIn: the unit a native transition of it runs in, whose value reads in
        // pixels.
        public bool TryReadMove(ArbitraryProperty slot, LengthUnit shownIn, ref ArbitraryStyle target, out ArbitraryStyle start)
        {
            if (!TryReadCurrent(slot, null, out start))
            {
                return false;
            }
            if (MotionPropertyClassParser.IsColor(slot))
            {
                return true;
            }
            if (start.Unit != shownIn && HasRunningNativeTransition(slot)) TryConvert(slot, ref start, shownIn);
            return MotionSpringClassParser.ShareUnit(slot, ref start, ref target, this);
        }

        // unit: null for the one the value is read in.
        public bool TryReadCurrent(ArbitraryProperty slot, LengthUnit? unit, out ArbitraryStyle value)
        {
            if (slot == ArbitraryProperty.BorderColor)
            {
                return TryReadBorderColor(out value);
            }
            // A projected face draws the colour its hidden slot does not hold.
            if (FaceSlotOf(slot) is { } faceSlot && ProjectedCornerFace.Drawn(Owner(slot), faceSlot) is { } drawn)
            {
                value = new ArbitraryStyle(slot, drawn);
                return true;
            }
            if (HasRunningNativeTransition(slot))
            {
                return TryReadResolved(slot, out value)
                    && In(ref value);
            }
            if (slot == ArbitraryProperty.Scale && AuthoredTransform.Scale(Owner(slot)).keyword == StyleKeyword.Undefined)
            {
                return TryReadInline(slot, out value);
            }
            if (TryReadInline(slot, out value))
            {
                return In(ref value);
            }
            if (!TryReadResolved(slot, out value))
            {
                return false;
            }
            return In(ref value);

            bool In(ref ArbitraryStyle read)
                => unit is not { } wanted || MotionPropertyClassParser.IsColor(slot) || read.Unit == wanted
                    || TryConvert(slot, ref read, wanted);
        }

        // What the element showed on slot at its last style pass, in unit; false where it cannot be read so.
        public bool TryReadShown(ArbitraryProperty slot, LengthUnit unit, out ArbitraryStyle value)
        {
            if (slot == ArbitraryProperty.TranslateX || slot == ArbitraryProperty.TranslateY)
            {
                var owner = Owner(slot);
                var own = owner.resolvedStyle.translate;
                return Pixels(slot, slot == ArbitraryProperty.TranslateX ? own.x : own.y, out value)
                    && (value.Unit == unit || TryConvert(slot, ref value, unit));
            }
            return TryReadResolved(slot, out value)
                && (MotionPropertyClassParser.IsColor(slot) || value.Unit == unit || TryConvert(slot, ref value, unit));
        }

        private bool HasRunningNativeTransition(ArbitraryProperty slot) => TryFindRunningNative(slot, out _);

        private bool TryFindRunningNative(ArbitraryProperty slot, out StyleLonghand found)
        {
            found = default;
            if (_drivenByRunningPlay(slot)) return false;
            var owner = Owner(slot);
            var longhands = StyleArbitraryLonghands.Of(slot);
            // MUTANT_SURVIVES(equivalent, boundary): with 88 longhands, no mapped set claims the extra index, so the native query is never reached.
            for (var i = 0; i < s_nativePropertyIds.Length; i++)
            {
                var longhand = (StyleLonghand)i;
                if (longhands.Contains(longhand) && HasRunningNativeTransition(owner, longhand))
                {
                    found = longhand;
                    return true;
                }
            }
            return false;
        }

        internal static bool HasRunningNativeTransition(VisualElement owner, StyleLonghand longhand)
            => owner.panel != null && s_nativePropertyIds[(int)longhand] is { } id
                && ReadNativeMemberOrNull(s_hasRunningNative, owner, new[] { id }) is true;

        // Whether CancelNativeTransition can reach the transition of longhand.
        internal static bool CancelsNativeTransition(StyleLonghand longhand)
            => s_cancelNative != null && s_nativePropertyIds[(int)longhand] != null;

        // Cancels owner's native transition of longhand, which lands the longhand on the transition's end.
        internal static void CancelNativeTransition(VisualElement owner, StyleLonghand longhand)
        {
            if (owner.panel != null && s_nativePropertyIds[(int)longhand] is { } id)
            {
                ReadNativeMemberOrNull(s_cancelNative, owner, new[] { id });
                CancelledTransitionEvents.Forget(owner, id);
            }
        }

        private static object? ReadNativeMemberOrNull(MemberInfo? member, object owner, object[]? arguments = null)
        {
            try
            {
                return member switch
                {
                    MethodInfo method => method.Invoke(owner, arguments),
                    PropertyInfo property => property.GetValue(owner),
                    _ => null,
                };
            }
            catch (Exception exception) when (exception is TargetInvocationException or TargetException
                or ArgumentException or MemberAccessException or NotSupportedException)
            {
                return null;
            }
        }

        private static readonly MethodInfo? s_hasRunningNative = EngineMember.HasRunningStyleAnimation.ResolveMethod();
        private static readonly MethodInfo? s_cancelNative = EngineMember.CancelStyleAnimation.ResolveMethod();
        private static readonly PropertyInfo? s_nativePropertyId = EngineMember.StylePropertyNameId.ResolveProperty();
        private static readonly object?[] s_nativePropertyIds = NativePropertyIds();

        private static object?[] NativePropertyIds()
        {
            var ids = new object?[StyleUtilityProperties.LonghandCount];
            for (var i = 0; i < ids.Length; i++)
            {
                ids[i] = ReadNativeMemberOrNull(s_nativePropertyId, new StylePropertyName(StyleUtilityProperties.UssName((StyleLonghand)i)));
            }
            return ids;
        }

        private VisualElement Owner(ArbitraryProperty slot)
            => ReferenceEquals(ClipPathLayoutBox.StyleFor(_element, slot), _element.style)
                ? _element
                : ClipPathLayoutBox.Of(_element);

        private bool TryReadInline(ArbitraryProperty slot, out ArbitraryStyle value)
        {
            var style = Owner(slot).style;
            value = default;
            switch (slot)
            {
                case ArbitraryProperty.Opacity:
                    return Float(slot, style.opacity, out value);
                case ArbitraryProperty.TranslateX:
                case ArbitraryProperty.TranslateY:
                    return Translate(slot, Owner(slot).style.translate, out value);
                case ArbitraryProperty.Scale:
                    return Scale(slot, AuthoredTransform.Scale(Owner(slot)), out value);
                case ArbitraryProperty.Rotate:
                    return Rotate(slot, AuthoredTransform.Rotate(Owner(slot)), out value);
                case ArbitraryProperty.TextColor:
                    return Color(slot, style.color, out value);
                case ArbitraryProperty.BackgroundColor:
                    return FaceColor(slot, null, ProjectedCornerFace.InlineOf(Owner(slot), 0, style.backgroundColor), out value);
                case ArbitraryProperty.BorderTopColor:
                    return EdgeColor(slot, DivideEdge.Top, ProjectedCornerFace.InlineOf(Owner(slot), 1, style.borderTopColor),
                        out value);
                case ArbitraryProperty.BorderRightColor:
                    return EdgeColor(slot, DivideEdge.Right,
                        ProjectedCornerFace.InlineOf(Owner(slot), 2, style.borderRightColor), out value);
                case ArbitraryProperty.BorderBottomColor:
                    return EdgeColor(slot, DivideEdge.Bottom,
                        ProjectedCornerFace.InlineOf(Owner(slot), 3, style.borderBottomColor), out value);
                case ArbitraryProperty.BorderLeftColor:
                    return EdgeColor(slot, DivideEdge.Left, ProjectedCornerFace.InlineOf(Owner(slot), 4, style.borderLeftColor),
                        out value);
                case ArbitraryProperty.BorderTopWidth:
                    return Float(slot, style.borderTopWidth, out value);
                case ArbitraryProperty.BorderRightWidth:
                    return Float(slot, style.borderRightWidth, out value);
                case ArbitraryProperty.BorderBottomWidth:
                    return Float(slot, style.borderBottomWidth, out value);
                case ArbitraryProperty.BorderLeftWidth:
                    return Float(slot, style.borderLeftWidth, out value);
                default:
                    return s_inlineLengths.TryGetValue(slot, out var read) && Length(slot, read(style), out value);
            }
        }

        private bool TryReadResolved(ArbitraryProperty slot, out ArbitraryStyle value)
        {
            var resolved = Owner(slot).resolvedStyle;
            value = default;
            switch (slot)
            {
                case ArbitraryProperty.Opacity:
                    return Pixels(slot, resolved.opacity, out value);
                case ArbitraryProperty.TranslateX:
                    return Pixels(slot, resolved.translate.x, out value);
                case ArbitraryProperty.TranslateY:
                    return Pixels(slot, resolved.translate.y, out value);
                case ArbitraryProperty.Scale:
                {
                    var scale = AuthoredTransform.ResolvedScale(Owner(slot)).value;
                    return scale.x.Equals(scale.y) && Pixels(slot, scale.x, out value);
                }
                case ArbitraryProperty.Rotate:
                    return Pixels(slot, AuthoredTransform.ResolvedRotate(Owner(slot)).angle.ToDegrees(), out value);
                case ArbitraryProperty.TextColor:
                    value = new ArbitraryStyle(slot, resolved.color);
                    return true;
                case ArbitraryProperty.BackgroundColor:
                    value = new ArbitraryStyle(slot, Shown(Owner(slot), null, resolved.backgroundColor));
                    return true;
                case ArbitraryProperty.BorderTopColor:
                    value = new ArbitraryStyle(slot, Shown(Owner(slot), DivideEdge.Top, resolved.borderTopColor));
                    return true;
                case ArbitraryProperty.BorderRightColor:
                    value = new ArbitraryStyle(slot, Shown(Owner(slot), DivideEdge.Right, resolved.borderRightColor));
                    return true;
                case ArbitraryProperty.BorderBottomColor:
                    value = new ArbitraryStyle(slot, Shown(Owner(slot), DivideEdge.Bottom, resolved.borderBottomColor));
                    return true;
                case ArbitraryProperty.BorderLeftColor:
                    value = new ArbitraryStyle(slot, Shown(Owner(slot), DivideEdge.Left, resolved.borderLeftColor));
                    return true;
                default:
                    return s_resolvedLengths.TryGetValue(slot, out var read) && Pixels(slot, read(resolved), out value);
            }
        }

        // The ProjectedCornerFace colour slot (StyleCascade.FaceColor's order) a slot is, or null.
        private static int? FaceSlotOf(ArbitraryProperty slot)
        {
            var index = System.Array.IndexOf(s_faceSlots, slot);
            return index >= 0 ? index : null;
        }

        private static readonly ArbitraryProperty[] s_faceSlots =
        {
            ArbitraryProperty.BackgroundColor, ArbitraryProperty.BorderTopColor, ArbitraryProperty.BorderRightColor,
            ArbitraryProperty.BorderBottomColor, ArbitraryProperty.BorderLeftColor,
        };

        private bool TryReadBorderColor(out ArbitraryStyle value)
        {
            var owner = Owner(ArbitraryProperty.BorderColor);
            var style = owner.style;
            var resolved = owner.resolvedStyle;
            var native = !_drivenByRunningPlay(ArbitraryProperty.BorderColor);
            var top = ProjectedCornerFace.Drawn(owner, 1)
                ?? ReadBorderEdge(owner, native, DivideEdge.Top, style.borderTopColor, resolved.borderTopColor);
            var right = ProjectedCornerFace.Drawn(owner, 2)
                ?? ReadBorderEdge(owner, native, DivideEdge.Right, style.borderRightColor, resolved.borderRightColor);
            var bottom = ProjectedCornerFace.Drawn(owner, 3)
                ?? ReadBorderEdge(owner, native, DivideEdge.Bottom, style.borderBottomColor, resolved.borderBottomColor);
            var left = ProjectedCornerFace.Drawn(owner, 4)
                ?? ReadBorderEdge(owner, native, DivideEdge.Left, style.borderLeftColor, resolved.borderLeftColor);
            value = new ArbitraryStyle(ArbitraryProperty.BorderColor, top);
            return top.Equals(right) && top.Equals(bottom) && top.Equals(left);
        }

        private Color ReadBorderEdge(VisualElement owner, bool native, DivideEdge edge, StyleColor inline, Color resolved)
        {
            var longhand = StyleLonghandOf(edge);
            if (DivideDashPainter.IsMask(inline) && DivideDashPainter.TryReadPainted(_element, longhand, out var painted))
            {
                return painted;
            }
            if (SilhouetteFaceStash.TryReadFace(owner, edge, out var shown, out _))
            {
                return shown;
            }
            return native && HasRunningNativeTransition(owner, longhand) || inline.keyword != StyleKeyword.Undefined
                ? resolved : inline.value;
        }

        // value, a slot's in from, in to.
        public bool TryInUnit(ArbitraryProperty slot, float value, LengthUnit from, LengthUnit to, out float converted)
        {
            var style = new ArbitraryStyle(slot, value, from);
            var read = from == to || TryConvert(slot, ref style, to);
            converted = style.Value;
            return read;
        }

        private bool TryConvert(ArbitraryProperty slot, ref ArbitraryStyle value, LengthUnit unit)
        {
            if (!TryPercentBasis(slot, out var basis))
            {
                return false;
            }
            var pixels = value.Unit == LengthUnit.Percent ? value.Value / 100f * basis : value.Value;
            value = new ArbitraryStyle(slot, unit == LengthUnit.Percent ? pixels / basis * 100f : pixels, unit);
            return true;
        }

        // The pixels a slot's 100% stands for: the element's own box for a translate, else the parent's content box.
        private bool TryPercentBasis(ArbitraryProperty slot, out float basis)
        {
            basis = 0f;
            var owner = Owner(slot);
            if (slot is ArbitraryProperty.TranslateX or ArbitraryProperty.TranslateY)
            {
                basis = slot == ArbitraryProperty.TranslateX ? owner.layout.width : owner.layout.height;
            }
            else if (owner.hierarchy.parent is { } parent)
            {
                basis = IsHorizontalPercent(slot) ? parent.contentRect.width
                    : IsVerticalPercent(slot) ? parent.contentRect.height : 0f;
            }
            return basis > 0f && !float.IsInfinity(basis);
        }

        internal static readonly StyleLonghandSet PercentOfParent = Enum.GetValues(typeof(ArbitraryProperty))
            .Cast<ArbitraryProperty>().Where(static slot => IsHorizontalPercent(slot) || IsVerticalPercent(slot))
            .Aggregate(StyleLonghandSet.Empty, static (all, slot) => all.Union(StyleArbitraryLonghands.Of(slot)));

        // Padding and margin percentages are of the containing block's width on every edge.
        private static bool IsHorizontalPercent(ArbitraryProperty slot)
            => slot is ArbitraryProperty.Width or ArbitraryProperty.MinWidth or ArbitraryProperty.MaxWidth
                or ArbitraryProperty.Left or ArbitraryProperty.Right || IsSpacingEdge(slot);

        private static bool IsVerticalPercent(ArbitraryProperty slot)
            => slot is ArbitraryProperty.Height or ArbitraryProperty.MinHeight or ArbitraryProperty.MaxHeight
                or ArbitraryProperty.Top or ArbitraryProperty.Bottom;

        private static bool IsSpacingEdge(ArbitraryProperty slot)
            => slot is ArbitraryProperty.PaddingTop or ArbitraryProperty.PaddingRight or ArbitraryProperty.PaddingBottom
                or ArbitraryProperty.PaddingLeft or ArbitraryProperty.MarginTop or ArbitraryProperty.MarginRight
                or ArbitraryProperty.MarginBottom or ArbitraryProperty.MarginLeft;

        private static bool Float(ArbitraryProperty slot, StyleFloat style, out ArbitraryStyle value)
        {
            value = new ArbitraryStyle(slot, style.value, LengthUnit.Pixel);
            return style.keyword == StyleKeyword.Undefined;
        }

        private static bool Translate(ArbitraryProperty slot, StyleTranslate style, out ArbitraryStyle value)
        {
            value = default;
            if (style.keyword != StyleKeyword.Undefined)
            {
                return false;
            }
            var axis = slot == ArbitraryProperty.TranslateX ? style.value.x : style.value.y;
            value = new ArbitraryStyle(slot, axis.value, axis.unit);
            return true;
        }

        private static bool Scale(ArbitraryProperty slot, StyleScale style, out ArbitraryStyle value)
        {
            value = default;
            if (style.keyword != StyleKeyword.Undefined || !style.value.value.x.Equals(style.value.value.y))
            {
                return false;
            }
            value = new ArbitraryStyle(slot, style.value.value.x, LengthUnit.Pixel);
            return true;
        }

        private static bool Rotate(ArbitraryProperty slot, StyleRotate style, out ArbitraryStyle value)
        {
            value = default;
            if (style.keyword != StyleKeyword.Undefined)
            {
                return false;
            }
            value = new ArbitraryStyle(slot, style.value.angle.ToDegrees(), LengthUnit.Pixel);
            return true;
        }

        // A masked edge reads as the color its dash takes.
        private bool EdgeColor(ArbitraryProperty slot, DivideEdge edge, StyleColor style, out ArbitraryStyle value)
        {
            if (DivideDashPainter.IsMask(style)
                && DivideDashPainter.TryReadPainted(_element, StyleLonghandOf(edge), out var painted))
            {
                value = new ArbitraryStyle(slot, painted);
                return true;
            }
            return FaceColor(slot, edge, style, out value);
        }

        // A slot a silhouette face suppresses reads as the colour the face shows, which is an inline value of the
        // element's own only where the face took it from one (SilhouetteFaceStash.TryReadFace).
        private bool FaceColor(ArbitraryProperty slot, DivideEdge? side, StyleColor style, out ArbitraryStyle value)
        {
            if (SilhouetteFaceStash.TryReadFace(Owner(slot), side, out var shown, out var inline))
            {
                value = new ArbitraryStyle(slot, shown);
                return inline;
            }
            return Color(slot, style, out value);
        }

        // read, or the colour a silhouette face shows in its place where one suppresses the slot.
        private static Color Shown(VisualElement owner, DivideEdge? side, Color read)
            => SilhouetteFaceStash.TryReadFace(owner, side, out var shown, out _) ? shown : read;

#pragma warning disable CS8524 // no discard arm: a new edge has to name its longhand
        private static StyleLonghand StyleLonghandOf(DivideEdge edge) => edge switch
        {
            DivideEdge.Top => StyleLonghand.BorderTopColor,
            DivideEdge.Right => StyleLonghand.BorderRightColor,
            DivideEdge.Bottom => StyleLonghand.BorderBottomColor,
            DivideEdge.Left => StyleLonghand.BorderLeftColor,
        };
#pragma warning restore CS8524

        private static bool Color(ArbitraryProperty slot, StyleColor style, out ArbitraryStyle value)
        {
            value = new ArbitraryStyle(slot, style.value);
            return style.keyword == StyleKeyword.Undefined;
        }

        private static bool Length(ArbitraryProperty slot, StyleLength style, out ArbitraryStyle value)
        {
            value = new ArbitraryStyle(slot, style.value.value, style.value.unit);
            // MUTANT_SURVIVES(equivalent, clause removed): the Auto/None exclusions are redundant on the current 25 mapped public getter paths;
            // Given_FlaggedLengths_When_ReadInline_Then_TheGettersNormalizeNonNumericKeywords pins the keyword boundary.
            return style.keyword == StyleKeyword.Undefined && !style.value.IsAuto() && !style.value.IsNone();
        }

        private static bool Pixels(ArbitraryProperty slot, float pixels, out ArbitraryStyle value)
        {
            value = new ArbitraryStyle(slot, pixels, LengthUnit.Pixel);
            return !float.IsNaN(pixels) && !float.IsInfinity(pixels);
        }

        private static float Keyworded(StyleFloat value) => value.keyword == StyleKeyword.Undefined ? value.value : float.NaN;

        private static readonly Dictionary<ArbitraryProperty, Func<IStyle, StyleLength>> s_inlineLengths = new()
        {
            [ArbitraryProperty.Width] = s => s.width,
            [ArbitraryProperty.Height] = s => s.height,
            [ArbitraryProperty.MinWidth] = s => s.minWidth,
            [ArbitraryProperty.MinHeight] = s => s.minHeight,
            [ArbitraryProperty.MaxWidth] = s => s.maxWidth,
            [ArbitraryProperty.MaxHeight] = s => s.maxHeight,
            [ArbitraryProperty.FlexBasis] = s => s.flexBasis,
            [ArbitraryProperty.Top] = s => s.top,
            [ArbitraryProperty.Right] = s => s.right,
            [ArbitraryProperty.Bottom] = s => s.bottom,
            [ArbitraryProperty.Left] = s => s.left,
            [ArbitraryProperty.PaddingTop] = s => s.paddingTop,
            [ArbitraryProperty.PaddingRight] = s => s.paddingRight,
            [ArbitraryProperty.PaddingBottom] = s => s.paddingBottom,
            [ArbitraryProperty.PaddingLeft] = s => s.paddingLeft,
            [ArbitraryProperty.MarginTop] = s => s.marginTop,
            [ArbitraryProperty.MarginRight] = s => s.marginRight,
            [ArbitraryProperty.MarginBottom] = s => s.marginBottom,
            [ArbitraryProperty.MarginLeft] = s => s.marginLeft,
            [ArbitraryProperty.BorderTopLeftRadius] = s => s.borderTopLeftRadius,
            [ArbitraryProperty.BorderTopRightRadius] = s => s.borderTopRightRadius,
            [ArbitraryProperty.BorderBottomLeftRadius] = s => s.borderBottomLeftRadius,
            [ArbitraryProperty.BorderBottomRightRadius] = s => s.borderBottomRightRadius,
            [ArbitraryProperty.FontSize] = s => s.fontSize,
            [ArbitraryProperty.LetterSpacing] = s => s.letterSpacing,
        };

        private static readonly Dictionary<ArbitraryProperty, Func<IResolvedStyle, float>> s_resolvedLengths = new()
        {
            [ArbitraryProperty.Width] = s => s.width,
            [ArbitraryProperty.Height] = s => s.height,
            [ArbitraryProperty.MinWidth] = s => Keyworded(s.minWidth),
            [ArbitraryProperty.MinHeight] = s => Keyworded(s.minHeight),
            [ArbitraryProperty.MaxWidth] = s => Keyworded(s.maxWidth),
            [ArbitraryProperty.MaxHeight] = s => Keyworded(s.maxHeight),
            [ArbitraryProperty.FlexBasis] = s => Keyworded(s.flexBasis),
            [ArbitraryProperty.Top] = s => s.top,
            [ArbitraryProperty.Right] = s => s.right,
            [ArbitraryProperty.Bottom] = s => s.bottom,
            [ArbitraryProperty.Left] = s => s.left,
            [ArbitraryProperty.PaddingTop] = s => s.paddingTop,
            [ArbitraryProperty.PaddingRight] = s => s.paddingRight,
            [ArbitraryProperty.PaddingBottom] = s => s.paddingBottom,
            [ArbitraryProperty.PaddingLeft] = s => s.paddingLeft,
            [ArbitraryProperty.MarginTop] = s => s.marginTop,
            [ArbitraryProperty.MarginRight] = s => s.marginRight,
            [ArbitraryProperty.MarginBottom] = s => s.marginBottom,
            [ArbitraryProperty.MarginLeft] = s => s.marginLeft,
            [ArbitraryProperty.BorderTopLeftRadius] = s => s.borderTopLeftRadius,
            [ArbitraryProperty.BorderTopRightRadius] = s => s.borderTopRightRadius,
            [ArbitraryProperty.BorderBottomLeftRadius] = s => s.borderBottomLeftRadius,
            [ArbitraryProperty.BorderBottomRightRadius] = s => s.borderBottomRightRadius,
            [ArbitraryProperty.BorderTopWidth] = s => s.borderTopWidth,
            [ArbitraryProperty.BorderRightWidth] = s => s.borderRightWidth,
            [ArbitraryProperty.BorderBottomWidth] = s => s.borderBottomWidth,
            [ArbitraryProperty.BorderLeftWidth] = s => s.borderLeftWidth,
            [ArbitraryProperty.FontSize] = s => s.fontSize,
            [ArbitraryProperty.LetterSpacing] = s => Keyworded(s.letterSpacing),
        };
    }
}
