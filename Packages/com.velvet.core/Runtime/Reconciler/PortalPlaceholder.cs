#nullable enable
using UnityEngine.UIElements;

namespace Velvet
{
    // What a Portal or a WorldSpace leaves where it is written, which holds a slot there. React has no element there, so a
    // type of its own tells it from the rows a placement goes ahead of (PortalRowOrder).
    internal sealed class PortalPlaceholder : VisualElement
    {
    }
}
