using System;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies which class of a list wins a property once a project's theme gives one of them its value: the one
    /// Tailwind emits last, whether the theme's value is written inline and the other is a stylesheet class or not, and
    /// what a class whose key is a name of its own means.
    /// </summary>
    internal sealed class ThemeTokenOrderTests : PanelTestBase
    {
        // Written from this file, since base_red_check.py carries a test's .cs to the merge base without a sheet beside it.
        private const string SheetPath = "Assets/VelvetThemeTokenOrder.uss";

        public override void TearDown()
        {
            try
            {
                base.TearDown();
            }
            finally
            {
                AssetDatabase.DeleteAsset(SheetPath);
            }
        }

        private VisualElement Mount(string declarations, string className)
        {
            File.WriteAllText(SheetPath, ":root {\n    " + declarations + "\n}\n");
            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceSynchronousImport);
            VelvetStyleUtilities.AttachTo(_window.rootVisualElement);
            _window.rootVisualElement.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath));
            _mounted = V.Mount(_window.rootVisualElement, V.Div(name: "leaf", className: className));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            ForcePanelUpdate(leaf.panel);
            return leaf;
        }

        private T InTheme<T>(string declarations, Func<T> read)
        {
            Mount(declarations, "");
            using (StyleThemeTokens.Pass(_mounted.Root.Reconciler.HostContext()))
            {
                return read();
            }
        }

        private static string Rgb(Color colour) => ColorUtility.ToHtmlStringRGB(colour);

        [TestCase("--spacing: 3px;", "p-13 pt-2", 6f)]
        [TestCase("--spacing-2: 20px;", "pt-2 pt-8", 32f)]
        [TestCase("--spacing-2: 20px;", "pt-8 pt-2", 32f)]
        [TestCase("--spacing-4: 50px;", "p-4 pt-2", 8f)]
        public void Given_AThemedSpacingClass_When_AClassTailwindEmitsLaterWritesTheTop_Then_ThatOneGivesIt(
            string theme, string className, float expected)
        {
            // Arrange / Act
            var leaf = Mount(theme, className);

            // Assert
            Assert.That(leaf.resolvedStyle.paddingTop, Is.EqualTo(expected));
        }

        // GREEN_ON_BASE(characterization): the base gives these edges the theme's value and loses only the top.
        [TestCase("--spacing: 3px;", "p-13 pt-2", 39f)]
        [TestCase("--spacing-4: 50px;", "p-4 pt-2", 50f)]
        public void Given_AThemedSpacingClass_When_AClassTailwindEmitsLaterWritesTheTop_Then_TheOtherEdgesKeepTheTheme(
            string theme, string className, float expected)
        {
            // Arrange / Act
            var leaf = Mount(theme, className);

            // Assert
            Assert.That(leaf.resolvedStyle.paddingBottom, Is.EqualTo(expected));
        }

        [Test]
        public void Given_ASpacingUnit_When_AStepNamedAsItsStylesheetClassIsMounted_Then_ItIsTheUnitsMultiple()
        {
            // Arrange / Act
            var leaf = Mount("--spacing: 8px;", "p-0-5");

            // Assert
            Assert.That(leaf.resolvedStyle.paddingBottom, Is.EqualTo(4f));
        }

        [TestCase("absolute inset-s-5 left-2")]
        [TestCase("absolute inset-s-5 start-2")]
        public void Given_AnInsetTwoPrefixesRead_When_AClassWritesItsStartEdge_Then_TheOtherEdgesTakeTheKey(string className)
        {
            // Arrange / Act
            var leaf = Mount("--spacing: 3px; --spacing-s-5: 40px;", className);

            // Assert
            Assert.That(leaf.resolvedStyle.top, Is.EqualTo(40f));
        }

        [Test]
        public void Given_AnInsetTwoPrefixesRead_When_AClassWritesItsStartEdge_Then_ThatEdgeIsTheClass()
        {
            // Arrange / Act
            var leaf = Mount("--spacing: 3px; --spacing-s-5: 40px;", "absolute inset-s-5 left-2");

            // Assert
            Assert.That(leaf.resolvedStyle.left, Is.EqualTo(6f));
        }

        // GREEN_ON_BASE(characterization): the base drops the logical inset in the parse step, before it knows the key.
        [Test]
        public void Given_ALogicalInsetTheThemeGives_When_ThePhysicalOneOfItsSideStands_Then_ThePhysicalOneWins()
        {
            // Arrange / Act
            var leaf = Mount("--spacing-7: 40px;", "absolute start-7 left-2");

            // Assert
            Assert.That(leaf.resolvedStyle.left, Is.EqualTo(8f));
        }

        [Test]
        public void Given_ATranslateTwoPrefixesRead_When_AnotherWritesItsAxis_Then_TheOtherAxisKeepsTheKey()
        {
            // Arrange / Act
            var leaf = Mount("--spacing: 3px; --spacing-x-5: 40px;", "translate-x-5 translate-x-7");

            // Assert
            Assert.That(leaf.style.translate.value, Is.EqualTo(new Translate(21f, 40f)));
        }

        [Test]
        public void Given_ARadiusTheThemeGives_When_ALaterClassWritesTheBottomCorners_Then_TheyAreItsOwn()
        {
            // Arrange / Act
            var leaf = Mount("--radius-pill: 20px;", "w-[100px] h-[100px] rounded-pill rounded-b-none");

            // Assert
            Assert.That(leaf.resolvedStyle.borderBottomLeftRadius, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base reads no key named as a side and its step, so nothing competes there.
        [Test]
        public void Given_ARadiusNamedAsASideAndItsStep_When_ALaterClassWritesTheBottomCorners_Then_TheyAreItsOwn()
        {
            // Arrange / Act
            var leaf = Mount("--radius-t-lg: 20px;", "w-[100px] h-[100px] rounded-t-lg rounded-b-none");

            // Assert
            Assert.That(leaf.resolvedStyle.borderBottomLeftRadius, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base reads no key named as either utility, so nothing competes there.
        [TestCase("--color-center: #00ff00;", "text-center text-red-500")]
        [TestCase("--color-lg: #00ff00;", "text-lg text-red-500")]
        [TestCase("--color-lg: #00ff00;", "text-red-500 text-lg")]
        public void Given_ATextColourTheThemeGives_When_ALaterColourClassStands_Then_TheClassGivesTheColour(
            string theme, string className)
        {
            // Arrange / Act
            var leaf = Mount(theme, className);

            // Assert
            Assert.That(Rgb(leaf.resolvedStyle.color), Is.EqualTo("FB2C36"));
        }

        // Tailwind emits text-black ahead of the colour rule of either.
        [TestCase("--color-center: #00ff00;", "text-center text-black")]
        [TestCase("--color-lg: #00ff00;", "text-lg text-black")]
        public void Given_ATextColourTheThemeGives_When_AnEarlierColourClassStands_Then_TheKeyGivesTheColour(
            string theme, string className)
        {
            // Arrange / Act
            var leaf = Mount(theme, className);

            // Assert
            Assert.That(Rgb(leaf.resolvedStyle.color), Is.EqualTo("00FF00"));
        }

        // GREEN_ON_BASE(characterization): the base reads no key named as a border width, so nothing competes there.
        [Test]
        public void Given_ABorderColourTheThemeGives_When_ALaterColourClassStands_Then_TheClassGivesTheColour()
        {
            // Arrange / Act
            var leaf = Mount("--color-2: #00ff00;", "border-2 border-red-500");

            // Assert
            Assert.That(Rgb(leaf.resolvedStyle.borderLeftColor), Is.EqualTo("FB2C36"));
        }

        // Tailwind emits the inline-axis colour of border-x-2 after border-red-500.
        [Test]
        public void Given_AnAxisBorderColourTheThemeGives_When_AColourOfEveryEdgeStands_Then_TheKeyKeepsItsAxis()
        {
            // Arrange / Act
            var leaf = Mount("--color-2: #00ff00;", "border-x-2 border-red-500");

            // Assert
            Assert.That(Rgb(leaf.resolvedStyle.borderLeftColor), Is.EqualTo("00FF00"));
        }

        // GREEN_ON_BASE(characterization): the base gives the class both meanings.
        [Test]
        public void Given_AGradientNamedAsAColour_When_TheGradientIsMounted_Then_TheBackgroundTakesTheColour()
        {
            // Arrange / Act
            var leaf = Mount("--color-gradient-to-r: #00ff00;", "bg-gradient-to-r from-red-500 to-blue-500");

            // Assert
            Assert.That(Rgb(leaf.resolvedStyle.backgroundColor), Is.EqualTo("00FF00"));
        }

        // GREEN_ON_BASE(characterization): the base gives the class both meanings.
        [Test]
        public void Given_AGradientNamedAsAColour_When_TheGradientIsMounted_Then_ItIsStillPainted()
        {
            // Arrange / Act
            var leaf = Mount("--color-gradient-to-r: #00ff00;", "bg-gradient-to-r from-red-500 to-blue-500");

            // Assert
            Assert.That(_mounted.Root.Reconciler.HostContext().Host.Paint.GradientBackgrounds.ContainsKey(leaf), Is.True);
        }

        [TestCase("leading-none")]
        [TestCase("shadow-none")]
        [TestCase("rounded-none")]
        [TestCase("rounded-full")]
        [TestCase("p-px")]
        [TestCase("-m-px")]
        public void Given_EveryNamespaceCleared_When_AClassTailwindWritesWithoutAVariableIsRead_Then_ItStays(string className)
        {
            // Act
            var cleared = InTheme("--*: initial;", () => StyleThemeClass.IsClearedBundled(className));

            // Assert
            Assert.That(cleared, Is.False);
        }

        // Tailwind takes a multiple of --spacing in quarters.
        [Test]
        public void Given_ASpacingUnit_When_AMultipleTailwindRefusesIsRead_Then_ItIsNoThemeClass()
        {
            // Act
            var read = InTheme("--spacing: 3px;", () => StyleThemeClass.Normalize("p-1.3"));

            // Assert
            Assert.That(read, Is.Null);
        }

        // GREEN_ON_BASE(characterization): the base reads no multiple of the unit in leading-*.
        [Test]
        public void Given_ASpacingUnit_When_ALineHeightOfAMultipleTailwindRefusesIsRead_Then_ItIsNoThemeClass()
        {
            // Act
            var read = InTheme("--spacing: 3px;", () => StyleThemeClass.Normalize("leading-1.3"));

            // Assert
            Assert.That(read, Is.Null);
        }

        [Test]
        public void Given_ASpacingUnit_When_ATextSizeNamesPxAsItsLineHeight_Then_NoLineHeightIsRead()
        {
            // Act
            var read = InTheme("--spacing: 3px;", () => StyleNamedTextSize.TryParseLineHeight("text-sm/px", out _, out _));

            // Assert
            Assert.That(read, Is.False);
        }

        [Test]
        public void Given_APoseClassThatKeepsItsRuleAndTakesAColour_When_AHoldComposesThePose_Then_TheClassIsHeldOut()
        {
            // Act
            var composed = InTheme("--color-x-2: #ff0000;",
                () => FiberNodePatcher.ComposeWithHeldTokens(new[] { "flex" }, new[] { "border-x-2" }, Array.Empty<string>()));

            // Assert
            Assert.That(composed, Is.EqualTo(new[] { "flex" }));
        }
    }
}
