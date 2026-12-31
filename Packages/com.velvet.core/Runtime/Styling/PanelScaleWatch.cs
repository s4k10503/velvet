using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // Calls back the elements that snap a length to the panel's device pixels (a border width written in pixels)
    // once the panel's scale is not what they snapped to: when the element attaches to a panel, including another
    // one, and when the panel it is on changes scale. UI Toolkit raises no event for a scale change, so one poll per
    // panel (PanelTicker) compares the scale while an element is registered on it, and only a change walks those elements.
    internal static class PanelScaleWatch
    {
        private const long TickMs = 16;

        private sealed class Entry
        {
            public readonly Dictionary<object, Action<VisualElement>> Resnaps = new();
            public EventCallback<AttachToPanelEvent> OnAttach = null!;
            public IPanel? Watched;
            public readonly WeakReference<VisualElement> Reference;

            public Entry(VisualElement element) => Reference = new WeakReference<VisualElement>(element);
        }

        private sealed class Watch
        {
            // One reference per tracked element: Join adds it once per panel and Untrack and Tick take it out.
            public readonly List<WeakReference<VisualElement>> Elements = new();
            public PanelTicker.Poll? Poll;
            public float Scale;
        }

        private static readonly ConditionalWeakTable<VisualElement, Entry> s_entries = new();
        private static readonly ConditionalWeakTable<IPanel, Watch> s_watches = new();

        // Registers owner's resnap for element, replacing the owner's earlier one; it runs on every attach and scale
        // change. An element holds one per owner, as a border width and a divide on it each snap their own.
        public static void Track(VisualElement element, object owner, Action<VisualElement> resnap)
        {
            if (!s_entries.TryGetValue(element, out var entry))
            {
                entry = Enter(element);
            }
            entry.Resnaps[owner] = resnap;
            Join(element, entry);
        }

        // Kept out of Track for the reason StyleRelativeLengths.StartPoll is kept out of SyncPoll.
        private static Entry Enter(VisualElement element)
        {
            var entry = new Entry(element);
            entry.OnAttach = _ =>
            {
                Join(element, entry);
                Run(element, entry);
            };
            s_entries.Add(element, entry);
            element.RegisterCallback(entry.OnAttach);
            return entry;
        }

        // Stops calling owner's resnap for element, as when its layers are released to the pool.
        public static void Untrack(VisualElement element, object owner)
        {
            if (s_entries.TryGetValue(element, out var entry) && entry.Resnaps.Remove(owner) && entry.Resnaps.Count == 0)
            {
                element.UnregisterCallback(entry.OnAttach);
                s_entries.Remove(element);
                if (entry.Watched != null && s_watches.TryGetValue(entry.Watched, out var watch))
                {
                    Leave(watch, entry);
                }
                entry.Watched = null;
            }
        }

        private static void Run(VisualElement element, Entry entry)
        {
            foreach (var resnap in new List<Action<VisualElement>>(entry.Resnaps.Values))
            {
                resnap(element);
            }
        }

        private static void Join(VisualElement element, Entry entry)
        {
            var panel = element.panel;
            if (panel == null || ReferenceEquals(entry.Watched, panel))
            {
                return;
            }
            if (entry.Watched != null && s_watches.TryGetValue(entry.Watched, out var previous))
            {
                Leave(previous, entry);
            }
            entry.Watched = panel;
            if (!s_watches.TryGetValue(panel, out var watch))
            {
                watch = new Watch();
                s_watches.Add(panel, watch);
            }
            watch.Elements.Add(entry.Reference);
            if (watch.Poll == null)
            {
                StartPoll(panel, watch);
            }
        }

        // Kept out of Join for the same reason as Enter.
        private static void StartPoll(IPanel panel, Watch watch)
        {
            watch.Scale = panel.scaledPixelsPerPoint;
            // At every interval rather than on a change: reading the scale costs what reading the version would.
            watch.Poll = PanelTicker.Start(panel, () => Tick(panel, watch), TickMs, onChange: false);
        }

        private static void Leave(Watch watch, Entry entry)
        {
            watch.Elements.Remove(entry.Reference);
            StopPollWhereEmpty(watch);
        }

        private static void StopPollWhereEmpty(Watch watch)
        {
            if (watch.Elements.Count > 0)
            {
                return;
            }
            watch.Poll?.Stop();
            watch.Poll = null;
        }

        private static void Tick(IPanel panel, Watch watch)
        {
            var scale = panel.scaledPixelsPerPoint;
            if (scale == watch.Scale)
            {
                return;
            }
            watch.Scale = scale;
            for (var i = watch.Elements.Count - 1; i >= 0; i--)
            {
                if (!watch.Elements[i].TryGetTarget(out var element) || !s_entries.TryGetValue(element, out var entry))
                {
                    watch.Elements.RemoveAt(i);
                    continue;
                }
                if (!ReferenceEquals(element.panel, panel))
                {
                    // Off this panel: it joins again on the attach that brings it back, here or on another.
                    watch.Elements.RemoveAt(i);
                    entry.Watched = ReferenceEquals(entry.Watched, panel) ? null : entry.Watched;
                    continue;
                }
                Run(element, entry);
            }
            StopPollWhereEmpty(watch);
        }
    }
}
