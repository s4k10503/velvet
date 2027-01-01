#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.UIElements;

namespace Velvet
{
    // Follows the panels a context renders onto for changes its own passes did not make, from each panel's scheduler
    // rather than in an announcement, which UI Toolkit sends while the change is still under way: a removal is
    // announced before the child leaves the list, and a payload the retarget lights can itself change the tree.
    // - A `group` or `peer` source joining or leaving a panel, or a parent reordering its children, retargets the
    //   context's relational consumers, which the end of its own passes does already
    //   (StyleRelationalVariantManipulator.RetargetAll).
    // - A child list the application changed re-derives the tree around it (FiberNodePatcher.RestyleTreeAround).
    // - The poll asks each of the context's checked readers for its controls' values (StylingState.CheckedReaders),
    //   since a value set without notifying raises no ChangeEvent.
    // - A class the application wrote raises no event either. UI Toolkit's styles updater counts StyleSheet and
    //   TransitionProperty changes, which leave layout and repaint out, in a private field that FieldInfo.GetValue
    //   boxes, and this assembly compiles no unsafe code. So once the panel's version moved since the poll last did, the has-[.class]: elements
    //   are matched again (FiberNodePatcher.RefreshHasClassVariantsOn) and the relational sources found again; both
    //   only read until a match or a source moved.
    internal sealed class RelationalTreeWatch
    {
        private static readonly MethodInfo? s_add = EngineMember.PanelHierarchyChangedAdd.ResolveMethod();
        private static readonly MethodInfo? s_remove = EngineMember.PanelHierarchyChangedRemove.ResolveMethod();

        // Without every change kind told apart, an announcement of one kind would be read as another.
        private static readonly bool s_kindsResolved = EngineMember.HierarchyAddedToParent.ResolveField() != null
            && EngineMember.HierarchyRemovedFromParent.ResolveField() != null
            && EngineMember.HierarchyChildrenReordered.ResolveField() != null;

        private readonly ReconcilerContext _ctx;
        private readonly Dictionary<IPanel, Watched> _watched = new();
        private VisualElement? _host;
        private readonly List<VisualElement> _restyling = new();
        private readonly List<ICheckedReader> _readers = new();
        private readonly List<VisualElement> _scratch = new();
        private readonly StyleRelationalVariantManipulator.PeerSourceCache _peers = new();
        private readonly HashSet<IPanel> _needed = new();
        private readonly HashSet<IPanel> _askedSinceSync = new();
        private readonly List<IPanel> _dropping = new();
        private IPanel? _sweeping;
        private bool _moved;
        private readonly EventCallback<AttachToPanelEvent> _onAttached;
        // The tree a retarget is scheduled on. One on no panel holds its item back, so it does not stand in for the next.
        private VisualElement? _scheduled;

        public RelationalTreeWatch(ReconcilerContext ctx)
        {
            _ctx = ctx;
            _onAttached = OnAttached;
        }

        private sealed class Watched
        {
            public Delegate? Handler;
            public IVisualElementScheduledItem? Poll;
            // Null where the panel's version cannot be read, and then each run of the poll re-derives.
            public Func<uint>? Version;
            public uint? Seen;
            public readonly HashSet<VisualElement> Containers = new();
        }

        // Each panel the element a tree is mounted into joins from now on. The passes that render into it watch the panel
        // it is on when they run (Reconciler.ReconcileCatching); this watches one it joins, or moves to, after them.
        public void WatchPanelOf(VisualElement host)
        {
            StopFollowingHost();
            _host = host;
            host.RegisterCallback(_onAttached);
        }

        private void OnAttached(AttachToPanelEvent evt) => SyncPanels(null);

        // Watches the panels the context's elements stand on and stops watching the others: the host's, the one a pass
        // rendered into, each Portal target's, and each one Watch was asked for since the last sync. That last set
        // carries the panel a pass watched as it began, which is the only one known where the pass ends with no element
        // named, as a wave's does, before V.Mount has recorded the host. The end of each top-level pass calls this, after
        // it has placed its Portals' children, and so does the host joining a panel. Each loop is skipped where it has nothing to read, so a
        // pass on an element on no panel enumerates nothing here.
        internal void SyncPanels(VisualElement? reconciledInto)
        {
            Need(_host?.panel);
            Need(_ctx.Host.Panels.MainPanelRoot?.panel);
            Need(reconciledInto?.panel);
            if (_ctx.PortalState.Count > 0)
            {
                foreach (var info in _ctx.PortalState.Values)
                {
                    Need(info.Target.ElementOrNull()?.panel);
                }
            }
            if (_askedSinceSync.Count > 0)
            {
                foreach (var panel in _askedSinceSync)
                {
                    _needed.Add(panel);
                }
                _askedSinceSync.Clear();
            }
            if (_needed.Count > 0)
            {
                foreach (var panel in _needed)
                {
                    StartWatching(panel);
                }
            }
            // Every needed panel is watched by now, so more watched than needed is the only way one is to be dropped.
            if (_watched.Count > _needed.Count)
            {
                foreach (var panel in _watched.Keys)
                {
                    if (!_needed.Contains(panel)) _dropping.Add(panel);
                }
                foreach (var panel in _dropping)
                {
                    Unwatch(panel);
                }
                _dropping.Clear();
            }
            _needed.Clear();
        }

