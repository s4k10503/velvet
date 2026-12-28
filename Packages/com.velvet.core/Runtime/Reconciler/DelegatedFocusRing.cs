#nullable enable
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // A press on an element that delegates focus leaves the focus where it is when that is already inside the
    // element, as on a shadow host with delegatesFocus. Only where DelegatesFocus is declared: a control built
    // delegating keeps the engine's behavior.
    //
    // It stands in front of the panel's own ring because the engine asks the ring once the press's handlers have
    // run, a stopped press included, and a handler can move the focus or take its holder away.
    internal sealed class DelegatedFocusRing : IFocusRing
    {
        private static readonly FieldInfo? s_ring = EngineMember.FocusRing.ResolveField();

        private static readonly FieldInfo? s_pendingCount = EngineMember.PendingFocusCount.ResolveField();

        private static readonly FieldInfo? s_pending = EngineMember.LastPendingFocusedElement.ResolveField();

        private static readonly ConditionalWeakTable<VisualElement, object> s_declared = new();

        private static readonly EventCallback<AttachToPanelEvent> s_onAttached = evt => Install(evt.destinationPanel);

        private readonly FocusController _controller;
        private readonly IFocusRing _inner;

        private DelegatedFocusRing(FocusController controller, IFocusRing inner)
        {
            _controller = controller;
            _inner = inner;
        }

        public static void Declare(VisualElement element, bool delegates)
        {
            if (s_declared.TryGetValue(element, out _) == delegates)
            {
                return;
            }
            if (delegates)
            {
                s_declared.Add(element, s_declared);
                element.RegisterCallback(s_onAttached);
                Install(element.panel);
                return;
            }
            s_declared.Remove(element);
            // MUTANT_SURVIVES(equivalent, line removed): the next attach then installs a ring that finds the element undeclared and asks the engine's.
            element.UnregisterCallback(s_onAttached);
        }

        public FocusChangeDirection GetFocusChangeDirection(Focusable currentFocusable, EventBase e)
            => e is PointerDownEvent && KeepsFocus(e.target as VisualElement, FocusAfterHandlers(currentFocusable))
                ? FocusChangeDirection.none
                : _inner.GetFocusChangeDirection(currentFocusable, e);

        public Focusable GetNextFocusable(Focusable currentFocusable, FocusChangeDirection direction)
            => _inner.GetNextFocusable(currentFocusable, direction);

        private static void Install(IPanel? panel)
        {
            if (panel?.focusController is { } controller
                && s_ring?.GetValue(controller) is IFocusRing ring and not DelegatedFocusRing)
            {
                s_ring.SetValue(controller, new DelegatedFocusRing(controller, ring));
            }
        }

        // A focus change made by a handler of the press is still pending here.
        private VisualElement? FocusAfterHandlers(Focusable? current)
            => (s_pendingCount?.GetValue(_controller) is > 0 ? s_pending?.GetValue(_controller) : current) as VisualElement;

        private static bool KeepsFocus(VisualElement? pressed, VisualElement? focused)
            => focused is { canGrabFocus: true }
               && FocusableAt(pressed) is { } host
               && s_declared.TryGetValue(host, out _)
               && host.Contains(focused);

        private static VisualElement? FocusableAt(VisualElement? pressed)
        {
            for (; pressed != null && !pressed.canGrabFocus; pressed = pressed.hierarchy.parent)
            {
            }
            return pressed;
        }
    }
}
