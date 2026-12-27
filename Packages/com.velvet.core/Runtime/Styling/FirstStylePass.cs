#nullable enable
using System;
using UnityEngine.UIElements;

namespace Velvet
{
    // Runs an action inside the style pass that next styles an element: after the element's own style resolves, so its
    // theme can be read, and ahead of its children's and of the frame's paint. The element carries a marker class and
    // its rule (MarkerSheets) until then.
    internal sealed class FirstStylePass
    {
        internal const string MarkerClass = "velvet-first-style-pass";

        private const string MarkerProperty = "--velvet-first-style-pass";

        private static StyleSheet? s_sheet;

        private readonly VisualElement _element;
        private readonly Action _styled;
        private readonly EventCallback<CustomStyleResolvedEvent> _onStyled;
        private IVisualElementScheduledItem? _unstyled;

        private FirstStylePass(VisualElement element, Action styled)
        {
            _element = element;
            _styled = styled;
            _onStyled = OnStyled;
        }

        // Null where the marker's sheet cannot be built, and the action is then never run.
        internal static FirstStylePass? Await(VisualElement element, Action styled)
        {
            if ((s_sheet ??= MarkerSheets.Build(MarkerClass, MarkerProperty)) is not { } sheet)
            {
                return null;
            }
            var pass = new FirstStylePass(element, styled);
            element.RegisterCallback(pass._onStyled);
            element.styleSheets.Add(sheet);
            element.AddToClassList(MarkerClass);
            // An editor panel can update its scheduler without styling, as ScheduleSwapOnceStyled allows for.
            pass._unstyled = element.schedule.Execute(() => FiberLayoutReflow.TryApplyStyles(element.panel));
            pass._unstyled.ExecuteLater(StyleAnimateDriver.TickMs);
            return pass;
        }

        internal void Stop()
        {
            _unstyled?.Pause();
            _element.UnregisterCallback(_onStyled);
            _element.RemoveFromClassList(MarkerClass);
            _element.styleSheets.Remove(s_sheet);
        }

        private void OnStyled(CustomStyleResolvedEvent evt)
        {
            Stop();
            _styled();
        }
    }
}
