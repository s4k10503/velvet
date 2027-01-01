using System;
using UnityEngine.UIElements;

namespace Velvet
{
    public sealed class PointerDownBinding : FiberDispatchedEventBinding
    {
        public override string EventId => "pointerdown";
        public EventCallback<PointerDownEvent>? Handler { get; init; }
    }

    public sealed class PointerUpBinding : FiberDispatchedEventBinding
    {
        public override string EventId => "pointerup";
        public EventCallback<PointerUpEvent>? Handler { get; init; }
    }

    public sealed class PointerMoveBinding : FiberDispatchedEventBinding
    {
        public override string EventId => "pointermove";
        public EventCallback<PointerMoveEvent>? Handler { get; init; }
    }

    public sealed class PointerEnterBinding : FiberEventBinding
    {
        public override string EventId => "pointerenter";
        public EventCallback<PointerEnterEvent>? Handler { get; init; }
    }

    public sealed class PointerLeaveBinding : FiberEventBinding
    {
        public override string EventId => "pointerleave";
        public EventCallback<PointerLeaveEvent>? Handler { get; init; }
    }

    public sealed class WheelBinding : FiberDispatchedEventBinding
    {
        public override string EventId => "wheel";
        public EventCallback<WheelEvent>? Handler { get; init; }
    }

    public sealed class KeyDownBinding : FiberDispatchedEventBinding
    {
        public override string EventId => "keydown";
        public EventCallback<KeyDownEvent>? Handler { get; init; }
    }

    public sealed class KeyUpBinding : FiberDispatchedEventBinding
    {
        public override string EventId => "keyup";
        public EventCallback<KeyUpEvent>? Handler { get; init; }
    }

    public sealed class FocusInBinding : FiberDispatchedEventBinding
    {
        public override string EventId => "focusin";
        public EventCallback<FocusInEvent>? Handler { get; init; }
    }

    public sealed class FocusOutBinding : FiberDispatchedEventBinding
    {
        public override string EventId => "focusout";
        public EventCallback<FocusOutEvent>? Handler { get; init; }
    }

    public sealed class FocusBinding : FiberDispatchedEventBinding
    {
        public override string EventId => "focus";
        public EventCallback<FocusEvent>? Handler { get; init; }
    }

    public sealed class BlurBinding : FiberDispatchedEventBinding
    {
        public override string EventId => "blur";
        public EventCallback<BlurEvent>? Handler { get; init; }
    }

    public sealed class GeometryChangedBinding : FiberEventBinding
    {
        public override string EventId => "geometrychanged";
        public EventCallback<GeometryChangedEvent>? Handler { get; init; }
    }

    internal sealed class TextFieldFocusBinding : TextFieldBinding
    {
        public override string EventId => "textfield:focus";
        public EventCallback<FocusInEvent>? Handler { get; init; }
        internal override Delegate? HandlerDelegate => Handler;
    }

    internal sealed class TextFieldBlurBinding : TextFieldBinding
    {
        public override string EventId => "textfield:blur";
        public EventCallback<FocusOutEvent>? Handler { get; init; }
        internal override Delegate? HandlerDelegate => Handler;
    }
}
