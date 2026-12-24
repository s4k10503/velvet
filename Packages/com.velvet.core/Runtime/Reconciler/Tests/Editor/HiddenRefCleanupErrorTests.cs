using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies a <c>Suspense</c> hiding a <c>refCallback:</c> whose cleanup throws: React searches for a boundary
    /// upwards from the element, so one inside the hidden tree takes the error and shows its fallback once revealed.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenRefCleanupErrorTests
    {
        private static StateUpdater<int> s_setOwn;
        private static VelvetTaskCompletionSource<int> s_source;
        private static readonly Func<VisualElement, Action> s_throwingRef =
            _ => () => throw new InvalidOperationException("hidden ref cleanup");

        [Component(Compiler = false)]
        private static VNode Holder() => V.Div(refCallback: s_throwingRef);

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode Boundary()
        {
            Hooks.UseFallback(_ => V.Label(text: "caught"));
            return V.Component(Holder, key: "holder");
        }

        [Component]
        private static VNode Reader()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_setOwn = setOwn;
            var value = Hooks.Use<int>(_ => own == 0
                ? VelvetTask.FromResult(0)
                : (s_source = new VelvetTaskCompletionSource<int>()).Task, own);
            return V.Label(text: "reader:" + value);
        }

        [Component(Compiler = false)]
        private static VNode Host() => V.Suspense(
            fallback: V.Label(text: "loading"),
            children: new VNode[]
            {
                V.Component(Boundary, key: "boundary"),
                V.Component(Reader, key: "reader"),
            });

        [Test]
        public void Given_ABoundaryAroundARefWhoseCleanupThrows_When_TheSuspenseHidesItAndReveals_Then_ThatBoundaryShowsItsFallback()
        {
            // Arrange
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(Host, key: "host"), CaughtErrors.Unlogged);

            // Act
            s_setOwn.Invoke(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_source.TrySetResult(1);
            mounted.FlushStateForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(root.Query<Label>().ToList().Select(label => label.text), Does.Contain("caught"));
        }
    }
}
