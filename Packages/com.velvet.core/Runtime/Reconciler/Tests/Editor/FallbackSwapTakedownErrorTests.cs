using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins where an error goes that removing an element throws — its panel-detach callback's, a <c>z-*</c> or a
    /// <c>V.WorldSpace</c> element's included, or its <c>refCallback:</c> cleanup's: to the nearest boundary at or above
    /// the component whose output held the element, passing over the components the same removal takes down, whether
    /// or not that boundary has caught, as React captures what a deletion throws from the nearest mounted ancestor of the
    /// deleted child. So a boundary's swap to its fallback leaves what taking its children down throws to that boundary,
    /// which reports it after the error it caught: where the swap follows a render error the boundary's own render
    /// caught, one a child's own render threw, one its parent's walk caught, an error a commit captured for the boundary,
    /// that capture taken in its parent's walk, and a <c>UseFrame</c> callback's error, and where, with no boundary above,
    /// the root renders nothing for a child's render error and reports both as uncaught; the <c>z-*</c> and ref cleanup
    /// cases follow the boundary's own render, and the <c>V.WorldSpace</c> cases, one inside a <c>z-*</c> element, its
    /// parent's walk. A boundary the swap takes down with the element is passed over. Where the swapping boundary's
    /// fallback throws, or cannot be created, the boundary above that replaces it takes what the takedown threw: for a
    /// <c>UseFrame</c> callback's error, an element's detach error either way, and a <c>V.VirtualList</c> component
    /// row's effect cleanup error where the fallback throws; for a child's own render error and for one the swapping
    /// boundary's own render caught, such a row's ref cleanup error where the fallback throws. A boundary between the
    /// component whose update removed the element and the one that rendered it takes the error, from the flat path and
    /// the general walk alike, and so does a boundary taking down its own fallback, and one above the component rendering
    /// a <c>V.VirtualList</c> whose row an update drops, an update empties the list of, a scroll takes out, or a scroll's
    /// range that fails to render clears. A removal a later drain makes under another boundary still goes to that one. The boundary above also takes
    /// what the takedown threw where it caught the fallback's error in a walk, its own render's or one expanding it; the
    /// component stack of such an error starts at the component that threw it. Where the fallback of the boundary that
    /// catches suspends instead with no Suspense primary open on the walk, a boundary whose walk caught, its own render's
    /// or one expanding it, or one swapping for a child's own render error, it reports its catch once the read resolves,
    /// then what the takedown threw.
    /// </summary>
    /// <remarks>
    /// The tree mounts on a real panel, which is what runs a detach callback.
    /// </remarks>
    [TestFixture]
    internal sealed class FallbackSwapTakedownErrorTests
    {
        private HeadlessEditorPanelHost _host;
        private VisualElement _mountPoint;
        private static bool s_armed;
        private static bool s_firstDetachThrown;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            _mountPoint = new VisualElement();
            _host.Root.Add(_mountPoint);
            s_armed = true;
            s_firstDetachThrown = false;
        }

        // Disarms the throwers first: where a case leaves one on a panel, as a failing case can, the host's closing below
        // detaches it, and a throw there would fail the case for something it does not assert.
        [TearDown]
        public void TearDown()
        {
            s_armed = false;
            _host?.Dispose();
            _host = null;
        }

        // Stands in for a V.Custom<T> whose element registers a panel-detach callback that throws while armed. Its message
        // says whether the element attached as a relocated z-* element, so the z-* case fails where the arrangement stops
        // making one.
        internal sealed class DetachThrower : VisualElement
        {
            private string _arranged = "";

            public DetachThrower()
            {
                RegisterCallback<AttachToPanelEvent>(_ =>
                    _arranged = FiberZLayerCoordinator.IsRelocatedReal(this) ? ":z" : "");
                RegisterCallback<DetachFromPanelEvent>(_ =>
                {
                    if (s_armed) throw new InvalidOperationException("detach:" + name + _arranged);
                });
            }
        }

        // As DetachThrower, throwing from the first detach in a case alone, whichever instance has it, so a fallback the
        // boundary mounts again after taking that error does not throw it again.
        internal sealed class FirstDetachThrower : VisualElement
        {
            public FirstDetachThrower()
            {
                RegisterCallback<DetachFromPanelEvent>(_ =>
                {
                    if (!s_armed || s_firstDetachThrown) return;
                    s_firstDetachThrown = true;
                    throw new InvalidOperationException("detach:" + name);
                });
            }
        }

        // One delegate for every render, so a render of the boundary leaves the installed ref as it is.
        private static readonly Func<VisualElement, Action> s_refCleanupThrows =
            _ => () => throw new InvalidOperationException("ref:T");

        private MountedTree Mount(EventLog log, VNode tree)
            => V.Mount(_mountPoint, log.Provide(tree), log.ReportingErrors());

        // What the act throws is recorded as an entry, so a throw fails the case at its one assertion.
        private static void RecordingWhatItThrows(Action act, Action<string> record)
        {
            try
            {
                act();
            }
            catch (Exception exception)
            {
                record("threw:" + exception.Message);
            }
        }

        [Component]
        private static VNode ThrowsInRenderWhen(bool throws)
            => throws ? throw new InvalidOperationException("render:Child") : V.Div();

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CatchesOverADetachThrower()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.Custom<DetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        [Test]
        public void Given_ABoundaryWhoseOwnRenderCatchesAChildsRenderError_When_ItsSwapRemovesAnElementThatThrowsAsItDetaches_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(CatchesOverADetachThrower, key: "b"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:render:Child caught:B:detach:T"));
        }

        [Component]
        private static VNode ThrowsOnItsOwnUpdate()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            if (throws) throw new InvalidOperationException("render:Child");
            return V.Div();
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode HoldsAnUpdatingChildBesideADetachThrower()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.Custom<DetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsOnItsOwnUpdate, key: "child"));
        }

        [Test]
        public void Given_ABoundaryOverAChildWhoseOwnRenderThrows_When_ItsSwapRemovesAnElementThatThrowsAsItDetaches_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(HoldsAnUpdatingChildBesideADetachThrower, key: "b"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:render:Child caught:B:detach:T"));
        }

        [Test]
        public void Given_NoBoundaryAboveAChildWhoseOwnRenderThrows_When_TheRootsTakedownRemovesAnElementThatThrowsAsItDetaches_Then_TheRootReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Fragment(
                V.Custom<DetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsOnItsOwnUpdate, key: "child")));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("uncaught:render:Child uncaught:detach:T"));
        }

        [Component(Compiler = false)]
        private static VNode ThrowsInALayoutEffectOnItsOwnUpdate()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseLayoutEffect(() =>
            {
                if (throws) throw new InvalidOperationException("layout:Child");
                return (Action)null;
            }, new object[] { throws });
            return V.Div();
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode HoldsALayoutEffectThrowerBesideADetachThrower()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.Custom<DetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsInALayoutEffectOnItsOwnUpdate, key: "child"));
        }

        [Test]
        public void Given_ABoundaryOverAChildWhoseLayoutEffectThrows_When_ItsSwapForTheCapturedErrorRemovesAnElementThatThrowsAsItDetaches_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(HoldsALayoutEffectThrowerBesideADetachThrower, key: "b"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:layout:Child caught:B:detach:T"));
        }

        [Component]
        private static VNode ThrowsOnAFrame()
        {
            Hooks.UseFrame(_ => throw new InvalidOperationException("frame:Child"));
            return V.Div();
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode HoldsAFrameThrowerBesideADetachThrower()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.Custom<DetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsOnAFrame, key: "child"));
        }

        [Test]
        public void Given_ABoundaryOverAChildWhoseFrameCallbackThrows_When_ItsSwapRemovesAnElementThatThrowsAsItDetaches_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange — the frame callback takes its baseline on the panel's first pass, which throws nothing
            var log = new EventLog();
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, UseFrameFakeClockHost.ReadFakeClock);
            using var mounted = Mount(log, V.Component(HoldsAFrameThrowerBesideADetachThrower, key: "b"));
            mounted.FlushEffectsForTest();
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            log.Clear();

            // Act
            UseFrameFakeClockHost.Ms += 16;
            RecordingWhatItThrows(() => EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel), log.Add);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:frame:Child caught:B:detach:T"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CatchesOverAnElementWhoseRefCleanupThrows()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.Div(name: "T", refCallback: s_refCleanupThrows, key: "ref"),
                V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        [Test]
        public void Given_ABoundaryWhoseOwnRenderCatchesAChildsRenderError_When_ItsSwapRemovesAnElementWhoseRefCleanupThrows_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(CatchesOverAnElementWhoseRefCleanupThrows, key: "b"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:render:Child caught:B:ref:T"));
        }

        // The relocated element's parent, the mount point, outlives the swap, so the element still stands there once its
        // placeholder is taken down, and leaves once the pass's writes have applied.
        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CatchesOverAZPlacedDetachThrower()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.Custom<DetachThrower>(className: "absolute z-10", name: "T", key: "thrower"),
                V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        [Test]
        public void Given_ABoundaryWhoseOwnRenderCatchesAChildsRenderError_When_ItsSwapRemovesAZPlacedElementThatThrowsAsItDetaches_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(CatchesOverAZPlacedDetachThrower, key: "b"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:render:Child caught:B:detach:T:z"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CatchesOverAQuietRow()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(V.Div(key: "row"), V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        // Its element's children are elements alone, which takes the flat path, whose removal names no owner.
        [Component]
        private static VNode RemovesADetachThrower()
        {
            var (kept, _) = EventLog.UseState("Kept", true);
            return V.Div(children: kept
                ? new VNode[] { V.Custom<DetachThrower>(name: "U", key: "thrower") }
                : Array.Empty<VNode>());
        }

        [Component(IsErrorBoundary = true, DisplayName = "C")]
        private static VNode HoldsARemover()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-c"));
            return V.Component(RemovesADetachThrower, key: "remover");
        }

        [Component]
        private static VNode SwapperBesideARemover()
            => V.Fragment(V.Component(CatchesOverAQuietRow, key: "b"), V.Component(HoldsARemover, key: "c"));

        // GREEN_ON_BASE(characterization): the base names no removal owner for a later removal to read.
        // Leaving ChildListWrites.RemovalOwner set where ChildListWrites.RemovalOwnerScope closes hands the later removal's
        // error to the boundary that swapped, and reddens it.
        [Test]
        public void Given_ABoundaryThatHasSwappedItsFallbackIn_When_ALaterDrainRemovesAnElementThatThrowsAsItDetachesUnderAnotherBoundary_Then_TheOtherBoundaryReportsIt()
        {
            // Arrange — the first boundary's swap, whose deletion holds a component, runs in a drain of its own
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(SwapperBesideARemover, key: "both"));
            log.Setter<bool>("Throws").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Kept").Invoke(false);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:C:detach:U"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CatchesOverADetachThrowerFor(bool throws)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.Custom<DetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        // Its update renders the boundary inside its own walk, which catches the child's render error there.
        [Component]
        private static VNode RendersTheBoundaryInItsWalk()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            return V.Component(CatchesOverADetachThrowerFor, throws, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseParentsWalkCatchesAChildsRenderError_When_ItsSwapRemovesAnElementThatThrowsAsItDetaches_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(RendersTheBoundaryInItsWalk, key: "parent"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:render:Child caught:B:detach:T"));
        }

        // As its error is captured it asks the parent for a render, which the drain that renders the boundary for that
        // error renders as well.
        [Component(Compiler = false)]
        private static VNode ThrowsInALayoutEffectAskingItsParentToRender()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            var log = EventLog.UseLog();
            Hooks.UseLayoutEffect(() =>
            {
                if (!throws) return (Action)null;
                log.Setter<int>("Tick").Invoke(1);
                throw new InvalidOperationException("layout:Child");
            }, new object[] { throws });
            return V.Div();
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CapturesOverADetachThrowerFor(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.Custom<DetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsInALayoutEffectAskingItsParentToRender, key: "child"));
        }

        [Component]
        private static VNode RendersTheCapturingBoundaryInItsWalk()
        {
            var (tick, _) = EventLog.UseState("Tick", 0);
            return V.Component(CapturesOverADetachThrowerFor, tick, key: "b");
        }

        [Test]
        public void Given_ABoundaryOverAChildWhoseLayoutEffectThrowsAndAsksTheParentToRender_When_TheSwapForTheCapturedErrorRemovesAnElementThatThrowsAsItDetaches_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(RendersTheCapturingBoundaryInItsWalk, key: "parent"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:layout:Child caught:B:detach:T"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "C")]
        private static VNode KeepsAnElementListWhile(bool shown)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-c"));
            return V.Div(children: shown
                ? new VNode[] { V.Custom<DetachThrower>(name: "U", key: "thrower") }
                : Array.Empty<VNode>());
        }

        [Component]
        private static VNode DropsAnElementListThroughABoundary()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Component(KeepsAnElementListWhile, shown, key: "c");
        }

        [Test]
        public void Given_ABoundaryBetweenTheUpdatedComponentAndAnElementListItRenders_When_TheUpdateRemovesAnElementThatThrowsAsItDetaches_Then_TheBoundaryReportsIt()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(DropsAnElementListThroughABoundary, key: "parent"));
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:C:detach:U"));
        }

        // The child that can be null takes the general walk, which names each removed row's owner itself.
        [Component(IsErrorBoundary = true, DisplayName = "C")]
        private static VNode KeepsAnElementBesideNothingWhile(bool shown)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-c"));
            return V.Div(children: new VNode[] { shown ? V.Custom<DetachThrower>(name: "U", key: "thrower") : null });
        }

        [Component]
        private static VNode DropsAnElementThroughABoundary()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Component(KeepsAnElementBesideNothingWhile, shown, key: "c");
        }

        [Test]
        public void Given_ABoundaryBetweenTheUpdatedComponentAndAnElementItRendersInTheGeneralWalk_When_TheUpdateRemovesAnElementThatThrowsAsItDetaches_Then_TheBoundaryReportsIt()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(DropsAnElementThroughABoundary, key: "parent"));
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:C:detach:U"));
        }

        [Component(Compiler = false)]
        private static VNode ThrowsInALayoutEffectWhenProbed()
        {
            var (probed, _) = EventLog.UseState("Probe", false);
            Hooks.UseLayoutEffect(() =>
            {
                if (probed) throw new InvalidOperationException("layout:Probe");
                return (Action)null;
            }, new object[] { probed });
            return V.Div();
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToADetachThrowerBesideAProbe()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Fragment(
                V.Custom<FirstDetachThrower>(name: "F", key: "thrower"),
                V.Component(ThrowsInALayoutEffectWhenProbed, key: "probe")));
            return V.Component(ThrowsInRenderWhen, throws, key: "child");
        }

        [Test]
        public void Given_ABoundaryShowingAFallbackWhoseLayoutEffectThrows_When_TheSwapForThatErrorRemovesAFallbackElementThatThrowsAsItDetaches_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange — the boundary shows its fallback for the child's render error
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(FallsBackToADetachThrowerBesideAProbe, key: "b"));
            log.Setter<bool>("Throws").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Probe").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:layout:Probe caught:B:detach:F"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CatchesOverAWorldSpaceHoldingADetachThrowerFor(bool throws)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.WorldSpace(Vector3.zero, key: "ws",
                    children: new VNode[] { V.Custom<DetachThrower>(name: "X", key: "x") }),
                V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        // Its walk catches for the boundary, so the V.WorldSpace's rows leave in this component's removal pass, where this
        // component is the one on the stack.
        [Component]
        private static VNode RendersTheWorldSpaceBoundaryInItsWalk()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            return V.Component(CatchesOverAWorldSpaceHoldingADetachThrowerFor, throws, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseParentsWalkCatchesAChildsRenderError_When_ItsSwapRemovesAWorldSpaceWhoseElementThrowsAsItDetaches_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(RendersTheWorldSpaceBoundaryInItsWalk, key: "parent"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:render:Child caught:B:detach:X"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CatchesOverAStackedElementHoldingAWorldSpaceFor(bool throws)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.Div(name: "stacked", className: "absolute z-10", key: "stacked", children: new VNode[]
                {
                    V.WorldSpace(Vector3.zero, key: "ws",
                        children: new VNode[] { V.Custom<DetachThrower>(name: "X", key: "x") }),
                }),
                V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        [Component]
        private static VNode RendersTheStackedWorldSpaceBoundaryInItsWalk()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            return V.Component(CatchesOverAStackedElementHoldingAWorldSpaceFor, throws, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseParentsWalkCatchesAChildsRenderError_When_ItsSwapRemovesAZPlacedElementHoldingAWorldSpaceWhoseElementThrowsAsItDetaches_Then_TheBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(RendersTheStackedWorldSpaceBoundaryInItsWalk, key: "parent"));
            var relocated = _host.Root.Q<VisualElement>("stacked") is { } stacked
                && FiberZLayerCoordinator.IsRelocatedReal(stacked);
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — the case is about an element relocated for its z-*, so one left in place reads as a sentinel
            Assert.That(relocated ? log.ToString() : "the stacked element was not relocated",
                Is.EqualTo("caught:B:render:Child caught:B:detach:X"));
        }

        // A boundary among the children the swap takes down, which goes with them.
        [Component(IsErrorBoundary = true, DisplayName = "D")]
        private static VNode HoldsADetachThrowerOfItsOwn()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-d"));
            return V.Custom<DetachThrower>(name: "T", key: "thrower");
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CatchesOverABoundaryHoldingADetachThrower()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Label(text: "fallback"));
            return V.Fragment(
                V.Component(HoldsADetachThrowerOfItsOwn, key: "d"),
                V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        [Test]
        public void Given_ABoundaryWhoseSwapTakesDownABoundaryWhoseElementThrowsAsItDetaches_When_ItsOwnRenderCatchesAChildsRenderError_Then_TheSwappingBoundaryReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(CatchesOverABoundaryHoldingADetachThrower, key: "b"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:B:render:Child caught:B:detach:T"));
        }

        [Component]
        private static VNode ThrowsAsTheFallback() => throw new InvalidOperationException("render:Fallback");

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAThrowerOverAFrameThrower()
        {
            Hooks.UseFallback(_ => V.Component(ThrowsAsTheFallback, key: "fallback"));
            return V.Fragment(
                V.Custom<DetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsOnAFrame, key: "child"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "A")]
        private static VNode CatchesForABoundaryWhoseFallbackThrows()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-a"));
            return V.Component(FallsBackToAThrowerOverAFrameThrower, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackThrowsBelowAnotherBoundary_When_ItsSwapForAFrameCallbacksErrorRemovesAnElementThatThrowsAsItDetaches_Then_TheBoundaryAboveReportsBothErrors()
        {
            // Arrange — the frame callback takes its baseline on the panel's first pass, which throws nothing
            var log = new EventLog();
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, UseFrameFakeClockHost.ReadFakeClock);
            using var mounted = Mount(log, V.Component(CatchesForABoundaryWhoseFallbackThrows, key: "a"));
            mounted.FlushEffectsForTest();
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            log.Clear();

            // Act
            UseFrameFakeClockHost.Ms += 16;
            RecordingWhatItThrows(() => EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel), log.Add);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:A:render:Fallback caught:A:detach:T"));
        }

        private sealed class ConstructionRefusingElement : VisualElement
        {
            public ConstructionRefusingElement() => throw new InvalidOperationException("thrown by the constructor");
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToARefusedElementOverAFrameThrower()
        {
            Hooks.UseFallback(_ => V.Custom<ConstructionRefusingElement>());
            return V.Fragment(
                V.Custom<DetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsOnAFrame, key: "child"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "A")]
        private static VNode CatchesForABoundaryWhoseFallbackCannotBeCreated()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-a"));
            return V.Component(FallsBackToARefusedElementOverAFrameThrower, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackCannotBeCreatedBelowAnotherBoundary_When_ItsSwapForAFrameCallbacksErrorRemovesAnElementThatThrowsAsItDetaches_Then_TheBoundaryAboveReportsBothErrors()
        {
            // Arrange — the frame callback takes its baseline on the panel's first pass, which throws nothing
            var log = new EventLog();
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, UseFrameFakeClockHost.ReadFakeClock);
            using var mounted = Mount(log, V.Component(CatchesForABoundaryWhoseFallbackCannotBeCreated, key: "a"));
            mounted.FlushEffectsForTest();
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            log.Clear();
            LogAssert.Expect(LogType.Error, new Regex("reconciling the fallback UI threw"));
            LogAssert.Expect(LogType.Error, new Regex(@"\[ErrorBoundary\] An exception occurred"));
            LogAssert.Expect(LogType.Exception, new Regex("thrown by the constructor"));

            // Act
            UseFrameFakeClockHost.Ms += 16;
            RecordingWhatItThrows(() => EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel), log.Add);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:A:thrown by the constructor caught:A:detach:T"));
        }

        private sealed record Items(string[] Names);

        // R1 alone throws, so which rows a range keeps decides whether a case has the thrower leave or stay.
        private static VNode ARowFor(string item)
            => item == "R1" ? V.Custom<DetachThrower>(name: item, key: item) : V.Div(name: item, key: item);

        [Component]
        private static VNode RendersAListOf(Items props)
            => V.VirtualList(items: props.Names, keySelector: item => item, itemHeight: 50f, renderer: ARowFor, overscan: 0);

        [Component(IsErrorBoundary = true, DisplayName = "C")]
        private static VNode HoldsAListRendererOf(Items props)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-c"));
            return V.Component(RendersAListOf, props, key: "list");
        }

        [Component]
        private static VNode HandsTheListItsItems()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Component(HoldsAListRendererOf, new Items(shown ? new[] { "R1", "R2" } : new[] { "R2" }), key: "c");
        }

        // EditMode runs no layout, so the list is given the range its scroll would give it, rows of it tall.
        private void ShowTheListsRows(MountedTree mounted, float scrollY, int rows)
            => mounted.Root.Reconciler!.Context.VirtualListControllers[_mountPoint.Q<ScrollView>()]
                .UpdateVisibleRange(scrollY: scrollY, viewportHeight: 50f * rows);

        // A host's update renders the list's range again only for a viewport the list has measured, which a layout pass
        // measures and EditMode runs none of, so the measurement is written as that pass would write it.
        private void GiveTheListAViewport(MountedTree mounted, int rows)
            => typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.SetValue(mounted.Root.Reconciler!.Context.VirtualListControllers[_mountPoint.Q<ScrollView>()], 50f * rows);

        [Test]
        public void Given_ABoundaryBetweenTheUpdatedComponentAndTheComponentRenderingAList_When_TheUpdateDropsARowThatThrowsAsItDetaches_Then_TheBoundaryReportsIt()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(HandsTheListItsItems, key: "parent"));
            GiveTheListAViewport(mounted, rows: 2);
            ShowTheListsRows(mounted, scrollY: 0f, rows: 2);
            mounted.DrainForTest();
            var shown = _mountPoint.Q<DetachThrower>("R1") != null;
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — where the list never showed the row there was nothing to drop, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "R1 was never shown", Is.EqualTo("caught:C:detach:R1"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "C")]
        private static VNode HoldsAListRendererOfThreeRows()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-c"));
            return V.Component(RendersAListOf, new Items(new[] { "R1", "R2", "R3" }), key: "list");
        }

        [Test]
        public void Given_ABoundaryAboveTheComponentRenderingAList_When_AScrollTakesOutARowThatThrowsAsItDetaches_Then_TheBoundaryReportsIt()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(HoldsAListRendererOfThreeRows, key: "c"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            log.Clear();

            // Act
            RecordingWhatItThrows(() => ShowTheListsRows(mounted, scrollY: 50f, rows: 1), log.Add);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:C:detach:R1"));
        }

        [Test]
        public void Given_ABoundaryAboveTheComponentRenderingAList_When_AScrollKeepsARowThatThrowsAsItDetaches_Then_NothingIsThrownOrCaught()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(HoldsAListRendererOfThreeRows, key: "c"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 2);
            mounted.DrainForTest();
            var shown = _mountPoint.Q<DetachThrower>("R1") != null;
            log.Clear();

            // Act
            RecordingWhatItThrows(() => ShowTheListsRows(mounted, scrollY: 0f, rows: 3), log.Add);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — where the list never showed the row there was nothing to keep, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "R1 was never shown", Is.EqualTo(""));
        }

        [Component]
        private static VNode EmptiesTheListOnceHidden()
        {
            var (shown, _) = EventLog.UseState("Shown", true);
            return V.Component(HoldsAListRendererOf, new Items(shown ? new[] { "R1", "R2" } : Array.Empty<string>()), key: "c");
        }

        [Test]
        public void Given_ABoundaryBetweenTheUpdatedComponentAndTheComponentRenderingAList_When_TheUpdateEmptiesTheListOfARowThatThrowsAsItDetaches_Then_TheBoundaryReportsIt()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(EmptiesTheListOnceHidden, key: "parent"));
            GiveTheListAViewport(mounted, rows: 2);
            ShowTheListsRows(mounted, scrollY: 0f, rows: 2);
            mounted.DrainForTest();
            var shown = _mountPoint.Q<DetachThrower>("R1") != null;
            log.Clear();

            // Act
            log.Setter<bool>("Shown").Invoke(false);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — where the list never showed the row there was nothing to empty it of, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "R1 was never shown", Is.EqualTo("caught:C:detach:R1"));
        }

        private static VNode ARowOrAThrowFor(string item)
            => item == "Unrenderable" ? throw new InvalidOperationException("render:" + item) : ARowFor(item);

        [Component]
        private static VNode RendersAListOfARowAndOneItCannotRender()
            => V.VirtualList(items: new[] { "R1", "Unrenderable" }, keySelector: item => item, itemHeight: 50f,
                renderer: ARowOrAThrowFor, overscan: 0);

        [Component(IsErrorBoundary = true, DisplayName = "C")]
        private static VNode HoldsAListRendererOfARowAndOneItCannotRender()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-c"));
            return V.Component(RendersAListOfARowAndOneItCannotRender, key: "list");
        }

        [Test]
        public void Given_ABoundaryAboveTheComponentRenderingAList_When_AScrollsRangeFailsToRenderAndClearsARowThatThrowsAsItDetaches_Then_TheBoundaryReportsTheDetach()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(HoldsAListRendererOfARowAndOneItCannotRender, key: "c"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            log.Clear();

            // Act — what the renderer throws leaves the scroll (PlaceRows), and is not what this case reads
            RecordingWhatItThrows(() => ShowTheListsRows(mounted, scrollY: 50f, rows: 1),
                thrown => { if (thrown != "threw:render:Unrenderable") log.Add(thrown); });
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:C:detach:R1"));
        }

        private static readonly string[] s_oneRow = { "W" };

        [Component(Compiler = false)]
        private static VNode ARowWhoseEffectCleanupThrows()
        {
            Hooks.UseLayoutEffect((Func<Action>)(() => () =>
            {
                if (s_armed) throw new InvalidOperationException("cleanup:W");
            }), Array.Empty<object>());
            return V.Div(name: "W");
        }

        private static readonly Func<VisualElement, Action> s_rowRefCleanupThrows = _ => () =>
        {
            if (s_armed) throw new InvalidOperationException("ref:W");
        };

        [Component(Compiler = false)]
        private static VNode ARowWhoseRefCleanupThrows() => V.Div(name: "W", refCallback: s_rowRefCleanupThrows);

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAThrowerOverAFrameThrowerBesideAListRow()
        {
            Hooks.UseFallback(_ => V.Component(ThrowsAsTheFallback, key: "fallback"));
            return V.Fragment(
                V.VirtualList(items: s_oneRow, keySelector: item => item, itemHeight: 50f,
                    renderer: _ => V.Component(ARowWhoseEffectCleanupThrows, key: "w"), overscan: 0, key: "list"),
                V.Component(ThrowsOnAFrame, key: "child"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "A")]
        private static VNode CatchesForABoundaryWhoseFallbackThrowsBesideAListRow()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-a"));
            return V.Component(FallsBackToAThrowerOverAFrameThrowerBesideAListRow, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackThrowsBelowAnotherBoundary_When_ItsSwapForAFrameCallbacksErrorTakesDownAListRowWhoseEffectCleanupThrows_Then_TheBoundaryAboveReportsBothErrors()
        {
            // Arrange — the frame callback takes its baseline on the panel's first pass, which throws nothing
            var log = new EventLog();
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, UseFrameFakeClockHost.ReadFakeClock);
            using var mounted = Mount(log, V.Component(CatchesForABoundaryWhoseFallbackThrowsBesideAListRow, key: "a"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.FlushEffectsForTest();
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            var shown = _mountPoint.Q<VisualElement>("W") != null;
            log.Clear();

            // Act
            UseFrameFakeClockHost.Ms += 16;
            RecordingWhatItThrows(() => EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel), log.Add);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — where the list never showed the row the swap had none to take down, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "W was never shown",
                Is.EqualTo("caught:A:render:Fallback caught:A:cleanup:W"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAThrowerOverAnUpdatingChildBesideAListRow()
        {
            Hooks.UseFallback(_ => V.Component(ThrowsAsTheFallback, key: "fallback"));
            return V.Fragment(
                V.VirtualList(items: s_oneRow, keySelector: item => item, itemHeight: 50f,
                    renderer: _ => V.Component(ARowWhoseRefCleanupThrows, key: "w"), overscan: 0, key: "list"),
                V.Component(ThrowsOnItsOwnUpdate, key: "child"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "A")]
        private static VNode CatchesForABoundaryWhoseFallbackThrowsOverAnUpdatingChild()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-a"));
            return V.Component(FallsBackToAThrowerOverAnUpdatingChildBesideAListRow, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackThrowsBelowAnotherBoundary_When_ItsSwapForAChildsOwnRenderErrorTakesDownAListRowWhoseRefCleanupThrows_Then_TheBoundaryAboveReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(CatchesForABoundaryWhoseFallbackThrowsOverAnUpdatingChild, key: "a"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            var shown = _mountPoint.Q<VisualElement>("W") != null;
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — where the list never showed the row the swap had none to take down, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "W was never shown",
                Is.EqualTo("caught:A:render:Fallback caught:A:ref:W"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CatchesOverAListRowWithAFallbackThatThrows()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Component(ThrowsAsTheFallback, key: "fallback"));
            return V.Fragment(
                V.VirtualList(items: s_oneRow, keySelector: item => item, itemHeight: 50f,
                    renderer: _ => V.Component(ARowWhoseRefCleanupThrows, key: "w"), overscan: 0, key: "list"),
                V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "A")]
        private static VNode CatchesForABoundaryWhoseOwnRenderCatchesOverAListRow()
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-a"));
            return V.Component(CatchesOverAListRowWithAFallbackThatThrows, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackThrowsBelowAnotherBoundary_When_ItsOwnRenderCatchesAChildsRenderErrorAndTakesDownAListRowWhoseRefCleanupThrows_Then_TheBoundaryAboveReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(CatchesForABoundaryWhoseOwnRenderCatchesOverAListRow, key: "a"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            var shown = _mountPoint.Q<VisualElement>("W") != null;
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — where the list never showed the row the swap had none to take down, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "W was never shown",
                Is.EqualTo("caught:A:render:Fallback caught:A:ref:W"));
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackThrowsBelowAnotherBoundary_When_TheBoundaryAboveTakesWhatItsSwapTookDown_Then_TheReportsComponentStackStartsAtTheComponentThatThrew()
        {
            // Arrange — the frame callback takes its baseline on the panel's first pass, which throws nothing
            var log = new EventLog();
            string stack = null;
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, UseFrameFakeClockHost.ReadFakeClock);
            using var mounted = V.Mount(_mountPoint, log.Provide(V.Component(CatchesForABoundaryWhoseFallbackThrowsBesideAListRow, key: "a")),
                new MountOptions
                {
                    OnCaughtError = (error, info) =>
                    {
                        if (error.Message == "cleanup:W") stack = info.ComponentStack.Split('\n')[0].Trim();
                    },
                });
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.FlushEffectsForTest();
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);

            // Act
            UseFrameFakeClockHost.Ms += 16;
            RecordingWhatItThrows(() => EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel), log.Add);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — a cleanup error never reported leaves the stack null
            Assert.That(stack, Is.EqualTo("at FallbackSwapTakedownErrorTests.ARowWhoseEffectCleanupThrows"));
        }

        private static readonly Func<VisualElement, Action> s_droppedRefCleanupThrows = _ => () =>
        {
            if (s_armed) throw new InvalidOperationException("ref:D");
        };

        // A ref dropped by a patch is cleaned up as the walk patches its element, so its error swaps this boundary's
        // fallback in inside the walk of the boundary above.
        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAThrowerOverADroppedRefBesideAListRow(bool dropped)
        {
            Hooks.UseFallback(_ => V.Component(ThrowsAsTheFallback, key: "fallback"));
            return V.Fragment(
                V.VirtualList(items: s_oneRow, keySelector: item => item, itemHeight: 50f,
                    renderer: _ => V.Component(ARowWhoseRefCleanupThrows, key: "w"), overscan: 0, key: "list"),
                V.Div(name: "D", refCallback: dropped ? null : s_droppedRefCleanupThrows, key: "d"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "A")]
        private static VNode CatchesInItsOwnWalkForABoundaryWhoseFallbackThrows()
        {
            var (dropped, _) = EventLog.UseState("Dropped", false);
            Hooks.UseFallback(_ => V.Label(text: "fallback-a"));
            return V.Component(FallsBackToAThrowerOverADroppedRefBesideAListRow, dropped, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackThrowsInsideTheWalkOfAnotherBoundary_When_ItsSwapTakesDownAListRowWhoseRefCleanupThrows_Then_TheBoundaryAboveReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(CatchesInItsOwnWalkForABoundaryWhoseFallbackThrows, key: "a"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            var shown = _mountPoint.Q<VisualElement>("W") != null;
            log.Clear();

            // Act
            log.Setter<bool>("Dropped").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — where the list never showed the row the swap had none to take down, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "W was never shown",
                Is.EqualTo("caught:A:render:Fallback caught:A:ref:W"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "A")]
        private static VNode CatchesForABoundaryWhoseFallbackThrowsOverADroppedRef(bool dropped)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback-a"));
            return V.Component(FallsBackToAThrowerOverADroppedRefBesideAListRow, dropped, key: "b");
        }

        // Its update expands the boundary above inline, so that boundary catches in this component's walk, which leaves
        // the swapping boundary standing as an old fiber until the walk's own deletion.
        [Component]
        private static VNode HandsTheBoundariesWhetherTheRefIsDropped()
        {
            var (dropped, _) = EventLog.UseState("Dropped", false);
            return V.Component(CatchesForABoundaryWhoseFallbackThrowsOverADroppedRef, dropped, key: "a");
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackThrowsInsideAWalkThatExpandsTheBoundaryAbove_When_ItsSwapTakesDownAListRowWhoseRefCleanupThrows_Then_TheBoundaryAboveReportsBothErrors()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = Mount(log, V.Component(HandsTheBoundariesWhetherTheRefIsDropped, key: "parent"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            var shown = _mountPoint.Q<VisualElement>("W") != null;
            log.Clear();

            // Act
            log.Setter<bool>("Dropped").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — where the list never showed the row the swap had none to take down, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "W was never shown",
                Is.EqualTo("caught:A:render:Fallback caught:A:ref:W"));
        }

        private static VelvetTaskCompletionSource<int> s_pendingRead;

        [Component]
        private static VNode ReadsThePendingRead()
        {
            Hooks.Use(() => s_pendingRead.Task, "read");
            return V.Label(text: "fallback-a");
        }

        [Component(Compiler = false, IsErrorBoundary = true, DisplayName = "A")]
        private static VNode CatchesInItsOwnWalkWithAFallbackThatSuspends()
        {
            var (dropped, _) = EventLog.UseState("Dropped", false);
            Hooks.UseFallback(_ => V.Component(ReadsThePendingRead, key: "fallback"));
            return V.Component(FallsBackToAThrowerOverADroppedRefBesideAListRow, dropped, key: "b");
        }

        [Component]
        private static VNode SuspenseAroundABoundaryCatchingInItsOwnWalk()
            => V.Suspense(fallback: V.Div(),
                children: new VNode[] { V.Component(CatchesInItsOwnWalkWithAFallbackThatSuspends, key: "a") });

        [Test]
        public void Given_ABoundaryUnderASuspenseWhoseOwnWalkCatchesTheErrorOfAFallbackBelow_When_ItsOwnFallbackSuspendsAndTheReadResolves_Then_ItReportsTheCatchAndThenWhatTheSwapBelowTookDown()
        {
            // Arrange
            var log = new EventLog();
            s_pendingRead = new VelvetTaskCompletionSource<int>();
            using var mounted = Mount(log, V.Component(SuspenseAroundABoundaryCatchingInItsOwnWalk, key: "s"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            var shown = _mountPoint.Q<VisualElement>("W") != null;
            log.Clear();

            // Act
            log.Setter<bool>("Dropped").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);
            log.Add("|");
            s_pendingRead.TrySetResult(1);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);

            // Assert — where the list never showed the row the swap had none to take down, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "W was never shown",
                Is.EqualTo("| caught:A:render:Fallback caught:A:ref:W"));
        }

        [Component(Compiler = false, IsErrorBoundary = true, DisplayName = "A")]
        private static VNode FallsBackToAPendingReadOverABoundaryOverADroppedRef(bool dropped)
        {
            Hooks.UseFallback(_ => V.Component(ReadsThePendingRead, key: "fallback"));
            return V.Component(FallsBackToAThrowerOverADroppedRefBesideAListRow, dropped, key: "b");
        }

        [Component]
        private static VNode HandsWhetherTheRefIsDroppedToABoundaryWhoseFallbackSuspends()
        {
            var (dropped, _) = EventLog.UseState("Dropped", false);
            return V.Component(FallsBackToAPendingReadOverABoundaryOverADroppedRef, dropped, key: "a");
        }

        [Component]
        private static VNode SuspenseAroundAWalkExpandingABoundary()
            => V.Suspense(fallback: V.Div(),
                children: new VNode[] { V.Component(HandsWhetherTheRefIsDroppedToABoundaryWhoseFallbackSuspends, key: "parent") });

        [Test]
        public void Given_ABoundaryUnderASuspenseThatCatchesTheErrorOfAFallbackBelowInItsParentsWalk_When_ItsOwnFallbackSuspendsAndTheReadResolves_Then_ItReportsTheCatchAndThenWhatTheSwapBelowTookDown()
        {
            // Arrange
            var log = new EventLog();
            s_pendingRead = new VelvetTaskCompletionSource<int>();
            using var mounted = Mount(log, V.Component(SuspenseAroundAWalkExpandingABoundary, key: "s"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            var shown = _mountPoint.Q<VisualElement>("W") != null;
            log.Clear();

            // Act
            log.Setter<bool>("Dropped").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);
            log.Add("|");
            s_pendingRead.TrySetResult(1);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);

            // Assert — where the list never showed the row the swap had none to take down, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "W was never shown",
                Is.EqualTo("| caught:A:render:Fallback caught:A:ref:W"));
        }

        [Component(Compiler = false, IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAPendingReadOverAnUpdatingChildBesideAListRow()
        {
            Hooks.UseFallback(_ => V.Component(ReadsThePendingRead, key: "fallback"));
            return V.Fragment(
                V.VirtualList(items: s_oneRow, keySelector: item => item, itemHeight: 50f,
                    renderer: _ => V.Component(ARowWhoseEffectCleanupThrows, key: "w"), overscan: 0, key: "list"),
                V.Component(ThrowsOnItsOwnUpdate, key: "child"));
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackSuspendsWithNoSuspenseAbove_When_ItsSwapForAChildsOwnRenderErrorTakesDownAListRowWhoseEffectCleanupThrowsAndTheReadResolves_Then_ItReportsTheCatchAndThenTheCleanupsError()
        {
            // Arrange
            var log = new EventLog();
            s_pendingRead = new VelvetTaskCompletionSource<int>();
            using var mounted = Mount(log, V.Component(FallsBackToAPendingReadOverAnUpdatingChildBesideAListRow, key: "b"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            var shown = _mountPoint.Q<VisualElement>("W") != null;
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);
            log.Add("|");
            s_pendingRead.TrySetResult(1);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);

            // Assert — where the list never showed the row the swap had none to take down, so that reads as a sentinel
            Assert.That(shown ? log.ToString() : "W was never shown",
                Is.EqualTo("| caught:B:render:Child caught:B:cleanup:W"));
        }

        private static bool s_rowCleanupThrown;
        private static ErrorBoundaryReset s_resetA;

        // Throws from its first layout-effect cleanup alone, so a later takedown of a row mounted again throws nothing.
        [Component(Compiler = false)]
        private static VNode ARowWhoseFirstEffectCleanupThrows()
        {
            Hooks.UseLayoutEffect((Func<Action>)(() => () =>
            {
                if (!s_armed || s_rowCleanupThrown) return;
                s_rowCleanupThrown = true;
                throw new InvalidOperationException("cleanup:R");
            }), Array.Empty<object>());
            return V.Div(name: "R");
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAThrowerOverADroppedRef(bool dropped)
        {
            Hooks.UseFallback(_ => V.Component(ThrowsAsTheFallback, key: "fallback"));
            return V.Div(name: "D", refCallback: dropped ? null : s_droppedRefCleanupThrows, key: "d");
        }

        [Component(Compiler = false, IsErrorBoundary = true, DisplayName = "A")]
        private static VNode ResettableWithAFallbackThatSuspendsOverAListRow()
        {
            s_resetA = FiberAmbientStack.Current!.ResetHandle;
            var (dropped, _) = EventLog.UseState("Dropped", false);
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Component(ReadsThePendingRead, key: "fallback"));
            return V.Fragment(
                V.Component(FallsBackToAThrowerOverADroppedRef, dropped, key: "b"),
                V.VirtualList(items: s_oneRow, keySelector: item => item, itemHeight: 50f,
                    renderer: _ => V.Component(ARowWhoseFirstEffectCleanupThrows, key: "r"), overscan: 0, key: "list"),
                V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        [Test]
        public void Given_ABoundaryHoldingACatchWhoseFallbackSuspendedAfterItsSwapTookARowsCleanupError_When_ItIsResetAndLaterCatchesAnotherError_Then_ItReportsOnlyTheLaterError()
        {
            // Arrange
            var log = new EventLog();
            s_pendingRead = new VelvetTaskCompletionSource<int>();
            s_rowCleanupThrown = false;
            using var mounted = Mount(log, V.Component(ResettableWithAFallbackThatSuspendsOverAListRow, key: "a"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            log.Setter<bool>("Dropped").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);
            s_resetA.Invoke();
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);
            s_pendingRead.TrySetResult(1);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);
            var thrown = s_rowCleanupThrown;
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — where the row's cleanup never threw there was nothing to leave behind, so that reads as a sentinel
            Assert.That(thrown ? log.ToString() : "the row's cleanup never threw",
                Is.EqualTo("caught:A:render:Child"));
        }

        private static bool s_siblingReads;
        private static StateUpdater<int> s_rerenderSibling;
        private static VelvetTaskCompletionSource<int> s_siblingRead;
        private static VelvetTaskCompletionSource<int> s_doneRead;

        // Reads a value already there until asked to read the pending one, under a key of its own for each.
        [Component(Compiler = false)]
        private static VNode ReadsAPendingValueOnceAsked()
        {
            // The boundary's retry bails out on a sibling with nothing to update, so it takes an update to read in that render.
            var (_, rerender) = Hooks.UseState(0);
            s_rerenderSibling = rerender;
            Hooks.Use(() => s_siblingReads ? s_siblingRead.Task : s_doneRead.Task, s_siblingReads);
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode SuspenseAroundAHoldingBoundaryAndASibling()
            => V.Suspense(fallback: V.Div(), children: new VNode[]
            {
                V.Component(ResettableWithAFallbackThatSuspendsOverAListRow, key: "a"),
                V.Component(ReadsAPendingValueOnceAsked, key: "sibling"),
            });

        // GREEN_ON_BASE(characterization): the base renders the sibling with the boundary's body, update or none.
        // What the update pins is that the sibling still reads in the render that reveals: drop it and the catches
        // are reported ahead of the sibling's read.
        [Test]
        public void Given_ABoundaryUnderASuspenseHoldingACatchWhoseSwapTookARowsCleanupError_When_ASiblingSuspendsInTheRenderThatRevealsIt_Then_ItReportsTheCatchAndThenTheCleanupsErrorOnceTheSiblingsReadResolves()
        {
            // Arrange
            var log = new EventLog();
            s_pendingRead = new VelvetTaskCompletionSource<int>();
            s_siblingRead = new VelvetTaskCompletionSource<int>();
            s_doneRead = new VelvetTaskCompletionSource<int>();
            s_doneRead.TrySetResult(0);
            s_siblingReads = false;
            s_rowCleanupThrown = false;
            using var mounted = Mount(log, V.Component(SuspenseAroundAHoldingBoundaryAndASibling, key: "s"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<bool>("Dropped").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);
            s_siblingReads = true;
            s_rerenderSibling.Invoke(1);
            s_pendingRead.TrySetResult(1);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);
            log.Add("|");
            s_siblingRead.TrySetResult(2);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);

            // Assert — where the row's cleanup never threw the swap took nothing, so that reads as a sentinel
            Assert.That(s_rowCleanupThrown ? log.ToString() : "the row's cleanup never threw",
                Is.EqualTo("| caught:A:render:Fallback caught:A:cleanup:R"));
        }

        [Component(Compiler = false, IsErrorBoundary = true, DisplayName = "A")]
        private static VNode ResettableWithAFallbackThatSuspendsOverALayoutEffectThrower()
        {
            s_resetA = FiberAmbientStack.Current!.ResetHandle;
            var (later, _) = EventLog.UseState("Later", false);
            Hooks.UseFallback(_ => V.Component(ReadsThePendingRead, key: "fallback"));
            return V.Fragment(
                V.VirtualList(items: s_oneRow, keySelector: item => item, itemHeight: 50f,
                    renderer: _ => V.Component(ARowWhoseFirstEffectCleanupThrows, key: "r"), overscan: 0, key: "list"),
                V.Component(ThrowsInALayoutEffectOnItsOwnUpdate, key: "effect"),
                V.Component(ThrowsInRenderWhen, later, key: "child"));
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackSuspendedForACapturedErrorAfterTakingARowsCleanupError_When_ItIsResetAndLaterCatchesAnotherError_Then_ItReportsOnlyTheLaterError()
        {
            // Arrange
            var log = new EventLog();
            s_pendingRead = new VelvetTaskCompletionSource<int>();
            s_rowCleanupThrown = false;
            using var mounted = Mount(log, V.Component(ResettableWithAFallbackThatSuspendsOverALayoutEffectThrower, key: "a"));
            ShowTheListsRows(mounted, scrollY: 0f, rows: 1);
            mounted.DrainForTest();
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);
            s_resetA.Invoke();
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);
            s_pendingRead.TrySetResult(1);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);
            var thrown = s_rowCleanupThrown;
            log.Clear();

            // Act
            log.Setter<bool>("Later").Invoke(true);
            RecordingWhatItThrows(mounted.GetSchedulerForTest().DrainImmediateForTest, log.Add);

            // Assert — where the row's cleanup never threw there was nothing to leave behind, so that reads as a sentinel
            Assert.That(thrown ? log.ToString() : "the row's cleanup never threw",
                Is.EqualTo("caught:A:render:Child"));
        }

        private static bool s_retryThrown;

        // Reads the pending value, then throws from its first render holding it and no later one.
        [Component(Compiler = false)]
        private static VNode ThrowsOnceAfterThePendingRead()
        {
            Hooks.Use(() => s_pendingRead.Task, "pending");
            if (s_retryThrown) return V.Label(text: "read");
            s_retryThrown = true;
            throw new InvalidOperationException("render:Fallback");
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAReadThatThenThrows()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Component(ThrowsOnceAfterThePendingRead, key: "fallback"));
            return V.Component(ThrowsInRenderWhen, throws, key: "child");
        }

        [Component(IsErrorBoundary = true, DisplayName = "O")]
        private static VNode AboveABoundaryWhoseRetryThrows()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer"));
            return V.Component(FallsBackToAReadThatThenThrows, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseFallbackSuspended_When_TheFallbacksContentThrowsOnTheRetry_Then_TheBoundaryAboveCatchesThatErrorAlone()
        {
            // Arrange
            var log = new EventLog();
            s_pendingRead = new VelvetTaskCompletionSource<int>();
            s_retryThrown = false;
            using var mounted = Mount(log, V.Component(AboveABoundaryWhoseRetryThrows, key: "o"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);
            s_pendingRead.TrySetResult(1);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:O:render:Fallback"));
        }

        private static readonly HashSet<string> s_thrownFromLayout = new();

        [Component(Compiler = false)]
        private static VNode ThrowsOnceFromALayoutEffectNamed(string name)
        {
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (name == null || !s_thrownFromLayout.Add(name)) return null;
                throw new InvalidOperationException("layout:" + name);
            }), new object[] { name });
            return V.Div();
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode CatchesTwoLayoutErrorsWithAFallbackThatSuspends()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Component(ReadsThePendingRead, key: "fallback"));
            return V.Fragment(
                V.Component(ThrowsOnceFromALayoutEffectNamed, throws ? "one" : null, key: "one"),
                V.Component(ThrowsOnceFromALayoutEffectNamed, throws ? "two" : null, key: "two"));
        }

        [Component(Compiler = false)]
        private static VNode SuspenseAroundABoundaryOfTwoCapturesAndASibling()
            => V.Suspense(fallback: V.Div(), children: new VNode[]
            {
                V.Component(CatchesTwoLayoutErrorsWithAFallbackThatSuspends, key: "a"),
                V.Component(ReadsAPendingValueOnceAsked, key: "sibling"),
            });

        // GREEN_ON_BASE(characterization): the base renders the sibling with the boundary's body, update or none.
        // What the update pins is that the sibling still reads in the render that reveals: drop it and the catches
        // are reported ahead of the sibling's read.
        [Test]
        public void Given_ABoundaryUnderASuspenseHoldingTwoCapturedErrors_When_ASiblingSuspendsInTheRenderThatRevealsIt_Then_ItReportsBothOnceTheSiblingsReadResolves()
        {
            // Arrange
            var log = new EventLog();
            s_pendingRead = new VelvetTaskCompletionSource<int>();
            s_siblingRead = new VelvetTaskCompletionSource<int>();
            s_doneRead = new VelvetTaskCompletionSource<int>();
            s_doneRead.TrySetResult(0);
            s_siblingReads = false;
            s_thrownFromLayout.Clear();
            using var mounted = Mount(log, V.Component(SuspenseAroundABoundaryOfTwoCapturesAndASibling, key: "s"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);
            s_siblingReads = true;
            s_rerenderSibling.Invoke(1);
            s_pendingRead.TrySetResult(1);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);
            log.Add("|");
            s_siblingRead.TrySetResult(2);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("| caught:B:layout:one caught:B:layout:two"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAReadThatThenThrowsOverADetachThrower()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Component(ThrowsOnceAfterThePendingRead, key: "fallback"));
            return V.Fragment(
                V.Custom<FirstDetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsInRenderWhen, throws, key: "child"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "O")]
        private static VNode AboveABoundaryWhoseRetryThrowsOverADetachThrower()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer"));
            return V.Component(FallsBackToAReadThatThenThrowsOverADetachThrower, key: "b");
        }

        [Test]
        public void Given_ABoundaryWhoseSuspendedFallbacksSwapTookADetachError_When_TheFallbacksContentThrowsOnTheRetry_Then_TheBoundaryAboveReportsBoth()
        {
            // Arrange
            var log = new EventLog();
            s_pendingRead = new VelvetTaskCompletionSource<int>();
            s_retryThrown = false;
            using var mounted = Mount(log, V.Component(AboveABoundaryWhoseRetryThrowsOverADetachThrower, key: "o"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);
            s_pendingRead.TrySetResult(1);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:O:render:Fallback caught:O:detach:T"));
        }

        // Throws from its first render and no later one, so a boundary that caught it would show it on its next.
        [Component(Compiler = false)]
        private static VNode ThrowsOnceAsAFallback()
        {
            if (s_retryThrown) return V.Label(text: "shown");
            s_retryThrown = true;
            throw new InvalidOperationException("render:Fallback");
        }

        [Component(IsErrorBoundary = true, DisplayName = "B")]
        private static VNode FallsBackToAThrowerForALayoutErrorOverADetachThrower()
        {
            var (throws, _) = EventLog.UseState("Throws", false);
            Hooks.UseFallback(_ => V.Component(ThrowsOnceAsAFallback, key: "fallback"));
            return V.Fragment(
                V.Custom<FirstDetachThrower>(name: "T", key: "thrower"),
                V.Component(ThrowsOnceFromALayoutEffectNamed, throws ? "child" : null, key: "child"));
        }

        [Component(IsErrorBoundary = true, DisplayName = "O")]
        private static VNode AboveABoundaryWhoseCapturedCatchFallbackThrows()
        {
            Hooks.UseFallback(_ => V.Label(text: "outer"));
            return V.Component(FallsBackToAThrowerForALayoutErrorOverADetachThrower, key: "b");
        }

        [Test]
        public void Given_ABoundaryShowingAFallbackForACapturedError_When_TheFallbacksContentThrowsAsItFirstRenders_Then_TheBoundaryAboveReportsThatErrorAndTheTakedowns()
        {
            // Arrange
            var log = new EventLog();
            s_thrownFromLayout.Clear();
            s_retryThrown = false;
            using var mounted = Mount(log, V.Component(AboveABoundaryWhoseCapturedCatchFallbackThrows, key: "o"));
            log.Clear();

            // Act
            log.Setter<bool>("Throws").Invoke(true);
            RecordingWhatItThrows(mounted.DrainForTest, log.Add);

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:O:render:Fallback caught:O:detach:T"));
        }
    }
}
