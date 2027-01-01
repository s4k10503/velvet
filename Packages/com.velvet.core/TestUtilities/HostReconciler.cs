#nullable enable
using System;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>A <see cref="Reconciler"/> on a <see cref="UIToolkitHost"/>, without the root <c>V.Mount</c> makes.</summary>
    internal static class HostReconciler
    {
        internal static Reconciler Create()
        {
            var context = new ReconcilerContext();
            return new Reconciler(context, callbacks => new UIToolkitHost((Reconciler)callbacks, context));
        }

        internal static ReconcilerContext HostContext(this Reconciler reconciler) => (ReconcilerContext)reconciler.Context;

        /// <summary>
        /// Renders <paramref name="fiber"/> into <paramref name="mountPoint"/>, in <paramref name="sharedContext"/> or its
        /// parent's context where there is one. The handlers and the clock are read only where this mount makes the context.
        /// </summary>
        internal static void Mount(
            ComponentFiber fiber, VisualElement mountPoint, RuntimeContext? sharedContext = null,
            Action<Exception, ErrorInfo>? onCaughtError = null, MotionClock? motionClock = null,
            Action<Exception, ErrorInfo>? onUncaughtError = null)
        {
            if ((sharedContext ?? fiber.Parent?.Reconciler?.Context) is { } enclosing)
            {
                FiberRenderer.SetupMount(fiber, mountPoint.AsInstance(), enclosing);
            }
            else
            {
                var context = new ReconcilerContext();
                FiberRenderer.SetupRoot(fiber, context,
                    callbacks => new UIToolkitHost((Reconciler)callbacks, context, mountPoint, motionClock),
                    onCaughtError, onUncaughtError);
            }
            FiberRenderer.RenderMounted(fiber);
        }
    }
}
