using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies which classes the reconciler keeps for a theme sheet to configure again, read with no mount's scope
    /// open: a class whose utility a theme family opens and nothing else gives a meaning to is one, a bundled utility
    /// is not, and a class holding no utility after its variants is not. GWT, one assert per case.
    /// </summary>
    internal sealed class ThemeClassShapeTests
    {
        // GREEN_ON_BASE(characterization): the base reads the shape of each class as below.
        [TestCase("hover:bg-brandtest", true)]
        [TestCase("hover:text-red-500", true)]
        [TestCase("hover:flex-row", false)]
        public void Given_AClassBehindAVariant_When_AskedWhetherItMayBeAThemeClass_Then_ItsUtilitysFamilyAnswers(
            string core, bool expected)
        {
            // Act
            var may = StyleThemeClass.MayBeFamilyShapedAsWritten(core);

            // Assert
            Assert.That(may, Is.EqualTo(expected));
        }

        // GREEN_ON_BASE(characterization): the base reads neither as shaped like a theme class.
        [TestCase("hover:")]
        [TestCase("")]
        public void Given_AClassHoldingNothingAfterItsVariants_When_AskedWhetherItMayBeAThemeClass_Then_ItIsNot(
            string core)
        {
            // Act
            var may = StyleThemeClass.MayBeFamilyShapedAsWritten(core);

            // Assert
            Assert.That(may, Is.False);
        }
    }
}
