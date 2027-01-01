#nullable enable
using System;
using System.Linq;
using NUnit.Framework;
using Velvet.TestUtilities;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins where a commit's host writes land among its effects and refs, as one <see cref="EventLog"/> string per case,
    /// each the sequence react-reconciler 19.3.0 gives a host that logs the same calls for the same tree. Every case reads
    /// <see cref="HostConfig"/>'s writes and <see cref="HostRows"/>' inserts and removals.
    /// </summary>
    [TestFixture]
    internal sealed class HostWriteOrderEventLogTests
    {
        private EventLog _log = null!;

        [SetUp]
        public void SetUp() => _log = new EventLog();

        private TestRenderer Mount(Func<VNode> render)
        {
            var renderer = TestRenderer.Create(_log.Provide(V.Component(Root, render)),
                new MountOptions { OnCaughtError = static (_, _) => { } }, _log);
            renderer.Act();
            _log.Clear();
            return renderer;
        }

        // Without the creates, which belong to the render: a host here makes an element ahead of its children, and React's
        // behind them.
        private string Commit => string.Join(" ", _log.ToString().Split(' ').Where(static entry => !entry.StartsWith("host:create:")));

        private string Created => string.Join(" ", _log.ToString().Split(' ').Where(static entry => entry.StartsWith("host:create:")));

        private void Set<T>(TestRenderer renderer, string name, T value)
            => renderer.Act(() => _log.Setter<T>(name).Invoke(value));

        [Component(Compiler = false)]
        private static VNode Root(Func<VNode> render) => V.Div(name: "box", children: new[] { render() });

        private sealed record Named(string Name, VNode?[] Children);

        private static VNode Probe(string name, params VNode?[] children)
            => V.Component(ProbeRender, new Named(name, children), key: name);

        [Component(Compiler = false)]
        private static VNode ProbeRender(Named props)
        {
            EventLog.UseInsertionAndLayoutEffects(props.Name, Array.Empty<object>());
            return V.Div(name: props.Name, refCallback: EventLog.UseRefCallback<object>(props.Name), children: props.Children);
        }

        private static VNode Box(params VNode?[] children) => V.Div(name: "in", children: children);

        private static bool Shown(bool initially) => EventLog.UseState("Shown", initially).value;

        // GREEN_ON_BASE(characterization): the base places a mounted subtree behind the insertion effects in it as well.
        // Cut: FiberEffects.ReachTurn called where ChildListWrites.RecordTurnEnd records.
        [Test]
        public void Given_AMountedElement_When_ASubtreeMountsUnderIt_Then_ItIsAppendedBehindTheInsertionEffectsInItAndAheadOfEveryLayoutEffect()
        {
            // Arrange
            using var renderer = Mount(static () => V.Component(MountsASubtree));

            // Act
            Set(renderer, "Shown", true);

            // Assert
            Assert.That(Commit, Is.EqualTo("host:append:C ins:C host:append:P ins:P ref:C lay:C ref:P lay:P"));
        }

        [Component(Compiler = false)]
        private static VNode MountsASubtree() => Box(Shown(false) ? Probe("P", Probe("C")) : null);

        // GREEN_ON_BASE(characterization): the base writes the child's text ahead of the parent's effects as well.
        // Cut: ReconcileKeying.CanPatch that is false for elements.
        [Test]
        public void Given_AParentAndItsChildUpdatedInOneBatch_When_TheyCommit_Then_TheChildsTextIsWrittenAheadOfTheParentsLayoutEffect()
        {
            // Arrange
            using var renderer = Mount(static () => V.Component(KeyedOnItsState));

            // Act
            renderer.Act(() =>
            {
                _log.Setter<int>("Text").Invoke(1);
                _log.Setter<int>("Reader").Invoke(1);
            });

            // Assert
            Assert.That(Commit, Is.EqualTo("host:text:T=t1 ins-x:P ins:P lay-x:P lay:P"));
        }

        [Component(Compiler = false)]
        private static VNode KeyedOnItsState()
        {
            var (value, _) = EventLog.UseState("Reader", 0);
            EventLog.UseInsertionAndLayoutEffects("P", new object[] { value });
            return Box(V.Component(Text));
        }

        [Component(Compiler = false)]
        private static VNode Text() => V.Label(name: "T", text: "t" + EventLog.UseState("Text", 0).value);

        // GREEN_ON_BASE(characterization): the base removes the first ahead of the second's effects as well.
        // Cut: DeletionCommit.Order that removes a row ahead of its visit.
        [Test]
        public void Given_TwoSiblings_When_TheFirstIsRemovedAsTheSecondUpdates_Then_ItIsOutAheadOfEveryEffectOfTheSecond()
        {
            // Arrange
            using var renderer = Mount(static () => V.Component(DropsTheFirst));

            // Act
            Set(renderer, "Shown", false);

            // Assert
            Assert.That(Commit, Is.EqualTo("ins-x:A lay-x:A ref-x:A host:remove:A ins-x:B ins:B lay-x:B lay:B"));
        }

        [Component(Compiler = false)]
        private static VNode DropsTheFirst()
        {
            var shown = Shown(true);
            return Box(shown ? Probe("A") : null, V.Component(KeyedOn, shown, key: "B"));
        }

        [Component(Compiler = false)]
        private static VNode KeyedOn(bool value)
        {
            EventLog.UseInsertionAndLayoutEffects("B", new object[] { value });
            return V.Div(name: "B");
        }

        // GREEN_ON_BASE(characterization): the base removes the outermost element behind every cleanup in it as well.
        // Cut: DeletionCommit.Order that removes a row ahead of its visit.
        [Test]
        public void Given_AComponentHoldingOthers_When_ItIsDeleted_Then_ItsElementAloneIsRemovedBehindEveryCleanup()
        {
            // Arrange
            using var renderer = Mount(static () => V.Component(DropsASubtree));

            // Act
            Set(renderer, "Shown", false);

            // Assert
            Assert.That(Commit, Is.EqualTo("ins-x:P lay-x:P ref-x:P ins-x:C1 lay-x:C1 ref-x:C1 ins-x:C2 lay-x:C2 ref-x:C2 host:remove:P"));
        }

        [Component(Compiler = false)]
        private static VNode DropsASubtree() => Box(Shown(true) ? Probe("P", Probe("C1"), Probe("C2")) : null);

        // GREEN_ON_BASE(characterization): the base removes each element behind its own cleanups as well.
        // Cut: DeletionCommit.Order that removes a row ahead of its visit.
        [Test]
        public void Given_AComponentOfTwoElements_When_ItIsDeleted_Then_EachIsRemovedBehindItsOwnCleanups()
        {
            // Arrange
            using var renderer = Mount(static () => V.Component(DropsTwoRows));

            // Act
            Set(renderer, "Shown", false);

            // Assert
            Assert.That(Commit, Is.EqualTo("ins-x:T lay-x:T ins-x:R1 lay-x:R1 ref-x:R1 host:remove:R1 ins-x:R2 lay-x:R2 ref-x:R2 host:remove:R2"));
        }

        [Component(Compiler = false)]
        private static VNode DropsTwoRows() => Box(Shown(true) ? V.Component(TwoRows, key: "t") : null);

        [Component(Compiler = false)]
        private static VNode TwoRows()
        {
            EventLog.UseInsertionAndLayoutEffects("T", Array.Empty<object>());
            return V.Fragment(Probe("R1"), Probe("R2"));
        }

        // GREEN_ON_BASE(characterization): the base removes each row behind its cleanups and inserts last as well.
        // Cut: DeletionCommit.Order that removes a row ahead of its visit.
        [Test]
        public void Given_AKeyedList_When_TwoRowsLeaveAndOneArrivesAheadOfTheKept_Then_EachRemovalFollowsItsCleanupsAndTheInsertFollowsBoth()
        {
            // Arrange
            using var renderer = Mount(static () => V.Component(KeyedRows));

            // Act
            Set(renderer, "Keys", "xb");

            // Assert
            Assert.That(Commit, Is.EqualTo("ins-x:a lay-x:a ref-x:a host:remove:a ins-x:c lay-x:c ref-x:c host:remove:c "
                + "host:insert:x ins:x ref:x lay:x"));
        }

        [Component(Compiler = false)]
        private static VNode KeyedRows()
            => Box(EventLog.UseState("Keys", "abc").value.Select(static key => (VNode?)Probe(key.ToString())).ToArray());

        // GREEN_ON_BASE(characterization): the base removes the old element ahead of the insert as well.
        // Cut: DeletionCommit.Order that removes a row ahead of its visit.
        [Test]
        public void Given_AComponentAheadOfAnElement_When_ItsKeyChanges_Then_TheOldElementIsOutAheadOfTheNewOnesInsert()
        {
            // Arrange
            using var renderer = Mount(static () => V.Component(Rekeyed));

            // Act
            Set(renderer, "Key", "b");

            // Assert
            Assert.That(Commit, Is.EqualTo("ins-x:a lay-x:a ref-x:a host:remove:a host:insert:b ins:b ref:b lay:b"));
        }

        [Component(Compiler = false)]
        private static VNode Rekeyed() => Box(Probe(EventLog.UseState("Key", "a").value), V.Div(name: "after", key: "after"));

        // GREEN_ON_BASE(characterization): the base removes both elements ahead of the fallback as well.
        // Cut: DeletionCommit.Order that removes a row ahead of its visit.
        [Test]
        public void Given_ABoundaryOverTwoComponents_When_AnotherThrows_Then_BothElementsAreOutAheadOfTheFallbacksAppend()
        {
            // Arrange
            using var renderer = Mount(static () => Box(V.Component(Boundary)));

            // Act
            Set(renderer, "Fails", true);

            // Assert
            Assert.That(Commit, Is.EqualTo("ins-x:A lay-x:A ref-x:A host:remove:A ins-x:C lay-x:C ref-x:C host:remove:C "
                + "host:append:F ins:F ref:F lay:F"));
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode Boundary()
        {
            Hooks.UseFallback(static _ => Probe("F"));
            return V.Fragment(Probe("A"), Probe("C"), V.Component(Fails, key: "fails"));
        }

        [Component(Compiler = false)]
        private static VNode? Fails()
            => EventLog.UseState("Fails", false).value ? throw new InvalidOperationException("render") : null;

        private sealed class Gate
        {
            internal readonly VelvetTaskCompletionSource<int> Read = new();
        }

        [Test]
        public void Given_ShownChildrenOfASuspense_When_OneSuspends_Then_AllAreHiddenBehindTheirCleanupsAndAheadOfTheFallback()
        {
            // Arrange
            var gate = new Gate();
            using var renderer = Mount(() => V.Component(Suspends, new Suspending(gate, V.Div(name: "F"), Reader)));

            // Act
            Set(renderer, "Blocked", true);

            // Assert
            Assert.That(Commit, Is.EqualTo("lay-x:A ref-x:A lay-x:B ref-x:B host:hide:A host:hide:B host:hide:R host:append:F"));
        }

        // GREEN_ON_BASE(characterization): the base removes the fallback, writes the text and then shows as well.
        // Cut: FiberEffects.ReachTurn called where ChildListWrites.RecordTurnEnd records.
        [Test]
        public void Given_ChildrenHiddenBehindAFallback_When_TheReadSettles_Then_TheFallbackIsOutAheadOfTheTextAndTheTextAheadOfTheShow()
        {
            // Arrange
            var gate = new Gate();
            using var renderer = Mount(() => V.Component(Suspends, new Suspending(gate, Probe("F"), ReaderWithEffects)));
            Set(renderer, "Blocked", true);
            _log.Clear();

            // Act
            renderer.Act(() => gate.Read.TrySetResult(5));

            // Assert
            Assert.That(Commit, Is.EqualTo("ins-x:F lay-x:F ref-x:F host:remove:F host:text:R=r5 ins-x:R ins:R "
                + "host:unhide:A host:unhide:B host:unhide:R ref:A lay:A ref:B lay:B lay:R"));
        }

        private sealed record Suspending(Gate Gate, VNode Fallback, Func<Read, VNode> Reader);

        [Component(Compiler = false)]
        private static VNode Suspends(Suspending props)
        {
            var (blocked, _) = EventLog.UseState("Blocked", false);
            return Box(V.Suspense(fallback: props.Fallback, children: new[]
            {
                Probe("A"), Probe("B"), V.Component(props.Reader, new Read(props.Gate, blocked), key: "reader"),
            }));
        }

        private sealed record Read(Gate Gate, bool Blocked);

        [Component(Compiler = false)]
        private static VNode Reader(Read props) => V.Label(name: "R", text: "r" + UseTheRead(props));

        [Component(Compiler = false)]
        private static VNode ReaderWithEffects(Read props)
        {
            var value = UseTheRead(props);
            EventLog.UseInsertionAndLayoutEffects("R", new object[] { value });
            return V.Label(name: "R", text: "r" + value);
        }

        private static int UseTheRead(Read props)
            => Hooks.Use(() => props.Blocked ? props.Gate.Read.Task : VelvetTask.FromResult(0), props.Blocked);

        // What an identity term over a pooled element cannot tell, a patch from a discard and a rebuild, the creates do.
        // GREEN_ON_BASE(characterization): the base creates the retyped element alone as well.
        // Cut: ReconcileKeying.CanPatch that is false for elements.
        [Test]
        public void Given_TwoUnkeyedElements_When_TheFirstTakesAnotherType_Then_ItAloneIsCreated()
        {
            // Arrange
            using var renderer = Mount(static () => V.Component(RetypesTheFirst));

            // Act
            Set(renderer, "Shown", true);

            // Assert
            Assert.That(Created, Is.EqualTo("host:create:new"));
        }

        [Component(Compiler = false)]
        private static VNode RetypesTheFirst()
            => Shown(false)
                ? Box(V.Button(name: "new", text: "x"), V.Label(name: "kept", text: "b"))
                : Box(V.Div(name: "old"), V.Label(name: "kept", text: "a"));

        // GREEN_ON_BASE(characterization): the base creates the retyped element alone as well.
        // Cut: ReconcileKeying.CanPatch that is false for elements.
        [Test]
        public void Given_TwoKeyedElements_When_TheFirstTakesAnotherType_Then_ItAloneIsCreated()
        {
            // Arrange
            using var renderer = Mount(static () => V.Component(RetypesTheFirstKeyed));

            // Act
            Set(renderer, "Shown", true);

            // Assert
            Assert.That(Created, Is.EqualTo("host:create:new"));
        }

        [Component(Compiler = false)]
        private static VNode RetypesTheFirstKeyed()
            => Shown(false)
                ? Box(V.Button(name: "new", text: "x", key: "a"), V.Label(name: "kept", text: "b", key: "b"))
                : Box(V.Div(name: "old", key: "a"), V.Label(name: "kept", text: "a", key: "b"));

        // GREEN_ON_BASE(characterization): the base patches the element in place as well.
        // Cut: ReconcilerContext.SyncRefCallback without its return for the callback installed.
        [Test]
        public void Given_AnElementWithARef_When_ItsTextChanges_Then_ItIsWrittenWithNothingCreatedAndItsRefStays()
        {
            // Arrange
            using var renderer = Mount(static () => V.Component(TextUnderARef));

            // Act
            Set(renderer, "Text", 1);

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("host:text:T=t1"));
        }

        [Component(Compiler = false)]
        private static VNode TextUnderARef()
            => V.Label(name: "T", text: "t" + EventLog.UseState("Text", 0).value, refCallback: EventLog.UseRefCallback<object>("T"));
    }
}
