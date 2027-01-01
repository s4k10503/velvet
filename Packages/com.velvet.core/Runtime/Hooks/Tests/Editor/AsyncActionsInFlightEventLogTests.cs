using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what commits while an async action is in flight and what its end commits, as one <see cref="EventLog"/>
    /// string per case, each what react-dom 19.2.3 commits for the same tree. A case records <c>end:</c> as it lets an
    /// action complete, so the string says on which side of it each commit falls.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.WithTheTestRenderer))]
    internal sealed class AsyncActionsInFlightEventLogTests
    {
        private static readonly Dictionary<string, Action<string>> s_add = new();
        private static int s_starts;

        private readonly EventLogRenderer _renderer;

        public AsyncActionsInFlightEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        [SetUp]
        public void SetUp()
        {
            AsyncActionsInFlightTestAccess.ResetForTest();
            s_add.Clear();
            s_starts = 0;
        }

        [TearDown]
        public void TearDown() => AsyncActionsInFlightTestAccess.ResetForTest();

        [Component]
        private static VNode Cell(string name)
        {
            var pending = EventLog.UseTransition(name);
            var (value, _) = EventLog.UseState(name, 0);
            var (optimistic, add) = Hooks.UseOptimistic<string, string>("base" + value, static (state, action) => state + "+" + action);
            s_add[name] = add;
            EventLog.UseCommit(name, pending + "," + value + "," + optimistic);
            return V.Div();
        }

        [Component]
        private static VNode Cells(string names)
        {
            var (shown, _) = EventLog.UseState("shown", names);
            var children = new List<VNode>();
            foreach (var name in shown) children.Add(V.Component(Cell, name.ToString(), key: name.ToString()));
            return V.Fragment(children: children.ToArray());
        }

        private MountedEventLogTree Mount(EventLog log, VNode tree)
        {
            var mounted = _renderer.Mount(log.Provide(tree), log.ReportingErrors());
            mounted.DrainTransitionsForTest();
            log.Clear();
            return mounted;
        }

        private static VelvetTaskCompletionSource Start(EventLog log, string name, Action beforeItSuspends = null, Action afterwards = null)
        {
            var gate = new VelvetTaskCompletionSource();
            log.Transition(name).Invoke(async () =>
            {
                beforeItSuspends?.Invoke();
                await gate.Task.Bounded();
                afterwards?.Invoke();
            });
            return gate;
        }

        private static void End(EventLog log, MountedEventLogTree mounted, string name, VelvetTaskCompletionSource gate)
        {
            log.Add("end:" + name);
            gate.TrySetResult();
            mounted.DrainTransitionsForTest();
        }

        [Test]
        public void Given_TwoActionsInFlightThatEachWroteBeforeSuspending_When_TheyEnd_Then_BothWritesAndFlagsCommitWithTheLast()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "AB"));
            var a = Start(log, "A", () => log.Setter<int>("A").Invoke(1));
            mounted.DrainTransitionsForTest();
            var b = Start(log, "B", () => log.Setter<int>("B").Invoke(1));
            mounted.DrainTransitionsForTest();

            // Act
            End(log, mounted, "A", a);
            End(log, mounted, "B", b);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:A=True,0,base0 commit:B=True,0,base0 end:A end:B commit:A=False,1,base1 commit:B=False,1,base1"));
        }

        [Test]
        public void Given_TwoActionsInFlight_When_TheFirstEndsStartingATransition_Then_ItsWriteCommitsWithTheEndOfTheLast()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "AB"));
            var a = Start(log, "A", afterwards: () => log.Transition("A").Invoke(() => log.Setter<int>("A").Invoke(1)));
            var b = Start(log, "B");
            mounted.DrainTransitionsForTest();

            // Act
            End(log, mounted, "A", a);
            End(log, mounted, "B", b);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:A=True,0,base0 commit:B=True,0,base0 end:A end:B commit:A=False,1,base1 commit:B=False,0,base0"));
        }

        [Test]
        public void Given_AnActionInFlight_When_AnotherComponentsTransitionWritesAndAddsAnOptimisticEntry_Then_BothWaitForTheAction()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "AB"));
            var a = Start(log, "A");
            mounted.DrainTransitionsForTest();

            // Act
            log.Transition("B").Invoke(() =>
            {
                s_add["B"]("y");
                log.Setter<int>("B").Invoke(1);
            });
            mounted.DrainTransitionsForTest();
            End(log, mounted, "A", a);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:A=True,0,base0 commit:B=True,0,base0+y end:A commit:A=False,0,base0 commit:B=False,1,base1"));
        }

        [Test]
        public void Given_AnActionThatWroteBeforeSuspending_When_AnUrgentUpdateOfTheSameStateFollows_Then_ItCommitsWithoutTheWriteAndTheEndAppliesBothInOrder()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "A"));
            var a = Start(log, "A", () => log.Setter<int>("A").Invoke(static value => value + 1));
            mounted.DrainTransitionsForTest();

            // Act
            log.Setter<int>("A").Invoke(static value => value * 10 + 5);
            mounted.DrainTransitionsForTest();
            End(log, mounted, "A", a);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:A=True,0,base0 commit:A=True,5,base5 end:A commit:A=False,15,base15"));
        }

        [Test]
        public void Given_AnActionInFlight_When_ItsStarterStartsAnotherBeforeALaterOneEnds_Then_EveryFlagStaysLitUntilTheNewOneEnds()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "AB"));
            var a = Start(log, "A");
            var b = Start(log, "B");
            mounted.DrainTransitionsForTest();
            End(log, mounted, "A", a);

            // Act
            var again = Start(log, "A");
            mounted.DrainTransitionsForTest();
            End(log, mounted, "B", b);
            End(log, mounted, "A", again);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:A=True,0,base0 commit:B=True,0,base0 end:A end:B end:A commit:A=False,0,base0 commit:B=False,0,base0"));
        }

        [Test]
        public void Given_AnActionInFlight_When_AnotherReturnsWithoutSuspending_Then_ItsWriteWaitsForTheFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "AB"));
            var b = Start(log, "B");
            mounted.DrainTransitionsForTest();

            // Act
            log.Transition("A").Invoke(() =>
            {
                log.Setter<int>("A").Invoke(1);
                return VelvetTask.CompletedTask;
            });
            VelvetMainThread.RunHandoffs();
            mounted.DrainTransitionsForTest();
            End(log, mounted, "B", b);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:B=True,0,base0 commit:A=True,0,base0 end:B commit:A=False,1,base1 commit:B=False,0,base0"));
        }

        [Test]
        public void Given_TwoActionsInFlight_When_TheComponentThatStartedOneUnmounts_Then_TheOthersFlagStaysLitUntilBothEnd()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "AB"));
            var a = Start(log, "A");
            var b = Start(log, "B");
            mounted.DrainTransitionsForTest();

            // Act
            log.Setter<string>("shown").Invoke("B");
            mounted.DrainTransitionsForTest();
            End(log, mounted, "B", b);
            End(log, mounted, "A", a);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:A=True,0,base0 commit:B=True,0,base0 end:B end:A commit:B=False,0,base0"));
        }

        [Test]
        public void Given_AnActionInFlight_When_TheOnlyComponentAnotherTransitionWroteUnmounts_Then_ThatTransitionsFlagStaysLitUntilTheActionEnds()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "ABC"));
            var a = Start(log, "A");
            log.Transition("B").Invoke(() => log.Setter<int>("C").Invoke(1));
            mounted.DrainTransitionsForTest();

            // Act
            log.Setter<string>("shown").Invoke("AB");
            mounted.DrainTransitionsForTest();
            End(log, mounted, "A", a);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:A=True,0,base0 commit:B=True,0,base0 end:A commit:A=False,0,base0 commit:B=False,0,base0"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "Boundary")]
        private static VNode Bounded(string name)
        {
            Hooks.UseFallback(static _ => V.Div());
            return V.Component(Cell, name, key: name);
        }

        [Test]
        public void Given_TwoActionsInFlight_When_TheFirstFails_Then_ItsErrorIsCaughtWithTheEndOfTheLast()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Fragment(children: new VNode[]
            {
                V.Component(Bounded, "A", key: "a"),
                V.Component(Bounded, "B", key: "b"),
            }));
            var a = Start(log, "A", afterwards: static () => throw new InvalidOperationException("boom"));
            var b = Start(log, "B");
            mounted.DrainTransitionsForTest();

            // Act
            End(log, mounted, "A", a);
            End(log, mounted, "B", b);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:A=True,0,base0 commit:B=True,0,base0 end:A end:B caught:Boundary:boom commit:B=False,0,base0"));
        }

        [Component]
        private static VNode Defers()
        {
            var pending = EventLog.UseTransition("D");
            var (urgent, _) = EventLog.UseState("U", 0);
            var (written, _) = EventLog.UseState("W", 0);
            var (optimistic, add) = Hooks.UseOptimistic<string, string>("", static (_, action) => action);
            s_add["D"] = add;
            EventLog.UseCommit("D", string.Join(",", pending, urgent, Hooks.UseDeferredValue(urgent), written, optimistic));
            return V.Div();
        }

        [Test]
        public void Given_AnActionInFlightAndATransitionThatWaitsForIt_When_AValueTheComponentDefersChanges_Then_TheDeferredRenderCommitsWithoutTheTransition()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Fragment(children: new VNode[]
            {
                V.Component(Cell, "A", key: "a"),
                V.Component(Defers, key: "d"),
            }));
            var a = Start(log, "A");
            log.Transition("D").Invoke(() =>
            {
                s_add["D"]("y");
                log.Setter<int>("W").Invoke(1);
            });
            mounted.DrainTransitionsForTest();
            log.Clear();

            // Act
            log.Setter<int>("U").Invoke(1);
            mounted.DrainTransitionsForTest();
            End(log, mounted, "A", a);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:D=True,1,0,0,y commit:D=True,1,1,0,y end:A commit:A=False,0,base0 commit:D=False,1,1,1,"));
        }

        [Component]
        private static VNode RunsAnEffectEachCommit(string name)
        {
            var log = EventLog.UseLog();
            var pending = EventLog.UseTransition(name);
            var (value, _) = EventLog.UseState(name, 0);
            Hooks.UseLayoutEffect(() =>
            {
                log.Add("run:" + name + "=" + pending + "," + value);
                return (Action)null;
            });
            return V.Div();
        }

        [Test]
        public void Given_ATransitionQueuedBeforeAnActionStarted_When_TheTransitionsAreDrained_Then_ItsComponentsRenderOnlyOnceTheActionEnds()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Fragment(children: new VNode[]
            {
                V.Component(RunsAnEffectEachCommit, "A", key: "a"),
                V.Component(RunsAnEffectEachCommit, "B", key: "b"),
                V.Component(RunsAnEffectEachCommit, "C", key: "c"),
            }));
            log.Transition("B").Invoke(() =>
            {
                log.Setter<int>("B").Invoke(1);
                log.Setter<int>("C").Invoke(1);
            });

            // Act
            var a = Start(log, "A");
            mounted.DrainTransitionsForTest();
            End(log, mounted, "A", a);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "run:A=True,0 run:B=True,0 end:A run:A=False,0 run:B=False,1 run:C=False,1"));
        }

        [Test]
        public void Given_AnActionThatWroteAndAddedAnOptimisticEntryBeforeSuspending_When_ItEnds_Then_TheWriteReplacesTheEntry()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "A"));
            var a = Start(log, "A", () =>
            {
                s_add["A"]("x");
                log.Setter<int>("A").Invoke(1);
            });
            mounted.DrainTransitionsForTest();

            // Act
            End(log, mounted, "A", a);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:A=True,0,base0+x end:A commit:A=False,1,base1"));
        }

        [Test]
        public void Given_TwoActionsInFlightThatEachAddedAnOptimisticEntry_When_TheyEnd_Then_EntriesAndFlagsStayUntilTheLast()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "AB"));
            var a = Start(log, "A", () => s_add["A"]("x"),
                () => log.Transition("A").Invoke(() => log.Setter<int>("A").Invoke(1)));
            var b = Start(log, "B", () => s_add["B"]("y"));
            mounted.DrainTransitionsForTest();

            // Act
            End(log, mounted, "A", a);
            End(log, mounted, "B", b);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:A=True,0,base0+x commit:B=True,0,base0+y end:A end:B commit:A=False,1,base1 commit:B=False,0,base0"));
        }

        [Test]
        public void Given_AnEntryAnActionAddedAfterItsAwait_When_AnotherStartsBeforeTheWriteOfTheFirstRenders_Then_TheEntryStaysWithTheWriteHeld()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "AB"));
            var resumed = new VelvetTaskCompletionSource();
            var gate = new VelvetTaskCompletionSource();
            log.Transition("A").Invoke(async () =>
            {
                await resumed.Task.Bounded();
                s_add["A"]("late");
                await gate.Task.Bounded();
                log.Transition("A").Invoke(() => log.Setter<int>("A").Invoke(1));
            });
            mounted.DrainTransitionsForTest();
            resumed.TrySetResult();
            mounted.DrainTransitionsForTest();

            // Act
            log.Add("end:A");
            gate.TrySetResult();
            var b = Start(log, "B");
            mounted.DrainTransitionsForTest();
            End(log, mounted, "B", b);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:A=True,0,base0 commit:A=True,0,base0+late end:A commit:B=True,0,base0 end:B "
                + "commit:A=False,1,base1 commit:B=False,0,base0"));
        }

        [Test]
        public void Given_AnActionThatEndedWithAWrite_When_AnotherStartsBeforeTheWriteRenders_Then_NothingItReleasedRendersUntilTheOtherEnds()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Fragment(children: new VNode[]
            {
                V.Component(RunsAnEffectEachCommit, "A", key: "a"),
                V.Component(RunsAnEffectEachCommit, "B", key: "b"),
                V.Component(RunsAnEffectEachCommit, "C", key: "c"),
            }));
            var a = Start(log, "A", afterwards: () => log.Transition("A").Invoke(() => log.Setter<int>("C").Invoke(1)));
            mounted.DrainTransitionsForTest();

            // Act
            log.Add("end:A");
            a.TrySetResult();
            var b = Start(log, "B");
            mounted.DrainTransitionsForTest();
            End(log, mounted, "B", b);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "run:A=True,0 end:A run:B=True,0 end:B run:A=False,0 run:B=False,0 run:C=False,1"));
        }

        [Component]
        private static VNode DerivesFromADeferredValue()
        {
            var (urgent, _) = EventLog.UseState("U", 0);
            var deferred = Hooks.UseDeferredValue(urgent);
            var (previous, setPrevious) = Hooks.UseState(0);
            var (changes, setChanges) = Hooks.UseState(0);
            if (previous != deferred)
            {
                setPrevious.Invoke(deferred);
                setChanges.Invoke(changes + 1);
            }
            EventLog.UseCommit("D", urgent + "," + deferred + "," + previous + "," + changes);
            return V.Div();
        }

        // GREEN_ON_BASE(characterization): no action holds a transition's updates on the base. HookSetterFactory.Dispatch
        // queueing an update made in the render phase on the lane that renders reddens it.
        [Test]
        public void Given_AnActionInFlight_When_ADeferredRenderSetsStateAsItRenders_Then_ThatRenderCommitsTheState()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Fragment(children: new VNode[]
            {
                V.Component(Cell, "A", key: "a"),
                V.Component(DerivesFromADeferredValue, key: "d"),
            }));
            Start(log, "A");
            mounted.DrainTransitionsForTest();
            log.Clear();

            // Act
            log.Setter<int>("U").Invoke(1);
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:D=1,0,0,0 commit:D=1,1,1,1"));
        }

        [Component]
        private static VNode ReadsWhatItsStateNames(Func<VelvetTask<int>> read)
        {
            EventLog.UseTransition("W");
            var (written, _) = EventLog.UseState("W", 0);
            var (urgent, _) = EventLog.UseState("U", 0);
            var deferred = Hooks.UseDeferredValue(urgent);
            var (previous, setPrevious) = Hooks.UseState(0);
            if (written > previous) setPrevious.Invoke(written);
            EventLog.UseCommit("W", written + "," + previous + "," + deferred);
            Hooks.Use(() => written == 0 ? VelvetTask.FromResult(0) : read(), written);
            return V.Div();
        }

        [Test]
        public void Given_ATransitionGivenUpAfterItSetStateAsItRendered_When_ADeferredRenderFollowsDuringAnAction_Then_ItShowsNoneOfThatState()
        {
            // Arrange
            var log = new EventLog();
            var read = new VelvetTaskCompletionSource<int>();
            Func<VelvetTask<int>> reads = () => read.Task;
            using var mounted = Mount(log, V.Fragment(children: new VNode[]
            {
                V.Component(Cell, "A", key: "a"),
                V.Suspense(V.Div(), new VNode[] { V.Component(ReadsWhatItsStateNames, reads, key: "w") }, key: "s"),
            }));
            log.Transition("W").Invoke(() => log.Setter<int>("W").Invoke(1));
            mounted.DrainTransitionsForTest();
            Start(log, "A");
            mounted.DrainTransitionsForTest();
            log.Clear();

            // Act
            log.Setter<int>("U").Invoke(1);
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("commit:W=0,0,1"));
        }

        [Component]
        private static VNode TwoStarters()
        {
            var first = EventLog.UseTransition("A");
            var second = EventLog.UseTransition("B");
            var (value, _) = EventLog.UseState("V", 0);
            EventLog.UseCommit("T", first + "," + second + "," + value);
            return V.Div();
        }

        [Test]
        public void Given_AnActionInFlightThatWroteNothing_When_AnotherStarterOfTheComponentWrites_Then_BothFlagsClearWithTheWriteAsTheActionEnds()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(TwoStarters));
            var a = Start(log, "A");
            mounted.DrainTransitionsForTest();

            // Act
            log.Transition("B").Invoke(() => log.Setter<int>("V").Invoke(1));
            mounted.DrainTransitionsForTest();
            End(log, mounted, "A", a);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:T=True,False,0 commit:T=True,True,0 end:A commit:T=False,False,1"));
        }

        [Test]
        public void Given_TwoActionsOfOneComponentInFlight_When_TheFirstWritesAfterItsAwaitAndEnds_Then_TheWriteCommitsWithBothFlagsLitUntilTheOtherEnds()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(TwoStarters));
            var a = Start(log, "A", afterwards: () => log.Setter<int>("V").Invoke(1));
            var b = Start(log, "B");
            mounted.DrainTransitionsForTest();

            // Act
            End(log, mounted, "A", a);
            End(log, mounted, "B", b);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:T=True,True,0 end:A commit:T=True,True,1 end:B commit:T=False,False,1"));
        }

        [Test]
        public void Given_AnActionInFlight_When_AnotherStartersCallbackEndsIt_Then_BothFlagsClearInOneCommit()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(TwoStarters));
            var a = Start(log, "A");
            mounted.DrainTransitionsForTest();

            // Act
            log.Transition("B").Invoke(() => a.TrySetResult());
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo(
                "commit:T=True,False,0 commit:T=True,True,0 commit:T=False,False,0"));
        }

        [Component]
        private static VNode Holder()
        {
            var (value, _) = EventLog.UseState("P", 0);
            return V.Component(Starts, value, key: "starts");
        }

        [Component]
        private static VNode Starts(int value)
        {
            var pending = EventLog.UseTransition("S");
            EventLog.UseRender("S", pending + "," + value);
            return V.Div();
        }

        [Test]
        public void Given_AnActionThatWroteTheParentBeforeSuspending_When_ItEnds_Then_TheChildThatStartedItRendersOnce()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Holder));
            var gate = Start(log, "S", () => log.Setter<int>("P").Invoke(1));
            mounted.DrainTransitionsForTest();

            // Act
            End(log, mounted, "S", gate);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("render:S=True,0 end:S render:S=False,1"));
        }

        [Test]
        public void Given_AnActionThatWritesTheParentOnBothSidesOfItsAwait_When_ItEnds_Then_TheLaterWriteCommitsAheadOfTheFlag()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Holder));
            var gate = Start(log, "S", () => log.Setter<int>("P").Invoke(1), () => log.Setter<int>("P").Invoke(2));
            mounted.DrainTransitionsForTest();

            // Act
            End(log, mounted, "S", gate);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("render:S=True,0 end:S render:S=True,2 render:S=False,2"));
        }

        [Test]
        public void Given_AComponentWaitingForAnActionThatNeverEnds_When_ItUnmounts_Then_NothingKeepsItWaiting()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(Cells, "AB"));
            Start(log, "A", () => log.Setter<int>("B").Invoke(1));
            mounted.DrainTransitionsForTest();
            var waitedBefore = Waiting();

            // Act
            log.Setter<string>("shown").Invoke("A");
            mounted.DrainTransitionsForTest();

            // Assert — one that waited for nothing beforehand reads as a count no list has
            Assert.That(waitedBefore == 1 ? Waiting() : -1, Is.EqualTo(0));
        }

        private static int Waiting()
            => typeof(FiberWorkLoop).GetField("s_waitingForActions", BindingFlags.Static | BindingFlags.NonPublic)
                ?.GetValue(null) is ICollection waiting ? waiting.Count : -1;

        [Component]
        private static VNode StartsFromItsLayoutEffect()
        {
            var log = EventLog.UseLog();
            var (pending, start) = Hooks.UseTransition();
            Hooks.UseLayoutEffect(() =>
            {
                log.Add("run:" + pending);
                if (s_starts++ < 4) start.Invoke(static () => { });
                return (Action)null;
            });
            return V.Div();
        }

        [Test]
        public void Given_ALayoutEffectWithoutDependenciesThatStartsAnEmptyTransition_When_TheFlagItLightsIsOnScreen_Then_NoRenderShowsItLitAgain()
        {
            // Arrange
            var log = new EventLog();

            // Act
            using var mounted = _renderer.Mount(log.Provide(V.Component(StartsFromItsLayoutEffect)));
            mounted.DrainTransitionsForTest();
            mounted.DrainTransitionsForTest();
            mounted.DrainTransitionsForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("run:False run:True run:False run:True run:False"));
        }
    }
}
