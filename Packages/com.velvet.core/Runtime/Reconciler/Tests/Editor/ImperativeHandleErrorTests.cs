using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what an imperative-handle factory that throws in the layout commit does, as React's
    /// <c>useImperativeHandle</c> create does: the nearest error boundary takes the error, and with none the root
    /// unmounts the whole tree and reports it once to <see cref="MountOptions.OnUncaughtError"/>, though the thrower
    /// queued its own update. The parent's layout effect in that commit reads an empty ref.
    /// A passive effect that queues its own update and throws is reported once as well.
    /// </summary>
    [TestFixture]
    internal sealed class ImperativeHandleErrorTests
    {
        private const string HandleMessage = "imperative handle boom";
        private const string EffectMessage = "passive effect boom";

        private static readonly Ref<string> s_handle = new();
        private static StateUpdater<int> s_setTick;
        private static bool s_queuesItself;
        private static string? s_refSeenByTheParent;

        private readonly List<string> _reports = new();
        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            _reports.Clear();
            s_handle.Set(null);
            s_setTick = default;
            s_queuesItself = false;
            s_refSeenByTheParent = "unread";
        }

        private MountOptions Reporting() => new()
        {
            OnCaughtError = (error, _) => _reports.Add("caught:" + error.Message),
            OnUncaughtError = (error, _) => _reports.Add(error.Message),
        };

        // True where the factory's exception left the drain rather than reaching a boundary, which each case folds into
        // the value it asserts, so a drain it leaves fails the comparison rather than the case's Act.
        private static bool UpdateAndDrainEscapes(MountedTree mounted)
        {
            s_setTick.Invoke(1);
            try
            {
                mounted.FlushStateForTest();
            }
            catch (InvalidOperationException exception) when (exception.Message == HandleMessage)
            {
                return true;
            }
            return false;
        }

        [Test]
        public void Given_NoBoundary_When_AnImperativeHandleFactoryThrowsOnAnUpdate_Then_TheTargetHoldsNothing()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(ParentRender), Reporting());

            // Act
            var escaped = UpdateAndDrainEscapes(mounted);

            // Assert — -1 where the exception left the drain
            Assert.That(escaped ? -1 : _root.childCount, Is.EqualTo(0));
        }

        [Test]
        public void Given_AHandleFactoryThatQueuesItsOwnUpdateAndThrowsOnEveryCommit_When_FiveDrainsRun_Then_TheErrorIsReportedOnce()
        {
            // Arrange
            s_queuesItself = true;
            using var mounted = V.Mount(_root, V.Component(ParentRender), Reporting());
            var scheduler = mounted.GetSchedulerForTest();

            // Act — a drain the exception leaves is recorded beside the reports, so a regression still compares
            for (var i = 0; i < 5; i++)
            {
                try
                {
                    if (i == 0 && UpdateAndDrainEscapes(mounted)) _reports.Add("escaped");
                    if (i > 0) scheduler.DrainImmediateForTest();
                    mounted.FlushEffectsForTest();
                }
                catch (InvalidOperationException exception) when (exception.Message == HandleMessage)
                {
                    _reports.Add("escaped");
                }
            }

            // Assert
            Assert.That(string.Join(" / ", _reports), Is.EqualTo(HandleMessage));
        }

        [Test]
        public void Given_AnErrorBoundaryAboveTheHandle_When_ItsFactoryThrows_Then_TheBoundaryShowsItsFallback()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(BoundaryAroundTheParentRender), Reporting());

            // Act
            var escaped = UpdateAndDrainEscapes(mounted);

            // Assert — "escaped" where the exception left the drain
            Assert.That(escaped ? "escaped" : _root.Q<Label>("fallback")?.text, Is.EqualTo("fallback:" + HandleMessage));
        }

        [Test]
        public void Given_AHandleWhoseFactoryThrows_When_TheParentsLayoutEffectReadsTheRefInThatCommit_Then_ItHoldsNothing()
        {
            // Arrange — the mount's handle is in the ref until the update's factory throws
            using var mounted = V.Mount(_root, V.Component(ParentRender), Reporting());

            // Act
            var escaped = UpdateAndDrainEscapes(mounted);

            // Assert — "unread" where the parent's layout effect did not run, "handle" where the ref kept the old handle,
            // "escaped" where the exception left the drain
            Assert.That(escaped ? "escaped" : s_refSeenByTheParent, Is.Null);
        }

        // GREEN_ON_BASE(characterization): the base's mount root already takes a passive effect's error.
        // The thrower is unmounted with the update it queued, so nothing renders it again. Making
        // ComponentFiber.CatchesErrors `IsErrorBoundary` alone reddens this.
        [Test]
        public void Given_APassiveEffectThatQueuesItsOwnUpdateAndThrowsOnEveryRun_When_FiveFlushesRun_Then_TheErrorIsReportedOnce()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(RequeuingEffectRender), Reporting());

            // Act
            for (var i = 0; i < 5; i++)
            {
                mounted.FlushEffectsForTest();
                mounted.GetSchedulerForTest().DrainImmediateForTest();
            }

            // Assert
            Assert.That(string.Join(" / ", _reports), Is.EqualTo(EffectMessage));
        }

        [Component(Compiler = false)]
        private static VNode ParentRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setTick = setTick;
            Hooks.UseLayoutEffect((Func<Action>)(() =>
            {
                if (tick > 0) s_refSeenByTheParent = s_handle.Current;
                return null!;
            }), new object[] { tick });
            return V.Component(HandleRender, tick);
        }

        [Component(Compiler = false)]
        private static VNode HandleRender(int tick)
        {
            Hooks.UseImperativeHandle(s_handle, () =>
            {
                if (tick == 0) return "handle";
                if (s_queuesItself) s_setTick.Invoke(tick + 1);
                throw new InvalidOperationException(HandleMessage);
            });
            return V.Label(text: "handle:" + tick);
        }

        [Component(Compiler = false, IsErrorBoundary = true)]
        private static VNode BoundaryAroundTheParentRender()
        {
            Hooks.UseFallback(error => V.Label(name: "fallback", text: "fallback:" + error.Message));
            return V.Component(ParentRender);
        }

        [Component(Compiler = false)]
        private static VNode RequeuingEffectRender()
        {
            var (tick, setTick) = Hooks.UseState(0);
            Hooks.UseEffect((Func<Action?>)(() =>
            {
                setTick.Invoke(tick + 1);
                throw new InvalidOperationException(EffectMessage);
            }));
            return V.Label(text: "effect:" + tick);
        }
    }
}
