using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that what Velvet watches on an element, it watches by a poll of the panel's <see cref="PanelTicker"/>,
    /// which rests while the panel does.
    /// </summary>
    internal sealed class ElementWatchTickerTests : PanelTestBase
    {
        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        // How many polls run on the panel with as many leaves of className mounted.
        private int RunningWith(int leaves, string className)
        {
            _mounted = V.Mount(_window.rootVisualElement, V.Div(className: "@container w-[200px] h-[100px]", children:
                Enumerable.Range(0, leaves).Select(i => (VNode)V.Div(key: i.ToString(), className: className)).ToArray()));
            ForcePanelUpdate(_window.rootVisualElement.panel);
            var running = new PanelPollProbe(_window.rootVisualElement.panel).Running;
            _mounted.Dispose();
            _mounted = null;
            return running;
        }

        [TestCase("ring-2")]
        [TestCase("backdrop-blur-sm")]
        [TestCase("w-[2em]")]
        [TestCase("bg-inherit")]
        [TestCase("@sm:w-[10px]")]
        [TestCase("w-[var(--gap)]")]
        public void Given_AClassVelvetWatchesAnElementFor_When_OneMoreElementHasIt_Then_OneMorePollRunsOnThePanel(
            string className)
        {
            // Arrange
            var one = RunningWith(1, className);

            // Act
            var two = RunningWith(2, className);

            // Assert
            Assert.That(two - one, Is.EqualTo(1));
        }
    }
}
