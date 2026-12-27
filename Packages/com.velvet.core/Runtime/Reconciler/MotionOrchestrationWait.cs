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

        // How long a play on element holds back what waits for it (MotionPlaySpan.HeldBy). On a panel, one whose
        // poses read a theme no style pass has given element yet is measured ahead of the pass's ops, since a render that
        // may still be given up runs no style pass: the tree is the last commit's there, as for one measured at once.
        public static OrchestrationSec HeldSec(StyleTransitionConfig transition, string[]? fromClasses, string[]? toClasses,
            VisualElement? element, StyleAnimationScheduler? scheduler)
        {
            if (element == null || scheduler == null)
            {
                return OrchestrationSec.Of(MotionPlaySpan.HeldBy(transition, fromClasses, toClasses));
            }
            var context = scheduler.SlotContext(element, fromClasses, toClasses);
            var heldSec = MotionPlaySpan.HeldBy(transition, fromClasses, toClasses, context);
            return ChildListWrites.IsRecording && scheduler.AwaitsStyles(element, context)
                ? MeasuredAheadOfTheOps(heldSec, transition, fromClasses, toClasses, element, scheduler)
                : OrchestrationSec.Of(heldSec);
        }

        private static OrchestrationSec MeasuredAheadOfTheOps(double heldSec, StyleTransitionConfig transition,
            string[]? fromClasses, string[]? toClasses, VisualElement element, StyleAnimationScheduler scheduler)
        {
            ChildListWrites.BeforeTheOps(() => heldSec = MotionPlaySpan.HeldBy(transition, fromClasses, toClasses,
                scheduler.SlotContext(element, fromClasses, toClasses)));
            return OrchestrationSec.Late(() => heldSec);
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
