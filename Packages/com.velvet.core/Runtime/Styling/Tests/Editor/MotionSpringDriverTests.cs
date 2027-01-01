using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins the spring-driven variant enter/exit (<c>StyleTransitionConfig.Type == Spring</c>) end to end: the
    /// from→to class swap lands at rest IMMEDIATELY (no CSS-transition-triggering frame boundary the tween path
    /// needs), the per-frame tick (<see cref="MotionSpringDriver.Step"/>) moves the inline style toward the target
    /// and reports settled when the pass Framer Motion measures for the spring has run, an exit-cancel retarget
    /// (<see cref="MotionSpringDriver.Retarget"/>) redirects a channel toward its resting value; the axis-scope
    /// holes <c>Documentation~/motion.md</c>'s "Driven channels" documents (percentage-based translate, per-axis
    /// <c>scale-x-</c>/<c>scale-y-</c>), which resolve as utilities but plan no channel; validation of
    /// user-supplied spring parameters, mirroring the tween path's duration guard (see
    /// <c>StyleAnimationScheduler.ValidateSpringParameters</c>); and
    /// <see cref="MotionLayoutIdDriver.ComputeDelta"/>'s pure old-rect/new-rect math behind
    /// V.Motion's layoutId (Framer's shared-element layout animation parity).
    /// </summary>
    /// <remarks>
    /// Panel-free by design: <c>StyleAnimationScheduler</c>'s spring path never reads <c>resolvedStyle</c> (the
    /// numeric from/to values come from <see cref="MotionSpringClassParser"/>'s class-name parsing, not a style
    /// resolution pass), and the recurring tick this scheduler registers (<c>schedule.Execute(...).Every(16)</c>)
    /// needs a live panel clock to FIRE automatically, which the EditMode batchmode PlayerLoop never drives. So
    /// the scheduler's synchronous setup is asserted directly (no tick needed to observe it), and the
    /// recurring tick's own math — along with the layoutId delta math, which involves no panel or VisualElement
    /// at all — is exercised by calling the driver directly in a loop instead of trying to pump a real/simulated
    /// scheduler clock. GWT, one assert per case: every fact a case depends on — channel recognition,
    /// settle/convergence, or a captured intermediate reading — folds into that single assertion via a
    /// nullable/NaN/tuple sentinel, so a regression in any of them turns the case red instead of skipping
    /// it (see <see cref="MotionPropertyChannelTests"/> for the pattern this fixture follows).
    /// </remarks>
    [TestFixture]
    internal sealed class MotionSpringDriverTests
    {
        private const float FixedDeltaSec = 1f / 60f;

        [Test]
        public void Given_ASpringVariantEnter_When_Started_Then_ClassesLandAtRestWithInlineOpacityAtTheFromValue()
        {
            // Arrange — the element already carries the resting (to) class, matching PlayVariantEnter's
            // precondition (FiberNodeFactory / GeneralPathReconciler create it with variants[animate] applied
            // before ever calling this).
            var scheduler = new StyleAnimationScheduler();
            var element = new VisualElement();
            element.AddToClassList("opacity-100");

            // Act — a spring enter from "hidden" (opacity-0) to the already-applied "visible" (opacity-100).
            scheduler.PlayVariantEnter(element, fromClasses: new[] { "opacity-0" }, toClasses: new[] { "opacity-100" },
                durationSec: 0.3f, easing: EasingMode.EaseOut, delaySec: 0f,
                type: TransitionType.Spring, stiffness: 100f, damping: 20f, mass: 1f);

            // Assert — the class swap resolved immediately (opacity-100 present, opacity-0 never added), and the
            // inline style shows the FROM pose synchronously so the element does not flash at the (already-
            // applied) resting classes' value before the first tick runs.
            Assert.That(
                (element.ClassListContains("opacity-100"), element.ClassListContains("opacity-0"), element.style.opacity.value),
                Is.EqualTo((true, false, 0f)));
        }

        [Test]
        public void Given_ASpringDrivenOpacityChannel_When_SteppedRepeatedly_Then_TheInlineOpacityMovesTowardTheTarget()
        {
            // Arrange — a critically damped opacity spring (no overshoot, so progress toward the target is
            // strictly monotonic) starting at 0, heading to 1.
            var element = new VisualElement();
            var plan = MotionSpringClassParser.Resolve(new[] { "opacity-0" }, new[] { "opacity-100" });
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 20f, mass: 1f);
            if (state != null)
            {
                MotionSpringDriver.ApplyCurrentValues(element, state);
            }

            // Act — a handful of early ticks, then many more later ticks. The sentinel readings survive when
            // no channel resolved, so both stay equal and fail below instead of the case being skipped.
            var earlyOpacity = -1f;
            var laterOpacity = -1f;
            if (state != null)
            {
                for (var i = 0; i < 5; i++)
                {
                    MotionSpringDriver.Step(element, state, FixedDeltaSec);
                }
                earlyOpacity = element.style.opacity.value;
                for (var i = 0; i < 40; i++)
                {
                    MotionSpringDriver.Step(element, state, FixedDeltaSec);
                }
                laterOpacity = element.style.opacity.value;
            }

            // Assert — opacity has moved further toward the target (1) as more ticks run.
            Assert.That(laterOpacity, Is.GreaterThan(earlyOpacity));
        }

        [Test]
        public void Given_ASpringDrivenOpacityChannel_When_SteppedUntilSettled_Then_TheOpacityRestsAtTheTarget()
        {
            // Arrange
            var element = new VisualElement();
            var plan = MotionSpringClassParser.Resolve(new[] { "opacity-0" }, new[] { "opacity-100" });
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 20f, mass: 1f);
            if (state != null)
            {
                MotionSpringDriver.ApplyCurrentValues(element, state);
            }

            // Act — step until settled (a critically damped spring at this stiffness settles well inside this
            // budget; the cap just guards against an infinite loop if a regression stops it from ever settling).
            // NaN stands in for either failure mode (no channel resolved, or a spring that never converged),
            // so both fail the tolerance comparison rather than skipping the case.
            var restingOpacity = float.NaN;
            if (state != null)
            {
                var settled = false;
                for (var i = 0; i < 600 && !settled; i++)
                {
                    settled = MotionSpringDriver.Step(element, state, FixedDeltaSec);
                }
                if (settled)
                {
                    restingOpacity = element.style.opacity.value;
                }
            }

            // Assert
            Assert.That(restingOpacity, Is.EqualTo(1f).Within(0.01f));
        }

        [Test]
        public void Given_ASettledSpringChannel_When_InlineOverridesCleared_Then_TheOpacityStyleIsRemoved()
        {
            // Arrange — settle the spring first.
            var element = new VisualElement();
            var plan = MotionSpringClassParser.Resolve(new[] { "opacity-0" }, new[] { "opacity-100" });
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 20f, mass: 1f);
            var settled = false;
            if (state != null)
            {
                MotionSpringDriver.ApplyCurrentValues(element, state);
                for (var i = 0; i < 600 && !settled; i++)
                {
                    settled = MotionSpringDriver.Step(element, state, FixedDeltaSec);
                }
            }
            // A style that was never driven while settling is trivially "removed", so the assertion has to
            // see that it was held first.
            var heldWhileSettled = settled && element.style.opacity.keyword != StyleKeyword.Null;

            // Act — the scheduler calls this once every channel has settled, so the (already-applied) resting
            // classes' own opacity takes back over instead of the driver's inline value.
            if (state != null)
            {
                MotionSpringDriver.ClearInlineOverrides(element, state);
            }

            // Assert
            Assert.That((heldWhileSettled, element.style.opacity.keyword), Is.EqualTo((true, StyleKeyword.Null)));
        }

        [Test]
        public void Given_AUniformScaleClassPair_When_Resolved_Then_TheScaleChannelMatchesTheAxisScalePreset()
        {
            // Arrange / Act — scale-50 -> scale-100 mirrors the uniform (non-per-axis) .scale-N USS classes;
            // the parser reads this magnitude from StyleArbitraryValueResolver's own per-axis scale table
            // (shared, not a second hand-copied dictionary), so this pins that the shared table still resolves
            // the same 0.5 / 1.0 pair.
            var plan = MotionSpringClassParser.Resolve(new[] { "scale-50" }, new[] { "scale-100" });

            // Assert — a pair that resolved no scale channel reads as null here and fails the same
            // comparison a wrong magnitude would.
            Assert.That(plan.Scale, Is.EqualTo(((float, float)?)(0.5f, 1f)));
        }

        [Test]
        public void Given_ANegativeRotateClassPair_When_Resolved_Then_TheRotateChannelMatchesTheSharedMagnitudeTable()
        {
            // Arrange / Act — rotate-45 -> rotate-n45 mirrors the static .rotate-45 / .rotate-n45 USS classes;
            // the parser reads the magnitude from StyleArbitraryValueResolver's own rotate-preset table
            // (negating it itself for the "n"-suffixed spelling), the single source of truth this pins against
            // rather than a separately hand-expanded ± table that could drift out of sync.
            var plan = MotionSpringClassParser.Resolve(new[] { "rotate-45" }, new[] { "rotate-n45" });

            // Assert — a pair that resolved no rotate channel reads as null here and fails the same
            // comparison a wrong magnitude would.
            Assert.That(plan.Rotate, Is.EqualTo(((float, float)?)(45f, -45f)));
        }

        [TestCase("translate-x-1/2", "translate-x-full", "(50, 100),(0, 0)")]
        [TestCase("translate-1/2", "translate-full", "(50, 100),(50, 100)")]
        [TestCase("-translate-x-full", "translate-x-0", "(-100, 0),(0, 0)")]
        public void Given_APercentTranslateClassPair_When_Resolved_Then_TheTranslateChannelsRunBetweenTheirPercentages(string from,
            string to, string expected)
        {
            // Act
            var plan = MotionSpringClassParser.Resolve(new[] { from }, new[] { to });

            // Assert
            Assert.That($"{plan.TranslateX},{plan.TranslateY}", Is.EqualTo(expected));
        }

        [Test]
        public void Given_APercentAndAPixelTranslateOfNonzeroSize_When_Resolved_Then_TheAxisLandsAtTheTargetInItsUnit()
        {
            // Act
            var plan = MotionSpringClassParser.Resolve(new[] { "translate-x-1/2" }, new[] { "translate-x-[20px]" });

            // Assert
            Assert.That($"{plan.TranslateX}", Is.EqualTo("(20, 20)"));
        }

        [Test]
        public void Given_APerAxisScaleClassPair_When_Resolved_Then_TheAxisRunsAndTheOtherStaysAtOne()
        {
            // Act
            var plan = MotionSpringClassParser.Resolve(new[] { "scale-x-50" }, new[] { "scale-x-110" });

            // Assert
            Assert.That($"{plan.Scale},{plan.ScaleY}", Is.EqualTo("(0.5, 1.1),(1, 1)"));
        }

        [Test]
        public void Given_ABothAxisTranslateClassPair_When_SteppedUntilSettled_Then_EachAxisRestsAtTheTarget()
        {
            // Arrange
            var element = new VisualElement();
            var plan = MotionSpringClassParser.Resolve(new[] { "translate-0" }, new[] { "translate-8" });
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 20f, mass: 1f);
            if (state != null)
            {
                MotionSpringDriver.ApplyCurrentValues(element, state);
            }

            // Act — NaN stands in for no channel, a spring that never settles, and an x axis left short of 32.
            var restingY = float.NaN;
            if (state != null)
            {
                var settled = false;
                for (var i = 0; i < 600 && !settled; i++)
                {
                    settled = MotionSpringDriver.Step(element, state, FixedDeltaSec);
                }
                var translate = element.style.translate.value;
                restingY = settled && Mathf.Abs(translate.x.value - 32f) < 0.01f ? translate.y.value : float.NaN;
            }

            // Assert
            Assert.That(restingY, Is.EqualTo(32f).Within(0.01f));
        }

        [Test]
        public void Given_AnAxisTranslateWrittenBeforeABothAxisOne_When_Resolved_Then_TheAxisTargetIsTheAxisValue()
        {
            // Arrange — Tailwind emits translate-x-4 after translate-8, so it holds x however the two are written.
            var to = new[] { "translate-x-4", "translate-8" };

            // Act
            var plan = MotionSpringClassParser.Resolve(new[] { "translate-0" }, to);

            // Assert — NaN where y is not planned to the both-axis value.
            Assert.That(plan.TranslateY?.to == 32f ? plan.TranslateX?.to ?? float.NaN : float.NaN, Is.EqualTo(16f));
        }

        [Test]
        public void Given_ATargetWhereARejectedValueHoldsOneTranslateAxis_When_Resolved_Then_TheOtherAxisPlansNoChannel()
        {
            // Act
            var plan = MotionSpringClassParser.Resolve(new[] { "translate-x-4" }, new[] { "translate-y-4", "translate-x-[10]" });

            // Assert
            Assert.That(plan.TranslateY.HasValue, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base already holds the scale slot unread under a per-axis scale, a rejected
        // one included.
        [Test]
        public void Given_ATargetWhereARejectedValueHoldsOneScaleAxis_When_Resolved_Then_NoScaleChannelIsPlanned()
        {
            // Act
            var plan = MotionSpringClassParser.Resolve(new[] { "scale-50" }, new[] { "scale-y-50", "scale-x-[2px]" });

            // Assert
            Assert.That(plan.Scale.HasValue, Is.False);
        }

        [Test]
        public void Given_ASpringChannelMidExit_When_Retargeted_Then_ItHeadsBackTowardTheValueItStartedFrom()
        {
            // Arrange — an exit-shaped channel: starts at the resting value (1, opaque) and heads to the exit
            // value (0). A few ticks in, it is partway there but not yet settled.
            var element = new VisualElement();
            var plan = MotionSpringClassParser.Resolve(new[] { "opacity-100" }, new[] { "opacity-0" });
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 20f, mass: 1f);
            var targetMidExit = float.NaN;
            if (state != null)
            {
                MotionSpringDriver.ApplyCurrentValues(element, state);
                for (var i = 0; i < 5; i++)
                {
                    MotionSpringDriver.Step(element, state, FixedDeltaSec);
                }
                targetMidExit = state.Opacity!.Target;
            }

            // Act — an exit-cancel (the key re-entered mid-exit): retarget back toward the resting value.
            // NaN stands in for a plan that resolved no channel, failing the comparison below the same way a
            // wrong target would.
            var targetAfterRetarget = float.NaN;
            if (state != null)
            {
                MotionSpringDriver.Retarget(state);
                targetAfterRetarget = state.Opacity!.Target;
            }

            // Assert — the channel was genuinely heading toward the exit value (0) before the retarget, and
            // its goal flipped to the value it originally started from (its RestingTarget, 1) afterward —
            // not a fresh 0/1 default or the exit value it was still short of.
            Assert.That((targetMidExit, targetAfterRetarget), Is.EqualTo((0f, 1f)));
        }

        // GREEN_ON_BASE(characterization): the base settles a spring already at rest on its target on the next step.
        [Test]
        public void Given_ASpringExitRetargetedBeforeItHasMoved_When_ItIsStepped_Then_ItHasNoTravelLeftAndEnds()
        {
            // Arrange — the opacity is still on the value the reversal heads back to, so it travels nothing.
            var element = new VisualElement();
            var plan = MotionSpringClassParser.Resolve(new[] { "opacity-0" }, new[] { "opacity-100" });
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 10f, mass: 1f);

            // Act
            var settled = false;
            if (state != null)
            {
                MotionSpringDriver.Retarget(state);
                settled = MotionSpringDriver.Step(element, state, FixedDeltaSec);
            }

            // Assert
            Assert.That(settled, Is.True);
        }

        [Test]
        public void Given_ASpringThatDoesNotRepeat_When_ItsPassIsAboutToEndAndThenEnds_Then_ItSettlesOnlyAtTheEnd()
        {
            // Arrange — stiffness 200, damping 12: the easing Framer Motion hands an opacity's spring to the browser
            // as, over a travel of 100, first rests on its 1 000 ms sample, which is when its animation finishes.
            var element = new VisualElement();
            var plan = MotionSpringClassParser.Resolve(new[] { "opacity-0" }, new[] { "opacity-100" });
            var state = MotionSpringDriver.Create(plan, stiffness: 200f, damping: 12f, mass: 1f);

            // Act — a frame at a time to 0.99 s, then the frame across 1 s. A plan that resolved no channel leaves
            // (true, false).
            var (beforeEnd, atEnd) = (true, false);
            if (state != null)
            {
                beforeEnd = false;
                for (var i = 0; i < 99 && !beforeEnd; i++)
                {
                    beforeEnd = MotionSpringDriver.Step(element, state, 0.01f);
                }
                atEnd = MotionSpringDriver.Step(element, state, 0.02f);
            }

            // Assert
            Assert.That((beforeEnd, atEnd), Is.EqualTo((false, true)));
        }

        [Test]
        public void Given_AHeavilyOverdampedOpacitySpring_When_SteppedForTwentySeconds_Then_ItSettles()
        {
            // Arrange — damping 125 at mass 1 puts damping * dt / mass past 2 at this tick; a semi-implicit
            // Euler step over the same 1200 ticks reaches -3e46.
            var element = new VisualElement();
            var plan = MotionSpringClassParser.Resolve(new[] { "opacity-0" }, new[] { "opacity-100" });
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 125f, mass: 1f);
            var settled = false;

            // Act
            for (var i = 0; i < 1200 && !settled; i++)
            {
                settled = MotionSpringDriver.Step(element, state, FixedDeltaSec);
            }

            // Assert
            Assert.That(settled, Is.True);
        }

        [Test]
        public void Given_AZeroStiffnessSpring_When_AVariantEnterPlays_Then_ItWarnsAndCompletesImmediately()
        {
            // Arrange
            var scheduler = new StyleAnimationScheduler();
            var element = new VisualElement();
            var completed = false;
            LogAssert.Expect(LogType.Warning, new Regex("[Ss]pring"));

            // Act — stiffness 0 can never move the value toward its target.
            scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" },
                0f, EasingMode.Linear, 0f, onComplete: () => completed = true,
                additionalDelaySec: 0f, propertyOverrides: null,
                type: TransitionType.Spring, stiffness: 0f, damping: 10f, mass: 1f);

            // Assert — the play degrades to an immediate completion instead of a forever-tick.
            Assert.That(completed, Is.True);
        }

        [Test]
        public void Given_ANaNSpringParameter_When_AVariantEnterPlays_Then_ItWarnsAndCompletesImmediately()
        {
            // Arrange
            var scheduler = new StyleAnimationScheduler();
            var element = new VisualElement();
            var completed = false;
            LogAssert.Expect(LogType.Warning, new Regex("[Ss]pring"));

            // Act — NaN stiffness would propagate NaN into every style write.
            scheduler.PlayVariantEnter(element, new[] { "opacity-0" }, new[] { "opacity-100" },
                0f, EasingMode.Linear, 0f, onComplete: () => completed = true,
                additionalDelaySec: 0f, propertyOverrides: null,
                type: TransitionType.Spring, stiffness: float.NaN, damping: 10f, mass: 1f);

            // Assert
            Assert.That(completed, Is.True);
        }

        [Test]
        public void Given_TwoIdenticalRects_When_DeltaComputed_Then_ThePlanIsEmpty()
        {
            // Arrange
            var rect = new Rect(10f, 20f, 100f, 50f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(rect, rect, new Vector2(50f, 25f));

            // Assert
            Assert.That(delta.IsEmpty, Is.True);
        }

        [Test]
        public void Given_AnOldRectOfInfiniteSize_When_DeltaComputed_Then_ThePlanIsEmpty()
        {
            // Arrange — the size a box takes into a parent drawn at zero scale.
            var oldRect = new Rect(0f, 0f, float.PositiveInfinity, float.PositiveInfinity);
            var newRect = new Rect(0f, 0f, 100f, 100f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, new Vector2(50f, 50f));

            // Assert
            Assert.That(delta.IsEmpty, Is.True);
        }

        [Test]
        public void Given_ANewRectNeverLaidOut_When_DeltaComputed_Then_ThePlanIsEmpty()
        {
            // Arrange
            var oldRect = new Rect(110f, 220f, 100f, 50f);
            var newRect = new Rect(0f, 0f, float.NaN, float.NaN);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, Vector2.zero);

            // Assert
            Assert.That(delta.IsEmpty, Is.True);
        }

        [Test]
        public void Given_ARectMovedAlongXByExactlyThePixelTolerance_When_DeltaComputed_Then_ThePlanIsEmpty()
        {
            // Arrange
            var oldRect = new Rect(MotionLayoutIdDriver.PixelTolerance, 0f, 64f, 64f);
            var newRect = new Rect(0f, 0f, 64f, 64f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, new Vector2(32f, 32f));

            // Assert
            Assert.That(delta.IsEmpty, Is.True);
        }

        [Test]
        public void Given_ARectMovedAlongYByExactlyThePixelTolerance_When_DeltaComputed_Then_ThePlanIsEmpty()
        {
            // Arrange
            var oldRect = new Rect(0f, MotionLayoutIdDriver.PixelTolerance, 64f, 64f);
            var newRect = new Rect(0f, 0f, 64f, 64f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, new Vector2(32f, 32f));

            // Assert
            Assert.That(delta.IsEmpty, Is.True);
        }

        [Test]
        public void Given_ARectWhoseWidthChangesByExactlyThePixelTolerance_When_DeltaComputed_Then_ThePlanIsEmpty()
        {
            // Arrange
            var oldRect = new Rect(0f, 0f, 64f + MotionLayoutIdDriver.PixelTolerance, 64f);
            var newRect = new Rect(0f, 0f, 64f, 64f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, Vector2.zero);

            // Assert
            Assert.That(delta.IsEmpty, Is.True);
        }

        [Test]
        public void Given_ARectWhoseHeightChangesByExactlyThePixelTolerance_When_DeltaComputed_Then_ThePlanIsEmpty()
        {
            // Arrange
            var oldRect = new Rect(0f, 0f, 64f, 64f + MotionLayoutIdDriver.PixelTolerance);
            var newRect = new Rect(0f, 0f, 64f, 64f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, Vector2.zero);

            // Assert
            Assert.That(delta.IsEmpty, Is.True);
        }

        [Test]
        public void Given_ANewRectAHundredthOfAPixelWide_When_DeltaComputed_Then_ItsWidthIsNotScaled()
        {
            // Arrange
            var oldRect = new Rect(0f, 0f, 1f, 64f);
            var newRect = new Rect(0f, 0f, 0.01f, 64f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, Vector2.zero);

            // Assert
            Assert.That(delta.Scale.x, Is.EqualTo(1f));
        }

        [Test]
        public void Given_ANewRectAHundredthOfAPixelTall_When_DeltaComputed_Then_ItsHeightIsNotScaled()
        {
            // Arrange
            var oldRect = new Rect(0f, 0f, 64f, 1f);
            var newRect = new Rect(0f, 0f, 64f, 0.01f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, Vector2.zero);

            // Assert
            Assert.That(delta.Scale.y, Is.EqualTo(1f));
        }

        [Test]
        public void Given_ARectMovedWithoutResizing_When_DeltaComputed_Then_OnlyTheTranslateIsSet()
        {
            // Arrange — moved from (10,20) to (110,220), same 100x50 size.
            var oldRect = new Rect(10f, 20f, 100f, 50f);
            var newRect = new Rect(110f, 220f, 100f, 50f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, new Vector2(50f, 25f));

            // Assert — the OLD-minus-NEW offset (the inverse offset to apply immediately, animating back toward
            // 0), and no change of scale.
            Assert.That((delta.Translate, delta.Scale), Is.EqualTo((new Vector2(-100f, -200f), Vector2.one)));
        }

        [Test]
        public void Given_ARectResizedAboutItsCentre_When_DeltaComputedWithACentreOrigin_Then_OnlyTheScaleIsSet()
        {
            // Arrange — grew from 100x100 to 200x200 about the same centre (100,100).
            var oldRect = new Rect(50f, 50f, 100f, 100f);
            var newRect = new Rect(0f, 0f, 200f, 200f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, new Vector2(100f, 100f));

            // Assert — oldSize/newSize on each axis: the element is now twice as big and starts at half.
            Assert.That((delta.Translate, delta.Scale), Is.EqualTo((Vector2.zero, new Vector2(0.5f, 0.5f))));
        }

        [Test]
        public void Given_ARectResizedWithItsCornerFixed_When_DeltaComputedWithACentreOrigin_Then_TheTranslateHoldsTheOldCentre()
        {
            // Arrange — grew from 100x100 to 200x200 with the top-left corner at (0,0) throughout.
            var oldRect = new Rect(0f, 0f, 100f, 100f);
            var newRect = new Rect(0f, 0f, 200f, 200f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, new Vector2(100f, 100f));

            // Assert — the old centre (50,50) less the new one (100,100).
            Assert.That(delta.Translate, Is.EqualTo(new Vector2(-50f, -50f)));
        }

        [Test]
        public void Given_ARectResizedWithItsCornerFixed_When_DeltaComputedWithThatCornerAsOrigin_Then_OnlyTheScaleIsSet()
        {
            // Arrange — the same growth, scaled about the fixed corner.
            var oldRect = new Rect(0f, 0f, 100f, 100f);
            var newRect = new Rect(0f, 0f, 200f, 200f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, Vector2.zero);

            // Assert
            Assert.That((delta.Translate, delta.Scale), Is.EqualTo((Vector2.zero, new Vector2(0.5f, 0.5f))));
        }

        [Test]
        public void Given_ANonUniformResize_When_DeltaComputed_Then_EachAxisScalesByItsOwnFactor()
        {
            // Arrange — width unchanged, height doubled, about the centre: the old centre sits 50px higher.
            var oldRect = new Rect(0f, 0f, 100f, 100f);
            var newRect = new Rect(0f, 0f, 100f, 200f);

            // Act
            var delta = MotionLayoutIdDriver.ComputeDelta(oldRect, newRect, new Vector2(50f, 100f));

            // Assert
            Assert.That((delta.Translate, delta.Scale), Is.EqualTo((new Vector2(0f, -50f), new Vector2(1f, 0.5f))));
        }

        [Test]
        public void Given_APlayOnTheFramerDefaults_When_OpacityAndTranslateArePlanned_Then_OpacityRunsAThirtyHundredthsEaseAndTranslateASpring()
        {
            // Arrange
            var plan = MotionSpringClassParser.Resolve(new[] { "opacity-0", "translate-x-0" },
                new[] { "opacity-100", "translate-x-[100px]" });

            // Act
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 10f, mass: 1f, perValueDefaults: true);

            // Assert
            Assert.That((state.Opacity.PassSec, state.TranslateX.FixedPhysics),
                Is.EqualTo((0.3f, ((float, float)?)(500f, 25f))));
        }

        [Test]
        public void Given_AnEasedChannelOnTheFramerDefaults_When_SteppedAQuarterThroughItsEase_Then_ItIsAheadOfALinearEase()
        {
            // Arrange — the ease is cubic-bezier(0.25, 0.1, 0.35, 1), which leads a linear one, so a quarter of the way in the
            // value is over a quarter along.
            var element = new VisualElement();
            var plan = MotionSpringClassParser.Resolve(new[] { "opacity-0" }, new[] { "opacity-100" });
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 10f, mass: 1f, perValueDefaults: true);

            // Act
            MotionSpringDriver.Step(element, state, 0.075f);

            // Assert
            Assert.That(state.Opacity.Integrator.Value, Is.GreaterThan(0.25f));
        }

        [Test]
        public void Given_ASpringEnterFromASkewedPoseToAnUnskewedOne_When_Started_Then_TheElementShowsTheSkewedPose()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var element = new VisualElement();

            // Act
            ctx.Host.Motion.StyleAnimationScheduler.PlayVariantEnter(element, fromClasses: new[] { "skew-x-12" },
                toClasses: new[] { "opacity-100" }, durationSec: 0.3f, easing: EasingMode.EaseOut, delaySec: 0f,
                type: TransitionType.Spring, stiffness: 100f, damping: 20f, mass: 1f);

            // Assert
            Assert.That(AuthoredTransform.TryGetSkew(element, out var xDeg, out _) ? xDeg : float.NaN, Is.EqualTo(12f));
        }

        [Test]
        public void Given_ATweenEnterFromASkewedPoseToAnUnskewedOne_When_Started_Then_TheElementShowsTheSkewedPose()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var element = new VisualElement();

            // Act
            ctx.Host.Motion.StyleAnimationScheduler.PlayVariantEnter(element, fromClasses: new[] { "skew-x-12" },
                toClasses: new[] { "opacity-100" }, durationSec: 0.3f, easing: EasingMode.EaseOut, delaySec: 0f);

            // Assert
            Assert.That(AuthoredTransform.TryGetSkew(element, out var xDeg, out _) ? xDeg : float.NaN, Is.EqualTo(12f));
        }

        [Test]
        public void Given_ASkewPlayOnAnUnskewedElement_When_ItIsCancelled_Then_TheSkewIsGone()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var element = new VisualElement();
            ctx.Host.Motion.StyleAnimationScheduler.PlayVariantEnter(element, fromClasses: new[] { "skew-x-12" },
                toClasses: new[] { "opacity-100" }, durationSec: 0.3f, easing: EasingMode.EaseOut, delaySec: 0f,
                type: TransitionType.Spring, stiffness: 100f, damping: 20f, mass: 1f);

            // Act
            ctx.Host.Motion.StyleAnimationScheduler.CancelEnter(element);

            // Assert
            Assert.That((ctx.Host.Paint.SkewTransformed.ContainsKey(element), ctx.Host.Paint.SkewDriven.ContainsKey(element)),
                Is.EqualTo((false, false)));
        }

        [Test]
        public void Given_AnExitFromARestingSkewToAnotherAngle_When_Planned_Then_TheSkewRunsFromTheRestingAngleToTheExitOne()
        {
            // Arrange
            var from = new[] { "skew-x-6" };
            var to = new[] { "skew-x-12" };
            var slots = MotionSlotContext.ReadImportant(new VisualElement(), from, to);
            slots.ForExit = true;
            slots.RestingSkew = (6f, 0f);

            // Act
            var plan = MotionSpringClassParser.Resolve(from, to, 0f, 0f, slots);

            // Assert
            Assert.That((plan.SkewX, plan.SkewY), Is.EqualTo((((float, float)?)(6f, 12f), ((float, float)?)null)));
        }

        [Test]
        public void Given_ASpringOnTheFramerDefaults_When_SkewIsPlanned_Then_ItRunsOnTheTransformSpring()
        {
            // Arrange
            var plan = MotionSpringClassParser.Resolve(new[] { "skew-x-12" }, new[] { "skew-x-0" });

            // Act
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 10f, mass: 1f, perValueDefaults: true);

            // Assert
            Assert.That(state!.SkewX!.FixedPhysics, Is.EqualTo(((float, float)?)(500f, 25f)));
        }

        [Test]
        public void Given_ASpringOnTheFramerDefaults_When_ScaleYIsPlanned_Then_ItRunsOnTheScaleSpring()
        {
            // Arrange
            var plan = MotionSpringClassParser.Resolve(new[] { "scale-x-100", "scale-y-50" }, new[] { "scale-x-100", "scale-y-100" });

            // Act
            var state = MotionSpringDriver.Create(plan, stiffness: 100f, damping: 10f, mass: 1f, perValueDefaults: true);

            // Assert
            Assert.That(state?.ScaleY?.FixedPhysics, Is.EqualTo(((float, float)?)(550f, 30f)));
        }

        [Test]
        public void Given_ATweenExitOnAPinnedPopLayoutGhost_When_Started_Then_TheDriverShowsItsFromValue()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var ghost = new VisualElement();
            ctx.Host.ZLayers.PinnedGhosts.Add(ghost, new object());
            var config = new StyleTransitionConfig
            {
                DurationSec = 0.3f, ExitFromClass = "opacity-100", ExitToClass = "opacity-0",
            };

            // Act
            ctx.Host.Motion.StyleAnimationScheduler.PlayExit(ghost, config, onComplete: null, restoreFromOnCancel: true);

            // Assert
            Assert.That((ghost.style.opacity.keyword, ghost.style.opacity.value), Is.EqualTo((StyleKeyword.Undefined, 1f)));
        }
    }
}
