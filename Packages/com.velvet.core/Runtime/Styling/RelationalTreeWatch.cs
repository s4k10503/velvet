#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.UIElements;

namespace Velvet
{
    // Follows the panels a context renders onto for changes its own passes did not make. A `group` or `peer` source
    // joining or leaving a panel, or a parent reordering its children, retargets the context's relational consumers,
    // which the end of its own passes does already (StyleRelationalVariantManipulator.RetargetAll). A child list the
    // application changed re-derives the tree around it (FiberNodePatcher.RestyleTreeAround), and a poll
    // re-derives the context's has- elements (FiberNodePatcher.RefreshHasVariantsOn), retargets its relational
    // consumers and settles the checked state its checked: and peer-checked: consumers read
    // (VariantSettleSweep.ResettleChecked) on a panel that changed since it last did, since a class, or a value set without notifying, written
    // through a ref is announced by no event. Each runs from the panel's scheduler
    // rather than in the announcement, which UI Toolkit sends while the change is still under way: a removal is
    // announced before the child leaves the list, and a payload the retarget lights can itself change the tree.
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
        private readonly HashSet<VisualElement> _checkedControls = new();
        private readonly List<VisualElement> _checkedSources = new();
        private readonly EventCallback<AttachToPanelEvent> _onAttached;
        private bool _scheduled;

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

        private void OnAttached(AttachToPanelEvent evt) => Watch(evt.destinationPanel);

        private void StopFollowingHost()
        {
            _host?.UnregisterCallback(_onAttached);
            _host = null;
        }

        public void Watch(IPanel? panel)
        {
            if (panel == null || _watched.ContainsKey(panel))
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
            foreach (var pair in _watched)
            {
                pair.Value.Poll?.Pause();
                if (pair.Value.Handler != null) s_remove?.Invoke(pair.Key, new object[] { pair.Value.Handler });
            }
            _watched.Clear();
            StopFollowingHost();
        }

        private void OnChanged(VisualElement element, bool reordered)
        {
            ChildListWrites.NoteHierarchyChange(element);
            if (!ChildListWrites.OwnWriteOpen && _ctx.StructuralVariants.Count > 0
                && (reordered ? element : element.hierarchy.parent) is { } container
                && element.panel is { } panel && _watched.TryGetValue(panel, out var watched))
            {
                watched.Containers.Add(container);
            }
            if (_scheduled || _ctx.SharedReconcileDepth > 0 || _ctx.PointerEventsWalkHeld > 0)
            {
                return;
            }
            if (!reordered && !IsSource(element))
            {
                return;
            }
            var root = element.panel?.visualTree;
            if (root == null)
            {
                return;
            }
            _scheduled = true;
            root.schedule.Execute(Retarget);
        }

        private void Retarget()
        {
            _scheduled = false;
            StyleRelationalVariantManipulator.RetargetAll(_ctx);
        }

        private void Poll(IPanel panel, Watched watched)
        {
            if (_ctx.IsDisposed)
            {
                return;
            }
            // A Portal's target can sit on another panel, whose changes the has- elements and rows the Portal holds read.
            foreach (var info in _ctx.PortalState.Values)
            {
                if (info.Target?.panel is { } target) Watch(target);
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
            var readsHas = _ctx.HasClassVariants.Count > 0 || _ctx.HasVariantManipulators.Count > 0;
            var readsSources = _ctx.RelationalVariantManipulators.Count > 0 || _ctx.StackedVariantManipulators.Count > 0;
            var readsChecked = readsSources || _ctx.VariantManipulators.Count > 0;
            if (!readsHas && !readsChecked)
            {
                return;
            }
            if ((watched.Version != null && watched.Seen == watched.Version()) || FiberNodePatcher.PassIsOpen(_ctx))
            {
                return;
            }
            if (readsHas) FiberNodePatcher.RefreshHasVariantsOn(_ctx, panel);
            // A group or peer class the application wrote through a ref onto an element already in the tree.
            if (readsSources) StyleRelationalVariantManipulator.RetargetAll(_ctx);
            if (readsChecked) VariantSettleSweep.ResettleChecked(_ctx, panel, _checkedControls, _checkedSources);
            // Read after the payloads written above, which move the version themselves.
            watched.Seen = watched.Version?.Invoke();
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
                    _watch.OnChanged(element, reordered: true);
                }
                else if (comparer.Equals(change, _added) || comparer.Equals(change, _removed))
                {
                    _watch.OnChanged(element, reordered: false);
                }
            }
        }
    }
}
