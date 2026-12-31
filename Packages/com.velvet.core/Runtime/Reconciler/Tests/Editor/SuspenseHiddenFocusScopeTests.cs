using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what focus scopes do about elements a Suspense hides again: a hidden scope contains nothing, and a scope
    /// still shown gives focus only to what is shown in it.
    /// </summary>
    [TestFixture]
    internal sealed class SuspenseHiddenFocusScopeTests : PanelTestBase
    {
        private static readonly List<string> s_events = new();
        private static readonly FiberEventBinding[] s_leaving =
        {
            new FocusOutBinding { Handler = _ => s_events.Add("focusout") },
            new BlurBinding { Handler = _ => s_events.Add("blur") },
        };

        private static Func<VNode[]> s_content;
        private static VisualElement s_fallback;
        private static StateUpdater<int> s_setOwn;
        private static VelvetTaskCompletionSource<int> s_pending;

        public override void SetUp()
        {
            base.SetUp();
            s_content = null;
            s_fallback = null;
            s_setOwn = default;
            s_pending = new VelvetTaskCompletionSource<int>();
            s_events.Clear();
        }

        // GREEN_ON_BASE(characterization): the base blurs the hidden element in the commit that hides it, ahead of the fallback's layout effect.
        // The landing then has no element it came from for the hidden scope to pull it back to.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_FocusInAContainedScope_When_ASuspenseHidesItAndItsFallbackTakesTheFocus_Then_TheFallbackKeepsIt(bool range)
        {
            // Arrange
            Mount(() => new VNode[]
            {
                V.Suspense(fallback: V.Component(FocusingFallback),
                    children: new VNode[] { Contained(range, "member"), V.Component(Reader, key: "reader") }),
            });
            Focus("member");

            // Act
            Suspend();

            // Assert
            Assert.That(Focused, Is.EqualTo("fallback"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_FocusInAContainedScope_When_ASuspenseHidesIt_Then_ItsMemberBlursOnce(bool range)
        {
            // Arrange
            Mount(() => new VNode[] { Suspending(Contained(range, "member")) });
            Focus("member");
            s_events.Clear();

            // Act
            Suspend();
            for (var frame = 0; frame < 3; frame++)
            {
                EditorPanelTestHelpers.DriveSchedulerOnce(_window.rootVisualElement.panel);
                ForcePanelUpdate(_window.rootVisualElement.panel);
            }

            // Assert
            Assert.That(string.Join(" ", s_events), Is.EqualTo("focusout blur"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AContainedScopeInsideAnother_When_ASuspenseHidesTheInnerOne_Then_TheOuterOneTakesTheFocusBack(bool range)
        {
            // Arrange
            Mount(() => new VNode[]
            {
                Scope(range, contain: true, children: new VNode[]
                {
                    Suspending(Contained(range, "member")),
                    V.Button(name: "shown"),
                }),
            });
            Focus("member");

            // Act
            Suspend();
            ForcePanelUpdate(_window.rootVisualElement.panel);
            EditorPanelTestHelpers.DriveSchedulerOnce(_window.rootVisualElement.panel);

            // Assert
            Assert.That(Focused, Is.EqualTo("shown"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AContainedScopeWhoseFocusedMemberASuspenseHides_When_FocusEscapesBeforeALayoutPass_Then_AShownMemberTakesIt(bool range)
        {
            // Arrange
            Mount(() => new VNode[]
            {
                Scope(range, contain: true, children: new VNode[] { Suspending(Box("member")), V.Button(name: "shown") }),
                V.Button(name: "outside"),
            });
            Focus("member");
            Suspend();

            // Act
            _window.rootVisualElement.Q("outside").Focus();

            // Assert
            Assert.That(Focused, Is.EqualTo("shown"));
        }

        [Test]
        public void Given_FocusClearedInAContainedScope_When_ASuspenseHidesItBeforeTheNextTick_Then_NothingTakesTheFocusBack()
        {
            // Arrange
            Mount(() => new VNode[] { Suspending(Contained(false, "member")) });
            Focus("member");
            var held = Focused;
            _window.rootVisualElement.Q("member").Blur();
            Suspend();

            // Act
            EditorPanelTestHelpers.DriveSchedulerOnce(_window.rootVisualElement.panel);

            // Assert
            Assert.That(held == "member" ? Focused : "never held", Is.EqualTo("nothing"));
        }

        [Test]
        public void Given_FocusInAContainedScope_When_FocusLandsInANewerScopeASuspenseHides_Then_TheShownScopeTakesItBack()
        {
            // Arrange
            Mount(() => new VNode[]
            {
                Scope(false, contain: true, children: new VNode[] { V.Button(name: "shown") }),
                Suspending(Contained(false, "member")),
            });
            Focus("shown");
            Suspend();

            // Act
            _window.rootVisualElement.Q("member").Focus();

            // Assert
            Assert.That(Focused, Is.EqualTo("shown"));
        }

        [Test]
        public void Given_ASingleTabStopGroupWhoseLastUsedMemberASuspenseHides_When_TabEntersIt_Then_AShownMemberTakesFocus()
        {
            // Arrange
            Mount(() => new VNode[]
            {
                V.Button(name: "outside"),
                Scope(false, contain: false, children: new VNode[] { Suspending(Box("member")), V.Button(name: "shown") }),
            });
            Focus("member");
            Suspend();
            ForcePanelUpdate(_window.rootVisualElement.panel);
            Focus("outside");

            // Act
            using (var move = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Next))
            {
                move.target = _window.rootVisualElement.Q("outside");
                move.target.SendEvent(move);
            }

            // Assert
            Assert.That(Focused, Is.EqualTo("shown"));
        }

        private string Focused
            => (_window.rootVisualElement.panel.focusController.focusedElement as VisualElement)?.name ?? "nothing";

        private void Mount(Func<VNode[]> content)
        {
            s_content = content;
            _mounted = V.Mount(_window.rootVisualElement, V.Component(Host, key: "host"));
            ForcePanelUpdate(_window.rootVisualElement.panel);
        }

        private void Focus(string name)
        {
            _window.Focus();
            _window.rootVisualElement.Q(name).Focus();
            ForcePanelUpdate(_window.rootVisualElement.panel);
        }

        private void Suspend()
        {
            s_setOwn.Invoke(1);
            _mounted.FlushStateForTest();
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        // The member is below the element the Suspense hides, whose own display is what canGrabFocus does not read.
        private static VNode Box(string member)
            => V.Div(key: "box", children: new VNode[] { V.Button(name: member, events: s_leaving) });

        private static VNode Contained(bool range, string member)
            => Scope(range, contain: true, children: new[] { Box(member) });

        private static VNode Scope(bool range, bool contain, VNode[] children)
            => range
                ? V.FocusScope(key: "scope", contain: contain, singleTabStop: !contain, children: children)
                : FocusScopeElement.Div(key: "scope", contain: contain, singleTabStop: !contain, children: children);

        private static VNode Suspending(VNode child)
            => V.Suspense(fallback: V.Label(text: "loading"),
                children: new[] { child, V.Component(Reader, key: "reader") });

        [Component(Compiler = false)]
        private static VNode Host() => V.Div(children: s_content());

        [Component]
        private static VNode Reader()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_setOwn = setOwn;
            var value = Hooks.Use<int>(_ => own == 0 ? VelvetTask.FromResult(0) : s_pending.Task, own);
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode FocusingFallback()
        {
            Hooks.UseLayoutEffect(() =>
            {
                s_fallback.Focus();
                return (Action)null;
            }, Array.Empty<object>());
            return V.Button(name: "fallback", refCallback: element =>
            {
                s_fallback = element;
                return null;
            });
        }
    }
}
