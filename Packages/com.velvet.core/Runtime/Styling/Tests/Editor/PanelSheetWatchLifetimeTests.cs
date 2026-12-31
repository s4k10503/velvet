using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies how long a panel's stylesheet watch, which BorderPreflight keeps, watches the ancestors of what a
    /// mount rendered, until a disposal leaves nothing Velvet renders into on the panel, and that it rests while the panel is still.
    /// </summary>
    [TestFixture]
    internal sealed class PanelSheetWatchLifetimeTests
    {
        private HeadlessEditorPanelHost _host;
        private PanelPollProbe _probe;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            _probe = new PanelPollProbe(_host.Panel);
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
        private static object Watch(IPanel panel)
        {
            var table = typeof(BorderPreflight).GetField("s_sheetWatches", BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);
            var args = new object[] { panel, null };
            table.GetType().GetMethod("TryGetValue").Invoke(table, args);
            return args[1];
        }

        private static T Read<T>(object watch, string field) => (T)watch.GetType().GetField(field).GetValue(watch);

        // -1 before the panel has had a watch.
        private static int AncestorsWatched(IPanel panel) => Watch(panel) is { } watch ? Read<ICollection>(watch, "Ancestors").Count : -1;

        [Test]
        public void Given_OneMountOnAPanel_When_ItIsDisposed_Then_NoAncestorIsWatched()
        {
            // Arrange
            var mounted = MountOnAnElementOfItsOwn();
            var before = AncestorsWatched(_host.Panel);

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(before > 0 ? AncestorsWatched(_host.Panel) : (int?)null, Is.EqualTo(-1));
        }

        [Test]
        public void Given_OneMountOnAPanel_When_ItIsDisposed_Then_TheWatchsPollHasStopped()
        {
            // Arrange
            var mounted = MountOnAnElementOfItsOwn();
            var poll = Read<PanelTicker.Poll>(Watch(_host.Panel), "Poll");

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(poll.Stopped, Is.True);
        }

        // GREEN_ON_BASE(characterization): the base's poll rests through these shorter ticks as well, its recheck coming
        // later than this one's.
        [Test]
        public void Given_AMountedTree_When_TheStillPanelTicksOn_Then_ThePollDoesNotRunAgain()
        {
            // Arrange
            using var mounted = MountOnAnElementOfItsOwn();
            var poll = Read<PanelTicker.Poll>(Watch(_host.Panel), "Poll");
            _probe.Tick(passes: 5, everyMs: 10);
            var before = PanelPollProbe.LastRunOf(poll);

            // Act
            _probe.Tick(passes: 5, everyMs: 10);

            // Assert
            Assert.That(PanelPollProbe.LastRunOf(poll), Is.EqualTo(before > 0 ? before : -2));
        }

        [Test]
        public void Given_AMountWhoseTargetLeftThePanel_When_ItIsDisposed_Then_NoAncestorIsWatchedThere()
        {
            // Arrange
            var mounted = MountOnAnElementOfItsOwn();
            var before = AncestorsWatched(_host.Panel);
            _host.Root.Clear();

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(before > 0 ? AncestorsWatched(_host.Panel) : (int?)null, Is.EqualTo(-1));
        }

        [Test]
        public void Given_AMountWithAPortalIntoAnotherPanel_When_ItIsDisposed_Then_NoAncestorIsWatchedThere()
        {
            // Arrange
            using var other = new HeadlessEditorPanelHost();
            var target = new VisualElement();
            other.Root.Add(target);
            var mounted = V.Mount(_host.Root,
                V.Portal(target, new VNode[] { V.Div("flex", V.Label(className: "p-2", text: "row")) }));
            var before = AncestorsWatched(other.Panel);

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(before > 0 ? AncestorsWatched(other.Panel) : (int?)null, Is.EqualTo(-1));
        }

        [Test]
        public void Given_TwoMountsOnAPanel_When_BothAreDisposed_Then_NoAncestorIsWatched()
        {
            // Arrange
            var first = MountOnAnElementOfItsOwn();
            var second = MountOnAnElementOfItsOwn();
            var before = AncestorsWatched(_host.Panel);

            // Act
            first.Dispose();
            second.Dispose();

            // Assert
            Assert.That(before > 0 ? AncestorsWatched(_host.Panel) : (int?)null, Is.EqualTo(-1));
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
            Assert.That(AncestorsWatched(_host.Panel), Is.GreaterThan(0));
        }
    }
}
