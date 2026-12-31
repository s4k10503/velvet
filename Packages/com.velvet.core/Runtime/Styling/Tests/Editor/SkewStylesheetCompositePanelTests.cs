#nullable enable
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// A skewed element whose rotate or scale a stylesheet of the application's own declares draws the composite of
    /// that rotate or scale with the skew.
    /// </summary>
    internal sealed class SkewStylesheetCompositePanelTests : PanelTestBase
    {
        // Written from this file rather than shipped as a stylesheet beside it: base_red_check.py carries the
        // branch's .cs test files and TestUtilities onto the merge base, so a sheet beside them is absent there and
        // every reading is NaN.
        private const string RulesPath = "Assets/VelvetSkewStylesheetRules.uss";

        private const string RulesText =
            ".sheet-rotated { rotate: 20deg; }\n.sheet-scaled { scale: 1.2 1.2; }\n.sheet-late { rotate: 25deg; }\n";

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        public override void TearDown()
        {
            try
            {
                base.TearDown();
            }
            finally
            {
                AssetDatabase.DeleteAsset(RulesPath);
            }
        }

        private static StyleSheet? Rules()
        {
            File.WriteAllText(RulesPath, RulesText);
            AssetDatabase.ImportAsset(RulesPath, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<StyleSheet>(RulesPath);
        }

        // The slots' matrix, or NaN throughout where the rules did not load, so a missing sheet fails the comparison
        // rather than skipping it.
        private static float[] Measured(StyleSheet? rules, VisualElement caster)
            => rules != null ? SkewCompositeMath.Drawn(caster) : new[] { float.NaN, float.NaN, float.NaN, float.NaN };

        private void Attach(StyleSheet? rules)
        {
            if (rules != null)
            {
                _window.rootVisualElement.styleSheets.Add(rules);
            }
        }

        private VisualElement Mount(string className)
        {
            _mounted = V.Mount(_window.rootVisualElement,
                V.Div(name: "caster", className: className));
            var caster = _window.rootVisualElement.Q<VisualElement>("caster");
            ForcePanelUpdate(caster.panel);
            ForcePanelUpdate(caster.panel);
            return caster;
        }

        // GREEN_ON_BASE(refactor): each row is a case the base runs as a method of its own.
        [TestCase("w-[200px] h-[48px] skew-x-12 sheet-rotated", 20f, 1f,
            TestName = "Given_ASkewBesideAStylesheetRotate_When_ItIsDrawn_Then_TheMatrixIsTheRotateComposedWithTheSkew")]
        [TestCase("w-[200px] h-[48px] skew-x-12 sheet-scaled", 0f, 1.2f,
            TestName = "Given_ASkewBesideAStylesheetScale_When_ItIsDrawn_Then_TheMatrixIsTheScaleComposedWithTheSkew")]
        [TestCase("w-[200px] h-[48px] skew-x-12 sheet-rotated rotate-[10deg]", 10f, 1f,
            TestName = "Given_ASkewBesideAStylesheetRotateAndAnInlineRotate_When_ItIsDrawn_Then_TheInlineRotateIsComposed")]
        public void Given_ASkewBesideAStylesheetTransform_When_ItIsDrawn_Then_TheTransformInForceIsComposedWithTheSkew(
            string classes, float degrees, float scale)
        {
            // Arrange
            var rules = Rules();
            Attach(rules);
            var caster = Mount(classes);

            // Act
            var drawn = Measured(rules, caster);

            // Assert
            Assert.That(drawn, Is.EqualTo(SkewCompositeMath.Composite(degrees, scale, scale, 12f, 0f)).Within(1e-3f));
        }

        // GREEN_ON_BASE(characterization): main already carries the behaviour this case pins.
        [Test]
        public void Given_ASkewedElementWithNoRotateRule_When_AStylesheetGivingItOneIsAttached_Then_TheMatrixIsTheRotateComposedWithTheSkew()
        {
            // Arrange
            var caster = Mount("w-[200px] h-[48px] skew-x-12 sheet-late");
            var rules = Rules();

            // Act
            Attach(rules);
            ForcePanelUpdate(caster.panel);
            ForcePanelUpdate(caster.panel);

            // Assert
            Assert.That(Measured(rules, caster), Is.EqualTo(SkewCompositeMath.Composite(25f, 1f, 1f, 12f, 0f)).Within(1e-3f));
        }

        // GREEN_ON_BASE(characterization): main already carries the behaviour this case pins.
        [Test]
        public void Given_ASkewedElementWithAStylesheetRotate_When_TheStylesheetIsDetached_Then_OnlyTheSkewIsDrawn()
        {
            // Arrange
            var rules = Rules();
            Attach(rules);
            var caster = Mount("w-[200px] h-[48px] skew-x-12 sheet-rotated");

            // Act
            if (rules != null) _window.rootVisualElement.styleSheets.Remove(rules);
            ForcePanelUpdate(caster.panel);
            ForcePanelUpdate(caster.panel);

            // Assert
            Assert.That(Measured(rules, caster), Is.EqualTo(SkewCompositeMath.Composite(0f, 1f, 1f, 12f, 0f)).Within(1e-3f));
        }
    }
}
