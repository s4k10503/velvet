#nullable enable
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what the render that shows the children of a <c>V.Suspense</c> again has of a transition an earlier render of
    /// them took up while they were hidden: its <c>isPending</c> cleared and its optimistic entries gone beside its writes,
    /// its error thrown, and an error boundary's reset made.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenTransitionOutcomeTests
    {
        // Enough for an update, the transition behind it and the deferred render that one asks for.
        private const int DrainsPerEvent = 4;

        private static readonly Dictionary<string, VelvetTaskCompletionSource<int>> s_reads = new();
        private static readonly Dictionary<string, StateUpdater<string>> s_set = new();
        private static readonly List<string> s_rendered = new();
        private static readonly MountOptions s_ignoringCaughtErrors = new() { OnCaughtError = (_, _) => { } };
        private static TransitionStarter s_start;
        private static TransitionStarter s_startElsewhere;
        private static Action<string> s_addOptimistic = null!;
        private static ErrorBoundaryReset s_reset;
        private static bool s_childThrows;

        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_reads.Clear();
            s_set.Clear();
            s_rendered.Clear();
            s_childThrows = false;
        }

        // A key that starts with "ready", or is "none", is read at once.
        private static void Read(string key)
            => Hooks.Use(() =>
            {
                if (key == "none" || key.StartsWith("ready", StringComparison.Ordinal)) return VelvetTask.FromResult(0);
                if (!s_reads.TryGetValue(key, out var read)) s_reads[key] = read = new VelvetTaskCompletionSource<int>();
                return read.Task;
            }, key);

        [Component(Compiler = false)]
        private static VNode ReadsItsState()
        {
            var (key, setKey) = Hooks.UseState("none");
            s_set["a"] = setKey;
            Read(key);
            return V.Label(text: "a:" + key);
        }

        [Component(Compiler = false)]
        private static VNode StartsATransition()
        {
            var (isPending, start) = Hooks.UseTransition();
            s_start = start;
            var (key, setKey) = Hooks.UseState("none");
            s_set["b"] = setKey;
            var (optimistic, add) = Hooks.UseOptimistic<string, string>(key, (_, added) => added);
            s_addOptimistic = add;
            Read(key);
            var shown = key + "," + optimistic + (isPending ? ",pending" : "");
            s_rendered.Add(shown);
            return V.Label(text: "b:" + shown);
        }

        [Component(Compiler = false)]
        private static VNode ThrowsWhereAsked()
        {
            if (s_childThrows) throw new InvalidOperationException("thrown");
            s_rendered.Add("child");
            return V.Label(text: "child");
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode ShowsWhatItCaught(VNode child)
        {
            s_reset = Hooks.UseErrorBoundaryReset();
            Hooks.UseFallback(error =>
            {
                s_rendered.Add(error.Message);
                return V.Label(text: "caught");
            });
            return child;
        }

        [Component(Compiler = false)]
        private static VNode StartsElsewhere()
        {
            (_, s_startElsewhere) = Hooks.UseTransition();
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode HidesBehindAReader(VNode child)
            => V.Suspense(fallback: V.Label(text: "-"), children: new VNode[]
            {
                V.Component(ReadsItsState, key: "a"), V.Component(ShowsWhatItCaught, child, key: "b"),
            });

        [TestCase("a=p Tb=ready1>a=none", "ready1,ready1",
            TestName = "Given_ATransitionRenderedAsTheChildrenWereHidden_When_AnUpdateShowsThem_Then_TheyRenderOnceWithoutThePendingFlag")]
        [TestCase("a=p>Tb=ready1>a=none", "ready1,ready1",
            TestName = "Given_ATransitionOfAHiddenChild_When_AnUpdateShowsTheChildren_Then_TheyRenderOnceWithoutThePendingFlag")]
        [TestCase("a=p>Tb=ready1>!p", "ready1,ready1",
            TestName = "Given_ATransitionOfAHiddenChild_When_TheReadSettles_Then_TheChildrenRenderOnceWithoutThePendingFlag")]
        [TestCase("a=p>Tb=ready1>a=none Tb=ready2", "ready1,ready1,pending | ready2,ready2",
            TestName = "Given_ATransitionOfAHiddenChild_When_AnUpdateComesWithAnother_Then_TheFlagIsLitForTheOther")]
        [TestCase("a=p>OTb=ready1>a=none", "ready1,ready1",
            TestName = "Given_AHiddenChildsTransitionWithAnOptimisticUpdate_When_AnUpdateShowsTheChildren_Then_TheEntryIsGone")]
        [TestCase("a=p>O>a=none", "none,opt | none,none",
            TestName = "Given_AnOptimisticUpdateOfAHiddenChildOutsideATransition_When_AnUpdateShowsTheChildren_Then_ItIsShownFirst")]
        [TestCase("a=p>E>a=none", "boom",
            TestName = "Given_AHiddenChildsTransitionThatThrew_When_AnUpdateShowsTheChildren_Then_TheErrorIsCaughtInThatRender")]
        public void WhatTheChildRendersInTheLastEvent(string events, string rendered)
        {
            // Arrange
            using var mounted = V.Mount(
                _root, V.Component(HidesBehindAReader, V.Component(StartsATransition)), s_ignoringCaughtErrors);
            Drain(mounted);

            // Act
            Play(mounted, events);

            // Assert
            Assert.That(string.Join(" | ", s_rendered), Is.EqualTo(rendered));
        }

        [Test]
        public void Given_AHiddenErrorBoundaryResetInATransition_When_AnUpdateShowsTheChildren_Then_ItsFallbackIsNotRendered()
        {
            // Arrange
            s_childThrows = true;
            using var mounted = V.Mount(
                _root, V.Component(HidesBehindAReader, V.Component(ThrowsWhereAsked)), s_ignoringCaughtErrors);
            Drain(mounted);
            s_childThrows = false;
            Play(mounted, "a=p>TR");

            // Act
            Play(mounted, "a=none");

            // Assert
            Assert.That(string.Join(" | ", s_rendered), Is.EqualTo("child"));
        }

        // One event for each part of events between ">": "x=k" writes a state, "T" in front does it in a transition of the
        // hidden child and "OT" with an optimistic update besides, "!k" settles a read, "O" is an optimistic update outside
        // a transition, "E" a transition that throws, and "TR" the boundary's reset in a transition.
        private static void Play(MountedTree mounted, string events)
        {
            using var elsewhere = V.Mount(new VisualElement(), V.Component(StartsElsewhere));
            foreach (var step in events.Split('>'))
            {
                s_rendered.Clear();
                foreach (var part in step.Split(' ')) Do(part);
                Drain(mounted);
            }
        }

        private static void Drain(MountedTree mounted)
        {
            for (var i = 0; i < DrainsPerEvent; i++)
            {
                mounted.DrainForTest();
                mounted.GetSchedulerForTest().DrainDelayedForTest();
            }
        }

        private static void Do(string part)
        {
            switch (part)
            {
                case "O": s_addOptimistic.Invoke("opt"); return;
                case "E": s_start.Invoke(() => throw new InvalidOperationException("boom")); return;
                case "TR": s_startElsewhere.Invoke(() => s_reset.Invoke()); return;
            }
            if (part[0] == '!')
            {
                s_reads[part.Substring(1)].TrySetResult(1);
                return;
            }
            var (name, value) = (part.Split('=')[0], part.Split('=')[1]);
            if (name.Length == 1)
            {
                s_set[name].Invoke(value);
                return;
            }
            s_start.Invoke(() =>
            {
                if (name[0] == 'O') s_addOptimistic.Invoke("opt");
                s_set[name.Substring(name.Length - 1)].Invoke(value);
            });
        }
    }
}
