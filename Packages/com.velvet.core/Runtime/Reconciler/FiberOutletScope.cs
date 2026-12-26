#nullable enable

namespace Velvet
{
    // The route scope an Outlet holds, and where it is kept: on the Outlet's own ComponentFiber, in
    // ReconcilerContext.OutletScopes. The entry pairs the scope with the identity of the route element it
    // was built for, which is what decides a route change here.
    internal static class FiberOutletScope
    {
        internal readonly struct Entry
        {
            internal object RouteIdentity { get; init; }
            internal System.IDisposable Scope { get; init; }
        }

        // Called from the Outlet's render for the route it is about to render. Reaching a route the held
        // scope was not built for is what replaces it. What the scope is, and what builds it, is the caller's;
        // the state is handed to the builder rather than captured by a closure the render would allocate.
        internal static void SyncRenderingOutletScope<TState>(TState state, object routeIdentity,
            System.Func<TState, System.IDisposable?> createScope)
        {
            var fiber = FiberAmbientStack.Current;
            var ctx = fiber?.Reconciler?.Context;
            // MUTANT_SURVIVES(unreachable): a fiber whose render reaches this cannot carry a null ctx.
            // FiberRenderer sets fiber.Reconciler at mount and clears it at unmount, and
            // Reconciler.Context is a readonly field every constructor fills.
            if (fiber == null || ctx == null)
            {
                return;
            }

            if (ctx.OutletScopes.TryGetValue(fiber, out var held))
            {
                if (Equals(held.RouteIdentity, routeIdentity))
                {
                    return;
                }
                ReleaseWithTheRender(ctx, fiber, held);
            }

            var scope = CreateOutletScope(ctx, state, createScope);
            if (scope == null) return;
            ctx.OutletScopes[fiber] = new Entry { RouteIdentity = routeIdentity, Scope = scope };
            ctx.Pass.Journal.RecordBodyWrite(kept: null, givenUp: () =>
            {
                if (ctx.OutletScopes.TryGetValue(fiber, out var made) && ReferenceEquals(made.Scope, scope))
                {
                    Release(ctx, fiber, made);
                }
            });
        }

        // Called from the Outlet's render when it resolves no route: the scope goes with the route it was
        // built for, matching the disposal a route change makes.
        internal static void ReleaseRenderingOutletScope()
        {
            var fiber = FiberAmbientStack.Current;
            var ctx = fiber?.Reconciler?.Context;
            if (ctx != null && ctx.OutletScopes.TryGetValue(fiber!, out var held))
            {
                ReleaseWithTheRender(ctx, fiber!, held);
            }
        }

        // The route on screen keeps its scope until the render that leaves it is committed.
        private static void ReleaseWithTheRender(ReconcilerContext ctx, ComponentFiber fiber, Entry held)
        {
            var recorded = ctx.Pass.Journal.RecordBodyWrite(
                kept: () => Dispose(held),
                givenUp: () =>
                {
                    if (fiber.IsDisposed) Dispose(held);
                    else ctx.OutletScopes[fiber] = held;
                });
            if (recorded) ctx.OutletScopes.Remove(fiber);
            else Release(ctx, fiber, held);
        }

        // Called from FiberRenderer.Unmount, beside the fiber's other held resources.
        internal static void Release(ComponentFiber fiber)
        {
            var ctx = fiber.Reconciler?.Context;
            if (ctx != null && ctx.OutletScopes.TryGetValue(fiber, out var held))
            {
                Release(ctx, fiber, held);
            }
        }

        private static void Release(ReconcilerContext ctx, ComponentFiber fiber, Entry held)
        {
            ctx.OutletScopes.Remove(fiber);
            Dispose(held);
        }

        // Dropped and logged where CreateOutletScope below propagates: the application decides what a
        // scope-less route does, and has no decision left to make about a scope it has finished with --
        // which is what every path into here hands it: a route replaced, a route resolved away, and an
        // Outlet unmounting.
        private static void Dispose(Entry held)
        {
            try
            {
                held.Scope.Dispose();
            }
            catch (System.Exception exception)
            {
                FiberLogger.LogException("FiberOutletScope", exception);
            }
        }

        // The scope is the route's, not the render's: a factory that throws leaves the route to render
        // without one rather than taking the reconcile with it. Contained rather than swallowed -- the Outlet's
        // render reads the factory, so a boundary reaches the failure as it reaches a render error, and an
        // application that wants a scope-less route refused still gets to refuse it. A drop-and-log -- what
        // Release above does with the departing scope's Dispose -- would have decided that for it.
        private static System.IDisposable? CreateOutletScope<TState>(ReconcilerContext ctx, TState state,
            System.Func<TState, System.IDisposable?> createScope)
        {
            try
            {
                return createScope(state);
            }
            catch (System.Exception exception)
            {
                ComponentBoundarySearch.PropagateFromOwner(ctx.FiberStack.Current, exception, isRenderError: true);
                return null;
            }
        }
    }
}
