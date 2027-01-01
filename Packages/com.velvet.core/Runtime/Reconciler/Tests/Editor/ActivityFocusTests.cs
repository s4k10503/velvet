#nullable enable
using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// The focus of what a V.Activity hides: an element out of sight loses it, and a scope out of sight contains nothing.
    /// </summary>
    [TestFixture]
    internal sealed class ActivityFocusTests : PanelTestBase
    {
        private static Func<VNode> s_content = null!;
        private static StateUpdater<bool> s_setHidden;

        [Component(Compiler = false)]
        private static VNode Host()
        {
            var (hidden, setHidden) = Hooks.UseState(false);
            s_setHidden = setHidden;
            return V.Div(children: new VNode[]
            {
                V.Button(name: "outside"),
                V.Activity(hidden ? ActivityMode.Hidden : ActivityMode.Visible, new[] { s_content() }),
            });
        }

        private static VNode Member() => V.Div(key: "box", children: new VNode[] { V.Button(name: "member") });

        private static VNode Contained(bool range)
            => range
                ? V.FocusScope(key: "scope", contain: true, singleTabStop: false, children: new[] { Member() })
                : FocusScopeElement.Div(key: "scope", contain: true, singleTabStop: false, children: new[] { Member() });

        private string Focused
            => (_window.rootVisualElement.panel.focusController.focusedElement as VisualElement)?.name ?? "nothing";

        private void MountFocusing(Func<VNode> content)
        {
            s_content = content;
            _mounted = V.Mount(_window.rootVisualElement, V.Component(Host, key: "host"));
            ForcePanelUpdate(_window.rootVisualElement.panel);
            Focus("member");
        }

        private void Focus(string name)
        {
            _window.Focus();
            _window.rootVisualElement.Q(name).Focus();
            ForcePanelUpdate(_window.rootVisualElement.panel);
        }

        private void SetHidden(bool hidden)
        {
            s_setHidden.Invoke(hidden);
            _mounted!.FlushStateForTest();
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            for (var frame = 0; frame < 2; frame++)
            {
                ForcePanelUpdate(_window.rootVisualElement.panel);
                EditorPanelTestHelpers.DriveSchedulerOnce(_window.rootVisualElement.panel);
            }
        }

        [Test]
        public void Given_AFocusedButton_When_AnActivityHidesIt_Then_NothingHoldsTheFocus()
        {
            // Arrange
            MountFocusing(Member);
            var held = Focused;

            // Act
            SetHidden(true);

            // Assert
            Assert.That(held == "member" ? Focused : "never held", Is.EqualTo("nothing"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_FocusInAContainedScope_When_AnActivityHidesIt_Then_NothingHoldsTheFocus(bool range)
        {
            // Arrange
            MountFocusing(() => Contained(range));
            var held = Focused;

            // Act
            SetHidden(true);

            // Assert
            Assert.That(held == "member" ? Focused : "never held", Is.EqualTo("nothing"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_AContainedScopeAnActivityHid_When_FocusLandsOutside_Then_ItStaysThere(bool range)
        {
            // Arrange
            MountFocusing(() => Contained(range));
            SetHidden(true);

            // Act
            Focus("outside");

            // Assert
            Assert.That(Focused, Is.EqualTo("outside"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_FocusMovedOutsideAContainedScopeAnActivityHid_When_ItIsShown_Then_TheFocusStaysOutside(bool range)
        {
            // Arrange
            MountFocusing(() => Contained(range));
            SetHidden(true);
            Focus("outside");

            // Act
            SetHidden(false);

            // Assert
            Assert.That(Focused, Is.EqualTo("outside"));
        }
    }
}
