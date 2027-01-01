using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins, for each construct that keeps state beside the element tree, that a render given up behind it leaves that
    /// state as the last commit did, and that the retry ends where a render that never suspended does.
    /// </summary>
    [TestFixture]
    internal sealed class DiscardedHostStateTests
    {
        // Each renders one state before the update that suspends and another with it; a scene with a third step commits
        // the first change and is given up in the second.
        private static readonly Dictionary<string, (int Before, Func<int, VNode> Render)> s_scenes = new()
        {
            ["a presence's child added"] = (0, step => Presence(step == 0 ? new[] { "a" } : new[] { "a", "b" })),
            ["a presence's child removed"] = (0, step => Presence(step == 0 ? new[] { "a", "b" } : new[] { "a" })),
            ["a presence's child back mid-exit"] = (1, step => Presence(step == 1 ? new[] { "a" } : new[] { "a", "b" })),
            ["a popped presence's child removed"] = (0, step
                => Presence(step == 0 ? new[] { "a", "b" } : new[] { "a" }, AnimatePresenceMode.PopLayout)),
            ["a presence inside a leaving child"] = (0, step => V.AnimatePresence(new VNode[]
            {
                step == 0 ? V.Div(key: "outer", children: new VNode[] { Presence(new[] { "a" }, propagate: true) }) : null,
            })),
            ["a Motion's pose changed"] = (0, step => Card(step == 0 ? "low" : "high")),
            ["a Motion's pose changed before its swap"] = (1, step => Card(step == 1 ? "high" : "low")),
            ["a Motion's parent's pose changed"] = (0, step => V.Motion(variants: s_poses, animate: step == 0 ? "low" : "high",
                children: new VNode[] { V.Motion(variants: s_poses, transition: s_transition) })),
            ["a layoutId moved to another Motion"] = (0, step => V.Fragment(
                V.Motion(key: step == 0 ? "one" : "two", layoutId: "shared", className: "w-[40px]"))),
            ["a list's items changed"] = (0, step => List(step == 0 ? 3 : 5, step * 2, horizontal: false)),
            ["a list turned"] = (0, step => List(3, 0, horizontal: step == 1)),
            ["a clip-path put on"] = (0, step => V.Div(className: step == 0 ? "p-2" : "p-2 clip-path-[circle(50%)]")),
            ["a clip-path taken off"] = (0, step => V.Div(className: step == 1 ? "p-2" : "p-2 clip-path-[circle(50%)]")),
            ["a Suspense in a host element suspended"] = (0, step => V.Div(children: new VNode[]
            {
                V.Suspense(V.Label(text: "loading"), new VNode[]
                {
                    V.Label(text: "content"),
                    step == 0 ? null : V.Component(NeverRender, key: "never"),
                }),
            })),
            ["a Suspense in a host element resumed"] = (0, step => V.Div(children: new VNode[]
            {
                V.Suspense(V.Label(text: "loading"), new VNode[]
                {
                    V.Label(text: "content"),
                    step == 1 ? null : V.Component(NeverRender, key: "never"),
                }),
            })),
            ["a ref replaced"] = (0, step => V.Div(refCallback: step == 0 ? s_firstRef : s_secondRef)),
            ["a ref removed"] = (0, step => V.Div(refCallback: step == 0 ? s_firstRef : null)),
            ["a memo recomputed"] = (0, step => V.Memoized(() => V.Label(text: $"memo {step}"), step)),
            ["a memo added"] = (0, step => step == 0 ? null : V.Memoized(() => V.Label(text: "memo"), 1)),
            ["a layered element added"] = (0, step => V.Div(children: new VNode[]
            {
                V.Div(className: "z-10", name: "one"), step == 0 ? null : V.Div(className: "z-20", name: "two"),
            })),
            ["a layered element removed"] = (0, step => V.Div(children: new VNode[]
            {
                V.Div(className: "z-10", name: "one"), step == 1 ? null : V.Div(className: "z-20", name: "two"),
            })),
        };

        private static readonly Dictionary<string, (int Before, Func<int, VNode> Render)> s_enterScenes = new()
        {
            ["a Motion entering"] = (0, step => step == 0 ? null : Entering(s_transition)),
            ["a Motion entering on a spring"] = (0, step => step == 0 ? null : Entering(s_spring)),
            ["a Motion entering with nothing to play"] = (0, step => step == 0 ? null : Entering(StyleTransitionConfig.None)),
            ["a Motion entering under another"] = (0, step => V.Motion(variants: s_poses, initial: "gone", animate: "low",
                children: new VNode[] { step == 0 ? null : V.Motion(name: "entering", variants: s_poses) })),
        };

        private static readonly Dictionary<string, (int Before, Func<int, VNode> Render)> s_portalScenes = new()
        {
            ["a Portal's children changed"] = (0, step => V.Portal(s_target, Rows(2 + step * 2))),
            ["a component in a Portal removed"] = (0, step => V.Portal(s_target,
                new VNode[] { step == 0 ? V.Component(LabelRender, key: "label") : null, V.Label(text: "row") })),
            ["a Portal mounted"] = (0, step => step == 0 ? null : V.Portal(s_target, new VNode[]
            {
                V.Component(LabelRender, key: "label"),
                V.Div(className: "z-10", name: "raised"),
                Card("low"),
                V.Div(refCallback: s_firstRef, children: new VNode[] { V.Portal(s_otherTarget, Rows(2)) }),
            })),
            ["a Portal removed"] = (0, step => step == 1 ? null : V.Portal(s_target, new VNode[]
            {
                V.Component(LabelRender, key: "label"), V.Div(refCallback: s_firstRef),
            })),
            ["an element holding a Portal removed"] = (0, step => step == 1 ? null : V.Div(children: new VNode[]
            {
                V.Portal(s_target, new VNode[] { V.Component(LabelRender, key: "label"), V.Div(refCallback: s_firstRef) }),
            })),
            ["a Portal moved to another target"] = (0, step => V.Portal(step == 0 ? s_target : s_otherTarget, new VNode[]
            {
                V.Component(LabelRender, key: "label"), V.Div(refCallback: s_firstRef),
            })),
            ["a Portal mounted ahead of another on its target"] = (0, step => V.Fragment(
                step == 0 ? null : V.Portal(s_target, Rows(2)),
                V.Portal(s_target, new VNode[] { V.Component(LabelRender, key: "label") }))),
        };

        private static readonly Func<VisualElement, Action> s_firstRef = Logged("first");
        private static readonly Func<VisualElement, Action> s_secondRef = Logged("second");
        private static readonly StyleTransitionConfig s_transition = new() { DurationSec = 1f };

        private static readonly StyleTransitionConfig s_spring = new() { Type = TransitionType.Spring };

        private static readonly Dictionary<string, MotionVariant> s_poses = new()
        {
            ["low"] = new MotionVariant("opacity-50 w-[10px]", s_transition),
            ["high"] = new MotionVariant("opacity-100 w-[20px]", s_transition),
            ["gone"] = new MotionVariant("opacity-0 w-[1px]", s_transition),
        };

        private static readonly List<string> s_log = new();
        private static VelvetTaskCompletionSource<int> s_source;
        private static StateUpdater<int> s_setStep;
        private static TransitionStarter s_start;
        private static Func<int, VNode> s_scene;
        private static int s_readsAt;
        private static VisualElement s_target;
        private static VisualElement s_otherTarget;

        private VisualElement _root;

        private static IEnumerable<string> Scenes() => AllScenes().Select(static scene => scene.Key);

        private static IEnumerable<KeyValuePair<string, (int Before, Func<int, VNode> Render)>> AllScenes()
            => s_scenes.Concat(s_enterScenes).Concat(s_portalScenes);

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            (s_target, s_otherTarget) = (new VisualElement(), new VisualElement());
            s_source = new VelvetTaskCompletionSource<int>();
            s_log.Clear();
        }

        [TearDown]
        public void TearDown() => RuntimeStateProbe.ClearPortalRegistry();

        [Test]
        public void Given_APortalWhoseIdNamesAnotherElementNow_When_TheRenderThatMovesItIsGivenUp_Then_ThatElementCarriesNoBridge()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("already registered"));
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            FiberPortalRegistry.Register("moving", s_target);
            s_scene = static _ => V.Portal("moving", Rows(1));
            s_readsAt = 1;
            using var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            FiberPortalRegistry.Register("moving", s_otherTarget);

            // Act
            s_setStep.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(mounted.Root.Reconciler.HostContext().Host.Panels.SamePanelPortalBridges.Keys, Is.EqualTo(new[] { s_target }));
        }

        [Test]
        public void Given_AConstructAheadOfARead_When_TheReadSuspendsTheRender_Then_NothingTheConstructDidRemains(
            [ValueSource(nameof(Scenes))] string scene)
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            using var mounted = Mount(scene, suspends: true);
            var context = mounted.Root.Reconciler.HostContext();
            var snapshot = new ContextSnapshot(SuspendedRenderDiscardTests.s_waiting);
            var before = Read(snapshot, context);

            // Act
            s_setStep.Invoke(s_readsAt);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(ContextSnapshot.Difference(before, Read(snapshot, context)), Is.Empty);
        }

        [Test]
        public void Given_AConstructAheadOfARead_When_TheRetryCommits_Then_TheTreeIsWhatARenderThatNeverSuspendedLeaves(
            [ValueSource(nameof(Scenes))] string scene)
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("no Suspense boundary"));
            var straight = Straight(scene);
            using var mounted = Mount(scene, suspends: true);
            s_setStep.Invoke(s_readsAt);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            s_source.TrySetResult(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();

            // Assert
            Assert.That(Shape(), Is.EqualTo(straight));
        }

        // The same steps with the read already settled.
        private string Straight(string scene)
        {
            using (var mounted = Mount(scene, suspends: false))
            {
                s_setStep.Invoke(s_readsAt);
                mounted.GetSchedulerForTest().DrainImmediateForTest();
                mounted.FlushEffectsForTest();
                var shape = Shape();
                _root = new VisualElement();
                (s_target, s_otherTarget) = (new VisualElement(), new VisualElement());
                return shape;
            }
        }

        private MountedTree Mount(string scene, bool suspends)
        {
            s_log.Clear();
            s_source = new VelvetTaskCompletionSource<int>();
            if (!suspends) s_source.TrySetResult(1);
            var (before, render) = AllScenes().First(entry => entry.Key == scene).Value;
            s_scene = render;
            s_readsAt = before + 1;
            var mounted = V.Mount(_root, V.Component(AppRender, key: "app"));
            mounted.FlushEffectsForTest();
            for (var step = 1; step <= before; step++)
            {
                s_setStep.Invoke(step);
                mounted.GetSchedulerForTest().DrainImmediateForTest();
                mounted.FlushEffectsForTest();
            }
            return mounted;
        }

        private List<string> Read(ContextSnapshot snapshot, ReconcilerContext context)
        {
            var lines = snapshot.Take(context, _root);
            lines.Add(Shape());
            return lines;
        }

        private string Shape()
            => $"{Describe(_root)} target {Describe(s_target)} other {Describe(s_otherTarget)} refs {string.Join(",", s_log)}";

        private static string Describe(VisualElement element)
        {
            var classes = string.Join(" ", element.GetClasses().OrderBy(static name => name, StringComparer.Ordinal));
            var children = string.Concat(element.hierarchy.Children().Select(Describe));
            return $"[{element.GetType().Name} {element.name} '{classes}' {(element as TextElement)?.text}"
                + $" {element.style.display} {element.style.width} {element.style.opacity} {children}]";
        }

        [Component(Compiler = false)]
        private static VNode AppRender()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Fragment(
                s_scene(step),
                step == s_readsAt ? V.Component(ReaderRender, key: "reader") : null);
        }

        [Component(Compiler = false)]
        private static VNode ReaderRender() => V.Label(text: $"read {Hooks.Use<int>(_ => s_source.Task, 1)}");

        [Component(Compiler = false)]
        private static VNode NeverRender()
            => V.Label(text: $"{Hooks.Use<int>(static _ => new VelvetTaskCompletionSource<int>().Task, 1)}");

        [Component(Compiler = false)]
        private static VNode LabelRender()
        {
            var (count, _) = Hooks.UseState(0);
            return V.Label(text: $"label {count}");
        }

        private static AnimatePresenceNode Presence(string[] keys, AnimatePresenceMode mode = AnimatePresenceMode.Sync,
            bool propagate = false)
            => V.AnimatePresence(Array.ConvertAll(keys, static key => (VNode)V.Motion(key: key, name: key,
                variants: s_poses, initial: "low", animate: "high", exit: "gone",
                children: new VNode[] { V.Component(LabelRender, key: "label") })), mode: mode, propagate: propagate);

        private static MotionNode Card(string pose)
            => V.Motion(name: "card", variants: s_poses, animate: pose, className: "p-1");

        private static MotionNode Entering(StyleTransitionConfig transition)
            => V.Motion(name: "entering", variants: new Dictionary<string, MotionVariant>
            {
                ["gone"] = "opacity-0 w-[1px]", ["low"] = "opacity-50 w-[10px]",
            }, initial: "gone", animate: "low", transition: transition, onEnterComplete: () => s_log.Add("entered"));

        private static VNode[] Rows(int count)
        {
            var rows = new VNode[count];
            for (var i = 0; i < count; i++) rows[i] = V.Label(key: $"{i}", text: $"row {i}");
            return rows;
        }

        private static VirtualListNode List(int count, int from, bool horizontal)
            => V.VirtualList(Enumerable.Range(from, count).ToList(), static item => $"{item}", 20f,
                static item => V.Label(text: $"item {item}"), horizontal: horizontal);

        private static Func<VisualElement, Action> Logged(string name)
            => _ =>
            {
                s_log.Add($"+{name}");
                return () => s_log.Add($"-{name}");
            };
    }
}
