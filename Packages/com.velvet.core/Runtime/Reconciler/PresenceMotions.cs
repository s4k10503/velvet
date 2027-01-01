#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // What an AnimatePresence plays on UI Toolkit: which exits and enters animate, and their start, cancel and return.
    // GeneralPathReconciler keeps the keys, the order, the modes and when an exit is over.
    internal sealed class PresenceMotions
    {
        private readonly ReconcilerContext _ctx;
        private readonly FiberNodePatcher _patcher;

        internal PresenceMotions(ReconcilerContext ctx, FiberNodePatcher patcher)
        {
            _ctx = ctx;
            _patcher = patcher;
        }

        #region Exit

        // What a child's removal plays, resolved in the render and started in the commit.
        internal sealed class ExitPlan
        {
            internal HostInstance MotionElement { get; init; }
            internal MotionNode? Motion { get; init; }

            // Of the child's anchor: the pose exit it plays, null where it plays the classic one, and where.
            internal StyleTransitionConfig? VariantExit { get; init; }
            internal StyleTransitionConfig? Transition { get; init; }
            internal HostInstance Target { get; init; }
            internal OrchestrationStart AnchorStart { get; init; }
            internal bool AnchorPlays { get; init; }

            internal List<ReconcilerContext.PresenceDescendantExit> Descendants { get; init; } = null!;

            internal bool Plays => AnchorPlays || Descendants.Count > 0;
        }

        // MotionElement: Motion's own, none where it has made none.
        internal readonly record struct LeavingChild(HostInstance Anchor, HostInstance MotionElement, MotionNode? Motion);

        internal ExitPlan PlanExit(
            ReconcilerContext.PresenceBoundaryState state,
            string key,
            in LeavingChild child,
            bool staggers,
            bool besideInners)
        {
            var (anchor, motionElement, motion) = child;
            // `exit`: when the resolved Motion declares an exit variant label, animate from the
            // resting variants[animate] to variants[exit]; otherwise use the transition's
            // ExitFrom/ExitTo. The variant swap targets the Motion's OWN element (where the
            // resting variant classes live), which for a wrapped Motion is not the anchor —
            // without a resolved element the variant path is unavailable and the classic,
            // anchor-targeted transition plays instead.
            // A child mounted already leaving rests at its initial pose, which is where its exit starts from.
            StyleTransitionConfig? variantExit = null;
            if (!motionElement.IsNone)
            {
                using var themeScope = StyleThemeTokens.Use(_ctx, motionElement.ElementOrNull());
                variantExit = TryResolveVariantExit(motion,
                    state.LeavingMounts.Contains(key) ? RestingVariantClass(motionElement.Element()) : null, motionElement);
            }
            var exitTransition = variantExit ?? motion?.Transition;
            var exitTarget = variantExit != null ? motionElement : ClassicTarget(anchor.Element(), motionElement.ElementOrNull()).AsInstance();
            var descendants = new List<ReconcilerContext.PresenceDescendantExit>();
            var anchorStart = new AnchorExitStart();
            CollectDescendantExits(state, key, motion, descendants, staggers, anchorStart);
            var anchorPlays = AnchorExitPlays(motion, motionElement.ElementOrNull(), descendants, staggers, anchorStart.Start,
                besideInners);
            return new ExitPlan
            {
                MotionElement = motionElement, Motion = motion, VariantExit = variantExit, Transition = exitTransition,
                Target = exitTarget, AnchorStart = anchorStart.Start, AnchorPlays = anchorPlays, Descendants = descendants,
            };
        }

        // Whether a child's anchor plays an exit. An exit that lands at once plays behind a wait or beside another of the
        // child's, as motion.dev sets its values there and then; where nothing of the child plays, descendants is emptied.
        private bool AnchorExitPlays(MotionNode? motion, VisualElement? element,
            List<ReconcilerContext.PresenceDescendantExit> descendants, bool staggers, float startSec, bool besideInners)
        {
            var plays = ExitPlays(motion, element, staggers || startSec != 0f);
            if (plays || besideInners || descendants.Exists(static exit => !exit.OnlyHeld || exit.Start != 0f))
            {
                return plays || ExitPlays(motion, element, held: true);
            }
            descendants.Clear();
            return false;
        }

        // wait is registered for each descendant, so that one leaving the tree ends its slot.
        internal void BeforeExit(ExitPlan plan, ReconcilerContext.PresenceExitWait wait)
        {
            foreach (var exit in plan.Descendants)
            {
                CancelEnterAheadOfThePatches(exit.Element.AsInstance());
                _ctx.PresenceDescendantExitWaits[exit.Element] = wait;
            }
        }

        internal void StartExit(ExitPlan plan, ReconcilerContext.PresenceExitWait wait, float staggerSec)
        {
            // A spring or bezier exit reads the element's inline translate as PlayExit starts it and holds an axis
            // neither pose names there, so PlayExit lands a hold on this element itself. A tween exit writes its
            // transition in PlayExit, so a hold landed after moves on it where the exit plays on this element, as the
            // resting USS classes the enter's cancel put back do. The hold lands whether or not the anchor plays an exit,
            // since the enter StartPresenceExit cancelled never reaches the swap that would release it, and the
            // descendants' holds land on the same terms.
            var landsInExit = LandsInExit(plan.Transition, plan.AnchorPlays, onElement: plan.Target == plan.MotionElement);
            var landsBeforeExit = LandsBeforeExit(plan.Transition, landsInExit);
            var landsAfterExit = landsBeforeExit ? default : plan.MotionElement;
            if (landsBeforeExit && !plan.MotionElement.IsNone)
            {
                _patcher.LandInlineHold(plan.MotionElement.Element());
            }
            if (plan.AnchorPlays)
            {
                var onExitSwap = plan.VariantExit != null
                    ? _patcher.PlanInlineExit(plan.MotionElement.Element(), plan.Motion!.ClassNames, plan.VariantExit.ExitFromClasses,
                        plan.VariantExit.ExitToClasses)
                    : null;
                // For a variant exit the From classes ARE the resting variants[animate]; if this exit is
                // cancelled (the key is re-added before it finishes) the element must return to that resting
                // variant rather than be left without it (interrupt handling).
                _ctx.StyleAnimationScheduler.PlayExit(plan.Target.ElementOrNull(), plan.Transition, wait.CompleteAnchor,
                    restoreFromOnCancel: plan.VariantExit != null, additionalDelaySec: staggerSec + plan.AnchorStart.SlotSec,
                    onSwap: onExitSwap, waitSec: plan.AnchorStart.WaitSec,
                    landInline: _patcher.TakeInlineHold(plan.Target.Element(), landsInExit));
            }
            if (!landsAfterExit.IsNone)
            {
                _patcher.LandInlineHold(landsAfterExit.Element());
            }
            foreach (var exit in plan.Descendants)
            {
                PlayDescendantExit(exit, wait, staggerSec);
            }
        }

        internal void CancelEnters(HostInstance anchor, HostInstance motionElement)
        {
            CancelEnterAheadOfThePatches(anchor);
            // A wrapped Motion's variant enter ran on its own element, not the anchor —
            // cancel there too (idempotent when both are the same element).
            if (!motionElement.IsNone && motionElement != anchor)
            {
                CancelEnterAheadOfThePatches(motionElement);
            }
        }

        // Returns how many layoutIds of the child pass to another lead, each of which calls landed once it has landed.
        internal int Relegate(HostInstance anchor, Action landed) => MotionLayoutIdDriver.Relegate(anchor.Element(), _ctx, landed);

        // Runs settle at the next frame of the tree the torn down element, else the child's anchor, is in, and at once
        // where neither is in one.
        internal void OnceTornDown(HostInstance tornDown, HostInstance anchor, Action settle)
        {
            var tree = (!tornDown.IsNone ? PanelHostContent.TreeOf(tornDown.Element()) : null) ?? PanelHostContent.TreeOf(anchor.Element());
            if (tree != null) tree.schedule.Execute(settle);
            else settle();
        }

        private void CancelEnterAheadOfThePatches(HostInstance element)
        {
            var serial = _ctx.CleanupSerial;
            ChildListWrites.BeforeTheOps(() =>
            {
                if (!_ctx.CleanedSince(element, serial)) _ctx.StyleAnimationScheduler.CancelEnter(element.Element(), runsOn: true);
            });
        }

        // Measures where the ghost stands and queues the pin there; an anchor with no finite layout exits in flow.
        internal void PinExitingGhost(ComponentFiber? boundary, HostInstance ghostAnchor, bool pinsGhost)
        {
            if (!PresencePopLayoutPin.TryMeasure(ghostAnchor.Element(), out var pinned)) return;
            _ctx.HostCommit.WritePresence(boundary, ghostAnchor, () =>
            {
                _ctx.StyleAnimationScheduler.GiveUp(ClipPathLayoutBox.InnerOf(ghostAnchor.Element()), PresencePopLayoutPin.Longhands);
                PresencePopLayoutPin.Pin(ghostAnchor.Element(), pinned);
                if (pinsGhost) FiberZLayerCoordinator.PinGhost(_ctx, ghostAnchor.Element());
            });
        }

        private static bool LandsInExit(StyleTransitionConfig? exit, bool plays, bool onElement)
            => plays && onElement && exit != null && !StyleAnimationScheduler.TweensOnSwap(exit);

        private static bool LandsBeforeExit(StyleTransitionConfig? exit, bool landsInExit)
            => !landsInExit && (exit == null || LandsInExit(exit, plays: true, onElement: true));

        // Lands the descendant's hold, and writes its exit pose's inline values at the swap, on the anchor's terms
        // (StartExit).
        private void PlayDescendantExit(ReconcilerContext.PresenceDescendantExit exit,
            ReconcilerContext.PresenceExitWait wait, float staggerSec)
        {
            var element = exit.Element;
            var landsInExit = LandsInExit(exit.Config, plays: true, onElement: true);
            var onExitSwap = exit.RestoresResting
                ? _patcher.PlanInlineExit(element, _ctx.MotionNodes.GetValueOrDefault(element)?.ClassNames,
                    exit.Config.ExitFromClasses, exit.Config.ExitToClasses)
                : null;
            _ctx.StyleAnimationScheduler.PlayExit(element, exit.Config, () => wait.CompleteDescendant(element),
                restoreFromOnCancel: exit.RestoresResting, additionalDelaySec: staggerSec + exit.Start.SlotSec,
                waitSec: exit.Start.WaitSec,
                onSwap: onExitSwap, landInline: _patcher.TakeInlineHold(element, landsInExit));
            if (!landsInExit)
            {
                _patcher.LandInlineHold(element);
            }
        }

        // Walks down from the elements key's last committing emission placed, through z-managed placeholders
        // and portals, and counts the Motions there, the anchor aside, whose exit plays — however deep, behind a
        // component, a memo or a Suspense, up to an inner presence's children — adding each one's exit to into
        // when it is given. The anchor's own exit is StartPresenceExit's, but its exit label and orchestration
        // still reach its descendants.
        internal int CollectDescendantExits(
            ReconcilerContext.PresenceBoundaryState state,
            string key,
            MotionNode? anchor,
            List<ReconcilerContext.PresenceDescendantExit>? into,
            bool staggers,
            AnchorExitStart? anchorStart = null)
        {
            if (!state.ChildRoots.TryGetValue(key, out var roots)) return 0;
            var walk = new DescendantExitWalk { Roots = roots, Anchor = anchor, Into = into, AnchorStart = anchorStart, Staggers = staggers };
            var count = 0;
            foreach (var root in roots)
            {
                // A root the key no longer owns left the tree, and a pooled element can be serving another
                // mount by now.
                if (ReferenceEquals(_ctx.PresenceChildRoots.GetValueOrDefault(root.Element()).Roots, roots)
                    && !SuspenseHiddenElements.IsAtOrUnderHidden(root.Element()))
                {
                    count += CollectDescendantExitsUnder(root, null, null, in walk);
                }
            }
            return count;
        }

        // What every step of one CollectDescendantExits walk reads unchanged.
        private readonly struct DescendantExitWalk
        {
            internal List<HostInstance> Roots { get; init; }
            internal MotionNode? Anchor { get; init; }
            internal List<ReconcilerContext.PresenceDescendantExit>? Into { get; init; }

            // Where the walk leaves the second the anchor's own exit starts at, which it learns once the exits of
            // the Motions below the anchor have been collected.
            internal AnchorExitStart? AnchorStart { get; init; }

            // Whether the presence delays the exits of its children, which one of no duration waits out.
            internal bool Staggers { get; init; }
        }

        internal sealed class AnchorExitStart
        {
            internal OrchestrationStart Start;
        }

        // inheritedExit is the exit label an ancestor Motion hands down and frame the orchestration an
        // ancestor's exit pose opened; CollectOwnExit says how a Motion reads and passes on each.
        private int CollectDescendantExitsUnder(
            HostInstance element,
            string? inheritedExit,
            MotionOrchestrationFrame? frame,
            in DescendantExitWalk walk)
        {
            element = _ctx.HostConfig.SlotOwnerOf(element);
            // React detaches a hidden child's ref, and motion.dev unmounts the Motion with it: it neither takes a slot nor
            // holds the removal.
            if (HiddenInstances.IsHiddenInTheWalk(element)) return 0;
            // React unmounts the Motions a V.Activity hides from the variant tree above it.
            if (_ctx.HoldsAnActivity && HiddenActivities.Hide(_ctx.HostConfig.OwnerOf(element))) return 0;
            // The top of another presence child: an inner presence's, whose Motions are that presence's to exit.
            var owner = _ctx.PresenceChildRoots.GetValueOrDefault(element.Element()).Roots;
            if (owner != null && !ReferenceEquals(owner, walk.Roots))
            {
                return 0;
            }
            if (_ctx.PortalState.TryGetValue(element, out var portal))
            {
                return CollectPortalExits(portal, inheritedExit, frame, in walk);
            }

            var count = 0;
            var ambientFrame = frame;
            var own = default(OwnExit);
            if (_ctx.MotionNodes.TryGetValue(element.Element(), out var motion))
            {
                count += CollectOwnExit(element, motion, ref inheritedExit, ref frame, in walk, out own);
            }
            for (var i = 0; i < _ctx.ChildLists.HierarchyCount(element); i++)
            {
                // A relocated element is reached through its placeholder, which the walk follows already.
                var child = _ctx.ChildLists.HierarchyChild(element, i);
                if (FiberZLayerCoordinator.IsRelocatedReal(child.Element())) continue;
                count += CollectDescendantExitsUnder(child, inheritedExit, frame, in walk);
            }
            FinishOwnExit(in own, ambientFrame, frame, in walk);
            return count;
        }

        // What CollectOwnExit leaves for FinishOwnExit, which runs once the Motions below have been collected: the Motion,
        // the slot it claimed, where its exit sits in the walk's list (-1 when it adds none) and how long that exit
        // runs.
        private readonly struct OwnExit
        {
            internal MotionNode? Motion { get; init; }
            internal OrchestrationStart Claimed { get; init; }
            internal int EntryIndex { get; init; }
            internal OrchestrationSec SpanSec { get; init; }
        }

        // The half of a Motion's exit orchestration that follows the Motions below it: an exit that waits for them
        // (TransitionWhen.AfterChildren) starts once their exits have ended, and a variant child reports when its own
        // ends to the frame it claimed from.
        private static void FinishOwnExit(in OwnExit own, MotionOrchestrationFrame? ambientFrame,
            MotionOrchestrationFrame? ownFrame, in DescendantExitWalk walk)
        {
            if (own.Motion == null)
            {
                return;
            }
            var start = MotionOrchestrationWait.PlayStart(ownFrame, own.Claimed);
            if (own.EntryIndex >= 0)
            {
                walk.Into![own.EntryIndex] = walk.Into[own.EntryIndex] with { Start = start };
            }
            if (ReferenceEquals(own.Motion, walk.Anchor) && walk.AnchorStart != null)
            {
                walk.AnchorStart.Start = start;
            }
            if (MotionVariantResolver.IsVariantChild(own.Motion))
            {
                MotionOrchestrationWait.ReportEnd(ambientFrame, ownFrame,
                    own.EntryIndex >= 0 ? start.Sec + own.SpanSec : default);
            }
        }

        // A portal's children sit in its target, not under the placeholder the walk reached.
        private int CollectPortalExits(
            PortalRecord portal,
            string? inheritedExit,
            MotionOrchestrationFrame? frame,
            in DescendantExitWalk walk)
        {
            var count = 0;
            foreach (var row in _ctx.ChildLists.RowsOf(portal.Container))
            {
                count += CollectDescendantExitsUnder(row, inheritedExit, frame, in walk);
            }
            return count;
        }

        // One Motion's exit, returning 1 when it plays, and what it hands its descendants in place of
        // inheritedExit and frame. A Motion naming none of its labels exits to the inherited label, the way an
        // animate label propagates, and one naming any hands down only its own exit. A variant child claims the
        // frame's next slot, whether or not it plays an exit. own is what FinishOwnExit needs of it.
        private int CollectOwnExit(
            HostInstance element,
            MotionNode motion,
            ref string? inheritedExit,
            ref MotionOrchestrationFrame? frame,
            in DescendantExitWalk walk,
            out OwnExit own)
        {
            var label = MotionVariantResolver.IsControlling(motion) ? motion.Exit : inheritedExit;
            StyleTransitionConfig? exitTransition = null;
            StyleTransitionConfig? played = null;
            string? exitPoseClass = null;
            var claims = MotionVariantResolver.IsVariantChild(motion) && frame != null;
            var claimed = claims ? frame!.ClaimNextChildDelaySec() : default;
            var reportsEnd = frame is { TracksEnds: true };
            var plays = 0;
            var entryIndex = -1;
            if (label != null)
            {
                MotionVariant pose = default;
                var hasPose = motion.Variants != null && motion.Variants.TryGetValue(label, out pose);
                // A label naming no pose plays the classic exit when the Motion names it itself, as an
                // anchor's does; an inherited one names nothing this Motion can play.
                exitTransition = hasPose ? motion.PoseTransition(pose.Transition)
                    : motion.Exit != null ? motion.Transition : null;
                exitPoseClass = hasPose ? pose.ClassName : null;
                played = hasPose ? ExitFrom(element.Element(), exitTransition, exitPoseClass) : exitTransition;
                var unheld = DescendantExitPlays(played, element.Element(), hasPose, walk.Staggers);
                if (!ReferenceEquals(motion, walk.Anchor)
                    && (unheld || (walk.Into != null && DescendantExitPlays(played, element.Element(), hasPose, held: true))))
                {
                    plays = 1;
                    entryIndex = walk.Into?.Count ?? -1;
                    walk.Into?.Add(new ReconcilerContext.PresenceDescendantExit(element.Element(), played!,
                        RestoresResting: hasPose, OnlyHeld: !unheld));
                }
            }
            inheritedExit = label;
            var spanSec = default(OrchestrationSec);
            // A count reads no delay, so it opens no frame and measures no span.
            if (walk.Into != null)
            {
                var fromClasses = exitPoseClass != null && played != null ? played.ExitFromClasses
                    : V.ParseClassNames(RestingVariantClass(element.Element()));
                var toClasses = V.ParseClassNames(exitPoseClass);
                frame = FiberNodePatcher.ResolveChildOrchestration(motion, exitTransition,
                    childLabelChanged: label != null, frame, claimed, fromClasses, toClasses, element.ElementOrNull(),
                    _ctx.StyleAnimationScheduler);
                spanSec = reportsEnd && entryIndex >= 0 && exitTransition != null
                    ? MotionOrchestrationWait.HeldSec(exitTransition, fromClasses, toClasses, element.ElementOrNull(),
                        _ctx.StyleAnimationScheduler)
                    : default;
            }
            own = new OwnExit
            {
                Motion = motion, Claimed = claimed, EntryIndex = entryIndex, SpanSec = spanSec,
            };
            return plays;
        }

        // ExitBetween for the pose the element rests at now.
        private StyleTransitionConfig? ExitFrom(VisualElement element, StyleTransitionConfig? transition, string? exitClass)
        {
            if (transition == null) return null;
            using var themeScope = StyleThemeTokens.Use(_ctx, element);
            return ExitBetween(transition, element, RestingVariantClass(element), exitClass);
        }

        // The variant classes the element rests at now: its exit swaps from these.
        private string RestingVariantClass(VisualElement element)
            => _ctx.MotionAppliedClasses.TryGetValue(element, out var applied)
                ? string.Join(" ", applied.VariantClasses)
                : string.Empty;

        #endregion

        #region Return

        internal PresenceReturn ReturnOf(bool interrupted, ReconcilerContext.PresenceReturnPlays? plays, HostInstance motionElement)
            => new(interrupted) { Play = plays?.Of(motionElement.ElementOrNull()) };

        internal void BeforeReturn(HostInstance anchor) => MotionLayoutIdDriver.Present(anchor.Element(), _ctx);

        internal void RestorePinned(HostInstance ghost, HostInstance motionElement, MotionNode? motion, string[]? classNames,
            bool completed)
        {
            _ctx.StyleAnimationScheduler.CarryRunning(ghost.Element());
            FiberZLayerCoordinator.UnpinGhost(_ctx, ghost.Element());
            // The ghost's OWN class list, not motion's: the pin went on this keyed child's top-level element,
            // which for a Div wrapping a Motion (the z-managed shape) has a different class list.
            PresencePopLayoutPin.Restore(ghost.Element(), classNames);
            // Behind the restore, which clears slots a resting pose writes.
            if (completed) RestoreAfterCompletedExit(ghost, motionElement, motion);
        }

        internal void ReleaseDescendantExit(ComponentFiber? boundary, ReconcilerContext.PresenceExitWait wait, int index,
            ReconcilerContext.PresenceReturnPlays? returns)
        {
            var exit = wait.Descendants[index];
            var element = exit.Element;
            var baseClasses = _ctx.MotionNodes.GetValueOrDefault(element)?.ClassNames;
            // Not where an exit started since holds the element.
            if (ReferenceEquals(_ctx.PresenceDescendantExitWaits.GetValueOrDefault(element), wait))
            {
                _ctx.PresenceDescendantExitWaits.Remove(element);
            }
            switch (wait.StatusOf(index))
            {
                case ReconcilerContext.PresenceExitWait.DescendantStatus.Gone:
                    break;
                case ReconcilerContext.PresenceExitWait.DescendantStatus.Playing:
                    var resting = _patcher.RestingClassSet(element, baseClasses);
                    _ctx.StyleAnimationScheduler.CancelExit(element, resting.VariantClasses, resting.Merged);
                    _patcher.RestoreInlineAfterExit(element, baseClasses);
                    PlayDescendantReturn(boundary, element, returns);
                    break;
                default:
                    StyleAnimationClassUtils.RemoveClasses(element, exit.Config.ExitToClasses, ctx: _ctx);
                    var restored = exit.RestoresResting
                        ? _patcher.RestingClassSet(element, baseClasses).VariantClasses
                        : Array.Empty<string>();
                    StyleAnimationClassUtils.AddClasses(element, restored, ctx: _ctx);
                    _patcher.RestoreInlineAfterExit(element, baseClasses);
                    PlayDescendantReturn(boundary, element, returns);
                    break;
            }
        }

        private void PlayDescendantReturn(ComponentFiber? boundary, VisualElement element,
            ReconcilerContext.PresenceReturnPlays? returns)
        {
            if (returns?.Of(element) is not { } play) return;
            _patcher.PlayReturn(element, play, _ctx.EnterCompletion(_ctx.MotionNodes[element], boundary));
        }

        internal void Return(
            HostInstance anchor,
            HostInstance motionElement,
            MotionNode? motion,
            PresenceReturn returning)
        {
            returning.Shown = _ctx.StyleAnimationScheduler.DrawnByExit(ClassicTarget(anchor.Element(), motionElement.ElementOrNull()));
            // The re-added node was reconciled onto the element before this runs, so the variant exit's cancel
            // restores the resting classes that reconcile recorded rather than the ones the exit started from.
            MotionAppliedClassSet? resting = !motionElement.IsNone
                ? _patcher.RestingClassSet(motionElement.Element(), motion?.ClassNames)
                : null;
            var anchorResting = anchor == motionElement ? resting : null;
            // The anchor's exit can have completed while the wait still holds for its descendants. Read before the
            // cancels below, after which no exit reads as pending either way.
            var scheduler = _ctx.StyleAnimationScheduler;
            var completed = motion != null && !scheduler.IsExiting(anchor.Element())
                && (motionElement.IsNone || !scheduler.IsExiting(motionElement.Element()));
            // Without a Motion of its own the key plays no exit on its anchor, and that anchor can be the element
            // of an inner presence's child that is exiting for its own reasons (the key rendering nothing but
            // that presence), which a cancel here would strand mid-exit.
            if (motion != null)
            {
                _ctx.StyleAnimationScheduler.CancelExit(anchor.Element(), anchorResting?.VariantClasses, anchorResting?.Merged);
            }
            // A wrapped Motion's variant exit ran on its own element, not the anchor — the
            // cancel (whose reversal restores the resting variant) must land there too.
            if (!motionElement.IsNone && motionElement != anchor)
            {
                _ctx.StyleAnimationScheduler.CancelExit(motionElement.Element(), resting?.VariantClasses, resting?.Merged);
            }
            if (!motionElement.IsNone)
            {
                _patcher.RestoreInlineAfterExit(motionElement.Element(), motion?.ClassNames);
            }
            if (completed) RestoreAfterCompletedExit(anchor, motionElement, motion);
            if (returning.Play is { } play)
            {
                _patcher.PlayReturn(motionElement.Element(), play, returning.OnComplete);
            }
        }

        // A COMPLETED exit's re-entry (the drop render was preempted, or the wait still held for descendants)
        // reproduces a still-attached element that nothing downstream un-parks: there is no pending animation left
        // to cancel, so a cancel restores nothing. Reverse the exit-time mutations here so the enter branches start
        // from the same state a fresh mount would.
        internal void RestoreAfterCompletedExit(
            HostInstance anchor,
            HostInstance motionElement,
            MotionNode? motion)
        {
            using var themeScope = StyleThemeTokens.Use(_ctx, anchor.ElementOrNull());
            var completedExit = TryResolveVariantExit(motion, element: motionElement);
            if (completedExit == null)
            {
                // A completed classic exit leaves its to classes on the anchor it played on.
                if (motion?.Transition != null)
                {
                    StyleAnimationClassUtils.RemoveClasses(ClassicTarget(anchor.Element(), motionElement.ElementOrNull()), motion.Transition.ExitToClasses,
                        ctx: _ctx);
                }
                return;
            }
            if (motionElement.IsNone) return;

            // The completed swap left the element AT variants[exit] with the resting
            // variants[animate] stripped; the no-initial enter branch plays nothing
            // and the class diff cannot help (MotionAppliedClasses still records the
            // resting set as applied). Resolved from the RE-ADDED node's variants — the
            // ghost node is already retired, so the exact applied arrays are gone; a
            // re-add that also changed the variants map may leave the old exit class
            // behind, or skip this restoration entirely when the exit label no longer
            // resolves — the same staleness any heuristic over the new declaration has.
            StyleAnimationClassUtils.RemoveClasses(motionElement.Element(), completedExit.ExitToClasses, ctx: _ctx);
            StyleAnimationClassUtils.AddClasses(motionElement.Element(), completedExit.ExitFromClasses, ctx: _ctx);
            _patcher.RestoreInlineAfterExit(motionElement.Element(), motion?.ClassNames);
        }

        // A child back from an exit cancelled mid-way, and what that exit drew (DrawnByExit), read where the commit
        // cancels it.
        internal sealed class PresenceReturn
        {
            internal PresenceReturn(bool interrupted) => Interrupted = interrupted;

            internal bool Interrupted { get; }
            internal MotionDrawnValues? Shown { get; set; }

            // The variant Motion's return from its exit pose, and what completes with it.
            internal FiberNodePatcher.ReturnPlay? Play { get; init; }
            internal Action? OnComplete { get; set; }
        }

        #endregion

        #region Enter

        internal readonly struct PresenceEnter
        {
            internal ComponentFiber? Owner { get; init; }
            internal MotionNode Motion { get; init; }
            internal HostInstance Anchor { get; init; }
            internal HostInstance MotionElement { get; init; }
            internal PresenceReturn Returning { get; init; }
            internal OrchestrationStart Start { get; init; }
            internal float DelaySec { get; init; }
        }

        // A variant Motion (carrying variants and an animate label, its own or inherited) manages its resting state
        // through variant classes: variants[animate] is applied at mount and restored by CancelExit on an
        // exit-cancel. So it only ever plays a VARIANT enter (when an initial label resolves) and must NOT fall through to the classic
        // preset enter — the default StyleTransition.Fade would replay a fade-in on top of the resting variant
        // on every add / interrupt. The variant swap targets the Motion's OWN element (where those resting
        // classes live), which for a wrapped Motion is not the anchor; without a resolved element the variant
        // path is unavailable and the classic enter plays on the anchor.
        //
        // A cancelled exit reproduces the SAME still-attached element — not a first mount — so `initial` does
        // not reapply, which would re-seed the declared initial pose (a jump): the Motion goes from the pose its exit
        // showed to its animate one (PlayReturn). A classic enter does replay, without that jump (PlayEnter).
        internal void StartEnter(PresenceEnter enter)
        {
            var motion = enter.Motion;
            var anchor = enter.Anchor;
            var motionElement = enter.MotionElement;
            var returning = enter.Returning;
            var start = enter.Start;
            var owner = enter.Owner;
            // Resolved as FiberNodeFactory.ResolveMountEnter resolves them, so an anchor inheriting its labels from
            // the Motion above the presence is a variant Motion here too.
            var stack = _ctx.ComponentContextStack;
            var animateLabel = MotionVariantResolver.LabelForChildren(motion, stack.Get(MotionContext.ActiveLabel));
            var initialLabel = MotionVariantResolver.InitialLabel(motion, stack.Get(MotionContext.InitialLabel));
            var isVariantMotion = !motionElement.IsNone && motion.Variants != null && animateLabel != null;
            if (isVariantMotion && !returning.Interrupted
                && TryResolveVariantEnter(motion, initialLabel, animateLabel, out var fromClasses, out var toClasses,
                    out var enterTransition)
                && enterTransition != null)
            {
                // `initial`: enter from variants[initial] to variants[animate] (kept as the persistent
                // resting state).
                // The enter cancels the pose swap a label change started in this render, whatever its transition,
                // and with it the onSwap that would write the swap's held inline values, so they land first.
                // Resolved here rather than in the commit, while the Motion context that decides it is on the stack.
                var playback = MotionVariantResolver.PlaybackForChildren(motion, stack.Get(MotionContext.Playback));
                var completion = _ctx.EnterCompletion(motion, owner);
                WriteEnter(motionElement.Element(), new ActivityMotions.Entry
                {
                    Owner = owner, Enters = true, InitialLabel = initialLabel,
                    PresenceDelaySec = enter.DelaySec,
                }, () =>
                    MotionOrchestrationWait.PlayOnceMeasured(_ctx, motionElement.Element(), start, measured =>
                    {
                        _patcher.LandInlineHold(motionElement.Element());
                        var onSwap = _patcher.HoldInlineForEnter(motionElement.Element(), motion.ClassNames, fromClasses!,
                            enterTransition, measured);
                        _ctx.StyleAnimationScheduler.PlayVariantEnter(motionElement.ElementOrNull(), fromClasses, toClasses,
                            enterTransition, completion, measured.SlotSec, onSwap, playback: playback,
                            waitSec: measured.WaitSec);
                    }));
            }
            else if (isVariantMotion && returning.Play != null)
            {
                returning.OnComplete = _ctx.EnterCompletion(motion, owner);
            }
            else if (isVariantMotion)
            {
                // Variant Motion without `initial`, or one whose exit had not moved it: rest at the animate pose.
                _ctx.CompleteEnterAfterThePass(motion, owner);
            }
            else
            {
                // As for the variant enter above; of the classic enters, only one that moves classes cancels it.
                var target = ClassicTarget(anchor.Element(), motionElement.ElementOrNull());
                void PlayFrom(PresenceReturn left, OrchestrationStart at)
                {
                    // A V.Activity plays this again after later renders of the Motion.
                    var current = motionElement.ElementOrNull() is { } element ? _ctx.MotionNodes.GetValueOrDefault(element) ?? motion : motion;
                    if (current.Transition != null
                        && StyleAnimationScheduler.MovesClassicEnter(current.Transition, at.Sec))
                    {
                        _patcher.LandInlineHold(target);
                    }
                    _ctx.StyleAnimationScheduler.PlayEnter(target, current.Transition,
                        _ctx.EnterCompletion(current, owner), at.Sec, fromShown: left.Interrupted,
                        shown: left.Shown);
                }
                WriteEnter(target, new ActivityMotions.Entry
                {
                    Owner = owner, Enters = true,
                    PresetOf = motionElement.ElementOrNull(),
                    Classic = () => PlayFrom(new PresenceReturn(interrupted: false), start),
                }, () => PlayFrom(returning, start));
            }
        }

        private void WriteEnter(VisualElement element, ActivityMotions.Entry entry, Action play)
            => _ctx.HostCommit.WritePresence(entry.Owner, element.AsInstance(), () =>
            {
                if (_ctx.HoldsAnActivity) _ctx.Motions!.Enter(element, entry, play);
                else play();
            });

        // Where a classic enter or exit plays: the keyed child's anchor, which holds the Motion or is it, unless the
        // Motion's element sits outside it, as when the child places another element ahead of its Motion.
        private static VisualElement ClassicTarget(VisualElement anchor, VisualElement? motionElement)
            => motionElement != null && !anchor.Contains(motionElement) ? motionElement : anchor;

        #endregion

        #region Poses

        // Resolves the from/to class arrays for an `initial` variant enter: fromClasses =
        // variants[Initial], toClasses = variants[Animate]. Returns false (no
        // variant-initial enter; caller falls back to the classic transition) unless the Motion sets its own
        // Initial + Animate + Variants, the initial label names a pose, and the enter has a transition. A pose applying no class starts the
        // enter from the Motion's own classes, as a Framer `initial` naming no value starts each animated value
        // from the one it already has. Internal (not private): FiberNodeFactory calls this too, to play the same
        // variant enter on a standalone Motion (outside any AnimatePresence) at element-creation time.
        // transition is what the enter plays on: the TARGET variant's own (variants[Animate]) when it declares
        // one, else the Motion's — the enter's destination pose is what an enter's timing belongs to, the same
        // way the exit resolution below reads variants[Exit] rather than the resting pose it leaves.
        internal static bool TryResolveVariantInitial(MotionNode? motion, out string[]? fromClasses,
            out string[]? toClasses, out StyleTransitionConfig? transition)
            => TryResolveVariantEnter(motion, motion?.Initial, motion?.Animate, out fromClasses, out toClasses,
                out transition);

        // TryResolveVariantInitial on the labels a Motion resolves, own or inherited.
        internal static bool TryResolveVariantEnter(MotionNode? motion, string? initialLabel, string? animateLabel,
            out string[]? fromClasses, out string[]? toClasses, out StyleTransitionConfig? transition)
        {
            fromClasses = null;
            toClasses = null;
            transition = null;
            if (animateLabel == null || motion?.Variants == null)
            {
                return false;
            }

            // A Motion naming no initial label starts from the values it has, so its enter runs from no pose to the
            // animate one: a Motion whose animate pose applies nothing has nothing to run.
            MotionVariant from = default;
            if (initialLabel != null ? !motion.Variants.TryGetValue(initialLabel, out from)
                : !motion.Variants.TryGetValue(animateLabel, out var target) || string.IsNullOrEmpty(target.ClassName))
            {
                return false;
            }

            motion.Variants.TryGetValue(animateLabel, out var to);
            fromClasses = V.ParseClassNames(from.ClassName ?? string.Empty);
            toClasses = V.ParseClassNames(to.ClassName ?? string.Empty);
            transition = motion.PoseTransition(to.Transition);
            return transition != null;
        }

        // PlayPresenceEnter's gate reads this rather than the Motion's own transition because that gate
        // skips the whole enter, OnEnterComplete included, and a Motion's only timing can sit on the pose.
        internal static StyleTransitionConfig? ResolveEnterTransition(MotionNode? motion)
            => TryResolveVariantInitial(motion, out _, out _, out var transition) ? transition : motion?.Transition;

        // element: motion's, null where none is known.
        internal bool ExitPlays(MotionNode? motion, VisualElement? element, bool held)
        {
            if (SuspenseHiddenElements.IsAtOrUnderHidden(element)) return false;
            if (!TryResolveExitVariant(motion, out _, out var exitClass, out var pose))
            {
                return ClassicExitPlays(motion?.Transition, held);
            }
            return element == null
                ? V.ParseClassNames(exitClass).Length > 0 && pose?.PlaysExit(toAPose: true, held) == true
                : PoseExitPlays(ExitFrom(element, pose, exitClass), element, held);
        }

        private bool DescendantExitPlays(StyleTransitionConfig? transition, VisualElement element, bool toAPose, bool held)
            => toAPose ? PoseExitPlays(transition, element, held) : ClassicExitPlays(transition, held);

        private static bool ClassicExitPlays(StyleTransitionConfig? transition, bool held)
            => transition?.PlaysExit(NamesExitClasses(transition), held) == true;

        // transition: ExitBetween's.
        private bool PoseExitPlays(StyleTransitionConfig? transition, VisualElement element, bool held)
            => transition != null && NamesExitClasses(transition) && transition.PlaysExit(toAPose: true, held)
                && !StandsAtExit(transition, element);

        // As motion.dev animates no value that is where its target is and not on its way.
        private bool StandsAtExit(StyleTransitionConfig transition, VisualElement element)
        {
            using var themeScope = StyleThemeTokens.Use(_ctx, element);
            return StyleTransitionHold.Moved.Same(element, transition.ExitFromClasses, transition.ExitToClasses)
                && _ctx.StyleAnimationScheduler.IsAtRest(element)
                && !ScopedValues.Away(element, FiberNodePatcher.LonghandsOf(MotionPresetClasses.Expand(transition.ExitToClasses)));
        }

        private static bool NamesExitClasses(StyleTransitionConfig transition)
            => transition.ExitFromClasses.Length + transition.ExitToClasses.Length > 0;

        // The exit-variant preconditions, in one place so the gates above and TryResolveVariantExit below
        // cannot drift apart on which configurations count as a variant exit.
        private static bool TryResolveExitVariant(MotionNode? motion, out string restingClass,
            out string exitClass, out StyleTransitionConfig? transition)
        {
            restingClass = string.Empty;
            exitClass = string.Empty;
            transition = null;
            if (motion?.Exit == null || motion.Animate == null || motion.Variants == null
                || !motion.Variants.TryGetValue(motion.Exit, out var exit))
            {
                return false;
            }

            motion.Variants.TryGetValue(motion.Animate, out var resting);
            restingClass = resting.ClassName ?? string.Empty;
            exitClass = exit.ClassName ?? string.Empty;
            transition = motion.PoseTransition(exit.Transition);
            return true;
        }

        // Builds the exit transition for an `exit` variant: the element animates from its resting
        // variants[Animate] (ExitFromClass) to variants[Exit] (ExitToClass), on the timing
        // MotionNode.PoseTransition gives that pose, before unmount. Returns null (caller falls back to the classic
        // transition) unless the Motion sets its own Exit + Animate + Variants, the exit label names a pose,
        // and a transition resolves for it. The caller supplies the element the swap targets — the Motion's
        // own, so a wrapped Motion's exit variant animates the same element its resting variant classes
        // live on. restingOverride stands in for variants[Animate] as the pose the exit starts from, for an
        // element resting at another.
        internal static StyleTransitionConfig? TryResolveVariantExit(MotionNode? motion, string? restingOverride = null,
            HostInstance element = default)
        {
            if (!TryResolveExitVariant(motion, out var restingClass, out var exitClass, out var transition)
                || transition == null)
            {
                return null;
            }

            // WithExitClasses copies every timing/spring/per-property-override knob (including Type/Stiffness/
            // Damping/Mass, so a spring-configured Motion's variant EXIT is also spring-driven and hands off to
            // a reversal spring on an exit-cancel instead of silently falling back to a tween) and replaces
            // only the exit class pair — a single source for that knob list instead of hand-copying it here.
            return ExitBetween(transition, element.ElementOrNull(), restingOverride ?? restingClass, exitClass);
        }

        // transition playing an exit from what it moves of the resting pose; the rest of that pose stays on element.
        private static StyleTransitionConfig ExitBetween(StyleTransitionConfig transition, VisualElement? element,
            string restingClass, string? exitClass)
        {
            var resting = V.ParseClassNames(restingClass);
            var exit = StyleSpacingPrecedence.InlineNarrowerPose(resting,
                StyleTransitionHold.Moved.Outranking(element, resting, V.ParseClassNames(exitClass)));
            return transition.WithExitClasses(
                string.Join(" ", StyleTransitionHold.Moved.GivingWay(element, resting, exit)), string.Join(" ", exit));
        }

        #endregion
    }
}
