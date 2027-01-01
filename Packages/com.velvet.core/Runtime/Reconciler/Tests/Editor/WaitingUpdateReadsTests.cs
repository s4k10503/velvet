#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// How long a read lives that a component started which an update mounted and whose render then waited.
    /// </summary>
    [TestFixture]
    internal sealed class WaitingUpdateReadsTests
    {
        // Enough for an update, the transition behind it and what its commit asks for again.
        private const int DrainsPerEvent = 4;

        private static readonly Dictionary<string, VelvetTaskCompletionSource<int>> s_reads = new();
        private static readonly List<(string Key, CancellationToken Token)> s_started = new();
        private static StateUpdater<string> s_setTabs;
        private static StateUpdater<string> s_setBefore;
        private static StateUpdater<string> s_setBeside;
        private static TransitionStarter s_start;
        private static Func<string, VNode> s_tabs = null!;

        private bool _strictMode;

        [SetUp]
        public void SetUp()
        {
            _strictMode = FiberStrictMode.Enabled;
            FiberStrictMode.Enabled = false;
            s_reads.Clear();
            s_started.Clear();
            s_tabs = static tabs => V.Component(PlainTabs, tabs);
        }

        [TearDown]
        public void TearDown() => FiberStrictMode.Enabled = _strictMode;

        // A key that starts with "ready" is read at once.
        [Component(Compiler = false)]
        private static VNode Panel(string key)
        {
            Hooks.Use(token =>
            {
                s_started.Add((key, token));
                if (key.StartsWith("ready", StringComparison.Ordinal)) return VelvetTask.FromResult(0);
                if (!s_reads.TryGetValue(key, out var read)) s_reads[key] = read = new VelvetTaskCompletionSource<int>();
                return read.Task;
            }, key);
            return V.Label(text: key);
        }

        private static VNode PanelOfEach(string tabs)
            => V.Div(children: tabs.Split('+').Select(static tab => (VNode?)V.Component(Panel, tab, key: tab)).ToArray());

        [Component(Compiler = false)]
        private static VNode PlainTabs(string tabs) => PanelOfEach(tabs);

        [Component]
        private static VNode CompiledTabs(string tabs) => PanelOfEach(tabs);

        [Component(Memoize = true)]
        private static VNode MemoizedTabs(string tabs) => PanelOfEach(tabs);

        // "before" takes the place of the tabs where it is set.
        [Component(Compiler = false)]
        private static VNode App()
        {
            var (tabs, setTabs) = Hooks.UseState("ready-a");
            var (before, setBefore) = Hooks.UseState("");
            var (beside, setBeside) = Hooks.UseState("");
            (s_setTabs, s_setBefore, s_setBeside) = (setTabs, setBefore, setBeside);
            s_start = Hooks.UseTransition().Item2;
            return V.Div(children: new VNode[] { V.Label(text: beside), s_tabs(before == "" ? tabs : before) });
        }

        private static string Show(MountedTree mounted, VisualElement root)
        {
            for (var i = 0; i < DrainsPerEvent; i++)
            {
                mounted.DrainForTest();
                mounted.GetSchedulerForTest().DrainDelayedForTest();
            }
            return root.DisplayedLabelTexts(" ").Trim();
        }

        private static int StartsOf(string key) => s_started.Count(read => read.Key == key);

        // GREEN_ON_BASE(characterization): the base gives the read up in the transition's commit.
        // Having CarriedReads.DropUnwaited return at once reddens both cases.
        [TestCase(false, TestName = "Given_AnUpdateThatWaitsForARead_When_ATransitionReplacesItBelowACompiledComponent_Then_TheReadIsCancelled")]
        [TestCase(true, TestName = "Given_AnUpdateThatWaitsForARead_When_ATransitionReplacesItBelowAMemoizedComponent_Then_TheReadIsCancelled")]
        public void TheReadIsCancelled(bool memoized)
        {
            // Arrange
            s_tabs = memoized ? static tabs => V.Component(MemoizedTabs, tabs) : static tabs => V.Component(CompiledTabs, tabs);
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(App));
            Show(mounted, root);
            s_setTabs.Invoke("y");
            Show(mounted, root);

            // Act
            s_start.Invoke(static () => s_setTabs.Invoke("ready-b"));
            var shown = Show(mounted, root);

            // Assert
            Assert.That(shown == "ready-b" ? s_started.Single(static read => read.Key == "y").Token.IsCancellationRequested : (bool?)null,
                Is.True, shown);
        }

        [Test]
        public void Given_ATransitionThatWaitsForARead_When_AnUpdateThatStoppedAtItTooIsTakenBack_Then_TheReadIsStartedOnce()
        {
            // Arrange
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(App));
            Show(mounted, root);
            s_start.Invoke(static () => s_setTabs.Invoke("y"));
            Show(mounted, root);
            s_setBefore.Invoke("y");
            // The update alone: the transition, asked for again with it, would be the last to stop at the read.
            mounted.DrainForTest();

            // Act
            s_setBefore.Invoke("");
            Show(mounted, root);
            s_reads["y"].TrySetResult(1);
            var shown = Show(mounted, root);

            // Assert
            Assert.That(shown == "y" ? StartsOf("y") : -1, Is.EqualTo(1), shown + ", started: " + StartsOf("y"));
        }

        [Test]
        public void Given_AnUpdateOneOfWhoseReadsHasSettled_When_ATransitionCommitsAheadOfIt_Then_TheSettledReadIsStartedOnce()
        {
            // Arrange
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(App));
            Show(mounted, root);
            s_setTabs.Invoke("y+z");
            Show(mounted, root);
            s_reads["y"].TrySetResult(1);
            Show(mounted, root);

            // Act
            s_start.Invoke(static () => s_setBeside.Invoke("beside"));
            Show(mounted, root);
            s_reads["z"].TrySetResult(1);
            var shown = Show(mounted, root);

            // Assert
            Assert.That(shown == "beside y z" ? StartsOf("y") : -1, Is.EqualTo(1), shown + ", started: " + StartsOf("y"));
        }
    }
}
