#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// Holds what an exit is going to move at the value it has reached, from the commit that starts the exit until its
    /// swap. What moves an element's values are UI Toolkit's transitions
    /// (<see cref="StyleTransitionInterpolation.Held"/>), the filter tween and the backdrop's.
    /// </summary>
    internal sealed class StyleTransitionHold
    {
        private readonly VisualElement _element;
        private readonly Moved _moved;
        private readonly ReconcilerContext? _context;
        private readonly StyleTransitionInterpolation.Held _transitions;
        private IVisualElementScheduledItem? _tick;
        private bool _seeded;
        private bool _reattached;
        private bool _ended;

        /// <summary>What a swap of classes changes.</summary>
        internal sealed class Moved
        {
            // Of a class no bundled table lists, such as one of an application's stylesheet: what it writes is unknown.
            private bool _anything;
            private bool _paint;
            private StyleLonghandSet _longhands;

            // With the filter family's, which StyleArbitraryLonghands leaves out.
            internal StyleLonghandSet Longhands
                => Filter ? _longhands.Union(StyleLonghandSet.Of(StyleLonghand.Filter)) : _longhands;

            internal bool Filter { get; private set; }

            internal bool Backdrop { get; private set; }

            // One class of a pose, or of the element's own: what it writes, its value, and whether that is the value
            // the element has with no class writing it.
            private readonly struct Token
            {
                public Token(string cls, bool plain)
                {
                    Class = cls;
                    Writes = By(cls);
                    Value = FiberNodePatcher.ValueKey(cls);
                    IsUnset = Moved.IsUnset(cls, plain);
                }

                public readonly string Class;
                public readonly Moved Writes;
                public readonly string Value;
                public readonly bool IsUnset;
            }

            // The values a swap of from for to changes. resting: every class the element rests with.
            internal static Moved Between(VisualElement element, string[] from, string[] to, IEnumerable<string> resting)
            {
                var plain = element.GetType() == typeof(VisualElement) || element is SkewPick.VisualElement;
                var (before, after) = (Read(from, plain), Read(to, plain));
                var under = Read(resting, plain).FindAll(own => !before.Exists(cls => cls.Class == own.Class)
                    && !after.Exists(cls => cls.Class == own.Class));
                // A class whose writes are unknown may change what no other class of the two poses writes.
                var unknown = Differ(before, after, under, static cls => cls._anything);
                bool Changes(System.Func<Moved, bool> writes)
                    => before.Exists(cls => writes(cls.Writes)) || after.Exists(cls => writes(cls.Writes))
                        ? Differ(before, after, under, writes)
                        : unknown;

                var moved = new Moved
                {
                    _paint = Changes(static cls => cls._paint),
                    Filter = Changes(static cls => cls.Filter),
                    Backdrop = Changes(static cls => cls.Backdrop),
                };
                for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                {
                    var longhand = (StyleLonghand)i;
                    if (Changes(cls => cls._longhands.Contains(longhand)))
                    {
                        moved._longhands = moved._longhands.Union(StyleLonghandSet.Of(longhand));
                    }
                }
                return moved;
            }

            // Skips a class under a variant prefix, such as hover:scale-105.
            private static List<Token> Read(IEnumerable<string> classes, bool plain)
            {
                var tokens = new List<Token>();
                foreach (var cls in MotionPresetClasses.Expand(new List<string>(classes).ToArray()))
                {
                    if (cls.Length > 0 && !StyleVariantClass.IsVariant(cls)) tokens.Add(new Token(cls, plain));
                }
                return tokens;
            }

            private static bool Differ(List<Token> before, List<Token> after, List<Token> under,
                System.Func<Moved, bool> writes)
            {
                var (from, to) = (before.FindAll(cls => writes(cls.Writes)), after.FindAll(cls => writes(cls.Writes)));
                if (from.TrueForAll(cls => to.Exists(other => other.Value == cls.Value))
                    && to.TrueForAll(cls => from.Exists(other => other.Value == cls.Value)))
                {
                    return false;
                }
                return !from.TrueForAll(static cls => cls.IsUnset) || !to.TrueForAll(static cls => cls.IsUnset)
                    || under.Exists(cls => writes(cls.Writes) && !cls.IsUnset);
            }

            // plain: a VisualElement and not a control, whose own stylesheet, a Button's or a TextField's, gives it a
            // padding, margin, radius, border or minimum size that a zero stands over.
            private static bool IsUnset(string cls, bool plain)
            {
                var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
                if (StyleBackdropClass.IsBackdropClass(core))
                {
                    return StyleBackdropClass.TryExtract(new[] { core }, out var spec)
                        && System.Array.TrueForAll(spec!.Ops, IsNeutral);
                }
                var parsed = StyleArbitraryValueResolver.TryParse(core, out var style);
                if (!parsed)
                {
                    parsed = MotionPropertyClassParser.TryParse(core, out style);
                }
                if (parsed && style.Expression != null)
                {
                    return false;
                }
                if (MotionSpringClassParser.TryParseAxisValue(core, out var axis, out var value))
                {
                    return value == (axis is SpringAxis.Opacity or SpringAxis.Scale ? 1f : 0f);
                }
                if (!parsed)
                {
                    return false;
                }
                if (plain && style.Value == 0f && !style.Auto && IsZeroWithNoClass(StyleArbitraryLonghands.Of(style.Property)))
                {
                    return true;
                }
                return style.Property == ArbitraryProperty.BackgroundColor ? style.Color.a == 0f
                    : s_unset.TryGetValue(style.Property, out var unset) && style.Value == unset;
            }

            // A minimum size with no class is auto, which holds a plain element to no minimum, as zero does.
            private static readonly StyleLonghandSet s_zero = StyleArbitraryLonghands.Of(ArbitraryProperty.Padding)
                .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.Margin))
                .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.BorderRadius))
                .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.BorderWidth))
                .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.MinWidth))
                .Union(StyleArbitraryLonghands.Of(ArbitraryProperty.MinHeight));

            private static bool IsZeroWithNoClass(StyleLonghandSet longhands)
                => !longhands.IsEmpty && s_zero.Union(longhands) == s_zero;

            private static bool IsNeutral(BackdropOp op)
                => op.Function != BackdropFunction.DropShadow && op.Measured == null
                    && op.Amount == BackdropFilterSteps.Neutral(op.Function).A;

            // Leaves out a property whose value with no class depends on the element, or is not a number.
            private static readonly Dictionary<ArbitraryProperty, float> s_unset = new()
            {
                [ArbitraryProperty.ScaleX] = 1f, [ArbitraryProperty.ScaleY] = 1f,
                [ArbitraryProperty.TranslateX] = 0f, [ArbitraryProperty.TranslateY] = 0f, [ArbitraryProperty.Translate] = 0f,
                [ArbitraryProperty.FilterBrightness] = 1f, [ArbitraryProperty.FilterContrast] = 1f,
                [ArbitraryProperty.FilterSaturate] = 1f, [ArbitraryProperty.FilterBlur] = 0f,
                [ArbitraryProperty.FilterGrayscale] = 0f, [ArbitraryProperty.FilterHueRotate] = 0f,
                [ArbitraryProperty.FilterInvert] = 0f, [ArbitraryProperty.FilterSepia] = 0f,
            };

            private static Moved By(string cls)
            {
                var written = new Moved();
                foreach (var part in MotionPresetClasses.Expand(new[] { cls })) written.Add(part);
                return written;
            }

            internal void Add(Moved other)
            {
                _anything |= other._anything;
                _paint |= other._paint;
                _longhands = _longhands.Union(other._longhands);
                Filter |= other.Filter;
                Backdrop |= other.Backdrop;
            }

            internal Moved Without(StyleLonghandSet longhands)
                => new()
                {
                    _anything = _anything, _paint = _paint, _longhands = Except(_longhands, longhands),
                    Filter = Filter, Backdrop = Backdrop,
                };

            // Every other longhand; not the filter, whose tween a detach leaves running.
            internal Moved Rest() => new() { _longhands = Except(null, _longhands) };

            private static StyleLonghandSet Except(StyleLonghandSet? all, StyleLonghandSet longhands)
            {
                var left = StyleLonghandSet.Empty;
                for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                {
                    var longhand = (StyleLonghand)i;
                    if (all?.Contains(longhand) != false && !longhands.Contains(longhand))
                    {
                        left = left.Union(StyleLonghandSet.Of(longhand));
                    }
                }
                return left;
            }

            internal bool Overlaps(string cls)
            {
                var other = By(cls);
                return other._anything || _longhands.Overlaps(other._longhands) || (_paint && other._paint)
                    || (Filter && other.Filter) || (Backdrop && other.Backdrop);
            }

            private void Add(string cls)
            {
                var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
                var longhands = FiberNodePatcher.LonghandsOf(new[] { cls });
                _longhands = _longhands.Union(longhands);
                if (StyleBackdropClass.IsBackdropClass(core))
                {
                    Backdrop = true;
                }
                else if (longhands.IsEmpty && StyleVariantPayload.IsVariantGateToken(core))
                {
                    _paint = true;
                }
                else if (longhands.IsEmpty && FiberNodePatcher.IsInlineResolved(cls)
                    && StyleArbitraryValueResolver.TryParseComposed(core, out _))
                {
                    // StyleArbitraryLonghands gives the filter family none.
                    Filter = true;
                }
                else if (longhands.IsEmpty)
                {
                    _anything = true;
                }
            }

            internal IEnumerable<StylePropertyName> Properties()
            {
                var names = new List<StylePropertyName>();
                for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                {
                    if (_longhands.Contains((StyleLonghand)i))
                    {
                        names.Add(new StylePropertyName(StyleUtilityProperties.UssName((StyleLonghand)i)));
                    }
                }
                if (Filter) names.Add(new StylePropertyName("filter"));
                return names;
            }
        }

        private StyleTransitionHold(VisualElement element, Moved moved, ReconcilerContext? context)
        {
            _element = element;
            _moved = moved;
            _context = context;
            _transitions = new StyleTransitionInterpolation.Held(element, moved.Properties());
        }

        // element: attached to a panel.
        internal static StyleTransitionHold Begin(VisualElement element, Moved moved, ReconcilerContext? context)
        {
            var hold = new StyleTransitionHold(element, moved, context);
            hold.Hold();
            // The commit can still start one: the reconciler lands the inline values an enter's swap owed once the exit
            // is under way (FiberNodePatcher.LandInlineHold).
            hold.HoldAfterThePass();
            element.RegisterCallback<AttachToPanelEvent>(hold.OnAttached);
            // A style pass starts one too, which UI Toolkit first moves at the animation update after this.
            hold._tick = element.panel.visualTree.schedule.Execute(hold.Hold).Every(0);
            return hold;
        }

        // Takes every transition the element runs, but those of moved, across a detach the commit makes, which ends them:
        // PopLayout moves the exiting element.
        internal static void Carry(VisualElement element, Moved moved, ReconcilerContext? context)
        {
            if (context == null)
            {
                return;
            }
            var carried = new StyleTransitionInterpolation.Held(element, moved.Rest().Properties());
            carried.Hold();
            var reattached = false;
            void OnAttached(AttachToPanelEvent evt) => reattached = true;
            element.RegisterCallback<AttachToPanelEvent>(OnAttached);
            context.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(() =>
            {
                element.UnregisterCallback<AttachToPanelEvent>(OnAttached);
                if (reattached && carried.Restore())
                {
                    StyleAnimationScheduler.MarkStyled(element);
                }
                carried.Resume();
            }, null, null));
        }

        private void Hold()
        {
            if (_ended)
            {
                return;
            }
            if (_reattached)
            {
                _reattached = false;
                if (_transitions.Restore())
                {
                    // The style pass of an element UI Toolkit takes for a new one puts its resting values over them.
                    StyleAnimationScheduler.MarkStyled(_element);
                }
            }
            _transitions.Hold();
            if (_moved.Filter) StyleFilterTransitionDriver.Hold(_element, _seeded);
            if (_moved.Backdrop) Layer?.Hold(_seeded);
            _seeded = true;
        }

        private BackdropFilterLayer? Layer
            => _context?.BackdropBindings.GetValueOrDefault(_element)?.Layer;

        // A keyed reorder takes the element off the panel and puts it back, which ends the transitions it had.
        private void OnAttached(AttachToPanelEvent evt)
        {
            _reattached = true;
            HoldAfterThePass();
        }

        private void HoldAfterThePass()
            => _context?.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(Hold, null, null));

        // The exit's swap has run: what it moves goes on from the value held, and what it left where it was heading runs
        // on to there, once a style pass has told the two apart.
        internal void EndAtSwap(VisualElement host)
        {
            Stop();
            host.schedule.Execute(() => Resume());
        }

        // The exit was cancelled: everything runs on to where it was heading. Returns the milliseconds that takes.
        internal float End()
        {
            Stop();
            return Resume() * 1000f;
        }

        private void Stop()
        {
            _ended = true;
            _tick?.Pause();
            _element.UnregisterCallback<AttachToPanelEvent>(OnAttached);
        }

        private float Resume()
            => System.Math.Max(_transitions.Resume(), System.Math.Max(StyleFilterTransitionDriver.Resume(_element), Layer?.Resume() ?? 0f));
    }
}
