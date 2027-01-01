using System;
using UnityEngine.UIElements;

namespace Velvet
{
    // The readings of child orchestration that follow the children: when a Motion whose transition is AfterChildren
    // starts its own play, and how a variant child reports when its play ends to the frame it claimed from.
    internal static class MotionOrchestrationWait
    {
        // Seconds from render-commit time at which a Motion's own play starts. One handed an AfterChildren frame of
        // its own starts when the plays below it have ended, and never before the slot it claimed.
        public static OrchestrationStart PlayStart(MotionOrchestrationFrame? ownFrame, OrchestrationStart claimed)
            => ownFrame is { WaitsForChildren: true } ? claimed.NotBefore(ownFrame.ChildrenEndSec) : claimed;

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
            var besideSec = scheduler.BesideSpanSec(element, transition, fromClasses, toClasses);
            var heldSec = Math.Max(besideSec, HeldBy(MotionSpringClassParser.Resolve(fromClasses, toClasses, context: context)));
            if (transition.Type is not (TransitionType.Spring or TransitionType.Bezier)
                || !(context.AwaitsStyles || context.AwaitsLayout || scheduler.AwaitsStyles(element, context)
                    || MotionShownToEnd.AwaitsSheets(element, fromClasses ?? Array.Empty<string>())
                    || MotionShownToEnd.AwaitsSheets(element, toClasses ?? Array.Empty<string>())))
            {
                return OrchestrationSec.Of(heldSec);
            }
            var measured = false;
            if (element.panel != null)
            {
                ChildListWrites.BeforeTheOps(() => Measure(measures: true));
            }
            return OrchestrationSec.Late(Measure);

            double Measure(bool measures)
            {
                if (measures && !measured && FiberLayoutReflow.TryLayOut(element))
                {
                    measured = true;
                    heldSec = Math.Max(besideSec, HeldBy(scheduler.PlanNow(element, fromClasses, toClasses)));
                }
                return heldSec;
            }

            double HeldBy(MotionSpringClassParser.SpringPlan plan)
            {
                using (StyleThemeTokens.Use(scheduler.Context, element))
                {
                    MotionShownToEnd.Mix(element, fromClasses ?? Array.Empty<string>(), toClasses ?? Array.Empty<string>(), ref plan);
                }
                return MotionPlaySpan.HeldBy(transition, fromClasses, toClasses, plan);
            }
        }

        // Plays an enter from start on, which play is given, and again once the commit has laid out what it waits for,
        // where that is only then known and gives another start. fromShown: the second play goes on from the pose the first
        // still shows, as PlayVariantEnter's; one that does not has the first taken back. A play that lands at once has
        // completed by then, and is not played again.
        public static void PlayOnceMeasured(ReconcilerContext context, VisualElement element, OrchestrationStart start,
            Action<OrchestrationStart> play, bool fromShown = false)
        {
            if (start.WaitSec.IsKnown)
            {
                play(start);
                return;
            }
            // No zero: an instant spring lands at once there and has nothing to take back.
            var estimatedSec = Math.Max(start.WaitSec, 0.001f - start.SlotSec);
            play(start with { WaitSec = OrchestrationSec.Of(estimatedSec) });
            if (!context.Host.Motion.StyleAnimationScheduler.IsEntering(element)) return;
            var serial = context.CleanupSerial;
            context.PendingCompletions.Add(new ReconcilerContext.PendingCompletion(() =>
            {
                if (context.CleanedSince(element.AsInstance(), serial)) return;
                var measuredSec = start.WaitSec.Read();
                if ((float)measuredSec == estimatedSec) return;
                if (!fromShown) context.Host.Motion.StyleAnimationScheduler.TakeBackEnter(element);
                play(start with { WaitSec = OrchestrationSec.Of(measuredSec) });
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
    }
}
