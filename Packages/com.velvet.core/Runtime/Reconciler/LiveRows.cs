#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // One for every tree mounted on UI Toolkit, since two of them can place rows into one container.
    internal sealed class LiveRows : HostRows
    {
        internal static readonly LiveRows Instance = new();

        private LiveRows() { }

        internal override int Count(HostInstance container) => container.Element().hierarchy.childCount;

        internal override HostInstance At(HostInstance container, int index) => container.Element().hierarchy[index].AsInstance();

        internal override HostInstance ParentOf(HostInstance instance) => instance.Element().hierarchy.parent.AsInstance();

        internal override bool IsAttached(HostInstance instance) => instance.Element().panel != null;

        internal override bool IsPortalPlace(HostInstance instance) => instance.Value is PortalPlaceholder;

        // Null too where the application wrote a value of its own over the fiber FiberNodeFactory left.
        internal override ComponentFiber? OwnerOf(HostInstance instance) => instance.Element().userData as ComponentFiber;

        internal override int IndexOf(HostInstance container, HostInstance child)
            => container.Element().hierarchy.IndexOf(child.Element());

        // The element UI Toolkit's own child-list calls on parent write into: parent itself, or the content container
        // it forwards to.
        internal override HostInstance ContentOf(HostInstance parent)
        {
            var content = parent.Element();
            for (var hops = 0; hops < 8 && content.contentContainer is { } next && !ReferenceEquals(next, content); hops++)
            {
                content = next;
            }
            return content.AsInstance();
        }

        internal override RowKind Classify(HostInstance instance)
        {
            var element = instance.Element();
            if (!LogicalChildSlots.IsInvisible(element)) return RowKind.Rendered;
            if (LogicalChildSlots.StaysFirst(element)) return RowKind.LeadingInvisible;
            return LogicalChildSlots.IsHostedAfterItsRow(element) ? RowKind.Hosted : RowKind.Invisible;
        }

        internal override HostInstance SlotHolderOf(HostInstance instance)
            => FiberZLayerCoordinator.SlotOccupantOf(instance.Element()).AsInstance();

        internal override void Insert(HostInstance parent, int index, HostInstance child, bool own = false)
        {
            if (own) parent.Element().hierarchy.Insert(index, child.Element());
            else parent.Element().Insert(index, child.Element());
        }

        internal override void Remove(HostInstance parent, HostInstance child, bool own = false)
        {
            if (own) parent.Element().hierarchy.Remove(child.Element());
            else parent.Element().Remove(child.Element());
        }

        internal override void RemoveAt(HostInstance parent, int index, bool own = false)
        {
            if (own) parent.Element().hierarchy.RemoveAt(index);
            else parent.Element().RemoveAt(index);
        }

        internal override void TakeOut(HostInstance child) => child.Element().RemoveFromHierarchy();

        internal override void ClearEmpty(HostInstance parent) => parent.Element().Clear();

        // Without taking the row off its panel, which would end its transitions and let go of a pointer it captured.
        internal override void Move(HostInstance container, int from, int to)
        {
            var children = container.Element().hierarchy;
            var row = children[from];
            if (to >= children.childCount - 1) row.BringToFront();
            else row.PlaceBehind(children[to < from ? to : to + 1]);
        }

        // One sort costs what the renderer spends on every child of the container, moved or not, and a move what it spends
        // on the row.
        internal override bool Arranges(HostInstance container, int moves) => moves > 1 && moves * 10 >= Count(container) * 9;

        internal override void Arrange(HostInstance container, List<HostInstance> order)
        {
            try
            {
                for (var i = 0; i < order.Count; i++) s_exchangeRank[order[i].Element()] = i;
                container.Element().hierarchy.Sort(s_compareExchange);
            }
            finally
            {
                s_exchangeRank.Clear();
            }
        }

        // What stands beside the row goes with it. No attach of the row tells it to.
        internal override void Moved(HostInstance row)
        {
            var element = row.Element();
            BackdropFilterLayer.Replace(element);
            FaceBorderOverlay.Replace(element);
            RingOverlay.Replace(element);
        }

        private static readonly Dictionary<VisualElement, int> s_exchangeRank = new();
        private static readonly Comparison<VisualElement> s_compareExchange = CompareExchange;

        private static int CompareExchange(VisualElement x, VisualElement y) => s_exchangeRank[x].CompareTo(s_exchangeRank[y]);

        // The sort is the detach-free reorder: taking a child out and putting it back fires its panel detach, which
        // ZIndexStackingTests pins against. The ranks are read from the pooled table rather than the live
        // list, whose order the sort itself is changing.
        internal override void Exchange(HostInstance container, int atA, int atB)
        {
            var children = container.Element().hierarchy;
            try
            {
                for (var i = 0; i < children.childCount; i++) s_exchangeRank[children[i]] = i;
                (s_exchangeRank[children[atA]], s_exchangeRank[children[atB]]) = (atB, atA);
                children.Sort(s_compareExchange);
            }
            finally
            {
                s_exchangeRank.Clear();
            }
        }

        // The comparison runs in UI Toolkit's own sort, so the model never has to reproduce it.
        internal static void HierarchySort(VisualElement parent, Comparison<VisualElement> comparison)
            => Instance.Writes.Rearrange(parent.AsInstance(), comparison, static (_, at, by) => at.Element().hierarchy.Sort(by));

        internal override void Realign(HostInstance container) => ChildLayoutOrder.RebuildInLiveOrder(container.Element());

        internal override string Describe(HostInstance instance)
            => $"{instance.Value!.GetType().Name} '{instance.Element().name}'";
    }
}
