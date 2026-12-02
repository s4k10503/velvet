using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins where an error goes that an element of a boundary's fallback throws in a commit — as it attaches to the
    /// panel, as its <c>refCallback:</c> is set up, or as the cleanup of a ref a later render replaces or drops runs: to
    /// that boundary, which has caught and takes it again, as React captures a placement's or a ref's error from the
    /// element's nearest mounted ancestor and a boundary with <c>getDerivedStateFromError</c> takes it whether or not it
    /// has caught. The boundary reports the error after the one it caught first, and nothing is reported as uncaught.
    /// </summary>
    /// <remarks>
    /// The tree mounts on a real panel, which is what runs an attach callback.
    /// </remarks>
    [TestFixture]
    internal sealed class FallbackElementCommitErrorTests
    {
        private HeadlessEditorPanelHost _host;
        private VisualElement _mountPoint;
        private static bool s_thrown;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            _mountPoint = new VisualElement();
            _host.Root.Add(_mountPoint);
            s_thrown = false;
        }

        [TearDown]
        public void TearDown()
        {
            _host?.Dispose();
            _host = null;
        }

        // Each thrower below throws the first time it is reached in a case alone, so a fallback the boundary mounts again
        // after taking the error does not throw it again.
        private static void ThrowOnce(string message)
        {
            if (s_thrown) return;
            s_thrown = true;
            throw new InvalidOperationException(message);
        }

        // Stands in for a V.Custom<T> whose element registers a panel-attach callback that throws.
        internal sealed class FirstAttachThrower : VisualElement
        {
            public FirstAttachThrower() => RegisterCallback<AttachToPanelEvent>(_ => ThrowOnce("attach:" + name));
        }

        private static readonly Func<VisualElement, Action> s_setupThrowsOnce = element =>
        {
            ThrowOnce("ref:" + element.name);
            return null;
        };

        private static readonly Func<VisualElement, Action> s_cleanupThrowsOnce = element => () => ThrowOnce("ref:" + element.name);

        private static readonly Func<VisualElement, Action> s_quietRef = _ => null;

        private MountedTree Mount(EventLog log, VNode tree)
            => V.Mount(_mountPoint, log.Provide(tree), log.ReportingErrors());

        [Component]
        private static VNode ThrowsInRenderWhenTold()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            return throws ? throw new InvalidOperationException("render:Child") : V.Div();
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAnAttachThrower()
        {
            Hooks.UseFallback(_ => V.Custom<FirstAttachThrower>(name: "F"));
            return V.Component(ThrowsInRenderWhenTold, key: "child");
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackElementThrowsAsItAttaches_When_ItCatchesAChildsRenderError_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(FallsBackToAnAttachThrower, key: "b"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:render:Child caught:B:attach:F"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAnElementWhoseRefSetupThrows()
        {
            Hooks.UseFallback(_ => V.Div(name: "F", refCallback: s_setupThrowsOnce));
            return V.Component(ThrowsInRenderWhenTold, key: "child");
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackElementsRefThrowsAsItIsSetUp_When_ItCatchesAChildsRenderError_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(FallsBackToAnElementWhoseRefSetupThrows, key: "b"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:render:Child caught:B:ref:F"));
        }

        // The fallback's element keeps its ref until the boundary's state moves on, which replaces it.
        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAnElementWhoseRefIsReplaced()
        {
            var (moved, _) = EventLog.UseState("Moved", false);
            Hooks.UseFallback(_ => V.Div(name: "F", refCallback: moved ? s_quietRef : s_cleanupThrowsOnce));
            return V.Component(ThrowsInRenderWhenTold, key: "child");
        }

        [Test]
        public void Given_ABoundaryShowingItsFallback_When_ARenderReplacesTheRefOfAFallbackElementWhoseCleanupThrows_Then_TheBoundaryReportsIt()
        {
            // Arrange — the boundary shows its fallback for the child's render error
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(FallsBackToAnElementWhoseRefIsReplaced, key: "b"));
            log.Setter<bool>("Throws").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Moved").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:ref:F"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAnElementWhoseRefIsDropped()
        {
            var (moved, _) = EventLog.UseState("Moved", false);
            Hooks.UseFallback(_ => V.Div(name: "F", refCallback: moved ? null : s_cleanupThrowsOnce));
            return V.Component(ThrowsInRenderWhenTold, key: "child");
        }

        [Test]
        public void Given_ABoundaryShowingItsFallback_When_ARenderDropsTheRefOfAFallbackElementWhoseCleanupThrows_Then_TheBoundaryReportsIt()
        {
            // Arrange — the boundary shows its fallback for the child's render error
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(FallsBackToAnElementWhoseRefIsDropped, key: "b"));
            log.Setter<bool>("Throws").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Moved").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:ref:F"));
        }
    }
}
