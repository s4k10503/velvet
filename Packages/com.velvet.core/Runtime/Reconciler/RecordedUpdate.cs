#nullable enable

namespace Velvet
{
    // An update waiting for its pass, or for the pass that completes a parked diff, to apply. Kept in a list beside the
    // op it belongs to, so recording one allocates nothing.
    internal readonly struct RecordedUpdate
    {
        internal RecordedUpdate(ReconcilerContext context, in HostUpdate update, int serial)
        {
            Context = context;
            Update = update;
            Serial = serial;
        }

        internal ReconcilerContext Context { get; }
        internal HostUpdate Update { get; }
        // The cleanup count when it was recorded.
        private int Serial { get; }

        internal HostInstance Instance => Update.Instance;

        // Whether the instance was cleaned (and so maybe pooled and rented again) since the update was recorded: the
        // cleanup writes at once, so an update behind it would land on whatever the instance is now.
        internal bool Outdated => Context.CleanedSince(Update.Instance, Serial);

        internal void Commit(ReconcilePass.OpKind kind)
        {
            if (Outdated) return;
            var host = Context.HostConfig;
            switch (kind)
            {
                case ReconcilePass.OpKind.PatchPre:
                    host.CommitUpdate(Update, HostUpdateStep.BeforeChildren);
                    break;
                case ReconcilePass.OpKind.PatchPost:
                    host.CommitUpdate(Update, HostUpdateStep.AfterChildren);
                    host.CommitUpdate(Update, HostUpdateStep.Tail);
                    break;
                case ReconcilePass.OpKind.PatchTail:
                    host.CommitUpdate(Update, HostUpdateStep.Tail);
                    break;
                default:
                    HostCommitQueue.CommitRows(host, Update.Instance);
                    break;
            }
        }
    }
}
