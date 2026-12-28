using System.Reflection;
using NUnit.Framework;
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
        public void Given_AnElementTheScaleWatchTracks_When_ItIsUntracked_Then_ThePanelsScalePollHasStopped()
        {
            // Arrange
            var element = new VisualElement();
            _host.Root.Add(element);
            var owner = new object();
            PanelScaleWatch.Track(element, owner, _ => { });
            var watch = WatchOf(typeof(PanelScaleWatch), "s_watches");
            var poll = (PanelTicker.Poll)watch.GetType().GetField("Poll").GetValue(watch);

            // Act
            PanelScaleWatch.Untrack(element, owner);

            // Assert
            Assert.That(poll.Stopped, Is.True);
        }

        private object WatchOf(System.Type type, string table)
        {
            var watches = type.GetField(table, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var args = new object[] { _host.Panel, null };
            watches.GetType().GetMethod("TryGetValue").Invoke(watches, args);
            return args[1];
        }
    }
}
