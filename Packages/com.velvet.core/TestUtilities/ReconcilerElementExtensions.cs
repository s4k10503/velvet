#nullable enable
using UnityEngine.UIElements;

namespace Velvet
{
    internal static class ReconcilerElementExtensions
    {
        internal static void Reconcile(this Reconciler reconciler, VisualElement? parent, VNode?[] oldChildren,
            VNode?[] newChildren, double frameBudgetMs = 0, int slotStart = 0, int slotLimit = int.MaxValue)
            => reconciler.Reconcile(parent.AsInstance(), oldChildren, newChildren, frameBudgetMs, slotStart, slotLimit);
    }
}
