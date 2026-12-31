using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the poll <see cref="PanelScaleWatch"/> keeps on a panel: it runs only while an element is tracked
    /// there, and calls the tracked elements back only when the scale is no longer what it was as the poll started.
    /// </summary>
    [TestFixture]
    internal sealed class PanelScaleWatchPollTests
    {
        private HeadlessEditorPanelHost _host;
        private HeadlessEditorPanelHost _other;
        private VisualElement _element;
        private object _owner;
        private double _seconds;
        private int _resnaps;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            _other = new HeadlessEditorPanelHost();
            _element = new VisualElement();
            _host.Root.Add(_element);
            _owner = new object();
            _seconds = 1;
            _resnaps = 0;
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, () => _seconds);
        }

        [TearDown]
        public void TearDown()
        {
            _other.Dispose();
            _host.Dispose();
        }

        private void Track() => PanelScaleWatch.Track(_element, _owner, _ => _resnaps++);

        private void Tick(int passes)
        {
            for (var i = 0; i < passes; i++)
            {
                _seconds += 0.02;
                EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            }
        }

        private PanelTicker.Poll PollOnTheHost()
        {
            var watches = typeof(PanelScaleWatch).GetField("s_watches", BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);
            var args = new object[] { _host.Panel, null };
            watches.GetType().GetMethod("TryGetValue").Invoke(watches, args);
            return (PanelTicker.Poll)args[1].GetType().GetField("Poll").GetValue(args[1]);
        }

        private static void DoubleTheScale(IPanel panel)
        {
            var scale = panel.GetType().GetProperty("scale", BindingFlags.NonPublic | BindingFlags.Instance);
            scale.SetValue(panel, (float)scale.GetValue(panel) * 2f);
        }

        [Test]
        public void Given_ATrackedElement_When_ItIsUntracked_Then_ThePollHasStopped()
        {
            // Arrange
            Track();
            var poll = PollOnTheHost();

            // Act
            PanelScaleWatch.Untrack(_element, _owner);

            // Assert
            Assert.That(poll.Stopped, Is.True);
        }

        [Test]
        public void Given_ATrackedElement_When_ItMovesToAnotherPanel_Then_ThePollOfTheOneItLeftHasStopped()
        {
            // Arrange
            Track();
            var poll = PollOnTheHost();

            // Act
            _other.Root.Add(_element);

            // Assert
            Assert.That(poll.Stopped, Is.True);
        }

        [Test]
        public void Given_ATrackedElementTakenOffThePanel_When_TheScaleChanges_Then_ThePollHasStopped()
        {
            // Arrange
            Track();
            var poll = PollOnTheHost();
            _element.RemoveFromHierarchy();

            // Act
            DoubleTheScale(_host.Panel);
            Tick(passes: 1);

            // Assert
            Assert.That(poll.Stopped, Is.True);
        }

        [Test]
        public void Given_ATrackedElement_When_ThePanelTicksAtTheScaleItHad_Then_NothingIsResnapped()
        {
            // Arrange
            Track();

            // Act
            Tick(passes: 1);

            // Assert
            Assert.That(_resnaps, Is.Zero);
        }

        // A panel laid over another takes its scale from that one, whose change leaves this panel's version still.
        [Test]
        public void Given_AStillPanelLaidOverAnother_When_TheOtherChangesScale_Then_TheNextIntervalResnaps()
        {
            // Arrange
            _host.Panel.GetType().GetField("overlayedOverPanel", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(_host.Panel, _other.Panel);
            Track();
            Tick(passes: 5);

            // Act
            DoubleTheScale(_other.Panel);
            Tick(passes: 1);

            // Assert
            Assert.That(_resnaps, Is.EqualTo(1));
        }
    }
}
