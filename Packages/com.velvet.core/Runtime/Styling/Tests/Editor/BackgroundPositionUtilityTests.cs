using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Tailwind's background-position utilities: the named <c>bg-&lt;position&gt;</c> classes the bundled
    /// stylesheet declares, read back as the panel resolves them, and the arbitrary
    /// <c>bg-position-[…]</c> form resolved in C# (<see cref="StyleBackgroundPositionValueParser"/>).
    /// </summary>
    [TestFixture]
    internal sealed class BackgroundPositionUtilityTests : PanelTestBase
    {
        private const string StyleSheetPath = "Packages/com.velvet.core/Runtime/Styles/StyleUtilities.uss";

        protected override void LoadStyleSheets()
        {
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(StyleSheetPath);
            Assume.That(sheet, Is.Not.Null, "Precondition: the bundled StyleUtilities.uss loads");
            _window.rootVisualElement.styleSheets.Add(sheet);
        }

        [TestCase("bg-bottom", BackgroundPositionKeyword.Center, BackgroundPositionKeyword.Bottom)]
        [TestCase("bg-bottom-left", BackgroundPositionKeyword.Left, BackgroundPositionKeyword.Bottom)]
        [TestCase("bg-bottom-right", BackgroundPositionKeyword.Right, BackgroundPositionKeyword.Bottom)]
        [TestCase("bg-center", BackgroundPositionKeyword.Center, BackgroundPositionKeyword.Center)]
        [TestCase("bg-left", BackgroundPositionKeyword.Left, BackgroundPositionKeyword.Center)]
        [TestCase("bg-left-bottom", BackgroundPositionKeyword.Left, BackgroundPositionKeyword.Bottom)]
        [TestCase("bg-left-top", BackgroundPositionKeyword.Left, BackgroundPositionKeyword.Top)]
        [TestCase("bg-right", BackgroundPositionKeyword.Right, BackgroundPositionKeyword.Center)]
        [TestCase("bg-right-bottom", BackgroundPositionKeyword.Right, BackgroundPositionKeyword.Bottom)]
        [TestCase("bg-right-top", BackgroundPositionKeyword.Right, BackgroundPositionKeyword.Top)]
        [TestCase("bg-top", BackgroundPositionKeyword.Center, BackgroundPositionKeyword.Top)]
        [TestCase("bg-top-left", BackgroundPositionKeyword.Left, BackgroundPositionKeyword.Top)]
        [TestCase("bg-top-right", BackgroundPositionKeyword.Right, BackgroundPositionKeyword.Top)]
        public void Given_ABackgroundPositionClass_When_Resolved_Then_ItAnchorsAsTailwindsUtilityDoes(
            string className, BackgroundPositionKeyword x, BackgroundPositionKeyword y)
        {
            // Arrange
            var declared = StyleUtilityProperties.TryGet(className, out _);

            // Act
            var resolved = MountAndResolve(className).resolvedStyle;

            // Assert
            Assert.That((declared, resolved.backgroundPositionX.keyword, resolved.backgroundPositionY.keyword),
                Is.EqualTo((true, x, y)));
        }

        [Test]
        public void Given_BackgroundPositionPairClass_When_Parsed_Then_BothAxesSurvive()
        {
            // Act — the underscore is how the bracket grammar spells the space CSS puts between them.
            var ok = StyleArbitraryValueResolver.TryParse("bg-position-[10px_20%]", out var s);

            // Assert
            Assert.That(
                (ok, s.Property, s.PositionXKeyword, s.Value, s.Unit, s.PositionYKeyword, s.Value2, s.Unit2),
                Is.EqualTo((true, ArbitraryProperty.BackgroundPosition,
                    BackgroundPositionKeyword.Left, 10f, LengthUnit.Pixel,
                    BackgroundPositionKeyword.Top, 20f, LengthUnit.Percent)));
        }

        [Test]
        public void Given_BackgroundPositionKeywordPairWrittenYFirst_When_Parsed_Then_EachKeywordTakesItsOwnAxis()
        {
            // Act — CSS accepts a keyword-only pair in either order.
            var ok = StyleArbitraryValueResolver.TryParse("bg-position-[bottom_right]", out var s);

            // Assert
            Assert.That((ok, s.PositionXKeyword, s.PositionYKeyword),
                Is.EqualTo((true, BackgroundPositionKeyword.Right, BackgroundPositionKeyword.Bottom)));
        }

        [Test]
        public void Given_BackgroundPositionLoneKeyword_When_Parsed_Then_TheOtherAxisIsCenter()
        {
            // Act
            var ok = StyleArbitraryValueResolver.TryParse("bg-position-[right]", out var s);

            // Assert
            Assert.That((ok, s.PositionXKeyword, s.PositionYKeyword),
                Is.EqualTo((true, BackgroundPositionKeyword.Right, BackgroundPositionKeyword.Center)));
        }

        [TestCase("bg-position-[10px_left]")]
        [TestCase("bg-position-[top_10px]")]
        [TestCase("bg-position-[left_right]")]
        public void Given_BackgroundPositionPairCssDeclines_When_Parsed_Then_ItIsNoClass(string className)
        {
            // Act — a length is read x then y, so a horizontal keyword behind one, a length behind a
            // vertical keyword, and two keywords of one axis each leave an axis unstated.
            var ok = StyleArbitraryValueResolver.TryParse(className, out _);

            // Assert
            Assert.That(ok, Is.False);
        }

        [Test]
        public void Given_BackgroundPositionPairClass_When_Applied_Then_BothAxesAreWritten()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.TryParse("bg-position-[10px_20%]", out var style);

            // Act
            StyleArbitraryValueResolver.Apply(el, in style);

            // Assert
            Assert.That((el.style.backgroundPositionX.value, el.style.backgroundPositionY.value),
                Is.EqualTo((new BackgroundPosition(BackgroundPositionKeyword.Left, new Length(10f, LengthUnit.Pixel)),
                    new BackgroundPosition(BackgroundPositionKeyword.Top, new Length(20f, LengthUnit.Percent)))));
        }

        [Test]
        public void Given_BackgroundPositionWithInlineValue_When_Cleared_Then_BothAxesRevertToNull()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.TryParse("bg-position-[right]", out var style);
            StyleArbitraryValueResolver.Apply(el, in style);

            // Act
            StyleArbitraryValueResolver.Clear(el, ArbitraryProperty.BackgroundPosition);

            // Assert
            Assert.That((el.style.backgroundPositionX.keyword, el.style.backgroundPositionY.keyword),
                Is.EqualTo((StyleKeyword.Null, StyleKeyword.Null)));
        }

        [TestCase("bg-position-[center_top_1rem]", "Center 0 Top 16")]
        [TestCase("bg-position-[right_10px_bottom_20px]", "Right 10 Bottom 20")]
        [TestCase("bg-position-[top_5px_left]", "Left 0 Top 5")]
        [TestCase("bg-position-[bottom_right_10px]", "Right 10 Bottom 0")]
        [TestCase("bg-position-[10px__20px]", "Left 10 Top 20")]
        [TestCase("bg-position-[_right_]", "Right 0 Center 0")]
        [TestCase("bg-[position:center_top]", "Center 0 Top 0")]
        [TestCase("bg-[percentage:25%]", "Left 25 Center 0")]
        [TestCase("bg-[50%]", "Left 50 Center 0")]
        [TestCase("bg-[10px]", "Left 10 Center 0")]
        [TestCase("bg-[center_top]", "Center 0 Top 0")]
        public void Given_APositionSpelling_When_Parsed_Then_EachAxisTakesItsAnchorAndOffset(
            string className, string expected)
        {
            // Act
            var ok = StyleArbitraryValueResolver.TryParse(className, out var s);

            // Assert
            Assert.That(ok && s.Property == ArbitraryProperty.BackgroundPosition
                    ? $"{s.PositionXKeyword} {s.Value} {s.PositionYKeyword} {s.Value2}"
                    : null,
                Is.EqualTo(expected));
        }

        // GREEN_ON_BASE(characterization): the base declines these, and the wider grammar must go on declining them.
        [TestCase("bg-position-[center_10px_top]")]
        [TestCase("bg-position-[left_10px_right]")]
        [TestCase("bg-position-[10px_left_top]")]
        [TestCase("bg-position-[left_top_center]")]
        [TestCase("bg-position-[_]")]
        [TestCase("bg-position-[calc(50%+1em)]")]
        [TestCase("bg-[0]")]
        public void Given_AValueThatIsNoPosition_When_Parsed_Then_ItIsNoClass(string className)
        {
            // Act
            var ok = StyleArbitraryValueResolver.TryParse(className, out _);

            // Assert
            Assert.That(ok, Is.False);
        }

        [TestCase("bg-position-[left]", "bg-position-[right]")]
        [TestCase("bg-position-[top]", "bg-position-[bottom]")]
        public void Given_TwoPositionsDifferingInOneAxis_When_ValueKeysCompared_Then_TheKeysDiffer(
            string first, string second)
        {
            // Act
            var key = FiberNodePatcher.ValueKey(first);

            // Assert
            Assert.That(key, Is.Not.EqualTo(FiberNodePatcher.ValueKey(second)));
        }

        // GREEN_ON_BASE(characterization): the base declines both and keys each by its own class text.
        [Test]
        public void Given_TwoMeasuredYOffsets_When_ValueKeysCompared_Then_TheKeysDiffer()
        {
            // Act
            var key = FiberNodePatcher.ValueKey("bg-position-[left_top_1em]");

            // Assert
            Assert.That(key, Is.Not.EqualTo(FiberNodePatcher.ValueKey("bg-position-[left_top_2em]")));
        }

        private VisualElement MountAndResolve(string className)
        {
            _mounted = V.Mount(_window.rootVisualElement, V.Div(name: "leaf", className: className));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            ForcePanelUpdate(leaf.panel);
            return leaf;
        }
    }
}
