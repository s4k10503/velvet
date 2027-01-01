using System;

namespace Velvet
{
    // What the render core needs of the host it renders into to run a callback on a later pass. The UI Toolkit
    // implementation is PanelHostScheduler; HostSchedulerBoundaryTests names the types that
    // schedule through it and fails when one reaches a panel or its scheduler itself.
    internal interface IHostScheduler
    {
        // Runs callback once, on a later pass of the scheduler that serves on, and never before this returns. Does nothing
        // where on is none. A callback whose instance is out of the tree waits until it is back.
        void Schedule(HostInstance on, Action callback);

        // The time in milliseconds, from any start. It never runs back.
        double Now { get; }

        // Whether a render that may stop part way hands the thread back here, between two of its rows. sliceStart is Now
        // as the slice began, and budget the milliseconds the core gives it. The core goes on with the rest in a callback
        // it schedules.
        bool ShouldYield(double sliceStart, double budget);

        // The bracket running now, 0 outside every one. The core opens one around each callback it schedules, and a host
        // that runs the core's work of itself, as a frame clock does, opens one there. An Enter never returns to a number
        // an earlier one had: the core takes what it registered under this number as registered in this same bracket.
        int CurrentPass { get; }

        HostPass Enter(HostInstance on);

        void Exit(HostPass outer);

        // Whether a registration made now on on's scheduler lands on a later pass than the running one. False outside
        // every bracket, also for a host whose registrations always do.
        bool InPassOf(HostInstance on);

        // Whether a registration on on gets to run while those on beside do: false where only beside's host is live.
        bool RunsAlongside(HostInstance on, HostInstance beside);
    }

    internal static class HostSchedulerBracket
    {
        internal static void Run<T>(this IHostScheduler scheduler, HostInstance on, T state, Action<T> body)
        {
            var outer = scheduler.Enter(on);
            try
            {
                body(state);
            }
            finally
            {
                scheduler.Exit(outer);
            }
        }
    }

    // What Enter returns and Exit restores. Host is whatever the implementation keyed the pass on.
    internal readonly struct HostPass
    {
        internal readonly int Id;
        internal readonly object? Host;

        internal HostPass(int id, object? host)
        {
            Id = id;
            Host = host;
        }
    }
}