        private void Need(IPanel? panel)
        {
            if (panel != null) _needed.Add(panel);
        }

        private void Unwatch(IPanel panel)
        {
            if (!_watched.Remove(panel, out var watched))
            {
                return;
            }
            watched.Poll?.Pause();
            if (watched.Handler != null) s_remove?.Invoke(panel, new object[] { watched.Handler });
        }

        private void StopFollowingHost()
        {
            _host?.UnregisterCallback(_onAttached);
            _host = null;
        }

        public void Watch(IPanel? panel)
        {
            if (panel == null)
            {
                return;
            }
            _askedSinceSync.Add(panel);
            StartWatching(panel);
        }

        private void StartWatching(IPanel panel)
        {
            if (_watched.ContainsKey(panel))
            {
                return;
            }
            var watched = new Watched { Version = EngineMember.PanelVersion.ResolveGetterOn<Func<uint>>(panel) };
            _watched[panel] = watched;
            watched.Poll = panel.visualTree.schedule.Execute(() => Poll(panel, watched)).Every(0);
            if (s_add == null || s_remove == null || !s_kindsResolved)
            {
                return;
            }
            var handlerType = s_add.GetParameters()[0].ParameterType;
            var changeType = handlerType.GetMethod(nameof(Action.Invoke))?.GetParameters()[1].ParameterType;
            if (changeType == null || !changeType.IsEnum)
            {
                return;
            }
            var handler = (IHandler)Activator.CreateInstance(typeof(Handler<>).MakeGenericType(changeType), this);
            var bound = handler.Bind(handlerType);
            s_add.Invoke(panel, new object[] { bound });
            watched.Handler = bound;
        }

        public void UnwatchAll()
        {
            foreach (var panel in _watched.Keys)
            {
                _dropping.Add(panel);
            }
            foreach (var panel in _dropping)
            {
                Unwatch(panel);
            }
            _dropping.Clear();
            _askedSinceSync.Clear();
            StopFollowingHost();
        }

        private void OnChanged(VisualElement element, bool removed, bool reordered)
        {
            ElementLists.NoteHierarchyChange(element);
            if (!ElementLists.IsOwnWrite(element, removed, reordered)
                && (_ctx.Host.Styling.StructuralVariants.Count > 0 || _ctx.Host.Styling.HasClassVariants.Count > 0
                    || _ctx.Host.Styling.HasVariantManipulators.Count > 0)
                && (reordered ? element : element.hierarchy.parent) is { } container
                && element.panel is { } panel && _watched.TryGetValue(panel, out var watched))
            {
                watched.Containers.Add(container);
            }
            if (_scheduled?.panel != null || _ctx.SharedReconcileDepth > 0 || _ctx.Host.Styling.PointerEventsWalkHeld > 0)
            {
                return;
            }
            if (!reordered && !IsSource(element))
            {
                return;
            }
            var root = PanelHostContent.TreeOf(element);
            if (root == null)
            {
                return;
            }
            _scheduled = root;
            root.schedule.Execute(Retarget);
        }

        private void Retarget()
        {
            _scheduled = null;
            StyleRelationalVariantManipulator.RetargetAll(_ctx);
        }

