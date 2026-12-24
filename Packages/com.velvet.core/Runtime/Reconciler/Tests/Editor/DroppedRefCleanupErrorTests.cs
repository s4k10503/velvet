using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies a render that drops a <c>refCallback:</c> whose cleanup throws: React detaches a ref in the commit,
    /// so the rest of the render is applied.
    /// </summary>
    [TestFixture]
    internal sealed class DroppedRefCleanupErrorTests
    {
        private static StateUpdater<int> s_setTick;
        private static readonly Func<VisualElement, Action> s_throwingRef =
            _ => () => throw new InvalidOperationException("dropped ref cleanup");

        private sealed record Tick(int Value);

        private sealed record Holds(VNode Child);

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode Boundary(Holds props)
        {
            Hooks.UseFallback(_ => V.Label(name: "fallback", text: "fallback"));
            return props.Child;
        }

        [Component(Compiler = false)]
        private static VNode Dropper(Tick props)
            => V.Div(refCallback: props.Value == 0 ? s_throwingRef : null);

        [Component(Compiler = false)]
        private static VNode Host()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(Boundary, new Holds(V.Component(Dropper, new Tick(tick))), key: "boundary"),
                V.Label(name: "after", text: "tick " + tick),
            });
        }

        private static (VisualElement Root, MountedTree Mounted) MountAndDrop()
        {
            var root = new VisualElement();
            var mounted = V.Mount(root, V.Component(Host, key: "host"), CaughtErrors.Unlogged);
            s_setTick.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            return (root, mounted);
        }

        [Test]
        public void Given_ADroppedRefWhoseCleanupThrows_When_TheRenderCommits_Then_TheSiblingAfterTheBoundaryIsPatched()
        {
            // Act
            var (root, mounted) = MountAndDrop();
            using var disposal = mounted;

            // Assert
            Assert.That(root.Q<Label>("after").text, Is.EqualTo("tick 1"));
        }
    }
}
