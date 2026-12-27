#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using UnityEngine;

namespace Velvet
{
    // The render-error / Error Boundary path — the "throw" phase. When a Render() or Reconcile
    // throws, OnRenderError walks up the fiber tree (via ComponentBoundarySearch) to the nearest
    // [Component(IsErrorBoundary = true)] ancestor; TryCatch renders that boundary's UseFallback UI in
    // place of the throwing subtree. A render error below a boundary whose output the walk is expanding, or
    // whose own render is reconciling its output, is taken in there (GeneralPathReconciler.ExpandBoundaryInline,
    // Reconciler.ReconcileCatching); otherwise TryCatch replaces the boundary's rows with the fallback
    // (ShowFallbackTree) and aborts the in-flight reconcile. The fiber-stack and VNode-pool
    // plumbing it relies on stays on FiberRenderer (the render core) and is called back into here.
    internal static class FiberErrorBoundary
    {
        // Error Boundaries catch only errors in their child subtree — a fiber's own Render() exception is
        // not caught by itself, and is delegated to a parent (or higher) boundary instead. The mount root is the
        // exception: its body returns the tree it was handed, so what its render throws came from reconciling that
        // tree, which React attributes to a child the root takes.
        internal static void OnRenderError(ComponentFiber fiber, Exception exception)
        {
            if (fiber.IsMountRoot) ComponentBoundarySearch.PropagateFromOwner(fiber, exception, isRenderError: true);
            else ComponentBoundarySearch.PropagateException(fiber, exception, isRenderError: true);
        }

        // MountOptions.OnCaughtError's default. The report carries the caught exception as its inner exception
        // so that the entry reads as the caught exception itself, with the report's message in its stack
        // trace; CaughtErrorLogTests pins both.
        internal static void LogCaughtError(Exception exception, ErrorInfo info)
            => Debug.LogException(new CaughtErrorReport(
                $"Caught by the {info.ErrorBoundary} error boundary. Component stack:\n{info.ComponentStack}",
                exception));

        // MountOptions.OnUncaughtError's default: the entry is the error itself, as React's default reports the
        // error itself, and a development build adds the warning naming the component React's development build adds.
        internal static void LogUncaughtError(Exception exception, ErrorInfo info)
        {
            Debug.LogException(exception);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.LogWarning(UncaughtErrorWarning(info));
#endif
        }

        private static string UncaughtErrorWarning(ErrorInfo info)
        {
            var firstLine = info.ComponentStack.Split('\n')[0];
            var component = firstLine.StartsWith(StackLinePrefix, StringComparison.Ordinal)
                ? $"An error occurred in the <{firstLine.Substring(StackLinePrefix.Length)}> component."
                : "An error occurred in one of your Velvet components.";
            return component + "\n\nConsider adding an error boundary to your tree to customize error handling behavior.";
        }

        // Fallback path for a function-style Error Boundary: invokes the factory registered via
        // Hooks.UseFallback within the Render of a [Component(IsErrorBoundary = true)] component.
        // Returns null when no factory is registered, so the caller keeps propagating to a higher boundary.
        private static VNode? RenderFallback(
            ComponentFiber fiber, ComponentFiber? throwingFiber, Exception exception, out ErrorInfo? info)
        {
            info = null;
            if (fiber?.FallbackFactory == null) return null;
            info = InfoFor(fiber, throwingFiber);
            return TryInvokeFactory(fiber, exception, info);
        }

        internal static ErrorInfo InfoFor(
            ComponentFiber boundary, ComponentFiber? throwingFiber, ErrorInfo? asCaptured = null)
            => new(asCaptured?.ComponentStack ?? BuildComponentStack(throwingFiber))
            {
                ErrorBoundary = boundary.IsMountRoot ? string.Empty : Hooks.ComponentName(boundary),
            };

        // Walks the throwing fiber's Parent chain to produce a component stack
        // (one line per fiber, deepest first), honoring [Component(DisplayName)] overrides
        // via Hooks.ComponentName. It stops below the fiber V.Mount made, as React's stack leaves out the HostRoot,
        // so an error the root itself raises has an empty stack.
        private const string StackLinePrefix = "    at ";

        private static string BuildComponentStack(ComponentFiber? throwingFiber)
        {
            if (throwingFiber == null) return string.Empty;
            var sb = new System.Text.StringBuilder();
            for (var current = throwingFiber; current is { IsMountRoot: false };
                 current = current.Parent ?? (current.IsDisposed ? current.ParentInTheDeletion : null))
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(StackLinePrefix).Append(Hooks.ComponentName(current));
            }
            return sb.ToString();
        }

