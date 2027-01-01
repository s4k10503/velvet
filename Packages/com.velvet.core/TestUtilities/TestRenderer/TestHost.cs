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
        private readonly TestRows _rows;
        private readonly Dictionary<string, TestNode> _portalTargets = new();

        internal TestHost(EventLog log)
        {
            _rows = new TestRows(log);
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

        internal override HostRows Rows => _rows;

        internal override HostUpdate CreateInstance(VNode node, ComponentFiber? owner)
        {
            var made = TestNode.For(node, owner);
            _rows.Record("create", made);
            return new HostUpdate(new HostInstance(made), null, node);
        }

        internal HostInstance Create(VNode node, ComponentFiber? owner) => CreateInstance(node, owner).Instance;

        internal void InsertBefore(HostInstance parent, HostInstance child, HostInstance before)
        {
            _rows.Detach(child);
            var at = before.IsNone ? -1 : _rows.IndexOf(parent, before);
            _rows.Insert(parent, at < 0 ? _rows.Count(parent) : at, child);
        }

        internal void RemoveChild(HostInstance parent, HostInstance child) => _rows.Remove(parent, child);

        /// <summary>Records <c>text</c> for a changed text and <c>update</c> for any other change a snapshot shows.</summary>
        internal override HostUpdate PrepareUpdate(HostInstance instance, VNode oldNode, VNode newNode)
            => new(instance, oldNode, newNode);

        internal override void CommitUpdate(in HostUpdate update, HostUpdateStep step)
        {
            if (step != HostUpdateStep.BeforeChildren) return;
            var written = Unwrap(update.Instance);
            var (text, attributes) = (written.Text, written.Attributes);
            written.Node = update.NewNode!;
            if (written.Attributes != attributes) _rows.Record("update", written);
            if (written.Text != text) _rows.Record("text", written, "=" + written.Text);
        }

        internal override void SetHidden(HostInstance instance, bool hidden)
        {
            var changed = Unwrap(instance);
            changed.Hidden = hidden;
            _rows.Record(hidden ? "hide" : "unhide", changed);
        }

        /// <summary>What was torn down, in order.</summary>
        internal List<TestNode> TornDown { get; } = new();

        internal override void TearDown(HostInstance instance) => TornDown.Add(Unwrap(instance));

        internal override Action? AttachRef(HostInstance instance, Delegate callback)
            => ((Func<TestNode, Action?>)callback)(Unwrap(instance));

        internal TestNode RegisterPortalTarget(string id) => _portalTargets[id] = TestNode.Container();

        internal void UnregisterPortalTarget(string id) => _portalTargets.Remove(id);

        internal override HostInstance FindPortalTarget(HostInstance anchor, VNode portal)
            => portal switch
            {
                PortalNode { HostTarget: TestNode held } => new HostInstance(held),
                PortalNode { TargetId: { } id } => new HostInstance(_portalTargets.GetValueOrDefault(id)),
                _ => throw new NotSupportedException("The test host finds a Portal's target by its id, or is handed it."),
            };

        internal override HostInstance OpenPortal(HostInstance anchor, VNode portal, HostInstance found, HostInstance near)
            => !found.IsNone ? found : throw new NotSupportedException("The test host makes no target.");

        internal static bool IsAttached(HostInstance instance) => Unwrap(instance).IsAttached;

        private static TestNode Unwrap(HostInstance instance) => (TestNode)instance.Value!;
    }
}
