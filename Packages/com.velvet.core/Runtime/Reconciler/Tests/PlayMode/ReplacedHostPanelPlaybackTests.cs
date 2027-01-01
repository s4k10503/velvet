using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

#if UNITY_EDITOR
namespace Velvet.Tests
{
    /// <summary>
    /// A layer host whose panel the engine replaces keeps its children, so what was under way on them goes on in the new
    /// panel, and what the old panel's pointer and focus had set is off.
    /// </summary>
    internal sealed class ReplacedHostPanelPlaybackTests
    {
        private static readonly Dictionary<string, MotionVariant> s_fade = new()
        {
            ["hidden"] = "opacity-0",
            ["shown"] = "opacity-100",
        };

        private static readonly Dictionary<string, MotionVariant> s_placed = new()
        {
            ["hidden"] = "opacity-0",
            ["shown"] = "opacity-100 absolute",
        };

        private static StateUpdater<bool> s_setPresent;
        private static StyleTransitionConfig s_transition;
        private static bool s_entered;

        private GameObject _panelGo;
        private PanelSettings _settings;
        private MountedTree _mounted;
        private VisualElement _oldRoot;
        private IPanel _oldPanel;

        [UnitySetUp]
        public IEnumerator UnitySetUp()
        {
            s_entered = false;
            _panelGo = new GameObject("ReplacedHostPlaybackPanel");
            var doc = _panelGo.AddComponent<UIDocument>();
            _settings = TestPanelSettings.Create();
            _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            doc.panelSettings = _settings;
            yield return null;
            VelvetStyleUtilities.AttachTo(doc.rootVisualElement);
        }

        [UnityTearDown]
        public IEnumerator UnityTearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            if (_panelGo != null) Object.Destroy(_panelGo);
            if (_settings != null) Object.Destroy(_settings);
            yield return null;
        }

        [Component]
        private static VNode Entering() => V.Motion(name: "entering", variants: s_fade, initial: "hidden", animate: "shown",
            transition: s_transition, onEnterComplete: () => s_entered = true);

        // The child sets its keyword as the parent's play ends, and its own delay outlasts the test.
        [Component]
        private static VNode Placing() => V.Motion(variants: s_fade, initial: "hidden", animate: "shown",
            transition: new StyleTransitionConfig { DurationSec = 0.5f, When = TransitionWhen.BeforeChildren },
            children: new VNode[] { V.Motion(name: "placed", variants: s_placed, transition: s_transition) });

        [Component]
        private static VNode Leaving()
        {
            var (present, setPresent) = Hooks.UseState(true);
            s_setPresent = setPresent;
            return V.AnimatePresence(key: "presence", initial: false, children: new VNode[]
            {
                present
                    ? V.Motion(key: "leaving", name: "leaving", variants: s_fade, animate: "shown", exit: "hidden",
                        transition: new StyleTransitionConfig { DurationSec = 0.5f })
                    : null,
            });
        }

        private void MountInLayer(params VNode[] children)
        {
            _mounted = V.Mount(_panelGo.GetComponent<UIDocument>().rootVisualElement,
                V.Portal(UILayer.Overlay, children: children));
            _oldRoot = Document.rootVisualElement;
            _oldPanel = _oldRoot.panel;
        }

        private ReconcilerContext Context => _mounted.Root.Reconciler.HostContext();

        private UIDocument Document => Context.Host.Panels.LayerHosts[UILayer.Overlay].Document;

        private bool Replaced => Document.rootVisualElement?.panel is { } panel && !ReferenceEquals(panel, _oldPanel);

        // Disables the document for two frames, enough for the engine to drop its panel, and enables it again.
        private IEnumerator ReplacePanel()
        {
            Document.enabled = false;
            yield return null;
            yield return null;
            Document.enabled = true;
            yield return null;
            yield return null;
        }

