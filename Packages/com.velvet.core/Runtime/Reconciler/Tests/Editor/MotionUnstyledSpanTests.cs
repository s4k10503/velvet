using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies when a play that waits for a spring starts, where the spring's pose reads a spacing unit a class above
    /// it redeclares and no style pass has reached it: once the spring has covered the distance that class gives it,
    /// as it does where the pose spells the same distance out.
    /// </summary>
    [TestFixture]
    internal sealed class MotionUnstyledSpanTests : MotionSimulatedPanelTestsBase
    {
        private const string Sheets = "Packages/com.velvet.core/Runtime/Styling/Tests/Editor/";
        private const int MaxFrames = 400;

        // A hundred units at the 5px of the class; the theme root's unit is 3px.
        private const string FromTheTheme = "w-100";
        private const string SpelledOut = "w-[500px]";

        private static readonly Dictionary<string, MotionVariant> s_fade = new()
        {
            ["from"] = "opacity-0", ["to"] = "opacity-100",
        };

        private static readonly StyleTransitionConfig s_tween = new() { DurationSec = 0.05f };

        private static readonly Dictionary<string, Func<int, Dictionary<string, MotionVariant>, VNode>> s_scenes = new()
        {
            ["children behind a spring"] = static (step, poses) => Behind(step, poses, FadingChild()),
            ["a child mounted behind a spring"] = static (step, poses) => Behind(step, poses,
                step == 0 ? null : FadingChild(), initial: "from"),
            ["a parent behind its children's springs"] = static (step, poses) => V.Motion(
                name: "waiting", variants: s_fade, animate: Label(step), enterOnMount: false,
                transition: new StyleTransitionConfig { DurationSec = 0.05f, When = TransitionWhen.AfterChildren },
                children: new VNode[] { V.Motion(name: "spring", variants: poses, transition: Spring(TransitionWhen.Together)) }),
            ["children leaving behind a spring"] = static (step, poses) => V.AnimatePresence(children: new VNode[]
            {
                step == 0
                    ? V.Motion(key: "box", name: "spring", variants: poses, animate: "from", exit: "to", enterOnMount: false,
                        transition: Spring(TransitionWhen.BeforeChildren), children: new VNode[] { FadingChild() })
                    : null,
            }),
        };

        private static Func<int, VNode> s_render;
        private static Dictionary<string, MotionVariant> s_poses;
        private static StateUpdater<int> s_setStep;

        private MountedTree _mounted;

        public override void SetUp()
        {
            base.SetUp();
            VelvetStyleUtilities.AttachTo(Root);
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(Sheets + "ThemeTokenSheet.uss"));
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(Sheets + "ThemeTokenScopedSheet.uss"));
        }

        public override void TearDown()
        {
            _mounted?.Dispose();
            base.TearDown();
        }

        private static IEnumerable<string> Scenes() => s_scenes.Keys;

        // GREEN_ON_BASE(characterization): the base measures such a spring before the play behind it starts. Never take the
        // branch of HeldSec's Measure that lays the panel out and this reddens.
        [Test]
        public void Given_ASpringNoStylePassHasReached_When_APlayWaitsForIt_Then_ItWaitsOutTheDistanceTheClassAboveGivesIt(
            [ValueSource(nameof(Scenes))] string scene)
        {
            // Arrange
            s_render = step => s_scenes[scene](step, s_poses);
            var expected = FramesUntilTheWaitEnds(SpelledOut, missing: -1);

            // Act
            var frames = FramesUntilTheWaitEnds(FromTheTheme, missing: -2);

            // Assert
            Assert.That(frames, Is.EqualTo(expected));
        }

        // Mounted with what waits for them: poses the child's first styles or its first layout give their values.
        private static readonly Dictionary<string, Func<Dictionary<string, MotionVariant>, VNode>> s_mounts = new()
        {
            ["children behind a spring"] = static poses => V.Motion(name: "spring", className: "w-[100px]", variants: poses,
                initial: "from", animate: "to", transition: Spring(TransitionWhen.BeforeChildren), children: new[] { FadingChild() }),
            ["a parent behind its children's springs"] = static poses => WaitingParent(poses, initial: "from"),
            ["a presence child behind its children's springs"] = static poses => V.AnimatePresence(
                children: new[] { WaitingParent(poses, initial: "from") }),
        };

        private static IEnumerable<string> Mounts() => s_mounts.Keys;

        [Test]
        public void Given_ASpringMountedWithWhatWaitsForIt_When_ItsDistanceIsKnownOnceItIsLaidOut_Then_TheWaitIsThatDistances(
            [ValueSource(nameof(Mounts))] string scene, [Values(true, false)] bool slides)
        {
            // Arrange
            int Frames(string from, int missing)
            {
                _mounted?.Dispose();
                var poses = new Dictionary<string, MotionVariant> { ["from"] = "opacity-0 " + from, ["to"] = "opacity-100" };
                s_render = _ => s_mounts[scene](poses);
                _mounted = V.Mount(Root, V.Component(AppRender, key: "app"));
                return FramesUntilItMoves(missing);
            }
            var expected = Frames(slides ? "translate-x-[116px]" : "translate-x-[500px]", missing: -1);

            // Act
            var frames = Frames(slides ? "translate-x-[calc(100%+16px)]" : "translate-x-100", missing: -2);

            // Assert
            Assert.That(frames, Is.EqualTo(expected));
        }

        // GREEN_ON_BASE(characterization): the base plays such an enter once. Drop PlayOnceMeasured's look at IsEntering and
        // this reddens: the enter completes twice.
        [Test]
        public void Given_AnEnterOfNoDurationBehindAChildsSlide_When_TheSlideIsMeasured_Then_TheEnterCompletesOnce(
            [Values(TransitionType.Tween, TransitionType.Bezier)] TransitionType type, [Values] bool inAPresence)
        {
            // Arrange
            var completed = 0;
            var slide = new Dictionary<string, MotionVariant>
            {
                ["from"] = "translate-x-[calc(100%+16px)]", ["to"] = "opacity-100",
            };
            var parent = V.Motion(key: "box", variants: s_fade, initial: "from", animate: "to",
                transition: new StyleTransitionConfig { Type = type, DurationSec = 0f, When = TransitionWhen.AfterChildren },
                onEnterComplete: () => completed++, children: new VNode[]
                {
                    V.Motion(className: "w-[100px]", variants: slide, transition: Spring(TransitionWhen.Together)),
                });
            s_render = _ => inAPresence ? V.AnimatePresence(children: new VNode[] { parent }) : parent;

            // Act
            _mounted = V.Mount(Root, V.Component(AppRender, key: "app"));
            for (var frame = 0; frame < MaxFrames; frame++) Tick();

            // Assert
            Assert.That(completed, Is.EqualTo(1));
        }

        private int FramesUntilItMoves(int missing)
        {
            for (var frame = 0; frame < MaxFrames; frame++)
            {
                if (Root.Q<VisualElement>("waiting").ClassListContains("opacity-100")) return frame;
                Tick();
            }
            return missing;
        }

        private int FramesUntilTheWaitEnds(string width, int missing)
        {
            _mounted?.Dispose();
            s_poses = new Dictionary<string, MotionVariant> { ["from"] = "w-0", ["to"] = width };
            _mounted = V.Mount(Root, V.Component(AppRender, key: "app"));
            s_setStep.Invoke(1);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            return FramesUntilItMoves(missing);
        }

        private static VNode WaitingParent(Dictionary<string, MotionVariant> poses, string initial)
            => V.Motion(key: "box", name: "waiting", variants: s_fade, initial: initial, animate: "to",
                transition: new StyleTransitionConfig { DurationSec = 0.05f, When = TransitionWhen.AfterChildren },
                children: new VNode[]
                {
                    V.Motion(name: "spring", className: "w-[100px]", variants: poses, transition: Spring(TransitionWhen.Together)),
                });

        private static string Label(int step) => step == 0 ? "from" : "to";

        private static StyleTransitionConfig Spring(TransitionWhen when) => new()
        {
            Type = TransitionType.Spring, Stiffness = 100f, Damping = 30f, Mass = 1f, When = when,
        };

        private static VNode FadingChild() => V.Motion(name: "waiting", variants: s_fade, transition: s_tween);

        private static VNode Behind(int step, Dictionary<string, MotionVariant> poses, VNode child, string initial = null)
            => V.Motion(name: "spring", variants: poses, initial: initial, animate: Label(step), enterOnMount: false,
                transition: Spring(TransitionWhen.BeforeChildren), children: new[] { child });

        [Component(Compiler = false)]
        private static VNode AppRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Div(className: "theme-token-host", children: new[] { s_render(step) });
        }
    }
}
