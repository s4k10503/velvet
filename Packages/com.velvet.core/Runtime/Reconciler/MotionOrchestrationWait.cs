using System;
using UnityEngine.UIElements;

namespace Velvet
{
    // The readings of child orchestration that follow the children: when a Motion whose transition is AfterChildren
    // starts its own play, how a variant child reports when its play ends to the frame it claimed from, and the
    // child count a reversed stagger counts back from.
    internal static class MotionOrchestrationWait
    {
        // Seconds from render-commit time at which a Motion's own play starts. One handed an AfterChildren frame of
        // its own starts when the plays below it have ended, and never before the slot it claimed.
        public static OrchestrationSec PlayStartSec(MotionOrchestrationFrame? ownFrame, OrchestrationSec claimedDelaySec)
            => ownFrame is { WaitsForChildren: true }
                ? OrchestrationSec.Later(claimedDelaySec, ownFrame.ChildrenEndSec)
                : claimedDelaySec;

        // The part of a play's start that waits make up: those behind the slot it claimed, and its own for its children. All
        // of a start that never comes.
        public static float PartWaited(float startSec, float claimedSec, float claimedWaitSec)
            => float.IsPositiveInfinity(startSec) ? startSec : claimedWaitSec + startSec - claimedSec;

        // How long a play on element holds back what waits for it (MotionPlaySpan.HeldBy). One that reads what no style pass
        // or layout has given element yet is measured where the number is read: ahead of the pass's ops, since a render
        // that may still be given up runs no pass of the panel's, or, for an element those ops put on the panel, once they
        // have.
        public static OrchestrationSec HeldSec(StyleTransitionConfig transition, string[]? fromClasses, string[]? toClasses,
            VisualElement? element, StyleAnimationScheduler? scheduler)
        {
            if (element == null || scheduler == null)
            {
                return OrchestrationSec.Of(MotionPlaySpan.HeldBy(transition, fromClasses, toClasses));
            }
            var context = scheduler.SlotContext(element, fromClasses, toClasses);
            var heldSec = MotionPlaySpan.HeldBy(transition, fromClasses, toClasses, context);
            if (transition.Type is not (TransitionType.Spring or TransitionType.Bezier)
                || !(context.AwaitsStyles || context.AwaitsLayout || scheduler.AwaitsStyles(element, context)))
            {
                return OrchestrationSec.Of(heldSec);
            }
            var measured = false;
            if (element.panel != null)
            {
                ChildListWrites.BeforeTheOps(() => Measure());
            }
            return OrchestrationSec.Late(Measure);

            double Measure()
            {
                if (!measured && FiberLayoutReflow.TryLayOut(element))
                {
                    measured = true;
                    heldSec = MotionPlaySpan.HeldBy(transition, fromClasses, toClasses,
                        scheduler.PlanNow(element, fromClasses, toClasses));
                }
                return heldSec;
            }
        }

        // Plays an enter that starts startSec on, which play is given, and again once the commit has laid out what it waits
        // for, where that is only then known and gives another start.
        public static void PlayOnceMeasured(ReconcilerContext context, VisualElement element, OrchestrationSec startSec,
            Action<OrchestrationSec> play)
        {
            if (startSec.IsKnown)
            {
                play(startSec);
                return;
            }
            // No zero: an instant spring lands at once there and has nothing to take back.
            var startedSec = Math.Max((float)startSec, 0.001f);
            play(OrchestrationSec.Of(startedSec));
            var serial = context.CleanupSerial;
            context.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(() =>
            {
                if (context.CleanedSince(element, serial) || (float)startSec == startedSec)
                {
                    return;
                }
                context.StyleAnimationScheduler.TakeBackEnter(element);
                play(OrchestrationSec.Of(startSec.Read()));
            }, null, null));
        }

        // A variant child's report to the frame it claimed from: the end of its own play or of anything below it,
        // whichever is later. Frames that no AfterChildren Motion sits above take no report.
        public static void ReportEnd(MotionOrchestrationFrame? ambientFrame, MotionOrchestrationFrame? ownFrame,
            OrchestrationSec ownEndSec)
        {
            if (ambientFrame is not { TracksEnds: true })
            {
                return;
            }
            ambientFrame.RecordChildEnd(OrchestrationSec.Later(ownEndSec, ownFrame?.ChildrenEndSec ?? default));
        }

        // The variant children a Motion's declared nodes hold, which a reversed stagger counts back from. A component
        // or a memo counts as one child, since its output is not known before it renders.
        public static int CountVariantChildren(VNode?[]? children)
        {
            var count = 0;
            if (children == null)
            {
                return count;
            }
            foreach (var child in children)
            {
                count += CountOf(child);
            }
            return count;
        }

        private static int CountOf(VNode? node)
            => node switch
            {
                MotionNode motion when MotionVariantResolver.IsVariantChild(motion) => 1,
                MotionNode motion when MotionVariantResolver.IsControlling(motion) => 0,
                BaseElementNode element => CountVariantChildren(element.Children),
                FragmentNode fragment => CountVariantChildren(fragment.Children),
                ContextProviderNode provider => CountVariantChildren(provider.Children),
                SuspenseNode suspense => CountVariantChildren(suspense.Children),
                AnimatePresenceNode presence => CountVariantChildren(presence.Children),
                ComponentNode or MemoNode => 1,
                _ => 0,
            };
    }
}
