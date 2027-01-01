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

        internal StyleSwapBatch(VisualElement element, ReconcilerContext? context, bool takes = true)
        {
            _element = element;
            var backdrop = takes ? context?.Host.Paint.BackdropBindings.GetValueOrDefault(element) : null;
            _backdrop = backdrop?.Layer.BeginSwap() == true ? backdrop : null;
            _filters = takes && StyleFilterTransitionDriver.BeginSwap(element);
        }

        public void Dispose()
        {
            if (_filters) StyleFilterTransitionDriver.EndSwap(_element);
            if (_backdrop != null) BackdropFilterLayer.EndSwap(_backdrop);
        }
    }
}
