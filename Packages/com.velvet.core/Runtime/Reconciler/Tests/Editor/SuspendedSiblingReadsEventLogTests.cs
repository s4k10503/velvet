using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what a pass renders after the first component that suspends it where the pass commits nothing: the
    /// components after that one, so that each read among them starts in that pass.
    /// </summary>
    [TestFixture]
    internal sealed class SuspendedSiblingReadsEventLogTests
    {
        private const string DeclinedPass =
            "render:Host=1 render:A=1 load:A render:B=1 load:B render:Plain=1 render:Nest=1 render:C=1 load:C";

        private static Dictionary<string, VelvetTaskCompletionSource<int>> s_sources;

        private VisualElement _root;
        private EventLog _log;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            _log = new EventLog();
            s_sources = new Dictionary<string, VelvetTaskCompletionSource<int>>();
        }

        private sealed record ReaderProps(string Name, int Key);

        [Component(Compiler = false)]
        private static VNode Reader(ReaderProps props)
        {
            var log = EventLog.UseLog();
            EventLog.UseRender(props.Name, props.Key);
            var value = Hooks.Use<int>(_ =>
            {
                if (props.Key == 0) return VelvetTask.FromResult(0);
                log.Add("load:" + props.Name);
                return (s_sources[props.Name] = new VelvetTaskCompletionSource<int>()).Task;
            }, props.Key);
            EventLog.UseEffects(props.Name, new object[] { props.Key });
            return V.Label(text: props.Name + value);
        }

        [Component(Compiler = false)]
        private static VNode Plain(int key)
        {
            EventLog.UseRender("Plain", key);
            return V.Label(text: "Plain" + key);
        }

        [Component(Compiler = false)]
        private static VNode Nest(int key)
        {
            EventLog.UseRender("Nest", key);
            return V.Div(children: new VNode[] { V.Component(Reader, new ReaderProps("C", key), key: "c") });
        }

        private static VNode[] Content(int key) => new VNode[]
        {
            V.Component(Reader, new ReaderProps("A", key), key: "a"),
            V.Component(Reader, new ReaderProps("B", key), key: "b"),
            V.Component(Plain, key, key: "plain"),
            V.Div(key: "nest", children: new VNode[] { V.Component(Nest, key, key: "nest") }),
        };

        [Component(Compiler = false)]
        private static VNode HostWithASuspense()
        {
            var key = UseHost();
            return V.Suspense(fallback: V.Label(text: "loading"), children: Content(key));
        }

        [Component(Compiler = false)]
        private static VNode HostWithoutASuspense() => V.Div(children: Content(UseHost()));

        [Component(Compiler = false)]
        private static VNode HostBesideAWaitingSuspense()
        {
            var key = UseHost();
            var waiting = Hooks.UseMemo(() => (VNode)V.Suspense(fallback: V.Label(text: "waiting"),
                children: new VNode[] { V.Component(Reader, new ReaderProps("W", 1), key: "w") }), Array.Empty<object>());
            return V.Div(children: new VNode[]
            {
                V.Suspense(fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Component(Reader, new ReaderProps("A", key), key: "a") }),
                waiting,
            });
        }

        private static int UseHost()
        {
            var (key, _) = EventLog.UseState("Key", 0);
            EventLog.UseTransition("Host");
            EventLog.UseRender("Host", key);
            return key;
        }

        private MountedTree Mount(bool suspense) => Mount(suspense ? HostWithASuspense : HostWithoutASuspense);

        private MountedTree Mount(Func<VNode> host)
        {
            var mounted = V.Mount(_root, _log.Provide(V.Component(host, key: "host")));
            mounted.DrainForTest();
            _log.Clear();
            return mounted;
        }

        private static void Flush(MountedTree mounted)
        {
            mounted.FlushStateForTest();
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
        }

        // The render that shows the transition pending comes before the one it declines.
        private string AfterThePendingRender()
        {
            var log = _log.ToString();
            var declined = log.IndexOf("render:Host=1", StringComparison.Ordinal);
            return declined < 0 ? log : log.Substring(declined);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Given_ThreeReadersShown_When_ATransitionSuspendsThem_Then_TheDeclinedPassStartsEachRead(bool suspense)
        {
            // Arrange
            using var mounted = Mount(suspense);

            // Act
            _log.Transition("Host").Invoke(() => _log.Setter<int>("Key").Invoke(1));
            Flush(mounted);

            // Assert
            Assert.That(AfterThePendingRender(), Is.EqualTo(DeclinedPass));
        }

        [Test]
        public void Given_ThreeReadersShownWithoutASuspense_When_AnUrgentUpdateSuspendsThem_Then_ThePassStartsEachRead()
        {
            // Arrange
            using var mounted = Mount(suspense: false);

            // Act
            _log.Setter<int>("Key").Invoke(1);
            Flush(mounted);

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo(DeclinedPass));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Given_ATransitionDeclinedOverThreeReads_When_TheyResolveInTurn_Then_NothingLoadsAgainAndOneCommitShowsThem(
            bool suspense)
        {
            // Arrange
            using var mounted = Mount(suspense);
            _log.Transition("Host").Invoke(() => _log.Setter<int>("Key").Invoke(1));
            Flush(mounted);

            // Act
            foreach (var name in new[] { "A", "B", "C" })
            {
                _log.Add("resolve:" + name);
                if (s_sources.TryGetValue(name, out var source)) source.TrySetResult(7);
                Flush(mounted);
            }

            // Assert
            var log = string.Join(" ", _log.ToString().Split(' ').Where(entry => !entry.StartsWith("render:")));
            Assert.That(log, Is.EqualTo(
                "load:A load:B load:C resolve:A resolve:B resolve:C "
                + "ins-x:A ins:A lay-x:A ins-x:B ins:B lay-x:B ins-x:C ins:C lay-x:C lay:A lay:B lay:C "
                + "eff-x:A eff-x:B eff-x:C eff:A eff:B eff:C"));
        }

        // GREEN_ON_BASE(characterization): the base stops at the transition's reader, and the Suspense behind it is as it
        // was. GeneralPathReconciler.KeepShowingTheFallback without KeepSkipped reddens it.
        [TestCase("A", "W", "A7|waiting")]
        [TestCase("W", "A", "A0|W7")]
        public void Given_ATransitionGivenUpBesideASuspenseHandedBackOnItsFallback_When_TheReadsSettleInTurn_Then_EachShowsWithItsRead(
            string first, string last, string between)
        {
            // Arrange
            using var mounted = Mount(HostBesideAWaitingSuspense);
            _log.Transition("Host").Invoke(() => _log.Setter<int>("Key").Invoke(1));
            Drain(mounted);

            // Act
            s_sources[first].TrySetResult(7);
            Drain(mounted);
            var shown = _root.DisplayedLabelTexts("|");
            s_sources[last].TrySetResult(7);
            Drain(mounted);

            // Assert
            Assert.That(shown + " " + _root.DisplayedLabelTexts("|"), Is.EqualTo(between + " A7|W7"));
        }

        // The scheduler's own drains, which retry a read a transition was rendered ahead of.
        private static void Drain(MountedTree mounted)
        {
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.GetSchedulerForTest().DrainDelayedForTest();
            mounted.GetSchedulerForTest().DrainImmediateForTest();
            mounted.FlushEffectsForTest();
        }
    }
}