        private void Poll(IPanel panel, Watched watched)
        {
            if (_ctx.IsDisposed)
            {
                return;
            }
            if (watched.Containers.Count > 0)
            {
                _restyling.AddRange(watched.Containers);
                watched.Containers.Clear();
                foreach (var container in _restyling)
                {
                    if (ReferenceEquals(container.panel, panel)) FiberNodePatcher.RestyleTreeAround(_ctx, container);
                }
                _restyling.Clear();
            }
            if (FiberNodePatcher.PassIsOpen(_ctx))
            {
                return;
            }
            if (_ctx.Host.Styling.CheckedReaders.Count > 0)
            {
                PollChecked(panel);
            }
            var readsClasses = _ctx.Host.Styling.HasClassVariants.Count > 0 || _ctx.Host.Styling.RelationalVariantManipulators.Count > 0
                || _ctx.Host.StackedVariants.StackedVariantManipulators.Count > 0;
            if (!readsClasses || (watched.Version != null && watched.Seen == watched.Version()))
            {
                return;
            }
            FiberNodePatcher.RefreshHasClassVariantsOn(_ctx, panel);
            if (RelationalSourcesMoved(panel))
            {
                StyleRelationalVariantManipulator.RetargetAll(_ctx);
            }
            // Read after the payloads written above, which move the version themselves.
            // MUTANT_SURVIVES(equivalent, line removed): with Seen never set, each run matches the has- rules and finds
            // the sources again, and both write only where a match or a source moved.
            watched.Seen = watched.Version?.Invoke();
        }

        // Copied first: a payload a checked edge lights can add or remove a reader.
        private void PollChecked(IPanel panel)
        {
            _readers.AddRange(_ctx.Host.Styling.CheckedReaders);
            try
            {
                foreach (var reader in _readers)
                {
                    if (ReferenceEquals(reader.Control?.panel, panel)) reader.PollChecked();
                }
            }
            finally
            {
                _readers.Clear();
            }
        }

        private bool RelationalSourcesMoved(IPanel panel)
        {
            try
            {
                foreach (var manipulator in _ctx.Host.Styling.RelationalVariantManipulators.Values)
                {
                    if (ReferenceEquals(manipulator.target?.panel, panel) && manipulator.SourcesMoved(_scratch, _peers))
                    {
                        return true;
                    }
                }
                _sweeping = panel;
                _moved = false;
                _ctx.Host.StackedVariants.ForEachStackedVariant(this, static (stacked, watch) =>
                {
                    if (!watch._moved && ReferenceEquals(stacked.target?.panel, watch._sweeping))
                    {
                        watch._moved = stacked.RelationalSourcesMoved(watch._scratch, watch._peers);
                    }
                });
                return _moved;
            }
            finally
            {
                _peers.Clear();
                _scratch.Clear();
                _sweeping = null;
            }
        }

        // Whether element carries a class a group or peer binding looks for (SourceClassFor), named or not.
        private static bool IsSource(VisualElement element)
        {
            foreach (var cls in element.GetClasses())
            {
                if (IsSourceClass(cls, StyleRelationalVariantManipulator.GroupClass)
                    || IsSourceClass(cls, StyleRelationalVariantManipulator.PeerClass))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsSourceClass(string cls, string baseClass)
            => cls.StartsWith(baseClass, StringComparison.Ordinal)
                && (cls.Length == baseClass.Length || cls[baseClass.Length] == '/');

        private interface IHandler
        {
            Delegate Bind(Type handlerType);
        }

        // The panel's event passes its change as an internal enum, which a delegate binds only to a method taking
        // that same type, so the handler is closed over it.
        private sealed class Handler<TChange> : IHandler where TChange : struct
        {
            private readonly RelationalTreeWatch _watch;
            private readonly TChange _added;
            private readonly TChange _removed;
            private readonly TChange _reordered;

            public Handler(RelationalTreeWatch watch)
            {
                _watch = watch;
                _added = ValueOf(EngineMember.HierarchyAddedToParent);
                _removed = ValueOf(EngineMember.HierarchyRemovedFromParent);
                _reordered = ValueOf(EngineMember.HierarchyChildrenReordered);
            }

            private static TChange ValueOf(EngineMember member) => (TChange)member.ResolveField()!.GetValue(null);

            public Delegate Bind(Type handlerType)
            {
                Action<VisualElement, TChange, IReadOnlyList<VisualElement>?> on = On;
                return Delegate.CreateDelegate(handlerType, this, on.Method);
            }

            private void On(VisualElement element, TChange change, IReadOnlyList<VisualElement>? additionalContext)
            {
                var comparer = EqualityComparer<TChange>.Default;
                if (comparer.Equals(change, _reordered))
                {
                    _watch.OnChanged(element, removed: false, reordered: true);
                }
                else if (comparer.Equals(change, _added) || comparer.Equals(change, _removed))
                {
                    _watch.OnChanged(element, comparer.Equals(change, _removed), reordered: false);
                }
            }
        }
    }
}
