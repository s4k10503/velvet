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
        private static string s_base;
        private static int s_entered;
        private static StateUpdater<string> s_setBase;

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
            s_base = null;
            s_entered = 0;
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
                    ? V.Motion(name: "m", className: s_base, variants: s_poses, initial: "from",
                        animate: label == "from" ? "to" : label, transition: s_transition, onEnterComplete: () => s_entered++)
                    : V.Motion(name: "m", className: s_base, variants: s_poses, animate: label, transition: s_transition,
                        enterOnMount: false),
            });
        }

        // A Motion entering over a class of its own that a state gives it.
        [Component]
        private static VNode Rebased()
        {
            var (own, setOwn) = Hooks.UseState("p-8");
            s_setBase = setOwn;
            return V.Div(className: Host, children: new VNode[]
            {
                V.Motion(name: "m", className: own, variants: s_poses, initial: "from", animate: "to",
                    transition: s_transition),
            });
        }

        // A label that rests outside the class declaring the unit, then none, then one that enters inside it.
        [Component]
        private static VNode Handover()
        {
            var label = Hooks.UseStore(s_store, s => s.Label);
            return label switch
            {
                "from" => V.Motion(key: "first", name: "m", elementType: typeof(Label), variants: s_poses, animate: "to",
                    transition: s_transition, enterOnMount: false),
                "to" => V.Div(key: "second", className: Host, children: new VNode[]
                {
                    V.Motion(name: "m", elementType: typeof(Label), variants: s_poses, initial: "from", animate: "to",
                        transition: s_transition),
                }),
                _ => null,
            };
        }

        // A box that leaves on its to pose once the label is no longer the first.
        [Component]
        private static VNode Leaving()
        {
            var label = Hooks.UseStore(s_store, s => s.Label);
            return V.AnimatePresence(children: new VNode[]
            {
                label == "from"
                    ? V.Motion(key: "box", name: "m", className: s_base, variants: s_poses, animate: "from", exit: "to",
                        transition: s_transition, enterOnMount: false)
                    : null,
            });
        }

        // A box that enters inside the class declaring the unit, and leaves on its third pose once the label is another.
        [Component]
        private static VNode EnteringThenLeaving()
        {
            var label = Hooks.UseStore(s_store, s => s.Label);
            return V.Div(className: Host, children: new VNode[]
            {
                V.AnimatePresence(children: new VNode[]
                {
                    label == "from"
                        ? V.Motion(key: "box", name: "m", variants: s_poses, initial: "from", animate: "to", exit: "third",
                            transition: s_transition)
                        : null,
                }),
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

        private void SetLabel(string label)
        {
            s_store.Set(label);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        // Both sheets, so that a pose read before the element is styled finds the root's 3px and one read after it finds
        // the 5px of the class the element sits under.
        private VisualElement MountUnderRedeclaredUnit(string from, string to, StyleTransitionConfig transition)
        {
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(ScopedSheet));
            return Mount(RootSheet, from, to, transition);
        }

        private static StyleTransitionConfig Driven(TransitionType type)
            => type == TransitionType.Spring ? s_spring : s_bezier;

        private void Ticks(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Tick();
            }
        }

        // Advances the panel's scheduler alone, without the style pass of a frame.
        private void SchedulerTicks(int count)
        {
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(Root.panel, UseFrameFakeClockHost.ReadFakeClock);
            for (var i = 0; i < count; i++)
            {
                UseFrameFakeClockHost.Ms += StyleAnimateDriver.TickMs;
                EditorPanelTestHelpers.DriveSchedulerOnce(Root.panel);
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
            "padding-top" => style => style.paddingTop,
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

        [TestCase("p-8", "p-2", "p-4", "padding-left", 6f, 12f)]
        [TestCase("pt-4", "p-0", "p-8", "padding-top", 0f, 24f)]
        [TestCase("pt-guttertest", "p-0", "p-8", "padding-top", 0f, 24f)]
        [TestCase("!pt-4", "p-0", "p-8", "padding-left", 0f, 24f)]
        [TestCase("p-8", "p-2", "", "padding-left", 6f, 24f)]
        [TestCase("p-guttertest", "p-2", "", "padding-left", 6f, 10f)]
        [TestCase("pt-4", "p-2", "", "padding-top", 6f, 12f)]
        public void Given_ABaseClassOfTheProjectsScale_When_ABezierPlaysBetweenPoses_Then_ItTravelsToWhatTheElementRestsAt(
            string baseClass, string from, string to, string property, float start, float expected)
        {
            // Arrange
            s_base = baseClass;
            var box = Play(RootSheet, "opacity-0 " + from, "opacity-100 " + to, s_bezier);

            // Act
            Ticks(10);

            // Assert
            Assert.That(Target(box, Property(property), start), Is.EqualTo(expected).Within(0.05f));
        }

        [Test]
        public void Given_ABaseSideOfTheProjectsScale_When_AnExitPoseNamesTheWholeBox_Then_TheSideTravelsToThePosesValue()
        {
            // Arrange
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(RootSheet));
            s_transition = s_bezier;
            s_base = "pt-4";
            s_poses = new Dictionary<string, MotionVariant> { ["from"] = "opacity-0", ["to"] = "opacity-100 p-8" };
            _mounted = V.Mount(Root, V.Component(Leaving, key: "root"));
            Ticks(2);

            // Act
            SetLabel("none");
            Ticks(10);

            // Assert
            Assert.That(Target(Root.Q<VisualElement>("m"), Property("padding-top"), start: 12f), Is.EqualTo(24f).Within(0.05f));
        }

        [TestCase("p-8", "p-2", "p-4", "padding-left", 12f)]
        [TestCase("pt-4", "p-0", "p-8", "padding-top", 24f)]
        [TestCase("pt-guttertest", "p-0", "p-8", "padding-top", 24f)]
        [TestCase("inset-s-5", "inset-0", "inset-2", "right", 6f)]
        [TestCase("inset-s-5", "left-0", "left-2", "right", 40f)]
        [TestCase("p-8", "p-2", "", "padding-left", 24f)]
        public void Given_ABaseClassOfTheProjectsScale_When_APlayBetweenPosesEnds_Then_ThePoseHoldsTheSidesItNames(
            string baseClass, string from, string to, string property, float expected)
        {
            // Arrange
            s_base = baseClass;
            var box = Play(RootSheet, "opacity-0 " + from, "opacity-100 " + to, s_bezier);

            // Act
            AdvancePast(0.4f);

            // Assert
            Assert.That(Property(property)(box.style).value.value, Is.EqualTo(expected));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_AMotionEnteringUnderAClassThatDeclaresTheRootsUnitAgain_When_ItsFirstFrameIsDrawn_Then_ItShowsItsFromPoseInThatClasssUnit(
            TransitionType type)
        {
            // Arrange
            s_enters = true;
            var box = MountUnderRedeclaredUnit("opacity-0 p-2", "opacity-100 p-4", Driven(type));

            // Act
            Tick();

            // Assert
            Assert.That(box.resolvedStyle.paddingLeft, Is.EqualTo(10f).Within(0.01f));
        }

        [Test]
        public void Given_ALabelThatRestedUnderAnotherUnit_When_ItIsRentedAgainAndEntersUnderAClasssUnit_Then_ItTravelsToThatClasssValue()
        {
            // Arrange
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(RootSheet));
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(ScopedSheet));
            s_transition = s_bezier;
            s_poses = new Dictionary<string, MotionVariant> { ["from"] = "opacity-0 p-0", ["to"] = "opacity-100 p-4" };
            _mounted = V.Mount(Root, V.Component(Handover, key: "root"));
            Ticks(2);
            var first = Root.Q<VisualElement>("m");
            SetLabel("none");

            // Act
            SetLabel("to");
            Ticks(10);

            // Assert — NaN where the second label is not the one the first was.
            var second = Root.Q<VisualElement>("m");
            Assert.That(ReferenceEquals(first, second) ? Target(second, Property("padding-left")) : float.NaN,
                Is.EqualTo(20f).Within(0.05f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_AMotionNoFrameHasStyledYet_When_ItsLabelChanges_Then_ItTravelsToTheValueOfTheClassItIsUnder(
            TransitionType type)
        {
            // Arrange
            var box = MountUnderRedeclaredUnit("opacity-0 p-0", "opacity-100 p-4", Driven(type));

            // Act
            SetLabel("to");
            Ticks(15);

            // Assert
            Assert.That(Target(box, Property("padding-left")), Is.EqualTo(20f).Within(0.05f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_AnEnterNoFrameHasStyledYet_When_TheLabelChanges_Then_TheNewPlayStartsFromTheEntersFromPose(
            TransitionType type)
        {
            // Arrange
            s_enters = true;
            var box = MountUnderRedeclaredUnit("opacity-0 p-2", "opacity-100 p-4", Driven(type));
            s_poses["third"] = "opacity-50 p-8";

            // Act
            SetLabel("third");
            Tick();

            // Assert — opacity runs from 0 to 0.5 beside the 30px the padding has to go, so it says how far that has come.
            Assert.That(box.style.paddingLeft.value.value - box.style.opacity.value * 60f, Is.EqualTo(10f).Within(0.05f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_AnEnterOffThePanel_When_TheLabelChangesBeforeTheTreeIsAdded_Then_TheNewPlayStartsFromTheEntersFromPose(
            TransitionType type)
        {
            // Arrange
            s_enters = true;
            s_transition = Driven(type);
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["from"] = "opacity-0 p-2", ["to"] = "opacity-100 p-4", ["third"] = "opacity-50 p-8",
            };
            var detached = new VisualElement();
            detached.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(RootSheet));
            detached.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(ScopedSheet));
            _mounted = V.Mount(detached, V.Component(Box, key: "root"));
            SetLabel("third");

            // Act
            Root.Add(detached);
            Tick();

            // Assert
            Assert.That(detached.Q<VisualElement>("m").resolvedStyle.paddingLeft, Is.EqualTo(10f).Within(0.01f));
        }

        [Test]
        public void Given_ABaseTranslateOfTheUnitAClassDeclares_When_AMotionEntersAlongTheOtherAxis_Then_TheBaseAxisStaysAtThatClasssValue()
        {
            // Arrange
            s_enters = true;
            s_base = "translate-y-4";
            var box = MountUnderRedeclaredUnit("opacity-0 translate-x-0", "opacity-100 translate-x-2", s_bezier);

            // Act
            Ticks(10);

            // Assert — NaN where the enter is not under way.
            Assert.That(box.style.opacity.value is > 0.05f and < 0.95f ? box.style.translate.value.y.value : float.NaN,
                Is.EqualTo(20f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_AnEnterWhoseFromPoseNamesNothingItsToPoseMoves_When_ItsElementIsStyled_Then_ItCompletes(TransitionType type)
        {
            // Arrange
            s_enters = true;
            MountUnderRedeclaredUnit("flex", "p-4", Driven(type));
            var before = s_entered;

            // Act
            Ticks(3);

            // Assert — -1 where the enter completed without waiting for the styles.
            Assert.That(before == 0 ? s_entered : -1, Is.EqualTo(1));
        }

        [Test]
        public void Given_AnEnterWaitingForItsFirstStyles_When_TheTreeIsDisposed_Then_TheElementKeepsNoSheetOfTheWait()
        {
            // Arrange
            s_enters = true;
            var box = MountUnderRedeclaredUnit("opacity-0 p-2", "opacity-100 p-4", s_bezier);
            var waiting = box.styleSheets.count;

            // Act
            _mounted.Dispose();

            // Assert — -1 where the enter was not waiting.
            Assert.That(waiting == 1 ? box.styleSheets.count : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_AnEnterWaitingForItsFirstStyles_When_ThePanelUpdatesOnlyItsScheduler_Then_ItStarts()
        {
            // Arrange
            s_enters = true;
            var box = MountUnderRedeclaredUnit("opacity-0 p-2", "opacity-100 p-4", s_bezier);
            var waiting = box.styleSheets.count;

            // Act
            SchedulerTicks(5);

            // Assert — NaN where the enter was not waiting.
            Assert.That(waiting == 1 ? box.style.opacity.value : float.NaN, Is.GreaterThan(0f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_AnEnterNoFrameHasStyledYet_When_ItsBoxIsRemoved_Then_TheExitStartsFromTheEntersFromPose(
            TransitionType type)
        {
            // Arrange
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(RootSheet));
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(ScopedSheet));
            s_transition = Driven(type);
            s_poses = new Dictionary<string, MotionVariant>
            {
                ["from"] = "opacity-0 p-2", ["to"] = "opacity-100 p-4", ["third"] = "opacity-50 p-8",
            };
            _mounted = V.Mount(Root, V.Component(EnteringThenLeaving, key: "root"));

            // Act
            SetLabel("none");
            Tick();

            // Assert — opacity runs from 0 to 0.5 beside the 30px the padding has to go, so it says how far that has come.
            var style = Root.Q<VisualElement>("m").style;
            Assert.That(style.paddingLeft.value.value - style.opacity.value * 60f, Is.EqualTo(10f).Within(0.05f));
        }

        [Test]
        public void Given_AnEnterMovingItsScale_When_AWaitingExitPoseDropsANamedStep_Then_TheScaleRunsOnToRest()
        {
            // Arrange
            var box = Mount(RootSheet, "", "", s_bezier);
            Ticks(2);
            var scheduler = _mounted.Root.Reconciler.HostContext().Host.Motion.StyleAnimationScheduler;
            var enter = new StyleTransitionConfig { DurationSec = 1f, Easing = EasingMode.Linear };
            scheduler.PlayVariantEnter(box, new[] { "opacity-0", "scale-50" }, new[] { "opacity-100", "p-guttertest" }, enter);
            Ticks(30);
            var partWay = box.resolvedStyle.scale.value.x < 0.9f;

            // Act
            scheduler.CancelEnter(box);
            scheduler.PlayExit(box, new StyleTransitionConfig
            {
                DurationSec = 1f, Easing = EasingMode.Linear, ExitFromClass = "opacity-100 p-guttertest", ExitToClass = "opacity-0",
            }, onComplete: null, restoreFromOnCancel: true, additionalDelaySec: 5f);
            Ticks(50);

            // Assert — NaN where the enter was not part way.
            Assert.That(partWay ? box.resolvedStyle.scale.value.x : float.NaN, Is.EqualTo(1f).Within(0.001f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_ABaseStepBesideAnEnterThatReadsNoTheme_When_ItEntersUnderAClasssUnit_Then_TheBaseStepKeepsThatUnit(
            TransitionType type)
        {
            // Arrange
            s_enters = true;
            s_base = "translate-y-4";
            var box = MountUnderRedeclaredUnit("opacity-0 translate-x-[0px]", "opacity-100 translate-x-[8px]", Driven(type));

            // Act
            Ticks(10);

            // Assert — NaN where the enter is not under way.
            Assert.That(box.style.opacity.value is > 0.05f and < 0.95f ? box.style.translate.value.y.value : float.NaN,
                Is.EqualTo(20f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_AnEnterWhoseAnimatePoseUncoversABaseClass_When_ItRuns_Then_ItTravelsToTheBaseClasssValue(
            TransitionType type)
        {
            // Arrange — from the 10px the unit gives the initial pose to the 40px it gives the base class.
            s_enters = true;
            s_base = "p-8";
            var box = MountUnderRedeclaredUnit("opacity-0 p-2", "opacity-100", Driven(type));

            // Act
            Ticks(10);

            // Assert
            Assert.That(Target(box, Property("padding-left"), start: 10f), Is.EqualTo(40f).Within(0.05f));
        }

        [Test]
        public void Given_AnEnterWhoseAnimatePoseUncoversABracketValue_When_ItRuns_Then_ItTravelsToThatValue()
        {
            // Arrange
            s_enters = true;
            s_base = "p-[40px]";
            var box = MountUnderRedeclaredUnit("opacity-0 p-[10px]", "opacity-100", s_bezier);

            // Act
            Ticks(10);

            // Assert
            Assert.That(Target(box, Property("padding-left"), start: 10f), Is.EqualTo(40f).Within(0.05f));
        }

        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_AnEnterNoFrameHasStyledYet_When_ItsOwnClassChanges_Then_ItTravelsToTheNewClasssValue(
            TransitionType type)
        {
            // Arrange — from the 10px the unit gives the initial pose.
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(RootSheet));
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(ScopedSheet));
            s_transition = Driven(type);
            s_poses = new Dictionary<string, MotionVariant> { ["from"] = "opacity-0 p-2", ["to"] = "opacity-100" };
            _mounted = V.Mount(Root, V.Component(Rebased, key: "root"));

            // Act
            s_setBase.Invoke("p-4");
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Ticks(10);

            // Assert
            Assert.That(Target(Root.Q<VisualElement>("m"), Property("padding-left"), start: 10f),
                Is.EqualTo(20f).Within(0.05f));
        }

        // The label's p-8 outranks the initial pose's p-2 in the cascade, and is on the element by the pass that plans the enter.
        [TestCase(TransitionType.Bezier)]
        [TestCase(TransitionType.Spring)]
        public void Given_AnUnstyledEnterUncoveringItsOwnClass_When_TheLabelChanges_Then_TheNewPlayStartsFromTheEntersFromPose(
            TransitionType type)
        {
            // Arrange
            s_enters = true;
            s_base = "p-1";
            var box = MountUnderRedeclaredUnit("opacity-0 p-2", "opacity-100", Driven(type));
            s_poses["third"] = "opacity-50 p-8";

            // Act
            SetLabel("third");
            Tick();

            // Assert — opacity runs from 0 to 0.5 beside the 30px the padding has to go, so it says how far that has come.
            Assert.That(box.style.paddingLeft.value.value - box.style.opacity.value * 60f, Is.EqualTo(10f).Within(0.05f));
        }
    }
}
