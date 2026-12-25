using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // React reads layout synchronously in its layout phase: reading a box inside useLayoutEffect or a callback ref
    // forces the reflow the commit's mutations owe. A panel lays itself out later in its frame, so a commit about to
    // run a layout effect, build an imperative handle or attach a callback ref first applies the styles of the
    // panels it renders into and computes their layout. UseLayoutEffectLayoutReadTests fails when that stops laying
    // the panel out.
    //
    // Only the computation runs here, never the layout updater: the updater sends GeometryChangedEvents as it goes,
    // and a commit can run inside one of them, where a second dispatch would reach a callback the first is still
    // running, one that has unregistered itself included. The tree is left dirty instead, so the updater's own pass
    // sends the events for what the computation moved, as it does for any change a callback makes.
    // UseLayoutEffectLayoutReadTests holds that a callback which mounts a tree runs once. What a control settles from
    // those events, a ScrollView's scrollers among them, therefore settles with that pass, which the same fixture
    // pins.
    internal static class FiberLayoutReflow
    {
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IPanel, PanelLayout?> s_panels =
            new();

        // Lays out the panels a read by the fiber's layout effects or handles can reach.
        internal static void LayOutFor(ReconcilerContext ctx, ComponentFiber fiber)
            // MUTANT_SURVIVES(unreachable): the flag is read only in LayOut's catch, which no panel the suite mounts reaches.
            => LayOut(ctx, fiber.MountPoint?.panel, fiber, ownerIsLifecycle: true);

        // Lays out the panels a callback ref attached to element, rendered by owner, can read.
        internal static void LayOutFor(ReconcilerContext ctx, VisualElement element, ComponentFiber? owner)
            // MUTANT_SURVIVES(unreachable): the flag is read only in LayOut's catch, which no panel the suite mounts reaches.
            => LayOut(ctx, element.panel, owner, ownerIsLifecycle: false);

        // Applies the styles of element's panel, and lays it out, as a ref callback attached to element would read it, and
        // says whether it did: false where element is on no panel, the panel's engine members are not shaped as this class
        // reads them, or the panel is inside its own style traversal or layout phase, where a second pass would restart
        // the first.
        internal static bool TryLayOut(VisualElement element)
        {
            try
            {
                return EnsureLaidOut(element.panel);
            }
            catch (TargetInvocationException)
            {
                // MUTANT_SURVIVES(unreachable): no panel the suite mounts on holds a measure callback that throws.
                return false;
            }
        }

        // Applies the styles of panel now, as reading a computed style forces a browser to, without computing layout.
        // Does nothing where TryLayOut would refuse.
        internal static void TryApplyStyles(IPanel? panel)
        {
            if (panel != null && PanelLayoutOf(panel) is { } layout)
            {
                layout.TryApplyStyles();
            }
        }

        // Whether element's panel is as the last pass left it, and a later write by the caller, which the pass need not run
        // again for, is taken as part of that pass.
        internal static bool IsCurrent(IPanel? panel)
            => panel != null && s_panels.TryGetValue(panel, out var layout) && layout != null && layout.IsCurrent();

        internal static void Accept(IPanel? panel)
        {
            if (panel != null && s_panels.TryGetValue(panel, out var layout))
            {
                layout?.Accept();
            }
        }

        internal static bool ReadsLayout(ComponentFiber fiber)
        {
            if (fiber.PendingLayoutEffects is { Count: > 0 }) return true;
            var slots = fiber.ImperativeHandleSlots;
            if (slots == null) return false;
            for (var i = 0; i < slots.Count; i++)
            {
                if (slots[i].NextFactory != null && slots[i].NextNeedsRecompute) return true;
            }
            return false;
        }

        // A computation that throws, from a measure callback inside it, fails the commit's owner. The owner of a
        // layout effect or handle is the fiber itself, whose error starts above it as an effect's does
        // (ComponentBoundarySearch.PropagateException); a ref's owner is the component that rendered the element,
        // which ReconcilerContext.ContainUserCallbackFailure gives a failing callback.
        private static void LayOut(ReconcilerContext ctx, IPanel? panel, ComponentFiber? owner, bool ownerIsLifecycle)
        {
            try
            {
                EnsureLaidOut(panel);
                LayOutContextPanels(ctx);
            }
            catch (TargetInvocationException exception)
            {
                if (ownerIsLifecycle)
                {
                    // MUTANT_SURVIVES(unreachable): no panel the suite mounts on holds a measure callback that throws.
                    ComponentBoundarySearch.PropagateException(owner, exception.InnerException!);
                    return;
                }
                // MUTANT_SURVIVES(unreachable): no panel the suite mounts on holds a measure callback that throws.
                ReconcilerContext.ContainUserCallbackFailure(owner, exception.InnerException!);
            }
        }

        // Beside the reading fiber's or element's own panel, the panels the context holds: the one the tree is
        // mounted on and the layer and world-space panels its portals host. A portal into an element of some other
        // panel is laid out where a fiber or a ref inside it reads, through that fiber's or element's own panel.
        private static void LayOutContextPanels(ReconcilerContext ctx)
        {
            EnsureLaidOut(ctx.BatchScheduler.Anchor?.panel);
            foreach (var host in ctx.LayerHosts.Values) EnsureLaidOut(PanelOf(host));
            foreach (var host in ctx.WorldSpaceBindings.Values) EnsureLaidOut(PanelOf(host));
        }

        private static IPanel? PanelOf(PanelHostRecord host)
            => host.Document != null ? host.Document.rootVisualElement?.panel : null;

        // A panel whose members are not shaped as this class reads them is left alone, and commits on it read the
        // layout it last computed.
        private static bool EnsureLaidOut(IPanel? panel)
        {
            if (panel == null) return false;
            var layout = PanelLayoutOf(panel);
            return layout != null && layout.EnsureLaidOut();
        }

        private static PanelLayout? PanelLayoutOf(IPanel panel)
        {
            if (!s_panels.TryGetValue(panel, out var layout))
            {
                layout = PanelLayout.Resolve(panel);
                // MUTANT_SURVIVES(equivalent): an uncached panel is resolved again on its next read, to the same members.
                // A fresh resolution has no version recorded, so that read only runs the computation again.
                s_panels.Add(panel, layout);
            }
            return layout;
        }

        // The engine members a computation reads, the same for every panel. Each is an EngineMember, which a player
        // build keeps and EngineMemberResolutionTests resolves against the editor.
        private sealed class LayoutMembers
        {
            internal static readonly LayoutMembers? Resolved = Resolve();

            internal FieldInfo LayoutNode = null!;
            internal MethodInfo Calculate = null!;
            internal PropertyInfo Dirty = null!;
            internal PropertyInfo HasNewLayout = null!;
            internal FieldInfo LastLayout = null!;
            internal MethodInfo IncrementVersion = null!;
            internal object[] Transform = null!;
            internal MethodInfo CopyStyle = null!;

            private static LayoutMembers? Resolve()
            {
                var layoutNode = EngineMember.ElementLayoutNode.ResolveField();
                var calculate = EngineMember.LayoutNodeCalculate.ResolveMethod();
                var dirty = EngineMember.LayoutNodeDirty.ResolveProperty();
                var hasNewLayout = EngineMember.LayoutNodeHasNewLayout.ResolveProperty();
                var lastLayout = EngineMember.ElementLastLayout.ResolveField();
                var incrementVersion = EngineMember.ElementIncrementVersion.ResolveMethod();
                var transform = EngineMember.TransformVersionChange.ResolveField();
                var copyStyle = EngineMember.LayoutNodeCopyStyle.ResolveMethod();
                // MUTANT_SURVIVES(unreachable): EngineMemberResolutionTests holds that each of these resolves.
                if (layoutNode == null || calculate == null || dirty == null || hasNewLayout == null
                    || lastLayout == null || incrementVersion == null || transform == null || copyStyle == null)
                {
                    return null;
                }
                return new LayoutMembers
                {
                    LayoutNode = layoutNode,
                    Calculate = calculate,
                    Dirty = dirty,
                    HasNewLayout = hasNewLayout,
                    LastLayout = lastLayout,
                    IncrementVersion = incrementVersion,
                    Transform = new[] { transform.GetValue(null) },
                    CopyStyle = copyStyle,
                };
            }
        }

        private sealed class PanelLayout
        {
            private static readonly object[] s_unbounded = { float.NaN, float.NaN };

            // Set once by Resolve's initializer.
            private LayoutMembers _members = null!;
            private System.Func<uint> _version = null!;
            private System.Func<bool> _duringLayout = null!;
            private System.Action _styles = null!;
            private object _styleUpdater = null!;
            private FieldInfo _applyingStyles = null!;
            private VisualElement _root = null!;
            private System.Func<uint> _hierarchyVersion = null!;
            private bool _laidOut;
            private uint _laidOutVersion;

            // The panel's hierarchy version when a computation last left the tree dirty, and -1 before one has.
            private long _leftDirtyAt = -1;

            // A detached element whose layout node keeps the root node's layout style as the last computation found
            // it, for LayoutNode.CopyStyle to compare with the root's.
            private readonly VisualElement _styleHolder = new();
            private object? _styleHolderNode;

            // The root's layout node, boxed once as the argument CopyStyle reads. Set once by Resolve's initializer.
            private object[] _rootNodeArgument = null!;

            internal static PanelLayout? Resolve(IPanel panel)
            {
                var getUpdater = EngineMember.PanelGetUpdater.ResolveMethod();
                var version = EngineMember.PanelVersion.ResolveProperty()?.GetMethod;
                var hierarchyVersion = EngineMember.PanelHierarchyVersion.ResolveProperty()?.GetMethod;
                var duringLayout = EngineMember.PanelDuringLayoutPhase.ResolveProperty()?.GetMethod;
                var stylesPhase = EngineMember.StylesUpdatePhase.ResolveField();
                var stylesUpdate = EngineMember.StyleUpdaterUpdate.ResolveMethod();
                var applyingStyles = EngineMember.StyleUpdaterApplying.ResolveField();
                // MUTANT_SURVIVES(unreachable): EngineMemberResolutionTests holds that each of these resolves.
                if (LayoutMembers.Resolved == null || getUpdater == null || version == null || duringLayout == null
                    || stylesPhase == null || stylesUpdate == null || applyingStyles == null
                    || hierarchyVersion == null)
                {
                    return null;
                }
                // MUTANT_SURVIVES(unreachable): every panel the suite mounts on is the engine's own Panel type.
                if (!getUpdater.DeclaringType!.IsInstanceOfType(panel)) return null;
                var styles = getUpdater.Invoke(panel, new[] { stylesPhase.GetValue(null) });
                // MUTANT_SURVIVES(unreachable): every panel the suite mounts on keeps the engine's styles updater.
                if (!stylesUpdate.DeclaringType!.IsInstanceOfType(styles)) return null;
                return new PanelLayout
                {
                    _members = LayoutMembers.Resolved,
                    _version = (System.Func<uint>)System.Delegate.CreateDelegate(typeof(System.Func<uint>), panel, version),
                    _duringLayout =
                        (System.Func<bool>)System.Delegate.CreateDelegate(typeof(System.Func<bool>), panel, duringLayout),
                    _styles = (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), styles, stylesUpdate),
                    _styleUpdater = styles!,
                    _applyingStyles = applyingStyles,
                    _root = panel.visualTree,
                    _hierarchyVersion = (System.Func<uint>)System.Delegate.CreateDelegate(
                        typeof(System.Func<uint>), panel, hierarchyVersion),
                    _rootNodeArgument = new[] { LayoutMembers.Resolved.LayoutNode.GetValue(panel.visualTree) },
                };
            }

            internal bool IsCurrent() => _laidOut && _version() == _laidOutVersion;

            internal void Accept() => _laidOutVersion = _version();

            // An unchanged panel version is taken as a layout this class has already brought up to date: the panel
            // moves it on every version change of an element on it, and the update case of
            // UseLayoutEffectLayoutReadTests fails when a layout-dirtying one stops moving it.
            internal bool EnsureLaidOut()
            {
                // MUTANT_SURVIVES(equivalent): a computation over a panel nothing changed on changes nothing.
                // This only spares the reflection calls.
                if (_laidOut && _version() == _laidOutVersion) return true;
                if (!TryApplyStyles()) return false;
                var node = _members.LayoutNode.GetValue(_root);
                if ((bool)_members.Dirty.GetValue(node) && !OnlyLeftDirty(node))
                {
                    _members.Calculate.Invoke(node, s_unbounded);
                    MoveTransforms(_root);
                    // Left dirty for the layout updater, whose visit of the tree sends the GeometryChangedEvents for
                    // the boxes computed above, and which a pick made from a callback runs before hit-testing.
                    // UseLayoutEffectLayoutReadTests fails when the events stop arriving, and RefAttachLayoutCostTests
                    // when such a pick misses an element the computation resized or added.
                    _members.Dirty.SetValue(node, true);
                    _leftDirtyAt = _hierarchyVersion();
                    TakeRootStyle();
                }
                // MUTANT_SURVIVES(equivalent): an unrecorded version only sends the next read past the check above.
                // A read that finds the version where this one left it finds the root clean, or dirty with nothing
                // OnlyLeftDirty compares changed since, so it computes nothing.
                _laidOutVersion = _version();
                // MUTANT_SURVIVES(equivalent): an unrecorded computation only sends each later read past that check.
                // There it computes nothing where the version has not moved, for the reason the one above gives.
                _laidOut = true;
                return true;
            }

            internal bool TryApplyStyles()
            {
                // A commit made from a measure callback runs inside the panel's own computation, which a second one
                // would restart under it. FiberLayoutReflowStateTests refuses a layout where the panel reports it is in one.
                if (_duringLayout()) return false;
                // A CustomStyleResolvedEvent is dispatched from inside the style updater's traversal, which a
                // second traversal would restart under it.
                if ((bool)_applyingStyles.GetValue(_styleUpdater)) return false;
                _styles();
                return true;
            }

            // Whether a dirty root can be read as the mark the last computation left: the root node's new-layout flag,
            // the panel's hierarchy version, the root node's own layout style and the dirty flags of the root's
            // children are as that computation left them. A computation sets the new-layout flag, and the panel's pass
            // clears it on a displayed root. While the root is dirty, a layout change below it marks the
            // elements from it upward until one already marked, the root's child it sits under at the latest; adding,
            // removing or moving one of the root's own children need mark none of them, and moves the hierarchy
            // version; and a write to the root's own size or style marks the root alone. RefAttachLayoutCostTests
            // fails when refs that each write a colour compute the layout more than once, and when a later read
            // misses any of those four changes.
            private bool OnlyLeftDirty(object rootNode)
            {
                if (_hierarchyVersion() != _leftDirtyAt) return false;
                if (!(bool)_members.HasNewLayout.GetValue(rootNode)) return false;
                if (TakeRootStyle()) return false;
                var children = _root.hierarchy;
                for (var i = 0; i < children.childCount; i++)
                {
                    if ((bool)_members.Dirty.GetValue(_members.LayoutNode.GetValue(children[i]))) return false;
                }
                return true;
            }

            // True where the root node's layout style differs from the one the holder kept, which LayoutNode.CopyStyle
            // copies over and marks the holder dirty for; the resize cases of RefAttachLayoutCostTests fail when the
            // two stop being told apart.
            private bool TakeRootStyle()
            {
                var holderNode = _styleHolderNode ??= _members.LayoutNode.GetValue(_styleHolder);
                _members.CopyStyle.Invoke(holderNode, _rootNodeArgument);
                if (!(bool)_members.Dirty.GetValue(holderNode)) return false;
                _members.Dirty.SetValue(holderNode, false);
                return true;
            }

            // Bumps now, over the elements the computation laid out, the transform version the layout updater's visit
            // bumps later for an element whose position changed. The visit still compares against the same last
            // layout and sends the events. UseLayoutEffectLayoutReadTests fails when a moved element's bump is missing.
            private void MoveTransforms(VisualElement element)
            {
                // MUTANT_SURVIVES(equivalent): a subtree the computation left alone holds no element that moved.
                // Its elements' last layout is the layout they still have, so walking it moves no transform.
                if (!(bool)_members.HasNewLayout.GetValue(_members.LayoutNode.GetValue(element))) return;
                var last = (Rect)_members.LastLayout.GetValue(element);
                if (element.layout.position != last.position) _members.IncrementVersion.Invoke(element, _members.Transform);
                var children = element.hierarchy;
                for (var i = 0; i < children.childCount; i++) MoveTransforms(children[i]);
            }
        }
    }
}
