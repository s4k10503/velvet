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
    /// Compares what a <c>V.Suspense</c> shows after each of a run of events with what React 19.2.3 shows for the same tree:
    /// which event hides its children, what is made while they are hidden, and which event renders them again.
    /// </summary>
    /// <remarks>
    /// A row is <c>mode|events|shown</c>. The rows are a sample of the combinations Velvet shows as React does.
    /// </remarks>
    [TestFixture]
    internal sealed class HiddenPrimaryReactRowsTests
    {
        private const string Fallback = "-";

        // Enough for an update, the transition behind it and the deferred render that one asks for.
        private const int DrainsPerEvent = 4;

        // Settled one by one behind the events of a row.
        private static readonly string[] s_settles = { "!p", "!heavy", "!q", "!p2", "!q2", "!heavy2" };

        private static readonly Dictionary<string, VelvetTaskCompletionSource<int>> s_reads = new();
        private static readonly Dictionary<string, StateUpdater<string>> s_set = new();
        private static readonly Queue<VelvetTaskCompletionSource<int>> s_actions = new();
        private static StateUpdater<int> s_host;
        private static TransitionStarter s_start;
        private static char s_mode;

        private bool _strictMode;

        [SetUp]
        public void SetUp()
        {
            _strictMode = FiberStrictMode.Enabled;
            FiberStrictMode.Enabled = false;
        }

        [TearDown]
        public void TearDown()
        {
            FiberStrictMode.Enabled = _strictMode;
            while (s_actions.Count > 0) EndTheFirstAction();
        }

        // A key that starts with "ready", or is "none", is read at once.
        private static void Read(string key)
            => Hooks.Use(() =>
            {
                if (key == "none" || key.StartsWith("ready", StringComparison.Ordinal)) return VelvetTask.FromResult(0);
                if (!s_reads.TryGetValue(key, out var read)) s_reads[key] = read = new VelvetTaskCompletionSource<int>();
                return read.Task;
            }, key);

        [Component]
        private static VNode Starter()
        {
            (_, s_start) = Hooks.UseTransition();
            return V.Div();
        }

        [Component(Compiler = false)]
        private static VNode ReadsItsState(string name)
        {
            var (key, setKey) = Hooks.UseState(name == "a" && s_mode == 'm' ? "p" : "none");
            s_set[name] = setKey;
            var (mark, setMark) = Hooks.UseState("");
            s_set[name.ToUpperInvariant()] = setMark;
            Read(key);
            return V.Label(text: "/" + key + mark);
        }

        [Component(Compiler = false)]
        private static VNode DefersItsState()
        {
            var (value, setValue) = Hooks.UseState("none");
            s_set["v"] = setValue;
            var (mark, setMark) = Hooks.UseState("");
            s_set["V"] = setMark;
            var deferred = s_mode == 'n' ? Hooks.UseDeferredValue(value) : Hooks.UseDeferredValue(value, "ready0");
            Read(deferred);
            return V.Label(text: value + "," + deferred + mark);
        }

        [Component(Compiler = false)]
        private static VNode DefersItsProp(string value)
        {
            var deferred = Hooks.UseDeferredValue(value, "ready0");
            Read(deferred);
            return V.Label(text: value + "," + deferred);
        }

        // The modes: 'i' as below, 'n' with no initial value for the deferred one, 'm' with a pending read from the mount
        // on, 'h' with a host element around the children, 'd' with a value the parent defers as well, 'z' with a sibling of
        // the Suspense that reads its state too.
        [Component(Compiler = false)]
        private static VNode TheSuspense()
        {
            (_, s_host) = Hooks.UseState(0);
            var (fed, setFed) = Hooks.UseState("none");
            var deferred = Hooks.UseDeferredValue(fed);
            if (s_mode == 'd') s_set["v"] = setFed;
            var children = new VNode[]
            {
                s_mode == 'd' ? V.Component(DefersItsProp, deferred, key: "v") : V.Component(DefersItsState, key: "v"),
                V.Component(ReadsItsState, "a", key: "a"),
                V.Component(ReadsItsState, "b", key: "b"),
            };
            return V.Suspense(fallback: V.Label(text: Fallback),
                children: s_mode == 'h' ? new VNode[] { V.Div(children: children) } : children);
        }

        // "a=q" sets a's key, "A=1" the mark shown behind it, "Ta=q" sets the key in a transition, "Tbz=q" those of two in
        // one, "!q" settles that read, "host" renders the component of the Suspense, "act" starts an async action and "end"
        // ends the first of those running.
        private static void Do(string part)
        {
            switch (part)
            {
                case "act":
                    var action = new VelvetTaskCompletionSource<int>();
                    s_actions.Enqueue(action);
                    s_start.Invoke(async () => { await action.Task; });
                    return;
                case "end":
                    EndTheFirstAction();
                    return;
                case "host":
                    s_host.Invoke(count => count + 1);
                    return;
            }
            if (part[0] == '!')
            {
                if (s_reads.TryGetValue(part.Substring(1), out var read)) read.TrySetResult(1);
                return;
            }
            var inTransition = part[0] == 'T';
            var assigned = part.Substring(inTransition ? 1 : 0).Split('=');
            if (inTransition) s_start.Invoke(Assign);
            else Assign();

            void Assign()
            {
                foreach (var name in assigned[0])
                {
                    // A component whose mount suspended has no state to set yet.
                    if (s_set.TryGetValue(name.ToString(), out var set)) set.Invoke(assigned[1]);
                }
            }
        }

        private static void EndTheFirstAction() => s_actions.Dequeue().TrySetResult(1);

        private static string ShownAfterEach(char mode, string events)
        {
            s_reads.Clear();
            s_set.Clear();
            s_mode = mode;
            var root = new VisualElement();
            using var mounted = V.Mount(root,
                V.Fragment(children: new VNode?[]
                {
                    V.Component(Starter), V.Component(TheSuspense), mode == 'z' ? V.Component(ReadsItsState, "z", key: "z") : null,
                }));
            var shown = new List<string> { Show(mounted, root) };
            foreach (var together in events.Split('>').Concat(s_settles))
            {
                foreach (var part in together.Split(' ')) Do(part);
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

        [TestCase(WithoutActions, TestName = "Given_ASuspenseHidingItsChildren_When_EachRunOfEventsIsPlayed_Then_ItShowsWhatReactShows")]
        [TestCase(WithActions, TestName = "Given_ASuspenseHidingItsChildren_When_EachRunOfEventsIsPlayedAroundAnAsyncAction_Then_ItShowsWhatReactShows")]
        [TestCase(WithTwoStatesEach, TestName = "Given_ASuspenseHidingItsChildren_When_AnActionStartsInTheEventThatUpdatesTwoOfTheirStates_Then_ItShowsWhatReactShows")]
        // React 19.2.3 loses this update where a render it throws away clears the component's lanes; the row is React without that line.
        [TestCase("i|a=p v=heavy>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=", TestName = "Given_ATransitionOnAHiddenChildDuringAnAction_When_TheActionEndsAfterAnUpdateShowedTheChildren_Then_ItsUpdateIsShown")]
        [TestCase("i|a=p>v=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=", TestName = "Given_HiddenChildrenOneOfWhichDefersAPendingRead_When_AnUpdateShowsThemBesideATransition_Then_TheTransitionDoesNotWaitForTheRead")]
        [TestCase("i|a=p Ta=ready9>v=heavy>Ta=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=", TestName = "Given_ShownChildrenOneOfWhichDefersAPendingRead_When_ATransitionUpdatesAnother_Then_ItDoesNotWaitForTheRead")]
        [TestCase(WithADeferredValueBehind, TestName = "Given_ATransitionAndADeferredValueOfTheSameChildren_When_EachRunOfEventsIsPlayed_Then_ItShowsWhatReactShows")]
        [TestCase(WithADeferredValueBehindAndActions, TestName = "Given_ATransitionAndADeferredValueOfTheSameChildren_When_EachRunOfEventsIsPlayedAroundAnAsyncAction_Then_ItShowsWhatReactShows")]
        public void ItShowsWhatReactShows(string rows)
        {
            // Arrange
            var expected = rows.Split('\n').Select(row => row.Trim()).ToArray();

            // Act
            var actual = expected.Select(row => row.Split('|'))
                .Select(row => $"{row[0]}|{row[1]}|{ShownAfterEach(row[0][0], row[1])}").ToArray();

            // Assert
            Assert.That(string.Join("\n", actual.Except(expected)), Is.Empty);
        }

        private const string WithTwoStatesEach = @"i|a=p v=heavy>Ta=none act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=
i|a=p v=heavy>Ta=none act>act>end>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=
i|a=p v=heavy>TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=
i|a=p>Ta=none A=1 act>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=
i|a=p>TA=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=";

        private const string WithoutActions = @"i|a=p>!p|_,_/_/_>->_,_/p/_>=>=>=>=>=>=
n|a=p Tb=ready1>v=ready2>a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=
m|v=heavy>Ta=none|->=>=>_,_/p/_>=>=>=>=>=
h|a=p>!p Tv=heavy2|_,_/_/_>->heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_
h|a=p Tb=q>Tv=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
h|a=p Tb=q>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q2>=
d|a=p v=ready2>Tv=heavy>a=none v=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p v=heavy>Tb=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=
i|a=p Tv=ready2>Tb=q>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=
i|a=p Ta=ready9>b=ready1>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1
i|a=p Tb=ready1>a=p2>host|_,_/_/_>->=>=>=>=>=>_,_/p2/ready1>=>=
i|a=p Tb=q>Ta=ready9>!p Tb=ready2|_,_/_/_>->=>_,_/ready9/ready2>=>=>=>=>=>=
i|a=p v=ready2>host>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=
n|a=p>v=heavy Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>=
n|a=p Tb=q>!q a=none|_,_/_/_>->=>=>=>_,_/_/q>=>=>=
n|a=p v=ready2>v=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=
n|a=p v=heavy>Tv=ready3>Ta=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=
n|a=p Tv=ready2>Tv=heavy>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=
n|a=p Ta=ready9>Tb=ready1>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready2>=>=>=>=>=>=
h|a=p>v=ready2>Ta=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=
h|a=p Tb=ready1>a=none Tb=ready2|_,_/_/_>->_,_/_/ready2>=>=>=>=>=>=
h|a=p v=ready2>Tb=ready1>a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=
h|a=p v=heavy>v=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_
h|a=p Tv=ready2>b=ready1>!p|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>=
h|a=p Ta=ready9>Tv=heavy>a=none v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=
d|a=p>v=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=
d|a=p Tb=ready1>Tv=ready3>!p|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=
d|a=p Tb=q>v=ready2>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=
d|a=p v=heavy>host|_,_/_/_>->=>=>heavy,heavy/p/_>=>=>=>=
d|a=p Tv=ready2>Tb=ready1>Ta=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=
d|a=p Ta=ready9>Tb=q>a=none Tb=q2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>_,_/_/q2>=
i|a=p>Tv=ready3>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p>Tv=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=
i|a=p Tb=ready1>v=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1
i|a=p Tb=ready1>v=heavy Tb=q>Ta=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=
n|a=p>Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=
n|a=p>b=ready1>host|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=
n|a=p>a=p2>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_
n|a=p>Ta=ready9>!p v=ready3|_,_/_/_>->_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=
n|a=p>host>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=
m|a=none|->=>_,_/p/_>=>=>=>=>=
m|v=ready2>!p|->=>_,_/p/_>=>=>=>=>=>=
m|Tv=ready3>a=none Tb=ready2|->=>=>_,_/p/_>=>=>=>=>=
m|Tv=heavy>a=none Tv=heavy2|->=>=>_,_/p/_>=>=>=>=>=
m|Tb=ready1>a=none Tb=q2|->=>=>_,_/p/_>=>=>=>=>=
m|Tb=q>a=none v=heavy2|->=>=>_,_/p/_>=>=>=>=>=
m|b=ready1>a=none v=ready3|->=>=>_,_/p/_>=>=>=>=>=
m|a=p2>!p Tb=ready2|->=>_,_/p/_>=>=>=>=>=>=
m|Ta=ready9>host|->=>=>_,_/p/_>=>=>=>=>=
m|host>!p Tv=heavy2|->=>_,_/p/_>=>=>=>=>=>=
m|v=heavy Tb=q>!p v=ready3|->=>_,_/p/_>=>=>=>=>=>=
h|a=p Tb=ready1>Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q
h|a=p Tb=ready1>Ta=ready9>!q a=none|_,_/_/_>->_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>=
h|a=p Tb=q>a=p2>!p v=ready3|_,_/_/_>->=>=>=>=>=>ready3,ready3/p2/q>=>=
h|a=p Tb=q>host>host|_,_/_/_>->=>=>=>=>_,_/p/q>=>=>=
h|a=p v=ready2>v=heavy Tb=q>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=
d|a=p Tb=ready1>b=ready1>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=
d|a=p Tb=ready1>host>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=
d|a=p Tb=q>v=heavy Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q
d|a=p v=ready2>a=p2>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p2/_
i|a=p Tb=q>Tv=heavy>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=
i|a=p v=ready2>v=ready2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=
i|a=p v=ready2>Ta=ready9>a=none Tb=q2|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=
n|a=p Tb=ready1>Tb=ready1>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/ready1
h|a=p Tb=q>Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q
d|a=p Tb=ready1>Tv=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=
d|a=p v=ready2>Tv=ready3>!q a=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=
d|a=p v=heavy>Ta=ready9>!p|_,_/_/_>->heavy,ready0/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>=
i|a=p Tb=q>v=heavy>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=
i|a=p Tb=q>Tb=ready1>!p|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=
i|a=p Tb=q>b=ready1>Ta=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=
i|a=p v=ready2>Ta=none|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>=
i|a=p v=ready2>Tb=q>host|_,_/_/_>->=>=>=>=>ready2,ready2/p/q>=>=>=
i|a=p v=ready2>b=ready1>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=
i|a=p v=heavy>v=ready2>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=
i|a=p v=heavy>Tv=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_
i|a=p v=heavy>Tb=q>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=
i|a=p v=heavy>b=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=
i|a=p v=heavy>a=p2>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=
i|a=p v=heavy>v=heavy Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=
i|a=p Tv=ready2>a=none v=heavy2|_,_/_/_>->heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p Tv=ready2>v=ready2>host|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=
i|a=p Tv=ready2>v=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=
i|a=p Tv=ready2>Tv=ready3>a=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=
i|a=p Tv=ready2>a=p2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=
i|a=p Tv=ready2>Ta=ready9>a=none Tv=heavy2|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p Tv=ready2>host>!q a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=
i|a=p Ta=ready9>!p Tb=ready2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready2>=>=>=>=>=>=
i|a=p Ta=ready9>v=ready2>a=none v=heavy2|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>heavy2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p Ta=ready9>v=heavy>host|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>=
i|a=p Ta=ready9>Tv=ready3>!p v=ready3|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=
i|a=p Ta=ready9>a=p2>!p|_,_/_/_>_,_/ready9/_>->=>=>=>=>_,_/p2/_>=>=
i|a=p Ta=ready9>Ta=ready9>a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=
i|a=p Ta=ready9>host>Ta=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=
n|a=p v=heavy>host>a=none Tb=ready2|_,_/_/_>->=>=>=>heavy,heavy/_/ready2>=>=>=>=
m|v=ready2>!q a=none|->=>=>_,_/p/_>=>=>=>=>=
i|a=p>a=none Tb=q2|_,_/_/_>->_,_/_/_>=>=>=>=>_,_/_/q2>=
i|a=p>Tb=ready1>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=
i|a=p Tb=ready1>b=ready1>a=none Tb=q2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>_,_/_/q2>=
i|a=p Tb=q>b=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1
i|a=p Tv=ready2>!p v=ready3|_,_/_/_>->ready3,ready3/p/_>=>=>=>=>=>=
i|a=p Tv=ready2>!p Tv=heavy2|_,_/_/_>->heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_
i|a=p Tv=ready2>v=heavy Tb=q>!p|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=
i|a=p Ta=ready9>v=ready2>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_
i|a=p Ta=ready9>v=heavy>!q a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=
n|a=p v=ready2>a=none Tv=heavy2|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_
n|a=p v=heavy>v=ready2>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p>a=none v=ready3|_,_/_/_>->ready3,ready3/_/_>=>=>=>=>=>=
i|a=p>v=ready2>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=
i|a=p>v=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=
i|a=p>Tv=ready3>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=
i|a=p>Tv=ready3>host|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=
i|a=p>Tv=ready3>!p Tb=ready2|_,_/_/_>->=>ready3,ready3/p/ready2>=>=>=>=>=>=
i|a=p>Tv=ready3>!p Tv=heavy2|_,_/_/_>->=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_
i|a=p>Tv=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=
i|a=p>Tv=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=
i|a=p>Tv=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=
i|a=p>Tv=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=
i|a=p>Tb=ready1>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1
i|a=p>Tb=ready1>host|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=
i|a=p>Tb=ready1>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=
i|a=p>Tb=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=
i|a=p>Tb=ready1>!p Tv=heavy2|_,_/_/_>->=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1
i|a=p>Tb=ready1>!q a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=
i|a=p>Tb=q>!p|_,_/_/_>->=>=>=>=>_,_/p/q>=>=>=
i|a=p>Tb=q>Ta=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=
i|a=p>Tb=q>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=
i|a=p>Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=
i|a=p>Tb=q>!q a=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=
i|a=p>b=ready1>a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=
i|a=p>b=ready1>!p Tv=heavy2|_,_/_/_>->=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1
i|a=p>b=ready1>!q a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=
i|a=p>a=p2>a=none|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=
i|a=p>a=p2>Ta=none|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=
i|a=p>a=p2>a=none Tb=q2|_,_/_/_>->=>_,_/_/_>=>=>=>=>_,_/_/q2>=
i|a=p>a=p2>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=
i|a=p>a=p2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p>Ta=ready9>Ta=none|_,_/_/_>->_,_/ready9/_>_,_/_/_>=>=>=>=>=>=
i|a=p>Ta=ready9>a=none Tb=ready2|_,_/_/_>->_,_/ready9/_>_,_/_/ready2>=>=>=>=>=>=
i|a=p>Ta=ready9>a=none v=heavy2|_,_/_/_>->_,_/ready9/_>heavy2,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p>Ta=ready9>a=none v=ready3|_,_/_/_>->_,_/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=
i|a=p>Ta=ready9>!p Tv=heavy2|_,_/_/_>->_,_/ready9/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_
i|a=p>host>!p|_,_/_/_>->=>_,_/p/_>=>=>=>=>=>=
i|a=p>host>a=none|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=
i|a=p>host>a=none Tb=q2|_,_/_/_>->=>_,_/_/_>=>=>=>=>_,_/_/q2>=
i|a=p>host>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p>host>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p>v=heavy Tb=q>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=
i|a=p>v=heavy Tb=q>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p>v=heavy Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q
i|a=p>v=heavy Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=
i|a=p>v=heavy Tb=q>host|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=
i|a=p>v=heavy Tb=q>!q a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=
i|a=p Tb=q>v=ready2>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q2>=
i|a=p Tb=q>v=heavy>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=
i|a=p Tb=q>v=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p Tb=q>v=heavy>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q
i|a=p Tb=q>Tv=ready3>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q
i|a=p Tb=q>Tv=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=";

        private const string WithActions = @"i|act>a=p v=heavy Tb=ready1>!p>!heavy>end|_,_/_/_>=>->heavy,ready0/p/_>heavy,heavy/p/_>heavy,heavy/p/ready1>=>=>=>=>=>=
i|act>a=p>!p>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>=
i|a=p Tb=ready1>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=
i|a=p Tb=q>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=
h|act>a=p Tb=ready1>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=
h|a=p>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=
h|a=p v=ready2>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=
i|act>a=p v=ready2>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=
i|act>a=p Tv=ready2>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=
h|a=p Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready2>=>=>=>=>=>=
h|a=p v=heavy>act>host>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=
i|act>a=p Ta=ready9>v=heavy>host>end|_,_/_/_>=>->=>=>heavy,ready0/ready9/_>=>heavy,heavy/ready9/_>=>=>=>=
h|a=p Ta=ready9>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=
i|a=p Tb=ready1>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1
i|a=p Ta=ready9>host>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=
i|act>a=p Tb=q>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=
i|a=p v=ready2>act>!p Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_
i|a=p v=heavy>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=
h|act>a=p>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=
h|act>a=p>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=
h|a=p Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=
h|a=p Tb=ready1>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>ready3,ready3/p/q>=>=>=
i|act>a=p Tb=ready1>host>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=
i|act>a=p Tb=q>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1
i|a=p Tb=q>act>Tb=q>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=
i|a=p v=ready2>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=
i|a=p v=ready2>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=
i|a=p v=heavy>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=
i|a=p v=heavy>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=
i|a=p Tv=ready2>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=
i|a=p Tv=ready2>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1
i|a=p Ta=ready9>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=
i|act>a=p v=heavy>Ta=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=
i|act>a=p Tv=ready2>a=none>end|_,_/_/_>=>->_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=
i|act>a=p Ta=ready9>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=
i|act>a=p Ta=ready9>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=
i|a=p>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=
i|act>a=p>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_
i|act>a=p>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_
i|act>a=p>host>end|_,_/_/_>=>->=>=>_,_/p/_>=>=>=>=>=
i|act>a=p>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=
i|act>a=p>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_
i|act>a=p>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=
i|act>a=p Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready2>=>=>=>=>=>=
i|act>a=p Tb=ready1>!q a=none>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready1>=>=>=>=>=>=
i|act>a=p Tb=ready1>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=
i|act>a=p Tb=ready1>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=
i|act>a=p Tb=q>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=
i|act>a=p Tb=q>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready3,ready3/_/q>=>=>=
i|act>a=p Tb=q>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=
i|act>a=p Tb=q>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=
i|act>a=p Tb=q>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=
i|act>a=p v=ready2>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=
i|act>a=p v=ready2>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=
i|act>a=p v=ready2>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_
i|act>a=p Tv=ready2>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=
i|act>a=p Tv=ready2>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/_/q>=>=>=
i|act>a=p Tv=ready2>host>!p>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/_>=>=>=>=>=>=
i|act>a=p Tv=ready2>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=
i|act>a=p Tv=ready2>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=
i|act>a=p v=ready2>a=none>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>=>=
i|act>a=p v=ready2>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_
i|act>a=p v=ready2>host>end|_,_/_/_>=>->=>=>ready2,ready2/p/_>=>=>=>=>=
i|act>a=p v=heavy>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=
i|act>a=p Tv=ready2>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=
i|act>a=p Tv=ready2>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=
i|act>a=p Ta=ready9>!p>end|_,_/_/_>=>->_,_/p/_>_,_/ready9/_>=>=>=>=>=>=
i|act>a=p Ta=ready9>Ta=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=
i|act>a=p Ta=ready9>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=
i|act>a=p Ta=ready9>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_
i|act>a=p Ta=ready9>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=
i|act>a=p Ta=ready9>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_
i|act>a=p Ta=ready9>!q a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=";

        private const string WithADeferredValueBehind = @"d|a=p Ta=ready9>Tb=q>!p v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/ready9/_>=>=>ready3,ready3/ready9/q>=>=>=
d|a=p Ta=ready9>Tb=q>a=none v=heavy2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q
d|a=p Ta=ready9>Tb=q>a=none v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>ready3,ready3/_/q>=>=>=
d|a=p Ta=ready9>v=heavy Tb=q>!p|_,_/_/_>_,_/ready9/_>=>=>=>heavy,heavy/ready9/_>heavy,heavy/ready9/q>=>=>=
d|a=p Ta=ready9>v=heavy Tb=q>!q a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/q>=>heavy,heavy/_/q>=>=>=>=
d|a=p Ta=ready9>v=heavy Tb=q>a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=
d|a=p Ta=ready9>v=heavy Tb=q>host|_,_/_/_>_,_/ready9/_>=>=>=>heavy,heavy/ready9/_>heavy,heavy/ready9/q>=>=>=
d|a=p Ta=ready9>v=heavy>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>=>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_
d|a=p Tb=ready1>v=ready2>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1
d|a=p Tv=ready2>Tb=ready1>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1
d|a=p Tv=ready2>b=ready1>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1
d|a=p v=heavy>Ta=ready9>!p Tb=ready2|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=
d|a=p v=heavy>Ta=ready9>Ta=none|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=
d|a=p v=heavy>a=none Tb=ready2|_,_/_/_>->heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
d|a=p v=heavy>a=p2>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
d|a=p v=heavy>host>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
d|a=p v=ready2>Tv=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
d|a=p>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>ready3,ready3/_/q2>=
h|a=p Ta=ready9>Tb=q>!p v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/ready9/_>=>=>ready3,ready3/ready9/q>=>=>=
h|a=p Ta=ready9>Tb=q>a=none v=heavy2|_,_/_/_>_,_/ready9/_>=>heavy2,_/_/_>=>=>heavy2,_/_/q>=>=>heavy2,heavy2/_/q
h|a=p Ta=ready9>Tb=q>a=none v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>ready3,ready3/_/q>=>=>=
h|a=p Ta=ready9>v=heavy Tb=q>!p|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>heavy,heavy/ready9/q>=>=>=
h|a=p Ta=ready9>v=heavy Tb=q>!p Tb=ready2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=
h|a=p Ta=ready9>v=heavy Tb=q>!q a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/q>=>heavy,heavy/_/q>=>=>=>=
h|a=p Ta=ready9>v=heavy Tb=q>a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=
h|a=p Ta=ready9>v=heavy Tb=q>host|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>heavy,heavy/ready9/q>=>=>=
h|a=p Tb=ready1>Tv=ready3>a=none Tv=heavy2|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1
h|a=p Tv=ready2>Tv=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
h|a=p v=heavy>Ta=ready9>!p Tv=heavy2|_,_/_/_>->heavy,ready0/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_
h|a=p v=heavy>Ta=ready9>Ta=none|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=
h|a=p v=heavy>a=p2>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
h|a=p v=heavy>b=ready1>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
h|a=p v=heavy>host>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
h|a=p v=ready2>Tb=ready1>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>ready2,ready2/_/q2>=
h|a=p v=ready2>a=none Tb=q2|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=
h|a=p v=ready2>v=ready2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=
h|a=p>v=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_
i|a=p Ta=ready9>Tb=q>a=none v=heavy2|_,_/_/_>_,_/ready9/_>=>heavy2,_/_/_>=>=>heavy2,_/_/q>=>=>heavy2,heavy2/_/q
i|a=p Ta=ready9>v=heavy Tb=q>!p|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>heavy,heavy/ready9/q>=>=>=
i|a=p Ta=ready9>v=heavy Tb=q>!p v=ready3|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>ready3,ready3/ready9/_>=>=>ready3,ready3/ready9/q>=>=>=
i|a=p Ta=ready9>v=heavy Tb=q>!q a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/q>=>heavy,heavy/_/q>=>=>=>=
i|a=p Ta=ready9>v=heavy Tb=q>Ta=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>heavy,heavy/_/q>=>=>=
i|a=p Ta=ready9>v=heavy Tb=q>a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=
i|a=p Ta=ready9>v=heavy Tb=q>a=none Tb=q2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
i|a=p Ta=ready9>v=heavy Tb=q>a=none v=ready3|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>ready3,ready3/_/_>=>=>ready3,ready3/_/q>=>=>=
i|a=p Ta=ready9>v=heavy Tb=q>host|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>heavy,heavy/ready9/q>=>=>=
i|a=p Tb=ready1>Tv=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=
i|a=p Tb=ready1>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>ready3,ready3/_/q2>=
i|a=p Tb=ready1>v=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p Tv=ready2>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>ready3,ready3/_/q2>=
i|a=p Tv=ready2>a=none Tv=heavy2|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p Tv=ready2>a=p2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=
i|a=p Tv=ready2>host>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=
i|a=p Tv=ready2>v=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p Tv=ready2>v=ready2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=
i|a=p v=heavy>Ta=ready9>!p Tb=ready2|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=
i|a=p v=heavy>Ta=ready9>!p Tv=heavy2|_,_/_/_>->heavy,ready0/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_
i|a=p v=heavy>Ta=ready9>a=none Tb=q2|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
i|a=p v=heavy>Ta=ready9>a=none Tb=ready2|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p v=heavy>Ta=ready9>a=none Tv=heavy2|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_
i|a=p v=heavy>Tb=ready1>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p v=heavy>Tv=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_
i|a=p v=heavy>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>ready3,ready3/_/q2>=
i|a=p v=heavy>v=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
i|a=p v=heavy>v=ready2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=
i|a=p v=ready2>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>ready3,ready3/_/q2>=
i|a=p v=ready2>a=p2>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p v=ready2>b=ready1>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>ready2,ready2/_/q2>=
i|a=p v=ready2>host>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_
i|a=p v=ready2>v=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
i|a=p>Tv=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p>v=ready2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=
n|a=p Ta=ready9>Tb=q>!p v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/ready9/_>=>=>ready3,ready3/ready9/q>=>=>=
n|a=p Ta=ready9>Tb=q>a=none v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>ready3,ready3/_/q>=>=>=
n|a=p Ta=ready9>v=heavy Tb=q>!p|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>heavy,heavy/ready9/q>=>=>=
n|a=p Ta=ready9>v=heavy Tb=q>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/q
n|a=p Ta=ready9>v=heavy Tb=q>!q a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/q>=>heavy,heavy/_/q>=>=>=>=
n|a=p Ta=ready9>v=heavy Tb=q>a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=
n|a=p Ta=ready9>v=heavy Tb=q>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
n|a=p Ta=ready9>v=heavy Tb=q>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/q
n|a=p Ta=ready9>v=heavy Tb=q>a=none v=heavy2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy2,_/_/_>=>=>heavy2,_/_/q>=>=>heavy2,heavy2/_/q
n|a=p Ta=ready9>v=heavy Tb=q>host|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>heavy,heavy/ready9/q>=>=>=
n|a=p Ta=ready9>v=heavy>!p Tb=ready2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=
n|a=p Ta=ready9>v=heavy>Ta=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=
n|a=p Ta=ready9>v=heavy>a=none Tb=q2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=";

        private const string WithADeferredValueBehindAndActions = @"h|a=p Ta=ready9>act>Tb=q>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>heavy2,_/_/q>=>=>heavy2,heavy2/_/q
h|a=p Ta=ready9>act>v=heavy>Ta=none>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=
h|a=p Ta=ready9>v=heavy>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,_/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=
h|a=p Ta=ready9>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_
h|a=p Tb=ready1>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
h|a=p Tv=ready2>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
h|a=p v=heavy>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=
h|a=p>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_
h|act>a=p v=heavy>a=none Tb=q2>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
h|act>a=p v=heavy>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_
h|act>a=p v=ready2>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p Ta=ready9>Tb=q>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>heavy2,_/_/q>=>=>heavy2,heavy2/_/q
i|a=p Ta=ready9>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>heavy2,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1
i|a=p Ta=ready9>act>v=heavy>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>heavy,_/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=
i|a=p Ta=ready9>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_
i|a=p Ta=ready9>v=heavy>act>Ta=none>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=
i|a=p Tb=ready1>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=
i|a=p Tb=ready1>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1
i|a=p Tv=ready2>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
i|a=p Tv=ready2>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_
i|a=p v=heavy>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p v=heavy>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1
i|a=p v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p v=heavy>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
i|a=p v=heavy>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|a=p v=ready2>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_
i|a=p v=ready2>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
i|a=p>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|act>a=p Ta=ready9>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
i|act>a=p Ta=ready9>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=
i|act>a=p Ta=ready9>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_
i|act>a=p v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_
i|act>a=p v=heavy>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
i|act>a=p>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=
z|a=p Tbz=q>act>!p>end|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=
z|a=p Tbz=q>v=heavy>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/_>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=";
    }
}
