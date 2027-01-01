#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that what Velvet writes to the inline <c>display</c> of an element a <c>V.Suspense</c> keeps hidden waits
    /// for the reveal: the element stays hidden beside the fallback, and shows afterwards what was written last.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenRowDisplayTests
    {
        private const string Clip = "clip-path-[circle(50%)]";

        private HeadlessEditorPanelHost _host = null!;
        private HeadlessEditorPanelHost? _otherHost;
        private MountedTree? _mounted;
        private GameObject _cameraGo = null!;
        private GameObject _targetGo = null!;

        private static Func<int, VNode> s_row = null!;
        private static StateUpdater<int> s_setStep;
        private static StateUpdater<bool> s_setWaits;
        private static VelvetTaskCompletionSource<int> s_source = null!;
        private static int s_layoutEffects;

        [SetUp]
        public void SetUp()
        {
            s_layoutEffects = 0;
            _host = new HeadlessEditorPanelHost();
            _cameraGo = new GameObject("HiddenRowDisplayTestsCamera", typeof(Camera));
            _cameraGo.transform.SetPositionAndRotation(new Vector3(0f, 0f, -10f), Quaternion.identity);
            _targetGo = new GameObject("HiddenRowDisplayTestsTarget");
        }

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            _host.Dispose();
            _otherHost?.Dispose();
            _otherHost = null;
            UnityEngine.Object.DestroyImmediate(_cameraGo);
            UnityEngine.Object.DestroyImmediate(_targetGo);
        }

        // One row a step renders, beside the reader that suspends it, and a draggable outside the Suspense.
        [Component(Compiler = false)]
        private static VNode SceneRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.DndContext(className: "w-[300px] h-[300px]", children: new VNode[]
            {
                V.Draggable("item", name: "item", key: "item", movement: DragMovement.None,
                    className: "absolute left-[0px] top-[0px] w-[50px] h-[50px]"),
                V.Div(name: "container", key: "container", className: "w-[200px] h-[200px]", children: new VNode[]
                {
                    V.Suspense(fallback: V.Label(text: "loading"), children: new[]
                    {
                        s_row(step),
                        V.Component(ReaderRender, key: "reader"),
                    }),
                }),
            });
        }

        [Component]
        private static VNode ReaderRender()
        {
            var (waits, setWaits) = Hooks.UseState(false);
            s_setWaits = setWaits;
            Hooks.Use<int>(_ => waits ? (s_source = new VelvetTaskCompletionSource<int>()).Task : VelvetTask.FromResult(0), waits);
            return V.Label(text: "reader");
        }

        [Component]
        private static VNode InsideRender()
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_layoutEffects++;
                return () => s_layoutEffects--;
            }, Array.Empty<object>());
            return V.Label(text: "inside");
        }

        private void Mount(Func<int, VNode> row)
        {
            s_row = row;
            _mounted = V.Mount(_host.Root, V.Component(SceneRender, key: "scene"));
            EditorPanelTestHelpers.ForcePanelUpdate(_host.Panel);
        }

        private void Settle()
        {
            _mounted!.FlushStateForTest();
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        private void Hide()
        {
            s_setWaits.Invoke(true);
            Settle();
        }

        private void RenderStep(int step)
        {
            s_setStep.Invoke(step);
            Settle();
        }

        private void Reveal()
        {
            s_source.TrySetResult(1);
            Settle();
        }

        private VisualElement Q(string name) => _host.Root.Q<VisualElement>(name);

        // What stands in the row's place, a clip's wrapper included.
        private VisualElement Row => Q("container")[0];

        private VNode Anchored(int step)
            => V.Anchored(_targetGo.transform, camera: _cameraGo.GetComponent<Camera>(), offset: new Vector2(step, 0f), key: "row", name: "anchored");

        // Positioned, the row is lifted in front of the reader's label, so a placeholder stands in its slot. The step
        // makes it follow its target once on the panel.
        private VisualElement MountAnchored(Func<int, VNode> row)
        {
            Mount(row);
            RenderStep(1);
            return Q("anchored").parent;
        }

        // Null where the row is no longer the element in the container.
        private StyleKeyword? DisplayKeywordOf(VisualElement row)
            => ReferenceEquals(row.parent, Q("container")) ? row.style.display.keyword : (StyleKeyword?)null;

        private void PutTheTarget(bool behindTheCamera)
            => _targetGo.transform.position = new Vector3(0f, 0f, behindTheCamera ? -20f : 0f);

        private static VNode Overlay()
            => V.DragOverlay(key: "row", dropAnimation: DndDropAnimation.None, children: new VNode[] { V.Label("ghost", name: "ghost", key: "ghost") });

        private static VNode RawOverlay()
            => V.Div(name: "row", key: "row", props: new FiberElementProps { DragOverlay = new DragOverlaySettings() });

        private static VNode Plain(string? className = null) => V.Div(name: "row", key: "row", className: className);

        // AnchoredDriver.Detach
        [Test]
        public void Given_AHiddenAnchoredRowBehindTheCamera_When_ItStopsBeingAnchored_Then_TheRevealShowsIt()
        {
            // Arrange
            PutTheTarget(behindTheCamera: true);
            var row = MountAnchored(step => step < 2 ? Anchored(step) : V.Div(key: "row"));
            Hide();

            // Act
            RenderStep(2);
            Reveal();

            // Assert
            Assert.That(DisplayKeywordOf(row), Is.EqualTo(StyleKeyword.Null));
        }

        // AnchoredDriver.HideAndClearScale
        [Test]
        public void Given_AHiddenAnchoredRow_When_ItsTargetGoesBehindTheCamera_Then_TheRevealLeavesItHidden()
        {
            // Arrange
            PutTheTarget(behindTheCamera: false);
            var row = MountAnchored(Anchored);
            Hide();

            // Act
            PutTheTarget(behindTheCamera: true);
            RenderStep(2);
            Reveal();

            // Assert
            Assert.That(row.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        // AnchoredDriver.Sync
        [Test]
        public void Given_AHiddenAnchoredRowBehindTheCamera_When_ItsTargetComesInFront_Then_TheRevealShowsIt()
        {
            // Arrange
            PutTheTarget(behindTheCamera: true);
            var row = MountAnchored(Anchored);
            Hide();

            // Act
            PutTheTarget(behindTheCamera: false);
            RenderStep(2);
            Reveal();

            // Assert
            Assert.That(DisplayKeywordOf(row), Is.EqualTo(StyleKeyword.Null));
        }

        // DndOverlayDriver.BeginSession
        [Test]
        public void Given_AHiddenDragOverlay_When_ADragStarts_Then_ItStaysHidden()
        {
            // Arrange
            Mount(_ => Overlay());
            var positioner = Q("ghost").parent;
            Hide();

            // Act
            Q("item").SendPointerDownEvent(new Vector2(10f, 10f));

            // Assert — the session sizes an overlay it joins, so a width left unset is one that never joined.
            var joined = positioner.style.width.keyword == StyleKeyword.Undefined;
            Assert.That(joined ? positioner.style.display.value : (DisplayStyle?)null, Is.EqualTo(DisplayStyle.None));
        }

        // DndOverlayDriver.EndSession
        [Test]
        public void Given_ADragOverlayHiddenDuringADrag_When_TheDragEnds_Then_TheRevealLeavesItHidden()
        {
            // Arrange
            Mount(_ => Overlay());
            var positioner = Q("ghost").parent;
            Q("item").SendPointerDownEvent(new Vector2(10f, 10f));
            Hide();

            // Act
            Q("item").SendPointerUpEvent(new Vector2(10f, 10f));
            Reveal();

            // Assert
            Assert.That(positioner.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        // DndOverlayDriver.SyncPosition
        // GREEN_ON_BASE(characterization): the base writes the start and the refusal to the live display alike, so the
        // reveal puts back the none from before the hide. Writing the refusal alone to the live display reddens it.
        [Test]
        public void Given_AHiddenDragOverlayOnAPanelADragCannotReach_When_ADragStarts_Then_TheRevealLeavesItHidden()
        {
            // Arrange
            _otherHost = new HeadlessEditorPanelHost();
            var target = new VisualElement();
            _otherHost.Root.Add(target);
            Mount(_ => V.Portal(target, key: "row", children: new[] { Overlay() }));
            var positioner = target.Q<VisualElement>("ghost").parent;
            Hide();

            // Act
            Q("item").SendPointerDownEvent(new Vector2(10f, 10f));
            Reveal();

            // Assert — as above, the width says the overlay joined the drag.
            var joined = positioner.style.width.keyword == StyleKeyword.Undefined;
            Assert.That(joined ? positioner.style.display.value : (DisplayStyle?)null, Is.EqualTo(DisplayStyle.None));
        }

        // DndOverlayDriver.Attach
        [Test]
        public void Given_AHiddenRow_When_ItBecomesADragOverlay_Then_TheRevealLeavesItHidden()
        {
            // Arrange
            Mount(step => step == 0 ? Plain() : RawOverlay());
            Hide();

            // Act
            RenderStep(1);
            Reveal();

            // Assert
            Assert.That(Row.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        // DndOverlayDriver.Detach
        [Test]
        public void Given_AHiddenDragOverlay_When_ItBecomesAPlainRow_Then_TheRevealShowsIt()
        {
            // Arrange
            Mount(step => step == 0 ? RawOverlay() : Plain());
            Hide();

            // Act
            RenderStep(1);
            Reveal();

            // Assert
            Assert.That(Row.style.display.keyword, Is.EqualTo(StyleKeyword.Null));
        }

        // FiberFocusNavigator.ConfigurePortalFocusOrder
        [TestCase(PanelFocusOrder.Isolated, PanelFocusOrder.Chained, ExpectedResult = DisplayStyle.Flex)]
        [TestCase(PanelFocusOrder.Chained, PanelFocusOrder.Isolated, ExpectedResult = DisplayStyle.None)]
        public DisplayStyle Given_AHiddenLayerPortal_When_ItsFocusOrderChanges_Then_TheRevealGivesItsPlaceholderTheNewOnesDisplay(
            PanelFocusOrder before, PanelFocusOrder after)
        {
            // Arrange
            Mount(step => V.Portal(UILayer.Overlay, key: "row", focusOrder: step == 0 ? before : after,
                children: new VNode[] { V.Label(text: "portaled") }));
            Hide();

            // Act
            RenderStep(1);
            Reveal();

            // Assert
            return Row.style.display.value;
        }

        // ClipPathLayoutBox.Adopt
        [Test]
        public void Given_AHiddenRow_When_AClipWrapsIt_Then_TheRevealShowsTheWrapper()
        {
            // Arrange
            Mount(step => Plain(step == 0 ? null : Clip));
            Hide();

            // Act
            RenderStep(1);
            Reveal();

            // Assert
            var wrapped = ReferenceEquals(Q("row").parent, Row);
            Assert.That(wrapped ? Row.style.display.keyword : (StyleKeyword?)null, Is.EqualTo(StyleKeyword.Null));
        }

        // ClipPathLayoutBox.Release
        [Test]
        public void Given_AHiddenClippedRow_When_ItsClipIsRemoved_Then_TheRevealShowsIt()
        {
            // Arrange
            Mount(step => Plain(step == 0 ? Clip : null));
            Hide();

            // Act
            RenderStep(1);
            Reveal();

            // Assert
            var unwrapped = ReferenceEquals(Q("row"), Row);
            Assert.That(unwrapped ? Row.style.display.keyword : (StyleKeyword?)null, Is.EqualTo(StyleKeyword.Null));
        }

        // ComponentFiber.HiddenUnder. A row's component is hidden and revealed with the row, whichever element stands for it.
        [TestCase(null, Clip, false)]
        [TestCase(Clip, null, false)]
        [TestCase(null, Clip, true)]
        [TestCase(Clip, null, true)]
        public void Given_AComponentInAHiddenRow_When_AClipComesOrGoesMeanwhile_Then_TheRevealSetsItsLayoutEffectUpAgain(
            string? before, string? after, bool onlyInTheReveal)
        {
            // Arrange
            Mount(step => V.Div(name: "row", key: "row", className: step == 0 ? before : after,
                children: new VNode[] { V.Component(InsideRender, key: "inside") }));
            Hide();

            // Act
            if (onlyInTheReveal) s_setStep.Invoke(1);
            else RenderStep(1);
            Reveal();

            // Assert
            Assert.That(s_layoutEffects, Is.EqualTo(1));
        }

        // SuspenseHiddenElements.Hide. React hides a tree where its visibility changed, so what the application writes
        // to a hidden element stays.
        [Test]
        public void Given_AHiddenRowTheApplicationShowed_When_TheSuspenseRendersAgain_Then_ItIsNotHiddenAgain()
        {
            // Arrange
            Mount(_ => Plain());
            Hide();
            Row.style.display = DisplayStyle.Flex;

            // Act
            RenderStep(1);

            // Assert
            Assert.That(Row.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        // They write a Portal's placeholder being created, an overlay, a panel's root, a sentinel being constructed or an element going back to its pool;
        // ClipPathLayoutBox takes the hide along with the display it moves.
        private static readonly string[] s_writersOfTheirOwn =
        {
            "BackdropFilterLayer.cs", "FaceBorderOverlay.cs", "RingOverlay.cs", "SelectionTextOverlay.cs",
            "VelvetStyleUtilities.cs", "FocusScopeRange.cs", "FiberNodeFactory.cs", "FiberElementPoolReset.cs", "ClipPathLayoutBox.cs",
            "SuspenseHiddenElements.cs",
        };

        private static readonly Regex s_displayWrite = new(
            @"(?:\.|[{,]\s*)display\s*=(?![=>])|\([^;()]*\.display\b[^;()]*\)\s*=(?![=>])", RegexOptions.Compiled);

        // An assignment to display in another file of Runtime, an object initializer's or a deconstruction's included,
        // reddens it.
        [Test]
        public void Given_TheRuntimeSources_When_TheirDisplayWritesAreRead_Then_ARowsGoesThroughTheHide()
        {
            // Arrange
            var runtime = Path.GetFullPath("Packages/com.velvet.core/Runtime");

            // Act
            var others = Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories)
                .Where(static path => !path.Replace('\\', '/').Contains("/Tests/"))
                .Where(static path => !s_writersOfTheirOwn.Contains(Path.GetFileName(path)))
                .Where(static path => s_displayWrite.IsMatch(File.ReadAllText(path)))
                .Select(Path.GetFileName);

            // Assert
            Assert.That(string.Join(", ", others), Is.Empty, "Write it with SuspenseHiddenElements.Write");
        }
    }
}
