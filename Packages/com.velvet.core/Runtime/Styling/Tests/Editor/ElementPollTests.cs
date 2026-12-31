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
        private HeadlessEditorPanelHost _other;
        private PanelPollProbe _panel;
        private PanelPollProbe _otherPanel;
        private VisualElement _element;
        private ElementPoll _poll;
        private int _runs;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            _other = new HeadlessEditorPanelHost();
            _panel = new PanelPollProbe(_host.Panel);
            _otherPanel = new PanelPollProbe(_other.Panel);
            _element = new VisualElement();
            _runs = 0;
            _poll = new ElementPoll(_element, () => _runs++, everyMs: 0, onChange: false);
        }

        [TearDown]
        public void TearDown()
        {
            _other.Dispose();
            _host.Dispose();
        }

        [Test]
        public void Given_AnElementOnAPanel_When_ItsPollIsStartedTwice_Then_ItRunsOnceAPass()
        {
            // Arrange
            _host.Root.Add(_element);

            // Act
            _poll.Start();
            _poll.Start();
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
        public void Given_AStartedPoll_When_TheElementMovesToAnotherPanel_Then_ItNoLongerRunsOnTheOneItLeft()
        {
            // Arrange
            _host.Root.Add(_element);
            _poll.Start();

            // Act
            _other.Root.Add(_element);
            _panel.Tick(passes: 1);

            // Assert
            Assert.That(_runs, Is.Zero);
        }

        [Test]
        public void Given_AStartedPoll_When_TheElementMovesToAnotherPanel_Then_ItRunsThere()
        {
            // Arrange
            _host.Root.Add(_element);
            _poll.Start();

            // Act
            _other.Root.Add(_element);
            _otherPanel.Tick(passes: 1);

            // Assert
            Assert.That(_runs, Is.EqualTo(1));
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
