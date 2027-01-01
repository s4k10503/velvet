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
        // How often a play, or an Animator's call, has taken each channel.
        private readonly Dictionary<AnimateChannel, int> _takes = new();
        // The channels of a call that has not ended.
        private readonly HashSet<AnimateChannel> _claimed = new();
        // What each translate axis is written through beside a play of the other.
        private readonly Dictionary<AnimateChannel, BezierTweenState> _fed = new();

        private sealed class Entry
        {
            public float Value;
            public float Velocity;
            // What the element showed ahead of the first write.
            public float Rest;
            public bool Moving;

            public bool IsAway => Moving || Value != Rest;
        }

        public static ScopedValues Of(VisualElement element) => s_values.GetValue(element, static _ => new ScopedValues());

        public static void Forget(VisualElement element) => s_values.Remove(element);

        // Takes channel for a call, from the one that moved it, and returns what TakesOf gives until the next takes it. motion.dev
        // starts one animation a value for a call, or for a whole sequence, and delays within it.
        public int Claim(AnimateChannel channel)
        {
            if (HasLost(channel)) _fed.Remove(channel);
            Settle(channel);
            _claimed.Add(channel);
            return _takes[channel] = TakesOf(channel) + 1;
        }

        // Whether a play of the other axis, which left this one where it was, has since taken it or ended it.
        public bool HasLost(AnimateChannel channel) => _fed.TryGetValue(channel, out var fed) && !fed.IsFed(AxisOf(channel));

        // Writes channel through the play beside it, and says whether there is one.
        public bool Feed(VisualElement element, AnimateChannel channel, float value, float velocity)
        {
            if (!_fed.TryGetValue(channel, out var fed)) return false;
            fed.Feed(AxisOf(channel), value, velocity);
            MotionAxisShare.WriteTranslate(element, AxisOf(channel), value);
            return true;
        }

        private static ArbitraryProperty AxisOf(AnimateChannel channel)
            => channel == AnimateChannel.X ? ArbitraryProperty.TranslateX : ArbitraryProperty.TranslateY;

        public int TakesOf(AnimateChannel channel) => _takes.GetValueOrDefault(channel);

        public float? ValueOf(AnimateChannel channel) => _entries.TryGetValue(channel, out var entry) ? entry.Value : null;

        public void Write(AnimateChannel channel, float value, float velocity, float rest, bool moving)
        {
            if (!_entries.TryGetValue(channel, out var entry)) _entries[channel] = entry = new Entry { Rest = rest };
            (entry.Value, entry.Velocity, entry.Moving) = (value, moving ? velocity : 0f, moving);
        }

        // Has channel stand where it was last written.
        public void Settle(AnimateChannel channel)
        {
            _claimed.Remove(channel);
            if (_entries.TryGetValue(channel, out var entry)) (entry.Velocity, entry.Moving) = (0f, false);
            if (_fed.TryGetValue(channel, out var fed)) fed.Halt(AxisOf(channel));
        }

        // Whether one of longhands moves on element, or was left away from where its classes had it.
        public static bool Away(VisualElement element, StyleLonghandSet longhands)
        {
            if (!s_values.TryGetValue(element, out var values)) return false;
            foreach (var (channel, entry) in values._entries)
            {
                if (longhands.Contains(ScopedTimeline.LonghandOf(channel)) && entry.IsAway) return true;
            }
            return false;
        }

        // Ends what moves longhands on element and returns a play of a second that goes on from each value at its speed, null
        // where none is written. translate: the one axis named of a translate, beside which the other goes on, written
        // through that play.
        public static BezierTweenState? Take(VisualElement element, StyleLonghandSet longhands, ArbitraryProperty? translate)
        {
            if (!s_values.TryGetValue(element, out var values)) return null;
            var left = longhands.Contains(StyleLonghand.Translate) ? values.Beside(translate) : null;
            var plan = new MotionSpringClassParser.SpringPlan
            {
                Opacity = values.Take(AnimateChannel.Opacity, longhands),
                Scale = values.Take(AnimateChannel.Scale, longhands),
                Rotate = values.Take(AnimateChannel.Rotate, longhands),
                TranslateXUnit = LengthUnit.Pixel, TranslateYUnit = LengthUnit.Pixel,
            };
            var x = left == AnimateChannel.X ? values.Ahead(AnimateChannel.X) : values.Take(AnimateChannel.X, longhands);
            var y = left == AnimateChannel.Y ? values.Ahead(AnimateChannel.Y) : values.Take(AnimateChannel.Y, longhands);
            var feeds = left != null && !values._fed.ContainsKey(left.Value);
            if (feeds)
            {
                var shown = element.resolvedStyle.translate;
                (x, y) = (x ?? (shown.x, shown.x), y ?? (shown.y, shown.y));
            }
            // A play beside it writes the axis left already.
            if (feeds || left == null) (plan.TranslateX, plan.TranslateY) = (x, y);
            if (plan.IsEmpty) return null;
            var state = BezierTweenDriver.CreateTween(plan, new DrivenTweenTiming(0f, 1f, EasingMode.Linear, null));
            state.LeavesTransitions = true;
            if (feeds)
            {
                state.Fed = AxisOf(left!.Value);
                values._fed[left.Value] = state;
            }
            return state;
        }

        // The other axis than the one given, where a call still moves it or has left it away from where the classes had it.
        private AnimateChannel? Beside(ArbitraryProperty? axis)
        {
            if (axis == null) return null;
            var channel = axis == ArbitraryProperty.TranslateX ? AnimateChannel.Y : AnimateChannel.X;
            if (HasLost(channel)) return null;
            return _claimed.Contains(channel) || _entries.GetValueOrDefault(channel)?.IsAway == true ? channel : null;
        }

        private (float, float)? Ahead(AnimateChannel channel)
            => _entries.TryGetValue(channel, out var entry) ? (entry.Value, entry.Value + entry.Velocity) : null;

        private (float, float)? Take(AnimateChannel channel, StyleLonghandSet longhands)
        {
            if (!longhands.Contains(ScopedTimeline.LonghandOf(channel))) return null;
            _takes[channel] = TakesOf(channel) + 1;
            _claimed.Remove(channel);
            var (ahead, fed) = (Ahead(channel), _fed.Remove(channel));
            _entries.Remove(channel);
            // A play writes it already where it was fed.
            return fed ? null : ahead;
        }
    }
}
