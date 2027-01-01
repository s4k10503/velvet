using System;

namespace Velvet
{
    /// <summary>
    /// Abstract base for event bindings.
    /// Uses an "unbind all → bind all" diff strategy (event count is typically 1-3, so this is lightweight).
    /// </summary>
    public abstract class FiberEventBinding
    {
        public abstract string EventId { get; }
    }

    /// <summary>
    /// Binding for the Button.clicked event.
    /// </summary>
    public sealed class ClickedBinding : FiberEventBinding
    {
        public override string EventId => "clicked";
        public Action? Handler { get; init; }
    }

    /// <summary>
    /// Binding for BaseField&lt;T&gt;.RegisterValueChangedCallback events.
    /// </summary>
    public sealed class ChangeEventBinding<T> : FiberEventBinding
    {
        public override string EventId => $"change:{typeof(T).Name}";
        public Action<T>? Handler { get; init; }
    }

    /// <summary>
    /// Binding for a click on a <c>Button</c> whose handler receives the click, React's <c>onClick</c>
    /// with its event. The bindings of this kind on one button share one <see cref="ClickedEvent"/> per
    /// click and run in the order they were bound, so a handler sees what an earlier one did to it.
    /// </summary>
    public sealed class ClickedEventBinding : FiberEventBinding
    {
        public override string EventId => "clicked";
        public Action<ClickedEvent>? Handler { get; init; }
    }

    /// <summary>
    /// The click a <see cref="ClickedEventBinding"/> handler receives, carrying React's
    /// <c>preventDefault()</c>: <c>V.Link</c> and <c>V.NavLink</c> skip their navigation for a click a
    /// handler bound ahead of it prevented, as React Router's <c>Link</c> does.
    /// </summary>
    public sealed class ClickedEvent
    {
        /// <summary>Whether a handler called <see cref="PreventDefault"/> on this click.</summary>
        public bool DefaultPrevented { get; private set; }

        /// <summary>Cancels the default action this click would take.</summary>
        public void PreventDefault() => DefaultPrevented = true;
    }

    /// <summary>
    /// Base for the bindings that take React's <c>on…Capture</c> form: pointer down, up and move, wheel, key,
    /// focus in and out, focus and blur. The enter and leave bindings derive from
    /// <see cref="FiberEventBinding"/> instead, as React's <c>onPointerEnter</c> and <c>onPointerLeave</c> have
    /// no capture form, and so does the geometry binding, which has no React counterpart at all.
    /// </summary>
    public abstract class FiberDispatchedEventBinding : FiberEventBinding
    {
        /// <summary>
        /// When true the handler runs as the event travels down toward its target rather than as it
        /// travels back up: an ancestor's capture handler runs before a descendant's, and every capture
        /// handler before any bubble handler.
        /// </summary>
        public bool Capture { get; init; }
    }

    // V.TextField's onFocus:/onBlur:/onSubmit:. Each answers for the field as one input rather than for
    // the element it lands on; FiberEventBindingManager.RegisterTextFieldBinding owns what that means for
    // each. Its onKeyDown:/onKeyUp: are KeyDownBinding/KeyUpBinding, which FiberEventBindingManager places
    // on a text input's trickle-down pass.

    internal abstract class TextFieldBinding : FiberEventBinding
    {
        internal abstract Delegate? HandlerDelegate { get; }
    }

    internal sealed class TextFieldSubmitBinding : TextFieldBinding
    {
        public override string EventId => "textfield:submit";
        public Action<string>? Handler { get; init; }
        internal override Delegate? HandlerDelegate => Handler;
    }
}