        private static bool TryShowFallback(
            ComponentFiber fiber, ComponentFiber? throwingFiber, Exception originalException, out ErrorInfo? info)
        {
            info = null;
            if (fiber.Reconciler == null) return false;
            var cursor = fiber.Reconciler.Context.ComponentContextStack;
            var fallback = RenderFallback(fiber, throwingFiber, originalException, out info);
            if (fallback == null) return false;
            // The fallback renders where the boundary is, so it reads the Providers above the boundary rather than
            // what the cursor holds where the error was caught, inside its subtree. The spine is dropped with the
            // cursor it was pushed onto rather than unwound.
            var caughtUnder = cursor.SetAside();
            _ = FiberContextSpine.Push(fiber);
            var enclosingFrame = cursor.EnterFrame(null);
            try
            {
                return ShowFallbackTree(fiber, new[] { fallback });
            }
            finally
            {
                cursor.ExitFrame(enclosingFrame);
                cursor.Restore(caughtUnder);
            }
        }

        // Unmounts the boundary's own rows, mounts fallbackTree in their place and commits it as the boundary's tree;
        // false where the fallback's own content failed or an ancestor's fallback replaced the boundary meanwhile.
        private static bool ShowFallbackTree(ComponentFiber fiber, VNode?[] fallbackTree)
        {
            try
            {
                UnmountShownRows(fiber);
                FiberCommitWork.ReconcileOwnRows(fiber, Array.Empty<VNode>(), fallbackTree, frameBudgetMs: 0);
            }
            catch (FiberSuspendSignal)
            {
                // Same as above: a suspend raised while rendering the fallback's own content must keep
                // unwinding toward a real Suspense boundary, not be treated as a fallback failure.
                throw;
            }
            catch (BoundaryCaughtSignal)
            {
                // Nor is a catch by a boundary above whose walk this reconcile runs inside.
                throw;
            }
            catch (Exception reconcileEx)
            {
                FiberLogger.LogError("ErrorBoundary",
                    "FiberRenderer: reconciling the fallback UI threw an exception. The original exception is preserved.");
                FiberLogger.LogException("ErrorBoundary", reconcileEx);
                // The error of an element's constructor arrives wrapped in a TargetInvocationException.
                fiber.FallbackReconcileFailure = reconcileEx is System.Reflection.TargetInvocationException { InnerException: { } inner }
                    ? inner
                    : reconcileEx;
                return false;
            }
            if (fiber.IsDisposed)
            {
                // An ancestor boundary's fallback (triggered by this fallback's own content failing, see
                // FallbackContentFailed) already replaced this fiber's whole subtree while the Reconcile
                // call above was in progress — nothing here to track bookkeeping for anymore.
                return false;
            }
            fiber.PreviousTree = fallbackTree;
            DetachedHost.CommitCapturesOf(fiber, fallbackTree);
            fiber.FallbackReplacedPreviousTree = true;
            // FallbackContentFailed is set when a re-entrant TryCatch above declined because THIS
            // fiber's own fallback content threw (logged, or shown by a farther ancestor instead) — the
            // Reconcile call still returns normally either way, so this is the only place that can tell
            // "rendered cleanly" apart from "the content itself failed." When it failed, the ORIGINAL
            // exception this attempt was responding to was never actually shown anything — report failure
            // so the caller keeps propagating instead of falsely claiming success.
            return !fiber.FallbackContentFailed;
        }

        // React reconciles a boundary's fallback against none of the children it replaces
        // (forceUnmountCurrentAndReconcile), so a component of the fallback with the type and key of one the boundary
        // showed mounts afresh rather than keeping that one's state. PreviousTree is emptied with the rows, so that it
        // describes what the boundary holds while the fallback mounts.
        private static void UnmountShownRows(ComponentFiber fiber)
        {
            var ctx = fiber.Reconciler!.Context;
            ctx.Remounts.GiveUpBelow(fiber);
            var shown = fiber.PreviousTree ?? Array.Empty<VNode>();
            FiberCommitWork.ReconcileOwnRows(fiber, shown, Array.Empty<VNode>(), frameBudgetMs: 0);
            fiber.PreviousTree = Array.Empty<VNode>();
            // What the shown rows recorded against the boundary itself, for a Suspense or an AnimatePresence it
            // rendered directly, and the primaries the reconcile above reproduced for a new side to read. Inside an
            // enclosing pass, the retirement at that pass's end (ReconcilerContext.RetireBoundaryStatesNotReRendered)
            // would come after the fallback had read them.
            ctx.ForgetRecordsOf(fiber);
            ctx.ComponentRegistry.PutBackHeldFallback(fiber);
            fiber.RemountsFallback = false;
        }

