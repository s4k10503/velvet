#nullable enable
using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that an update reaching a component only below the <c>V.Suspense</c> that hides it has that Suspense render its
    /// children again, whatever the update comes from, and show them where nothing suspends any longer although the read
    /// they were hidden for never settles.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenPrimaryOwnUpdateTests
    {
        private const string Pending = "pending";

        private sealed class KeyStore : Store<string>
        {
            internal KeyStore() : base("none") { }

            internal void Set(string key) => SetState(_ => key);

            protected override void ResetCore() => Set("none");
        }

        private static readonly ComponentContext<string> s_context = new("none");
        private static VelvetTaskCompletionSource<int> s_never = null!;
        private static StateUpdater<string> s_setKey;
        private static TransitionStarter s_start;
        private static KeyStore s_store = null!;

        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_never = new VelvetTaskCompletionSource<int>();
            s_store = new KeyStore();
        }

        [TearDown]
        public void TearDown() => s_store.Dispose();

        private static VNode Read(string key)
        {
            Hooks.Use(() => key == Pending ? s_never.Task : VelvetTask.FromResult(0), key);
            return V.Label(text: key);
        }

        [Component]
        private static VNode ReadsItsState()
        {
            var (key, setKey) = Hooks.UseState("none");
            s_setKey = setKey;
            return Read(key);
        }

        [Component]
        private static VNode ReadsAStore() => Read(Hooks.UseStore(s_store, static key => key));

        [Component(Memoize = true)]
        private static VNode ReadsAContext() => Read(Hooks.UseContext(s_context));

        [Component(Memoize = true)]
        private static VNode SuspenseOver(string source)
            => source == "context in an element"
                ? V.Div(children: new[] { SuspenseHolding("context") })
                : SuspenseHolding(source);

        private static VNode SuspenseHolding(string source)
            => V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[]
            {
                source switch
                {
                    "store" => V.Component(ReadsAStore, key: "reader"),
                    "context" => V.Component(ReadsAContext, key: "reader"),
                    _ => V.Component(ReadsItsState, key: "reader"),
                },
            });

        [Component]
        private static VNode Starter()
        {
            (_, s_start) = Hooks.UseTransition();
            return V.Div();
        }

        [Component]
        private static VNode Host(string source)
        {
            if (!source.StartsWith("context")) return V.Component(SuspenseOver, source, key: "suspense");
            var (key, setKey) = Hooks.UseState("none");
            s_setKey = setKey;
            return V.Provider(s_context, key, new VNode[] { V.Component(SuspenseOver, source, key: "suspense") });
        }

        private string ShownAfterHidingAnd(string source, Action<string> update, Action<string>? last = null)
        {
            using var mounted = V.Mount(_root, V.Component(Host, source, key: "host"));
            mounted.DrainForTest();
            update(Pending);
            mounted.DrainForTest();
            (last ?? update)("ready");
            mounted.DrainForTest();
            mounted.GetSchedulerForTest().DrainDelayedForTest();
            return string.Join(" ", _root.Query<Label>().Where(static label => label.style.display != DisplayStyle.None)
                .ToList().ConvertAll(static label => label.text));
        }

        [Test]
        public void Given_AHiddenComponent_When_ItsOwnStateStopsThePendingRead_Then_TheChildrenAreShownAtOnce()
        {
            // Act
            var shown = ShownAfterHidingAnd("state", static key => s_setKey.Invoke(key));

            // Assert
            Assert.That(shown, Is.EqualTo("ready"));
        }

        [Test]
        public void Given_AHiddenComponent_When_AStoreStopsThePendingRead_Then_TheChildrenAreShownAtOnce()
        {
            // Act
            var shown = ShownAfterHidingAnd("store", static key => s_store.Set(key));

            // Assert
            Assert.That(shown, Is.EqualTo("ready"));
        }

        // GREEN_ON_BASE(characterization): the base already renders the Suspense on its way to the consumer.
        // FiberPendingWork.Below answering false reddens it.
        [Test]
        public void Given_AHiddenComponent_When_AContextAboveItsSuspenseStopsThePendingRead_Then_TheChildrenAreShownAtOnce()
        {
            // Act
            var shown = ShownAfterHidingAnd("context", static key => s_setKey.Invoke(key));

            // Assert
            Assert.That(shown, Is.EqualTo("ready"));
        }

        // GREEN_ON_BASE(characterization): the base renders the Suspense on its way to the consumer here too.
        [Test]
        public void Given_AHiddenComponentUnderAnElement_When_AContextAboveItsSuspenseStopsThePendingRead_Then_TheChildrenAreShownAtOnce()
        {
            // Act
            var shown = ShownAfterHidingAnd("context in an element", static key => s_setKey.Invoke(key));

            // Assert
            Assert.That(shown, Is.EqualTo("ready"));
        }

        [Test]
        public void Given_AHiddenComponent_When_ATransitionStopsThePendingRead_Then_TheChildrenAreShownAtOnce()
        {
            // Arrange — the starter's component is in another tree, so its own renders reach nothing of the Suspense
            using var starter = V.Mount(new VisualElement(), V.Component(Starter));

            // Act
            var shown = ShownAfterHidingAnd("state", static key => s_setKey.Invoke(key),
                static key => s_start.Invoke(() => s_setKey.Invoke(key)));

            // Assert
            Assert.That(shown, Is.EqualTo("ready"));
        }
    }
}
