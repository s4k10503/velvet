#nullable enable
using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins which steps of a pass the core announces to its <see cref="HostConfig"/>, in which order, and which a throw
    /// in one of them skips, as one <see cref="EventLog"/> string per case. The host each case installs records a call and
    /// hands it on to the UI Toolkit host.
    /// </summary>
    [TestFixture]
    internal sealed class HostStepEventLogTests
    {
        private sealed class RecordingHost : HostConfig
        {
            private readonly HostConfig _inner;
            private readonly EventLog _log;
            private readonly VisualElement? _container;
            private readonly HostStep? _failing;

            internal RecordingHost(HostConfig inner, EventLog log, VisualElement? container = null, HostStep? failing = null)
            {
                _inner = inner;
                _log = log;
                _container = container;
                _failing = failing;
            }

            internal override HostInstance Container => _inner.Container;

            internal override IHostScheduler Scheduler => _inner.Scheduler;

            internal override IFrameClock FrameClock => _inner.FrameClock;

            public override void Dispose() => _inner.Dispose();

            internal override HostInstance ParentOf(HostInstance instance) => _inner.ParentOf(instance);

            internal override ComponentFiber? OwnerOf(HostInstance instance) => _inner.OwnerOf(instance);

            internal override void EnterRender()
            {
                _log.Add("EnterRender");
                _inner.EnterRender();
            }

            internal override void ExitRender()
            {
                _log.Add("ExitRender");
                _inner.ExitRender();
            }

            internal override void PrepareLayoutRead(HostInstance instance)
            {
                _log.Add("PrepareLayoutRead");
                _inner.PrepareLayoutRead(instance);
            }

            internal override void At(HostStep step, HostInstance at = default)
            {
                _log.Add(_container != null && ReferenceEquals(at.Value, _container) ? step + "@container" : step.ToString());
                _inner.At(step, at);
                if (step == _failing) throw new InvalidOperationException("boom");
            }
        }

        private sealed class LayoutFailingHost : HostConfig
        {
            private readonly HostConfig _inner;

            internal LayoutFailingHost(HostConfig inner) => _inner = inner;

            internal override HostInstance Container => _inner.Container;

            internal override IHostScheduler Scheduler => _inner.Scheduler;

            internal override IFrameClock FrameClock => _inner.FrameClock;

            public override void Dispose() => _inner.Dispose();

            internal override HostInstance ParentOf(HostInstance instance) => _inner.ParentOf(instance);

            internal override ComponentFiber? OwnerOf(HostInstance instance) => _inner.OwnerOf(instance);

            internal override void EnterRender() => _inner.EnterRender();

            internal override void ExitRender() => _inner.ExitRender();

            internal override void PrepareLayoutRead(HostInstance instance) => throw new InvalidOperationException("measure");

            internal override void At(HostStep step, HostInstance at = default) => _inner.At(step, at);
        }

        private static ReconcilerContext ContextOf(MountedTree mounted) => mounted.Root.Reconciler!.Context;

        [Component]
        private static VNode Counter()
        {
            var (count, _) = EventLog.UseState("Count", 0);
            EventLog.UseCommit("C", count);
            return V.Label(text: "count:" + count);
        }

        [Component]
        private static VNode RefPerCount()
        {
            var (count, _) = EventLog.UseState("Count", 0);
            // Captures the count: without a capture every render would hand over one delegate.
            var attach = Hooks.UseCallback<Func<VisualElement, Action?>>(_ => count < 0 ? () => { } : null, count);
            return V.Label(text: "count:" + count, refCallback: attach!);
        }

        private sealed class Gate
        {
            internal VelvetTaskCompletionSource<int>? Source;
        }

        private sealed record ReaderProps(int Blocked, Gate Gate);

        [Component]
        private static VNode Reader(ReaderProps props)
        {
            var value = Hooks.Use(() => props.Blocked > 0
                ? (props.Gate.Source = new VelvetTaskCompletionSource<int>()).Task
                : VelvetTask.FromResult(0), props.Blocked);
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode SuspenseHost(Gate gate)
        {
            var (blocked, _) = EventLog.UseState("Block", 0);
            return V.Suspense(
                fallback: V.Label(text: "waiting"),
                children: new VNode[] { V.Component(Reader, new ReaderProps(blocked, gate), key: "reader") });
        }

        private static VNode Caught(VNode child)
            => V.ErrorBoundary(static error => V.Label(name: "fallback", text: "caught " + error.Message), new VNode?[] { child });

        private static string ReconcileInto(VisualElement container, HostStep failing)
        {
            var log = new EventLog();
            using var reconciler = new Reconciler();
            var context = reconciler.Context;
            var host = context.HostConfig;
            context.HostConfig = new RecordingHost(host, log, container, failing);
            try
            {
                reconciler.Reconcile(container, Array.Empty<VNode>(), new VNode[] { V.Div() });
            }
            catch (InvalidOperationException exception)
            {
                log.Add("threw:" + exception.Message);
            }
            context.HostConfig = host;
            return log.ToString();
        }

        // Dropping the LayoutEffectsDone call in FiberWave.CommitDeferred reddens it.
        [Test]
        public void Given_AMountedComponent_When_ADrainRendersIt_Then_TheHostHearsItsRenderThePassAndTheLayoutEffectsInTurn()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(Counter)));
            mounted.DrainForTest();
            ContextOf(mounted).HostConfig = new RecordingHost(ContextOf(mounted).HostConfig, log);
            log.Clear();

            // Act
            log.Setter<int>("Count").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "EnterRender ExitRender BeforeWrites WritesApplied PortalsPlaced PlacementEnded DisposalsDone DisposalsEnded "
                + "PassEnding PassEnded FlushApplied LayoutEffectsNext PrepareLayoutRead commit:C=1 LayoutEffectsDone "
                + "RenderCommitted"));
        }

        // Dropping the rethrow of what WritesApplied threw reddens it.
        [Test]
        public void Given_AHostThatThrowsAtWritesApplied_When_ThePassEnds_Then_ItSkipsToTheEndOfThePass()
        {
            // Arrange
            var container = new VisualElement();

            // Act
            var steps = ReconcileInto(container, HostStep.WritesApplied);

            // Assert
            Assert.That(steps, Is.EqualTo(
                "BeforeWrites WritesApplied RenderCommitted PassEnding@container PassEnded@container threw:boom"));
        }

        // Making the finally behind PortalsPlaced a plain block reddens it.
        [Test]
        public void Given_AHostThatThrowsAtPortalsPlaced_When_ThePassEnds_Then_TheStepsBehindItAreStillReached()
        {
            // Arrange
            var container = new VisualElement();

            // Act
            var steps = ReconcileInto(container, HostStep.PortalsPlaced);

            // Assert
            Assert.That(steps, Is.EqualTo(
                "BeforeWrites WritesApplied PortalsPlaced PlacementEnded DisposalsDone DisposalsEnded RenderCommitted "
                + "PassEnding@container PassEnded@container threw:boom"));
        }

        // Making the finally around DisposalsEnded a plain block reddens it.
        [Test]
        public void Given_AHostThatThrowsAtPlacementEnded_When_ThePassEnds_Then_OnlyDisposalsDoneIsSkipped()
        {
            // Arrange
            var container = new VisualElement();

            // Act
            var steps = ReconcileInto(container, HostStep.PlacementEnded);

            // Assert
            Assert.That(steps, Is.EqualTo(
                "BeforeWrites WritesApplied PortalsPlaced PlacementEnded DisposalsEnded RenderCommitted "
                + "PassEnding@container PassEnded@container threw:boom"));
        }

        // Dropping the RevealsDone call in SuspenseOffscreenCommit reddens it.
        [Test]
        public void Given_ASuspenseShowingItsChildren_When_OneOfThemSuspends_Then_TheHostHearsOfTheHideAmongTheWrites()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(SuspenseHost, new Gate())));
            mounted.DrainForTest();
            ContextOf(mounted).HostConfig = new RecordingHost(ContextOf(mounted).HostConfig, log);
            log.Clear();

            // Act
            log.Setter<int>("Block").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Does.Contain("BeforeWrites RevealsDone WritesApplied"));
        }

        [Component]
        private static VNode Shown(int count) => V.Label(text: "shown:" + count);

        [Component]
        private static VNode TwoActivities()
        {
            var (hides, _) = EventLog.UseState("Hides", 0);
            var mode = hides > 0 ? ActivityMode.Hidden : ActivityMode.Visible;
            return V.Fragment(new VNode[]
            {
                V.Activity(mode, new VNode?[] { V.Label(text: "first") }),
                V.Component(Shown, hides),
                V.Activity(mode, new VNode?[] { V.Label(text: "last") }),
            });
        }

        // Announcing the step at each place the walk hides something reddens it.
        [Test]
        public void Given_AComponentBetweenTwoActivities_When_OneUpdateRendersItAndHidesBoth_Then_TheHostHearsOfTheRevealsOnce()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(TwoActivities)));
            mounted.DrainForTest();
            ContextOf(mounted).HostConfig = new RecordingHost(ContextOf(mounted).HostConfig, log);
            log.Clear();

            // Act
            log.Setter<int>("Hides").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Does.Contain("BeforeWrites RevealsDone WritesApplied"));
        }

        // Dropping the catch around PrepareLayoutRead for a fiber in LayoutReads reddens it.
        [Test]
        public void Given_AHostThatCannotLayOut_When_AComponentWithALayoutEffectCommits_Then_ItsBoundaryShowsTheError()
        {
            // Arrange
            var log = new EventLog();
            var container = new VisualElement();
            using var mounted = V.Mount(container, log.Provide(Caught(V.Component(Counter))), CaughtErrors.Unlogged);
            mounted.DrainForTest();
            ContextOf(mounted).HostConfig = new LayoutFailingHost(ContextOf(mounted).HostConfig);

            // Act
            log.Setter<int>("Count").Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(container.Q<Label>("fallback")?.text, Is.EqualTo("caught measure"));
        }

        // Dropping the catch around PrepareLayoutRead for a ref in LayoutReads reddens it.
        [Test]
        public void Given_AHostThatCannotLayOut_When_ACallbackRefAttaches_Then_TheBoundaryOfItsOwnerShowsTheError()
        {
            // Arrange
            var log = new EventLog();
            var container = new VisualElement();
            using var mounted = V.Mount(container, log.Provide(Caught(V.Component(RefPerCount))), CaughtErrors.Unlogged);
            mounted.DrainForTest();
            ContextOf(mounted).HostConfig = new LayoutFailingHost(ContextOf(mounted).HostConfig);

            // Act
            log.Setter<int>("Count").Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(container.Q<Label>("fallback")?.text, Is.EqualTo("caught measure"));
        }
    }
}
