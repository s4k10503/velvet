using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;
using UnityEditor.UIElements.TestFramework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the runtime variant-swap path — a mounted Motion whose effective animate label changes,
    /// directly or through label inheritance — to the SAME transition semantics as mount enters and
    /// presence exits: the swap must ride the Motion's own <see cref="StyleTransitionConfig"/>
    /// (inline duration/easing plus any orchestrated stagger delay for tweens; the spring integrator
    /// for spring configs) instead of applying the class diff instantly and relying on whatever
    /// transition utilities the element happens to declare. Framer applies <c>transition</c> to
    /// every animate update, so a config-carrying label flip that snaps is a parity break. Because
    /// the swap is deferred (not applied inside the patch), an interrupted flip must still settle at
    /// the latest resting variant with the inline slots released, and a stagger-parked swap must
    /// survive a keyed reorder's transient detach (the panel-root-host discipline every other
    /// must-fire timer follows). Also pins ownership of a pending swap play (an orchestrated
    /// staggerChildren/delayChildren claim) against a presence exit starting on the SAME element: the
    /// swap is scheduled as an ordinary pending enter, so the existing enter/exit self-cancel
    /// discipline — <c>CancelEnter</c>, already called before <c>PlayExit</c> in
    /// <c>GeneralPathReconciler</c> — is the whole ownership mechanism, and an exit starting while a
    /// stagger-parked swap is still scheduled must cancel it and play on its own schedule instead of
    /// inheriting the stale delay.
    /// </summary>
    [TestFixture]
    internal sealed class MotionRuntimeSwapTests
    {
        private static readonly Dictionary<string, MotionVariant> s_fade = new()
        {
            ["hidden"] = "opacity-0",
            ["visible"] = "opacity-100",
        };

        private readonly record struct LabelState(string Label);

        private sealed class LabelStore : Store<LabelState>
        {
            public LabelStore() : base(new LabelState("hidden")) { }
            public void Set(string label) => SetState(_ => new LabelState(label));
            protected override void ResetCore() => SetState(_ => new LabelState("hidden"));
        }

        private readonly record struct SetState(string Keys);

        private sealed class SetStore : Store<SetState>
        {
            public SetStore(string initial) : base(new SetState(initial)) { }
            public void Set(string keys) => SetState(_ => new SetState(keys));
            protected override void ResetCore() => SetState(_ => new SetState("x"));
        }

        private static LabelStore s_labelStore;
        private static SetStore s_keyStore;

        private EditorPanelSimulator _sim;
        private Reconciler _reconciler;

        [SetUp]
        public void SetUp()
        {
            PanelSimulator.ResetCurrentTime();
            _sim = new EditorPanelSimulator { panelSize = new Vector2(800, 600) };
            _sim.ResetTimePerSimulatedFrameToDefault();
            // The spring case reads resolvedStyle across the swap, so the utility classes the
            // variants name must actually resolve (opacity-0 -> 0); the inline-slot and class-list
            // assertions elsewhere don't care, and no element here declares transition utilities.
            VelvetStyleUtilities.AttachTo(_sim.rootVisualElement);
            _reconciler = new Reconciler();
            s_labelStore = null;
            s_keyStore = null;
        }

        [TearDown]
        public void TearDown()
        {
            _reconciler?.Dispose();
            _sim?.Dispose();
            _sim = null;
        }

        private VisualElement Root => _sim.rootVisualElement;

        private void Tick() => _sim.FrameUpdateMs(16);

        private void AdvancePast(float seconds)
        {
            var steps = (int)((seconds + 0.2f) * 1000f / 16f) + 1;
            for (var i = 0; i < steps; i++) Tick();
        }

        private static bool InlineDurationIsSet(VisualElement element)
        {
            var duration = element.style.transitionDuration;
            return duration.keyword != StyleKeyword.Null && duration.value != null && duration.value.Count > 0;
        }

        [Component]
        private static VNode LabeledBox()
        {
            var label = Hooks.UseStore(s_labelStore, s => s.Label);
            return V.Div(name: "wrap", children: new VNode[]
            {
                V.Motion(key: "m", name: "m", variants: s_fade, animate: label,
                    transition: new StyleTransitionConfig { DurationSec = 0.35f }, enterOnMount: false),
            });
        }

        private static readonly Dictionary<string, MotionVariant> s_fadeWithInstantHalf = new()
        {
            ["hidden"] = "opacity-0",
            ["visible"] = "opacity-100",
            ["half"] = new MotionVariant("opacity-50", StyleTransitionConfig.None),
            ["tagged"] = new MotionVariant("tag-b", StyleTransitionConfig.None),
        };

        [Component]
        private static VNode InstantHalfBox()
        {
            var label = Hooks.UseStore(s_labelStore, s => s.Label);
            return V.Motion(key: "m", name: "m", variants: s_fadeWithInstantHalf, animate: label,
                transition: new StyleTransitionConfig { DurationSec = 0.35f }, enterOnMount: false);
        }

        private static readonly Dictionary<string, MotionVariant> s_taggedLit = new()
        {
            ["off"] = "opacity-0",
            ["lit"] = "opacity-100 tagged",
            ["dim"] = new MotionVariant("opacity-50", StyleTransitionConfig.None),
        };

        // The Motion's own className repeats a class of its lit pose.
        [Component]
        private static VNode TaggedBox()
        {
            var label = Hooks.UseStore(s_labelStore, s => s.Label);
            return V.Motion(key: "m", name: "m", className: "tagged", variants: s_taggedLit, animate: label,
                transition: new StyleTransitionConfig { DurationSec = 0.35f }, enterOnMount: false);
        }

        private static int s_enterCompletions;

        // A presence child that follows its parent's labels, entering from the inherited initial pose on the Fade
        // preset's timing. While the label is null none reaches it, and it plays the preset's classic enter.
        [Component]
        private static VNode FadingFollower()
        {
            var label = Hooks.UseStore(s_labelStore, s => s.Label);
            return V.Motion(name: "parent", initial: "hidden", animate: label, children: new VNode[]
            {
                V.AnimatePresence(key: "presence", children: new VNode[]
                {
                    V.Motion(key: "a", name: "item", variants: s_fadeWithInstantHalf, transition: StyleTransition.Fade,
                        onEnterComplete: () => s_enterCompletions++),
                }),
            });
        }

        private static int s_mountEnterCompletions;

        // Enters from hidden on a tween, and dim is reached on no transition at all.
        private static readonly Dictionary<string, MotionVariant> s_enteringPoses = new()
        {
            ["hidden"] = new MotionVariant("opacity-0", new StyleTransitionConfig { DurationSec = 0.35f }),
            ["shown"] = new MotionVariant("opacity-100", new StyleTransitionConfig { DurationSec = 0.35f }),
            ["dim"] = new MotionVariant("opacity-50", StyleTransitionConfig.None),
        };

        [Component]
        private static VNode EnteringBox()
        {
            var label = Hooks.UseStore(s_labelStore, s => s.Label);
            return V.Motion(name: "m", initial: "hidden", animate: label, variants: s_enteringPoses,
                transition: new StyleTransitionConfig { DurationSec = 0.35f },
                onEnterComplete: () => s_mountEnterCompletions++);
        }

        [Component]
        private static VNode EnteringPresence()
        {
            var label = Hooks.UseStore(s_labelStore, s => s.Label);
            var keys = Hooks.UseStore(s_keyStore, s => s.Keys);
            var children = new List<VNode>();
            foreach (var key in keys)
            {
                children.Add(V.Motion(key: key.ToString(), name: "m", initial: "hidden", animate: label,
                    variants: s_enteringPoses, transition: new StyleTransitionConfig { DurationSec = 0.35f },
                    onEnterComplete: () => s_mountEnterCompletions++));
            }
            return V.AnimatePresence(key: "presence", children: children.ToArray());
        }

        private static string OpacityClasses(VisualElement element)
            => string.Join(" ", element.GetClasses().Where(c => c.StartsWith("opacity-")).OrderBy(c => c));

        [Component]
        private static VNode SpringBox()
        {
            var label = Hooks.UseStore(s_labelStore, s => s.Label);
            return V.Div(name: "wrap", children: new VNode[]
            {
                V.Motion(key: "m", name: "m", variants: s_fade, animate: label,
                    transition: new StyleTransitionConfig
                    {
                        Type = TransitionType.Spring,
                        Stiffness = 170f,
                        Damping = 26f,
                    }, enterOnMount: false),
            });
        }

        [Component]
        private static VNode StaggeredRow()
        {
            var label = Hooks.UseStore(s_labelStore, s => s.Label);
            return V.Motion(key: "p", name: "p", animate: label,
                transition: new StyleTransitionConfig { DurationSec = 0.2f, StaggerChildrenSec = 0.5f },
                children: new VNode[]
                {
                    V.Motion(key: "c0", name: "c0", variants: s_fade,
                        transition: new StyleTransitionConfig { DurationSec = 0.3f }),
                    V.Motion(key: "c1", name: "c1", variants: s_fade,
                        transition: new StyleTransitionConfig { DurationSec = 0.3f }),
                }, enterOnMount: false);
        }

        [Test]
        public void Given_AMountedMotionWithAConfigDuration_When_ItsAnimateLabelFlips_Then_TheSwapCarriesTheConfigsInlineTransition()
        {
            // Arrange — no transition utilities anywhere: the config alone must drive the tween.
            using var labels = new LabelStore();
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(LabeledBox, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();

            // Act — flip the label at runtime.
            labels.Set("visible");
            scheduler.DrainImmediateForTest();

            // Assert — the swap rides an inline transition written from the config (Framer applies
            // `transition` to every animate update); a bare class diff would leave the slot null and
            // the flip would snap instantly.
            Assert.That(InlineDurationIsSet(Root.Q<VisualElement>("m")), Is.True);
        }

        [Test]
        public void Given_ARuntimeFlipInFlight_When_TheLabelFlipsBack_Then_TheElementSettlesAtTheOriginalVariantWithInlineSlotsReleased()
        {
            // Arrange — start hidden -> visible, then reverse before it finishes.
            using var labels = new LabelStore();
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(LabeledBox, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            labels.Set("visible");
            scheduler.DrainImmediateForTest();
            Tick();

            // Act — interrupt with the reverse flip, then let everything play out.
            labels.Set("hidden");
            scheduler.DrainImmediateForTest();
            AdvancePast(1.0f);

            // Assert — the element rests at the latest variant (hidden), carries no leftover class
            // from the interrupted target pose, and the swap's inline transition is released so later
            // unrelated class changes don't inherit it.
            var m = Root.Q<VisualElement>("m");
            Assert.That(
                (m.ClassListContains("opacity-0"), m.ClassListContains("opacity-100"), InlineDurationIsSet(m)),
                Is.EqualTo((true, false, false)));
        }

        [Test]
        public void Given_AnOrchestratedChildSwap_When_TheCoordinatorFlips_Then_TheSwapTweensOnTheConfigAndFiresOnItsStaggerSlot()
        {
            // Arrange — two inheriting children under a staggering coordinator; no transition
            // utilities, so the children's own configs must drive their tweens.
            using var labels = new LabelStore();
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(StaggeredRow, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();

            // Act — flip the coordinator's label; c0 claims slot 0, c1 claims the 0.5s slot. Sample
            // between the two slots (128ms) and after both (past 0.5s).
            labels.Set("visible");
            scheduler.DrainImmediateForTest();
            var c1 = Root.Q<VisualElement>("c1");
            var durationSetAtStart = InlineDurationIsSet(c1);
            for (var i = 0; i < 8; i++) Tick();
            var c0SwappedEarly = Root.Q<VisualElement>("c0").ClassListContains("opacity-100");
            var c1SwappedEarly = c1.ClassListContains("opacity-100");
            AdvancePast(0.5f);
            var c1SwappedLate = c1.ClassListContains("opacity-100");

            // Assert — the child's swap rides its config's inline transition, and the stagger delays
            // the SWAP itself (the target classes land only when the slot elapses) instead of
            // pre-swapping the classes and parking a CSS delay for utilities that may not exist.
            Assert.That((durationSetAtStart, c0SwappedEarly, c1SwappedEarly, c1SwappedLate),
                Is.EqualTo((true, true, false, true)));
        }

        [Test]
        public void Given_ASpringConfiguredMotion_When_ItsAnimateLabelFlipsAtRuntime_Then_TheSwapPassesThroughIntermediateOpacity()
        {
            // Arrange — a spring config on a mounted Motion; Framer springs every animate update.
            using var labels = new LabelStore();
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(SpringBox, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            var m = Root.Q<VisualElement>("m");
            Assume.That(m.resolvedStyle.opacity, Is.LessThan(0.05f),
                "Precondition: the motion rests at the hidden variant");

            // Act — flip the label and tick the panel while the spring integrates.
            labels.Set("visible");
            scheduler.DrainImmediateForTest();
            var sawIntermediate = false;
            for (var i = 0; i < 60 && !sawIntermediate; i++)
            {
                Tick();
                var opacity = m.resolvedStyle.opacity;
                if (opacity > 0.05f && opacity < 0.95f)
                {
                    sawIntermediate = true;
                }
            }

            // Assert — the runtime swap is spring-driven (an instant class diff never shows an
            // intermediate value).
            Assert.That(sawIntermediate, Is.True);
        }

        // Plain (reconciler-driven) orchestration tree for the reorder case, mirroring the keyed
        // 3-way rotation that transiently detaches the child with the largest parked stagger slot.
        private static VNode[] StaggerTree(string label, params string[] order)
        {
            var children = new VNode[order.Length];
            for (var i = 0; i < order.Length; i++)
            {
                children[i] = V.Motion(key: order[i], name: order[i], variants: s_fade,
                    transition: new StyleTransitionConfig { DurationSec = 0.15f });
            }
            return new VNode[]
            {
                V.Motion(key: "p", name: "p", animate: label,
                    transition: new StyleTransitionConfig { DurationSec = 0.1f, StaggerChildrenSec = 0.3f },
                    children: children, enterOnMount: false),
            };
        }

        // GREEN_ON_BASE(characterization): the base moves the same child and its swap fires there too.
        [Test]
        public void Given_AnOrchestratedSwapParkedBehindItsStagger_When_AKeyedReorderTransientlyDetachesTheChild_Then_TheSwapStillReachesTheTargetVariant()
        {
            // Arrange — flip the label so c1 (index 1) parks a stagger slot (300ms); its
            // swap has not fired yet when the reorder below transiently detaches it.
            _reconciler.Reconcile(Root, Array.Empty<VNode>(), StaggerTree("hidden", "c0", "c1", "c2", "c3"));
            _reconciler.Reconcile(Root, StaggerTree("hidden", "c0", "c1", "c2", "c3"), StaggerTree("visible", "c0", "c1", "c2", "c3"));
            var detached = false;
            Root.Q<VisualElement>("c1").RegisterCallback<DetachFromPanelEvent>(_ => detached = true);

            // Act — a keyed reorder inside the parked window, then time advances past the whole
            // stagger + duration span.
            _reconciler.Reconcile(Root, StaggerTree("visible", "c0", "c1", "c2", "c3"), StaggerTree("visible", "c0", "c2", "c3", "c1"));
            Assume.That(detached, Is.True, "Precondition: the reorder transiently detached the delayed child");
            AdvancePast(0.6f + 0.15f + 0.5f);

            // Assert — the deferred swap still fired: a swap timer parked on the detached element
            // itself (rather than the panel-root host) would be silently dropped, freezing the child
            // at its stale variant forever.
            Assert.That(Root.Q<VisualElement>("c1").ClassListContains("opacity-100"), Is.True);
        }

        // A coordinator whose label flip orchestrates ONE inheriting presence child: the child both
        // claims a stagger delay (it has no own animate) and is a keyed AnimatePresence child whose
        // removal takes the classic preset exit.
        [Component]
        private static VNode OrchestratedPresence()
        {
            var label = Hooks.UseStore(s_labelStore, s => s.Label);
            var keys = Hooks.UseStore(s_keyStore, s => s.Keys);
            var children = new List<VNode>();
            foreach (var key in keys)
            {
                children.Add(V.Motion(name: "item-" + key, key: key.ToString(),
                    variants: s_fade,
                    transition: new StyleTransitionConfig { DurationSec = 0.3f }));
            }
            return V.Motion(key: "coord", name: "coord", animate: label,
                transition: new StyleTransitionConfig { DurationSec = 0.2f, DelayChildrenSec = 0.5f },
                children: new VNode[]
                {
                    V.AnimatePresence(key: "presence", initial: false, children: children.ToArray()),
                }, enterOnMount: false);
        }

        [Test]
        public void Given_AParkedOrchestrationSwap_When_TheChildStartsAPresenceExit_Then_TheExitCompletesOnItsOwnScheduleWithoutTheStaleClaim()
        {
            // Arrange — flip the coordinator's label so the inheriting child's runtime-swap play is claimed
            // behind a 500ms stagger slot (its own deferred swap has not fired yet).
            using var labels = new LabelStore();
            s_labelStore = labels;
            using var keys = new SetStore("x");
            s_keyStore = keys;
            using var mounted = V.Mount(Root, V.Component(OrchestratedPresence, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            labels.Set("visible");
            scheduler.DrainImmediateForTest();
            var swapClaimedBeforeExit = InlineDurationIsSet(Root.Q<VisualElement>("item-x"));

            // Act — remove the key inside the parked window; the exit (its own 0.3s duration, no delay of
            // its own) must cancel the parked swap and start immediately.
            keys.Set("");
            scheduler.DrainImmediateForTest();
            AdvancePast(0.3f);
            scheduler.DrainImmediateForTest();

            // Assert — the ghost is already gone well before the original 500ms claim would have elapsed:
            // the exit ran on its own schedule instead of being postponed by the cancelled swap. The claim is
            // asserted with it, because an exit that never had a claim to cancel finishes on time anyway.
            Assert.That((swapClaimedBeforeExit, Root.Q<VisualElement>("item-x") == null),
                Is.EqualTo((true, true)));
        }

        [Test]
        public void Given_ATweenSwapThatHasNotSwappedYet_When_AZeroDurationSwapFollows_Then_OnlyTheLatestPosesClassIsCarried()
        {
            // Arrange
            using var labels = new LabelStore();
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(InstantHalfBox, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            labels.Set("visible");
            scheduler.DrainImmediateForTest();

            // Act
            labels.Set("half");
            scheduler.DrainImmediateForTest();
            AdvancePast(0.35f);

            // Assert
            Assert.That(OpacityClasses(Root.Q<VisualElement>("m")), Is.EqualTo("opacity-50"));
        }

        // GREEN_ON_BASE(characterization): the base's zero-duration swap leaves a swapped tween's play alone.
        // So the transition that tween's swap put on the element keeps timing a property the new pose leaves unnamed.
        [Test]
        public void Given_ATweenSwapThatHasSwapped_When_AZeroDurationSwapToAPoseNamingNoOpacityFollows_Then_TheTweensTransitionStays()
        {
            // Arrange
            using var labels = new LabelStore();
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(InstantHalfBox, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            labels.Set("visible");
            scheduler.DrainImmediateForTest();
            Tick();
            Tick();

            // Act
            labels.Set("tagged");
            scheduler.DrainImmediateForTest();

            // Assert
            Assert.That(InlineDurationIsSet(Root.Q<VisualElement>("m")), Is.True);
        }

        // GREEN_ON_BASE(characterization): the base's pending swap put its to classes back, the shared one with them.
        // So the class a Motion's own className shares with the interrupted pose survives the zero-duration swap.
        [Test]
        public void Given_ATweenSwapIntoAPoseSharingTheMotionsOwnClass_When_AZeroDurationSwapFollowsBeforeItSwaps_Then_TheOwnClassStays()
        {
            // Arrange
            using var labels = new LabelStore();
            labels.Set("off");
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(TaggedBox, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            labels.Set("lit");
            scheduler.DrainImmediateForTest();

            // Act
            labels.Set("dim");
            scheduler.DrainImmediateForTest();
            AdvancePast(0.35f);

            // Assert
            Assert.That(Root.Q<VisualElement>("m").ClassListContains("tagged"), Is.True);
        }

        // GREEN_ON_BASE(characterization): the base's zero-duration swap left every pending enter alone.
        // So a presence child's inherited enter still completes when its inherited label changes before it swaps.
        [Test]
        public void Given_APresenceChildsInheritedEnterNotSwappedYet_When_ItsInheritedLabelChangesToAZeroDurationPose_Then_TheEnterCompletes()
        {
            // Arrange
            s_enterCompletions = 0;
            using var labels = new LabelStore();
            labels.Set("visible");
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(FadingFollower, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;

            // Act
            labels.Set("half");
            scheduler.DrainImmediateForTest();
            AdvancePast(1f);

            // Assert
            Assert.That(s_enterCompletions, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): the base's zero-duration swap left every pending enter alone.
        // So a presence child's classic fade-in, started while no label reached it, keeps its transition when the first
        // label to reach it names a zero-duration pose.
        [Test]
        public void Given_APresenceChildsClassicEnterNotSwappedYet_When_TheFirstLabelToReachItIsAZeroDurationPose_Then_TheFadeKeepsItsTransition()
        {
            // Arrange — no label reaches the child as it mounts, so it plays the Fade preset's classic enter.
            using var labels = new LabelStore();
            labels.Set(null);
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(FadingFollower, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;

            // Act
            labels.Set("half");
            scheduler.DrainImmediateForTest();

            // Assert
            Assert.That(InlineDurationIsSet(Root.Q<VisualElement>("item")), Is.True);
        }

        // GREEN_ON_BASE(characterization): the base's zero-duration swaps never wrote a classic enter's transition list.
        // So that classic fade-in keeps its preset's transition-property when a zero-duration pose lands over it.
        [Test]
        public void Given_APresenceChildsClassicEnterNotSwappedYet_When_TheFirstLabelToReachItIsAZeroDurationPose_Then_ItsTransitionPropertyIsLeftToItsPreset()
        {
            // Arrange
            using var labels = new LabelStore();
            labels.Set(null);
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(FadingFollower, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;

            // Act
            labels.Set("half");
            scheduler.DrainImmediateForTest();

            // Assert
            Assert.That(Root.Q<VisualElement>("item").style.transitionProperty.keyword, Is.EqualTo(StyleKeyword.Null));
        }

        // GREEN_ON_BASE(characterization): the base's zero-duration swap left a pending mount enter to complete.
        // So the enter's completion still runs once when a zero-duration label change lands before its swap.
        [Test]
        public void Given_AMountEnterNotSwappedYet_When_AZeroDurationLabelChangeFollows_Then_ItsCompletionRunsOnce()
        {
            // Arrange
            s_mountEnterCompletions = 0;
            using var labels = new LabelStore();
            labels.Set("shown");
            s_labelStore = labels;
            using var mounted = V.Mount(Root, V.Component(EnteringBox, key: "root"));

            // Act
            labels.Set("dim");
            mounted.Root.Reconciler.Context.BatchScheduler.DrainImmediateForTest();
            AdvancePast(1f);

            // Assert
            Assert.That(s_mountEnterCompletions, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): the base's zero-duration swap left a pending presence enter to complete.
        // So the enter's completion still runs once when a zero-duration label change lands before its swap.
        [Test]
        public void Given_APresenceEnterNotSwappedYet_When_AZeroDurationLabelChangeFollows_Then_ItsCompletionRunsOnce()
        {
            // Arrange
            s_mountEnterCompletions = 0;
            using var labels = new LabelStore();
            labels.Set("shown");
            s_labelStore = labels;
            using var keys = new SetStore(string.Empty);
            s_keyStore = keys;
            using var mounted = V.Mount(Root, V.Component(EnteringPresence, key: "root"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            Tick();
            keys.Set("a");
            scheduler.DrainImmediateForTest();

            // Act
            labels.Set("dim");
            scheduler.DrainImmediateForTest();
            AdvancePast(1f);

            // Assert
            Assert.That(s_mountEnterCompletions, Is.EqualTo(1));
        }
    }
}
