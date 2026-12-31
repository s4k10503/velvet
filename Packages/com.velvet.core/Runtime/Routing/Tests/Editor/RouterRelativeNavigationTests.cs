using NUnit.Framework;
using Velvet;
using static Velvet.Tests.RouteTestStubs;

namespace Velvet.Tests
{
    [TestFixture]
    internal sealed class RouterRelativeNavigationTests
    {
        [TearDown]
        public void TearDown()
        {
            Router.Current?.Dispose();
        }

        private static Router BuildTree()
            => new Router(new[]
            {
                Route("/", children: new[]
                {
                    Route("users", children: new[]
                    {
                        Route("profile"),
                        Route("settings"),
                    }),
                    Route("about"),
                }),
            });

        private static Router BuildMultiSegmentTree()
            => new Router(new[]
            {
                Route("/", children: new[]
                {
                    Route("team/:id/settings"),
                }),
            });

        private static Router BuildNestedTree()
            => new Router(new[]
            {
                Route("/", children: new[]
                {
                    Route("users", children: new[]
                    {
                        Route("profile"),
                    }),
                }),
            });

        // GREEN_ON_BASE(refactor): each row is a case the base runs as a method of its own.
        [TestCase("/users/profile", "/about", "/about", TestName = "Given_CurrentLocation_When_ResolvingAbsolutePath_Then_PassesThroughUnchanged")]
        [TestCase("/users/profile", ".", "/users/profile", TestName = "Given_CurrentLocation_When_ResolvingDot_Then_ResolvesToCurrentPath")]
        [TestCase("/users/profile", "..", "/users", TestName = "Given_CurrentLocation_When_ResolvingDotDot_Then_DropsLastSegment")]
        [TestCase("/users/profile", "../settings", "/users/settings",
            TestName = "Given_CurrentLocation_When_ResolvingDotDotSibling_Then_ResolvesAgainstParent")]
        [TestCase("/users", "profile", "/users/profile", TestName = "Given_CurrentLocation_When_ResolvingBareSegment_Then_AppendsToCurrentPath")]
        public void Given_CurrentLocation_When_ResolvingATarget_Then_ItIsResolvedAgainstTheLocation(
            string location, string target, string expected)
        {
            // Arrange
            var router = BuildTree();
            router.NavigateSync(location);

            // Act
            var resolved = router.ResolvePath(target);

            // Assert
            Assert.That(resolved, Is.EqualTo(expected));
        }

        [Test]
        public void Given_CurrentLocation_When_NavigatingToRelativeSibling_Then_CommitsResolvedPath()
        {
            // Arrange
            var router = BuildTree();
            router.NavigateSync("/users/profile");

            // Act
            var result = router.NavigateSync("../settings");
            Assume.That(result, Is.EqualTo(NavigationResult.Success), "Precondition: the relative navigation succeeded");

            // Assert
            Assert.That(router.CurrentLocation.Path, Is.EqualTo("/users/settings"));
        }

        // GREEN_ON_BASE(refactor): each row is a case the base runs as a method of its own.
        [TestCase("..", "/", TestName = "Given_MultiSegmentRoute_When_ResolvingDotDot_Then_DropsWholeRouteNotOneSegment")]
        [TestCase("../about", "/about", TestName = "Given_MultiSegmentRoute_When_ResolvingDotDotSibling_Then_AppendsToParentRouteBase")]
        public void Given_MultiSegmentRoute_When_ResolvingDotDot_Then_ResolvesAgainstTheParentRoute(
            string target, string expected)
        {
            // Arrange
            var router = BuildMultiSegmentTree();
            var nav = router.NavigateSync("/team/9/settings");
            Assume.That(nav, Is.EqualTo(NavigationResult.Success), "Precondition: navigated to the multi-segment route");

            // Act
            var resolved = router.ResolvePath(target);

            // Assert
            Assert.That(resolved, Is.EqualTo(expected));
        }

        // GREEN_ON_BASE(refactor): each row is a case the base runs as a method of its own.
        [TestCase(1, "/", TestName = "Given_NestedLocation_When_ResolvingDotDotAnchoredAtParentRoute_Then_DropsToGrandparent")]
        [TestCase(2, "/users", TestName = "Given_NestedLocation_When_ResolvingDotDotAnchoredAtLeaf_Then_DropsToParentRoute")]
        public void Given_NestedLocation_When_ResolvingDotDotAnchoredAtARoute_Then_DropsToTheRouteAboveIt(
            int baseRouteIndex, string expected)
        {
            // Arrange
            var router = BuildNestedTree();
            var nav = router.NavigateSync("/users/profile");
            Assume.That(nav, Is.EqualTo(NavigationResult.Success), "Precondition: navigated to the nested leaf");

            // Act
            var resolved = router.ResolvePath("..", baseRouteIndex: baseRouteIndex);

            // Assert
            Assert.That(resolved, Is.EqualTo(expected));
        }
    }
}
