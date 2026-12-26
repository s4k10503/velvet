#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// Holds what an exit is going to move at the value it has reached, from the commit that starts the exit until its
    /// swap. What moves an element's values are UI Toolkit's transitions
    /// (<see cref="StyleTransitionInterpolation.Held"/>), the filter tween and the backdrop's.
    /// </summary>
    internal sealed class StyleTransitionHold
    {
        private readonly VisualElement _element;
        private readonly Moved _moved;
        private readonly ReconcilerContext? _context;
        private readonly StyleTransitionInterpolation.Held _transitions;
        private IVisualElementScheduledItem? _tick;
        private bool _seeded;
        private bool _reattached;
        private bool _ended;

        /// <summary>What a swap of classes changes.</summary>
        internal sealed class Moved
        {
            // A class of an application's stylesheet writes longhands nothing here can tell.
            private bool _anything;
            private bool _paint;
            private StyleLonghandSet _longhands;

            internal bool Filter { get; private set; }

            internal bool Backdrop { get; private set; }

            internal static Moved By(params string[][] classes)
            {
                var moved = new Moved();
                foreach (var set in classes)
                {
                    foreach (var cls in MotionPresetClasses.Expand(set)) moved.Add(cls);
                }
                return moved;
            }

            internal bool Overlaps(string cls)
            {
                var other = By(new[] { cls });
                return _anything || other._anything || _longhands.Overlaps(other._longhands) || (_paint && other._paint)
                    || (Filter && other.Filter) || (Backdrop && other.Backdrop);
            }

            private void Add(string cls)
            {
                var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
                var longhands = FiberNodePatcher.LonghandsOf(new[] { cls });
                _longhands = _longhands.Union(longhands);
                if (StyleBackdropClass.IsBackdropClass(core))
                {
                    Backdrop = true;
                }
                else if (longhands.IsEmpty && StyleVariantPayload.IsVariantGateToken(core))
                {
                    _paint = true;
                }
                else if (longhands.IsEmpty && FiberNodePatcher.IsInlineResolved(cls)
                    && StyleArbitraryValueResolver.TryParseComposed(core, out _))
                {
                    // StyleArbitraryLonghands gives the filter family none.
                    Filter = true;
                }
                else if (longhands.IsEmpty)
                {
                    _anything = Filter = Backdrop = true;
                }
            }

            // Null for every property.
            internal IEnumerable<StylePropertyName>? Properties()
            {
                if (_anything)
                {
                    return null;
                }
                var names = new List<StylePropertyName>();
                for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
                {
                    if (_longhands.Contains((StyleLonghand)i))
                    {
                        names.Add(new StylePropertyName(StyleUtilityProperties.UssName((StyleLonghand)i)));
                    }
                }
                if (Filter) names.Add(new StylePropertyName("filter"));
                return names;
            }
        }

        private StyleTransitionHold(VisualElement element, Moved moved, ReconcilerContext? context)
        {
            _element = element;
            _moved = moved;
            _context = context;
            _transitions = new StyleTransitionInterpolation.Held(element, moved.Properties());
        }

        // element: attached to a panel.
        internal static StyleTransitionHold Begin(VisualElement element, Moved moved, ReconcilerContext? context)
        {
            var hold = new StyleTransitionHold(element, moved, context);
            hold.Hold();
            // The commit can still start one: the reconciler lands the inline values an enter's swap owed once the exit
            // is under way (FiberNodePatcher.LandInlineHold).
            hold.HoldAfterThePass();
            element.RegisterCallback<AttachToPanelEvent>(hold.OnAttached);
            // A style pass starts one too, which UI Toolkit first moves at the animation update after this.
            hold._tick = element.panel.visualTree.schedule.Execute(hold.Hold).Every(0);
            return hold;
        }

        private void Hold()
        {
            if (_ended)
            {
                return;
            }
            if (_reattached)
            {
                _reattached = false;
                if (_transitions.Restore())
                {
                    // The style pass of an element UI Toolkit takes for a new one puts its resting values over them.
                    StyleAnimationScheduler.MarkStyled(_element);
                }
            }
            _transitions.Hold();
            if (_moved.Filter) StyleFilterTransitionDriver.Hold(_element, _seeded);
            if (_moved.Backdrop) Layer?.Hold(_seeded);
            _seeded = true;
        }

        private BackdropFilterLayer? Layer
            => _context != null && _context.BackdropBindings.TryGetValue(_element, out var binding) ? binding.Layer : null;

        // A keyed reorder takes the element off the panel and puts it back, which ends the transitions it had.
        private void OnAttached(AttachToPanelEvent evt)
        {
            _reattached = true;
            HoldAfterThePass();
        }

        private void HoldAfterThePass()
            => _context?.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(Hold, null, null));

        // The exit's swap has run: what it moves goes on from the value held, and what it left where it was heading runs
        // on to there, once a style pass has told the two apart.
        internal void EndAtSwap(VisualElement host)
        {
            Stop();
            host.schedule.Execute(() => Resume());
        }

        // The exit was cancelled: everything runs on to where it was heading. Returns the milliseconds that takes.
        internal float End()
        {
            Stop();
            return Resume() * 1000f;
        }

        private void Stop()
        {
            _ended = true;
            _tick?.Pause();
            _element.UnregisterCallback<AttachToPanelEvent>(OnAttached);
        }

        private float Resume()
            => System.Math.Max(_transitions.Resume(), System.Math.Max(StyleFilterTransitionDriver.Resume(_element), Layer?.Resume() ?? 0f));
    }
}
