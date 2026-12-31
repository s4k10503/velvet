using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies how long a baked shadow lives once the cache has let it go (<see cref="BoxShadowBaker"/>): while an
    /// element, or the sibling a clipping element's shadow is painted on, still draws it, and no longer. The cache is
    /// overrun by storing bakes past its cap, as a shadow resizing on another panel overruns it.
    /// </summary>
    internal sealed class PaintedBakesTests : PanelTestBase
    {
        private const BindingFlags Priv = BindingFlags.NonPublic | BindingFlags.Static;
        private static readonly string[] s_classes = { "shadow-[0_0_0_8px_#00ff00]" };

        private static IDictionary Cache
            => (IDictionary)typeof(BoxShadowBaker).GetField("s_silhouetteCache", Priv)!.GetValue(null);

        private static void ResetCaches() => typeof(BoxShadowBaker).GetMethod("ResetStaticCaches", Priv)!.Invoke(null, null);

        public override void SetUp()
        {
            base.SetUp();
            ResetCaches();
        }

        public override void TearDown()
        {
            base.TearDown();
            ResetCaches();
        }

        private static void Store(object key) => typeof(BoxShadowBaker).GetMethod("StoreSilhouette", Priv)!
            .Invoke(null, new[] { key, new Texture2D(2, 2) });

        private static void OverrunTheCache()
        {
            var cap = (int)typeof(BoxShadowBaker).GetField("MaxSilhouetteCacheEntries", Priv)!.GetValue(null);
            for (var i = 0; i < cap; i++)
            {
                Store((0L, 0L, 0L, -1 - i, 0, 0, 0L));
            }
        }

        // A painted caster of one shadow layer, which a clipping one paints on its overlay.
        private VisualElement Caster(bool clips, out BoxShadowBinding binding)
        {
            var element = new VisualElement
            {
                style = { width = 40f, height = 40f, overflow = clips ? Overflow.Hidden : Overflow.Visible },
            };
            _window.rootVisualElement.Add(element);
            ForcePanelUpdate(element.panel);
            StyleShadowClass.TryExtract(s_classes, out var layers);
            binding = BoxShadowSilhouette.Attach(element, layers, s_classes);
            ForcePanelUpdate(element.panel);
            EditorPanelTestHelpers.DriveSchedulerOnce(element.panel);
            ForcePanelUpdate(element.panel);
            return element;
        }

        // The one bake painted so far.
        private static Texture2D Painted() => Cache.Values.Cast<Texture2D>().Single();

        // Whether bake is destroyed by act, or null where the overrun cache had destroyed it already.
        private static bool? DestroyedBy(Texture2D bake, Action act)
        {
            OverrunTheCache();
            if (bake == null)
            {
                return null;
            }
            act();
            return bake == null;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_APaintedShadow_When_TheCacheIsOverrun_Then_ItsBakeIsNotDestroyed(bool clips)
        {
            // Arrange
            Caster(clips, out _);
            var bake = Painted();

            // Act
            OverrunTheCache();

            // Assert
            Assert.That(bake == null, Is.False);
        }

        [Test]
        public void Given_APaintedShadow_When_ItsBakeIsReplacedInTheCache_Then_ItIsNotDestroyed()
        {
            // Arrange
            Caster(clips: false, out _);
            var bake = Painted();

            // Act
            Store(Cache.Keys.Cast<object>().Single());

            // Assert
            Assert.That(bake == null, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AShadowWhoseBakeTheCacheLetGo_When_ItIsPaintedAtAnotherSize_Then_TheBakeIsDestroyed(bool clips)
        {
            // Arrange
            var element = Caster(clips, out _);

            // Act
            var destroyed = DestroyedBy(Painted(), () =>
            {
                element.style.width = 60f;
                ForcePanelUpdate(element.panel);
            });

            // Assert
            Assert.That(destroyed, Is.True);
        }

        [Test]
        public void Given_AShadowWhoseBakeTheCacheLetGo_When_ItsElementLeavesThePanel_Then_TheBakeIsDestroyed()
        {
            // Arrange
            var element = Caster(clips: false, out _);

            // Act
            var destroyed = DestroyedBy(Painted(), element.RemoveFromHierarchy);

            // Assert
            Assert.That(destroyed, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AShadowWhoseBakeTheCacheLetGo_When_TheShadowIsTakenOff_Then_TheBakeIsDestroyed(bool clips)
        {
            // Arrange
            var element = Caster(clips, out var binding);

            // Act
            var destroyed = DestroyedBy(Painted(), () => BoxShadowSilhouette.Detach(element, binding));

            // Assert
            Assert.That(destroyed, Is.True);
        }

        [Test]
        public void Given_TwoShadowsOfOneBakeTheCacheLetGo_When_OneLeavesThePanel_Then_TheBakeIsNotDestroyed()
        {
            // Arrange
            var element = Caster(clips: false, out _);
            Caster(clips: false, out _);

            // Act
            var destroyed = DestroyedBy(Painted(), element.RemoveFromHierarchy);

            // Assert
            Assert.That(destroyed, Is.False);
        }

        [Test]
        public void Given_AShadowWhoseBakeTheCacheLetGo_When_TheCachesAreReset_Then_TheBakeIsDestroyed()
        {
            // Arrange
            Caster(clips: false, out _);

            // Act
            var destroyed = DestroyedBy(Painted(), ResetCaches);

            // Assert
            Assert.That(destroyed, Is.True);
        }
    }
}
