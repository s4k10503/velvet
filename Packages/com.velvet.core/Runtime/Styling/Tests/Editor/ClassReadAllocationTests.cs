using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what the readers a patch hands each class of a list allocate for the classes named below: nothing
    /// where no part of the class has to be cut out as a string, one string where the utility after a variant has to
    /// be handed on by name, to a theme lookup or as a variant parse's payload, and, where no sheet declares the theme
    /// variable a reader looks up, nothing more inside a mount's theme scope than outside it. GWT, one assert per case.
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    internal sealed class ClassReadAllocationTests
    {
        // A variant whose bracket opens with the shape of a type hint, as has-[:checked]: and has-[:focus]: do.
        private const string BracketedVariant = "has-[:checked]:bg-red-500";

        // State, responsive, theme and relational variants over utilities of none of the families the readers below
        // look for.
        private static readonly string[] VariantClasses = { "hover:bg-red-500", "sm:p-2", "dark:bg-red-500", "group-hover:opacity-50" };

        private MountedTree _mounted;

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
        }

        private static int WarmBlocks(Action once)
        {
            for (var i = 0; i < 64; i++)
            {
                once();
            }
            return GCAllocationProbe.MedianBlocksDuring(once);
        }

        // The blocks once allocates while a mount's scope is open, or -1 where the arrangement left no scope open,
        // which no count can equal.
        private int WarmBlocksInScope(Action once)
        {
            _mounted = V.Mount(new VisualElement(), V.Div());
            using (StyleThemeTokens.Use(_mounted.Root.Reconciler.Context))
            {
                return StyleThemeTokens.Current == null ? -1 : WarmBlocks(once);
            }
        }

        // The blocks once allocates with no scope open, or -2 where one is, which neither a count nor
        // WarmBlocksInScope's -1 can equal.
        private static int WarmBlocksOutsideScope(Action once)
            => StyleThemeTokens.Current == null ? WarmBlocks(once) : -2;

        // A probe stuck at zero satisfies the zero guards below without measuring anything; this canary is what makes
        // their zeros mean something.
        // GREEN_ON_BASE(characterization): the probe already counts a 16-byte array allocation on the base, which is all this case asserts.
        [Test]
        public void Given_ADelegateAllocatingAKnownArray_When_Probed_Then_TheProbeCountsIt()
        {
            // Act
            var blocks = GCAllocationCanary.BlocksForKnownArray();

            // Assert
            Assert.That(blocks, Is.GreaterThan(0));
        }

        // GREEN_ON_BASE(characterization): the base reads the shape without a copy too.
        [Test]
        public void Given_ADashedClassNoThemeFamilyOpens_When_AskedWhetherItMayBeAThemeClass_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleThemeClass.MayBeFamilyShapedAsWritten("flex-row"));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base reads the shape without a copy too.
        [Test]
        public void Given_ANegativeThemeFamilyClass_When_AskedWhetherItMayBeAThemeClass_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleThemeClass.MayBeFamilyShapedAsWritten("-mt-2"));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base reads the shape without a copy too.
        [Test]
        public void Given_AnArbitraryVariantOverAThemeFamilyClass_When_AskedWhetherItMayBeAThemeClass_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleThemeClass.MayBeFamilyShapedAsWritten("[&>*]:mt-2"));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base reads the shape without a copy too.
        [Test]
        public void Given_AVariantOverAClassNoThemeFamilyOpens_When_AskedWhetherItMayBeAThemeClass_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleThemeClass.MayBeFamilyShapedAsWritten("hover:flex-row"));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base reads the shape without a copy too.
        [Test]
        public void Given_AVariantOverAThemeFamilyClass_When_AskedWhetherItMayBeAThemeClass_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleThemeClass.MayBeFamilyShapedAsWritten("hover:text-red-500"));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_VariantClassesNamingNoTimingKeyword_When_TheirEaseCurveIsNoted_Then_NothingIsAllocated()
        {
            // Arrange
            var element = new VisualElement();
            var classNames = new[] { "hover:bg-red-500", "sm:p-2", "dark:bg-red-500", "group-hover:opacity-50" };

            // Act
            var blocks = WarmBlocks(() => StyleEaseCurve.NoteClasses(element, classNames));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_AStateVariantClass_When_AskedWhetherItIsAVariant_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleVariantClass.IsVariant("hover:bg-red-500"));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_AStateVariantClass_When_ParsedAsAVariant_Then_ItsPayloadIsTheOneBlockAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleVariantClass.TryParse("hover:bg-red-500", out _, out _));

            // Assert
            Assert.That(blocks, Is.EqualTo(1));
        }

        [TestCase("first:p-2")]
        [TestCase("max-3xl:p-2")]
        public void Given_NoThemeScope_When_AClassBehindAPrefixNoVariantNamesIsAskedWhetherItIsAVariant_Then_NothingIsAllocated(
            string cls)
        {
            // Act
            var blocks = WarmBlocksOutsideScope(() => StyleVariantClass.IsVariant(cls));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_VariantClassesNamingNoFilterTransition_When_ReadForOne_Then_NothingIsAllocated()
        {
            // Arrange
            var read = (Func<string[], bool>)Delegate.CreateDelegate(typeof(Func<string[], bool>),
                typeof(FiberFilterTransitionApplier).GetMethod("HasFilterTransitionClass",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static));

            // Act
            var blocks = WarmBlocks(() => read(VariantClasses));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_VariantClassesNamingNoClipPath_When_AskedWhetherTheyWantAClipWrapper_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleClipPathClass.WantsClipWrapper(VariantClasses));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_VariantClassesNamingNoFilter_When_AskedWhetherTheyHoldAFilter_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleFilterValueParser.HasFilterClass(VariantClasses));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        // Measured against the filter read it opens with, so this answers for its own animate-hue read alone.
        [Test]
        public void Given_VariantClassesNamingNoFilter_When_AskedWhetherTheyCarryOne_Then_ItAllocatesWhatTheFilterReadDoes()
        {
            // Arrange
            var filterRead = WarmBlocks(() => StyleFilterValueParser.HasFilterClass(VariantClasses));

            // Act
            var blocks = WarmBlocks(() => WrapperInfrastructure.CarriesFilter(VariantClasses));

            // Assert
            Assert.That(blocks, Is.EqualTo(filterRead));
        }

        [Test]
        public void Given_VariantClassesNamingNoBorder_When_TheirBorderInsetIsRead_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => SilhouetteBoundsSpacer.BorderInset(VariantClasses, out _, out _));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_ABracketedValueWithNoTypeHint_When_ReadAsAColour_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleColorValueParser.TryParseColorPrefix("w-", "120px".AsSpan(), false, null, out _));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_ABracketedVariant_When_ParsedAsAGap_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleGapClass.TryParse(BracketedVariant, out _, out _));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_ABracketedVariant_When_ParsedAsASkew_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleSkewClass.TryParse(BracketedVariant, out _, out _, out _));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_ANegativeClassOfAnotherFamily_When_ParsedAsASkew_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleSkewClass.TryParse("-mt-2", out _, out _, out _));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_ABracketedVariant_When_ParsedAsALineHeight_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleTextEffectClass.TryParseLeading(BracketedVariant, out _));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_AMountScope_When_ADefaultBreakpointIsRead_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocksInScope(() => StyleVariantClass.BreakpointPx(StyleVariantKind.Sm));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_AMountScope_When_ABreakpointOnlyASheetCanDeclareIsRead_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocksInScope(() => StyleContainerQuery.TryBreakpointPx("3xl", out _));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_AMountScope_When_AContainerQueryIsParsed_Then_ItAllocatesWhatItDoesOutsideOne()
        {
            // Arrange
            void Parse() => StyleContainerQuery.TryParse("@md", out _);
            var outside = WarmBlocksOutsideScope(Parse);

            // Act
            var inside = WarmBlocksInScope(Parse);

            // Assert
            Assert.That(inside, Is.EqualTo(outside));
        }

        [Test]
        public void Given_AMountScope_When_AnAnimateClassIsExtracted_Then_ItAllocatesWhatItDoesOutsideOne()
        {
            // Arrange
            var classNames = new[] { "animate-spin" };
            void Extract() => StyleAnimateClass.TryExtract(classNames, out _);
            var outside = WarmBlocksOutsideScope(Extract);

            // Act
            var inside = WarmBlocksInScope(Extract);

            // Assert
            Assert.That(inside, Is.EqualTo(outside));
        }

        // The mount's sheets declare no breakpoint, so neither prefix is one TryBreakpointQuery could accept there.
        [TestCase("first:p-2")]
        [TestCase("max-3xl:p-2")]
        public void Given_AMountScope_When_AClassBehindAPrefixNoBreakpointNamesIsAskedWhetherItIsAVariant_Then_NothingIsAllocated(
            string cls)
        {
            // Act
            var blocks = WarmBlocksInScope(() => StyleVariantClass.IsVariant(cls));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_AScopeDeclaringALength_When_ItsPixelsAreRead_Then_ItAllocatesWhatReadingTheDeclaredTextDoes()
        {
            // Arrange
            var scope = new StyleThemeTokens.Scope();
            scope.Values["--breakpoint-3xl"] = "120rem";
            var text = WarmBlocks(() => StyleArbitraryValueResolver.TryParsePixels("120rem".AsSpan(), out _));

            // Act
            var read = WarmBlocks(() => scope.TryGetPx("--breakpoint-3xl", out _));

            // Assert
            Assert.That(read, Is.EqualTo(text));
        }

        [Test]
        public void Given_AScopeDeclaringALengthOnce_When_ItsSinglePixelsAreRead_Then_ItAllocatesWhatReadingTheDeclaredTextDoes()
        {
            // Arrange
            var scope = new StyleThemeTokens.Scope();
            scope.Values["--spacing"] = "0.25rem";
            scope.Counts["--spacing"] = 1;
            scope.RootCounts["--spacing"] = 1;
            var text = WarmBlocks(() => StyleArbitraryValueResolver.TryParsePixels("0.25rem".AsSpan(), out _));

            // Act
            var read = WarmBlocks(() => scope.TryGetSinglePx("--spacing", out _));

            // Assert
            Assert.That(read, Is.EqualTo(text));
        }

        // GREEN_ON_BASE(characterization): the gate this holds is the base's too, and the base kept no core to serve in its place.
        [Test]
        public void Given_AnImportantClassOfAnotherFamily_When_AClipPathIsExtracted_Then_NothingIsAllocated()
        {
            // Arrange
            var classNames = new[] { "!bg-red-500" };

            // Act
            var blocks = ImportantCoreTestAccess.WarmBlocksWithNoCoreKept(() => StyleClipPathClass.TryExtract(classNames, out _));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the gate this holds is the base's too, and the base kept no core to serve in its place.
        [Test]
        public void Given_AnImportantClassOfNoThemeFamily_When_AskedWhetherItMayDeclareVariantState_Then_NothingIsAllocated()
        {
            // Arrange
            var mayDeclare = (Func<string[], bool>)Delegate.CreateDelegate(typeof(Func<string[], bool>),
                typeof(FiberNodePatcher).GetMethod("MayDeclareVariantState",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static));
            var classNames = new[] { "!flex" };

            // Act
            var blocks = ImportantCoreTestAccess.WarmBlocksWithNoCoreKept(() => mayDeclare(classNames));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the gate this holds is the base's too, and the base kept no core to serve in its place.
        [Test]
        public void Given_AnImportantClassOfNoThemeFamily_When_AskedWhetherItDeclaresAGatePayload_Then_NothingIsAllocated()
        {
            // Arrange
            var classNames = new[] { "!flex" };

            // Act
            var blocks = ImportantCoreTestAccess.WarmBlocksWithNoCoreKept(() => StyleVariantPayload.DeclaresGatePayload(classNames));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the gate this holds is the base's too, and the base kept no core to serve in its place.
        [Test]
        public void Given_AnImportantClassOfNoThemeFamily_When_ItsCustomPropertyTokensAreConfigured_Then_NothingIsAllocated()
        {
            // Arrange
            _mounted = V.Mount(new VisualElement(), V.Div());
            var configure = (Action<VisualElement, string[]>)Delegate.CreateDelegate(typeof(Action<VisualElement, string[]>),
                new FiberNodePatcher(_mounted.Root.Reconciler.Context),
                typeof(FiberNodePatcher).GetMethod("ApplyCustomPropertyConfig",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance));
            var element = new VisualElement();
            var classNames = new[] { "!flex" };

            // Act
            var blocks = ImportantCoreTestAccess.WarmBlocksWithNoCoreKept(() => configure(element, classNames));

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        // Measured against the same class without its bang, so this answers for the important class alone.
        // GREEN_ON_BASE(characterization): the gate this holds is the base's too, and the base kept no core to serve in its place.
        [Test]
        public void Given_AnImportantClassOfNoThemeFamily_When_TheElementIsTrackedForThemeClasses_Then_ItAllocatesWhatThePlainClassDoes()
        {
            // Arrange
            _mounted = V.Mount(new VisualElement(), V.Div());
            var track = (Action<VisualElement, string[]>)Delegate.CreateDelegate(typeof(Action<VisualElement, string[]>),
                new FiberNodePatcher(_mounted.Root.Reconciler.Context),
                typeof(FiberNodePatcher).GetMethod("TrackThemed",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance));
            var element = new VisualElement();
            var plain = new[] { "flex" };
            var important = new[] { "!flex" };
            var plainBlocks = ImportantCoreTestAccess.WarmBlocksWithNoCoreKept(() => track(element, plain));

            // Act
            var importantBlocks = ImportantCoreTestAccess.WarmBlocksWithNoCoreKept(() => track(element, important));

            // Assert
            Assert.That(importantBlocks, Is.EqualTo(plainBlocks));
        }

        // GREEN_ON_BASE(characterization): the gate this holds is the base's too, and the base kept no core to serve in its place.
        [TestCase("flex", "flex-row", "dark:-skew-x-6", "dark:shadow-lg", "dark:border-dashed", "dark:bg-gradient-to-r",
            "dark:from-blue-500", "dark:to-blue-900", "dark:animate-none")]
        [TestCase("!bg-red-500")]
        [TestCase("bg-red-500!")]
        [TestCase("hover:!bg-red-500")]
        [TestCase("!shadow-md")]
        [TestCase("!inset-ring")]
        public void Given_VariantOrImportantClassesTheFamilyTableHasNotRead_When_TheirFamiliesAreRead_Then_NothingIsAllocated(
            params string[] classNames)
        {
            // Arrange
            // StyleClassFamilies keeps a reading by the array's identity, so each window reads a copy it has kept none for,
            // and with no core kept, so a predicate that cuts one is counted.
            var fresh = classNames;
            void Copy()
            {
                fresh = (string[])classNames.Clone();
                ImportantCoreTestAccess.ClearForTest();
            }
            void ReadFamilies() => StyleClassFamilies.Has(fresh, StyleClassFamily.Stacking);
            for (var i = 0; i < 64; i++)
            {
                Copy();
                ReadFamilies();
            }

            // Act
            var blocks = GCAllocationProbe.MedianBlocksDuring(Copy, ReadFamilies);

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        private static readonly (string Name, string Token, Action<string[]> Read)[] ImportantReads =
        {
            ("Skew", "skew-x-6", c => StyleSkewClass.TryExtract(c, out _)),
            ("PointerEvents", "pointer-events-none", c => StylePointerEventsClass.Read(c)),
            ("Backdrop", "backdrop-blur-sm", c => StyleBackdropClass.TryExtract(c, out _)),
            ("Gap", "gap-2", c => StyleGapClass.Extract(c)),
            ("Divide", "divide-x-2", c => StyleDivideClass.TryExtract(c, out _)),
            ("Order", "order-3", c => StyleOrderClass.TryExtract(c, out _, out _)),
            ("ZIndex", "z-10", c => StyleZIndexClass.TryExtract(c, out _)),
            ("Shadow", "shadow-md", c => StyleShadowClass.TryExtract(c, out _)),
            ("InsetRing", "inset-ring", c => StyleShadowClass.TryExtract(c, out _)),
        };

        private static IEnumerable<TestCaseData> ImportantReadCases()
        {
            foreach (var (name, token, read) in ImportantReads)
            {
                yield return new TestCaseData("!" + token, token, read).SetName(
                    "Given_ALeadingBang_When_The" + name + "ClassesAreParsedAgain_Then_ItAllocatesWhatThePlainClassDoes");
                yield return new TestCaseData(token + "!", token, read).SetName(
                    "Given_ATrailingBang_When_The" + name + "ClassesAreParsedAgain_Then_ItAllocatesWhatThePlainClassDoes");
            }
        }

        // Measured against the same class without its bang, so this answers for the copy of an important class alone.
        [TestCaseSource(nameof(ImportantReadCases))]
        public void Given_AnImportantClass_When_ItsFamilyIsParsedAgain_Then_ItAllocatesWhatThePlainClassDoes(
            string important, string plain, Action<string[]> read)
        {
            // Arrange
            var plainClasses = new[] { plain };
            var importantClasses = new[] { important };
            var plainBlocks = WarmBlocks(() => read(plainClasses));

            // Act
            var importantBlocks = WarmBlocks(() => read(importantClasses));

            // Assert
            Assert.That(importantBlocks, Is.EqualTo(plainBlocks));
        }

        [Test]
        public void Given_ABangBehindAVariant_When_StrippedAgain_Then_NothingIsAllocated()
        {
            // Act
            var blocks = WarmBlocks(() => StyleArbitraryValueResolver.StripImportant("hover:!skew-x-6", out _));

            // Assert
            Assert.That(blocks, Is.Zero);
        }
    }
}
