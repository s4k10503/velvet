#nullable enable

namespace Velvet
{
    // The context of a root UIToolkitHost renders, with what that host keeps for it.
    internal sealed class ReconcilerContext : RuntimeContext
    {
        internal UIToolkitHostContext Host { get; }

        public ReconcilerContext()
        {
            Host = new UIToolkitHostContext(this);
            Host.Enroll(ElementTables);
        }
    }
}
