#nullable enable
using UnityEngine;

namespace Velvet
{
    // Asks PanelHostFactory.FollowRoot each frame, which is what finds a root the host's UIDocument built with no patch
    // of its portals to follow it. Pinned by FocusReplacedHostPanelTests.
    [ExecuteAlways]
    internal sealed class PanelHostRootWatch : MonoBehaviour
    {
        private PanelHostRecord? _record;
        private ReconcilerContext? _ctx;

        internal static void Watch(PanelHostRecord record, ReconcilerContext ctx)
        {
            var watch = record.Document.gameObject.AddComponent<PanelHostRootWatch>();
            watch._record = record;
            watch._ctx = ctx;
        }

        private void LateUpdate()
        {
            if (_record == null || _ctx == null || _ctx.IsDisposed)
            {
                return;
            }
            PanelHostFactory.FollowRoot(_record, _ctx);
        }
    }
}
