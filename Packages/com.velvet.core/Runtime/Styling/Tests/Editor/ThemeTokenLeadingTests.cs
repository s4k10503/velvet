using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the line height and the text item's minimum width under a project's theme: <c>leading-*</c> and the
    /// slash of a text size read <c>--leading-*</c>, then multiples of <c>--spacing</c>, and <c>leading-*</c> a
    /// <c>--spacing-*</c> key ahead of the multiple.
    /// </summary>
    internal sealed class ThemeTokenLeadingTests : PanelTestBase
    {
        // Written from this file, since base_red_check.py carries a test's .cs to the merge base without a sheet beside it.
        private const string SheetPath = "Assets/VelvetThemeTokenLeading.uss";
        private const string RootTheme =
            ":root {\n    --spacing: 3px;\n    --spacing-gutter: 20px;\n    --spacing-7: 70px;\n    --spacing-tight: 5px;\n    --leading-9: 50px;\n}\n";
        // The other class's values are the last declared, which an element reads until its first style pass.
        private const string ScopedTheme =
            ".theme-token-host {\n    --spacing: 5px;\n    --leading-9: 60px;\n}\n"
            + ".theme-token-other {\n    --spacing: 7px;\n    --leading-9: 70px;\n}\n";
        private const string ClearedTheme = ":root {\n    --*: initial;\n}\n";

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

        private Label Mount(string theme, string containerClass, string className, string text)
        {
            File.WriteAllText(SheetPath, theme);
            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceSynchronousImport);
            VelvetStyleUtilities.AttachTo(_window.rootVisualElement);
            _window.rootVisualElement.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath));
            _mounted = V.Mount(_window.rootVisualElement, V.Div(className: "theme-token-host", children: new VNode?[]
            {
                V.Div(className: containerClass, children: new VNode?[] { V.Label(className: className, text: text) }),
            }));
            var label = _window.rootVisualElement.Q<Label>();
            ForcePanelUpdate(label.panel);
            return label;
        }

        private static void Tick(VisualElement element)
        {
            for (var i = 0; i < 3; i++)
            {
                EditorPanelTestHelpers.DriveSchedulerOnce(element.panel);
                System.Threading.Thread.Sleep(20);
            }
            ForcePanelUpdate(element.panel);
        }

        [TestCase("leading-6", "18px")]
        [TestCase("leading-7.5", "22.5px")]
        [TestCase("leading-gutter", "20px")]
        [TestCase("first:leading-6", "18px")]
        [TestCase("text-sm/6", "18px")]
        [TestCase("text-[14px]/6", "18px")]
        [TestCase("leading-7", "70px")]
        [TestCase("text-sm/7", "21px")]
        [TestCase("text-sm/9", "50px")]
        [TestCase("first:text-sm/6", "18px")]
        public void Given_AProjectSpacingScale_When_ALineHeightIsMounted_Then_ItIsTheThemesLength(string className, string expected)
        {
            // Arrange / Act
            var label = Mount(RootTheme, "flex", className, "hi");

            // Assert
            Assert.That(RenderedTextProbe.Of(label), Does.Contain("<line-height=" + expected + ">"));
        }

        // GREEN_ON_BASE(characterization): the base reads no spacing key for a line height, and a key named as a default
        // leading must go on giving way to it.
        [TestCase("leading-tight")]
        [TestCase("text-sm/tight")]
        public void Given_ASpacingKeyNamedAsADefaultLeading_When_ThatLeadingIsMounted_Then_TheDefaultHolds(string className)
        {
            // Arrange / Act
            var label = Mount(RootTheme, "flex", className, "hi");

            // Assert
            Assert.That(RenderedTextProbe.Of(label), Does.Contain("<line-height=1.25em>"));
        }

        // GREEN_ON_BASE(characterization): the base reads no spacing key either, which a slash must go on not doing.
        [Test]
        public void Given_ANamedSpacingKey_When_ATextSizesSlashNamesIt_Then_TheSlashIsNoLineHeight()
        {
            // Arrange
            Mount(RootTheme, "flex", "", "hi");

            // Act
            bool read;
            using (StyleThemeTokens.Pass(_mounted.Root.Reconciler.HostContext()))
            {
                read = StyleNamedTextSize.TryParseLineHeight("text-sm/gutter", out _, out _);
            }

            // Assert
            Assert.That(read, Is.False);
        }

        [TestCase("leading-6", "30px")]
        [TestCase("text-sm/6", "30px")]
        [TestCase("text-sm/9", "60px")]
        public void Given_AThemeDeclaredUnderAClass_When_ALineHeightIsMountedBelowIt_Then_ItIsThatClassesLength(
            string className, string expected)
        {
            // Arrange
            var label = Mount(ScopedTheme, "flex", className, "hi");

            // Act
            Tick(label);

            // Assert
            Assert.That(RenderedTextProbe.Of(label), Does.Contain("<line-height=" + expected + ">"));
        }

        [TestCase("leading-6")]
        [TestCase("text-sm/6")]
        public void Given_TheDefaultThemeCleared_When_ANumericLineHeightIsMounted_Then_ItWritesNothing(string className)
        {
            // Arrange / Act
            var label = Mount(ClearedTheme, "flex", className, "hi");

            // Assert
            Assert.That(RenderedTextProbe.Of(label), Is.EqualTo("hi"));
        }

        // GREEN_ON_BASE(characterization): a themed size is inline by the time the minimum is derived, on the base too.
        [TestCase("w-10")]
        [TestCase("max-w-10")]
        [TestCase("size-10")]
        [TestCase("first:w-10")]
        public void Given_AProjectSpacingScale_When_ATextItemIsSqueezed_Then_ItsMinimumIsCappedByTheThemesSize(string className)
        {
            // Arrange
            var label = Mount(RootTheme, "flex flex-row w-[20px]", className, "internationalization");

            // Act
            using (var evt = EventBase<GeometryChangedEvent>.GetPooled())
            {
                label.SimulateEvent(evt);
            }
            ForcePanelUpdate(label.panel);

            // Assert
            Assert.That(label.resolvedStyle.minWidth.value, Is.EqualTo(30f));
        }
    }
}
