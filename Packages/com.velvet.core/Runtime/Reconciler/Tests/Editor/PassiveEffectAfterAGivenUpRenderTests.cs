using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a commit behind a render given up has its passive effects run by the panel's scheduler, where the
    /// render given up had queued one. Nothing here flushes them by hand: a flush finds them whether or not a drain is
    /// scheduled.
    /// </summary>
    [TestFixture]
    internal sealed class PassiveEffectAfterAGivenUpRenderTests
    {
        private const int PassesToSettle = 10;

        private static readonly List<string> s_effects = new();
        private static VelvetTaskCompletionSource<int> s_read;
        private static StateUpdater<bool> s_setBlocked;
        private static StateUpdater<int> s_setTick;
        private static StateUpdater<int> s_setOther;
        private static TransitionStarter s_startTransition;

        private HeadlessEditorPanelHost _host;
        private MountedTree _mounted;

        [SetUp]
        public void SetUp()
        {
            FiberStrictMode.Enabled = false;
            s_effects.Clear();
            _host = new HeadlessEditorPanelHost();
        }

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            _host?.Dispose();
            _host = null;
        }

        private void RunTheScheduler()
        {
            for (var pass = 0; pass < PassesToSettle; pass++) EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
        }

        private void Mount(VNode tree)
        {
            _mounted = V.Mount(_host.Root, tree);
            RunTheScheduler();
        }

        [Test]
        public void Given_AHiddenComponentRenderedWithNewDeps_When_TheSuspenseRevealsIt_Then_TheSchedulerRunsItsPassiveEffect()
        {
            // Arrange
            Mount(V.Component(UnderASuspense, key: "host"));
            s_setBlocked.Invoke(true);
            RunTheScheduler();
            s_setTick.Invoke(1);
            RunTheScheduler();

            // Act
            s_read.TrySetResult(5);
            RunTheScheduler();

            // Assert
            Assert.That(string.Join(" ", s_effects), Is.EqualTo("ticked:0 ticked:1"));
        }

        [Test]
        public void Given_ATransitionGivenUpOnAReadNoSuspenseCatches_When_AnotherComponentCommits_Then_TheSchedulerRunsItsPassiveEffect()
        {
            // Arrange
            Mount(V.Fragment(children: new VNode[]
            {
                V.Component(UnderNoSuspense, key: "host"), V.Component(Other, key: "other"),
            }));
            s_startTransition.Invoke(static () => s_setTick.Invoke(1));
            RunTheScheduler();

            // Act
            s_setOther.Invoke(1);
            RunTheScheduler();

            // Assert
            Assert.That(string.Join(" ", s_effects), Is.EqualTo("ticked:0 other:0 other:1"));
        }

        [Component]
        private static VNode UnderASuspense()
        {
            var (blocked, setBlocked) = Hooks.UseState(false);
            var (tick, setTick) = Hooks.UseState(0);
            s_setBlocked = setBlocked;
            s_setTick = setTick;
            return V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[]
            {
                V.Component(Ticked, tick, key: "ticked"), V.Component(Reader, blocked, key: "reader"),
            });
        }

        [Component]
        private static VNode UnderNoSuspense()
        {
            var (tick, setTick) = Hooks.UseState(0);
            (_, s_startTransition) = Hooks.UseTransition();
            s_setTick = setTick;
            return V.Div(children: new VNode[]
            {
                V.Component(Ticked, tick, key: "ticked"), V.Component(Reader, tick > 0, key: "reader"),
            });
        }

        [Component]
        private static VNode Ticked(int tick)
        {
            UseNotedEffect("ticked", tick);
            return V.Label(text: "ticked:" + tick);
        }

        [Component]
        private static VNode Other()
        {
            var (count, setCount) = Hooks.UseState(0);
            s_setOther = setCount;
            UseNotedEffect("other", count);
            return V.Label(text: "other:" + count);
        }

        private static void UseNotedEffect(string name, int dep)
            => Hooks.UseEffect(() =>
            {
                s_effects.Add(name + ":" + dep);
                return (Action)null;
            }, new object[] { dep });

        [Component]
        private static VNode Reader(bool blocked)
        {
            var value = Hooks.Use<int>(_ => blocked
                ? (s_read = new VelvetTaskCompletionSource<int>()).Task
                : VelvetTask.FromResult(0), blocked);
            return V.Label(text: "read:" + value);
        }
    }
}
