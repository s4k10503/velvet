using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a re-render leaves what it patches as committed until the commit: a component rendered later in
    /// the same pass still reads the clip wrapper, the <c>V.VirtualList</c> and its ref as they were.
    /// </summary>
    [TestFixture]
    internal sealed class WalkWritesWaitForCommitTests : PanelTestBase
    {
        private const float ItemHeight = 40f;

        private static StateUpdater<bool> s_setChanged;
        private static Func<object> s_read;
        private static object s_seen;
        private static Ref<VirtualListHandle> s_firstRef;
        private static Ref<VirtualListHandle> s_secondRef;

        private enum Change
        {
            Axis,
            Count,
            Append,
            Ref,
        }

        private static Change s_change;

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();
            s_read = null;
            s_seen = null;
            s_firstRef = new Ref<VirtualListHandle>();
            s_secondRef = new Ref<VirtualListHandle>();
        }

        [Test]
        public void Given_AList_When_ARerenderFlipsItsAxis_Then_TheRenderReadsItsOldScrollMode()
        {
            // Arrange
            var list = MountList(Change.Axis);
            s_read = () => list.mode;

            // Act
            Rerender();

            // Assert
            Assert.That(s_seen, Is.EqualTo(ScrollViewMode.Vertical));
        }

        [Test]
        public void Given_AList_When_ARerenderShortensIt_Then_TheRenderReadsItsOldSpacer()
        {
            // Arrange
            var list = MountList(Change.Count);
            var spacer = list.contentContainer.ElementAt(0);
            s_read = () => spacer.style.height.value.value;

            // Act
            Rerender();

            // Assert
            Assert.That(s_seen, Is.EqualTo(100 * ItemHeight));
        }

        [Test]
        public void Given_AList_When_ARerenderFlipsItsAxis_Then_TheRenderReadsAKeptRowsOldHeight()
        {
            // Arrange
            var row = MountList(Change.Axis).contentContainer.ElementAt(1).ElementAt(0);
            s_read = () => row.style.height.value.value;

            // Act
            Rerender();

            // Assert
            Assert.That(s_seen, Is.EqualTo(ItemHeight));
        }

        [Test]
        public void Given_AList_When_ARerenderFlipsItsAxis_Then_TheRenderReadsNoWidthOnAKeptRow()
        {
            // Arrange
            var row = MountList(Change.Axis).contentContainer.ElementAt(1).ElementAt(0);
            s_read = () => row.style.width.keyword;

            // Act
            Rerender();

            // Assert
            Assert.That(s_seen, Is.EqualTo(StyleKeyword.Null));
        }

        [Test]
        public void Given_AList_When_ARerenderFlipsItsAxis_Then_TheRenderReadsItsRowsStillStacked()
        {
            // Arrange
            var rows = MountList(Change.Axis).contentContainer.ElementAt(1);
            s_read = () => rows.style.flexDirection.keyword;

            // Act
            Rerender();

            // Assert
            Assert.That(s_seen, Is.EqualTo(StyleKeyword.Null));
        }

        [Test]
        public void Given_AList_When_ARerenderGivesItAnotherRef_Then_TheRenderReadsTheOldRefStillAttached()
        {
            // Arrange
            MountList(Change.Ref);
            var handle = s_firstRef.Current;
            s_read = () => s_firstRef.Current;

            // Act
            Rerender();

            // Assert — the sentinel where the mount attached no handle
            Assert.That(handle != null ? s_seen : new object(), Is.SameAs(handle));
        }

        [Test]
        public void Given_AList_When_ARerenderAppendsARow_Then_TheRenderReadsTheOldLastRowStillLast()
        {
            // Arrange
            var row = MountList(Change.Append).contentContainer.ElementAt(1).ElementAt(1);
            s_read = () => row.ClassListContains("bg-mark");

            // Act
            Rerender();

            // Assert
            Assert.That(s_seen, Is.EqualTo(true));
        }

        [Test]
        public void Given_ASizedElement_When_ARerenderClipsIt_Then_TheRenderReadsItsWidthOnIt()
        {
            // Arrange
            var box = MountBox(clippedFirst: false);
            s_read = () => box.style.width.value.value;

            // Act
            Rerender();

            // Assert
            Assert.That(s_seen, Is.EqualTo(100f));
        }

        [Test]
        public void Given_AClippedElement_When_ARerenderUnclipsIt_Then_TheRenderReadsItStillNeutral()
        {
            // Arrange
            var box = MountBox(clippedFirst: true);
            s_read = () => box.style.width.keyword;

            // Act
            Rerender();

            // Assert
            Assert.That(s_seen, Is.EqualTo(StyleKeyword.Auto));
        }

        [Test]
        public void Given_AClippedElement_When_ARerenderUnclipsIt_Then_TheRenderReadsItStillMasked()
        {
            // Arrange — clipped by a patch of a laid-out box, which bakes the mask as it wraps
            var box = MountBox(clippedFirst: false);
            Rerender();
            var wrapper = box.hierarchy.parent;
            var mask = wrapper.style.backgroundImage.value.vectorImage;
            // Asked ahead of the act: the unwrap destroys the image, which then compares equal to null.
            var baked = mask != null;
            s_read = () => wrapper.style.backgroundImage.value.vectorImage;

            // Act
            s_setChanged.Invoke(false);
            _mounted.FlushStateForTest();

            // Assert — the sentinel where the patch baked no mask
            Assert.That(baked ? s_seen : new object(), Is.SameAs(mask));
        }

        private ScrollView MountList(Change change)
        {
            s_change = change;
            _mounted = V.Mount(_window.rootVisualElement, V.Component(ListHostRender));
            ForcePanelUpdate(_window.rootVisualElement.panel);
            _mounted.FlushStateForTest();
            return _window.rootVisualElement.Q<ScrollView>("list");
        }

        private VisualElement MountBox(bool clippedFirst)
        {
            _mounted = V.Mount(_window.rootVisualElement,
                V.Component(clippedFirst ? UnclippingRender : ClippingRender));
            ForcePanelUpdate(_window.rootVisualElement.panel);
            return _window.rootVisualElement.Q<VisualElement>("box");
        }

        private void Rerender()
        {
            s_setChanged.Invoke(true);
            _mounted.FlushStateForTest();
        }

        [Component(Compiler = false)]
        private static VNode ProbeRender()
        {
            if (s_read != null) s_seen = s_read();
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode ListHostRender()
        {
            var (changed, setChanged) = Hooks.UseState(false);
            s_setChanged = setChanged;
            var count = s_change switch
            {
                Change.Count => changed ? 50 : 100,
                Change.Append => changed ? 3 : 2,
                _ => 100,
            };
            var rowClass = s_change == Change.Append ? "last:bg-mark" : null;
            var listRef = s_change == Change.Ref && changed ? s_secondRef : s_firstRef;
            return V.Div(children: new VNode[]
            {
                V.VirtualList(Enumerable.Range(0, count).Select(i => "item-" + i).ToArray(), item => item,
                    itemHeight: ItemHeight, renderer: item => V.Div(name: item, className: rowClass), overscan: 0,
                    name: "list", className: "w-[200px] h-[200px]", listRef: listRef,
                    horizontal: s_change == Change.Axis && changed),
                V.Component(ProbeRender, key: "probe"),
            });
        }

        [Component(Compiler = false)]
        private static VNode ClippingRender() => Box(clippedFirst: false);

        [Component(Compiler = false)]
        private static VNode UnclippingRender() => Box(clippedFirst: true);

        private static VNode Box(bool clippedFirst)
        {
            var (changed, setChanged) = Hooks.UseState(false);
            s_setChanged = setChanged;
            var clipped = clippedFirst != changed;
            return V.Div(children: new VNode[]
            {
                V.Div(name: "box", className: clipped
                    ? "w-[100px] h-[50px] clip-path-[polygon(50%_0%,100%_100%,0%_100%)]"
                    : "w-[100px] h-[50px]"),
                V.Component(ProbeRender, key: "probe"),
            });
        }
    }

    /// <summary>
    /// Pins the same for a layoutId Motion that takes a correction wrapper while its move is still playing.
    /// </summary>
    [TestFixture]
    internal sealed class LayoutIdReseatWaitsForCommitTests : MotionSimulatedPanelTestsBase
    {
        private static readonly StyleTransitionConfig s_slow =
            new() { Type = TransitionType.Spring, Stiffness = 50f, Damping = 20f, Mass = 1f };

        private static StateUpdater<int> s_setStep;
        private static Func<object> s_read;
        private static object s_seen;

        [Test]
        public void Given_AMovingLayoutIdMotion_When_ARerenderRotatesIt_Then_TheRenderReadsItStillInFlight()
        {
            // Arrange
            s_read = null;
            s_seen = null;
            using var mounted = V.Mount(Root, V.Component(MovingRender, key: "root"));
            Tick();
            s_setStep.Invoke(1);
            mounted.FlushStateForTest();
            Tick();
            var inner = Root.Q<VisualElement>("inner");
            var inFlight = inner.style.translate.value.x.value;
            s_read = () => inner.style.translate.value.x.value;

            // Act
            s_setStep.Invoke(2);
            mounted.FlushStateForTest();

            // Assert — NaN where the move had not started
            Assert.That(inFlight < -50f ? s_seen : float.NaN, Is.EqualTo(inFlight));
        }

        [Component(Compiler = false)]
        private static VNode ProbeRender()
        {
            if (s_read != null) s_seen = s_read();
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode MovingRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            var place = step == 0 ? "left-[0px]" : "left-[200px]";
            var turn = step < 2 ? "" : " rotate-[45deg]";
            return V.Div(children: new VNode[]
            {
                V.Motion(name: "frame", layoutId: "frame", transition: s_slow,
                    className: "absolute left-[0px] top-[0px] w-[400px] h-[100px]",
                    children: new VNode[]
                    {
                        V.Motion(name: "inner", layoutId: "inner", transition: s_slow,
                            className: $"absolute {place} top-[10px] w-[40px] h-[40px]{turn}"),
                    }),
                V.Component(ProbeRender, key: "probe"),
            });
        }
    }
}