        // The own-render counterpart of the remount GeneralPathReconciler.ExpandBoundaryInline opens for a fallback the
        // boundary's render returned (ComponentFiber.RemountsFallback), ahead of that render's reconcile. An error a
        // cleanup of the rows throws here is taken as one of a swap is (TakeDuringTheSwap).
        internal static void UnmountForTheFallback(ComponentFiber fiber)
        {
            if (fiber.CaughtError == null) fiber.Reconciler?.Context.ComponentRegistry.DisposeHeldFallback(fiber);
            if (!fiber.RemountsFallback || fiber.Reconciler == null) return;
            fiber.IsShowingFallback = true;
            try
            {
                UnmountShownRows(fiber);
            }
            finally
            {
                fiber.IsShowingFallback = false;
            }
            if (!fiber.CatchUnreported && fiber.Reconciler != null) CaptureWhatTheSwapTookAgain(fiber);
        }

        // A render error below a boundary whose own render is the pass, caught inside that render's reconcile
        // (Reconciler.ReconcileCatching), as GeneralPathReconciler.ExpandBoundaryInline catches one in a walk: the fallback then replaces the rows the boundary's committed tree holds, and the catch is
        // reported once it has rendered. Where the fallback's own content failed, the original error goes on.
        internal static void ShowCaughtFallback(ComponentFiber fiber, BoundaryCaughtSignal caught)
        {
            var ctx = fiber.Reconciler!.Context;
            var takedownFrom = CapturesSoFar(ctx);
            fiber.IsShowingFallback = true;
            fiber.FallbackContentFailed = false;
            bool shown;
            try
            {
                shown = ShowFallbackTree(fiber, caught.FallbackTree);
            }
            catch (BoundaryCaughtSignal above)
            {
                above.Carry(caught);
                HandTheSwapsCapturesTo(above, ctx, fiber, takedownFrom);
                throw;
            }
            catch (FiberSuspendSignal) when (ctx.SuspensePrimaryDepth == 0)
            {
                HoldTheCatch(fiber, caught);
                throw;
            }
            finally
            {
                fiber.IsShowingFallback = false;
            }
            // A farther boundary that took the failed fallback's error has replaced this one, as where
            // ComponentBoundarySearch.PropagateFrom stops.
            var replaced = fiber.IsDisposed || fiber.IsBeingDeleted;
            if (shown && !replaced)
            {
                RecordCatch(ctx, fiber, caught.Error, caught.Info);
                CaptureWhatItCarries(caught);
                return;
            }
            var captured = TakeTheSwapsCaptures(ctx, fiber, takedownFrom);
            if (!replaced)
            {
                try
                {
                    PassOnTheCaughtError(fiber, caught);
                }
                catch (BoundaryCaughtSignal above)
                {
                    above.Carry(caught);
                    if (captured != null) above.Carry(captured);
                    throw;
                }
            }
            CaptureAgain(fiber, captured);
            CaptureWhatItCarries(caught);
        }

        internal static void PassOnTheCaughtError(ComponentFiber boundary, BoundaryCaughtSignal caught)
        {
            DropTheSwapsErrors(boundary);
            // A fallback that could not be created is what the boundary above is handed, as React hands it the error of
            // the fallback's render rather than the one the fallback was for.
            var error = TakeFallbackReconcileFailure(boundary) ?? caught.Error;
            ComponentBoundarySearch.PropagateException(boundary, caught.Thrower, error, isRenderError: true);
        }

        private static VNode? TryInvokeFactory(ComponentFiber fiber, Exception originalException, ErrorInfo info)
        {
            try
            {
                return fiber.FallbackFactory?.Invoke(originalException, info);
            }
            catch (FiberSuspendSignal)
            {
                // Not a fallback failure: the factory suspended on a pending async resource and must reach
                // a real Suspense boundary via the ordinary ambient path, the same as any other render.
                throw;
            }
            catch (Exception fallbackEx)
            {
                FiberLogger.LogError("ErrorBoundary",
                    "FiberRenderer: RenderFallback factory threw an exception. The original exception is preserved.");
                FiberLogger.LogException("ErrorBoundary", fallbackEx);
                return null;
            }
        }

