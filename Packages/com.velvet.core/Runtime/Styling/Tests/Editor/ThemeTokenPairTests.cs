using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies a class two utility prefixes read: with <c>--spacing-s-5</c> declared, <c>inset-s-5</c> is
    /// <c>inset-s-*</c> of 5 and <c>inset-*</c> of s-5, and both rules apply, the shorter prefix's first.
    /// </summary>
    internal sealed class ThemeTokenPairTests : PanelTestBase
    {
        private const string Sheets = "Packages/com.velvet.core/Runtime/Styling/Tests/Editor/";
        private const string PairSheet = Sheets + "ThemeTokenPairSheet.uss";
        private const string PairOnlySheet = Sheets + "ThemeTokenPairOnlySheet.uss";
        private const string AllClearedSheet = Sheets + "ThemeTokenAllClearedSheet.uss";

        private static StateUpdater<string> s_setClass;

        [Component]
        private static VNode RenderSwitchable()
        {
            var (className, setClass) = Hooks.UseState("inset-s-5");
            s_setClass = setClass;
            return V.Div(name: "leaf", className: className);
        }

        public override void TearDown()
        {
            s_setClass = default;
            base.TearDown();
        }

        private void Attach(string path)
            => _window.rootVisualElement.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(path));

        private VisualElement Mount(string className, params string[] sheets)
        {
            VelvetStyleUtilities.AttachTo(_window.rootVisualElement);
            foreach (var sheet in sheets)
            {
                Attach(sheet);
            }
            _mounted = V.Mount(_window.rootVisualElement, V.Div(className: "theme-token-host", children: new VNode?[]
            {
                V.Div(name: "leaf", className: className, children: new VNode?[] { V.Div(), V.Div() }),
            }));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            ForcePanelUpdate(leaf.panel);
            return leaf;
        }

        private VisualElement MountUnder(string containerClass, string childClass, string sheet)
        {
            VelvetStyleUtilities.AttachTo(_window.rootVisualElement);
            Attach(sheet);
            _mounted = V.Mount(_window.rootVisualElement,
                V.Div(className: containerClass, children: new VNode?[] { V.Div(name: "child", className: childClass) }));
            var child = _window.rootVisualElement.Q<VisualElement>("child");
            ForcePanelUpdate(child.panel);
            return child;
        }

        // The four offsets as "left top right bottom" in px, "-" for one that holds none.
        private static string Edges(VisualElement element)
        {
            var style = element.style;
            return string.Join(" ", Px(style.left), Px(style.top), Px(style.right), Px(style.bottom));
        }

        private static string Px(StyleLength length)
            => length.keyword == StyleKeyword.Undefined && length.value.unit == LengthUnit.Pixel
                ? length.value.value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "-";

        [TestCase("inset-s-5", "15 40 40 40")]
        [TestCase("inset-e-5", "40 40 15 40")]
        [TestCase("inset-bs-5", "40 15 40 40")]
        [TestCase("inset-be-5", "40 40 40 15")]
        [TestCase("inset-x-5", "15 40 15 40")]
        [TestCase("inset-y-5", "40 15 40 15")]
        [TestCase("-inset-s-5", "-15 -40 -40 -40")]
        [TestCase("!inset-s-5", "15 40 40 40")]
        [TestCase("first:inset-s-5", "15 40 40 40")]
        [TestCase("inset-s-5 inset-2", "15 40 40 40")]
        [TestCase("inset-s-5 inset-x-2", "15 40 6 40")]
        [TestCase("inset-x-2 inset-s-5", "15 40 6 40")]
        public void Given_ASpacingKeyALongerPrefixAlsoReads_When_AnInsetIsMounted_Then_EachEdgeTakesTheLaterRule(
            string className, string expected)
        {
            // Arrange / Act
            var leaf = Mount(className, PairSheet);

            // Assert
            Assert.That(Edges(leaf), Is.EqualTo(expected));
        }

        [TestCase("[&>*]:inset-s-5", "", "15 40 40 40")]
        [TestCase("[&>*]:inset-s-5 [&>*]:inset-x-2", "", "15 40 6 40")]
        [TestCase("[&>*]:inset-x-2 [&>*]:inset-s-5", "", "15 40 6 40")]
        [TestCase("[&>*]:inset-s-5 [&>*]:inset-x-2", "inset-y-2 p-1 m-1", "15 40 6 40")]
        public void Given_ASpacingKeyALongerPrefixAlsoReads_When_AContainerGivesItsChildrenTheInset_Then_EachEdgeTakesTheLaterRule(
            string containerClass, string childClass, string expected)
        {
            // Arrange / Act
            var child = MountUnder(containerClass, childClass, PairSheet);

            // Assert
            Assert.That(Edges(child), Is.EqualTo(expected));
        }

        [Test]
        public void Given_ASpacingKeyALongerPrefixAlsoReads_When_AContainersStackedVariantGivesTheInset_Then_EachEdgeTakesTheLaterRule()
        {
            // Arrange
            var before = VelvetTheme.IsDark;
            VelvetTheme.IsDark = true;
            try
            {
                // Act
                var child = MountUnder("[&>*]:dark:inset-s-5 [&>*]:dark:inset-x-2", "", PairSheet);

                // Assert
                Assert.That(Edges(child), Is.EqualTo("15 40 6 40"));
            }
            finally
            {
                VelvetTheme.IsDark = before;
            }
        }

        [Test]
        public void Given_ASpacingKeyAndNoUnit_When_TheInsetIsMounted_Then_TheLongerPrefixReadsTheDefaultScale()
        {
            // Arrange / Act
            var leaf = Mount("inset-s-5", PairOnlySheet);

            // Assert
            Assert.That(Edges(leaf), Is.EqualTo("20 40 40 40"));
        }

        // GREEN_ON_BASE(characterization): the key's rule is the class's only one there, which the base reads too.
        [Test]
        public void Given_ASpacingKeyAndTheDefaultThemeCleared_When_TheInsetIsMounted_Then_OnlyTheKeysRuleApplies()
        {
            // Arrange / Act
            var leaf = Mount("inset-s-5", PairOnlySheet, AllClearedSheet);

            // Assert
            Assert.That(Edges(leaf), Is.EqualTo("40 40 40 40"));
        }

        [TestCase("translate-x-5", 15f, 40f)]
        [TestCase("translate-y-5", 40f, 15f)]
        [TestCase("-translate-x-5", -15f, -40f)]
        public void Given_ASpacingKeyALongerPrefixAlsoReads_When_ATranslateIsMounted_Then_TheOtherAxisTakesTheKey(
            string className, float x, float y)
        {
            // Arrange / Act
            var leaf = Mount(className, PairSheet);

            // Assert
            Assert.That(leaf.style.translate.value, Is.EqualTo(new Translate(x, y)));
        }

        [TestCase("flex flex-row gap-x-5", 15f)]
        [TestCase("flex flex-row gap-y-5", 40f)]
        [TestCase("flex flex-col gap-x-5", 40f)]
        [TestCase("flex flex-col gap-y-5", 15f)]
        public void Given_ASpacingKeyALongerPrefixAlsoReads_When_AGapIsMounted_Then_TheOtherAxisTakesTheKey(
            string className, float expected)
        {
            // Arrange / Act
            var leaf = Mount(className, PairSheet);

            // Assert — the gap manipulator writes the gap as the second child's leading margin.
            var second = leaf[1].style;
            var margin = className.Contains("flex-row") ? second.marginLeft : second.marginTop;
            Assert.That(margin.value.value, Is.EqualTo(expected));
        }

        [Test]
        public void Given_AClassTwoPrefixesRead_When_ItLeavesTheClassList_Then_NoEdgeKeepsEitherRule()
        {
            // Arrange
            Attach(PairSheet);
            _mounted = V.Mount(_window.rootVisualElement, V.Component(RenderSwitchable));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            ForcePanelUpdate(leaf.panel);
            var before = Edges(leaf);

            // Act
            s_setClass.Invoke("p-1");
            _mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — the arrangement's own reading where the class never applied.
            Assert.That(before == "15 40 40 40" ? Edges(leaf) : before, Is.EqualTo("- - - -"));
        }
    }
}
