#nullable enable
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // A press on an element that delegates focus leaves the focus where it is when that is already inside the
    // element, as on a shadow host with delegatesFocus. Only where DelegatesFocus is declared: a control built
    // delegating keeps the engine's behavior.
    internal sealed class DelegatedFocusPress : IInteractionFollower
    {
        private static readonly ConditionalWeakTable<VisualElement, DelegatedFocusPress> s_declared = new();

        private readonly VisualElement _element;

        private DelegatedFocusPress(VisualElement element) => _element = element;

        public bool TakesTap => false;

        public static void Declare(VisualElement element, bool delegates)
        {
            if (s_declared.TryGetValue(element, out var press) == delegates)
            {
                return;
            }
            if (delegates)
            {
                press = new DelegatedFocusPress(element);
                s_declared.Add(element, press);
                ElementInteractions.Follow(element, press);
                return;
            }
            s_declared.Remove(element);
            ElementInteractions.Unfollow(element, press);
        }

        public void OnInteraction(EventBase evt)
        {
            if (evt is not PointerDownEvent)
            {
                return;
            }
            var controller = _element.focusController;
            if (_element.Contains(controller.focusedElement as VisualElement)
                && FocusableAt(evt.target as VisualElement) == _element)
            {
                controller.IgnoreEvent(evt);
            }
        }

        public void OnPress(PressKinds kinds, bool on)
        {
        }

        private static VisualElement? FocusableAt(VisualElement? pressed)
        {
            for (; pressed != null && !pressed.canGrabFocus; pressed = pressed.hierarchy.parent)
            {
            }
            return pressed;
        }
    }
}
