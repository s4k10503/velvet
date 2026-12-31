using NUnit.Framework;
using UnityEditor.UIElements.TestFramework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that a ring follows its element's opacity within the panel's frame in which a driver or
    /// <see cref="Hooks.UseFrame"/> writes it.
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

        private void Mount(params string[] children)
        {
            s_children = children;
            _mounted = V.Mount(_sim.rootVisualElement, V.Component(Render, key: "root"));
            Frames(5);
        }

        private void Frames(int count)
        {
            for (var i = 0; i < count; i++)
            {
                _sim.FrameUpdateMs(20);
            }
        }

        private VisualElement Child => _sim.rootVisualElement.Q("child");

        private VisualElement Ring => _sim.rootVisualElement.Q(RingOverlay.OverlayName);

        // How many of 10 frames end with the ring's opacity apart from its element's, or -1 where the element's never changed.
        private int FramesApart()
        {
            var (apart, changes, last) = (0, 0, Child.style.opacity.value);
            for (var i = 0; i < 10; i++)
            {
                Frames(1);
                var now = Child.style.opacity.value;
                changes += now == last ? 0 : 1;
                apart += now == Ring.style.opacity.value ? 0 : 1;
                last = now;
            }
            return changes == 0 ? -1 : apart;
        }

        // The ring's watch and the class's driver each start before the other in one of the two.
        [TestCase("ring-2")]
        [TestCase("animate-pulse")]
        public void Given_ARingedElement_When_AnAnimateClassDrivesItsOpacity_Then_ItsRingEndsNoFrameApart(string first)
        {
            // Arrange
            Mount(first, "ring-2 animate-pulse");
            s_setStep.Invoke(1);
            Frames(5);

            // Act
            var apart = FramesApart();

            // Assert
            Assert.That(apart, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): no frame of the base ends with the two apart either.
        [Test]
        public void Given_ARingedElement_When_UseFrameWritesItsOpacity_Then_ItsRingEndsNoFrameApart()
        {
            // Arrange
            _mounted = V.Mount(_sim.rootVisualElement, V.Component(Fader, key: "root"));
            Frames(5);
            s_framesWrite = true;

            // Act
            var apart = FramesApart();

            // Assert
            Assert.That(apart, Is.Zero);
        }
    }
}
