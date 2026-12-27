using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that what a hook or a component of the framework hands to something that outlives the render is what the
    /// last commit rendered with, where a render behind it was given up or is parked.
    /// </summary>
    [TestFixture]
    internal sealed class DiscardedHookWriteTests
    {
        private const int RowCount = 9;
        private const int MaxSlices = 50;

        private static readonly AnimationSequenceStep[] s_oneStep = { AnimationSequenceStep.To("committed", holdSec: 0.05f) };
        private static readonly AnimationSequenceStep[] s_callingStep =
        {
            AnimationSequenceStep.Call(static () => s_log.Add("pass")), AnimationSequenceStep.To("committed", holdSec: 0.05f),
        };
        private static readonly AnimationSequenceStep[] s_otherStep = { AnimationSequenceStep.To("given up", holdSec: 0.05f) };

        private static readonly List<string> s_log = new();
        private static Func<int, VNode> s_scene;
        private static StateUpdater<int> s_setStep;
        private static TransitionStarter s_start;
        private static ComponentFiber s_rows;
        private static VelvetTaskCompletionSource<int> s_source;
        private static Ref<VirtualListHandle> s_listRef;
        private static DndSortableContextStore s_store;
        private static AnimationSequenceState s_state;
        private static AnimationSequenceControls s_controls;

        private HeadlessEditorPanelHost _host;
        private MountedTree _mounted;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            UseFrameFakeClockHost.Reset();
            s_log.Clear();
            s_source = new VelvetTaskCompletionSource<int>();
            s_listRef = new Ref<VirtualListHandle>();
            s_store = null;
        }

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            _host.Dispose();
        }

        [Test]
        public void Given_AFrameCallback_When_ARenderPassingAnotherIsGivenUp_Then_TheCommittedOneTicks()
        {
            // Arrange
            Mount(static step => V.Component(TickingRender, new Ticking($"step {step}", 0), key: "ticking"));

            // Act
            GiveUpTheNextStep();

            // Assert
            Assert.That(Tick(), Is.EqualTo("step 0"));
        }

        [Test]
        public void Given_TwoFrameCallbacks_When_ARenderReversingTheirPrioritiesIsGivenUp_Then_TheyTickInTheCommittedOrder()
        {
            // Arrange
            Mount(static step => V.Fragment(
                V.Component(TickingRender, new Ticking("first", step * 2), key: "first"),
                V.Component(TickingRender, new Ticking("second", 1), key: "second")));

            // Act
            GiveUpTheNextStep();

            // Assert
            Assert.That(Tick(), Is.EqualTo("first,second"));
        }

        [Test]
        public void Given_ASequencePlayingOnce_When_ARenderAskingForMorePassesIsGivenUp_Then_ItStartsNoOther()
        {
            // Arrange
            Mount(static step => V.Component(SequenceRender, new Playing(s_callingStep, 1 + step * 9, 0f), key: "sequence"));

            // Act
            GiveUpTheNextStep();
            s_log.Clear();
            var completed = StateAfter(0.1f).IsComplete;

            // Assert — the start of a pass, and not only the completion: a second pass renders the component again, which
            // sets the committed count, and the sequence then completes at once. -1 where it has not completed.
            Assert.That(completed ? s_log.Count : -1, Is.Zero);
        }

        [Test]
        public void Given_ASequencePlayingTwice_When_ARenderAskingForAGapBetweenIsGivenUp_Then_ItPlaysWithoutOne()
        {
            // Arrange
            Mount(static step => V.Component(SequenceRender, new Playing(s_oneStep, 2, step * 10f), key: "sequence"));

            // Act
            GiveUpTheNextStep();

            // Assert
            Assert.That(StateAfter(0.2f).IsComplete, Is.True);
        }

        [Test]
        public void Given_ASequencesControls_When_ARenderPassingOtherStepsIsGivenUp_Then_ARestartPlaysTheCommittedOnes()
        {
            // Arrange
            Mount(static step => V.Component(SequenceRender,
                new Playing(step == 0 ? s_oneStep : s_otherStep, 1, 0f), key: "sequence"));
            var controls = s_controls;
            GiveUpTheNextStep();

            // Act
            controls.Restart();
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(s_state.CurrentLabel, Is.EqualTo("committed"));
        }

        [Test]
        public void Given_ASortableContext_When_ARenderThatChangesItIsGivenUp_Then_ADragReadsWhatWasCommitted()
        {
            // Arrange
            Mount(static step => V.SortableContext(
                step == 0 ? new[] { "a" } : new[] { "a", "b" },
                strategy: step == 0 ? DndSortingStrategies.Rect : DndSortingStrategies.VerticalList,
                id: $"list {step}", key: "list",
                children: new VNode[] { V.Component(StoreReaderRender, key: "reader") }));

            // Act
            GiveUpTheNextStep();

            // Assert
            var strategy = ReferenceEquals(s_store.Strategy, DndSortingStrategies.Rect) ? "rect" : "another";
            Assert.That($"{s_store.Id}: {string.Join(",", s_store.Items)}, {strategy}", Is.EqualTo("list 0: a, rect"));
        }

        [Test]
        public void Given_AListHoldingARef_When_ARenderThatSwapsTheListIsGivenUp_Then_TheRefStillHoldsTheListOnScreen()
        {
            // Arrange
            Mount(static step => List(step));

            // Act
            GiveUpTheNextStep();

            // Assert
            Assert.That(s_listRef.Current?.Element, Is.SameAs(_host.Root.Q<ScrollView>()));
        }

        // GREEN_ON_BASE(characterization): the base leaves the ref on the new list as well.
        [Test]
        public void Given_AListHoldingARef_When_ARenderThatSwapsTheListCommits_Then_TheRefHoldsTheNewList()
        {
            // Arrange
            s_source.TrySetResult(1);
            Mount(static step => List(step));

            // Act
            SetStep();

            // Assert
            Assert.That(s_listRef.Current?.Element, Is.SameAs(_host.Root.Q<ScrollView>("list 1")));
        }

        [Test]
        public void Given_AListHoldingARef_When_ATransitionThatSwapsTheListIsParked_Then_TheRefHoldsTheListOnScreen()
        {
            // Arrange
            _mounted = V.Mount(_host.Root, V.Component(RowsRender, key: "rows"));
            _mounted.FlushEffectsForTest();
            var onScreen = s_listRef.Current?.Element;
            s_start.Invoke(static () => s_setStep.Invoke(1));
            _mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            var held = new List<VisualElement>();
            s_rows.FlushStateWithTinyBudgetForTest();
            for (var i = 0; i < MaxSlices && s_rows.HasPendingReconcileWorkForTest(); i++)
            {
                held.Add(s_listRef.Current?.Element);
                FiberWorkLoop.ContinueReconcile(s_rows);
            }

            // Assert — empty where no slice left the render parked
            Assert.That(held.Distinct(), Is.EqualTo(new[] { onScreen }));
        }

        private void Mount(Func<int, VNode> scene)
        {
            s_scene = scene;
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, UseFrameFakeClockHost.ReadFakeClock);
            _mounted = V.Mount(_host.Root, V.Component(AppRender, key: "app"));
            _mounted.FlushEffectsForTest();
            _mounted.FlushStateForTest();
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
        }

        private void GiveUpTheNextStep()
        {
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            SetStep();
        }

        private void SetStep()
        {
            s_setStep.Invoke(1);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        private string Tick()
        {
            s_log.Clear();
            UseFrameFakeClockHost.Ms += 16;
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            return string.Join(",", s_log);
        }

        private AnimationSequenceState StateAfter(float seconds)
        {
            for (var ms = 0f; ms <= seconds * 1000f; ms += 16f)
            {
                UseFrameFakeClockHost.Ms += 16;
                EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            }
            _mounted.FlushStateForTest();
            return s_state;
        }

        private static VirtualListNode List(int step)
            => V.VirtualList(new[] { "item" }, static item => item, 20f, static item => V.Label(text: item),
                name: $"list {step}", key: $"list {step}", listRef: s_listRef);

        [Component(Compiler = false)]
        private static VNode AppRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Fragment(s_scene(step), step == 0 ? null : V.Component(ReaderRender, key: "reader"));
        }

        [Component(Compiler = false)]
        private static VNode ReaderRender() => V.Label(text: $"read {Hooks.Use<int>(_ => s_source.Task, 1)}");

        // A top-level Fragment of host nodes takes the reconciler's time-sliceable fast path.
        [Component(Compiler = false)]
        private static VNode RowsRender()
        {
            s_rows = FiberAmbientStack.Current;
            var (step, setStep) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setStep = setStep;
            s_start = start;
            var rows = new VNode[RowCount];
            rows[0] = V.Div(children: new VNode[] { List(step) });
            for (var i = 1; i < rows.Length; i++) rows[i] = V.Label(text: $"{i}-{step}");
            return V.Fragment(children: rows);
        }

        private sealed record Ticking(string Name, int Priority);

        [Component(Compiler = false)]
        private static VNode TickingRender(Ticking props)
        {
            Hooks.UseFrame(_ => s_log.Add(props.Name), props.Priority);
            return V.Div(className: "w-[1px] h-[1px]");
        }

        private sealed record Playing(AnimationSequenceStep[] Steps, int Iterations, float RepeatDelaySec);

        [Component(Compiler = false)]
        private static VNode SequenceRender(Playing props)
        {
            (s_state, s_controls) = Hooks.UseAnimationSequence(
                props.Steps, Array.Empty<object>(), iterations: props.Iterations, repeatDelaySec: props.RepeatDelaySec);
            return V.Div(className: "w-[1px] h-[1px]");
        }

        [Component(Compiler = false)]
        private static VNode StoreReaderRender()
        {
            s_store = Hooks.UseContext(DndSortableContextValue.Context).Store;
            return V.Div();
        }
    }
}
