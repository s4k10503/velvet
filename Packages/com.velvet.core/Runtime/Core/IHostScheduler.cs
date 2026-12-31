using System;

namespace Velvet
{
    // What the render core needs of the host it renders into to run a callback on a later pass. The UI Toolkit
    // implementation is PanelHostScheduler; HostSchedulerBoundaryTests names the types that
    // schedule through it and fails when one reaches a panel or its scheduler itself.
    internal interface IHostScheduler
    {
        // Runs callback on a later pass of the scheduler that serves on. Does nothing where on is none.
        void Schedule(HostInstance on, Action callback);

        // The bracketed callback running now, 0 outside every one.
        int CurrentPass { get; }

        HostPass Enter(HostInstance on);

        void Exit(HostPass outer);

        void Run<T>(HostInstance on, T state, Action<T> body);

        // Whether a registration made now on on's scheduler lands on a later pass than the running one.
        bool InPassOf(HostInstance on);

        // Whether a registration on on gets to run while those on beside do: false where only beside's host is live.
        bool RunsAlongside(HostInstance on, HostInstance beside);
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
