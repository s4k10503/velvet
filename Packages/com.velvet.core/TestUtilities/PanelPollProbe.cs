using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine.UIElements;

namespace Velvet.TestUtilities
{
    /// <summary>
    /// Drives a panel's scheduler under a clock the test holds, and reads the polls the panel's <c>PanelTicker</c>
    /// runs, by reflection.
    /// </summary>
    public sealed class PanelPollProbe
    {
        private readonly IPanel _panel;
        private double _seconds = 1;

        public PanelPollProbe(IPanel panel)
        {
            _panel = panel;
            EditorPanelTestHelpers.SetPanelTimeFunction(panel, () => _seconds);
        }

        /// <summary>Drives as many scheduler passes, each that many milliseconds after the one before.</summary>
        public void Tick(int passes, int everyMs = 20)
        {
            for (var i = 0; i < passes; i++)
            {
                _seconds += everyMs / 1000.0;
                EditorPanelTestHelpers.DriveSchedulerOnce(_panel);
            }
        }

        /// <summary>How many polls are started on the panel and not stopped.</summary>
        public int Running => Polls().Count();

        /// <summary>When the poll that ran last did, in the panel's milliseconds, or -1 where none that is running has
        /// run.</summary>
        public long LastRun => Polls().Select(LastRunOf).DefaultIfEmpty(-1).Max();

        /// <summary>As <see cref="LastRun"/>, of the poll <paramref name="elementPoll"/> has on its element's
        /// panel.</summary>
        internal static long LastRunOf(ElementPoll elementPoll)
            => LastRunOf((PanelTicker.Poll)Read(elementPoll, "_poll"));

        /// <summary>Whether the <see cref="ElementPoll"/> <paramref name="holder"/> keeps is started, or null where it
        /// keeps none.</summary>
        public static bool? IsStarted(object holder)
            => (holder?.GetType().GetField("_poll", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(holder)
                as ElementPoll)?.Started;

        internal static long LastRunOf(PanelTicker.Poll poll) => (long?)Read(poll, "_ranAt") ?? -1;

        private IEnumerable<PanelTicker.Poll> Polls()
        {
            var tickers = typeof(PanelTicker).GetField("s_tickers", BindingFlags.NonPublic | BindingFlags.Static)!
                .GetValue(null);
            var args = new object[] { _panel, null };
            return (bool)tickers.GetType().GetMethod("TryGetValue")!.Invoke(tickers, args)
                ? ((IEnumerable<PanelTicker.Poll>)Read(args[1], "_polls")).Where(poll => !poll.Stopped)
                : Array.Empty<PanelTicker.Poll>();
        }

        private static object Read(object holder, string field)
            => holder.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(holder);
    }
}
