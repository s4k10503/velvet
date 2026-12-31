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

        private static readonly EventCallback<AttachToPanelEvent> s_onAttached = evt => Install(evt.destinationPanel.focusController);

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
                Install(element.focusController);
                return;
            }
            s_declared.Remove(element);
            // MUTANT_SURVIVES(equivalent, line removed): the next attach then installs a ring that finds the element undeclared and asks the engine's.
            element.UnregisterCallback(s_onAttached);
        }

        public FocusChangeDirection GetFocusChangeDirection(Focusable currentFocusable, EventBase e)
        {
            if (e is PointerDownEvent && KeepsFocus(e.target as VisualElement, FocusAfterHandlers(currentFocusable)))
            {
                return FocusChangeDirection.none;
            }
            return _inner.GetFocusChangeDirection(currentFocusable, e);
        }

        public Focusable GetNextFocusable(Focusable currentFocusable, FocusChangeDirection direction)
            => _inner.GetNextFocusable(currentFocusable, direction);

        private static void Install(FocusController? controller)
        {
            if (controller == null)
            {
                return;
            }
            var ring = s_ring?.GetValue(controller) as IFocusRing;
            if (ring is null or DelegatedFocusRing)
            {
                return;
            }
            s_ring!.SetValue(controller, new DelegatedFocusRing(controller, ring));
        }

        // A focus change made by a handler of the press is still pending here.
        private VisualElement? FocusAfterHandlers(Focusable? current)
        {
            return HasPendingChange(_controller, out var pending) ? pending : current as VisualElement;
        }

        // A focus change made inside a dispatch waits for the dispatch to end; pending is null for a blur.
        internal static bool HasPendingChange(FocusController? controller, out VisualElement? pending)
        {
            var waits = controller != null && s_pendingCount?.GetValue(controller) is > 0;
            pending = waits ? s_pending?.GetValue(controller) as VisualElement : null;
            return waits;
        }

        private static bool KeepsFocus(VisualElement? pressed, VisualElement? focused)
        {
            if (focused == null || !focused.canGrabFocus || SuspenseHiddenElements.IsAtOrUnderHidden(focused))
            {
                return false;
            }
            var host = FocusableAt(pressed);
            return host != null && s_declared.TryGetValue(host, out _) && host.Contains(focused);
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
