#nullable enable annotations
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies which renders a component runs when its parent renders beside work of the component's own, by how the
    /// parent hands it over: the node the compiler's cache returns, a node held in a memo, or a node built afresh.
    /// </summary>
    [TestFixture]
    internal sealed class SameElementBailoutTests
    {
        internal enum Handed
        {
            ByTheCompiler,
            FromAMemo,
            Afresh,
        }

        private sealed record Named(string Name);

        private static readonly Named s_named = new("held");
        private static readonly List<string> s_log = new();
        private static Func<VNode> s_build;
        private static StateUpdater<int> s_setHost;
        private static StateUpdater<int> s_setOwn;
        private static TransitionStarter s_start;
        private static string s_input;
        private static VelvetTaskCompletionSource<int> s_source;

        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_log.Clear();
            s_build = null;
            s_setHost = default;
            s_setOwn = default;
            s_start = default;
            s_input = "a";
            s_source = new VelvetTaskCompletionSource<int>();
        }

        private static int HostState()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setHost = setValue;
            s_log.Add("Host=" + value);
            return value;
        }

        private static VNode Box(int value, VNode child) => V.Div("box", V.Label(name: "host", text: value.ToString()), child);

        [Component(Compiler = false)]
        private static VNode HoldingHost()
        {
            var value = HostState();
            var child = Hooks.UseMemo(() => s_build(), Array.Empty<object>());
            return Box(value, child);
        }

        [Component(Compiler = false)]
        private static VNode FreshHost() => Box(HostState(), s_build());

        [Component(Compiler = false)]
        private static VNode Own()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_setOwn = setOwn;
            s_log.Add("Own=" + own);
            return V.Label(name: "own", text: own.ToString());
        }

        [Component(Compiler = false, Memoize = true)]
        private static VNode MemoOwn() => Own();

        [Component(Compiler = false)]
        private static VNode NamedOwn(Named named) => Own();

        [Component(Compiler = false)]
        private static VNode Starter()
        {
            var (_, start) = Hooks.UseTransition();
            s_start = start;
            return V.Label();
        }

        [Component(Compiler = false)]
        private static VNode Deferring()
        {
            var (_, setOwn) = Hooks.UseState(0);
            s_setOwn = setOwn;
            var value = Hooks.UseDeferredValue(s_input);
            s_log.Add("Own=" + value);
            return V.Label(name: "own", text: value);
        }

        [Component(Compiler = false)]
        private static VNode Reader()
        {
            var (key, setOwn) = Hooks.UseState(0);
            s_setOwn = setOwn;
            s_log.Add("Own=" + key);
            var value = Hooks.Use<int>(_ => key == 0 ? VelvetTask.FromResult(0) : s_source.Task, key);
            return V.Label(name: "own", text: value.ToString());
        }

        [Component(Compiler = false, Memoize = true)]
        private static VNode MemoReader() => Reader();

        // The compiler caches a node it can see built, so each child has a compiled host naming it.
        [Component]
        private static VNode OwnHost()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setHost = setValue;
            s_log.Add("Host=" + value);
            return V.Div("box", V.Label(name: "host", text: value.ToString()), V.Component(Own));
        }

        [Component]
        private static VNode MemoOwnHost()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setHost = setValue;
            s_log.Add("Host=" + value);
            return V.Div("box", V.Label(name: "host", text: value.ToString()), V.Component(MemoOwn));
        }

        [Component]
        private static VNode NeverEqualHost()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setHost = setValue;
            s_log.Add("Host=" + value);
            return V.Div("box", V.Label(name: "host", text: value.ToString()),
                V.Memo(NamedOwn, new Named("built"), (_, _) => false));
        }

        [Component]
        private static VNode DeferringHost()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setHost = setValue;
            s_log.Add("Host=" + value);
            return V.Div("box", V.Label(name: "host", text: value.ToString()), V.Component(Deferring));
        }

        [Component]
        private static VNode ReaderHost()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setHost = setValue;
            s_log.Add("Host=" + value);
            return V.Div("box", V.Label(name: "host", text: value.ToString()), V.Component(Reader));
        }

        [Component]
        private static VNode MemoReaderHost()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setHost = setValue;
            s_log.Add("Host=" + value);
            return V.Div("box", V.Label(name: "host", text: value.ToString()), V.Component(MemoReader));
        }

        private MountedTree Mounted(Handed handed, Func<VNode> compiledHost, Func<VNode> build)
        {
            s_build = build;
            var host = handed switch
            {
                Handed.ByTheCompiler => compiledHost,
                Handed.FromAMemo => HoldingHost,
                _ => FreshHost,
            };
            var mounted = V.Mount(_root, V.Component(host));
            Settle(mounted);
            s_log.Clear();
            return mounted;
        }

        private static void Settle(MountedTree mounted)
        {
            for (var i = 0; i < 3; i++)
            {
                mounted.DrainForTest();
                mounted.GetSchedulerForTest().DrainDelayedForTest();
            }
            mounted.DrainForTest();
        }

        private static string Renders() => string.Join(" ", s_log);

        // A starter whose component has gone marks what its callback writes and has no indicator to render, as
        // React's own startTransition has none.
        private static void InATransition(Action update)
        {
            using (V.Mount(new VisualElement(), V.Component(Starter)))
            {
            }
            s_start.Invoke(update);
        }

        // GREEN_ON_BASE(characterization): the base leaves a component whose only update is a transition out of an urgent render.
        [TestCase(Handed.ByTheCompiler, "Host=1 Own=1")]
        [TestCase(Handed.FromAMemo, "Host=1 Own=1")]
        [TestCase(Handed.Afresh, "Host=1 Own=0 Own=1")]
        public void Given_AComponentWithATransitionUpdate_When_TheParentRendersUrgently_Then_OnlyAFreshNodeRendersItAheadOfTheTransition(
            Handed handed, string renders)
        {
            // Arrange
            using var mounted = Mounted(handed, OwnHost, () => V.Component(Own));

            // Act
            InATransition(() => s_setOwn.Invoke(1));
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(Renders(), Is.EqualTo(renders));
        }

        // GREEN_ON_BASE(characterization): the base leaves a component whose only update is a transition out of an urgent render.
        [TestCase(Handed.ByTheCompiler)]
        [TestCase(Handed.FromAMemo)]
        [TestCase(Handed.Afresh)]
        public void Given_AMemoizedComponentWithATransitionUpdate_When_TheParentRendersUrgently_Then_ItRendersOnceInTheTransition(
            Handed handed)
        {
            // Arrange
            using var mounted = Mounted(handed, MemoOwnHost, () => V.Component(MemoOwn));

            // Act
            InATransition(() => s_setOwn.Invoke(1));
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(Renders(), Is.EqualTo("Host=1 Own=1"));
        }

        // GREEN_ON_BASE(characterization): the base bails a component handed the node it rendered from.
        [TestCase(Handed.ByTheCompiler, "Own=1 Host=1")]
        [TestCase(Handed.FromAMemo, "Own=1 Host=1")]
        [TestCase(Handed.Afresh, "Own=1 Host=1 Own=1")]
        public void Given_AParentsTransition_When_TheComponentUpdatesUrgently_Then_OnlyAFreshNodeRendersItAgainInTheTransition(
            Handed handed, string renders)
        {
            // Arrange
            using var mounted = Mounted(handed, OwnHost, () => V.Component(Own));

            // Act
            InATransition(() => s_setHost.Invoke(1));
            s_setOwn.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(Renders(), Is.EqualTo(renders));
        }

        // GREEN_ON_BASE(characterization): the base leaves a deferred render out of an urgent one.
        [TestCase(Handed.ByTheCompiler, "Own=a Host=1 Own=b")]
        [TestCase(Handed.FromAMemo, "Own=a Host=1 Own=b")]
        [TestCase(Handed.Afresh, "Own=a Host=1 Own=a Own=b")]
        public void Given_AComponentWithADeferredRenderPending_When_TheParentRendersUrgently_Then_OnlyAFreshNodeRendersItAheadOfTheDeferredOne(
            Handed handed, string renders)
        {
            // Arrange
            using var mounted = Mounted(handed, DeferringHost, () => V.Component(Deferring));

            // Act
            s_input = "b";
            s_setOwn.Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(Renders(), Is.EqualTo(renders));
        }

        // GREEN_ON_BASE(characterization): the base compares a node's props with themselves by reference before it asks the comparison.
        [TestCase(Handed.ByTheCompiler, "Host=1")]
        [TestCase(Handed.FromAMemo, "Host=1")]
        [TestCase(Handed.Afresh, "Host=1 Own=0")]
        public void Given_AMemoWhoseComparisonIsNeverEqual_When_TheParentRenders_Then_OnlyAFreshNodeRendersIt(
            Handed handed, string renders)
        {
            // Arrange
            using var mounted = Mounted(handed, NeverEqualHost, () => V.Memo(NamedOwn, new Named("built"), (_, _) => false));

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(Renders(), Is.EqualTo(renders));
        }

        // A node built with the props instance the last one had is still a new element, whose comparison is asked.
        [Test]
        public void Given_AMemoWhoseComparisonIsNeverEqual_When_AFreshNodeCarriesTheSamePropsInstance_Then_ItRenders()
        {
            // Arrange
            using var mounted = Mounted(Handed.Afresh, NeverEqualHost, () => V.Memo(NamedOwn, s_named, (_, _) => false));

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(Renders(), Is.EqualTo("Host=1 Own=0"));
        }

        // GREEN_ON_BASE(characterization): the base answers for null props without the comparison.
        [Test]
        public void Given_AMemoWhoseComparisonIsAlwaysEqual_When_ItsPropsBecomeNull_Then_ItRenders()
        {
            // Arrange
            using var mounted = Mounted(Handed.Afresh, NeverEqualHost, () => V.Memo(NamedOwn, s_log.Contains("Host=1") ? null : s_named, (_, _) => true));

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(Renders(), Is.EqualTo("Host=1 Own=0"));
        }

        // GREEN_ON_BASE(characterization): the base answers for null props without the comparison.
        [Test]
        public void Given_AMemoWhoseComparisonIsNeverEqual_When_ItsPropsStayNull_Then_ItDoesNotRender()
        {
            // Arrange
            using var mounted = Mounted(Handed.Afresh, NeverEqualHost, () => V.Memo(NamedOwn, (Named)null, (_, _) => false));

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(Renders(), Is.EqualTo("Host=1"));
        }

        // GREEN_ON_BASE(characterization): the base already waits for the read as React does, however the component is handed over.
        [TestCase(false, Handed.ByTheCompiler, "Host=1 Own=1")]
        [TestCase(false, Handed.FromAMemo, "Host=1 Own=1")]
        [TestCase(false, Handed.Afresh, "Host=1 Own=0 Own=1")]
        [TestCase(true, Handed.ByTheCompiler, "Host=1 Own=1")]
        [TestCase(true, Handed.FromAMemo, "Host=1 Own=1")]
        [TestCase(true, Handed.Afresh, "Host=1 Own=1")]
        public void Given_AReadWaitingInATransitionUnderNoSuspense_When_TheParentRendersUrgently_Then_OnlyAPlainFreshNodeRendersTheCommittedState(
            bool memoized, Handed handed, string renders)
        {
            // Arrange
            using var mounted = WithAWaitingRead(memoized, handed);

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(Renders(), Is.EqualTo(renders));
        }

        private MountedTree WithAWaitingRead(bool memoized, Handed handed)
        {
            var mounted = memoized
                ? Mounted(handed, MemoReaderHost, () => V.Component(MemoReader))
                : Mounted(handed, ReaderHost, () => V.Component(Reader));
            InATransition(() => s_setOwn.Invoke(1));
            Settle(mounted);
            s_log.Clear();
            return mounted;
        }
    }
}