        private static IEnumerator Until(System.Func<bool> holds)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 5.0;
            while (!holds() && Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null;
            }
        }

        // GREEN_ON_BASE(characterization): the base mounts another element, which plays its enter from the start.
        // Schedule on `element.panel.visualTree` in StyleAnimationScheduler and none of them completes.
        [UnityTest]
        [TestCase(TransitionType.Tween, 0f, 0, ExpectedResult = null)]
        [TestCase(TransitionType.Tween, 0f, 3, ExpectedResult = null)]
        [TestCase(TransitionType.Spring, 0f, 3, ExpectedResult = null)]
        [TestCase(TransitionType.Spring, 0.4f, 3, ExpectedResult = null)]
        [TestCase(TransitionType.Bezier, 0f, 3, ExpectedResult = null)]
        public IEnumerator Given_AnEnterInAHost_When_TheEngineReplacesTheHostsPanelPartway_Then_TheEnterCompletes(
            TransitionType type, float delaySec, int framesBefore)
        {
            // Arrange
            s_transition = new StyleTransitionConfig { Type = type, DurationSec = 0.5f, DelaySec = delaySec };
            MountInLayer(V.Component(Entering, key: "entering"));
            for (var i = 0; i < framesBefore; i++) yield return null;
            var underWay = !s_entered;

            // Act
            yield return ReplacePanel();
            yield return Until(() => s_entered);

            // Assert — false where the enter was over before the swap or the host kept its panel.
            Assert.That(underWay && Replaced && s_entered, Is.True);
        }

        // GREEN_ON_BASE(characterization): the base schedules the end of the wait on the top of the host's tree.
        // Pass `element.panel.visualTree` to SetAtOnceBehindTheWait and none of them sets the keyword.
        [UnityTest]
        [TestCase(TransitionType.Tween, ExpectedResult = null)]
        [TestCase(TransitionType.Spring, ExpectedResult = null)]
        [TestCase(TransitionType.Bezier, ExpectedResult = null)]
        public IEnumerator Given_AKeywordBehindAWaitInAHost_When_TheEngineReplacesTheHostsPanelDuringTheWait_Then_TheKeywordIsSet(
            TransitionType type)
        {
            // Arrange
            s_transition = new StyleTransitionConfig { Type = type, DurationSec = 0.5f, DelaySec = 60f };
            MountInLayer(V.Component(Placing, key: "placing"));
            for (var i = 0; i < 3; i++) yield return null;
            var placed = _oldRoot.Q("placed");
            var waits = !placed.ClassListContains("absolute");

            // Act
            yield return ReplacePanel();
            yield return Until(() => placed.ClassListContains("absolute"));

            // Assert — false where nothing waited or the host kept its panel.
            Assert.That(waits && Replaced && placed.ClassListContains("absolute"), Is.True);
        }

        [UnityTest]
        public IEnumerator Given_AChildExitingInAHost_When_TheEngineReplacesTheHostsPanel_Then_TheChildIsRemoved()
        {
            // Arrange
            MountInLayer(V.Component(Leaving, key: "leaving"));
            yield return null;
            yield return null;
            s_setPresent.Invoke(false);
            yield return null;
            yield return null;
            var kept = new VisualElement();
            var leaving = _oldRoot.Q("leaving") != null;

            // Act
            yield return ReplacePanel();
            yield return Until(() => Document.rootVisualElement.Q("leaving") == null);

            // Assert — an element where nothing was leaving or the host kept its panel.
            Assert.That(leaving && Replaced ? Document.rootVisualElement.Q("leaving") : kept, Is.Null);
        }

        // GREEN_ON_BASE(characterization): the base mounts another element, which spins from the start.
        // Schedule on `element.panel.visualTree` in StyleAnimateDriver.StartTick and the rotation holds still.
        [UnityTest]
        public IEnumerator Given_ASpinningElementInAHost_When_TheEngineReplacesTheHostsPanel_Then_ItGoesOnTurning()
        {
            // Arrange
            MountInLayer(V.Div(name: "spinning", className: "animate-spin w-[20px] h-[20px]"));
            yield return null;
            yield return null;

            // Act
            yield return ReplacePanel();
            var spinning = Document.rootVisualElement.Q("spinning");
            var before = spinning.style.rotate.value.angle.value;
            yield return Until(() => spinning.style.rotate.value.angle.value != before);

            // Assert — the angle it had where the host kept its panel.
            Assert.That(Replaced ? spinning.style.rotate.value.angle.value : before, Is.Not.EqualTo(before));
        }

        // GREEN_ON_BASE(characterization): the base mounts another element, which no pointer or focus reached.
        // Drop the AttachToPanelEvent registration from ElementLocalVariantSignals.Hook and each stays lit.
        [UnityTest]
        [TestCase("hover", ExpectedResult = null)]
        [TestCase("active", ExpectedResult = null)]
        [TestCase("focus", ExpectedResult = null)]
        public IEnumerator Given_AStateVariantLitInAHost_When_TheEngineReplacesTheHostsPanel_Then_ItIsOff(string state)
        {
            // Arrange
            var className = $"w-[100px] h-[100px] {state}:bg-red-500";
            MountInLayer(state == "focus" ? V.Button(name: "lit", className: className) : V.Div(name: "lit", className: className));
            yield return null;
            yield return null;
            var target = _oldRoot.Q("lit");
            if (state == "hover") _oldPanel.SendPointerMoveUntargeted(target.worldBound.center);
            if (state == "active") target.SendPointerDownEvent(target.worldBound.center);
            if (state == "focus") target.Focus();
            var lit = target.ClassListContains("bg-red-500");

            // Act
            yield return ReplacePanel();

            // Assert — true where it was not lit or the host kept its panel.
            Assert.That(lit && Replaced ? Document.rootVisualElement.Q("lit").ClassListContains("bg-red-500") : true, Is.False);
        }

        [UnityTest]
        public IEnumerator Given_AGroupAddedInAHostAheadOfItsPanelsLastTick_When_TheEngineReplacesThePanel_Then_ItsRetargetIsNotLeftPending()
        {
            // Arrange
            MountInLayer(V.Div(name: "consumer", className: "group-hover:bg-red-500"));
            yield return null;
            yield return null;
            AddGroup(_oldRoot.Q("consumer").parent);
            var asked = RetargetPends;

            // Act
            yield return ReplacePanel();

            // Assert — true where the group asked for none or the host kept its panel.
            Assert.That(asked && Replaced ? RetargetPends : true, Is.False);
        }

        private bool RetargetPends => typeof(RelationalTreeWatch)
            .GetField("_scheduled", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(Context.Host.Styling.RelationalTreeWatch) is true or VisualElement;

        private static void AddGroup(VisualElement parent)
        {
            var group = new VisualElement();
            group.AddToClassList("group");
            parent.Add(group);
        }

        [UnityTest]
        public IEnumerator Given_ADisabledHostHoldingARetargetBack_When_AGroupIsAddedOutsideIt_Then_ARetargetRuns()
        {
            // Arrange
            MountInLayer(V.Div(name: "consumer", className: "group-hover:bg-red-500"));
            yield return null;
            yield return null;
            AddGroup(_oldRoot.Q("consumer").parent);
            var asked = RetargetPends;
            Document.enabled = false;
            yield return null;

            // Act
            AddGroup(_panelGo.GetComponent<UIDocument>().rootVisualElement);
            yield return null;
            yield return null;

            // Assert — true where the host's own group asked for none.
            Assert.That(asked ? RetargetPends : true, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base mounts other elements, which no focus reached.
        // Drop the AttachToPanelEvent registration from StyleHasVariantManipulator and the container stays lit.
        [UnityTest]
        public IEnumerator Given_AContainerLitByTheFocusInsideIt_When_TheEngineReplacesTheHostsPanel_Then_ItIsOff()
        {
            // Arrange
            MountInLayer(V.Div(name: "container", className: "has-[:focus]:bg-red-500", children: new VNode[] { V.Button(name: "inside") }));
            yield return null;
            yield return null;
            _oldRoot.Q("inside").Focus();
            var lit = _oldRoot.Q("container").ClassListContains("bg-red-500");

            // Act
            yield return ReplacePanel();

            // Assert — true where it was not lit or the host kept its panel.
            Assert.That(lit && Replaced ? Document.rootVisualElement.Q("container").ClassListContains("bg-red-500") : true, Is.False);
        }

        [UnityTest]
        public IEnumerator Given_FocusClearedFromAContainScopeInAHostAheadOfItsPanelsLastTick_When_TheEngineReplacesThePanel_Then_FocusComesBackToTheScope()
        {
            // Arrange
            MountInLayer(V.FocusScope(key: "scope", contain: true, children: new VNode[] { V.Button(name: "inScope") }));
            yield return null;
            yield return null;
            var button = _oldRoot.Q("inScope");
            button.Focus();
            var held = ReferenceEquals(_oldPanel.focusController.focusedElement, button);
            button.Blur();

            // Act
            yield return ReplacePanel();
            var focused = Document.rootVisualElement.panel.focusController.focusedElement as VisualElement;

            // Assert — null where the button took no focus or the host kept its panel.
            Assert.That(held && Replaced ? focused?.name : null, Is.EqualTo("inScope"));
        }
    }
}
#endif
