using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies when a poll started on a panel's <see cref="PanelTicker"/> runs: at its own interval, and, where it
    /// waits for the panel to change, for each change and the pass after it, and otherwise only once the panel has been
    /// still for the recheck interval.
    /// </summary>
    [TestFixture]
    internal sealed class PanelTickerTests
    {
        private HeadlessEditorPanelHost _host;
        private double _seconds;
        private int _runs;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            _seconds = 1;
            _runs = 0;
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, () => _seconds);
        }

        [TearDown]
        public void TearDown() => _host.Dispose();

        private void Tick(int passes, long everyMs)
        {
            for (var i = 0; i < passes; i++)
            {
                _seconds += everyMs / 1000.0;
                EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            }
        }

        private static void DoubleTheScale(IPanel panel)
        {
            var scale = panel.GetType().GetProperty("scale", BindingFlags.NonPublic | BindingFlags.Instance);
            scale.SetValue(panel, (float)scale.GetValue(panel) * 2f);
        }

        private PanelTicker.Poll StartWaitingPoll()
            => PanelTicker.Start(_host.Panel, () => _runs++, everyMs: 0, onChange: true);

        [Test]
        public void Given_APollWaitingForAChange_When_AStillPanelTicks_Then_ItRunsForTheStartAndOnceMoreAfterIt()
        {
            // Arrange
            StartWaitingPoll();

            // Act
            Tick(passes: 5, everyMs: 10);

            // Assert
            Assert.That(_runs, Is.EqualTo(2));
        }

        [Test]
        public void Given_APollRestingOnAStillPanel_When_ThePanelChanges_Then_ItRunsForTheChangeAndOnceMoreAfterIt()
        {
            // Arrange
            StartWaitingPoll();
            Tick(passes: 5, everyMs: 10);
            _runs = 0;

            // Act
            _host.Root.Add(new VisualElement());
            Tick(passes: 5, everyMs: 10);

            // Assert
            Assert.That(_runs, Is.EqualTo(2));
        }

        [Test]
        public void Given_APollRestingOnAStillPanel_When_TheRecheckIntervalPasses_Then_ItRunsOnce()
        {
            // Arrange
            StartWaitingPoll();
            Tick(passes: 5, everyMs: 10);
            _runs = 0;

            // Act
            Tick(passes: 1, everyMs: PanelTicker.RecheckMs * 2);

            // Assert
            Assert.That(_runs, Is.EqualTo(1));
        }

        [Test]
        public void Given_APollWithoutARecheckRestingOnAStillPanel_When_TheRecheckIntervalPasses_Then_ItDoesNotRun()
        {
            // Arrange
            PanelTicker.Start(_host.Panel, () => _runs++, everyMs: 0, onChange: true, rechecks: false);
            Tick(passes: 5, everyMs: 10);
            _runs = 0;

            // Act
            Tick(passes: 1, everyMs: PanelTicker.RecheckMs * 2);

            // Assert
            Assert.That(_runs, Is.Zero);
        }

        [TestCase(10)]
        [TestCase(1000)]
        public void Given_PollsThatCameToRestTogether_When_TheRecheckIntervalPasses_Then_NoFrameRunsMoreThanAFewOfThem(
            int frameBeforeMs)
        {
            // Arrange
            for (var i = 0; i < 50; i++)
            {
                StartWaitingPoll();
            }
            Tick(passes: 5, everyMs: 10);
            Tick(passes: 1, everyMs: frameBeforeMs);
            var most = 0;

            // Act
            for (var i = 0; i < 50; i++)
            {
                _runs = 0;
                Tick(passes: 1, everyMs: 10);
                most = Mathf.Max(most, _runs);
            }

            // Assert
            Assert.That(most, Is.InRange(1, 4));
        }

        // GREEN_ON_BASE(characterization): the base runs every poll by the ticker's item, scheduled for the next pass.
        [Test]
        public void Given_APanelWithoutPolls_When_AnItemOfAPassStartsOne_Then_ItDoesNotRunInThatPass()
        {
            // Arrange
            _host.Root.schedule.Execute(() => StartWaitingPoll());

            // Act
            Tick(passes: 1, everyMs: 10);

            // Assert
            Assert.That(ScheduledItem().isActive ? _runs : -1, Is.Zero);
        }

        // A panel laid over another takes its scale from that one, whose change leaves this panel's version still.
        [Test]
        public void Given_APollRestingOnAPanelLaidOverAnother_When_TheOtherChangesScale_Then_ItRunsForTheChangeAndOnceMoreAfterIt()
        {
            // Arrange
            using var other = new HeadlessEditorPanelHost();
            _host.Panel.GetType().GetField("overlayedOverPanel", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(_host.Panel, other.Panel);
            StartWaitingPoll();
            Tick(passes: 5, everyMs: 10);
            _runs = 0;

            // Act
            DoubleTheScale(other.Panel);
            Tick(passes: 5, everyMs: 10);

            // Assert
            Assert.That(_runs, Is.EqualTo(2));
        }

        [Test]
        public void Given_APollWithAnInterval_When_ThePanelTicksWithinIt_Then_ItRunsOncePerInterval()
        {
            // Arrange
            PanelTicker.Start(_host.Panel, () => _runs++, everyMs: 15, onChange: false);

            // Act
            Tick(passes: 6, everyMs: 10);

            // Assert
            Assert.That(_runs, Is.EqualTo(3));
        }

        [Test]
        public void Given_APollWithAnInterval_When_ThePanelsClockIsSetBack_Then_ItStillRuns()
        {
            // Arrange
            PanelTicker.Start(_host.Panel, () => _runs++, everyMs: 15, onChange: false);
            _seconds = 100;
            Tick(passes: 1, everyMs: 10);
            _runs = 0;
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, () => _seconds - 99);

            // Act
            Tick(passes: 1, everyMs: 10);

            // Assert
            Assert.That(_runs, Is.EqualTo(1));
        }

        [Test]
        public void Given_APollAnEarlierOneStops_When_ThePanelTicks_Then_ItDoesNotRun()
        {
            // Arrange
            PanelTicker.Poll stopped = null;
            PanelTicker.Start(_host.Panel, () => stopped.Stop(), everyMs: 0, onChange: false);
            stopped = PanelTicker.Start(_host.Panel, () => _runs++, everyMs: 0, onChange: false);

            // Act
            Tick(passes: 1, everyMs: 10);

            // Assert
            Assert.That(_runs, Is.Zero);
        }

        [Test]
        public void Given_APanelWhosePollsAllStopped_When_AnotherPollStarts_Then_ItRuns()
        {
            // Arrange
            PanelTicker.Start(_host.Panel, () => { }, everyMs: 0, onChange: false).Stop();
            Tick(passes: 2, everyMs: 10);

            // Act
            PanelTicker.Start(_host.Panel, () => _runs++, everyMs: 0, onChange: false);
            Tick(passes: 1, everyMs: 10);

            // Assert
            Assert.That(_runs, Is.EqualTo(1));
        }

        [Test]
        public void Given_APollWithAnInterval_When_ThePanelTicksTwiceAtOneTime_Then_ItRunsOnce()
        {
            // Arrange
            PanelTicker.Start(_host.Panel, () => _runs++, everyMs: 15, onChange: false);

            // Act
            Tick(passes: 2, everyMs: 0);

            // Assert
            Assert.That(_runs, Is.EqualTo(1));
        }

        [Test]
        public void Given_APanelsOnlyPollStopped_When_ThePanelTicks_Then_ItsScheduledItemIsPaused()
        {
            // Arrange
            PanelTicker.Start(_host.Panel, () => { }, everyMs: 0, onChange: false).Stop();

            // Act
            Tick(passes: 1, everyMs: 10);

            // Assert
            Assert.That(ScheduledItem().isActive, Is.False);
        }

        private IVisualElementScheduledItem ScheduledItem()
        {
            var tickers = typeof(PanelTicker).GetField("s_tickers", BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);
            var args = new object[] { _host.Panel, null };
            tickers.GetType().GetMethod("TryGetValue").Invoke(tickers, args);
            return (IVisualElementScheduledItem)typeof(PanelTicker)
                .GetField("_item", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(args[1]);
        }
    }
}
