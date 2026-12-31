using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what becomes of the focus inside children a Suspense hides again: UI Toolkit's own handling of a
    /// focused element whose inline display becomes none, and that the hide leaves the focus to it. Mounted in a real
    /// <see cref="UnityEditor.EditorWindow"/> panel so a focus controller exists, focus driven as
    /// <c>HasFocusMultiLevelBubblePanelTests</c> drives it.
    /// </summary>
    [TestFixture]
    internal sealed class SuspenseHiddenFocusPanelTests : PanelTestBase
    {
        private static readonly List<string> s_events = new();
        private static readonly FiberEventBinding[] s_leaving =
        {
            new FocusOutBinding { Handler = _ => s_events.Add("focusout") },
            new BlurBinding { Handler = _ => s_events.Add("blur") },
        };

        private static StateUpdater<int> s_setOwn;
        private static VelvetTaskCompletionSource<int> s_pending;

        public override void SetUp()
        {
            base.SetUp();
            s_setOwn = default;
            s_pending = new VelvetTaskCompletionSource<int>();
            s_events.Clear();
        }

        // GREEN_ON_BASE(characterization): the merge base has no Suspense hide involved in this case at all.
        // What it pins is UI Toolkit's own handling, which the hide leaves the focus to.
        [Test]
        public void Given_AFocusedButtonOnAPanel_When_ItsInlineDisplayBecomesNone_Then_UIToolkitLetsGoOfItsFocusAtTheNextLayoutPass()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Button(name: "focusable"));
            var button = _window.rootVisualElement.Q<Button>("focusable");
            var controller = button.focusController;
            var granted = DriveFocus(button);

            // Act
            button.style.display = DisplayStyle.None;
            var focusedBeforeTheLayoutPass = ReferenceEquals(controller.focusedElement, button);
            ForcePanelUpdate(button.panel);

            // Assert — whether focus was granted is read with it, since a button never focused is not focused after
            Assert.That((granted, focusedBeforeTheLayoutPass, ReferenceEquals(controller.focusedElement, button)),
                Is.EqualTo((true, true, false)),
                "UI Toolkit keeps the focus of an element display: none hides until its next layout pass lets go of it");
        }

        [Test]
        public void Given_AFocusedButtonInARevealedPrimary_When_TheBoundarySuspendsAgain_Then_ItBlursOnceAtTheNextLayoutPass()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Component(FocusHostRender, key: "focus-host"));
            var button = _window.rootVisualElement.Q<Button>("focusable");
            DriveFocus(button);
            s_events.Clear();

            // Act
            Suspend();
            s_events.Add("|");
            ForcePanelUpdate(button.panel);
            ForcePanelUpdate(button.panel);

            // Assert
            Assert.That(string.Join(" ", s_events), Is.EqualTo("| focusout blur"));
        }

        [Test]
        public void Given_AFocusedButtonInARevealedPrimary_When_TheBoundaryHidesAndRevealsItBeforeALayoutPass_Then_ItKeepsTheFocus()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Component(FocusHostRender, key: "focus-host"));
            var button = _window.rootVisualElement.Q<Button>("focusable");
            var primary = _window.rootVisualElement.Q("primary");
            DriveFocus(button);

            // Act
            Suspend();
            var hidden = primary.style.display == DisplayStyle.None;
            s_pending.TrySetResult(1);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            ForcePanelUpdate(button.panel);

            // Assert
            var focused = button.focusController.focusedElement as VisualElement;
            Assert.That(hidden ? focused?.name : "never hidden", Is.EqualTo("focusable"));
        }

        // GREEN_ON_BASE(refactor): the suspend this case makes moved into a helper; the base leaves the button focused too.
        // What this pins is that the hide takes away only a focus inside the children it hides.
        [Test]
        public void Given_AFocusedButtonBesideARevealedBoundary_When_TheBoundarySuspendsAgain_Then_ItStaysFocused()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Component(FocusHostRender, key: "focus-host"));
            var button = _window.rootVisualElement.Q<Button>("beside");
            var granted = DriveFocus(button);

            // Act
            Suspend();
            ForcePanelUpdate(_window.rootVisualElement.panel);

            // Assert — whether focus was granted is read with it, since a button never focused is not focused after
            Assert.That((granted, ReferenceEquals(button.focusController.focusedElement, button)), Is.EqualTo((true, true)),
                "Hiding a boundary's children leaves the focus of an element outside them where it is");
        }

        private void Suspend()
        {
            s_setOwn.Invoke(1);
            _mounted.FlushStateForTest();
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        private bool DriveFocus(Button target)
        {
            _window.Focus();
            target.Focus();
            ForcePanelUpdate(target.panel);
            return ReferenceEquals(target.focusController?.focusedElement, target);
        }

        [Component]
        private static VNode FocusReaderRender()
        {
            var (own, setOwn) = Hooks.UseState(0);
            s_setOwn = setOwn;
            var value = Hooks.Use<int>(_ => own == 0
                ? VelvetTask.FromResult(0)
                : s_pending.Task, own);
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode FocusHostRender()
            => V.Div(children: new VNode[]
            {
                V.Suspense(
                    fallback: V.Label(text: "loading"),
                    children: new VNode[]
                    {
                        V.Div(name: "primary", children: new VNode[] { V.Button(name: "focusable", events: s_leaving) }),
                        V.Component(FocusReaderRender, key: "reader"),
                    }),
                V.Button(name: "beside"),
            });
    }
}
