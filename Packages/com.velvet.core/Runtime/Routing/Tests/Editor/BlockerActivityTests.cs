#nullable enable
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;
using static Velvet.Tests.RouteTestStubs;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a Blocker inside a V.Activity is registered while the Activity shows it, as React Router 7.9.4's
    /// useBlocker, which registers in a passive effect, is inside React's.
    /// </summary>
    internal sealed class BlockerActivityTests
    {
        private static StateUpdater<bool> s_setHidden;
        private static StateUpdater<bool> s_revise;

        private MountedTree? _mounted;
        private Router _router = null!;

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            Router.Current?.Dispose();
        }

        [Component(Compiler = false)]
        private static VNode Page(bool startsHidden)
        {
            var (hidden, setHidden) = Hooks.UseState(startsHidden);
            s_setHidden = setHidden;
            return V.Activity(hidden ? ActivityMode.Hidden : ActivityMode.Visible, new VNode[] { V.Component(Form, key: "form") });
        }

        [Component(Compiler = false, Memoize = true)]
        private static VNode Form()
        {
            var (revised, revise) = Hooks.UseState(false);
            s_revise = revise;
            Hooks.UseBlocker(_ => true, revised);
            return V.Div();
        }

        private void Mount(bool hidden)
        {
            _router = BuildRouter("/home", Route("home", element: V.Component(Page, hidden, key: "page")), Route("other"));
            _mounted = V.Mount(new VisualElement(), V.RouterProvider(_router));
            _mounted.DrainForTest();
        }

        private void Set(StateUpdater<bool> setter, bool value)
        {
            setter.Invoke(value);
            _mounted!.DrainForTest();
        }

        [Test]
        public void Given_ABlockingForm_When_ItsActivityHides_Then_ANavigationCommits()
        {
            // Arrange
            Mount(hidden: false);
            Set(s_setHidden, true);

            // Act
            var result = _router.NavigateSync("/other");

            // Assert
            Assert.That(result, Is.EqualTo(NavigationResult.Success));
        }

        [Test]
        public void Given_ABlockingFormMountedHidden_When_Navigating_Then_TheNavigationCommits()
        {
            // Arrange
            Mount(hidden: true);

            // Act
            var result = _router.NavigateSync("/other");

            // Assert
            Assert.That(result, Is.EqualTo(NavigationResult.Success));
        }

        [Test]
        public void Given_AHiddenBlockingForm_When_ItRendersWithNewDeps_Then_ANavigationStillCommits()
        {
            // Arrange
            Mount(hidden: true);
            Set(s_revise, true);

            // Act
            var result = _router.NavigateSync("/other");

            // Assert
            Assert.That(result, Is.EqualTo(NavigationResult.Success));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Given_AHiddenBlockingForm_When_ItsActivityShows_Then_ANavigationIsBlocked(bool mountedHidden)
        {
            // Arrange
            Mount(mountedHidden);
            if (!mountedHidden) Set(s_setHidden, true);
            Set(s_setHidden, false);

            // Act
            var result = _router.NavigateSync("/other");

            // Assert
            Assert.That(result, Is.EqualTo(NavigationResult.Blocked));
        }
    }
}
