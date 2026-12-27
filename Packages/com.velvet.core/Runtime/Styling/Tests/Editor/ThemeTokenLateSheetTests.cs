using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what an element shows once a sheet that declares a theme variable is attached, edited or removed after
    /// it was mounted: what it shows when mounted with those sheets.
    /// </summary>
    internal sealed class ThemeTokenLateSheetTests : PanelTestBase
    {
        // Written from this file, since base_red_check.py carries a test's .cs to the merge base without a sheet beside it.
        private const string SheetPath = "Assets/VelvetThemeTokenLateSheet.uss";
        private const string Neutral = "--unread: 1px;";

        private static StateUpdater<string> s_setClass;

        [Component]
        private static VNode RenderSwitchable()
        {
            var (className, setClass) = Hooks.UseState("border-2 p-4");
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

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        private static StyleSheet Sheet(string declarations)
        {
            File.WriteAllText(SheetPath, ":root {\n    " + declarations + "\n}\n");
            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath);
        }

        private void Attach(string declarations) => _window.rootVisualElement.styleSheets.Add(Sheet(declarations));

        // A class behind [&>*]: goes on a container, and what is read is its child.
        private VisualElement Mount(string className)
        {
            var leaf = V.Div(name: "leaf", className: className.StartsWith("[&>*]:") ? "" : className + " w-[100px] h-[100px]");
            _mounted = V.Mount(_window.rootVisualElement,
                V.Div(className: className.StartsWith("[&>*]:") ? className : "", children: new VNode?[] { leaf }));
            ForcePanelUpdate(_window.rootVisualElement.panel);
            return _window.rootVisualElement.Q<VisualElement>("leaf");
        }

        // Past the next poll of the sheets, and the frames that follow it.
        private void Settle()
        {
            var panel = _window.rootVisualElement.panel;
            ForcePanelUpdate(panel);
            System.Threading.Thread.Sleep(110);
            for (var i = 0; i < 3; i++)
            {
                EditorPanelTestHelpers.DriveSchedulerOnce(panel);
                ForcePanelUpdate(panel);
            }
        }

        private string Shown(VisualElement leaf, string property) => property switch
        {
            "ring" => RingOverlay.TryGet(leaf) == null ? "none" : "drawn",
            "shadow" => _mounted.Root.Reconciler.Context.ShadowBindings.ContainsKey(leaf) ? "drawn" : "none",
            "border" => leaf.resolvedStyle.borderLeftWidth.ToString(),
            "padding" => leaf.resolvedStyle.paddingLeft.ToString(),
            "padding-top" => leaf.resolvedStyle.paddingTop.ToString(),
            "radius" => leaf.resolvedStyle.borderBottomLeftRadius.ToString(),
            "colour" => leaf.resolvedStyle.color == Color.red ? "red" : "inherited",
            _ => throw new ArgumentOutOfRangeException(nameof(property)),
        };

        [TestCase("ring-2", "ring", "--color-2: #ff0000;", "none")]
        [TestCase("shadow-md", "shadow", "--shadow-*: initial;", "none")]
        [TestCase("border-2", "border", "--color-2: #ff0000;", "0")]
        [TestCase("first:border-2", "border", "--color-2: #ff0000;", "0")]
        [TestCase("[&>*]:border-2", "border", "--color-2: #ff0000;", "0")]
        [TestCase("p-4", "padding", "--spacing: 3px;", "12")]
        [TestCase("[&>*]:p-4", "padding", "--spacing: 3px;", "12")]
        [TestCase("p-13 pt-2", "padding-top", "--spacing: 3px;", "6")]
        [TestCase("text-center", "colour", "--color-center: #ff0000;", "red")]
        [TestCase("rounded-t-lg", "radius", "--radius-t-lg: 20px;", "20")]
        public void Given_AMountedClass_When_ASheetDeclaringItsKeyIsAttached_Then_TheElementShowsTheKeysMeaning(
            string className, string property, string declaration, string expected)
        {
            // Arrange
            var leaf = Mount(className);
            Settle();

            // Act
            Attach(declaration);
            Settle();

            // Assert
            Assert.That(Shown(leaf, property), Is.EqualTo(expected));
        }

        [TestCase("ring-2", "ring", "--color-2: #ff0000;", "none")]
        [TestCase("shadow-md", "shadow", "--shadow-*: initial;", "none")]
        [TestCase("border-2", "border", "--color-2: #ff0000;", "0")]
        [TestCase("[&>*]:border-2", "border", "--color-2: #ff0000;", "0")]
        [TestCase("p-4", "padding", "--spacing: 3px;", "12")]
        [TestCase("[&>*]:p-4", "padding", "--spacing: 3px;", "12")]
        [TestCase("p-13 pt-2", "padding-top", "--spacing: 3px;", "6")]
        [TestCase("text-center", "colour", "--color-center: #ff0000;", "red")]
        [TestCase("rounded-t-lg", "radius", "--radius-t-lg: 20px;", "20")]
        public void Given_AMountedClass_When_ItsSheetIsEditedToDeclareItsKey_Then_TheElementShowsTheKeysMeaning(
            string className, string property, string declaration, string expected)
        {
            // Arrange
            Attach(Neutral);
            var leaf = Mount(className);
            Settle();

            // Act
            Sheet(declaration);
            Settle();

            // Assert
            Assert.That(Shown(leaf, property), Is.EqualTo(expected));
        }

        [TestCase("ring-2", "ring", "--color-2: #ff0000;", "none", "drawn")]
        [TestCase("shadow-md", "shadow", "--shadow-*: initial;", "none", "drawn")]
        [TestCase("border-2", "border", "--color-2: #ff0000;", "0", "2")]
        [TestCase("first:border-2", "border", "--color-2: #ff0000;", "0", "2")]
        [TestCase("[&>*]:border-2", "border", "--color-2: #ff0000;", "0", "2")]
        [TestCase("p-4", "padding", "--spacing: 3px;", "12", "16")]
        [TestCase("[&>*]:p-4", "padding", "--spacing: 3px;", "12", "16")]
        [TestCase("p-13 pt-2", "padding-top", "--spacing: 3px;", "6", "8")]
        [TestCase("text-center", "colour", "--color-center: #ff0000;", "red", "inherited")]
        [TestCase("rounded-t-lg", "radius", "--radius-t-lg: 20px;", "20", "0")]
        public void Given_AClassMountedWithItsKey_When_TheSheetIsRemoved_Then_TheElementShowsTheDefaultMeaning(
            string className, string property, string declaration, string with, string expected)
        {
            // Arrange
            Attach(declaration);
            var leaf = Mount(className);
            Settle();
            var before = Shown(leaf, property);

            // Act
            _window.rootVisualElement.styleSheets.Remove(AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath));
            Settle();

            // Assert
            Assert.That(before == with ? Shown(leaf, property) : "before: " + before, Is.EqualTo(expected));
        }

        [TestCase("ring-2", "ring", "--color-2: #ff0000;", "drawn")]
        [TestCase("shadow-md", "shadow", "--shadow-*: initial;", "drawn")]
        [TestCase("border-2", "border", "--color-2: #ff0000;", "2")]
        [TestCase("p-13 pt-2", "padding-top", "--spacing: 3px;", "8")]
        public void Given_AKeyAttachedAfterTheMount_When_ItsSheetIsRemovedAgain_Then_TheElementShowsTheDefaultMeaning(
            string className, string property, string declaration, string expected)
        {
            // Arrange
            var leaf = Mount(className);
            Settle();
            var mounted = Shown(leaf, property);
            Attach(declaration);
            Settle();
            var changed = Shown(leaf, property) != mounted;

            // Act
            _window.rootVisualElement.styleSheets.Remove(AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath));
            Settle();

            // Assert
            Assert.That(changed ? Shown(leaf, property) : "never followed the key", Is.EqualTo(expected));
        }

        [Test]
        public void Given_AMountedSpacingClass_When_ItsUnitIsEdited_Then_TheElementTakesTheNewStep()
        {
            // Arrange
            Attach("--spacing: 3px;");
            var leaf = Mount("p-13 pt-2");
            Settle();

            // Act
            Sheet("--spacing: 5px;");
            Settle();

            // Assert
            Assert.That(leaf.resolvedStyle.paddingTop, Is.EqualTo(10f));
        }

        [Test]
        public void Given_ASheetAttachedAfterTheMount_When_ARenderChangesTheClassListBeforeTheNextPoll_Then_TheClassesLeftReadTheKey()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Component(RenderSwitchable, key: "switchable"));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            ForcePanelUpdate(leaf.panel);
            Attach("--color-2: #ff0000;");

            // Act
            s_setClass.Invoke("border-2 p-6");
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            ForcePanelUpdate(leaf.panel);

            // Assert — the padding says the render reached the element.
            Assert.That(leaf.resolvedStyle.paddingLeft == 24f ? leaf.resolvedStyle.borderLeftWidth : float.NaN, Is.Zero);
        }

        [Test]
        public void Given_AMotionRestingInAPose_When_ASheetDeclaringAKeyOfItsPoseIsAttached_Then_ThePoseReadsTheKey()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Motion(name: "leaf",
                variants: new Dictionary<string, MotionVariant> { ["shown"] = "p-13 pt-2" }, initial: "shown", animate: "shown",
                enterOnMount: false));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            Settle();

            // Act
            Attach("--spacing: 3px;");
            Settle();

            // Assert
            Assert.That(leaf.resolvedStyle.paddingTop, Is.EqualTo(6f));
        }
    }
}