        // Attempts to display a fallback UI via this fiber's own RenderFallback; returns true on success.
        // Delegation to a parent boundary is performed by the caller (ComponentBoundarySearch.PropagateException)
        // by walking the Fiber tree. Opt-in contract: only a fiber with IsErrorBoundary=true is eligible
        // to catch — every other candidate returns false immediately, even if reached via some other path.
        // fiber: Candidate Error Boundary fiber.
        // exception: Exception thrown by a descendant render that should be caught.
        // True when the fallback was rendered successfully and the exception is consumed; false to continue propagation.
        public static bool TryCatch(
            ComponentFiber fiber, ComponentFiber? throwingFiber, Exception exception, bool isRenderError)
        {
            if (!fiber.CatchesErrors || fiber.Reconciler == null) return false;
            if (fiber.IsMountRoot && fiber.IsDisposed)
            {
                // MountedTree.Dispose is unmounting the tree, and no catch follows to deliver a report. It reports
                // what was thrown once every cleanup of the unmount has run (ReportErrorsDuringDisposal).
                fiber.Reconciler.Context.ErrorsDuringRootDisposal.Add((exception, InfoFor(fiber, throwingFiber)));
                return true;
            }
            if (fiber.IsShowingFallback)
            {
                // An error a render of the fallback's own content raises declines here, as React's boundary passes
                // over an error its own retry raises. Recorded so the call showing the fallback reports failure
                // for the error it was handling, though the reconcile it runs inside returns normally.
                if (isRenderError && !fiber.IsMountRoot)
                {
                    fiber.FallbackContentFailed = true;
                    return false;
                }
                TakeDuringTheSwap(fiber, throwingFiber, exception);
                return true;
            }
            // Until a fallback commits, its render is still the one that caught, a retry after a suspend or the first one
            // for an error a commit captured, so what its content throws passes over this boundary as at the catch.
            if (isRenderError && !fiber.IsMountRoot && fiber.CatchUnreported && fiber.CaughtError != null)
            {
                HandTheTakedownAbove(fiber);
                return false;
            }
            if (isRenderError && fiber.CatchesInTheWalk) return CatchInTheWalk(fiber, throwingFiber, exception);
            if (FiberExecutionContext.IsSet) return SwapInTheFallback(fiber, throwingFiber, exception, isRenderError);
            // A failure delivered with no entry on the stack (a UseFrame callback's, say) opens one, since the swap
            // renders and commits. The passive flush the entry starts with can unmount the boundary, which then
            // catches nothing.
            return FiberExecutionContext.Enter(fiber.Reconciler.Context.BatchScheduler,
                (Fiber: fiber, Thrower: throwingFiber, Error: exception, IsRenderError: isRenderError),
                static failure => failure.Fiber.Reconciler != null
                    && SwapInTheFallback(failure.Fiber, failure.Thrower, failure.Error, failure.IsRenderError));
        }

        private static bool SwapInTheFallback(
            ComponentFiber fiber, ComponentFiber? throwingFiber, Exception exception, bool isRenderError)
        {
            var ctx = fiber.Reconciler!.Context;
            ctx.Pass.Journal.RecordCatch(fiber);
            // Taken before the fallback is shown, which detaches what the failed output created, so that the
            // completions the fallback's own render queues stay out of it as well.
            var failedCompletions = ctx.CompletionsBelow(fiber);
            var takedownFrom = CapturesSoFar(ctx);
            var pushedOnto = FiberRenderer.PushFiber(fiber);
            fiber.IsShowingFallback = true;
            fiber.FallbackContentFailed = false;
            bool result;
            var reportOwed = false;
            ErrorInfo? info;
            try
            {
                result = TryShowFallback(fiber, throwingFiber, exception, out info);
            }
            catch (BoundaryCaughtSignal above)
            {
                HandTheSwapsCapturesTo(above, ctx, fiber, takedownFrom);
                throw;
            }
            catch (FiberSuspendSignal) when (ctx.SuspensePrimaryDepth == 0)
            {
                // The swap has taken the failed rows down, and the throwing fiber with them, so the pass it started
                // has no fiber left to retry. The boundary holds the error and renders its fallback again when the
                // read resolves (OutputOf), and reports the catch from the render whose fallback then reconciles
                // (ReportCarriedCatch), as React reports it from the commit that shows it.
                fiber.CaughtError = (exception, InfoFor(fiber, throwingFiber));
                fiber.CatchUnreported = true;
                ctx.Pass.Journal.RecordSuspendedCatch(fiber);
                // MUTANT_SURVIVES(equivalent, line removed): result is true when this catch ends, so the if (result) block below drops the same entries; nothing on the way there reads PendingCompletions, and SuspendPassOwner queues the renders it asks for rather than running them.
                ctx.DropCompletions(failedCompletions);
                CaptureWhatTheSwapTookAgain(fiber);
                FiberRenderer.SuspendPassOwner(fiber, FiberWorkLoop.IsRenderingTransitionLane);
                if (ctx.SharedReconcileDepth > ctx.RangeBracketDepth) fiber.Reconciler?.SetAborted();
                info = null;
                result = true;
                reportOwed = true;
            }
            finally
            {
                fiber.IsShowingFallback = false;
                FiberRenderer.PopFiber(pushedOnto);
            }
            if (result)
            {
                // React runs nothing for work that never committed.
                ctx.DropCompletions(failedCompletions);
                // Only a pass on the stack has sibling work left for the abort to stop. Set outside one, the flag
                // outlives the catch, and a pass starting while it is still set discards its whole reconcile —
                // CommitPhaseCatchAbortLeakTests holds that. A VirtualList range's bracket adds a depth that is no pass
                // here (ReconcilerContext.RangeBracketDepth).
                if (ctx.SharedReconcileDepth > ctx.RangeBracketDepth) fiber.Reconciler!.SetAborted();
                if (reportOwed) return true;
                RecordCatch(ctx, fiber, exception, info!);
                FiberEffects.CommitStrandedLayoutWork(ctx);
                return true;
            }
            // Taken off the boundary ahead of the propagation below, whose replacement of it drops what it holds
            // (CommitErrors.DropUnmounted).
            var captured = TakeTheSwapsCaptures(ctx, fiber, takedownFrom);
            var failure = TakeFallbackReconcileFailure(fiber);
            if (failure == null)
            {
                CaptureAgain(fiber, captured);
                return false;
            }
            try
            {
                ComponentBoundarySearch.PropagateException(fiber, throwingFiber, failure, isRenderError);
            }
            catch (BoundaryCaughtSignal above)
            {
                if (captured != null) above.Carry(captured);
                throw;
            }
            CaptureAgain(fiber, captured);
            // MUTANT_SURVIVES(unreachable, literal): this boundary is disposed by the time PropagateException returns here.
            // A boundary above that takes the failure without throwing has taken down its rows, this one among them, to
            // show its fallback, so PropagateFrom returns at its IsDisposed check whatever this returns. Two catches hold
            // the error instead, and neither holds one from below a boundary still standing: a root being disposed holds
            // errors only from fibers its disposal has marked deleted, and a boundary in its own swap only from the rows
            // it is deleting, since the refs and effects of the content it mounts wait until the swap is over.
            return true;
        }

