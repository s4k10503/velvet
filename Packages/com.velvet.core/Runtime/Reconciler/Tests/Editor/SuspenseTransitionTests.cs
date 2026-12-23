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
    /// Pins what a Suspense does when a transition's render suspends the primary it shows. The pass is given up
    /// whole: the primary stays on screen, the transition stays pending, and the update renders again when the
    /// resource it waits on settles. A boundary that shows no primary yet, and a render that is not a
    /// transition's, show the fallback.
    /// </summary>
    [TestFixture]
    internal sealed class SuspenseTransitionTests
    {
        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_sources = new List<VelvetTaskCompletionSource<int>>();
            s_setKey = default;
            s_setTick = default;
            s_setShown = default;
            s_start = default;
            s_hostFiber = null;
            s_otherSource = null;
            s_readerKeys.Clear();
        }

        private string Texts() => _root.DisplayedLabelTexts("|");

        private static void FlushTwice(MountedTree mounted)
        {
            mounted.FlushStateForTest();
            mounted.FlushStateForTest();
        }

        [Test]
        public void Given_ARevealedPrimary_When_ATransitionSuspendsIt_Then_ThePrimaryStaysShown()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            FlushTwice(mounted);

            // Assert
            Assert.That(Texts(), Is.EqualTo("value:0"));
        }

        [Test]
        public void Given_ARevealedPrimary_When_ATransitionSuspendsIt_Then_TheTransitionIsStillPending()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            FlushTwice(mounted);

            // Assert
            Assert.That(s_hostFiber.IsTransitionPending, Is.True);
        }

        // GREEN_ON_BASE(characterization): the merge base already logs no cleanup and no ref detach when a
        // transition suspends a revealed primary; this case keeps that from regressing.
        [Test]
        public void Given_ARevealedPrimary_When_ATransitionSuspendsIt_Then_NoCleanupAndNoRefDetachIsLogged()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(_root, log.Provide(V.Component(ProbedHostRender, key: "host")));
            mounted.DrainForTest();
            log.Clear();

            // Act
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(""));
        }

        [Test]
        public void Given_ATransitionThatSuspendedARevealedPrimary_When_TheResourceResolves_Then_TheNewContentIsShown()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);
            var whileSuspended = Texts();

            // Act
            s_sources[0].TrySetResult(7);
            FlushTwice(mounted);

            // Assert — the reading while suspended is folded in, since the content after the resolve reads the same either way
            Assert.That((whileSuspended, Texts()), Is.EqualTo(("value:0", "value:7")));
        }

        [Test]
        public void Given_ATransitionThatSuspendedARevealedPrimary_When_AnotherTransitionSupersedesIt_Then_ThePrimaryStaysShown()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);
            s_start.Invoke(() => s_setKey.Invoke(2));

            // Act
            FlushTwice(mounted);

            // Assert
            Assert.That(Texts(), Is.EqualTo("value:0"));
        }

        [Test]
        public void Given_ATransitionThatSuspendedARevealedPrimary_When_AnotherTransitionSupersedesItAndTheFirstResolves_Then_ThePrimaryStaysShown()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);
            s_start.Invoke(() => s_setKey.Invoke(2));
            FlushTwice(mounted);

            // Act
            s_sources[0].TrySetResult(7);
            FlushTwice(mounted);

            // Assert
            Assert.That(Texts(), Is.EqualTo("value:0"));
        }

        [Test]
        public void Given_ATransitionThatSuspendedARevealedPrimary_When_TheResourceFaults_Then_TheErrorBoundaryShowsItsFallback()
        {
            // Arrange
            using var mounted = V.Mount(
                _root, V.Component(ErrorBoundaryRender, key: "errors"),
                new MountOptions { OnCaughtError = (_, _) => { } });
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);
            var whileSuspended = Texts();

            // Act
            s_sources[0].TrySetException(new InvalidOperationException("boom"));
            FlushTwice(mounted);

            // Assert — the reading while suspended is folded in, since the fallback after the fault reads the same either way
            Assert.That((whileSuspended, Texts()), Is.EqualTo(("value:0", "errors-fallback")));
        }

        [Test]
        public void Given_APendingTransitionSuspendingARevealedPrimary_When_AnUrgentUpdateRendersAndTheResourceResolves_Then_TheUrgentUpdateAndTheTransitionBothShow()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(TickHostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            s_setTick.Invoke(1);
            FlushTwice(mounted);
            mounted.GetSchedulerForTest().DrainDelayedForTest();
            var whileSuspended = Texts();

            // Act
            s_sources[0].TrySetResult(7);
            FlushTwice(mounted);

            // Assert — the reading while suspended is folded in, since the content after the resolve reads the same either way
            Assert.That((whileSuspended, Texts()), Is.EqualTo(("tick:1|value:0", "tick:1|value:7")));
        }

        [Test]
        public void Given_AHostUnderAnOuterBoundary_When_ATransitionSuspendsItsRevealedPrimary_Then_NeitherFallbackIsShown()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(OuterBoundaryRender, key: "outer"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            FlushTwice(mounted);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("value:0"));
        }

        [Test]
        public void Given_AComponentBelowABoundary_When_ItsOwnTransitionSuspendsIt_Then_TheBoundaryKeepsItsPrimary()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(BoundaryAboveOwnTransitionRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            FlushTwice(mounted);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(Texts(), Is.EqualTo("value:0"));
        }

        // GREEN_ON_BASE(characterization): the base already reveals it; deleting `&& ReferenceEquals(current.SuspendedOn, fiber)` from IsWaitedOnByAGivenUpTransitionPass reddens it.
        [Test]
        public void Given_ATransitionGivenUpOnOneBoundarysRead_When_AnotherBoundarysReadResolves_Then_ThatBoundaryShowsItsContent()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(TwoBoundaryHostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);
            var givenUp = s_hostFiber.SuspendedInTransition;

            // Act
            s_otherSource.TrySetResult(5);
            FlushTwice(mounted);

            // Assert — a host whose transition was not given up reads as no content, which the expected label is not in
            var shown = givenUp ? Texts() : "not given up";
            Assert.That(shown, Does.Contain("other:5"));
        }

        // GREEN_ON_BASE(characterization): the base already keeps the update; deleting `_baseQueue = _beforeBaseQueue;` from UndoCommit reddens it, as measured: the retry renders key 0 first.
        [Test]
        public void Given_ATransitionWhoseLaterSliceSuspendsARevealedPrimary_When_TheResourceResolves_Then_TheNewContentIsShown()
        {
            // Arrange
            s_slicedTarget = new VisualElement();
            using var mounted = V.Mount(_root, V.Component(SlicedHostRender, key: "host"));
            mounted.FlushEffectsForTest();
            s_start.Invoke(() => s_setKey.Invoke(1));
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_hostFiber.FlushStateWithTinyBudgetForTest();
            var readInTheFirstSlice = s_sources.Count != 0;
            for (var slices = 0; slices < 100 && s_hostFiber.HasPendingReconcileWorkForTest() && s_sources.Count == 0; slices++)
            {
                FiberWorkLoop.ContinueReconcile(s_hostFiber);
            }
            var keptWhileSuspended = !readInTheFirstSlice && s_sources.Count == 1
                && s_slicedTarget.DisplayedLabelTexts("|") == "value:0";

            s_readerKeys.Clear();

            // Act — the retry reads the key's resource again, and that read is settled too
            for (var settled = 0; settled < 3 && settled < s_sources.Count; settled++)
            {
                s_sources[settled].TrySetResult(7);
                mounted.FlushStateForTest();
                s_hostFiber.DrainTimeSlicedReconcileForTest();
                mounted.FlushStateForTest();
                mounted.FlushEffectsForTest();
            }

            // Assert — the retry renders the key the transition wrote, and never the one it replaced on the way. A pass
            // that did not suspend in a later slice with the primary kept, or that never shows the resolved content,
            // reads as a key no render can hold.
            var keys = keptWhileSuspended && s_slicedTarget.DisplayedLabelTexts("|") == "value:7"
                ? string.Join(",", s_readerKeys.Distinct())
                : "-1";
            Assert.That(keys, Is.EqualTo("1"));
        }

        [Test]
        public void Given_LabelsAheadOfARevealedPrimary_When_ATransitionSuspendsIt_Then_TheyKeepWhatTheyShowed()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RowsAheadHostRender, key: "host"));

            // Act
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);

            // Assert — a pass that never reached the reader reads as a sentinel no screen can show
            var shown = s_sources.Count == 1 ? Texts() : "reader-never-suspended:" + s_sources.Count;
            Assert.That(shown, Is.EqualTo("row-0:0|row-1:0|value:0"));
        }

        [Test]
        public void Given_LabelsAheadOfAReaderWithNoBoundary_When_ATransitionSuspendsIt_Then_TheyKeepWhatTheyShowed()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = V.Mount(_root, V.Component(RowsAheadNoBoundaryHostRender, key: "host"));

            // Act
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);

            // Assert — a pass that never reached the reader reads as a sentinel no screen can show
            var shown = s_sources.Count == 1 ? Texts() : "reader-never-suspended:" + s_sources.Count;
            Assert.That(shown, Is.EqualTo("row-0:0|row-1:0|value:0"));
        }

        [Test]
        public void Given_ATextNodeAheadOfARevealedPrimary_When_ATransitionSuspendsIt_Then_TheTextKeptForItsEffectsIsTheOldOne()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(TextAheadHostRender, key: "host"));
            var label = _root.Q<Label>();

            // Act
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);

            // Assert
            Assert.That(mounted.Root.Reconciler.Context.TextRawText[label], Is.EqualTo("row:0"));
        }

        [Test]
        public void Given_AThemeGatedLabel_When_ATransitionGivesUpItsClassChange_Then_TheClassesKeptForTheThemeAreTheOldOnes()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(GatedAheadHostRender, key: "host"));
            var label = _root.Q<Label>("gated");

            // Act
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);

            // Assert
            var kept = mounted.Root.Reconciler.Context.VariantGateClasses[label].Reconciled;
            Assert.That(string.Join(" ", kept), Is.EqualTo("dark:shadow-lg row-0"));
        }

        // GREEN_ON_BASE(characterization): the merge base writes the patches of a given-up pass; what this pins is
        // that a Motion's stays written, since the walk has already recorded the classes it applies.
        [Test]
        public void Given_AMotionAheadOfARevealedPrimary_When_TheSuspendedTransitionCommits_Then_ItHoldsTheNewPose()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(MotionAheadHostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));
            FlushTwice(mounted);

            // Act
            s_sources[0].TrySetResult(7);
            FlushTwice(mounted);

            // Assert
            var pose = _root.Q<VisualElement>("posed").GetClasses().Where(name => name.StartsWith("opacity-"));
            Assert.That(string.Join(" ", pose), Is.EqualTo("opacity-100"));
        }

        // GREEN_ON_BASE(characterization): the merge base writes the patches of a given-up pass; what this pins is
        // that the elements of a component rendered ahead of the suspend go on matching the tree that component is
        // next diffed from, which its render in that pass has already replaced.
        [Test]
        public void Given_AChildComponentAheadOfARevealedPrimary_When_ATransitionSuspendsIt_Then_ItShowsItsPreviousTree()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ChildAheadHostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            FlushTwice(mounted);

            // Assert
            Assert.That(Texts(), Is.EqualTo(ChildTreeText(mounted.Root) + "|value:0"));
        }

        // GREEN_ON_BASE(characterization): the merge base writes the patches of a given-up pass; what this pins is
        // that the row surviving a removal shows what the removal left.
        [Test]
        public void Given_ARowRemovedAheadOfARevealedPrimary_When_ATransitionSuspendsIt_Then_TheSurvivorIsTheNewRow()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RowRemovedAheadHostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            FlushTwice(mounted);

            // Assert
            Assert.That(Texts(), Is.EqualTo("a|value:0"));
        }

        // GREEN_ON_BASE(characterization): the merge base writes the patches of a given-up pass; what this pins is
        // that the row ahead of an insert is not left showing what the inserted row shows.
        [Test]
        public void Given_ARowInsertedAheadOfARevealedPrimary_When_ATransitionSuspendsIt_Then_NoRowShowsTwice()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RowInsertedAheadHostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            FlushTwice(mounted);

            // Assert
            Assert.That(Texts(), Is.EqualTo("x|a|value:0"));
        }

        // GREEN_ON_BASE(characterization): the merge base writes the patches of a given-up pass; what this pins is
        // that the last: payload leaves the row an appended row has taken the last place from.
        [Test]
        public void Given_ARowAppendedAheadOfARevealedPrimary_When_ATransitionSuspendsIt_Then_OnlyItIsLast()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RowAppendedAheadHostRender, key: "host"));
            s_start.Invoke(() => s_setKey.Invoke(1));

            // Act
            FlushTwice(mounted);

            // Assert
            var marked = _root.Q<VisualElement>("rows").Children().Select(row => row.ClassListContains("bg-mark"));
            Assert.That(string.Join("|", marked), Is.EqualTo("False|True"));
        }

        // GREEN_ON_BASE(characterization): the merge base already shows the fallback when an urgent update
        // suspends a revealed primary; what this pins is that only a transition's render declines.
        [Test]
        public void Given_ARevealedPrimary_When_AnUrgentUpdateSuspendsIt_Then_TheFallbackIsShown()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostRender, key: "host"));
            s_setKey.Invoke(1);

            // Act
            FlushTwice(mounted);

            // Assert
            Assert.That(Texts(), Is.EqualTo("loading"));
        }

        // GREEN_ON_BASE(characterization): the merge base already shows the fallback for a boundary a transition
        // mounts that suspends; what this pins is that only a revealed primary is kept.
        [Test]
        public void Given_ANoBoundaryYet_When_ATransitionMountsOneThatSuspends_Then_TheFallbackIsShown()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(NewBoundaryHostRender, key: "host"));
            s_start.Invoke(() => s_setShown.Invoke(1));

            // Act
            FlushTwice(mounted);

            // Assert
            Assert.That(Texts(), Is.EqualTo("host|loading"));
        }

        private static List<VelvetTaskCompletionSource<int>> s_sources;
        private static StateUpdater<int> s_setTick;
        private static StateUpdater<int> s_setKey;
        private static StateUpdater<int> s_setShown;
        private static TransitionStarter s_start;
        private static ComponentFiber s_hostFiber;

        [Component]
        private static VNode HostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var (key, setKey) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ReaderRender, key, key: "reader") }),
            });
        }

        private static VelvetTaskCompletionSource<int> s_otherSource;

        // The first boundary's reader is the one a transition suspends; the second's is pending from the mount.
        [Component]
        private static VNode TwoBoundaryHostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var (key, setKey) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ReaderRender, key, key: "reader") }),
                V.Suspense(
                    fallback: V.Label(text: "other-loading"),
                    children: new VNode[] { V.Component(OtherReaderRender, key: "other") }),
            });
        }

        [Component]
        private static VNode OtherReaderRender()
        {
            var value = Hooks.Use<int>(_ =>
            {
                s_otherSource ??= new VelvetTaskCompletionSource<int>();
                return s_otherSource.Task;
            }, "other");
            return V.Label(text: "other:" + value);
        }

        // The transition mounts rows ahead of a Portal holding the boundary, so the slices park among the rows and
        // the boundary is reached in a later one; the case reads whether it was.
        private const int SlicedRows = 30;
        private static VisualElement s_slicedTarget;
        private static readonly List<int> s_readerKeys = new();

        [Component]
        private static VNode SlicedHostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var (_, start) = Hooks.UseTransition();
            var (key, setKey) = Hooks.UseState(0);
            s_setKey = setKey;
            s_start = start;
            var rows = key == 0 ? 0 : SlicedRows;
            var children = new VNode[rows + 1];
            for (var i = 0; i < rows; i++) children[i] = V.Label(text: "row-" + i, key: "row-" + i);
            children[rows] = V.Portal(s_slicedTarget, key: "boundary", children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ReaderRender, key, key: "reader") }),
            });
            return V.Fragment(children: children);
        }

        [Component]
        private static VNode TickHostRender()
        {
            var (key, setKey) = Hooks.UseState(0);
            var (tick, setTick) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_setTick = setTick;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Label(text: "tick:" + tick),
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ReaderRender, key, key: "reader") }),
            });
        }

        [Component]
        private static VNode OuterBoundaryRender()
            => V.Suspense(
                fallback: V.Label(text: "outer-loading"),
                children: new VNode[] { V.Component(HostRender, key: "host") });

        [Component]
        private static VNode BoundaryAboveOwnTransitionRender()
            => V.Suspense(
                fallback: V.Label(text: "loading"),
                children: new VNode[] { V.Component(OwnTransitionReaderRender, key: "own") });

        [Component]
        private static VNode OwnTransitionReaderRender()
        {
            var (key, setKey) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_start = start;
            return V.Component(ReaderRender, key, key: "reader");
        }

        [Component]
        private static VNode NewBoundaryHostRender()
        {
            var (shown, setShown) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setShown = setShown;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Label(text: "host"),
                shown == 1
                    ? V.Suspense(
                        fallback: V.Label(text: "loading"),
                        children: new VNode[] { V.Component(ReaderRender, 1, key: "reader") })
                    : null,
            });
        }

        [Component(IsErrorBoundary = true)]
        private static VNode ErrorBoundaryRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "errors-fallback"));
            return V.Component(HostRender, key: "host");
        }

        [Component]
        private static VNode ProbedHostRender()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var (key, setKey) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_start = start;
            return V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(ProbedReaderRender, key, key: "reader") }),
            });
        }

        [Component]
        private static VNode ProbedReaderRender(int key)
        {
            EventLog.UseInsertionAndLayoutEffects("P", new object[] { 0 });
            var probedRef = EventLog.UseRefCallback<VisualElement>("P");
            var value = Hooks.Use<int>(_ =>
            {
                if (key == 0) return VelvetTask.FromResult(0);
                var source = new VelvetTaskCompletionSource<int>();
                s_sources.Add(source);
                return source.Task;
            }, key);
            return V.Div(refCallback: probedRef, children: new VNode[] { V.Label(text: "value:" + value) });
        }

        private static readonly Dictionary<string, MotionVariant> s_pose = new()
        {
            ["hidden"] = "opacity-0",
            ["visible"] = "opacity-100",
        };

        private static VNode SuspendingBoundary(int key)
            => V.Suspense(
                fallback: V.Label(text: "loading"),
                children: new VNode[] { V.Component(ReaderRender, key, key: "reader") });

        private static int UseTransitionedKey()
        {
            var (key, setKey) = Hooks.UseState(0);
            var (_, start) = Hooks.UseTransition();
            s_setKey = setKey;
            s_start = start;
            return key;
        }

        [Component]
        private static VNode RowsAheadHostRender()
        {
            var key = UseTransitionedKey();
            return V.Fragment(children: new VNode[]
            {
                V.Label(text: "row-0:" + key),
                V.Label(text: "row-1:" + key),
                SuspendingBoundary(key),
            });
        }

        [Component]
        private static VNode RowsAheadNoBoundaryHostRender()
        {
            var key = UseTransitionedKey();
            return V.Fragment(children: new VNode[]
            {
                V.Label(text: "row-0:" + key),
                V.Label(text: "row-1:" + key),
                V.Component(ReaderRender, key, key: "reader"),
            });
        }

        [Component]
        private static VNode TextAheadHostRender()
        {
            var key = UseTransitionedKey();
            return V.Fragment(children: new VNode[]
            {
                V.Div(children: new VNode[] { V.Text("row:" + key) }),
                SuspendingBoundary(key),
            });
        }

        [Component]
        private static VNode GatedAheadHostRender()
        {
            var key = UseTransitionedKey();
            return V.Fragment(children: new VNode[]
            {
                V.Label(name: "gated", className: "dark:shadow-lg row-" + key, text: "gated"),
                SuspendingBoundary(key),
            });
        }

        [Component]
        private static VNode MotionAheadHostRender()
        {
            var key = UseTransitionedKey();
            return V.Fragment(children: new VNode[]
            {
                V.Motion(name: "posed", variants: s_pose, animate: key == 0 ? "hidden" : "visible",
                    transition: new StyleTransitionConfig { DurationSec = 0f }),
                SuspendingBoundary(key),
            });
        }

        [Component]
        private static VNode RowRemovedAheadHostRender()
        {
            var key = UseTransitionedKey();
            var rows = key == 0 ? new VNode[] { V.Label(text: "x"), V.Label(text: "a") } : new VNode[] { V.Label(text: "a") };
            return V.Fragment(children: new VNode[] { V.Div(children: rows), SuspendingBoundary(key) });
        }

        [Component]
        private static VNode RowInsertedAheadHostRender()
        {
            var key = UseTransitionedKey();
            var rows = key == 0 ? new VNode[] { V.Label(text: "a") } : new VNode[] { V.Label(text: "x"), V.Label(text: "a") };
            return V.Fragment(children: new VNode[] { V.Div(children: rows), SuspendingBoundary(key) });
        }

        [Component]
        private static VNode RowAppendedAheadHostRender()
        {
            var key = UseTransitionedKey();
            var rows = new VNode[key + 1];
            for (var i = 0; i < rows.Length; i++) rows[i] = V.Label(className: "last:bg-mark", text: "row");
            return V.Fragment(children: new VNode[] { V.Div(name: "rows", children: rows), SuspendingBoundary(key) });
        }

        // The text of the "child:" label in the previous tree of the fiber that has one, at or below fiber.
        private static string ChildTreeText(ComponentFiber fiber)
        {
            if (fiber.PreviousTree is { Length: > 0 } tree && tree[0] is ElementNode { Props: { Text: { } text } } && text.StartsWith("child:"))
                return text;
            for (var child = fiber.Child; child != null; child = child.Sibling)
            {
                if (ChildTreeText(child) is { } found) return found;
            }
            return null;
        }

        [Component]
        private static VNode KeyLabelRender(int key) => V.Label(text: "child:" + key);

        [Component]
        private static VNode ChildAheadHostRender()
        {
            var key = UseTransitionedKey();
            return V.Fragment(children: new VNode[]
            {
                V.Component(KeyLabelRender, key, key: "child"),
                SuspendingBoundary(key),
            });
        }

        [Component]
        private static VNode ReaderRender(int key)
        {
            s_readerKeys.Add(key);
            var value = Hooks.Use<int>(_ =>
            {
                if (key == 0) return VelvetTask.FromResult(0);
                var source = new VelvetTaskCompletionSource<int>();
                s_sources.Add(source);
                return source.Task;
            }, key);
            return V.Label(text: "value:" + value);
        }
    }
}
