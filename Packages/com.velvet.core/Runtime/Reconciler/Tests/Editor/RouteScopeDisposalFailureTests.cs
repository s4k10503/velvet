using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what an <see cref="IRouteScopeFactory"/> that throws does to the pass that called it —
    /// out of <c>CreateScope</c>, and out of the <c>Dispose</c> of the scope it built. Every entrance
    /// below is a call into the application's own code. The disposals drop the exception and log it; the
    /// creations propagate it to the nearest error boundary, and a case with none mounted logs it too,
    /// through the fallback <c>Debug.LogException</c> the propagation ends at.
    /// <list type="bullet">
    /// <item>Building a scope, at each of the three renders that ask for one — the first, a route change,
    /// and a re-render of a route the Outlet is already holding but built no scope for: the route renders
    /// without a scope rather than not at all. Two cases mount a boundary, and there the fallback takes
    /// over instead.</item>
    /// <item>Changing route: the Outlet still mounts the route it navigated to, the incoming route's own
    /// scope is built regardless of the failure, and the scope it left behind is disposed once rather
    /// than again by the teardown — including where the route it left for matches nothing, which is
    /// where a registration that outlived its own failed Dispose would still be standing.</item>
    /// <item>Removing the Outlet: the failure stays inside the reconcile call that removed it.</item>
    /// <item>An AnimatePresence beside the Outlet renders at its position exactly as it does with no
    /// failure in play; the retirement itself is pinned by AnimatePresenceStateRetirementTests.</item>
    /// <item>Disposing the whole reconciler: every Outlet's scope is attempted, not only the first.</item>
    /// </list>
    /// Every case that reads the tree folds in whether the failure left the reconcile call, because a
    /// tree where it escapes never reaches the state the case is named for and a bare rethrow says
    /// nothing about which of the two moved.
    /// </summary>
    [TestFixture]
    internal sealed class RouteScopeDisposalFailureTests
    {
        private const string DisposeFailureMessage = "arranged failure out of a route scope Dispose";

        private static int s_disposeAttempts;

        // Switched off so a case can run its arrangement once without the failure, as the control its
        // measured run is compared against.
        private static bool s_throwOnDispose;

        private sealed class ThrowingRouteScope : IRouteScope
        {
            public int DisposeCount { get; private set; }

            public T Resolve<T>() => throw new NotSupportedException();

            public void Dispose()
            {
                DisposeCount++;
                s_disposeAttempts++;
                if (s_throwOnDispose)
                {
                    throw new InvalidOperationException(DisposeFailureMessage);
                }
            }
        }

        private const string CreateFailureMessage = "arranged failure out of a route scope CreateScope";

        private sealed class ThrowingRouteScopeFactory : IRouteScopeFactory
        {
            public List<ThrowingRouteScope> Scopes { get; } = new();

            public bool ThrowOnCreate { get; set; }

            public int CreateCalls { get; private set; }

            public IRouteScope CreateScope(RouteDefinition? route, IRouteScope? parent)
            {
                CreateCalls++;
                if (ThrowOnCreate)
                {
                    throw new InvalidOperationException(CreateFailureMessage);
                }
                var scope = new ThrowingRouteScope();
                Scopes.Add(scope);
                return scope;
            }
        }

        private Reconciler _reconciler = null!;
        private VisualElement _root = null!;
        private Router _router = null!;
        private ThrowingRouteScopeFactory _scopeFactory = null!;
        // The router the spine publishes, which is what an Outlet reaches the scope factory through.
        private static Router s_router = null!;

        [SetUp]
        public void SetUp()
        {
            s_disposeAttempts = 0;
            s_throwOnDispose = true;
            _reconciler = HostReconciler.Create();
            _root = new VisualElement();
            _scopeFactory = new ThrowingRouteScopeFactory();
            _router = new Router(
                V.Routes(
                    V.Route(path: "/", element: V.Component(RouteBody, key: "route")),
                    V.Route(path: "/other", element: V.Component(OtherRouteBody, key: "other"))),
                _scopeFactory);
            _router.NavigateAsync("/").GetAwaiter().GetResult();
            s_router = _router;
        }

        [TearDown]
        public void TearDown()
        {
            // A case that leaves a scope registered has the fixture's own disposal sweep it, and a throw
            // from there is fixture noise rather than anything a case arranged. Each case arms the log
            // expectations for the failures it does arrange, and LogAssert settles them before this runs.
            s_throwOnDispose = false;
            _router.Dispose();
            _reconciler.Dispose();
        }

        [Test]
        public void Given_AFactoryThatThrowsOnCreate_When_TheRouteChanges_Then_TheThrowDoesNotEscapeTheReconcile()
        {
            // Arrange — the outgoing scope disposes cleanly, so the only failure is the replacement's
            // creation: the entrance the containment work around it left open.
            s_throwOnDispose = false;
            var mounted = MountRoutedApp();
            _router.NavigateAsync("/other").GetAwaiter().GetResult();
            _scopeFactory.ThrowOnCreate = true;
            // One line, not two: with no error boundary mounted the propagation falls back to
            // Debug.LogException, where the drop-and-log shape beside it logs a tag and the exception.
            LogAssert.Expect(LogType.Exception,
                             new Regex("InvalidOperationException: " + CreateFailureMessage));

            // Act
            var escaped = EscapesFrom(() => ReRenderAppAtCurrentLocation(mounted));

            // Assert — what the incoming route renders rides along, because a reconcile that escaped
            // would leave the old label standing and satisfy neither half on its own.
            Assert.That((escaped, LabelTextsUnder(_root)), Is.EqualTo((false, "other")));
        }

        [Test]
        public void Given_AFactoryThatThrowsOnCreate_When_TheAppFirstMounts_Then_TheThrowDoesNotEscapeTheReconcile()
        {
            // Arrange — the Outlet's first render is where the scope is built.
            s_throwOnDispose = false;
            _scopeFactory.ThrowOnCreate = true;
            LogAssert.Expect(LogType.Exception,
                             new Regex("InvalidOperationException: " + CreateFailureMessage));

            // Act
            var escaped = EscapesFrom(() => MountRoutedApp());

            // Assert
            Assert.That((escaped, LabelTextsUnder(_root)), Is.EqualTo((false, "route")));
        }

        // GREEN_ON_BASE(characterization): the base contains the retry as it does here, now with the Outlet at the root.
        // A compiled parent hands the Outlet back and asks for no retry, which the case below pins.
        [Test]
        public void Given_AnOutletLeftWithoutAScope_When_ItIsPatchedAtTheSameRoute_Then_TheRetryIsContainedToo()
        {
            // Arrange — the first render's own create failed, so no scope is registered and the next render
            // takes the branch that builds one for a route it is already holding. The Outlet is reconciled from
            // the walk root, where each pass hands it a new node, so the next pass renders it. The arrangement
            // goes through EscapesFrom as well, because on a tree with no containment it is the mount that throws
            // and the case would raise out of its own Arrange rather than reach the comparison below.
            s_throwOnDispose = false;
            _scopeFactory.ThrowOnCreate = true;
            LogAssert.Expect(LogType.Exception,
                             new Regex("InvalidOperationException: " + CreateFailureMessage));
            var mounted = new VNode[] { RoutedOutlet() };
            var escapedTheMount = EscapesFrom(() => _reconciler.Reconcile(_root, Array.Empty<VNode>(), mounted));
            LogAssert.Expect(LogType.Exception,
                             new Regex("InvalidOperationException: " + CreateFailureMessage));

            // Act
            var escaped = escapedTheMount
                          || EscapesFrom(() => _reconciler.Reconcile(_root, mounted, new VNode[] { RoutedOutlet() }));

            // Assert
            Assert.That((escaped, LabelTextsUnder(_root)), Is.EqualTo((false, "route")));
        }

        [Test]
        public void Given_AnOutletLeftWithoutAScopeUnderACachedParent_When_TheParentRendersAtTheSameRoute_Then_NoScopeIsAskedForAgain()
        {
            // Arrange — the parent's compiler hands the Outlet back the node it rendered from, so the parent's
            // render at the same location leaves it unrendered
            s_throwOnDispose = false;
            _scopeFactory.ThrowOnCreate = true;
            LogAssert.Expect(LogType.Exception,
                             new Regex("InvalidOperationException: " + CreateFailureMessage));
            var mounted = MountRoutedApp();

            // Act
            ReRenderAppAtCurrentLocation(mounted);

            // Assert
            Assert.That(_scopeFactory.CreateCalls, Is.EqualTo(1));
        }

        [Test]
        public void Given_AnErrorBoundaryAboveTheOutlet_When_TheFirstMountsFactoryThrows_Then_OnlyTheFallbackIsInTheTree()
        {
            // Arrange — the boundary above the Outlet rather than beneath it, on the path that builds
            // the scope at mount.
            s_throwOnDispose = false;
            _scopeFactory.ThrowOnCreate = true;

            // Act
            var escaped = EscapesFrom(() => MountBoundedApp());

            // Assert
            Assert.That((escaped, NamesOf(_root), LabelTextsUnder(_root)),
                        Is.EqualTo((false, "fallback", string.Empty)));
        }

        [Test]
        public void Given_AnErrorBoundaryAboveTheOutlet_When_TheFactoryThrows_Then_ItShowsItsFallback()
        {
            // Arrange — with a boundary mounted the propagation has somewhere to land, which is the whole
            // of what containment buys over a drop: the application decides what a scope-less route does.
            s_throwOnDispose = false;
            var mounted = MountBoundedApp();
            _router.NavigateAsync("/other").GetAwaiter().GetResult();
            _scopeFactory.ThrowOnCreate = true;

            // Act
            var escaped = EscapesFrom(() => ReRenderBoundedAppAtCurrentLocation(mounted));

            // Assert — no log line: the boundary consumed it, where the three cases with none mounted
            // fall through to Debug.LogException.
            Assert.That((escaped, _root.Q<VisualElement>("fallback") != null, LabelTextsUnder(_root)),
                        Is.EqualTo((false, true, string.Empty)));
        }

        [Test]
        public void Given_AnErrorBoundaryAboveTheOutlet_When_TheFactoryThrowsInARenderWithALaterSibling_Then_ThatRenderCommitsAroundTheFallback()
        {
            // Arrange — the Outlet's render reads the factory, so the boundary takes the failure as a render error
            s_throwOnDispose = false;
            var mounted = BoundedAppBeside(0);
            _reconciler.Context.OnCaughtError = CaughtErrors.Ignore;
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), mounted);
            _router.NavigateAsync("/other").GetAwaiter().GetResult();
            _scopeFactory.ThrowOnCreate = true;

            // Act
            var escaped = EscapesFrom(() => _reconciler.Reconcile(_root, mounted, BoundedAppBeside(1)));

            // Assert — the component after the boundary renders this render's row, as it does around a boundary that caught a render
            Assert.That((escaped, _root.Q<VisualElement>("fallback") != null, LabelTextsUnder(_root)),
                        Is.EqualTo((false, true, "after:1")));
        }

        [Test]
        public void Given_ARouteScopeDisposeThatThrows_When_TheRouteChanges_Then_TheIncomingRouteStillMounts()
        {
            // Arrange — the departing route's scope is disposed by the render that installs the incoming one.
            var mounted = MountRoutedApp();
            _router.NavigateAsync("/other").GetAwaiter().GetResult();
            ContainedFailureLog.Expect<InvalidOperationException>("FiberOutletScope", DisposeFailureMessage);

            // Act
            var escaped = EscapesFrom(() => ReRenderAppAtCurrentLocation(mounted));

            // Assert
            Assert.That((escaped, LabelTextsUnder(_root)), Is.EqualTo((false, "other")));
        }

        [Test]
        public void Given_ARouteScopeDisposeThatThrows_When_TheRouteChanges_Then_TheIncomingRouteStillGetsAScope()
        {
            // Arrange — the case above reads that the incoming route mounts, which it does with no scope at
            // all; this one reads that the factory was asked for the replacement anyway. Conditioning the
            // build on a clean disposal is the change it exists to catch.
            var mounted = MountRoutedApp();
            _router.NavigateAsync("/other").GetAwaiter().GetResult();
            ContainedFailureLog.Expect<InvalidOperationException>("FiberOutletScope", DisposeFailureMessage);

            // Act
            var escaped = EscapesFrom(() => ReRenderAppAtCurrentLocation(mounted));

            // Assert
            Assert.That((escaped, _scopeFactory.Scopes.Count), Is.EqualTo((false, 2)));
        }

        [Test]
        public void Given_ARouteScopeDisposeThatThrows_When_TheRouteChanges_Then_TheDepartedScopeIsNotSweptAgain()
        {
            // Arrange — whether the failure left the reconcile call is the case above's subject; this one
            // reads only how many times the route the navigation left behind had its scope disposed. That
            // count does not localise to the catch: measured, removing the catch alone leaves it at 1 and
            // reddens this case only through its unmatched log expectations, while reversing the registry
            // removal back behind the Dispose leaves it wholly green.
            var mounted = MountRoutedApp();
            _router.NavigateAsync("/other").GetAwaiter().GetResult();
            ContainedFailureLog.Expect<InvalidOperationException>("FiberOutletScope", DisposeFailureMessage);
            ContainedFailureLog.Expect<InvalidOperationException>("FiberOutletScope", DisposeFailureMessage);
            _ = EscapesFrom(() => ReRenderAppAtCurrentLocation(mounted));

            // Act — the teardown that disposes every fiber still registered.
            _reconciler.Dispose();
            _reconciler = HostReconciler.Create();

            // Assert
            Assert.That(_scopeFactory.Scopes[0].DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void Given_ARouteScopeDisposeThatThrows_When_TheOutletLeavesTheRouteThenTakesAnother_Then_TheDepartedScopeIsDisposedOnce()
        {
            // Arrange — a route reached, left for a location the match chain does not reach, and then a
            // different one. Over those three the departed scope is disposed once: the count separates that
            // from never disposing it, which is what the leg through the unmatched location used to cost.
            var mounted = MountRoutedApp();
            var unmatched = AppAt(NoMatchLocation());
            ContainedFailureLog.Expect<InvalidOperationException>("FiberOutletScope", DisposeFailureMessage);
            _ = EscapesFrom(() => _reconciler.Reconcile(_root, mounted, unmatched));

            // Act — a different route, whose identity a stale entry would fail to match.
            _router.NavigateAsync("/other").GetAwaiter().GetResult();
            _ = EscapesFrom(() => ReRenderAppAtCurrentLocation(unmatched));

            // Assert
            Assert.That(_scopeFactory.Scopes[0].DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void Given_ARouteScopeDisposeThatThrows_When_TheOutletIsRemoved_Then_TheThrowStaysInside()
        {
            // Arrange — the scope is disposed by the orphan sweep, which runs after the removal pass, so
            // the reading that separates a contained failure from an escaping one is whether the call
            // returned; the names are folded in because a call that escaped before removing anything
            // satisfies neither half on its own.
            var mounted = new VNode[]
            {
                V.Div(name: "head"),
                V.Div(name: "middle"),
                RoutedOutlet(),
            };
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), mounted);
            ContainedFailureLog.Expect<InvalidOperationException>("FiberOutletScope", DisposeFailureMessage);

            // Act
            var escaped = EscapesFrom(() => _reconciler.Reconcile(_root, mounted, Array.Empty<VNode>()));

            // Assert
            Assert.That((escaped, NamesOf(_root)), Is.EqualTo((false, "")));
        }

        [Test]
        public void Given_ARouteScopeDisposeThatThrows_When_APresenceBesideItIsRemoved_Then_ThePresenceRendersAsItDoesWithoutTheFailure()
        {
            // Arrange — the presence and the Outlet share a container, so one removal pass answers for both.
            // The expected names are measured from the same sequence run with the scope not throwing, so a
            // presence that stops retiring for its own reasons moves both readings and leaves this case
            // green: what it separates is the contained failure from no failure, and nothing else.
            var withoutFailure = PresenceNamesAfterRemovalBeside(throwOnDispose: false);
            ContainedFailureLog.Expect<InvalidOperationException>("FiberOutletScope", DisposeFailureMessage);

            // Act
            var withFailure = PresenceNamesAfterRemovalBeside(throwOnDispose: true);

            // Assert
            Assert.That(withFailure, Is.EqualTo(("escaped:False", withoutFailure.Names)));
        }

        [Test]
        public void Given_TwoOutletsWhoseScopesBothThrow_When_TheReconcilerIsDisposed_Then_BothAreAttempted()
        {
            // Arrange — two registered scopes, both throwing, so which one the teardown reaches first cannot
            // decide the reading.
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), new VNode[] { RoutedOutlet(), RoutedOutlet() });
            ContainedFailureLog.Expect<InvalidOperationException>("FiberOutletScope", DisposeFailureMessage);
            ContainedFailureLog.Expect<InvalidOperationException>("FiberOutletScope", DisposeFailureMessage);

            // Act
            _reconciler.Dispose();
            _reconciler = HostReconciler.Create();

            // Assert — one attempt means the first throw stranded the rest of the teardown.
            Assert.That(s_disposeAttempts, Is.EqualTo(2));
        }

        #region Helpers

        private static readonly Dictionary<string, MotionVariant> s_fade = new()
        {
            ["visible"] = "opacity-100",
            ["hidden"] = "opacity-0",
        };

        [Component]
        private static VNode RouteBody() => V.Label(text: "route");

        [Component]
        private static VNode OtherRouteBody() => V.Label(text: "other");

        [Component]
        private static VNode RoutedApp(RouterLocation location)
            => Spine(location);

        private static VNode Spine(RouterLocation location)
            => V.Provider(RouterContext.Router, s_router,
                children: new VNode[]
                {
                    V.Provider(RouterContext.Location, location,
                        children: new VNode[]
                        {
                            V.Provider(RouterContext.Depth, 0, children: new VNode[] { V.Outlet() }),
                        }),
                });

        // The spine renders inside a component so the location move on the second render has a fiber under
        // it. Reconciled from the walk root instead, GeneralPathReconciler.NotifyContextValueChange finds
        // none to propagate from and asserts that it is skipping live propagation — a diagnostic these two
        // cases would then have to expect. The Outlet patch reaches the route change from either shape.
        private VNode[] MountRoutedApp()
        {
            var tree = new VNode[] { V.Component(RoutedApp, _router.CurrentLocation!, key: "app") };
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), tree);
            return tree;
        }

        private VNode[] BoundedApp() => new VNode[]
        {
            V.ErrorBoundary(fallback: _ => V.Div(name: "fallback"),
                            children: new VNode[]
                            {
                                V.Component(RoutedApp, _router.CurrentLocation!, key: "app"),
                            },
                            key: "boundary"),
        };

        private VNode[] BoundedAppBeside(int render) => new VNode[]
        {
            V.Div(children: new VNode[]
            {
                V.ErrorBoundary(fallback: _ => V.Div(name: "fallback"),
                                children: new VNode[]
                                {
                                    V.Component(RoutedApp, _router.CurrentLocation!, key: "app"),
                                },
                                key: "boundary"),
                V.Component(AfterRowRender, render, key: "after"),
            }),
        };

        [Component(Compiler = false)]
        private static VNode AfterRowRender(int render) => V.Label(text: "after:" + render);

        private VNode[] MountBoundedApp()
        {
            var tree = BoundedApp();
            _reconciler.Context.OnCaughtError = CaughtErrors.Ignore;
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), tree);
            return tree;
        }

        private void ReRenderBoundedAppAtCurrentLocation(VNode[] mounted)
            => _reconciler.Reconcile(_root, mounted, BoundedApp());

        private void ReRenderAppAtCurrentLocation(VNode[] mounted)
            => _reconciler.Reconcile(_root, mounted, AppAt(_router.CurrentLocation!));

        private static VNode[] AppAt(RouterLocation location)
            => new VNode[] { V.Component(RoutedApp, location, key: "app") };

        // The unmatched direction, handed to the spine as props rather than navigated to.
        private static RouterLocation NoMatchLocation()
            => new RouterLocation
            {
                Path = "/nope",
                Params = new Dictionary<string, string>(),
                Matches = new List<RouteMatch>(),
            };

        // The same spine at the top level, which the cases that never move the location can take.
        private static VNode RoutedOutlet()
            => Spine(s_router.CurrentLocation!);

        private static VNode Presence(string childKey) => V.AnimatePresence(key: "presence", children: new VNode[]
        {
            V.Motion(name: "item-" + childKey, key: childKey,
                variants: s_fade, animate: "visible", exit: "hidden",
                transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false),
        });

        // Mounts a presence beside a routed Outlet on a reconciler of its own, removes both in one pass,
        // then renders a second presence at the same position and reports what stands there.
        private static (string Escaped, string Names) PresenceNamesAfterRemovalBeside(bool throwOnDispose)
        {
            s_throwOnDispose = throwOnDispose;
            using var reconciler = HostReconciler.Create();
            var root = new VisualElement();
            var committed = new VNode[] { Presence("a"), RoutedOutlet() };
            reconciler.Reconcile(root, Array.Empty<VNode>(), committed);
            var empty = Array.Empty<VNode>();
            var escaped = EscapesFrom(() => reconciler.Reconcile(root, committed, empty));
            reconciler.Reconcile(root, empty, new VNode[] { Presence("b") });
            return ("escaped:" + escaped, NamesOf(root));
        }

        // Filtered on the arranged messages so any other InvalidOperationException still leaves the case.
        // Both of them, so that a case whose arrangement is uncontained answers `true` rather than
        // raising: a reader of this suite that has no containment is one of the two readings it takes.
        private static bool EscapesFrom(Action reconcile)
        {
            try
            {
                reconcile();
                return false;
            }
            catch (InvalidOperationException exception) when (exception.Message == DisposeFailureMessage
                                                              || exception.Message == CreateFailureMessage)
            {
                return true;
            }
        }

        private static string NamesOf(VisualElement parent)
        {
            var names = new List<string>();
            for (var i = 0; i < parent.childCount; i++) names.Add(parent.ElementAt(i).name);
            return string.Join(",", names);
        }

        private static string LabelTextsUnder(VisualElement parent)
        {
            var texts = new List<string>();
            void Walk(VisualElement element)
            {
                if (element is Label label) texts.Add(label.text);
                for (var i = 0; i < element.childCount; i++) Walk(element.ElementAt(i));
            }
            Walk(parent);
            return string.Join(",", texts);
        }

        #endregion
    }
}
