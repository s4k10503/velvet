#nullable enable annotations
using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;
using Object = UnityEngine.Object;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins which element holds the focus after a press a runtime panel dispatches itself.
    /// </summary>
    internal sealed class PressFocusPlaybackTests
    {
        private static Func<int, VNode?> s_content;
        private static StateUpdater<int> s_setStep;
        private static StateUpdater<bool> s_suspend;

        private GameObject _panelGo;
        private PanelSettings _settings;
        private MountedTree _mounted;
        private MountedTree _row;

        private VisualElement Root => _panelGo.GetComponent<UIDocument>().rootVisualElement;

        private string Focused => (Root.panel.focusController.focusedElement as VisualElement)?.name ?? "nothing";

        [UnitySetUp]
        public IEnumerator UnitySetUp()
        {
            _panelGo = new GameObject("PressFocusPanel");
            var doc = _panelGo.AddComponent<UIDocument>();
            _settings = TestPanelSettings.Create();
            _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            doc.panelSettings = _settings;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator UnityTearDown()
        {
            _row?.Dispose();
            _row = null;
            _mounted?.Dispose();
            _mounted = null;
            if (_panelGo != null) Object.Destroy(_panelGo);
            if (_settings != null) Object.Destroy(_settings);
            yield return null;
        }

        [Component]
        private static VNode Stepped()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Div(name: "stepped", children: new VNode?[] { s_content(step) });
        }

        [Component]
        private static VNode Reader()
        {
            var (suspended, setSuspended) = Hooks.UseState(false);
            s_suspend = setSuspended;
            var value = Hooks.Use<int>(
                _ => suspended ? new VelvetTaskCompletionSource<int>().Task : VelvetTask.FromResult(0), suspended);
            return V.Label(text: "reader:" + value);
        }

        private IEnumerator Mount(Func<int, VNode?> content, FiberEventBinding[]? events = null)
        {
            s_content = content;
            _mounted = V.Mount(Root, V.Div(name: "root", className: "w-[400px] h-[400px]", events: events,
                children: new VNode?[] { Child("elsewhere"), V.Component(Stepped) }));
            yield return null;
            yield return null;
        }

        private static IEnumerator Step(int step)
        {
            s_setStep.Invoke(step);
            yield return null;
            yield return null;
        }

        private static VNode Child(string name, bool enabled = true)
            => V.Button(name: name, className: "w-[100px] h-[40px]", enabled: enabled);

        private static VNode Text() => V.Label(name: "text", className: "w-[100px] h-[40px]", text: "Text");

        private static VNode Card(FiberElementProps? props, string? whileTapClass = null, params VNode?[] children)
            => V.Div(name: "card", className: "w-[200px] h-[200px]", props: props, whileTapClass: whileTapClass,
                children: children);

        private static VNode Delegating(bool delegates = true)
            => DelegatingWith(Child("second"), delegates);

        private static VNode DelegatingWith(VNode? second, bool delegates = true)
            => Card(new FiberElementProps { Focusable = true, DelegatesFocus = delegates ? true : null }, null,
                Child("first"), second, Text());

        private VNode ListOfOneCard()
            => V.ListView(name: "list", key: "list", className: "w-[300px] h-[300px]", refCallback: element =>
            {
                var list = (ListView)element;
                list.fixedItemHeight = 220f;
                list.makeItem = () => new VisualElement();
                list.bindItem = (row, _) => _row ??= V.Mount(row, Delegating());
                list.itemsSource = new[] { 0 };
                return () => { };
            });

        private static FiberEventBinding[] OnPress(Action handler)
            => new FiberEventBinding[] { new PointerDownBinding { Handler = _ => handler() } };

        private IEnumerator Press(Vector2 position)
        {
            var source = new Event { type = EventType.MouseDown, mousePosition = position, button = 0, clickCount = 1 };
            using (var down = PointerDownEvent.GetPooled(source)) Root.panel.visualTree.SendEvent(down);
            source.type = EventType.MouseUp;
            using (var up = PointerUpEvent.GetPooled(source)) Root.panel.visualTree.SendEvent(up);
            yield return null;
        }

        private IEnumerator PressOn(string name) => Press(Root.Q(name).worldBound.center);

        // The card's children stack at its top left.
        private IEnumerator PressBlankOf(string name) => Press(Root.Q(name).worldBound.max - new Vector2(5f, 5f));

        private IEnumerator Focus(string name)
        {
            Root.Q(name).Focus();
            yield return null;
        }

        // GREEN_ON_BASE(characterization): where the engine puts the focus, which the focus guide states and Velvet does not change.
        [UnityTest]
        public IEnumerator Given_AFocusableCard_When_ALabelInItIsPressed_Then_TheCardTakesFocus()
        {
            // Arrange
            yield return Mount(_ => Card(new FiberElementProps { Focusable = true }, null, Text()));
            yield return Focus("elsewhere");

            // Act
            yield return PressOn("text");

            // Assert
            Assert.That(Focused, Is.EqualTo("card"));
        }

        // GREEN_ON_BASE(characterization): where the engine puts the focus, which the focus guide states and Velvet does not change.
        [UnityTest]
        public IEnumerator Given_ACardWithAWhileTapClass_When_ALabelInItIsPressed_Then_TheCardTakesFocus()
        {
            // Arrange
            yield return Mount(_ => Card(null, "tapped", Text()));
            yield return Focus("elsewhere");

            // Act
            yield return PressOn("text");

            // Assert
            Assert.That(Focused, Is.EqualTo("card"));
        }

        // GREEN_ON_BASE(characterization): where the engine puts the focus, which the focus guide states and Velvet does not change.
        [UnityTest]
        public IEnumerator Given_ADisabledFocusableInACard_When_ALabelInItIsPressed_Then_TheCardTakesFocus()
        {
            // Arrange
            yield return Mount(_ => Card(new FiberElementProps { Focusable = true }, null,
                V.Div(name: "disabled", props: new FiberElementProps { Focusable = true, Enabled = false },
                    children: new VNode?[] { Text() })));
            yield return Focus("elsewhere");

            // Act
            yield return PressOn("text");

            // Assert
            Assert.That(Focused, Is.EqualTo("card"));
        }

        // GREEN_ON_BASE(characterization): where the engine puts the focus, which the focus guide states and Velvet does not change.
        [UnityTest]
        public IEnumerator Given_NothingFocusableAbove_When_ALabelIsPressed_Then_TheFocusIsCleared()
        {
            // Arrange
            yield return Mount(_ => Card(null, null, Text()));
            yield return Focus("elsewhere");

            // Act
            yield return PressOn("text");

            // Assert
            Assert.That(Focused, Is.EqualTo("nothing"));
        }

        [UnityTest]
        [TestCase(false, ExpectedResult = null)]
        [TestCase(true, ExpectedResult = null)]
        public IEnumerator Given_FocusInADelegatingCard_When_TheCardsBlankPartIsPressed_Then_TheFocusStays(bool stopped)
        {
            // Arrange
            yield return Mount(_ => Delegating(), stopped
                ? new FiberEventBinding[]
                {
                    new PointerDownBinding { Handler = evt => evt.StopImmediatePropagation(), Capture = true },
                }
                : null);
            yield return Focus("second");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(Focused, Is.EqualTo("second"));
        }

        [UnityTest]
        public IEnumerator Given_FocusInADelegatingCard_When_ALabelInItIsPressed_Then_TheFocusStays()
        {
            // Arrange
            yield return Mount(_ => Delegating());
            yield return Focus("second");

            // Act
            yield return PressOn("text");

            // Assert
            Assert.That(Focused, Is.EqualTo("second"));
        }

        [UnityTest]
        public IEnumerator Given_ACardThatDelegatesAgain_When_ItsBlankPartIsPressed_Then_TheFocusStays()
        {
            // Arrange
            yield return Mount(step => Delegating(step != 1));
            yield return Step(1);
            yield return Step(2);
            yield return Focus("second");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(Focused, Is.EqualTo("second"));
        }

        [UnityTest]
        public IEnumerator Given_AMountedCardThatStartsDelegating_When_ItsBlankPartIsPressed_Then_TheFocusStays()
        {
            // Arrange
            yield return Mount(step => Delegating(step == 1));
            yield return Step(1);
            yield return Focus("second");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(Focused, Is.EqualTo("second"));
        }

        [UnityTest]
        public IEnumerator Given_FocusOutsideADelegatingCard_When_APressHandlerFocusesAChild_Then_ThatChildKeepsIt()
        {
            // Arrange
            yield return Mount(_ => Delegating(), OnPress(() => Root.Q("second").Focus()));
            yield return Focus("elsewhere");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(Focused, Is.EqualTo("second"));
        }

        [UnityTest]
        public IEnumerator Given_ADelegatingCardInAListRow_When_ItsBlankPartIsPressed_Then_TheFocusStays()
        {
            // Arrange
            yield return Mount(_ => ListOfOneCard());
            yield return Focus("second");

            // Act
            yield return PressBlankOf("card");

            // Assert
            var focused = Root.Query<Button>().Where(button => button.hasFocusPseudoState).First();
            Assert.That(focused?.name, Is.EqualTo("second"));
        }

        // GREEN_ON_BASE(characterization): the engine moves the focus here; it holds DelegatedFocusRing to its own case.
        [UnityTest]
        public IEnumerator Given_FocusInADelegatingCard_When_APressHandlerUnmountsItsHolder_Then_TheFirstChildTakesFocus()
        {
            // Arrange
            yield return Mount(step => DelegatingWith(step == 0 ? Child("second") : null), OnPress(() => s_setStep.Invoke(1)));
            yield return Focus("second");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(Root.Q("second") == null ? Focused : "still mounted", Is.EqualTo("first"));
        }

        // GREEN_ON_BASE(characterization): the engine moves the focus here; it holds DelegatedFocusRing to its own case.
        [UnityTest]
        public IEnumerator Given_FocusInADelegatingCard_When_APressHandlerDisablesItsHolder_Then_TheFirstChildTakesFocus()
        {
            // Arrange
            yield return Mount(step => DelegatingWith(Child("second", step == 0)), OnPress(() => s_setStep.Invoke(1)));
            yield return Focus("second");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(Root.Q("second").enabledSelf ? "still enabled" : Focused, Is.EqualTo("first"));
        }

        // GREEN_ON_BASE(characterization): the base blurs the holder in the commit that hides it, so nothing holds the focus when the ring is asked.
        [UnityTest]
        public IEnumerator Given_FocusInADelegatingCard_When_APressHandlerSuspendsTheBoundaryAroundItsHolder_Then_TheFirstChildTakesFocus()
        {
            // Arrange
            yield return Mount(_ => DelegatingWith(V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[]
            {
                V.Div(name: "primary", children: new VNode?[] { Child("second") }),
                V.Component(Reader, key: "reader"),
            })), OnPress(() => s_suspend.Invoke(true)));
            yield return Focus("second");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(Root.Q("primary").style.display == DisplayStyle.None ? Focused : "still shown", Is.EqualTo("first"));
        }

        // GREEN_ON_BASE(characterization): the engine moves the focus here; it holds DelegatedFocusRing to its own case.
        [UnityTest]
        public IEnumerator Given_FocusInADelegatingCard_When_APressHandlerBlursItsHolder_Then_TheFirstChildTakesFocus()
        {
            // Arrange
            yield return Mount(_ => Delegating(), OnPress(() => Root.Q("second").Blur()));
            yield return Focus("second");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(Focused, Is.EqualTo("first"));
        }

        // GREEN_ON_BASE(characterization): the engine moves the focus here; it holds DelegatedFocusRing to its own case.
        [UnityTest]
        public IEnumerator Given_FocusInADelegatingCard_When_NothingFocusableIsPressed_Then_TheFocusIsCleared()
        {
            // Arrange
            yield return Mount(_ => Delegating());
            yield return Focus("second");

            // Act
            yield return PressBlankOf("root");

            // Assert
            Assert.That(Focused, Is.EqualTo("nothing"));
        }

        // GREEN_ON_BASE(characterization): the engine moves the focus here; it holds DelegatedFocusRing to its own case.
        [UnityTest]
        public IEnumerator Given_FocusInADelegatingCard_When_AnotherChildIsPressed_Then_ThatChildTakesFocus()
        {
            // Arrange
            yield return Mount(_ => Delegating());
            yield return Focus("second");

            // Act
            yield return PressOn("first");

            // Assert
            Assert.That(Focused, Is.EqualTo("first"));
        }

        // GREEN_ON_BASE(characterization): the engine moves the focus here; it holds DelegatedFocusRing to its own case.
        [UnityTest]
        public IEnumerator Given_FocusOutsideADelegatingCard_When_TheCardsBlankPartIsPressed_Then_ItsFirstChildTakesFocus()
        {
            // Arrange
            yield return Mount(_ => Delegating());
            yield return Focus("elsewhere");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(Focused, Is.EqualTo("first"));
        }

        // GREEN_ON_BASE(characterization): the engine moves the focus here; it holds DelegatedFocusRing to its own case.
        [UnityTest]
        public IEnumerator Given_ACardThatNoLongerDelegates_When_ItsBlankPartIsPressed_Then_ItTakesFocus()
        {
            // Arrange
            yield return Mount(step => Delegating(step == 0));
            yield return Step(1);
            yield return Focus("second");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(Focused, Is.EqualTo("card"));
        }

        // GREEN_ON_BASE(characterization): the engine moves the focus here; it holds DelegatedFocusRing to its own case.
        [UnityTest]
        public IEnumerator Given_APooledButtonThatDelegated_When_ItsNextUseIsPressed_Then_ItTakesFocus()
        {
            // Arrange
            yield return Mount(step => step == 1 ? null : V.Custom<Button>(name: "card", key: "k" + step,
                className: "w-[200px] h-[200px]",
                props: new FiberElementProps { DelegatesFocus = step == 0 ? true : null },
                children: new VNode?[] { V.TextField(name: "inside", className: "w-[100px] h-[40px]") }));
            var before = Root.Q("card");
            yield return Step(1);
            yield return Step(2);
            yield return Focus("inside");

            // Act
            yield return PressBlankOf("card");

            // Assert
            Assert.That(ReferenceEquals(Root.Q("card"), before) ? Focused : "not reused", Is.EqualTo("card"));
        }
    }
}
