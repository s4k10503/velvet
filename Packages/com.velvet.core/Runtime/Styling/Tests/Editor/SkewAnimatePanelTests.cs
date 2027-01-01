using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// An animate-* preset on a skewed element draws its frame into the element's own rotate or scale, which the skew
    /// is composed with rather than replaced by. Frames are applied at a chosen phase as
    /// <see cref="AnimateMotionPanelTests"/> does.
    /// </summary>
    [TestFixture]
    internal sealed class SkewAnimatePanelTests : PanelTestBase
    {
        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        private (VisualElement element, StyleAnimateBinding binding) Mount(string className)
        {
            _mounted = V.Mount(_window.rootVisualElement, V.Div(className: className, name: "card"));
            ForcePanelUpdate(_window.rootVisualElement.panel);
            var element = _window.rootVisualElement[0];
            _mounted.Root.Reconciler.HostContext().Host.Paint.AnimationBindings.TryGetValue(element, out var binding);
            return (element, binding);
        }

        // GREEN_ON_BASE(refactor): each row is a case the base runs as a method of its own.
        [TestCase("w-[40px] h-[40px] skew-x-12 animate-spin", 90f,
            TestName = "Given_ASkewedSpin_When_AQuarterThroughItsLoop_Then_TheSlotsCarryTheTurnAndTheSkew")]
        [TestCase("w-[40px] h-[40px] skew-x-12 rotate-45 animate-spin", 135f,
            TestName = "Given_ASkewedSpinBesideARotateClass_When_AQuarterThroughItsLoop_Then_TheTurnAddsToTheRotate")]
        public void Given_ASkewedSpin_When_AQuarterThroughItsLoop_Then_TheSlotsCarryTheTurnFromItsRotationAndTheSkew(
            string classes, float degrees)
        {
            // Arrange
            var (element, binding) = Mount(classes);

            // Act
            StyleAnimateDriver.ApplyFrame(element, binding, 0.25f);

            // Assert
            Assert.That(SkewCompositeMath.Drawn(element),
                Is.EqualTo(SkewCompositeMath.Composite(degrees, 1f, 1f, 12f, 0f)).Within(1e-3f));
        }

        [Test]
        public void Given_ASkewedSpin_When_TheLoopIsDetached_Then_TheSlotsCarryTheSkewAlone()
        {
            // Arrange
            var (element, binding) = Mount("w-[40px] h-[40px] skew-x-12 animate-spin");
            StyleAnimateDriver.ApplyFrame(element, binding, 0.25f);

            // Act
            StyleAnimateDriver.Detach(element, binding);

            // Assert
            Assert.That(SkewCompositeMath.Drawn(element),
                Is.EqualTo(SkewCompositeMath.Composite(0f, 1f, 1f, 12f, 0f)).Within(1e-3f));
        }
    }
}
