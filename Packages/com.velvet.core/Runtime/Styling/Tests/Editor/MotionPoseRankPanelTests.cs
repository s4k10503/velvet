using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.Editor;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// The value of a Motion's pose against the one its className gives, on a real panel: the pose's is shown, at rest as
    /// while it plays, as Framer Motion writes it to the style attribute.
    /// </summary>
    internal sealed class MotionPoseRankPanelTests : PanelTestBase
    {
        private const string StyleSheetPath = "Packages/com.velvet.core/Runtime/Styles/StyleUtilities.uss";

        private static string s_own;
        private static string s_label;
        private static string s_container;
        private static string s_hoverClass;
        private static Dictionary<string, MotionVariant> s_poses;
        private static StyleTransitionConfig s_transition;
        private static StateUpdater<int> s_render;

        private StyleSheet _sheet;

        protected override void LoadStyleSheets()
        {
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(StyleSheetPath);
            Assume.That(sheet, Is.Not.Null, "Precondition: the bundled StyleUtilities.uss loads");
            _window.rootVisualElement.styleSheets.Add(sheet);
        }

        [SetUp]
        public void SetUpMotion()
        {
            (s_own, s_label, s_container, s_hoverClass) = ("", "a", "", null);
            s_transition = StyleTransitionConfig.None;
        }

        [TearDown]
        public void TearDownSheet()
        {
            if (_sheet != null) UnityEngine.Object.DestroyImmediate(_sheet);
        }

        [Component(Compiler = false)]
        private static VNode Posed()
        {
            (_, s_render) = Hooks.UseState(0);
            return V.Div(className: s_container, children: new VNode[]
            {
                V.Motion(key: "m", name: "m", className: "w-[20px] h-[20px] " + s_own, variants: s_poses, animate: s_label,
                    transition: s_transition, enterOnMount: false, whileHoverClass: s_hoverClass,
                    children: new VNode[] { V.Div("w-[10px] h-[10px]"), V.Div("w-[10px] h-[10px]") }),
            });
        }

        // The Motion of s_own at rest in the pose a of s_poses, whose other one is b.
        private VisualElement Rest(string a, string b = "")
        {
            s_poses = new Dictionary<string, MotionVariant> { ["a"] = a, ["b"] = b };
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(_window.rootVisualElement.panel, UseFrameFakeClockHost.ReadFakeClock);
            _mounted = V.Mount(_window.rootVisualElement, V.Component(Posed));
            var element = _window.rootVisualElement.Q("m");
            Advance(element, 16);
            Advance(element, 16);
            return element;
        }

        private void Render(VisualElement element)
        {
            s_render.Invoke(static count => count + 1);
            _mounted.FlushStateForTest();
            ForcePanelUpdate(element.panel);
        }

        private static void Advance(VisualElement element, int ms)
        {
            UseFrameFakeClockHost.Ms += ms;
            EditorPanelTestHelpers.DriveSchedulerOnce(element.panel);
            EditorPanelTestHelpers.DriveAnimationsOnce(element.panel);
            ForcePanelUpdate(element.panel);
        }

        private static void Hover(VisualElement element)
        {
            using (var over = PointerOverEvent.GetPooled())
            {
                element.SimulateEvent(over);
            }
            ForcePanelUpdate(element.panel);
        }

        private static void Leave(VisualElement element)
        {
            using (var leave = PointerOutEvent.GetPooled())
            {
                element.SimulateEvent(leave);
            }
            ForcePanelUpdate(element.panel);
        }

        private void AttachSheet(string uss)
        {
            _sheet = ScriptableObject.CreateInstance<StyleSheet>();
            var impl = Activator.CreateInstance(StockStyleSheetImport.Impl!, true)!;
            try
            {
                StockStyleSheetImport.Import!.Invoke(impl, new object[] { _sheet, uss });
            }
            catch (System.Reflection.TargetInvocationException)
            {
                // The importer reports through its context, which this instance has none of; what it stored is used.
            }
            _window.rootVisualElement.styleSheets.Add(_sheet);
        }

        [Test]
        public void Given_AMotionWhoseClassNameGivesTheOpacity_When_ItRestsAtAPoseThatGivesAnother_Then_ThePosesShows(
            [Values("opacity-50", "opacity-[0.7]", "odd:opacity-50", "hover:opacity-50")] string own,
            [Values("opacity-20", "opacity-[0.2]")] string pose)
        {
            // Arrange
            s_own = own;
            var element = Rest(pose);

            // Act
            Hover(element);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(1e-4f));
        }

        [Test]
        public void Given_AContainerThatGivesItsChildrenTheOpacity_When_AMotionInItRestsAtAPoseThatGivesAnother_Then_ThePosesShows()
        {
            // Arrange
            s_container = "[&>*]:opacity-50";

            // Act
            var element = Rest("opacity-20");

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(1e-4f));
        }

        // GREEN_ON_BASE(characterization): the base ranks an important class of the Motion's own over its pose too. Ranking
        // MotionPoseRanks' classes at StyleLayerPriority.ImportantOf(Pose) reddens it.
        [Test]
        public void Given_AMotionWhoseClassNameGivesAnImportantOpacity_When_ItRestsAtAPoseThatGivesAnother_Then_ItsOwnShows()
        {
            // Arrange
            s_own = "!opacity-50";

            // Act
            var element = Rest("opacity-20");

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.5f).Within(1e-4f));
        }

        // GREEN_ON_BASE(characterization): the base ranks a variant of the pose's own over its plain class too. Ranking the
        // plain class as well (MotionPoseRanks.WithoutVariants) reddens it.
        [Test]
        public void Given_APoseWithAHoverOpacityOfItsOwn_When_ThePointerIsOverTheMotion_Then_TheHoverOpacityShows()
        {
            // Arrange
            s_own = "opacity-70";
            var element = Rest("opacity-20 hover:opacity-50");

            // Act
            Hover(element);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.5f).Within(1e-4f));
        }

        [Test]
        public void Given_AHoverClassOverAPose_When_ThePointerLeaves_Then_ThePosesValueComesBack()
        {
            // Arrange
            (s_own, s_hoverClass) = ("opacity-[0.7]", "opacity-50");
            var element = Rest("opacity-20");
            Hover(element);
            var hovered = element.resolvedStyle.opacity;

            // Act
            Leave(element);

            // Assert — NaN where the hover class never showed.
            Assert.That(Mathf.Abs(hovered - 0.5f) < 1e-3f ? element.resolvedStyle.opacity : float.NaN,
                Is.EqualTo(0.2f).Within(1e-4f));
        }

        [Test]
        public void Given_AMotionAtRestInAPose_When_ItsClassNameTurnsToAnotherOpacity_Then_ThePosesStillShows(
            [Values("opacity-50", "opacity-[0.7]")] string own)
        {
            // Arrange
            var element = Rest("opacity-20");

            // Act
            s_own = own;
            Render(element);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(1e-4f));
        }

        // NaN ahead of the change where the pose did not show.
        [Test]
        public void Given_APoseOverTheMotionsOwnOpacity_When_ItTurnsToAPoseThatGivesNone_Then_TheOwnOneShows(
            [Values("opacity-50", "opacity-[0.5]")] string own)
        {
            // Arrange
            s_own = own;
            var element = Rest("opacity-20");
            var posed = element.resolvedStyle.opacity;

            // Act
            s_label = "b";
            Render(element);
            Advance(element, 16);
            Advance(element, 16);

            // Assert
            Assert.That(Mathf.Abs(posed - 0.2f) < 1e-3f ? element.resolvedStyle.opacity : float.NaN,
                Is.EqualTo(0.5f).Within(1e-4f));
        }

        // A linear second from opacity-100 to opacity-20, over an opacity of the Motion's own.
        private VisualElement HalfWay(TransitionType type, string own)
        {
            s_own = own;
            s_transition = new StyleTransitionConfig
            {
                Type = type, DurationSec = 1f, Easing = EasingMode.Linear,
                BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
            };
            var element = Rest("opacity-100", "opacity-20");
            Hover(element);
            s_label = "b";
            Render(element);
            Advance(element, 16);
            Advance(element, 500);
            return element;
        }

        [Test]
        public void Given_AMotionWhoseClassNameGivesTheOpacity_When_AChangeOfPoseIsHalfWay_Then_TheOpacityIsBetweenThePoses(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type,
            [Values("opacity-50", "opacity-[0.3]", "hover:opacity-50")] string own)
        {
            // Arrange / Act
            var element = HalfWay(type, own);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.6f).Within(0.05f));
        }

        [Test]
        public void Given_AMotionWhoseClassNameGivesTheOpacity_When_AChangeOfPoseHasEnded_Then_TheNewPosesShows(
            [Values(TransitionType.Tween, TransitionType.Spring, TransitionType.Bezier)] TransitionType type,
            [Values("opacity-50", "opacity-[0.3]", "hover:opacity-50")] string own)
        {
            // Arrange
            var element = HalfWay(type, own);

            // Act
            for (var i = 0; i < 20; i++) Advance(element, 200);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(1e-3f));
        }

        [Test]
        public void Given_AProjectThatGivesAnOpacityClassAnotherValue_When_AMotionRestsAtAPoseOfIt_Then_TheProjectsValueShows(
            [Values("opacity-50", "opacity-[0.7]")] string own)
        {
            // Arrange
            AttachSheet(".opacity-20 { opacity: 0.3; }");
            s_own = own;

            // Act
            var element = Rest("opacity-20");

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.3f).Within(1e-4f));
        }

        [TestCase("app-half", "opacity-20")]
        [TestCase("opacity-50", "app-faint")]
        [TestCase("opacity-[0.7]", "app-faint")]
        public void Given_AnOpacityOfTheMotionsOwnAndOneOfItsPose_When_OneIsOfAnApplicationsStylesheet_Then_ThePosesShows(
            string own, string pose)
        {
            // Arrange
            AttachSheet(".app-faint { opacity: 0.2; } .app-half { opacity: 0.5; }");
            s_own = own;
            var element = Rest(pose);

            // Act — the frames the class of a stylesheet is read over.
            for (var i = 0; i < 3; i++) Advance(element, 16);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(1e-4f));
        }

        [Test]
        public void Given_AMotionWhoseClassNameGivesAGap_When_ItRestsAtAPoseThatGivesAnother_Then_ThePosesSpacesTheChildren()
        {
            // Arrange
            s_own = "flex flex-row w-[100px] gap-6";

            // Act
            var element = Rest("gap-2");

            // Assert — a first child of 10 and the 8 of gap-2.
            Assert.That(element[1].layout.x, Is.EqualTo(18f).Within(0.5f));
        }
    }
}
