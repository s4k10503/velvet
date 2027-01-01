using System;

namespace Velvet.TestUtilities.Rendering
{
    /// <summary>
    /// The child lists of one <see cref="TestHost"/>. Each row put in or taken out is a <c>host:</c> entry of its log.
    /// </summary>
    internal sealed class TestRows : HostRows
    {
        private readonly EventLog _log;

        internal TestRows(EventLog log) => _log = log;

        internal override int Count(HostInstance container) => Unwrap(container).Rows.Count;

        internal override HostInstance At(HostInstance container, int index) => new(Unwrap(container).Rows[index]);

        internal override HostInstance ParentOf(HostInstance instance) => new(Unwrap(instance).Parent);

        internal override bool IsAttached(HostInstance instance) => Unwrap(instance).IsAttached;

        internal override bool IsPortalPlace(HostInstance instance) => Unwrap(instance).IsAnchor;

        internal override ComponentFiber? OwnerOf(HostInstance instance) => Unwrap(instance).Owner;

        internal override void Insert(HostInstance parent, int index, HostInstance child, bool own = false)
        {
            var (into, row) = (Unwrap(parent), Unwrap(child));
            Detach(child);
            var atTheEnd = index >= into.Rows.Count;
            into.Rows.Insert(Math.Min(index, into.Rows.Count), row);
            row.Parent = into;
            Record(atTheEnd ? "append" : "insert", row);
        }

        internal override void Remove(HostInstance parent, HostInstance child, bool own = false)
        {
            if (Unwrap(child).Parent == Unwrap(parent)) TakeOut(child);
        }

        internal override void RemoveAt(HostInstance parent, int index, bool own = false) => TakeOut(At(parent, index));

        internal override void TakeOut(HostInstance child)
        {
            var row = Unwrap(child);
            if (row.Parent == null) return;
            Detach(child);
            Record("remove", row);
        }

        /// <summary>Out of wherever it is, for a move: the log has the insert that follows.</summary>
        internal void Detach(HostInstance child)
        {
            var row = Unwrap(child);
            row.Parent?.Rows.Remove(row);
            row.Parent = null;
        }

        internal void Record(string write, TestNode node, string detail = "")
        {
            if (!node.IsAnchor) _log.Add("host:" + write + ":" + node.Label + detail);
        }

        private static TestNode Unwrap(HostInstance instance) => (TestNode)instance.Value!;
    }
}
