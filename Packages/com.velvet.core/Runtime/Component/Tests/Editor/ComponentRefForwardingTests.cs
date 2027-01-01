using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies parent-to-child ref forwarding via <c>componentRef:</c> together with
    /// <see cref="Hooks.UseImperativeHandle"/>.
    /// <list type="bullet">
    /// <item>A child that exposes a handle through <see cref="Hooks.UseImperativeHandle"/> populates the
    /// parent-forwarded ref synchronously by the time the mount returns, so the parent can invoke the
    /// handle immediately.</item>
    /// <item>The handle factory runs in the layout phase, after every child ref in the subtree has been
    /// attached, so a factory that reads a descendant element ref observes the already-attached element.</item>
    /// <item>A deps change on re-render re-invokes the factory, and the re-invoked factory still observes the
    /// attached child element ref.</item>
    /// <item>Unmounting the parent unmounts the child and null-clears the forwarded ref.</item>
    /// <item><see cref="Hooks.ForwardedRef{T}"/>, the retrieval side of <c>componentRef:</c>, returns null for
    /// every requested handle type when the parent forwards no ref; returns the exact ref instance when the
    /// forwarded ref's type matches the requested handle type; and returns null when the forwarded ref's type
    /// does not match (the retrieval is a typed cast, never a coercion).</item>
    /// </list>
    /// Also covers <see cref="Ref{T}"/> itself as a plain reference holder, independent of rendering: the type
    /// parameter accepts any <c>class</c> (not just <see cref="VisualElement"/>), a freshly constructed ref starts
    /// at <c>null</c>, <see cref="Ref{T}.SetElement"/> preserves instance identity, and the type-erased
    /// <see cref="IHookRefSetter"/> facade publishes/clears <see cref="Ref{T}.Current"/> without knowing the
    /// concrete type — this is how the core drives a ref during commit.
    /// </summary>
    /// <remarks>
    /// Uses the <c>[Component] static VNode</c> + <c>TestRenderer.Create</c> + static-field exposure pattern. Per-region
    /// static fields are reset together in <see cref="SetUp"/> via <c>Reset{Region}()</c> helpers; the deps-change
    /// region resets inside its own test because it tracks a call count that the test asserts from zero. The
    /// <see cref="Ref{T}"/> unit tests need no render and no <see cref="SetUp"/> participation.
    /// </remarks>
    [TestFixture]
    internal sealed class ComponentRefForwardingTests
    {
        [SetUp]
        public void SetUp()
        {
            ResetParent();
            ResetChildRefForwarding();
            ResetCapturing();
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ChildExposesHandle_When_Mounted_Then_ForwardedRefIsPopulated()
        {
            // Act
            using var mounted = TestRenderer.Create(V.Component(ParentRender, key: "parent"));

            // Assert
            Assert.That(s_parentChildHandleRef.Current, Is.Not.Null,
                "The forwarded ref holds the child's handle by the time Mount returns");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_ForwardedHandle_When_ParentInvokesIt_Then_HandleReceivesTheCall()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(ParentRender, key: "parent"));
            Assume.That(s_parentChildHandleRef.Current, Is.Not.Null, "Precondition: the handle is populated after mount");

            // Act
            s_parentChildHandleRef.Current.Focus();

            // Assert
            Assert.That(s_parentChildHandleRef.Current.FocusCallCount, Is.EqualTo(1),
                "Invoking the forwarded handle reaches the child's implementation");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_FactoryReadsDescendantElementRef_When_Mounted_Then_ObservesAttachedElement()
        {
            // Act
            using var mounted = TestRenderer.Create(V.Component(ChildRefForwardingParentRender, key: "parent"));

            // Assert
            Assert.That(s_observedChildElementAtFactory, Is.Not.Null,
                "The layout-phase factory runs after subtree refs are attached, so it observes the child element");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_FactoryReadsDescendantElementRef_When_Mounted_Then_ParentRefHoldsBuiltHandle()
        {
            // Act
            using var mounted = TestRenderer.Create(V.Component(ChildRefForwardingParentRender, key: "parent"));

            // Assert
            Assert.That(s_parentHandleRefForChildAttach.Current, Is.Not.Null,
                "The parent ref is populated with the handle that wraps the child element");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_DepsChangeOnReRender_When_Flushed_Then_FactoryReInvokes()
        {
            // Arrange
            ResetDepsChange();
            using var mounted = TestRenderer.Create(V.Component(DepsChangeParentRender, key: "parent"));
            Assume.That(s_depsChangeFactoryCallCount, Is.EqualTo(1), "Precondition: the factory ran once on mount");

            // Act
            mounted.Act(() => s_depsChangeSetTick.Invoke(1));

            // Assert
            Assert.That(s_depsChangeFactoryCallCount, Is.EqualTo(2),
                "A deps change (0 to 1) re-invokes the layout-phase factory");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_DepsChangeReInvokesFactory_When_Flushed_Then_FactoryStillObservesChildElement()
        {
            // Arrange
            ResetDepsChange();
            using var mounted = TestRenderer.Create(V.Component(DepsChangeParentRender, key: "parent"));
            Assume.That(s_depsChangeParentRef.Current?.Element, Is.Not.Null,
                "Precondition: the factory observed the attached child element on first commit");

            // Act
            mounted.Act(() => s_depsChangeSetTick.Invoke(1));

            // Assert
            Assert.That(s_depsChangeParentRef.Current?.Element, Is.Not.Null,
                "The re-invoked factory still observes the attached child element ref through the flush commit path");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_MountedParentWithChildRef_When_ParentUnmounted_Then_ChildRefIsNullCleared()
        {
            // Arrange
            using var mounted = TestRenderer.Create(V.Component(ParentRender, key: "parent"));
            Assume.That(s_parentChildHandleRef.Current, Is.Not.Null, "Precondition: the ref is populated before unmount");

            // Act
            mounted.Dispose();

            // Assert
            Assert.That(s_parentChildHandleRef.Current, Is.Null,
                "Unmounting the parent unmounts the child and null-clears the forwarded ref");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_NoRefForwarded_When_HandleRequested_Then_ReturnsNull()
        {
            // Act
            using var mounted = TestRenderer.Create(V.Component(CapturingRender, key: "capture"));

            // Assert
            Assert.That(s_capturingMyHandle, Is.Null,
                "ForwardedRef returns null when the parent forwarded no ref");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_RefForwarded_When_RequestedTypeMatches_Then_ReturnsSameRefInstance()
        {
            // Arrange
            var handleRef = new Ref<IMyHandle>();

            // Act
            using var mounted = TestRenderer.Create(V.Component(CapturingRender, componentRef: handleRef, key: "capture"));

            // Assert
            Assert.That(s_capturingMyHandle, Is.SameAs(handleRef),
                "ForwardedRef of the matching type returns the exact ref the parent forwarded");
        }

        // GREEN_ON_BASE(refactor): the base gives the same result on the test renderer.
        [Test]
        public void Given_RefForwarded_When_RequestedTypeMismatches_Then_ReturnsNull()
        {
            // Arrange
            var handleRef = new Ref<IMyHandle>();

            // Act
            using var mounted = TestRenderer.Create(V.Component(CapturingRender, componentRef: handleRef, key: "capture"));

            // Assert
            Assert.That(s_capturingOtherHandle, Is.Null,
                "Requesting an incompatible handle type yields null because retrieval is a typed cast");
        }

        private interface IFocusable
        {
            void Focus();
            int FocusCallCount { get; }
        }

        private sealed class FocusableHandle : IFocusable
        {
            public int FocusCallCount { get; private set; }
            public void Focus() => FocusCallCount++;
        }

        #region Parent component (forwards Ref<IFocusable> to child via componentRef:)

        private static Ref<IFocusable> s_parentChildHandleRef;

        private static void ResetParent()
        {
            s_parentChildHandleRef = new Ref<IFocusable>();
        }

        [Component]
        private static VNode ParentRender()
            => V.Component(ChildRender, componentRef: s_parentChildHandleRef, key: "child");

        [Component]
        private static VNode ChildRender()
        {
            var handleRef = Hooks.ForwardedRef<IFocusable>();
            Hooks.UseImperativeHandle(handleRef, () => new FocusableHandle(), Array.Empty<object>());
            return V.Label(text: "child");
        }

        #endregion

        #region Parent reads a descendant element ref inside UseImperativeHandle factory

        private interface IElementHandle
        {
            TestNode Element { get; }
        }

        private sealed class ElementHandle : IElementHandle
        {
            public ElementHandle(TestNode element) { Element = element; }
            public TestNode Element { get; }
        }

        private static VNode UseFieldWithRef(IHookRefSetter elementRef)
        {
            var field = V.TextField();
            field.HostRef = Hooks.UseCallback<Func<TestNode, Action>>(node =>
            {
                elementRef.Set(node);
                return () => elementRef.Set(null);
            }, elementRef);
            return field;
        }

        private static Ref<IElementHandle> s_parentHandleRefForChildAttach;
        private static Ref<TestNode> s_childElementRef;
        private static TestNode s_observedChildElementAtFactory;

        private static void ResetChildRefForwarding()
        {
            s_parentHandleRefForChildAttach = new Ref<IElementHandle>();
            s_childElementRef = new Ref<TestNode>();
            s_observedChildElementAtFactory = null;
        }

        [Component]
        private static VNode ChildRefForwardingParentRender()
        {
            Hooks.UseImperativeHandle(
                s_parentHandleRefForChildAttach,
                () =>
                {
                    s_observedChildElementAtFactory = s_childElementRef.Current;
                    return new ElementHandle(s_childElementRef.Current);
                },
                Array.Empty<object>());
            return UseFieldWithRef(s_childElementRef);
        }

        #endregion

        #region Parent factory re-runs on deps change and observes child element ref

        private static int s_depsChangeFactoryCallCount;
        private static Action<int> s_depsChangeSetTick;
        private static Ref<IElementHandle> s_depsChangeParentRef;
        private static Ref<TestNode> s_depsChangeChildElementRef;

        private static void ResetDepsChange()
        {
            s_depsChangeFactoryCallCount = 0;
            s_depsChangeSetTick = null;
            s_depsChangeParentRef = new Ref<IElementHandle>();
            s_depsChangeChildElementRef = new Ref<TestNode>();
        }

        [Component]
        private static VNode DepsChangeParentRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_depsChangeSetTick = setTick;
            Hooks.UseImperativeHandle(
                s_depsChangeParentRef,
                () =>
                {
                    s_depsChangeFactoryCallCount++;
                    return new ElementHandle(s_depsChangeChildElementRef.Current);
                },
                new object[] { tick });
            return UseFieldWithRef(s_depsChangeChildElementRef);
        }

        #endregion

        #region Capturing component (requests two unrelated handle types)

        private interface IMyHandle { void Focus(); }
        private interface IOtherHandle { void Scroll(); }

        private static Ref<IMyHandle> s_capturingMyHandle;
        private static Ref<IOtherHandle> s_capturingOtherHandle;

        private static void ResetCapturing()
        {
            s_capturingMyHandle = null;
            s_capturingOtherHandle = null;
        }

        [Component]
        private static VNode CapturingRender()
        {
            s_capturingMyHandle = Hooks.ForwardedRef<IMyHandle>();
            s_capturingOtherHandle = Hooks.ForwardedRef<IOtherHandle>();
            return V.Label(text: "x");
        }

        #endregion

        #region Ref<T> unit tests (pure reference-holder contract, no render)

        private interface IFakeHandle
        {
            void Focus();
        }

        private sealed class FakeHandle : IFakeHandle
        {
            public void Focus() { }
        }

        [Test]
        public void Given_NonVisualElementHandleType_When_Constructed_Then_CurrentIsNull()
        {
            // Act
            var handleRef = new Ref<IFakeHandle>();

            // Assert
            Assert.That(handleRef.Current, Is.Null,
                "A ref over a non-VisualElement handle type is valid and starts empty");
        }

        [Test]
        public void Given_VisualElementType_When_SetElementCalled_Then_CurrentHoldsSameInstance()
        {
            // Arrange
            var elementRef = new Ref<TextField>();
            var element = new TextField();

            // Act
            elementRef.SetElement(element);

            // Assert
            Assert.That(elementRef.Current, Is.SameAs(element),
                "SetElement publishes the VisualElement-derived value by identity");
        }

        [Test]
        public void Given_RefViewedAsSetter_When_SetWithValue_Then_CurrentHoldsThatValue()
        {
            // Arrange
            var handleRef = new Ref<IFakeHandle>();
            IHookRefSetter setter = handleRef;
            var fake = new FakeHandle();

            // Act
            setter.Set(fake);

            // Assert
            Assert.That(handleRef.Current, Is.SameAs(fake),
                "The type-erased setter publishes the value into Current");
        }

        [Test]
        public void Given_RefHoldingValue_When_SetNullViaSetter_Then_CurrentIsCleared()
        {
            // Arrange
            var handleRef = new Ref<IFakeHandle>();
            IHookRefSetter setter = handleRef;
            setter.Set(new FakeHandle());
            Assume.That(handleRef.Current, Is.Not.Null, "Precondition: the ref holds a value before clearing");

            // Act
            setter.Set(null);

            // Assert
            Assert.That(handleRef.Current, Is.Null, "Set(null) through the setter clears Current");
        }

        #endregion
    }
}
