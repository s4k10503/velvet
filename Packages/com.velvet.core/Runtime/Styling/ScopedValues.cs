#nullable enable
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// The values <see cref="Animator"/> has written inline on an element. The next play of the element's Motion that names
    /// one takes it from there (<see cref="Take"/>), as motion.dev's next animation of a motion value stops the one before.
    /// </summary>
    internal sealed class ScopedValues
    {
        private static readonly ConditionalWeakTable<VisualElement, ScopedValues> s_values = new();

        private readonly Dictionary<AnimateChannel, Entry> _entries = new();
        // How often a play has taken each channel.
        private readonly Dictionary<AnimateChannel, int> _takes = new();

        private sealed class Entry
        {
            public float Value;
            public float Velocity;
            // What the element showed ahead of the first write.
            public float Rest;
            public bool Moving;
        }

        public static ScopedValues Of(VisualElement element) => s_values.GetValue(element, static _ => new ScopedValues());

        public static void Forget(VisualElement element) => s_values.Remove(element);

        public int TakesOf(AnimateChannel channel) => _takes.GetValueOrDefault(channel);

        public float? ValueOf(AnimateChannel channel) => _entries.TryGetValue(channel, out var entry) ? entry.Value : null;

        public void Write(AnimateChannel channel, float value, float velocity, float rest, bool moving)
        {
            if (!_entries.TryGetValue(channel, out var entry)) _entries[channel] = entry = new Entry { Rest = rest };
            (entry.Value, entry.Velocity, entry.Moving) = (value, moving ? velocity : 0f, moving);
        }

        public void Settle(AnimateChannel channel)
        {
            if (_entries.TryGetValue(channel, out var entry)) (entry.Velocity, entry.Moving) = (0f, false);
        }

        // Whether one of longhands moves on element, or was left away from where its classes had it.
        public static bool Away(VisualElement element, StyleLonghandSet longhands)
        {
            if (!s_values.TryGetValue(element, out var values)) return false;
            foreach (var (channel, entry) in values._entries)
            {
                if (longhands.Contains(ScopedTimeline.LonghandOf(channel)) && (entry.Moving || entry.Value != entry.Rest)) return true;
            }
            return false;
        }

        // Ends what moves longhands on element and returns a plan of a second that goes on from each value at its speed, null
        // where none is written.
        public static MotionSpringClassParser.SpringPlan? Take(VisualElement element, StyleLonghandSet longhands)
        {
            if (!s_values.TryGetValue(element, out var values)) return null;
            var plan = new MotionSpringClassParser.SpringPlan
            {
                Opacity = values.Take(AnimateChannel.Opacity, longhands),
                TranslateX = values.Take(AnimateChannel.X, longhands), TranslateXUnit = LengthUnit.Pixel,
                TranslateY = values.Take(AnimateChannel.Y, longhands), TranslateYUnit = LengthUnit.Pixel,
                Scale = values.Take(AnimateChannel.Scale, longhands),
                Rotate = values.Take(AnimateChannel.Rotate, longhands),
            };
            return plan.IsEmpty ? null : plan;
        }

        private (float, float)? Take(AnimateChannel channel, StyleLonghandSet longhands)
        {
            if (!longhands.Contains(ScopedTimeline.LonghandOf(channel))) return null;
            _takes[channel] = TakesOf(channel) + 1;
            return _entries.Remove(channel, out var entry) ? (entry.Value, entry.Value + entry.Velocity) : null;
        }
    }
}
