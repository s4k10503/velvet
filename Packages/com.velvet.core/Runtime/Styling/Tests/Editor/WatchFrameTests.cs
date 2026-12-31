using System;
using NUnit.Framework;
using UnityEditor.UIElements.TestFramework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that what Velvet writes from watching another value follows a value written by a render, a driver or
    /// <see cref="Hooks.UseFrame"/> within the panel's frame that wrote it.
    /// </summary>
    [TestFixture]
    internal sealed class WatchFrameTests
    {
        private static readonly Func<VisualElement, object> s_opacity = element => element.style.opacity.value;
        private static readonly Func<VisualElement, object> s_background = element => element.style.backgroundColor.value;
        private static readonly Func<VisualElement, object> s_width = element => element.style.width.value.value;

        private static string[] s_parents;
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
            return V.Div(name: "parent", className: "w-[100px] h-[100px] " + s_parents[step % s_parents.Length],
                children: new VNode[]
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

        private void Mount(string[] parents, string[] children)
        {
            (s_parents, s_children) = (parents, children);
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

        // How many of 10 frames end with the two apart, or -1 where read's value stayed the same through all of them.
        private int FramesApart(Func<object> read, Func<object> following, Action<int> beforeFrame = null)
        {
            var (apart, changes, last) = (0, 0, read());
            for (var i = 0; i < 10; i++)
            {
                beforeFrame?.Invoke(i);
                Frames(1);
                changes += Equals(last, last = read()) ? 0 : 1;
                apart += Equals(last, following()) ? 0 : 1;
            }
            return changes == 0 ? -1 : apart;
        }

        // The state set between two frames, or by an item of the scheduler pass itself.
        private void SetStep(int step, bool inPass)
        {
            if (inPass)
            {
                _sim.rootVisualElement.schedule.Execute(() => s_setStep.Invoke(step));
                return;
            }
            s_setStep.Invoke(step);
        }

        // GREEN_ON_BASE(characterization): no frame of the base ends with the two apart either.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_ARingedElement_When_StateChangesItsOpacity_Then_ItsRingEndsNoFrameApart(bool inPass)
        {
            // Arrange
            Mount(new[] { "" }, new[] { "ring-2 opacity-[0.5]", "ring-2 opacity-[0.7]" });

            // Act
            var apart = FramesApart(() => s_opacity(Child), () => s_opacity(Ring), i => SetStep(i + 1, inPass));

            // Assert
            Assert.That(apart, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): no frame of the base ends with the two apart either.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_AnElementInheritingItsBackground_When_StateChangesItsParents_Then_ItEndsNoFrameApart(bool inPass)
        {
            // Arrange
            Mount(new[] { "bg-[#ff0000]", "bg-[#0000ff]" }, new[] { "bg-inherit" });

            // Act
            var apart = FramesApart(() => s_background(Child.parent), () => s_background(Child),
                i => SetStep(i + 1, inPass));

            // Assert
            Assert.That(apart, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): no frame of the base ends with the two apart either.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_AnElementReadingAProperty_When_StateChangesItOnTheParent_Then_ItEndsNoFrameApart(bool inPass)
        {
            // Arrange
            Mount(new[] { "[--gap:10px] mt-[10px]", "[--gap:30px] mt-[30px]" }, new[] { "w-[var(--gap)]" });

            // Act
            var apart = FramesApart(() => Child.parent.style.marginTop.value.value, () => s_width(Child),
                i => SetStep(i + 1, inPass));

            // Assert
            Assert.That(apart, Is.Zero);
        }

        // The ring's watch and the class's driver each start before the other in one of the two.
        [TestCase("ring-2")]
        [TestCase("animate-pulse")]
        public void Given_ARingedElement_When_AnAnimateClassDrivesItsOpacity_Then_ItsRingEndsNoFrameApart(string first)
        {
            // Arrange
            Mount(new[] { "" }, new[] { first, "ring-2 animate-pulse" });
            s_setStep.Invoke(1);
            Frames(5);

            // Act
            var apart = FramesApart(() => s_opacity(Child), () => s_opacity(Ring));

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
            var apart = FramesApart(() => s_opacity(Child), () => s_opacity(Ring));

            // Assert
            Assert.That(apart, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): on the base an overlay is repainted at each tick.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_AnOverlaidElementAtRest_When_AnItemOfThePassWritesTheColourItInherits_Then_ThatFramePaintsTheOverlay(
            bool itemFirst)
        {
            // Arrange
            var write = false;
            void StartItem() => _sim.rootVisualElement.schedule.Execute(() =>
            {
                if (write)
                {
                    _sim.rootVisualElement.style.color = Color.blue;
                    write = false;
                }
            }).Every(0);
            if (itemFirst)
            {
                StartItem();
            }
            Mount(new[] { "" }, new[] { "border-2 border-dashed overflow-hidden" });
            if (!itemFirst)
            {
                StartItem();
            }
            Frames(5);
            var paints = 0;
            _sim.rootVisualElement.Q(className: FaceBorderOverlay.MarkerClass).generateVisualContent += _ => paints++;
            Frames(5);
            paints = 0;

            // Act
            write = true;
            Frames(1);

            // Assert
            Assert.That(paints, Is.GreaterThan(0));
        }
    }
}
