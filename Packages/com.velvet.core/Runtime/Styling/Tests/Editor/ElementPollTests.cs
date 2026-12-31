using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies which panel an <see cref="ElementPoll"/> runs on: the one its element is on, from its start until it is
    /// stopped.
    /// </summary>
    [TestFixture]
    internal sealed class ElementPollTests
    {
        private HeadlessEditorPanelHost _host;
        private PanelPollProbe _panel;
        private VisualElement _element;
        private ElementPoll _poll;
        private int _runs;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            _panel = new PanelPollProbe(_host.Panel);
            _element = new VisualElement();
            _runs = 0;
            _poll = new ElementPoll(_element, () => _runs++, everyMs: 0, onChange: false);
        }

        [TearDown]
        public void TearDown() => _host.Dispose();

        [Test]
        public void Given_AStartedPollThatRan_When_ItIsStartedAgain_Then_ItWaitsOutItsInterval()
        {
            // Arrange
            _host.Root.Add(_element);
            var poll = new ElementPoll(_element, () => _runs++, everyMs: 1000, onChange: false);
            poll.Start();
            _panel.Tick(passes: 1);

            // Act
            poll.Start();
            _panel.Tick(passes: 1);

            // Assert
            Assert.That(_runs, Is.EqualTo(1));
        }

        [Test]
        public void Given_APollStartedOffEveryPanel_When_TheElementAttaches_Then_ItRunsOnThatPanel()
        {
            // Arrange
            _poll.Start();

            // Act
            _host.Root.Add(_element);
            _panel.Tick(passes: 1);

            // Assert
            Assert.That(_runs, Is.EqualTo(1));
        }

        [Test]
        public void Given_AStartedPoll_When_TheElementLeavesThePanel_Then_ItNoLongerRunsThere()
        {
            // Arrange
            _host.Root.Add(_element);
            _poll.Start();

            // Act
            _element.RemoveFromHierarchy();
            _panel.Tick(passes: 1);

            // Assert
            Assert.That(_runs, Is.Zero);
        }

        [Test]
        public void Given_AStoppedPoll_When_TheElementAttachesAgain_Then_ItDoesNotRun()
        {
            // Arrange
            _host.Root.Add(_element);
            _poll.Start();
            _poll.Stop();

            // Act
            _element.RemoveFromHierarchy();
            _host.Root.Add(_element);
            _panel.Tick(passes: 1);

            // Assert
            Assert.That(_runs, Is.Zero);
        }

        [Test]
        public void Given_AStoppedPoll_When_ItIsStartedAgain_Then_ItRuns()
        {
            // Arrange
            _host.Root.Add(_element);
            _poll.Start();
            _poll.Stop();

            // Act
            _poll.Start();
            _panel.Tick(passes: 1);

            // Assert
            Assert.That(_runs, Is.EqualTo(1));
        }
    }
}
