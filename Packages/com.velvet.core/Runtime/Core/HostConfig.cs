#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // What the render core asks of the host it renders into, one instance to a mounted tree, made by the mount from the
    // core's IHostCallbacks. The UI Toolkit implementation is UIToolkitHost.
    internal abstract class HostConfig : IDisposable
    {
        // What the tree mounts into: the parent of its topmost rows, and what its scheduler callbacks are registered on.
        // One instance for the life of the host.
        internal abstract HostInstance Container { get; }

        internal abstract IHostScheduler Scheduler { get; }

        internal abstract IFrameClock FrameClock { get; }

        internal virtual IMotionHost? Motion => null;

        // After the tree's last row has left and its cleanups have run, or where its first render threw and no handle
        // to it was made.
        public virtual void Dispose() { }

        // The three a tree's release asks for, in turn. Ahead of its components' disposal: what would call into it.
        internal virtual void BeginRelease() { }

        // Once every ref is detached: what the instances the unmount skipped still hold.
        internal virtual void ReleaseInstances() { }

        // Behind the core's own tables: the surfaces opened for its Portals.
        internal virtual void ReleaseSurfaces() { }

        // The child lists of the host's kind, one object to every tree on it.
        internal abstract HostRows Rows { get; }

        internal HostInstance ParentOf(HostInstance instance) => Rows.Writes.LiveParentOf(instance);

        internal ComponentFiber? OwnerOf(HostInstance instance) => Rows.OwnerOf(instance);

        // As HostRows.SlotHolderOf, for an instance this tree keeps somewhere else.
        internal virtual HostInstance SlotHolderOf(HostInstance instance) => instance;

        // The way back from SlotHolderOf: row itself unless it holds the slot of an instance kept somewhere else.
        internal virtual HostInstance SlotOwnerOf(HostInstance row) => row;

        // False only where SlotHolderOf and SlotOwnerOf answer every row with itself.
        internal virtual bool KeepsInstancesElsewhere => false;

        // The instance inside row, where row is a wrapper the host put around it. A row that holds the slot of an
        // instance kept somewhere else answers itself.
        internal virtual HostInstance WrappedIn(HostInstance row) => row;

        // The instance a node was created as, from the row that holds its slot.
        internal virtual HostInstance NodeInstanceOf(HostInstance row) => row;

        // The way back from NodeInstanceOf: what stands for instance in its parent's child list.
        internal virtual HostInstance RowOf(HostInstance instance) => instance;

        // Ahead of a component's first render at near, which mounts on its own: a tree made without a container learns here
        // where it stands.
        internal virtual void MountsAt(HostInstance near) { }

        // Around one component's render and the walk of its output. Always paired, and nested where a render runs
        // inside another.
        internal virtual void EnterRender() { }

        internal virtual void ExitRender() { }

        // The container of instance's rows, where the host keeps them in an instance of its own.
        internal virtual HostInstance ContainerOf(HostInstance instance) => instance;

        // False for an instance that builds what is in it by itself, whose content is not the core's to tear down.
        internal virtual bool HoldsRows(HostInstance instance) => true;

        // In the render: a new or reset instance for node, with its own properties and no children, rendered by owner. A
        // node that shows its children elsewhere, or holds nothing but a list row's, is made an instance to stand for it.
        internal abstract HostUpdate CreateInstance(VNode node, ComponentFiber? owner);

        // In the render, once the children of a new instance are in and its ref is queued: the writes that read them, and
        // the node's own callbacks, whose throws go to IHostCallbacks.Fail. Returns the row that stands for the instance in
        // its parent's child list. Where a boundary gives the instance up, the core releases it.
        internal virtual HostInstance FinishCreate(in HostUpdate made) => made.Instance;

        // In the render, for two nodes instance can be updated between: what the commit will need, none where there is
        // nothing to write. It writes nothing the host shows.
        internal abstract HostUpdate PrepareUpdate(HostInstance instance, VNode oldNode, VNode newNode);

        // Around the walk of the children of an element that was created or whose update was prepared. Always paired, also
        // where it throws.
        internal virtual void EnterChildren(in HostUpdate update) { }

        internal virtual void ExitChildren(in HostUpdate update) { }

        // In the render of an update, behind ExitChildren where the walk did not throw: the last call ahead of CommitUpdate that can
        // change which row stands for the instance.
        internal virtual void ChildrenReconciled(in HostUpdate update) { }

        // Renders the rows of a node whose rows the host picks, where the walk would have gone into another's children.
        internal virtual void RenderOwnRows(in HostUpdate update, OwnRows which)
            => throw new NotSupportedException("This host picks no rows.");

        // A component takes what it throws.
        internal abstract void CommitUpdate(in HostUpdate update, HostUpdateStep step);

        // In the render: whether the walk has to update an instance whose node is the very one it was last updated with.
        internal virtual bool UpdatesForTheSameNode(HostInstance instance) => false;

        // Ahead of a walk that puts container's rows in and takes them out by index, and again where a parked one resumes.
        // container can be one At can name.
        internal virtual void BeforeRows(HostInstance container) { }

        // Around the walk of what is rendered into container, which can be one At can name. ExitRows follows, also where
        // the walk throws, where this answered true.
        internal virtual bool EnterRows(HostInstance container) => false;

        internal virtual void ExitRows() { }

        // Around the first walk of a Portal's rows, which are not in target yet. target is none where the host has still to
        // make it. Always paired, and nested for a Portal inside another one.
        internal virtual void EnterNewPortal(HostInstance target) { }

        internal virtual void ExitNewPortal() { }

        // In the commit, ahead of the first row a mounted Portal puts into target.
        internal virtual void BeforeFirstPortalRow(HostInstance target) { }

        // For a container whose rows are reconciled where HostStep.PassEnding does not name it, or not in this pass yet.
        // container can be one At can name.
        internal virtual void RowsReconciled(HostInstance container) { }

        // Ahead of a pass that no other one is around, of the rows of into, which is none where it names no single one. Not
        // asked for where a parked pass resumes, nor for a range of a node whose rows the host picks.
        internal virtual void BeforePass(HostInstance into) { }

        // For a range of a node whose rows the host picks: its rows are placed or given up, and their refs and layout
        // effects follow.
        internal virtual void RangePlaced() { }

        // Behind them, also where they threw.
        internal virtual void RangeEnded() { }

        // In the commit, for an instance the host made to keep it somewhere else than in row, the row that FinishCreate
        // returned for it: row is in its parent's child list now.
        internal virtual void PlaceKept(HostInstance row, HostInstance kept) { }

        // In the render: how much the host has queued for the commit. A mark is taken where a part of the render starts that
        // can be given up alone. Marks nest, and are cut to newest first.
        internal virtual int Mark() => 0;

        // Drops what was queued since mark was taken, and all that was queued for one of created, which the part given up
        // made. They are released behind this.
        internal virtual void CutTo(int mark, HashSet<HostInstance> created) { }

        // As CutTo, for all that the render queued.
        internal virtual void DropQueued() { }

        // Behind the writes to parent's rows, once for each walk of them. Not asked for where FollowsRows is false.
        internal virtual void CommitChildren(HostInstance parent) { }

        internal virtual bool FollowsRows => false;

        // In the render: where the rows of portal, which anchor stands for, go now. None where nobody has registered what
        // it names, or where the host makes the target and has not made it. It writes and logs nothing.
        internal abstract HostInstance FindPortalTarget(HostInstance anchor, VNode portal);

        // In the commit, ahead of the first row that goes there: found as FindPortalTarget answered in the render, and
        // where that was none, the target the host makes now. near is none where found is not, and otherwise an instance
        // on the surface the anchor is on or joins. It returns a target or throws: after a throw it is asked again once
        // the pass's other writes are in, and where that throws too the rows are released.
        internal abstract HostInstance OpenPortal(HostInstance anchor, VNode portal, HostInstance found, HostInstance near);

        // In the commit, for an anchor that leaves, once the rows of its Portal are torn down. Their removal can still be
        // recorded behind this. Not asked for where the Portal only moves to another target.
        internal virtual void ClosePortal(HostInstance anchor) { }

        // In the commit, once no Portal of the tree has its rows in target, or is about to.
        internal virtual void ReleaseTarget(HostInstance target) { }

        // In the commit, where rows left container other than in a walk of it, for which CommitChildren is asked.
        internal virtual void RowsTakenOut(HostInstance container) { }

        // Around the teardown of root, which is about to leave its parent, and of all that leaves with it. Always paired,
        // and nested where a teardown takes another root down. at stands where root does on its surface, and is root but
        // for one that is out of its parent already. discarded: nothing outside holds root or what is below it, and the
        // host is asked to reuse none of it.
        internal virtual void EnterRemoval(HostInstance root, HostInstance at, bool discarded) { }

        internal virtual void ExitRemoval(HostInstance root) { }

        // In the commit, and for what a given-up render created: once for an instance that goes, ahead of those below it
        // and behind the detach of its ref. It is where it was, and the core takes it out. The layout cleanups of a deletion
        // ran ahead of this.
        internal virtual void TearDown(HostInstance instance) { }

        // The instance kept somewhere else for the slot row holds, which the host no longer keeps, none where row holds
        // its own. stillPlaced: it stands in a parent's child list, where the core leaves it until no walk holds an index
        // into that list, and removes it then.
        internal virtual HostInstance TakeKept(HostInstance row, out bool stillPlaced)
        {
            stillPlaced = false;
            return default;
        }

        // Ahead of that removal, and false where none is due. removalThrewAbove: the removal of something above it threw.
        internal virtual bool RemovesKept(HostInstance instance, bool removalThrewAbove) => true;

        // Whether child, met in its parent's child list, is torn down from another place in the walk or is the host's own.
        internal virtual bool IsCleanedElsewhere(HostInstance child) => false;

        // Whether Release can hand instance out again. unplaced: for one a given-up render created and nobody placed.
        internal virtual bool Reuses(HostInstance instance, bool unplaced = false) => false;

        // For an instance that is out of its parent and torn down. What it still holds is torn down too.
        internal virtual void Release(HostInstance instance) { }

        // In the commit, for each instance a hide reaches, ahead of its ref's detach and of SetHidden for the instance it is
        // in or is. Its owner is in a hidden V.Activity (HiddenActivities.Hide) or behind a fallback.
        internal virtual void Disappear(HostInstance instance) { }

        // In the commit, behind SetHidden for every instance a walk showed, which roots holds, and ahead of AttachRef for
        // those whose refs come back. One of them can be below another, and what is below them can still be hidden.
        internal virtual void Reappear(List<HostInstance> roots) { }

        // In the commit, behind the layout cleanups and ref detaches below instance for a hide, and ahead of the refs coming
        // back for a show. A hidden instance is still updated and given children, and an update does not show it.
        internal abstract void SetHidden(HostInstance instance, bool hidden);

        // Runs callback, a node's HostRef, on what the host shows its users for instance, and returns the cleanup. What it
        // throws goes to the boundary of the component that owns the ref.
        internal abstract Action? AttachRef(HostInstance instance, Delegate callback);

        // Ahead of a ref callback on instance, and of the layout effects and handles of a component mounted at it,
        // either of which can read a box. What the host's own computation throws reaches the boundary of the component
        // the read is for.
        internal virtual void PrepareLayoutRead(HostInstance instance) { }

        // at is what the step names, and none where it names nothing. The container of a Portal whose rows are still staged
        // is no instance of the host's, and a step can name it. A throw belongs to no component: it leaves through
        // whoever ran the pass.
        internal virtual void At(HostStep step, HostInstance at = default) { }
    }

    internal enum OwnRows : byte
    {
        // The node is new.
        Render,

        // The same node, with work owed in its rows.
        Revisit,

        // The same node, with none.
        Keep,
    }

    // In the order a wave reaches them (FiberWave), but for RevealsDone, which falls inside the writes.
    internal enum HostStep : byte
    {
        // The pass is about to write.
        BeforeWrites,

        // A walk that hid or showed something for a Suspense has written it.
        RevealsDone,

        // The writes are in, but for the rows of the Portals no turn asked for. What the host moves in this step is
        // recorded, and applied as the step ends. A throw skips to PassEnding.
        WritesApplied,

        // Every Portal's rows are in. Not reached where placing them threw.
        PortalsPlaced,

        // No later step places a Portal's row. Reached where placing them, or the step above, threw.
        PlacementEnded,

        // The components whose disposal the pass put off are gone. Not reached where the step above threw.
        DisposalsDone,

        // Reached where any of the three steps above threw.
        DisposalsEnded,

        // The pass has nothing more to write. at is the container it reconciled into, none where it names no single one.
        PassEnding,

        // The boundary states no longer rendered are retired, and the refs follow. at as for PassEnding.
        PassEnded,

        // A mount's or a flush's writes are in, and what they threw has been queued for its boundary. at is its container.
        FlushApplied,

        // The layout effects of the wave follow.
        LayoutEffectsNext,

        // They ran, or threw.
        LayoutEffectsDone,

        // The render is over and nothing of it waits. A pass outside a wave reaches this ahead of PassEnding.
        RenderCommitted,
    }

    // For a using statement. It keeps the host, since a render can dispose the fiber that leads to it.
    internal readonly struct RenderBracket : IDisposable
    {
        private readonly HostConfig? _host;

        internal RenderBracket(HostConfig? host)
        {
            _host = host;
            host?.EnterRender();
        }

        public void Dispose() => _host?.ExitRender();
    }

    // For a using statement.
    internal readonly struct RowsBracket : IDisposable
    {
        private readonly HostConfig? _entered;

        internal RowsBracket(HostConfig host, HostInstance container) => _entered = host.EnterRows(container) ? host : null;

        public void Dispose() => _entered?.ExitRows();
    }

    // For a using statement.
    internal readonly struct NewPortalBracket : IDisposable
    {
        private readonly HostConfig _host;

        internal NewPortalBracket(HostConfig host, HostInstance target)
        {
            _host = host;
            host.EnterNewPortal(target);
        }

        public void Dispose() => _host.ExitNewPortal();
    }

    // An instance the host keeps somewhere else than in the row it made for it, from its creation until the commit has the
    // row in place (HostConfig.PlaceKept).
    internal sealed class KeptPlacement
    {
        internal HostInstance Instance { get; init; }

        // The component that rendered the instance, which a wave files the placement's error under, and the Portal whose
        // children it was created among (ComponentBoundarySearch.PlacementSearchStart).
        internal ComponentFiber? Owner { get; init; }
        internal HostInstance Portal { get; init; }

        // Where the wave meets the placement (ReconcilePass.PlaceBehindRecorded), NoPlace where no wave recorded the
        // instance.
        internal long Place { get; set; } = ReconcilePass.NoPlace;
    }
}
