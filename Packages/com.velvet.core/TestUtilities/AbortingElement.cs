using System;

namespace Velvet.TestUtilities
{
    /// <summary>
    /// An element for a case that needs a render pass aborted: creating it hands an error to the boundary on the walk's
    /// own stack. An <c>onCreated</c> that throws does not abort the pass where the walk that creates the element is
    /// expanding the boundary, which catches it there.
    /// </summary>
    internal static class AbortingElement
    {
        public static VNode Raising(string message)
            => V.ScrollView(key: "aborting", onCreated: element => ComponentBoundarySearch.PropagateFromOwner(
                (ComponentFiber)element.userData, new InvalidOperationException(message)));
    }
}
