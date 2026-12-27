#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// A play's change of classes, taken by the filter tween and the backdrop's transition as one change of value: the
    /// play takes the old pose's classes off before it puts the new pose's on, and a reversal is told by the value the
    /// change ends at.
    /// </summary>
    internal readonly ref struct StyleSwapBatch
    {
        private readonly VisualElement _element;
        private readonly BackdropFilterLayer? _layer;

        internal StyleSwapBatch(VisualElement element, ReconcilerContext? context)
        {
            _element = element;
            _layer = context?.BackdropBindings.GetValueOrDefault(element)?.Layer;
            StyleFilterTransitionDriver.BeginSwap(element);
            _layer?.BeginSwap();
        }

        public void Dispose()
        {
            StyleFilterTransitionDriver.EndSwap(_element);
            _layer?.EndSwap();
        }
    }
}
