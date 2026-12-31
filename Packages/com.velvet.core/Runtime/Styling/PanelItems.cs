#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // The items of one kind on each panel, which one poll (PanelTicker) reads together: started with a panel's first item
    // and stopped with its last. Without the recheck, so what the items watch has to be a change of the panel.
    internal sealed class PanelItems<T>
    {
        private readonly ConditionalWeakTable<IPanel, OnPanel> _panels = new();
        private readonly Action<IPanel, OnPanel> _run;

        internal PanelItems(Action<IPanel, OnPanel> run) => _run = run;

        internal void Add(IPanel panel, T item)
        {
            var on = _panels.GetValue(panel, static _ => new OnPanel());
            on.Items.Add(item);
            on.Poll ??= PanelTicker.Start(panel, () => _run(panel, on), everyMs: 0, onChange: true, rechecks: false);
        }

        internal void Remove(IPanel panel, T item)
        {
            if (_panels.TryGetValue(panel, out var on))
            {
                on.RemoveAt(on.Items.IndexOf(item));
            }
        }

        internal sealed class OnPanel
        {
            internal readonly List<T> Items = new();
            internal PanelTicker.Poll? Poll;

            internal void RemoveAt(int index)
            {
                if (index < 0)
                {
                    return;
                }
                Items.RemoveAt(index);
                if (Items.Count == 0)
                {
                    Poll?.Stop();
                    Poll = null;
                }
            }
        }
    }
}
