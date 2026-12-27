using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a render given up behind a Motion leaves the panel's styles alone, where the Motion's poses name steps
    /// of the project's theme that no style pass has given its element yet.
    /// </summary>
    [TestFixture]
    internal sealed class DiscardedMotionStyleTests : MotionSimulatedPanelTestsBase
    {
        private const string Sheets = "Packages/com.velvet.core/Runtime/Styling/Tests/Editor/";

        private static readonly StyleTransitionConfig s_play = new() { Type = TransitionType.Spring };
        private static readonly StyleTransitionConfig s_before = new()
        {
            Type = TransitionType.Spring, When = TransitionWhen.BeforeChildren,
        };
        private static readonly StyleTransitionConfig s_after = new()
        {
            Type = TransitionType.Spring, When = TransitionWhen.AfterChildren,
        };

        private static readonly Dictionary<string, MotionVariant> s_poses = new()
        {
            ["from"] = "opacity-0 p-2", ["to"] = "opacity-100 p-4",
        };

        private static readonly Dictionary<string, Func<int, VNode>> s_scenes = new()
        {
            ["children waiting for its play"] = step => Parent(step, s_before),
            ["a play waiting for its children"] = step => Parent(step, s_after),
            ["children waiting for its exit"] = step => V.AnimatePresence(children: new VNode[]
            {
                step == 0
                    ? V.Motion(key: "box", name: "m", variants: s_poses, animate: "from", exit: "to", transition: s_before,
                        enterOnMount: false, children: new VNode[] { Child() })
                    : null,
            }),
        };

        private static Func<int, VNode> s_scene;
        private static StateUpdater<int> s_setStep;
        private static bool s_reads;

        private MountedTree _mounted;

        public override void SetUp()
        {
            base.SetUp();
            VelvetStyleUtilities.AttachTo(Root);
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(Sheets + "ThemeTokenSheet.uss"));
            Root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(Sheets + "ThemeTokenScopedSheet.uss"));
            s_reads = true;
        }

        public override void TearDown()
        {
            _mounted?.Dispose();
            base.TearDown();
        }

        private static IEnumerable<string> Scenes() => s_scenes.Keys;

        [Test]
        public void Given_AMotionNoFrameHasStyledYet_When_ARenderThatChangesItsPoseIsGivenUp_Then_ItIsStillUnstyled(
            [ValueSource(nameof(Scenes))] string scene)
        {
            // Arrange
            Mount(s_scenes[scene]);

            // Act
            GiveUpTheChange();

            // Assert — the from pose's opacity is 0 once a style pass has run.
            Assert.That(Root.Q<VisualElement>("m").resolvedStyle.opacity, Is.EqualTo(1f));
        }

        // GREEN_ON_BASE(characterization): the base cleans the elements a suspended walk made as it rolls the walk back,
        // which cancels an enter waiting on one.
        [Test]
        public void Given_AnEnterThatWaitsForItsElementsStyles_When_TheRenderThatMountsItIsGivenUp_Then_TheElementKeepsNoSheetOfTheWait()
        {
            // Arrange
            s_reads = false;
            Mount(EnteringScene);
            Change();
            var waiting = Entered.Last.styleSheets.count;
            _mounted.Dispose();
            Entered.Last = null;
            s_reads = true;
            Mount(EnteringScene);

            // Act
            GiveUpTheChange();

            // Assert — -1 where an enter that commits is not waiting, or the render given up made no element.
            Assert.That(waiting == 1 ? Entered.Last?.styleSheets.count ?? -1 : -1, Is.EqualTo(0));
        }

        // The element last made for an enter.
        private sealed class Entered : VisualElement
        {
            public static Entered Last;

            public Entered() => Last = this;
        }

        private void Mount(Func<int, VNode> scene)
        {
            s_scene = scene;
            _mounted = V.Mount(Root, V.Component(AppRender, key: "app"));
        }

        private void GiveUpTheChange()
        {
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            Change();
        }

        private void Change()
        {
            s_setStep.Invoke(1);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        private static VNode Parent(int step, StyleTransitionConfig transition)
            => V.Motion(name: "m", variants: s_poses, animate: step == 0 ? "from" : "to", transition: transition,
                enterOnMount: false, children: new VNode[] { Child() });

        private static VNode EnteringScene(int step)
            => step == 0
                ? null
                : V.Motion(elementType: typeof(Entered), variants: s_poses, initial: "from", animate: "to", transition: s_play);

        private static VNode Child() => V.Motion(name: "child", variants: s_poses, transition: s_play);

        [Component(Compiler = false)]
        private static VNode AppRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Div(className: "theme-token-host", children: new VNode[]
            {
                s_scene(step), step == 0 || !s_reads ? null : V.Component(ReaderRender, key: "reader"),
            });
        }

        [Component(Compiler = false)]
        private static VNode ReaderRender()
            => V.Label(text: $"{Hooks.Use<int>(static _ => new VelvetTaskCompletionSource<int>().Task, 1)}");
    }
}