        // Where a takedown starts among what is captured: the sequence the next capture the boundaries take is given
        // (CommitErrors.Take), and how many a wave holds (ReconcilePass.HeldCaptures).
        internal static (long Sequence, int Held) CapturesSoFar(ReconcilerContext ctx)
            => (ctx.NextCaptureSequence, ctx.Pass.HeldCaptures.Count);

        // What the boundary took while showing its fallback (TakeDuringTheSwap), then what was captured on it since from,
        // held by a wave or taken (CommitErrors.Capture). A swap no wave owns applies its takedown before the fallback
        // renders, and a deletion that cannot wait for the writes to apply runs where it is decided, so what either
        // throws reaches the boundary before the fallback has failed (CaptureAgain owns why it is taken back).
        private static List<(Exception Error, ErrorInfo Info)>? TakeTheSwapsCaptures(
            ReconcilerContext ctx, ComponentFiber boundary, (long Sequence, int Held) from)
        {
            var taken = TakeWhatItTookDuringTheSwap(ctx, boundary);
            var held = ctx.Pass.HeldCaptures;
            for (var i = from.Held; i < held.Count;)
            {
                if (!ReferenceEquals(held[i].Boundary, boundary))
                {
                    i++;
                    continue;
                }
                (taken ??= new()).Add((held[i].Error, held[i].Info));
                held.RemoveAt(i);
            }
            var captures = boundary.PendingCaptures;
            if (captures == null) return taken;
            for (var i = 0; i < captures.Count;)
            {
                if (captures[i].Sequence < from.Sequence)
                {
                    i++;
                    continue;
                }
                (taken ??= new()).Add((captures[i].Error, captures[i].Info));
                captures.RemoveAt(i);
            }
            return taken;
        }

        private static List<(Exception Error, ErrorInfo Info)>? TakeWhatItTookDuringTheSwap(
            ReconcilerContext ctx, ComponentFiber boundary)
        {
            List<(Exception Error, ErrorInfo Info)>? taken = null;
            var during = ctx.ErrorsDuringFallbackSwap;
            for (var i = 0; i < during.Count;)
            {
                if (!ReferenceEquals(during[i].Boundary, boundary))
                {
                    i++;
                    continue;
                }
                (taken ??= new()).Add((during[i].Error, during[i].Info));
                during.RemoveAt(i);
            }
            return taken;
        }

        // A catch whose fallback suspended where no Suspense primary is open is held, as SwapInTheFallback's own suspend
        // holds one, rather than left for a retry that renders the children again to make again: an error that does not
        // recur there, as one that swapped a boundary below during the walk need not, would never be caught. React retries
        // the update that made the catch instead. What the swaps took waits with the held catch.
        internal static void HoldTheCatch(ComponentFiber boundary, BoundaryCaughtSignal caught)
        {
            var journal = boundary.Reconciler!.Context.Pass.Journal;
            journal.RecordCatch(boundary);
            boundary.CaughtError = (caught.Error, caught.Info);
            boundary.CatchUnreported = true;
            journal.RecordSuspendedCatch(boundary);
            CaptureWhatTheSwapTookAgain(boundary);
            CaptureWhatItCarries(caught);
        }

        // What a swap whose fallback suspended took while showing it (TakeDuringTheSwap) is captured again from the
        // boundary, so that it waits behind the held catch (TakeCaptures) rather than going out as a report of its own
        // beside the catch's (RecordCatch): a primary discarded after the reveal reads a second report of the boundary as
        // a catch of its own and forgets the held one (GeneralPathReconciler.ForgetCatchesOfTheDiscardedPrimary).
        private static void CaptureWhatTheSwapTookAgain(ComponentFiber boundary)
            => CaptureAgain(boundary, TakeWhatItTookDuringTheSwap(boundary.Reconciler!.Context, boundary));

