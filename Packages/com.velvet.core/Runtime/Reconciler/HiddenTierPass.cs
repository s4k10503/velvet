#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // One pass of the hidden tier, each V.Activity rendered as a part of the wave that is given up alone, as React's
    // hidden Offscreen takes a suspend no Suspense inside it does: what the others rendered still commits. A time slice
    // leaves the pass partway with those parts open (FiberBatchScheduler.ParkedHiddenPass), and any other render throws
    // it away, as React renders every other lane ahead of the offscreen one.
    internal sealed class HiddenTierPass
    {
        private sealed class Part
        {
            internal readonly ComponentFiber Activity;
            internal readonly PassSpan Span;
            internal readonly List<IFiberAsyncResource> Reads = new();

            // FiberWorkLoop.TransitionsLeftBehind for the renders of this part.
            internal readonly int LeftBehind;

            internal Part(ComponentFiber activity, PassSpan span, int leftBehind)
                => (Activity, Span, LeftBehind) = (activity, span, leftBehind);
        }

        private readonly FiberBatchScheduler _scheduler;
        // In tree order, so the components one V.Activity hides follow one another.
        private readonly ComponentFiber[] _due;
        private readonly Stack<Part> _open = new();
        private int _at;
        // The render under way and the part of the wave that is its own.
        private ComponentFiber? _rendering;
        private PassSpan? _own;

        internal HiddenTierPass(FiberBatchScheduler scheduler, ComponentFiber[] due) => (_scheduler, _due) = (scheduler, due);

        internal void Run() => Rendering(RunToTheEndOrAPark);

        // The resume of the render a slice left, then what was due behind it. Returns whether the pass has ended.
        internal bool Resume(ComponentFiber fiber, HostInstance mountPoint, List<ComponentFiber> owed)
        {
            _scheduler.ParkedHiddenPass = null;
            var ctx = fiber.Reconciler!.Context;
            var enclosing = ctx.SuspendedPrimary;
            ctx.SuspendedPrimary = SuspendedPrimary.RendersOn;
            Rendering(() =>
            {
                try
                {
                    if (FiberWorkLoop.ResumeSlice(fiber, mountPoint, owed)) FiberWorkLoop.CommitFlushedFiber(fiber);
                }
                catch (FiberSuspendSignal)
                {
                    FiberRenderer.SuspendPassOwner(fiber, transitionPass: false);
                }
                finally
                {
                    ctx.SuspendedPrimary = enclosing;
                }
                if (!Parks(ctx)) RunToTheEndOrAPark();
            });
            return _scheduler.ParkedHiddenPass == null;
        }

        // For a caller that waits for no frame.
        internal void GoOn()
        {
            _scheduler.HiddenTierWaitsForNoFrame = true;
            try
            {
                FiberWorkLoop.ContinueReconcile(_rendering!);
            }
            finally
            {
                _scheduler.HiddenTierWaitsForNoFrame = false;
            }
        }

        // Ahead of the discard of the wave, which takes back what the open parts recorded with the rest.
        internal void Interrupt()
        {
            _scheduler.HiddenPassDiscarding();
            _scheduler.ParkedHiddenPass = null;
            KeepTheOpenParts();
        }

        internal void QueueTheRest()
        {
            for (; _at < _due.Length; _at++)
            {
                if (_due[_at] is { IsMounted: true, IsDirty: true } fiber) FiberWorkLoop.ScheduleAgain(fiber);
            }
            _scheduler.HiddenPassDiscarded();
        }

        private void Rendering(Action render)
        {
            var completed = false;
            _scheduler.RendersHiddenTier = true;
            try
            {
                FiberWorkLoop.TransitionsLeftBehind = _open.Count > 0 ? _open.Peek().LeftBehind : 0;
                render();
                completed = true;
            }
            finally
            {
                FiberWorkLoop.TransitionsLeftBehind = 0;
                _scheduler.RendersHiddenTier = false;
                if (!completed) KeepTheOpenParts();
            }
        }

        private void KeepTheOpenParts()
        {
            _own?.Keep();
            _own = null;
            while (_open.Count > 0) _open.Pop().Span.Keep();
        }

        private void RunToTheEndOrAPark()
        {
            if (_rendering != null) EndRender();
            while (true)
            {
                CloseThePartsBehind();
                if (_at == _due.Length) break;
                OpenThePartsOf(_due[_at]);
                if (_open.Count == 0) FiberWorkLoop.FlushStateWork(_due[_at++]);
                else if (!Render(_due[_at++])) return;
            }
            _scheduler.HiddenPassEnded();
        }

        private void OpenThePartsOf(ComponentFiber fiber)
        {
            while (HiddenActivities.OutermostHiding(fiber, _open.Count > 0 ? _open.Peek().Activity : null) is { } activity)
            {
                var ctx = activity.Reconciler!.Context;
                if (!ctx.Pass.Recording) ChildListWrites.BeginRecording(ctx.Pass);
                _open.Push(new Part(activity, new PassSpan(ctx), LeftBehindIn(activity)));
                FiberWorkLoop.TransitionsLeftBehind = _open.Peek().LeftBehind;
            }
        }

        // React renders the other lanes of a hidden tree ahead of its transitions.
        private int LeftBehindIn(ComponentFiber activity)
        {
            foreach (var fiber in _due)
            {
                var updated = fiber.LaneQueue;
                updated.ExceptWith(fiber.RetryLanes);
                if (updated is { Count: > 0, Min: not FiberUpdatePriority.Transition }
                    && ReferenceEquals(HiddenActivities.InnermostHiding(fiber), activity)) return FiberWorkLoop.TransitionUpdates;
            }
            return activity.TransitionsAtTheHide;
        }

        private void CloseThePartsBehind()
        {
            while (_open.Count > 0 && (_at == _due.Length || !BoundaryRemounts.IsAtOrBelow(_due[_at], _open.Peek().Activity)))
            {
                Close(_open.Pop());
                FiberWorkLoop.TransitionsLeftBehind = _open.Count > 0 ? _open.Peek().LeftBehind : 0;
            }
        }

        private static void Close(Part part)
        {
            // An error boundary around it that caught has replaced it.
            if (part.Reads.Count == 0 || part.Activity is { IsDisposed: true } or { IsBeingDeleted: true })
            {
                part.Span.Keep();
                part.Activity.TransitionsAtTheHide = 0;
                return;
            }
            var ctx = part.Activity.Reconciler!.Context;
            ctx.ActivityGivenUp = part.Activity;
            try
            {
                part.Span.GiveUp(new HashSet<HostInstance>(), boundary: null);
            }
            finally
            {
                ctx.ActivityGivenUp = null;
            }
            foreach (var read in part.Reads) ctx.HeldUpdates.WaitForHidden(part.Activity, read);
        }

        // Returns false where a slice left it partway.
        private bool Render(ComponentFiber fiber)
        {
            if (FiberWorkLoop.HoldsOnlyWhatThisPassDeferred(fiber) || FiberWorkLoop.IsLeftBehind(fiber))
            {
                FiberWorkLoop.ScheduleFlush(fiber, fiber.LaneQueue.Min);
                return true;
            }
            var ctx = _open.Peek().Activity.Reconciler!.Context;
            (_rendering, _own) = (fiber, new PassSpan(ctx));
            FiberWorkLoop.FlushStateWork(fiber);
            if (Parks(ctx)) return false;
            EndRender();
            return true;
        }

        private bool Parks(ReconcilerContext ctx)
        {
            if (!ctx.HasParkedRender) return false;
            _scheduler.ParkedHiddenPass = this;
            return true;
        }

        // A suspend no Suspense in the V.Activity takes has it wait. One a Suspense takes gives up this render alone, which
        // that Suspense renders again.
        private void EndRender()
        {
            var (fiber, own) = (_rendering!, _own!);
            (_rendering, _own) = (null, null);
            var part = _open.Peek();
            // Null once the root has unmounted.
            if (part.Activity.Reconciler?.Context is not { SuspendDiscardsWave: true } ctx)
            {
                own.Keep();
                return;
            }
            var boundary = ctx.SuspendedPass?.Boundary;
            var stoppedAt = ctx.ReadsStoppedAt();
            ctx.ForgetTheGiveUp();
            if (boundary == null)
            {
                own.Keep();
                part.Reads.AddRange(stoppedAt);
                return;
            }
            own.GiveUp(new HashSet<HostInstance>(), boundary: null);
            Action retry = () =>
            {
                if (fiber is { IsDisposed: false, IsMounted: true, LaneQueue: { Count: 0 } }) FiberWorkLoop.Enrol(fiber, FiberUpdatePriority.Normal);
                FiberWorkLoop.RequestSuspenseRetry(boundary, SuspendedPrimary.StopsThenRendersOn);
            };
            if (!ctx.Pass.Journal.RecordBodyWrite(kept: retry, givenUp: null)) retry();
        }
    }
}
