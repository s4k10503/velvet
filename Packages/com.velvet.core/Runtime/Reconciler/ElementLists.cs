#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // The child lists of UI Toolkit, for code that works on elements: each member is ChildListWrites' of the same name.
    internal static class ElementLists
    {
        internal static ChildListWrites Lists => LiveRows.Instance.Writes;

        internal static PortalContainer? PortalOf(VisualElement row)
            => Lists.PortalOf(row.AsInstance());

        internal static void PassPortalSlot(VisualElement from, VisualElement to)
            => Lists.PassPortalSlot(from.AsInstance(), to.AsInstance());

        internal static bool IsOwnWrite(VisualElement element, bool removed, bool reordered)
            => Lists.IsOwnWrite(element.AsInstance(), removed, reordered);

        internal static void NoteHierarchyChange(VisualElement element)
            => Lists.NoteHierarchyChange(element.AsInstance());

        internal static VisualElement ContentOf(VisualElement parent)
            => Lists.ContentOf(parent.AsInstance()).Element();

        internal static int RenderedCount(VisualElement container)
            => Lists.RenderedCount(container.AsInstance());

        internal static int PhysicalIndexOf(VisualElement container, VisualElement element)
            => Lists.PhysicalIndexOf(container.AsInstance(), element.AsInstance());

        internal static int HierarchyIndexOf(VisualElement container, VisualElement element)
            => Lists.HierarchyIndexOf(container.AsInstance(), element.AsInstance());

        internal static void Rows(VisualElement container, int slotStart, int end, List<HostInstance> into)
            => Lists.Rows(container.AsInstance(), slotStart, end, into);

        internal static void ShownRows(VisualElement container, List<HostInstance> into)
            => Lists.ShownRows(container.AsInstance(), into);

        internal static int ShownCount(VisualElement container)
            => Lists.ShownCount(container.AsInstance());

        internal static VisualElement? LastShownRow(VisualElement container)
            => Lists.LastShownRow(container.AsInstance()).ElementOrNull();

        internal static int ShownIndexOf(VisualElement container, VisualElement row)
            => Lists.ShownIndexOf(container.AsInstance(), row.AsInstance());

        internal static void Reclassify(VisualElement element)
            => Lists.Reclassify(element.AsInstance());

        internal static void DropSubtree(VisualElement root)
            => Lists.DropSubtree(root.AsInstance());

        internal static void Insert(VisualElement parent, int index, VisualElement child, RowKind? kind = null)
            => Lists.Insert(parent.AsInstance(), index, child.AsInstance(), kind);

        internal static void Add(VisualElement parent, VisualElement child)
            => Lists.Add(parent.AsInstance(), child.AsInstance());

        internal static void HierarchyInsert(VisualElement parent, int index, VisualElement child)
            => Lists.HierarchyInsert(parent.AsInstance(), index, child.AsInstance());

        internal static void HierarchyAdd(VisualElement parent, VisualElement child)
            => Lists.HierarchyAdd(parent.AsInstance(), child.AsInstance());

        internal static void Remove(VisualElement parent, VisualElement child)
            => Lists.Remove(parent.AsInstance(), child.AsInstance());

        internal static void RemoveChild(VisualElement parent, VisualElement child)
            => Lists.RemoveChild(parent.AsInstance(), child.AsInstance());

        internal static void HierarchyRemove(VisualElement parent, VisualElement child)
            => Lists.HierarchyRemove(parent.AsInstance(), child.AsInstance());

        internal static void RemoveAt(VisualElement parent, int index)
            => Lists.RemoveAt(parent.AsInstance(), index);

        internal static void RemoveFromHierarchy(VisualElement child)
            => Lists.RemoveFromHierarchy(child.AsInstance());

        internal static void Clear(VisualElement parent)
            => Lists.Clear(parent.AsInstance());

        internal static int ChildCount(VisualElement container)
            => Lists.ChildCount(container.AsInstance());

        internal static int HierarchyCount(VisualElement? element)
            => Lists.HierarchyCount(element.AsInstance());

        internal static VisualElement HierarchyChild(VisualElement element, int index)
            => Lists.HierarchyChild(element.AsInstance(), index).Element();

        // Null too for a row that is staged, which no element holds.
        internal static VisualElement? ParentOf(VisualElement element)
            => Lists.ParentOf(element.AsInstance()).ElementOrNull();

        // Whether a list holds element now, whatever the pass has recorded, one that stages a Portal's rows among them.
        internal static bool IsHeld(VisualElement element) => !Lists.LiveParentOf(element.AsInstance()).IsNone;

        // For a walk up: as ParentOf, and for a row that is staged the placeholder of its Portal.
        internal static VisualElement? Above(VisualElement element)
        {
            var parent = Lists.ParentOf(element.AsInstance());
            return (parent.Value is PortalContainer staging ? staging.Placeholder : parent).ElementOrNull();
        }

        internal static VisualElement? ElementAtPhysical(VisualElement container, int physical)
            => Lists.ElementAtPhysical(container.AsInstance(), physical).ElementOrNull();

        internal static bool RecordSwap(VisualElement parent, VisualElement a, VisualElement b)
            => Lists.RecordSwap(parent.AsInstance(), a.AsInstance(), b.AsInstance());

        internal static bool IsTakenOut(VisualElement element)
            => Lists.IsTakenOut(element.AsInstance());
    }
}
