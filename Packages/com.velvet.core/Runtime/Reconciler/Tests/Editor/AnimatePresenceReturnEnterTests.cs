using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a returning presence child's enter starts on what the returning render leaves on its anchor:
    /// the duration the enter writes outlives a duration class the render drops, and a ring the render adds
    /// starts at the enter's from-value.
    /// </summary>
    [TestFixture]
    internal sealed class AnimatePresenceReturnEnterTests : PanelTestBase
    {
        private static readonly StyleTransitionConfig s_config = new()
        {
            EnterFromClass = "test-enter-from",
            EnterToClass = "test-enter-to",
            ExitFromClass = "test-exit-from",
            ExitToClass = "test-exit-to",
            DurationSec = 0.3f,
        };

        private static ComponentFiber s_hostFiber;
        private static int s_generation;
        private static string s_firstClasses;
        private static string s_returningClasses;

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();
            s_hostFiber = null;
            s_generation = 0;
            s_firstClasses = null;
            s_returningClasses = null;
        }

        // GREEN_ON_BASE(characterization): the enter already starts behind the returning render's own writes.
        [Test]
        public void Given_AnExitingWrapperWithADurationClass_When_ItReturnsWithoutTheClass_Then_ItKeepsTheEntersDuration()
        {
            // Arrange
            // A z-* class is what has the presence play the enter on a wrapper's Motion, and an unset property leaves
            // this one unstacked, so its patch waits for the pass's writes instead of running in the walk.
            s_firstClasses = "z-[var(--unset-z)] duration-[200ms]";
            s_returningClasses = "z-[var(--unset-z)]";
            var row = LeaveMidExit(WrappedRow);

            // Act
            Rerender(2);

            // Assert
            var returned = _window.rootVisualElement.Q("row");
            Assert.That(ReferenceEquals(row, returned) ? Milliseconds(row.style.transitionDuration) : "remounted",
                Is.EqualTo("300ms"));
        }

        // GREEN_ON_BASE(characterization): the enter already looks for the ring once the render's patch has added it.
        [Test]
        public void Given_AnExitingWrapper_When_ItReturnsWithANewRing_Then_TheRingStartsAtTheEntersFromValue()
        {
            // Arrange
            s_firstClasses = "z-10";
            s_returningClasses = "z-10 ring-2";
            var row = LeaveMidExit(WrappedRow);

            // Act
            Rerender(2);

            // Assert
            var returned = _window.rootVisualElement.Q("row");
            Assert.That(ReferenceEquals(row, returned) ? RingOpacity(row) : "remounted", Is.EqualTo("0"));
        }

        // GREEN_ON_BASE(characterization): a Motion anchor's ring is attached ahead of its enter as well.
        [Test]
        public void Given_AnExitingMotionAnchor_When_ItReturnsWithANewRing_Then_TheRingStartsAtTheEntersFromValue()
        {
            // Arrange
            s_returningClasses = "ring-2";
            var row = LeaveMidExit(MotionRow);

            // Act
            Rerender(2);

            // Assert
            var returned = _window.rootVisualElement.Q("row");
            Assert.That(ReferenceEquals(row, returned) ? RingOpacity(row) : "remounted", Is.EqualTo("0"));
        }

        private VisualElement LeaveMidExit(System.Func<VNode> render)
        {
            _mounted = V.Mount(_window.rootVisualElement, V.Component(render, key: "host"));
            _mounted.DrainForTest();
            var row = _window.rootVisualElement.Q("row");
            Rerender(1);
            return row;
        }

        private void Rerender(int generation)
        {
            s_generation = generation;
            s_hostFiber.ScheduleRerenderForTest(FiberUpdatePriority.Normal);
            _mounted.DrainForTest();
        }

        private static string Milliseconds(StyleList<TimeValue> duration)
        {
            if (duration.value is not { Count: > 0 } list)
            {
                return duration.keyword.ToString();
            }
            var value = list[0];
            return (value.unit == TimeUnit.Second ? value.value * 1000f : value.value) + "ms";
        }

        private static string RingOpacity(VisualElement element)
        {
            if (RingOverlay.TryGet(element) is not { } binding)
            {
                return "no ring";
            }
            var opacity = binding.Overlay.style.opacity;
            return opacity.keyword == StyleKeyword.Undefined ? opacity.value.ToString() : opacity.keyword.ToString();
        }

        private static string ClassesNow() => s_generation == 0 ? s_firstClasses : s_returningClasses;

        [Component(Compiler = false)]
        private static VNode WrappedRow()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var children = s_generation == 1
                ? System.Array.Empty<VNode>()
                : new VNode[]
                {
                    V.Div(name: "row", key: "row", className: ClassesNow(), children: new VNode[]
                    {
                        V.Motion(transition: s_config, children: new VNode[] { V.Label(text: "row") }),
                    }),
                };
            return V.AnimatePresence(key: "presence", children: children);
        }

        [Component(Compiler = false)]
        private static VNode MotionRow()
        {
            s_hostFiber = FiberAmbientStack.Current;
            var children = s_generation == 1
                ? System.Array.Empty<VNode>()
                : new VNode[]
                {
                    V.Motion(name: "row", key: "row", className: ClassesNow(), transition: s_config,
                        children: new VNode[] { V.Label(text: "row") }),
                };
            return V.AnimatePresence(key: "presence", children: children);
        }
    }
}
