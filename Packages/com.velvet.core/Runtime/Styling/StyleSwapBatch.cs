#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// A play's change of classes, taken by the filter tween and the backdrop's transition as one change of value: the
    /// play takes the old pose's classes off before it puts the new pose's on, and a reversal is told by the value the
    /// change ends at. One begun inside another is part of it.
    /// </summary>
    internal readonly ref struct StyleSwapBatch
    {
        private readonly VisualElement _element;
        private readonly BackdropBinding? _backdrop;
        private readonly bool _filters;
        private readonly UnityEngine.Rect? _pin;
        private readonly (WaitingTiming Filter, WaitingTiming Backdrop)? _starts;
        private readonly int _depth;

        // starts: what times a change of either the swap makes, in place of the element's transition lists.
        internal StyleSwapBatch(VisualElement element, ReconcilerContext? context, bool takes = true,
            (WaitingTiming Filter, WaitingTiming Backdrop)? starts = null)
        {
            (_element, _starts) = (element, starts);
            _depth = MotionPoseSheets.BeginBatch();
            var backdrop = takes ? context?.Host.Paint.BackdropBindings.GetValueOrDefault(element) : null;
            _backdrop = backdrop?.Layer.BeginSwap(starts: starts != null) == true ? backdrop : null;
            _pin = PresencePopLayoutPin.Of(ClipPathLayoutBox.Of(element));
            _filters = takes && StyleFilterTransitionDriver.BeginSwap(element, starts: starts != null);
        }

        public void Dispose()
        {
            // A class of the new pose can take an inline value of the pin's off the element.
            if (_pin is { } pinned) PresencePopLayoutPin.Pin(ClipPathLayoutBox.Of(_element), pinned);
            if (_filters) StyleFilterTransitionDriver.EndSwap(_element, _starts?.Filter);
            StyleFilterTransitionDriver.YieldToARule(_element);
            if (_backdrop != null) BackdropFilterLayer.EndSwap(_backdrop, _starts?.Backdrop);
            MotionPoseSheets.EndBatch(_depth);
        }
    }
}
