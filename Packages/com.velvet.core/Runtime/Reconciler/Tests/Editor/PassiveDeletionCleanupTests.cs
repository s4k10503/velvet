using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies when a deleted component's <c>UseEffect</c> cleanup runs — after the commit, in the passive drain,
    /// as React runs it — and that no such cleanup, nor the cleanup of an effect whose deps changed, writes into a
    /// pooled element another component has rented by then. A captor's effect takes a button at setup and its cleanup
    /// adds <see cref="Written"/> to it, so a rented button carrying the class received another component's write.
    /// The pool cases arrange a rent after the removal's entry, a removal in one container ahead of a later container's
    /// deletion, three components rendered in one drain in either order, and an effect whose deps change in the commit
    /// that removes what it captured; one more pins that pooling resumes once the drain has run.
    /// </summary>
    [TestFixture]
    internal sealed class PassiveDeletionCleanupTests
    {
        private const string Written = "written-by-cleanup";

        private static readonly List<string> s_log = new();
        private static VisualElement s_shared;
        private static VisualElement s_third;
        private static StateUpdater<bool> s_setFirst;
        private static StateUpdater<bool> s_setSecond;
        private static StateUpdater<bool> s_setThird;
        private static StateUpdater<int> s_setStage;
        private static MountedTree s_self;
        private static bool s_disposeFromLayout;
        private static VisualElement s_target;
        private static VisualElement s_innerTarget;

        [SetUp]
        public void SetUp()
        {
            s_log.Clear();
            s_shared = null;
            s_third = null;
            s_self = null;
            s_disposeFromLayout = false;
            s_target = new VisualElement();
            s_innerTarget = new VisualElement();
            VNodePoolTestAccess.ClearButtonPoolForTest();
        }

        [TearDown]
        public void TearDown()
        {
            s_self?.Dispose();
            VNodePoolTestAccess.ClearButtonPoolForTest();
        }

        private static Func<VisualElement, Action> Publish(Action<VisualElement> store)
            => element =>
            {
                store(element);
                return () => { };
            };

        // A button whose effect takes it at setup; the cleanup logs its text and writes into it.
        [Component(Compiler = false)]
        private static VNode Captor(string name)
        {
            var node = Hooks.UseRef<VisualElement>();
            Hooks.UseEffect(() =>
            {
                var captured = (Button)node.Current;
                return (Action)(() =>
                {
                    s_log.Add("cleanup:" + name + "=" + captured.text);
                    captured.AddToClassList(Written);
                });
            }, Array.Empty<object>());
            return V.Button(text: name + "-text", refCallback: node.SetElement);
        }

        // An effect that takes the button another component published at setup and writes into it at cleanup.
        [Component(Compiler = false)]
        private static VNode SharedCaptor(bool deps)
        {
            Hooks.UseEffect(() =>
            {
                var captured = s_shared;
                return (Action)(() =>
                {
                    s_log.Add("cleanup:shared");
                    captured?.AddToClassList(Written);
                });
            }, new object[] { deps });
            return V.Div();
        }

        private static VNode SharedButton() => V.Button(text: "shared", refCallback: Publish(e => s_shared = e));

        private static VNode ThirdButton() => V.Button(text: "third", refCallback: Publish(e => s_third = e));

        [Component(Compiler = false)]
        private static VNode ToggledCaptor()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Div(children: new[] { shown ? V.Component(Captor, "a", key: "a") : null });
        }

        // A button removed in one container, the component that captured it deleted in the next, and a button
        // created in a third.
        [Component(Compiler = false)]
        private static VNode ThreeContainers()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(
                V.Div(key: "x", children: new[] { shown ? SharedButton() : null }),
                V.Div(key: "y", children: new[] { shown ? V.Component(SharedCaptor, false, key: "c") : null }),
                V.Div(key: "z", children: new[] { shown ? null : ThirdButton() }));
        }

        [Component(Compiler = false)]
        private static VNode HoldsTheSharedButton()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setSecond = setShown;
            return V.Div(children: new[] { shown ? SharedButton() : null });
        }

        [Component(Compiler = false)]
        private static VNode HoldsTheCaptor()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Div(children: new[] { shown ? V.Component(SharedCaptor, false, key: "c") : null });
        }

        [Component(Compiler = false)]
        private static VNode MountsTheThirdButton()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_setThird = setShown;
            return V.Div(children: new[] { shown ? ThirdButton() : null });
        }

        // Three components each with a state of their own, which one drain renders one pass after another.
        [Component(Compiler = false)]
        private static VNode CaptorThenButtonThenRent()
            => V.Fragment(
                V.Component(HoldsTheCaptor, key: "1"),
                V.Component(HoldsTheSharedButton, key: "2"),
                V.Component(MountsTheThirdButton, key: "3"));

        [Component(Compiler = false)]
        private static VNode ButtonThenCaptorThenRent()
            => V.Fragment(
                V.Component(HoldsTheSharedButton, key: "1"),
                V.Component(HoldsTheCaptor, key: "2"),
                V.Component(MountsTheThirdButton, key: "3"));

        // One commit removes the published button and changes the deps of the effect that captured it.
        [Component(Compiler = false)]
        private static VNode RemovesWhatAnUpdatedEffectCaptured()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(
                V.Div(key: "s", children: new[] { shown ? SharedButton() : null }),
                V.Component(SharedCaptor, shown, key: "u"));
        }

        [Component(Compiler = false)]
        private static VNode ParentOf(string name)
        {
            Hooks.UseEffect(() => (Action)(() => s_log.Add("cleanup:" + name)), Array.Empty<object>());
            return V.Div(children: new VNode[]
            {
                V.Component(Captor, "c1", key: "c1"),
                V.Component(Captor, "c2", key: "c2"),
            });
        }

        [Component(Compiler = false)]
        private static VNode LayoutProbe(string name)
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_log.Add("lay:" + name);
                return (Action)null;
            }, Array.Empty<object>());
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode TwoCommits()
        {
            var (stage, setStage) = Hooks.UseState(0);
            s_setStage = setStage;
            return V.Fragment(
                stage < 1 ? V.Component(Captor, "a", key: "a") : null,
                stage < 2 ? V.Component(ParentOf, "p", key: "p") : null,
                stage >= 2 ? V.Component(LayoutProbe, "n", key: "n") : null);
        }

        // The deleted component sits in an element that P renders after an updated component, so React keeps the
        // deletion on that element and reaches it after the updated component.
        [Component(Compiler = false)]
        private static VNode UpdatedAheadOfTheElementHoldingADeletion()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(
                V.Component(Updated, shown, key: "u"),
                V.Div(key: "holder", children: new[] { shown ? V.Component(Leaf, key: "leaf") : null }));
        }

        // A component whose layout effect has its parent delete it in the commit after the one deleting its child.
        [Component(Compiler = false)]
        private static VNode DeletesItsChildThenAsksToGo()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setSecond = setShown;
            Hooks.UseEffect(() => (Action)(() => s_log.Add("cleanup:inner")), Array.Empty<object>());
            Hooks.UseLayoutEffect(() =>
            {
                if (!shown) s_setFirst.Invoke(false);
                return (Action)null;
            }, new object[] { shown });
            return V.Div(children: new[] { shown ? V.Component(Leaf, key: "leaf") : null });
        }

        [Component(Compiler = false)]
        private static VNode UpdatedBesideOneThatGoes()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(
                V.Component(Updated, shown, key: "u"),
                shown ? V.Component(DeletesItsChildThenAsksToGo, key: "inner") : null);
        }

        // An effect over shown that logs its cleanup.
        [Component(Compiler = false)]
        private static VNode Updated(bool shown)
        {
            Hooks.UseEffect(() => (Action)(() => s_log.Add("cleanup:updated")), new object[] { shown });
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode Leaf()
        {
            Hooks.UseEffect(() => (Action)(() => s_log.Add("cleanup:deleted")), Array.Empty<object>());
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode Dropper(bool shown) => V.Div(children: new[] { shown ? V.Component(Leaf, key: "leaf") : null });

        // The updated component precedes the component whose output loses the deleted one.
        [Component(Compiler = false)]
        private static VNode UpdatedAheadOfADeletion()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(V.Component(Updated, shown, key: "u"), V.Component(Dropper, shown, key: "d"));
        }

        // The same with the deletion's component first.
        [Component(Compiler = false)]
        private static VNode DeletionAheadOfAnUpdated()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(V.Component(Dropper, shown, key: "d"), V.Component(Updated, shown, key: "u"));
        }

        [Component(Compiler = false)]
        private static VNode PassiveCleanupProbe()
        {
            var log = EventLog.UseLog();
            Hooks.UseEffect(() => (Action)(() => log.Add("eff-x:C")), Array.Empty<object>());
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode RenderThrower()
        {
            var (boom, _) = EventLog.UseState("Boom", false);
            if (boom) throw new InvalidOperationException("boom");
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode ThrowsBesideAnEffect()
            => V.Fragment(V.Component(PassiveCleanupProbe, key: "c"), V.Component(RenderThrower, key: "t"));

        [Component(Compiler = false)]
        private static VNode ThrowingCleanup()
        {
            Hooks.UseEffect(() => (Action)(() => throw new InvalidOperationException("cleanup")), Array.Empty<object>());
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode OuterOfAThrowingCleanup() => V.Div(children: new[] { V.Component(ThrowingCleanup, key: "inner") });

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BoundaryAroundADeletion()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            Hooks.UseFallback(_ => V.Div());
            return V.Fragment(shown ? V.Component(OuterOfAThrowingCleanup, key: "outer") : null);
        }

        // Disposes its own tree from a layout effect of a commit that keeps its captor.
        [Component(Compiler = false)]
        private static VNode DisposesItsOwnTree()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setStage = setTick;
            Hooks.UseLayoutEffect(() =>
            {
                if (s_disposeFromLayout) s_self.Dispose();
                return (Action)null;
            }, new object[] { tick });
            return V.Div(children: new[] { V.Component(Captor, "a", key: "a") });
        }

        // An effect over shown that logs its cleanup, in a component that renders nothing.
        [Component(Compiler = false)]
        private static VNode UpdatedRenderingNothing(bool shown)
        {
            Hooks.UseEffect(() => (Action)(() => s_log.Add("cleanup:updated")), new object[] { shown });
            return null;
        }

        [Component(Compiler = false)]
        private static VNode RenderingNothingAheadOfTheElementHoldingADeletion()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(
                V.Component(UpdatedRenderingNothing, shown, key: "u"),
                V.Div(key: "holder", children: new[] { shown ? V.Component(Leaf, key: "leaf") : null }));
        }

        [Component(Compiler = false)]
        private static VNode RenderingNothingInsideTheElementHoldingADeletion()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(V.Div(key: "holder", children: new[]
            {
                V.Component(UpdatedRenderingNothing, shown, key: "u"),
                shown ? V.Component(Leaf, key: "leaf") : null,
            }));
        }

        [Component(Compiler = false)]
        private static VNode UpdatedAheadOfAPortalLosingAChild()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(
                V.Component(Updated, shown, key: "u"),
                V.Portal(s_target, new[] { shown ? V.Component(Leaf, key: "leaf") : null }, key: "portal"));
        }

        [Component(Compiler = false)]
        private static VNode UpdatedAheadOfAnElementInAPortalLosingAChild()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(
                V.Component(Updated, shown, key: "u"),
                V.Portal(s_target, new VNode[]
                {
                    V.Div(key: "holder", children: new[] { shown ? V.Component(Leaf, key: "leaf") : null }),
                }, key: "portal"));
        }

        [Component(Compiler = false)]
        private static VNode UpdatedAheadOfAPortalLosingAPortal()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            var inner = shown
                ? V.Portal(s_innerTarget, new[] { V.Component(Leaf, key: "leaf") }, key: "inner")
                : null;
            return V.Fragment(
                V.Component(Updated, shown, key: "u"),
                V.Portal(s_target, new VNode[] { inner }, key: "outer"));
        }

        [Component(Compiler = false)]
        private static VNode PortalLosingAChildAheadOfAnUpdated()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setFirst = setShown;
            return V.Fragment(
                V.Portal(s_target, new[] { shown ? V.Component(Leaf, key: "leaf") : null }, key: "portal"),
                V.Component(Updated, shown, key: "u"));
        }

        [Component(Compiler = false)]
        private static VNode HostsInAPortalTheElementHoldingADeletion()
            => V.Portal(s_target, new VNode[] { V.Component(UpdatedAheadOfTheElementHoldingADeletion, key: "inner") });

        private static MountedTree Mounted(VNode node)
        {
            var mounted = V.Mount(new VisualElement(), node);
            mounted.DrainForTest();
            return mounted;
        }

        [Test]
        public void Given_ADeletedCaptor_When_AButtonIsRentedAfterTheRemovalsEntryAndBeforeTheDrain_Then_TheCleanupDoesNotWriteIntoIt()
        {
            // Arrange
            using var mounted = Mounted(V.Component(ToggledCaptor));
            s_setFirst.Invoke(false);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var ranBeforeTheRent = s_log.Count > 0;
            var rented = VNodePool.RentButton();

            // Act
            mounted.FlushEffectsForTest();

            // Assert — a string where the cleanup ran before the rent, which the case is not about
            Assert.That(ranBeforeTheRent ? "the cleanup ran before the rent" : (object)rented.ClassListContains(Written),
                Is.EqualTo(false));
        }

        [Test]
        public void Given_AButtonRemovedInOneContainerAndItsCaptorDeletedInTheNext_When_AButtonIsRentedBeforeTheDrain_Then_TheCleanupDoesNotWriteIntoIt()
        {
            // Arrange
            using var mounted = Mounted(V.Component(ThreeContainers));
            s_setFirst.Invoke(false);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var ranBeforeTheRent = s_log.Count > 0;
            var rented = VNodePool.RentButton();

            // Act
            mounted.FlushEffectsForTest();

            // Assert — a string where the cleanup ran before the rent, which the case is not about
            Assert.That(ranBeforeTheRent ? "the cleanup ran before the rent" : (object)rented.ClassListContains(Written),
                Is.EqualTo(false));
        }

        [Test]
        public void Given_OneDrainDeletingACaptorThenRemovingItsButton_When_AButtonIsRentedBeforeTheEffectsFlush_Then_TheCleanupDoesNotWriteIntoIt()
        {
            // Arrange
            using var mounted = Mounted(V.Component(CaptorThenButtonThenRent));
            s_setFirst.Invoke(false);
            s_setSecond.Invoke(false);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var ranBeforeTheRent = s_log.Count > 0;
            var rented = VNodePool.RentButton();

            // Act
            mounted.FlushEffectsForTest();

            // Assert — a string where the cleanup ran before the rent, which the case is not about
            Assert.That(ranBeforeTheRent ? "the cleanup ran before the rent" : (object)rented.ClassListContains(Written),
                Is.EqualTo(false));
        }

        // GREEN_ON_BASE(characterization): the base runs the captor's cleanup in the second pass's walk, before the third
        // pass creates its button, so no write lands after that button's patch. Have FiberElementCleaner settle each
        // pass's returns where ReleasePendingPoolReturns runs rather than at the entry's end, and the first pass pools the
        // button before the captor's cleanup is staged; the third pass rents it and the drain's cleanup writes into it.
        [Test]
        public void Given_OneDrainRemovingAButtonThenDeletingItsCaptorThenCreatingAButton_When_TheEffectsFlush_Then_TheCreatedButtonCarriesNoWrite()
        {
            // Arrange
            using var mounted = Mounted(V.Component(ButtonThenCaptorThenRent));
            s_setSecond.Invoke(false);
            s_setFirst.Invoke(false);
            s_setThird.Invoke(true);

            // Act
            mounted.DrainForTest();

            // Assert
            Assert.That(s_third.ClassListContains(Written), Is.False);
        }

        [Test]
        public void Given_ACommitRemovingAButtonAndChangingTheDepsOfTheEffectThatCapturedIt_When_AButtonIsRentedBeforeTheDrain_Then_TheCleanupDoesNotWriteIntoIt()
        {
            // Arrange
            using var mounted = Mounted(V.Component(RemovesWhatAnUpdatedEffectCaptured));
            s_setFirst.Invoke(false);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            var ranBeforeTheRent = s_log.Count > 0;
            var rented = VNodePool.RentButton();

            // Act
            mounted.FlushEffectsForTest();

            // Assert — a string where the cleanup ran before the rent, which the case is not about
            Assert.That(ranBeforeTheRent ? "the cleanup ran before the rent" : (object)rented.ClassListContains(Written),
                Is.EqualTo(false));
        }

        // GREEN_ON_BASE(characterization): the base pools a button removed where nothing is pending. Have
        // FiberElementCleaner.SettleEntryReturns drop every return and the button is not the one rented.
        [Test]
        public void Given_ADeletedCaptorWhoseCleanupHasRun_When_AnotherButtonIsRemovedInALaterEntry_Then_ThatButtonIsTheNextOneRented()
        {
            // Arrange
            using var mounted = Mounted(V.Component(ThreeContainers));
            s_setFirst.Invoke(false);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();
            VNodePoolTestAccess.ClearButtonPoolForTest();
            var later = s_third;
            s_setFirst.Invoke(true);
            mounted.DrainForTest();

            // Act
            var rented = VNodePool.RentButton();

            // Assert
            Assert.That(ReferenceEquals(rented, later), Is.True);
        }

        [Test]
        public void Given_TwoCommitsEachDeletingCaptorsAndFlushed_When_TheSecondAlsoMountsALayoutEffect_Then_ItsCleanupsRunAfterThatLayoutEffectInPreOrder()
        {
            // Arrange
            using var mounted = Mounted(V.Component(TwoCommits));

            // Act
            s_setStage.Invoke(1);
            mounted.DrainForTest();
            s_setStage.Invoke(2);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log),
                Is.EqualTo("cleanup:a=a-text,lay:n,cleanup:p,cleanup:c1=c1-text,cleanup:c2=c2-text"));
        }

        [Test]
        public void Given_AnUpdatedComponentAheadOfTheParentOfADeletion_When_TheCommitsEffectsFlush_Then_TheUpdatedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = Mounted(V.Component(UpdatedAheadOfADeletion));

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:updated,cleanup:deleted"));
        }

        [Test]
        public void Given_AnUpdatedComponentAheadOfTheElementThatHeldADeletedOne_When_TheCommitsEffectsFlush_Then_TheUpdatedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = Mounted(V.Component(UpdatedAheadOfTheElementHoldingADeletion));

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:updated,cleanup:deleted"));
        }

        // GREEN_ON_BASE(characterization): the base runs each deleted component's cleanup in the walk of its commit, and
        // the updated one's in the drain. Have FiberEffects.UpdatedComesFirst return true where the deletion's Start has
        // unmounted, and the first commit's deletion waits behind the updated component.
        [Test]
        public void Given_ADeletionWhoseParentAnotherCommitOfTheDrainDeletes_When_TheEffectsFlush_Then_TheCleanupsRunInCommitOrderAheadOfTheUpdatedOne()
        {
            // Arrange
            using var mounted = Mounted(V.Component(UpdatedBesideOneThatGoes));

            // Act
            s_setSecond.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:deleted,cleanup:inner,cleanup:updated"));
        }

        // GREEN_ON_BASE(characterization): the base runs the deleted component's cleanup in the walk. Run the staged
        // deletions after the drain's last update cleanup in FiberEffects.RunPassivePhases and the order flips.
        [Test]
        public void Given_TheParentOfADeletionAheadOfAnUpdatedComponent_When_TheCommitsEffectsFlush_Then_TheDeletedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = Mounted(V.Component(DeletionAheadOfAnUpdated));

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:deleted,cleanup:updated"));
        }

        [Test]
        public void Given_AnUpdatedComponentRenderingNothingAheadOfTheElementThatHeldADeletedOne_When_TheCommitsEffectsFlush_Then_TheUpdatedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = Mounted(V.Component(RenderingNothingAheadOfTheElementHoldingADeletion));

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:updated,cleanup:deleted"));
        }

        // GREEN_ON_BASE(characterization): the base runs the deletion ahead of a component inside the element. Drop
        // the behindLast return of FiberEffects.StandsInFrontOf and the order flips.
        [Test]
        public void Given_AnUpdatedComponentRenderingNothingInsideTheElementThatHeldADeletedOne_When_TheCommitsEffectsFlush_Then_TheDeletedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = Mounted(V.Component(RenderingNothingInsideTheElementHoldingADeletion));

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:deleted,cleanup:updated"));
        }

        [Test]
        public void Given_AnUpdatedComponentAheadOfAPortalThatLostAChild_When_TheCommitsEffectsFlush_Then_TheUpdatedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = Mounted(V.Component(UpdatedAheadOfAPortalLosingAChild));

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:updated,cleanup:deleted"));
        }

        [Test]
        public void Given_AnUpdatedComponentAheadOfAPortalHoldingTheElementThatLostAChild_When_TheCommitsEffectsFlush_Then_TheUpdatedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = Mounted(V.Component(UpdatedAheadOfAnElementInAPortalLosingAChild));

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:updated,cleanup:deleted"));
        }

        [Test]
        public void Given_AnUpdatedComponentAheadOfAPortalThatLostAPortal_When_TheCommitsEffectsFlush_Then_TheUpdatedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = Mounted(V.Component(UpdatedAheadOfAPortalLosingAPortal));

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:updated,cleanup:deleted"));
        }

        // GREEN_ON_BASE(characterization): the base runs this Portal's deletion ahead. Have
        // FiberEffects.UpdatedComesFirst answer true wherever the deletion has a place and the order flips.
        [Test]
        public void Given_APortalThatLostAChildAheadOfAnUpdatedComponent_When_TheCommitsEffectsFlush_Then_TheDeletedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = Mounted(V.Component(PortalLosingAChildAheadOfAnUpdated));

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:deleted,cleanup:updated"));
        }

        // GREEN_ON_BASE(characterization): the base finds the element physically under the Portal target. Compare
        // against the start's MountPoint rather than LogicalElementTree.RowParentOf in FiberEffects.PlaceElement and
        // the order flips.
        [Test]
        public void Given_AComponentInsideAPortal_When_AnUpdatedComponentPrecedesTheElementThatHeldADeletedOne_Then_TheUpdatedCleanupRunsFirst()
        {
            // Arrange
            using var mounted = Mounted(V.Component(HostsInAPortalTheElementHoldingADeletion));

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:updated,cleanup:deleted"));
        }

        [Test]
        public void Given_NoBoundary_When_ARenderThrowsBesideAComponentWithAPassiveEffect_Then_TheHandlerRunsBeforeItsCleanup()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(ThrowsBesideAnEffect)),
                log.ReportingErrors());
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Boom").Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("uncaught:boom eff-x:C"));
        }

        [Test]
        public void Given_ANestedDeletedComponentWhoseCleanupThrows_When_TheBoundaryAboveTheDeletionCatchesIt_Then_TheComponentStackStopsAtTheDeletionsRoot()
        {
            // Arrange
            string stack = null;
            using var mounted = V.Mount(new VisualElement(), V.Component(BoundaryAroundADeletion),
                new MountOptions { OnCaughtError = (_, info) => stack = info.ComponentStack });
            mounted.DrainForTest();

            // Act
            s_setFirst.Invoke(false);
            mounted.DrainForTest();

            // Assert
            Assert.That(stack, Is.EqualTo(
                "    at PassiveDeletionCleanupTests.ThrowingCleanup\n    at PassiveDeletionCleanupTests.OuterOfAThrowingCleanup"));
        }

        // GREEN_ON_BASE(characterization): the base runs the captor's cleanup as the dispose takes it down. Drop the
        // FiberEffects.RunStagedDeletions call from Reconciler.Dispose and nothing runs the cleanup it staged before the
        // case reads the log.
        [Test]
        public void Given_ATreeDisposedFromALayoutEffectOfItsOwnCommit_When_TheCommitReturns_Then_ItsCaptorsCleanupHasRun()
        {
            // Arrange
            s_self = Mounted(V.Component(DisposesItsOwnTree));
            s_disposeFromLayout = true;

            // Act
            s_setStage.Invoke(1);
            s_self.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("cleanup:a=a-text"));
        }
    }
}
