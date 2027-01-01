#nullable enable
using System;

namespace Velvet
{
    internal sealed class RouteBlockerSlot : HookBlockerSlot
    {
        public ComponentFiber Fiber { get; init; } = null!;
        public IDisposable? Registration { get; set; }
        // The router the registration is held against: a render under a different router registers anew
        // whatever the deps say.
        public Router? LastRouter { get; set; }
        public Router? NextRouter { get; set; }
        // The predicate the settle hands the registration; null when the committed one stands.
        public Func<BlockerFunctionArgs, bool>? NextPredicate { get; set; }
        private Func<BlockerFunctionArgs, bool> _predicate = null!;
        public RouteBlockerState State { get; init; } = null!;
        public override HookEffectSlot Registering { get; }

        public RouteBlockerSlot() => Registering = new HookEffectSlot { EffectFactory = Register };

        public override void Commit()
        {
            if (!ReferenceEquals(LastRouter, NextRouter)) Unregister();
            LastRouter = NextRouter;
            if (NextPredicate != null)
            {
                _predicate = NextPredicate;
                NextPredicate = null;
                // Swapped in place rather than re-registered: the router consults the Blocker registered last, and a
                // re-registration would move this one to the end.
                if (Registration != null) RouteBlockerManager.UpdatePredicate(Registration, _predicate);
            }
            // One a V.Activity hides, or is about to show, registers where the show runs Registering.
            if (Registration == null && !Fiber.PassiveEffectsHidden && !HiddenActivities.Hide(Fiber)) Register();
        }

        private Action? Register()
        {
            Registration ??= LastRouter!.RouteBlockerManager.Register(_predicate, State);
            return Registering.Cleanup = Unregister;
        }

        private void Unregister()
        {
            Registration?.Dispose();
            Registration = null;
        }

        public override void Dispose()
        {
            // Detached first: the disposal returns the state to Idle, and a fiber being torn down has no render
            // left to run for it.
            State.StateChanged = null;
            Unregister();
        }
    }
}
