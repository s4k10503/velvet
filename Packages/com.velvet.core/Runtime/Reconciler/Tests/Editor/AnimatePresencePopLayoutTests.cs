using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements.TestFramework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins <see cref="AnimatePresenceMode.PopLayout"/>: the instant a keyed child starts exiting, it is pulled
    /// out of layout flow and pinned via inline absolute positioning (position/left/top/width/height) at the
    /// last rect it occupied, so still-present siblings are free to reflow into its place while its exit
    /// animation finishes on top of them. The pin is captured from the child's own last resolved layout, so a
    /// cancelled exit (the key re-added before the animation finishes) can simply clear those five inline
    /// styles to rejoin normal flow. Under <see cref="AnimatePresenceMode.Sync"/> (the default) none of this
    /// applies — an exiting child keeps participating in flow exactly like an ordinary in-flow exit, with no
    /// PopLayout pin applied.
    /// Mounted in a real <see cref="UnityEditor.EditorWindow"/> panel with a forced layout pass, because the pin only
    /// applies when the child's resolved rect is already finite (an un-laid-out panel leaves it NaN).
    /// </summary>
    [TestFixture]
    internal sealed class AnimatePresencePopLayoutTests : PanelTestBase
    {
        private readonly record struct SetState(string Keys);

        private sealed class SetStore : Store<SetState>
        {
            public SetStore() : base(new SetState("abc")) { }
            public void Set(string keys) => SetState(_ => new SetState(keys));
            protected override void ResetCore() => SetState(_ => new SetState("abc"));
        }

        private static SetStore s_store;
        private static AnimatePresenceMode s_mode;
        private static bool s_classicTransition;
        private static bool s_fragments;
        private static readonly Dictionary<string, MotionVariant> s_fade = new()
        {
            ["visible"] = "opacity-100",
            ["hidden"] = "opacity-0",
        };

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();
            s_store = null;
            s_mode = AnimatePresenceMode.PopLayout;
            s_classicTransition = false;
            s_fragments = false;
        }

        [Component]
        private static VNode PresenceList()
        {
            var keys = Hooks.UseStore(s_store, s => s.Keys);
            var children = new List<VNode>();
            foreach (var key in keys)
            {
                var motion = V.Motion(name: "item-" + key, key: s_fragments ? null : key.ToString(),
                    className: "w-[60px] h-[24px]",
                    variants: s_fade, animate: "visible", exit: "hidden",
                    transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false);
                children.Add(s_fragments ? V.Fragment(new[] { motion }, key: key.ToString()) : motion);
            }
            return V.Div(name: "presence-host", children: new VNode[]
            {
                V.AnimatePresence(key: "presence", mode: s_mode, children: children.ToArray()),
            });
        }

        // Mounts the list and forces a real layout pass so every child's `.layout` is finite BEFORE any exit
        // starts: the reconciler reads that pre-exit rect to pin a ghost, and by design skips pinning
        // altogether when it is not finite (an un-forced EditMode layout pass leaves it NaN).
        private MountedTree MountLaidOut()
        {
            var mounted = V.Mount(_window.rootVisualElement, V.Component(PresenceList, key: "list"));
            EditorPanelTestHelpers.ForcePanelUpdate(_window.rootVisualElement.panel);
            return mounted;
        }

        // "item-b" itself is z-managed (absolute + z-10): its real content relocates into "presence-host"'s own
        // front band, with a Motion child (found via FindFirstMotionDescendant, since the presence
        // child's own node is the Div wrapper, not a MotionNode) driving the actual enter/exit variants — an
        // "animated top-most modal" shape. The wrapper Div carries the name and the key; the z-layer placeholder
        // FiberZLayerCoordinator.CreatePlaceholder builds carries no name at all, so a query by name always
        // resolves the real element regardless of which one the animation machinery held as its own anchor.
        [Component]
        private static VNode ZManagedPresenceList()
        {
            var keys = Hooks.UseStore(s_store, s => s.Keys);
            var children = new List<VNode>();
            foreach (var key in keys)
            {
                // A classic preset when the test asks for one (its enter/exit dispatches against the keyed
                // child's anchor — the shape that pins anchor-resolution regressions), else the variant
                // trio (whose class swaps dispatch against the Motion's own element instead).
                var motion = s_classicTransition
                    ? V.Motion(className: "w-[60px] h-[24px]", transition: StyleTransition.Fade)
                    : V.Motion(className: "w-[60px] h-[24px]",
                        variants: s_fade, animate: "visible", exit: "hidden",
                        transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false);
                children.Add(V.Div(name: "item-" + key, key: key.ToString(), className: "absolute z-10",
                    children: new VNode[] { motion }));
            }
            return V.Div(name: "presence-host", className: "relative", children: new VNode[]
            {
                V.AnimatePresence(key: "presence", mode: s_mode, children: children.ToArray()),
            });
        }

        // The z-* scope gate classifies "item-b" from its class NAME array alone (no live style needed), but
        // the bundled utility sheet is attached anyway so "absolute"/"relative" also resolve visually, matching
        // real usage (see ZIndexPanelTests.Mount's own comment on this same attach).
        private MountedTree MountZManagedLaidOut()
        {
            VelvetStyleUtilities.AttachTo(_window.rootVisualElement);
            var mounted = V.Mount(_window.rootVisualElement, V.Component(ZManagedPresenceList, key: "list"));
            EditorPanelTestHelpers.ForcePanelUpdate(_window.rootVisualElement.panel);
            return mounted;
        }

        // GREEN_ON_BASE(refactor): the base pins the real element too; only the precondition's wording changed.
        [Test]
        public void Given_AZManagedKeyedChild_When_ItsPopLayoutExitStarts_Then_TheRealElementNotThePlaceholderIsPinned()
        {
            // Arrange — "item-b" is a z-managed absolute Div; force a real layout pass so its pre-exit rect is
            // finite before the exit starts (the pin bails out silently on a non-finite rect either way, which
            // would make this test uninformative regardless of the fix).
            using var store = new SetStore();
            s_store = store;
            using var mounted = MountZManagedLaidOut();
            var ctx = mounted.Root.Reconciler.HostContext();
            var scheduler = ctx.BatchScheduler;
            var item = _window.rootVisualElement.Q<VisualElement>("item-b");
            Assume.That(ctx.Host.ZLayers.ZLayerMembers.ContainsKey(item), Is.True,
                "Precondition: item-b actually relocated into the front band");
            Assume.That(float.IsFinite(item.layout.width), Is.True,
                "Precondition: item-b's pre-exit rect is finite");

            // Act — remove the middle child; PopLayout pins the exiting ghost's anchor out of flow.
            store.Set("ac");
            scheduler.DrainImmediateForTest();

            // Assert — the pin landed on the REAL element (found by name — the placeholder carries no name at
            // all), not silently on a zero-size placeholder the animation dispatch held as its anchor instead.
            Assert.That(_window.rootVisualElement.Q<VisualElement>("item-b").style.position.value,
                Is.EqualTo(Position.Absolute));
        }

        // ZManagedPresenceList with the presence itself taken out of the tree when the keys read "-".
        [Component]
        private static VNode RemovableZManagedPresenceList()
        {
            var keys = Hooks.UseStore(s_store, s => s.Keys);
            if (keys == "-") return V.Div(name: "presence-host", className: "relative");
            var children = new List<VNode>();
            foreach (var key in keys)
            {
                var motion = V.Motion(className: "w-[60px] h-[24px]",
                    variants: s_fade, animate: "visible", exit: "hidden",
                    transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false);
                children.Add(V.Div(name: "item-" + key, key: key.ToString(), className: "absolute z-10",
                    children: new VNode[] { motion }));
            }
            return V.Div(name: "presence-host", className: "relative", children: new VNode[]
            {
                V.AnimatePresence(key: "presence", mode: s_mode, children: children.ToArray()),
            });
        }

        // GREEN_ON_BASE(characterization): the base already unpins it; deleting `ctx.Host.ZLayers.PinnedGhosts.Remove(real);` from TakeReal reddens it.
        [Test]
        public void Given_AZManagedGhostPinnedByAPopLayoutExit_When_ThePresenceLeavesTheTree_Then_TheGhostIsNoLongerPinned()
        {
            // Arrange
            using var store = new SetStore();
            s_store = store;
            VelvetStyleUtilities.AttachTo(_window.rootVisualElement);
            using var mounted = V.Mount(_window.rootVisualElement, V.Component(RemovableZManagedPresenceList, key: "list"));
            EditorPanelTestHelpers.ForcePanelUpdate(_window.rootVisualElement.panel);
            var ctx = mounted.Root.Reconciler.HostContext();
            var scheduler = ctx.BatchScheduler;
            var item = _window.rootVisualElement.Q<VisualElement>("item-b");
            store.Set("ac");
            scheduler.DrainImmediateForTest();
            var pinned = ctx.Host.ZLayers.PinnedGhosts.TryGetValue(item, out _);

            // Act
            store.Set("-");
            scheduler.DrainImmediateForTest();

            // Assert — a ghost the exit never pinned reads as null, which the expected value is not
            bool? stillPinned = pinned ? ctx.Host.ZLayers.PinnedGhosts.TryGetValue(item, out _) : null;
            Assert.That(stillPinned, Is.EqualTo(false));
        }

        // GREEN_ON_BASE(refactor): this fixture and case are unchanged; they share a file with the pop-layout flow fixture, whose SetUp now attaches the bundled sheet.
        [Test]
        public void Given_AZManagedElementWrappingMotion_When_FindFirstMotionDescendantRuns_Then_ReturnsTheNestedMotion()
        {
            // Arrange — a z-managed (absolute + z-10) Div wrapping a Motion: the only shape that can combine
            // z-* with an AnimatePresence-driven Motion, since z-* on a Motion itself is a documented no-op.
            var motion = V.Motion(transition: StyleTransition.FadeSlideUp);
            var wrapper = V.Div(className: "absolute z-10", children: new VNode[] { motion });

            // Act
            var resolved = PresenceChildren.FindFirstMotionDescendant(wrapper);

            // Assert — the walk descends into the z-managed wrapper's own children, exactly as it already does
            // for the transparent Provider/Fragment wrappers, so AnimatePresence's enter/exit dispatch can read
            // Transition + OnEnterComplete off the same node this method surfaces for an ordinary (non-z) wrap.
            Assert.That(resolved, Is.SameAs(motion));
        }

        // GREEN_ON_BASE(refactor): this fixture and case are unchanged; they share a file with the pop-layout flow fixture, whose SetUp now attaches the bundled sheet.
        [Test]
        public void Given_ANewlyAddedZManagedPresenceChild_When_ItEntersAndDrains_Then_TheEnterDispatchTargetsTheRealElement()
        {
            // Arrange — mount with "b" absent (its own Div/Motion never render this pass), mirroring the
            // "modal added to an already-mounted AnimatePresence" shape — the single most common
            // AnimatePresence+z use case — where the Initial flag's first-mount suppression does not apply.
            // A CLASSIC preset drives the enter so the dispatch targets the keyed child's anchor — the
            // very resolution this test pins (a variant Motion's enter targets the Motion's own element
            // instead, sidestepping the anchor entirely).
            s_classicTransition = true;
            using var store = new SetStore();
            s_store = store;
            store.Set("ac");
            using var mounted = MountZManagedLaidOut();
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Assume.That(_window.rootVisualElement.Q<VisualElement>("item-b"), Is.Null,
                "Precondition: item-b has not mounted yet");

            // Act — add "b"; its creation and this render's enter dispatch both run inside this SAME
            // synchronous pass, before the post-pass drain that (without registering the pair at creation,
            // FiberZLayerCoordinator.OnCreated) would be the only place ZLayerPlaceholders learns about it.
            store.Set("abc");
            scheduler.DrainImmediateForTest();

            // Assert — PlayEnter's own transition-duration inline write (applied synchronously, not deferred)
            // landed on the REAL element found by name, so the enter's anchor was resolved through the
            // registry to `real`, not left as the zero-size placeholder EmitPresenceChild would otherwise have
            // returned at this still-synchronous point.
            var real = _window.rootVisualElement.Q<VisualElement>("item-b");
            Assert.That(real.style.transitionDuration.keyword, Is.Not.EqualTo(StyleKeyword.Null));
        }

        // GREEN_ON_BASE(refactor): this fixture and case are unchanged; they share a file with the pop-layout flow fixture, whose SetUp now attaches the bundled sheet.
        [Test]
        public void Given_AZManagedPopLayoutExitInFlight_When_TheKeyReturnsBeforeItFinishes_Then_TheRealElementRejoinsFlowWithoutStrayGeometry()
        {
            // Arrange — item-b's exit has started (pinned on the REAL element via the registry); its 0.3s
            // duration has not elapsed (the EditMode scheduler never ticks a scheduled swap on its own).
            using var store = new SetStore();
            s_store = store;
            using var mounted = MountZManagedLaidOut();
            var ctx = mounted.Root.Reconciler.Context;
            var scheduler = ctx.BatchScheduler;
            store.Set("ac");
            scheduler.DrainImmediateForTest();
            var pinnedBeforeCancel = _window.rootVisualElement.Q<VisualElement>("item-b");
            var positionWhilePinned = pinnedBeforeCancel.style.position.value;

            // Act — re-add the key before the exit finishes, cancelling it.
            store.Set("abc");
            scheduler.DrainImmediateForTest();

            // Assert — the cancel clears item-b's own pin (position back to Null, rejoining
            // normal flow) AND leaves its width untouched by the nested Motion's own w-[60px] class: PresencePopLayoutPin.Restore reapplies the ANCHOR's own declared classes (item-b's
            // "absolute z-10", neither an arbitrary-value token), not the differently-classed Motion nested
            // inside it — a stray reapply from the wrong element's class list would otherwise leave a
            // concrete (non-Null) width behind. The pin itself is asserted first: an element that was never
            // pinned reads Null on both counts without the cancel clearing anything.
            var restored = _window.rootVisualElement.Q<VisualElement>("item-b");
            Assert.That(
                (positionWhilePinned, restored.style.position.keyword, restored.style.width.keyword),
                Is.EqualTo((Position.Absolute, StyleKeyword.Null, StyleKeyword.Null)));
        }

        // GREEN_ON_BASE(refactor): this fixture and case are unchanged; they share a file with the pop-layout flow fixture, whose SetUp now attaches the bundled sheet.
        [Test]
        public void Given_APopLayoutModeChild_When_ItStartsExiting_Then_ItsInlinePositionBecomesAbsolute()
        {
            // Arrange — three keyed children laid out in a real panel, so item-b already has a finite
            // resolved rect before its exit starts.
            using var store = new SetStore();
            s_store = store;
            using var mounted = MountLaidOut();
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            var item = _window.rootVisualElement.Q<VisualElement>("item-b");
            Assume.That(float.IsFinite(item.layout.width), Is.True,
                "Precondition: the panel already laid out item-b (finite rect) before the exit starts");

            // Act — remove the middle child; PopLayout pins its ghost out of flow the instant its exit starts.
            store.Set("ac");
            scheduler.DrainImmediateForTest();

            // Assert — the exiting ghost is pinned via inline absolute positioning.
            Assert.That(_window.rootVisualElement.Q<VisualElement>("item-b").style.position.value,
                Is.EqualTo(Position.Absolute));
        }

        private static string[] ItemsInPaintOrder(VisualElement host)
        {
            var names = new List<string>();
            foreach (var child in host.Children())
            {
                if (child.name != null && child.name.StartsWith("item-", StringComparison.Ordinal))
                {
                    names.Add(child.name);
                }
            }
            return names.ToArray();
        }

        [Test]
        public void Given_APopLayoutModeChild_When_ItStartsExiting_Then_ItPaintsAfterTheSiblingsDeclaredAfterIt()
        {
            // Arrange
            using var store = new SetStore();
            s_store = store;
            using var mounted = MountLaidOut();
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;

            // Act
            store.Set("ac");
            scheduler.DrainImmediateForTest();

            // Assert
            Assert.That(ItemsInPaintOrder(_window.rootVisualElement.Q<VisualElement>("presence-host")),
                Is.EqualTo(new[] { "item-a", "item-c", "item-b" }));
        }

        [Test]
        public void Given_APopLayoutExitInFlight_When_TheKeyReturnsBeforeItFinishes_Then_ItPaintsInItsDeclaredPlaceAgain()
        {
            // Arrange
            using var store = new SetStore();
            s_store = store;
            using var mounted = MountLaidOut();
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            store.Set("ac");
            scheduler.DrainImmediateForTest();
            var host = _window.rootVisualElement.Q<VisualElement>("presence-host");
            var whileExiting = ItemsInPaintOrder(host);

            // Act
            store.Set("abc");
            scheduler.DrainImmediateForTest();

            // Assert
            Assert.That((string.Join(",", whileExiting), string.Join(",", ItemsInPaintOrder(host))),
                Is.EqualTo(("item-a,item-c,item-b", "item-a,item-b,item-c")));
        }

        [Test]
        public void Given_APopLayoutModeChild_When_Pinned_Then_ItsInlineRectMatchesItsLastLaidOutBox()
        {
            // Arrange — capture item-b's last resolved (parent-relative) rect before removing it, so the
            // pinned inline rect can be checked against the box it actually occupied in flow.
            using var store = new SetStore();
            s_store = store;
            using var mounted = MountLaidOut();
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            var item = _window.rootVisualElement.Q<VisualElement>("item-b");
            var lastLayout = item.layout;
            Assume.That(float.IsFinite(lastLayout.height), Is.True,
                "Precondition: item-b's pre-exit rect is finite");

            // Act — remove the middle child, pinning its ghost out of flow at that captured rect.
            store.Set("ac");
            scheduler.DrainImmediateForTest();

            // Assert — the pinned inline box (left/top/width/height) matches the rect it held in flow, so
            // still-present siblings are freed to reflow into exactly the space it no longer occupies.
            var pinned = _window.rootVisualElement.Q<VisualElement>("item-b");
            Assert.That(
                (pinned.style.left.value.value, pinned.style.top.value.value,
                    pinned.style.width.value.value, pinned.style.height.value.value),
                Is.EqualTo((lastLayout.x, lastLayout.y, lastLayout.width, lastLayout.height)));
        }

        // GREEN_ON_BASE(refactor): this fixture and case are unchanged; they share a file with the pop-layout flow fixture, whose SetUp now attaches the bundled sheet.
        [Test]
        public void Given_APopLayoutExitInFlight_When_TheKeyReturnsBeforeItFinishes_Then_ItsInlinePositionClearsToNull()
        {
            // Arrange — item-b's exit has started (and is pinned out of flow); its 0.3s duration has not
            // elapsed (the EditMode scheduler never ticks a scheduled swap on its own), so it is still exiting.
            using var store = new SetStore();
            s_store = store;
            using var mounted = MountLaidOut();
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            store.Set("ac");
            scheduler.DrainImmediateForTest();
            var pinnedBeforeCancel = _window.rootVisualElement.Q<VisualElement>("item-b");
            var positionWhilePinned = pinnedBeforeCancel.style.position.value;

            // Act — re-add the key before the exit finishes, cancelling it.
            store.Set("abc");
            scheduler.DrainImmediateForTest();

            // Assert — the cancel clears the inline position back to Null, rejoining normal flow. A ghost that
            // was never pinned reads Null already, so the pin is asserted with the clear.
            Assert.That(
                (positionWhilePinned,
                    _window.rootVisualElement.Q<VisualElement>("item-b").style.position.keyword),
                Is.EqualTo((Position.Absolute, StyleKeyword.Null)));
        }

        // GREEN_ON_BASE(refactor): this fixture and case are unchanged; they share a file with the pop-layout flow fixture, whose SetUp now attaches the bundled sheet.
        [Test]
        public void Given_AKeyedFragmentChild_When_ItsPopLayoutExitStarts_Then_ItStaysInFlow()
        {
            // Arrange — each keyed child is a Fragment around its Motion.
            s_fragments = true;
            using var store = new SetStore();
            s_store = store;
            using var mounted = MountLaidOut();
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;

            // Act — remove the middle child.
            store.Set("ac");
            scheduler.DrainImmediateForTest();

            // Assert — the Fragment's element is held for its exit and left unpinned.
            var item = _window.rootVisualElement.Q<VisualElement>("item-b");
            Assert.That((item != null, item?.style.position.keyword), Is.EqualTo((true, (StyleKeyword?)StyleKeyword.Null)));
        }

        // GREEN_ON_BASE(refactor): this fixture and case are unchanged; they share a file with the pop-layout flow fixture, whose SetUp now attaches the bundled sheet.
        [Test]
        public void Given_AKeyedFragmentChildExiting_When_TheKeyReturnsBeforeItFinishes_Then_ItsArbitraryWidthSurvives()
        {
            // Arrange — w-[60px] lives only as inline style on the Fragment's Motion, and the removal has started
            // its exit.
            s_fragments = true;
            using var store = new SetStore();
            s_store = store;
            using var mounted = MountLaidOut();
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            store.Set("ac");
            scheduler.DrainImmediateForTest();

            // Act — re-add the key before the exit finishes.
            store.Set("abc");
            scheduler.DrainImmediateForTest();

            // Assert — the inline width is still the one the class wrote.
            var item = _window.rootVisualElement.Q<VisualElement>("item-b");
            Assert.That((item != null, item?.style.width.value.value), Is.EqualTo((true, (float?)60f)));
        }

        // GREEN_ON_BASE(refactor): this fixture and case are unchanged; they share a file with the pop-layout flow fixture, whose SetUp now attaches the bundled sheet.
        [Test]
        public void Given_ASyncModeChild_When_ItIsExiting_Then_ItsInlinePositionStaysNull()
        {
            // Arrange — same three-child list, but under the default Sync mode.
            s_mode = AnimatePresenceMode.Sync;
            using var store = new SetStore();
            s_store = store;
            using var mounted = MountLaidOut();
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;

            // Act — remove the middle child; Sync mode keeps its exit in flow (no pinning).
            store.Set("ac");
            scheduler.DrainImmediateForTest();

            // Assert — no PopLayout pinning applies under Sync mode.
            Assert.That(_window.rootVisualElement.Q<VisualElement>("item-b").style.position.keyword,
                Is.EqualTo(StyleKeyword.Null));
        }
    }

    /// <summary>
    /// Pins PopLayout's geometry against a laid-out (simulated) panel. The pin must reproduce the
    /// child's last visual rect exactly: layout.x/y already include margins, and absolute
    /// positioning applies margins again, so pinning at the raw layout rect makes a margined child
    /// (explicit m-* or the child margins the gap-* emulation writes) jump the instant its exit
    /// starts. Cancelling the exit must restore what the pin overwrote without destroying
    /// arbitrary-value geometry (w-[..]/h-[..] live in those same inline slots and a re-add with an
    /// unchanged class list never re-applies them). And the whole point of the mode — siblings
    /// reflowing immediately — requires the index-driven gap manipulator to stop counting a pinned
    /// (absolute) ghost as an in-flow child.
    /// </summary>
    [TestFixture]
    internal sealed class AnimatePresencePopLayoutFlowTests
    {
        private static readonly Dictionary<string, MotionVariant> s_fade = new()
        {
            ["hidden"] = "opacity-0",
            ["visible"] = "opacity-100",
        };

        private readonly record struct SetState(string Keys);

        private sealed class SetStore : Store<SetState>
        {
            public SetStore(string initial) : base(new SetState(initial)) { }
            public void Set(string keys) => SetState(_ => new SetState(keys));
            protected override void ResetCore() => SetState(_ => new SetState("ab"));
        }

        private static SetStore s_store;
        private static Dictionary<char, string> s_itemClasses;

        private EditorPanelSimulator _sim;

        [SetUp]
        public void SetUp()
        {
            PanelSimulator.ResetCurrentTime();
            _sim = new EditorPanelSimulator { panelSize = new Vector2(800, 600) };
            _sim.ResetTimePerSimulatedFrameToDefault();
            // The row's flex-row is a stylesheet rule, and a laid-out gap spaces the direction the panel resolves.
            VelvetStyleUtilities.AttachTo(_sim.rootVisualElement);
            s_store = null;
            s_itemClasses = null;
        }

        [TearDown]
        public void TearDown()
        {
            _sim?.Dispose();
            _sim = null;
        }

        private VisualElement Root => _sim.rootVisualElement;

        private void Tick() => _sim.FrameUpdateMs(16);

        [Component]
        private static VNode PopRow()
        {
            var keys = Hooks.UseStore(s_store, s => s.Keys);
            var children = new List<VNode>();
            foreach (var key in keys)
            {
                var extra = s_itemClasses != null && s_itemClasses.TryGetValue(key, out var cls) ? " " + cls : "";
                children.Add(V.Motion(name: "item-" + key, key: key.ToString(),
                    className: "h-[20px] w-[40px]" + extra,
                    variants: s_fade, animate: "visible", exit: "hidden",
                    transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false));
            }
            return V.Div(name: "row", className: "flex flex-row gap-x-2", children: new VNode[]
            {
                V.AnimatePresence(key: "presence", initial: false,
                    mode: AnimatePresenceMode.PopLayout, children: children.ToArray()),
            });
        }

        // GREEN_ON_BASE(refactor): the fixture's SetUp now attaches the bundled sheet so the row stays a row under a laid-out gap; this case asks what it asked before.
        [Test]
        public void Given_AGapMarginedChild_When_ItsPopLayoutExitStarts_Then_ItStaysAtItsLastLaidOutPosition()
        {
            // Arrange — [a,b] under gap-x-2: b carries the gap emulation's leading margin, so its
            // laid-out x already includes it.
            using var store = new SetStore("ab");
            s_store = store;
            using var mounted = V.Mount(Root, V.Component(PopRow, key: "row"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            var b = Root.Q<VisualElement>("item-b");
            var xBefore = b.layout.x;
            Assume.That(xBefore, Is.GreaterThan(0f), "Precondition: b sits after a with the gap margin applied");

            // Act — remove b; PopLayout pins it out of flow at its last rect.
            store.Set("a");
            scheduler.DrainImmediateForTest();
            Tick();

            // Assert — the pinned ghost has not moved (no margin double-application jump).
            Assert.That(b.layout.x, Is.EqualTo(xBefore).Within(0.5f));
        }

        // GREEN_ON_BASE(refactor): the fixture's SetUp now attaches the bundled sheet so the row stays a row under a laid-out gap; this case asks what it asked before.
        [Test]
        public void Given_AnArbitraryWidthChild_When_ItsPopLayoutExitIsCancelled_Then_TheWidthSurvives()
        {
            // Arrange — b's width lives ONLY as the resolver-applied inline style of w-[60px].
            s_itemClasses = new Dictionary<char, string> { ['b'] = "w-[60px]" };
            using var store = new SetStore("ab");
            s_store = store;
            using var mounted = V.Mount(Root, V.Component(PopRow, key: "row"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            var b = Root.Q<VisualElement>("item-b");
            Assume.That(b.resolvedStyle.width, Is.EqualTo(60f).Within(0.5f),
                "Precondition: the arbitrary width applied");

            // Act — start the exit (pin overwrites the inline slots), then cancel by re-adding.
            store.Set("a");
            scheduler.DrainImmediateForTest();
            store.Set("ab");
            scheduler.DrainImmediateForTest();
            Tick();

            // Assert — restoring to flow must not destroy the class-owned inline width.
            Assert.That(Root.Q<VisualElement>("item-b").resolvedStyle.width, Is.EqualTo(60f).Within(0.5f));
        }

        // GREEN_ON_BASE(refactor): the fixture's SetUp now attaches the bundled sheet so the row stays a row under a laid-out gap; this case asks what it asked before.
        [Test]
        public void Given_TheFirstChildExitsUnderPopLayout_When_TheGhostIsPinned_Then_TheSurvivorReflowsToTheFront()
        {
            // Arrange — [a,b]: while a exits under PopLayout, b must reflow into a's place
            // immediately (that is the mode's purpose), which requires the gap manipulator to stop
            // counting the pinned ghost as an in-flow child.
            using var store = new SetStore("ab");
            s_store = store;
            using var mounted = V.Mount(Root, V.Component(PopRow, key: "row"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            Assume.That(Root.Q<VisualElement>("item-b").layout.x, Is.GreaterThan(0f),
                "Precondition: b starts behind a");

            // Act — remove a (the FIRST child) and let layout settle while the ghost is pinned.
            store.Set("b");
            scheduler.DrainImmediateForTest();
            Tick();

            // Assert — the survivor now leads the row (no leading gap margin, no reserved slot).
            Assert.That(Root.Q<VisualElement>("item-b").layout.x, Is.EqualTo(0f).Within(0.5f));
        }
    }

    /// <summary>
    /// PopLayout inside an actual <c>flex-row-reverse</c> container (as opposed to a
    /// <c>space-x-reverse</c> marker on a non-reversed row): the gap emulation's margin lands on the
    /// TRAILING edge (<c>margin-right</c>), the one edge <see cref="PresencePopLayoutPin.Pin"/>
    /// does NOT subtract (it only reads <c>marginLeft</c>/<c>marginTop</c>) — reasoning says the pin still
    /// reproduces the exact last laid-out position because that subtraction is 0, so this locks it with a
    /// test instead of trusting the reasoning. Runs in its OWN isolated <c>EditorPanelSimulator</c> with the
    /// bundled <c>StyleUtilities.uss</c> attached (<c>flex-row-reverse</c> is a USS-only rule — see
    /// <c>Documentation~/styling-flexbox-and-gap.md</c>), kept separate from
    /// <see cref="AnimatePresencePopLayoutFlowTests"/> so attaching a stylesheet here cannot perturb that
    /// fixture's existing (deliberately stylesheet-less) assertions.
    /// </summary>
    [TestFixture]
    internal sealed class AnimatePresencePopLayoutReversedRowTests
    {
        private const string StyleSheetPath = "Packages/com.velvet.core/Runtime/Styles/StyleUtilities.uss";

        private static readonly Dictionary<string, MotionVariant> s_fade = new()
        {
            ["hidden"] = "opacity-0",
            ["visible"] = "opacity-100",
        };

        private readonly record struct SetState(string Keys);

        private sealed class SetStore : Store<SetState>
        {
            public SetStore(string initial) : base(new SetState(initial)) { }
            public void Set(string keys) => SetState(_ => new SetState(keys));
            protected override void ResetCore() => SetState(_ => new SetState("ab"));
        }

        private static SetStore s_store;

        private EditorPanelSimulator _sim;

        [SetUp]
        public void SetUp()
        {
            PanelSimulator.ResetCurrentTime();
            _sim = new EditorPanelSimulator { panelSize = new Vector2(800, 600) };
            _sim.ResetTimePerSimulatedFrameToDefault();
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(StyleSheetPath);
            Assume.That(sheet, Is.Not.Null, "Precondition: the bundled StyleUtilities.uss loads");
            _sim.rootVisualElement.styleSheets.Add(sheet);
            s_store = null;
        }

        [TearDown]
        public void TearDown()
        {
            _sim?.Dispose();
            _sim = null;
        }

        private VisualElement Root => _sim.rootVisualElement;

        private void Tick() => _sim.FrameUpdateMs(16);

        [Component]
        private static VNode PopRowReversed()
        {
            var keys = Hooks.UseStore(s_store, s => s.Keys);
            var children = new List<VNode>();
            foreach (var key in keys)
            {
                children.Add(V.Motion(name: "item-" + key, key: key.ToString(), className: "h-[20px] w-[40px]",
                    variants: s_fade, animate: "visible", exit: "hidden",
                    transition: new StyleTransitionConfig { DurationSec = 0.3f }, enterOnMount: false));
            }
            return V.Div(name: "row", className: "flex flex-row-reverse gap-x-2", children: new VNode[]
            {
                V.AnimatePresence(key: "presence", initial: false,
                    mode: AnimatePresenceMode.PopLayout, children: children.ToArray()),
            });
        }

        // GREEN_ON_BASE(refactor): this fixture and case are unchanged; they share a file with the pop-layout flow fixture, whose SetUp now attaches the bundled sheet.
        [Test]
        public void Given_ATrailingGapMarginedChildInAReversedRow_When_ItsPopLayoutExitStarts_Then_ItStaysAtItsLastLaidOutPosition()
        {
            // Arrange — [a,b] under an actual flex-row-reverse container: b (not a — the first child never
            // carries a gap margin) carries margin-right (trailing), not margin-left, so
            // PresencePopLayoutPin.Pin's marginLeft/marginTop-only subtraction sees a zero leading margin on
            // the very element it pins.
            using var store = new SetStore("ab");
            s_store = store;
            using var mounted = V.Mount(Root, V.Component(PopRowReversed, key: "row"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            Tick();
            var b = Root.Q<VisualElement>("item-b");
            var xBefore = b.layout.x;
            Assume.That(b.style.marginRight.value.value, Is.GreaterThan(0f),
                "Precondition: b carries the trailing gap margin in the reversed container");

            // Act — remove b (the child whose OWN margin is the trailing one) and let PopLayout pin it.
            store.Set("a");
            scheduler.DrainImmediateForTest();
            Tick();

            // Assert — the pinned ghost (b) has not moved from its last laid-out position.
            Assert.That(b.layout.x, Is.EqualTo(xBefore).Within(0.5f));
        }

        // The pin test above deliberately keeps its trailing-margin check as an Assume (the pin, not the
        // edge, is its subject — a tolerance comparison belongs on the pin assertion, not welded onto a
        // precondition). If the edge-flip regressed, that Assume would report Inconclusive rather than
        // Failed, which would not reliably turn CI red. This test asserts the same arrangement directly, so
        // a regression here fails loudly instead of merely invalidating a precondition elsewhere.
        // GREEN_ON_BASE(refactor): this fixture and case are unchanged; they share a file with the pop-layout flow fixture, whose SetUp now attaches the bundled sheet.
        [Test]
        public void Given_AFlexRowReverseGapContainer_When_Reconciled_Then_TheSecondChildCarriesTheTrailingMargin()
        {
            // Arrange / Act
            using var store = new SetStore("ab");
            s_store = store;
            using var mounted = V.Mount(Root, V.Component(PopRowReversed, key: "row"));
            Tick();
            Tick();

            // Assert — gap-x-2 == 8px (see _tokens.uss).
            Assert.That(Root.Q<VisualElement>("item-b").style.marginRight.value.value, Is.EqualTo(8f));
        }
    }
}
