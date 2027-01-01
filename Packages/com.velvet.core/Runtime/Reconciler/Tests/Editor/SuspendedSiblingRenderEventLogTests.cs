#nullable enable
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins which children of a <c>V.Suspense</c> each render reaches where some of them suspend, as one
    /// <see cref="EventLog"/> string per case, each the sequence react-dom 19.2.3 produces for the same tree: an update
    /// stops at the first that suspends, commits the fallback and renders the children again past it, and the attempt a
    /// settled read asks for stops at the next.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.WithTheTestRenderer))]
    internal sealed class SuspendedSiblingRenderEventLogTests
    {
        private readonly EventLogRenderer _renderer;

        public SuspendedSiblingRenderEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        private sealed class Reads
        {
            internal readonly VelvetTaskCompletionSource<int> First = new();
            internal readonly VelvetTaskCompletionSource<int> Second = new();
            internal readonly List<string> Started = new();

            internal VelvetTask<int> Start(string name)
            {
                Started.Add(name);
                return (name == "R1" ? First : Second).Task;
            }
        }

        private sealed record HostProps(Reads Reads, bool OnMount, bool ThrowsLate);

        private sealed record ReaderProps(Reads Reads, string Name, bool Suspends);

        private sealed record LookProps(string Name, bool Throws);

        [Component]
        private static VNode Look(LookProps props)
        {
            EventLog.UseRender(props.Name);
            EventLog.UseCommit(props.Name, null);
            if (props.Throws) throw new InvalidOperationException("late");
            return V.Label(text: props.Name);
        }

        [Component]
        private static VNode Reader(ReaderProps props)
        {
            EventLog.UseRender(props.Name);
            Hooks.Use(() => props.Suspends ? props.Reads.Start(props.Name) : VelvetTask.FromResult(0), props.Suspends);
            return V.Label(text: props.Name);
        }

        [Component]
        private static VNode Fallback()
        {
            EventLog.UseCommit("F", null);
            return V.Label(text: "loading");
        }

        // Uncompiled, so that each render hands its children new nodes, as an uncompiled React component does.
        [Component(Compiler = false, IsErrorBoundary = true, DisplayName = "O")]
        private static VNode Boundary(HostProps props)
        {
            Hooks.UseFallback(static _ => V.Label(text: "failed"));
            var (updated, _) = EventLog.UseState("Suspends", false);
            var suspends = props.OnMount || updated;
            return V.Suspense(fallback: V.Component(Fallback, key: "f"), children: new VNode[]
            {
                V.Component(Look, new LookProps("A", false), key: "a"),
                V.Component(Reader, new ReaderProps(props.Reads, "R1", suspends), key: "r1"),
                V.Component(Look, new LookProps("B", props.ThrowsLate && suspends), key: "b"),
                V.Div(key: "d", children: new VNode[]
                {
                    V.Component(Reader, new ReaderProps(props.Reads, "R2", suspends), key: "r2"),
                    V.Component(Look, new LookProps("C", false), key: "c"),
                }),
            });
        }

        private MountedEventLogTree Mount(EventLog log, HostProps props)
        {
            var mounted = _renderer.Mount(log.Provide(V.Component(Boundary, props, key: "host")), log.ReportingErrors());
            mounted.DrainForTest();
            return mounted;
        }

        [Test]
        public void Given_TwoChildrenThatRead_When_TheirSuspenseMounts_Then_TheRenderBehindTheFallbackReachesEveryChild()
        {
            // Arrange
            var log = new EventLog();

            // Act
            using var mounted = Mount(log, new HostProps(new Reads(), OnMount: true, ThrowsLate: false));

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:A render:R1 commit:F= render:A render:R1 render:B render:R2 render:C"));
        }

        [Test]
        public void Given_AMountWaitingForTwoReads_When_TheFirstSettles_Then_TheAttemptStopsAtTheSecond()
        {
            // Arrange
            var reads = new Reads();
            var log = new EventLog();
            using var mounted = Mount(log, new HostProps(reads, OnMount: true, ThrowsLate: false));
            log.Clear();

            // Act
            reads.First.TrySetResult(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("render:A render:R1 render:B render:R2"));
        }

        [Test]
        public void Given_AMountWaitingForTheLastOfTwoReads_When_ItSettles_Then_OneRenderShowsTheChildren()
        {
            // Arrange
            var reads = new Reads();
            var log = new EventLog();
            using var mounted = Mount(log, new HostProps(reads, OnMount: true, ThrowsLate: false));
            reads.First.TrySetResult(1);
            mounted.DrainForTest();
            log.Clear();

            // Act
            reads.Second.TrySetResult(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:A render:R1 render:B render:R2 render:C commit:A= commit:B= commit:C="));
        }

        [Test]
        public void Given_AMountThatRendersItsChildrenAgainUntilTheirReadsSettle_When_TheyAreShown_Then_EachReadWasStartedOnce()
        {
            // Arrange
            var reads = new Reads();
            using var mounted = Mount(new EventLog(), new HostProps(reads, OnMount: true, ThrowsLate: false));

            // Act
            reads.First.TrySetResult(1);
            mounted.DrainForTest();
            reads.Second.TrySetResult(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(" ", reads.Started), Is.EqualTo("R1 R2"));
        }

        [Test]
        public void Given_AMountWaitingForTwoReads_When_AnUpdateRendersItsChildrenAgain_Then_NeitherReadIsStartedAgain()
        {
            // Arrange
            var reads = new Reads();
            var log = new EventLog();
            using var mounted = Mount(log, new HostProps(reads, OnMount: true, ThrowsLate: false));

            // Act
            log.Setter<bool>("Suspends").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(" ", reads.Started), Is.EqualTo("R1 R2"));
        }

        [Test]
        public void Given_ShownChildren_When_AnUpdateSuspendsTwoOfThem_Then_TheRenderBehindTheFallbackReachesEveryChild()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, new HostProps(new Reads(), OnMount: false, ThrowsLate: false));
            log.Clear();

            // Act
            log.Setter<bool>("Suspends").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "render:A render:R1 commit:F= render:A render:R1 render:B render:R2 render:C"));
        }

        [Test]
        public void Given_AHiddenChildBehindTheOneThatSuspends_When_ItThrows_Then_TheErrorIsCaughtBehindTheFallbacksCommit()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, new HostProps(new Reads(), OnMount: false, ThrowsLate: true));

            // Act
            log.Setter<bool>("Suspends").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Does.Match("commit:F= .*caught:O:late$"));
        }
    }
}
