#nullable enable
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// Slider.lowValue / highValue / direction / inverted, and the keyboard step. Record structural equality simplifies DiffProps.
    /// A null <see cref="Direction"/> or <see cref="Inverted"/> is undeclared: one no render has declared is
    /// not written, and one a render declared and a later render dropped is restored to what the slider
    /// carried when a render first declared it. A null bound is written as 0 or 10 whenever either bound's
    /// declaration changes. <see cref="Step"/> is Radix's <c>step</c>, and null is its default of 1.
    /// </summary>
    public sealed record SliderSettings(
        float? LowValue = null,
        float? HighValue = null,
        SliderDirection? Direction = null,
        bool? Inverted = null,
        float? Step = null)
    {
        /// <summary>
        /// Reads the range alone. Kept beside the five-member form the record declares so a two-element
        /// deconstruction or positional pattern written against the record before it carried
        /// <see cref="Direction"/>, <see cref="Inverted"/> and <see cref="Step"/> still compiles.
        /// </summary>
        public void Deconstruct(out float? LowValue, out float? HighValue)
        {
            LowValue = this.LowValue;
            HighValue = this.HighValue;
        }
    }

    /// <summary>
    /// SliderInt.lowValue / highValue / direction / inverted, and the keyboard step: <see cref="SliderSettings"/>
    /// over whole numbers, with the same undeclared and default rules.
    /// </summary>
    public sealed record SliderIntSettings(
        int? LowValue = null,
        int? HighValue = null,
        SliderDirection? Direction = null,
        bool? Inverted = null,
        int? Step = null);

    /// <summary>Controls ScrollView scroller visibility and touch-scroll behavior.</summary>
    public sealed record ScrollViewSettings(
        ScrollerVisibility? VerticalScrollerVisibility = null,
        ScrollerVisibility? HorizontalScrollerVisibility = null,
        ScrollView.TouchScrollBehavior? TouchScrollBehavior = null);
}
