using System;

namespace Velvet
{
    internal static class HookSetterFactory
    {
        // The caller must invoke each Create* exactly once when the slot is created and cache the resulting
        // delegate. Calling it on every render would keep producing unnecessary closures.
        internal static Action<T> CreateStateSetter<T>(HookStateSlot<T> slot, ComponentFiber fiber)
            => newValue => Dispatch(slot, fiber, new StateAction<T>(newValue, null));

        internal static Action<Func<T, T>> CreateStateUpdater<T>(HookStateSlot<T> slot, ComponentFiber fiber)
        {
            return updater =>
            {
                if (fiber.IsDisposed) return;
                if (updater == null) throw new ArgumentNullException(nameof(updater));
                Dispatch(slot, fiber, new StateAction<T>(default!, updater));
            };
        }

        internal static Action<TAction> CreateReducerDispatch<TState, TAction>(
            ReducerSlot<TState, TAction> slot, ComponentFiber fiber)
            => action => Dispatch(slot, fiber, action);

        private static void Dispatch<TState, TAction>(
            HookUpdateQueueSlot<TState, TAction> slot, ComponentFiber fiber, TAction action)
        {
            if (fiber.IsDisposed) return;
            if (slot.Enqueue(action, FiberWorkLoop.HookUpdateLane(fiber)))
            {
                // After the enqueue, as React's dispatchSetState enqueues the update before scheduling the root. Not
                // for a passive effect's update, which React's limit only warns of, nor a render-phase update of the
                // component rendering, which React does not schedule.
                var context = fiber.Reconciler?.Context;
                if (context is { PassiveDrainDepth: 0 }
                    && !(fiber.IsInRenderPhase && ReferenceEquals(FiberAmbientStack.Current, fiber)))
                {
                    context.BatchScheduler.ThrowIfNestedUpdateLimitPassed();
                }
                FiberWorkLoop.RequestRenderFromHook(fiber);
            }
        }
    }
}
