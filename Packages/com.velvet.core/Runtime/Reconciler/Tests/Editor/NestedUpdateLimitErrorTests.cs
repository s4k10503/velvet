using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies where the nested-update limit's error goes when a layout effect writes a new value on every commit, to
    /// its state or to a store it reads: it is thrown from the update that passes the limit, as React's is, inside the
    /// effect, so the nearest error boundary takes it, and with none the root unmounts and reports it once to
    /// <see cref="MountOptions.OnUncaughtError"/>. A component above the boundary that update was for renders it.
    /// </summary>
    [TestFixture]
    internal sealed class NestedUpdateLimitErrorTests
    {
        private const string LimitError = "Maximum update depth exceeded";

        private static StateUpdater<int> s_setRunaway;
        private static StateUpdater<int> s_setParent;
        private static int s_lastRequested;
        private static Counter s_counter = null!;

        private sealed class Counter : Store<int>
        {
            public Counter() : base(0) { }

            public void Set(int value) => SetState(_ => value);

            protected override void ResetCore() => SetState(_ => 0);
        }

        private readonly List<string> _reports = new();
        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            _reports.Clear();
            s_setRunaway = default;
            s_setParent = default;
            s_lastRequested = -1;
            s_counter = new Counter();
        }

        private MountedTree MountReporting(VNode tree) => V.Mount(_root, tree, new MountOptions
        {
            OnCaughtError = (error, _) => _reports.Add("caught:" + FirstSentence(error)),
            OnUncaughtError = (error, _) => _reports.Add(FirstSentence(error)),
        });

        private static string FirstSentence(Exception error) => error.Message.Split('.')[0];

        private static void StartTheRunaway(MountedTree mounted)
        {
            s_setRunaway.Invoke(1);
            mounted.FlushStateForTest();
        }

        [Test]
        public void Given_NoBoundary_When_ALayoutEffectWritesANewValueOnEveryCommit_Then_TheLimitIsReportedOnce()
        {
            // Arrange
            using var mounted = MountReporting(V.Component(RunawayRender));

            // Act
            StartTheRunaway(mounted);

            // Assert
            Assert.That(string.Join(" / ", _reports), Is.EqualTo(LimitError));
        }

        [Test]
        public void Given_NoBoundary_When_ALayoutEffectWritesANewValueOnEveryCommit_Then_TheTargetHoldsNothing()
        {
            // Arrange
            using var mounted = MountReporting(V.Component(RunawayRender));

            // Act
            StartTheRunaway(mounted);

            // Assert
            Assert.That(_root.childCount, Is.EqualTo(0));
        }

        [Test]
        public void Given_AnErrorBoundaryAboveTheRunaway_When_ItsLayoutEffectPassesTheLimit_Then_TheBoundaryShowsItsFallback()
        {
            // Arrange
            using var mounted = MountReporting(V.Component(BoundaryAroundTheRunawayRender));

            // Act
            StartTheRunaway(mounted);

            // Assert
            Assert.That(_root.Q<Label>("fallback")?.text, Is.EqualTo("fallback:" + LimitError));
        }

        [Test]
        public void Given_NoBoundary_When_ALayoutEffectWritesAStoreItReadsANewValueOnEveryCommit_Then_TheLimitIsReportedOnce()
        {
            // Arrange
            using var mounted = MountReporting(V.Component(StoreRunawayRender));

            // Act
            s_counter.Set(1);
            mounted.FlushStateForTest();

            // Assert
            Assert.That(string.Join(" / ", _reports), Is.EqualTo(LimitError));
        }

        [Test]
        public void Given_AParentAboveTheBoundary_When_AChildsLayoutEffectUpdatesItPastTheLimit_Then_TheParentRendersThatUpdate()
        {
            // Arrange
            using var mounted = MountReporting(V.Component(ParentAboveTheBoundaryRender));

            // Act
            s_setParent.Invoke(1);
            mounted.FlushStateForTest();

            // Assert — one behind where the update that threw was left unrendered
            Assert.That(_root.Q<Label>("parent")?.text, Is.EqualTo("parent:" + s_lastRequested));
        }

        [Component(Compiler = false)]
        private static VNode StoreRunawayRender()
        {
            var value = Hooks.UseStore(s_counter, current => current);
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (value > 0) s_counter.Set(value + 1);
                return null!;
            }), new object[] { value });
            return V.Label(text: "store:" + value);
        }

        [Component(Compiler = false)]
        private static VNode ParentAboveTheBoundaryRender()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setParent = setValue;
            return V.Div(children: new VNode[]
            {
                V.Label(name: "parent", text: "parent:" + value),
                V.Component(BoundaryAroundTheWriterRender, value),
            });
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BoundaryAroundTheWriterRender(int value)
        {
            Hooks.UseFallback(error => V.Label(name: "fallback", text: "fallback:" + FirstSentence(error)));
            return V.Component(WritesItsParentRender, value);
        }

        [Component(Compiler = false)]
        private static VNode WritesItsParentRender(int value)
        {
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (value == 0) return null!;
                s_lastRequested = value + 1;
                s_setParent.Invoke(value + 1);
                return null!;
            }), new object[] { value });
            return V.Label(text: "writer:" + value);
        }

        [Component(Compiler = false)]
        private static VNode RunawayRender()
        {
            var (n, setN) = Hooks.UseState(0);
            s_setRunaway = setN;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (n > 0) setN.Invoke(n + 1);
                return null!;
            }), new object[] { n });
            return V.Label(text: "runaway:" + n);
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BoundaryAroundTheRunawayRender()
        {
            Hooks.UseFallback(error => V.Label(name: "fallback", text: "fallback:" + FirstSentence(error)));
            return V.Component(RunawayRender);
        }
    }
}
