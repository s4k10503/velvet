#nullable enable
using System;
using UnityEngine.UIElements;

namespace Velvet
{
    // A poll (PanelTicker) that goes with an element from panel to panel: once started, it runs on the panel the element
    // is on, and on none while the element is on none.
    internal sealed class ElementPoll
    {
        // Weak, since a holder can outlive the element.
        private readonly WeakReference<VisualElement> _element;
        private readonly Action _run;
        private readonly long _everyMs;
        private readonly bool _onChange;
        private readonly EventCallback<AttachToPanelEvent> _onAttached;
        private readonly EventCallback<DetachFromPanelEvent> _onDetached;
        private PanelTicker.Poll? _poll;

        internal bool Started { get; private set; }

        internal ElementPoll(VisualElement element, Action run, long everyMs, bool onChange)
        {
            _element = new WeakReference<VisualElement>(element);
            (_run, _everyMs, _onChange) = (run, everyMs, onChange);
            _onAttached = evt => RunOn(evt.destinationPanel);
            _onDetached = _ => _poll?.Stop();
        }

        internal void Start()
        {
            if (Started)
            {
                return;
            }
            if (!_element.TryGetTarget(out var element))
            {
                return;
            }
            Started = true;
            element.RegisterCallback(_onAttached);
            element.RegisterCallback(_onDetached);
            if (element.panel != null)
            {
                RunOn(element.panel);
            }
        }

        internal void Stop()
        {
            Started = false;
            _poll?.Stop();
            if (_element.TryGetTarget(out var element))
            {
                element.UnregisterCallback(_onAttached);
                element.UnregisterCallback(_onDetached);
            }
        }

        internal void RunAgain() => _poll?.RunAgain();

        // Stops the earlier one first, since an element started while its ancestor is attaching is on the panel already,
        // and is still to be told of it.
        private void RunOn(IPanel panel)
        {
            _poll?.Stop();
            _poll = PanelTicker.Start(panel, _run, _everyMs, _onChange);
        }
    }
}
