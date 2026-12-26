using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies where a Motion travels when a pose names a class the project's theme gives a value: to what the
    /// class resolves to on the element, not to the step of the default scale. Each play moves opacity from 0 to 1
    /// beside the length, so the opacity a tick shows says how far along the length has to be.
    /// </summary>
    [TestFixture]
    internal sealed class MotionThemeSpacingTests : MotionSimulatedPanelTestsBase
    {
        private const string Sheets = "Packages/com.velvet.core/Runtime/Styling/Tests/Editor/";
        private const string RootSheet = Sheets + "ThemeTokenSheet.uss";
        private const string ScopedSheet = Sheets + "ThemeTokenScopedSheet.uss";
        private const string ClearedSheet = Sheets + "ThemeTokenAllClearedSheet.uss";
        private const string RedeclaredSheet = Sheets + "ThemeTokenRedeclaredSheet.uss";
        private const string Host = "theme-token-host";

        private readonly record struct LabelState(string Label);

        private sealed class LabelStore : Store<LabelState>
        {
            public LabelStore() : base(new LabelState("from")) { }
            public void Set(string label) => SetState(_ => new LabelState(label));
            protected override void ResetCore() => SetState(_ => new LabelState("from"));
        }

        private static readonly StyleTransitionConfig s_bezier = new()
        {
            Type = TransitionType.Bezier, DurationSec = 0.4f, BezierX1 = 0f, BezierY1 = 0f, BezierX2 = 1f, BezierY2 = 1f,
        };

        // Overdamped, so nothing overshoots the 1 that opacity is clamped to.
        private static readonly StyleTransitionConfig s_spring = new()
        {
            Type = TransitionType.Spring, Stiffness = 100f, Damping = 30f, Mass = 1f,
        };

        private static LabelStore s_store;
        private static Dictionary<string, MotionVariant> s_poses;
        private static StyleTransitionConfig s_transition;
        private static string s_host;
        private static bool s_enters;

        private MountedTree _mounted;

        public override void SetUp()
        {
            base.SetUp();
            VelvetStyleUtilities.AttachTo(Root);
            s_store = new LabelStore();
            s_poses = null;
            s_transition = null;
            s_host = Host;
            s_enters = false;
        }

        public override void TearDown()
        {
            _mounted?.Dispose();
            s_store?.Dispose();
            base.TearDown();
        }

        [Component]
        private static VNode Box()
        {
            var label = Hooks.UseStore(s_store, s => s.Label);
            return V.Div(name: "host", className: s_host, children: new VNode[]
            {
                s_enters
                    ? V.Motion(name: "m", variants: s_poses, initial: "from", animate: "to", transition: s_transition)
                    : V.Motion(name: "m", variants: s_poses, animate: label, transition: s_transition, enterOnMount: false),
            });
        }

        private VisualElement Mount(string sheet, string from, string to, StyleTransitionConfig transition)
        {
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(sheet));
            s_transition = transition;
            s_poses = new Dictionary<string, MotionVariant> { ["from"] = from, ["to"] = to };
            _mounted = V.Mount(Root, V.Component(Box, key: "root"));
            return Root.Q<VisualElement>("m");
        }

        // Mounts the box in its from pose and starts the play to the other.
        private VisualElement Play(string sheet, string from, string to, StyleTransitionConfig transition)
        {
            var box = Mount(sheet, from, to, transition);
            Tick();
            Tick();
            s_store.Set("to");
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            return box;
        }

        private void Ticks(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Tick();
            }
        }

        // The value the play is heading for, worked out from the opacity it shows on the way there from start; NaN
        // where the play is not under way.
        private static float Target(VisualElement box, Func<IStyle, StyleLength> read, float start = 0f)
        {
            var along = box.style.opacity.value;
            var length = read(box.style);
            return along > 0.05f && along < 0.95f && length.keyword == StyleKeyword.Undefined
                ? start + (length.value.value - start) / along
                : float.NaN;
        }

        private static Func<IStyle, StyleLength> Property(string name) => name switch
        {
            "padding-left" => style => style.paddingLeft,
            "margin-top" => style => style.marginTop,
            "width" => style => style.width,
            "left" => style => style.left,
            "right" => style => style.right,
            "translate-x" => style => style.translate.value.x,
            "translate-y" => style => style.translate.value.y,
            "font-size" => style => style.fontSize,
            "radius" => style => style.borderTopLeftRadius,
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

        [TestCase("p-0", "p-4", "padding-left", 12f)]
        [TestCase("p-0", "!p-4", "padding-left", 12f)]
        [TestCase("p-0", "p-guttertest", "padding-left", 10f)]
        [TestCase("p-0", "p-7", "padding-left", 10f)]
        [TestCase("ps-0", "ps-4", "padding-left", 12f)]
        [TestCase("mt-0", "-mt-2", "margin-top", -6f)]
        [TestCase("mbs-0", "mbs-4", "margin-top", 12f)]
        [TestCase("w-0", "w-guttertest", "width", 10f)]
        [TestCase("translate-x-0", "translate-x-2", "translate-x", 6f)]
        [TestCase("translate-x-0", "-translate-x-2", "translate-x", -6f)]
        [TestCase("inset-0", "inset-s-5", "left", 15f)]
        [TestCase("inset-0", "inset-s-5", "right", 40f)]
        public void Given_AProjectSpacingScale_When_ABezierPlaysToAPoseNamingAStep_Then_ItTravelsToTheProjectsValue(
            string from, string to, string property, float expected)
        {
            // Arrange
            var box = Play(RootSheet, "opacity-0 " + from, "opacity-100 " + to, s_bezier);

            // Act
            Ticks(10);

            // Assert
            Assert.That(Target(box, Property(property)), Is.EqualTo(expected).Within(0.05f));
        }

        [TestCase("p-0", "p-4", "padding-left", 12f)]
        [TestCase("p-0", "p-guttertest", "padding-left", 10f)]
        [TestCase("translate-x-0", "translate-x-2", "translate-x", 6f)]
        public void Given_AProjectSpacingScale_When_ASpringPlaysToAPoseNamingAStep_Then_ItTravelsToTheProjectsValue(
            string from, string to, string property, float expected)
        {
            // Arrange
            var box = Play(RootSheet, "opacity-0 " + from, "opacity-100 " + to, s_spring);

            // Act
            Ticks(15);

            // Assert
            Assert.That(Target(box, Property(property)), Is.EqualTo(expected).Within(0.05f));
        }

        [Test]
        public void Given_ASpacingUnitDeclaredUnderAClass_When_AMotionInsideItPlaysToAStep_Then_ItTravelsToThatClasssValue()
        {
            // Arrange
            var box = Play(ScopedSheet, "opacity-0 p-0", "opacity-100 p-4", s_bezier);

            // Act
            Ticks(10);

            // Assert
            Assert.That(Target(box, Property("padding-left")), Is.EqualTo(20f).Within(0.05f));
        }

        [Test]
        public void Given_EveryNamespaceSetToInitialAndNoSpacing_When_AMotionPlaysToAStep_Then_NoPaddingIsPlayed()
        {
            // Arrange
            var box = Play(ClearedSheet, "opacity-0", "opacity-100 p-4", s_bezier);

            // Act
            Ticks(10);

            // Assert — a play that never started shows no opacity on the way.
            Assert.That(box.style.opacity.value is > 0.05f and < 0.95f ? box.resolvedStyle.paddingLeft : float.NaN,
                Is.EqualTo(0f));
        }

        [TestCase("text-[10px]", "text-lg", "font-size", 10f, 30f)]
        [TestCase("rounded-[0px]", "rounded-lg", "radius", 0f, 20f)]
        public void Given_AProjectDeclaringABundledVariableAgain_When_AMotionPlaysToItsClass_Then_ItTravelsToTheProjectsValue(
            string from, string to, string property, float start, float expected)
        {
            // Arrange
            var box = Play(RedeclaredSheet, "opacity-0 " + from, "opacity-100 " + to, s_bezier);

            // Act
            Ticks(10);

            // Assert
            Assert.That(Target(box, Property(property), start), Is.EqualTo(expected).Within(0.05f));
        }

        [Test]
        public void Given_AMotionEnteringOnMount_When_ItsPoseNamesAStep_Then_ItTravelsToTheProjectsValue()
        {
            // Arrange
            s_enters = true;
            var box = Mount(RootSheet, "opacity-0 p-0", "opacity-100 p-guttertest", s_bezier);

            // Act
            Ticks(10);

            // Assert
            Assert.That(Target(box, Property("padding-left")), Is.EqualTo(10f).Within(0.05f));
        }

        [Test]
        public void Given_AMotionEnteringUnderAClassThatDeclaresTheUnit_When_ItsPoseNamesAStep_Then_ItTravelsToThatClasssValue()
        {
            // Arrange
            s_enters = true;
            var box = Mount(ScopedSheet, "opacity-0 p-0", "opacity-100 p-4", s_bezier);

            // Act
            Ticks(10);

            // Assert
            Assert.That(Target(box, Property("padding-left")), Is.EqualTo(20f).Within(0.05f));
        }

        // The root's unit is what a play planned before the element is in the tree finds first.
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_AMotionEnteringUnderAClassThatDeclaresTheRootsUnitAgain_When_ItsPoseNamesAStep_Then_ItTravelsToThatClasssValue(
            TransitionType type)
        {
            // Arrange
            s_enters = true;
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(ScopedSheet));
            var box = Mount(RootSheet, "opacity-0 p-0", "opacity-100 p-4", type == TransitionType.Spring ? s_spring : s_bezier);

            // Act
            Ticks(15);

            // Assert
            Assert.That(Target(box, Property("padding-left")), Is.EqualTo(20f).Within(0.05f));
        }

        [Test]
        public void Given_ATweenEnter_When_ItsFromPoseNamesAStep_Then_TheElementStartsAtTheProjectsValue()
        {
            // Arrange
            s_enters = true;

            // Act
            var box = Mount(RootSheet, "p-guttertest", "p-0", new StyleTransitionConfig { DurationSec = 0.3f });

            // Assert
            Assert.That(box.style.paddingLeft.value.value, Is.EqualTo(10f));
        }

        [Test]
        public void Given_APlayToAStep_When_TheUnitChangesUnderWay_Then_ItKeepsTheTargetItStartedWith()
        {
            // Arrange
            s_host = Host + "-later";
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(ScopedSheet));
            var box = Play(RootSheet, "opacity-0 p-0", "opacity-100 p-4", s_bezier);
            Ticks(5);

            // Act
            Root.Q<VisualElement>("host").AddToClassList(Host);
            Ticks(5);

            // Assert
            Assert.That(Target(box, Property("padding-left")), Is.EqualTo(12f).Within(0.05f));
        }

        [Test]
        public void Given_APlayToAStep_When_TheUnitChangesUnderWayAndThePlayEnds_Then_TheElementShowsTheNewValue()
        {
            // Arrange
            s_host = Host + "-later";
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(ScopedSheet));
            var box = Play(RootSheet, "opacity-0 p-0", "opacity-100 p-4", s_bezier);
            Ticks(5);
            var started = Target(box, Property("padding-left"));

            // Act
            Root.Q<VisualElement>("host").AddToClassList(Host);
            AdvancePast(0.4f);

            // Assert — NaN where no play to the first value was under way when the unit changed.
            Assert.That(started is > 11.9f and < 12.1f ? box.style.paddingLeft.value.value : float.NaN, Is.EqualTo(20f));
        }

        [Test]
        public void Given_APresetEnterNamingAStep_When_ItShowsItsFirstPose_Then_TheElementHasTheProjectsValue()
        {
            // Arrange
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(RootSheet));
            var transition = new StyleTransitionConfig
            {
                DurationSec = 0.3f, EnterFromClass = "p-guttertest", EnterToClass = "p-0",
            };

            // Act
            _mounted = V.Mount(Root, V.AnimatePresence(children: new VNode[]
            {
                V.Motion(key: "m", name: "m", transition: transition),
            }));

            // Assert
            Assert.That(Root.Q<VisualElement>("m").style.paddingLeft.value.value, Is.EqualTo(10f));
        }
    }
}
