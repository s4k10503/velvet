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
    /// Pins where the element patches of a time-sliced transition that parked are written: with that component's own
    /// completion, ahead of what a newer render wrote to the same element, through another component's suspend or
    /// park, and not at all once the element has left the tree.
    /// </summary>
    [TestFixture]
    internal sealed class HeldPatchReleaseTests
    {
        private const int RowCount = 8;
        private const string NoSuspenseBoundary = "no Suspense boundary";

        private static int s_generation;
        private static int s_secondGeneration;
        private static bool s_secondList;
        private static bool s_uppercaseRows;
        private static bool s_rowSwapsWhenClicked;
        private static bool s_portalInLastRow;
        private static bool s_liftedRow0;
        private static int s_readerRenders;
        private static VisualElement s_portalTarget;
        private static VelvetTaskCompletionSource<int> s_source;
        private static StateUpdater<int> s_setAppMode;
        private static StateUpdater<bool> s_setSuspends;
        private static readonly Dictionary<string, ComponentFiber> s_listFibers = new();
        private static readonly Dictionary<string, int> s_rowGenerations = new();
        private static readonly Dictionary<string, StateUpdater<bool>> s_rowSetters = new();

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_generation = 0;
            s_secondGeneration = 0;
            s_secondList = false;
            s_uppercaseRows = false;
            s_rowSwapsWhenClicked = false;
            s_portalInLastRow = false;
            s_liftedRow0 = false;
            s_readerRenders = 0;
            s_portalTarget = new VisualElement();
            s_source = new VelvetTaskCompletionSource<int>();
            s_setAppMode = default;
            s_setSuspends = default;
            s_listFibers.Clear();
            s_rowGenerations.Clear();
            s_rowSetters.Clear();
        }

        [Test]
        public void Given_AParkedTransitionThatPatchedARow_When_TheRowRendersItsOwnUpdateBeforeTheTransitionCompletes_Then_TheRowShowsItsOwnUpdate()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            var parked = ParkFirstList();

            // Act
            s_rowSetters["a0"].Invoke(true);
            mounted.DrainForTest();
            s_listFibers["a"].DrainTimeSlicedReconcileForTest();

            // Assert — null where the first slice did not park after patching the row
            Assert.That(parked ? RowText("a0") : null, Is.EqualTo("a0:1+"));
        }

        // GREEN_ON_BASE(characterization): the base shows an urgent update of the row at once too. It held a wave's patches
        // where the context's own reconciler had parked,
        // and under V.Mount, the one mount that owns a context, that is the mount's wrapper, which renders no hook and is
        // scheduled on the urgent lane alone, so it never slices.
        [Test]
        public void Given_TheRootComponentsTransitionParked_When_ARowItHasNotReachedRendersItsOwnUpdate_Then_TheUpdateShowsAtOnce()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ListRender, new ListProps("a"), key: "a"));
            var parked = ParkFirstList() && s_rowGenerations["a7"] == 0;

            // Act
            s_rowSetters["a7"].Invoke(true);
            mounted.GetSchedulerForTest().RaiseQueuedRendersToUrgentForTest();
            mounted.DrainForTest();

            // Assert — null where the slice did not park short of the row
            Assert.That(parked ? RowText("a7") : null, Is.EqualTo("a7:0+"));
        }

        // GREEN_ON_BASE(characterization): the base ends with the transition's value as well.
        [Test]
        public void Given_AParkedTransitionThatPatchedARow_When_AnotherComponentSuspendsAndTheTransitionCompletes_Then_TheRowShowsTheTransitionsValue()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            var parked = ParkFirstList();
            LogAssert.Expect(LogType.Warning, new Regex(NoSuspenseBoundary));

            // Act
            s_setSuspends.Invoke(true);
            mounted.GetSchedulerForTest().RaiseQueuedRendersToUrgentForTest();
            mounted.DrainForTest();
            ResolveAndComplete(mounted);

            // Assert — null where the first slice did not park after patching the row
            Assert.That(parked ? RowText("a0") : null, Is.EqualTo("a0:1"));
        }

        // GREEN_ON_BASE(characterization): the base ends with the transition's value too. It dropped the held patches, but
        // the suspend abandoned the segment the list's render owned, which put row 0's props back and owed it a render,
        // so the retry wrote it.
        [Test]
        public void Given_ATransitionWhoseFirstSliceParkedAndWhoseLastRowSuspendedInAPortal_When_TheResourceResolvesAndThePassCompletes_Then_TheRowShowsTheTransitionsValue()
        {
            // Arrange
            s_portalInLastRow = true;
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            LogAssert.Expect(LogType.Warning, new Regex(NoSuspenseBoundary));
            var parked = ParkFirstList();
            s_listFibers["a"].DrainTimeSlicedReconcileForTest();
            var suspended = s_readerRenders > 0;

            // Act
            ResolveAndComplete(mounted);

            // Assert — null where the first slice did not park after patching the row or its Portal did not suspend
            Assert.That(parked && suspended ? RowText("a0") : null, Is.EqualTo("a0:1"));
        }

        [Test]
        public void Given_AParkedTransitionThatPatchedARowsLabel_When_ItsParentRemovesItAndRendersAgain_Then_TheLabelDoesNotTakeTheHeldText()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            var label = RowLabel("a0");
            var parked = ParkFirstList();

            // Act
            s_setAppMode.Invoke(1);
            mounted.DrainForTest();
            s_setAppMode.Invoke(2);
            mounted.DrainForTest();

            // Assert — the held text where the first slice did not park after patching the row
            Assert.That(parked ? label.text : "a0:1", Is.Not.EqualTo("a0:1"));
        }

        [Test]
        public void Given_AParkedTransitionThatPatchedARowsLabel_When_TheRowReplacesTheLabelAndTheTransitionCompletes_Then_TheLabelDoesNotTakeTheHeldText()
        {
            // Arrange
            s_rowSwapsWhenClicked = true;
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            var label = RowLabel("a0");
            var parked = ParkFirstList();

            // Act
            s_rowSetters["a0"].Invoke(true);
            mounted.DrainForTest();
            s_listFibers["a"].DrainTimeSlicedReconcileForTest();

            // Assert — the held text where the first slice did not park after patching the row
            Assert.That(parked ? label.text : "a0:1", Is.Not.EqualTo("a0:1"));
        }

        [Test]
        public void Given_TwoParkedTransitions_When_TheFirstCompletesWhileTheSecondIsStillParked_Then_TheFirstsRowShowsItsValue()
        {
            // Arrange
            s_secondList = true;
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            var firstParked = ParkFirstList();
            s_secondGeneration = 1;
            s_listFibers["b"].ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            s_listFibers["b"].FlushStateWithTinyBudgetForTest();

            // Act
            s_listFibers["a"].DrainTimeSlicedReconcileForTest();

            // Assert — null where either list did not park, or the second no longer is
            var bothParked = firstParked && s_listFibers["b"].HasPendingReconcileWorkForTest();
            Assert.That(bothParked ? RowText("a0") : null, Is.EqualTo("a0:1"));
        }

        // An element of one component under a container of the parked one: the row writes its own text at once, and
        // the container's held class change still reaches that text where the transition completes.
        [Test]
        public void Given_AParkedTransitionThatChangedARowContainersTextEffect_When_TheRowUpdatesItselfAndTheTransitionCompletes_Then_TheRowsLatestTextShowsTheEffect()
        {
            // Arrange
            s_uppercaseRows = true;
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            var parked = ParkFirstList();

            // Act
            s_rowSetters["a0"].Invoke(true);
            mounted.DrainForTest();
            s_listFibers["a"].DrainTimeSlicedReconcileForTest();

            // Assert — null where the first slice did not park after patching the row
            Assert.That(parked ? ShownText("a0") : null, Is.EqualTo("A0:1+"));
        }

        [Test]
        public void Given_AParkedTransitionThatPatchedARelocatedRow_When_TheFirstSliceReturns_Then_TheRowStillHoldsItsOldClass()
        {
            // Arrange
            s_liftedRow0 = true;
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            var row = _root.Q<VisualElement>("row0");
            var relocated = FiberZLayerCoordinator.PlaceholderOf(s_listFibers["a"].Reconciler!.HostContext(), row) != null;

            // Act
            var parked = ParkFirstList();

            // Assert — null where the row was not relocated or the first slice did not park after patching it
            Assert.That(relocated && parked ? row.ClassListContains("p-2") : (bool?)null, Is.False);
        }

        // True where list a's first slice parked having rendered its first row at the new generation.
        private static bool ParkFirstList()
        {
            s_generation = 1;
            var list = s_listFibers["a"];
            list.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            list.FlushStateWithTinyBudgetForTest();
            return list.HasPendingReconcileWorkForTest() && s_rowGenerations["a0"] == 1;
        }

        private static void ResolveAndComplete(MountedTree mounted)
        {
            s_source.TrySetResult(5);
            mounted.FlushStateForTest();
            s_listFibers["a"].DrainTimeSlicedReconcileForTest();
            mounted.FlushStateForTest();
        }

        private Label RowLabel(string row)
            => _root.Query<Label>().ToList()
                .FirstOrDefault(label => label.text.StartsWith(row + ":", StringComparison.OrdinalIgnoreCase));

        private string RowText(string row) => RowLabel(row)?.text;

        // A text effect leaves the label's text raw and shows its transform (StyleTextEffectResolver.DisplayedText).
        private string ShownText(string row)
            => RowLabel(row) is { } label
                ? StyleTextEffectResolver.DisplayedText(s_listFibers["a"].Reconciler!.HostContext(), label)
                : null;

        private sealed record ListProps(string Prefix);

        private sealed record RowProps(string Prefix, int Index, int Generation);

        // Mode 0 shows list a; 1 and 2 leave it out, so a change to 2 is a render of the app after the one that
        // removed it.
        [Component(Compiler = false)]
        private static VNode AppRender()
        {
            var (mode, setMode) = Hooks.UseState(0);
            s_setAppMode = setMode;
            var children = new List<VNode>();
            if (mode == 0) children.Add(V.Component(ListRender, new ListProps("a"), key: "a"));
            if (s_secondList) children.Add(V.Component(ListRender, new ListProps("b"), key: "b"));
            children.Add(V.Component(SuspenderRender, key: "suspender"));
            return V.Div(name: "app", children: children.ToArray());
        }

        // Keyed elements at the top level keep the list's own reconcile on the path that time-slices; the row
        // component sits one level down, where an element's own children reach it once that row is reconciled.
        [Component(Compiler = false)]
        private static VNode ListRender(ListProps props)
        {
            s_listFibers[props.Prefix] = FiberAmbientStack.Current;
            var generation = props.Prefix == "b" ? s_secondGeneration : s_generation;
            var rows = new VNode[RowCount];
            for (var i = 0; i < RowCount; i++)
            {
                var row = V.Component(RowRender, new RowProps(props.Prefix, i, generation), key: "row");
                var children = i == RowCount - 1 && s_portalInLastRow && generation == 1
                    ? new VNode[] { row, V.Portal(s_portalTarget, new VNode[] { V.Component(ReaderRender, key: "reader") }) }
                    : new VNode[] { row };
                var className = s_uppercaseRows && generation == 1 ? "uppercase" : null;
                if (s_liftedRow0 && i == 0) className = generation == 1 ? "absolute z-10 p-2" : "absolute z-10";
                rows[i] = V.Div(key: "row" + i, name: "row" + i, className: className, children: children);
            }
            return V.Fragment(children: rows);
        }

        [Component(Compiler = false)]
        private static VNode RowRender(RowProps props)
        {
            var (clicked, setClicked) = Hooks.UseState(false);
            var row = props.Prefix + props.Index;
            s_rowSetters[row] = setClicked;
            s_rowGenerations[row] = props.Generation;
            if (clicked && s_rowSwapsWhenClicked) return V.Div(name: "swapped-" + row);
            return V.Label(text: row + ":" + props.Generation + (clicked ? "+" : ""));
        }

        [Component(Compiler = false)]
        private static VNode SuspenderRender()
        {
            var (suspends, setSuspends) = Hooks.UseState(false);
            s_setSuspends = setSuspends;
            // Called on every render, as the rules of hooks require; the key moves to the pending task when it suspends.
            var value = Hooks.Use<int>(_ => suspends ? s_source.Task : VelvetTask.FromResult(0), suspends);
            return V.Label(text: suspends ? "resolved:" + value : "idle");
        }

        [Component(Compiler = false)]
        private static VNode ReaderRender()
        {
            s_readerRenders++;
            var value = Hooks.Use<int>(_ => s_source.Task, 2);
            return V.Label(text: "reader:" + value);
        }
    }
}
