using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // The baked shadows one element's last paint drew, held (BoxShadowBaker.Hold) until it paints again, leaves its
    // panel or stops painting shadows: the mesh keeps drawing them through every frame in which nothing repaints it.
    internal sealed class PaintedBakes
    {
        private static readonly ConditionalWeakTable<VisualElement, PaintedBakes> s_byElement = new();

        private static readonly EventCallback<DetachFromPanelEvent> s_onDetach =
            static evt => Forget((VisualElement)evt.currentTarget);

        private List<Texture2D> _shown = new();
        private List<Texture2D> _drawing = new();

        // Holds tex, which the paint of element in progress draws; Settle ends that paint.
        internal static void Draw(VisualElement element, Texture2D tex)
        {
            if (!s_byElement.TryGetValue(element, out var bakes))
            {
                bakes = new PaintedBakes();
                s_byElement.Add(element, bakes);
                element.RegisterCallback(s_onDetach);
            }
            BoxShadowBaker.Hold(tex);
            bakes._drawing.Add(tex);
        }

        // Lets go of what the paint before this one drew. After the draws, so a bake both draw is never let go of between.
        internal static void Settle(VisualElement element)
        {
            if (!s_byElement.TryGetValue(element, out var bakes))
            {
                return;
            }
            (bakes._shown, bakes._drawing) = (bakes._drawing, bakes._shown);
            ReleaseAll(bakes._drawing);
        }

        internal static void Forget(VisualElement element)
        {
            if (!s_byElement.TryGetValue(element, out var bakes))
            {
                return;
            }
            s_byElement.Remove(element);
            element.UnregisterCallback(s_onDetach);
            ReleaseAll(bakes._shown);
            ReleaseAll(bakes._drawing);
        }

        private static void ReleaseAll(List<Texture2D> bakes)
        {
            foreach (var tex in bakes)
            {
                BoxShadowBaker.Release(tex);
            }
            bakes.Clear();
        }
    }
}
