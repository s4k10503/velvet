using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the props-bail memoization contract of a child <c>[Component]</c> under a re-rendering parent.
    /// <list type="bullet">
    /// <item>The <c>Memoize</c> flag is an opt-in gate: a <c>[Component(Memoize = true)]</c> child bails its
    /// re-render when its props are shallow-equal to the committed ones, under the shallow per-member rule
    /// <see cref="ComponentAttribute.Memoize"/> states.</item>
    /// <item>A plain (non-memo) <c>[Component]</c> child re-renders whenever its parent re-renders, even when
    /// the props are shallow-equal — the bail is opt-in, not the default.</item>
    /// <item>A memoized child re-renders when any prop is no longer shallow-equal to the committed value.</item>
    /// <item>Distinct props instances carrying equal members are shallow-equal, so the bail keys on member
    /// values rather than instance identity.</item>
    /// <item><c>V.Memo(body, props, areEqual)</c> overrides the default comparison with a custom predicate:
    /// the child bails while the predicate returns true and re-renders when it returns false.</item>
    /// <item>A bailed child keeps its committed output (the new props are not adopted) until a re-render
    /// actually occurs.</item>
    /// <item>The forwarded ref is part of a memoized forwardRef component's identity, not its props: when the
    /// parent passes a DIFFERENT <see cref="Ref{T}"/> instance with equal props, the child must still re-run
    /// <see cref="Hooks.UseImperativeHandle"/> so the new ref receives the handle — otherwise the props-bail
    /// would swallow the ref change and the new ref would never be populated.</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// Uses the <c>[Component] static VNode</c> + <c>V.Mount</c> + static-field exposure pattern. The parent
    /// owns a tick counter incremented by <c>s_parentSetTick</c>, and the child props are derived from the
    /// current tick via <c>s_childProps</c>, so a test controls exactly whether the child props change between
    /// renders. Per-fixture static fields are reset together in <see cref="SetUp"/>.
    /// </remarks>
    [TestFixture]
    internal sealed class ComponentMemoPropsBailTests
    {
        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_memoChildRenderCount = 0;
            s_plainChildRenderCount = 0;
            s_parentSetTick = null;
            s_childProps = null;
            s_useAreEqual = false;
            s_compareOnlyId = false;
            s_usePlainChild = false;
            s_refA = new Ref<IHandle>();
            s_refB = new Ref<IHandle>();
            s_setUseB = default;
            s_hostSetTick = default;
            s_ownSetTick = default;
            s_hostChild = null;
            s_read = new VelvetTaskCompletionSource<int>();
        }

        [Test]
        public void Given_MemoizedChild_When_PropsShallowEqualAcrossParentReRender_Then_ChildDoesNotReRender()
        {
            // Arrange — child props are constant regardless of the parent tick
            s_childProps = _ => new ChildProps("a", 1);
            using var mounted = V.Mount(_root, V.Component(ParentRender, key: "parent"));
            Assume.That(s_memoChildRenderCount, Is.EqualTo(1), "Precondition: mount rendered the child once");

            // Act
            s_parentSetTick(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_memoChildRenderCount, Is.EqualTo(1),
                "[Component(Memoize = true)] with shallow-equal props bails the child re-render");
        }

        [Test]
        public void Given_PlainChild_When_PropsShallowEqualAcrossParentReRender_Then_ChildReRenders()
        {
            // Arrange — a plain [Component] child with constant props (no Memoize opt-in)
            s_usePlainChild = true;
            s_childProps = _ => new ChildProps("a", 1);
            using var mounted = V.Mount(_root, V.Component(ParentRender, key: "parent"));
            Assume.That(s_plainChildRenderCount, Is.EqualTo(1), "Precondition: mount rendered the child once");

            // Act
            s_parentSetTick(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_plainChildRenderCount, Is.EqualTo(2),
                "A non-memo child re-renders on every parent re-render despite shallow-equal props");
        }

        [Test]
        public void Given_MemoizedChild_When_APropChanges_Then_ChildReRenders()
        {
            // Arrange — the child's Value tracks the parent tick, so each parent re-render changes a prop
            s_childProps = tick => new ChildProps("a", tick);
            using var mounted = V.Mount(_root, V.Component(ParentRender, key: "parent"));
            Assume.That(s_memoChildRenderCount, Is.EqualTo(1), "Precondition: mount rendered the child once");

            // Act
            s_parentSetTick(5);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_memoChildRenderCount, Is.EqualTo(2),
                "A changed prop (Value 0 -> 5) is not shallow-equal, so the memoized child re-renders");
        }

        [Test]
        public void Given_MemoizedChild_When_FreshPropsInstanceHasEqualMembers_Then_ChildDoesNotReRender()
        {
            // Arrange — a fresh props instance every render with identical member values
            s_childProps = _ => new ChildProps("a", 1);
            using var mounted = V.Mount(_root, V.Component(ParentRender, key: "parent"));
            Assume.That(s_memoChildRenderCount, Is.EqualTo(1), "Precondition: mount rendered the child once");

            // Act
            s_parentSetTick(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_memoChildRenderCount, Is.EqualTo(1),
                "Distinct props instances with equal members are shallow-equal, so the bail keys on member values");
        }

        [Test]
        public void Given_AreEqualComparesIdOnly_When_OnlyValueChanges_Then_ChildDoesNotReRender()
        {
            // Arrange — areEqual compares only Id; Value changes every render but Id stays constant
            s_useAreEqual = true;
            s_compareOnlyId = true;
            s_childProps = tick => new ChildProps("a", tick);
            using var mounted = V.Mount(_root, V.Component(ParentRender, key: "parent"));
            Assume.That(s_memoChildRenderCount, Is.EqualTo(1), "Precondition: mount rendered the child once");

            // Act
            s_parentSetTick(9);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_memoChildRenderCount, Is.EqualTo(1),
                "areEqual(Id only) returns true while Id is unchanged, so the child bails despite a Value change");
        }

        [Test]
        public void Given_AreEqualComparesIdOnly_When_OnlyValueChanges_Then_BailedChildKeepsCommittedOutput()
        {
            // Arrange — same custom comparator scenario; assert on the committed UI rather than the render count
            s_useAreEqual = true;
            s_compareOnlyId = true;
            s_childProps = tick => new ChildProps("a", tick);
            using var mounted = V.Mount(_root, V.Component(ParentRender, key: "parent"));
            Assume.That(_root.Q<Label>(name: "child")?.text, Is.EqualTo("a:0"),
                "Precondition: the mount committed the initial child output");

            // Act
            s_parentSetTick(9);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(_root.Q<Label>(name: "child")?.text, Is.EqualTo("a:0"),
                "A bailed child keeps its committed output because the new props were not adopted");
        }

        // The outer boundary holds Host, whose render reaches the comparison.
        [Test]
        public void Given_AreEqualThatThrows_When_TheParentReRenders_Then_TheNearestBoundaryShowsItsFallback()
        {
            // Arrange
            s_hostChild = tick => V.ErrorBoundary(_ => V.Label(name: "caught", text: "inner"),
                new VNode[] { V.Component(ThrowingComparisonHost, new ChildProps("a", tick)) });
            using var mounted = V.Mount(_root,
                V.ErrorBoundary(_ => V.Label(name: "caught", text: "outer"), new VNode[] { V.Component(Host) }),
                new MountOptions { OnCaughtError = (_, _) => { } });

            // Act
            s_hostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(_root.Q<Label>(name: "caught")?.text, Is.EqualTo("inner"));
        }

        [Test]
        public void Given_AreEqualThatThrows_When_ABoundaryCatchesIt_Then_TheComponentStackStartsAtTheParent()
        {
            // Arrange
            string stack = null;
            s_hostChild = tick => V.ErrorBoundary(_ => V.Label(text: "fallback"),
                new VNode[] { V.Component(ThrowingComparisonHost, new ChildProps("a", tick)) });
            using var mounted = V.Mount(_root, V.Component(Host),
                new MountOptions { OnCaughtError = (_, info) => stack ??= info.ComponentStack });

            // Act
            s_hostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(stack?.Split('\n')[0], Does.EndWith(nameof(ThrowingComparisonHost)));
        }

        [TestCase(false, TestName = "Given_AreEqualAnsweredTrue_When_TheChildThenUpdatesItself_Then_ItRendersWithThePropsItLastRenderedWith")]
        [TestCase(true, TestName = "Given_AreEqualAnsweringTrue_When_TheChildUpdatesWithItsParent_Then_ItRendersWithThePropsItLastRenderedWith")]
        public void Given_AreEqualAnsweringTrue_When_TheChildUpdatesItself_Then_ItRendersWithThePropsItLastRenderedWith(
            bool withItsParent)
        {
            // Arrange
            s_hostChild = tick => V.Memo(OwnTickChild, new ChildProps("a", tick), (_, _) => true);
            using var mounted = V.Mount(_root, V.Component(Host));

            // Act
            s_hostSetTick.Invoke(1);
            if (!withItsParent) mounted.FlushStateForTest();
            s_ownSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(_root.Q<Label>(name: "child")?.text, Is.EqualTo("a:0 own:1"));
        }

        [Test]
        public void Given_PropsOfAnotherType_When_AreEqualCannotTakeThePreviousOnes_Then_TheChildRendersTheNewOnes()
        {
            // Arrange
            s_hostChild = tick => tick == 0
                ? V.Memo<ChildProps>(AnyPropsChild, new ChildProps("a", 0), (_, _) => true)
                : V.Memo<OtherProps>(AnyPropsChild, new OtherProps("b"), (_, _) => true);
            using var mounted = V.Mount(_root, V.Component(Host));

            // Act
            s_hostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(_root.Q<Label>(name: "child")?.text, Is.EqualTo(nameof(OtherProps)));
        }

        // GREEN_ON_BASE(characterization): the base gives the component each new node's body, whatever the comparison answers.
        // Asking areEqual about props of a component with HasCommitted unset reddens every row.
        [TestCase(NeverShown.ItsOwnReadUnderASuspense, TestName = "Given_AMountItsOwnReadSuspended_When_TheParentPassesPropsAreEqualTakesAsEqual_Then_ItShowsTheNewOnes")]
        [TestCase(NeverShown.ASiblingsReadUnderASuspense, TestName = "Given_AMountASiblingsReadSuspended_When_TheParentPassesPropsAreEqualTakesAsEqual_Then_ItShowsTheNewOnes")]
        [TestCase(NeverShown.ItsOwnReadUnderNoSuspense, TestName = "Given_AMountSuspendedUnderNoSuspense_When_TheParentPassesPropsAreEqualTakesAsEqual_Then_ItShowsTheNewOnes")]
        [TestCase(NeverShown.ItsOwnReadInAnErrorFallback, TestName = "Given_AMountSuspendedInAnErrorFallback_When_TheParentPassesPropsAreEqualTakesAsEqual_Then_ItShowsTheNewOnes")]
        public void Given_AMemoNeverShown_When_TheParentPassesPropsAreEqualTakesAsEqual_Then_ItShowsTheNewOnes(NeverShown shape)
        {
            // Arrange
            if (shape == NeverShown.ItsOwnReadUnderNoSuspense)
            {
                LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            }
            s_hostChild = tick => NeverShownMemo(shape, new ChildProps("a", tick), (a, b) => a.Id == b.Id);
            using var mounted = V.Mount(_root, V.Component(Host),
                new MountOptions { OnCaughtError = (_, _) => { } });

            // Act
            s_hostSetTick.Invoke(1);
            mounted.FlushStateForTest();
            s_read.TrySetResult(0);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(_root.Q<Label>(name: "child")?.text, Is.EqualTo("a:1"));
        }

        [Test]
        public void Given_AMemoNeverShown_When_TheParentPassesNewProps_Then_AreEqualIsNotAsked()
        {
            // Arrange
            var asked = 0;
            s_hostChild = tick => NeverShownMemo(NeverShown.ASiblingsReadUnderASuspense, new ChildProps("a", tick), (_, _) =>
            {
                asked++;
                return false;
            });
            using var mounted = V.Mount(_root, V.Component(Host));

            // Act
            s_hostSetTick.Invoke(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(asked, Is.EqualTo(0));
        }

        [Test]
        public void Given_AreEqualComparesIdOnly_When_IdChanges_Then_ChildReRenders()
        {
            // Arrange — areEqual compares only Id; Id changes on the next render
            s_useAreEqual = true;
            s_compareOnlyId = true;
            s_childProps = tick => new ChildProps(tick == 0 ? "a" : "b", 1);
            using var mounted = V.Mount(_root, V.Component(ParentRender, key: "parent"));
            Assume.That(s_memoChildRenderCount, Is.EqualTo(1), "Precondition: mount rendered the child once");

            // Act
            s_parentSetTick(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(s_memoChildRenderCount, Is.EqualTo(2),
                "areEqual(Id only) returns false when Id changes (a -> b), so the child re-renders");
        }

        [Test]
        public void Given_AMemoizedForwardRefChild_When_TheParentPassesADifferentRefWithEqualProps_Then_TheNewRefIsPopulated()
        {
            // Arrange — a memoized forwardRef child whose handle landed in ref A.
            using var mounted = V.Mount(_root, V.Component(MemoRefParent, key: "memo-ref"));
            Assume.That(s_refA.Current, Is.Not.Null, "Precondition: the child's handle populated ref A on mount");
            Assume.That(s_refB.Current, Is.Null, "Precondition: ref B is empty before the swap");

            // Act — the parent re-renders passing a DIFFERENT ref instance (ref B); props are unchanged (null).
            _root.Q<Button>("swap-ref").SimulateClick();
            mounted.FlushStateForTest();

            // Assert — the ref change re-runs the imperative handle, so the new ref receives the handle.
            Assert.That(s_refB.Current, Is.Not.Null,
                "A changed forwarded ref must re-run UseImperativeHandle even when the memoized props bail.");
        }

        #region Parent / child components

        private static int s_memoChildRenderCount;
        private static int s_plainChildRenderCount;
        private static Action<int> s_parentSetTick;
        private static Func<int, ChildProps> s_childProps;
        private static bool s_useAreEqual;
        private static bool s_compareOnlyId;
        private static bool s_usePlainChild;

        private sealed record ChildProps(string Id, int Value);

        // Opt-in memoized child: bails its re-render on shallow-equal props.
        [Component(Memoize = true)]
        private static VNode MemoChildRender(ChildProps p)
        {
            s_memoChildRenderCount++;
            return V.Label(name: "child", text: $"{p.Id}:{p.Value}");
        }

        // Plain child: no Memoize opt-in, so it re-renders whenever the parent re-renders.
        [Component]
        private static VNode PlainChildRender(ChildProps p)
        {
            s_plainChildRenderCount++;
            return V.Label(name: "child", text: $"{p.Id}:{p.Value}");
        }

        // Parent owns a tick counter that increments on every setter call (forcing a parent re-render).
        [Component]
        private static VNode ParentRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_parentSetTick = setTick;
            var props = s_childProps(tick);
            if (s_useAreEqual)
            {
                Func<ChildProps, ChildProps, bool> areEqual = s_compareOnlyId
                    ? (a, b) => a.Id == b.Id
                    : (a, b) => a == b;
                return V.Memo(MemoChildRender, props, areEqual, key: "child");
            }
            return s_usePlainChild
                ? V.Component(PlainChildRender, props, key: "child")
                : V.Component(MemoChildRender, props, key: "child");
        }

        #endregion

        #region Hosts of a V.Memo

        private sealed record OtherProps(string Name);

        private static StateUpdater<int> s_hostSetTick;
        private static StateUpdater<int> s_ownSetTick;
        private static Func<int, VNode> s_hostChild;

        // Built without the compiler, whose cache would hand s_hostChild's last node back.
        [Component(Compiler = false)]
        private static VNode Host()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_hostSetTick = setTick;
            return V.Div(children: new[] { s_hostChild(tick) });
        }

        [Component(Compiler = false)]
        private static VNode ThrowingComparisonHost(ChildProps p)
            => V.Memo(PlainChildRender, p, (_, _) => throw new InvalidOperationException("comparison"));

        [Component(Compiler = false)]
        private static VNode OwnTickChild(ChildProps p)
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_ownSetTick = setOwn;
            return V.Label(name: "child", text: $"{p.Id}:{p.Value} own:{own}");
        }

        internal enum NeverShown
        {
            ItsOwnReadUnderASuspense,
            ASiblingsReadUnderASuspense,
            ItsOwnReadUnderNoSuspense,
            ItsOwnReadInAnErrorFallback,
        }

        private static VelvetTaskCompletionSource<int> s_read;

        private static VNode NeverShownMemo(NeverShown shape, ChildProps props, Func<ChildProps, ChildProps, bool> areEqual)
            => shape switch
            {
                NeverShown.ItsOwnReadUnderASuspense => Suspended(V.Memo(ReadingChild, props, areEqual, key: "row")),
                NeverShown.ASiblingsReadUnderASuspense
                    => Suspended(V.Memo(PlainChildRender, props, areEqual, key: "row"), V.Component(Reader, key: "reader")),
                NeverShown.ItsOwnReadUnderNoSuspense => V.Memo(ReadingChild, props, areEqual, key: "row"),
                _ => Suspended(V.ErrorBoundary(
                    _ => V.Memo(ReadingChild, props, areEqual, key: "row"), new VNode[] { V.Component(Thrower) })),
            };

        private static VNode Suspended(params VNode[] children)
            => V.Suspense(fallback: V.Label(text: "loading"), children: children);

        [Component(Compiler = false)]
        private static VNode ReadingChild(ChildProps p)
        {
            Hooks.Use(() => s_read.Task, "read");
            return V.Label(name: "child", text: $"{p.Id}:{p.Value}");
        }

        [Component(Compiler = false)]
        private static VNode Reader()
        {
            Hooks.Use(() => s_read.Task, "read");
            return V.Label(text: "read");
        }

        [Component(Compiler = false)]
        private static VNode Thrower() => throw new InvalidOperationException("thrown");

        [Component(Compiler = false)]
        private static VNode AnyPropsChild(object props) => V.Label(name: "child", text: props.GetType().Name);

        #endregion

        #region Memoized forwardRef identity

        private interface IHandle { }

        private sealed class Handle : IHandle { }

        private static Ref<IHandle> s_refA;
        private static Ref<IHandle> s_refB;
        private static StateUpdater<bool> s_setUseB;

        // Memoized so a parent re-render with equal (null) props bails its body — the ref change must override that.
        [Component(Memoize = true)]
        private static VNode MemoHandleChild()
        {
            var handleRef = Hooks.ForwardedRef<IHandle>();
            Hooks.UseImperativeHandle(handleRef, () => new Handle(), System.Array.Empty<object>());
            return V.Label(text: "child");
        }

        [Component]
        private static VNode MemoRefParent()
        {
            var (useB, setUseB) = Hooks.UseState(false);
            s_setUseB = setUseB;
            var currentRef = useB ? s_refB : s_refA;
            return V.Div(children: new VNode[]
            {
                V.Button(name: "swap-ref", onClick: () => setUseB.Invoke(_ => true)),
                V.Component<IHandle>(MemoHandleChild, currentRef, key: "child"),
            });
        }

        #endregion
    }
}
