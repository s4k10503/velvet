#nullable enable annotations
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins which elements a press lights <c>active:</c>, <c>whileTapClass</c>, <c>group-active:</c> and
    /// <c>peer-active:</c> on, and for how long, with events a runtime panel dispatches itself, over controls and
    /// handlers that stop them.
    /// </summary>
    internal sealed class ControlPressPlaybackTests
    {
        private const string Everything =
            "ancestor:active ancestor:tap button:active button:tap grouped:active peered:active";

        private static StateUpdater<bool> s_setShown;

        private GameObject _panelGo;
        private PanelSettings _settings;
        private MountedTree _mounted;

        private VisualElement Root => _panelGo.GetComponent<UIDocument>().rootVisualElement;

        [UnitySetUp]
        public IEnumerator UnitySetUp()
        {
            _panelGo = new GameObject("ControlPressPanel");
            var doc = _panelGo.AddComponent<UIDocument>();
            _settings = TestPanelSettings.Create();
            _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            doc.panelSettings = _settings;
            yield return null;
        }

        // The pressed buttons and the held keys outlast the panel, so a press left held would join the next case's.
        [UnityTearDown]
        public IEnumerator UnityTearDown()
        {
            Send(EventType.MouseUp, Vector2.zero, 0);
            Send(EventType.MouseUp, Vector2.zero, 1);
            SendKey(false, KeyCode.Space);
            SendKey(false, KeyCode.Return);
            _mounted?.Dispose();
            _mounted = null;
            if (_panelGo != null) Object.Destroy(_panelGo);
            if (_settings != null) Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator Mount(params VNode?[] children)
        {
            _mounted = V.Mount(Root, V.Div(name: "ancestor", className: "group active:lit w-[400px] h-[400px]",
                whileTapClass: "tapped", children: children));
            yield return null;
            yield return null;
        }

        private IEnumerator MountButton(FiberEventBinding[]? events = null) => Mount(
            V.Button(name: "button", className: "peer active:lit w-[200px] h-[100px]", whileTapClass: "tapped",
                events: events, children: new VNode?[] { V.Label(name: "label", text: "Save") }),
            V.Div(name: "peered", className: "peer-active:lit w-[50px] h-[50px]"),
            V.Div(name: "grouped", className: "group-active:lit w-[50px] h-[50px]"));

        // The elements lit, each with what lit it. StyleUserClassProperties' probe, which has no name, carries the
        // classes for a frame.
        private string Lit() => string.Join(" ", Root.Query<VisualElement>().Where(element => element.name != "").ToList()
            .SelectMany(element => new[]
            {
                element.ClassListContains("lit") ? element.name + ":active" : null,
                element.ClassListContains("tapped") ? element.name + ":tap" : null,
            })
            .Where(state => state != null).OrderBy(state => state, System.StringComparer.Ordinal));

        private Vector2 At(string name) => Root.Q(name).worldBound.center;

        private void Send(EventType type, Vector2 position, int button)
        {
            var source = new Event { type = type, mousePosition = position, button = button, clickCount = 1 };
            using EventBase evt = type switch
            {
                EventType.MouseDown => PointerDownEvent.GetPooled(source),
                EventType.MouseUp => PointerUpEvent.GetPooled(source),
                _ => PointerMoveEvent.GetPooled(source),
            };
            Root.panel.visualTree.SendEvent(evt);
        }

        private void SendTouch(TouchPhase phase, Vector2 position)
        {
            var touch = new Touch { fingerId = 0, phase = phase, position = position };
            using EventBase evt = phase switch
            {
                TouchPhase.Began => PointerDownEvent.GetPooled(touch),
                TouchPhase.Moved => PointerMoveEvent.GetPooled(touch),
                TouchPhase.Canceled => PointerCancelEvent.GetPooled(touch),
                _ => PointerUpEvent.GetPooled(touch),
            };
            Root.panel.visualTree.SendEvent(evt);
        }

        private void SendKey(bool down, KeyCode key)
        {
            using EventBase evt = down
                ? KeyDownEvent.GetPooled('\0', key, EventModifiers.None)
                : KeyUpEvent.GetPooled('\0', key, EventModifiers.None);
            Root.panel.visualTree.SendEvent(evt);
        }

        [UnityTest]
        [TestCase("button", ExpectedResult = null)]
        [TestCase("label", ExpectedResult = null)]
        public IEnumerator Given_AButton_When_ThePrimaryButtonGoesDownOnIt_Then_ItLightsWithEveryStateAboveAndBesideIt(
            string pressed)
        {
            // Arrange
            yield return MountButton();

            // Act
            Send(EventType.MouseDown, At(pressed), 0);

            // Assert
            Assert.That(Lit(), Is.EqualTo(Everything));
        }

        [UnityTest]
        public IEnumerator Given_AButton_When_TheSecondaryButtonGoesDownOnIt_Then_EveryActiveLightsAndNoTapDoes()
        {
            // Arrange
            yield return MountButton();

            // Act
            Send(EventType.MouseDown, At("button"), 1);

            // Assert
            Assert.That(Lit(), Is.EqualTo("ancestor:active button:active grouped:active peered:active"));
        }

        [UnityTest]
        [TestCase("inside", ExpectedResult = null)]
        [TestCase("outside", ExpectedResult = null)]
        public IEnumerator Given_APressedButton_When_ThePointerIsReleased_Then_NothingStaysLit(string where)
        {
            // Arrange
            yield return MountButton();
            Send(EventType.MouseDown, At("button"), 0);
            var before = Lit();
            var releasedAt = where == "inside" ? At("button") : new Vector2(600f, 500f);

            // Act
            Send(EventType.MouseDrag, releasedAt, 0);
            Send(EventType.MouseUp, releasedAt, 0);

            // Assert
            Assert.That(before == Everything ? Lit() : "not lit before", Is.Empty);
        }

        [UnityTest]
        public IEnumerator Given_ATouchedButton_When_TheTouchIsCancelled_Then_NothingStaysLit()
        {
            // Arrange
            yield return MountButton();
            SendTouch(TouchPhase.Began, At("button"));
            var before = Lit();

            // Act
            SendTouch(TouchPhase.Canceled, At("button"));

            // Assert
            Assert.That(before == Everything ? Lit() : "not lit before", Is.Empty);
        }

        [UnityTest]
        public IEnumerator Given_APressedButton_When_ThePointerIsDraggedOffIt_Then_EverythingStaysLit()
        {
            // Arrange
            yield return MountButton();
            Send(EventType.MouseDown, At("button"), 0);

            // Act
            Send(EventType.MouseDrag, new Vector2(600f, 500f), 0);

            // Assert
            Assert.That(Lit(), Is.EqualTo(Everything));
        }

        [UnityTest]
        public IEnumerator Given_AButtonHeldByTwoMouseButtons_When_OneIsReleased_Then_TheActiveStatesStayLit()
        {
            // Arrange
            yield return MountButton();
            Send(EventType.MouseDown, At("button"), 0);
            Send(EventType.MouseDown, At("button"), 1);

            // Act
            Send(EventType.MouseUp, At("button"), 1);

            // Assert
            Assert.That(Lit(), Is.EqualTo(Everything));
        }

        [UnityTest]
        [TestCase(false, ExpectedResult = null)]
        [TestCase(true, ExpectedResult = null)]
        public IEnumerator Given_AHandlerThatStopsThePress_When_TheElementBelowItIsPressed_Then_EverythingLights(bool capture)
        {
            // Arrange — the handler sits on the button, and the label under it takes the press.
            yield return MountButton(new FiberEventBinding[]
            {
                new PointerDownBinding { Handler = evt => evt.StopImmediatePropagation(), Capture = capture },
            });

            // Act
            Send(EventType.MouseDown, At("label"), 0);

            // Assert
            Assert.That(Lit(), Is.EqualTo(Everything));
        }

        [UnityTest]
        [TestCase(TouchPhase.Ended, ExpectedResult = null)]
        [TestCase(TouchPhase.Canceled, ExpectedResult = null)]
        public IEnumerator Given_AnElementThatHoldsATouchAndStopsItsRelease_When_TheTouchEnds_Then_NothingStaysLit(
            TouchPhase phase)
        {
            // Arrange
            yield return Mount(V.Div(name: "holder", className: "active:lit w-[200px] h-[100px]"));
            var holder = Root.Q("holder");
            holder.RegisterCallback<PointerDownEvent>(evt => holder.CapturePointer(evt.pointerId));
            holder.RegisterCallback<PointerUpEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            holder.RegisterCallback<PointerCancelEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            SendTouch(TouchPhase.Began, At("holder"));
            var before = Lit();

            // Act
            SendTouch(phase, At("holder"));

            // Assert
            Assert.That(before == "ancestor:active ancestor:tap holder:active" ? Lit() : "not lit before", Is.Empty);
        }

        // GREEN_ON_BASE(characterization): only a press that ends with its capture could go off early here.
        [UnityTest]
        public IEnumerator Given_AnElementThatHoldsAPress_When_ItLetsThePointerGoBeforeTheRelease_Then_EverythingStaysLit()
        {
            // Arrange
            yield return Mount(V.Div(name: "holder", className: "active:lit w-[200px] h-[100px]"));
            var holder = Root.Q("holder");
            holder.RegisterCallback<PointerDownEvent>(evt => holder.CapturePointer(evt.pointerId));
            holder.RegisterCallback<PointerMoveEvent>(evt => holder.ReleasePointer(evt.pointerId));
            Send(EventType.MouseDown, At("holder"), 0);

            // Act
            Send(EventType.MouseDrag, At("holder"), 0);

            // Assert
            Assert.That(Lit(), Is.EqualTo("ancestor:active ancestor:tap holder:active"));
        }

        [UnityTest]
        public IEnumerator Given_ADisabledButton_When_ItIsPressed_Then_ItIsActiveAndNotTapped()
        {
            // Arrange
            yield return Mount(V.Button(name: "button", className: "active:lit w-[200px] h-[100px]",
                whileTapClass: "tapped", text: "Save", enabled: false));

            // Act
            Send(EventType.MouseDown, At("button"), 0);

            // Assert
            Assert.That(Lit(), Is.EqualTo("ancestor:active ancestor:tap button:active"));
        }

        [UnityTest]
        public IEnumerator Given_AnElementWithAWhileTapClass_When_EnterGoesDownWhileItIsFocused_Then_TheTapLights()
        {
            // Arrange
            yield return Mount(V.Div(name: "card", className: "w-[200px] h-[100px]", whileTapClass: "tapped"));
            Root.Q("card").Focus();
            yield return null;

            // Act
            SendKey(true, KeyCode.Return);

            // Assert
            Assert.That(Lit(), Is.EqualTo("ancestor:tap card:tap"));
        }

        [UnityTest]
        public IEnumerator Given_AButtonUnmountedWithEnterHeld_When_EnterGoesDownOnAnotherElement_Then_TheTapLights()
        {
            // Arrange
            yield return MountButton();
            Root.Q("button").Focus();
            SendKey(true, KeyCode.Return);
            _mounted.Dispose();
            yield return Mount(V.Div(name: "card", className: "w-[200px] h-[100px]", whileTapClass: "tapped"));
            Root.Q("card").Focus();

            // Act
            SendKey(true, KeyCode.Return);

            // Assert
            Assert.That(Lit(), Is.EqualTo("ancestor:tap card:tap"));
        }

        [UnityTest]
        [TestCase("toggle", ExpectedResult = null)]
        [TestCase("slider", ExpectedResult = null)]
        [TestCase("field", ExpectedResult = null)]
        public IEnumerator Given_AFieldControl_When_ItIsPressed_Then_ItAndItsAncestorAreActive(string control)
        {
            // Arrange
            yield return Mount(
                V.Toggle(name: "toggle", className: "active:lit w-[200px] h-[40px]"),
                V.Slider(name: "slider", className: "active:lit w-[200px] h-[40px]"),
                V.TextField(name: "field", className: "active:lit w-[200px] h-[40px]", value: "text"));
            // The part of a slider that takes the press gets its height from the theme, which this panel is without.
            Root.Q("unity-drag-container").style.height = 40f;
            yield return null;

            // Act
            Send(EventType.MouseDown, At(control), 0);

            // Assert
            Assert.That(Lit(), Is.EqualTo($"ancestor:active ancestor:tap {control}:active"));
        }

        [UnityTest]
        public IEnumerator Given_ATouchedButtonInAScrollView_When_TheTouchStartsToScroll_Then_NothingStaysLit()
        {
            // Arrange
            yield return Mount(V.ScrollView(name: "scroll", className: "w-[200px] h-[100px]", children: new VNode?[]
            {
                V.Button(name: "button", className: "active:lit h-[80px] shrink-[0]", whileTapClass: "tapped", text: "Row"),
                V.Div(className: "h-[600px] shrink-[0]"),
            }));
            var from = At("button");
            SendTouch(TouchPhase.Began, from);
            var before = Lit();

            // Act
            SendTouch(TouchPhase.Moved, from + new Vector2(0f, -30f));
            SendTouch(TouchPhase.Moved, from + new Vector2(0f, -60f));
            var after = Lit();
            SendTouch(TouchPhase.Ended, from + new Vector2(0f, -60f));

            // Assert
            var lit = before == "ancestor:active ancestor:tap button:active button:tap" ? after : "not lit before";
            Assert.That(Root.Q<ScrollView>("scroll").scrollOffset.y > 0f ? lit : "not scrolled", Is.Empty);
        }

        [UnityTest]
        [TestCase(KeyCode.Space, "button:active", ExpectedResult = null)]
        [TestCase(KeyCode.Return, "ancestor:tap button:tap", ExpectedResult = null)]
        public IEnumerator Given_AFocusedButton_When_AKeyThatPressesItGoesDown_Then_ItLightsAsInABrowser(KeyCode key, string lit)
        {
            // Arrange
            yield return MountButton();
            Root.Q("button").Focus();

            // Act
            SendKey(true, key);

            // Assert
            Assert.That(Lit(), Is.EqualTo(key == KeyCode.Space ? lit + " peered:active" : lit));
        }

        [UnityTest]
        [TestCase("key up", ExpectedResult = null)]
        [TestCase("blur", ExpectedResult = null)]
        public IEnumerator Given_AButtonHeldBySpace_When_TheKeyOrTheFocusLeaves_Then_NothingStaysLit(string how)
        {
            // Arrange
            yield return MountButton();
            Root.Q("button").Focus();
            SendKey(true, KeyCode.Space);
            var before = Lit();

            // Act
            if (how == "blur") Root.Q("button").Blur();
            else SendKey(false, KeyCode.Space);

            // Assert
            Assert.That(before == "button:active peered:active" ? Lit() : "not lit before", Is.Empty);
        }

        [Component]
        private static VNode LateConsumer()
        {
            var (shown, setShown) = Hooks.UseState(false);
            s_setShown = setShown;
            return V.Div(name: "source", className: "group w-[100px] h-[100px]",
                children: new VNode?[] { shown ? V.Div(name: "late", className: "group-active:lit") : null });
        }

        [UnityTest]
        public IEnumerator Given_AGroupHeldPressed_When_AConsumerMounts_Then_ItLightsAtOnce()
        {
            // Arrange
            yield return Mount(V.Component(LateConsumer));
            Send(EventType.MouseDown, At("source"), 0);

            // Act
            s_setShown.Invoke(true);
            yield return null;
            yield return null;

            // Assert
            Assert.That(Lit(), Does.Contain("late:active"));
        }

        [UnityTest]
        [TestCase("group-focus:lit", ExpectedResult = null)]
        [TestCase("has-[:focus]:lit", ExpectedResult = null)]
        [TestCase("focus:lit", ExpectedResult = null)]
        public IEnumerator Given_AnAncestorThatStopsTheFocusEvents_When_TheButtonTakesFocus_Then_TheFocusStateLights(string variant)
        {
            // Arrange
            yield return Mount(V.Div(className: "group", events: new FiberEventBinding[]
                {
                    new FocusInBinding { Handler = evt => evt.StopImmediatePropagation(), Capture = true },
                    new FocusBinding { Handler = evt => evt.StopImmediatePropagation(), Capture = true },
                },
                children: new VNode?[]
                {
                    V.Div(name: "consumer", className: variant.StartsWith("focus") ? "" : variant, children: new VNode?[]
                    {
                        V.Button(name: "inside", className: variant.StartsWith("focus") ? variant : "", text: "Inside"),
                    }),
                }));

            // Act
            Root.Q("inside").Focus();
            yield return null;

            // Assert
            Assert.That(Lit(), Is.EqualTo(variant.StartsWith("focus") ? "inside:active" : "consumer:active"));
        }
    }
}
