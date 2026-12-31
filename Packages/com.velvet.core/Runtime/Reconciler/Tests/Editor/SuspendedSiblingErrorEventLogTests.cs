using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins how a pass that commits nothing goes on past the component that suspended it: into what a settled read
    /// shows, and into an error behind that component. Each string is the sequence react-dom 19.2.3 produces for the
    /// same tree.
    /// </summary>
    [TestFixture]
    internal sealed class SuspendedSiblingErrorEventLogTests
    {
        private enum Boundary { None, AroundTheHost, AroundTheThrower, AroundTheThrowerReadingInItsFallback }

        private static Dictionary<string, VelvetTaskCompletionSource<int>> s_sources;
        private static Dictionary<string, CancellationToken> s_tokens;
        private static Func<VNode[]> s_mounted;
        private static ComponentFiber s_sliced;
        private static Boundary s_boundary;
        private static bool s_suspense;
        private static bool s_throws;

        private EventLog _log;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            s_sources = new Dictionary<string, VelvetTaskCompletionSource<int>>();
            s_tokens = new Dictionary<string, CancellationToken>();
            s_boundary = Boundary.None;
            s_suspense = true;
            s_throws = false;
        }

        private sealed record ReaderProps(string Name, int Key, VNode Below = null);

        [Component(Compiler = false)]
        private static VNode Reader(ReaderProps props)
        {
            var log = EventLog.UseLog();
            EventLog.UseRender(props.Name, props.Key);
            Hooks.Use<int>(token =>
            {
                if (props.Key == 0) return VelvetTask.FromResult(0);
                log.Add("load:" + props.Name);
                s_tokens[props.Name] = token;
                return (s_sources[props.Name] = new VelvetTaskCompletionSource<int>()).Task;
            }, props.Key);
            return V.Div(children: new[] { props.Below });
        }

        [Component(Compiler = false)]
        private static VNode Bad(int key)
        {
            EventLog.UseRender("Bad", key);
            if (s_throws && key == 1) throw new InvalidOperationException("bad");
            return V.Label(text: "ok");
        }

        [Component(Compiler = false, IsErrorBoundary = true, DisplayName = "O")]
        private static VNode Catching(VNode below)
        {
            Hooks.UseFallback(static _ => s_boundary == Boundary.AroundTheThrowerReadingInItsFallback
                ? V.Component(Reader, new ReaderProps("FB", 1), key: "fb")
                : V.Label(text: "failed"));
            return below;
        }

        [Component(Compiler = false)]
        private static VNode Host()
        {
            var (key, _) = EventLog.UseState("Key", 0);
            EventLog.UseTransition("Host");
            EventLog.UseRender("Host", key);
            var bad = V.Component(Bad, key, key: "bad");
            var children = new VNode[]
            {
                V.Component(Reader, new ReaderProps("A", key, V.Component(Reader, new ReaderProps("A2", key), key: "a2")), key: "a"),
                s_boundary >= Boundary.AroundTheThrower ? V.Component(Catching, (VNode)bad, key: "bad") : bad,
                V.Component(Reader, new ReaderProps("B", key), key: "b"),
            };
            return s_suspense ? V.Suspense(fallback: V.Label(text: "loading"), children: children) : V.Div(children: children);
        }

        [Component(Compiler = false, IsErrorBoundary = true, DisplayName = "Outer")]
        private static VNode Outer(VNode below)
        {
            Hooks.UseFallback(static _ => V.Label(text: "failed"));
            return below;
        }

        private static VNode ReaderOf(string name) => V.Component(Reader, new ReaderProps(name, 1), key: name);

        private static VNode CatchingAround(params VNode[] below)
            => V.Component(Catching, (VNode)V.Fragment(children: below), key: "catching");

        [Component(Compiler = false)]
        private static VNode MountingHost()
        {
            var (key, _) = EventLog.UseState("Key", 0);
            EventLog.UseTransition("Host");
            EventLog.UseRender("Host", key);
            return V.Div(children: key == 0 ? Array.Empty<VNode>() : s_mounted());
        }

        // Three of the rows are Portals, since a component among them would leave the render in one slice.
        [Component(Compiler = false)]
        private static VNode SlicedHost()
        {
            s_sliced = FiberAmbientStack.Current;
            var (key, _) = EventLog.UseState("Key", 0);
            EventLog.UseTransition("Host");
            EventLog.UseRender("Host", key);
            var rows = new VNode[key == 0 ? 1 : 41];
            for (var i = 0; i < rows.Length; i++) rows[i] = V.Label(text: "row-" + i);
            if (key == 0) return V.Fragment(children: rows);
            rows[20] = InAPortal(V.Component(Around, ReaderOf("A"), key: "around"));
            rows[25] = InAPortal(CatchingAround(V.Component(Bad, key, key: "bad")));
            rows[30] = InAPortal(ReaderOf("B"));
            return V.Fragment(children: rows);
        }

        [Component(Compiler = false)]
        private static VNode Around(VNode below) => V.Div(children: new[] { below });

        private static VNode InAPortal(VNode child) => V.Portal(new UnityEngine.UIElements.VisualElement(), new[] { child });

        private MountedTree MountAndMountInATransition(Func<VNode[]> mountedByIt)
        {
            (s_throws, s_mounted) = (true, mountedByIt);
            var mounted = MountHost(V.Component(MountingHost, key: "host"));
            StartTheTransition(mounted);
            return mounted;
        }

        private MountedTree MountHost(VNode host)
        {
            var mounted = V.Mount(new UnityEngine.UIElements.VisualElement(), _log.Provide(host), _log.ReportingErrors());
            mounted.DrainForTest();
            return mounted;
        }

        private MountedTree Mount()
        {
            VNode host = V.Component(Host, key: "host");
            if (s_boundary == Boundary.AroundTheHost) host = V.Component(Catching, host, key: "around");
            return MountHost(host);
        }

        private static void Flush(MountedTree mounted)
        {
            mounted.FlushStateForTest();
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
        }

        // Clears what comes ahead of the declined render: the render that shows the transition pending.
        private void StartTheTransition(MountedTree mounted)
        {
            _log.Transition("Host").Invoke(() => _log.Setter<int>("Key").Invoke(1));
            Flush(mounted);
        }

        private string FromTheFirstRenderOfTheUpdate()
        {
            var log = _log.ToString();
            var at = log.IndexOf("render:Host=1", StringComparison.Ordinal);
            return at < 0 ? log : log.Substring(at);
        }

        private void Settle(MountedTree mounted, string name)
        {
            _log.Clear();
            s_sources[name].TrySetResult(7);
            Flush(mounted);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Given_ATransitionWaitingForTwoReads_When_TheFirstSettles_Then_TheReadBelowItStartsWhileTheOtherIsPending(bool suspense)
        {
            // Arrange
            s_suspense = suspense;
            using var mounted = Mount();
            StartTheTransition(mounted);

            // Act
            Settle(mounted, "A");

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo(
                "render:Host=1 render:A=1 render:A2=1 load:A2 render:Bad=1 render:B=1"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Given_AnErrorBehindAComponentATransitionSuspends_When_TheTransitionRenders_Then_TheRenderStopsThereAndShowsNothing(bool suspense)
        {
            // Arrange
            (s_suspense, s_throws, s_boundary) = (suspense, true, Boundary.AroundTheHost);
            using var mounted = Mount();

            // Act
            StartTheTransition(mounted);

            // Assert
            Assert.That(FromTheFirstRenderOfTheUpdate(), Is.EqualTo("render:Host=1 render:A=1 load:A render:Bad=1"));
        }

        // GREEN_ON_BASE(characterization): the base stops at each pending read, so the last one to settle is the first it renders the thrower behind.
        [Test]
        public void Given_AnErrorBehindReadsATransitionWaitsFor_When_TheLastOfThemSettles_Then_TheBoundaryCatchesIt()
        {
            // Arrange
            (s_throws, s_boundary) = (true, Boundary.AroundTheHost);
            using var mounted = Mount();
            StartTheTransition(mounted);
            Settle(mounted, "A");

            // Act
            Settle(mounted, "A2");

            // Assert
            Assert.That(_log.ToString(), Does.EndWith("render:Bad=1 caught:O:bad"));
        }

        [Test]
        public void Given_AnErrorABoundaryCatchesBehindAComponentATransitionSuspends_When_TheTransitionRenders_Then_TheReadBehindItStarts()
        {
            // Arrange
            (s_throws, s_boundary) = (true, Boundary.AroundTheThrower);
            using var mounted = Mount();

            // Act
            StartTheTransition(mounted);

            // Assert
            Assert.That(FromTheFirstRenderOfTheUpdate(), Is.EqualTo(
                "render:Host=1 render:A=1 load:A render:Bad=1 render:B=1 load:B"));
        }

        [Test]
        public void Given_AFallbackThatReadsBehindAComponentATransitionSuspends_When_TheTransitionRenders_Then_ItsReadAndTheOneBehindItStart()
        {
            // Arrange
            (s_throws, s_boundary) = (true, Boundary.AroundTheThrowerReadingInItsFallback);
            using var mounted = Mount();

            // Act
            StartTheTransition(mounted);

            // Assert
            Assert.That(FromTheFirstRenderOfTheUpdate(), Is.EqualTo(
                "render:Host=1 render:A=1 load:A render:Bad=1 render:FB=1 load:FB render:B=1 load:B"));
        }

        // GREEN_ON_BASE(characterization): the base stops at the pending read, so it renders the thrower only once that has settled; deleting the CarriedReads.Drop call in FiberRenderer.UnmountWork reddens it.
        [Test]
        public void Given_AReaderATransitionMountsInTheBoundaryThatCatchesBehindIt_When_ItsReadSettles_Then_TheBoundaryShowsItsFallback()
        {
            // Arrange
            using var mounted = MountAndMountInATransition(
                () => new[] { CatchingAround(ReaderOf("A"), V.Component(Bad, 1, key: "bad")) });

            // Act
            Settle(mounted, "A");

            // Assert
            Assert.That(_log.ToString(), Does.EndWith("render:Host=1 render:A=1 render:Bad=1 caught:O:bad"));
        }

        [TestCase("A", "B")]
        [TestCase("B", "A")]
        public void Given_AReaderInTheBoundaryThatCatchesAndOneBehindIt_When_BothReadsSettle_Then_NeitherIsStartedAgain(string first, string last)
        {
            // Arrange
            using var mounted = MountAndMountInATransition(
                () => new[] { CatchingAround(ReaderOf("A"), V.Component(Bad, 1, key: "bad")), ReaderOf("B") });
            Settle(mounted, first);

            // Act
            Settle(mounted, last);

            // Assert
            Assert.That(_log.ToString(), Does.EndWith("render:Host=1 render:A=1 render:Bad=1 render:B=1 caught:O:bad"));
        }

        // GREEN_ON_BASE(characterization): the base stops at the pending read, so it renders the outer thrower only once that has settled; deleting the CarriedReads.Drop call in FiberRenderer.UnmountWork reddens it.
        [Test]
        public void Given_AFallbackThatReadsInsideABoundaryCatchingBehindIt_When_ItsReadSettles_Then_TheOuterBoundaryShowsItsFallback()
        {
            // Arrange
            s_boundary = Boundary.AroundTheThrowerReadingInItsFallback;
            using var mounted = MountAndMountInATransition(() => new VNode[]
            {
                V.Component(Outer, (VNode)V.Fragment(children: new[]
                {
                    CatchingAround(V.Component(Bad, 1, key: "bad")), V.Component(Bad, 1, key: "behind"),
                }), key: "outer"),
            });

            // Act
            Settle(mounted, "FB");

            // Assert
            Assert.That(_log.ToString(), Does.EndWith(
                "render:Host=1 render:Bad=1 render:FB=1 render:Bad=1 caught:Outer:bad"));
        }

        [Test]
        public void Given_AReaderAnUpdateMountsInTheBoundaryThatCatchesBehindIt_When_TheFallbackIsShown_Then_ItsReadIsCancelled()
        {
            // Arrange
            (s_throws, s_mounted) = (true, () => new[] { CatchingAround(ReaderOf("A"), V.Component(Bad, 1, key: "bad")) });
            using var mounted = MountHost(V.Component(MountingHost, key: "host"));

            // Act
            _log.Setter<int>("Key").Invoke(1);
            Flush(mounted);

            // Assert
            Assert.That(s_tokens["A"].IsCancellationRequested, Is.True);
        }

        [Test]
        public void Given_AComponentWhoseChildReadsInALaterSlice_When_ABoundaryBesideItCatches_Then_TheReadBehindBothStarts()
        {
            // Arrange
            s_throws = true;
            using var mounted = MountHost(V.Component(SlicedHost, key: "host"));
            _log.Transition("Host").Invoke(() => _log.Setter<int>("Key").Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_sliced.FlushStateWithTinyBudgetForTest();
            for (var slices = 0; slices < 100 && s_sliced.HasPendingReconcileWorkForTest(); slices++)
            {
                FiberWorkLoop.ContinueReconcile(s_sliced);
            }

            // Assert
            Assert.That(FromTheFirstRenderOfTheUpdate(), Is.EqualTo(
                "render:Host=1 render:A=1 load:A render:Bad=1 render:B=1 load:B"));
        }

        [TestCase(true, "caught:O:bad")]
        [TestCase(false, "uncaught:bad")]
        public void Given_AnErrorBehindAComponentAnUpdateSuspendsWithNoSuspense_When_TheUpdateRenders_Then_ItIsReportedAtOnce(bool boundary, string reported)
        {
            // Arrange
            (s_suspense, s_throws, s_boundary) = (false, true, boundary ? Boundary.AroundTheHost : Boundary.None);
            using var mounted = Mount();

            // Act
            _log.Setter<int>("Key").Invoke(1);
            Flush(mounted);

            // Assert
            Assert.That(FromTheFirstRenderOfTheUpdate(), Is.EqualTo(
                "render:Host=1 render:A=1 load:A render:Bad=1 " + reported));
        }
    }
}
