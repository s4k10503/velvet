#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins when the frames of a panel render what a hidden Activity holds, beside updates of what is visible. The orders
    /// are react-dom 19.2.3's for the same updates.
    /// </summary>
    internal sealed class HiddenTierSchedulingTests : MotionSimulatedPanelTestsBase
    {
        private const int Rows = 4;
        private static int s_rows;
        // Past the budget of a time slice.
        private const int RowMs = 20;

        private static readonly List<string> s_log = new();
        private static StateUpdater<int> s_setVisible;
        private static StateUpdater<int> s_setHidden;
        private static StateUpdater<bool> s_hide;
        private static TransitionStarter s_start;
        private static Action? s_whileRendering;

        private MountedTree? _mounted;

        public override void SetUp()
        {
            base.SetUp();
            s_log.Clear();
            s_whileRendering = null;
            s_rows = Rows;
        }

        public override void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            base.TearDown();
        }

        [Component(Compiler = false)]
        private static VNode Host((bool EachFrame, bool Hidden) start)
        {
            var (hidden, hide) = Hooks.UseState(start.Hidden);
            s_hide = hide;
            if (hidden) s_log.Add("hide");
            return V.Div(children: new VNode[]
            {
                V.Component(Visible, start.EachFrame, key: "visible"),
                V.Activity(hidden ? ActivityMode.Hidden : ActivityMode.Visible, new VNode[] { V.Component(Hidden, key: "hidden") }),
            });
        }

        [Component(Compiler = false)]
        private static VNode Visible(bool eachFrame)
        {
            var (value, set) = Hooks.UseState(0);
            s_setVisible = set;
            (_, s_start) = Hooks.UseTransition();
            Hooks.UseFrame(_ =>
            {
                if (eachFrame) set.Invoke(static last => last + 1);
            });
            if (value > 0) s_log.Add("visible");
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode Hidden()
        {
            var (value, set) = Hooks.UseState(0);
            s_setHidden = set;
            var rows = new VNode[s_rows];
            for (var i = 0; i < s_rows; i++)
            {
                rows[i] = V.Div(key: "row" + i, name: "row", children: new VNode[] { V.Component(Row, (i, value), key: "row") });
            }
            return V.Fragment(rows);
        }

        [Component(Compiler = false)]
        private static VNode Row((int Index, int Value) row)
        {
            if (row.Value == 0) return V.Div();
            s_log.Add("row" + row.Index);
            s_whileRendering?.Invoke();
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode DeferringHost()
            => V.Div(children: new VNode[] { V.Activity(ActivityMode.Hidden, new VNode[] { V.Component(DefersItsRows, key: "hidden") }) });

        [Component(Compiler = false)]
        private static VNode DefersItsRows()
        {
            var (value, set) = Hooks.UseState(0);
            s_setHidden = set;
            var deferred = Hooks.UseDeferredValue(value, 0);
            var rows = new VNode[Rows];
            for (var i = 0; i < Rows; i++)
            {
                rows[i] = V.Div(key: "row" + i, children: new VNode[] { deferred == 0 ? V.Div() : V.Component(RowThatDefers, i, key: "row") });
            }
            return V.Fragment(rows);
        }

        [Component(Compiler = false)]
        private static VNode RowThatDefers(int index)
        {
            s_log.Add("row" + index + ":" + Hooks.UseDeferredValue("value", "initial"));
            Busy();
            return V.Div();
        }

        private static void Busy()
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < RowMs)
            {
            }
        }

        private void Mount(bool eachFrame = false, bool hidden = true)
        {
            _mounted = V.Mount(Root, V.Component(Host, (eachFrame, hidden), key: "host"));
            Frames(8);
            s_log.Clear();
        }

        private void Frames(int count, Action? before = null)
        {
            for (var i = 0; i < count; i++)
            {
                before?.Invoke();
                Tick();
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Given_AVisibleUpdateEachFrame_When_AHiddenComponentUpdates_Then_ItRendersAmongThem(bool fromUseFrame)
        {
            // Arrange
            Mount(eachFrame: fromUseFrame);
            s_setHidden.Invoke(1);

            // Act
            Frames(4, fromUseFrame ? null : static () => s_setVisible.Invoke(static last => last + 1));

            // Assert
            Assert.That(s_log, Does.Contain("row0"));
        }

        [Test]
        public void Given_ASlowHiddenRenderLeftPartway_When_AVisibleComponentUpdates_Then_ItRendersAheadOfTheRest()
        {
            // Arrange
            Mount();
            s_whileRendering = Busy;
            s_setHidden.Invoke(1);
            Tick();
            s_setVisible.Invoke(1);

            // Act
            Frames(8);

            // Assert
            Assert.That(string.Join(" ", s_log), Is.EqualTo("row0 visible row0 row1 row2 row3"));
        }

        [Test]
        public void Given_ASlowHiddenRenderLeftPartway_When_OneUpdateInterruptsIt_Then_EachFrameStillRendersOneRowOfIt()
        {
            // Arrange
            Mount();
            s_whileRendering = Busy;
            s_setHidden.Invoke(1);
            Tick();
            s_setVisible.Invoke(1);

            // Act
            var frames = new List<string>();
            for (var i = 0; i < 12; i++)
            {
                s_log.Clear();
                Tick();
                var rows = s_log.FindAll(static entry => entry.StartsWith("row"));
                if (rows.Count > 0) frames.Add(string.Join(" ", rows));
            }

            // Assert
            Assert.That(string.Join(" | ", frames), Is.EqualTo("row0 | row1 | row2 | row3"));
        }

        [TestCase(3, false, false)]
        [TestCase(6, false, true)]
        [TestCase(6, true, true)]
        public void Given_ASlowHiddenRenderLeftPartway_When_AVisibleComponentUpdatesEachFrame_Then_ItEndsOnceItHasWaitedAsLongAsATransitionMay(
            int waitedSeconds, bool mountsRows, bool ends)
        {
            // Arrange
            Mount();
            s_whileRendering = Busy;
            if (mountsRows) s_rows = Rows + 2;
            s_setHidden.Invoke(1);
            Tick();
            Age(waitedSeconds);

            // Act
            Frames(8, static () => s_setVisible.Invoke(static last => last + 1));

            // Assert
            Assert.That(s_log.Contains("row" + (s_rows - 1)), Is.EqualTo(ends));
        }

        [Test]
        public void Given_AHiddenUpdateLongAfterTheLastOneEnded_When_ItRenders_Then_ItIsSliced()
        {
            // Arrange
            Mount();
            s_setHidden.Invoke(1);
            Age(6);
            Frames(4);
            s_log.Clear();
            s_whileRendering = Busy;
            s_setHidden.Invoke(2);

            // Act
            for (var i = 0; i < 4 && s_log.Count == 0; i++) Tick();

            // Assert
            Assert.That(string.Join(" ", s_log), Is.EqualTo("row0"));
        }

        [Test]
        public void Given_AHiddenRenderOfADeferredValue_When_ItGoesOnInLaterFrames_Then_EachRowItMountsTakesItsValueAtOnce()
        {
            // Arrange
            _mounted = V.Mount(Root, V.Component(DeferringHost));
            Frames(8);
            s_log.Clear();
            s_setHidden.Invoke(1);

            // Act
            Frames(12);

            // Assert
            Assert.That(string.Join(" ", s_log), Is.EqualTo("row0:value row1:value row2:value row3:value"));
        }

        // The hidden tier's work reads as queued that many seconds ago.
        private void Age(int seconds)
        {
            const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
            var scheduler = _mounted!.Root.Reconciler!.Context.BatchScheduler;
            var tier = scheduler.GetType().GetField("_hidden", Private)!.GetValue(scheduler)!;
            tier.GetType().GetField("_pendingSince", Private)!.SetValue(tier, scheduler.Host.Now - seconds * 1000.0);
        }

        [Test]
        public void Given_ASlowHiddenRender_When_ItAddsRowsOverSeveralFrames_Then_TheActivityHidesThem()
        {
            // Arrange
            Mount();
            s_whileRendering = Busy;
            s_rows = Rows + 2;
            s_setHidden.Invoke(1);

            // Act
            Frames(12);

            // Assert
            var rows = Root.Query<VisualElement>("row").ToList();
            Assert.That(rows.Count + " rows, " + rows.FindAll(static row => row.style.display == DisplayStyle.None).Count + " hidden",
                Is.EqualTo("6 rows, 6 hidden"));
        }

        // Rows of the state before the transition are not in the log.
        [TestCase(false, "row0 row1 row2 row3 hide row0 row1 row2 row3")]
        [TestCase(true, "row0 hide row0 row1 row2 row3")]
        public void Given_ATransitionLeftPartway_When_AnUpdateHidesItsTree_Then_OnlyAnUrgentOneGoesAheadOfIt(
            bool urgent, string expected)
        {
            // Arrange
            Mount(hidden: false);
            s_whileRendering = Busy;
            s_start.Invoke(static () => s_setHidden.Invoke(1));
            for (var i = 0; i < 4 && s_log.Count == 0; i++) Tick();

            // Act
            FiberWorkLoop.IsInDiscreteEvent = urgent;
            s_hide.Invoke(true);
            FiberWorkLoop.IsInDiscreteEvent = false;
            if (urgent) _mounted!.Root.Reconciler!.Context.BatchScheduler.FlushImmediate();
            Frames(12);

            // Assert
            Assert.That(string.Join(" ", s_log), Is.EqualTo(expected));
        }
    }
}
