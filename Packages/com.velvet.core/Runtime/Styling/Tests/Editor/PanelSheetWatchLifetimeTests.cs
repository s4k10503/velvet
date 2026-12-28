using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies how long a panel's stylesheet watch, which BorderPreflight keeps, watches the ancestors of what a
    /// mount rendered: until the last mount on the panel is disposed.
    /// </summary>
    [TestFixture]
    internal sealed class PanelSheetWatchLifetimeTests
    {
        private HeadlessEditorPanelHost _host;

        [SetUp]
        public void SetUp() => _host = new HeadlessEditorPanelHost();

        [TearDown]
        public void TearDown() => _host.Dispose();

        private MountedTree MountOnAnElementOfItsOwn()
        {
            var target = new VisualElement();
            _host.Root.Add(target);
            return V.Mount(target, V.Div("flex", V.Label(className: "p-2", text: "row")));
        }

        // -1 before the panel has had a watch.
        private int AncestorsWatched()
        {
            var table = typeof(BorderPreflight).GetField("s_sheetWatches", BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);
            var args = new object[] { _host.Panel, null };
            return (bool)table.GetType().GetMethod("TryGetValue").Invoke(table, args)
                ? ((ICollection)args[1].GetType().GetField("Ancestors").GetValue(args[1])).Count
                : -1;
        }

        [Test]
        public void Given_OneMountOnAPanel_When_ItIsDisposed_Then_NoAncestorIsWatched()
        {
            // Arrange
            var mounted = MountOnAnElementOfItsOwn();
            var before = AncestorsWatched();

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(before > 0 ? AncestorsWatched() : (int?)null, Is.EqualTo(-1));
        }

        // GREEN_ON_BASE(characterization): the base watches the ancestors on past every mount's disposal.
        [Test]
        public void Given_TwoMountsOnAPanel_When_OneIsDisposed_Then_AncestorsAreStillWatched()
        {
            // Arrange
            var first = MountOnAnElementOfItsOwn();
            using var second = MountOnAnElementOfItsOwn();

            // Act
            first.Dispose();

            // Assert
            Assert.That(AncestorsWatched(), Is.GreaterThan(0));
        }
    }
}
