using System;
using System.Diagnostics;
using System.Reflection;
using UnityEngine.UIElements;
using UnityEngine.UIElements.Experimental;

namespace Velvet.TestUtilities
{
    /// <summary>
    /// Shared reflection helper for EditMode fixtures that mount onto a real editor panel: the batchmode
    /// PlayerLoop never ticks layout on its own, so a fixture that reads <c>resolvedStyle</c> must force a
    /// layout/styles pass first. Shared across <c>PanelTestBase</c>, <c>FocusLossDuringCommitTests</c>,
    /// and the preview window's zoom/layout fixture so each does not duplicate this reflection.
    /// </summary>
    public static class EditorPanelTestHelpers
    {
        /// <summary>
        /// Invokes whichever of <c>UpdateForRepaint</c>/<c>ValidateLayout</c>/<c>ApplyStyles</c> the panel
        /// implementation exposes (the parameterless overload of each), so <c>resolvedStyle</c> reflects the
        /// current styles/layout without waiting for a PlayerLoop tick that batchmode never delivers.
        /// </summary>
        public static void ForcePanelUpdate(IPanel panel)
        {
            var clock = Stopwatch.StartNew();
            var t = panel.GetType();
            foreach (var name in new[] { "UpdateForRepaint", "ValidateLayout", "ApplyStyles" })
            {
                var m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m != null && m.GetParameters().Length == 0)
                {
                    m.Invoke(panel, null);
                }
            }
            PanelPhaseTimings.Record(PanelPhaseTimings.Layout, clock.Elapsed.TotalMilliseconds);
        }

