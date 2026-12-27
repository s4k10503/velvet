using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that taking what a discard would put back costs a render no allocation.
    /// </summary>
    [TestFixture]
    internal sealed class RenderKeepAllocationTests
    {
        private static ComponentFiber s_fiber;
        private static ComponentContext<int> s_context;
        private static object s_canary;

        [Test]
        public void Given_AComponentWithEveryHookADiscardPutsBack_When_ItsRenderIsKept_Then_OnlyTheCanaryAllocates()
        {
            // Arrange
            s_context = new ComponentContext<int>(0);
            using var mounted = V.Mount(new VisualElement(), V.Component(HooksRender, key: "hooks"));
            mounted.FlushEffectsForTest();
            s_fiber.KeepRender();

            // Act
            var blocks = GCAllocationProbe.MedianBlocksDuring(static () =>
            {
                s_canary = new object();
                s_fiber.KeepRender();
            });

            // Assert
            Assert.That(blocks, Is.EqualTo(1));
        }

        [Component(Compiler = false)]
        private static VNode HooksRender()
        {
            s_fiber = FiberAmbientStack.Current;
            var value = Hooks.UseContext(s_context);
            var deferred = Hooks.UseDeferredValue(value);
            var doubled = Hooks.UseMemo(() => value * 2, value);
            Hooks.UseCallback(static () => { }, value);
            Hooks.UseTransition();
            Hooks.UseOptimistic<int, int>(value, static (state, added) => state + added);
            return V.Label(text: $"{value}:{deferred}:{doubled}");
        }
    }
}
