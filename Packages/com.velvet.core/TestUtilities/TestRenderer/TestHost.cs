using System;
using System.Collections.Generic;

namespace Velvet.TestUtilities.Rendering
{
    /// <summary>
    /// A host whose instances are <see cref="TestNode"/>s, and which records each write it is asked for as a
    /// <c>host:</c> entry of an <see cref="EventLog"/>. A Portal's place in its parent is a row and records nothing.
    /// </summary>
    // A member that overrides nothing stands for an operation HostConfig does not declare yet.
    internal class TestHost : HostConfig
    {
        private readonly EventLog _log;
        private readonly Dictionary<string, TestNode> _portalTargets = new();

        internal TestHost(EventLog log)
        {
            _log = log;
            Container = new HostInstance(Root);
            Passes = new TestHostScheduler(IsAttached);
            Frames = new TestFrameClock(Passes, Container, IsAttached);
        }

        internal TestNode Root { get; } = TestNode.Container();
        internal TestHostScheduler Passes { get; }
        internal TestFrameClock Frames { get; }
        internal bool Disposed { get; private set; }

        internal override HostInstance Container { get; }

        internal override IHostScheduler Scheduler => Passes;

        internal override IFrameClock FrameClock => Frames;

        public override void Dispose() => Disposed = true;

        internal override int RowCount(HostInstance parent) => Unwrap(parent).Rows.Count;

        internal override HostInstance RowAt(HostInstance parent, int index) => new(Unwrap(parent).Rows[index]);

        internal override HostInstance ParentOf(HostInstance instance) => new(Unwrap(instance).Parent);

        internal override ComponentFiber? OwnerOf(HostInstance instance) => Unwrap(instance).Owner;

        internal HostInstance Create(VNode node, ComponentFiber? owner)
        {
            var made = TestNode.For(node, owner);
            Record("create", made);
            return new HostInstance(made);
        }

        internal void InsertBefore(HostInstance parent, HostInstance child, HostInstance before)
        {
            var (into, row) = (Unwrap(parent), Unwrap(child));
            row.Parent?.Rows.Remove(row);
            var at = before.IsNone ? -1 : into.Rows.IndexOf(Unwrap(before));
            into.Rows.Insert(at < 0 ? into.Rows.Count : at, row);
            row.Parent = into;
            Record(at < 0 ? "append" : "insert", row);
        }

        internal void RemoveChild(HostInstance parent, HostInstance child)
        {
            var row = Unwrap(child);
            if (!Unwrap(parent).Rows.Remove(row)) return;
            row.Parent = null;
            Record("remove", row);
        }

        /// <summary>Records <c>text</c> for a changed text and <c>update</c> for any other change a snapshot shows.</summary>
        internal void Update(HostInstance instance, VNode next)
        {
            var written = Unwrap(instance);
            var (text, attributes) = (written.Text, written.Attributes);
            written.Node = next;
            if (written.Attributes != attributes) Record("update", written);
            if (written.Text != text) Record("text", written, "=" + written.Text);
        }

        internal void SetHidden(HostInstance instance, bool hidden)
        {
            var changed = Unwrap(instance);
            changed.Hidden = hidden;
            Record(hidden ? "hide" : "unhide", changed);
        }

        internal Action? AttachRef(HostInstance instance, Delegate callback)
            => ((Func<TestNode, Action?>)callback)(Unwrap(instance));

        internal TestNode RegisterPortalTarget(string id) => _portalTargets[id] = TestNode.Container();

        internal void UnregisterPortalTarget(string id) => _portalTargets.Remove(id);

        internal HostInstance FindPortalTarget(HostInstance anchor, VNode portal)
            => portal is not PortalNode { TargetId: { } id }
                ? throw new NotSupportedException("The test host finds a Portal's target by its id.")
                : new HostInstance(_portalTargets.GetValueOrDefault(id));

        internal static bool IsAttached(HostInstance instance) => Unwrap(instance).IsAttached;

        private void Record(string write, TestNode node, string detail = "")
        {
            if (!node.IsAnchor) _log.Add("host:" + write + ":" + node.Label + detail);
        }

        private static TestNode Unwrap(HostInstance instance) => (TestNode)instance.Value!;
    }
}
