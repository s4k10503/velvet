using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins how a layoutId Motion drawn scaled differently on each axis hands its face back: as it is torn down with a
    /// ring beside it, as its radius stops being one in pixels part way through the move, and as the move lands under
    /// a transition of its background.
    /// </summary>
    internal sealed class ProjectedCornerFaceLifecycleTests : MotionSimulatedPanelTestsBase
    {
        private static readonly StyleTransitionConfig s_layoutSpring =
            new() { Type = TransitionType.Spring, Stiffness = 100f, Damping = 10f, Mass = 1f };

        private static StateUpdater<int> s_setStep;
        private static string s_classes;
        private static string s_movedClasses;

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();
            s_setStep = default;
            s_classes = null;
            s_movedClasses = null;
        }

        // Step 0 lays the box out at 100×100, step 1 at 400×200, step 2 at 400×200 with the moved classes, and step 3
        // removes it.
        private static VNode BoxRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            if (step == 3) return V.Div();
            var size = step == 0 ? "w-[100px] h-[100px]" : "w-[400px] h-[200px]";
            var classes = step == 2 ? s_movedClasses : s_classes;
            return V.Div(children: new VNode[]
            {
                V.Motion(name: "box", layoutId: "box", transition: s_layoutSpring,
                    className: $"left-[0px] top-[0px] {size} {classes}"),
            });
        }

        private MountedTree MountAndWiden()
        {
            VelvetStyleUtilities.AttachTo(Root);
            var mounted = V.Mount(Root, V.Component(BoxRender, key: "root"));
            Tick();
            Step(mounted, 1);
            return mounted;
        }

        private void Step(MountedTree mounted, int step)
        {
            s_setStep.Invoke(step);
            mounted.FlushStateForTest();
            Tick();
        }

        private static int FaceCallbacks(VisualElement element) => element.generateVisualContent == null ? 0
            : element.generateVisualContent.GetInvocationList()
                .Count(callback => callback.Method.DeclaringType?.FullName?.Contains("ProjectedCornerFace") == true);

        // GREEN_ON_BASE(characterization): the base paints no face of its own on a moving Motion or on its ring.
        // Dropping `ProjectedCornerFace.Forget` from MotionLayoutIdDriver.CancelForTeardown reddens this case.
        [Test]
        public void Given_ARingedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItIsTornDown_Then_NeitherItNorItsBandKeepsAFaceCallback()
        {
            // Arrange — ringed, drawn at a quarter across and a half down, for the frames its band follows it on.
            s_classes = "rounded-[20px] bg-blue-500 ring-2 ring-[#ff0000]";
            using var mounted = MountAndWiden();
            for (var i = 0; i < 3; i++) Tick();
            var box = Root.Q<VisualElement>("box");
            var band = box.parent.Q<VisualElement>(RingOverlay.OverlayName);

            // Act
            Step(mounted, 3);

            // Assert
            Assert.That(FaceCallbacks(box) + FaceCallbacks(band), Is.Zero);
        }

        [Test]
        public void Given_AnInsetRingedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItsBandIsRepainted_Then_ItsCornersAreTheElementsOwn()
        {
            // Arrange — drawn at a quarter across and a half down, its band inside it.
            s_classes = "rounded-[20px] bg-blue-500 ring-2 ring-inset ring-[#ff0000]";
            using var mounted = MountAndWiden();
            for (var i = 0; i < 3; i++) Tick();
            var box = Root.Q<VisualElement>("box");
            var binding = RingOverlay.TryGet(box);
            var own = ProjectedCornerFace.TryGetRadii(box, out var radii)
                ? BorderBandPainter.Fitted(radii, box.layout.width, box.layout.height).TopLeft.x
                : float.NaN;

            // Act — the radii the inset band is painted with.
            var drawn = binding is { Inside: true } ? binding.InsideRadii.TopLeft.x : float.PositiveInfinity;

            // Assert
            Assert.That(drawn, Is.EqualTo(own).Within(1e-3f));
        }

        [Test]
        public void Given_AShadowedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItsFaceIsRepainted_Then_ItsCornersTakeTheProjectedRadii()
        {
            // Arrange — shadowed, drawn at a quarter across and a half down.
            s_classes = "rounded-[20px] bg-blue-500 shadow-md";
            using var mounted = MountAndWiden();
            Tick();
            var box = Root.Q<VisualElement>("box");
            var projected = ProjectedCornerFace.TryGetRadii(box, out var radii) && radii.TopLeft.x != radii.TopLeft.y
                ? radii.TopLeft
                : new Vector2(float.NaN, float.NaN);

            // Act — the corners the shadow layer repaints the face with.
            var drawn = ShearedRoundedRect.ForElement(box, 0f, box.layout.width, box.layout.height, 0f, 0f).Radii.TopLeft;

            // Assert — NaN where the projection draws no uneven corner, which no reading matches.
            Assert.That(drawn, Is.EqualTo(projected));
        }

        private static readonly System.Reflection.MethodInfo s_shadowBox = typeof(BoxShadowSilhouette)
            .GetMethod("BoxOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

        [Test]
        public void Given_AShadowedRoundedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItsMoveLands_Then_ItsShadowCornersAreRoundAgain()
        {
            // Arrange — moving, drawn at a quarter across and a half down, with its radius slots held at none.
            s_classes = "rounded-[20px] bg-blue-500 shadow-md";
            using var mounted = MountAndWiden();
            Tick();
            var box = Root.Q<VisualElement>("box");
            var moved = ProjectedCornerFace.TryGetRadii(box, out _);

            // Act — until the move hands its face back.
            for (var i = 0; i < 600 && ProjectedCornerFace.TryGetRadii(box, out _); i++) Tick();
            Tick();
            var binding = BoxShadowSilhouette.TryGet(box)!;
            var shadow = (ShadowBox)s_shadowBox.Invoke(null, new object[] { box, binding, box.layout.width, box.layout.height });

            // Assert — NaN where the move never held the corners per axis.
            Assert.That(moved ? shadow.Radii.x : float.NaN, Is.EqualTo(20f).Within(1e-3f));
        }

        [Test]
        public void Given_AnInlineImagedRoundedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItsMoveLands_Then_ItsImageIsHandedBack()
        {
            // Arrange — an image given inline, then moving, drawn at a quarter across and a half down for several frames.
            s_classes = "rounded-[20px]";
            VelvetStyleUtilities.AttachTo(Root);
            using var mounted = V.Mount(Root, V.Component(BoxRender, key: "root"));
            Tick();
            var box = Root.Q<VisualElement>("box");
            var texture = new Texture2D(4, 4);
            try
            {
                box.style.backgroundImage = new StyleBackground(texture);
                Tick();
                Step(mounted, 1);
                for (var i = 0; i < 3; i++) Tick();
                var moved = ProjectedCornerFace.TryGetRadii(box, out _);

                // Act — until the move hands its face back.
                for (var i = 0; i < 600 && ProjectedCornerFace.TryGetRadii(box, out _); i++) Tick();

                // Assert — null where the move never painted the face, which the texture never is.
                Assert.That(moved ? box.style.backgroundImage.value.texture : null, Is.SameAs(texture));
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        // GREEN_ON_BASE(characterization): the base ends with no inline image here, as it does after any move.
        // Hiding the native image with StyleKeyword.None and comparing the slot with what the getter then reads back
        // reddens this case.
        [Test]
        public void Given_ARoundedLayoutIdMotionWithAnImageOverrideDrawnScaledDifferentlyOnEachAxis_When_TheOverrideIsRemovedMidMove_Then_NoImageIsHandedBack()
        {
            // Arrange — an image given by a style override, then moving, drawn at a quarter across and a half down.
            s_classes = "rounded-[20px]";
            VelvetStyleUtilities.AttachTo(Root);
            using var mounted = V.Mount(Root, V.Component(BoxRender, key: "root"));
            Tick();
            var box = Root.Q<VisualElement>("box");
            var texture = new Texture2D(4, 4);
            try
            {
                StyleArbitraryValueResolver.WriteBackgroundImageOverride(box, new StyleBackground(texture));
                Tick();
                Step(mounted, 1);
                for (var i = 0; i < 3; i++) Tick();
                var moved = ProjectedCornerFace.TryGetRadii(box, out _);

                // Act — the override withdrawn, then until the move hands its face back.
                StyleArbitraryValueResolver.WriteBackgroundImageOverride(box, null);
                for (var i = 0; i < 600 && ProjectedCornerFace.TryGetRadii(box, out _); i++) Tick();

                // Assert — the texture where the move never painted the face, which no hand-back leaves.
                Assert.That(moved ? box.style.backgroundImage.value.texture : texture, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        // GREEN_ON_BASE(characterization): the base ends with no inline image here, as it does after any move.
        // Hiding the native image with StyleKeyword.None and comparing the slot through ProjectedCornerFace.InlineImage
        // reddens this case.
        [Test]
        public void Given_ARoundedLayoutIdMotionWithAnImageOverrideDrawnScaledDifferentlyOnEachAxis_When_ItsOverrideTurnsToNoneMidMove_Then_NoImageIsHandedBack()
        {
            // Arrange — an image given by a style override, then moving, drawn at a quarter across and a half down.
            s_classes = "rounded-[20px]";
            VelvetStyleUtilities.AttachTo(Root);
            using var mounted = V.Mount(Root, V.Component(BoxRender, key: "root"));
            Tick();
            var box = Root.Q<VisualElement>("box");
            var texture = new Texture2D(4, 4);
            try
            {
                StyleArbitraryValueResolver.WriteBackgroundImageOverride(box, new StyleBackground(texture));
                Tick();
                Step(mounted, 1);
                for (var i = 0; i < 3; i++) Tick();
                var moved = ProjectedCornerFace.TryGetRadii(box, out _);

                // Act — the override turned to none, then until the move hands its face back.
                StyleArbitraryValueResolver.WriteBackgroundImageOverride(box, new StyleBackground(StyleKeyword.None));
                for (var i = 0; i < 600 && ProjectedCornerFace.TryGetRadii(box, out _); i++) Tick();

                // Assert — the texture where the move never painted the face, which no hand-back leaves.
                Assert.That(moved ? box.style.backgroundImage.value.texture : texture, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void Given_AMixedPercentPositionedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItsImageSlotIsHidden_Then_ThePercentIsStillOfItsOwnImage()
        {
            // Arrange — a 40px by 20px image at its own size, then moving, drawn at a quarter across and a half down.
            s_classes = "rounded-[20px] bg-position-[calc(50%+10px)]";
            VelvetStyleUtilities.AttachTo(Root);
            using var mounted = V.Mount(Root, V.Component(BoxRender, key: "root"));
            Tick();
            var box = Root.Q<VisualElement>("box");
            var texture = new Texture2D(40, 20);
            try
            {
                box.style.backgroundImage = new StyleBackground(texture);
                box.style.backgroundSize = new BackgroundSize(Length.Auto(), Length.Auto());
                Tick();
                Step(mounted, 1);

                // Act
                for (var i = 0; i < 3; i++) Tick();
                var moved = ProjectedCornerFace.TryGetRadii(box, out _);

                // Assert — half of the 360px the image leaves of the 400px box, and 10px; NaN where no face was painted.
                Assert.That(moved ? box.style.backgroundPositionX.value.offset.value : float.NaN,
                    Is.EqualTo(190f).Within(1e-3f));
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void Given_AnInlineImagedRoundedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItsFaceIsDrawnAndReassertedAgain_Then_NothingIsAllocated()
        {
            // Arrange — an image given inline, moving, drawn at a quarter across and a half down; the face's pass and its
            // panel-update check taken once to warm them, and a canary allocating a known array.
            s_classes = "rounded-[20px] bg-blue-500";
            VelvetStyleUtilities.AttachTo(Root);
            using var mounted = V.Mount(Root, V.Component(BoxRender, key: "root"));
            Tick();
            var box = Root.Q<VisualElement>("box");
            var texture = new Texture2D(4, 4);
            try
            {
                box.style.backgroundImage = new StyleBackground(texture);
                Tick();
                Step(mounted, 1);
                for (var i = 0; i < 3; i++) Tick();
                ProjectedCornerFace.TryGetProjection(box, out var radii, out var scale);
                const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Static;
                var face = typeof(ProjectedCornerFace);
                var states = face.GetField("s_states", Private)!.GetValue(null);
                var lookup = new object[] { box, null };
                states.GetType().GetMethod("TryGetValue")!.Invoke(states, lookup);
                var call = System.Linq.Expressions.Expression.Call(face.GetMethod("Reassert", Private)!,
                    System.Linq.Expressions.Expression.Constant(box), System.Linq.Expressions.Expression.Constant(lookup[1]));
                var reassert = System.Linq.Expressions.Expression.Lambda<System.Action>(call).Compile();
                System.Action pass = () =>
                {
                    ProjectedCornerFace.Draw(box, radii, 0f, scale);
                    reassert();
                };
                pass();
                var imaged = lookup[1]?.GetType().GetField("Image")!.GetValue(lookup[1]) != null;
                System.Action canary = () => System.GC.KeepAlive(new byte[16]);
                canary();

                // Act
                var blocks = GCAllocationProbe.MedianBlocksDuring(pass);
                var counted = GCAllocationProbe.MedianBlocksDuring(canary) > 0;

                // Assert — none, where the face paints the image and the canary's are counted.
                Assert.That(imaged && counted ? blocks : -1, Is.Zero, $"{blocks} blocks per pass; the image painted: {imaged}; the canary's counted: {counted}");
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        // GREEN_ON_BASE(characterization): the base hides the slot with StyleKeyword.None, which the getter reads as Null.
        // Writing Hidden's pixel in ProjectedCornerFace.SyncImage where the element has no image reddens this case.
        [Test]
        public void Given_ARoundedLayoutIdMotionWithNoImageDrawnScaledDifferentlyOnEachAxis_When_ItsFaceIsPainted_Then_ItsImageSlotIsLeftAlone()
        {
            // Arrange / Act — blue, no image, drawn at a quarter across and a half down.
            s_classes = "rounded-[20px] bg-blue-500";
            using var mounted = MountAndWiden();
            for (var i = 0; i < 3; i++) Tick();
            var box = Root.Q<VisualElement>("box");
            var moved = ProjectedCornerFace.TryGetRadii(box, out _);

            // Assert — Undefined where the face never painted, which an untouched slot never reads.
            Assert.That(moved ? box.style.backgroundImage.keyword : StyleKeyword.Undefined, Is.EqualTo(StyleKeyword.Null));
        }

        // GREEN_ON_BASE(characterization): the base hands back no inline image, having read it as none from the start.
        // Comparing the slot through IStyle's getter alone in ProjectedCornerFace.SyncImage before it settles reddens this case.
        [Test]
        public void Given_AClippingFaceNotYetClipped_When_ItsInlineRenderTextureIsRemoved_Then_NoImageIsHandedBack()
        {
            // Arrange — clipping, laid out at no size, so that no clip is written over its image slot, with a render texture
            // given inline, and its face drawn at a quarter across and a half down.
            var element = new VisualElement();
            element.style.overflow = Overflow.Hidden;
            Root.Add(element);
            var texture = new RenderTexture(4, 4, 0);
            try
            {
                element.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(texture));
                Tick();
                var radii = CornerRadii.Circular(20f, 20f, 20f, 20f);
                var scale = new Vector2(0.25f, 0.5f);
                var drawn = ProjectedCornerFace.Draw(element, radii, 0f, scale);

                // Act — the render texture removed, a pass, then the face handed back.
                element.style.backgroundImage = new StyleBackground(StyleKeyword.Null);
                ProjectedCornerFace.Draw(element, radii, 0f, scale);
                ProjectedCornerFace.End(element);
                Tick();

                // Assert — the texture where the face never drew, which no hand-back of a removed image leaves.
                Assert.That(drawn ? element.resolvedStyle.backgroundImage.renderTexture : texture, Is.Null);
            }
            finally
            {
                ProjectedCornerFace.Forget(element);
                Object.DestroyImmediate(texture);
            }
        }

        // GREEN_ON_BASE(characterization): the base takes the clip back between the projection's own passes.
        // Flipping `state.Tail != null` in ProjectedCornerFace.Reassert, or the image comparison in WrittenElsewhere,
        // reddens this case.
        [Test]
        public void Given_AClippingRoundedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_AnImageIsWrittenInlineBetweenItsPasses_Then_TheClipIsWrittenBackAtTheNextPanelUpdate()
        {
            // Arrange — clipping, moving, drawn at a quarter across and a half down, its clip written over its image slot.
            s_classes = "rounded-[20px] overflow-hidden";
            using var mounted = MountAndWiden();
            for (var i = 0; i < 3; i++) Tick();
            var box = Root.Q<VisualElement>("box");
            var clipped = box.style.backgroundImage.value.vectorImage != null;
            var simulator = (UnityEngine.UIElements.TestFramework.PanelSimulator)typeof(MotionSimulatedPanelTestsBase)
                .GetField("_sim", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(this);
            var texture = new Texture2D(4, 4);
            try
            {
                // Act — an image written inline, then a panel update a millisecond on, before the projection's next pass.
                box.style.backgroundImage = new StyleBackground(texture);
                simulator.FrameUpdateMs(1);

                // Assert — null where the clip was never written, which a written-back clip never is.
                Assert.That(clipped ? box.style.backgroundImage.value.vectorImage : null, Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        // GREEN_ON_BASE(characterization): the base leaves the corners of a vector-imaged element to UI Toolkit.
        // Returning true where ProjectedCornerFace.Draw declines an image it does not paint reddens this case.
        [Test]
        public void Given_ARoundedLayoutIdMotionWithAVectorBackgroundImage_When_ItIsDrawnScaledDifferentlyOnEachAxis_Then_ItsRadiusSlotsHoldARadius()
        {
            // Arrange — a vector image given inline, which the face does not paint.
            s_classes = "rounded-[20px]";
            VelvetStyleUtilities.AttachTo(Root);
            using var mounted = V.Mount(Root, V.Component(BoxRender, key: "root"));
            Tick();
            var box = Root.Q<VisualElement>("box");
            var image = ScriptableObject.CreateInstance<VectorImage>();
            using (var painter = new Painter2D())
            {
                painter.BeginPath();
                painter.MoveTo(Vector2.zero);
                painter.LineTo(new Vector2(4f, 0f));
                painter.LineTo(new Vector2(4f, 4f));
                painter.ClosePath();
                painter.Fill();
                painter.SaveToVectorImage(image);
            }
            try
            {
                box.style.backgroundImage = new StyleBackground(image);
                Tick();

                // Act — drawn at a quarter across and a half down.
                Step(mounted, 1);
                Tick();

                // Assert — a radius UI Toolkit draws, where the face would hold the slots at none.
                Assert.That(box.style.borderTopLeftRadius.value.value, Is.Not.Zero);
            }
            finally
            {
                Object.DestroyImmediate(image);
            }
        }

        [Test]
        public void Given_ARenderTextureImagedRoundedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItsMoveLands_Then_ItsImageIsHandedBack()
        {
            // Arrange — a render texture given inline, then moving, drawn at a quarter across and a half down.
            s_classes = "rounded-[20px]";
            VelvetStyleUtilities.AttachTo(Root);
            using var mounted = V.Mount(Root, V.Component(BoxRender, key: "root"));
            Tick();
            var box = Root.Q<VisualElement>("box");
            var texture = new RenderTexture(4, 4, 0);
            try
            {
                box.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(texture));
                Tick();
                Step(mounted, 1);
                for (var i = 0; i < 3; i++) Tick();
                var moved = ProjectedCornerFace.TryGetRadii(box, out _);

                // Act — until the move hands its face back, and a frame on for the style pass.
                for (var i = 0; i < 600 && ProjectedCornerFace.TryGetRadii(box, out _); i++) Tick();
                Tick();

                // Assert — null where the move never painted the face, which the texture never is.
                Assert.That(moved ? box.resolvedStyle.backgroundImage.renderTexture : null, Is.SameAs(texture));
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        // GREEN_ON_BASE(characterization): the base hands the background-repeat slot back as the move lands. Dropping
        // the background-repeat write from ProjectedCornerFace.HandBackPlacement reddens this case.
        [Test]
        public void Given_AnOverflowHiddenRoundedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItsMoveLands_Then_ItsBackgroundRepeatIsHandedBack()
        {
            // Arrange — clipping, moving, drawn at a quarter across and a half down, its clip written over its image and
            // placement slots.
            s_classes = "rounded-[20px] overflow-hidden";
            VelvetStyleUtilities.AttachTo(Root);
            using var mounted = V.Mount(Root, V.Component(BoxRender, key: "root"));
            Tick();
            var box = Root.Q<VisualElement>("box");
            var own = box.style.backgroundRepeat;
            Step(mounted, 1);
            for (var i = 0; i < 3; i++) Tick();
            var clipped = box.style.backgroundImage.value.vectorImage != null;

            // Act — until the move hands its face back.
            for (var i = 0; i < 600 && ProjectedCornerFace.TryGetRadii(box, out _); i++) Tick();

            // Assert — space and round where the clip was never written, which the slot never held.
            Assert.That(clipped ? box.style.backgroundRepeat : new StyleBackgroundRepeat(new BackgroundRepeat(Repeat.Space, Repeat.Round)),
                Is.EqualTo(own));
        }

        [Test]
        public void Given_ADashedLayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItsOutlineIsLaidOut_Then_ItsCornersTakeTheProjectedRadii()
        {
            // Arrange — dashed, drawn at a quarter across and a half down.
            s_classes = "rounded-[20px] bg-blue-500 border-4 border-dashed";
            using var mounted = MountAndWiden();
            Tick();
            var box = Root.Q<VisualElement>("box");
            var projected = ProjectedCornerFace.TryGetRadii(box, out var radii) && radii.TopLeft.x != radii.TopLeft.y
                ? radii.TopLeft
                : new Vector2(float.NaN, float.NaN);

            // Act
            var outline = BorderStyleSilhouette.BoxOf(box);

            // Assert — NaN where the projection draws no uneven corner, which no reading matches.
            Assert.That(outline?.Radii?.TopLeft, Is.EqualTo(projected));
        }

        // GREEN_ON_BASE(characterization): the base never writes the background-color slot of a moving Motion.
        // Dropping `ProjectedCornerFace.End` from LayoutIdLook.WriteRadii's path for a radius one length a corner draws
        // reddens this case.
        [Test]
        public void Given_ALayoutIdMotionDrawnScaledDifferentlyOnEachAxis_When_ItsRadiusTurnsToAPercentMidMove_Then_ItsBackgroundSlotIsHandedBack()
        {
            // Arrange — blue, drawn at a quarter across and a half down.
            s_classes = "rounded-[20px] bg-blue-500";
            s_movedClasses = "rounded-[10%] bg-blue-500";
            using var mounted = MountAndWiden();
            Tick();

            // Act — a percent radius, which scales with the box and is left to UI Toolkit.
            Step(mounted, 2);
            Tick();

            // Assert
            Assert.That(Root.Q<VisualElement>("box").style.backgroundColor.keyword, Is.EqualTo(StyleKeyword.Null));
        }

        // GREEN_ON_BASE(characterization): the base holds the radius slots at none while the face paints the corners.
        [Test]
        public void Given_ALayoutIdMotionWithAPercentRadiusDrawnScaledDifferentlyOnEachAxis_When_ItsRadiusTurnsToPixelsMidMove_Then_ItsRadiusSlotsHoldNone()
        {
            // Arrange — blue, with a percent radius, which scales with the box and is written to the slots as it is, drawn
            // at a quarter across and a half down.
            s_classes = "rounded-[10%] bg-blue-500";
            s_movedClasses = "rounded-[20px] bg-blue-500";
            using var mounted = MountAndWiden();
            Tick();

            // Act — a pixel radius, which the face paints with a radius per axis.
            Step(mounted, 2);
            Tick();

            // Assert — NaN where the face paints no corner, which no slot holds.
            var box = Root.Q<VisualElement>("box");
            Assert.That(ProjectedCornerFace.TryGetRadii(box, out _) ? box.style.borderTopLeftRadius.value.value : float.NaN, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base never hides the background of a moving Motion, so it is blue throughout.
        // Dropping the `NarrowIfIntercepted` call from ProjectedCornerFace.Begin, or releasing at once in
        // ProjectedCornerFace.ReleaseOnceRestored, reddens this case: the background then fades in from transparent.
        [Test]
        public void Given_ALayoutIdMotionTransitioningItsColoursDrawnScaledDifferentlyOnEachAxis_When_ItsFaceIsHandedBack_Then_ItsBackgroundDoesNotFadeIn()
        {
            // Arrange — blue, transitioning its colours over a second, drawn at a quarter across and a half down.
            s_classes = "rounded-[20px] bg-blue-500 transition-colors duration-1000";
            using var mounted = MountAndWiden();
            var box = Root.Q<VisualElement>("box");

            // Act — until the background slot is the element's own again, and two frames on.
            for (var i = 0; i < 600 && box.style.backgroundColor.keyword != StyleKeyword.Null; i++) Tick();
            Tick();
            Tick();

            // Assert — opaque, where a transition from the hidden slot would still be fading it in.
            Assert.That(box.resolvedStyle.backgroundColor.a, Is.EqualTo(1f).Within(0.01f));
        }
    }
}