        // Where a swap failed, React never commits it: the commit that deletes these rows is that of whichever boundary
        // replaces this one, and it captures what they throw from their nearest mounted ancestor. So what the swap
        // captured is captured again from the boundary, which the search passes over where it was replaced, and which
        // takes it again where it stands. Each keeps the component stack it was first captured with.
        private static void CaptureAgain(ComponentFiber boundary, List<(Exception Error, ErrorInfo Info)>? captured)
        {
            if (captured == null) return;
            foreach (var (error, info) in captured) ComponentBoundarySearch.CaptureAt(boundary, boundary, error, info);
        }

        // A catch above that unwinds a swap before it has failed replaces the swapping boundary with its own fallback,
        // so what the swap captured goes with the signal and is captured again from the boundary that caught, once it
        // has handled the signal (CaptureWhatItCarries), as CaptureAgain does after a failure. From the swapping
        // boundary it would not reach the one that caught: a walk that catches leaves the old fibers of the failed
        // output standing until its own deletion, which drops what they hold (CommitErrors.DropUnmounted).
        internal static void HandTheSwapsCapturesTo(
            BoundaryCaughtSignal above, ReconcilerContext ctx, ComponentFiber boundary, (long Sequence, int Held) from)
        {
            var captured = TakeTheSwapsCaptures(ctx, boundary, from);
            if (captured != null) above.Carry(captured);
        }

        internal static void CaptureWhatItCarries(BoundaryCaughtSignal caught)
        {
            var carried = caught.Carried;
            if (carried == null) return;
            caught.Carried = null;
            CaptureAgain(caught.Boundary, carried);
        }

        private static Exception? TakeFallbackReconcileFailure(ComponentFiber boundary)
        {
            var failure = boundary.FallbackReconcileFailure;
            boundary.FallbackReconcileFailure = null;
            return failure;
        }

        // What waits on a boundary whose fallback never commits is what taking its children down threw, which React,
        // deleting those children with the boundary, captures from above it. The error it caught goes with it.
        private static void HandTheTakedownAbove(ComponentFiber boundary)
        {
            var taken = TakeTheSwapsCaptures(boundary.Reconciler!.Context, boundary, (0, 0));
            if (taken == null) return;
            foreach (var (error, info) in taken)
            {
                ComponentBoundarySearch.CaptureAt(boundary.Parent, boundary.Parent, error, info);
            }
        }

        // An error that is not a render of the fallback's content — a cleanup or a ref of what the swap removes or
        // mounts — is the boundary's own to catch: it is the nearest mounted ancestor of that work, where React's
        // captureCommitPhaseError starts. It is caught after the error the swap is for (RecordCatch), as React
        // reports that one from the layout phase of the swap's commit and this one from a later commit.
        private static void TakeDuringTheSwap(ComponentFiber boundary, ComponentFiber? throwingFiber, Exception exception)
        {
            var info = InfoFor(boundary, throwingFiber);
            boundary.Reconciler!.Context.ErrorsDuringFallbackSwap.Add((boundary, exception, info));
        }

        // A swap that failed leaves nothing to catch with, so what it took goes with it. The root cannot be replaced,
        // and reports what it took at once.
        private static void DropTheSwapsErrors(ComponentFiber boundary)
        {
            var ctx = boundary.Reconciler?.Context;
            if (ctx == null) return;
            var taken = ctx.ErrorsDuringFallbackSwap;
            for (var i = 0; i < taken.Count; i++)
            {
                if (boundary.IsMountRoot && ReferenceEquals(taken[i].Boundary, boundary))
                {
                    ReportUncaughtError(ctx, taken[i].Error, taken[i].Info);
                }
            }
            taken.RemoveAll(entry => ReferenceEquals(entry.Boundary, boundary));
        }

        // Leaves the fallback to the frame expanding or reconciling the boundary's output that is on the stack,
        // which renders the fallback in place of the failed children and reports the catch once the fallback has
        // rendered; the rest of the pass goes on. Returns false only where no fallback was produced, so propagation
        // continues.
        private static bool CatchInTheWalk(ComponentFiber fiber, ComponentFiber? throwingFiber, Exception exception)
        {
            var fallback = RenderFallback(fiber, throwingFiber, exception, out var info);
            if (fallback == null) return false;
            throw new BoundaryCaughtSignal(fiber, new[] { fallback }, throwingFiber, exception, info!);
        }

        private static void QueueCatch(ReconcilerContext ctx, ComponentFiber fiber, Exception exception, ErrorInfo info)
        {
            fiber.CaughtError = (exception, info);
            fiber.CatchReportedFromCarry = false;
            ctx.PendingCaughtErrorReports.Add((fiber, exception, info, ctx.NextCaughtErrorSequence++));
        }

