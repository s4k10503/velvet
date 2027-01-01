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
    /// A row is <c>mode|events|shown</c>. The rows are a sample of the
    /// combinations Velvet shows as React does: each two of the parts that meet in one of those meet in a row.
    /// </remarks>
    [TestFixture]
    internal sealed class DiagSameTreeTests
    {
        private const string Fallback = "-";

        // Enough for an update, the transition behind it and the deferred render that one asks for.
        private const int DrainsPerEvent = 4;

        // Settled one by one behind the events of a row.
        private static readonly string[] s_settles = { "!p", "!heavy", "!q", "!p2", "!q2", "!heavy2", "!p", "!heavy", "!q", "!p2", "!q2", "!heavy2" };

        private static readonly Dictionary<string, VelvetTaskCompletionSource<int>> s_reads = new();
        private static readonly Dictionary<string, StateUpdater<string>> s_set = new();
        private static VelvetTaskCompletionSource<int>? s_action;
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
            EndTheAction();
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
        private static VNode Tree(char how)
            => V.Fragment(children: how == 'w' ? new VNode?[] { V.Component(TheSuspense, key: "s") }
                : how == 'z' ? new VNode?[] { V.Component(Starter, key: "st"), V.Component(TheSuspense, key: "s"), V.Component(ReadsItsState, "z", key: "z") }
                : new VNode?[] { V.Component(Starter, key: "st"), V.Component(TheSuspense, key: "s") });

        [Component(Compiler = false)]
        private static VNode ReadsItsState(string name)
        {
            var (key, setKey) = Hooks.UseState(name == "a" && s_mode == 'm' ? "p" : "none");
            s_set[name] = setKey;
            Read(key);
            return V.Label(text: "/" + key);
        }

        [Component(Compiler = false)]
        private static VNode DefersItsState()
        {
            var (value, setValue) = Hooks.UseState("none");
            s_set["v"] = setValue;
            var deferred = s_mode == 'n' ? Hooks.UseDeferredValue(value) : Hooks.UseDeferredValue(value, "ready0");
            Read(deferred);
            return V.Label(text: value + "," + deferred);
        }

        [Component(Compiler = false)]
        private static VNode DefersItsProp(string value)
        {
            var deferred = Hooks.UseDeferredValue(value, "ready0");
            Read(deferred);
            return V.Label(text: value + "," + deferred);
        }

        // The modes: 'i' as below, 'n' with no initial value for the deferred one, 'm' with a pending read from the mount
        // on, 'h' with a host element around the children, 'd' with a value the parent defers as well.
        [Component(Compiler = false)]
        private static VNode TheSuspense()
        {
            (_, s_host) = Hooks.UseState(0);
            if (s_how == 'w') (_, s_start) = Hooks.UseTransition();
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

        // "a=q" sets a's state, "Ta=q" does in a transition, "!q" settles that read, "host" renders the component of the
        // Suspense, "act" starts an async action and "end" ends it.
        private static void Do(string part)
        {
            switch (part)
            {
                case "act":
                    s_action = new VelvetTaskCompletionSource<int>();
                    s_start.Invoke(async () => { await s_action.Task; });
                    return;
                case "end":
                    EndTheAction();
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
            void Go() { foreach (var n in assigned[0]) if (s_set.TryGetValue(n.ToString(), out var set)) set.Invoke(assigned[1]); }
            if (inTransition) s_start.Invoke(Go);
            else Go();
        }

        private static void EndTheAction()
        {
            s_action?.TrySetResult(1);
            s_action = null;
        }

        private static char s_how;
        private static string ShownAfterEach(char mode, string events)
        {
            s_reads.Clear();
            s_set.Clear();
            s_mode = mode;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(Tree, s_how));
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

        [TestCase("si"), TestCase("sh"), TestCase("sd"), TestCase("zi"), TestCase("wi")]
        public void Cells(string kind)
        {
            var different = new List<string>();
            var count = 0;
            foreach (var line in Rows.Split('\n').Select(l => l.Trim('\r')))
            {
                var parts = line.Split('|');
                if (parts[0] != kind) continue;
                count++;
                s_how = kind[0];
                string actual;
                try { actual = ShownAfterEach(kind[1], parts[1]); }
                catch (Exception thrown) { actual = thrown.GetType().Name + " " + thrown.Message; EndTheAction(); }
                if (actual != parts[2]) different.Add(parts[1] + "\n   R " + parts[2] + "\n   V " + actual);
            }
            Assert.That(different, Is.Empty, different.Count + " of " + count + " differ\n" + string.Join("\n", different));
        }

        private const string Rows = @"si|act>a=p>!p>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>!p>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>!p>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Ta=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Ta=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Ta=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p>a=none v=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p>host>end|_,_/_/_>=>->=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>host>end|_,_/_/_>=>->=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>host>end|_,_/_/_>=>->=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p>!q a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>!q a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>!q a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>v=heavy>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>v=heavy>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>v=heavy>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|act>a=p>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>Ta=none>end|_,_/_/_/_>=>-/_>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>host>end|_,_/_/_/_>=>-/_>=>=>-/ready1>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|act>a=p>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=ready1>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=q>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=q>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=q>Ta=none>end|_,_/_/_/_>=>-/_>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=q>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=q>host>end|_,_/_/_/_>=>-/_>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=q>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|act>a=p>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|act>a=p>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|act>a=p>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|act>a=p>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p>Tbz=q>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p>host>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>host>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>host>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>host>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>host>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>host>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p>host>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>host>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p>host>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p>host>host>end|_,_/_/_>=>->=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>host>host>end|_,_/_/_>=>->=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>host>host>end|_,_/_/_>=>->=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p>host>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>!p>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>!p>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>!p>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>!p>end|_,_/_/_/_>=>-/_>_,_/p/_/_>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>a=none>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>a=none>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>a=none>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>a=none>end|_,_/_/_/_>=>-/_>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Ta=none>end|_,_/_/_>=>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Ta=none>end|_,_/_/_>=>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Ta=none>end|_,_/_/_>=>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Ta=none>end|_,_/_/_/_>=>-/_>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>=>-/_>heavy2,ready0/_/_/_>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>=>-/_>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>end|_,_/_/_>=>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>end|_,_/_/_>=>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>end|_,_/_/_>=>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>end|_,_/_/_/_>=>-/_>=>-/ready1>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>!p v=ready3>end|_,_/_/_/_>=>-/_>ready3,ready3/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>!q a=none>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>!q a=none>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>!q a=none>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>!q a=none>end|_,_/_/_/_>=>-/_>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>!p>end|_,_/_/_>=>->=>heavy,ready0/p/_>heavy,ready0/p/ready1>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>!p>end|_,_/_/_>=>->=>heavy,ready0/p/_>heavy,ready0/p/ready1>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>!p>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>!p>end|_,_/_/_/_>=>-/_>=>heavy,ready0/p/_/_>heavy,ready0/p/ready1/ready1>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>a=none>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>Ta=none>end|_,_/_/_/_>=>-/_>=>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>host>end|_,_/_/_/_>=>-/_>=>=>-/ready1>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/p/_>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/p/_>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/p/_/_>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/p/_>=>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/p/_>=>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/p/_/_>=>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>v=heavy>!q a=none>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>Ta=none>end|_,_/_/_/_>=>-/_>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>host>end|_,_/_/_/_>=>-/_>=>=>-/ready1>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tv=ready3>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>Ta=none>end|_,_/_/_/_>=>-/_>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>host>end|_,_/_/_/_>=>-/_>=>=>-/ready1>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=ready1>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>Ta=none>end|_,_/_/_/_>=>-/_>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>host>end|_,_/_/_/_>=>-/_>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|act>a=p Tb=ready1>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>Tbz=q>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>Ta=none>end|_,_/_/_/_>=>-/_>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>host>end|_,_/_/_/_>=>-/_>=>=>-/ready1>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=ready1>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=ready1>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=ready1>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=ready1>host>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>!p>end|_,_/_/_>=>->_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>!p>end|_,_/_/_>=>->_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>!p>end|_,_/_/_>=>->_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>!p>end|_,_/_/_/_>=>-/_>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>a=none>end|_,_/_/_/_>=>-/_>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Ta=none>end|_,_/_/_/_>=>-/_>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=q>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=q>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=q>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=q>a=none v=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>a=none v=heavy2>end|_,_/_/_/_>=>-/_>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>a=none v=ready3>end|_,_/_/_/_>=>-/_>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>host>end|_,_/_/_>=>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>end|_,_/_/_>=>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>end|_,_/_/_>=>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>end|_,_/_/_/_>=>-/_>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>!p v=ready3>end|_,_/_/_/_>=>-/_>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|act>a=p Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|act>a=p Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>!q a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>!q a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>!q a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>!q a=none>end|_,_/_/_/_>=>-/_>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>!p>end|_,_/_/_>=>->=>heavy,ready0/p/_>=>=>heavy,heavy/p/_>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>!p>end|_,_/_/_>=>->=>heavy,ready0/p/_>=>=>heavy,heavy/p/_>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>!p>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>!p>end|_,_/_/_/_>=>-/_>=>heavy,ready0/p/_/_>=>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>a=none>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>Ta=none>end|_,_/_/_/_>=>-/_>=>=>=>heavy,ready0/_/_/_>=>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>=>heavy,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>host>end|_,_/_/_/_>=>-/_>=>=>=>heavy,ready0/p/_/_>=>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/p/_>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/p/_>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/p/_/_>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/p/_>=>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/p/_>=>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/p/_/_>=>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>v=heavy>!q a=none>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>Ta=none>end|_,_/_/_/_>=>-/_>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>host>end|_,_/_/_/_>=>-/_>=>=>=>_,_/p/_/_>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tv=ready3>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>Ta=none>end|_,_/_/_/_>=>-/_>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>host>end|_,_/_/_/_>=>-/_>=>=>-/ready1>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=ready1>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>Ta=none>end|_,_/_/_/_>=>-/_>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>host>end|_,_/_/_/_>=>-/_>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>Tbz=q>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>host>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>host>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>Ta=none>end|_,_/_/_/_>=>-/_>=>=>=>_,_/p/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tb=q>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=q>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=q>host>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tb=q>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tb=q>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>host>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>host>end|_,_/_/_/_>=>-/_>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tb=q>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|act>a=p Tb=q>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|act>a=p Tb=q>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|act>a=p Tb=q>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tb=q>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tb=q>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tbz=q>host>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>!p>end|_,_/_/_>=>->ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>!p>end|_,_/_/_>=>->ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>!p>end|_,_/_/_>=>->ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>a=none>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>a=none>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>a=none>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Ta=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Ta=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Ta=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>a=none Tb=q2>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=ready2>a=none Tb=q2>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=ready2>a=none Tb=q2>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=ready2>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=ready2>a=none Tb=ready2>end|_,_/_/_>=>->ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>a=none Tb=ready2>end|_,_/_/_>=>->ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>a=none Tb=ready2>end|_,_/_/_>=>->ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>a=none v=heavy2>end|_,_/_/_>=>->ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=ready2>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>a=none Tv=heavy2>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>a=none Tv=heavy2>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>a=none Tv=heavy2>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=ready2>host>end|_,_/_/_>=>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>end|_,_/_/_>=>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>end|_,_/_/_>=>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>!p Tb=ready2>end|_,_/_/_>=>->ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>!p Tb=ready2>end|_,_/_/_>=>->ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>!p Tb=ready2>end|_,_/_/_>=>->ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>!p Tv=heavy2>end|_,_/_/_>=>->ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=ready2>!p Tv=heavy2>end|_,_/_/_>=>->ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=ready2>!p Tv=heavy2>end|_,_/_/_>=>->ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p v=ready2>!q a=none>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>!q a=none>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>!q a=none>end|_,_/_/_>=>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=ready2>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p v=ready2>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/p/_/_>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p v=ready2>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>!p>end|_,_/_/_/_>=>-/_>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>a=none>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>ready2,ready2/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>Ta=none>end|_,_/_/_/_>=>-/_>=>=>ready2,ready2/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>ready2,ready0/_/_>ready2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>heavy2,ready0/_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/_/ready1>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>ready3,ready3/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_/ready1>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>host>end|_,_/_/_/_>=>-/_>=>=>-/ready1>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>ready3,ready3/p/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/_/ready1>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=ready1>!q a=none>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>ready2,ready2/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>!p>end|_,_/_/_/_>=>-/_>=>ready2,ready2/p/_/_>=>=>=>ready2,ready2/p/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>a=none>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>=>=>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>Ta=none>end|_,_/_/_/_>=>-/_>=>=>=>ready2,ready2/_/_/_>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>ready2,ready0/_/_>=>=>=>ready2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>host>end|_,_/_/_/_>=>-/_>=>=>=>ready2,ready2/p/_/_>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
si|act>a=p v=ready2>Tb=q>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>Tb=q>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>Tb=q>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>Tbz=q>!q a=none>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>=>=>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>host>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>!p>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>host>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>host>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>host>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>a=none Tb=q2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=ready2>host>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=ready2>host>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>a=none Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>host>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>host>a=none v=heavy2>end|_,_/_/_>=>->=>ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=ready2>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=ready2>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=ready2>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=ready2>host>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>host>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>!p Tb=ready2>end|_,_/_/_>=>->=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=ready2>host>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>ready2,ready2/p/_/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=ready2>host>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=ready2>host>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=ready2>host>!p Tv=heavy2>end|_,_/_/_>=>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p v=ready2>host>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=ready2>host>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=ready2>host>!q a=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>!p>end|_,_/_/_>=>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>!p>end|_,_/_/_>=>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>!p>end|_,_/_/_>=>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>a=none>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>a=none>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>a=none>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Ta=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Ta=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Ta=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>a=none Tb=q2>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=heavy>a=none Tb=q2>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=heavy>a=none Tb=q2>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=heavy>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>a=none v=heavy2>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=heavy>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=heavy>host>end|_,_/_/_>=>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>end|_,_/_/_>=>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>end|_,_/_/_>=>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p v=heavy>!q a=none>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>!q a=none>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>!q a=none>end|_,_/_/_>=>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=heavy>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p v=heavy>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>!p>end|_,_/_/_>=>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>!p>end|_,_/_/_>=>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>!p>end|_,_/_/_>=>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>=>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p v=heavy>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>!p>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>!p>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>!p>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>!p>end|_,_/_/_/_>=>-/_>=>=>heavy,ready0/p/_/ready1>=>heavy,heavy/p/_/ready1>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>a=none>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/_/ready1>=>heavy,heavy/_/_/ready1>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>Ta=none>end|_,_/_/_/_>=>-/_>=>=>heavy,ready0/_/_/ready1>=>heavy,heavy/_/_/ready1>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>heavy2,ready0/_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/_/ready1>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>ready3,ready3/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/_/ready1>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>host>end|_,_/_/_/_>=>-/_>=>=>-/ready1>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>ready3,ready3/p/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>=>heavy2,ready0/p/_/ready1>=>=>=>=>=>heavy2,heavy2/p/_/ready1>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=ready1>!q a=none>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/_/ready1>=>heavy,heavy/_/_/ready1>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>!p>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>!p>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>!p>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>!p>end|_,_/_/_/_>=>-/_>=>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>a=none>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>Ta=none>end|_,_/_/_/_>=>-/_>=>=>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>=>heavy,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>host>end|_,_/_/_/_>=>-/_>=>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>=>=>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
si|act>a=p v=heavy>Tb=q>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>Tb=q>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>Tb=q>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>Tbz=q>!q a=none>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>host>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>!p>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>host>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>host>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>host>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p v=heavy>host>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p v=heavy>host>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>host>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=heavy>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p v=heavy>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p v=heavy>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p v=heavy>host>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>host>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p v=heavy>host>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p v=heavy>host>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p v=heavy>host>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p v=heavy>host>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p v=heavy>host>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p v=heavy>host>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p v=heavy>host>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>!p>end|_,_/_/_>=>->_,_/p/_>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>!p>end|_,_/_/_>=>->_,_/p/_>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>!p>end|_,_/_/_>=>->_,_/p/_>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>a=none>end|_,_/_/_>=>->_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>a=none>end|_,_/_/_>=>->_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>a=none>end|_,_/_/_>=>->_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Ta=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Ta=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Ta=none>end|_,_/_/_>=>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>a=none v=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>end|_,_/_/_>=>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>end|_,_/_/_>=>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>end|_,_/_/_>=>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>_,_/p/_/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>!q a=none>end|_,_/_/_>=>->_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>!q a=none>end|_,_/_/_>=>->_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>!q a=none>end|_,_/_/_>=>->_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>!p>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>!p>end|_,_/_/_>=>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>=>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>host>end|_,_/_/_>=>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>=>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>v=heavy>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>host>end|_,_/_/_>=>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>Ta=none>end|_,_/_/_/_>=>-/_>=>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>host>end|_,_/_/_/_>=>-/_>=>=>-/ready1>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=ready1>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>ready2,ready2/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>Ta=none>end|_,_/_/_/_>=>-/_>=>=>=>_,_/_/_/_>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>host>end|_,_/_/_/_>=>-/_>=>=>=>_,_/p/_/_>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|act>a=p Tv=ready2>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>Tbz=q>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>ready2,ready2/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>!p>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>!p>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>!p>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>Ta=none>end|_,_/_/_>=>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>host>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>host>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>host>end|_,_/_/_>=>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Tv=ready2>host>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|act>a=p Tv=ready2>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Tv=ready2>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Tv=ready2>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>!p>end|_,_/_/_>=>->_,_/p/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>!p>end|_,_/_/_>=>->_,_/p/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>!p>end|_,_/_/_>=>->_,_/p/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Ta=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Ta=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Ta=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>a=none Tb=q2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>a=none Tb=ready2>end|_,_/_/_>=>->_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>a=none v=heavy2>end|_,_/_/_>=>->heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>a=none v=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>a=none v=ready3>end|_,_/_/_>=>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>a=none Tv=heavy2>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>end|_,_/_/_>=>->=>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>end|_,_/_/_>=>->=>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>end|_,_/_/_>=>->=>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>!p Tb=ready2>end|_,_/_/_>=>->_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>_,_/p/_/_>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>!p v=ready3>end|_,_/_/_>=>->ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>!p Tv=heavy2>end|_,_/_/_>=>->_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>!q a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>!q a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>!q a=none>end|_,_/_/_>=>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>!p>end|_,_/_/_>=>->=>heavy,ready0/p/_>heavy,ready0/ready9/_>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>!p>end|_,_/_/_>=>->=>heavy,ready0/p/_>heavy,ready0/ready9/_>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>!p>end|_,_/_/_>=>->=>=>heavy,ready0/ready9/_>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>Ta=none>end|_,_/_/_>=>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>a=none Tb=q2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>a=none Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>a=none v=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>a=none Tv=heavy2>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>host>end|_,_/_/_>=>->=>=>heavy,ready0/ready9/_>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>host>end|_,_/_/_>=>->=>=>heavy,ready0/ready9/_>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>host>end|_,_/_/_>=>->=>=>heavy,ready0/ready9/_>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/p/_>heavy,ready0/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>heavy,ready0/p/_>heavy,ready0/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>!p Tb=ready2>end|_,_/_/_>=>->=>=>heavy,ready0/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>heavy,ready0/p/_/_>heavy,ready0/ready9/ready2/ready2>=>heavy,heavy/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/ready9/_>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/ready9/_>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>!p Tv=heavy2>end|_,_/_/_>=>->=>=>heavy2,ready0/ready9/_>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>v=heavy>!q a=none>end|_,_/_/_>=>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>!p>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>Ta=none>end|_,_/_/_>=>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>host>end|_,_/_/_>=>->=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>host>end|_,_/_/_>=>->=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>host>end|_,_/_/_>=>->=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>ready3,ready3/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>ready3,ready3/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tv=ready3>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>Ta=none>end|_,_/_/_/_>=>-/_>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>host>end|_,_/_/_>=>->=>=>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>host>end|_,_/_/_>=>->=>=>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>host>end|_,_/_/_>=>->=>=>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>host>end|_,_/_/_/_>=>-/_>=>=>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>ready3,ready3/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1/ready1>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=ready1>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=ready1>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>!p>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>!p>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>Ta=none>end|_,_/_/_>=>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>Ta=none>end|_,_/_/_/_>=>-/_>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>=>-/_>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>a=none v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>host>end|_,_/_/_>=>->=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>host>end|_,_/_/_/_>=>-/_>=>=>=>_,_/p/_/_>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>=>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>!p v=ready3>end|_,_/_/_/_>=>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/ready9/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/ready9/q/q>=>=>=>=>=>=
si|act>a=p Ta=ready9>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>Tb=q>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>Tbz=q>!q a=none>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>!p>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>Ta=none>end|_,_/_/_>=>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>a=none Tb=q2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>host>a=none Tbz=q2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>a=none Tb=ready2>end|_,_/_/_>=>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>host>a=none Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>a=none v=heavy2>end|_,_/_/_>=>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>a=none v=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>a=none v=ready3>end|_,_/_/_>=>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>a=none Tv=heavy2>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>host>end|_,_/_/_>=>->=>=>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>host>end|_,_/_/_>=>->=>=>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>host>end|_,_/_/_>=>->=>=>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>!p Tb=ready2>end|_,_/_/_>=>->=>_,_/p/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|act>a=p Ta=ready9>host>!p Tbz=ready2>end|_,_/_/_/_>=>-/_>=>_,_/p/_/_>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>!p v=ready3>end|_,_/_/_>=>->=>ready3,ready3/p/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>!p Tv=heavy2>end|_,_/_/_>=>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|act>a=p Ta=ready9>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|act>a=p Ta=ready9>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|act>a=p Ta=ready9>host>!q a=none>end|_,_/_/_>=>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>!p>end|_,_/_/_>->=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>!p>end|_,_/_/_>->=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>!p>end|_,_/_/_>->=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>a=none>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>a=none>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>a=none>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Ta=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Ta=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Ta=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>a=none Tb=q2>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p>act>a=none Tb=q2>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p>act>a=none Tb=q2>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p>act>a=none Tb=ready2>end|_,_/_/_>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>a=none Tb=ready2>end|_,_/_/_>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>a=none Tb=ready2>end|_,_/_/_>->=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>a=none v=heavy2>end|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>act>a=none v=heavy2>end|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>act>a=none v=heavy2>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>a=none Tv=heavy2>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>act>a=none Tv=heavy2>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>act>a=none Tv=heavy2>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>act>host>end|_,_/_/_>->=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>host>end|_,_/_/_>->=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>host>end|_,_/_/_>->=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>!p Tb=ready2>end|_,_/_/_>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>!p Tb=ready2>end|_,_/_/_>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>!p Tb=ready2>end|_,_/_/_>->=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>!p Tv=heavy2>end|_,_/_/_>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p>act>!p Tv=heavy2>end|_,_/_/_>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p>act>!p Tv=heavy2>end|_,_/_/_>->=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p>act>!q a=none>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>!q a=none>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>!q a=none>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p>act>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tv=ready3>!p>end|_,_/_/_>->=>=>_,_/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>!p>end|_,_/_/_>->=>=>_,_/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>!p>end|_,_/_/_>->=>=>_,_/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p>act>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=ready1>!p>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>!p>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>!p>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>!p>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>Ta=none>end|_,_/_/_/_>-/_>=>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>host>end|_,_/_/_/_>-/_>=>=>=>-/ready1>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=ready1>!q a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=q>!p>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=q>!p>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=q>!p>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=q>!p>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=q>a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=q>a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=q>a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=q>a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=q>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>act>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p>act>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=q>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p>act>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=q>host>end|_,_/_/_/_>-/_>=>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=q>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p>act>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>act>Tbz=q>!q a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p>act>host>!p>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>host>!p>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>host>!p>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>host>a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>host>a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>host>a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>host>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>host>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>host>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>act>host>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>host>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>act>host>host>end|_,_/_/_>->=>=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>host>host>end|_,_/_/_>->=>=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>host>host>end|_,_/_/_>->=>=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>act>host>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p>act>host>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act>host>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>act>host>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>!p>end|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>!p>end|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>!p>end|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>!p>end|_,_/_/_/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>a=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>a=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>a=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>a=none>end|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Ta=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>end|_,_/_/_>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>end|_,_/_/_>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>end|_,_/_/_>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>end|_,_/_/_/_>-/ready1>=>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>_,_/p/ready1/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>!p v=ready3>end|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>!q a=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>!q a=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>!q a=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>!q a=none>end|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>!p>end|_,_/_/_/_>-/ready1>=>=>=>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>a=none>end|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>Ta=none>end|_,_/_/_/_>-/ready1>=>=>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>host>end|_,_/_/_/_>-/ready1>=>=>=>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>!p v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>=>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>v=heavy>!q a=none>end|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>!p>end|_,_/_/_>->=>=>_,_/p/ready1>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>!p>end|_,_/_/_>->=>=>_,_/p/ready1>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>!p>end|_,_/_/_>->=>=>_,_/p/ready1>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>!p>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>Ta=none>end|_,_/_/_/_>-/ready1>=>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>host>end|_,_/_/_/_>-/ready1>=>=>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>!p v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tv=ready3>!q a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>!p>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>Ta=none>end|_,_/_/_/_>-/ready1>=>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>host>end|_,_/_/_/_>-/ready1>=>=>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=ready1>!q a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>!p>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>Ta=none>end|_,_/_/_/_>-/ready1>=>=>=>=>_,_/_/ready1/ready1>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>heavy2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy2,ready0/_/ready1/ready1>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>host>end|_,_/_/_/_>-/ready1>=>=>=>=>_,_/p/ready1/ready1>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>!p v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=ready1>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>Tbz=q>!q a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>!p>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>Ta=none>end|_,_/_/_/_>-/ready1>=>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>host>end|_,_/_/_/_>-/ready1>=>=>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>!p v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>act>host>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act>host>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>act>host>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>act>host>!q a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>!p>end|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>a=none>end|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Ta=none>end|_,_/_/_/_>-/_>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>a=none v=heavy2>end|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>a=none v=ready3>end|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>end|_,_/_/_/_>-/_>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>!p v=ready3>end|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>!q a=none>end|_,_/_/_/_>-/_>=>_,_/_/_/_>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>!p>end|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/_>=>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>a=none>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>heavy,ready0/_/_/_>=>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>host>end|_,_/_/_/_>-/_>=>=>=>=>heavy,ready0/p/_/_>=>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/_>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/_>=>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>v=heavy>!q a=none>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/q/q>=>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>!p>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>!p>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>!p>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>!p>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>host>end|_,_/_/_/_>-/_>=>=>=>=>_,_/p/_/_>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>_,_/_/q>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>_,_/_/q>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tv=ready3>!q a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>!p>end|_,_/_/_>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>!p>end|_,_/_/_>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>!p>end|_,_/_/_>->=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>!p>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>Ta=none>end|_,_/_/_/_>-/_>=>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>host>end|_,_/_/_/_>-/_>=>=>=>-/ready1>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=ready1>!q a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>!p>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>host>end|_,_/_/_/_>-/_>=>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>Tbz=q>!q a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>host>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>!p>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>host>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>host>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>_,_/p/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>host>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>host>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>host>end|_,_/_/_/_>-/_>=>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>host>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=q>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=q>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=q>act>host>!q a=none>end|_,_/_/_>->=>=>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>act>host>!q a=none>end|_,_/_/_>->=>=>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>act>host>!q a=none>end|_,_/_/_>->=>=>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>act>host>!q a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>!p>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>!p>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>!p>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Ta=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Ta=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Ta=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>a=none Tb=q2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>act>a=none Tb=q2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>act>a=none Tb=q2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>act>a=none Tb=ready2>end|_,_/_/_>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>a=none Tb=ready2>end|_,_/_/_>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>a=none Tb=ready2>end|_,_/_/_>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>a=none v=heavy2>end|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>a=none v=heavy2>end|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>a=none v=heavy2>end|_,_/_/_>->=>ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>a=none Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>a=none Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>a=none Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>act>host>end|_,_/_/_>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>end|_,_/_/_>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>end|_,_/_/_>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>!p Tb=ready2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>!p Tb=ready2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>!p Tb=ready2>end|_,_/_/_>->=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>!p Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=ready2>act>!p Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=ready2>act>!p Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=ready2>act>!q a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>!q a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>!q a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>act>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=ready2>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=ready2>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>!p>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>Ta=none>end|_,_/_/_/_>-/_>=>=>=>ready2,ready2/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/_>ready2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>heavy2,ready0/_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/_/ready1>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>ready3,ready3/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_/ready1>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>host>end|_,_/_/_/_>-/_>=>=>=>-/ready1>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>ready3,ready3/p/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/_/ready1>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=ready1>!q a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>!p>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>=>=>ready2,ready2/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>ready2,ready2/_/_/_>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/_>=>=>=>ready2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>host>end|_,_/_/_/_>-/_>=>=>=>=>ready2,ready2/p/_/_>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
si|a=p v=ready2>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>Tbz=q>!q a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>host>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>host>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>host>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>act>host>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>host>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>act>host>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>act>host>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=ready2>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=ready2>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=ready2>act>host>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>act>host>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>act>host>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>a=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>a=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>a=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Ta=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Ta=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Ta=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>act>host>end|_,_/_/_>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>end|_,_/_/_>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>end|_,_/_/_>->=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=heavy>act>!q a=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>!q a=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>!q a=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>act>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=heavy>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>!p>end|_,_/_/_>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>!p>end|_,_/_/_>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>!p>end|_,_/_/_>->=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=heavy>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>!p>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>!p>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>!p>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>!p>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready1>=>heavy,heavy/p/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>a=none>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/_/ready1>=>heavy,heavy/_/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>Ta=none>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/_/_/ready1>=>heavy,heavy/_/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>heavy2,ready0/_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/_/ready1>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>ready3,ready3/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/_/ready1>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>host>end|_,_/_/_/_>-/_>=>=>=>-/ready1>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>ready3,ready3/p/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>=>heavy2,ready0/p/_/ready1>=>=>=>=>=>heavy2,heavy2/p/_/ready1>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=ready1>!q a=none>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/_/ready1>=>heavy,heavy/_/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>!p>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>!p>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>!p>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>!p>end|_,_/_/_/_>-/_>=>=>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>a=none>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>heavy,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>host>end|_,_/_/_/_>-/_>=>=>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>=>=>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
si|a=p v=heavy>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>Tbz=q>!q a=none>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>host>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>host>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>host>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>act>host>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>host>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>act>host>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>act>host>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=heavy>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=heavy>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=heavy>act>host>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act>host>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>act>host>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>!p>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>!p>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>!p>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Ta=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Ta=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Ta=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>a=none Tb=q2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>a=none Tb=q2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>a=none Tb=q2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>a=none Tb=ready2>end|_,_/_/_>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>a=none Tb=ready2>end|_,_/_/_>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>a=none Tb=ready2>end|_,_/_/_>->=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>a=none v=heavy2>end|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>a=none v=heavy2>end|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>a=none v=heavy2>end|_,_/_/_>->=>ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>a=none v=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>a=none Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>a=none Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>a=none Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>end|_,_/_/_>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>end|_,_/_/_>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>end|_,_/_/_>->=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>!p Tb=ready2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>!p Tb=ready2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>!p Tb=ready2>end|_,_/_/_>->=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>!p v=ready3>end|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>!p Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>!p Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>!p Tv=heavy2>end|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>!q a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>!q a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>!q a=none>end|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>v=heavy>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tv=ready3>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>!p>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>Ta=none>end|_,_/_/_/_>-/_>=>=>=>ready2,ready2/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/_>ready2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>heavy2,ready0/_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/_/ready1>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>ready3,ready3/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_/ready1>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>host>end|_,_/_/_/_>-/_>=>=>=>-/ready1>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>ready3,ready3/p/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/_/ready1>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=ready1>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=ready1>!q a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>!p>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>=>=>ready2,ready2/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>ready2,ready2/_/_/_>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/_>=>=>=>ready2,ready0/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>host>end|_,_/_/_/_>-/_>=>=>=>=>ready2,ready2/p/_/_>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
si|a=p Tv=ready2>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>Tb=q>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>Tbz=q>!q a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>host>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>host>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>act>host>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p Tv=ready2>act>host>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>act>host>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>act>host>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>a=none>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>a=none>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>a=none>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>!q a=none>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>!q a=none>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>!q a=none>end|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>!p>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>!p>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>a=none>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>a=none>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>Ta=none>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>Ta=none>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>v=heavy>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>=>heavy,_/ready9/_/_>heavy,_/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy,_/_/_>heavy,_/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy,_/_/_>heavy,_/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>v=heavy>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>heavy,_/ready9/_/_>heavy,_/_/_/_>heavy,_/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>host>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>host>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>heavy,_/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>heavy,_/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>v=heavy>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>heavy,_/ready9/_/_>=>heavy,_/ready9/ready2/ready2>=>heavy,heavy/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>=>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>v=heavy>!q a=none>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>v=heavy>!q a=none>end|_,_/_/_>_,_/ready9/_>=>heavy,_/ready9/_>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>v=heavy>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tv=ready3>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tv=ready3>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>host>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>host>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>host>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>ready3,ready3/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tv=ready3>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>ready3,ready3/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tv=ready3>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tv=ready3>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tv=ready3>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>!p>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>a=none>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>Ta=none>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>heavy2,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>heavy2,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>a=none v=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>heavy2,_/_/_/_>heavy2,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>a=none v=ready3>end|_,_/_/_/_>_,_/ready9/_/_>=>=>ready3,ready3/_/_/_>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>a=none Tv=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>host>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>host>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>host>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>host>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>!p v=ready3>end|_,_/_/_/_>_,_/ready9/_/_>=>=>ready3,ready3/ready9/_/_>ready3,ready3/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>!p Tv=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1/ready1>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=ready1>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=ready1>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=ready1>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=ready1>!q a=none>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>!p>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>=>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>a=none>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>Ta=none>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>heavy2,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>heavy2,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>a=none v=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>heavy2,_/_/_/_>=>=>=>heavy2,_/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>a=none v=ready3>end|_,_/_/_/_>_,_/ready9/_/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>a=none Tv=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>host>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>=>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>!p v=ready3>end|_,_/_/_/_>_,_/ready9/_/_>=>=>ready3,ready3/ready9/_/_>=>=>=>ready3,ready3/ready9/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>!p Tv=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/q/q>=>=>=>=>=>=
si|a=p Ta=ready9>act>Tb=q>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>Tb=q>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>Tb=q>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>Tbz=q>!q a=none>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>host>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>host>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>act>host>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|a=p Ta=ready9>act>host>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>act>host>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>act>host>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p>v=heavy>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p>Tv=ready3>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tv=ready3>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>ready3,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tv=ready3>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>ready3,ready3/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>!p>end|_,_/_/_/_>-/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>a=none>end|_,_/_/_/_>-/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>Ta=none>end|_,_/_/_/_>-/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>-/ready1>=>_,_/_/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>a=none v=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>a=none v=ready3>end|_,_/_/_/_>-/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>host>end|_,_/_/_/_>-/_>-/ready1>=>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>-/ready1>=>_,_/p/ready1/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>!p v=ready3>end|_,_/_/_/_>-/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>act>!q a=none>end|_,_/_/_/_>-/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>act>!p>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>act>a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>act>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>Tbz=q>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p>Tbz=q>act>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>act>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p>Tbz=q>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>act>host>end|_,_/_/_/_>-/_>=>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>act>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p>Tbz=q>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>act>!q a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>host>act>!p>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>host>act>!p>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>host>act>!p>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>host>act>a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>host>act>a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>host>act>a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>host>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>host>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>host>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>host>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>host>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p>host>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>host>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>host>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/_>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>host>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p>host>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>host>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p>host>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>!p>end|_,_/_/_/_>-/ready1>=>=>=>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>a=none>end|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>Ta=none>end|_,_/_/_/_>-/ready1>=>=>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>host>end|_,_/_/_/_>-/ready1>=>=>=>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>!p v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>=>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>act>!q a=none>end|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>!p>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>a=none>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>Ta=none>end|_,_/_/_/_>-/ready1>=>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>ready3,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>host>end|_,_/_/_/_>-/ready1>=>=>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>!p v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>act>!q a=none>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>!p>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>Ta=none>end|_,_/_/_/_>-/ready1>=>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>host>end|_,_/_/_/_>-/ready1>=>=>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>!p v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>act>!q a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>!p>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>Ta=none>end|_,_/_/_/_>-/ready1>=>=>=>=>_,_/_/ready1/ready1>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy2,ready0/_/ready1/ready1>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>host>end|_,_/_/_/_>-/ready1>=>=>=>=>_,_/p/ready1/ready1>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>!p v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>act>!q a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>!p>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>Ta=none>end|_,_/_/_/_>-/ready1>=>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>a=none Tbz=q2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>a=none Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>a=none v=heavy2>end|_,_/_/_/_>-/ready1>=>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>a=none v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>a=none Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>host>end|_,_/_/_/_>-/ready1>=>=>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>!p Tbz=ready2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>!p v=ready3>end|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>!p Tv=heavy2>end|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=ready1>host>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>host>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=ready1>host>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>act>!q a=none>end|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>!p>end|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/_>=>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>a=none>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>=>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>heavy,ready0/_/_/_>=>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>=>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready0/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>host>end|_,_/_/_/_>-/_>=>=>=>=>heavy,ready0/p/_/_>=>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/_>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready0/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=q>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>act>!q a=none>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/q/q>=>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>!p>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>!p>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>!p>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>!p>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>host>end|_,_/_/_/_>-/_>=>=>=>=>_,_/p/_/_>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=q>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>act>!q a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>!p>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>!p>end|_,_/_/_/_>-/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>a=none>end|_,_/_/_/_>-/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>Ta=none>end|_,_/_/_/_>-/_>-/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>-/ready1>=>_,_/_/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>a=none v=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>a=none v=ready3>end|_,_/_/_/_>-/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>host>end|_,_/_/_/_>-/_>-/ready1>=>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>_,_/p/ready1>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>-/ready1>=>_,_/p/ready1/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>!p v=ready3>end|_,_/_/_/_>-/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tb=q>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>act>!q a=none>end|_,_/_/_/_>-/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>!p>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>host>end|_,_/_/_/_>-/_>=>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=q>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>act>!q a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>host>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>host>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>host>act>!p>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>!p>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>host>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>host>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>host>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>host>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>host>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>host>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>_,_/p/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Tb=q>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Tb=q>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tb=q>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>host>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>host>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>host>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tb=q>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tb=q>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Tb=q>host>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>host>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>host>act>host>end|_,_/_/_>->=>=>=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>host>end|_,_/_/_/_>-/_>=>=>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>host>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>host>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>host>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tb=q>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tb=q>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tb=q>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
si|a=p Tb=q>host>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=q>host>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tb=q>host>act>!q a=none>end|_,_/_/_>->=>=>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>act>!q a=none>end|_,_/_/_/_>-/_>=>=>_,_/_/_/_>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=ready2>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>Tv=ready3>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tv=ready3>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>ready3,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tv=ready3>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>ready3,ready3/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=ready2>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>!p>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>a=none>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>Ta=none>end|_,_/_/_/_>-/_>-/ready1>=>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/_/ready1/ready1>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>a=none v=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>a=none v=ready3>end|_,_/_/_/_>-/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>host>end|_,_/_/_/_>-/_>-/ready1>=>=>=>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/p/ready1/ready1>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>!p v=ready3>end|_,_/_/_/_>-/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p v=ready2>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>act>!q a=none>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>!p>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>=>=>ready2,ready2/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>ready2,ready2/_/_/_>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>host>end|_,_/_/_/_>-/_>=>=>=>=>ready2,ready2/p/_/_>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
si|a=p v=ready2>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>act>!q a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>host>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>host>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>host>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>host>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>host>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>host>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>host>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>host>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>host>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p v=ready2>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p v=ready2>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>host>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=ready2>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>host>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=ready2>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=ready2>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=ready2>host>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>host>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>host>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>host>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=ready2>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=ready2>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=ready2>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=ready2>host>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=ready2>host>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=ready2>host>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=heavy>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>Tv=ready3>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tv=ready3>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>ready3,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tv=ready3>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>ready3,ready3/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>!p>end|_,_/_/_/_>-/_>-/ready1>=>=>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>a=none>end|_,_/_/_/_>-/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>Ta=none>end|_,_/_/_/_>-/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>-/ready1>=>heavy,ready0/_/ready1/ready1>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>a=none v=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>a=none v=ready3>end|_,_/_/_/_>-/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>host>end|_,_/_/_/_>-/_>-/ready1>=>=>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>-/ready1>=>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>!p v=ready3>end|_,_/_/_/_>-/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>=>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>act>!q a=none>end|_,_/_/_/_>-/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>!p>end|_,_/_/_/_>-/_>=>=>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>a=none>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>host>end|_,_/_/_/_>-/_>=>=>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>=>=>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
si|a=p v=heavy>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>act>!q a=none>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/_/q>=>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>host>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>host>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>host>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>host>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>host>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>host>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>host>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>host>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>host>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p v=heavy>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p v=heavy>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>host>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p v=heavy>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>host>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p v=heavy>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p v=heavy>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p v=heavy>host>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>host>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>host>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>host>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p v=heavy>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p v=heavy>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p v=heavy>host>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>host>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p v=heavy>host>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>!p>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>Ta=none>end|_,_/_/_>->=>=>=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>a=none Tb=q2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>->=>=>heavy,ready0/_/_>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>host>end|_,_/_/_>->=>=>=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>=>heavy,ready0/p/_/ready2>=>heavy,heavy/p/_/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>heavy2,ready0/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p Tv=ready2>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>v=heavy>act>!q a=none>end|_,_/_/_>->=>=>heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>!p>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>Ta=none>end|_,_/_/_>->=>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tv=ready3>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tv=ready3>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>->=>=>ready3,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>host>end|_,_/_/_>->=>=>=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready3,ready3/p/_>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tv=ready3>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>ready3,ready3/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p Tv=ready2>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tv=ready3>act>!q a=none>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>!p>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>a=none>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>Ta=none>end|_,_/_/_/_>-/_>-/ready1>=>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/_/ready1/ready1>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>a=none v=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>a=none v=ready3>end|_,_/_/_/_>-/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>host>end|_,_/_/_/_>-/_>-/ready1>=>=>=>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/p/ready1/ready1>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>!p v=ready3>end|_,_/_/_/_>-/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=ready1>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>act>!q a=none>end|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>!p>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>!p>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>=>=>ready2,ready2/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>Ta=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>Ta=none>end|_,_/_/_/_>-/_>=>=>=>=>ready2,ready2/_/_/_>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>a=none Tb=q2>end|_,_/_/_>->=>=>=>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>a=none v=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>a=none v=heavy2>end|_,_/_/_/_>-/_>=>=>heavy2,ready0/_/_/_>=>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>a=none v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>a=none v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>a=none Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>host>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>host>end|_,_/_/_/_>-/_>=>=>=>=>ready2,ready2/p/_/_>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>!p Tb=ready2>end|_,_/_/_>->=>=>=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>!p v=ready3>end|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>!p v=ready3>end|_,_/_/_/_>-/_>=>=>ready3,ready3/p/_/_>=>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>->=>=>=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>!p Tv=heavy2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>=>=>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
si|a=p Tv=ready2>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>Tb=q>act>!q a=none>end|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>act>!q a=none>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>!p>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>Ta=none>end|_,_/_/_>->=>=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>a=none Tb=q2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>host>act>a=none Tbz=q2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>a=none Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/_/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>host>act>a=none Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>heavy2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>a=none v=heavy2>end|_,_/_/_>->=>=>ready2,ready0/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>a=none v=ready3>end|_,_/_/_>->=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>a=none Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>host>end|_,_/_/_>->=>=>=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>!p Tb=ready2>end|_,_/_/_>->=>=>ready2,ready2/p/_>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>host>act>!p Tbz=ready2>end|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>!p v=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>!p Tv=heavy2>end|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
si|a=p Tv=ready2>host>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tv=ready2>host>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Tv=ready2>host>act>!q a=none>end|_,_/_/_>->=>=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>!p>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>!p>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>a=none>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>a=none>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>Ta=none>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>Ta=none>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy>act>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>=>heavy,_/_/_/_>=>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy,_/_/_>heavy,_/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy,_/_/_>heavy,_/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy>act>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>=>heavy,_/_/_/_>heavy,_/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>host>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>host>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,_/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,_/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy>act>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>=>=>heavy,_/ready9/ready2/ready2>=>heavy,heavy/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|a=p Ta=ready9>v=heavy>act>!q a=none>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>v=heavy>act>!q a=none>end|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>heavy,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>v=heavy>act>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>!p>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>!p>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>!p>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>a=none>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>a=none>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>a=none>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>Ta=none>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>Ta=none>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>Ta=none>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tv=ready3>act>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>ready3,ready3/ready9/_/_>=>ready3,ready3/_/_/_>=>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tv=ready3>act>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>ready3,ready3/ready9/_/_>=>ready3,ready3/_/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>heavy2,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>heavy2,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>host>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>host>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>host>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>ready3,ready3/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>ready3,ready3/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>ready3,ready3/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tv=ready3>act>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>ready3,ready3/ready9/_/_>=>=>ready3,ready3/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|a=p Ta=ready9>Tv=ready3>act>!q a=none>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tv=ready3>act>!q a=none>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tv=ready3>act>!q a=none>end|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>!p>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>!p>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>!p>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>!p>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>a=none>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>a=none>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>a=none>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>a=none>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>Ta=none>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>Ta=none>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>Ta=none>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>Ta=none>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>_,_/_/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>heavy2,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>heavy2,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>a=none v=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>heavy2,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>a=none v=ready3>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>a=none Tv=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>host>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>host>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>host>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>host>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>!p v=ready3>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>ready3,ready3/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>!p Tv=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1/ready1>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=ready1>act>!q a=none>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=ready1>act>!q a=none>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=ready1>act>!q a=none>end|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>act>!q a=none>end|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>!p>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>=>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>a=none>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>Ta=none>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>heavy2,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>heavy2,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>_,_/_/q>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>a=none v=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>heavy2,_/_/_/_>=>=>=>heavy2,_/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>a=none v=ready3>end|_,_/_/_/_>_,_/ready9/_/_>=>=>ready3,ready3/_/_/_>=>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>a=none Tv=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>host>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>=>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>!p v=ready3>end|_,_/_/_/_>_,_/ready9/_/_>=>=>ready3,ready3/ready9/_/_>=>=>=>ready3,ready3/ready9/q/q>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>!p Tv=heavy2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/q/q>=>=>=>=>=>=
si|a=p Ta=ready9>Tb=q>act>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>Tb=q>act>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>Tb=q>act>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>act>!q a=none>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>!p>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>Ta=none>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>a=none Tb=q2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>host>act>a=none Tbz=q2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>=>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>a=none Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>host>act>a=none Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>_,_/_/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>heavy2,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>a=none v=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>a=none v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>a=none Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>host>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>!p Tb=ready2>end|_,_/_/_>_,_/ready9/_>=>=>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>host>act>!p Tbz=ready2>end|_,_/_/_/_>_,_/ready9/_/_>=>=>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>!p v=ready3>end|_,_/_/_>_,_/ready9/_>=>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>!p Tv=heavy2>end|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
si|a=p Ta=ready9>host>act>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Ta=ready9>host>act>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sd|a=p Ta=ready9>host>act>!q a=none>end|_,_/_/_>_,_/ready9/_>=>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>!p|_,_/_/_>->_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>a=none|_,_/_/_>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Ta=none|_,_/_/_>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>a=none Tb=q2|_,_/_/_>->_,_/_/_>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>a=none Tbz=q2|_,_/_/_/_>-/_>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>a=none Tb=ready2|_,_/_/_>->_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>a=none Tbz=ready2|_,_/_/_/_>-/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>a=none v=heavy2|_,_/_/_>->heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>a=none v=ready3|_,_/_/_>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>a=none Tv=heavy2|_,_/_/_>->_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>host|_,_/_/_>->=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>!p Tb=ready2|_,_/_/_>->_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>!p Tbz=ready2|_,_/_/_/_>-/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>!p v=ready3|_,_/_/_>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>!p Tv=heavy2|_,_/_/_>->_,_/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p>!q a=none|_,_/_/_>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=ready2>!p|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=ready2>a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=ready2>Ta=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=ready2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p>v=ready2>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>v=ready2>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>v=ready2>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=ready2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>v=ready2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=ready2>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>v=ready2>host|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=ready2>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>v=ready2>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=ready2>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=ready2>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p>v=ready2>!q a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p>v=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>v=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>v=heavy>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>v=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p>v=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=ready3>!p|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=ready3>a=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=ready3>Ta=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p>Tv=ready3>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>Tv=ready3>a=none Tb=ready2|_,_/_/_>->=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tv=ready3>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=ready3>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>Tv=ready3>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=ready3>a=none Tv=heavy2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>Tv=ready3>host|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=ready3>!p Tb=ready2|_,_/_/_>->=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tv=ready3>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=ready3>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=ready3>!p Tv=heavy2|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p>Tv=ready3>!q a=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p>Tv=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>Tv=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tv=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>Tv=heavy>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>Tv=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tv=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tv=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p>Tv=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=ready1>!p|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>!p|_,_/_/_/_>-/_>-/ready1>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=ready1>a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>a=none|_,_/_/_/_>-/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=ready1>Ta=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>Ta=none|_,_/_/_/_>-/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=ready1>a=none Tb=q2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>a=none Tbz=q2|_,_/_/_/_>-/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>Tb=ready1>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>a=none Tbz=ready2|_,_/_/_/_>-/_>-/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p>Tbz=ready1>a=none v=heavy2|_,_/_/_/_>-/_>-/ready1>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p>Tb=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>a=none v=ready3|_,_/_/_/_>-/_>-/ready1>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=ready1>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p>Tbz=ready1>a=none Tv=heavy2|_,_/_/_/_>-/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p>Tb=ready1>host|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>host|_,_/_/_/_>-/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=ready1>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>!p Tbz=ready2|_,_/_/_/_>-/_>-/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>!p v=ready3|_,_/_/_/_>-/_>-/ready1>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=ready1>!p Tv=heavy2|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p>Tbz=ready1>!p Tv=heavy2|_,_/_/_/_>-/_>-/ready1>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p>Tb=ready1>!q a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=ready1>!q a=none|_,_/_/_/_>-/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=q>!p|_,_/_/_>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>!p|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=q>a=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>a=none|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=q>Ta=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>Ta=none|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>Tb=q>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p>Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p>Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p>Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p>Tb=q>host|_,_/_/_>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>host|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=q>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p>Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p>Tb=q>!q a=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>Tbz=q>!q a=none|_,_/_/_/_>-/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>b=ready1>!p|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>b=ready1>a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>b=ready1>Ta=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>b=ready1>a=none Tb=q2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>b=ready1>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/ready1/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>b=ready1>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>b=ready1>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>b=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
wi|a=p>b=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>b=ready1>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
wi|a=p>b=ready1>host|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>b=ready1>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>b=ready1>!p Tbz=ready2|_,_/_/_/_>-/_>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>b=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>b=ready1>!p Tv=heavy2|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
wi|a=p>b=ready1>!q a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>a=p2>!p|_,_/_/_>->=>=>=>=>=>_,_/p2/_>=>=>=>=>=>=>=>=
wi|a=p>a=p2>a=none|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>a=p2>Ta=none|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>a=p2>a=none Tb=q2|_,_/_/_>->=>_,_/_/_>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>a=p2>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>a=p2>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>a=p2>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>a=p2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>a=p2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>a=p2>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>a=p2>host|_,_/_/_>->=>=>=>=>=>_,_/p2/_>=>=>=>=>=>=>=>=
wi|a=p>a=p2>!p Tb=ready2|_,_/_/_>->=>=>=>=>=>_,_/p2/ready2>=>=>=>=>=>=>=>=
zi|a=p>a=p2>!p Tbz=ready2|_,_/_/_/_>-/_>=>-/ready2>=>=>=>_,_/p2/ready2/ready2>=>=>=>=>=>=>=>=
wi|a=p>a=p2>!p v=ready3|_,_/_/_>->=>=>=>=>=>ready3,ready3/p2/_>=>=>=>=>=>=>=>=
wi|a=p>a=p2>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p2/_>=>=>=>=>=>=
wi|a=p>a=p2>!q a=none|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Ta=ready9>!p|_,_/_/_>->_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Ta=ready9>a=none|_,_/_/_>->_,_/ready9/_>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Ta=ready9>Ta=none|_,_/_/_>->_,_/ready9/_>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Ta=ready9>a=none Tb=q2|_,_/_/_>->_,_/ready9/_>_,_/_/_>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>Ta=ready9>a=none Tbz=q2|_,_/_/_/_>-/_>_,_/ready9/_/_>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>Ta=ready9>a=none Tb=ready2|_,_/_/_>->_,_/ready9/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Ta=ready9>a=none Tbz=ready2|_,_/_/_/_>-/_>_,_/ready9/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Ta=ready9>a=none v=heavy2|_,_/_/_>->_,_/ready9/_>heavy2,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>Ta=ready9>a=none v=ready3|_,_/_/_>->_,_/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Ta=ready9>a=none Tv=heavy2|_,_/_/_>->_,_/ready9/_>_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>Ta=ready9>host|_,_/_/_>->_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Ta=ready9>!p Tb=ready2|_,_/_/_>->_,_/ready9/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>Ta=ready9>!p Tbz=ready2|_,_/_/_/_>-/_>_,_/ready9/_/_>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Ta=ready9>!p v=ready3|_,_/_/_>->_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>Ta=ready9>!p Tv=heavy2|_,_/_/_>->_,_/ready9/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p>Ta=ready9>!q a=none|_,_/_/_>->_,_/ready9/_>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>host>!p|_,_/_/_>->=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>host>a=none|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>host>Ta=none|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>host>a=none Tb=q2|_,_/_/_>->=>_,_/_/_>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p>host>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>host>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>host>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>host>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>host>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>host>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p>host>host|_,_/_/_>->=>=>_,_/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>host>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p>host>!p Tbz=ready2|_,_/_/_/_>-/_>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>host>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>host>!p Tv=heavy2|_,_/_/_>->=>_,_/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p>host>!q a=none|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>!p|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>!p|_,_/_/_/_>-/_>=>heavy,ready0/p/_/_>=>heavy,heavy/p/_/_>heavy,heavy/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>Ta=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>Ta=none|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>host|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>host|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/_>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>=>heavy,ready0/p/_/_>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
wi|a=p>v=heavy Tb=q>!q a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p>v=heavy Tbz=q>!q a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/q>=>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>!p|_,_/_/_>->_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>!p|_,_/_/_/_>-/ready1>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=none|_,_/_/_>->_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=none|_,_/_/_/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=none|_,_/_/_>->_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=none|_,_/_/_/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=none Tb=q2|_,_/_/_>->_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=none Tbz=q2|_,_/_/_/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=none Tb=ready2|_,_/_/_>->_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=none Tbz=ready2|_,_/_/_/_>-/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=none v=heavy2|_,_/_/_>->heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=none v=heavy2|_,_/_/_/_>-/ready1>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>a=none v=ready3|_,_/_/_>->ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=none v=ready3|_,_/_/_/_>-/ready1>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=none Tv=heavy2|_,_/_/_>->_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=none Tv=heavy2|_,_/_/_/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>host|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host|_,_/_/_/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>!p Tb=ready2|_,_/_/_>->_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>!p Tbz=ready2|_,_/_/_/_>-/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>!p v=ready3|_,_/_/_>->ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>!p v=ready3|_,_/_/_/_>-/ready1>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>!p Tv=heavy2|_,_/_/_>->_,_/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>!p Tv=heavy2|_,_/_/_/_>-/ready1>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>!q a=none|_,_/_/_>->_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>!q a=none|_,_/_/_/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>!p|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>!p|_,_/_/_/_>-/ready1>=>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>a=none|_,_/_/_/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>Ta=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>Ta=none|_,_/_/_/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>a=none Tbz=q2|_,_/_/_/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>a=none Tbz=ready2|_,_/_/_/_>-/ready1>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>a=none v=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>a=none v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>a=none Tv=heavy2|_,_/_/_/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>host|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>host|_,_/_/_/_>-/ready1>=>=>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>!p Tbz=ready2|_,_/_/_/_>-/ready1>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>!p v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>!p Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>v=ready2>!q a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=ready2>!q a=none|_,_/_/_/_>-/ready1>=>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>!p|_,_/_/_/_>-/ready1>=>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>a=none|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>Ta=none|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>a=none Tbz=q2|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>a=none Tbz=ready2|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>a=none v=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>a=none v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>a=none Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>host|_,_/_/_/_>-/ready1>=>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>!p Tbz=ready2|_,_/_/_/_>-/ready1>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>!p v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready1>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>!p Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy>!q a=none|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>!p|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>!p|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>a=none|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>a=none|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>Ta=none|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>Ta=none|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>a=none Tbz=q2|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>a=none Tb=ready2|_,_/_/_>->=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>a=none Tbz=ready2|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>a=none v=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>a=none v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>a=none Tv=heavy2|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>a=none Tv=heavy2|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>host|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>host|_,_/_/_/_>-/ready1>=>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>!p Tb=ready2|_,_/_/_>->=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>!p Tbz=ready2|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>!p v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>!p Tv=heavy2|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>!p Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=ready3>!q a=none|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=ready3>!q a=none|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>!p|_,_/_/_/_>-/ready1>=>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>a=none|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>Ta=none|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>a=none Tbz=q2|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>a=none Tbz=ready2|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>a=none v=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>a=none v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>a=none Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>host|_,_/_/_/_>-/ready1>=>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>!p Tbz=ready2|_,_/_/_/_>-/ready1>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>!p v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready1>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>!p Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Tv=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tv=heavy>!q a=none|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>!p|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>!p|_,_/_/_/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>a=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>Ta=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>Ta=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>a=none Tb=q2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>a=none Tbz=q2|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>a=none Tbz=ready2|_,_/_/_/_>-/ready1>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>a=none v=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>a=none v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>a=none Tv=heavy2|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>host|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>host|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>!p Tbz=ready2|_,_/_/_/_>-/ready1>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>!p v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>!p Tv=heavy2|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>!p Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=ready1>!q a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=ready1>!q a=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>!p|_,_/_/_>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>!p|_,_/_/_/_>-/ready1>=>_,_/p/ready1/ready1>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>a=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>a=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>Ta=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>Ta=none|_,_/_/_/_>-/ready1>=>=>_,_/_/ready1/ready1>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/ready1>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>a=none v=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>a=none v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>host|_,_/_/_>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>host|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/ready1>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>!p v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/ready1>=>_,_/p/ready1/ready1>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Tb=q>!q a=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Tbz=q>!q a=none|_,_/_/_/_>-/ready1>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>!p|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>!p|_,_/_/_/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>a=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>Ta=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>Ta=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>a=none Tb=q2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>a=none Tbz=q2|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>a=none Tbz=ready2|_,_/_/_/_>-/ready1>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>a=none v=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>a=none v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>a=none Tv=heavy2|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>host|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>host|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>!p Tbz=ready2|_,_/_/_/_>-/ready1>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>!p v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>!p Tv=heavy2|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>!p Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>b=ready1>!q a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>b=ready1>!q a=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>!p|_,_/_/_>->=>=>=>=>=>_,_/p2/ready1>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>!p|_,_/_/_/_>-/ready1>=>=>=>=>=>_,_/p2/ready1/ready1>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>a=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>Ta=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>Ta=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>a=none Tb=q2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>a=none Tbz=q2|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>a=none Tbz=ready2|_,_/_/_/_>-/ready1>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>a=none v=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>a=none v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>a=none Tv=heavy2|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>host|_,_/_/_>->=>=>=>=>=>_,_/p2/ready1>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>host|_,_/_/_/_>-/ready1>=>=>=>=>=>_,_/p2/ready1/ready1>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>!p Tb=ready2|_,_/_/_>->=>=>=>=>=>_,_/p2/ready2>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>!p Tbz=ready2|_,_/_/_/_>-/ready1>=>-/ready2>=>=>=>_,_/p2/ready2/ready2>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>!p v=ready3|_,_/_/_>->=>=>=>=>=>ready3,ready3/p2/ready1>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>!p v=ready3|_,_/_/_/_>-/ready1>=>=>=>=>=>ready3,ready3/p2/ready1/ready1>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p2/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>!p Tv=heavy2|_,_/_/_/_>-/ready1>=>=>=>=>=>=>=>heavy2,heavy2/p2/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>a=p2>!q a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>a=p2>!q a=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>!p|_,_/_/_>->_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>!p|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>a=none|_,_/_/_>->_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>a=none|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>Ta=none|_,_/_/_>->_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>Ta=none|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>a=none Tb=q2|_,_/_/_>->_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>a=none Tbz=q2|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>_,_/_/ready1/ready1>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>a=none Tb=ready2|_,_/_/_>->_,_/ready9/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>a=none Tbz=ready2|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>a=none v=heavy2|_,_/_/_>->_,_/ready9/ready1>heavy2,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>a=none v=heavy2|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>heavy2,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>a=none v=ready3|_,_/_/_>->_,_/ready9/ready1>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>a=none v=ready3|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>a=none Tv=heavy2|_,_/_/_>->_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>a=none Tv=heavy2|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>_,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>host|_,_/_/_>->_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>host|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>!p Tb=ready2|_,_/_/_>->_,_/ready9/ready1>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>!p Tbz=ready2|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>!p v=ready3|_,_/_/_>->_,_/ready9/ready1>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>!p v=ready3|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>ready3,ready3/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>!p Tv=heavy2|_,_/_/_>->_,_/ready9/ready1>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>!p Tv=heavy2|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>Ta=ready9>!q a=none|_,_/_/_>->_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>Ta=ready9>!q a=none|_,_/_/_/_>-/ready1>_,_/ready9/ready1/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>host>!p|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>!p|_,_/_/_/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>host>a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>a=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>host>Ta=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>Ta=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>host>a=none Tb=q2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>a=none Tbz=q2|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>host>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>a=none Tbz=ready2|_,_/_/_/_>-/ready1>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>host>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>a=none v=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>host>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>a=none v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>host>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>a=none Tv=heavy2|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>host>host|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>host|_,_/_/_/_>-/ready1>=>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>host>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>!p Tbz=ready2|_,_/_/_/_>-/ready1>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>host>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>!p v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>host>!p Tv=heavy2|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>!p Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=ready1>host>!q a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>host>!q a=none|_,_/_/_/_>-/ready1>=>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>!p|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>!p|_,_/_/_/_>-/ready1>=>heavy,ready0/p/ready1/ready1>=>heavy,heavy/p/ready1/ready1>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>a=none|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>Ta=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>Ta=none|_,_/_/_/_>-/ready1>=>=>heavy,ready0/_/ready1/ready1>heavy,heavy/_/ready1/ready1>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>a=none v=heavy2|_,_/_/_/_>-/ready1>=>heavy2,ready0/_/ready1/ready1>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>a=none v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/_/ready1/ready1>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>host|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>host|_,_/_/_/_>-/ready1>=>=>heavy,ready0/p/ready1/ready1>heavy,heavy/p/ready1/ready1>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/ready1>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>!p v=ready3|_,_/_/_/_>-/ready1>=>ready3,ready3/p/ready1/ready1>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/ready1>=>heavy,ready0/p/ready1/ready1>=>heavy,heavy/p/ready1/ready1>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
wi|a=p Tb=ready1>v=heavy Tb=q>!q a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=ready1>v=heavy Tbz=q>!q a=none|_,_/_/_/_>-/ready1>=>heavy,ready0/_/q/q>=>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>!p|_,_/_/_>->=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>!p|_,_/_/_/_>-/_>_,_/p/_/_>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=none|_,_/_/_>->=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=none|_,_/_/_/_>-/_>_,_/_/_/_>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=none|_,_/_/_>->=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=none|_,_/_/_/_>-/_>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>a=none Tb=ready2|_,_/_/_>->_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>_,_/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>host|_,_/_/_>->=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host|_,_/_/_/_>-/_>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>!p Tb=ready2|_,_/_/_>->_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>!p v=ready3|_,_/_/_>->=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>!p v=ready3|_,_/_/_/_>-/_>ready3,ready3/p/_/_>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>_,_/p/_/_>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>!q a=none|_,_/_/_>->=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>!q a=none|_,_/_/_/_>-/_>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>!p|_,_/_/_>->=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>!p|_,_/_/_/_>-/_>=>ready2,ready2/p/_/_>=>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>a=none|_,_/_/_>->=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>a=none|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>ready2,ready2/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>Ta=none|_,_/_/_>->=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>Ta=none|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>ready2,ready2/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>a=none Tv=heavy2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>host|_,_/_/_>->=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>host|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>!p Tv=heavy2|_,_/_/_/_>-/_>=>ready2,ready2/p/_/_>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
wi|a=p Tb=q>v=ready2>!q a=none|_,_/_/_>->=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=ready2>!q a=none|_,_/_/_/_>-/_>=>ready2,ready2/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>!p|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>!p|_,_/_/_/_>-/_>=>heavy,ready0/p/_/_>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>Ta=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>Ta=none|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,heavy/_/_/_>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>a=none Tv=heavy2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>host|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>host|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/_>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>!p Tv=heavy2|_,_/_/_/_>-/_>=>heavy,ready0/p/_/_>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy>!q a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy>!q a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/q/q>=>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>!p|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>!p|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>a=none|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>a=none|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>Ta=none|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>Ta=none|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>a=none Tb=ready2|_,_/_/_>->=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>a=none Tv=heavy2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>host|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>host|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>!p Tb=ready2|_,_/_/_>->=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>!p Tbz=ready2|_,_/_/_/_>-/_>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>!p Tv=heavy2|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=ready3>!q a=none|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=ready3>!q a=none|_,_/_/_/_>-/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>!p|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>!p|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>a=none|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>Ta=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>Ta=none|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>a=none Tv=heavy2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>host|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>host|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>!p Tv=heavy2|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tv=heavy>!q a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tv=heavy>!q a=none|_,_/_/_/_>-/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>!p|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>!p|_,_/_/_/_>-/_>-/ready1>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>a=none|_,_/_/_/_>-/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>Ta=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>Ta=none|_,_/_/_/_>-/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>a=none Tb=q2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>a=none Tbz=q2|_,_/_/_/_>-/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>a=none Tbz=ready2|_,_/_/_/_>-/_>-/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>a=none v=heavy2|_,_/_/_/_>-/_>-/ready1>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>a=none v=ready3|_,_/_/_/_>-/_>-/ready1>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>a=none Tv=heavy2|_,_/_/_/_>-/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>host|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>host|_,_/_/_/_>-/_>-/ready1>=>_,_/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>!p Tbz=ready2|_,_/_/_/_>-/_>-/ready1>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>!p v=ready3|_,_/_/_/_>-/_>-/ready1>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>!p Tv=heavy2|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>!p Tv=heavy2|_,_/_/_/_>-/_>-/ready1>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p Tb=q>Tb=ready1>!q a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=ready1>!q a=none|_,_/_/_/_>-/_>-/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>!p|_,_/_/_>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>!p|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>a=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>a=none|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>Ta=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>Ta=none|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>host|_,_/_/_>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>host|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Tb=q>!q a=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Tbz=q>!q a=none|_,_/_/_/_>-/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>!p|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>!p|_,_/_/_/_>-/_>=>_,_/p/ready1/_>=>=>_,_/p/ready1/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>a=none|_,_/_/_/_>-/_>=>_,_/_/ready1/_>=>=>_,_/_/ready1/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>Ta=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>Ta=none|_,_/_/_/_>-/_>=>=>_,_/_/ready1/_>=>_,_/_/ready1/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>a=none Tb=q2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/ready1/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/ready1/_>=>=>heavy2,ready0/_/ready1/q>=>=>heavy2,heavy2/_/ready1/q>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/ready1/_>=>=>ready3,ready3/_/ready1/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>a=none Tv=heavy2|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>a=none Tv=heavy2|_,_/_/_/_>-/_>=>_,_/_/ready1/_>=>=>=>=>=>heavy2,heavy2/_/ready1/q>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>host|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>host|_,_/_/_/_>-/_>=>=>_,_/p/ready1/_>=>_,_/p/ready1/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>!p Tbz=ready2|_,_/_/_/_>-/_>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/ready1/_>=>=>ready3,ready3/p/ready1/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>!p Tv=heavy2|_,_/_/_>->=>_,_/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>!p Tv=heavy2|_,_/_/_/_>-/_>=>_,_/p/ready1/_>=>=>_,_/p/ready1/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>b=ready1>!q a=none|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>b=ready1>!q a=none|_,_/_/_/_>-/_>=>_,_/_/ready1/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>!p|_,_/_/_>->=>=>=>=>=>_,_/p2/q>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>!p|_,_/_/_/_>-/_>=>=>=>=>-/q>_,_/p2/q/q>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>a=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>a=none|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>Ta=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>Ta=none|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>a=none Tv=heavy2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>host|_,_/_/_>->=>=>=>=>=>_,_/p2/q>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>host|_,_/_/_/_>-/_>=>=>=>=>-/q>_,_/p2/q/q>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>!p Tb=ready2|_,_/_/_>->=>=>=>=>=>_,_/p2/ready2>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>!p Tbz=ready2|_,_/_/_/_>-/_>=>-/ready2>=>=>=>_,_/p2/ready2/ready2>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>!p v=ready3|_,_/_/_>->=>=>=>=>=>ready3,ready3/p2/q>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>!p v=ready3|_,_/_/_/_>-/_>=>=>=>=>-/q>ready3,ready3/p2/q/q>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p2/q>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>!p Tv=heavy2|_,_/_/_/_>-/_>=>=>=>=>-/q>_,_/p2/q/q>=>=>=>=>=>=>=>=
wi|a=p Tb=q>a=p2>!q a=none|_,_/_/_>->=>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>a=p2>!q a=none|_,_/_/_/_>-/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>!p|_,_/_/_>->=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>!p|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>a=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>a=none|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>Ta=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>Ta=none|_,_/_/_/_>-/_>=>=>_,_/_/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>a=none Tv=heavy2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>host|_,_/_/_>->=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>host|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>!p Tb=ready2|_,_/_/_>->=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>!p Tbz=ready2|_,_/_/_/_>-/_>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/ready9/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>!p Tv=heavy2|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>Ta=ready9>!q a=none|_,_/_/_>->=>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>Ta=ready9>!q a=none|_,_/_/_/_>-/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>host>!p|_,_/_/_>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>!p|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>host>a=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>a=none|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>host>Ta=none|_,_/_/_>->=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>Ta=none|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>host>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>a=none Tbz=q2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>host>a=none Tb=ready2|_,_/_/_>->=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>a=none Tbz=ready2|_,_/_/_/_>-/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>host>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>host>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>host>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>host>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>host>a=none Tv=heavy2|_,_/_/_/_>-/_>=>_,_/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>host>host|_,_/_/_>->=>=>=>=>_,_/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>host|_,_/_/_/_>-/_>=>=>_,_/p/_/_>=>_,_/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>host>!p Tb=ready2|_,_/_/_>->=>_,_/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>!p Tbz=ready2|_,_/_/_/_>-/_>=>_,_/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>host>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>host>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>host>!p Tv=heavy2|_,_/_/_/_>-/_>=>_,_/p/_/_>=>=>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
wi|a=p Tb=q>host>!q a=none|_,_/_/_>->=>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>host>!q a=none|_,_/_/_/_>-/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>!p|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>!p|_,_/_/_/_>-/_>=>heavy,ready0/p/_/_>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>Ta=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>Ta=none|_,_/_/_/_>-/_>=>=>heavy,ready0/_/_/_>heavy,heavy/_/_/_>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>host|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>host|_,_/_/_/_>-/_>=>=>heavy,ready0/p/_/_>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>=>heavy,ready0/p/_/_>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/q/q>=>=>=>=>=>=
wi|a=p Tb=q>v=heavy Tb=q>!q a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tbz=q>v=heavy Tbz=q>!q a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/q/q>=>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>!p|_,_/_/_>->ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=none|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=none|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=none Tb=q2|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>a=none Tbz=q2|_,_/_/_/_>-/_>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>a=none Tb=ready2|_,_/_/_>->ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>a=none Tbz=ready2|_,_/_/_/_>-/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=none v=heavy2|_,_/_/_>->heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>a=none v=ready3|_,_/_/_>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=none Tv=heavy2|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>host|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>!p Tb=ready2|_,_/_/_>->ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>!p Tbz=ready2|_,_/_/_/_>-/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>!p v=ready3|_,_/_/_>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>!p Tv=heavy2|_,_/_/_>->ready2,ready2/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=ready2>!q a=none|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>!p|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>Ta=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>v=ready2>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=ready2>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>host|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=ready2>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=ready2>v=ready2>!q a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>!p|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>a=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>Ta=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>Tv=ready3>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>a=none Tb=ready2|_,_/_/_>->=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tv=ready3>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>a=none Tv=heavy2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>host|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>!p Tb=ready2|_,_/_/_>->=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tv=ready3>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>!p Tv=heavy2|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=ready2>Tv=ready3>!q a=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>Tv=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tv=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tv=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=ready2>Tv=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>!p|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>!p|_,_/_/_/_>-/_>-/ready1>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>a=none|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>Ta=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>Ta=none|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>a=none Tbz=q2|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready1/ready1>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>a=none Tbz=ready2|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>a=none v=heavy2|_,_/_/_/_>-/_>-/ready1>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>a=none v=ready3|_,_/_/_/_>-/_>-/ready1>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>a=none Tv=heavy2|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>host|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>host|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>!p Tbz=ready2|_,_/_/_/_>-/_>-/ready1>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>!p v=ready3|_,_/_/_/_>-/_>-/ready1>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>!p Tv=heavy2|_,_/_/_/_>-/_>-/ready1>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p v=ready2>Tb=ready1>!q a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=ready1>!q a=none|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>!p|_,_/_/_>->=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>!p|_,_/_/_/_>-/_>=>ready2,ready2/p/_/_>=>=>ready2,ready2/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>a=none|_,_/_/_>->=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>a=none|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>Ta=none|_,_/_/_>->=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>Ta=none|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>host|_,_/_/_>->=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>host|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>=>ready2,ready2/p/_/_>=>=>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
wi|a=p v=ready2>Tb=q>!q a=none|_,_/_/_>->=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Tbz=q>!q a=none|_,_/_/_/_>-/_>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>!p|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>Ta=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>b=ready1>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready1/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>b=ready1>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>host|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>b=ready1>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
wi|a=p v=ready2>b=ready1>!q a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>!p|_,_/_/_>->=>=>=>=>=>ready2,ready2/p2/_>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>Ta=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>a=p2>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>a=p2>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>host|_,_/_/_>->=>=>=>=>=>ready2,ready2/p2/_>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>!p Tb=ready2|_,_/_/_>->=>=>=>=>=>ready2,ready2/p2/ready2>=>=>=>=>=>=>=>=
zi|a=p v=ready2>a=p2>!p Tbz=ready2|_,_/_/_/_>-/_>=>-/ready2>=>=>=>ready2,ready2/p2/ready2/ready2>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>!p v=ready3|_,_/_/_>->=>=>=>=>=>ready3,ready3/p2/_>=>=>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p2/_>=>=>=>=>=>=
wi|a=p v=ready2>a=p2>!q a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>!p|_,_/_/_>->ready2,ready2/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>a=none|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>Ta=none|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>a=none Tb=q2|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>Ta=ready9>a=none Tbz=q2|_,_/_/_/_>-/_>ready2,ready2/ready9/_/_>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>a=none Tb=ready2|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Ta=ready9>a=none Tbz=ready2|_,_/_/_/_>-/_>ready2,ready2/ready9/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>a=none v=heavy2|_,_/_/_>->ready2,ready2/ready9/_>heavy2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>a=none v=ready3|_,_/_/_>->ready2,ready2/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>a=none Tv=heavy2|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>host|_,_/_/_>->ready2,ready2/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>!p Tb=ready2|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>Ta=ready9>!p Tbz=ready2|_,_/_/_/_>-/_>ready2,ready2/ready9/_/_>ready2,ready2/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>!p v=ready3|_,_/_/_>->ready2,ready2/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>!p Tv=heavy2|_,_/_/_>->ready2,ready2/ready9/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p v=ready2>Ta=ready9>!q a=none|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>host>!p|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>host>a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>host>Ta=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>host>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>host>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>host>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>host>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>host>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>host>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>host>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=ready2>host>host|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>host>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>host>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>host>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>host>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=ready2>host>!q a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>!p|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>!p|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>Ta=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>Ta=none|_,_/_/_/_>-/_>=>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>host|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>host|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
wi|a=p v=ready2>v=heavy Tb=q>!q a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=ready2>v=heavy Tbz=q>!q a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/q>=>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>!p|_,_/_/_>->=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=none|_,_/_/_>->heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=none|_,_/_/_>->heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=none Tb=q2|_,_/_/_>->heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>a=none Tb=ready2|_,_/_/_>->heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=none v=heavy2|_,_/_/_>->heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>a=none v=ready3|_,_/_/_>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=none Tv=heavy2|_,_/_/_>->heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>host|_,_/_/_>->=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>!p Tb=ready2|_,_/_/_>->heavy,ready0/p/_>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>!p v=ready3|_,_/_/_>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>!p Tv=heavy2|_,_/_/_>->heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=heavy>!q a=none|_,_/_/_>->heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>!p|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>Ta=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>v=ready2>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=ready2>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>host|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=ready2>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=heavy>v=ready2>!q a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>!p|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>a=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>Ta=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>Tv=ready3>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>a=none Tb=ready2|_,_/_/_>->=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tv=ready3>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>a=none Tv=heavy2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>host|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>!p Tb=ready2|_,_/_/_>->=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tv=ready3>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>!p Tv=heavy2|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=heavy>Tv=ready3>!q a=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>Tv=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tv=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tv=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=heavy>Tv=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>!p|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>!p|_,_/_/_/_>-/_>-/ready1>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>a=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>a=none|_,_/_/_/_>-/_>-/ready1>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>Ta=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>Ta=none|_,_/_/_/_>-/_>-/ready1>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>a=none Tbz=q2|_,_/_/_/_>-/_>-/ready1>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>a=none Tbz=ready2|_,_/_/_/_>-/_>-/ready1>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>a=none v=heavy2|_,_/_/_/_>-/_>-/ready1>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>a=none v=ready3|_,_/_/_/_>-/_>-/ready1>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>a=none Tv=heavy2|_,_/_/_/_>-/_>-/ready1>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>host|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>host|_,_/_/_/_>-/_>-/ready1>=>=>heavy,heavy/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>!p Tbz=ready2|_,_/_/_/_>-/_>-/ready1>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>!p v=ready3|_,_/_/_/_>-/_>-/ready1>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready1>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>!p Tv=heavy2|_,_/_/_/_>-/_>-/ready1>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p v=heavy>Tb=ready1>!q a=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=ready1>!q a=none|_,_/_/_/_>-/_>-/ready1>heavy,ready0/_/ready1/ready1>=>heavy,heavy/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>!p|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>!p|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>Ta=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>Ta=none|_,_/_/_/_>-/_>=>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>host|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>host|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
wi|a=p v=heavy>Tb=q>!q a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Tbz=q>!q a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/q>=>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>!p|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>a=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>Ta=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>b=ready1>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready1/_>=>heavy,heavy/_/ready1/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>b=ready1>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>host|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>b=ready1>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/ready1>=>heavy,heavy/p/ready1>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
wi|a=p v=heavy>b=ready1>!q a=none|_,_/_/_>->=>heavy,ready0/_/ready1>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>!p|_,_/_/_>->=>=>=>=>=>heavy,heavy/p2/_>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>a=p2>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>a=p2>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>host|_,_/_/_>->=>=>=>=>=>heavy,heavy/p2/_>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>!p Tb=ready2|_,_/_/_>->=>=>=>=>=>heavy,heavy/p2/ready2>=>=>=>=>=>=>=>=
zi|a=p v=heavy>a=p2>!p Tbz=ready2|_,_/_/_/_>-/_>=>-/ready2>=>=>=>heavy,heavy/p2/ready2/ready2>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>!p v=ready3|_,_/_/_>->=>=>=>=>=>ready3,ready3/p2/_>=>=>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p2/_>=>=>=>=>=>=
wi|a=p v=heavy>a=p2>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>!p|_,_/_/_>->heavy,ready0/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>a=none|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>Ta=none|_,_/_/_>->heavy,ready0/ready9/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>a=none Tb=q2|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>Ta=ready9>a=none Tbz=q2|_,_/_/_/_>-/_>heavy,ready0/ready9/_/_>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>a=none Tb=ready2|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Ta=ready9>a=none Tbz=ready2|_,_/_/_/_>-/_>heavy,ready0/ready9/_/_>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>a=none v=heavy2|_,_/_/_>->heavy,ready0/ready9/_>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>a=none v=ready3|_,_/_/_>->heavy,ready0/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>a=none Tv=heavy2|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>host|_,_/_/_>->heavy,ready0/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>!p Tb=ready2|_,_/_/_>->heavy,ready0/ready9/_>=>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>Ta=ready9>!p Tbz=ready2|_,_/_/_/_>-/_>heavy,ready0/ready9/_/_>heavy,ready0/ready9/ready2/ready2>=>heavy,heavy/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>!p v=ready3|_,_/_/_>->heavy,ready0/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>!p Tv=heavy2|_,_/_/_>->heavy,ready0/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p v=heavy>Ta=ready9>!q a=none|_,_/_/_>->heavy,ready0/ready9/_>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>host>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>host>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>host>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>host>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>host>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>host>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>host>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>host>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>host>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>host>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p v=heavy>host>host|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>host>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>host>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>host>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>host>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p v=heavy>host>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>!p|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>!p|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>Ta=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>Ta=none|_,_/_/_/_>-/_>=>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>host|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>host|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
wi|a=p v=heavy>v=heavy Tb=q>!q a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p v=heavy>v=heavy Tbz=q>!q a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/q>=>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>!p|_,_/_/_>->ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=none|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=none|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=none Tb=q2|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>a=none Tbz=q2|_,_/_/_/_>-/_>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=none Tb=ready2|_,_/_/_>->ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>a=none Tbz=ready2|_,_/_/_/_>-/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=none v=heavy2|_,_/_/_>->heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>a=none v=ready3|_,_/_/_>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=none Tv=heavy2|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>host|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>!p Tb=ready2|_,_/_/_>->ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>!p Tbz=ready2|_,_/_/_/_>-/_>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>!p v=ready3|_,_/_/_>->ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>!p Tv=heavy2|_,_/_/_>->ready2,ready2/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p Tv=ready2>!q a=none|_,_/_/_>->ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>!p|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>Ta=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=ready2>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=ready2>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>host|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=ready2>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p Tv=ready2>v=ready2>!q a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>!p|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>a=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>Ta=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>a=none Tb=q2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tv=ready3>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>a=none Tb=ready2|_,_/_/_>->=>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tv=ready3>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>a=none Tv=heavy2|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>host|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>!p Tb=ready2|_,_/_/_>->=>ready3,ready3/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tv=ready3>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready3,ready3/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>!p Tv=heavy2|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=ready3>!q a=none|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>!p|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>Ta=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>a=none Tb=q2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tv=heavy>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tv=heavy>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>a=none Tv=heavy2|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>host|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tv=heavy>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>!p Tv=heavy2|_,_/_/_>->=>heavy,ready0/p/_>=>heavy,heavy/p/_>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p Tv=ready2>Tv=heavy>!q a=none|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>!p|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>!p|_,_/_/_/_>-/_>-/ready1>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>a=none|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>Ta=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>Ta=none|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>a=none Tbz=q2|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready1/ready1>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>a=none Tbz=ready2|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>a=none v=heavy2|_,_/_/_/_>-/_>-/ready1>heavy2,ready0/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>a=none v=ready3|_,_/_/_/_>-/_>-/ready1>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>a=none Tv=heavy2|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>host|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>host|_,_/_/_/_>-/_>-/ready1>=>ready2,ready2/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>!p Tbz=ready2|_,_/_/_/_>-/_>-/ready1>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>!p v=ready3|_,_/_/_/_>-/_>-/ready1>ready3,ready3/p/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>!p Tv=heavy2|_,_/_/_/_>-/_>-/ready1>heavy2,ready0/p/ready1/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1/ready1>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=ready1>!q a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=ready1>!q a=none|_,_/_/_/_>-/_>-/ready1>ready2,ready2/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>!p|_,_/_/_>->=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>!p|_,_/_/_/_>-/_>=>ready2,ready2/p/_/_>=>=>ready2,ready2/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>a=none|_,_/_/_>->=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>a=none|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>Ta=none|_,_/_/_>->=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>Ta=none|_,_/_/_/_>-/_>=>=>ready2,ready2/_/_/_>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>host|_,_/_/_>->=>=>=>=>ready2,ready2/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>host|_,_/_/_/_>-/_>=>=>ready2,ready2/p/_/_>=>ready2,ready2/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>=>ready2,ready2/p/_/_>=>=>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
wi|a=p Tv=ready2>Tb=q>!q a=none|_,_/_/_>->=>=>=>=>ready2,ready2/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Tbz=q>!q a=none|_,_/_/_/_>-/_>=>ready2,ready2/_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>!p|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>Ta=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>b=ready1>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready1/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>b=ready1>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>host|_,_/_/_>->=>=>ready2,ready2/p/ready1>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>b=ready1>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/ready1>=>=>=>=>=>heavy2,heavy2/p/ready1>=>=>=>=>=>=
wi|a=p Tv=ready2>b=ready1>!q a=none|_,_/_/_>->=>ready2,ready2/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>!p|_,_/_/_>->=>=>=>=>=>ready2,ready2/p2/_>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>Ta=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>a=p2>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>a=p2>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>host|_,_/_/_>->=>=>=>=>=>ready2,ready2/p2/_>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>!p Tb=ready2|_,_/_/_>->=>=>=>=>=>ready2,ready2/p2/ready2>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>a=p2>!p Tbz=ready2|_,_/_/_/_>-/_>=>-/ready2>=>=>=>ready2,ready2/p2/ready2/ready2>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>!p v=ready3|_,_/_/_>->=>=>=>=>=>ready3,ready3/p2/_>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p2/_>=>=>=>=>=>=
wi|a=p Tv=ready2>a=p2>!q a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>!p|_,_/_/_>->ready2,ready2/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>a=none|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>Ta=none|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>a=none Tb=q2|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Ta=ready9>a=none Tbz=q2|_,_/_/_/_>-/_>ready2,ready2/ready9/_/_>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>a=none Tb=ready2|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Ta=ready9>a=none Tbz=ready2|_,_/_/_/_>-/_>ready2,ready2/ready9/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>a=none v=heavy2|_,_/_/_>->ready2,ready2/ready9/_>heavy2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>a=none v=ready3|_,_/_/_>->ready2,ready2/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>a=none Tv=heavy2|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>host|_,_/_/_>->ready2,ready2/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>!p Tb=ready2|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>Ta=ready9>!p Tbz=ready2|_,_/_/_/_>-/_>ready2,ready2/ready9/_/_>ready2,ready2/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>!p v=ready3|_,_/_/_>->ready2,ready2/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>!p Tv=heavy2|_,_/_/_>->ready2,ready2/ready9/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p Tv=ready2>Ta=ready9>!q a=none|_,_/_/_>->ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>host>!p|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>host>a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>host>Ta=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>host>a=none Tb=q2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>host>a=none Tbz=q2|_,_/_/_/_>-/_>=>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>host>a=none Tb=ready2|_,_/_/_>->=>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>host>a=none Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>host>a=none v=heavy2|_,_/_/_>->=>heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>host>a=none v=ready3|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>host>a=none Tv=heavy2|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Tv=ready2>host>host|_,_/_/_>->=>=>ready2,ready2/p/_>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>host>!p Tb=ready2|_,_/_/_>->=>ready2,ready2/p/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>host>!p Tbz=ready2|_,_/_/_/_>-/_>=>ready2,ready2/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>host>!p v=ready3|_,_/_/_>->=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>host>!p Tv=heavy2|_,_/_/_>->=>ready2,ready2/p/_>=>=>=>=>=>heavy2,heavy2/p/_>=>=>=>=>=>=
wi|a=p Tv=ready2>host>!q a=none|_,_/_/_>->=>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>!p|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>!p|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>Ta=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>Ta=none|_,_/_/_/_>-/_>=>=>=>heavy,heavy/_/_/_>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>a=none Tb=q2|_,_/_/_>->=>=>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>a=none Tbz=q2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>a=none Tb=ready2|_,_/_/_>->=>heavy,ready0/_/ready2>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>a=none Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>a=none v=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>a=none v=heavy2|_,_/_/_/_>-/_>=>heavy2,ready0/_/_/_>=>=>heavy2,ready0/_/_/q>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>a=none v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>a=none v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/_/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>a=none Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>a=none Tv=heavy2|_,_/_/_/_>-/_>=>heavy,ready0/_/_/_>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/_/q>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>host|_,_/_/_>->=>=>=>=>heavy,heavy/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>host|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>heavy,heavy/p/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>!p Tb=ready2|_,_/_/_>->=>heavy,ready0/p/ready2>=>heavy,heavy/p/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>!p Tbz=ready2|_,_/_/_/_>-/_>=>heavy,ready0/p/ready2/ready2>=>heavy,heavy/p/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>!p v=ready3|_,_/_/_>->=>=>=>=>ready3,ready3/p/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>!p v=ready3|_,_/_/_/_>-/_>=>ready3,ready3/p/_/_>=>=>ready3,ready3/p/_/q>=>=>=>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>!p Tv=heavy2|_,_/_/_>->=>=>=>=>=>=>=>heavy2,heavy2/p/q>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>!p Tv=heavy2|_,_/_/_/_>-/_>=>=>=>heavy,heavy/p/_/_>=>=>=>heavy2,heavy2/p/_/q>=>=>=>=>=>=
wi|a=p Tv=ready2>v=heavy Tb=q>!q a=none|_,_/_/_>->=>=>=>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Tv=ready2>v=heavy Tbz=q>!q a=none|_,_/_/_/_>-/_>=>heavy,ready0/_/_/q>=>heavy,heavy/_/_/q>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>!p|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=none|_,_/_/_>_,_/ready9/_>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=none|_,_/_/_>_,_/ready9/_>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=none Tb=q2|_,_/_/_>_,_/ready9/_>_,_/_/_>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=none v=heavy2|_,_/_/_>_,_/ready9/_>heavy2,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>a=none v=ready3|_,_/_/_>_,_/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>host|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>!p Tb=ready2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>!p v=ready3|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p Ta=ready9>!q a=none|_,_/_/_>_,_/ready9/_>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>!p|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>a=none|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>Ta=none|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>a=none Tb=q2|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>ready2,ready2/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=ready2>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>ready2,ready2/ready9/_/_>ready2,ready2/_/_/_>=>=>=>=>ready2,ready2/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>ready2,ready2/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=ready2>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>ready2,ready2/ready9/_/_>ready2,ready2/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>a=none v=heavy2|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>heavy2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>a=none v=ready3|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>host|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>!p Tb=ready2|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>ready2,ready2/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=ready2>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>ready2,ready2/ready9/_/_>ready2,ready2/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>!p v=ready3|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p Ta=ready9>v=ready2>!q a=none|_,_/_/_>_,_/ready9/_>ready2,ready2/ready9/_>ready2,ready2/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>!p|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>Ta=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>a=none Tb=q2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>heavy,_/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>heavy,_/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>a=none v=heavy2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy2,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>a=none v=ready3|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>host|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>!p Tb=ready2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>heavy,_/ready9/ready2/ready2>=>heavy,heavy/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>!p v=ready3|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy>!q a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>!p|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>a=none|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>Ta=none|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>a=none Tb=q2|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>ready3,ready3/_/_>=>=>=>=>ready3,ready3/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tv=ready3>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>ready3,ready3/ready9/_/_>ready3,ready3/_/_/_>=>=>=>=>ready3,ready3/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>ready3,ready3/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tv=ready3>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>ready3,ready3/ready9/_/_>ready3,ready3/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>a=none v=heavy2|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>heavy2,ready3/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>a=none v=ready3|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>ready3,ready3/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>host|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>!p Tb=ready2|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>ready3,ready3/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tv=ready3>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>ready3,ready3/ready9/_/_>ready3,ready3/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>!p v=ready3|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=ready3>!q a=none|_,_/_/_>_,_/ready9/_>ready3,ready3/ready9/_>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>!p|_,_/_/_>_,_/ready9/_>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>Ta=none|_,_/_/_>_,_/ready9/_>=>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>a=none Tb=q2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tv=heavy>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/_/_>=>=>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tv=heavy>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/_/_>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>a=none v=heavy2|_,_/_/_>_,_/ready9/_>=>heavy2,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>a=none v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>host|_,_/_/_>_,_/ready9/_>=>=>=>heavy,heavy/ready9/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>!p Tb=ready2|_,_/_/_>_,_/ready9/_>=>=>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tv=heavy>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>=>=>=>heavy,heavy/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>!p v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p Ta=ready9>Tv=heavy>!q a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>!p|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>!p|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>a=none|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>a=none|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>Ta=none|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>Ta=none|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>a=none Tb=q2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>_,_/_/ready1/ready1>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>a=none v=heavy2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>heavy2,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>a=none v=heavy2|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>heavy2,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>a=none v=ready3|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>a=none v=ready3|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>ready3,ready3/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>a=none Tv=heavy2|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>_,_/_/ready1/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1/ready1>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>host|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>host|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>!p Tb=ready2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>!p v=ready3|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>!p v=ready3|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>ready3,ready3/ready9/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>!p Tv=heavy2|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1/ready1>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=ready1>!q a=none|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=ready1>!q a=none|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/ready1>_,_/_/ready1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>!p|_,_/_/_>_,_/ready9/_>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>!p|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>a=none|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/_/_>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>Ta=none|_,_/_/_>_,_/ready9/_>=>=>=>=>_,_/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>Ta=none|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>a=none Tb=q2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>a=none v=heavy2|_,_/_/_>_,_/ready9/_>=>heavy2,_/_/_>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>a=none v=heavy2|_,_/_/_/_>_,_/ready9/_/_>=>heavy2,_/_/_/_>=>=>heavy2,_/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>a=none v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>a=none v=ready3|_,_/_/_/_>_,_/ready9/_/_>=>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>a=none Tv=heavy2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/_/_>=>=>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>host|_,_/_/_>_,_/ready9/_>=>=>=>=>_,_/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>host|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>_,_/ready9/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>!p Tb=ready2|_,_/_/_>_,_/ready9/_>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>!p v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/ready9/_>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>!p v=ready3|_,_/_/_/_>_,_/ready9/_/_>=>ready3,ready3/ready9/_/_>=>=>ready3,ready3/ready9/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>!p Tv=heavy2|_,_/_/_/_>_,_/ready9/_/_>=>=>=>=>=>=>=>heavy2,heavy2/ready9/q/q>=>=>=>=>=>=
wi|a=p Ta=ready9>Tb=q>!q a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/q>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Tbz=q>!q a=none|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/q/q>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>!p|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>a=none|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>Ta=none|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>a=none Tb=q2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>b=ready1>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/_>_,_/_/ready1/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>b=ready1>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>a=none v=heavy2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>heavy2,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>a=none v=ready3|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>heavy2,heavy2/_/ready1>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>host|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>!p Tb=ready2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>b=ready1>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>_,_/ready9/ready1/_>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>!p v=ready3|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>ready3,ready3/ready9/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>=>=>=>=>=>=>heavy2,heavy2/ready9/ready1>=>=>=>=>=>=
wi|a=p Ta=ready9>b=ready1>!q a=none|_,_/_/_>_,_/ready9/_>_,_/ready9/ready1>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>!p|_,_/_/_>_,_/ready9/_>->=>=>=>=>_,_/p2/_>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>a=none|_,_/_/_>_,_/ready9/_>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>Ta=none|_,_/_/_>_,_/ready9/_>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>a=none Tb=q2|_,_/_/_>_,_/ready9/_>->_,_/_/_>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>a=p2>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>-/_>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>->_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>a=p2>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>-/_>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>a=none v=heavy2|_,_/_/_>_,_/ready9/_>->heavy2,ready0/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>a=none v=ready3|_,_/_/_>_,_/ready9/_>->ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>->_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>host|_,_/_/_>_,_/ready9/_>->=>=>=>=>_,_/p2/_>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>!p Tb=ready2|_,_/_/_>_,_/ready9/_>->=>=>=>=>_,_/p2/ready2>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>a=p2>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>-/_>-/ready2>=>=>=>_,_/p2/ready2/ready2>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>!p v=ready3|_,_/_/_>_,_/ready9/_>->=>=>=>=>ready3,ready3/p2/_>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>->=>=>=>=>=>=>heavy2,heavy2/p2/_>=>=>=>=>=>=
wi|a=p Ta=ready9>a=p2>!q a=none|_,_/_/_>_,_/ready9/_>->_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>!p|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>Ta=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>a=none Tb=q2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Ta=ready9>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Ta=ready9>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>a=none v=heavy2|_,_/_/_>_,_/ready9/_>=>heavy2,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>a=none v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>host|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>!p Tb=ready2|_,_/_/_>_,_/ready9/_>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>Ta=ready9>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>!p v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p Ta=ready9>Ta=ready9>!q a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>host>!p|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>host>a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>host>Ta=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>host>a=none Tb=q2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>_,_/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>host>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/_/_>=>=>=>=>_,_/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>host>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>=>_,_/_/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>host>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>host>a=none v=heavy2|_,_/_/_>_,_/ready9/_>=>heavy2,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>host>a=none v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>host>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>heavy2,heavy2/_/_>=>=>=>=>=>=
wi|a=p Ta=ready9>host>host|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>host>!p Tb=ready2|_,_/_/_>_,_/ready9/_>=>_,_/ready9/ready2>=>=>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>host>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>=>_,_/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>host>!p v=ready3|_,_/_/_>_,_/ready9/_>=>ready3,ready3/ready9/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>host>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>=>=>=>=>=>=>=>heavy2,heavy2/ready9/_>=>=>=>=>=>=
wi|a=p Ta=ready9>host>!q a=none|_,_/_/_>_,_/ready9/_>=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>!p|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>heavy,heavy/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>!p|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>=>=>heavy,heavy/ready9/_/_>heavy,heavy/ready9/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>a=none|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>heavy,_/_/_/_>=>heavy,heavy/_/_/_>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>Ta=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>Ta=none|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>=>=>heavy,heavy/ready9/_/_>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>a=none Tb=q2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>heavy,heavy/_/q2>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>a=none Tbz=q2|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>heavy,_/_/_/_>=>heavy,heavy/_/_/_>=>=>heavy,heavy/_/q2/q2>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>a=none Tb=ready2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>a=none Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>heavy,_/_/ready2/ready2>=>heavy,heavy/_/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>a=none v=heavy2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy2,_/_/_>=>=>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>a=none v=heavy2|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>heavy2,_/_/_/_>=>=>heavy2,_/_/q/q>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>a=none v=ready3|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>ready3,ready3/_/_>=>=>ready3,ready3/_/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>a=none v=ready3|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>ready3,ready3/_/_/_>=>=>ready3,ready3/_/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>a=none Tv=heavy2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/_>=>=>=>heavy2,heavy2/_/q>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>a=none Tv=heavy2|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>heavy,_/_/_/_>=>heavy,heavy/_/_/_>=>=>=>heavy2,heavy2/_/q/q>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>host|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>heavy,heavy/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>host|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>=>=>heavy,heavy/ready9/_/_>heavy,heavy/ready9/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>!p Tb=ready2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/ready2>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>!p Tbz=ready2|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>heavy,_/ready9/ready2/ready2>=>heavy,heavy/ready9/ready2/ready2>=>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>!p v=ready3|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>ready3,ready3/ready9/_>=>=>ready3,ready3/ready9/q>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>!p v=ready3|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>ready3,ready3/ready9/_/_>=>=>ready3,ready3/ready9/q/q>=>=>=>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>!p Tv=heavy2|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>=>=>heavy,heavy/ready9/_>=>=>=>heavy2,heavy2/ready9/q>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>!p Tv=heavy2|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>=>=>heavy,heavy/ready9/_/_>=>=>=>heavy2,heavy2/ready9/q/q>=>=>=>=>=>=
wi|a=p Ta=ready9>v=heavy Tb=q>!q a=none|_,_/_/_>_,_/ready9/_>heavy,_/ready9/_>heavy,_/_/_>=>heavy,heavy/_/q>=>=>=>=>=>=>=>=>=>=
zi|a=p Ta=ready9>v=heavy Tbz=q>!q a=none|_,_/_/_/_>_,_/ready9/_/_>heavy,_/ready9/_/_>heavy,_/_/q/q>=>heavy,heavy/_/q/q>=>=>=>=>=>=>=>=>=>=";
    }
}
