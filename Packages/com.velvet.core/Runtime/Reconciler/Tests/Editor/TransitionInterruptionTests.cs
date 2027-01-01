using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what may interrupt a time-sliced transition that parked, and when a pending transition stops being
    /// sliced:
    /// <list type="bullet">
    /// <item>A Normal-lane update waits for the parked render to complete, then commits. An Urgent-lane or
    /// sync-lane update does not wait, and takes the queued Normal work with it.</item>
    /// <item>No further transition starts while a parked one holds Normal work back, so that work renders between
    /// them.</item>
    /// <item>The render another transition's settle owes is not held, and neither is anything behind a parked
    /// pass that suspended.</item>
    /// <item>A transition pending for five seconds renders without time slicing, a parked one included. The
    /// count starts when the transition is queued and is kept while it stays pending.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class TransitionInterruptionTests
    {
        private const int RowCount = 9;

        private static ComponentFiber s_rows;
        private static ComponentFiber s_other;
        private static StateUpdater<int> s_setRows;
        private static StateUpdater<int> s_setOther;
        private static TransitionStarter s_startRows;
        private static TransitionStarter s_startOther;
        private static ExternalCounter s_store;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_rows = null;
            s_other = null;
            s_store = new ExternalCounter();
        }

        [Test]
        public void Given_AParkedTransition_When_AnotherComponentsNormalUpdateIsDrained_Then_TheUpdateWaits()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            var parked = ParkRows(mounted);
            s_setOther.Invoke(1);

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — null where the slice did not park
            Assert.That(parked ? Text("other") : null, Is.EqualTo("0:False"));
        }

        // GREEN_ON_BASE(characterization): the base committed the update in the drain above. Leaving the held fiber
        // off the immediate queue when the drain ends reddens it.
        [Test]
        public void Given_ANormalUpdateHeldBehindAParkedTransition_When_TheTransitionCompletes_Then_TheUpdateCommits()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            var parked = ParkRows(mounted);
            s_setOther.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_rows.DrainTimeSlicedReconcileForTest();

            // Assert — null where the slice did not park
            Assert.That(parked ? Text("other") : null, Is.EqualTo("1:False"));
        }

        // GREEN_ON_BASE(characterization): the base held nothing back. Dropping the Urgent-lane test from
        // FiberBatchScheduler.HoldsDefaultWork reddens it.
        [Test]
        public void Given_ANormalUpdateQueuedDuringAParkedTransition_When_UrgentWorkIsQueuedWithIt_Then_BothCommit()
        {
            // Arrange — an Urgent render queued outside a discrete event leaves the sync lane unmarked
            using var mounted = V.Mount(_root, V.Component(AppRender));
            var parked = ParkRows(mounted);
            s_setOther.Invoke(1);
            s_rows.ScheduleRerenderForTest(FiberUpdatePriority.Urgent);

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — null where the slice did not park
            Assert.That(parked ? Text("other") : null, Is.EqualTo("1:False"));
        }

        // GREEN_ON_BASE(characterization): the base held nothing back. Dropping the sync-lane test from
        // FiberBatchScheduler.HoldsDefaultWork reddens it.
        [Test]
        public void Given_AParkedTransition_When_AnExternalStoreChanges_Then_ItsReaderRendersAtOnce()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            mounted.FlushEffectsForTest();
            var parked = ParkRows(mounted);
            s_store.Set(1);

            // Act
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — null where the slice did not park
            Assert.That(parked ? Text("store") : null, Is.EqualTo("1"));
        }

        // GREEN_ON_BASE(characterization): the base held nothing back. Removing the NoteSettleRender call from
        // RequestRenderForSettledTransition reddens it.
        [Test]
        public void Given_AParkedTransition_When_AnotherComponentsTransitionCompletes_Then_ItStopsShowingPending()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            s_startOther.Invoke(() => s_setOther.Invoke(1));
            var parked = ParkRows(mounted);

            // Act
            FiberWorkLoop.FlushState(s_other);

            // Assert — null where the slice did not park
            Assert.That(parked ? Text("other") : null, Is.EqualTo("1:False"));
        }

        // GREEN_ON_BASE(characterization): the base renders the waiting update in the same drain.
        [Test]
        public void Given_AParkedTransition_When_ASecondTransitionAndAnUpdateFollow_Then_TheUpdateRendersWithThem()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            var parked = ParkRows(mounted);
            s_startOther.Invoke(() => s_setOther.Invoke(2));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_setOther.Invoke(1);

            // Act
            mounted.GetSchedulerForTest().DrainDelayedForTest();

            // Assert — null where the slice did not park. The second startTransition's isPending render drops the
            // parked render, so React has nothing left to hold the update behind and the drain renders it.
            Assert.That(parked ? Text("other") : null, Is.EqualTo("1:False"));
        }

        [Test]
        public void Given_ATransitionPendingPastItsExpiry_When_ItIsFlushedUnderATinyBudget_Then_ItRendersEveryRowAtOnce()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            QueueRowsTransition(mounted);
            TransitionExpiry.Age(s_rows, 6);

            // Act
            s_rows.FlushStateWithTinyBudgetForTest();

            // Assert
            Assert.That(LastRow(), Is.EqualTo("8-1"));
        }

        // GREEN_ON_BASE(characterization): the base sliced every transition. Lowering TransitionExpirationMs to
        // four seconds reddens it.
        [Test]
        public void Given_ATransitionPendingShortOfItsExpiry_When_ItIsFlushedUnderATinyBudget_Then_ItParks()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            QueueRowsTransition(mounted);
            TransitionExpiry.Age(s_rows, 4);

            // Act
            s_rows.FlushStateWithTinyBudgetForTest();

            // Assert
            Assert.That(LastRow(), Is.EqualTo("8-0"));
        }

        [Test]
        public void Given_AParkedTransitionThatExpired_When_ItsNextSliceRuns_Then_ThePassCompletes()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            var parked = ParkRows(mounted);
            TransitionExpiry.Age(s_rows, 6);

            // Act
            FiberWorkLoop.ContinueReconcile(s_rows);

            // Assert — null where the slice did not park
            Assert.That(parked ? LastRow() : null, Is.EqualTo("8-1"));
        }

        [Test]
        public void Given_AComponentWithAnOldTransitionStamp_When_ANewTransitionIsQueued_Then_TheExpiryCountsFromNow()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            TransitionExpiry.Stamp(s_rows, 1);

            // Act
            s_rows.ScheduleRerenderForTest(FiberUpdatePriority.Transition);

            // Assert
            Assert.That(TransitionExpiry.Read(s_rows), Is.GreaterThan(1L));
        }

        [Test]
        public void Given_AQueuedTransition_When_ItIsQueuedAgain_Then_TheExpiryCountIsKept()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            s_rows.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            TransitionExpiry.Stamp(s_rows, 1);

            // Act
            s_rows.ScheduleRerenderForTest(FiberUpdatePriority.Transition);

            // Assert
            Assert.That(TransitionExpiry.Read(s_rows), Is.EqualTo(1L));
        }

        [Test]
        public void Given_AParkedTransition_When_ItsLaneIsAskedForAgain_Then_TheExpiryCountIsKept()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            var parked = ParkRows(mounted);
            TransitionExpiry.Stamp(s_rows, 1);

            // Act
            s_rows.ScheduleRerenderForTest(FiberUpdatePriority.Transition);

            // Assert — zero where the slice did not park
            Assert.That(parked ? TransitionExpiry.Read(s_rows) : 0L, Is.EqualTo(1L));
        }

        [Test]
        public void Given_ATransitionQueuedByAFirstRender_When_TheRenderSuspendsAndIsGivenUp_Then_TheExpiryCountsFromWhenItWasQueued()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            var suspending = FiberRenderer.CreateRoot(QueuesATransitionAndSuspends);

            // Act
            HostReconciler.Mount(suspending, _root);

            // Assert — zero where no transition is pending as well
            var since = TransitionExpiry.Read(suspending);
            FiberRenderer.Unmount(suspending);
            Assert.That(since, Is.GreaterThan(0d));
        }

        [Component]
        private static VNode QueuesATransitionAndSuspends()
        {
            FiberAmbientStack.Current.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            return V.Label(text: Hooks.Use(_ => new VelvetTaskCompletionSource<string>().Task, 0));
        }

        // GREEN_ON_BASE(characterization): the base ends the drain with both transitions shown as well.
        [Test]
        public void Given_AParkedTransition_When_ItsComponentsNextTransitionComesDue_Then_BothTransitionsCommitTogether()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            var parked = ParkRows(mounted);
            // Started from the other component, whose isPending render leaves the rows alone.
            s_startOther.Invoke(() => s_setRows.Invoke(2));
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            mounted.GetSchedulerForTest().DrainDelayedForTest();

            // Assert — null where the slice did not park. The second startTransition's isPending render is sync-lane
            // work, which makes React drop the render in progress and render the entangled transitions as one.
            Assert.That(parked ? LastRow() : null, Is.EqualTo("8-2"));
        }

        [Test]
        public void Given_AParkedTransition_When_AnotherComponentsTransitionComesDue_Then_ItWaits()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            s_startOther.Invoke(() => s_setOther.Invoke(1));
            var parked = ParkRows(mounted);

            // Act
            mounted.GetSchedulerForTest().DrainDelayedForTest();

            // Assert — null where the slice did not park
            Assert.That(parked ? Text("other") : null, Is.EqualTo("0:True"));
        }

        [Test]
        public void Given_ATransitionDueBehindAParkedOne_When_ItsCallbackLeavesItWaiting_Then_ItIsAdmittedAgain()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender));
            s_startOther.Invoke(() => s_setOther.Invoke(1));
            var parked = ParkRows(mounted);
            var scheduler = mounted.GetSchedulerForTest();
            var entries = (IDictionary)Read(scheduler, "_delayedEntries");
            scheduler.TryRunAdmitCallbackForTest();
            var spent = entries[s_other];

            // Act
            scheduler.RunDelayedCallbackForTest();

            // Assert — null where the slice did not park or the entry was taken
            Assert.That(parked ? entries[s_other] : null, Is.Not.Null.And.Not.SameAs(spent));
        }

        private static object Read(FiberBatchScheduler scheduler, string field)
            => typeof(FiberBatchScheduler).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(scheduler);

        // Leaves the rows' transition queued and every other lane drained.
        private static void QueueRowsTransition(MountedTree mounted)
        {
            s_startRows.Invoke(() => s_setRows.Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        private bool ParkRows(MountedTree mounted)
        {
            QueueRowsTransition(mounted);
            s_rows.FlushStateWithTinyBudgetForTest();
            return s_rows.HasPendingReconcileWorkForTest();
        }

        private string Text(string name) => _root.Q<Label>(name).text;

        private string LastRow() => _root.Q<Label>("row-" + (RowCount - 1)).text;

        [Component(Compiler = false)]
        private static VNode AppRender()
            => V.Div(children: new VNode[]
            {
                V.Component(RowsRender, key: "rows"),
                V.Component(OtherRender, key: "other"),
                V.Component(StoreRender, key: "store"),
            });

        // A top-level Fragment of host nodes takes the reconciler's time-sliceable fast path.
        [Component(Compiler = false)]
        private static VNode RowsRender()
        {
            s_rows = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setRows = setTick;
            s_startRows = start;
            var rows = new VNode[RowCount];
            for (var i = 0; i < rows.Length; i++) rows[i] = V.Label(name: $"row-{i}", text: $"{i}-{tick}");
            return V.Fragment(children: rows);
        }

        [Component(Compiler = false)]
        private static VNode OtherRender()
        {
            s_other = FiberAmbientStack.Current;
            var (value, setValue) = Hooks.UseState(0);
            var (pending, start) = Hooks.UseTransition();
            s_setOther = setValue;
            s_startOther = start;
            return V.Label(name: "other", text: $"{value}:{pending}");
        }

        [Component(Compiler = false)]
        private static VNode StoreRender()
            => V.Label(name: "store", text: Hooks.UseSyncExternalStore(s_store.Subscribe, s_store.GetSnapshot).ToString());

        private sealed class ExternalCounter
        {
            private readonly List<Action> _listeners = new();
            private int _value;

            public Action Subscribe(Action onStoreChange)
            {
                _listeners.Add(onStoreChange);
                return () => _listeners.Remove(onStoreChange);
            }

            public int GetSnapshot() => _value;

            public void Set(int value)
            {
                _value = value;
                foreach (var listener in _listeners.ToArray()) listener();
            }
        }
    }

    /// <summary>
    /// A parked pass in a Portal target holds Normal work back while its own panel can resume it, the root's
    /// panel or another; one whose target sits off every panel while the root is on one holds nothing back.
    /// </summary>
    [TestFixture]
    internal sealed class TransitionInterruptionPanelTests : PanelTestBase
    {
        private static ComponentFiber s_rows;
        private static StateUpdater<int> s_setRows;
        private static StateUpdater<int> s_setOther;
        private static TransitionStarter s_startRows;
        private static VisualElement s_target;

        // GREEN_ON_BASE(characterization): the base held nothing back. Dropping the panel term from
        // FiberBatchScheduler.HasParkedTransition reddens it.
        [Test]
        public void Given_APassParkedInADetachedPortalTarget_When_ANormalUpdateIsDrained_Then_ItCommits()
        {
            // Arrange
            s_target = new VisualElement();
            _mounted = V.Mount(_window.rootVisualElement, V.Component(HostRender));
            s_startRows.Invoke(() => s_setRows.Invoke(1));
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_rows.FlushStateWithTinyBudgetForTest();
            var parked = s_rows.HasPendingReconcileWorkForTest();
            s_setOther.Invoke(1);

            // Act
            _mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — null where the slice did not park
            Assert.That(parked ? _window.rootVisualElement.Q<Label>("other").text : null, Is.EqualTo("1"));
        }

        [Test]
        public void Given_APassParkedInAPortalTargetOnAnotherPanel_When_ANormalUpdateIsDrained_Then_TheUpdateWaits()
        {
            // Arrange
            var other = ScriptableObject.CreateInstance<OtherWindow>();
            other.Show();
            try
            {
                s_target = other.rootVisualElement;
                _mounted = V.Mount(_window.rootVisualElement, V.Component(HostRender));
                s_startRows.Invoke(() => s_setRows.Invoke(1));
                _mounted.GetSchedulerForTest().DrainImmediateForTest();
                s_rows.FlushStateWithTinyBudgetForTest();
                var parked = s_rows.HasPendingReconcileWorkForTest();
                s_setOther.Invoke(1);

                // Act
                _mounted.GetSchedulerForTest().DrainImmediateForTest();

                // Assert — null where the slice did not park
                Assert.That(parked ? _window.rootVisualElement.Q<Label>("other").text : null, Is.EqualTo("0"));
            }
            finally
            {
                _mounted.Dispose();
                other.Close();
            }
        }

        private sealed class OtherWindow : EditorWindow
        {
        }

        [Component(Compiler = false)]
        private static VNode HostRender()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setOther = setValue;
            return V.Div(children: new VNode[]
            {
                V.Label(name: "other", text: value.ToString()),
                V.Portal(s_target, new VNode[] { V.Component(RowsRender, key: "rows") }),
            });
        }

        [Component(Compiler = false)]
        private static VNode RowsRender()
        {
            s_rows = FiberAmbientStack.Current;
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setRows = setTick;
            s_startRows = start;
            var rows = new VNode[9];
            for (var i = 0; i < rows.Length; i++) rows[i] = V.Label(text: $"{i}-{tick}");
            return V.Fragment(children: rows);
        }
    }
}
