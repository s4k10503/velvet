using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that Tailwind's arbitrary <c>text-decoration-line</c> property sets no decoration.
    /// fonts.md owns the limitation.
    /// </summary>
    [TestFixture]
    internal sealed class ArbitraryDecorationLineTests
    {
        // GREEN_ON_BASE(refactor): each row is a case the base runs as a method of its own.
        [TestCase("[text-decoration-line:underline_overline]",
            TestName = "Given_UnderlineAndOverlineInOneArbitraryProperty_When_Parsed_Then_NoDecorationIsSet")]
        [TestCase("[text-decoration-line:underline_line-through]",
            TestName = "Given_UnderlineAndLineThroughInOneArbitraryProperty_When_Parsed_Then_NoDecorationIsSet")]
        public void Given_TwoLinesInOneArbitraryDecorationProperty_When_Parsed_Then_NoDecorationIsSet(string className)
        {
            // Act
            var tokens = V.ParseClassNames(className);
            var effect = StyleTextEffectClass.Parse(tokens);

            // Assert — a set decoration reads as "decoration-set", so the token has to survive and set none.
            Assert.That(
                effect.Decoration == null ? string.Join(" ", tokens) : "decoration-set",
                Is.EqualTo(className));
        }
    }
}
