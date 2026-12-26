#nullable enable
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
        private IDebugPanelChangeReceiver? _inner;

        internal PanelStyleChanges(IPanel panel) => _panel = panel;

        private bool Reads => s_receiver != null && s_receiver.DeclaringType!.IsInstanceOfType(_panel);

        internal void Hear()
        {
            if (!Reads || s_receiver!.GetValue(_panel) is var current && ReferenceEquals(current, this))
            {
                return;
            }
            _inner = (IDebugPanelChangeReceiver?)current;
            s_receiver.SetValue(_panel, this);
        }

        // A receiver an application has put in this one's place since stays there.
        internal void Release()
        {
            if (Reads && ReferenceEquals(s_receiver!.GetValue(_panel), this))
            {
                s_receiver.SetValue(_panel, _inner);
            }
            _inner = null;
        }

        // Styles alone: UI Toolkit reports the values an animation update writes without it, and a cancel made while that
        // update walks its running transitions throws in it
        // (Given_TransitionsUnderWayBeforeATreeIsMounted_When_AnUpdateSwitchesThem_Then_NothingThrows).
        void IDebugPanelChangeReceiver.OnVisualElementChange(VisualElement element, VersionChangeType changeType)
        {
            _inner?.OnVisualElementChange(element, changeType);
            if ((changeType & VersionChangeType.Styles) != 0 && RunningStyleAnimations.Any(element) == true)
            {
                StyleTransitionBehavior.Styled(element);
            }
        }
    }
}
