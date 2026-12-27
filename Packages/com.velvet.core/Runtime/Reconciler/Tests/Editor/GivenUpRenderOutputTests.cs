using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a render given up because a read beside it suspends leaves neither what it wrote nor what it rendered
    /// for the next one to diff against: an element it changed inside a boundary that then caught stands as it was
    /// committed, and a component below it is patched from the output it committed.
    /// </summary>
    [TestFixture]
    internal sealed class GivenUpRenderOutputTests
    {
        private sealed record Step(int Row, bool Throws, bool Reads);

        private static StateUpdater<Step> s_setStep;
        private static VelvetTaskCompletionSource<int> s_never;

        // Read by whether it is enabled, which a patch writes only where the two nodes differ. A text would hide what the
        // render left: StyleTextEffectResolver writes it again from the node a patch ends with.
        private static VNode Button(int row) => V.Button(name: "row", key: "row", enabled: row == 0);

        [Component(Compiler = false)]
        private static VNode Row(int row) => Button(row);

        [Component(Compiler = false)]
        private static VNode Throws(bool throws) => throws ? throw new InvalidOperationException("render") : null;

        [Component(Compiler = false)]
        private static VNode Reads(bool reads)
        {
            Hooks.Use(() => reads ? s_never.Task : VelvetTask.FromResult(0), reads);
            return null;
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode Boundary(Step step)
        {
            Hooks.UseFallback(_ => V.Label(text: "fallback", key: "fallback"));
            return V.Fragment(
                Button(step.Row),
                V.Div(key: "after-the-row", children: new VNode[] { V.Component(Throws, step.Throws, key: "throws") }));
        }

        [Component(Compiler = false)]
        private static VNode Host(bool insideABoundary)
        {
            var (step, setStep) = Hooks.UseState(new Step(0, Throws: false, Reads: false));
            s_setStep = setStep;
            return V.Fragment(
                insideABoundary ? V.Component(Boundary, step, key: "row") : V.Component(Row, step.Row, key: "row"),
                V.Div(key: "after-the-row", children: new VNode[] { V.Component(Reads, step.Reads, key: "reads") }));
        }

        private static bool? EnabledAfter(bool insideABoundary, params Step[] steps)
        {
            s_never = new VelvetTaskCompletionSource<int>();
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(Host, insideABoundary, key: "host"), CaughtErrors.Unlogged);
            foreach (var step in steps)
            {
                s_setStep.Invoke(step);
                mounted.FlushStateForTest();
            }
            return root.Q<Button>("row")?.enabledSelf;
        }

        // GREEN_ON_BASE(characterization): the base leaves the elements of a render it gives up alone.
        // Having ChildListWrites.StagesPatch answer false reddens it.
        [Test]
        public void Given_ACatchGivenUpAsASiblingSuspended_When_TheBoundaryRendersWhatItHadShown_Then_TheElementIsAsItWasCommitted()
        {
            // Act
            var enabled = EnabledAfter(insideABoundary: true, new Step(1, Throws: true, Reads: true), new Step(0, false, false));

            // Assert
            Assert.That(enabled, Is.True);
        }

        // GREEN_ON_BASE(characterization): the base patches from the output a component committed too.
        // Having FiberPassJournal.Rollback leave PreviousTree as the render wrote it reddens it.
        [Test]
        public void Given_AComponentWhoseRenderWasGivenUpAsASiblingSuspended_When_ItRendersTheSameOutputAgain_Then_ThatOutputIsShown()
        {
            // Act
            var enabled = EnabledAfter(insideABoundary: false, new Step(1, Throws: false, Reads: true), new Step(1, false, false));

            // Assert
            Assert.That(enabled, Is.False);
        }
    }
}
