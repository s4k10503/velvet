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
    internal sealed class DiagTwoStatesTests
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

        [TestCase("si"), TestCase("sh")]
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

        private const string Rows = @"si|a=p>Ta=none A=1 act>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none A=1 act>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none TA=1 act>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none TA=1 act>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none v=heavy act>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none v=heavy act>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none Tv=ready3 act>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none Tv=ready3 act>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none V=1 act>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none V=1 act>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none TV=1 act>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none TV=1 act>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none Tb=ready1 act>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none Tb=ready1 act>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act A=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act A=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act TA=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act TA=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act v=heavy>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act v=heavy>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act TV=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act TV=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act Tb=ready1>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act Tb=ready1>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 Ta=none act>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 Ta=none act>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 TA=1 act>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 TA=1 act>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act TA=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act TA=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 Ta=none act>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 Ta=none act>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 A=1 act>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 A=1 act>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act A=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act A=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy Ta=none act>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy Ta=none act>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act Ta=none>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act Ta=none>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 Ta=none act>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 Ta=none act>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 A=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 A=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 TA=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 TA=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 V=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 V=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 TV=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 TV=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 Tb=ready1 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 Tb=ready1 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act Ta=none>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act Ta=none>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act V=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act V=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 Ta=none act>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 Ta=none act>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 A=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 A=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 TA=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 TA=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act Ta=none>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act Ta=none>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 Ta=none act>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 Ta=none act>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 A=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 A=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 TA=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 TA=1 act>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act Ta=none>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act Ta=none>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act V=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act V=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 Ta=none act>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 Ta=none act>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 A=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 A=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 TA=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 TA=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 V=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 V=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none A=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none A=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none TA=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none TA=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none v=heavy>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none v=heavy>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none TV=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none TV=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none Tb=ready1>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none Tb=ready1>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 TA=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 TA=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 A=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 A=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy Ta=none>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy Ta=none>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 Ta=none>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 Ta=none>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 V=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 V=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 Ta=none>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 Ta=none>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 TV=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 TV=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 Ta=none>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 Ta=none>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 V=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 V=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none A=1 act>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none A=1 act>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none TA=1 act>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none TA=1 act>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none v=heavy act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none v=heavy act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none Tv=ready3 act>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none Tv=ready3 act>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none V=1 act>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none V=1 act>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none TV=1 act>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none TV=1 act>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none Tb=ready1 act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none Tb=ready1 act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act A=1>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act A=1>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act TA=1>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act TA=1>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act v=heavy>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act v=heavy>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act TV=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act TV=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act Tb=ready1>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act Tb=ready1>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 Ta=none act>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 Ta=none act>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act Ta=none>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act Ta=none>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 Ta=none act>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 Ta=none act>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act Ta=none>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act Ta=none>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy Ta=none act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy Ta=none act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act Ta=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act Ta=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 Ta=none act>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 Ta=none act>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 A=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 A=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 TA=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 TA=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 V=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 V=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 TV=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 TV=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 Tb=ready1 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 Tb=ready1 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act Ta=none>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act Ta=none>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act V=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act V=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 Ta=none act>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 Ta=none act>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act Ta=none>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act Ta=none>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act A=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act A=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 Ta=none act>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 Ta=none act>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act Ta=none>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act Ta=none>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act A=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act A=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 Ta=none act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 Ta=none act>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act Ta=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act Ta=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none A=1>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none A=1>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none TA=1>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none TA=1>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none v=heavy>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none v=heavy>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none TV=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none TV=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none Tb=ready1>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none Tb=ready1>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 Ta=none>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 Ta=none>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 Ta=none>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 Ta=none>end|_,_/_/_>->=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy Ta=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy Ta=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 Ta=none>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 Ta=none>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 V=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 V=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 Ta=none>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 Ta=none>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 A=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 A=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 TA=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 TA=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 Ta=none>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 Ta=none>end|_,_/_/_>->=>heavy,ready01/_/_>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 A=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 A=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 TA=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 TA=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 Ta=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 Ta=none>end|_,_/_/_>->=>heavy,ready0/_/_>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none A=1 act>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none A=1 act>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none TA=1 act>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none TA=1 act>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none v=heavy act>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none v=heavy act>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none Tv=ready3 act>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none Tv=ready3 act>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none V=1 act>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none V=1 act>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none TV=1 act>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none TV=1 act>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none Tb=ready1 act>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none Tb=ready1 act>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act A=1>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act A=1>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act TA=1>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act TA=1>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act v=heavy>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act v=heavy>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act TV=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act TV=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act Tb=ready1>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act Tb=ready1>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 Ta=none act>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 Ta=none act>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 TA=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 TA=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act Ta=none>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act Ta=none>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act V=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act V=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 Ta=none act>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 Ta=none act>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 A=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 A=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act Ta=none>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act Ta=none>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act V=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act V=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy Ta=none act>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy Ta=none act>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy A=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy TA=1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy V=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy TV=1 act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy Tb=ready1 act>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act Ta=none>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act Ta=none>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 Ta=none act>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 Ta=none act>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 A=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 A=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 TA=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 TA=1 act>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 V=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 V=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 TV=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 TV=1 act>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 Tb=ready1 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 Tb=ready1 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act Ta=none>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act Ta=none>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act V=1>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act V=1>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 Ta=none act>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 Ta=none act>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 A=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 A=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 TA=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 TA=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act Ta=none>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act Ta=none>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act A=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act A=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act TA=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act TA=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 Ta=none act>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 Ta=none act>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 A=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 A=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 TA=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 TA=1 act>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 V=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 Tb=ready1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act Ta=none>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act Ta=none>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act A=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act A=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act TA=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act TA=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 Ta=none act>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 Ta=none act>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 A=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 A=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 TA=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 TA=1 act>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 v=heavy act>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 Tv=ready3 act>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 V=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 V=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 TV=1 act>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none A=1>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none A=1>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none TA=1>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none TA=1>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none v=heavy>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none v=heavy>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none TV=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none TV=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none Tb=ready1>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none Tb=ready1>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 Ta=none>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 Ta=none>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 Ta=none>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 Ta=none>end|_,_/_/_>->=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy Ta=none>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy Ta=none>end|_,_/_/_>->heavy,ready0/_/ready1>=>=>heavy,heavy/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 Ta=none>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 Ta=none>end|_,_/_/_>->=>ready3,ready3/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 V=1>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 V=1>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 Ta=none>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 Ta=none>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 Ta=none>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 Ta=none>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none A=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none A=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none TA=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none TA=1>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none v=heavy>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none v=heavy>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none Tv=ready3>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none TV=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none TV=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none Tb=ready1>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none Tb=ready1>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 TA=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 TA=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 Ta=none>end|_,_/_/_>->=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 A=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 A=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 V=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 TV=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 Tb=ready1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy Ta=none>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy Ta=none>end|_,_/_/_>->heavy,ready0/_/_>=>=>heavy,heavy/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy A=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy TA=1>end|_,_/_/_>->=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy V=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy TV=1>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy Tb=ready1>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 Ta=none>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 Ta=none>end|_,_/_/_>->=>ready3,ready3/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 A=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 TA=1>end|_,_/_/_>->=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 V=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 V=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 TV=1>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 Tb=ready1>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 Ta=none>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 Ta=none>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 TV=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 TV=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 Ta=none>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 Ta=none>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 A=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 TA=1>end|_,_/_/_>->=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 V=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 V=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 Tb=ready1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 Ta=none>end|_,_/_/_>->=>_,_/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 A=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 TA=1>end|_,_/_/_>->=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 V=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 TV=1>end|_,_/_/_>->=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none>end|_,_/_/_>->=>_,_/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1>end|_,_/_/_>->=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy>end|_,_/_/_>->=>=>=>heavy,heavy/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3>end|_,_/_/_>->=>=>ready3,ready3/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1>end|_,_/_/_>->=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1>end|_,_/_/_>->=>=>_,_/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none A=1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none A=1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none TA=1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none TA=1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none v=heavy act>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none v=heavy act>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none Tv=ready3 act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none Tv=ready3 act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none V=1 act>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none V=1 act>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none TV=1 act>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none TV=1 act>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none Tb=ready1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none Tb=ready1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act A=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act A=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act TA=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act TA=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act v=heavy>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act v=heavy>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act V=1>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act V=1>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act TV=1>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act TV=1>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act Tb=ready1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act Tb=ready1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy Ta=none act>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy Ta=none act>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act Ta=none>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act Ta=none>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 Ta=none act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 Ta=none act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 A=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 A=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 TA=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 TA=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 V=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 V=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 TV=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 TV=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 Ta=none act>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 Ta=none act>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act Ta=none>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act Ta=none>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none A=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none A=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none TA=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none TA=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none v=heavy>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none v=heavy>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none V=1>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none V=1>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none TV=1>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none TV=1>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none Tb=ready1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none Tb=ready1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy Ta=none>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy Ta=none>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 Ta=none>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 Ta=none>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none A=1 act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none A=1 act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none TA=1 act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none TA=1 act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none v=heavy act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none v=heavy act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none Tv=ready3 act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none Tv=ready3 act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none V=1 act>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none V=1 act>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none TV=1 act>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none TV=1 act>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none Tb=ready1 act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none Tb=ready1 act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act A=1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act A=1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act TA=1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act TA=1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act v=heavy>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act v=heavy>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act V=1>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act V=1>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act TV=1>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act TV=1>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act Tb=ready1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act Tb=ready1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 Ta=none act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 Ta=none act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 A=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 A=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 TA=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 TA=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 V=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 V=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 TV=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 TV=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 Ta=none act>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none A=1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none A=1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none TA=1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none TA=1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none v=heavy>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none v=heavy>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none V=1>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none V=1>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none TV=1>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none TV=1>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none Tb=ready1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none Tb=ready1>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 Ta=none>A=1>end|_,_/_/_>->=>=>heavy,ready0/_1/_>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none A=1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none A=1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none TA=1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none TA=1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none v=heavy act>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none v=heavy act>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none Tv=ready3 act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none Tv=ready3 act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none V=1 act>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none V=1 act>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none TV=1 act>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none TV=1 act>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none Tb=ready1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none Tb=ready1 act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act A=1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act A=1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act TA=1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act TA=1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act v=heavy>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act v=heavy>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act V=1>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act V=1>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act TV=1>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act TV=1>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act Tb=ready1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act Tb=ready1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy Ta=none act>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy Ta=none act>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy A=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy TA=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy V=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy TV=1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act Ta=none>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act Ta=none>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 Ta=none act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 Ta=none act>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 A=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 A=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 TA=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 TA=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 V=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 V=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 TV=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 TV=1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 Ta=none act>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 Ta=none act>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act Ta=none>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act Ta=none>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 Ta=none act>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 A=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 TA=1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 v=heavy act>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 Tv=ready3 act>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 V=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 TV=1 act>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none A=1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none A=1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none TA=1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none TA=1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none v=heavy>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none v=heavy>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none V=1>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none V=1>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none TV=1>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none TV=1>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none Tb=ready1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none Tb=ready1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy Ta=none>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy Ta=none>A=1>end|_,_/_/_>->heavy,ready0/_/ready1>->=>=>heavy,heavy/_1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 Ta=none>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 Ta=none>A=1>end|_,_/_/_>->_,_1/_/ready1>->=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none A=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none A=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none TA=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none TA=1>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none v=heavy>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none v=heavy>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none Tv=ready3>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none V=1>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none V=1>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none TV=1>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none TV=1>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none Tb=ready1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none Tb=ready1>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy Ta=none>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy Ta=none>A=1>end|_,_/_/_>->heavy,ready0/_/_>->=>=>heavy,heavy/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy A=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy TA=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy V=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy TV=1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy Tb=ready1>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 Ta=none>A=1>end|_,_/_/_>->=>=>ready3,ready3/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 A=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 TA=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 V=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 TV=1>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 Ta=none>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 Ta=none>A=1>end|_,_/_/_>->_,_1/_/_>->=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none>A=1>end|_,_/_/_>->=>=>_,_/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy>A=1>end|_,_/_/_>->=>=>=>=>heavy,heavy/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3>A=1>end|_,_/_/_>->=>=>=>ready3,ready3/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1>A=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1>A=1>end|_,_/_/_>->=>=>=>_,_/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none A=1 act>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none A=1 act>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none TA=1 act>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none TA=1 act>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none v=heavy act>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none v=heavy act>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none Tv=ready3 act>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none Tv=ready3 act>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none V=1 act>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none V=1 act>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none TV=1 act>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none TV=1 act>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none Tb=ready1 act>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none Tb=ready1 act>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act A=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act A=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act TA=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act TA=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act v=heavy>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act v=heavy>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act Tv=ready3>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act Tv=ready3>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act V=1>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act V=1>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act TV=1>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act TV=1>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Ta=none act Tb=ready1>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Ta=none act Tb=ready1>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 Ta=none act>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 Ta=none act>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>A=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>A=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 Ta=none act>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 Ta=none act>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TA=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TA=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy Ta=none act>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy Ta=none act>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act Ta=none>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act Ta=none>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>v=heavy act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>v=heavy act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 A=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 A=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 TA=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 TA=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 V=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 V=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 TV=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 TV=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tv=ready3 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tv=ready3 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 Ta=none act>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 Ta=none act>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act Ta=none>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act Ta=none>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>V=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>V=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>TV=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>TV=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>Tb=ready1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>Tb=ready1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none A=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none A=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none TA=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none TA=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none v=heavy>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none v=heavy>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none Tv=ready3>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none Tv=ready3>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none V=1>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none V=1>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none TV=1>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none TV=1>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Ta=none Tb=ready1>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Ta=none Tb=ready1>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act A=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act A=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TA=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TA=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy Ta=none>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy Ta=none>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act v=heavy Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act v=heavy Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tv=ready3 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tv=ready3 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 Ta=none>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 Ta=none>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act V=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act V=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act TV=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act TV=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p>act Tb=ready1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p>act Tb=ready1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none A=1 act>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none A=1 act>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none TA=1 act>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none TA=1 act>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none v=heavy act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none v=heavy act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none Tv=ready3 act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none Tv=ready3 act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none V=1 act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none V=1 act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none TV=1 act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none TV=1 act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none Tb=ready1 act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none Tb=ready1 act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act A=1>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act A=1>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act TA=1>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act TA=1>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act v=heavy>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act v=heavy>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act Tv=ready3>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act Tv=ready3>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act V=1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act V=1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act TV=1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act TV=1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Ta=none act Tb=ready1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Ta=none act Tb=ready1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 Ta=none act>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 Ta=none act>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act Ta=none>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act Ta=none>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>A=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>A=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 Ta=none act>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 Ta=none act>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act Ta=none>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act Ta=none>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TA=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TA=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>v=heavy act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>v=heavy act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 A=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 A=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 TA=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 TA=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 V=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 V=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 TV=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 TV=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tv=ready3 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tv=ready3 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>V=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>V=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>TV=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>TV=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 Ta=none act>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>Tb=ready1 act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>Tb=ready1 act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none A=1>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none A=1>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none TA=1>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none TA=1>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none v=heavy>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none v=heavy>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none Tv=ready3>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none Tv=ready3>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none V=1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none V=1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none TV=1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none TV=1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Ta=none Tb=ready1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Ta=none Tb=ready1>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 Ta=none>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 Ta=none>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act A=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act A=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 Ta=none>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 Ta=none>V=1>end|_,_/_/_>->=>=>heavy,ready01/_1/_>=>heavy,heavy1/_1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TA=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TA=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act v=heavy Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act v=heavy Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tv=ready3 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tv=ready3 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act V=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act V=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act TV=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act TV=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 Ta=none>V=1>end|_,_/_/_>->=>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p v=heavy>act Tb=ready1 TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p v=heavy>act Tb=ready1 TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none A=1 act>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none A=1 act>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none TA=1 act>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none TA=1 act>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none v=heavy act>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none v=heavy act>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none Tv=ready3 act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none Tv=ready3 act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none V=1 act>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none V=1 act>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none TV=1 act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none TV=1 act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none Tb=ready1 act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none Tb=ready1 act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act A=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act A=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act TA=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act TA=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act v=heavy>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act v=heavy>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act Tv=ready3>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act Tv=ready3>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act V=1>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act V=1>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act TV=1>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act TV=1>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Ta=none act Tb=ready1>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Ta=none act Tb=ready1>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 Ta=none act>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 Ta=none act>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>A=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>A=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 Ta=none act>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 Ta=none act>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TA=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TA=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy Ta=none act>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy Ta=none act>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy A=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy TA=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy V=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy TV=1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act Ta=none>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act Ta=none>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>v=heavy act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>v=heavy act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 A=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 A=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 TA=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 TA=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 V=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 V=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 TV=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 TV=1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tv=ready3 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tv=ready3 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 Ta=none act>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 Ta=none act>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act Ta=none>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act Ta=none>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>V=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>V=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>TV=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>TV=1 act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 Ta=none act>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 A=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 TA=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 v=heavy act>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 Tv=ready3 act>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 V=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 TV=1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>Tb=ready1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>Tb=ready1 act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none A=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none A=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none TA=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none TA=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none v=heavy>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none v=heavy>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none Tv=ready3>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none Tv=ready3>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none V=1>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none V=1>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none TV=1>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none TV=1>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Ta=none Tb=ready1>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Ta=none Tb=ready1>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act A=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act A=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TA=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TA=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy Ta=none>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy Ta=none>V=1>end|_,_/_/_>->heavy,ready0/_/ready1>heavy,ready01/_/ready1>=>=>heavy,heavy1/_/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act v=heavy Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act v=heavy Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>ready3,ready31/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tv=ready3 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tv=ready3 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 Ta=none>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 Ta=none>V=1>end|_,_/_/_>->_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act V=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act V=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act TV=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act TV=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/ready1>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p Tb=ready1>act Tb=ready1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p Tb=ready1>act Tb=ready1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none A=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none A=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none TA=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none TA=1>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none v=heavy>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none v=heavy>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none Tv=ready3>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none Tv=ready3>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none V=1>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none V=1>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none TV=1>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none TV=1>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none Tb=ready1>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none Tb=ready1>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 Ta=none>V=1>end|_,_/_/_>->=>=>_,_1/_1/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy Ta=none>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy Ta=none>V=1>end|_,_/_/_>->heavy,ready0/_/_>heavy,ready01/_/_>=>=>heavy,heavy1/_/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy A=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy TA=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p1/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy V=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy TV=1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy Tb=ready1>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>ready3,ready31/_/_>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 A=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 TA=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 V=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 TV=1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 Ta=none>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 Ta=none>V=1>end|_,_/_/_>->_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1 Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>_,_1/_/ready1>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1 TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Ta=none>V=1>end|_,_/_/_>->=>_,_1/_/_>=>=>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>A=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TA=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p1/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
sh|a=p act>v=heavy>V=1>end|_,_/_/_>->=>=>=>=>heavy,heavy1/p/_>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tv=ready3>V=1>end|_,_/_/_>->=>=>=>ready3,ready31/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>V=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>TV=1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/_>=>=>=>=>=>=>=>=>=>=>=
si|a=p act>Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=
sh|a=p act>Tb=ready1>V=1>end|_,_/_/_>->=>=>=>_,_1/p/ready1>=>=>=>=>=>=>=>=>=>=>=";
    }
}
