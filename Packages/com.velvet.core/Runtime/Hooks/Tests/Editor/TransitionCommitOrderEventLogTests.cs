using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the order a transition's writes commit in, as one <see cref="EventLog"/> string per case, each what
    /// react-reconciler 19.1 commits for the same tree: they land on a transition lane, which an urgent update
    /// outranks and which every transition started in one event shares (<c>requestTransitionLane</c>), and a
    /// concurrent render commits nothing until it completes. The commit that shows them shows <c>isPending</c> cleared,
    /// in the component that declared the transition too where another one holds the state.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.WithTheTestRenderer))]
    internal sealed class TransitionCommitOrderEventLogTests
    {
        private readonly EventLogRenderer _renderer;

        public TransitionCommitOrderEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        [SetUp]
        public void SetUp() => AsyncActionsInFlightTestAccess.ResetForTest();

        [TearDown]
        public void TearDown() => AsyncActionsInFlightTestAccess.ResetForTest();

        [Component]
        private static VNode Pending()
        {
            EventLog.UseTransition("T");
            var (value, _) = EventLog.UseState("V", 0);
            var (urgent, _) = EventLog.UseState("U", 0);
            EventLog.UseCommit("T", value + "," + urgent);
            return V.Div();
        }

        private MountedEventLogTree MountPending(EventLog log)
        {
            var mounted = _renderer.Mount(log.Provide(V.Component(Pending)));
            mounted.DrainForTest();
            log.Clear();
            return mounted;
        }

        // GREEN_ON_BASE(characterization): the base keeps the transition's write out of the urgent commits ahead of it.
        // Have HookUpdateQueueSlot.Process apply a Transition-lane update in a render of any lane and the log reads
        // `commit:T=1,0 commit:T=1,1`.
        [Test]
        public void Given_APendingTransition_When_AnUrgentUpdateArrivesBeforeItRenders_Then_TheUrgentUpdateCommitsFirstAndTheLastCommitCarriesBoth()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountPending(log);
            log.Transition("T").Invoke(() => log.Setter<int>("V").Invoke(1));
            mounted.DrainForTest();

            // Act
            log.Setter<int>("U").Invoke(1);
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:T=0,1 commit:T=1,1"));
        }

        // GREEN_ON_BASE(characterization): the base renders both transitions' writes to one state in a single commit.
        // Have HookUpdateQueueSlot.Process defer each Transition-lane update after the first it applies and the log reads
        // `commit:T=1,0`.
        [Test]
        public void Given_AComponentWithATransition_When_TwoTransitionsWriteTheSameStateBeforeEitherCommits_Then_NoCommitShowsTheFirstValue()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountPending(log);

            // Act
            log.Transition("T").Invoke(() => log.Setter<int>("V").Invoke(1));
            log.Transition("T").Invoke(() => log.Setter<int>("V").Invoke(2));
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:T=2,0"));
        }

        [Component]
        private static VNode Declares()
        {
            var pending = EventLog.UseTransition("D");
            EventLog.UseCommit("D", pending);
            return V.Div();
        }

        [Component]
        private static VNode Writes()
        {
            var (value, _) = EventLog.UseState("W", 0);
            EventLog.UseCommit("W", value);
            return V.Div();
        }

        [Component]
        private static VNode DeclaresAndWrites()
        {
            var pending = EventLog.UseTransition("D");
            var (value, _) = EventLog.UseState("W", 0);
            EventLog.UseCommit("D", pending + "," + value);
            return V.Div();
        }

        // A tick of the parent's renders the declaring component with it.
        [Component(Compiler = false)]
        private static VNode ParentOfTheDeclarer()
        {
            EventLog.UseState("P", 0);
            return V.Component(Declares, key: "d");
        }

        [TestCase("empty")]
        [TestCase("nested")]
        [TestCase("equal value")]
        public void Given_AComponentWithATransition_When_ItsCallbackQueuesNothing_Then_TheFlagCommitsLitAndThenCleared(string callback)
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(DeclaresAndWrites)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Transition("D").Invoke(() =>
            {
                if (callback == "nested") log.Transition("D").Invoke(() => { });
                if (callback == "equal value") log.Setter<int>("W").Invoke(0);
            });
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:D=True,0 commit:D=False,0"));
        }

        [Test]
        public void Given_AnActionThatCompletesBeforeItsFlagRenders_When_ItWroteNothing_Then_TheFlagCommitsLitAndThenCleared()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(DeclaresAndWrites)));
            mounted.DrainForTest();
            log.Clear();
            var gate = new VelvetTaskCompletionSource();

            // Act
            log.Transition("D").Invoke(async () => await gate.Task.Bounded());
            gate.TrySetResult();
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:D=True,0 commit:D=False,0"));
        }

        [Test]
        public void Given_ACallbackThatQueuedNothing_When_ItsComponentsParentIsUpdatedBeforeTheFlagRenders_Then_TheFlagStillCommitsLit()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(ParentOfTheDeclarer)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Transition("D").Invoke(() => { });
            log.Setter<int>("P").Invoke(1);
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:D=True commit:D=False"));
        }

        private static VelvetTaskCompletionSource<int> s_read = new();

        [Component]
        private static VNode ReadsWhenTold(bool reads)
        {
            Hooks.Use(_ => reads ? s_read.Task : VelvetTask.FromResult(0), reads);
            return V.Div();
        }

        [Component]
        private static VNode DeclaresBesideAnUrgentState()
        {
            var pending = EventLog.UseTransition("D");
            var (urgent, _) = EventLog.UseState("U", 0);
            EventLog.UseCommit("D", pending + "," + urgent);
            return V.Div();
        }

        private static Action<int> s_addOptimistic = _ => { };

        [Component]
        private static VNode DeclaresBesideAnOptimisticValue()
        {
            var pending = EventLog.UseTransition("D");
            var (optimistic, add) = Hooks.UseOptimistic<int, int>(0, static (_, next) => next);
            s_addOptimistic = add;
            var (urgent, _) = EventLog.UseState("U", 0);
            EventLog.UseCommit("D", pending + "," + optimistic + "," + urgent);
            return V.Div();
        }

        [Component]
        private static VNode HoldsAnOptimisticValue()
        {
            var (optimistic, add) = Hooks.UseOptimistic<int, int>(0, static (_, next) => next);
            s_addOptimistic = add;
            EventLog.UseCommit("O", optimistic);
            return V.Div();
        }

        [Component]
        private static VNode HidesTheWriter()
        {
            var (hides, _) = EventLog.UseState("Hides", false);
            return V.Suspense(fallback: V.Div(), children: new VNode[]
            {
                V.Component(Writes, key: "writes"),
                V.Component(ReadsWhenTold, hides, key: "reads"),
            });
        }

        [Test]
        public void Given_AComponentWithATransition_When_ItWritesItsOwnState_Then_OneCommitShowsTheWriteAndTheFlagCleared()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(DeclaresAndWrites)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Transition("D").Invoke(() => log.Setter<int>("W").Invoke(1));
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:D=True,0 commit:D=False,1"));
        }

        [Test]
        public void Given_ATransitionWritingALaterSiblingsState_When_ItCommits_Then_TheFlagClearsInThatCommit()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Fragment(
                V.Component(Declares, key: "d"), V.Component(Writes, key: "w"))));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Transition("D").Invoke(() => log.Setter<int>("W").Invoke(1));
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:D=True commit:D=False commit:W=1"));
        }

        [Test]
        public void Given_AnAsyncActionThatEndsWithItsWriteStillQueued_When_TheWriteCommits_Then_TheFlagClearsInThatCommit()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Fragment(
                V.Component(Declares, key: "d"), V.Component(Writes, key: "w"))));
            mounted.DrainForTest();
            log.Clear();
            var gate = new VelvetTaskCompletionSource();
            log.Transition("D").Invoke(async () =>
            {
                log.Setter<int>("W").Invoke(1);
                await gate.Task.Bounded();
            });
            mounted.DrainForTest();

            // Act
            gate.TrySetResult();
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:D=True commit:D=False commit:W=1"));
        }

        [Test]
        public void Given_ATransitionWritingStateASuspenseHides_When_AnUrgentUpdateFollowsItsCommit_Then_TheFlagStaysCleared()
        {
            // Arrange — the declaring component is apart from the Suspense, so none of its renders reaches the write
            var log = new EventLog();
            using var mounted = MountBesideAHiddenWriter(log, V.Component(DeclaresBesideAnUrgentState, key: "d"));

            // Act
            log.Transition("D").Invoke(() => log.Setter<int>("W").Invoke(1));
            mounted.DrainTransitionsForTest();
            log.Setter<int>("U").Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:D=True,0 commit:D=False,0 commit:D=False,1"));
        }

        private MountedEventLogTree MountBesideAHiddenWriter(EventLog log, params VNode[] ahead)
        {
            s_read = new VelvetTaskCompletionSource<int>();
            var children = new VNode[ahead.Length + 1];
            ahead.CopyTo(children, 0);
            children[ahead.Length] = V.Component(HidesTheWriter, key: "h");
            var mounted = _renderer.Mount(log.Provide(V.Fragment(children)));
            mounted.DrainForTest();
            log.Setter<bool>("Hides").Invoke(true);
            mounted.DrainForTest();
            log.Clear();
            return mounted;
        }

        [Test]
        public void Given_ATransitionWritingStateASuspenseHides_When_ItsComponentAddedAnOptimisticValue_Then_TheValueGoesWithTheFlagAndStaysGone()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountBesideAHiddenWriter(log, V.Component(DeclaresBesideAnOptimisticValue, key: "d"));

            // Act
            log.Transition("D").Invoke(() =>
            {
                s_addOptimistic(5);
                log.Setter<int>("W").Invoke(1);
            });
            mounted.DrainTransitionsForTest();
            log.Setter<int>("U").Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:D=True,5,0 commit:D=False,0,0 commit:D=False,0,1"));
        }

        [Test]
        public void Given_ATransitionWritingStateASuspenseHides_When_AnotherComponentHoldsItsOptimisticValue_Then_TheValueGoesInTheCommitThatClearsTheFlag()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = MountBesideAHiddenWriter(
                log, V.Component(HoldsAnOptimisticValue, key: "o"), V.Component(Declares, key: "d"));

            // Act
            log.Transition("D").Invoke(() =>
            {
                s_addOptimistic(5);
                log.Setter<int>("W").Invoke(1);
            });
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:O=5 commit:D=True commit:O=0 commit:D=False"));
        }

        private sealed class Slicing
        {
            internal ComponentFiber? Fiber;
            internal int Version;
        }

        private sealed record Dep(string Name, int Version);

        private const int SlicedRowCount = 3;

        // Neither component logs its render: where a slice parks among the renders is set by the reconcile's first
        // budget check, not by any order React fixes.
        [Component]
        private static VNode SlicedRow(Dep props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, new object[] { props.Version });
            return V.Fragment(Array.Empty<VNode>());
        }

        // Built as PortalCommitOrderEventLogTests.SlicedRows is, and for its reasons.
        [Component(Compiler = false)]
        private static VNode SlicedRows(Slicing slicing)
        {
            slicing.Fiber = FiberAmbientStack.Current;
            var version = slicing.Version;
            var rows = new VNode[SlicedRowCount];
            for (var i = 0; i < SlicedRowCount; i++)
            {
                rows[i] = V.Div(key: "row" + i,
                    children: new VNode?[] { V.Component(SlicedRow, new Dep("R" + i, version), key: "row") });
            }
            return V.Fragment(rows);
        }

        // A row whose only change is its label's text, so a patch that applies in the walk is visible on the host
        // element itself rather than in any effect or commit record.
        [Component]
        private static VNode SlicedPatchRow(Dep props) => V.Label(text: props.Name + ":" + props.Version);

        [Component(Compiler = false)]
        private static VNode SlicedPatchRows(Slicing slicing)
        {
            slicing.Fiber = FiberAmbientStack.Current;
            var version = slicing.Version;
            var rows = new VNode[SlicedRowCount];
            for (var i = 0; i < SlicedRowCount; i++)
            {
                rows[i] = V.Div(key: "row" + i,
                    children: new VNode?[] { V.Component(SlicedPatchRow, new Dep("R" + i, version), key: "row") });
            }
            return V.Fragment(rows);
        }

        [TestFixture]
        internal sealed class UIToolkitOnlyTransitions
        {
            // GREEN_ON_BASE(characterization): the base holds a parked pass's insertion and layout work until its last slice.
            // Have FiberEffects.IsHeld answer false and `ins-x:R0 ins:R0 lay-x:R0 lay:R0` lands ahead of `parked`.
            [Test]
            public void Given_ATimeSlicedTransitionOfRowsWithEffects_When_ItsFirstSliceParks_Then_NoEffectRunsUntilItsLastSliceCommits()
            {
                // Arrange
                var log = new EventLog();
                var slicing = new Slicing();
                using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(SlicedRows, slicing)));
                mounted.DrainForTest();
                log.Clear();
                slicing.Version = 1;

                // Act
                slicing.Fiber!.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
                slicing.Fiber.FlushStateWithTinyBudgetForTest();
                log.Add(slicing.Fiber.HasPendingReconcileWorkForTest() ? "parked" : "never-parked");
                slicing.Fiber.DrainTimeSlicedReconcileForTest();
                mounted.DrainForTest();

                // Assert — a pass that never parked commits in its first slice, so that reading is a sentinel
                Assert.That(log.ToString(), Is.EqualTo(
                    "parked ins-x:R0 ins:R0 lay-x:R0 ins-x:R1 ins:R1 lay-x:R1 ins-x:R2 ins:R2 lay-x:R2"
                    + " lay:R0 lay:R1 lay:R2"));
            }

            [Test]
            public void Given_ATimeSlicedTransitionPatchingLabelText_When_ItsFirstSliceParks_Then_NoHostTextHasChanged()
            {
                // Arrange
                var root = new VisualElement();
                var slicing = new Slicing();
                using var mounted = V.Mount(root, V.Component(SlicedPatchRows, slicing));
                mounted.DrainForTest();
                slicing.Version = 1;

                // Act
                slicing.Fiber!.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
                slicing.Fiber.FlushStateWithTinyBudgetForTest();

                // Assert — a pass that never parked commits in its first slice, so that reading is a sentinel
                var afterTheFirstSlice = slicing.Fiber.HasPendingReconcileWorkForTest()
                    ? root.DisplayedLabelTexts("|")
                    : "never-parked";
                Assert.That(afterTheFirstSlice, Is.EqualTo("R0:0|R1:0|R2:0"));
            }
        }
    }
}
