#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Compares what components that read below a deferred value and a transition's state show after each of a run of events
    /// with what React 19.2.3 shows: what one of the two lanes reads, while the other commits.
    /// </summary>
    /// <remarks>
    /// A row is <c>mode|events|shown</c>.
    /// </remarks>
    [TestFixture]
    internal sealed class DeferredValueBesideTransitionReadsTests
    {
        // Enough for an update, the transition behind it and the deferred render that one asks for.
        private const int DrainsPerEvent = 4;

        private static readonly SortedDictionary<string, VelvetTaskCompletionSource<int>> s_reads = new(StringComparer.Ordinal);
        private static readonly HashSet<VelvetTaskCompletionSource<int>> s_settled = new();
        private static readonly Dictionary<string, StateUpdater<string>> s_set = new();
        // The key of each read started, in order.
        private static readonly List<string> s_started = new();
        private static TransitionStarter s_start;
        private static int s_renders;
        private static char s_mode;

        private bool _strictMode;

        [SetUp]
        public void SetUp()
        {
            _strictMode = FiberStrictMode.Enabled;
            FiberStrictMode.Enabled = false;
            s_reads.Clear();
            s_settled.Clear();
            s_set.Clear();
            s_started.Clear();
        }

        [TearDown]
        public void TearDown() => FiberStrictMode.Enabled = _strictMode;

        // A key each of whose parts is "none" or "ready" is read at once.
        private static void Read(string key)
            => Hooks.Use(() =>
            {
                s_started.Add(key);
                if (key.Split('.').All(static part => part is "none" or "ready")) return VelvetTask.FromResult(0);
                if (!s_reads.TryGetValue(key, out var read)) s_reads[key] = read = new VelvetTaskCompletionSource<int>();
                return read.Task;
            }, key);

        [Component(Compiler = false)]
        private static VNode ReadsBoth(string deferred)
        {
            var (tab, setTab) = Hooks.UseState("none");
            s_set["t"] = setTab;
            Read(deferred + "." + tab);
            return V.Label(text: "c:" + deferred + "." + tab);
        }

        [Component(Compiler = false)]
        private static VNode Panel((string Key, string Beside) props)
        {
            Read(props.Key);
            return V.Label(text: "panel:" + props.Key + "," + props.Beside);
        }

        // Mounts the reader of the one, and shows the other beside it.
        private static VNode ListOrPanel(string deferred, string tab)
        {
            var (key, beside) = char.ToLowerInvariant(s_mode) is 'm' or 'u' ? (tab, deferred) : (deferred, tab);
            return V.Div(children: new VNode[] { key == "none" ? V.Label(text: "list:" + beside) : V.Component(Panel, (key, beside)) });
        }

        [Component(Compiler = false)]
        private static VNode OwnsTheTab(string deferred)
        {
            var (tab, setTab) = Hooks.UseState("none");
            s_set["t"] = setTab;
            return ListOrPanel(deferred, tab);
        }

        [Component(Compiler = false)]
        private static VNode IsGivenTheTab((string Deferred, string Tab) props) => ListOrPanel(props.Deferred, props.Tab);

        [Component(Compiler = false)]
        private static VNode DefersTheQuery(string tab)
        {
            s_renders++;
            var (query, setQuery) = Hooks.UseState("none");
            s_set["q"] = setQuery;
            var deferred = Hooks.UseDeferredValue(query);
            return V.Div(children: new VNode[]
            {
                V.Label(text: query + "/"),
                char.ToLowerInvariant(s_mode) switch
                {
                    'c' => V.Suspense(fallback: V.Label(text: "-"), children: new VNode[] { V.Component(ReadsBoth, deferred) }),
                    'n' => V.Component(ReadsBoth, deferred),
                    'u' or 'v' => V.Component(IsGivenTheTab, (deferred, tab)),
                    _ => V.Component(OwnsTheTab, deferred),
                },
            });
        }

        [Component(Compiler = false)]
        private static VNode StartsAbove()
        {
            var (tab, setTab) = Hooks.UseState("none");
            if (s_mode is 'u' or 'v') s_set["t"] = setTab;
            var (pending, start) = Hooks.UseTransition();
            s_start = start;
            return V.Div(children: new VNode[] { V.Label(text: pending ? "*" : ""), V.Component(DefersTheQuery, tab) });
        }

        [Component(Compiler = false)]
        private static VNode StartsBeside()
        {
            var (pending, start) = Hooks.UseTransition();
            s_start = start;
            return V.Label(text: pending ? "*" : "");
        }

        // The modes: 'c' reads a key of both values below a V.Suspense, 'n' below none, 'm' mounts the reader of the tab, which
        // the component around it holds, 'r' that of the deferred value, and 'u' and 'v' are 'm' and 'r' with the tab held
        // above the component that defers. A capital is the same with the transitions started by a component beside the others.
        private static VNode Tree()
            => char.IsUpper(s_mode)
                ? V.Fragment(new VNode[] { V.Component(StartsBeside, key: "s"), V.Component(DefersTheQuery, "none", key: "q") })
                : V.Component(StartsAbove);

        // "q=x" sets the query, "Tt=y" the tab in a transition, and "!" and "?" settle the first and the last of the reads.
        private static void Do(string part)
        {
            if (part is "!" or "?")
            {
                var waiting = s_reads.Values.Except(s_settled).ToList();
                if (waiting.Count == 0) return;
                var settled = waiting[part == "!" ? 0 : waiting.Count - 1];
                s_settled.Add(settled);
                settled.TrySetResult(1);
                return;
            }
            var inTransition = part[0] == 'T';
            var assigned = part.Substring(inTransition ? 1 : 0).Split('=');
            void Go() => s_set[assigned[0]].Invoke(assigned[1]);
            if (inTransition) s_start.Invoke(Go);
            else Go();
        }

        private static string ShownAfterEach(char mode, string events)
        {
            s_mode = mode;
            var root = new VisualElement();
            using var mounted = V.Mount(root, Tree());
            var shown = new List<string> { Show(mounted, root) };
            foreach (var part in events.Split('>'))
            {
                Do(part);
                shown.Add(Show(mounted, root));
            }
            return string.Join(">", shown.Select((now, i) => i > 0 && now == shown[i - 1] ? "=" : now));
        }

        // "_" stands for "none".
        private static string Show(MountedTree mounted, VisualElement root)
        {
            for (var i = 0; i < DrainsPerEvent; i++)
            {
                mounted.DrainForTest();
                mounted.GetSchedulerForTest().DrainDelayedForTest();
                // A transition past its slice budget waits for a panel to resume it, and holds the updates behind it.
                FiberExecutionContext.Enter(mounted.GetSchedulerForTest(), mounted.Root.Reconciler?.Context,
                    static context => FiberWorkLoop.CompleteParkedPass(context));
            }
            return root.DisplayedLabelTexts("").Replace("none", "_");
        }

        [TestCase("C|q=x>Tt=y>!>!>!>!>!>!>!|_/c:_._>x/c:_._>*x/c:_._>x/c:_.y>=>x/c:x.y>=>=>=>=",
            TestName = "Given_AReadOfADeferredValue_When_ATransitionBelowItCommitsFirst_Then_BothAreShownOnceTheirReadSettles")]
        [TestCase("M|Tt=y>q=x>!>!>!>!>!>!>!|_/list:_>*_/list:_>*x/list:x>x/panel:y,x>=>=>=>=>=>=",
            TestName = "Given_AReaderATransitionMounts_When_ADeferredValueCommitsAroundIt_Then_ItIsShownOnceItsReadSettles")]
        [TestCase("u|Tt=y>q=x>!>!>!>!>!>!>!|_/list:_>*_/list:_>*x/list:x>x/panel:y,x>=>=>=>=>=>=",
            TestName = "Given_AReaderATransitionAboveMounts_When_ADeferredValueCommitsAroundIt_Then_TheTransitionEnds")]
        [TestCase("R|q=x>Tt=ready>!>!>!>!>!>!>!|_/list:_>x/list:_>x/list:ready>x/panel:x,ready>=>=>=>=>=>=",
            TestName = "Given_AReaderADeferredValueMounts_When_ATransitionCommitsAroundIt_Then_ItIsShownOnceItsReadSettles")]
        [TestCase("C|Tt=y>q=ready>!>!>!>!>!>!>!|_/c:_._>*_/c:_._>*ready/c:ready._>=>ready/c:ready.y>=>=>=>=>=",
            TestName = "Given_AReadOfATransition_When_ADeferredValueAboveItCommitsFirst_Then_BothAreShownOnceTheirReadSettles")]
        [TestCase("u|t=y>q=x>Tq=x>!>!>!>!>!>!|_/list:_>=>=>x/list:x>x/panel:y,x>=>=>=>=>=",
            TestName = "Given_AnUpdateAboveThatWaitsForARead_When_ATransitionCommitsAheadOfIt_Then_ItIsShownOnceItsReadSettles")]
        [TestCase("M|t=y>q=x>Tt=y2>?>?>?>?>?>?|_/list:_>=>=>=>x/panel:y2,x>=>=>=>=>=",
            TestName = "Given_UpdatesThatWaitForARead_When_ATransitionThatNeedsItNoMoreCommits_Then_TheyAreShownToo")]
        public void ShownAsInReact(string row)
        {
            // Arrange
            var parts = row.Split('|');

            // Act
            var shown = ShownAfterEach(parts[0][0], parts[1]);

            // Assert
            Assert.That(shown, Is.EqualTo(parts[2]));
        }

        // GREEN_ON_BASE(characterization): on the base no commit has the waiting update render again.
        // Having FiberWorkLoop.RestoreLanes keep the deferred value a render given up put off reddens it.
        [Test]
        public void Given_AnUpdateThatWaitsForARead_When_NothingElseHappens_Then_TheComponentThatDefersIsNotRenderedAgain()
        {
            // Arrange
            s_mode = 'u';
            var root = new VisualElement();
            using var mounted = V.Mount(root, Tree());
            Do("t=y");
            Do("q=x");
            Show(mounted, root);
            var before = s_renders;

            // Act
            Show(mounted, root);

            // Assert
            Assert.That(s_renders - before, Is.EqualTo(0));
        }

        [Test]
        public void Given_AnUpdateThatWaitsForARead_When_ATransitionCommitsAheadOfIt_Then_TheReadIsStartedOnce()
        {
            // Act
            var shown = ShownAfterEach('u', "t=y>q=x>Tq=x>!");

            // Assert
            Assert.That(shown.EndsWith("x/panel:y,x", StringComparison.Ordinal) ? s_started.FindAll(static key => key == "y").Count : -1, Is.EqualTo(1));
        }
    }
}
