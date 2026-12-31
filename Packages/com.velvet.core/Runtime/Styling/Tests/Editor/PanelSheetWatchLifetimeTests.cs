using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies how long a panel's stylesheet watch, which BorderPreflight keeps, watches the ancestors of what a
    /// mount rendered, until the last mount on the panel is disposed, and that it rests while the panel is still.
    /// </summary>
    [TestFixture]
    internal sealed class PanelSheetWatchLifetimeTests
    {
        private HeadlessEditorPanelHost _host;
        private double _seconds;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            _seconds = 1;
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, () => _seconds);
        }

        [TearDown]
        public void TearDown() => _host.Dispose();

        private MountedTree MountOnAnElementOfItsOwn()
        {
            var target = new VisualElement();
            _host.Root.Add(target);
            return V.Mount(target, V.Div("flex", V.Label(className: "p-2", text: "row")));
        }

        // Null before the panel has had a watch.
        private object Watch()
        {
            var table = typeof(BorderPreflight).GetField("s_sheetWatches", BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);
            var args = new object[] { _host.Panel, null };
            table.GetType().GetMethod("TryGetValue").Invoke(table, args);
            return args[1];
        }

        private static T Read<T>(object watch, string field) => (T)watch.GetType().GetField(field).GetValue(watch);

        private void TickFiveTimes()
        {
            for (var i = 0; i < 5; i++)
            {
                _seconds += 0.02;
                EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            }
        }

        private static long? RanAt(PanelTicker.Poll poll)
            => (long?)typeof(PanelTicker.Poll).GetField("_ranAt", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(poll);

        // -1 before the panel has had a watch.
        private int AncestorsWatched() => Watch() is { } watch ? Read<ICollection>(watch, "Ancestors").Count : -1;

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

        [Test]
        public void Given_OneMountOnAPanel_When_ItIsDisposed_Then_TheWatchsPollHasStopped()
        {
            // Arrange
            var mounted = MountOnAnElementOfItsOwn();
            var poll = Read<PanelTicker.Poll>(Watch(), "Poll");

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(poll.Stopped, Is.True);
        }

        [Test]
        public void Given_AMountedTree_When_TheStillPanelTicksOn_Then_ThePollDoesNotRunAgain()
        {
            // Arrange
            using var mounted = MountOnAnElementOfItsOwn();
            var poll = Read<PanelTicker.Poll>(Watch(), "Poll");
            TickFiveTimes();
            var ranAt = RanAt(poll);

            // Act
            TickFiveTimes();

            // Assert
            Assert.That(RanAt(poll), Is.EqualTo(ranAt ?? -1));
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
