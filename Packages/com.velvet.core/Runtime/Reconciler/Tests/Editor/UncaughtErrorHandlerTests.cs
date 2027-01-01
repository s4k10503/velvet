using System.Collections.Generic;
using NUnit.Framework;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies <see cref="MountOptions.OnUncaughtError"/>, over the components <see cref="UncaughtErrorRootTests"/>
    /// declares.
    /// <list type="bullet">
    /// <item>It is called once the tree has unmounted, its effects cleaned up, with an empty boundary name and the
    /// component stack starting at the component that threw.</item>
    /// <item>An effect cleanup that throws during that unmount is reported after the error the unmount is for, and
    /// those that throw while the handle is disposed are reported once every cleanup has run, a boundary the
    /// disposal tears down catching none of them.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class UncaughtErrorHandlerTests
    {
        private readonly List<string> _reports = new();
        [SetUp]
        public void SetUp()
        {
            _reports.Clear();
            UncaughtErrorRootTests.ResetComponents();
        }

        private static TestRenderer MountThrowerBesideProbe(System.Action<System.Exception, ErrorInfo> onUncaughtError)
            => TestRenderer.Create(V.Component(UncaughtErrorRootTests.ThrowerBesideProbeRender, key: "host"),
                new MountOptions { OnUncaughtError = onUncaughtError });

        private static void RenderAnUpdate(TestRenderer mounted)
        {
            mounted.Act(() => UncaughtErrorRootTests.s_setTick.Invoke(1));
        }

        [Test]
        public void Given_AnOnUncaughtErrorHandler_When_AChildsUpdateRenderThrows_Then_ItIsHandedNoBoundaryName()
        {
            // Arrange
            using var mounted = MountThrowerBesideProbe((_, info) => _reports.Add($"[{info.ErrorBoundary}]"));
            UncaughtErrorRootTests.s_throws = true;

            // Act
            RenderAnUpdate(mounted);

            // Assert
            Assert.That(string.Join(" / ", _reports), Is.EqualTo("[]"));
        }

        [Test]
        public void Given_AnOnUncaughtErrorHandler_When_AChildsUpdateRenderThrows_Then_ItsStackStartsAtTheComponentThatThrew()
        {
            // Arrange
            using var mounted = MountThrowerBesideProbe((_, info) => _reports.Add(info.ComponentStack.Split('\n')[0]));
            UncaughtErrorRootTests.s_throws = true;

            // Act
            RenderAnUpdate(mounted);

            // Assert
            Assert.That(string.Join(" / ", _reports), Is.EqualTo("    at UncaughtErrorRootTests.ThrowingRender"));
        }

        // React calls onUncaughtError in the commit that unmounts the tree and runs the unmounted components' passive
        // cleanups after that commit, so the handler runs ahead of the sibling's cleanup.
        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_AnOnUncaughtErrorHandler_When_AChildsUpdateRenderThrows_Then_ASiblingsEffectHasNotBeenCleanedUpWhenItIsCalled()
        {
            // Arrange
            using var mounted = MountThrowerBesideProbe((_, _) => _reports.Add($"{UncaughtErrorRootTests.s_cleanups}"));
            mounted.Act();
            UncaughtErrorRootTests.s_throws = true;

            // Act
            RenderAnUpdate(mounted);

            // Assert
            Assert.That(string.Join(" / ", _reports), Is.EqualTo("0"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ACleanupThatThrowsWhileTheTreeUnmounts_When_AChildsUpdateRenderThrows_Then_TheRenderErrorIsReportedFirst()
        {
            // Arrange
            using var mounted = TestRenderer.Create(
                V.Component(UncaughtErrorRootTests.ThrowerBesideThrowingCleanupRender, key: "host"),
                new MountOptions { OnUncaughtError = (exception, _) => _reports.Add(exception.Message) });
            mounted.Act();
            UncaughtErrorRootTests.s_throws = true;

            // Act
            RenderAnUpdate(mounted);

            // Assert
            Assert.That(string.Join(" / ", _reports),
                Is.EqualTo($"{UncaughtErrorRootTests.RenderMessage} / {UncaughtErrorRootTests.CleanupMessage}"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_TwoEffectCleanupsThatThrow_When_TheTreeIsDisposed_Then_EachIsReportedOnceBothHaveRun()
        {
            // Arrange — each entry is how many cleanups had run when the handler was called
            var mounted = TestRenderer.Create(V.Component(UncaughtErrorRootTests.TwoThrowingCleanupsRender, key: "host"),
                new MountOptions { OnUncaughtError = (_, _) => _reports.Add($"{UncaughtErrorRootTests.s_cleanups}") });
            mounted.Act();

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(string.Join(" / ", _reports), Is.EqualTo("2 / 2"));
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ABoundaryWhoseChildsCleanupThrows_When_TheTreeIsDisposed_Then_TheHandlerIsHandedIt()
        {
            // Arrange — the boundary is torn down by the same disposal, so it is no ancestor left to catch
            var mounted = TestRenderer.Create(V.Div(children: new VNode[]
                {
                    V.Component(UncaughtErrorRootTests.BoundaryAroundAThrowingCleanupRender, key: "boundary"),
                }),
                new MountOptions { OnUncaughtError = (exception, _) => _reports.Add(exception.Message) });
            mounted.Act();

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(string.Join(" / ", _reports), Is.EqualTo(UncaughtErrorRootTests.CleanupMessage));
        }
    }
}
