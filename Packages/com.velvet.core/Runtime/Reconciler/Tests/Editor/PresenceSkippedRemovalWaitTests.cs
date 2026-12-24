using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;
using UnityEditor.UIElements.TestFramework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what a presence keeps of a key still exiting through a render an abort stopped before its removals:
    /// the exit wait the key still held, which a descendant's teardown settles, so that the key's exit still
    /// completes. A presence disposed with its tree while an exit plays completes
    /// that exit once.
    /// </summary>
    [TestFixture]
    internal sealed class PresenceSkippedRemovalWaitTests
    {
        private static readonly System.Collections.Generic.Dictionary<string, MotionVariant> s_fade = new()
        {
            ["hidden"] = "opacity-0",
            ["visible"] = "opacity-100",
        };

        private static Action<int> s_setHostTick;
        private static Action<bool> s_setInnerShown;

        private EditorPanelSimulator _sim;

        [SetUp]
        public void SetUp()
        {
            PanelSimulator.ResetCurrentTime();
            _sim = new EditorPanelSimulator { panelSize = new Vector2(800, 600) };
            _sim.ResetTimePerSimulatedFrameToDefault();
            s_setHostTick = null;
            s_setInnerShown = null;
            s_setStep = null;
            s_exitCompletions = 0;
        }

        [TearDown]
        public void TearDown()
        {
            _sim?.Dispose();
            _sim = null;
        }

        // GREEN_ON_BASE(refactor): no line of this case changed; a throwing ref in its file moved to AbortingRef.
        // Before that, as characterization: the merge base removed the key at once in the aborted render and put its wait
        // back. The drop of the settled ghost that render skips now puts it back.
        [Test]
        public void Given_AKeyWhoseOnlyExitWasATornDownDescendants_When_AnAbortedRenderReEmitsItsGhost_Then_ThePresenceKeepsItsExitWait()
        {
            // Arrange — the key's exit is under way, and its descendant is torn down, which settles it
            using var mounted = V.Mount(_sim.rootVisualElement, V.Component(WaitHostRender, key: "host"), CaughtErrors.Unlogged);
            s_setHostTick.Invoke(1);
            mounted.FlushStateForTest();
            s_setInnerShown.Invoke(false);
            mounted.FlushStateForTest();

            // Act — the render dropping the key's ghost aborts
            s_setHostTick.Invoke(2);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(mounted.Root.Reconciler.Context.PresenceStates.Values.Single().ExitWaits.ContainsKey("a"), Is.True);
        }

        // Framer lets the exit animation of a presence unmounted with its tree run out and then calls onExitComplete;
        // the disposal cancels the animation, so it completes the exit itself, and the frames after it add nothing.
        // GREEN_ON_BASE(refactor): no line of this case changed; a throwing ref in its file moved to AbortingRef.
        [Test]
        public void Given_APresenceOnAPanelWithAnExitPlaying_When_TheTreeIsDisposed_Then_OnExitCompleteRunsOnce()
        {
            // Arrange — the exit is a second long, and no frame passes before the disposal
            var mounted = V.Mount(_sim.rootVisualElement, V.Component(PlayingExitHostRender, key: "host"));
            s_setStep.Invoke(1);
            mounted.FlushStateForTest();

            // Act
            mounted.Dispose();
            for (var i = 0; i < 3; i++) _sim.FrameUpdateMs(16);

            // Assert
            Assert.That(s_exitCompletions, Is.EqualTo(1));
        }

        private static Action<int> s_setStep;
        private static int s_exitCompletions;

        // The child at step 0 and its exit from step 1.
        [Component(Compiler = false)]
        private static VNode PlayingExitHostRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Div(children: new VNode[]
            {
                V.AnimatePresence(key: "p", onExitComplete: () => s_exitCompletions++,
                    children: step == 0
                        ? new VNode[]
                        {
                            V.Motion(key: "a", variants: s_fade, animate: "visible", exit: "hidden",
                                transition: new StyleTransitionConfig { DurationSec = 1f }, enterOnMount: false),
                        }
                        : Array.Empty<VNode>()),
            });
        }

        private static readonly Func<VisualElement, Action> s_abortingRef = AbortingRef.Raising("Ref cleanup throw");

        [Component(Compiler = false)]
        private static VNode WaitRefChildRender(bool drop)
            => V.Label(text: "child",
                refCallback: drop ? null : s_abortingRef);

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode WaitBoundaryRender(int tick)
        {
            Hooks.UseFallback(_ => V.Label(text: "o-fallback"));
            return V.Component(WaitRefChildRender, tick == 2, key: "child");
        }

        [Component(Compiler = false)]
        private static VNode WaitInnerRender()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setInnerShown = setShown;
            return shown
                ? V.Motion(name: "descendant", variants: s_fade, initial: "hidden", animate: "visible", exit: "hidden",
                    transition: new StyleTransitionConfig { DurationSec = 0.3f })
                : null;
        }

        [Component(Compiler = false)]
        private static VNode WaitHostRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setHostTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(WaitBoundaryRender, tick, key: "o"),
                V.AnimatePresence(key: "p", children: tick == 0
                    ? new VNode[] { V.Div(key: "a", children: new VNode[] { V.Component(WaitInnerRender, key: "inner") }) }
                    : Array.Empty<VNode>()),
                V.Label(text: "tail:" + tick),
            });
        }
    }
}
