using System;
using UnityEngine.UIElements;

namespace Velvet.TestUtilities
{
    /// <summary>
    /// A <c>refCallback:</c> for a case that needs a render pass aborted: its cleanup hands an error to the boundary
    /// on the walk's own stack. A cleanup that throws does not abort one, its error being queued for the commit.
    /// </summary>
    internal static class AbortingRef
    {
        public static Func<VisualElement, Action> Raising(string message)
            => Raising(() => new InvalidOperationException(message));

        public static Func<VisualElement, Action> Raising(Func<Exception> error)
            => _ =>
            {
                // A ref setup runs with the component that rendered the element on this stack.
                var owner = FiberAmbientStack.Current;
                return () => ComponentBoundarySearch.PropagateFromOwner(owner, error());
            };
    }
}
