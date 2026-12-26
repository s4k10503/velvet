using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the <c>z-*</c> utility parser (StyleZIndexClass) against Tailwind v4's z utility: a bare
    /// non-negative integer (<c>z-15</c>), the arbitrary bracket form (<c>z-[999]</c>, <c>z-[-5]</c>), a leading
    /// "-" negating either, a value beyond the int range clamped to it, the cascade (last-wins), and rejection
    /// of anything that only looks like a z-* token (a number spelled with a leading zero or a fraction, a
    /// non-integer bracket, a bare "z-" prefix). GWT, one assert per case.
    /// </summary>
    [TestFixture]
    internal sealed class StyleZIndexClassTests
    {
        [Test]
        public void Given_AClassListWithNoZToken_When_CheckedForAZIndexClass_Then_ItReportsNone()
        {
            // Arrange
            var classes = new[] { "flex", "items-center", "absolute" };

            // Act
            var has = StyleZIndexClass.HasZIndexClass(classes);

            // Assert
            Assert.That(has, Is.False);
        }

        [Test]
        public void Given_AClassListWithAZToken_When_CheckedForAZIndexClass_Then_ItReportsPresent()
        {
            // Arrange
            var classes = new[] { "absolute", "z-10" };

            // Act
            var has = StyleZIndexClass.HasZIndexClass(classes);

            // Assert
            Assert.That(has, Is.True);
        }

        [Test]
        public void Given_ANegatedZTokenOnly_When_CheckedForAZIndexClass_Then_ItReportsPresent()
        {
            // Arrange — the prefix scan strips a leading dash before checking for "z-".
            var classes = new[] { "-z-20" };

            // Act
            var has = StyleZIndexClass.HasZIndexClass(classes);

            // Assert
            Assert.That(has, Is.True);
        }

        // GREEN_ON_BASE(refactor): the z-0 parse that giving TryParse a nullable result for z-auto must not move.
        [Test]
        public void Given_ZZero_When_Parsed_Then_ItResolvesToZero()
        {
            // Arrange / Act
            var ok = StyleZIndexClass.TryParse("z-0", out var z);

            // Assert
            Assert.That((ok, (int?)z), Is.EqualTo((true, (int?)0)));
        }

        // GREEN_ON_BASE(refactor): the rows are cases these methods already ran, with the same literals.
        [TestCase("z-50", 50, TestName = "Given_ZFifty_When_Parsed_Then_ItResolvesToFifty")]
        [TestCase("z-30", 30, TestName = "Given_AMidScaleNamedLevel_When_Parsed_Then_ItResolvesToThatLevel")]
        [TestCase("z-[999]", 999, TestName = "Given_APositiveArbitraryBracketValue_When_Parsed_Then_ItResolvesToThatInteger")]
        [TestCase("!z-10", 10, TestName = "Given_ALeadingImportantBangOnANamedLevel_When_Parsed_Then_ItResolvesTheSameLevel")]
        [TestCase("z-10!", 10, TestName = "Given_ATrailingImportantBangOnANamedLevel_When_Parsed_Then_ItResolvesTheSameLevel")]
        [TestCase("!z-[5]", 5, TestName = "Given_ALeadingImportantBangOnAnArbitraryBracketValue_When_Parsed_Then_ItResolvesTheBracketInteger")]
        [TestCase("z-[5]!", 5, TestName = "Given_ATrailingImportantBangOnAnArbitraryBracketValue_When_Parsed_Then_ItResolvesTheBracketInteger")]
        public void Given_AZClass_When_Parsed_Then_ItResolvesToItsLevel(string className, int level)
        {
            // Arrange / Act
            StyleZIndexClass.TryParse(className, out var z);

            // Assert
            Assert.That(z, Is.EqualTo(level));
        }

        [Test]
        public void Given_ANegatedNamedLevel_When_Parsed_Then_TheResolvedValueIsNegative()
        {
            // Arrange / Act — Tailwind's negative-value convention: the sign prefixes the whole class.
            StyleZIndexClass.TryParse("-z-10", out var z);

            // Assert
            Assert.That(z, Is.EqualTo(-10));
        }

        [Test]
        public void Given_ANegativeArbitraryBracketValue_When_Parsed_Then_ItResolvesToTheNegativeInteger()
        {
            // Arrange / Act
            StyleZIndexClass.TryParse("z-[-5]", out var z);

            // Assert
            Assert.That(z, Is.EqualTo(-5));
        }

        // GREEN_ON_BASE(refactor): the rows are cases these methods already ran, with the same literals.
        [TestCase("z-[abc]", TestName = "Given_ANonIntegerBracketValue_When_Parsed_Then_ItIsRejected")]
        // "z-boost" passes the cheap prefix scan but is not a real z utility.
        [TestCase("z-boost", TestName = "Given_AUserClassThatMerelyStartsWithZDash_When_Parsed_Then_ItIsRejected")]
        // StripImportant leaves a bang after the leading dash in place, so this stays rejected.
        [TestCase("-!z-10", TestName = "Given_ANegatedTokenWithAnEmbeddedBang_When_Parsed_Then_ItIsRejected")]
        public void Given_ATokenThatNamesNoLevel_When_Parsed_Then_ItIsRejected(string className)
        {
            // Arrange / Act
            var ok = StyleZIndexClass.TryParse(className, out _);

            // Assert
            Assert.That(ok, Is.False);
        }

        [TestCase("z-15", 15)]
        [TestCase("z-1", 1)]
        [TestCase("z-999", 999)]
        [TestCase("z-2147483647", int.MaxValue)]
        [TestCase("-z-15", -15)]
        [TestCase("-z-0", 0)]
        public void Given_AWholeNumberOffTheOldNamedScale_When_Parsed_Then_ItResolvesToThatNumber(string cls, int expected)
        {
            // Act
            var ok = StyleZIndexClass.TryParse(cls, out var z);

            // Assert
            Assert.That((ok, z), Is.EqualTo((true, (int?)expected)));
        }

        [TestCase("-z-[5]", -5)]
        [TestCase("-z-[-5]", 5)]
        [TestCase("z-2147483648", int.MaxValue)]
        [TestCase("z-99999999999", int.MaxValue)]
        [TestCase("-z-99999999999", int.MinValue)]
        [TestCase("-z-21474836470", int.MinValue)]
        [TestCase("z-9007199254740992", int.MaxValue)]
        [TestCase("z-1152921504606847000", int.MaxValue)]
        [TestCase("z-1000000000000000", int.MaxValue)]
        [TestCase("z-98872599063676140", int.MaxValue)]
        [TestCase("z-66734236632186616", int.MaxValue)]
        [TestCase("z-[3000000000]", int.MaxValue)]
        [TestCase("z-[-3000000000]", int.MinValue)]
        [TestCase("-z-[-2147483648]", int.MaxValue)]
        public void Given_ANegatedBracketOrAValueBeyondTheIntRange_When_Parsed_Then_ItResolvesAsCssWouldClampIt(string cls, int expected)
        {
            // Act — Tailwind v4 emits calc(5 * -1) for -z-[5] and prints a large bare value unchanged; CSS clamps
            // an integer beyond the range it supports.
            StyleZIndexClass.TryParse(cls, out var z);

            // Assert — a declined class leaves z null, which no expected value here equals.
            Assert.That(z, Is.EqualTo((int?)expected));
        }

        // GREEN_ON_BASE(characterization): the base declines each of these spellings too, and a bare number spelled any other way stays declined.
        // Accepting a leading zero reddens `z-05` and `z-00`, accepting a sign or a dot reddens `z-+5`, `z-5.0`
        // and `z-1.5`, dropping the round trip through a double reddens `z-9007199254740993` and
        // `z-1152921504606846976` (2^60, which JavaScript prints as 1152921504606847000), taking 1e21 itself
        // as printing back unchanged reddens `z-1000000000000000000000`, and passing over a run exactly half a gap
        // away from a double whose last bit is even reddens `z-477028999999999970000` (JavaScript prints that
        // double as 477029000000000000000), and taking an empty run of digits as zero reddens `z-[-]`.
        [TestCase("z-05")]
        [TestCase("z-00")]
        [TestCase("z-+5")]
        [TestCase("z-5.0")]
        [TestCase("z-1.5")]
        [TestCase("z-10px")]
        [TestCase("z-9007199254740993")]
        [TestCase("z-1152921504606846976")]
        [TestCase("z-1000000000000000000000")]
        [TestCase("z-100000000000000000000000")]
        [TestCase("z-477028999999999970000")]
        [TestCase("-z-auto")]
        [TestCase("z-")]
        [TestCase("z-[-]")]
        public void Given_ASuffixThatIsNotACanonicalWholeNumber_When_Parsed_Then_ItIsRejected(string cls)
        {
            // Act
            var ok = StyleZIndexClass.TryParse(cls, out _);

            // Assert
            Assert.That(ok, Is.False);
        }

        [Test]
        public void Given_ZAuto_When_Parsed_Then_ItParsesAsAuto()
        {
            // Act
            var ok = StyleZIndexClass.TryParse("z-auto", out var z);

            // Assert
            Assert.That((ok, z), Is.EqualTo((true, (int?)null)));
        }

        // GREEN_ON_BASE(refactor): the rows are cases these methods already ran, with the same literals.
        [TestCase("!z-auto", "z-10", TestName = "Given_AnImportantZAutoBeforeALaterPlainLevel_When_Extracted_Then_NoZValueIsFound")]
        // Tailwind's z-auto resets z-index to auto, so the element is left unstacked.
        [TestCase("z-10", "z-auto", TestName = "Given_ANamedLevelFollowedByZAuto_When_Extracted_Then_NoZValueIsFound")]
        // Every z-looking token in the list fails to parse.
        [TestCase("flex", "z-boost", TestName = "Given_OnlyAnUnparseableZLookingToken_When_Extracted_Then_NoZValueIsFound")]
        public void Given_AListThatResolvesToNoLevel_When_Extracted_Then_NoZValueIsFound(string first, string second)
        {
            // Arrange
            var classes = new[] { first, second };

            // Act
            var found = StyleZIndexClass.TryExtract(classes, out _);

            // Assert
            Assert.That(found, Is.False);
        }

        // GREEN_ON_BASE(refactor): the rows are cases these methods already ran, with the same literals.
        [TestCase("!z-10", 10, TestName = "Given_ALeadingImportantZClassBeforeALaterPlainOne_When_Extracted_Then_TheImportantOneWins")]
        // CSS cascade: later classes win.
        [TestCase("z-10", 40, TestName = "Given_TwoZClassesInCascadeOrder_When_Extracted_Then_TheLaterClassWins")]
        [TestCase("z-[5]!", 5, TestName = "Given_ATrailingImportantArbitraryZClassBeforeALaterPlainOne_When_Extracted_Then_TheImportantOneWins")]
        public void Given_AZClassBeforeALaterPlainOne_When_Extracted_Then_TheImportantOrElseTheLaterWins(string first, int level)
        {
            // Arrange
            var classes = new[] { first, "z-40" };

            // Act
            StyleZIndexClass.TryExtract(classes, out var z);

            // Assert
            Assert.That(z, Is.EqualTo(level));
        }

        [Test]
        public void Given_ALeadingImportantBangOnANamedLevel_When_CheckedForAZIndexClass_Then_ItReportsPresent()
        {
            // Arrange
            var classes = new[] { "!z-10" };

            // Act
            var has = StyleZIndexClass.HasZIndexClass(classes);

            // Assert
            Assert.That(has, Is.True);
        }
    }
}
