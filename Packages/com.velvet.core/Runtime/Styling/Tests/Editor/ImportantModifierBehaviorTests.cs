using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Behavioural coverage for the important modifier (<c>!utility</c> / <c>utility!</c>).
    /// An important utility is inline-resolved on the highest (Important) layer, the inline-style stand-in
    /// for CSS <c>!important</c> (UI Toolkit inline styles already beat USS class rules), so it wins over
    /// a later base utility and over a state layer such as hover. A class-only utility has no inline form,
    /// so its bang is accepted (stripped) but inert. The font family arbitrates the bang itself, so an
    /// important hover payload outranks an important base one. GWT, one assert each.
    /// </summary>
    [TestFixture]
    internal sealed class ImportantModifierBehaviorTests
    {
        private VisualElement _root;
        private MountedTree _mounted;

        [SetUp]
        public void SetUp() => _root = new VisualElement();

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
        }

        private VisualElement MountLeaf(string className)
        {
            _mounted = V.Mount(_root, V.Div(name: "leaf", className: className));
            return _root.Q<VisualElement>("leaf");
        }

        [Test]
        public void Given_ImportantWidthBeforeBaseWidth_When_Mounted_Then_ImportantWins()
        {
            // Arrange/Act — !w-[50px] precedes w-[100px]; without elevation the later base would win (100px),
            // but the important utility sits on the top layer and wins regardless of order.
            var leaf = MountLeaf("!w-[50px] w-[100px]");

            // Assert
            Assert.That(leaf.style.width.value.value, Is.EqualTo(50f));
        }

        [Test]
        public void Given_TrailingBangV4Syntax_When_Mounted_Then_ImportantWins()
        {
            // Arrange/Act — the v4 trailing-bang form (w-[50px]!) is equally important; it beats the base
            // w-[100px] that comes before it.
            var leaf = MountLeaf("w-[100px] w-[50px]!");

            // Assert
            Assert.That(leaf.style.width.value.value, Is.EqualTo(50f));
        }

        [Test]
        public void Given_AnImportantSideBesideAnImportantShorthandBehindTheirVariant_When_TheVariantHolds_Then_TheSideWins()
        {
            // Arrange
            var leaf = MountLeaf("hover:!p-[52px] hover:!pt-2");

            // Act
            using (var over = PointerOverEvent.GetPooled())
            {
                leaf.SimulateEvent(over);
            }

            // Assert — pt-2 is 8px.
            Assert.That(leaf.style.paddingTop.value.value, Is.EqualTo(8f));
        }

        [TestCase("hover:!w-[50px]", "hover:w-[50px]")]
        [TestCase("[&:hover]:!w-[50px]", "[&:hover]:w-[50px]")]
        [TestCase("hover:focus:!p-4", "hover:focus:p-4")]
        public void Given_TheBangBehindTheVariants_When_Stripped_Then_TheUtilityLosesIt(string token, string expected)
        {
            // Act
            var core = StyleArbitraryValueResolver.StripImportant(token, out _);

            // Assert
            Assert.That(core, Is.EqualTo(expected));
        }

        [TestCase("hover:!w-[50px]")]
        [TestCase("[&:hover]:!w-[50px]")]
        [TestCase("hover:focus:!p-4")]
        public void Given_TheBangBehindTheVariants_When_Stripped_Then_TheUtilityIsImportant(string token)
        {
            // Act
            StyleArbitraryValueResolver.StripImportant(token, out var important);

            // Assert
            Assert.That(important, Is.True);
        }

        // GREEN_ON_BASE(characterization): the base cut the core on every call, so a second call answered as the first.
        [TestCase("!w-[51px]")]
        [TestCase("w-[51px]!")]
        [TestCase("hover:!w-[51px]")]
        public void Given_AnImportantTokenStrippedBefore_When_StrippedAgain_Then_TheUtilityIsStillImportant(string token)
        {
            // Arrange
            StyleArbitraryValueResolver.StripImportant(token, out _);

            // Act
            StyleArbitraryValueResolver.StripImportant(token, out var important);

            // Assert
            Assert.That(important, Is.True);
        }

        [Test]
        public void Given_MoreImportantTokensThanTheCoreTableHolds_When_EachIsStripped_Then_TheTableStaysWithinItsBound()
        {
            // Arrange
            var resolver = typeof(StyleArbitraryValueResolver);
            const BindingFlags statics = BindingFlags.NonPublic | BindingFlags.Static;
            var bound = resolver.GetField("MaxImportantCores", statics)?.GetRawConstantValue();
            var cores = resolver.GetField("s_importantCores", statics)?.GetValue(null) as IDictionary;
            var most = -1;

            // Act
            for (var i = 0; i <= Convert.ToInt32(bound); i++)
            {
                StyleArbitraryValueResolver.StripImportant("!w-[" + i + "px]", out _);
                most = Math.Max(most, cores?.Count ?? -1);
            }

            // Assert
            Assert.That(most, Is.EqualTo(bound));
        }

        [TestCase("!hover:w-[50px]")]
        [TestCase("![&:hover]:w-[50px]")]
        public void Given_ABangAheadOfTheVariants_When_Stripped_Then_TheTokenIsLeftWhole(string token)
        {
            // Act
            var core = StyleArbitraryValueResolver.StripImportant(token, out _);

            // Assert
            Assert.That(core, Is.EqualTo(token));
        }

        [TestCase("!hover:w-[50px]")]
        [TestCase("![&:hover]:w-[50px]")]
        public void Given_ABangAheadOfTheVariants_When_Stripped_Then_TheTokenIsPlain(string token)
        {
            // Act
            StyleArbitraryValueResolver.StripImportant(token, out var important);

            // Assert
            Assert.That(important, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base read a bang at either end of a token only. An empty variant
        // names none, and an empty last segment no utility, so Tailwind generates no rule for these.
        [TestCase(":!w-[50px]")]
        [TestCase("hover::!w-[50px]")]
        [TestCase("hover:!w-[50px]:")]
        public void Given_ABangInATokenTailwindParsesNoUtilityFrom_When_Stripped_Then_TheTokenIsLeftWhole(string token)
        {
            // Act
            var core = StyleArbitraryValueResolver.StripImportant(token, out _);

            // Assert
            Assert.That(core, Is.EqualTo(token));
        }

        // GREEN_ON_BASE(characterization): a bang inside a bracket is the value's, and the base left it there too.
        [Test]
        public void Given_ABangInsideABracket_When_Stripped_Then_TheTokenIsLeftWhole()
        {
            // Arrange
            const string token = "hover:bg-[url(a:!b)]";

            // Act
            var core = StyleArbitraryValueResolver.StripImportant(token, out _);

            // Assert
            Assert.That(core, Is.EqualTo(token));
        }

        // GREEN_ON_BASE(characterization): see the case above.
        [Test]
        public void Given_ABangInsideABracket_When_Stripped_Then_TheTokenIsPlain()
        {
            // Act
            StyleArbitraryValueResolver.StripImportant("hover:bg-[url(a:!b)]", out var important);

            // Assert
            Assert.That(important, Is.False);
        }

        [Test]
        public void Given_ImportantClassOnlyUtility_When_Mounted_Then_BangStrippedAndClassApplied()
        {
            // Arrange/Act — !flex has no inline form to elevate, so the bang is simply stripped and the
            // utility applies as the plain `flex` class (not a dead "!flex" literal).
            var leaf = MountLeaf("!flex");

            // Assert
            Assert.IsTrue(leaf.ClassListContains("flex"));
        }

        [Test]
        public void Given_AnImportantWeightAndAnImportantHoverWeight_When_Hovered_Then_TheHoverWeightWins()
        {
            // Arrange — with no registered font asset a weight of 600 or more is realised as a bold style.
            var leaf = MountLeaf("!font-[700] hover:!font-[300]");
            var atRest = leaf.style.unityFontStyleAndWeight.value;

            // Act
            using (var evt = PointerOverEvent.GetPooled()) leaf.SimulateEvent(evt);

            // Assert
            Assert.That((atRest, leaf.style.unityFontStyleAndWeight.value),
                Is.EqualTo((UnityEngine.FontStyle.Bold, UnityEngine.FontStyle.Normal)));
        }

        // GREEN_ON_BASE(refactor): the shown string it reads through RenderedTextProbe is the leaf's text on the base.
        [Test]
        public void Given_AnImportantTransformAndAnImportantHoverTransform_When_Hovered_Then_TheHoverTransformWins()
        {
            // Arrange
            _mounted = V.Mount(_root, V.Label(name: "leaf", className: "!uppercase hover:!lowercase", text: "Ab"));
            var leaf = _root.Q<Label>("leaf");
            var atRest = RenderedTextProbe.Of(leaf);

            // Act
            using (var evt = PointerOverEvent.GetPooled()) leaf.SimulateEvent(evt);

            // Assert
            Assert.That((atRest, RenderedTextProbe.Of(leaf)), Is.EqualTo(("AB", "ab")));
        }

        [Test]
        public void Given_ImportantWidthWithHoverWidth_When_Hovered_Then_ImportantBeatsHover()
        {
            // Arrange — !w-[50px] (Important layer) alongside hover:w-[200px] (Hover layer).
            var leaf = MountLeaf("hover:w-[200px] !w-[50px]");
            Assume.That(leaf.style.width.value.value, Is.EqualTo(50f), "Precondition: important applies at rest");

            // Act — hover turns on, which would otherwise raise width to 200px.
            using (var evt = PointerOverEvent.GetPooled()) leaf.SimulateEvent(evt);

            // Assert — important outranks the hover layer, so width stays 50px.
            Assert.That(leaf.style.width.value.value, Is.EqualTo(50f));
        }
    }
}