        internal static void RecordCatch(ReconcilerContext ctx, ComponentFiber fiber, Exception exception, ErrorInfo info)
        {
            QueueCatch(ctx, fiber, exception, info);
            var taken = ctx.ErrorsDuringFallbackSwap;
            var tookAny = false;
            for (var i = 0; i < taken.Count; i++)
            {
                if (!ReferenceEquals(taken[i].Boundary, fiber)) continue;
                QueueCatch(ctx, fiber, taken[i].Error, taken[i].Info);
                tookAny = true;
            }
            if (!tookAny) return;
            taken.RemoveAll(entry => ReferenceEquals(entry.Boundary, fiber));
            // Its fallback renders again with the newest error, as React's getDerivedStateFromError takes it.
            if (fiber.IsMountRoot) return;
            fiber.RemountsFallback = true;
            FiberWorkLoop.RequestRenderFromHook(fiber);
        }

        // A boundary that has caught renders its fallback from then on, as React's does until it remounts: a
        // re-render does not bring its children back, and changing its key is what does. Its body still runs, so
        // its hooks keep their order and the factory it registers is the current one, which is handed the error
        // it caught. The body's output is discarded as an aborted render's is. A factory that gives no fallback,
        // by returning null or throwing, passes the error it was handed to the boundaries above, as it does at
        // the catch: that error is thrown from this boundary's own render.
        internal static VNode?[] OutputOf(ComponentFiber fiber, VNode?[] bodyOutput)
        {
            // After the body, which reads what the boundary held before this render as the library's prevState.
            TakeQueuedReset(fiber);
            TakeCaptures(fiber);
            if (fiber.CaughtError is not var (error, info)) return bodyOutput;
            var fallback = TryInvokeFactory(fiber, error, info);
            if (fallback == null) ExceptionDispatchInfo.Capture(error).Throw();
            return new[] { fallback! };
        }

        // The errors a commit captured below the boundary (CommitErrors.Capture), caught here as a catch is, each
        // reported in capture order; the newest is the one its fallback is handed, as React's getDerivedStateFromError
        // takes each and keeps the last. A render that a commit's own user code starts leaves them for the render
        // the commit's end asks for (FiberEffects.FlushCaptures).
        private static void TakeCaptures(ComponentFiber fiber)
        {
            var captures = fiber.PendingCaptures;
            if (captures == null || captures.Count == 0) return;
            var ctx = fiber.Reconciler!.Context;
            if (ctx.InCommitPhase) return;
            // A fallback that has not committed leaves its catch unreported, and an error captured meanwhile waits for the
            // commit that shows it, as React raises the capture in that commit. ReportCarriedCatch asks for the render that
            // takes it.
            if (fiber.CatchUnreported) return;
            var taken = captures.ToArray();
            ctx.DropCapturesOf(fiber);
            // Reported by the render that reconciles the fallback without suspending (ReportCarriedCatch), as React
            // calls the update's callback from the commit that shows the fallback, which a fallback that suspends
            // does not reach.
            for (var i = 0; i < taken.Length - 1; i++)
            {
                (fiber.CarriedEarlierCaptures ??= new()).Add((taken[i].Error, taken[i].Info));
            }
            var last = taken[taken.Length - 1];
            fiber.CaughtError = (last.Error, last.Info);
            fiber.CatchUnreported = true;
            fiber.RemountsFallback = true;
        }

        // The catch OutputOf's fallback was rendered for, where the fallback it suspended in at the catch has now been
        // reconciled without suspending again: the report belongs to the commit that shows it.
        internal static void ReportCarriedCatch(ComponentFiber fiber)
        {
            if (!fiber.CatchUnreported || fiber.CaughtError is not var (error, info)) return;
            fiber.CatchUnreported = false;
            var earlier = fiber.CarriedEarlierCaptures;
            fiber.CarriedEarlierCaptures = null;
            if (earlier != null)
            {
                foreach (var capture in earlier) QueueCatch(fiber.Reconciler!.Context, fiber, capture.Error, capture.Info);
            }
            var ctx = fiber.Reconciler!.Context;
            RecordCatch(ctx, fiber, error, info);
            fiber.CatchReportedFromCarry = true;
            // What a commit captured while the fallback was suspended was left for this commit (TakeCaptures), whose render
            // is asked for as a capture asks for its own.
            if (fiber.PendingCaptures is { Count: > 0 })
            {
                FiberWorkLoop.ScheduleRerender(fiber, FiberUpdatePriority.Urgent);
                ctx.BatchScheduler.OweSyncLane();
            }
        }

