#nullable enable
using System.Collections.Generic;

namespace Velvet
{
    // The containers holding the rows of more than one context: a Portal's target or the element a root is mounted into,
    // where the context that created the element places rows as well, or another Portal or root does. A context's
    // structural pass reads only the rules it registered, so a pass over such a container re-derives the rows of the
    // other contexts recorded there too (FiberNodePatcher.ApplyStructuralVariants).
    //
    // Recorded where a context places rows from outside the walk that reconciles a container's own children: a Portal's
    // mount into its target and a root's mount into its element. Both sides key on the element whose rows a structural
    // pass reads (ChildListWrites.ContentOf), a ScrollView's content rather than the ScrollView a pass is handed. The
    // contexts of a container are told it is shared (RuntimeContext.SharesRowContainers) once it holds two, so a pass
    // in a context that shares none looks nothing up here.
    internal static class SharedRowContainers
    {
        private static readonly InstanceTable<WeakContextList<RuntimeContext>> s_placers = new();

        internal static void NotePlacer(HostConfig host, RuntimeContext ctx, HostInstance container)
        {
            var content = host.Rows.Writes.ContentOf(container);
            if (!s_placers.TryGetValue(content, out var placers)) s_placers.Add(content, placers = new WeakContextList<RuntimeContext>());
            placers.Add(ctx);
            AddCreators(host, placers, content);
            if (placers.Count < 2)
            {
                return;
            }
            for (var i = 0; i < placers.Count; i++)
            {
                if (placers.TryGet(i, out var placer))
                {
                    placer.SharesRowContainers = true;
                }
            }
        }

        // The contexts placing rows into container, false for one no Portal or root placed rows into.
        internal static bool TryGetPlacers(HostConfig host, HostInstance container, out WeakContextList<RuntimeContext> placers)
            => s_placers.TryGetValue(host.Rows.Writes.ContentOf(container), out placers);

        // The contexts whose walk may reconcile content's rows. Content's owner, content itself or the element whose
        // content container it is (ChildListWrites.ContentOf), names its creator by the fiber FiberNodeFactory leaves on
        // what it creates (HostRows.OwnerOf), the first one at or above content. Where the owner holds none, as
        // where the application wrote a value of its own over it, the contexts are the ones whose fibers content's rows
        // hold; the contexts placing rows into the elements above content are not taken.
        private static void AddCreators(HostConfig host, WeakContextList<RuntimeContext> placers, HostInstance content)
        {
            var lists = host.Rows.Writes;
            var stamped = FirstStamped(host, content);
            if (!stamped.IsNone && host.OwnerOf(stamped) is ComponentFiber { Reconciler: { } creator }
                && lists.ContentOf(stamped) == content)
            {
                placers.Add(creator.Context);
                return;
            }
            var rows = new List<HostInstance>();
            lists.ShownRows(content, rows);
            foreach (var row in rows)
            {
                if (host.OwnerOf(row) is ComponentFiber { Reconciler: { } reconciler })
                {
                    placers.Add(reconciler.Context);
                }
            }
        }

        private static HostInstance FirstStamped(HostConfig host, HostInstance instance)
        {
            for (; !instance.IsNone; instance = host.Rows.Writes.Above(instance))
            {
                if (host.OwnerOf(instance) != null) return instance;
            }
            return default;
        }
    }
}
