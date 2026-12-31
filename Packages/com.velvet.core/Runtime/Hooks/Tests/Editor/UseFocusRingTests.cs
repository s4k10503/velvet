using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins <c>Hooks.UseFocusRing</c>'s React Aria <c>useFocusRing</c> contract: <c>IsFocused</c> follows
    /// plain focus from any modality, while <c>IsFocusVisible</c> stays dark for focus a pointer press on the
    /// element caused — the same heuristic the <c>focus-visible:</c> styling variant rides, exercised here
    /// through the hook's re-rendering state channel instead of a class.
    /// </summary>
    internal sealed class UseFocusRingTests
    {
        private HeadlessEditorPanelHost _host;
        private MountedTree _mounted;

        private static FocusRing s_ring;
        private static StateUpdater<bool> s_setShowTarget;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            s_ring = default;
            s_setShowTarget = default;
        }

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            _host?.Dispose();
            _host = null;
        }

        [Component]
        private static VNode RingHost()
        {
            var ring = Hooks.UseFocusRing();
            s_ring = ring;
            return V.Button(name: "target", refCallback: ring.Ref);
        }

        private VisualElement Mount()
        {
            _mounted = V.Mount(_host.Root, V.Component(RingHost, key: "root"));
            return _host.Root.Q<VisualElement>("target");
        }

        // The input modality is process-wide, so a case another fixture ended on a pointer press would leave
        // every focus dark; a key press is what a keyboard user's focus follows.
        private void PressAKey()
        {
            using var key = KeyDownEvent.GetPooled('\0', KeyCode.None, EventModifiers.None);
            key.target = _host.Root;
            _host.Root.SendEvent(key);
        }

        private static StateUpdater<int> s_bumpComposed;

        // The ring's ref is COMPOSED with other per-element work, wrapped in UseCallback — the
        // documented composition recipe: the composed identity stays stable across renders, so a
        // patch leaves the installed ref untouched and the lit ring survives unrelated re-renders.
        [Component]
        private static VNode ComposedRingHost()
        {
            var ring = Hooks.UseFocusRing();
            s_ring = ring;
            var (count, setCount) = Hooks.UseState(0);
            s_bumpComposed = setCount;
            var composedRef = Hooks.UseCallback<System.Func<VisualElement, System.Action>>(
                element => ring.Ref(element), ring.Ref);
            return V.Div(children: new VNode[]
            {
                V.Label(text: "count-" + count),
                V.Button(name: "target", refCallback: composedRef),
            });
        }

        [Test]
        public void Given_AFocusedRingBehindAComposedStableRef_When_AnUnrelatedRerenderPatchesTheHost_Then_TheRingStaysLit()
        {
            // Arrange — mounted with the UseCallback-composed ref, then really focused.
            _mounted = V.Mount(_host.Root, V.Component(ComposedRingHost, key: "root"));
            _host.Root.Q<VisualElement>("target").Focus();
            _mounted.FlushStateForTest();
            Assume.That(s_ring.IsFocused, Is.True, "Precondition: the ring lit for the focused element");

            // Act — an unrelated state change patches the host; the stable composed identity means
            // the installed ref is left untouched (no cleanup fires on the still-focused element).
            s_bumpComposed.Invoke(1);
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(s_ring.IsFocused, Is.True,
                "A stable composed ref must survive unrelated patches without darkening the ring");
        }

        // GREEN_ON_BASE(characterization): the base lights the ring whatever the panel's last input was.
        [Test]
        public void Given_AComponentUsingUseFocusRing_When_ItsElementGainsFocusWithoutAPointerPress_Then_IsFocusVisibleBecomesTrue()
        {
            // Arrange
            var target = Mount();
            PressAKey();
            Assume.That(s_ring.IsFocusVisible, Is.False, "Precondition: the ring starts dark");

            // Act — focus arrives with no preceding pointer-down (Tab navigation / programmatic Focus).
            using (var evt = FocusEvent.GetPooled()) target.SimulateEvent(evt);
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(s_ring.IsFocusVisible, Is.True);
        }

        [Test]
        public void Given_AComponentUsingUseFocusRing_When_APointerPressOnTheElementCausesTheFocus_Then_IsFocusVisibleStaysFalse()
        {
            // Arrange
            var target = Mount();

            // Act — the click-to-focus path: a pointer-down on the element, then the focus it causes.
            using (var evt = PointerDownEvent.GetPooled()) target.SimulateEvent(evt);
            using (var evt = FocusEvent.GetPooled()) target.SimulateEvent(evt);
            _mounted.FlushStateForTest();

            // Assert — pointer-driven focus is focus, but not VISIBLE focus.
            Assert.That((s_ring.IsFocused, s_ring.IsFocusVisible), Is.EqualTo((true, false)));
        }

        [Component]
        private static VNode CollapsingRingHost()
        {
            var ring = Hooks.UseFocusRing();
            s_ring = ring;
            var (showTarget, setShowTarget) = Hooks.UseState(true);
            s_setShowTarget = setShowTarget;
            return V.Div(children: new VNode[]
            {
                showTarget ? V.Button(name: "target", key: "target", refCallback: ring.Ref) : null,
            });
        }

        [Test]
        public void Given_AFocusedRingElement_When_ItUnmountsWhileTheComponentSurvives_Then_IsFocusedReturnsToFalse()
        {
            // Arrange — REAL panel focus (not a simulated event): the stuck-state correction keys off
            // the focus controller's view of the element at cleanup time.
            _mounted = V.Mount(_host.Root, V.Component(CollapsingRingHost, key: "root"));
            var target = _host.Root.Q<VisualElement>("target");
            target.Focus();
            _mounted.FlushStateForTest();
            Assume.That(s_ring.IsFocused, Is.True, "Precondition: the ring lit for the focused element");

            // Act — the element unmounts while focused; no Blur can reach the already-unhooked
            // signals, so the ref cleanup writes the correction directly (a commit-phase write that
            // the drain's follow-up pass commits). The extra scheduler tick and flush stay: the
            // contract is "settled by the next tick at the latest", not a specific write path.
            s_setShowTarget.Invoke(false);
            _mounted.FlushStateForTest();
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(s_ring.IsFocused, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base never relights a ring on a key press. This case pins that the
        // ring of an element that unmounted while focused stops following the input.
        [Test]
        public void Given_AFocusVisibleRingWhoseElementUnmountedWhileFocused_When_AKeyIsPressed_Then_IsFocusVisibleStaysFalse()
        {
            // Arrange
            _mounted = V.Mount(_host.Root, V.Component(CollapsingRingHost, key: "root"));
            PressAKey();
            _host.Root.Q<VisualElement>("target").Focus();
            _mounted.FlushStateForTest();
            var litWhileFocused = s_ring.IsFocusVisible;
            s_setShowTarget.Invoke(false);
            _mounted.FlushStateForTest();
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            _mounted.FlushStateForTest();

            // Act
            PressAKey();
            _mounted.FlushStateForTest();

            // Assert
            Assert.That((litWhileFocused, s_ring.IsFocusVisible), Is.EqualTo((true, false)));
        }

        private static StateUpdater<bool> s_suspend;
        private static VelvetTaskCompletionSource<int> s_pending;

        [Component]
        private static VNode Reader()
        {
            var (suspended, setSuspended) = Hooks.UseState(false);
            s_suspend = setSuspended;
            var value = Hooks.Use<int>(_ => suspended ? s_pending.Task : VelvetTask.FromResult(0), suspended);
            return V.Label(text: "reader:" + value);
        }

        [Component]
        private static VNode SuspendingRingHost()
            => V.Suspense(fallback: V.Label(text: "loading"), children: new VNode[]
            {
                V.Div(name: "primary", children: new VNode[] { V.Component(RingHost, key: "ring") }),
                V.Component(Reader, key: "reader"),
            });

        // Whether the element was hidden in between.
        private bool HideAndRevealTheFocusedRing(VisualElement parent = null)
        {
            s_pending = new VelvetTaskCompletionSource<int>();
            _mounted = V.Mount(parent ?? _host.Root, V.Component(SuspendingRingHost, key: "root"));
            PressAKey();
            _host.Root.Q<VisualElement>("target").Focus();
            _mounted.FlushStateForTest();
            s_suspend.Invoke(true);
            _mounted.FlushStateForTest();
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            var hidden = _host.Root.Q<VisualElement>("primary").style.display == DisplayStyle.None;
            s_pending.TrySetResult(1);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            _mounted.FlushStateForTest();
            return hidden;
        }

        [Test]
        public void Given_AFocusedRing_When_ASuspenseHidesAndRevealsItBeforeALayoutPass_Then_IsFocusedStaysTrue()
        {
            // Act
            var hidden = HideAndRevealTheFocusedRing();

            // Assert
            Assert.That(hidden ? s_ring.IsFocused : (bool?)null, Is.True);
        }

        [Test]
        public void Given_AFocusVisibleRing_When_ASuspenseHidesAndRevealsItBeforeALayoutPass_Then_IsFocusVisibleStaysTrue()
        {
            // Act
            var hidden = HideAndRevealTheFocusedRing();

            // Assert
            Assert.That(hidden ? s_ring.IsFocusVisible : (bool?)null, Is.True);
        }

        // The panel names the list as its focused element while something inside the list holds the focus.
        [Test]
        public void Given_AFocusedRingInsideAListView_When_ItsElementUnmountsWhileTheComponentSurvives_Then_IsFocusedReturnsToFalse()
        {
            // Arrange
            var list = new ListView();
            _host.Root.Add(list);
            _mounted = V.Mount(list.Q<ScrollView>().contentContainer, V.Component(CollapsingRingHost, key: "root"));
            _host.Root.Q<VisualElement>("target").Focus();
            _mounted.FlushStateForTest();
            var lit = s_ring.IsFocused;

            // Act
            s_setShowTarget.Invoke(false);
            _mounted.FlushStateForTest();
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(lit ? s_ring.IsFocused : (bool?)null, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base's ref cleanup leaves the flag of a ring inside a list as it was.
        [Test]
        public void Given_AFocusedRingInsideAListView_When_ASuspenseHidesAndRevealsItBeforeALayoutPass_Then_IsFocusedStaysTrue()
        {
            // Arrange
            var list = new ListView();
            _host.Root.Add(list);

            // Act
            var hidden = HideAndRevealTheFocusedRing(list.Q<ScrollView>().contentContainer);

            // Assert
            Assert.That(hidden ? s_ring.IsFocused : (bool?)null, Is.True);
        }

        [Component]
        private static VNode SwappingRingHost()
        {
            var ring = Hooks.UseFocusRing();
            s_ring = ring;
            var (swapped, setSwapped) = Hooks.UseState(false);
            s_setShowTarget = setSwapped;
            return V.Div(children: new VNode[]
            {
                swapped
                    ? (VNode)V.Div(name: "target2", key: "t", refCallback: ring.Ref)
                    : V.Button(name: "target", key: "t", refCallback: ring.Ref),
            });
        }

        [Test]
        public void Given_AFocusedRingElement_When_TheRefMovesToAReplacementElement_Then_IsFocusedReturnsToFalse()
        {
            // Arrange
            _mounted = V.Mount(_host.Root, V.Component(SwappingRingHost, key: "root"));
            _host.Root.Q<VisualElement>("target").Focus();
            _mounted.FlushStateForTest();
            Assume.That(s_ring.IsFocused, Is.True, "Precondition: the ring lit for the focused element");

            // Act — a same-key type flip replaces the element under the SAME ref in one flush: the
            // old element's focus dies with it and the replacement was never focused, so the OLD
            // hookup's cleanup must write the correction even though a newer hookup follows it in
            // the same flush. The extra tick and flush stay: the contract is "settled by the next
            // tick at the latest", not a specific write path.
            s_setShowTarget.Invoke(true);
            _mounted.FlushStateForTest();
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(s_ring.IsFocused, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base lights the ring whatever the panel's last input was.
        [Test]
        public void Given_AFocusVisibleRing_When_TheElementBlurs_Then_IsFocusVisibleReturnsToFalse()
        {
            // Arrange
            var target = Mount();
            PressAKey();
            using (var evt = FocusEvent.GetPooled()) target.SimulateEvent(evt);
            _mounted.FlushStateForTest();
            Assume.That(s_ring.IsFocusVisible, Is.True, "Precondition: the ring lit for keyboard focus");

            // Act
            using (var evt = BlurEvent.GetPooled()) target.SimulateEvent(evt);
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(s_ring.IsFocusVisible, Is.False);
        }
    }
}
