#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins which transitions' updates and which deferred values a render of the children of a <c>V.Suspense</c> showing
    /// its fallback takes up: those an earlier render of them that suspended took up, and no other.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenPrimaryLanesTests
    {
        // Enough for an update, the transition behind it and the deferred render that one asks for.
        private const int DrainsPerEvent = 4;

        private static readonly Dictionary<string, VelvetTaskCompletionSource<int>> s_reads = new();
        private static readonly Dictionary<string, StateUpdater<string>> s_set = new();
        private static readonly List<string> s_rendered = new();
        private static TransitionStarter s_start;
        private static VelvetTaskCompletionSource<int>? s_action;

        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_reads.Clear();
            s_set.Clear();
            s_rendered.Clear();
        }

        // An action left in flight would hold back the transitions of the tests behind this one.
        [TearDown]
        public void TearDown()
        {
            s_action?.TrySetResult(1);
            s_action = null;
        }

        // A key that starts with "ready", or is "none", is read at once.
        private static void Read(string key)
            => Hooks.Use(() =>
            {
                if (key == "none" || key.StartsWith("ready", System.StringComparison.Ordinal)) return VelvetTask.FromResult(0);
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
        private static VNode ReadsItsState((string Name, string First) props)
        {
            var (key, setKey) = Hooks.UseState(props.First);
            s_set[props.Name] = setKey;
            Read(key);
            return V.Label(text: props.Name + ":" + key);
        }

        [Component(Compiler = false)]
        private static VNode ReadsADeferredValue()
        {
            var (value, setValue) = Hooks.UseState("none");
            s_set["v"] = setValue;
            var deferred = Hooks.UseDeferredValue(value, "ready0");
            s_rendered.Add(value + "," + deferred);
            Read(deferred);
            return V.Label(text: value + "," + deferred);
        }

        [Component(Compiler = false)]
        private static VNode TwoReadersBesideADeferredOne()
            => V.Suspense(fallback: V.Label(text: "-"), children: new VNode[]
            {
                V.Component(ReadsADeferredValue, key: "v"),
                V.Component(ReadsItsState, ("a", "none"), key: "a"),
                V.Component(ReadsItsState, ("b", "none"), key: "b"),
            });

        [Component(Compiler = false)]
        private static VNode ReadsAnInitialValueFirst()
        {
            var deferred = Hooks.UseDeferredValue("ready1", "initial");
            Read(deferred);
            return V.Label(text: deferred);
        }

        [Component(Compiler = false)]
        private static VNode MountsASuspenseOnceTold()
        {
            var (told, setTold) = Hooks.UseState("none");
            s_set["told"] = setTold;
            return told == "none" ? V.Div() : V.Suspense(
                fallback: V.Label(text: "-"), children: new VNode[] { V.Component(ReadsAnInitialValueFirst) });
        }

        [Component(Compiler = false)]
        private static VNode AReaderBesideASuspenseToMount()
            => V.Div(children: new VNode[]
            {
                V.Component(ReadsItsState, ("z", "none"), key: "z"),
                V.Component(MountsASuspenseOnceTold, key: "s"),
            });

        [Component(Compiler = false)]
        private static VNode AFallbackThatDefers() => V.Label(text: Hooks.UseDeferredValue("late", "early"));

        [Component(Compiler = false)]
        private static VNode ADeferredReaderBehindAPendingOne()
        {
            var (shown, setShown) = Hooks.UseState("");
            s_set["shown"] = setShown;
            if (shown == "") return V.Div();
            return V.Suspense(fallback: V.Component(AFallbackThatDefers), children: new VNode[]
            {
                V.Component(ReadsItsState, ("a", "p"), key: "a"),
                V.Component(ReadsADeferredValue, key: "v"),
            });
        }

        [Component(Compiler = false)]
        private static VNode MountsWhereItsOwnDeferredValueArrives()
        {
            var (key, setKey) = Hooks.UseState("");
            s_set["key"] = setKey;
            var deferred = Hooks.UseDeferredValue(key);
            return V.Div(children: new VNode?[] { deferred == "" ? null : V.Component(DefersItsProp, deferred) });
        }

        [Component(Compiler = false)]
        private static VNode DefersItsProp(string value)
        {
            var deferred = Hooks.UseDeferredValue(value, "first");
            s_rendered.Add(value + "," + deferred);
            return V.Label(text: deferred);
        }

        // Where the state named "key" is held.
        internal enum Holder { RendersTheSuspense, IsAbove, IsAboveAReaderToo, IsBeside }

        [Component(Compiler = false)]
        private static VNode HoldsAStateAroundASuspense(Holder holder)
        {
            var (key, setKey) = Hooks.UseState("none");
            if (holder != Holder.IsBeside) s_set["key"] = setKey;
            return holder switch
            {
                Holder.RendersTheSuspense => ReadersOf(key),
                Holder.IsAbove => V.Div(children: new VNode[] { V.Component(RendersReadersOf, key) }),
                Holder.IsAboveAReaderToo => V.Div(children: new VNode[]
                {
                    V.Component(RendersReadersOf, key), V.Component(ReadsItsProp, key),
                }),
                _ => V.Div(children: new VNode[]
                {
                    V.Component(RendersReadersOf, key), V.Component(ReadsItsState, ("key", "none")),
                }),
            };
        }

        [Component(Compiler = false)]
        private static VNode DefersAKeyAroundASuspense()
        {
            var (key, setKey) = Hooks.UseState("none");
            s_set["key"] = setKey;
            var deferred = Hooks.UseDeferredValue(key);
            return V.Suspense(fallback: V.Label(text: "-"), children: new VNode[]
            {
                V.Component(ReadsItsProp, deferred, key: "key"),
                V.Component(ReadsItsStateBesideAProp, ("a", deferred), key: "a"),
            });
        }

        [Component(Compiler = false)]
        private static VNode ReadsItsStateBesideAProp((string Name, string Key) props)
        {
            var (state, setState) = Hooks.UseState("none");
            s_set[props.Name] = setState;
            return V.Label(text: props.Name + ":" + state + "," + props.Key);
        }

        [Component(Compiler = false)]
        private static VNode ReadsItsProp(string key)
        {
            Read(key);
            return V.Label(text: "read:" + key);
        }

        [Component(Compiler = false)]
        private static VNode RendersReadersOf(string key) => ReadersOf(key);

        private static VNode ReadersOf(string key)
            => V.Suspense(fallback: V.Label(text: "-"), children: new VNode[]
            {
                V.Component(ReadsItsPropDeferred, key, key: "v"),
                V.Component(ReadsItsState, ("a", "none"), key: "a"),
            });

        [Component(Compiler = false)]
        private static VNode ReadsItsPropDeferred(string value)
        {
            var deferred = Hooks.UseDeferredValue(value, "ready0");
            Read(deferred);
            return V.Label(text: value + "," + deferred);
        }

        private MountedTree MountBesideTheStarter(VNode tree)
            => V.Mount(_root, V.Fragment(children: new VNode?[] { V.Component(Starter), tree }));

        // One event for each part of steps: "a=q" sets a's state, "Ta=q" does in a transition, "!q" settles that
        // read, and "act" starts an async action and "end" ends it.
        private static void Play(MountedTree mounted, string steps)
        {
            foreach (var step in steps.Split('>'))
            {
                foreach (var part in step.Split(' ')) Do(part);
                Drain(mounted);
            }
        }

        private static void Drain(MountedTree mounted)
        {
            for (var i = 0; i < DrainsPerEvent; i++)
            {
                mounted.DrainForTest();
                mounted.GetSchedulerForTest().DrainDelayedForTest();
            }
        }

        private static void Do(string part)
        {
            if (part[0] == '!')
            {
                s_reads[part.Substring(1)].TrySetResult(1);
                return;
            }
            if (part == "act")
            {
                s_action = new VelvetTaskCompletionSource<int>();
                s_start.Invoke(async () => { await s_action.Task; });
                return;
            }
            if (part == "end")
            {
                s_action!.TrySetResult(1);
                return;
            }
            var inTransition = part[0] == 'T';
            var (name, value) = (part.Substring(inTransition ? 1 : 0).Split('=')[0], part.Split('=')[1]);
            if (inTransition) s_start.Invoke(() => s_set[name].Invoke(value));
            else s_set[name].Invoke(value);
        }

        [TestCase("a=p>v=heavy>a=none", "heavy,ready0 a:none b:none",
            TestName = "Given_ADeferredValueThatSuspendsWhileHidden_When_AnUpdateShowsTheChildren_Then_ItIsTheInitialValue")]
        [TestCase("a=p Tb=ready1>a=none Tb=q", "none,none a:none b:ready1",
            TestName = "Given_ATransitionRenderedWhileHidden_When_AnUpdateComesWithAnotherTransition_Then_OnlyTheRenderedOneIsShown")]
        [TestCase("a=p Tb=ready1>act>a=none", "none,none a:none b:ready1",
            TestName = "Given_ATransitionRenderedWhileHiddenBeforeAnAsyncAction_When_AnUpdateComesDuringTheAction_Then_TheTransitionIsShown")]
        [TestCase("a=p>act>Tb=ready1>a=none", "none,none a:none b:none",
            TestName = "Given_ATransitionOfAHiddenChildDuringAnAsyncAction_When_AnUpdateComesBeforeTheActionEnds_Then_TheChildrenAreShownWithoutTheTransition")]
        [TestCase("a=p>!p Tv=heavy", "heavy,ready0 a:p b:none",
            TestName = "Given_ASuspenseHidingItsChildren_When_TheirReadSettlesWithATransition_Then_TheTransitionRendersFirst")]
        public void WhatTheLastOfTheEventsShows(string events, string shown)
        {
            // Arrange
            using var mounted = MountBesideTheStarter(V.Component(TwoReadersBesideADeferredOne));
            Drain(mounted);

            // Act
            Play(mounted, events);

            // Assert
            Assert.That(_root.DisplayedLabelTexts(" "), Is.EqualTo(shown));
        }

        // GREEN_ON_BASE(characterization): the base renders hidden children for no update.
        // ReconcilerContext.SuspendedPrimaryHere answering SuspendedPrimary in a transition's render too reddens it.
        [Test]
        public void Given_ASuspenseHidingItsChildren_When_ATransitionUpdatesTheOneBehindTheReadThatWaits_Then_ThatOneIsNotRendered()
        {
            // Arrange
            using var mounted = MountBesideTheStarter(V.Component(TwoReadersBesideADeferredOne));
            Drain(mounted);
            Play(mounted, "a=p");

            // Act
            Play(mounted, "Tb=q");

            // Assert
            Assert.That(s_reads.Keys, Is.EquivalentTo(new[] { "p" }));
        }

        [TestCase(Holder.RendersTheSuspense, "heavy", "heavy,ready0 a:p",
            TestName = "Given_ASuspenseHidingItsChildren_When_TheirReadSettlesWithATransitionOfTheComponentRenderingIt_Then_TheTransitionRendersFirst")]
        [TestCase(Holder.IsAbove, "heavy", "heavy,ready0 a:p",
            TestName = "Given_ASuspenseHidingItsChildren_When_TheirReadSettlesWithATransitionAboveTheComponentRenderingIt_Then_TheTransitionRendersFirst")]
        [TestCase(Holder.IsAboveAReaderToo, "heavy", "none,none a:p read:none",
            TestName = "Given_ASuspenseHidingItsChildren_When_TheirReadSettlesWithATransitionThatSuspendsBehindIt_Then_TheyAreShownWithoutTheTransition")]
        [TestCase(Holder.IsAboveAReaderToo, "heavy Ta=q", "none,none a:p read:none",
            TestName = "Given_ASuspenseHidingItsChildren_When_TheirReadSettlesWithATransitionThatSuspendsInAndBehindIt_Then_TheyAreShownWithoutTheTransition")]
        [TestCase(Holder.IsBeside, "ready1", "none,none a:p key:ready1",
            TestName = "Given_ASuspenseHidingItsChildren_When_TheirReadSettlesWithATransitionThatDoesNotReachIt_Then_TheyAreShown")]
        public void WhatATransitionBesideTheReadShows(Holder holder, string key, string shown)
        {
            // Arrange
            using var mounted = MountBesideTheStarter(V.Component(HoldsAStateAroundASuspense, holder));
            Drain(mounted);
            Play(mounted, "a=p");

            // Act
            Play(mounted, "!p Tkey=" + key);

            // Assert
            Assert.That(_root.DisplayedLabelTexts(" "), Is.EqualTo(shown));
        }

        // GREEN_ON_BASE(characterization): the base mounts it with that value too.
        // ReconcilerContext.RendersDeferredWork taking an update's render for a deferred one reddens it.
        [Test]
        public void Given_ASuspenseShownInATransitionWhoseFallbackDefers_When_TheReadSettles_Then_TheChildBehindItMountsWithItsInitialValue()
        {
            // Arrange
            using var mounted = MountBesideTheStarter(V.Component(ADeferredReaderBehindAPendingOne));
            Play(mounted, "Tshown=yes");

            // Act
            Play(mounted, "!p");

            // Assert
            Assert.That(string.Join(" ", s_rendered), Is.EqualTo("none,ready0 none,none"));
        }

        // GREEN_ON_BASE(characterization): the base shows it too. HookUpdateQueueSlot.Process throwing the suspend signal where
        // it leaves an update to the async actions reddens it.
        [Test]
        public void Given_AShownChildHoldingAnUpdateOfAnAsyncAction_When_ADeferredValueReachesItsProps_Then_ItIsShown()
        {
            // Arrange
            using var mounted = MountBesideTheStarter(V.Component(DefersAKeyAroundASuspense));
            Drain(mounted);
            Play(mounted, "act>Ta=ready1");

            // Act
            Play(mounted, "key=ready2");

            // Assert
            Assert.That(_root.DisplayedLabelTexts(" "), Is.EqualTo("read:ready2 a:none,ready2"));
        }

        // FiberWorkLoop.DropsTheDeferredAttempt answering for children never shown reddens it.
        [Test]
        public void Given_ATransitionWaitingForARead_When_AnUpdateMountsASuspenseWhoseChildDefers_Then_TheDeferredValueIsShown()
        {
            // Arrange
            using var mounted = MountBesideTheStarter(V.Component(AReaderBesideASuspenseToMount));
            Play(mounted, "Tz=q");

            // Act
            Play(mounted, "told=yes");

            // Assert
            Assert.That(_root.DisplayedLabelTexts(" "), Is.EqualTo("z:none ready1"));
        }

        [Test]
        public void Given_AComponentThatDefersItsPropWithAnInitialValue_When_ADeferredRenderMountsIt_Then_ItRendersOnceWithTheProp()
        {
            // Arrange
            using var mounted = MountBesideTheStarter(V.Component(MountsWhereItsOwnDeferredValueArrives));

            // Act
            Play(mounted, "key=x");

            // Assert
            Assert.That(string.Join(" ", s_rendered), Is.EqualTo("x,x"));
        }
    }
}
