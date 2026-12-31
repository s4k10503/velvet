using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // Re-writes an element's colours read off a live source (ArbitraryStyle.Reference) once a colour they read has
    // changed. The colours are the element's own text colour, which currentcolor reads and which it inherits from its
    // own parent, and the text, background and four border colours of the element it is laid out in, which inherit
    // reads. Each watch compares those seven colours while its panel changes (Differs) and re-reads when one has moved; the
    // style-resolved events of the two elements, the end of a transition on the watched parent and NotifyWritten make
    // a change immediate.
    //
    // UI Toolkit sends CustomStyleResolvedEvent only to an element holding a custom property, and custom properties
    // do not inherit, so each watched element carries MarkerClass, whose rule in _preflight.uss declares one, as
    // LeadingLengthProbe's does. Marking the element restyles it, which is also what reads its colours the first time.
    // An element's events reach every watch that reads it through one Hub, because UI Toolkit keeps a single entry for
    // a callback however many arguments it is registered with.
    internal sealed class ColorReferenceWatch
    {
        internal const string MarkerClass = "velvet-color-reference";

        // How many watches rely on an element's marker: a parent is watched by each child and may be watched itself.
        private static readonly ConditionalWeakTable<VisualElement, int[]> s_marks = new();

        internal static void Mark(VisualElement element)
        {
            var count = s_marks.GetValue(element, static _ => new int[1]);
            if (count[0]++ == 0)
            {
                element.AddToClassList(MarkerClass);
            }
        }

        internal static void Unmark(VisualElement element)
        {
            if (s_marks.TryGetValue(element, out var count) && count[0] > 0 && --count[0] == 0)
            {
                element.RemoveFromClassList(MarkerClass);
            }
        }

        // The watches reading one element, which hears the events for all of them once.
        private sealed class Hub
        {
            public readonly VisualElement Element;
            // Every watch that reads Element, its own and its children's, for the style-resolved event.
            public readonly System.Collections.Generic.List<ColorReferenceWatch> Readers = new();
            // The child watches, which read Element's transitions.
            public readonly System.Collections.Generic.List<ColorReferenceWatch> Children = new();

            public Hub(VisualElement element) => Element = element;
        }

        private static readonly ConditionalWeakTable<VisualElement, Hub> s_hubs = new();

        // The element whose style event the watches are reading in, null outside one: a re-read of that element's own
        // text colour is the one a refresh of its hash follows (InheritedStyleHash).
        internal static VisualElement? Restyled { get; private set; }

        private readonly struct RestyledScope : IDisposable
        {
            private readonly VisualElement? _outer;

            public RestyledScope(VisualElement element)
            {
                _outer = Restyled;
                Restyled = element;
            }

            public void Dispose()
            {
                Restyled = _outer;
            }
        }

        private static readonly EventCallback<CustomStyleResolvedEvent, Hub> s_onResolved = (evt, hub) =>
        {
            using var restyling = new RestyledScope(hub.Element);
            for (var i = hub.Readers.Count - 1; i >= 0; i--)
            {
                if (i < hub.Readers.Count)
                {
                    hub.Readers[i].Tick();
                }
            }
        };

        private static readonly EventCallback<TransitionEndEvent, Hub> s_onTransitionEnd = (evt, hub) => EndTransition(evt, hub);

        private static readonly EventCallback<TransitionCancelEvent, Hub> s_onTransitionCancel = (evt, hub) => EndTransition(evt, hub);

        private static void EndTransition(EventBase evt, Hub hub)
        {
            if (evt.target != hub.Element)
            {
                return;
            }
            for (var i = hub.Children.Count - 1; i >= 0; i--)
            {
                if (i < hub.Children.Count)
                {
                    hub.Children[i].Tick();
                }
            }
        }

        // Reads the watches whose parent is element after Velvet wrote or cleared a colour inline on it, which raises no
        // style pass of its own, and repaints the overlay that shows its colours.
        internal static void NotifyWritten(VisualElement element)
        {
            FaceBorderOverlay.Repaint(element);
            if (!s_hubs.TryGetValue(element, out var hub))
            {
                return;
            }
            for (var i = hub.Children.Count - 1; i >= 0; i--)
            {
                if (i < hub.Children.Count)
                {
                    hub.Children[i].Tick();
                }
            }
        }

        private static void Subscribe(VisualElement element, ColorReferenceWatch watch, bool child)
        {
            var hub = s_hubs.GetValue(element, static e => new Hub(e));
            if (hub.Readers.Count == 0)
            {
                element.RegisterCallback(s_onResolved, hub);
                element.RegisterCallback(s_onTransitionEnd, hub);
                element.RegisterCallback(s_onTransitionCancel, hub);
            }
            hub.Readers.Add(watch);
            if (child)
            {
                hub.Children.Add(watch);
            }
        }

        private static void Unsubscribe(VisualElement element, ColorReferenceWatch watch, bool child)
        {
            if (!s_hubs.TryGetValue(element, out var hub) || !hub.Readers.Remove(watch))
            {
                return;
            }
            if (child)
            {
                hub.Children.Remove(watch);
            }
            if (hub.Readers.Count == 0)
            {
                element.UnregisterCallback(s_onResolved);
                element.UnregisterCallback(s_onTransitionEnd);
                element.UnregisterCallback(s_onTransitionCancel);
            }
        }

        private readonly VisualElement _element;
        private readonly Action<VisualElement> _reresolve;
        private readonly Color[] _last = new Color[7];
        private VisualElement? _watchedParent;
        private bool _sampled;
        private bool _stopped;
        private readonly ElementPoll _poll;

        public ColorReferenceWatch(VisualElement element, Action<VisualElement> reresolve)
        {
            _element = element;
            _reresolve = reresolve;
            Mark(element);
            Subscribe(element, this, child: false);
            element.RegisterCallback<AttachToPanelEvent, ColorReferenceWatch>(OnAttached, this);
            WatchParent();
            _poll = new ElementPoll(element, Poll, StyleAnimateDriver.TickMs, onChange: true);
            _poll.Start();
        }

        // Once per tick, a read only when a colour the watch reads has moved or the element has lost a border colour its
        // preflight layers show.
        private void Poll()
        {
            if (!_stopped && (Differs() || BorderPreflight.Lost(_element)))
            {
                Tick();
            }
        }

        private static void OnAttached(AttachToPanelEvent evt, ColorReferenceWatch self)
        {
            self.WatchParent();
            self.Tick();
        }

        private void Tick()
        {
            if (!_stopped)
            {
                _reresolve(_element);
            }
        }

        // The parent is watched wherever it is now: a keyed move or a wrapper changes it, and each of those
        // attaches the element again.
        private void WatchParent()
        {
            var parent = ClipPathLayoutBox.Of(_element).hierarchy.parent;
            if (parent == _watchedParent)
            {
                return;
            }
            ReleaseParent();
            _watchedParent = parent;
            if (parent != null)
            {
                Mark(parent);
                Subscribe(parent, this, child: true);
            }
        }

        // Whether a colour the element's references read has changed since the last call; true on the first.
        public bool Moved() => Read(record: true);

        // Moved, without taking the colours as read.
        private bool Differs() => Read(record: false);

        private bool Read(bool record)
        {
            var own = _element.resolvedStyle;
            var parent = ClipPathLayoutBox.Of(_element).hierarchy.parent;
            var moved = !_sampled;
            moved |= Take(0, own.color, record);
            if (parent != null)
            {
                moved |= Take(1, StyleArbitraryValueResolver.ParentColor(parent, ArbitraryProperty.TextColor, 0), record);
                moved |= Take(2, StyleArbitraryValueResolver.ParentColor(parent, ArbitraryProperty.BackgroundColor, 0), record);
                moved |= Take(3, StyleArbitraryValueResolver.ParentColor(parent, ArbitraryProperty.BorderTopColor, 0), record);
                moved |= Take(4, StyleArbitraryValueResolver.ParentColor(parent, ArbitraryProperty.BorderRightColor, 0), record);
                moved |= Take(5, StyleArbitraryValueResolver.ParentColor(parent, ArbitraryProperty.BorderBottomColor, 0), record);
                moved |= Take(6, StyleArbitraryValueResolver.ParentColor(parent, ArbitraryProperty.BorderLeftColor, 0), record);
            }
            _sampled |= record;
            return moved;
        }

        private bool Take(int slot, Color value, bool record)
        {
            var changed = _last[slot] != value;
            if (record)
            {
                _last[slot] = value;
            }
            return changed;
        }

        public void Stop()
        {
            _stopped = true;
            Unsubscribe(_element, this, child: false);
            _element.UnregisterCallback<AttachToPanelEvent, ColorReferenceWatch>(OnAttached);
            Unmark(_element);
            ReleaseParent();
            _poll.Stop();
        }

        private void ReleaseParent()
        {
            if (_watchedParent == null)
            {
                return;
            }
            Unsubscribe(_watchedParent, this, child: true);
            Unmark(_watchedParent);
            _watchedParent = null;
        }
    }
}
