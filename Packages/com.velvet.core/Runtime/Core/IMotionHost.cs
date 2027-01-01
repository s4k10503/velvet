#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // What a host plays for the children of an AnimatePresence. The core keeps the keys, their order, mode="wait", which
    // children are leaving and when an exit is over. Without one (HostConfig.Motion), an exit settles with the commit that
    // asks for it and an enter completes with the pass that mounts it.
    internal interface IMotionHost
    {
        // In the render. Whether the child's removal animates anything, for counting the stagger.
        bool ExitPlays(in PresenceExit exit);

        // In the render, for a child that leaves: what it plays, resolved against what the host shows now.
        PresenceExitPlan PlanExit(in PresenceExit exit);

        // In the render, for each child that leaves, whether or not an exit plays. The enters under way on anchor and on
        // motion end ahead of the pass's writes.
        void CancelEnters(HostInstance anchor, HostInstance motion);

        // In the render, for a child that leaves the flow as it exits. anchor is pinned where it stands now, in the commit.
        void PopOutOfFlow(ComponentFiber? boundary, HostInstance anchor, bool isTheRow);

        // In the commit, ahead of its writes. Returns how many of the child's shared layouts another instance takes over,
        // each of which calls landed once it has.
        int Relegate(HostInstance anchor, Action landed);

        // In the render, for a plan that is to start. finished is called at most once, when the last of what the plan plays has
        // ended: with none where it completed, which can be inside StartExit, and with the instance that left the tree
        // where that ended it.
        void BeforeExit(PresenceExitPlan plan, Action<HostInstance> finished);

        // In the commit, at the child's place, staggerSec after which the plan's own delays count.
        void StartExit(PresenceExitPlan plan, float staggerSec);

        // Runs settle at the next frame of the tree gone is in, else the one anchor is in, and at once where neither is in
        // one.
        void AtTheNextFrame(HostInstance gone, HostInstance anchor, Action settle);

        // The rest is for a key that comes back while its child exits, or once the exit is over and the child still there.

        // In the render, once the child is patched. interrupted: its exit was running, on the instance it keeps.
        PresenceReturn ReturnOf(bool interrupted, PresenceReturnPlays? plays, HostInstance motion);

        // In the commit, ahead of its writes.
        void BeforeReturn(HostInstance anchor);

        // In the commit, behind the child's own writes: ends the anchor's exit where it is, and plays the way back.
        void Return(HostInstance anchor, HostInstance motionInstance, MotionNode? motion, PresenceReturn returning);

        // In the commit, ahead of the child's own writes, for one PopOutOfFlow pinned. completed: its exit was over.
        void RestorePinned(HostInstance anchor, HostInstance motionInstance, MotionNode? motion, string[]? classNames,
            bool completed);

        // In the commit, for a child whose exit was over, where RestorePinned was not told so.
        void RestoreAfterCompletedExit(HostInstance anchor, HostInstance motionInstance, MotionNode? motion);

        // In the render. Ends, in the commit, what the plan plays below the anchor.
        void ReleaseDescendants(ComponentFiber? boundary, PresenceExitPlan plan, PresenceReturnPlays? plays);

        // In the render, under the contexts the Motion's labels are read from. The enter plays in the commit, behind the
        // child's own writes, and completes through ReconcilerContext.EnterCompletion.
        void StartEnter(in PresenceEnter enter);
    }

    internal readonly struct PresenceExit
    {
        // The topmost rows of the child, as its last committed emission placed them, each of which can since be another's
        // (ReconcilerContext.PresenceChildRoots). Null where none was recorded.
        internal List<HostInstance>? Roots { get; init; }

        // The child was mounted already leaving, so it rests at its initial pose.
        internal bool MountedLeaving { get; init; }

        // None where the exit is only counted.
        internal HostInstance Anchor { get; init; }

        // Motion's own instance, none where it has made none.
        internal HostInstance MotionInstance { get; init; }

        // The first Motion of the child, null for a child with none.
        internal MotionNode? Motion { get; init; }

        // The presence delays the exits of its children.
        internal bool Staggers { get; init; }

        // A presence inside the child runs exits of its own, which the child waits for. Not asked where the exit is only
        // counted.
        internal bool BesideInners { get; init; }
    }

    internal abstract class PresenceExitPlan
    {
        internal abstract bool Plays { get; }

        // What StartExit is a write of: dropped where this has left the tree.
        internal HostInstance Target { get; init; }
    }

    internal readonly struct PresenceEnter
    {
        internal ComponentFiber? Owner { get; init; }
        internal MotionNode Motion { get; init; }
        internal HostInstance Anchor { get; init; }
        internal HostInstance MotionInstance { get; init; }

        internal PresenceReturn Returning { get; init; }
        internal OrchestrationStart Start { get; init; }
        internal float DelaySec { get; init; }
    }

    // A child back from an exit, as the host's ReturnOf made it.
    internal abstract class PresenceReturn
    {
    }

    // The host's plays that take the Motions of a child re-added mid-exit back from their exit poses: planned as the walk
    // patches them, and played where the commit cancels each one's exit.
    internal sealed class PresenceReturnPlays
    {
        private Dictionary<HostInstance, object> _plays = new();

        internal void Add(HostInstance instance, object play) => _plays[instance] = play;

        internal object? Of(HostInstance instance) => instance.IsNone ? null : _plays.GetValueOrDefault(instance);

        internal Dictionary<HostInstance, object> Copy() => new(_plays);

        internal void PutBack(Dictionary<HostInstance, object> plays) => _plays = plays;
    }
}
