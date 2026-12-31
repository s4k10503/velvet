using System;
using System.Diagnostics;

namespace Velvet
{
    // The UI Toolkit host's IHostScheduler: a registration is schedule.Execute on the element, and the pass bracket is
    // PanelSchedulerCallback's, which is process-wide, so one instance serves the process.
    internal sealed class PanelHostScheduler : IHostScheduler
    {
        internal static readonly PanelHostScheduler Instance = new();

        private PanelHostScheduler()
        {
        }

        public void Schedule(HostInstance on, Action callback) => on.ElementOrNull()?.schedule.Execute(callback);

        public double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        public bool ShouldYield(double sliceStart, double budget) => Now - sliceStart > budget;

        public int CurrentPass => PanelSchedulerCallback.Current;

        public HostPass Enter(HostInstance on) => PanelSchedulerCallback.Enter(on.ElementOrNull()?.panel);

        public void Exit(HostPass outer) => PanelSchedulerCallback.Exit(outer);

        public void Run<T>(HostInstance on, T state, Action<T> body) => PanelSchedulerCallback.Run(on.ElementOrNull(), state, body);

        public bool InPassOf(HostInstance on) => PanelSchedulerCallback.InPassOf(on.ElementOrNull());

        public bool RunsAlongside(HostInstance on, HostInstance beside) => on.ElementOrNull()?.panel != null || beside.ElementOrNull()?.panel == null;
    }
}
