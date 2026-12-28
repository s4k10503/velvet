using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // A play's channel a gesture state can hold: it runs on and writes nothing while Masked.
    internal interface IGestureMaskable
    {
        bool Masked { get; set; }
    }

    // A colour or length channel: the property it writes and the channel that drives it.
    internal interface IPropertyChannel
    {
        ArbitraryProperty Property { get; }
        IGestureMaskable Channel { get; }
    }

    // A spring or bezier play's state, as masking its channels for a gesture state reads it.
    internal interface IGestureMaskableState
    {
        // Whether an exit plays it (StyleLayerPriority.Exit).
        bool IsExit { set; }

        // The y factor of a scale with its own, which masks with Scale.
        IGestureMaskable? ScaleY { get; }

        // Whether it has a skew channel, which no gesture state holds.
        bool DrawsSkew { get; }
        FiberSkewApplier? SkewApplier { get; }
        void DropSkew(bool x, bool y);

        (IGestureMaskable? Opacity, IGestureMaskable? TranslateX, IGestureMaskable? TranslateY, IGestureMaskable? Scale,
            IGestureMaskable? Rotate) Scalars { get; }

        // The axis another play draws beside this one (MotionAxisShare), which this one has a channel for and does not
        // write.
        ArbitraryProperty? LeavesTranslate { get; set; }
        ArbitraryProperty? LeavesScale { get; set; }

        // Whether it takes a translate or scale axis, written by it, from one value to another.
        bool MovesAxis(ArbitraryProperty axis);

        // Takes back the axis it leaves, standing at value.
        void HoldAxis(ArbitraryProperty axis, float value, LengthUnit unit);

        IReadOnlyList<IPropertyChannel>? ColorChannels { get; }
        IReadOnlyList<IPropertyChannel>? LengthChannels { get; }
    }

    // What the spring and bezier drivers share of holding a play's channels for a gesture state and handing them back
    // (MotionSpringDriver.ReturnChannels).
    internal static class GestureChannelMask
    {
        // The slots a play writes, leaving out a channel a gesture state holds.
        public static MotionTransitionSlots DrivenSlots(IGestureMaskableState state)
        {
            var (opacity, translateX, translateY, scale, rotate) = state.Scalars;
            var slots = MotionTransitionSlots.None;
            if (Writes(opacity)) slots |= MotionTransitionSlots.Opacity;
            if (Writes(translateX) || (translateX == null && Writes(translateY))) slots |= MotionTransitionSlots.Translate;
            if (Writes(scale)) slots |= MotionTransitionSlots.Scale;
            if (Writes(rotate)) slots |= MotionTransitionSlots.Rotate;
            if (AnyWrites(state.ColorChannels)) slots |= MotionTransitionSlots.Color;
            if (AnyWrites(state.LengthChannels)) slots |= MotionTransitionSlots.Length;
            return slots;
        }

        // DrivenSlots, and those a skew is composed into (AuthoredTransform).
        public static MotionTransitionSlots WrittenSlots(IGestureMaskableState state)
            => state.DrawsSkew ? DrivenSlots(state) | MotionTransitionSlots.Scale | MotionTransitionSlots.Rotate : DrivenSlots(state);

        // Stops driving the skew axes given, which the element then shows as its classes or another play give them.
        public static void ReleaseSkewAxes(VisualElement element, IGestureMaskableState state, bool x, bool y)
        {
            if ((!x && !y) || !state.DrawsSkew)
            {
                return;
            }
            state.DropSkew(x, y);
            if (!state.DrawsSkew) state.SkewApplier?.EndDrive(element, null, null, state);
            ResyncNarrowing(element, state);
        }

        private static bool Writes(IGestureMaskable? channel) => channel is { Masked: false };

        private static bool AnyWrites(IReadOnlyList<IPropertyChannel>? channels)
        {
            if (channels == null)
            {
                return false;
            }
            for (var i = 0; i < channels.Count; i++)
            {
                if (!channels[i].Channel.Masked) return true;
            }
            return false;
        }

        // Marks state, where there is one, as an exit's.
        public static void MarkExit(IGestureMaskableState? state, bool exit)
        {
            if (state != null)
            {
                state.IsExit = exit;
            }
        }

        // Stops writing the channels of state a gesture channel now holds, among named, and hands their properties
        // back to the element's own layers, while they run on: Framer Motion keeps a value a gesture state sets out of
        // the element's animate until the state ends (MotionSpringDriver.ReturnChannels).
        public static void MaskChannels(VisualElement element, IGestureMaskableState state, StyleLonghandSet named)
        {
            MaskScalars(element, named, state.Scalars);
            Mask(state.ScaleY, named, StyleLonghand.Scale);
            MaskProperties(element, state.ColorChannels, named);
            MaskProperties(element, state.LengthChannels, named);
            StyleArbitraryValueResolver.ReapplyLayeredValues(element, named);
            ResyncNarrowing(element, state);
        }

        // Decides again which of the element's own transitions the play's unmasked channels take out, against the
        // element's classes as they are now.
        public static void ResyncNarrowing(VisualElement element, IGestureMaskableState state)
        {
            var lengths = StyleLonghandSet.Empty;
            if (state.LengthChannels is { } channels)
            {
                for (var i = 0; i < channels.Count; i++)
                {
                    if (!channels[i].Channel.Masked) lengths = lengths.Union(StyleArbitraryLonghands.Of(channels[i].Property));
                }
            }
            MotionNativeTransitionGuard.SyncNarrowing(element, state, WrittenSlots(state), lengths);
        }

        private static void MaskProperties(VisualElement element, IReadOnlyList<IPropertyChannel>? channels,
            StyleLonghandSet named)
        {
            if (channels == null)
            {
                return;
            }
            for (var i = 0; i < channels.Count; i++)
            {
                MaskProperty(element, channels[i].Channel, channels[i].Property, named);
            }
        }

        // Masks each scalar channel named covers, nulling the slot it wrote. Translate's two axes go together.
        private static void MaskScalars(VisualElement element, StyleLonghandSet named,
            (IGestureMaskable? Opacity, IGestureMaskable? TranslateX, IGestureMaskable? TranslateY,
                IGestureMaskable? Scale, IGestureMaskable? Rotate) channels)
        {
            if (Mask(channels.Opacity, named, StyleLonghand.Opacity))
            {
                MotionOpacity.Write(element, StyleKeyword.Null);
            }
            if (Mask(channels.TranslateX, named, StyleLonghand.Translate))
            {
                Mask(channels.TranslateY, named, StyleLonghand.Translate);
                element.style.translate = StyleKeyword.Null;
            }
            if (Mask(channels.Scale, named, StyleLonghand.Scale))
            {
                AuthoredTransform.SetScale(element, StyleKeyword.Null);
            }
            if (Mask(channels.Rotate, named, StyleLonghand.Rotate))
            {
                AuthoredTransform.SetRotate(element, StyleKeyword.Null);
            }
        }

        // Masks a colour or length channel writing property where named covers it, ending what it drove there.
        private static void MaskProperty(VisualElement element, IGestureMaskable channel, ArbitraryProperty property,
            StyleLonghandSet named)
        {
            if (!channel.Masked && StyleArbitraryLonghands.Of(property).Overlaps(named))
            {
                channel.Masked = true;
                StyleArbitraryValueResolver.ReleaseDriven(element, property);
            }
        }

        // Unmasks a scalar channel named covers, unless another gesture state still sets its slot; true where it did.
        public static bool Returns<T>(T? channel, StyleLonghandSet named, StyleLonghand longhand, ArbitraryProperty slot,
            MotionSlotContext shown)
            where T : class, IGestureMaskable
        {
            if (channel == null || !channel.Masked || !named.Contains(longhand) || shown.HoldsGesture(slot))
            {
                return false;
            }
            channel.Masked = false;
            return true;
        }

        // As Returns, for a colour or length channel writing property.
        public static bool ReturnsProperty<T>(T channel, ArbitraryProperty property, StyleLonghandSet named,
            MotionSlotContext shown)
            where T : class, IGestureMaskable
        {
            if (!channel.Masked || !StyleArbitraryLonghands.Of(property).Overlaps(named) || shown.HoldsGesture(property))
            {
                return false;
            }
            channel.Masked = false;
            return true;
        }

        private static bool Mask(IGestureMaskable? channel, StyleLonghandSet named, StyleLonghand longhand)
        {
            if (channel == null || channel.Masked || !named.Contains(longhand))
            {
                return false;
            }
            channel.Masked = true;
            return true;
        }
    }
}
