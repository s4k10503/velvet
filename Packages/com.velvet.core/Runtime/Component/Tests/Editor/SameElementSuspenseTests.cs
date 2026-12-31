#nullable enable annotations
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies when a parent's render tries again the read a Suspense is showing its fallback for: where it builds the
    /// Suspense afresh, and not where it hands back the one it last rendered, from the compiler's cache or a memo.
    /// </summary>
    [TestFixture]
    internal sealed class SameElementSuspenseTests
    {
        internal enum Handed
        {
            ByTheCompiler,
            FromAMemo,
            Afresh,
        }

        private static readonly ComponentContext<string> s_context = new("none");
        private static readonly List<string> s_log = new();
        private static Func<VNode> s_build;
        private static StateUpdater<int> s_setHost;
        private static StateUpdater<int> s_setOwn;
        private static StateUpdater<int> s_setOther;
        private static Action<int> s_onHostRender;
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
            s_setOther = default;
            s_onHostRender = null;
            s_source = new VelvetTaskCompletionSource<int>();
        }

        private static int HostState()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setHost = setValue;
            s_log.Add("Host=" + value);
            s_onHostRender?.Invoke(value);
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

        [Component]
        private static VNode SuspenseHost()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setHost = setValue;
            s_log.Add("Host=" + value);
            return V.Div("box", V.Label(name: "host", text: value.ToString()),
                V.Suspense(V.Label(name: "fallback"), new VNode[] { V.Component(Reader) }));
        }

        [Component]
        private static VNode MemoSuspenseHost()
        {
            var (value, setValue) = Hooks.UseState(0);
            s_setHost = setValue;
            s_log.Add("Host=" + value);
            return V.Div("box", V.Label(name: "host", text: value.ToString()),
                V.Suspense(V.Label(name: "fallback"), new VNode[] { V.Component(MemoReader) }));
        }

        [Component(Compiler = false)]
        private static VNode OtherReader()
        {
            var (key, setOther) = Hooks.UseState(0);
            s_setOther = setOther;
            Hooks.Use<int>(_ => key == 0 ? VelvetTask.FromResult(0) : s_source.Task, key);
            return V.Label(name: "other");
        }

        [Component(Compiler = false)]
        private static VNode InnerSuspense() => SuspenseOver(V.Component(Reader));

        [Component(Compiler = false)]
        private static VNode WaitsFromItsMount()
        {
            s_log.Add("Mount");
            var value = Hooks.Use<int>(_ => s_source.Task, "mount");
            return V.Label(name: "own", text: value.ToString());
        }

        [Component(Compiler = false)]
        private static VNode WaitsWhileTheContextSaysSo()
        {
            var key = Hooks.UseContext(s_context);
            Hooks.Use<int>(_ => key == "wait" ? s_source.Task : VelvetTask.FromResult(0), key);
            return V.Label(name: "own", text: key);
        }

        [Component(Compiler = false)]
        private static VNode ContextHost()
        {
            var value = HostState();
            var child = Hooks.UseMemo(() => s_build(), Array.Empty<object>());
            return V.Provider(s_context, value == 0 ? "wait" : "go", new[] { child });
        }

        [Component(Compiler = false, Memoize = true)]
        private static VNode ContextLabel() => V.Label(name: "context", text: Hooks.UseContext(s_context));

        // The banner moves the second Provider, which is then paired with the old one by its place among the Providers.
        [Component(Compiler = false)]
        private static VNode ProviderBesideHost()
        {
            var value = HostState();
            var child = Hooks.UseMemo(() => s_build(), Array.Empty<object>());
            var beside = V.Provider(s_context, value == 0 ? "initial" : "updated",
                new VNode[] { V.Component(ContextLabel, key: "context") });
            return V.Div("box", value == 0 ? new[] { child, beside } : new[] { child, V.Label(name: "banner"), beside });
        }

        private static VNode SuspenseOver(params VNode[] children) => V.Suspense(V.Label(name: "fallback"), children);

        private MountedTree MountedWith(Func<VNode> host, Func<VNode> build)
        {
            s_build = build;
            var mounted = V.Mount(_root, V.Component(host));
            Settle(mounted);
            return mounted;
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

        [TestCase(false, Handed.ByTheCompiler)]
        [TestCase(false, Handed.FromAMemo)]
        [TestCase(true, Handed.ByTheCompiler)]
        [TestCase(true, Handed.FromAMemo)]
        public void Given_AReadWaitingUnderAFallback_When_TheParentHandsTheSameSuspense_Then_TheReadIsNotTriedAgain(
            bool memoized, Handed handed)
        {
            // Arrange
            using var mounted = WithAReadUnderAFallback(memoized, handed);

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);
            s_setHost.Invoke(2);
            Settle(mounted);

            // Assert
            Assert.That(s_log, Is.EqualTo(new[] { "Host=1", "Host=2" }));
        }

        [Test]
        public void Given_AReadWaitingInChildrenNeverShown_When_TheParentHandsTheSameSuspense_Then_TheReadIsNotTriedAgain()
        {
            // Arrange
            using var mounted = MountedWith(HoldingHost, () => SuspenseOver(V.Component(WaitsFromItsMount)));
            s_log.Clear();

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(s_log, Is.EqualTo(new[] { "Host=1" }));
        }

        // GREEN_ON_BASE(characterization): the base tries the children again, which takes the read up. KeepShowingTheFallback
        // without KeepSkipped reddens it.
        [Test]
        public void Given_ChildrenNeverShownAndTheSameSuspenseHandedAgain_When_TheReadSettles_Then_TheyAreShown()
        {
            // Arrange
            using var mounted = MountedWith(HoldingHost, () => SuspenseOver(V.Component(WaitsFromItsMount)));
            s_setHost.Invoke(1);
            Settle(mounted);

            // Act
            s_source.TrySetResult(7);
            Settle(mounted);

            // Assert
            Assert.That(_root.Q<Label>("own")?.text, Is.EqualTo("7"));
        }

        // GREEN_ON_BASE(characterization): the base hides the children again behind the attempt it makes.
        // KeepShowingTheFallback without HideCommittedPrimary reddens it.
        [Test]
        public void Given_HiddenChildrenAndTheSameSuspenseHandedAgain_When_TheReadSettles_Then_TheirElementIsTheOneShownBefore()
        {
            // Arrange
            using var mounted = MountedWith(HoldingHost, () => SuspenseOver(V.Component(Reader)));
            var shown = _root.Q<Label>("own");
            s_setOwn.Invoke(1);
            Settle(mounted);
            s_setHost.Invoke(1);
            Settle(mounted);

            // Act
            s_source.TrySetResult(7);
            Settle(mounted);

            // Assert
            Assert.That(_root.Q<Label>("own"), Is.SameAs(shown));
        }

        // GREEN_ON_BASE(characterization): the base expands the fallback behind the attempt it makes.
        // KeepShowingTheFallback without ExpandSuspenseFallback reddens it.
        [Test]
        public void Given_AReadWaitingUnderAFallback_When_TheParentHandsTheSameSuspense_Then_TheFallbackStays()
        {
            // Arrange
            using var mounted = WithAReadUnderAFallback(memoized: false, Handed.FromAMemo);

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(_root.Q<Label>("fallback"), Is.Not.Null);
        }

        // GREEN_ON_BASE(characterization): the base counts the hidden Providers as it takes the attempt back.
        // KeepShowingTheFallback without the count reddens it.
        [Test]
        public void Given_AProviderHiddenWithTheChildren_When_TheParentHandsTheSameSuspenseAndMovesAProviderBesideIt_Then_ItsConsumerRenders()
        {
            // Arrange
            using var mounted = MountedWith(ProviderBesideHost,
                () => SuspenseOver(V.Provider(s_context, "updated", new VNode[] { V.Component(Reader) })));
            s_setOwn.Invoke(1);
            Settle(mounted);

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(_root.Q<Label>("context")?.text, Is.EqualTo("updated"));
        }

        // GREEN_ON_BASE(characterization): the base tries the children in each walk. LeavesThePrimaryWaiting without its
        // context term reddens it.
        [Test]
        public void Given_ChildrenNeverShownThatWaitForAContext_When_TheParentHandsTheSameSuspenseUnderANewValue_Then_TheyAreShown()
        {
            // Arrange
            using var mounted = MountedWith(ContextHost, () => SuspenseOver(V.Component(WaitsWhileTheContextSaysSo)));

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(_root.Q<Label>("own")?.text, Is.EqualTo("go"));
        }

        // GREEN_ON_BASE(characterization): the base tries the children in each walk. RetryWhatASuspendHolds without
        // AskTheSuspensesHiding reddens it.
        [Test]
        public void Given_AReadWaitingUnderAFallback_When_TheParentUpdatesTheReaderAsItRenders_Then_TheUpdateIsTried()
        {
            // Arrange
            using var mounted = WithAReadUnderAFallback(memoized: false, Handed.FromAMemo);
            s_onHostRender = static _ => s_setOwn.Invoke(2);

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(s_log, Has.Member("Own=2"));
        }

        // GREEN_ON_BASE(characterization): the base tries the children in each walk. AskTheSuspensesHiding stopping at the
        // first Suspense reddens it.
        [Test]
        public void Given_AReadWaitingUnderTwoFallbacks_When_TheParentUpdatesTheReaderAsItRenders_Then_TheUpdateIsTried()
        {
            // Arrange
            using var mounted = MountedWith(HoldingHost,
                () => SuspenseOver(V.Component(InnerSuspense), V.Component(OtherReader)));
            s_setOwn.Invoke(1);
            Settle(mounted);
            s_setOther.Invoke(1);
            Settle(mounted);
            s_onHostRender = static _ => s_setOwn.Invoke(2);

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(s_log, Has.Member("Own=2"));
        }

        // GREEN_ON_BASE(characterization): the base walks a fresh Suspense into its primary.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_AReadWaitingUnderAFallback_When_TheParentBuildsTheSuspenseAfresh_Then_TheReadIsTriedAgain(
            bool memoized)
        {
            // Arrange
            using var mounted = WithAReadUnderAFallback(memoized, Handed.Afresh);

            // Act
            s_setHost.Invoke(1);
            Settle(mounted);

            // Assert
            Assert.That(s_log, Has.Member("Own=1"));
        }

        private MountedTree WithAReadUnderAFallback(bool memoized, Handed handed)
        {
            var mounted = memoized
                ? Mounted(handed, MemoSuspenseHost, () => SuspenseOver(V.Component(MemoReader)))
                : Mounted(handed, SuspenseHost, () => SuspenseOver(V.Component(Reader)));
            s_setOwn.Invoke(1);
            Settle(mounted);
            s_log.Clear();
            return mounted;
        }
    }
}
