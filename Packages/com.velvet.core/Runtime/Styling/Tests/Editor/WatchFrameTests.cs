using System;
using NUnit.Framework;
using UnityEditor.UIElements.TestFramework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that an overlay beside an element follows its opacity within the panel's frame in which a driver,
    /// <see cref="Hooks.UseFrame"/> or a native transition changes it.
    /// </summary>
    [TestFixture]
    internal sealed class WatchFrameTests
    {
        private static string[] s_children;
        private static StateUpdater<int> s_setStep;
        private static bool s_framesWrite;

        private EditorPanelSimulator _sim;
        private MountedTree _mounted;

        [SetUp]
        public void SetUp()
        {
            PanelSimulator.ResetCurrentTime();
            _sim = new EditorPanelSimulator { panelSize = new Vector2(800, 600) };
            VelvetStyleUtilities.AttachTo(_sim.rootVisualElement);
            s_framesWrite = false;
        }

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _sim.Dispose();
        }

        [Component]
        private static VNode Render()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Div(className: "w-[100px] h-[100px]", children: new VNode[]
            {
                V.Div(name: "child", className: "h-[40px] " + s_children[step % s_children.Length]),
            });
        }

        [Component]
        private static VNode Fader()
        {
            var faded = Hooks.UseRef<VisualElement>();
            var frame = Hooks.UseMutableRef(0);
            Hooks.UseFrame(_ =>
            {
                if (s_framesWrite)
                {
                    faded.Current.style.opacity = 1f / ++frame.Current;
                }
            });
            return V.Div(children: new VNode[]
            {
                V.Div(name: "child", refCallback: faded.SetElement, className: "w-[40px] h-[40px] ring-2"),
            });
        }

        private void Mount(int frameMs, params string[] children)
        {
            s_children = children;
            _mounted = V.Mount(_sim.rootVisualElement, V.Component(Render, key: "root"));
            Frames(5, frameMs);
        }

        private void Frames(int count, int frameMs)
        {
            for (var i = 0; i < count; i++)
            {
                _sim.FrameUpdateMs(frameMs);
            }
        }

        private VisualElement Child => _sim.rootVisualElement.Q("child");

        // How many of 10 frames end with the opacity of the overlay named apart from its element's, or -1 where the
        // element's never changed.
        private int FramesApart(int frameMs, string overlay = RingOverlay.OverlayName)
        {
            var (apart, changes, last) = (0, 0, Child.resolvedStyle.opacity);
            for (var i = 0; i < 10; i++)
            {
                Frames(1, frameMs);
                var now = Child.resolvedStyle.opacity;
                changes += now == last ? 0 : 1;
                apart += now == _sim.rootVisualElement.Q(overlay).style.opacity.value ? 0 : 1;
                last = now;
            }
            return changes == 0 ? -1 : apart;
        }

        // The ring's watch and the class's driver each start before the other in one of the two.
        [TestCase("ring-2", 20)]
        [TestCase("animate-pulse", 20)]
        [TestCase("ring-2", 8)]
        [TestCase("animate-pulse", 8)]
        public void Given_ARingedElement_When_AnAnimateClassDrivesItsOpacity_Then_ItsRingEndsNoFrameApart(
            string first, int frameMs)
        {
            // Arrange
            Mount(frameMs, first, "ring-2 animate-pulse");
            s_setStep.Invoke(1);
            Frames(5, frameMs);

            // Act
            var apart = FramesApart(frameMs);

            // Assert
            Assert.That(apart, Is.Zero);
        }

        [TestCase(20)]
        [TestCase(8)]
        public void Given_ARingedElement_When_UseFrameWritesItsOpacity_Then_ItsRingEndsNoFrameApart(int frameMs)
        {
            // Arrange
            _mounted = V.Mount(_sim.rootVisualElement, V.Component(Fader, key: "root"));
            Frames(5, frameMs);
            s_framesWrite = true;

            // Act
            var apart = FramesApart(frameMs);

            // Assert
            Assert.That(apart, Is.Zero);
        }

        [TestCase("ring-2", RingOverlay.OverlayName)]
        [TestCase("border-2 border-dashed overflow-hidden", FaceBorderOverlay.MarkerClass)]
        [TestCase("backdrop-blur-sm", BackdropFilterLayer.MarkerClass)]
        public void Given_AnElementWithAnOverlay_When_ANativeTransitionStepsItsOpacity_Then_TheOverlayEndsNoFrameApart(
            string className, string overlay)
        {
            // Arrange
            className += " transition-opacity duration-1000 ";
            Mount(20, className + "opacity-[0.2]", className + "opacity-[0.9]");
            s_setStep.Invoke(1);
            Frames(5, 20);

            // Act
            var apart = FramesApart(20, overlay);

            // Assert
            Assert.That(apart, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base leaves the transitions to the engine, which steps them after its
        // animations.
        [Test]
        public void Given_ATransitionOnARingedElement_When_ItsEndHandlerStopsAnAnimation_Then_TheFrameGoesOn()
        {
            // Arrange
            const string className = "ring-2 transition-opacity duration-100 ";
            Mount(20, className + "opacity-[0.2]", className + "opacity-[0.9]");
            var stopped = 0;
            var laterTicks = 0;
            var animation = _sim.rootVisualElement.experimental.animation.Start(0f, 1f, 10000, (_, _) => { });
            _sim.rootVisualElement.experimental.animation.Start(0f, 1f, 10000,
                (_, _) => laterTicks += stopped).KeepAlive();
            Child.RegisterCallback<TransitionEndEvent>(_ =>
            {
                animation.Stop();
                stopped = 1;
            });
            s_setStep.Invoke(1);

            // Act
            Frames(20, 20);

            // Assert
            Assert.That(laterTicks, Is.GreaterThan(0));
        }

        // GREEN_ON_BASE(characterization): the base steps the layer from an item of its own on every frame.
        [Test]
        public void Given_AStillPanel_When_ABackdropTransitionRuns_Then_TheLayerIsRepaintedOnEachFrame()
        {
            // Arrange
            Mount(20, "transition-all duration-[60s] backdrop-blur-sm", "transition-all duration-[60s] backdrop-blur-lg");
            s_setStep.Invoke(1);
            Frames(5, 20);
            var version = EngineMember.PanelVersion.ResolveGetterOn<Func<uint>>(_sim.panel);
            var repainted = 0;

            // Act
            for (var i = 0; i < 10; i++)
            {
                var before = version();
                Frames(1, 20);
                repainted += version() != before ? 1 : 0;
            }

            // Assert
            Assert.That(repainted, Is.EqualTo(10));
        }

        // GREEN_ON_BASE(characterization): the base checks the edge on every frame.
        [TestCase("")]
        [TestCase("transition-colors duration-1000 delay-1000")]
        public void Given_ADashedDividerOnAPanelAtRest_When_CodeWritesItsEdgeColor_Then_ItIsMaskedInThatFrame(
            string childClass)
        {
            // Arrange
            _mounted = V.Mount(_sim.rootVisualElement, V.Div(className: "flex flex-row divide-x divide-dashed",
                children: new VNode[]
                {
                    V.Div(name: "child", className: "w-[20px] h-[20px] " + childClass),
                    V.Div(className: "w-[20px] h-[20px]"),
                }));
            Frames(10, 20);

            // Act
            Child.style.borderRightColor = Color.blue;
            Frames(1, 20);

            // Assert
            Assert.That(SilhouetteFace.IsSentinel(Child.style.borderRightColor.value), Is.True);
        }

        private float FaceBackground
            => _mounted.Root.Reconciler.Context.ShadowBindings[Child].Face.CurrentBg.r;

        private void ChangeShadowedBackgroundAtRest()
        {
            const string className = "shadow-md transition-colors duration-1000 ease-linear ";
            Mount(20, className + "bg-black", className + "bg-white");
            // Past the duration, so that nothing the mount started still moves the panel.
            Frames(100, 20);
            s_setStep.Invoke(1);
            _mounted.FlushStateForTest();
            // Ahead of the frame's polls, as a layout effect that reads a layout has it.
            FiberLayoutReflow.TryApplyStyles(_sim.panel);
        }

        // GREEN_ON_BASE(characterization): the base carries the colour by the time of its last frame, and has one on every
        // frame.
        [Test]
        public void Given_AShadowedElementOnAPanelAtRest_When_ItsBackgroundTransitions_Then_TheRestIsNotPartOfTheTransition()
        {
            // Arrange
            ChangeShadowedBackgroundAtRest();

            // Act
            Frames(3, 20);

            // Assert
            Assert.That(FaceBackground, Is.InRange(0.01f, 0.08f));
        }

        // GREEN_ON_BASE(characterization): the base carries the colour on every frame.
        [Test]
        public void Given_AStillPanel_When_AShadowedBackgroundTransitions_Then_ItMovesOnForTheTimeThatPasses()
        {
            // Arrange
            ChangeShadowedBackgroundAtRest();
            Frames(5, 20);
            var before = FaceBackground;

            // Act
            Frames(10, 20);

            // Assert
            Assert.That(FaceBackground - before, Is.EqualTo(0.2f).Within(0.03f));
        }

        // GREEN_ON_BASE(characterization): the base steps the layer from an item of its own on every frame.
        [Test]
        public void Given_ABackdropOnAPanelAtRest_When_ATransitionStartsWithNoOtherWrite_Then_TheLayerIsRepaintedInThatFrame()
        {
            // Arrange
            Mount(20, "transition-all duration-[60s] backdrop-blur-sm");
            Frames(10, 20);
            var version = EngineMember.PanelVersion.ResolveGetterOn<Func<uint>>(_sim.panel);
            var before = version();

            // Act
            _mounted.Root.Reconciler.Context.BackdropBindings[Child].Layer.ChangeTo(BackdropSpec.None);
            Frames(1, 20);

            // Assert
            Assert.That(version(), Is.Not.EqualTo(before));
        }
    }
}