        /// <summary>
        /// Pumps the panel's internal timer scheduler once — the same call a live panel issues once per
        /// frame — so an EditMode fixture can drive <c>schedule.Execute</c> items deterministically (the
        /// batchmode PlayerLoop never ticks them). The scheduler is internal engine surface, reached by
        /// walking the panel's type chain for its <c>scheduler</c> property. The polls <c>PanelTicker</c> runs
        /// after the pass run after it here as well, where the panel's own frame would run them.
        /// </summary>
        public static void DriveSchedulerOnce(IPanel panel)
        {
            var scheduler = FindPanelProperty(panel, "scheduler")?.GetValue(panel);
            if (scheduler == null)
            {
                throw new MissingMemberException(panel.GetType().FullName, "scheduler");
            }
            var update = scheduler.GetType().GetMethod(
                "UpdateScheduledEvents",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (update == null)
            {
                throw new MissingMethodException(scheduler.GetType().FullName, "UpdateScheduledEvents");
            }
            var throttling = scheduler.GetType().GetField(
                "disableThrottling",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(scheduler.GetType().FullName, "disableThrottling");
            var wasDisabled = throttling.GetValue(scheduler);
            throttling.SetValue(scheduler, true);
            try
            {
                update.Invoke(scheduler, null);
            }
            finally
            {
                throttling.SetValue(scheduler, wasDisabled);
            }
            RunPollsAfterThePass(panel);
        }

        // By reflection and silent where the member is missing, since base-red builds this file against a base without it.
        // PanelTickerTests fails when it is not found.
        private static void RunPollsAfterThePass(IPanel panel)
        {
            var tickers = typeof(PanelTicker).GetField("s_tickers", BindingFlags.NonPublic | BindingFlags.Static)?
                .GetValue(null);
            var args = new object[] { panel, null };
            if (tickers != null && (bool)tickers.GetType().GetMethod("TryGetValue")!.Invoke(tickers, args))
            {
                const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
                // Not running where the ticker's own item has not run since a poll started, inside this pass for one.
                var afterPass = (ValueAnimation<float>)typeof(PanelTicker).GetField("_afterPass", instance)?.GetValue(args[1]);
                if (afterPass is { isRunning: true })
                {
                    typeof(PanelTicker).GetMethod("RunWaiting", instance)!.Invoke(args[1], null);
                }
            }
        }

        private static double s_pollSeconds;

        private static double ReadPollSeconds() => s_pollSeconds;

        /// <summary>
        /// Runs the relative-length poll of what is on an already laid-out panel: sets the panel's clock to one this
        /// holds, then twice advances it a second and drives the scheduler and a layout pass. The clock stays where it
        /// ends, so a later layout pass does not run the poll again until this is called again.
        /// </summary>
        public static void DriveRelativeLengthPoll(IPanel panel)
        {
            SetPanelTimeFunction(panel, ReadPollSeconds);
            for (var i = 0; i < 2; i++)
            {
                s_pollSeconds += 1d;
                DriveSchedulerOnce(panel);
                ForcePanelUpdate(panel);
            }
        }

        /// <summary>
        /// Runs the panel's animation phase once — the same call a live panel issues once per frame — so an
        /// EditMode fixture can advance the engine's own style transitions deterministically (the batchmode
        /// PlayerLoop never ticks them). Pair with <see cref="SetPanelTimeFunction"/>: the animation phase
        /// reads elapsed time through the panel's time function. Internal engine surface, reached by walking
        /// the panel's type chain for its animation-update entry point.
        /// </summary>
        public static void DriveAnimationsOnce(IPanel panel)
        {
            var update = FindPanelMethod(panel, "UpdateAnimations");
            if (update == null)
            {
                throw new MissingMethodException(panel.GetType().FullName, "UpdateAnimations");
            }
            update.Invoke(panel, null);
        }

        /// <summary>
        /// Installs a fake clock on the panel: the scheduler and every scheduled item read time
        /// exclusively through the panel's own time function (double seconds), so an EditMode fixture
        /// can drive cadence deterministically regardless of machine load. Internal engine surface,
        /// like the scheduler above.
        /// </summary>
        public static void SetPanelTimeFunction(IPanel panel, Func<double> secondsClock)
        {
            var prop = FindPanelProperty(panel, "TimeSinceStartupFunc");
            if (prop == null)
            {
                throw new MissingMemberException(panel.GetType().FullName, "TimeSinceStartupFunc");
            }
            var del = Delegate.CreateDelegate(prop.PropertyType, secondsClock.Target, secondsClock.Method);
            prop.SetValue(panel, del);
        }

        // Walks the panel's type chain for an inherited method, for the same reason FindPanelProperty
        // walks it for a property: the engine declares these on an internal base the concrete panel type
        // inherits, which a plain GetMethod on the concrete type misses.
        private static MethodInfo FindPanelMethod(IPanel panel, string name)
        {
            for (var t = panel.GetType(); t != null; t = t.BaseType)
            {
                var method = t.GetMethod(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    binder: null, types: Type.EmptyTypes, modifiers: null);
                if (method != null)
                {
                    return method;
                }
            }
            return null;
        }

        // Walks the panel's type chain for an internal property: the engine members these helpers
        // reach (scheduler, time function) are internal AND inherited, which a plain GetProperty on
        // the concrete type misses.
        private static PropertyInfo FindPanelProperty(IPanel panel, string name)
        {
            for (var t = panel.GetType(); t != null; t = t.BaseType)
            {
                var prop = t.GetProperty(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (prop != null)
                {
                    return prop;
                }
            }
            return null;
        }
    }

#if UNITY_EDITOR
    /// <summary>
    /// Builds a <see cref="VelvetPreviewStory"/> directly via its internal constructor instead of through
    /// reflection — TestUtilities has <c>InternalsVisibleTo</c> from the Runtime assembly (where the story type
    /// lives), so a fixture that needs a story without going through <c>[VelvetPreview]</c> discovery can
    /// construct one plainly.
    /// </summary>
    public static class PreviewStoryTestFactory
    {
        public static VelvetPreviewStory Build(MethodInfo method, VelvetPreviewAttribute attribute) =>
            new(method, attribute);
    }
#endif
}
