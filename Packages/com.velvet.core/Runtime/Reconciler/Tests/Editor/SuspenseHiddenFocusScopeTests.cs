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
        private static StateUpdater<int> s_setOther;
        private static StateUpdater<int> s_renderHost;
        private static bool s_modalShown;
        private static VelvetTaskCompletionSource<int> s_pending;

        public override void SetUp()
        {
            base.SetUp();
            s_content = null;
            s_fallback = null;
            s_setOwn = default;
            s_setOther = default;
            s_renderHost = default;
            s_modalShown = false;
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
            Tab();

            // Assert
            Assert.That(Focused, Is.EqualTo("shown"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AContainedScopeRevealedAfterItsHideTookTheFocus_When_FocusLandsOutside_Then_ItsMemberTakesItBack(bool range)
        {
            // Arrange
            Mount(() => new VNode[] { V.Button(name: "outside"), Suspending(Contained(range, "member")) });
            Focus("member");
            SuspendUntilTheBlur();
            Reveal();
            var revealed = Focused;

            // Act
            _window.rootVisualElement.Q("outside").Focus();

            // Assert
            Assert.That(revealed == "nothing" ? Focused : "moved at the reveal", Is.EqualTo("member"));
        }

        [Test]
        public void Given_AContainedScopeWhoseMemberASuspenseItselfHid_When_FocusLandsOutsideAheadOfTheStylePassBehindTheReveal_Then_TheMemberTakesItBack()
        {
            // Arrange
            Mount(() => new VNode[]
            {
                V.Button(name: "outside"),
                Scope(false, contain: true, children: new VNode[] { Suspending(V.Button(key: "member", name: "member")) }),
            });
            Focus("member");
            SuspendUntilTheBlur();
            RevealWithoutATick();
            var member = _window.rootVisualElement.Q("member");
            var focusable = member.canGrabFocus;

            // Act
            _window.rootVisualElement.Q("outside").Focus();

            // Assert
            Assert.That(focusable ? "already styled" : Focused, Is.EqualTo("member"));
        }

        [Test]
        public void Given_ARevealedContainedScopeThatRegainedTheFocusAndLostItToANewerOne_When_TheNewerOneIsGoneAndFocusLandsOutside_Then_ItStaysThere()
        {
            // Arrange
            s_modalShown = true;
            Mount(() => new VNode[]
            {
                V.Button(name: "outside"),
                Suspending(Contained(false, "member")),
                s_modalShown
                    ? FocusScopeElement.Div(key: "newer", contain: true, children: new VNode[] { V.Button(name: "newer") })
                    : null,
            });
            Focus("member");
            SuspendUntilTheBlur();
            var before = Focused;
            Reveal();
            Focus("member");
            before += " " + Focused;
            Focus("newer");
            before += " " + Focused;
            s_modalShown = false;
            RenderHost();
            EditorPanelTestHelpers.DriveSchedulerOnce(_window.rootVisualElement.panel);
            before += " " + Focused;

            // Act
            _window.rootVisualElement.Q("outside").Focus();

            // Assert
            Assert.That(before == "nothing member newer nothing" ? Focused : "was " + before, Is.EqualTo("outside"));
        }

        [Test]
        public void Given_AShownContainedScopeWhoseOnlyMemberASuspenseHidAndRevealed_When_FocusLandsOutside_Then_TheMemberTakesItBack()
        {
            // Arrange
            Mount(() => new VNode[]
            {
                V.Button(name: "outside"),
                Scope(false, contain: true, children: new VNode[] { Suspending(Box("member")) }),
            });
            Focus("member");
            SuspendUntilTheBlur();
            Reveal();
            var revealed = Focused;

            // Act
            _window.rootVisualElement.Q("outside").Focus();

            // Assert
            Assert.That(revealed == "nothing" ? Focused : "moved at the reveal", Is.EqualTo("member"));
        }

        [Test]
        public void Given_AContainedScopeRevealedAfterItsHideTookTheFocus_When_TabMovesFromNothing_Then_FocusGoesInside()
        {
            // Arrange
            Mount(() => new VNode[] { V.Button(name: "outside"), Suspending(Contained(false, "member")) });
            Focus("member");
            SuspendUntilTheBlur();
            Reveal();
            var revealed = Focused;

            // Act
            Tab();

            // Assert
            Assert.That(revealed == "nothing" ? Focused : "moved at the reveal", Is.EqualTo("member"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AContainedScopeBlurredWhileASuspenseHidIt_When_ItUnmounts_Then_TheFocusIsRestored(bool revealed)
        {
            // Arrange
            MountAModalThatLosesTheFocusToAHide();
            if (revealed) Reveal();
            var before = Focused;
            s_modalShown = false;

            // Act
            RenderHost();

            // Assert
            Assert.That(before == "nothing" ? Focused : "held by " + before, Is.EqualTo("opener"));
        }

        [Test]
        public void Given_AHiddenContainedScopeThatLostTheFocus_When_AHandlerFocusesAnElementAndUnmountsIt_Then_ThatElementKeepsTheFocus()
        {
            // Arrange
            MountAModalThatLosesTheFocusToAHide();
            var root = _window.rootVisualElement;
            root.RegisterCallback<KeyDownEvent>(_ =>
            {
                root.Q("outside").Focus();
                s_modalShown = false;
                s_renderHost.Invoke(count => count + 1);
                _mounted.FlushStateForTest();
            });

            // Act
            using (var key = KeyDownEvent.GetPooled('\0', UnityEngine.KeyCode.A, UnityEngine.EventModifiers.None))
            {
                key.target = root;
                root.SendEvent(key);
            }

            // Assert
            Assert.That(root.Q("member") == null ? Focused : "still mounted", Is.EqualTo("outside"));
        }

        [Test]
        public void Given_FocusMovedOutsideWhileASuspenseHidAContainedScope_When_ItIsRevealed_Then_TheFocusStaysOutside()
        {
            // Arrange
            Mount(() => new VNode[] { V.Button(name: "outside"), Suspending(Contained(false, "member")) });
            Focus("member");
            SuspendUntilTheBlur();
            Focus("outside");

            // Act
            Reveal();

            // Assert
            Assert.That(Focused, Is.EqualTo("outside"));
        }

        [Test]
        public void Given_AContainedScopeThatLostTheFocusToItsFallback_When_FocusLandsOutsideAfterTheReveal_Then_ItsMemberTakesItBack()
        {
            // Arrange
            Mount(() => new VNode[]
            {
                V.Button(name: "outside"),
                V.Suspense(fallback: V.Component(FocusingFallback),
                    children: new VNode[] { Contained(false, "member"), V.Component(Reader, key: "reader") }),
            });
            Focus("member");
            Suspend();
            var before = Focused;
            Reveal();
            before += " " + Focused;

            // Act
            _window.rootVisualElement.Q("outside").Focus();

            // Assert
            Assert.That(before == "fallback nothing" ? Focused : "was " + before, Is.EqualTo("member"));
        }

        [Test]
        public void Given_AContainedScopeRevealedAfterItsHideTookTheFocus_When_AnUnrelatedSuspenseHidesAndReveals_Then_NothingTakesTheFocus()
        {
            // Arrange
            Mount(() => new VNode[]
            {
                Suspending(Contained(false, "member")),
                V.Suspense(key: "unrelated", fallback: V.Label(text: "loading"),
                    children: new VNode[] { V.Button(name: "other"), V.Component(OtherReader, key: "reader") }),
            });
            Focus("member");
            var held = Focused;
            SuspendUntilTheBlur();
            Reveal();
            s_pending = new VelvetTaskCompletionSource<int>();
            s_setOther.Invoke(1);
            _mounted.FlushStateForTest();
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            ForcePanelUpdate(_window.rootVisualElement.panel);
            EditorPanelTestHelpers.DriveSchedulerOnce(_window.rootVisualElement.panel);

            // Act
            Reveal();

            // Assert
            Assert.That(held == "member" ? Focused : "never held", Is.EqualTo("nothing"));
        }

        [TestCase(true, "")]
        [TestCase(false, "")]
        [TestCase(false, "z-10")]
        public void Given_WhatASuspenseHides_When_TabReachesIt_Then_FocusMovesOnPastIt(bool inAGroup, string className)
        {
            // Arrange
            VNode hidden = className == "" ? Box("member") : V.Button(key: "member", name: "member", className: className);
            Mount(() => new VNode[]
            {
                V.Button(name: "outside"),
                Suspending(inAGroup ? Scope(false, contain: false, children: new VNode[] { hidden }) : hidden),
                V.Button(name: "after"),
            });
            Focus("outside");
            Suspend();

            // Act
            Tab();

            // Assert
            Assert.That(Focused, Is.EqualTo("after"));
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

        private void MountAModalThatLosesTheFocusToAHide()
        {
            s_modalShown = false;
            Mount(() => new VNode[]
            {
                V.Button(name: "opener"),
                V.Button(name: "outside"),
                s_modalShown ? Suspending(FocusScopeElement.Div(key: "scope", contain: true, singleTabStop: false,
                    restoreFocus: true, children: new[] { Box("member") })) : null,
            });
            Focus("opener");
            s_modalShown = true;
            RenderHost();
            Focus("member");
            SuspendUntilTheBlur();
        }

        private void SuspendUntilTheBlur()
        {
            Suspend();
            ForcePanelUpdate(_window.rootVisualElement.panel);
            EditorPanelTestHelpers.DriveSchedulerOnce(_window.rootVisualElement.panel);
        }

        private void RevealWithoutATick()
        {
            s_pending.TrySetResult(1);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            _mounted.FlushStateForTest();
        }

        private void Reveal()
        {
            RevealWithoutATick();
            EditorPanelTestHelpers.DriveSchedulerOnce(_window.rootVisualElement.panel);
        }

        private void RenderHost()
        {
            s_renderHost.Invoke(count => count + 1);
            _mounted.FlushStateForTest();
            ForcePanelUpdate(_window.rootVisualElement.panel);
        }

        private void Tab()
        {
            using var move = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Next);
            move.target = _window.rootVisualElement.panel.focusController.focusedElement ?? _window.rootVisualElement;
            move.target.SendEvent(move);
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
        private static VNode Host()
        {
            var (_, render) = Hooks.UseState(0);
            s_renderHost = render;
            return V.Div(children: s_content());
        }

        [Component]
        private static VNode Reader()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_setOwn = setOwn;
            var value = Hooks.Use<int>(_ => own == 0 ? VelvetTask.FromResult(0) : s_pending.Task, own);
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode OtherReader()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_setOther = setOwn;
            Hooks.Use<int>(_ => own == 0 ? VelvetTask.FromResult(0) : s_pending.Task, own);
            return V.Label(text: "other");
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
