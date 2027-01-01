using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies a class with a default meaning whose name a project's theme variable also reads: <c>border-x-2</c>
    /// with <c>--color-x-2</c> declared is a width and a colour, while <c>border-2</c> with <c>--color-2</c> is the
    /// colour alone.
    /// </summary>
    internal sealed class ThemeTokenBesideRuleTests : PanelTestBase
    {
        // Written from this file, since base_red_check.py carries a test's .cs to the merge base without a sheet beside it.
        private const string SheetPath = "Assets/VelvetThemeTokenBesideRule.uss";
        // Without --color-2, which border-x-* would read as its own colour.
        private const string SideTheme = ":root {\n    --color-x-2: #ff0000;\n}\n";
        private const string Theme =
            ":root {\n    --color-2: #ff0000;\n    --color-center: #ff0000;\n    --color-lg: #ff0000;\n"
            + "    --color-sm: #ff0000;\n    --color-offset-2: #ff0000;\n    --radius-t: 20px;\n    --radius-t-lg: 20px;\n"
            + "    --font-bold: serif;\n    --container-4: 90px;\n    --spacing: 3px;\n}\n";
        private const string ClearedTheme = ":root {\n    --*: initial;\n}\n";

        private static StateUpdater<string> s_setClass;

        [Component]
        private static VNode RenderSwitchable()
        {
            var (className, setClass) = Hooks.UseState("border-x-2");
            s_setClass = setClass;
            return V.Div(name: "leaf", className: className);
        }

        public override void TearDown()
        {
            s_setClass = default;
            try
            {
                base.TearDown();
            }
            finally
            {
                AssetDatabase.DeleteAsset(SheetPath);
            }
        }

        private VisualElement Mount(string theme, VNode tree)
        {
            File.WriteAllText(SheetPath, theme);
            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceSynchronousImport);
            VelvetStyleUtilities.AttachTo(_window.rootVisualElement);
            _window.rootVisualElement.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath));
            _mounted = V.Mount(_window.rootVisualElement, tree);
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            ForcePanelUpdate(leaf.panel);
            return leaf;
        }

        private VisualElement MountLeaf(string theme, string className)
            => Mount(theme, V.Div(name: "leaf", className: className));

        [TestCase("border-x-2")]
        [TestCase("first:border-x-2")]
        [TestCase("!border-x-2")]
        public void Given_AColourNamedAsABorderSideWidth_When_TheWidthIsMounted_Then_TheBorderTakesTheColour(string className)
        {
            // Arrange / Act
            var leaf = MountLeaf(SideTheme, className);

            // Assert
            Assert.That(leaf.resolvedStyle.borderLeftColor, Is.EqualTo(Color.red));
        }

        [Test]
        public void Given_AColourNamedAsABorderSideWidth_When_AContainerGivesItsChildrenTheWidth_Then_TheirBordersTakeTheColour()
        {
            // Arrange / Act
            var leaf = Mount(SideTheme, V.Div(className: "[&>*]:border-x-2", children: new VNode?[] { V.Div(name: "leaf") }));

            // Assert
            Assert.That(leaf.resolvedStyle.borderLeftColor, Is.EqualTo(Color.red));
        }

        // GREEN_ON_BASE(characterization): the base gives the width and no colour, and the width must stay.
        [TestCase("border-x-2")]
        [TestCase("first:border-x-2")]
        public void Given_AColourNamedAsABorderSideWidth_When_TheWidthIsMounted_Then_TheSideKeepsTheWidth(string className)
        {
            // Arrange / Act
            var leaf = MountLeaf(SideTheme, className);

            // Assert
            Assert.That(leaf.resolvedStyle.borderLeftWidth, Is.EqualTo(2f));
        }

        [Test]
        public void Given_ABorderTakingAColourBesideItsWidth_When_TheClassLeaves_Then_TheColourLeavesWithIt()
        {
            // Arrange
            var leaf = Mount(SideTheme, V.Component(RenderSwitchable, key: "switchable"));
            var before = leaf.style.borderLeftColor.keyword;

            // Act
            s_setClass.Invoke("p-1");
            _mounted.Root.Reconciler.Context.BatchScheduler.DrainImmediateForTest();

            // Assert
            Assert.That(before == StyleKeyword.Undefined ? leaf.style.borderLeftColor.keyword : (StyleKeyword?)null,
                Is.EqualTo(StyleKeyword.Null));
        }

        [Test]
        public void Given_AColourNamedAsABorderWidth_When_TheWidthIsMounted_Then_TheBorderHasNoWidth()
        {
            // Arrange / Act
            var leaf = MountLeaf(Theme, "border-2");

            // Assert
            Assert.That(leaf.resolvedStyle.borderLeftWidth, Is.Zero);
        }

        [TestCase("text-center")]
        [TestCase("text-lg")]
        public void Given_AColourNamedAsATextUtility_When_TheUtilityIsMounted_Then_TheTextTakesTheColour(string className)
        {
            // Arrange / Act
            var leaf = MountLeaf(Theme, className);

            // Assert
            Assert.That(leaf.resolvedStyle.color, Is.EqualTo(Color.red));
        }

        [Test]
        public void Given_AColourNamedAsATextSize_When_TheSizeIsMounted_Then_TheFontKeepsItsSize()
        {
            // Arrange
            var plain = Mount(Theme, V.Div(children: new VNode?[] { V.Div(name: "plain"), V.Div(name: "leaf", className: "text-lg") }))
                .parent.Q<VisualElement>("plain");

            // Act
            var leaf = plain.parent.Q<VisualElement>("leaf");

            // Assert
            Assert.That(leaf.resolvedStyle.fontSize, Is.EqualTo(plain.resolvedStyle.fontSize));
        }

        [TestCase("rounded-t-lg")]
        [TestCase("rounded-t")]
        [TestCase("first:rounded-t-lg")]
        public void Given_ARadiusNamedAsASideAndItsStep_When_TheClassIsMounted_Then_TheOtherCornersTakeTheKey(string className)
        {
            // Arrange / Act
            var leaf = MountLeaf(Theme, className);

            // Assert
            Assert.That(leaf.style.borderBottomLeftRadius.value.value, Is.EqualTo(20f));
        }

        [TestCase("rounded-t-lg", 8f)]
        [TestCase("rounded-t", 4f)]
        public void Given_ARadiusNamedAsASideAndItsStep_When_TheClassIsMounted_Then_TheSideKeepsTheDefaultStep(
            string className, float expected)
        {
            // Arrange / Act
            var leaf = MountLeaf(Theme, "w-[100px] h-[100px] " + className);

            // Assert
            Assert.That(leaf.resolvedStyle.borderTopLeftRadius == expected ? leaf.resolvedStyle.borderBottomLeftRadius : float.NaN,
                Is.EqualTo(20f));
        }

        [Test]
        public void Given_AColourNamedAsARingWidth_When_TheWidthIsMounted_Then_NoRingIsDrawn()
        {
            // Arrange / Act
            var leaf = MountLeaf(Theme, "ring-2");

            // Assert
            Assert.That(RingOverlay.TryGet(leaf), Is.Null);
        }

        [Test]
        public void Given_TheDefaultThemeCleared_When_ADefaultShadowIsMounted_Then_NoShadowIsDrawn()
        {
            // Arrange / Act
            var leaf = MountLeaf(ClearedTheme, "shadow-md");

            // Assert
            Assert.That(_mounted.Root.Reconciler.HostContext().Host.Paint.ShadowBindings.ContainsKey(leaf), Is.False);
        }

        [TestCase("font-bold", "font-[family-name:var(--font-bold)]")]
        [TestCase("basis-4", "basis-[length:var(--container-4)]")]
        [TestCase("w-4", "w-[length:var(--container-4)]")]
        [TestCase("max-w-4", "max-w-[length:var(--container-4)]")]
        [TestCase("shadow-sm", null)]
        [TestCase("drop-shadow-sm", null)]
        [TestCase("ring-offset-2", null)]
        public void Given_ANameTwoNamespacesOfAPrefixHold_When_TheClassIsRead_Then_ItIsTheOneTailwindAsksFirst(
            string className, string? expected)
        {
            // Arrange
            MountLeaf(Theme, "");

            // Act
            string? read;
            using (StyleThemeTokens.Pass(_mounted.Root.Reconciler.HostContext()))
            {
                read = StyleThemeClass.Normalize(className);
            }

            // Assert
            Assert.That(read, Is.EqualTo(expected));
        }
    }
}
