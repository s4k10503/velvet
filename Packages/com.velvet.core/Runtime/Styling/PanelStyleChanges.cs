#nullable enable
using System;
using System.Reflection;
using UnityEngine.UIElements;

namespace Velvet
{
    // Hands StyleTransitionBehavior each change of an element's style on a panel, a style pass's and an inline write's
    // alike, as UI Toolkit records it: once the transitions the change starts have started, and before it paints or sends
    // an event for them. It takes the panel's one receiver of version changes, by its field, since the property's setter
    // logs a warning, and passes each change on to a receiver it found there.
    internal sealed class PanelStyleChanges : IDebugPanelChangeReceiver
    {
        private static readonly FieldInfo? s_receiver = EngineMember.PanelChangeReceiver.ResolveField();

        private readonly IPanel _panel;
        private readonly Func<IDebugPanelChangeReceiver?>? _current;
        private IDebugPanelChangeReceiver? _inner;
        private PanelTicker.Poll? _poll;
        private bool _forwarding;

        internal PanelStyleChanges(IPanel panel)
        {
            _panel = panel;
            _current = EngineMember.PanelChangeReceiverRead.ResolveGetterOn<Func<IDebugPanelChangeReceiver?>>(panel);
        }

        internal void Hear()
        {
            if (s_receiver == null || _current == null)
            {
                return;
            }
            Take();
            _poll ??= PanelTicker.Start(_panel, Keep, everyMs: 0, onChange: false);
        }

        // Whether another receiver, or none, was in the place this one takes.
        private bool Take()
        {
            var current = _current!();
            if (ReferenceEquals(current, this))
            {
                return false;
            }
            _inner = current;
            s_receiver!.SetValue(_panel, this);
            return true;
        }

        // Run by each scheduler tick, for the transitions started while another receiver had the place
        // (Given_AReceiverAnApplicationPutInVelvetsPlace_When_TheSchedulerTicksAfterAnInlineWrite_Then_TheNewValueShows).
        private void Keep()
        {
            if (Take())
            {
                Report(_panel.visualTree);
            }
        }

        private static void Report(VisualElement element)
        {
            if (RunningStyleAnimations.Any(element) == true)
            {
                StyleTransitionBehavior.Missed(element);
            }
            for (var i = 0; i < element.hierarchy.childCount; i++)
            {
                Report(element.hierarchy[i]);
            }
        }

        // A receiver an application has put in this one's place since stays there.
        internal void Release()
        {
            _poll?.Stop();
            _poll = null;
            if (s_receiver != null && ReferenceEquals(_current?.Invoke(), this))
            {
                s_receiver.SetValue(_panel, _inner);
            }
            _inner = null;
        }

        // Not from within the inner receiver's own call: one that forwards to the receiver it replaced calls back here
        // (Given_AReceiverThatForwardsToVelvets_When_VelvetsHasTakenItsPlaceBack_Then_AWriteLandsWithoutRecursing).
        private void Forward(VisualElement element, VersionChangeType changeType)
        {
            if (_inner == null || _forwarding)
            {
                return;
            }
            _forwarding = true;
            try
            {
                _inner.OnVisualElementChange(element, changeType);
            }
            finally
            {
                _forwarding = false;
            }
        }

        // Styles alone: UI Toolkit reports the values an animation update writes without it, and a cancel made while that
        // update walks its running transitions throws in it
        // (Given_TransitionsUnderWayBeforeATreeIsMounted_When_AnUpdateSwitchesThem_Then_NothingThrows).
        void IDebugPanelChangeReceiver.OnVisualElementChange(VisualElement element, VersionChangeType changeType)
        {
            Forward(element, changeType);
            if ((changeType & VersionChangeType.Styles) != 0 && RunningStyleAnimations.Any(element) == true)
            {
                StyleTransitionBehavior.Styled(element);
            }
        }
    }
}
