#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // The child lists ChildListWrites reads and writes: the host's, and for the rows a PortalContainer stages a list of its
    // own, which the host is never asked about. Such a row is a child of nothing to the host until it is put into the target.
    internal sealed class StagedRows
    {
        private static readonly InstanceTable<PortalContainer> s_stagingOf = new();

        // Read ahead of the table. Rows of a container that is dropped with them stay counted, which costs that read alone.
        private static int s_staged;

        private readonly HostRows _host;

        internal StagedRows(HostRows host) => _host = host;

        internal int Count(HostInstance container)
            => container.Value is PortalContainer staging ? staging.Waiting.Count : _host.Count(container);

        internal HostInstance At(HostInstance container, int index)
            => container.Value is PortalContainer staging ? staging.Waiting[index] : _host.At(container, index);

        internal HostInstance ParentOf(HostInstance instance)
        {
            if (instance.Value is PortalContainer) return default;
            return StagingOf(instance) is { } staging ? staging.AsInstance() : _host.ParentOf(instance);
        }

        internal bool IsAttached(HostInstance instance)
            => instance is { IsNone: false, Value: not PortalContainer } && _host.IsAttached(instance);

        internal ComponentFiber? OwnerOf(HostInstance instance) => _host.OwnerOf(instance);

        internal int IndexOf(HostInstance container, HostInstance child)
            => container.Value is PortalContainer staging ? staging.Waiting.IndexOf(child) : _host.IndexOf(container, child);

        internal HostInstance ContentOf(HostInstance parent)
            => parent.Value is PortalContainer ? parent : _host.ContentOf(parent);

        internal RowKind Classify(HostInstance instance) => _host.Classify(instance);

        internal HostInstance SlotHolderOf(HostInstance instance) => _host.SlotHolderOf(instance);

        internal bool IsPortalPlace(HostInstance instance) => _host.IsPortalPlace(instance);

        internal void Insert(HostInstance parent, int index, HostInstance child, bool own)
        {
            if (parent.Value is not PortalContainer staging)
            {
                Unstage(child);
                _host.Insert(parent, index, child, own);
                return;
            }
            TakeOut(child);
            staging.Waiting.Insert(Math.Min(index, staging.Waiting.Count), child);
            s_stagingOf.Add(child, staging);
            s_staged++;
        }

        internal void Remove(HostInstance parent, HostInstance child, bool own = false)
        {
            if (parent.Value is not PortalContainer staging) _host.Remove(parent, child, own);
            else if (StagingOf(child) == staging) Unstage(child);
            else throw new ArgumentException("The instance is no child of the container.", nameof(child));
        }

        internal void RemoveAt(HostInstance parent, int index, bool own = false)
        {
            if (parent.Value is PortalContainer staging) Unstage(staging.Waiting[index]);
            else _host.RemoveAt(parent, index, own);
        }

        internal void TakeOut(HostInstance child)
        {
            if (!Unstage(child)) _host.TakeOut(child);
        }

        internal void ClearEmpty(HostInstance parent)
        {
            if (parent.Value is not PortalContainer) _host.ClearEmpty(parent);
        }

        internal void Move(HostInstance container, int from, int to)
        {
            if (container.Value is not PortalContainer staging)
            {
                _host.Move(container, from, to);
                return;
            }
            var row = staging.Waiting[from];
            staging.Waiting.RemoveAt(from);
            staging.Waiting.Insert(to, row);
        }

        internal bool Arranges(HostInstance container, int moves)
            => container.Value is not PortalContainer && _host.Arranges(container, moves);

        internal void Arrange(HostInstance container, List<HostInstance> order) => _host.Arrange(container, order);

        internal void Moved(HostInstance row)
        {
            if (StagingOf(row) == null) _host.Moved(row);
        }

        internal void Exchange(HostInstance container, int atA, int atB)
        {
            if (container.Value is not PortalContainer staging) _host.Exchange(container, atA, atB);
            else (staging.Waiting[atA], staging.Waiting[atB]) = (staging.Waiting[atB], staging.Waiting[atA]);
        }

        internal void Realign(HostInstance container)
        {
            if (container.Value is not PortalContainer) _host.Realign(container);
        }

        internal string Describe(HostInstance instance)
            => instance.Value is PortalContainer ? nameof(PortalContainer) : _host.Describe(instance);

        private static PortalContainer? StagingOf(HostInstance row)
            => s_staged > 0 && s_stagingOf.TryGetValue(row, out var staging) ? staging : null;

        private static bool Unstage(HostInstance row)
        {
            if (StagingOf(row) is not { } staging) return false;
            staging.Waiting.Remove(row);
            s_stagingOf.Remove(row);
            s_staged--;
            return true;
        }
    }
}
