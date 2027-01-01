using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that the families written behind a variant whose tokens are not one inline layer each — a clip path, a font
    /// by address, a gradient, the nine-slice utilities and an animation — apply while the variant matches and stop
    /// after. <see cref="VariantBackgroundImagePanelTests"/> holds the background image to the same. A loop that ends
    /// while a variant matches leaves its text size and its opacity to the variant.
    /// </summary>
    [TestFixture]
    internal sealed class VariantDeclinedLayerPanelTests : PanelTestBase
    {
        private bool _darkBefore;

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();
            _darkBefore = VelvetTheme.IsDark;
            VelvetTheme.IsDark = false;
        }

        [TearDown]
        public override void TearDown()
        {
            VelvetTheme.IsDark = _darkBefore;
            base.TearDown();
        }

        // What reading gives in the light, in the dark, and in the light again.
        private string AroundDark(string className, Func<VisualElement, object> reading)
        {
            var leaf = MountAndResolve("w-[100px] h-[100px] " + className);
            var light = reading(leaf);
            VelvetTheme.IsDark = true;
            ForcePanelUpdate(leaf.panel);
            var dark = reading(leaf);
            VelvetTheme.IsDark = false;
            ForcePanelUpdate(leaf.panel);
            return light + " " + dark + " " + reading(leaf);
        }

        // GREEN_ON_BASE(characterization): the base resolves the clip wrapper's mask again when a payload toggles.
        [Test]
        public void Given_AClipPathBehindDark_When_TheThemeTurnsDarkAndBack_Then_ItMasksOnlyMeanwhile()
        {
            // Act
            var masked = AroundDark("dark:clip-path-[circle(40%)]",
                leaf => _mounted.Root.Reconciler.HostContext().Host.Paint.ClipPathBindings[leaf].Wrapper.resolvedStyle.backgroundImage.vectorImage != null);

            // Assert
            Assert.That(masked, Is.EqualTo("False True False"));
        }

        // GREEN_ON_BASE(characterization): the base reads a variant's font token back out of the composed classes.
        [Test]
        public void Given_AnAddressedFontBehindDark_When_TheThemeTurnsDarkAndBack_Then_ItIsTheFontOnlyMeanwhile()
        {
            // Arrange
            var cache = (Dictionary<string, FontAsset>)typeof(VelvetFonts)
                .GetField("_addrCache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null);
            var font = ScriptableObject.CreateInstance<FontAsset>();
            cache["Fonts/Variant"] = font;
            try
            {
                // Act
                var shown = AroundDark("dark:font-[addr:Fonts/Variant]",
                    leaf => leaf.resolvedStyle.unityFontDefinition.fontAsset == font);

                // Assert
                Assert.That(shown, Is.EqualTo("False True False"));
            }
            finally
            {
                _mounted.Dispose();
                _mounted = null;
                cache.Remove("Fonts/Variant");
                UnityEngine.Object.DestroyImmediate(font);
            }
        }

        // GREEN_ON_BASE(characterization): the base bakes a gradient from the composed classes when a payload toggles.
        [Test]
        public void Given_AGradientBehindDark_When_TheThemeTurnsDarkAndBack_Then_ItIsBakedOnlyMeanwhile()
        {
            // Act
            var baked = AroundDark("dark:bg-gradient-to-r dark:from-red-500 dark:to-blue-500",
                leaf => leaf.resolvedStyle.backgroundImage.texture != null);

            // Assert
            Assert.That(baked, Is.EqualTo("False True False"));
        }

        // GREEN_ON_BASE(characterization): the base applies an inset as an inline layer and the type as a class.
        [Test]
        public void Given_NineSliceUtilitiesBehindDark_When_TheThemeTurnsDarkAndBack_Then_TheySliceOnlyMeanwhile()
        {
            // Act
            var sliced = AroundDark("dark:slice-[12] dark:slice-tiled",
                leaf => leaf.resolvedStyle.unitySliceTop + "/" + leaf.resolvedStyle.unitySliceType);

            // Assert
            Assert.That(sliced, Is.EqualTo("0/Sliced 12/Tiled 0/Sliced"));
        }

        // GREEN_ON_BASE(characterization): the base attaches a motion from the composed classes when a payload toggles.
        [Test]
        public void Given_AnAnimationBehindDark_When_TheThemeTurnsDarkAndBack_Then_ItRunsOnlyMeanwhile()
        {
            // Act
            var running = AroundDark("dark:animate-pulse",
                leaf => _mounted.Root.Reconciler.HostContext().Host.Paint.AnimationBindings.ContainsKey(leaf));

            // Assert
            Assert.That(running, Is.EqualTo("False True False"));
        }

        // What reading gives in the dark once a hover's loop has come and gone, and in the light again.
        private string AfterALoopInTheDark(string className, Func<VisualElement, object> reading)
        {
            var leaf = MountAndResolve("w-[100px] h-[100px] hover:animate-pulse " + className);
            VelvetTheme.IsDark = true;
            using (var over = PointerOverEvent.GetPooled())
            {
                leaf.SimulateEvent(over);
            }
            using (var left = PointerOutEvent.GetPooled())
            {
                leaf.SimulateEvent(left);
            }
            var dark = reading(leaf);
            VelvetTheme.IsDark = false;
            return dark + " " + reading(leaf);
        }

        [Test]
        public void Given_ATextSizeBehindDark_When_ALoopEndsInTheDark_Then_TheSizeStillGoesInTheLight()
        {
            // Act
            var size = AfterALoopInTheDark("text-[10px] dark:text-lg/6", leaf => leaf.style.fontSize.value.value);

            // Assert
            Assert.That(size, Is.EqualTo("18 10"));
        }

        [Test]
        public void Given_AnOpacityBehindDark_When_ALoopEndsInTheDark_Then_TheOpacityComesBackUntilTheLight()
        {
            // Act
            var opacity = AfterALoopInTheDark("dark:opacity-[0.5]",
                leaf => leaf.style.opacity.keyword == StyleKeyword.Null ? "none" : "half");

            // Assert
            Assert.That(opacity, Is.EqualTo("half none"));
        }
    }
}
