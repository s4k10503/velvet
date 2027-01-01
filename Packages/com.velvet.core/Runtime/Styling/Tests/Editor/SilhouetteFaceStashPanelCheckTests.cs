using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies which panel's poll carries a face stash: the panel of the element it watches, joined when
    /// the watch starts and left when the stash is abandoned.
    /// </summary>
    internal sealed class SilhouetteFaceStashPanelCheckTests : PanelTestBase
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        private VisualElement Attached()
        {
            var element = new VisualElement();
            _window.rootVisualElement.Add(element);
            return element;
        }

        private static void Watch(SilhouetteFaceStash stash, VisualElement element)
            => typeof(SilhouetteFaceStash).GetMethod("Watch", Private).Invoke(stash, new object[] { element });

        private static object CheckedBy(SilhouetteFaceStash stash)
            => typeof(SilhouetteFaceStash).GetField("_checkedBy", Private).GetValue(stash);

        // GREEN_ON_BASE(characterization): the base has a face stash checked by the panel its element is on.
        [Test]
        public void Given_AnElementOnAPanel_When_AStashWatchesIt_Then_TheStashIsCheckedByThatPanel()
        {
            // Arrange
            var element = Attached();
            var stash = new SilhouetteFaceStash();

            // Act
            Watch(stash, element);

            // Assert
            Assert.That(CheckedBy(stash), Is.SameAs(element.panel));
        }

        [Test]
        public void Given_ThePanelsOnlyStash_When_ItIsAbandoned_Then_ThePanelsPollStops()
        {
            // Arrange
            var element = Attached();
            var stash = new SilhouetteFaceStash();
            var probe = new PanelPollProbe(element.panel);
            var before = probe.Running;
            Watch(stash, element);
            var started = probe.Running - before;

            // Act
            stash.Abandon(element);

            // Assert
            Assert.That(started == 1 ? probe.Running - before : -1, Is.Zero);
        }
    }
}
