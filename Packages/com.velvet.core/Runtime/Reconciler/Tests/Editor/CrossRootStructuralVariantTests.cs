using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies structural variants over an element that holds the rows of two roots: one root's element that another
    /// root's Portal mounts into, and one another root is mounted into, a ScrollView among them, whose rows sit in a
    /// content element of its own, one that holds no row of its own root when the other's arrive, and elements whose
    /// userData the application wrote over, one of them the top element of a root mounted into a third root's element.
    /// A change one root makes to the element's rows re-derives the rows of the other, whose rules it did not register,
    /// as CSS's structural pseudo-classes read the whole child list whatever placed it. The rules are <c>only:</c>, which
    /// holds wherever the other root's rows land, but for the budgeted case, whose <c>nth-4:</c> waits for the last of them.
    /// </summary>
    [TestFixture]
    internal sealed class CrossRootStructuralVariantTests
    {
        private VisualElement _targetRoot;
        private VisualElement _otherRoot;
        private static StateUpdater<bool> s_setShown;
        private static VisualElement s_portalTarget;

        [SetUp]
        public void SetUp()
        {
            (_targetRoot, _otherRoot, s_setShown) = (new VisualElement(), new VisualElement(), default);
            s_portalTarget = null;
        }

        private VisualElement Target => _targetRoot.Q<VisualElement>("target");

        private VisualElement Own => _targetRoot.Q<VisualElement>("own");

        private static VNode TargetTree()
            => V.Div(name: "target", children: new VNode[] { V.Div(name: "own", className: "only:bg-mark") });

        private static VNode ScrollViewTree()
            => V.ScrollView(name: "target", children: new VNode[] { V.Div(name: "own", className: "only:bg-mark") });

        [Component(Compiler = false)]
        private static VNode TargetComponent() => TargetTree();

        [Component(Compiler = false)]
        private static VNode Host() => V.Div(name: "host");

        [Component(Compiler = false)]
        private static VNode SwitchableScrollView()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.ScrollView(name: "target",
                children: shown ? new VNode[] { V.Div(name: "own") } : Array.Empty<VNode>());
        }

        [Component(Compiler = false)]
        private static VNode TargetFilledLater()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_setShown = setShown;
            return V.Div(name: "target", children: shown ? new VNode[] { V.Div(name: "own") } : Array.Empty<VNode>());
        }

        [Component(Compiler = false)]
        private static VNode ScrollViewFilledLater()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_setShown = setShown;
            return V.ScrollView(name: "target",
                children: shown ? new VNode[] { V.Div(name: "own") } : Array.Empty<VNode>());
        }

        [Component(Compiler = false)]
        private static VNode SwitchableTarget()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(name: "target", children: shown ? new VNode[] { V.Div(name: "own") } : Array.Empty<VNode>());
        }

        [Component(Compiler = false)]
        private static VNode SwitchablePortal()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Portal(s_portalTarget, shown ? new VNode[] { V.Div(name: "portalled") } : Array.Empty<VNode>());
        }

        // GREEN_ON_BASE(characterization): dropping `|| _ctx.SharesRowContainers` from UIToolkitHost.FollowsRows reddens it.
        [Test]
        public void Given_AnotherRootsPortalRowBesideAChild_When_ThePortalRerendersWithoutTheRow_Then_TheChildMatchesOnly()
        {
            // Arrange — the Portal's root registers no rule.
            using var targetTree = V.Mount(_targetRoot, TargetTree());
            s_portalTarget = Target;
            using var portalling = V.Mount(_otherRoot, V.Component(SwitchablePortal, key: "portal"));
            var notOnlyBeforeTheRemoval = !Own.ClassListContains("bg-mark");

            // Act
            s_setShown.Invoke(false);
            portalling.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — null where "own" matched only: while the Portal's row stood beside it.
            Assert.That(notOnlyBeforeTheRemoval ? Own.ClassListContains("bg-mark") : (bool?)null, Is.True);
        }

        // GREEN_ON_BASE(characterization): dropping `|| _ctx.SharesRowContainers` from UIToolkitHost.FollowsRows reddens it.
        [Test]
        public void Given_ABudgetedReconcileOfAnotherRootAheadOfAChild_When_ItIsResumedToTheEnd_Then_TheChildMatchesItsPlace()
        {
            // Arrange — "own" is the fourth child once the three rows are in.
            using var targetTree = V.Mount(_targetRoot,
                V.Div(name: "target", children: new VNode[] { V.Div(name: "own", className: "nth-4:bg-mark") }));
            using var reconciler = HostReconciler.Create();
            SharedRowContainers.NotePlacer(reconciler.Context.HostConfig, reconciler.Context, Target.AsInstance());
            reconciler.Reconcile(Target, Array.Empty<VNode>(), new VNode[] { V.Div(), V.Div(), V.Div() }, frameBudgetMs: 0.001);
            var parked = reconciler.HasPendingWork;

            // Act
            reconciler.ContinueReconcile();

            // Assert — null where the budget did not park the diff.
            Assert.That(parked ? Own.ClassListContains("bg-mark") : (bool?)null, Is.True);
        }

        [Test]
        public void Given_AChildMatchingOnlyInOneRoot_When_AnotherRootsPortalMountsARowBesideIt_Then_ItStopsMatching()
        {
            // Arrange
            using var targetTree = V.Mount(_targetRoot, TargetTree());
            var onlyBeforeThePortal = Own.ClassListContains("bg-mark");

            // Act
            using var portalling = V.Mount(_otherRoot, V.Div(children: new VNode[]
            {
                V.Portal(Target, new VNode[] { V.Div(name: "portalled") }),
            }));

            // Assert — null where "own" did not match only: before the Portal's row joined it.
            Assert.That(onlyBeforeThePortal ? Own.ClassListContains("bg-mark") : (bool?)null, Is.False);
        }

        [Test]
        public void Given_AChildMatchingOnlyInAnElementWhoseUserDataTheApplicationWroteOver_When_AnotherRootsPortalMountsARowBesideIt_Then_ItStopsMatching()
        {
            // Arrange — "target" sits directly in the element its root is mounted into.
            using var targetTree = V.Mount(_targetRoot, TargetTree());
            Target.userData = "the application's";
            var onlyBeforeThePortal = Own.ClassListContains("bg-mark");

            // Act
            using var portalling = V.Mount(_otherRoot, V.Div(children: new VNode[]
            {
                V.Portal(Target, new VNode[] { V.Div(name: "portalled") }),
            }));

            // Assert — null where "own" did not match only: before the Portal's row joined it.
            Assert.That(onlyBeforeThePortal ? Own.ClassListContains("bg-mark") : (bool?)null, Is.False);
        }

        [Test]
        public void Given_AChildMatchingOnlyInARootsTopElementWhoseUserDataTheApplicationWroteOverMountedIntoAThirdRootsElement_When_AnotherRootsPortalMountsARowBesideIt_Then_ItStopsMatching()
        {
            // Arrange — the root holding "target" is mounted into "host", which a third root's component rendered.
            using var hostTree = V.Mount(_targetRoot, V.Component(Host, key: "host"));
            using var targetTree = V.Mount(_targetRoot.Q<VisualElement>("host"), V.Component(TargetComponent, key: "target"));
            Target.userData = "the application's";
            var onlyBeforeThePortal = Own.ClassListContains("bg-mark");

            // Act
            using var portalling = V.Mount(_otherRoot, V.Div(children: new VNode[]
            {
                V.Portal(Target, new VNode[] { V.Div(name: "portalled") }),
            }));

            // Assert — null where "own" did not match only: before the Portal's row joined it.
            Assert.That(onlyBeforeThePortal ? Own.ClassListContains("bg-mark") : (bool?)null, Is.False);
        }

        [Test]
        public void Given_AChildMatchingOnlyInAComponentsElementWhoseUserDataTheApplicationWroteOver_When_AnotherRootIsMountedIntoIt_Then_ItStopsMatching()
        {
            // Arrange — the application's value replaces the fiber of the component that rendered "target".
            using var targetTree = V.Mount(_targetRoot, V.Component(TargetComponent, key: "target"));
            Target.userData = "the application's";
            var onlyBeforeTheMount = Own.ClassListContains("bg-mark");

            // Act
            using var nested = V.Mount(Target, V.Div(name: "nested"));

            // Assert — null where "own" did not match only: before the other root's row joined it.
            Assert.That(onlyBeforeTheMount ? Own.ClassListContains("bg-mark") : (bool?)null, Is.False);
        }

        [Test]
        public void Given_AnotherRootsPortalRowAloneInAnElementOfOneRoot_When_ThatRootRendersAChildIntoIt_Then_TheRowStopsMatchingOnly()
        {
            // Arrange — "target" holds no row of its own root when the Portal mounts.
            using var targetTree = V.Mount(_targetRoot, V.Component(TargetFilledLater, key: "target"));
            using var portalling = V.Mount(_otherRoot, V.Div(children: new VNode[]
            {
                V.Portal(Target, new VNode[] { V.Div(name: "portalled", className: "only:bg-mark") }),
            }));
            var portalled = _targetRoot.Q<VisualElement>("portalled");
            var onlyBeforeTheChild = portalled.ClassListContains("bg-mark");

            // Act — a render of the target's own root, which registered none of the row's rules.
            s_setShown.Invoke(true);
            targetTree.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — null where the row did not match only: while it stood alone.
            Assert.That(onlyBeforeTheChild ? portalled.ClassListContains("bg-mark") : (bool?)null, Is.False);
        }

        [Test]
        public void Given_AnotherRootsPortalRowAloneInAScrollViewOfOneRoot_When_ThatRootRendersAChildIntoIt_Then_TheRowStopsMatchingOnly()
        {
            // Arrange — the ScrollView's content holds no row of its own root when the Portal mounts.
            using var targetTree = V.Mount(_targetRoot, V.Component(ScrollViewFilledLater, key: "target"));
            using var portalling = V.Mount(_otherRoot, V.Div(children: new VNode[]
            {
                V.Portal(Target, new VNode[] { V.Div(name: "portalled", className: "only:bg-mark") }),
            }));
            var portalled = _targetRoot.Q<VisualElement>("portalled");
            var onlyBeforeTheChild = portalled.ClassListContains("bg-mark");

            // Act — a render of the ScrollView's own root, which registered none of the row's rules.
            s_setShown.Invoke(true);
            targetTree.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — null where the row did not match only: while it stood alone.
            Assert.That(onlyBeforeTheChild ? portalled.ClassListContains("bg-mark") : (bool?)null, Is.False);
        }

        [Test]
        public void Given_AnotherRootsPortalRowBesideAChild_When_TheTargetsRootRemovesTheChild_Then_TheRowMatchesOnly()
        {
            // Arrange
            using var targetTree = V.Mount(_targetRoot, V.Component(SwitchableTarget, key: "target"));
            using var portalling = V.Mount(_otherRoot, V.Div(children: new VNode[]
            {
                V.Portal(Target, new VNode[] { V.Div(name: "portalled", className: "only:bg-mark") }),
            }));
            var portalled = _targetRoot.Q<VisualElement>("portalled");
            var notOnlyBeforeTheRemoval = !portalled.ClassListContains("bg-mark");

            // Act — a render of the target's own root, which registered none of the row's rules.
            s_setShown.Invoke(false);
            targetTree.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — null where the row matched only: while "own" stood beside it.
            Assert.That(notOnlyBeforeTheRemoval ? portalled.ClassListContains("bg-mark") : (bool?)null, Is.True);
        }

        [Test]
        public void Given_AChildMatchingOnlyInAScrollViewOfOneRoot_When_AnotherRootsPortalMountsARowBesideIt_Then_ItStopsMatching()
        {
            // Arrange
            using var targetTree = V.Mount(_targetRoot, ScrollViewTree());
            var onlyBeforeThePortal = Own.ClassListContains("bg-mark");

            // Act
            using var portalling = V.Mount(_otherRoot, V.Div(children: new VNode[]
            {
                V.Portal(Target, new VNode[] { V.Div(name: "portalled") }),
            }));

            // Assert — null where "own" did not match only: before the Portal's row joined it.
            Assert.That(onlyBeforeThePortal ? Own.ClassListContains("bg-mark") : (bool?)null, Is.False);
        }

        [Test]
        public void Given_AnotherRootsPortalRowInAScrollViewBesideAChild_When_TheScrollViewsRootRemovesTheChild_Then_TheRowMatchesOnly()
        {
            // Arrange
            using var targetTree = V.Mount(_targetRoot, V.Component(SwitchableScrollView, key: "target"));
            using var portalling = V.Mount(_otherRoot, V.Div(children: new VNode[]
            {
                V.Portal(Target, new VNode[] { V.Div(name: "portalled", className: "only:bg-mark") }),
            }));
            var portalled = _targetRoot.Q<VisualElement>("portalled");
            var notOnlyBeforeTheRemoval = !portalled.ClassListContains("bg-mark");

            // Act — a render of the ScrollView's own root, which hands its pass the ScrollView rather than its content.
            s_setShown.Invoke(false);
            targetTree.GetSchedulerForTest().DrainImmediateForTest();

            // Assert — null where the row matched only: while "own" stood beside it.
            Assert.That(notOnlyBeforeTheRemoval ? portalled.ClassListContains("bg-mark") : (bool?)null, Is.True);
        }

        [Test]
        public void Given_AChildMatchingOnlyInAScrollViewOfOneRoot_When_AnotherRootIsMountedIntoTheScrollView_Then_ItStopsMatching()
        {
            // Arrange
            using var targetTree = V.Mount(_targetRoot, ScrollViewTree());
            var onlyBeforeTheMount = Own.ClassListContains("bg-mark");

            // Act
            using var nested = V.Mount(Target, V.Div(name: "nested"));

            // Assert — null where "own" did not match only: before the other root's row joined it.
            Assert.That(onlyBeforeTheMount ? Own.ClassListContains("bg-mark") : (bool?)null, Is.False);
        }

        [Test]
        public void Given_AChildMatchingOnlyInOneRoot_When_AnotherRootIsMountedIntoItsParent_Then_ItStopsMatching()
        {
            // Arrange
            using var targetTree = V.Mount(_targetRoot, TargetTree());
            var onlyBeforeTheMount = Own.ClassListContains("bg-mark");

            // Act
            using var nested = V.Mount(Target, V.Div(name: "nested"));

            // Assert — null where "own" did not match only: before the other root's row joined it.
            Assert.That(onlyBeforeTheMount ? Own.ClassListContains("bg-mark") : (bool?)null, Is.False);
        }

        [Test]
        public void Given_AnotherRootMountedBesideAChildInOneRoot_When_ThatRootIsDisposed_Then_TheChildMatchesOnlyAgain()
        {
            // Arrange
            using var targetTree = V.Mount(_targetRoot, TargetTree());
            var nested = V.Mount(Target, V.Div(name: "nested"));
            var notOnlyWhileNested = !Own.ClassListContains("bg-mark");

            // Act
            nested.Dispose();

            // Assert — null where "own" matched only: while the other root's row stood beside it.
            Assert.That(notOnlyWhileNested ? Own.ClassListContains("bg-mark") : (bool?)null, Is.True);
        }
    }
}
