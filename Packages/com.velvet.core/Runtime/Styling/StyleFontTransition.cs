#nullable enable
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Velvet
{
    // What CSS shows during a transition of the two font longhands, which carry font-family and font-style, both discrete,
    // together with font-weight and font-stretch, both interpolated. The ends are read back as those four facets, and the
    // face of the facets at a progress is the one VelvetFonts resolves them to. A family or style that changes does so at
    // once, or at half under transition-discrete, while a weight or width goes from one end to the other.
    internal static class StyleFontTransition
    {
        private static readonly StylePropertyName s_definition = new("-unity-font-definition");
        private static readonly StylePropertyName s_style = new("-unity-font-style");

        private const float BoldFrom = 600f;
        private const float BoldWeight = 700f;
        private const float NormalWeight = 400f;
        private const float NormalStretch = 100f;

        private readonly struct Request
        {
            public readonly FontAsset? Asset;
            public readonly FontStyle Style;
            public readonly float Weight;
            public readonly float Stretch;

            public Request(FontAsset? asset, FontStyle style, float weight, float stretch)
            {
                Asset = asset;
                Style = style;
                Weight = weight;
                Stretch = stretch;
            }
        }

        private sealed class Requests
        {
            public Request? Current;
            public Request? Previous;
        }

        // A registered family's name, or the font itself where none holds it (null for the default face).
        private struct Facets
        {
            public string? Name;
            public Object? Font;
            public bool Italic;
            public float Weight;
            public float Stretch;

            public readonly bool SameFamily(in Facets other) => Name == other.Name && Font == other.Font;
        }

        private readonly struct Face
        {
            public readonly Object? Font;
            public readonly FontStyle Style;

            public Face(Object? font, FontStyle style)
            {
                Font = font;
                Style = style;
            }
        }

        // What the two longhands run from and to, and when the run that is being planned for starts.
        internal struct Ends
        {
            public double Start;
            public FontDefinition FromDefinition;
            public FontDefinition ToDefinition;
            public int FromStyle;
            public int ToStyle;
        }

        internal sealed class Plan
        {
            private Facets _from;
            private Facets _to;
            private readonly bool _discrete;
            private Face _fromResolved;
            private Face _toResolved;
            // How far the discrete facets' own transition is, which a weight's retarget leaves to run.
            private float _discreteProgress;
            private readonly Slots _slots;
            // The weight and width the run last reached, and UI Toolkit's time for the update it did.
            // Advance alone records them: a curve is also evaluated at points the run is not at (UssEasing.Is).
            private float _weight;
            private float _stretch;
            private double _shownAt = double.NaN;
            public double Start;
            public FontDefinition FromDefinition;
            public readonly FontDefinition ToDefinition;
            public int FromStyle;
            public readonly int ToStyle;

            private readonly VisualElement _element;

            internal Plan(VisualElement element, Slots slots, Plan? interrupted, in Ends ends)
            {
                _element = element;
                _slots = slots;
                var (fromDefinition, toDefinition) = (ends.FromDefinition, ends.ToDefinition);
                var (fromStyle, toStyle) = (ends.FromStyle, ends.ToStyle);
                Start = ends.Start;
                FromDefinition = fromDefinition;
                ToDefinition = toDefinition;
                FromStyle = fromStyle;
                ToStyle = toStyle;
                _discrete = StyleTransitionBehavior.AllowsDiscrete(element);
                _to = Describe(element, toDefinition, (FontStyle)toStyle, preferred: null, from: false, out _);
                _from = Describe(element, fromDefinition, (FontStyle)fromStyle, _to.Name, from: true, out _);
                // The values a run this one interrupts showed carry the weight it had reached, not the one it asked for.
                if (interrupted != null)
                {
                    _from.Weight = interrupted._weight;
                    _from.Stretch = interrupted._stretch;
                }
                _weight = _from.Weight;
                _stretch = _from.Stretch;
                _fromResolved = Resolve(_from);
                _toResolved = Resolve(_to);
                // Ends the registry would not have resolved to, which an author's stylesheet can give one face, say
                // font-style: bold on a regular face whose family has a bold one: the face is then its own family.
                if (fromDefinition == toDefinition
                    && !(Matches(_fromResolved, fromDefinition, fromStyle) && Matches(_toResolved, toDefinition, toStyle)))
                {
                    _from.Name = _to.Name = null;
                    _from.Font = _to.Font = FontOf(toDefinition);
                    _fromResolved = Resolve(_from);
                    _toResolved = Resolve(_to);
                }
            }

            // Whether this run was still under way at since, when UI Toolkit started a run over it.
            internal bool RunningAt(double since) => since < Start || _shownAt >= since - SameUpdate;

            internal double ShownAt => _shownAt;

            // Whether the run goes toward the weight and width of the facets given.
            internal bool Aims(float weight, float stretch) => _to.Weight == weight && _to.Stretch == stretch;

            internal void Advance(float weightProgress, float discreteProgress)
            {
                var clamped = Mathf.Clamp01(weightProgress);
                _discreteProgress = discreteProgress;
                _weight = Mathf.Lerp(_from.Weight, _to.Weight, clamped);
                _stretch = Mathf.Lerp(_from.Stretch, _to.Stretch, clamped);
                _shownAt = StyleTransitionInterpolation.Now(_element);
            }

            // Whether a family or style is still waiting for half of the way.
            internal bool DiscretePending => _discrete && _discreteProgress < 0.5f
                && (!_from.SameFamily(_to) || _from.Italic != _to.Italic);

            // Goes on from what it has reached toward another weight and width, its ends' faces unchanged.
            internal void Retarget(float weight, float stretch)
            {
                var shownDefinition = (FontDefinition)Definition();
                var shownStyle = (int)Style();
                var from = DiscretePending ? _from : _to;
                from.Weight = _weight;
                from.Stretch = _stretch;
                _from = from;
                _to.Weight = weight;
                _to.Stretch = stretch;
                FromDefinition = shownDefinition;
                FromStyle = shownStyle;
                _fromResolved = Resolve(_from);
                _toResolved = Resolve(_to);
            }

            // Whether CSS transitions nothing here: neither a weight nor a width changes, and no discrete facet waits for
            // half of the way.
            internal bool Lands => _from.Weight == _to.Weight && _from.Stretch == _to.Stretch
                && !(_discrete && (!_from.SameFamily(_to) || _from.Italic != _to.Italic));

            internal object Definition()
            {
                var font = Shown().Font;
                if (font == _toResolved.Font)
                {
                    return ToDefinition;
                }
                if (font == _fromResolved.Font)
                {
                    return FromDefinition;
                }
                return font is FontAsset asset ? FontDefinition.FromSDFFont(InLineBox(asset))
                    : font is Font legacy ? FontDefinition.FromFont(legacy) : default(FontDefinition);
            }

            internal object Style()
            {
                var style = Shown().Style;
                if (style == _toResolved.Style)
                {
                    return ToStyle;
                }
                return style == _fromResolved.Style ? FromStyle : (int)style;
            }

            private Face Shown()
            {
                var discrete = _discrete && _discreteProgress < 0.5f ? _from : _to;
                discrete.Weight = _weight;
                discrete.Stretch = _stretch;
                return Resolve(discrete);
            }

            // A face between the two ends, spread to the line height one of them is a LineBoxFont copy at.
            private FontAsset InLineBox(FontAsset face)
            {
                var from = FromDefinition.fontAsset;
                var end = LineBoxFont.SourceOf(from) != null ? from : ToDefinition.fontAsset;
                if (LineBoxFont.SourceOf(end) == null || LineBoxFont.Alike(_slots, end!, face) is not { } copy)
                {
                    return face;
                }
                if (!_slots.Copies.Contains(copy))
                {
                    _slots.Copies.Add(copy);
                }
                return copy;
            }

            private static bool Matches(Face face, FontDefinition definition, int style)
                => face.Font == FontOf(definition) && face.Style == (FontStyle)style;
        }

        // Each longhand's plan of its latest run, one plan where both started with one change, and the line box copies
        // their faces were written in.
        internal sealed class Slots
        {
            public Plan? Definition;
            public Plan? Style;
            public readonly List<FontAsset> Copies = new();
        }

        // Two readings of UI Toolkit's time this close are of one animation update.
        private const double SameUpdate = 1e-4;

        private static readonly ConditionalWeakTable<VisualElement, Requests> s_requests = new();
        private static readonly ConditionalWeakTable<VisualElement, Slots> s_plans = new();

        // A font request that leaves a longhand's end value as it is starts no run in UI Toolkit, so where it asks for
        // another weight or width the run under way is given that end here.
        internal static void Retarget(VisualElement element)
        {
            if (!s_plans.TryGetValue(element, out var slots))
            {
                return;
            }
            var definition = Under(element, slots.Definition, definition: true);
            var style = Under(element, slots.Style, definition: false);
            Retarget(element, definition, definition, style);
            if (style != definition)
            {
                Retarget(element, style, definition, style);
            }
        }

        // The plan the element's running transition of the longhand follows.
        private static Plan? Under(VisualElement element, Plan? plan, bool definition)
            => StyleTransitionInterpolation.Running(element, definition ? s_definition : s_style) is { } running
                && Of(plan, running, definition) ? plan : null;

        private static void Retarget(VisualElement element, Plan? plan, Plan? definition, Plan? style)
        {
            if (plan == null)
            {
                return;
            }
            var to = Describe(element, plan.ToDefinition, (FontStyle)plan.ToStyle, preferred: null, from: false,
                out var asked);
            // An end no request names reads back as a face's registered weight, which is not one anybody asked for.
            if (!asked || plan.Aims(to.Weight, to.Stretch))
            {
                return;
            }
            var (duration, delay, _) = StyleCascade.Transition(element,
                (definition == plan ? s_definition : s_style).ToString(), null);
            var start = StyleTransitionInterpolation.Now(element) + delay;
            var pending = plan.DiscretePending;
            plan.Retarget(to.Weight, to.Stretch);
            if (definition == plan)
            {
                plan.Start = StyleTransitionInterpolation.Restart(element, s_definition, start, duration, pending)
                    ?? plan.Start;
            }
            if (style == plan)
            {
                plan.Start = StyleTransitionInterpolation.Restart(element, s_style, start, duration, pending)
                    ?? plan.Start;
            }
        }

        internal static bool Handles(StylePropertyName property) => property == s_definition || property == s_style;

        internal static bool IsDefinition(StylePropertyName property) => property == s_definition;

        // The weight and width a font class asked for, which the face written for them need not carry: a semibold on a
        // family of one face is that face emboldened. Kept for the two last writes, the ends of a transition between them.
        internal static void Requested(VisualElement element, FontAsset? asset, FontStyle style, float weight,
            float stretch)
        {
            var requests = s_requests.GetValue(element, static _ => new Requests());
            var request = new Request(asset, style, weight, stretch);
            if (requests.Current is { } current && (current.Asset != asset || current.Style != style
                || current.Weight != weight || current.Stretch != stretch))
            {
                requests.Previous = current;
            }
            requests.Current = request;
        }

        // The write of an element's last font class taken off, so that the one it replaced is the start of what follows.
        internal static void Cleared(VisualElement element)
        {
            if (s_requests.TryGetValue(element, out _))
            {
                Requested(element, null, FontStyle.Normal, NormalWeight, NormalStretch);
            }
        }

        internal static void Forget(VisualElement element)
        {
            s_requests.Remove(element);
            if (s_plans.TryGetValue(element, out var slots))
            {
                foreach (var copy in slots.Copies)
                {
                    LineBoxFont.Release(slots, copy);
                }
                s_plans.Remove(element);
            }
        }

        // The plan of the element's running transition of property: the one it has, else the other longhand's where
        // both started with one change, else one made before either start value is rewritten. Null where none runs or
        // it cannot be read.
        internal static Plan? PlanOf(VisualElement element, StylePropertyName property)
        {
            if (StyleTransitionInterpolation.Running(element, property) is not { } running)
            {
                return null;
            }
            var definition = IsDefinition(property);
            var slots = s_plans.GetValue(element, static _ => new Slots());
            var plan = Planned(element, slots, running, definition);
            if (definition)
            {
                slots.Definition = plan;
            }
            else
            {
                slots.Style = plan;
            }
            return plan;
        }

        // Whether the element's running transition of property is one PlanOf's plan lands, recording none.
        internal static bool WouldLand(VisualElement element, StylePropertyName property)
        {
            if (StyleTransitionInterpolation.Running(element, property) is not { } running)
            {
                return false;
            }
            var definition = IsDefinition(property);
            var slots = s_plans.TryGetValue(element, out var kept) ? kept : new Slots();
            return Planned(element, slots, running, definition).Lands;
        }

        private static Plan Planned(VisualElement element, Slots slots,
            (double Start, object? From, object? End, double Since) running, bool definition)
        {
            var own = definition ? slots.Definition : slots.Style;
            var others = definition ? slots.Style : slots.Definition;
            return Of(own, running, definition) ? own!
                : Of(others, running, definition) ? others!
                : Make(element, slots, own, others, running, definition);
        }

        private static bool Of(Plan? plan, (double Start, object? From, object? End, double Since) running,
            bool definition)
            => plan != null && plan.Start == running.Start
                && Equals(running.End, definition ? plan.ToDefinition : (object)plan.ToStyle);

        private static Plan Make(VisualElement element, Slots slots, Plan? own, Plan? others,
            (double Start, object? From, object? End, double Since) running, bool definition)
        {
            var other = StyleTransitionInterpolation.Running(element, definition ? s_style : s_definition);
            var definitions = definition ? running : other;
            var styles = definition ? other : running;
            var shownDefinition = element.resolvedStyle.unityFontDefinition;
            var shownStyle = (int)element.resolvedStyle.unityFontStyleAndWeight;
            var interrupted = own != null && own.RunningAt(running.Since) ? own : null;
            if (others != null && others.RunningAt(running.Since)
                && (interrupted == null || others.ShownAt > interrupted.ShownAt))
            {
                interrupted = others;
            }
            var ends = new Ends
            {
                Start = running.Start,
                FromDefinition = definitions?.From is FontDefinition fromDefinition ? fromDefinition : shownDefinition,
                ToDefinition = definitions?.End is FontDefinition toDefinition ? toDefinition : shownDefinition,
                FromStyle = styles?.From is int fromStyle ? fromStyle : shownStyle,
                ToStyle = styles?.End is int toStyle ? toStyle : shownStyle,
            };
            return new Plan(element, slots, interrupted, ends);
        }

        private static Object? FontOf(FontDefinition definition)
        {
            var asset = definition.fontAsset;
            return asset != null ? LineBoxFont.SourceOf(asset) ?? asset : (Object?)definition.font;
        }

        private static Facets Describe(VisualElement element, FontDefinition definition, FontStyle style,
            string? preferred, bool from, out bool asked)
        {
            asked = false;
            var font = FontOf(definition);
            var bold = style is FontStyle.Bold or FontStyle.BoldAndItalic;
            var facets = new Facets
            {
                Font = font,
                Italic = style is FontStyle.Italic or FontStyle.BoldAndItalic,
                Weight = bold ? BoldWeight : NormalWeight,
                Stretch = NormalStretch,
            };
            if (font is FontAsset asset
                && VelvetFonts.TryDescribe(asset, preferred, out var name, out var weight, out var italic, out var stretch))
            {
                facets.Name = name;
                facets.Font = null;
                facets.Weight = bold && weight < BoldFrom ? BoldWeight : weight;
                facets.Italic |= italic;
                facets.Stretch = stretch;
            }
            // A child inherits what an ancestor's class wrote, so the nearest write of these values says what was asked.
            for (var at = element; at != null; at = at.hierarchy.parent)
            {
                if (!s_requests.TryGetValue(at, out var requests))
                {
                    continue;
                }
                // The end is what was asked last; only a start can be what that replaced.
                if ((Written(requests.Current, facets, font, style)
                    ?? (from ? Written(requests.Previous, facets, font, style) : null)) is { } request)
                {
                    facets.Weight = request.Weight;
                    facets.Stretch = request.Stretch;
                    asked = true;
                    break;
                }
            }
            return facets;
        }

        // A request no face was written for is shown by whatever font the element is given that no family holds.
        private static Request? Written(Request? request, in Facets facets, Object? asset, FontStyle style)
            => request is { } written && written.Style == style
                && (written.Asset == null ? facets.Name == null : written.Asset == asset) ? written : null;

        private static Face Resolve(in Facets facets)
        {
            // Font matching takes whole weights: rounded towards the request's own side of its search order.
            var whole = (VelvetFontWeight)(facets.Weight < NormalWeight
                ? Mathf.FloorToInt(facets.Weight)
                : Mathf.CeilToInt(facets.Weight));
            var bold = facets.Weight >= BoldFrom;
            var italic = facets.Italic;
            Object? font = facets.Font;
            if (facets.Name != null)
            {
                var resolved = VelvetFonts.Resolve(facets.Name, whole, italic, facets.Stretch);
                font = resolved.Asset;
                bold &= resolved.ResidualBold;
                italic = resolved.ResidualItalic;
            }
            return new Face(font, StyleFontResolver.ComputeFontStyle(bold, italic));
        }
    }
}
