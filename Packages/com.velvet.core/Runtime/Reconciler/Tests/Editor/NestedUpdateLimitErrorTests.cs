using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies where the nested-update limit's error goes when a layout effect writes a new value on every commit:
    /// it is thrown from the state setter that passes the limit, as React's <c>setState</c> throws it, inside the
    /// effect, so the nearest error boundary takes it, and with none the root unmounts and reports it once to
    /// <see cref="MountOptions.OnUncaughtError"/>.
    /// </summary>
    [TestFixture]
    internal sealed class NestedUpdateLimitErrorTests
    {
        private const string LimitError = "Maximum update depth exceeded";

        private static StateUpdater<int> s_setRunaway;

        private readonly List<string> _reports = new();
        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            _reports.Clear();
            s_setRunaway = default;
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
