#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // Every write the runtime assembly makes to a child list goes through here (RowModelRoutingTests), and each op
    // updates the ContainerRows of the container beside the write (a recorded write, below, is applied to the live list
    // later): the model first and then the UI Toolkit call, so a
    // write nested inside that call finds the child already in the model; only
    // Rearrange makes its call first and rebuilds after.
    //
    // A model is checked against the live list when an op starts: its count, its first and last child and the child at
    // the index the op reads, plus whether a change was announced that no op made (NoteHierarchyChange). A model that
    // fails is rebuilt from the live list. An op nested in an open op's UI Toolkit call rebuilds nothing, since the
    // outer op's child is in neither list yet; the containers both wrote are compared child for child when the
    // outermost op ends.
    // The probes do not read every child, so VerifyTouched compares whole lists for the containers writes reached.
    //
    // One to a kind of host (HostRows), which it reads and writes the live lists through. What it keeps is keyed by the
    // instance and static: one pass records at a time, whatever it renders into.
    internal sealed class ChildListWrites
    {
        private readonly HostRows _host;

        internal ChildListWrites(HostRows host) => _host = host;

        private static ChildListWrites OfElements => LiveRows.Instance.Writes;

        private static readonly InstanceTable<ContainerRows> s_rows = new();
        private static readonly HashSet<HostInstance> s_touched = new();
        private static readonly HashSet<HostInstance> s_nested = new();
        private static readonly List<HostInstance> s_flight = new();
        private static readonly List<OwnWrite> s_writing = new();
        private static int s_open;

        // The child an open op is writing and the parents it leaves and joins; for a sort, the sorted container alone.
        private readonly record struct OwnWrite(HostInstance Element, HostInstance From = default, HostInstance Into = default);

        internal RowKind ClassifyIn(HostInstance container, HostInstance element)
        {
            if (container.Value is PortalContainer { Staged: false }) return RowKind.Rendered;
            var kind = _host.Classify(element);
            return kind == RowKind.Rendered && (s_portalOf.TryGetValue(element, out _) || IsOfOtherCode(element))
                ? RowKind.Outside : kind;
        }

        // The rows other code put into a container, from when a model first meets them.
        private static readonly InstanceTable<object> s_ofOtherCode = new();
        private static readonly object s_marked = new();
        private static readonly HashSet<HostInstance> s_known = new();
        // Read ahead of the table, which has nothing to answer until other code puts a row somewhere.
        private static bool s_metOtherCode;

        private static bool IsOfOtherCode(HostInstance element)
            => s_metOtherCode && s_ofOtherCode.TryGetValue(element, out _);

        // Every write of Velvet's own is in the model as it is made, so what the live list holds and neither the model nor
        // a pass with writes to apply knows was put there by other code, and what the model alone holds was taken out by it.
        // An element Velvet rendered is its own wherever other code puts it.
        private void NoteRowsOfOtherCode(HostInstance container, ContainerRows? known, ReconcilePass? pass = null)
        {
            if (container.Value is PortalContainer { Staged: false }) return;
            known?.CopyTo(s_known);
            foreach (var row in s_known)
            {
                if (_host.ParentOf(row) != container) NoteTakenOut(row);
            }
            for (var i = 0; i < _host.Count(container); i++)
            {
                var child = _host.At(container, i);
                if (s_known.Contains(child) || _host.OwnerOf(child) != null || IsRecorded(known, pass, child)) continue;
                s_ofOtherCode.AddOrUpdate(child, s_marked);
                s_metOtherCode = true;
            }
            s_known.Clear();
        }

        // The rows other code took out of the container they were rendered into.
        private static readonly InstanceTable<object> s_takenOut = new();

        // Read ahead of the table, as s_metOtherCode is.
        private static bool s_anyTakenOut;

        private static void NoteTakenOut(HostInstance row)
        {
            s_takenOut.AddOrUpdate(row, s_marked);
            s_anyTakenOut = true;
        }

        // Whether a row a walk lets go of is container's to remove or was taken out of it by other code, which leaves the
        // row's cleanup to the walk still. Answers the second once for each time the row is taken out.
        internal bool HoldsOrLost(HostInstance container, HostInstance row)
        {
            var content = ContentOf(container);
            var synced = s_rows.TryGetValue(content, out var rows) ? Synced(content, -1, rows) : SyncedIfAny(content, -1);
            return (s_anyTakenOut && s_takenOut.Remove(row)) || synced?.Contains(row) == true;
        }

        // Whether the pass, or one parked with writes into the container rows is the model of, has a write of row to apply.
        private static bool IsRecorded(ContainerRows? rows, ReconcilePass? pass, HostInstance row)
        {
            if (pass?.PendingParent.ContainsKey(row) == true) return true;
            if (rows?.ParkedWriters is not { } parked) return false;
            foreach (var writer in parked)
            {
                if (writer.PendingParent.ContainsKey(row)) return true;
            }
            return false;
        }

        // The Portal container each row was last put into a target through, until it is put anywhere else.
        private static readonly InstanceTable<PortalContainer> s_portalOf = new();

        // The live children of a container, which for a Portal's are the rows it holds in its target.
        private int LiveCount(HostInstance container)
            => container.Value is PortalContainer { Staged: false } portal ? portal.Rows.Count : _host.Count(container);

        internal HostInstance LiveChild(HostInstance container, int index)
            => container.Value is PortalContainer { Staged: false } portal ? portal.Rows[index] : _host.At(container, index);

        // The child count of a container: the live list's, or the model's where a write is recorded and not yet applied.
        private int CountOf(HostInstance content)
            => s_rows.TryGetValue(content, out var rows) && rows.Pending > 0 ? rows.TotalCount : LiveCount(content);

        private static PortalContainer? AsPlaced(HostInstance container)
            => container.Value is PortalContainer { Staged: false } portal ? portal : null;

        // The instance the model of container's own slots is kept for.
        private HostInstance ModelledAs(HostInstance container) => AsPlaced(container) != null ? container : ContentOf(container);

        // Where the host holds the instance, whatever is recorded for it.
        internal HostInstance LiveParentOf(HostInstance instance) => _host.ParentOf(instance);

        internal HostInstance SlotHolderOf(HostInstance instance) => _host.SlotHolderOf(instance);

        private HostInstance[] LiveChildren(HostInstance container)
        {
            var children = new HostInstance[_host.Count(container)];
            for (var i = 0; i < children.Length; i++) children[i] = _host.At(container, i);
            return children;
        }

        private bool StandsAs(HostInstance container, HostInstance[] children)
        {
            if (_host.Count(container) != children.Length) return false;
            for (var i = 0; i < children.Length; i++)
            {
                if (_host.At(container, i) != children[i]) return false;
            }
            return true;
        }

        // The container whose slot a row holds: its Portal's where it is one of a Portal's rows, and otherwise its parent.
        internal HostInstance ContainerOf(HostInstance row) => PortalOf(row) is { } portal ? portal.AsInstance() : ParentOf(row);

        // The container of the Portal that holds row in its target, or null.
        internal PortalContainer? PortalOf(HostInstance row)
            => s_portalOf.TryGetValue(row, out var portal) && (portal.Staged
                || (CountOf(portal.AsInstance()) > 0 && Synced(portal.AsInstance(), -1).Contains(row))) ? portal : null;

        // Every row of a Portal in the order of their slots, a staged one's that are still to move among them.
        internal List<HostInstance> RowsOf(PortalContainer? portal)
        {
            var rows = new List<HostInstance>();
            RowsOf(portal, rows);
            return rows;
        }

        // For a caller that keeps a list between Portals.
        internal void RowsOf(PortalContainer? portal, List<HostInstance> into)
        {
            if (portal is { Staged: true }) into.AddRange(portal.Rows);
            if (portal != null) Rows(portal.AsInstance(), 0, int.MaxValue, into);
        }

        // The element on screen that holds a container's rows.
        internal HostInstance HostOf(HostInstance container)
            => container.Value is PortalContainer { Staged: false } portal ? portal.Destination.AsInstance() : container;

        private void NamePortal(HostInstance row, PortalContainer? portal)
        {
            s_portalOf.TryGetValue(row, out var before);
            if (before == portal) return;
            if (Undoable) KeepPortal(row, before);
            SetPortal(row, portal);
        }

        // Apart from NamePortal, which would allocate the closure's captures for a row of no Portal too.
        private static void KeepPortal(HostInstance row, PortalContainer? before) => OnDiscard(() => SetPortal(row, before));

        private static void SetPortal(HostInstance row, PortalContainer? portal)
        {
            if (portal == null) s_portalOf.Remove(row);
            else s_portalOf.AddOrUpdate(row, portal);
        }

        // Ahead of the row's write into container, whose model does not hold it yet: takes it out of the Portal it was a
        // row of and into the one container is, at the slot the index stands at.
        private void MoveToPortal(ReconcilePass? pass, HostInstance row, PortalContainer? into, int index)
        {
            LeavePortal(pass, row);
            NamePortal(row, into);
            if (IsOfOtherCode(row)) s_ofOtherCode.Remove(row);
            if (into == null) return;
            if (into.Staged)
            {
                into.Rows.Add(row);
                return;
            }
            var slot = ToLogical(into.AsInstance(), index);
            if (pass != null) KeepRows(pass, into.AsInstance());
            var rows = Synced(into.AsInstance(), -1);
            rows.Insert(slot, row, RowKind.Rendered);
            if (pass != null) Mark(pass, into.AsInstance(), rows);
            else into.Rows.Insert(slot, row);
        }

        private void LeavePortal(ReconcilePass? pass, HostInstance row)
        {
            if (!s_portalOf.TryGetValue(row, out var portal)) return;
            if (portal.Staged)
            {
                portal.Rows.Remove(row);
                SetPortal(row, null);
                return;
            }
            if (CountOf(portal.AsInstance()) == 0) return;
            var rows = Synced(portal.AsInstance(), -1);
            if (!rows.Contains(row)) return;
            if (pass != null) KeepRows(pass, portal.AsInstance());
            rows.Remove(row);
            if (pass != null) Mark(pass, portal.AsInstance(), rows);
            else portal.Rows.Remove(row);
        }

        // A slot of a Portal that changed its occupant in place, by a write that names neither the Portal nor the slot.
        internal void PassPortalSlot(HostInstance from, HostInstance to)
        {
            if (PortalOf(from) is not { } portal) return;
            NamePortal(to, portal);
            if (portal.Staged)
            {
                portal.Rows[portal.Rows.IndexOf(from)] = to;
                NamePortal(from, null);
                return;
            }
            NamePortal(from, null);
            var pass = s_current is { Recording: true } or { Applying: true } ? s_current : null;
            if (pass != null) KeepRows(pass, portal.AsInstance());
            var rows = Synced(portal.AsInstance(), -1);
            var slot = rows.PhysicalIndexOf(from);
            rows.Remove(from);
            rows.Insert(slot, to, RowKind.Rendered);
            if (pass != null) Mark(pass, portal.AsInstance(), rows);
            else portal.Rows[slot] = to;
            Reclassify(from);
            Reclassify(to);
        }

        // The rows each Portal holds now that the ops have applied.
        private void SettlePortals(ReconcilePass pass)
        {
            foreach (var container in pass.PendingContainers.Keys)
            {
                if (AsPlaced(container) is not { } portal || !s_rows.TryGetValue(portal.AsInstance(), out var rows)) continue;
                portal.Rows.Clear();
                rows.PhysicalRange(0, rows.TotalCount, portal.Rows);
            }
        }

        // The model of a container that has one, as it stands: a read that never builds or checks. Private until a
        // caller needs one that does not build; the tests reach it by reflection (RowModelAccess).
        private static ContainerRows? Peek(HostInstance container)
            => s_rows.TryGetValue(container, out var rows) ? rows : null;

        // The model a read answers from, or null where the container holds no child, found with one lookup of the table
        // where CountOf and Synced take one each.
        private ContainerRows? SyncedIfAny(HostInstance content, int readAt)
        {
            var known = s_rows.TryGetValue(content, out var rows) ? rows : null;
            var count = known is { Pending: > 0 } ? known.TotalCount : LiveCount(content);
            return count == 0 ? null : Synced(content, readAt, known);
        }

        internal ContainerRows Synced(HostInstance container, int readAt)
            => Synced(container, readAt, s_rows.TryGetValue(container, out var rows) ? rows : null);

        private ContainerRows Synced(HostInstance container, int readAt, ContainerRows? rows)
        {
            if (rows == null)
            {
                NoteRowsOfOtherCode(container, null);
                rows = new ContainerRows { Lists = this };
                s_rows.Add(container, rows);
                Fill(rows, container);
            }
            else if (s_open == 0 && rows.Pending == 0 && !Agrees(rows, container, readAt))
            {
                Refill(rows, container);
            }
            return rows;
        }

        // The cheap probes: stale mark, count, first and last child, and the child at readAt.
        private bool Agrees(ContainerRows rows, HostInstance container, int readAt)
        {
            var count = LiveCount(container);
            if (rows.Stale || rows.TotalCount != count) return false;
            if (count == 0) return true;
            var first = LiveChild(container, 0);
            var last = LiveChild(container, count - 1);
            if (rows.FirstElement != first || rows.LastElement != last) return false;
            if (container.Value is PortalContainer { Staged: false } portal && (!Holds(portal, first) || !Holds(portal, last)))
            {
                return false;
            }
            // MUTANT_SURVIVES(equivalent, boundary): at readAt 0 the comparison is the first-child one made above, so skipping it changes no answer.
            return readAt < 0 || readAt >= count || rows.ElementAt(readAt) == LiveChild(container, readAt);
        }

        // Whether the row still stands in the Portal's target, out of which other code can take it.
        private bool Holds(PortalContainer portal, HostInstance row)
            => _host.ParentOf(row) == ContentOf(portal.AsInstance());

        private void DropRowsTakenOut(PortalContainer portal)
        {
            for (var i = portal.Rows.Count - 1; i >= 0; i--)
            {
                var row = portal.Rows[i];
                if (Holds(portal, row)) continue;
                NoteTakenOut(row);
                portal.Rows.RemoveAt(i);
            }
        }

        private void Refill(ContainerRows rows, HostInstance container)
        {
            NoteRowsOfOtherCode(container, rows);
            rows.Clear();
            Fill(rows, container);
        }

        private void Fill(ContainerRows rows, HostInstance container)
        {
            if (AsPlaced(container) is { } portal) DropRowsTakenOut(portal);
            var count = LiveCount(container);
            rows.Reserve(count);
            for (var i = 0; i < count; i++)
            {
                var child = LiveChild(container, i);
                rows.Insert(i, child, ClassifyIn(container, child));
            }
        }

        // Whether an announced change is one an open op is making. A callback inside that op's UI Toolkit call can change
        // another child while the op is still open, which is not.
        internal bool IsOwnWrite(HostInstance element, bool removed, bool reordered)
        {
            foreach (var write in s_writing)
            {
                if (write.Element != element) continue;
                if (reordered
                        ? write.From.IsNone && write.Into.IsNone
                        : _host.ParentOf(element) == (removed ? write.From : write.Into))
                {
                    return true;
                }
            }
            return false;
        }

        // An announced change to a hierarchy (RelationalTreeWatch hears them from the panel) that none of these ops is
        // making marks the models of the element and its parent stale. One made inside an op's UI Toolkit call is that
        // op's own, except for a container the op is not writing (NoteDuringOp).
        internal void NoteHierarchyChange(HostInstance element)
        {
            if (s_open > 0)
            {
                NoteDuringOp(element);
                NoteDuringOp(_host.ParentOf(element));
                NoteDuringOp(s_portalOf.TryGetValue(element, out var held) ? held.AsInstance() : default);
                return;
            }
            if (s_portalOf.TryGetValue(element, out var portal) && s_rows.TryGetValue(portal.AsInstance(), out var portals)) portals.Stale = true;
            if (s_rows.TryGetValue(element, out var own)) own.Stale = true;
            var parent = _host.ParentOf(element);
            if (!parent.IsNone && s_rows.TryGetValue(parent, out var rows)) rows.Stale = true;
        }

        // A change announced inside an op's UI Toolkit call to a container the op is not writing is UI Toolkit's own
        // reaction to the op (a composite field moving its input between containers). The op ends with that container
        // compared whole; the op's own containers are settled anyway.
        private void NoteDuringOp(HostInstance container)
        {
            if (!container.IsNone && s_rows.TryGetValue(container, out _) && !s_flight.Contains(container))
            {
                s_nested.Add(container);
            }
        }

        // The element UI Toolkit's own child-list calls on parent write into: parent itself, or the content container
        // it forwards to.
        internal HostInstance ContentOf(HostInstance parent)
        {
            return _host.ContentOf(HostOf(parent));
        }

        private ContainerRows Enter(HostInstance container, int readAt, OwnWrite write = default)
        {
            if (s_open > 0) s_nested.Add(container);
            var rows = Synced(container, readAt);
            s_open++;
            s_flight.Add(container);
            s_writing.Add(write);
            Touch(container);
            return rows;
        }

        private void Exit(HostInstance container)
        {
            s_writing.RemoveAt(s_writing.Count - 1);
            s_flight.RemoveAt(s_flight.Count - 1);
            if (--s_open > 0) return;
            var nestedRan = s_nested.Count > 0;
            Settle(container, nestedRan);
            foreach (var nested in s_nested) Settle(nested, full: true);
            s_nested.Clear();
        }

        // After the outermost op: a model that no longer matches the live list is rebuilt. Where a nested op ran, the
        // lists are compared child for child, since two writes that each moved a child can leave the probes agreeing.
        private void Settle(HostInstance container, bool full)
        {
            if (!s_rows.TryGetValue(container, out var rows) || rows.Pending > 0) return;
            if (full ? Compare(rows, container) == null : Agrees(rows, container, -1)) return;
            Refill(rows, container);
        }

        // The rendered children, the exclusive upper bound of the slot range, from the model of the container's content
        // element, which is built here when the container has children and no model.
        internal int RenderedCount(HostInstance container)
            => SyncedIfAny(ModelledAs(container), -1)?.RenderedCount ?? 0;

        // The slot a physical index of the content element is at, which is how many rendered children stand ahead of it. For
        // an invisible child it is the slot it sits in front of.
        internal int ToLogical(HostInstance container, int physical)
        {
            if (physical <= 0) return 0;
            if (AsPlaced(container) is { } portal) return RowsAhead(portal, physical);
            var content = ContentOf(container);
            var count = CountOf(content);
            return count == 0 ? 0 : Synced(content, Math.Min(physical, count) - 1).ToLogical(physical);
        }

        // How many of a Portal's rows stand ahead of the index in its target, where they stand in the order of their slots.
        private int RowsAhead(PortalContainer portal, int physical)
        {
            if (CountOf(portal.AsInstance()) == 0) return 0;
            var rows = Synced(portal.AsInstance(), -1);
            var low = 0;
            var high = rows.TotalCount;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (PhysicalIndexOf(portal.AsInstance(), rows.ElementAt(middle)) < physical) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        // The index of the child holding the slot. Past the last slot, the index after the last rendered child and the nodes
        // hosted after it (a ring band, a face border) rather than the end of the list, so an append lands ahead of a
        // trailing invisible run, which the filter bounds spacer depends on. An append steps over an element in the back z
        // band, so slot 0 of a parent holding nothing else is after it.
        // An insert at the index puts the new child immediately before the one holding the slot, and so after every
        // invisible child between that and the rendered one ahead of it. One hosted after its rendered child stays beside
        // it; one hosted before its rendered child (a backdrop layer) is left before the new child, which is why
        // BackdropFilterLayer places its layer again at the reconcile boundary.
        //
        // The slot's element is compared with the live child at the index the model gave, so a model that drifted where the
        // cheap probes do not look is rebuilt before the answer is returned.
        internal int ToPhysical(HostInstance container, int logical)
        {
            if (AsPlaced(container) is { } portal)
            {
                return TryGetPhysical(portal.AsInstance(), logical, out var at) ? at : ToPhysical(portal.Destination.AsInstance(), int.MaxValue);
            }
            var content = ContentOf(container);
            if (SyncedIfAny(content, -1) is not { } rows) return 0;
            var physical = rows.ToPhysical(logical);
            if (!AgreesAt(rows, content, physical))
            {
                rows = Rebuilt(rows, content);
                physical = rows.ToPhysical(logical);
            }
            return physical;
        }

        // Whether a rendered child holds the slot, and where. physical is the append index where none does, so a caller that
        // inserts then needs no second call.
        internal bool TryGetPhysical(HostInstance container, int logical, out int physical)
        {
            if (AsPlaced(container) is { } portal)
            {
                physical = RowAt(portal.AsInstance(), Math.Max(logical, 0)) is { IsNone: false } held ? PhysicalIndexOf(portal.AsInstance(), held) : -1;
                if (physical >= 0) return logical >= 0;
                physical = ToPhysical(portal.Destination.AsInstance(), int.MaxValue);
                return false;
            }
            var content = ContentOf(container);
            if (SyncedIfAny(content, -1) is not { } rows)
            {
                physical = 0;
                return false;
            }
            var found = rows.TryGetPhysical(logical, out physical);
            if (!AgreesAt(rows, content, physical))
            {
                rows = Rebuilt(rows, content);
                found = rows.TryGetPhysical(logical, out physical);
            }
            return found;
        }

        // For rows SyncedIfAny just answered with, whose count is the live list's where none is pending.
        private bool AgreesAt(ContainerRows rows, HostInstance content, int physical)
            => s_open > 0 || rows.Pending > 0 || physical >= rows.TotalCount
                || rows.ElementAt(physical) == LiveChild(content, physical);

        private ContainerRows Rebuilt(ContainerRows rows, HostInstance content)
        {
            Refill(rows, content);
            return rows;
        }

        // The index of the child in the container's list, or -1 where it is not one of its children.
        internal int PhysicalIndexOf(HostInstance container, HostInstance element)
            => SyncedIfAny(ContentOf(container), -1)?.PhysicalIndexOf(element) ?? -1;

        // The index of the child in container's own hierarchy list, for a container written through HierarchyInsert,
        // whose model is keyed on container itself where PhysicalIndexOf reads the one its content element holds.
        internal int HierarchyIndexOf(HostInstance container, HostInstance element)
            => SyncedIfAny(container, -1)?.PhysicalIndexOf(element) ?? -1;

        internal bool HoldsRowsOfOthers(HostInstance container)
            => SyncedIfAny(ContentOf(container), -1)?.HoldsRowsOfOthers ?? false;

        // Appends the rendered children at slots [slotStart, end) to into, as OldSlotOccupants reads them.
        internal void Rows(HostInstance container, int slotStart, int end, List<HostInstance> into)
            => SyncedIfAny(ModelledAs(container), -1)?.Rows(slotStart, end, into);

        // The rendered children of the element container puts its rows into, the Portals' rows among them.
        internal void ShownRows(HostInstance container, List<HostInstance> into)
        {
            var content = ContentOf(container);
            if (CountOf(content) > 0) Synced(content, -1).ShownRows(into);
        }

        internal int ShownCount(HostInstance container)
        {
            var content = ContentOf(container);
            return CountOf(content) == 0 ? 0 : Synced(content, -1).ShownCount;
        }

        internal HostInstance LastShownRow(HostInstance container)
        {
            var content = ContentOf(container);
            return CountOf(content) == 0 ? default : Synced(content, -1).LastShownRow;
        }

        internal int ShownIndexOf(HostInstance container, HostInstance row)
        {
            var content = ContentOf(container);
            return CountOf(content) == 0 ? -1 : Synced(content, -1).ShownIndexOf(row);
        }

        // The rendered child holding the slot, or null where none does: what TryGetPhysical finds, read as the element.
        internal HostInstance RowAt(HostInstance container, int logical)
        {
            var content = ModelledAs(container);
            if (SyncedIfAny(content, -1) is not { } rows) return default;
            var found = rows.TryGetPhysical(logical, out var physical);
            if (!AgreesAt(rows, content, physical)) return Rebuilt(rows, content).RowAt(logical);
            return found ? rows.ElementAt(physical) : default;
        }

        // Appends the children at physical indices [start, end) to into, in order.
        internal void PhysicalRange(HostInstance container, int start, int end, List<HostInstance> into)
        {
            var content = ContentOf(container);
            if (CountOf(content) == 0) return;
            // MUTANT_SURVIVES(equivalent, arithmetic): readAt reaches only the probe in Agrees, and past the last child that probe repeats the last-child comparison made before it.
            Synced(content, Math.Min(start, CountOf(content) - 1)).PhysicalRange(start, end, into);
        }

        // Inserts a rendered child where ToPhysical puts a child at the slot.
        internal void InsertAtSlot(HostInstance parent, int slot, HostInstance child)
            => Insert(parent, ToPhysical(parent, slot), child);

        // For a role or class change that writes no child list, which flips what Classify answers for a child that
        // stays where it is: FiberZLayerCoordinator's Hold and Release, and RingOverlay's mode switch.
        internal void Reclassify(HostInstance element)
        {
            var parent = ParentOf(element);
            if (!parent.IsNone && s_rows.TryGetValue(parent, out var rows) && rows.Contains(element))
            {
                rows.Reclassify(element, ClassifyIn(parent, element));
            }
        }

        // The model goes with the element: a container returned to a pool or released keeps no children's rows.
        internal static void Drop(HostInstance container) => s_rows.Remove(container);

        // Every model under root goes: for a control that rebuilds its own containers in a way that writes no child
        // list through here (a TextField changing multiline), where the models would otherwise outlive the structure.
        internal void DropSubtree(HostInstance root)
        {
            Drop(root);
            for (var i = 0; i < _host.Count(root); i++) DropSubtree(_host.At(root, i));
        }

        internal void Insert(HostInstance parent, int index, HostInstance child, RowKind? kind = null)
            => InsertCore(ContentOf(parent), index, child, new Into(HostOf(parent), AsPlaced(parent)), kind);

        // Puts a row a Portal's mount staged into the target, as one of the Portal's rows.
        internal void PlaceStaged(ReconcilePass pass, PortalContainer portal, HostInstance row)
        {
            var target = portal.Destination.AsInstance();
            var content = ContentOf(target);
            var index = PortalRowOrder.IndexOfAStaged(pass, content, ToPhysical(target, int.MaxValue), row);
            pass.Place(row);
            InsertCore(content, index, row, new Into(target, portal));
        }

        internal void Add(HostInstance parent, HostInstance child)
            => Insert(parent, ChildCount(parent), child);

        internal void HierarchyInsert(HostInstance parent, int index, HostInstance child)
            => InsertCore(parent, index, child, new Into(parent, ViaHierarchy: true));

        internal void HierarchyAdd(HostInstance parent, HostInstance child)
            => InsertCore(parent, CountOf(parent), child, new Into(parent, ViaHierarchy: true));

        // The element an insert is called on, and the Portal the row is to be one of.
        private readonly record struct Into(HostInstance Caller, PortalContainer? Portal = null, bool ViaHierarchy = false);

        // UI Toolkit refuses an index past the child count as it stood before it detaches the child, then detaches it
        // and puts it at the index, clamped to the list it has left. The model takes the same two steps.
        // A kind is what a recorded removal just took the child out of the model as (RemoveAtForMove).
        private void InsertCore(HostInstance container, int index, HostInstance child, in Into into, RowKind? kind = null)
        {
            if ((RecordingPass(container, child) ?? HoldingPass(container, child)) is { } pass)
            {
                RecordInsert(pass, container, index, child, into, kind);
                return;
            }
            var left = _host.ParentOf(child);
            // MUTANT_SURVIVES(equivalent, arithmetic): readAt reaches only the probe in Agrees, and past the last child that probe repeats the last-child comparison made before it.
            var rows = Enter(container, Math.Min(index, _host.Count(container) - 1), new(child, left, container));
            try
            {
                if (index >= 0 && index <= (rows.Pending > 0 ? rows.TotalCount : _host.Count(container)))
                {
                    if (!left.IsNone && s_rows.TryGetValue(left, out var leftRows))
                    {
                        leftRows.Remove(child);
                        Touch(left);
                    }
                    index = Math.Min(index, rows.TotalCount);
                    MoveToPortal(null, child, into.Portal, index);
                    rows.Insert(index, child, ClassifyIn(container, child));
                    if (rows.Pending > 0) index = LiveIndexAmongParked(rows, container, index, child);
                }
                _host.Insert(into.ViaHierarchy ? container : into.Caller, index, child, own: into.ViaHierarchy);
            }
            finally
            {
                Exit(container);
            }
            ForgetRemovalThrew(child);
            if (!left.IsNone && left != container) PruneIfEmpty(left);
        }

        // Where the live list takes the child the model holds at the index, which counts what parked passes have yet to
        // write: ahead of the next row none of them places, or at the end.
        private int LiveIndexAmongParked(ContainerRows rows, HostInstance container, int index, HostInstance child)
        {
            var at = _host.Count(container);
            for (var i = index + 1; i < rows.TotalCount; i++)
            {
                var row = rows.ElementAt(i);
                if (_host.ParentOf(row) != container || IsPlacedByAParked(rows, row)) continue;
                at = _host.IndexOf(container, row);
                break;
            }
            // The child leaves the list before it takes the index.
            var left = _host.IndexOf(container, child);
            return left >= 0 && left < at ? at - 1 : at;
        }

        private static bool IsPlacedByAParked(ContainerRows rows, HostInstance row)
        {
            if (rows.ParkedWriters is not { } parked) return false;
            foreach (var writer in parked)
            {
                if (writer.Placed.Contains(row)) return true;
            }
            return false;
        }

        internal void Remove(HostInstance parent, HostInstance child)
        {
            var container = ContentOf(parent);
            if (ApplyingPass(container, child) is { } applying)
            {
                RecordRemoveChild(applying, child);
                return;
            }
            if (HoldingPass(container, child) is { } holding)
            {
                RequireChildOf(container, child);
                RecordRemoveChild(holding, child);
                return;
            }
            var rows = Enter(container, -1, new(child, container));
            try
            {
                if (_host.ParentOf(child) == container)
                {
                    rows.Remove(child);
                    LeavePortal(null, child);
                }
                _host.Remove(HostOf(parent), child);
            }
            catch (Exception exception)
            {
                if (!FileRemovalFailure(child, exception)) throw;
            }
            finally
            {
                Exit(container);
            }
            PruneIfEmpty(container);
        }

        // The removal HostCommitQueue makes of a child the queue's caller names, rather than one at an index:
        // recorded behind the writes recorded so far where a pass is recording through the queue into a
        // container the pass did not create, and made at once otherwise, as Remove makes it.
        internal void RemoveChild(HostInstance parent, HostInstance child)
        {
            var container = ContentOf(parent);
            if (QueuedRemovalPass(container) is { } pass)
            {
                RequireChildOf(container, child);
                RecordRemoveChild(pass, child);
                return;
            }
            Remove(parent, child);
        }

        // As RemoveChild, for every child.
        internal void ClearQueued(HostInstance parent)
        {
            var container = ContentOf(parent);
            if (QueuedRemovalPass(container) is { } pass) RecordClear(pass, container, parent);
            else Clear(parent);
        }

        private ReconcilePass? QueuedRemovalPass(HostInstance container)
            => s_current is { Recording: true, Applying: false } pass && pass.ViaQueue > 0
                && !pass.Created.Contains(container) ? pass : null;

        internal void HierarchyRemove(HostInstance parent, HostInstance child)
        {
            if (ApplyingPass(parent, child) is { } applying)
            {
                RecordRemoveChild(applying, child);
                return;
            }
            if (HoldingPass(parent, child) is { } holding)
            {
                RequireChildOf(parent, child);
                RecordRemoveChild(holding, child);
                return;
            }
            var rows = Enter(parent, -1, new(child, parent));
            try
            {
                if (_host.ParentOf(child) == parent)
                {
                    rows.Remove(child);
                    LeavePortal(null, child);
                }
                _host.Remove(parent, child, own: true);
            }
            catch (Exception exception)
            {
                if (!FileRemovalFailure(child, exception)) throw;
            }
            finally
            {
                Exit(parent);
            }
            PruneIfEmpty(parent);
        }

        internal void RemoveAt(HostInstance parent, int index)
        {
            var container = ContentOf(parent);
            if (ApplyingPass(container, default) is { } applying)
            {
                RecordRemoveAt(applying, container, parent, index);
                return;
            }
            if (HoldingPass(container, default) is { } holding)
            {
                RecordRemoveAt(holding, container, parent, index);
                return;
            }
            var shared = Peek(container);
            if (shared != null && shared.Pending > 0 && index >= 0 && index < shared.TotalCount)
            {
                // The index counts what parked passes have yet to write.
                index = _host.IndexOf(container, shared.ElementAt(index));
                if (index < 0) return;
            }
            var child = index >= 0 && index < _host.Count(container) ? _host.At(container, index) : default;
            var rows = Enter(container, index, !child.IsNone ? new(child, container) : default);
            try
            {
                if (!child.IsNone)
                {
                    rows.Remove(child);
                    LeavePortal(null, child);
                }
                _host.RemoveAt(HostOf(parent), index);
            }
            catch (Exception exception)
            {
                if (child.IsNone || !FileRemovalFailure(child, exception)) throw;
            }
            finally
            {
                Exit(container);
            }
            PruneIfEmpty(container);
        }

        internal void RemoveFromHierarchy(HostInstance child)
        {
            if (ApplyingPass(default, child) is { } applying)
            {
                RecordRemoveChild(applying, child);
                return;
            }
            if (HoldingPass(default, child) is { } holding)
            {
                RecordRemoveChild(holding, child);
                return;
            }
            var parent = _host.ParentOf(child);
            if (parent.IsNone)
            {
                // MUTANT_SURVIVES(equivalent, line removed): this branch runs only where child.hierarchy.parent is null, and RemoveFromHierarchy does nothing without one.
                _host.TakeOut(child);
                return;
            }
            var rows = Enter(parent, -1, new(child, parent));
            try
            {
                rows.Remove(child);
                LeavePortal(null, child);
                _host.TakeOut(child);
            }
            catch (Exception exception)
            {
                if (!FileRemovalFailure(child, exception)) throw;
            }
            finally
            {
                Exit(parent);
            }
            PruneIfEmpty(parent);
        }

        internal void Clear(HostInstance parent)
        {
            var container = ContentOf(parent);
            if ((ApplyingPass(container, default) ?? HoldingPass(container, default)) is { } recording)
            {
                RecordClear(recording, container, parent);
                return;
            }
            if (_host.Count(container) == 0)
            {
                _host.ClearEmpty(parent);
                return;
            }
            var rows = Enter(container, -1);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? first = null;
            try
            {
                rows.Clear();
                // A child at a time, in order, so one whose removal throws leaves the ones after it to be removed.
                for (var left = _host.Count(container); left > 0; left--)
                {
                    var child = _host.At(container, 0);
                    s_writing[s_writing.Count - 1] = new(child, container);
                    LeavePortal(null, child);
                    try
                    {
                        _host.RemoveAt(container, 0, own: true);
                    }
                    catch (Exception exception)
                    {
                        // A throw ahead of the child leaving the list leaves it where the next round would take it again.
                        if (_host.ParentOf(child) == container) throw;
                        if (!FileRemovalFailure(child, exception))
                        {
                            first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                        }
                    }
                }
            }
            finally
            {
                Exit(container);
            }
            PruneIfEmpty(container);
            first?.Throw();
        }

        // ---- Recorded writes ----
        //
        // Inside a pass, an insert, a move or a removal the walk makes through HostCommitQueue into a container the pass
        // did not create updates the model and is recorded; the live list takes it where the pass's FinishPass starts
        // (EndRecording), in the order recorded; a wave records several renders into one pass (FiberWave). A node's
        // patch halves are recorded in the same list (PatchPre and PatchPost, the children's ops between them), and so
        // is the post-children tail of an element patched at once
        // (PatchTail). The readers the walk has moved to the model (ParentOf, ChildCount, ElementAtPhysical and the reads
        // above) answer from it meanwhile, and a container with a recorded write is skipped by the checks that compare the
        // model with the live list. Insert, Remove, RemoveAt, RemoveFromHierarchy, HierarchyRemove and Clear made into such
        // a container, or of a child one holds, are recorded behind them too, and so is one made while they apply.
        // Rearrange changes the live list, and asserts that the pass holds no recorded write for the container, except
        // while it applies.
        //
        // The list, and the parents it leaves pending, belong to the ReconcilePass that recorded them, and s_current is
        // that pass from BeginRecording until EndRecording has applied it. Outside it nothing is recorded: ParentOf
        // answers from the live tree and a write is made at once. The model of a container (s_rows) belongs to the
        // container, and the readers of the model answer from the container's own Pending count, which the pass raises
        // by what it marks and takes off by the same amount where it applies.
        private static ReconcilePass? s_current;

        // Raised around the writes HostCommitQueue makes, which are the ones recorded.
        internal readonly struct QueueWriteScope : IDisposable
        {
            private readonly ReconcilePass? _pass;

            internal QueueWriteScope(ReconcilePass? pass)
            {
                _pass = pass;
                if (pass != null) pass.ViaQueue++;
            }

            public void Dispose()
            {
                if (_pass != null) _pass.ViaQueue--;
            }
        }

        internal static QueueWriteScope QueueWrite() => new(s_current);

        internal static bool IsRecordingViaQueue => s_current is { Recording: true, Applying: false, ViaQueue: > 0 };

        // Whether a pass is recording or its recorded writes are applying, whatever it has recorded.
        internal static bool PassIsOpen => s_current is { Recording: true } or { Applying: true };

        internal static void BeginRecording(ReconcilePass pass)
        {
            UnityEngine.Debug.Assert(s_current == null, "A pass began while another was recording or applying.");
            // MUTANT_SURVIVES(equivalent, line removed): EndRecording clears the set as every pass ends, so it is empty when the next one begins.
            pass.Created.Clear();
            pass.Recording = true;
            // A suspend can give up any pass, so every one records what its discard would take back.
            pass.Discardable = true;
            s_current = pass;
        }

        // Stops recording without applying: the pass keeps what it recorded until Reattach, and writes made in
        // between go to the live list.
        internal void Suspend(ReconcilePass pass)
        {
            UnityEngine.Debug.Assert(s_current == pass, "A pass that is not recording was suspended.");
            foreach (var container in pass.PendingContainers.Keys)
            {
                if (container.Value is PortalContainer) continue;
                if (s_rows.TryGetValue(container, out var rows) && !(rows.ParkedWriters ??= new()).Contains(pass)) rows.ParkedWriters.Add(pass);
                if (!pass.LiveAtThePark.ContainsKey(container)) pass.LiveAtThePark.Add(container, LiveChildren(container));
            }
            pass.Recording = false;
            s_current = null;
        }

        internal static void Reattach(ReconcilePass pass)
        {
            UnityEngine.Debug.Assert(s_current == null, "A pass resumed while another was recording or applying.");
            pass.Recording = true;
            s_current = pass;
        }

        internal static bool IsCreatedByThePass(HostInstance element)
            => !element.IsNone && s_current != null && s_current.Recording && s_current.Created.Contains(element);

        // A container the pass creates takes its children at once.
        internal void MarkCreated(HostInstance element)
        {
            if (s_current is not { Recording: true } pass) return;
            pass.Created.Add(element);
            pass.Created.Add(ContentOf(element));
        }

        // The pass that records a write into the container: one made while the recorded ones apply (a child attaching to
        // the panel places the layer it hosts beside itself) is recorded behind them, since the model already holds the
        // rows still to apply and the live list does not. A recorded teardown is the exception for a container they do
        // not hold, which it writes at once: its VirtualList's rows leave ahead of the recorded removal of the list.
        // Null where the write is made at once.
        private ReconcilePass? RecordingPass(HostInstance container, HostInstance child)
        {
            var pass = s_current;
            if (pass == null) return null;
            if (pass.Applying) return !pass.TearingDown || Holds(pass, container, child) ? pass : null;
            return pass.Recording && pass.ViaQueue > 0
                && (!pass.Created.Contains(container) || pass.PendingParent.ContainsKey(child)) ? pass : null;
        }

        internal int ChildCount(HostInstance container) => CountOf(ContentOf(container));

        // What element.hierarchy.childCount and element.hierarchy[index] answer where nothing is recorded, and what the
        // model holds where a write is: a read of a descendant that builds no model.
        internal int HierarchyCount(HostInstance element)
            => element.IsNone ? 0 : s_rows.TryGetValue(element, out var rows) && rows.Pending > 0 ? rows.TotalCount : _host.Count(element);

        internal HostInstance HierarchyChild(HostInstance element, int index)
            => s_rows.TryGetValue(element, out var rows) && rows.Pending > 0 ? rows.ElementAt(index) : _host.At(element, index);

        internal HostInstance ParentOf(HostInstance element)
        {
            if (element.Value is PortalContainer portal) return portal.Placeholder.AsInstance();
            var pass = s_current;
            if (pass == null) return _host.ParentOf(element);
            return pass.PendingParent.TryGetValue(element, out var parent) ? parent : _host.ParentOf(element);
        }

        // The child at the physical index of the container's model, which is the live list where nothing is recorded.
        internal HostInstance ElementAtPhysical(HostInstance container, int physical)
        {
            var content = ContentOf(container);
            return physical < 0 || physical >= CountOf(content) ? default : Synced(content, physical).ElementAt(physical);
        }

        // Ahead of the first write a span of the pass records into the container (PassSpan).
        private void KeepRows(ReconcilePass pass, HostInstance container)
        {
            if (pass.Span is not { } span || !span.TryKeep(container)) return;
            var pending = pass.PendingContainers.TryGetValue(container, out var marked);
            HostInstance[]? rows = null;
            if (pending && s_rows.TryGetValue(container, out var model))
            {
                rows = new HostInstance[model.TotalCount];
                model.CopyTo(rows);
            }
            span.Keep(container, rows, pending ? marked : null);
        }

        private static void KeepParent(ReconcilePass pass, HostInstance child)
            => pass.Span?.KeepParent(child, pass.PendingParent.TryGetValue(child, out var parent), parent);

        // Ahead of what PutBackRows does, while the pass still has what it recorded: a container read again from its live
        // list has no other record of which of its children other code put there.
        internal void NoteRowsOfOtherCodeIn(ReconcilePass pass, HostInstance container)
        {
            if (s_rows.TryGetValue(container, out var rows)) NoteRowsOfOtherCode(container, rows, pass);
        }

        // Puts back what KeepRows read. A container the pass had recorded nothing into goes back to being read from its
        // live list.
        internal void PutBackRows(ReconcilePass pass, HostInstance container, HostInstance[]? rows, int? marked)
        {
            s_rows.TryGetValue(container, out var model);
            if (model != null) model.Pending += (marked ?? 0) - pass.PendingContainers.GetValueOrDefault(container);
            if (marked is { } count) pass.PendingContainers[container] = count;
            else pass.PendingContainers.Remove(container);
            if (model == null) return;
            if (rows == null)
            {
                ReadAgain(container, pass);
                return;
            }
            model.Clear();
            for (var i = 0; i < rows.Length; i++) model.Insert(i, rows[i], ClassifyIn(container, rows[i]));
        }

        // Fills the model from the live list once more, where the pass that wrote it gives it up, and puts back what other
        // passes have to apply.
        private void ReadAgain(HostInstance container, ReconcilePass givenUp)
        {
            if (!s_rows.TryGetValue(container, out var rows)) return;
            var held = System.Array.Empty<HostInstance>();
            if (rows.Pending > 0)
            {
                held = new HostInstance[rows.TotalCount];
                rows.CopyTo(held);
            }
            rows.Clear();
            Fill(rows, container);
            if (rows.Pending > 0) PutBackWhatOthersRecorded(container, rows, held, givenUp);
            PruneIfEmpty(container);
        }

        // Each row recorded into the container goes ahead of the one of its own list held has behind it, as React inserts a
        // row ahead of its next sibling: past what other code or another root put there, and past what the pass given up
        // moved there. One with none goes to the end, in the order of held.
        private void PutBackWhatOthersRecorded(
            HostInstance container, ContainerRows rows, HostInstance[] held, ReconcilePass givenUp)
        {
            if (rows.ParkedWriters is not { } parked) return;
            var recorded = new HashSet<HostInstance>();
            foreach (var writer in parked)
            {
                if (writer == givenUp) continue;
                foreach (var (row, parent) in writer.PendingParent)
                {
                    if (parent == container) recorded.Add(row);
                    rows.Remove(row);
                }
            }
            var behind = new Dictionary<HostInstance, HostInstance>();
            HostInstance atTheEnd = default;
            for (var i = held.Length - 1; i >= 0; i--)
            {
                var row = held[i];
                var list = PortalOf(row) is { } portal ? portal.AsInstance() : container;
                if (recorded.Contains(row))
                {
                    if (!behind.TryGetValue(list, out var ahead)) (ahead, atTheEnd) = (atTheEnd, row);
                    rows.Insert(!ahead.IsNone ? rows.PhysicalIndexOf(ahead) : rows.ToPhysical(int.MaxValue), row, ClassifyIn(container, row));
                }
                else if (!rows.Contains(row) || IsOfOtherCode(row) || givenUp.Placed.Contains(row)) continue;
                behind[list] = row;
            }
        }

        // The elements the pass created since from whose insert applies nowhere, for a span that is taken back.
        internal void CollectCreatedSince(ReconcilePass pass, int from, HashSet<HostInstance> into)
        {
            for (var i = from; i < pass.Ops.Count; i++)
            {
                var op = pass.Ops[i];
                if (op.Kind == ReconcilePass.OpKind.Insert && _host.ParentOf(op.Child).IsNone) into.Add(op.Child);
            }
        }

        private static void Mark(ReconcilePass pass, HostInstance container, ContainerRows? rows)
        {
            var marked = 0;
            if (rows != null)
            {
                rows.Pending++;
                marked = 1;
            }
            pass.PendingContainers.TryGetValue(container, out var already);
            pass.PendingContainers[container] = already + marked;
        }

        private void RecordInsert(ReconcilePass pass, HostInstance container, int index, HostInstance child,
            in Into into, RowKind? kind)
        {
            var left = ParentOf(child);
            KeepRows(pass, container);
            KeepParent(pass, child);
            var rows = Synced(container, -1);
            var held = false;
            if (index >= 0 && index <= rows.TotalCount)
            {
                if (!left.IsNone)
                {
                    var leftRows = left == container ? rows
                        : _host.Count(left) > 0 || s_rows.TryGetValue(left, out _) ? Synced(left, -1) : null;
                    if (leftRows != null && leftRows.Contains(child))
                    {
                        KeepRows(pass, left);
                        leftRows.Remove(child);
                        Mark(pass, left, leftRows);
                    }
                }
                index = Math.Min(index, rows.TotalCount);
                if (!into.ViaHierarchy) pass.Place(child);
                MoveToPortal(pass, child, into.Portal, index);
                rows.Insert(index, child, kind ?? ClassifyIn(container, child));
                held = true;
            }
            Mark(pass, container, rows);
            if (held) pass.PendingParent[child] = container;
            RecordBehindApplyingRoot(pass);
            pass.Ops.Add(new ReconcilePass.Op
            {
                Container = container, Caller = into.Caller, Child = child, Index = index,
                Kind = ReconcilePass.OpKind.Insert, ViaHierarchy = into.ViaHierarchy,
            });
            Touch(container);
        }

        // Takes a row out of its container at the index the model holds it at, which is found by reference for the reason
        // FiberElementCleaner.RemoveCleaned gives. A recorded removal carries its element as well as that index,
        // so that where an earlier recorded removal threw before its row left, a later one can take its element's
        // live index instead of the recorded one it left one row off.
        internal void RemoveRow(HostInstance parent, HostInstance element)
        {
            var content = ContentOf(parent);
            var at = SyncedIfAny(content, -1)?.PhysicalIndexOf(element) ?? -1;
            if (at < 0) return;
            if (RecordingPass(content, element) is { } pass) RecordRemoveAt(pass, content, parent, at);
            else RemoveAt(parent, at);
        }

        // The removal half of a move HostCommitQueue.Reorder makes. Returns the kind the child was held as where the
        // removal is recorded, which runs no code that could change it before the insertion half; null where it is made
        // at once, since the detach can.
        internal RowKind? RemoveAtForMove(HostInstance parent, int index)
        {
            var container = ContentOf(parent);
            var pass = s_current;
            if (pass != null && (pass.Applying ? !pass.TearingDown || Holds(pass, container, default)
                : pass.Recording && pass.ViaQueue > 0 && !pass.Created.Contains(container)))
            {
                return RecordRemoveAt(pass, container, parent, index);
            }
            RemoveAt(parent, index);
            return null;
        }

        private RowKind? RecordRemoveAt(ReconcilePass pass, HostInstance container, HostInstance caller, int index)
        {
            KeepRows(pass, container);
            var rows = Synced(container, -1);
            HostInstance element = default;
            RowKind? kind = null;
            if (index >= 0 && index < rows.TotalCount)
            {
                (element, kind) = rows.RemoveAt(index);
                LeavePortal(pass, element);
                KeepParent(pass, element);
                pass.PendingParent[element] = default;
            }
            Mark(pass, container, rows);
            RecordBehindApplyingRoot(pass);
            pass.Ops.Add(new ReconcilePass.Op
            {
                Container = container, Caller = HostOf(caller), Child = element, Index = index, Kind = ReconcilePass.OpKind.RemoveAt,
                Fiber = s_removalOwner,
            });
            Touch(container);
            return kind;
        }

        // UI Toolkit refuses a removal of a child that is not the container's, which a recorded one would not.
        private void RequireChildOf(HostInstance container, HostInstance child)
        {
            if (ParentOf(child) != container) throw new ArgumentException("This VisualElement is not my child", nameof(child));
        }

        // The recorded removals apply in the order recorded, so each one takes the row the model holds
        // first: the clear then detaches first to last, as the immediate clear does.
        private void RecordClear(ReconcilePass pass, HostInstance container, HostInstance caller)
        {
            var rows = Synced(container, -1);
            for (var left = rows.TotalCount; left > 0; left--) RecordRemoveAt(pass, container, caller, 0);
        }

        private void RecordRemoveChild(ReconcilePass pass, HostInstance child)
        {
            var container = ParentOf(child);
            if (container.IsNone) return;
            KeepParent(pass, child);
            if (s_rows.TryGetValue(container, out var rows) && rows.Contains(child))
            {
                KeepRows(pass, container);
                rows.Remove(child);
                Mark(pass, container, rows);
                Touch(container);
                LeavePortal(pass, child);
            }
            pass.PendingParent[child] = default;
            RecordBehindApplyingRoot(pass);
            pass.Ops.Add(new ReconcilePass.Op
            {
                Container = container, Child = child, Kind = ReconcilePass.OpKind.RemoveChild,
                Fiber = s_removalOwner,
            });
        }

        // Records the exchange of two children of one container behind the writes recorded so far: the model
        // takes the exchange at once, so a read during the rest of the walk answers the swapped order, and the
        // live list takes it where the recorded writes apply. False where no pass is recording, or where the
        // model does not hold both children, which leaves the caller to exchange them on the live list.
        internal bool RecordSwap(HostInstance parent, HostInstance a, HostInstance b)
        {
            if (s_current is not { Recording: true, Applying: false } pass) return false;
            var rows = Synced(parent, -1);
            var atA = rows.PhysicalIndexOf(a);
            var atB = rows.PhysicalIndexOf(b);
            if (atA < 0 || atB < 0 || atA == atB) return false;
            KeepRows(pass, parent);
            var earlier = atA < atB ? a : b;
            var later = atA < atB ? b : a;
            var earlierIndex = Math.Min(atA, atB);
            var laterIndex = Math.Max(atA, atB);
            rows.Remove(later);
            rows.Insert(earlierIndex, later, ClassifyIn(parent, later));
            rows.Remove(earlier);
            rows.Insert(laterIndex, earlier, ClassifyIn(parent, earlier));
            Mark(pass, parent, rows);
            pass.Ops.Add(new ReconcilePass.Op
            {
                Container = parent, Child = a, Partner = b, Kind = ReconcilePass.OpKind.Swap,
            });
            Touch(parent);
            return true;
        }

        // Records a layout-order realign of parent behind the writes recorded so far: the rebuild reads the
        // live list where it applies, since the writes ahead of it decide the order it must put back. False
        // where no pass is recording, which leaves the caller to rebuild at once.
        internal bool RecordRealign(HostInstance parent)
        {
            if (s_current is not { Recording: true, Applying: false } pass) return false;
            KeepRows(pass, parent);
            Mark(pass, parent, Peek(parent));
            pass.Realigned.Add(parent);
            pass.Ops.Add(new ReconcilePass.Op
            {
                Container = parent, Kind = ReconcilePass.OpKind.Realign,
            });
            Touch(parent);
            return true;
        }

        internal static bool RecordPresence(ComponentFiber? owner, Action write)
        {
            if (s_current is not { Recording: true, Applying: false } pass) return false;
            pass.Ops.Add(new ReconcilePass.Op { Fiber = owner, Write = write, Kind = ReconcilePass.OpKind.Presence });
            return true;
        }

        // Records a write behind the ops recorded so far, to be made where they apply. Only where IsRecording.
        internal static void RecordWrite(Action write)
            => s_current!.Ops.Add(new ReconcilePass.Op { Write = write, Kind = ReconcilePass.OpKind.Write });

        // A write that runs ahead of the ops, and at once where no pass is recording.
        internal static void BeforeTheOps(Action write)
        {
            if (IsRecording) s_current!.BeforeOps.Add(write);
            else write();
        }

        // What the pass has decided about hiding element and not written, or null where it decided nothing.
        internal static bool? HideDecided(HostInstance element)
            => s_current is { Recording: true } pass && pass.HidesDecided.TryGetValue(element, out var hidden) ? hidden : null;

        // An op recorded while the ops of a wave's pass apply belongs to the root whose op is applying.
        private static void RecordBehindApplyingRoot(ReconcilePass pass)
        {
            if (pass.Applying && pass.ApplyingRoot != null && !ReferenceEquals(pass.Segments[^1].Root, pass.ApplyingRoot))
            {
                pass.BeginSegment(pass.ApplyingRoot);
            }
        }

        // Whether a pass is recording writes it has not applied yet.
        internal static bool IsRecording => s_current is { Recording: true, Applying: false };

        // Whether the recorded writes are being applied.
        internal static bool IsApplying => s_current is { Applying: true };

        // Whether a patch of element waits for the pass to end: one made where a pass records, to an element that has a
        // live or a recorded parent. An element with neither is written at once.
        internal bool StagesPatch(HostInstance element)
            => s_current is { Recording: true, Applying: false } && !ParentOf(element).IsNone;

        // Records the first half of a patch behind every op recorded so far, to commit where the recorded ops apply.
        internal static void RecordPatchPre(in RecordedUpdate update) => RecordPatch(ReconcilePass.OpKind.PatchPre, update);

        // Records the second half, behind the ops of the children the walk reconciled between the two.
        internal static void RecordPatchPost(in RecordedUpdate update) => RecordPatch(ReconcilePass.OpKind.PatchPost, update);

        // Records the last part of an update written as the walk ran, behind the ops of everything the walk recorded inside
        // the instance, whose writes it reads.
        internal static void RecordPatchTail(in RecordedUpdate update) => RecordPatch(ReconcilePass.OpKind.PatchTail, update);

        internal static void RecordPatchRows(in RecordedUpdate update) => RecordPatch(ReconcilePass.OpKind.PatchRows, update);

        private static void RecordPatch(ReconcilePass.OpKind kind, in RecordedUpdate update)
        {
            var pass = s_current!;
            pass.Patches.Add(update);
            pass.Ops.Add(new ReconcilePass.Op { Index = pass.Patches.Count - 1, Kind = kind, Fiber = update.Context.FiberStack.Current });
        }

        // The current pass where its recorded ops hold the container, the child or the live parent of the child; null
        // where they do not or it is applying them. A writer that finds it records its write behind those ops, which the
        // live list has not taken yet.
        private ReconcilePass? HoldingPass(HostInstance container, HostInstance child)
        {
            var pass = s_current;
            if (pass == null || pass.Ops.Count == 0 || pass.Applying) return null;
            return Holds(pass, container, child) ? pass : null;
        }

        private bool Holds(ReconcilePass pass, HostInstance container, HostInstance child)
            => (!container.IsNone && pass.PendingContainers.ContainsKey(container))
                || (!child.IsNone && (pass.PendingParent.ContainsKey(child)
                    || (_host.ParentOf(child) is { IsNone: false } live && pass.PendingContainers.ContainsKey(live))));

        private ReconcilePass? ApplyingPass(HostInstance container, HostInstance child)
            => s_current is { Applying: true } pass && (!pass.TearingDown || Holds(pass, container, child)) ? pass : null;

        // Marks the writes made until the scope closes as a recorded teardown's.
        internal readonly struct TeardownScope : IDisposable
        {
            private readonly ReconcilePass? _pass;
            private readonly bool _enclosing;

            internal TeardownScope(ReconcilePass? pass)
            {
                _pass = pass;
                _enclosing = pass is { TearingDown: true };
                if (pass != null) pass.TearingDown = true;
            }

            public void Dispose()
            {
                if (_pass != null) _pass.TearingDown = _enclosing;
            }
        }

        internal static TeardownScope TearingDown() => new(s_current);

        // Moves a row of the model to the index, ahead of the apply. One the pass places itself goes there with its insert;
        // for any other a move is recorded.
        internal void MoveInModel(ReconcilePass pass, HostInstance container, HostInstance row, int index)
        {
            var rows = Synced(container, -1);
            var from = rows.PhysicalIndexOf(row);
            var (_, kind) = rows.RemoveAt(from);
            if (from < index) index--;
            rows.Insert(index, row, kind);
            pass.PlacedAhead.Add(container);
            pass.Shifted.Add(container);
            if (!pass.Place(row)) return;
            RecordMove(ReconcilePass.OpKind.RemoveAt, from);
            RecordMove(ReconcilePass.OpKind.Insert, index);

            void RecordMove(ReconcilePass.OpKind write, int at)
            {
                Mark(pass, container, rows);
                pass.Ops.Add(new ReconcilePass.Op
                    { Container = container, Caller = container, Child = row, Kind = write, Index = at });
            }
        }

        // Puts the recorded writes on the live lists in the order they were made. An op that throws
        // does not stop the ones behind it: the walk has moved on from each of them, so the live tree has to take every
        // one. The first exception FileFailure does not file is rethrown once they have. The held patches due at this
        // pass (ReconcilePass.Released) apply ahead of its ops, which HeldPatches' order rests on.
        private void Apply(ReconcilePass pass)
        {
            pass.Applying = true;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? first = null;
            var segment = -1;
            try
            {
                for (var i = 0; i < pass.BeforeOps.Count; i++)
                {
                    try
                    {
                        pass.BeforeOps[i]();
                    }
                    catch (Exception exception)
                    {
                        first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                    }
                }
                ApplyReleased(pass, ref first);
                for (var i = 0; i < pass.Ops.Count; i++)
                {
                    while (segment + 1 < pass.Segments.Count && pass.Segments[segment + 1].FirstOp <= i) segment++;
                    pass.ApplyingRoot = segment >= 0 ? pass.Segments[segment].Root : null;
                    pass.Meets = 2 * (pass.Applied + i) + 1;
                    pass.ApplyingAt = i;
                    for (var ahead = pass.Ops[i].Ahead; ahead != null; ahead = ahead.Next) ApplyAhead(pass, ahead, i, ref first);
                    if (IsMove(pass, i, i + 1))
                    {
                        i = ApplyMoves(pass, i, segment + 1 < pass.Segments.Count ? pass.Segments[segment + 1].FirstOp : pass.Ops.Count, ref first);
                        continue;
                    }
                    var op = pass.Ops[i];
                    try
                    {
                        PlaceWhatIsAheadOf(pass, op, i, ref first);
                        ApplyOp(pass, op, i);
                    }
                    catch (Exception exception)
                    {
                        if (!FileOpFailure(pass, op, exception))
                        {
                            first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                        }
                    }
                }
            }
            finally
            {
                SettlePortals(pass);
                Forget(pass);
            }
            first?.Throw();
        }

        // True while a walk's writes outside the ops have to be taken back if the pass is discarded.
        internal static bool Undoable => UndoablePass != null;

        internal static ReconcilePass? UndoablePass
            => s_current is { Recording: true, Applying: false, Discardable: true, Discarding: false } pass ? pass : null;

        internal static void OnDiscard(Action undo) => s_current!.Undo.Add(new UndoStep(undo));

        // For an object the walk changes in place: checkpoint reads it and returns what puts it back, and is asked once
        // a pass.
        internal static void KeepForDiscard<T>(T state, Func<T, Action> checkpoint) where T : class
        {
            if (UndoablePass is { } pass && pass.Kept.Add(state)) pass.Undo.Add(new UndoStep(checkpoint(state)));
        }

        // Lets go of what the pass recorded, applied or not.
        private void Forget(ReconcilePass pass)
        {
            pass.Applying = false;
            // MUTANT_SURVIVES(equivalent, line removed): what is thrown then takes the last op's place, 2g - 1, for
            // the 2g behind it. Ops are odd and elements even, so the only places it can now tie or pass are that
            // op's, whose captures were held first, and an element's at 2g, whose failure is held as the wave routes,
            // after it: it keeps its order against both.
            pass.Meets = ReconcilePass.NoPlace;
            pass.Applied += pass.Ops.Count;
            pass.Released.Clear();
            // MUTANT_SURVIVES(equivalent, line removed): ApplyingRoot is read only while Applying is set, and Apply
            // writes it ahead of each op; the reset lets go of the fiber.
            pass.ApplyingRoot = null;
            pass.Segments.Clear();
            pass.SegmentsOutOfOrder = false;
            pass.Owners.Clear();
            pass.Ops.Clear();
            pass.BeforeOps.Clear();
            pass.ForgetUndo();
            pass.Mounted.Clear();
            pass.Unfinished.Clear();
            pass.Kept.Clear();
            pass.HidesDecided.Clear();
            pass.ForgetLogs();
            pass.Discardable = false;
            pass.Patches.Clear();
            pass.Teardowns.Clear();
            pass.PendingParent.Clear();
            pass.Shifted.Clear();
            pass.RemovalSkew = 0;
            pass.PlacedAhead.Clear();
            pass.LiveAtThePark.Clear();
            pass.Turns.Clear();
            pass.LastObserver = null;
            pass.Anchors.Clear();
            pass.Removals = null;
            pass.Realigned.Clear();
            foreach (var (container, marked) in pass.PendingContainers)
            {
                if (!s_rows.TryGetValue(container, out var rows)) continue;
                rows.Pending = Math.Max(0, rows.Pending - marked);
                rows.ParkedWriters?.Remove(pass);
                // What they recorded counts rows of this pass, or came ahead of its writes to the live list.
                if (rows.ParkedWriters == null) continue;
                foreach (var writer in rows.ParkedWriters) FindRowsByElement(writer, container);
            }
            foreach (var container in pass.PendingContainers.Keys)
            {
                Touch(container);
                PruneIfEmpty(container);
            }
            pass.PendingContainers.Clear();
            foreach (var nested in s_nested) Settle(nested, full: true);
            s_nested.Clear();
        }

        // Ends a suspended pass without applying it: the live lists stay as the last commit left them, and the models
        // of the containers it wrote are dropped to be read from them again. Returns the elements the pass created
        // that no live list holds.
        internal HashSet<HostInstance> Abandon(ReconcilePass pass)
        {
            var created = new HashSet<HostInstance>();
            foreach (var op in pass.Ops)
            {
                if (op.Kind == ReconcilePass.OpKind.Insert && _host.ParentOf(op.Child).IsNone) created.Add(op.Child);
            }
            foreach (var element in pass.Unfinished)
            {
                if (_host.ParentOf(element).IsNone) created.Add(element);
            }
            var written = new List<HostInstance>(pass.PendingContainers.Keys);
            try
            {
                foreach (var container in written) NoteRowsOfOtherCodeIn(pass, container);
                Forget(pass);
                foreach (var container in written) ReadAgain(container, pass);
            }
            finally
            {
                pass.Recording = false;
                pass.Created.Clear();
                pass.ForgetPlaced();
                pass.ReleaseAnchors();
                s_current = null;
            }
            return created;
        }

        private bool FileOpFailure(ReconcilePass pass, ReconcilePass.Op op, Exception exception)
        {
            var removed = op.Kind is ReconcilePass.OpKind.RemoveAt or ReconcilePass.OpKind.RemoveChild ? op.Child : default;
            if (!removed.IsNone)
            {
                NoteRemovalThrew(removed);
                if (!op.Container.IsNone && _host.ParentOf(removed) == op.Container) pass.Shifted.Add(op.Container);
            }
            var added = op.Kind == ReconcilePass.OpKind.Insert ? op.Child : default;
            var owned = !removed.IsNone || op.Kind == ReconcilePass.OpKind.Presence;
            return FileFailure(pass, added, owned ? op.Fiber : null, exception);
        }

        private void ApplyReleased(ReconcilePass pass,
            ref System.Runtime.ExceptionServices.ExceptionDispatchInfo? first)
        {
            pass.Meets = 2 * pass.Applied;
            foreach (var (kind, update, holder, owner) in pass.Released)
            {
                pass.ApplyingRoot = pass.Segments.Count > 0 ? holder : null;
                HeldPatches.Commit(kind, update, owner ?? holder, ref first);
            }
        }

        // Files the failure of a removal recorded with an owner under it (FileUnderTheOwner), that of an
        // insert of an element a wave created under the component that rendered it, for the wave
        // to route (ReconcilePass.Failures), its search starting where React's commit starts a placement's
        // (ComponentBoundarySearch.PlacementSearchStart), at the place the element's walk ended at, and that of any other
        // op as FileUnderTheRun files it, at the op's place.
        private static bool FileFailure(ReconcilePass pass, HostInstance added, ComponentFiber? removedFrom,
            Exception exception)
        {
            if (removedFrom != null) return FileUnderTheOwner(removedFrom, exception);
            if (!added.IsNone)
            {
                if (pass.Owners.TryGetValue(added, out var rendered))
                {
                    pass.Fail(ComponentBoundarySearch.PlacementSearchStart(rendered.Owner, rendered.Portal), rendered.Owner,
                        exception, added.Value as VisualElement, rendered.Place);
                    return true;
                }
            }
            return FileUnderTheRun(pass, pass.ApplyingRoot, added, exception);
        }

        // With root, the root of the run of a wave's pass the failure belongs to, keeps it for the wave to route
        // (ReconcilePass.Failures) at the place the pass meets now. Without one, it goes to the fiber whose unmount the pass
        // reconciles, which takes it where that is the root MountedTree.Dispose is unmounting (CommitErrors.Capture
        // declines a fiber whose unmount has cleared IsMounted otherwise), as React's root.unmount() captures what a
        // removal throws at the root. False where nothing takes it.
        internal static bool FileUnderTheRun(ReconcilePass pass, ComponentFiber? root, HostInstance element,
            Exception exception)
        {
            if (root == null)
            {
                return pass.UnmountingFiber != null && CommitErrors.Capture(pass.UnmountingFiber, null, exception);
            }
            pass.Fail(root, root, exception, element.Value as VisualElement, pass.PlaceNow);
            return true;
        }

        // What removing a row of owner's output threw (RemovalOwner), captured from owner, as React captures
        // what a deletion throws from the nearest mounted ancestor of the deleted child (ComponentBoundarySearch.CaptureAt).
        // Captured at once rather than filed for a wave to route (ReconcilePass.Failures), which nothing does outside a
        // wave.
        internal static bool FileUnderTheOwner(ComponentFiber owner, Exception exception)
        {
            ComponentBoundarySearch.CaptureAt(owner, owner, exception);
            return true;
        }

        // What a removal made at once threw, filed as the current pass files a failed op (FileFailure), with the
        // element noted as one whose removal threw. Filed under the removal's owner whether or not a pass is open, so a
        // V.VirtualList range rendered outside one files it too. False where nothing takes it, which leaves the caller
        // to rethrow.
        private bool FileRemovalFailure(HostInstance element, Exception exception)
        {
            NoteRemovalThrew(element);
            if (s_removalOwner is { } owner) return FileUnderTheOwner(owner, exception);
            var pass = s_current;
            return pass != null && FileUnderTheRun(pass, RunRootOf(pass), default, exception);
        }

        // The component whose output holds the rows a removal takes, while the removal is made or recorded and while the
        // deletion that decided it cleans them up (RemovalOwnerScope): what the removal throws is captured from it
        // (FileUnderTheOwner). Null where no reconcile names one, which leaves the failure to FileUnderTheRun. Held
        // here rather than on a pass, which a removal outside every pass has none of.
        private static ComponentFiber? s_removalOwner;

        internal static ComponentFiber? RemovalOwner => s_removalOwner;

        // Names the component whose output holds the rows removed while it is open (RemovalOwner), and puts back the one
        // an enclosing removal named as it closes.
        internal readonly struct RemovalOwnerScope : IDisposable
        {
            private readonly ComponentFiber? _enclosing;

            internal RemovalOwnerScope(ComponentFiber? owner)
            {
                _enclosing = s_removalOwner;
                s_removalOwner = owner;
            }

            public void Dispose() => s_removalOwner = _enclosing;
        }

        // The elements a removal of which threw, which FiberElementCleaner's pool returns and z-* release read, until
        // an insert puts one in a tree again.
        private static readonly InstanceTable<object> s_removalThrew = new();
        private static readonly object s_threw = new();
        private static bool s_anyRemovalThrew;

        private static void NoteRemovalThrew(HostInstance element)
        {
            s_anyRemovalThrew = true;
            s_removalThrew.AddOrUpdate(element, s_threw);
        }

        private static void ForgetRemovalThrew(HostInstance element)
        {
            // MUTANT_SURVIVES(equivalent, guard removed): until a note is made, Remove finds nothing to remove.
            if (s_anyRemovalThrew) s_removalThrew.Remove(element);
        }

        internal static bool RemovalThrew(HostInstance element) => s_removalThrew.TryGetValue(element, out _);

        // Whether the removal of element, or of an element above it, threw.
        internal bool RemovalThrewAbove(HostInstance element)
        {
            for (HostInstance at = element; !at.IsNone; at = _host.ParentOf(at))
            {
                if (RemovalThrew(at)) return true;
            }
            return false;
        }

        // The root of the run a removal decided now belongs to, as Apply reads runs: that of the op the pass is applying,
        // and otherwise that of the op it would record next. Null where no wave owns the pass.
        internal static ComponentFiber? RunRootOf(ReconcilePass pass)
        {
            if (pass.Applying) return pass.ApplyingRoot;
            return pass.Segments.Count > 0 ? pass.Segments[^1].Root : null;
        }

        // Records where a turn begins among the ops, for the teardowns attached to the anchor to run at (RecordTeardown).
        // Null where no pass is recording, which needs none. fiber is the one whose turn it is, null for the turn of
        // anything else, and container the element whose children it begins the walk of, where it does.
        internal static TurnAnchor? RecordTurnBegin(ComponentFiber? fiber = null, HostInstance container = default)
        {
            if (s_current is not { Recording: true, Applying: false } pass) return null;
            var anchor = pass.RentAnchor();
            anchor.BeginIndex = pass.Ops.Count;
            pass.Ops.Add(new ReconcilePass.Op
            {
                Container = container, Anchor = anchor, Fiber = fiber, Unit = pass.Around, Kind = ReconcilePass.OpKind.FiberBegin,
            });
            return anchor;
        }

        // Records where a fiber's turn ends among the ops, behind everything its walk recorded, for a pass whose wave runs
        // turn ends to run its insertion effects and layout cleanups at (FiberEffects.RunTurnEnd). Where no pass is recording
        // the walk's writes have been made, so its turn is now.
        internal static void RecordTurnEnd(ComponentFiber fiber)
        {
            if (!FiberEffects.HasTurnEndWork(fiber) && !FiberEffects.HoldsACleanup(fiber.PendingEffects)) return;
            if (s_current is not { Recording: true, Applying: false } pass)
            {
                FiberEffects.ReachTurn(fiber);
                return;
            }
            pass.Ops.Add(new ReconcilePass.Op { Fiber = fiber, Unit = pass.Around, Kind = ReconcilePass.OpKind.FiberEnd });
        }

        // Where a span of the walk whose turn ends HoldTurnEndsSince may take back starts.
        internal static int OpsRecorded => IsRecording ? s_current!.Ops.Count : 0;

        // Takes back the turn ends recorded since from, of the components of a primary that turned out to suspend: their
        // effects wait for the reveal.
        internal static void HoldTurnEndsSince(int from)
        {
            if (!IsRecording) return;
            var ops = s_current!.Ops;
            for (var i = from; i < ops.Count; i++)
            {
                if (ops[i].Kind == ReconcilePass.OpKind.FiberEnd) ops[i] = new ReconcilePass.Op { Kind = ReconcilePass.OpKind.Held, Ahead = ops[i].Ahead };
            }
        }

        // Records the detach of the ref the element's queued setup replaces, where the walk has reconciled the element's
        // children, for a pass whose wave runs turn ends to run there (ReconcilerContext.DetachReplacedRefAtItsTurn).
        internal static void RecordRefDetach(HostInstance element, ComponentFiber owner)
        {
            if (s_current is not { Recording: true, Applying: false } pass) return;
            pass.Ops.Add(new ReconcilePass.Op { Child = element, Fiber = owner, Unit = pass.Around, Kind = ReconcilePass.OpKind.RefDetach });
        }

        // Queues a teardown to run at its turn: where the anchor's op applies, after the teardowns attached to it
        // before, and one with no anchor runs behind the writes recorded so far. False where no pass is recording or its
        // recorded writes are applying, which leaves the caller to run it.
        internal static bool RecordTeardown(in TurnTeardown teardown, TurnAnchor? anchor)
        {
            if (s_current is not { Recording: true, Applying: false } pass) return false;
            if (anchor != null)
            {
                anchor.Teardowns.Add(teardown);
                return true;
            }
            pass.Teardowns.Add(teardown);
            pass.Ops.Add(new ReconcilePass.Op { Index = pass.Teardowns.Count - 1, Kind = ReconcilePass.OpKind.Teardown });
            return true;
        }

        // The place of the next op the pass records, which RecordTeardownAt takes; NoPlace where no pass is recording.
        internal static long PlaceOfTheNextOp
            => s_current is { Recording: true, Applying: false } pass ? pass.Applied + pass.Ops.Count : ReconcilePass.NoPlace;

        // Queues a teardown of a row of container to run ahead of the op recorded at place, or behind the ops recorded so
        // far where none is. Only where IsRecording. A walk that began at the same op and ended earlier is one inside
        // container's, whose teardowns follow container's.
        internal static void RecordTeardownAt(in TurnTeardown teardown, HostInstance container, long place)
        {
            var pass = s_current!;
            var at = place - pass.Applied;
            if (at < 0 || at >= pass.Ops.Count)
            {
                RecordTeardown(teardown, null);
                return;
            }
            var op = pass.Ops[(int)at];
            var ahead = op.Ahead;
            while (ahead != null && ahead.Container != container) ahead = ahead.Next;
            if (ahead == null)
            {
                ahead = pass.RentAnchor();
                ahead.Container = container;
                ahead.Unit = pass.Around;
                ahead.Next = op.Ahead;
                op.Ahead = ahead;
                pass.Ops[(int)at] = op;
            }
            ahead.Teardowns.Add(teardown);
        }

        // Records where the children of a Portal mounted in the walk end, for the pass to place what is left of them there.
        internal static void RecordPortalEnd(HostInstance placeholder, ComponentFiber? owner)
        {
            if (owner == null || s_current is not { Recording: true, Applying: false } pass) return;
            pass.Ops.Add(new ReconcilePass.Op { Child = placeholder, Fiber = owner, Kind = ReconcilePass.OpKind.PortalEnd });
        }

        private void ApplyAhead(ReconcilePass pass, TurnAnchor ahead, int at,
            ref System.Runtime.ExceptionServices.ExceptionDispatchInfo? first)
        {
            try
            {
                if (pass.RunsTurnEnds) pass.Turns.PlaceAheadOfAWalkOf(ahead.Container!, ahead.Unit, ref first);
                PlaceRelocatedDue(pass, at);
                ApplyAnchor(ahead);
            }
            catch (Exception exception)
            {
                if (!FileUnderTheRun(pass, pass.ApplyingRoot, default, exception))
                {
                    first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                }
            }
        }

        // Runs what was attached to the anchor, each of them whether the one before it threw.
        private static void ApplyAnchor(TurnAnchor anchor)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? first = null;
            for (var i = 0; i < anchor.Teardowns.Count; i++)
            {
                try
                {
                    anchor.Teardowns[i].Run();
                }
                catch (Exception exception)
                {
                    first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                }
            }
            first?.Throw();
        }

        private void ApplyOp(ReconcilePass pass, ReconcilePass.Op op, int at)
        {
            if (op.Kind == ReconcilePass.OpKind.Teardown)
            {
                pass.Teardowns[op.Index].Run();
                return;
            }
            if (op.Kind == ReconcilePass.OpKind.FiberBegin)
            {
                ApplyAnchor(op.Anchor!);
                return;
            }
            if (op.Kind == ReconcilePass.OpKind.FiberEnd)
            {
                FiberEffects.ReachTurn(op.Fiber!);
                if (pass.RunsTurnEnds) FiberEffects.RunTurnEnd(op.Fiber!);
                return;
            }
            if (op.Kind == ReconcilePass.OpKind.PortalEnd)
            {
                if (pass.RunsTurnEnds && at < LastObserver(pass)) op.Fiber!.Reconciler?.Context.Root!.PlaceAtTheEndOf(op.Child);
                return;
            }
            if (op.Kind == ReconcilePass.OpKind.RefDetach)
            {
                if (pass.RunsTurnEnds) op.Fiber!.Reconciler?.Context.DetachReplacedRefAtItsTurn(op.Child, op.Fiber);
                return;
            }
            if (op.Kind == ReconcilePass.OpKind.Swap)
            {
                ApplySwap(op.Container, op.Child, op.Partner);
                return;
            }
            if (op.Kind == ReconcilePass.OpKind.Realign)
            {
                _host.Realign(op.Container);
                return;
            }
            if (op.Kind == ReconcilePass.OpKind.Held) return;
            if (op.Kind is ReconcilePass.OpKind.Presence or ReconcilePass.OpKind.Write)
            {
                op.Write!();
                return;
            }
            if (ReconcilePass.IsPatch(op.Kind))
            {
                pass.Patches[op.Index].Commit(op.Kind);
                return;
            }
            WriteLive(pass, op);
        }

        private void WriteLive(ReconcilePass pass, ReconcilePass.Op op)
        {
            RealignWhereShifted(pass, op.Container);
            var insert = op.Kind == ReconcilePass.OpKind.Insert;
            var index = op.Index;
            if (insert && pass.PlacedAhead.Contains(op.Container)) index = AnchorsFor(pass, op.Container).IndexFor(op.Child);
            s_open++;
            s_flight.Add(op.Container);
            s_writing.Add(new(op.Child, _host.ParentOf(op.Child), insert ? op.Container : default));
            try
            {
                if (op.Kind == ReconcilePass.OpKind.RemoveChild) _host.TakeOut(op.Child);
                else if (op.Kind == ReconcilePass.OpKind.RemoveAt)
                {
                    if (LiveIndex(pass, op) is >= 0 and var at) _host.RemoveAt(op.Caller, at);
                }
                else _host.Insert(op.ViaHierarchy ? op.Container : op.Caller, index, op.Child, own: op.ViaHierarchy);
            }
            finally
            {
                s_writing.RemoveAt(s_writing.Count - 1);
                s_flight.RemoveAt(s_flight.Count - 1);
                s_open--;
            }
            pass.Anchors.TryGetValue(op.Container, out var anchors);
            if (!insert)
            {
                if (!op.Child.IsNone) anchors?.Left(op.Child);
                return;
            }
            pass.Turns.Unplaced.Remove(op.Child);
            anchors?.Placed(op.Child);
            ForgetRemovalThrew(op.Child);
        }

        // A row goes in and out of the layout list by its index in the child list, which a Realign still to apply puts in
        // the child list's order.
        private void RealignWhereShifted(ReconcilePass pass, HostInstance container)
        {
            if (pass.Shifted.Contains(container) && pass.Realigned.Remove(container)) _host.Realign(container);
        }

        // Whether the insertion puts a row back into the live container the removal takes it out of, with nothing to run
        // between the two.
        internal bool IsMove(ReconcilePass pass, int removal, int insertion)
        {
            if (insertion >= pass.Ops.Count) return false;
            var from = pass.Ops[removal];
            if (from.Kind != ReconcilePass.OpKind.RemoveAt) return false;
            var into = pass.Ops[insertion];
            return into.Kind == ReconcilePass.OpKind.Insert && into.Ahead == null
                && !from.Child.IsNone && from.Child == into.Child && from.Container == into.Container
                && _host.ParentOf(from.Child) == into.Container;
        }

        private void Move(ReconcilePass pass, in ReconcilePass.Op from, in ReconcilePass.Op into)
        {
            var (container, row) = (into.Container, into.Child);
            RealignWhereShifted(pass, container);
            var at = LiveIndex(pass, from);
            if (pass.Anchors.TryGetValue(container, out var anchors)) anchors.Left(row);
            var index = into.Index;
            if (pass.PlacedAhead.Contains(container))
            {
                anchors = AnchorsFor(pass, container);
                index = anchors.IndexFor(row);
                // Read with the row still among the others, where the recorded index counts them without it.
                if (index > at) index--;
            }
            if (index != at)
            {
                s_open++;
                s_flight.Add(container);
                s_writing.Add(new(row, container, container));
                try
                {
                    _host.Move(container, at, index);
                }
                finally
                {
                    s_writing.RemoveAt(s_writing.Count - 1);
                    s_flight.RemoveAt(s_flight.Count - 1);
                    s_open--;
                }
            }
            NoteMoved(pass, anchors, row);
        }

        private void NoteMoved(ReconcilePass pass, PlacementAnchors? anchors, HostInstance row)
        {
            pass.Turns.Unplaced.Remove(row);
            anchors?.Placed(row);
            ForgetRemovalThrew(row);
            _host.Moved(row);
        }

        // Applies the moves recorded back to back from first on, and returns the last op it took.
        private int ApplyMoves(ReconcilePass pass, int first, int end,
            ref System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure)
        {
            var container = pass.Ops[first].Container;
            var last = first + 1;
            while (last + 2 < end && pass.Ops[last + 1].Container == container && pass.Ops[last + 1].Ahead == null
                && IsMove(pass, last + 1, last + 2)) last += 2;
            try
            {
                if (_host.Arranges(container, (last - first + 1) / 2) && ArrangeMoves(pass, container, first, last)) return last;
            }
            catch (Exception exception)
            {
                ReadAgainWhereTheMoveThrew(container);
                if (!FileOpFailure(pass, pass.Ops[first], exception))
                {
                    failure ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                }
                return last;
            }
            for (var i = first; i < last; i += 2)
            {
                pass.ApplyingAt = i + 1;
                pass.Meets = 2 * (pass.Applied + i + 1) + 1;
                MoveOrFile(pass, i, i + 1, ref failure);
            }
            return last;
        }

        private void MoveOrFile(ReconcilePass pass, int removal, int insertion,
            ref System.Runtime.ExceptionServices.ExceptionDispatchInfo? first)
        {
            try
            {
                Move(pass, pass.Ops[removal], pass.Ops[insertion]);
            }
            catch (Exception exception)
            {
                ReadAgainWhereTheMoveThrew(pass.Ops[insertion].Container);
                if (!FileOpFailure(pass, pass.Ops[removal], exception))
                {
                    first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                }
            }
        }

        // A row whose move threw can stand where it was, and the model holds it where the move was to put it.
        private void ReadAgainWhereTheMoveThrew(HostInstance container)
        {
            if (s_rows.TryGetValue(container, out var rows)) rows.Stale = true;
        }

        // False where the recorded indices are not the live list's, with nothing written.
        private bool ArrangeMoves(ReconcilePass pass, HostInstance container, int first, int last)
        {
            if (pass.PlacedAhead.Contains(container) || pass.Shifted.Contains(container)) return false;
            var order = new List<HostInstance>();
            for (var i = 0; i < _host.Count(container); i++) order.Add(_host.At(container, i));
            for (var i = first; i < last; i += 2)
            {
                var (at, index) = (pass.Ops[i].Index, pass.Ops[i + 1].Index);
                if (at >= order.Count || order[at] != pass.Ops[i].Child || index >= order.Count) return false;
                order.RemoveAt(at);
                order.Insert(index, pass.Ops[i].Child);
            }
            s_open++;
            s_flight.Add(container);
            s_writing.Add(new(container));
            try
            {
                _host.Arrange(container, order);
            }
            finally
            {
                s_writing.RemoveAt(s_writing.Count - 1);
                s_flight.RemoveAt(s_flight.Count - 1);
                s_open--;
            }
            pass.Anchors.TryGetValue(container, out var anchors);
            for (var i = first; i < last; i += 2) NoteMoved(pass, anchors, pass.Ops[i].Child);
            return true;
        }

        internal PlacementAnchors AnchorsFor(ReconcilePass pass, HostInstance container)
        {
            if (!pass.Anchors.TryGetValue(container, out var anchors))
            {
                pass.Turns.Plan();
                anchors = new PlacementAnchors(_host, container, Synced(container, -1), pass.Turns.Unplaced);
                pass.Anchors[container] = anchors;
            }
            return anchors;
        }

        private void PlaceWhatIsAheadOf(ReconcilePass pass, in ReconcilePass.Op op, int at,
            ref System.Runtime.ExceptionServices.ExceptionDispatchInfo? first)
        {
            if (!Observes(op)) return;
            if (pass.RunsTurnEnds) pass.Turns.PlaceAheadOf(op, ref first);
            PlaceRelocatedDue(pass, at);
        }

        // Puts the z-* elements the ops ahead of this one placed the placeholders of into their parents.
        private void PlaceRelocatedDue(ReconcilePass pass, int at)
        {
            if (!pass.RunsTurnEnds || pass.ApplyingRoot?.Reconciler?.Context is not { PendingPortalMounts: { Count: > 0 } } ctx) return;
            ctx.Root!.PlaceRelocatedAheadOf(2 * (pass.Applied + at) + 1);
        }

        // The last op here that runs effects, cleanups, a ref's detach or a presence's write. A placement behind it keeps
        // the inserts' recorded places. A patch is not counted: one recorded ahead of those inserts applies without the rows.
        private static int LastObserver(ReconcilePass pass)
        {
            if (pass.LastObserver is { } known) return known;
            var last = pass.Ops.Count - 1;
            while (last >= 0 && !Observes(pass.Ops[last])) last--;
            pass.LastObserver = last;
            return last;
        }

        // Whether an op recorded from first on has the rows due ahead of its turn placed there (TurnPlacements.PlaceAheadOf).
        internal static bool PlacesRowsAhead(ReconcilePass pass, int first)
        {
            for (var i = first <= pass.Ops.Count ? first : 0; i < pass.Ops.Count; i++)
            {
                var op = pass.Ops[i];
                if (op.Kind is not (ReconcilePass.OpKind.Teardown or ReconcilePass.OpKind.Presence) && Observes(op)) return true;
            }
            return false;
        }

        private static bool Observes(ReconcilePass.Op op)
            => op.Kind is ReconcilePass.OpKind.RefDetach or ReconcilePass.OpKind.Teardown or ReconcilePass.OpKind.Presence
                || (op.Kind == ReconcilePass.OpKind.FiberEnd && FiberEffects.HasTurnEndWork(op.Fiber!))
                || (op.Kind == ReconcilePass.OpKind.FiberBegin && op.Anchor!.Teardowns.Count > 0)
                || op.Ahead != null;

        // Applies an op ahead of its place. Every later insert into the container then takes its place from the model
        // (PlacementAnchors) and every later removal by index from its element (LiveIndex), since the recorded indices
        // counted the ops in the order recorded.
        internal void WriteOutOfOrder(ReconcilePass pass, int i,
            ref System.Runtime.ExceptionServices.ExceptionDispatchInfo? first)
        {
            var meets = pass.Meets;
            pass.Meets = 2 * (pass.Applied + i) + 1;
            try
            {
                WriteAhead(pass, i);
            }
            catch (Exception exception)
            {
                if (!FileOpFailure(pass, pass.Ops[i], exception))
                {
                    first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                }
            }
            finally
            {
                pass.Meets = meets;
            }
            HoldBack(pass, i);
        }

        // As WriteOutOfOrder, of both halves of a move (IsMove).
        internal void MoveOutOfOrder(ReconcilePass pass, int removal, int insertion,
            ref System.Runtime.ExceptionServices.ExceptionDispatchInfo? first)
        {
            var meets = pass.Meets;
            pass.Meets = 2 * (pass.Applied + insertion) + 1;
            pass.PlacedAhead.Add(pass.Ops[insertion].Container);
            pass.Shifted.Add(pass.Ops[insertion].Container);
            MoveOrFile(pass, removal, insertion, ref first);
            pass.Meets = meets;
            HoldBack(pass, removal);
            HoldBack(pass, insertion);
        }

        private void WriteAhead(ReconcilePass pass, int i)
        {
            var op = pass.Ops[i];
            pass.PlacedAhead.Add(op.Container);
            pass.Shifted.Add(op.Container);
            WriteLive(pass, op);
        }

        internal static void HoldBack(ReconcilePass pass, int i)
        {
            var op = pass.Ops[i];
            op.Kind = ReconcilePass.OpKind.Held;
            pass.Ops[i] = op;
        }

        // Marks a container two runs write into, whose ops no longer stand in the order recorded, so that every op into it
        // takes its place as one behind a write out of order does (WriteOutOfOrder).
        internal static void NoteWriter(ReconcilePass pass, Dictionary<HostInstance, ComponentFiber> writers,
            HostInstance container, ComponentFiber writer)
        {
            if (writers.TryAdd(container, writer) || ReferenceEquals(writers[container], writer)) return;
            pass.PlacedAhead.Add(container);
            pass.Shifted.Add(container);
        }

        // Makes what place writes into child lists at once where a pass is applying its ops, which would record it behind
        // them. Each write takes its place from the model, as WriteOutOfOrder's do. What one throws, the caller files where
        // the row belongs.
        internal void AtOnce(Action place)
        {
            if (s_current is not { Applying: true } pass)
            {
                place();
                return;
            }
            pass.Turns.Plan();
            var from = pass.Ops.Count;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? first = null;
            try
            {
                place();
            }
            finally
            {
                for (var i = from; i < pass.Ops.Count; i++)
                {
                    var op = pass.Ops[i];
                    if (op.Kind == ReconcilePass.OpKind.Insert) AnchorsTakeIn(pass, op.Container, op.Child);
                    else if (op.Kind is not (ReconcilePass.OpKind.RemoveAt or ReconcilePass.OpKind.RemoveChild)) continue;
                    try
                    {
                        WriteAhead(pass, i);
                    }
                    catch (Exception exception)
                    {
                        if (op.Kind != ReconcilePass.OpKind.Insert) NoteRemovalThrew(op.Child);
                        first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception);
                    }
                    HoldBack(pass, i);
                }
            }
            first?.Throw();
        }

        // Puts a row the walk staged into its PortalContainer, where the pass is applying and has yet to, so that the row
        // can leave it for the target at once.
        internal void PutIntoItsStaging(HostInstance row)
        {
            if (s_current is not { Applying: true } pass) return;
            if (pass.Turns.StagedInsertOf(row) is not { } i) return;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? first = null;
            WriteOutOfOrder(pass, i, ref first);
            first?.Throw();
        }

        // A row put at the end of the model, as a Portal's and a relocated element are, keeps what the anchors read.
        private void AnchorsTakeIn(ReconcilePass pass, HostInstance container, HostInstance child)
        {
            pass.Turns.Unplaced.Add(child);
            if (!pass.Anchors.TryGetValue(container, out var anchors)) return;
            var rows = Synced(container, -1);
            if (rows.ElementAt(rows.TotalCount - 1) == child) anchors.Appended(child);
            else
            {
                pass.Anchors.Remove(container);
                pass.Turns.NoteRenumbered(container);
            }
        }

        // React takes a deleted child out where it has run the child's cleanups, ahead of what runs behind them. Applies the
        // recorded removal of a row a recorded teardown has cleaned up, where something the teardown has left to run, or a
        // turn behind it, observes the tree, or where the caller asks for it; elsewhere the removal keeps its place, at the
        // index recorded. Returns whether it did.
        internal bool RemoveTornDown(HostInstance row, bool atOnce,
            ref System.Runtime.ExceptionServices.ExceptionDispatchInfo? first)
        {
            if (s_current is not { Applying: true } pass) return false;
            if (!atOnce && pass.ApplyingAt >= LastObserver(pass)) return false;
            pass.Removals ??= ReadRemovals(pass);
            if (!pass.Removals.TryGetValue(row, out var i) || i <= pass.ApplyingAt
                || pass.Ops[i].Kind == ReconcilePass.OpKind.Held) return false;
            WriteOutOfOrder(pass, i, ref first);
            return true;
        }

        private static Dictionary<HostInstance, int> ReadRemovals(ReconcilePass pass)
        {
            var removals = new Dictionary<HostInstance, int>();
            for (var i = 0; i < pass.Ops.Count; i++)
            {
                var op = pass.Ops[i];
                if (op.Child.IsNone) continue;
                if (op.Kind is ReconcilePass.OpKind.RemoveAt or ReconcilePass.OpKind.RemoveChild) removals[op.Child] = i;
            }
            return removals;
        }

        // Whether a write the open pass recorded takes element, or something that holds it, out of the tree.
        internal bool IsTakenOut(HostInstance element)
        {
            if (s_current is not { Recording: true } pass) return false;
            for (var at = element; !at.IsNone; at = ParentOf(at))
            {
                if (pass.PendingParent.TryGetValue(at, out var parent) && parent.IsNone) return true;
            }
            return false;
        }

        // Searches for the row only in a container whose live list is not the one the index was recorded against
        // (ReconcilePass.Shifted). Below zero where other code has taken the row out already.
        private int LiveIndex(ReconcilePass pass, ReconcilePass.Op op)
        {
            if (op.Child.IsNone || !pass.Shifted.Contains(op.Container)) return op.Index;
            var live = PlacementAnchors.IndexNear(_host, op.Container, op.Index + pass.RemovalSkew, op.Child);
            if (live < 0) return live;
            pass.RemovalSkew = live - op.Index;
            return live;
        }

        // Exchanges two children of the live list, leaving every other child where it is. The model already holds the
        // exchange (RecordSwap), and takes the order the live list comes out in.
        private void ApplySwap(HostInstance parent, HostInstance a, HostInstance b)
        {
            var atA = _host.IndexOf(parent, a);
            var atB = _host.IndexOf(parent, b);
            if (atA < 0 || atB < 0 || atA == atB) return;
            Rearrange(parent, (atA, atB), static (host, at, slots) => host.Exchange(at, slots.atA, slots.atB));
        }

        // Applies what the pass recorded and ends it. FinishPass of a range rendered outside any pass ends the context's
        // pass as well, which has nothing to apply: a pass records only while it is current.
        internal static void EndRecording(ReconcilePass pass) => pass.Lists.End(pass);

        private void End(ReconcilePass pass)
        {
            UnityEngine.Debug.Assert(s_current == null || s_current == pass,
                "A pass ended while another was recording or applying.");
            pass.Recording = false;
            pass.ForgetLogs();
            try
            {
                TakeInWhatChangedWhileParked(pass);
                PortalRowOrder.Settle(pass);
                Apply(pass);
            }
            finally
            {
                pass.Created.Clear();
                pass.ReleaseAnchors();
                s_current = null;
            }
        }

        // For a container whose live list is not the one the pass recorded its indices against.
        private static void FindRowsByElement(ReconcilePass pass, HostInstance container)
        {
            pass.PlacedAhead.Add(container);
            pass.Shifted.Add(container);
        }

        // Ahead of whatever reads the order the ops are to leave: PortalRowOrder, and the anchors of the inserts.
        private void TakeInWhatChangedWhileParked(ReconcilePass pass)
        {
            foreach (var (container, marked) in pass.PendingContainers)
            {
                if (s_rows.TryGetValue(container, out var rows) && rows.Pending > marked) FindRowsByElement(pass, container);
            }
            foreach (var (container, before) in pass.LiveAtThePark)
            {
                if (!pass.PendingContainers.ContainsKey(container) || StandsAs(container, before)) continue;
                FindRowsByElement(pass, container);
                if (Peek(container) is not { } rows) continue;
                SeatRowsOfOtherCode(pass, container, rows);
                MoveWhatAReorderLeft(pass, container, rows);
            }
        }

        // A reorder that moves fewer rows than React comes to React's order only among the rows it knew of. Behind its ops,
        // each row React places goes ahead of the one behind it in the model, from the last on, for that one to be in place.
        private void MoveWhatAReorderLeft(ReconcilePass pass, HostInstance container, ContainerRows rows)
        {
            var order = new HostInstance[rows.TotalCount];
            rows.CopyTo(order);
            if (!Array.Exists(order, pass.DepartsFromReact)) return;
            for (var i = order.Length - 1; i >= 0; i--)
            {
                var row = order[i];
                if (!pass.Placed.Contains(row) && !pass.DepartsFromReact(row)) continue;
                pass.Ops.Add(new ReconcilePass.Op { Write = () => MoveToItsPlace(pass, container, row), Kind = ReconcilePass.OpKind.Write });
            }
        }

        private void MoveToItsPlace(ReconcilePass pass, HostInstance container, HostInstance row)
        {
            if (_host.ParentOf(row) != container) return;
            var at = new ReconcilePass.Op { Container = container, Child = row };
            try
            {
                Move(pass, at, at);
            }
            catch
            {
                ReadAgainWhereTheMoveThrew(container);
                throw;
            }
        }

        // Puts each row of other code behind the live row ahead of it that the pass leaves where it is, and lets go of the
        // rows other code took out.
        private void SeatRowsOfOtherCode(ReconcilePass pass, HostInstance container, ContainerRows rows)
        {
            NoteRowsOfOtherCode(container, rows, pass);
            var held = new HostInstance[rows.TotalCount];
            rows.CopyTo(held);
            foreach (var row in held)
            {
                var isTakenOut = _host.ParentOf(row) != container && !IsRecorded(rows, pass, row);
                if (isTakenOut) LeavePortal(null, row);
                if (isTakenOut || IsOfOtherCode(row)) rows.Remove(row);
            }
            var next = 0;
            for (var i = 0; i < _host.Count(container); i++)
            {
                var child = _host.At(container, i);
                if (IsOfOtherCode(child))
                {
                    rows.Insert(next++, child, ClassifyIn(container, child));
                    continue;
                }
                var at = pass.Placed.Contains(child) ? -1 : rows.PhysicalIndexOf(child);
                if (at >= 0) next = at + 1;
            }
        }

        // A container with no children keeps no model.
        private void PruneIfEmpty(HostInstance container)
        {
            if (LiveCount(container) == 0 && !(s_rows.TryGetValue(container, out var rows) && rows.Pending > 0)) s_rows.Remove(container);
        }

        // Has arrange change the order of the live list, and takes the order it comes out in.
        internal void Rearrange<T>(HostInstance parent, T by, Action<HostRows, HostInstance, T> arrange)
        {
            UnityEngine.Debug.Assert(HoldingPass(parent, default) == null,
                "A live list is rearranged whose container still has recorded writes.");
            var rows = Enter(parent, -1, new(parent));
            try
            {
                arrange(_host, parent, by);
                Refill(rows, parent);
            }
            finally
            {
                Exit(parent);
            }
        }

        // ---- UI Toolkit's own calls ----
        //
        // For code that works on elements: each is the call of the same name on the lists of UI Toolkit.

        internal static bool IsCreatedByThePass(VisualElement? element) => IsCreatedByThePass(element.AsInstance());

        internal static bool RemovalThrew(VisualElement element) => RemovalThrew(element.AsInstance());

        internal static bool? HideDecided(VisualElement element) => HideDecided(element.AsInstance());

        internal static PortalContainer? PortalOf(VisualElement row)
            => OfElements.PortalOf(row.AsInstance());

        internal static VisualElement? HostOf(VisualElement? container)
            => OfElements.HostOf(container.AsInstance()).ElementOrNull();

        internal static void PassPortalSlot(VisualElement from, VisualElement to)
            => OfElements.PassPortalSlot(from.AsInstance(), to.AsInstance());

        internal static bool IsOwnWrite(VisualElement element, bool removed, bool reordered)
            => OfElements.IsOwnWrite(element.AsInstance(), removed, reordered);

        internal static void NoteHierarchyChange(VisualElement element)
            => OfElements.NoteHierarchyChange(element.AsInstance());

        internal static VisualElement ContentOf(VisualElement parent)
            => OfElements.ContentOf(parent.AsInstance()).Element();

        internal static int RenderedCount(VisualElement container)
            => OfElements.RenderedCount(container.AsInstance());

        internal static int PhysicalIndexOf(VisualElement container, VisualElement element)
            => OfElements.PhysicalIndexOf(container.AsInstance(), element.AsInstance());

        internal static int HierarchyIndexOf(VisualElement container, VisualElement element)
            => OfElements.HierarchyIndexOf(container.AsInstance(), element.AsInstance());

        internal static void Rows(VisualElement container, int slotStart, int end, List<HostInstance> into)
            => OfElements.Rows(container.AsInstance(), slotStart, end, into);

        internal static void ShownRows(VisualElement container, List<HostInstance> into)
            => OfElements.ShownRows(container.AsInstance(), into);

        internal static int ShownCount(VisualElement container)
            => OfElements.ShownCount(container.AsInstance());

        internal static VisualElement? LastShownRow(VisualElement container)
            => OfElements.LastShownRow(container.AsInstance()).ElementOrNull();

        internal static int ShownIndexOf(VisualElement container, VisualElement row)
            => OfElements.ShownIndexOf(container.AsInstance(), row.AsInstance());

        internal static void Reclassify(VisualElement element)
            => OfElements.Reclassify(element.AsInstance());

        internal static void DropSubtree(VisualElement root)
            => OfElements.DropSubtree(root.AsInstance());

        internal static void Insert(VisualElement parent, int index, VisualElement child, RowKind? kind = null)
            => OfElements.Insert(parent.AsInstance(), index, child.AsInstance(), kind);

        internal static void Add(VisualElement parent, VisualElement child)
            => OfElements.Add(parent.AsInstance(), child.AsInstance());

        internal static void HierarchyInsert(VisualElement parent, int index, VisualElement child)
            => OfElements.HierarchyInsert(parent.AsInstance(), index, child.AsInstance());

        internal static void HierarchyAdd(VisualElement parent, VisualElement child)
            => OfElements.HierarchyAdd(parent.AsInstance(), child.AsInstance());

        internal static void Remove(VisualElement parent, VisualElement child)
            => OfElements.Remove(parent.AsInstance(), child.AsInstance());

        internal static void RemoveChild(VisualElement parent, VisualElement child)
            => OfElements.RemoveChild(parent.AsInstance(), child.AsInstance());

        internal static void HierarchyRemove(VisualElement parent, VisualElement child)
            => OfElements.HierarchyRemove(parent.AsInstance(), child.AsInstance());

        internal static void RemoveAt(VisualElement parent, int index)
            => OfElements.RemoveAt(parent.AsInstance(), index);

        internal static void RemoveFromHierarchy(VisualElement child)
            => OfElements.RemoveFromHierarchy(child.AsInstance());

        internal static void Clear(VisualElement parent)
            => OfElements.Clear(parent.AsInstance());

        internal static void MarkCreated(VisualElement element)
            => OfElements.MarkCreated(element.AsInstance());

        internal static int ChildCount(VisualElement container)
            => OfElements.ChildCount(container.AsInstance());

        internal static int HierarchyCount(VisualElement? element)
            => OfElements.HierarchyCount(element.AsInstance());

        internal static VisualElement HierarchyChild(VisualElement element, int index)
            => OfElements.HierarchyChild(element.AsInstance(), index).Element();

        internal static VisualElement? ParentOf(VisualElement element)
            => OfElements.ParentOf(element.AsInstance()).ElementOrNull();

        internal static VisualElement? ElementAtPhysical(VisualElement container, int physical)
            => OfElements.ElementAtPhysical(container.AsInstance(), physical).ElementOrNull();

        internal static bool RecordSwap(VisualElement parent, VisualElement a, VisualElement b)
            => OfElements.RecordSwap(parent.AsInstance(), a.AsInstance(), b.AsInstance());

        internal static bool IsTakenOut(VisualElement element)
            => OfElements.IsTakenOut(element.AsInstance());

        internal static bool RemovalThrewAbove(VisualElement element)
            => OfElements.RemovalThrewAbove(element.AsInstance());

        [Conditional("UNITY_ASSERTIONS")]
        private static void Touch(HostInstance container) => s_touched.Add(container);

        // The start of a top-level pass: what was written since the last verification, outside any pass, is checked
        // before the pass's own writes start the set over. For those, a different child count is read as a foreign
        // change and rebuilt silently, since nothing tells a write Velvet made to a panel's root from the engine
        // clearing it when the panel goes.
        [Conditional("UNITY_ASSERTIONS")]
        internal static void BeginPass() => Verify(carried: true, keep: null);

        // Every container written since the last verification, as a write's source container or its destination, is
        // compared with its model, child for child and kind for kind. One a foreign change was announced for is
        // rebuilt silently. A difference is reported and the model rebuilt. Never throws, and never runs per op.
        [Conditional("UNITY_ASSERTIONS")]
        internal static void VerifyTouched() => Verify(carried: false, keep: null);

        // The end of a top-level pass. Where the pass parked a walk, its containers are only probed, compared whole
        // where a probe disagrees, and moved to the context's ParkedRowChecks: comparing them whole at every slice
        // costs the walk the square of the child count. They wait there, out of reach of the passes that run between
        // the slices, until a pass ends with no walk of the context parked.
        [Conditional("UNITY_ASSERTIONS")]
        internal static void VerifyPass(ReconcilerContext context, bool passParked)
        {
            if (s_open > 0) return;
            if (context.ParkedDiffParents.Count == 0)
            {
                // Added one at a time: UnionWith would allocate an enumerator at the end of a pass.
                foreach (var kept in context.ParkedRowChecks) s_touched.Add(kept);
                context.ParkedRowChecks.Clear();
            }
            else if (passParked)
            {
                Verify(carried: false, keep: context.ParkedRowChecks);
                return;
            }
            VerifyTouched();
        }

        private static void Verify(bool carried, HashSet<HostInstance>? keep)
        {
            if (s_open > 0) return;
            foreach (var container in s_touched)
            {
                if (!s_rows.TryGetValue(container, out var rows) || rows.Pending > 0) continue;
                if (rows.Stale || (carried && rows.TotalCount != rows.Lists!.LiveCount(container)))
                {
                    rows.Lists!.Refill(rows, container);
                    continue;
                }
                if (keep != null && rows.Lists!.Agrees(rows, container, -1)) continue;
                var difference = rows.Lists!.Compare(rows, container);
                if (difference == null) continue;
                UnityEngine.Debug.LogAssertion(
                    $"ContainerRows drifted from the live child list of {rows.Lists!._host.Describe(container)}: {difference}");
                rows.Lists!.Refill(rows, container);
            }
            keep?.UnionWith(s_touched);
            s_touched.Clear();
        }

        private string? Compare(ContainerRows rows, HostInstance container)
        {
            var count = LiveCount(container);
            if (rows.TotalCount != count) return $"model holds {rows.TotalCount} children, live list {count}";
            var i = rows.FirstDifference(this, container);
            if (i < 0) return null;
            var live = LiveChild(container, i);
            return rows.ElementAt(i) == live
                ? $"index {i} is {rows.KindAt(i)}, classifies as {ClassifyIn(container, live)}"
                : $"index {i} holds {_host.Describe(rows.ElementAt(i))} in the model and {_host.Describe(live)} live";
        }
    }
}
