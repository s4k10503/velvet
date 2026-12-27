using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a Portal's children render where the render reaches the Portal and reach their target with its commit:
    /// ahead of the components behind the Portal, not at all where a Suspense or an error boundary around it shows its
    /// fallback, and with the cleanups of the children a render takes away waiting for that commit.
    /// </summary>
    [TestFixture]
    internal sealed class PortalRenderPhaseTests
    {
        private static readonly List<string> s_log = new();
        private static VisualElement s_target;
        private static VisualElement s_otherTarget;
        private static VisualElement s_own;
        private static VelvetTaskCompletionSource<int> s_source;
        private static StateUpdater<int> s_setStep;

        private VisualElement _root;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            (s_target, s_otherTarget, s_own) = (new VisualElement(), new VisualElement(), null);
            s_source = new VelvetTaskCompletionSource<int>();
            s_log.Clear();
        }

        [Test]
        public void Given_APortalAheadOfAComponent_When_TheyMount_Then_ThePortalsChildRendersFirst()
        {
            // Act
            using var mounted = V.Mount(_root, V.Fragment(
                V.Portal(s_target, new VNode[] { V.Component(LoggedRender, "in the portal") }),
                V.Component(LoggedRender, "behind it")));

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("in the portal,behind it"));
        }

        [Test]
        public void Given_ASuspenseAroundAPortalWhoseChildSuspends_When_ItMounts_Then_TheTargetHoldsNoneOfItsChildren()
        {
            // Act
            using var mounted = V.Mount(_root, SuspendingPortal());

            // Assert
            Assert.That($"{Texts(_root)} target {s_target.childCount}", Is.EqualTo("loading target 0"));
        }

        // GREEN_ON_BASE(characterization): the base mounts the children at the reveal as well.
        [Test]
        public void Given_ASuspenseAroundAPortalWhoseChildSuspended_When_TheReadSettles_Then_TheTargetHoldsItsChildren()
        {
            // Arrange
            using var mounted = V.Mount(_root, SuspendingPortal());

            // Act
            s_source.TrySetResult(5);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That($"{Texts(_root)} target {Texts(s_target)}", Is.EqualTo("beside target row|read 5"));
        }

        // GREEN_ON_BASE(characterization): the base leaves the target empty and shows the fallback as well.
        [Test]
        public void Given_APortalAheadOfAReadInAnElementUnderASuspense_When_ItMounts_Then_TheTargetHoldsNoneOfItsChildren()
        {
            // Act
            using var mounted = V.Mount(_root, V.Suspense(V.Label(text: "loading"), new VNode[]
            {
                V.Div(children: new VNode[]
                {
                    V.Portal(s_target, new VNode[] { V.Label(text: "row"), V.Component(LoggedRender, "child") }),
                    V.Component(ReaderRender),
                }),
            }));

            // Assert
            Assert.That($"{Texts(_root)} target {s_target.childCount}", Is.EqualTo("loading target 0"));
        }

        [Test]
        public void Given_AnErrorBoundaryAroundAPortalWhoseChildThrows_When_ItMounts_Then_TheTargetHoldsNoneOfItsChildren()
        {
            // Act
            using var mounted = V.Mount(_root, V.ErrorBoundary(_ => V.Label(text: "caught"), new VNode[]
            {
                V.Portal(s_target, new VNode[] { V.Label(text: "row"), V.Component(ThrowerRender) }),
            }), CaughtErrors.Unlogged);

            // Assert
            Assert.That($"{Texts(_root)} target {s_target.childCount}", Is.EqualTo("caught target 0"));
        }

        // GREEN_ON_BASE(characterization): the base cleans up the children a Portal leaves behind at the commit as well.
        [Test]
        public void Given_APortalMovedToAnotherTarget_When_ALaterComponentRenders_Then_TheChildrenLeftBehindAreNotCleanedUpYet()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RetargetingRender));
            s_log.Clear();

            // Act
            s_setStep.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("behind 1,cleaned up"));
        }

        // GREEN_ON_BASE(characterization): the base moves the children to the new target as well.
        [Test]
        public void Given_APortalMovedToAnotherTarget_When_TheRenderCommits_Then_ItsChildrenAreInTheNewTargetAlone()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RetargetingRender));

            // Act
            s_setStep.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That($"{Texts(s_target)}>{Texts(s_otherTarget)}", Is.EqualTo(">held"));
        }

        [Test]
        public void Given_ARemovedElementHoldingAPortalIntoItsOwnParent_When_ALaterComponentRenders_Then_ThePortalsChildIsNotCleanedUpYet()
        {
            // Arrange — step 0 names the parent through its ref, step 1 mounts the Portal into it.
            using var mounted = V.Mount(_root, V.Component(OwnParentRender));
            s_setStep.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_log.Clear();

            // Act
            s_setStep.Invoke(2);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("behind 2,cleaned up"));
        }

        // GREEN_ON_BASE(characterization): the base empties the parent as well.
        [Test]
        public void Given_ARemovedElementHoldingAPortalIntoItsOwnParent_When_TheRenderCommits_Then_TheParentHoldsNeither()
        {
            // Arrange — step 0 names the parent through its ref, step 1 mounts the Portal into it.
            using var mounted = V.Mount(_root, V.Component(OwnParentRender));
            s_setStep.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var held = s_own.childCount;

            // Act
            s_setStep.Invoke(2);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That($"{held}>{s_own.childCount}", Is.EqualTo("2>0"));
        }

        // GREEN_ON_BASE(characterization): the base runs no layout effect of an update its Suspense hides either.
        [Test]
        public void Given_AnUpdateBelowASuspenseThatSuspends_When_TheFallbackShows_Then_NoLayoutEffectOfThatUpdateRan()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Suspense(V.Label(text: "loading"), new VNode[]
            {
                V.Div(children: new VNode[] { V.Component(SuspendingUpdateRender) }),
            }));

            // Act
            s_setStep.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — the effect the first commit set up is taken down as its component is hidden.
            Assert.That(string.Join(",", s_log), Is.EqualTo("set up 0,cleaned up 0"));
        }

        private static VNode SuspendingPortal()
            => V.Suspense(V.Label(text: "loading"), new VNode[]
            {
                V.Portal(s_target, new VNode[] { V.Label(text: "row"), V.Component(ReaderRender) }),
                V.Label(text: "beside"),
            });

        private static string Texts(VisualElement element) => element.DisplayedLabelTexts("|");

        [Component(Compiler = false)]
        private static VNode LoggedRender(string name)
        {
            s_log.Add(name);
            return V.Label(text: name);
        }

        [Component(Compiler = false)]
        private static VNode ReaderRender() => V.Label(text: $"read {Hooks.Use<int>(_ => s_source.Task, 1)}");

        [Component(Compiler = false)]
        private static VNode ThrowerRender() => throw new InvalidOperationException("thrown");

        [Component(Compiler = false)]
        private static VNode HeldRender()
        {
            Hooks.UseLayoutEffect(() => () => s_log.Add("cleaned up"), Array.Empty<object>());
            return V.Label(text: "held");
        }

        [Component(Compiler = false)]
        private static VNode RetargetingRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Fragment(
                V.Portal(step == 0 ? s_target : s_otherTarget, new VNode[] { V.Component(HeldRender) }),
                V.Component(LoggedRender, $"behind {step}"));
        }

        [Component(Compiler = false)]
        private static VNode OwnParentRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Fragment(
                V.Div(refCallback: static element =>
                {
                    s_own = element;
                    return null;
                }, children: new VNode[]
                {
                    step == 1
                        ? V.Div(children: new VNode[] { V.Portal(s_own, new VNode[] { V.Component(HeldRender) }) })
                        : null,
                }),
                V.Component(LoggedRender, $"behind {step}"));
        }

        [Component(Compiler = false)]
        private static VNode SuspendingUpdateRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Fragment(
                V.Component(EffectRender, step),
                step == 0 ? null : V.Component(ReaderRender));
        }

        [Component(Compiler = false)]
        private static VNode EffectRender(int step)
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_log.Add($"set up {step}");
                return () => s_log.Add($"cleaned up {step}");
            }, new object[] { step });
            return V.Label(text: $"step {step}");
        }
    }
}
