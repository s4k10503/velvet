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
        private readonly BackdropBinding? _backdrop;

        internal StyleSwapBatch(VisualElement element, ReconcilerContext? context)
        {
            _element = element;
            _backdrop = context?.BackdropBindings.GetValueOrDefault(element);
            StyleFilterTransitionDriver.BeginSwap(element);
            _backdrop?.Layer.BeginSwap();
        }

        public void Dispose()
        {
            StyleFilterTransitionDriver.EndSwap(_element);
            if (_backdrop != null) BackdropFilterLayer.EndSwap(_backdrop);
        }
    }
}