        // react-error-boundary's setState(initialState), which follows its onReset: queued as a state update is,
        // on the lane a setter called here would take, and taken by the boundary's next render on that lane
        // (TakeQueuedReset). Until then the boundary still holds what it caught, so a second reset in the same
        // handler calls onReset again, as the library's does on reading this.state.error again.
        internal static void QueueReset(ComponentFiber boundary)
        {
            if (!FiberWorkLoop.IsInTransitionScope) boundary.QueuedReset = QueuedErrorBoundaryReset.AnyLane;
            else if (boundary.QueuedReset == QueuedErrorBoundaryReset.None) boundary.QueuedReset = QueuedErrorBoundaryReset.TransitionLane;
            FiberWorkLoop.RequestRenderFromHook(boundary);
        }

        // A render off the Transition lane leaves a reset queued on it for that lane, and asks for the lane again,
        // as Hooks.ThrowPendingError leaves a transition's error.
        private static void TakeQueuedReset(ComponentFiber fiber)
        {
            switch (fiber.QueuedReset)
            {
                case QueuedErrorBoundaryReset.None:
                    return;
                case QueuedErrorBoundaryReset.TransitionLane when !FiberWorkLoop.IsRenderingTransitionLane:
                    FiberWorkLoop.RequestTransitionRerender(fiber);
                    return;
            }
            fiber.QueuedReset = QueuedErrorBoundaryReset.None;
            // What was captured while the fallback had not committed is the error of the swap's own deletion, a commit that
            // React never made, so the reset shows the children rather than a fallback for it. What the swap took while
            // showing the fallback (TakeDuringTheSwap) goes too, or it would be reported behind the boundary's next catch.
            var context = fiber.Reconciler?.Context;
            if (fiber.CatchUnreported && context != null)
            {
                context.DropCapturesOf(fiber);
                TakeWhatItTookDuringTheSwap(context, fiber);
            }
            fiber.CaughtError = null;
            // The children mount afresh, as React's do after a reset: what a Suspense among them kept offscreen,
            // and the fallback recorded for it against this fiber, are not carried into the reset render.
            if (context == null) return;
            context.ComponentRegistry.DisposeOffscreenInlineChildren(fiber);
            context.ComponentRegistry.DisposeHeldFallback(fiber);
            context.PruneSuspenseBoundaryState(fiber);
        }

        // A throw out of the handler would escape the commit delivering the report.
        internal static void ReportCaughtError(ReconcilerContext ctx, ComponentFiber boundary, Exception exception, ErrorInfo info)
        {
            if (boundary.IsMountRoot)
            {
                ReportUncaughtError(ctx, exception, info);
                return;
            }
            try
            {
                ctx.OnCaughtError(exception, info);
            }
            catch (Exception handlerException)
            {
                Debug.LogException(handlerException);
            }
        }

        internal static void ReportErrorsDuringDisposal(ReconcilerContext ctx)
        {
            var thrown = ctx.ErrorsDuringRootDisposal;
            for (var i = 0; i < thrown.Count; i++)
            {
                ReportUncaughtError(ctx, thrown[i].Error, thrown[i].Info);
            }
            thrown.Clear();
        }

        internal static void ReportUncaughtError(ReconcilerContext ctx, Exception exception, ErrorInfo info)
        {
            try
            {
                ctx.OnUncaughtError(exception, info);
            }
            catch (Exception handlerException)
            {
                Debug.LogException(handlerException);
            }
        }
    }

    internal enum QueuedErrorBoundaryReset
    {
        None,
        AnyLane,
        TransitionLane,
    }

    // Unwinds from FiberErrorBoundary.TryCatch to the frame of the boundary it names that set CatchesInTheWalk.
    internal sealed class BoundaryCaughtSignal : Exception
    {
        internal BoundaryCaughtSignal(
            ComponentFiber boundary, VNode?[] fallbackTree, ComponentFiber? thrower, Exception error, ErrorInfo info)
        {
            Boundary = boundary;
            FallbackTree = fallbackTree;
            Thrower = thrower;
            Error = error;
            Info = info;
        }

        internal ComponentFiber Boundary { get; }

        internal VNode?[] FallbackTree { get; }

        internal ComponentFiber? Thrower { get; }

        internal Exception Error { get; }

        internal ErrorInfo Info { get; }

        // What the swaps this signal unwound had captured (FiberErrorBoundary.HandTheSwapsCapturesTo).
        internal List<(Exception Error, ErrorInfo Info)>? Carried { get; set; }

        internal void Carry(List<(Exception Error, ErrorInfo Info)> captured) => (Carried ??= new()).AddRange(captured);

        // What a signal for a boundary below this one carried, which this one's catch has unwound.
        internal void Carry(BoundaryCaughtSignal below)
        {
            if (below.Carried == null) return;
            (Carried ??= new()).AddRange(below.Carried);
            below.Carried = null;
        }
    }

    internal sealed class CaughtErrorReport : Exception
    {
        internal CaughtErrorReport(string message, Exception caught) : base(message, caught)
        {
        }
    }
}
