#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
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

            internal override IMotionHost? Motion => _inner.Motion;

            public override void Dispose() => _inner.Dispose();

            internal override HostRows Rows => _inner.Rows;

            internal override void MountsAt(HostInstance near) => _inner.MountsAt(near);

            internal override bool HoldsRows(HostInstance instance) => _inner.HoldsRows(instance);

            internal override HostInstance NodeInstanceOf(HostInstance row) => _inner.NodeInstanceOf(row);

            internal override HostInstance RowOf(HostInstance instance) => _inner.RowOf(instance);

            internal override void RenderOwnRows(in HostUpdate update, OwnRows which) => _inner.RenderOwnRows(update, which);

            internal override HostInstance SlotHolderOf(HostInstance instance) => _inner.SlotHolderOf(instance);

            internal override HostInstance SlotOwnerOf(HostInstance row) => _inner.SlotOwnerOf(row);

            internal override bool KeepsInstancesElsewhere => _inner.KeepsInstancesElsewhere;

            internal override HostInstance WrappedIn(HostInstance row) => _inner.WrappedIn(row);

            internal override void RowsTakenOut(HostInstance container) => _inner.RowsTakenOut(container);

            internal override void EnterRemoval(HostInstance root, HostInstance at, bool discarded)
                => _inner.EnterRemoval(root, at, discarded);

            internal override void ExitRemoval(HostInstance root) => _inner.ExitRemoval(root);

            internal override HostInstance TakeKept(HostInstance row, out bool stillPlaced) => _inner.TakeKept(row, out stillPlaced);

            internal override bool RemovesKept(HostInstance instance, bool removalThrewAbove)
                => _inner.RemovesKept(instance, removalThrewAbove);

            internal override bool IsCleanedElsewhere(HostInstance child) => _inner.IsCleanedElsewhere(child);

            internal override bool Reuses(HostInstance instance, bool unplaced = false) => _inner.Reuses(instance, unplaced);

            // What a removal asks for, by the names of the elements that have one.
            internal List<string> Removals { get; } = new();

            private void NoteRemoval(string step, HostInstance instance)
            {
                if (instance.Value is VisualElement { name: { Length: > 0 } name }) Removals.Add(step + ":" + name);
            }

            internal override void TearDown(HostInstance instance)
            {
                NoteRemoval("TearDown", instance);
                _inner.TearDown(instance);
            }

            internal override void Release(HostInstance instance)
            {
                NoteRemoval("Release", instance);
                _inner.Release(instance);
            }

            internal override void ReleaseTarget(HostInstance target)
            {
                NoteRemoval("ReleaseTarget", target);
                _inner.ReleaseTarget(target);
            }

            internal override void ClosePortal(HostInstance anchor)
            {
                Removals.Add("ClosePortal");
                _inner.ClosePortal(anchor);
            }

            internal override HostInstance ContainerOf(HostInstance instance) => _inner.ContainerOf(instance);

            internal override bool UpdatesForTheSameNode(HostInstance instance) => _inner.UpdatesForTheSameNode(instance);

            internal override void BeforeRows(HostInstance container) => _inner.BeforeRows(container);

            internal override bool EnterRows(HostInstance container) => _inner.EnterRows(container);

            internal override void ExitRows() => _inner.ExitRows();

            internal override void EnterNewPortal(HostInstance target) => _inner.EnterNewPortal(target);

            internal override void ExitNewPortal() => _inner.ExitNewPortal();

            internal override void BeforeFirstPortalRow(HostInstance target) => _inner.BeforeFirstPortalRow(target);

            internal override void RowsReconciled(HostInstance container) => _inner.RowsReconciled(container);

            internal override void PlaceKept(HostInstance row, HostInstance kept) => _inner.PlaceKept(row, kept);

            internal override int Mark() => _inner.Mark();

            internal override void CutTo(int mark, HashSet<HostInstance> created) => _inner.CutTo(mark, created);

            internal override void DropQueued() => _inner.DropQueued();

            internal override void BeginRelease() => _inner.BeginRelease();

            internal override void ReleaseInstances() => _inner.ReleaseInstances();

            internal override void ReleaseSurfaces() => _inner.ReleaseSurfaces();

            internal override void BeforePass(HostInstance into) => _inner.BeforePass(into);

            internal override void RangePlaced() => _inner.RangePlaced();

            internal override void RangeEnded() => _inner.RangeEnded();

            internal override void CommitChildren(HostInstance parent) => _inner.CommitChildren(parent);

            internal override bool FollowsRows => _inner.FollowsRows;

            internal override HostUpdate CreateInstance(VNode node, ComponentFiber? owner)
            {
                var made = _inner.CreateInstance(node, owner);
                NoteUpdate("Create", made);
                return made;
            }

            internal override HostInstance FinishCreate(in HostUpdate made)
            {
                NoteUpdate("Finish", made);
                return _inner.FinishCreate(made);
            }

            internal override HostUpdate PrepareUpdate(HostInstance instance, VNode oldNode, VNode newNode)
            {
                var update = _inner.PrepareUpdate(instance, oldNode, newNode);
                NoteUpdate("Prepare", update);
                return update;
            }

            // Only for a named node, so that a case asks for the updates it is about.
            private void NoteUpdate(string step, in HostUpdate update)
            {
                if (update.NewNode is BaseElementNode { Name: { } name }) _log.Add(step + ":" + name);
            }

            internal override void EnterChildren(in HostUpdate update)
            {
                NoteUpdate("EnterChildren", update);
                _inner.EnterChildren(update);
            }

            internal override void ExitChildren(in HostUpdate update)
            {
                NoteUpdate("ExitChildren", update);
                _inner.ExitChildren(update);
            }

            internal override void ChildrenReconciled(in HostUpdate update)
            {
                NoteUpdate("ChildrenReconciled", update);
                _inner.ChildrenReconciled(update);
            }

            internal override void CommitUpdate(in HostUpdate update, HostUpdateStep step)
            {
                NoteUpdate(step.ToString(), update);
                _inner.CommitUpdate(update, step);
            }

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

            internal override HostInstance FindPortalTarget(HostInstance anchor, VNode portal)
                => _inner.FindPortalTarget(anchor, portal);

            internal override HostInstance OpenPortal(HostInstance anchor, VNode portal, HostInstance found, HostInstance near)
            {
                _log.Add("OpenPortal");
                var opened = _inner.OpenPortal(anchor, portal, found, near);
                Opened.Add((found, near, opened));
                return opened;
            }

            internal List<(HostInstance Found, HostInstance Near, HostInstance Opened)> Opened { get; } = new();

            internal override void SetHidden(HostInstance instance, bool hidden)
            {
                _log.Add(hidden ? "Hide" : "Show");
                _inner.SetHidden(instance, hidden);
            }

            internal override void Disappear(HostInstance instance)
            {
                _log.Add("Disappear");
                _inner.Disappear(instance);
            }

            internal override void Reappear(List<HostInstance> roots)
            {
                _log.Add("Reappear");
                _inner.Reappear(roots);
            }

            internal override Action? AttachRef(HostInstance instance, Delegate callback)
            {
                _log.Add("AttachRef");
                return _inner.AttachRef(instance, callback);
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

            internal override IMotionHost? Motion => _inner.Motion;

            public override void Dispose() => _inner.Dispose();

            internal override HostRows Rows => _inner.Rows;

            internal override void MountsAt(HostInstance near) => _inner.MountsAt(near);

            internal override bool HoldsRows(HostInstance instance) => _inner.HoldsRows(instance);

            internal override HostInstance NodeInstanceOf(HostInstance row) => _inner.NodeInstanceOf(row);

            internal override HostInstance RowOf(HostInstance instance) => _inner.RowOf(instance);

            internal override void RenderOwnRows(in HostUpdate update, OwnRows which) => _inner.RenderOwnRows(update, which);

            internal override HostInstance SlotHolderOf(HostInstance instance) => _inner.SlotHolderOf(instance);

            internal override HostInstance SlotOwnerOf(HostInstance row) => _inner.SlotOwnerOf(row);

            internal override bool KeepsInstancesElsewhere => _inner.KeepsInstancesElsewhere;

            internal override HostInstance WrappedIn(HostInstance row) => _inner.WrappedIn(row);

            internal override void RowsTakenOut(HostInstance container) => _inner.RowsTakenOut(container);

            internal override void EnterRemoval(HostInstance root, HostInstance at, bool discarded)
                => _inner.EnterRemoval(root, at, discarded);

            internal override void ExitRemoval(HostInstance root) => _inner.ExitRemoval(root);

            internal override HostInstance TakeKept(HostInstance row, out bool stillPlaced) => _inner.TakeKept(row, out stillPlaced);

            internal override bool RemovesKept(HostInstance instance, bool removalThrewAbove)
                => _inner.RemovesKept(instance, removalThrewAbove);

            internal override bool IsCleanedElsewhere(HostInstance child) => _inner.IsCleanedElsewhere(child);

            internal override bool Reuses(HostInstance instance, bool unplaced = false) => _inner.Reuses(instance, unplaced);

            internal override void TearDown(HostInstance instance) => _inner.TearDown(instance);

            internal override void Release(HostInstance instance) => _inner.Release(instance);

            internal override void ReleaseTarget(HostInstance target) => _inner.ReleaseTarget(target);

            internal override void ClosePortal(HostInstance anchor) => _inner.ClosePortal(anchor);

            internal override HostInstance ContainerOf(HostInstance instance) => _inner.ContainerOf(instance);

            internal override bool UpdatesForTheSameNode(HostInstance instance) => _inner.UpdatesForTheSameNode(instance);

            internal override void BeforeRows(HostInstance container) => _inner.BeforeRows(container);

            internal override bool EnterRows(HostInstance container) => _inner.EnterRows(container);

            internal override void ExitRows() => _inner.ExitRows();

            internal override void EnterNewPortal(HostInstance target) => _inner.EnterNewPortal(target);

            internal override void ExitNewPortal() => _inner.ExitNewPortal();

            internal override void BeforeFirstPortalRow(HostInstance target) => _inner.BeforeFirstPortalRow(target);

            internal override void RowsReconciled(HostInstance container) => _inner.RowsReconciled(container);

            internal override void PlaceKept(HostInstance row, HostInstance kept) => _inner.PlaceKept(row, kept);

            internal override int Mark() => _inner.Mark();

            internal override void CutTo(int mark, HashSet<HostInstance> created) => _inner.CutTo(mark, created);

            internal override void DropQueued() => _inner.DropQueued();

            internal override void BeginRelease() => _inner.BeginRelease();

            internal override void ReleaseInstances() => _inner.ReleaseInstances();

            internal override void ReleaseSurfaces() => _inner.ReleaseSurfaces();

            internal override void BeforePass(HostInstance into) => _inner.BeforePass(into);

            internal override void RangePlaced() => _inner.RangePlaced();

            internal override void RangeEnded() => _inner.RangeEnded();

            internal override void CommitChildren(HostInstance parent) => _inner.CommitChildren(parent);

            internal override bool FollowsRows => _inner.FollowsRows;

            internal override HostUpdate CreateInstance(VNode node, ComponentFiber? owner) => _inner.CreateInstance(node, owner);

            internal override HostInstance FinishCreate(in HostUpdate made) => _inner.FinishCreate(made);

            internal override HostUpdate PrepareUpdate(HostInstance instance, VNode oldNode, VNode newNode)
                => _inner.PrepareUpdate(instance, oldNode, newNode);

            internal override void EnterChildren(in HostUpdate update) => _inner.EnterChildren(update);

            internal override void ExitChildren(in HostUpdate update) => _inner.ExitChildren(update);

            internal override void ChildrenReconciled(in HostUpdate update) => _inner.ChildrenReconciled(update);

            internal override void CommitUpdate(in HostUpdate update, HostUpdateStep step) => _inner.CommitUpdate(update, step);

            internal override void EnterRender() => _inner.EnterRender();

            internal override void ExitRender() => _inner.ExitRender();

            internal override HostInstance FindPortalTarget(HostInstance anchor, VNode portal)
                => _inner.FindPortalTarget(anchor, portal);

            internal override HostInstance OpenPortal(HostInstance anchor, VNode portal, HostInstance found, HostInstance near)
                => _inner.OpenPortal(anchor, portal, found, near);

            internal override void SetHidden(HostInstance instance, bool hidden) => _inner.SetHidden(instance, hidden);

            internal override void Disappear(HostInstance instance) => _inner.Disappear(instance);

            internal override void Reappear(List<HostInstance> roots) => _inner.Reappear(roots);

            internal override Action? AttachRef(HostInstance instance, Delegate callback) => _inner.AttachRef(instance, callback);

            internal override void PrepareLayoutRead(HostInstance instance) => throw new InvalidOperationException("measure");

            internal override void At(HostStep step, HostInstance at = default) => _inner.At(step, at);
        }

        private static ReconcilerContext ContextOf(MountedTree mounted) => mounted.Root.Reconciler!.HostContext();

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
            using var reconciler = HostReconciler.Create();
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

        [Component]
        private static VNode NamedInNamed()
        {
            var (count, _) = EventLog.UseState("Count", 0);
            return V.Div(name: "outer", children: new VNode[] { V.Label(name: "inner", text: "count:" + count) });
        }

        // Committing the tail ahead of AfterChildren in RecordedUpdate reddens it.
        [Test]
        public void Given_AnElementInsideAnother_When_BothAreUpdated_Then_TheHostPreparesInTheWalkAndWritesBehindIt()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(NamedInNamed)));
            mounted.DrainForTest();
            ContextOf(mounted).HostConfig = new RecordingHost(ContextOf(mounted).HostConfig, log);
            log.Clear();

            // Act
            log.Setter<int>("Count").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Does.StartWith(
                "EnterRender Prepare:outer EnterChildren:outer Prepare:inner EnterChildren:inner ExitChildren:inner "
                + "ChildrenReconciled:inner ExitChildren:outer ChildrenReconciled:outer ExitRender BeforeWrites "
                + "BeforeChildren:outer BeforeChildren:inner AfterChildren:inner Tail:inner AfterChildren:outer Tail:outer "
                + "WritesApplied"));
        }

        // Calling ChildrenReconciled behind UpdateAfterChildren in NodePatchWalk.PatchElement reddens it.
        [Test]
        public void Given_AnElementPatchedOutsideAPass_When_TheHostWritesItAsTheWalkRuns_Then_TheWrapperIsSettledAheadOfItsClassesAndTheTailComesLast()
        {
            // Arrange
            var log = new EventLog();
            using var reconciler = HostReconciler.Create();
            var bridge = (IReconcilerBridge)reconciler;
            var before = V.Div(name: "outer", children: new VNode[] { V.Label(name: "inner", text: "before") });
            var element = bridge.CreateElementForController(before);
            var host = reconciler.Context.HostConfig;
            reconciler.Context.HostConfig = new RecordingHost(host, log);

            // Act
            bridge.PatchNodeForController(element, before,
                V.Div(name: "outer", children: new VNode[] { V.Label(name: "inner", text: "after") }));
            reconciler.Context.HostConfig = host;

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "Prepare:outer BeforeChildren:outer EnterChildren:outer Prepare:inner BeforeChildren:inner EnterChildren:inner "
                + "ExitChildren:inner ChildrenReconciled:inner AfterChildren:inner Tail:inner ExitChildren:outer "
                + "ChildrenReconciled:outer AfterChildren:outer Tail:outer"));
        }

        // Finishing the instance ahead of RenderInto in NodeCreateWalk.CreateElement reddens it.
        [Test]
        public void Given_AnElementInsideAnother_When_TheyAreCreated_Then_TheHostFinishesEachBehindItsChildren()
        {
            // Arrange
            var log = new EventLog();
            using var reconciler = HostReconciler.Create();
            var bridge = (IReconcilerBridge)reconciler;
            var host = reconciler.Context.HostConfig;
            reconciler.Context.HostConfig = new RecordingHost(host, log);

            // Act
            bridge.CreateElementForController(
                V.Div(name: "outer", children: new VNode[] { V.Label(name: "inner") }));
            reconciler.Context.HostConfig = host;

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "Create:outer EnterChildren:outer Create:inner Finish:inner ExitChildren:outer Finish:outer"));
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
            Assert.That(log.ToString(), Does.Contain("RevealsDone WritesApplied"));
        }

        // Dropping the SetHidden call in HiddenInstances.HideHeld reddens it.
        [Test]
        public void Given_ASuspenseShowingItsChildren_When_OneOfThemSuspends_Then_TheHostHidesItOnceTheWritesBegin()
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
            Assert.That(log.ToString(), Does.Contain("BeforeWrites Disappear Hide"));
        }

        // Attaching the ref ahead of LayoutReads.Prepare in ReconcilerContext.SetRefUp reddens it.
        [Test]
        public void Given_AComponentWithACallbackRef_When_ACommitAttachesIt_Then_TheHostLaysOutAheadOfIt()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(RefPerCount)));
            mounted.DrainForTest();
            ContextOf(mounted).HostConfig = new RecordingHost(ContextOf(mounted).HostConfig, log);
            log.Clear();

            // Act
            log.Setter<int>("Count").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Does.Contain("LayoutEffectsNext PrepareLayoutRead AttachRef LayoutEffectsDone"));
        }

        [Component]
        private static VNode Shown(int count) => V.Label(text: "shown:" + count);

        private static readonly Func<VisualElement, Action?> s_attach = static _ => static () => { };

        [Component]
        private static VNode TwoActivities()
        {
            var (hides, _) = EventLog.UseState("Hides", 0);
            var mode = hides > 0 ? ActivityMode.Hidden : ActivityMode.Visible;
            return V.Fragment(new VNode[]
            {
                V.Activity(mode, new VNode?[] { V.Label(text: "first", refCallback: s_attach) }),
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
            Assert.That(log.ToString(), Does.Contain("BeforeWrites Disappear Hide Disappear Hide RevealsDone WritesApplied"));
        }

        private static string Only(EventLog log, params string[] steps)
            => string.Join(" ", log.ToString().Split(' ').Where(steps.Contains));

        // Dropping the Reappear call in SuspenseOffscreenCommit.Show reddens it, and so does calling it for each element.
        [Test]
        public void Given_TwoHiddenActivities_When_OneUpdateShowsBoth_Then_TheHostHearsOfBothOnceBothAreShown()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(TwoActivities)));
            mounted.DrainForTest();
            log.Setter<int>("Hides").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            ContextOf(mounted).HostConfig = new RecordingHost(ContextOf(mounted).HostConfig, log);
            log.Clear();

            // Act
            log.Setter<int>("Hides").Invoke(0);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(Only(log, "Show", "Reappear", "AttachRef"), Is.EqualTo("Show Show Reappear AttachRef"));
        }

        // Leaving the instance in HiddenInstances' s_hidden as Reveal shows it reddens it.
        [Test]
        public void Given_TwoActivitiesHiddenAndShown_When_TheyAreHiddenAgain_Then_TheHostHidesBothAgain()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(TwoActivities)));
            mounted.DrainForTest();
            foreach (var hides in new[] { 1, 0 })
            {
                log.Setter<int>("Hides").Invoke(hides);
                mounted.GetSchedulerForTest().DrainImmediateForTest();
            }
            ContextOf(mounted).HostConfig = new RecordingHost(ContextOf(mounted).HostConfig, log);
            log.Clear();

            // Act
            log.Setter<int>("Hides").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString().Split(' ').Count(static step => step == "Hide"), Is.EqualTo(2));
        }

        [Component]
        private static VNode LayerInLayer()
        {
            var (opens, _) = EventLog.UseState("Opens", 0);
            return V.Div(children: new VNode?[]
            {
                opens == 0 ? null : V.Portal(UILayer.Overlay, children: new VNode?[]
                {
                    V.Div(children: new VNode?[] { V.Portal(UILayer.Topmost, children: new VNode?[] { V.Label(text: "inner") }) }),
                }),
            });
        }

        private static VisualElement TopOf(HostInstance instance)
        {
            var top = (VisualElement)instance.Value!;
            while (top.hierarchy.parent is { } above) top = above;
            return top;
        }

        // Handing over no instance near the anchor in ChildReconciler.DestinationOf reddens it.
        [Test]
        public void Given_ALayerPortalInsideAnother_When_BothMount_Then_TheInnerOneIsOpenedNearAnInstanceOnTheSurfaceOfTheOuter()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(LayerInLayer)));
            mounted.DrainForTest();
            var host = new RecordingHost(ContextOf(mounted).HostConfig, log);
            ContextOf(mounted).HostConfig = host;

            // Act
            log.Setter<int>("Opens").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(TopOf(host.Opened[1].Near), Is.SameAs(TopOf(host.Opened[0].Opened)));
        }

        [Component]
        private static VNode PortalInARow()
        {
            var (leaves, _) = EventLog.UseState("Leaves", false);
            return V.Div(children: new VNode?[]
            {
                leaves ? null : V.Div(name: "row", children: new VNode?[]
                {
                    V.Portal("host-removal-target", children: new VNode?[] { V.Label(name: "held", text: "held") }),
                }),
            });
        }

        // What the host is asked for as act runs on a tree whose row holds a Portal into "first".
        private static string RemovalsOf(Action<EventLog> act)
        {
            var log = new EventLog();
            FiberPortalRegistry.Register("host-removal-target", new VisualElement { name = "first" });
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(PortalInARow)));
            mounted.DrainForTest();
            var inner = ContextOf(mounted).HostConfig;
            var host = new RecordingHost(inner, log);
            ContextOf(mounted).HostConfig = host;
            act(log);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            ContextOf(mounted).HostConfig = inner;
            FiberPortalRegistry.Unregister("host-removal-target");
            return string.Join(" ", host.Removals);
        }

        // Leaving out the call of ClosePortal in FiberElementCleaner.CleanupPortal reddens it, or that of ReleaseTarget.
        [Test]
        public void Given_APortalInARow_When_TheRowLeaves_Then_TheHostTearsEachDownLetsTheTargetGoAndTakesTheRowsBack()
        {
            // Act
            var removals = RemovalsOf(static log => log.Setter<bool>("Leaves").Invoke(true));

            // Assert
            Assert.That(removals, Is.EqualTo(
                "TearDown:held TearDown:row ReleaseTarget:first ClosePortal Release:held Release:row"));
        }

        // Closing the Portal in FiberElementCleaner.ReleasePortalRangeForRetarget too reddens it.
        [Test]
        public void Given_APortalThatMovesToAnotherTarget_When_ItsRowsLeaveTheFirst_Then_TheHostLetsThatGoAndClosesNothing()
        {
            // Act
            var removals = RemovalsOf(static _ => FiberPortalRegistry.Register("host-removal-target", new VisualElement()));

            // Assert
            Assert.That(removals, Is.EqualTo("ReleaseTarget:first TearDown:held Release:held"));
        }

        [Component]
        private static VNode PortalOnAnId()
            => V.Div(children: new VNode?[] { V.Portal("host-step-target", children: new VNode?[] { V.Label(text: "row") }) });

        // Opening the target in the walk in PortalWalk.MoveOnto reddens it.
        [Test]
        public void Given_APortalOnAnId_When_TheIdIsRegisteredForAnotherElement_Then_TheHostOpensThatOneAmongTheWrites()
        {
            // Arrange
            var log = new EventLog();
            FiberPortalRegistry.Register("host-step-target", new VisualElement());
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(PortalOnAnId)));
            mounted.DrainForTest();
            ContextOf(mounted).HostConfig = new RecordingHost(ContextOf(mounted).HostConfig, log);
            log.Clear();

            // Act
            FiberPortalRegistry.Register("host-step-target", new VisualElement());
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            FiberPortalRegistry.Unregister("host-step-target");

            // Assert
            Assert.That(Only(log, "BeforeWrites", "OpenPortal", "WritesApplied"), Is.EqualTo("BeforeWrites OpenPortal WritesApplied"));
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
