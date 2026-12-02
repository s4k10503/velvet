using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that StyleTransitionBehavior.Unwatch, which FiberElementCleaner calls on the elements it tears down,
    /// allocates nothing for an element nothing watched.
    /// </summary>
    internal sealed class StyleTransitionUnwatchTests
    {
        private const int Elements = 1024;

        private static readonly EventCallback<ClickEvent> s_ignore = _ => { };

        private static object s_sink;

        private VisualElement[] _elements;

        // A bubble-up callback gives each element a callback registry, with no trickle-down callback in it.
        private void Fresh()
        {
            _elements = new VisualElement[Elements];
            for (var i = 0; i < Elements; i++)
            {
                var element = new VisualElement();
                element.RegisterCallback(s_ignore);
                _elements[i] = element;
            }
        }

        private void UnwatchAll()
        {
            for (var i = 0; i < _elements.Length; i++)
            {
                StyleTransitionBehavior.Unwatch(_elements[i]);
            }
        }

        [Test]
        public void Given_ElementsWithABubbleUpCallbackNothingWatched_When_TheyAreUnwatched_Then_NothingIsAllocated()
        {
            // Arrange — the first Unwatch runs the static constructors it reaches outside any window.
            StyleTransitionBehavior.Unwatch(new VisualElement());
            var canary = GCAllocationProbe.MedianBlocksDuring(() => s_sink = new object());

            // Act
            var blocks = GCAllocationProbe.MedianBlocksDuring(Fresh, UnwatchAll);

            // Assert — -1 where the probe sees no allocation at all.
            Assert.That(canary > 0 ? blocks : -1, Is.EqualTo(0));
        }
    }
}
