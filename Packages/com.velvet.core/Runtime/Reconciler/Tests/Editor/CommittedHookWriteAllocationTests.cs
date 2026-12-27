using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that handing a hook's arguments over at the commit costs a re-render no allocation: UseFrame allocates
    /// what the one effect it subscribes from does.
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    internal sealed class CommittedHookWriteAllocationTests
    {
        private static readonly Action<float> s_onFrame = static _ => { };

        private static StateUpdater<int> s_set;
        private static object s_kept;

        // GREEN_ON_BASE(characterization): the base wrote the arguments in the render, which allocates nothing either.
        [Test]
        public void Given_AComponentCallingUseFrame_When_ItReRenders_Then_ItAllocatesWhatASingleEffectDoes()
        {
            // Arrange
            var canary = GCAllocationCanary.BlocksForKnownArray();
            var expected = BlocksOfAReRender(V.Component(EffectRender, key: "effect"));

            // Act
            var blocks = BlocksOfAReRender(V.Component(FrameRender, key: "frame"));

            // Assert — a probe stuck at zero reads as an allocation.
            Assert.That(canary > 0 ? blocks : -1, Is.EqualTo(expected));
        }

        private static int BlocksOfAReRender(VNode component)
        {
            using var mounted = V.Mount(new VisualElement(), component);
            var scheduler = mounted.GetSchedulerForTest();
            var next = 0;
            void ReRender()
            {
                next ^= 1;
                s_set.Invoke(next);
                scheduler.DrainImmediateForTest();
            }
            for (var i = 0; i < 16; i++) ReRender();
            return GCAllocationProbe.MedianBlocksDuring(ReRender);
        }

        [Component(Compiler = false)]
        private static VNode FrameRender()
        {
            var (_, set) = Hooks.UseState(0);
            s_set = set;
            Hooks.UseFrame(s_onFrame);
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode EffectRender()
        {
            var (value, set) = Hooks.UseState(0);
            s_set = set;
            Hooks.UseEffect(() =>
            {
                s_kept = value;
                return (Action)null;
            }, Array.Empty<object>());
            return V.Div();
        }
    }
}
