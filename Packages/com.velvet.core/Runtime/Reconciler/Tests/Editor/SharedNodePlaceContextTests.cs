using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a component rendering on its own reads the Provider around its own place where one node instance
    /// stands at two places and the two show different things: a Suspense that has suspended at one of them alone, and
    /// an AnimatePresence whose removed child is still exiting at both.
    /// </summary>
    [TestFixture]
    internal sealed class SharedNodePlaceContextTests
    {
        private static readonly ComponentContext<string> s_theme = ComponentContext<string>.Create("default");
        private static readonly Dictionary<string, StateUpdater<int>> s_readersByMount = new();
        private static readonly Dictionary<string, MotionVariant> s_fade = new()
        {
            ["visible"] = "opacity-100",
            ["hidden"] = "opacity-0",
        };

        private static string s_reading;
        private static StateUpdater<bool> s_setShown;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_readersByMount.Clear();
            s_reading = null;
            s_setShown = default;
        }

        [TestCase("a")]
        [TestCase("b")]
        public void Given_OneSuspenseNodeUnderTwoProvidersSuspendedAtOne_When_TheReaderAtTheSecondRendersAlone_Then_ItReadsTheSecondsProvider(
            string suspendsAt)
        {
            // Arrange — the reader shown is the fallback's where the Suspense suspended and the primary's elsewhere.
            using var mounted = V.Mount(_root, V.Component(SharedSuspenseRender, suspendsAt, key: "root"));
            s_reading = null;

            // Act
            s_readersByMount["b"].Invoke(1);
            mounted.FlushStateForTest();

            // Assert — null where the reader did not render.
            Assert.That(s_reading, Is.EqualTo("b"));
        }

        [TestCase("a")]
        [TestCase("b")]
        public void Given_OnePresenceNodeUnderTwoProvidersWithItsChildExiting_When_AReaderInTheChildRendersAlone_Then_ItReadsItsPlacesProvider(
            string place)
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SharedPresenceRender, key: "root"));
            s_setShown.Invoke(false);
            mounted.FlushStateForTest();
            s_reading = null;

            // Act
            s_readersByMount[place].Invoke(1);
            mounted.FlushStateForTest();

            // Assert — null where the reader did not render, as where the child had left already.
            Assert.That(s_reading, Is.EqualTo(place));
        }

        // GREEN_ON_BASE(characterization): the base compares an element's own contentContainer with the container, which is one step too.
        // Comparing the end of the one's chain with the container itself reddens it.
        [Test]
        public void Given_OneReaderNodeInTwoPanelsAroundAScrollView_When_TheSecondReaderRendersAlone_Then_ItReadsTheSecondsProvider()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(SharedReaderInPanelsRender, key: "root"));
            s_reading = null;

            // Act
            s_readersByMount["b"].Invoke(1);
            mounted.FlushStateForTest();

            // Assert — null where the reader did not render.
            Assert.That(s_reading, Is.EqualTo("b"));
        }

        // Its children go to an element whose own children go to another.
        private sealed class ScrollingPanel : VisualElement
        {
            private readonly ScrollView _scrollView = new();

            public ScrollingPanel() => hierarchy.Add(_scrollView);

            public override VisualElement contentContainer => _scrollView;
        }

        [Component(Compiler = false)]
        private static VNode SharedReaderInPanelsRender()
        {
            var shared = V.Component(ReaderRender, key: "reader");
            return V.Fragment(children: new VNode[]
            {
                V.Provider(s_theme, "a", new VNode[] { V.Custom<ScrollingPanel>(children: new VNode[] { shared }) }),
                V.Provider(s_theme, "b", new VNode[] { V.Custom<ScrollingPanel>(children: new VNode[] { shared }) }),
            });
        }

        [Component(Compiler = false)]
        private static VNode SharedSuspenseRender(string suspendsAt)
            => PlacedTwice(V.Suspense(fallback: V.Component(ReaderRender, key: "reader"), children: new VNode[]
            {
                V.Component(SuspendingAtRender, suspendsAt, key: "gate"),
                V.Component(ReaderRender, key: "reader"),
            }));

        [Component(Compiler = false)]
        private static VNode SuspendingAtRender(string place)
        {
            var suspends = Hooks.UseContext(s_theme) == place;
            Hooks.Use<int>(_ => suspends ? new VelvetTaskCompletionSource<int>().Task : VelvetTask.FromResult(0), place);
            return V.Label(text: "gate");
        }

        [Component(Compiler = false)]
        private static VNode SharedPresenceRender()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return PlacedTwice(V.AnimatePresence(key: "presence", children: shown
                ? new VNode[]
                {
                    V.Motion(key: "child", variants: s_fade, animate: "visible", exit: "hidden",
                        transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false,
                        children: new VNode[] { V.Component(ReaderRender, key: "reader") }),
                }
                : Array.Empty<VNode>()));
        }

        private static VNode PlacedTwice(VNode shared)
            => V.Fragment(children: new VNode[]
            {
                V.Div(name: "a", children: new VNode[] { V.Provider(s_theme, "a", new[] { shared }) }),
                V.Div(name: "b", children: new VNode[] { V.Provider(s_theme, "b", new[] { shared }) }),
            });

        [Component(Compiler = false)]
        private static VNode ReaderRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_reading = Hooks.UseContext(s_theme);
            s_readersByMount.TryAdd(s_reading, setTick);
            return V.Label(text: s_reading + tick);
        }
    }
}
