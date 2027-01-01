#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// Editor-only opt-in that double-invokes render and effect commit to
    /// surface impure renders and non-symmetric effect cleanup. Exposed as a single editor-wide switch and
    /// compiled out of player builds entirely.
    /// </summary>
    public static class FiberStrictMode
    {
        /// <summary>
        /// When true, double-invoke is active for every fiber rendered in the Editor. Defaults to false so the
        /// behavior never changes unless a developer (or a test) opts in. Toggle in test setup / teardown to
        /// scope the check to a single fixture.
        /// </summary>
        public static bool Enabled { get; set; }

        /// <summary>
        /// Computes a structural signature of a settled render output for impure-render detection. The signature
        /// captures node kind, key, element identity, and text content recursively; it intentionally ignores
        /// delegate identity (event handlers / ref callbacks are allowed to differ between passes since closures
        /// allocate fresh each render). A divergence between the two passes' signatures indicates the render body
        /// produced different structure on identical hook state, i.e. an impure render.
        /// </summary>
        internal static string ComputeSignature(VNode?[] tree)
        {
            var sb = new StringBuilder();
            try
            {
                AppendTree(sb, tree);
                return sb.ToString();
            }
            catch (Exception)
            {
                // A value whose ToString throws leaves the output unreadable. It is signed as the empty string, which
                // no readable output's signature equals, so an output unreadable on both passes compares equal and one
                // unreadable on one pass is reported as impure. Thrown, it would leave the render the diagnostic runs
                // after: FiberRenderer.DoubleInvokeRenderForStrictMode signs the committed output outside its try.
                return string.Empty;
            }
        }

        private static void AppendTree(StringBuilder sb, VNode?[] tree)
        {
            if (tree == null)
            {
                sb.Append("∅");
                return;
            }
            sb.Append('[');
            for (var i = 0; i < tree.Length; i++)
            {
                if (i > 0) sb.Append(',');
                AppendNode(sb, tree[i]);
            }
            sb.Append(']');
        }

        private static void AppendNode(StringBuilder sb, VNode? node)
        {
            if (node == null) return;
            if (node == null)
            {
                sb.Append("null");
                return;
            }

            switch (node)
            {
                case TextNode text:
                    sb.Append("T(").Append(node.Key).Append('|').Append(text.Text).Append(')');
                    break;
                case ElementNode elem:
                    sb.Append("E(").Append(node.Key).Append('|').Append(elem.ElementType?.Name)
                        .Append('|').Append(elem.Name).Append('|');
                    AppendProps(sb, elem.Props);
                    AppendClassNames(sb, elem.ClassNames);
                    AppendTree(sb, elem.Children);
                    sb.Append(')');
                    break;
                case MotionNode motion:
                    sb.Append("M(").Append(node.Key).Append('|').Append(motion.ElementType?.Name)
                        .Append('|').Append(motion.Name).Append('|');
                    AppendProps(sb, motion.Props);
                    AppendClassNames(sb, motion.ClassNames);
                    AppendTree(sb, motion.Children);
                    sb.Append(')');
                    break;
                case FragmentNode fragment:
                    sb.Append("F(").Append(node.Key).Append('|');
                    AppendTree(sb, fragment.Children);
                    sb.Append(')');
                    break;
                case ComponentNode component:
                    // The child component renders on its own fiber; comparing its identity and props is enough
                    // to detect a structural swap without recursing into its render body.
                    sb.Append("C(").Append(node.Key).Append('|').Append(component.ResolvedIdentity)
                        .Append('|').Append(component.Props).Append(')');
                    break;
                case MemoNode memo:
                    sb.Append("Memo(").Append(node.Key).Append('|');
                    AppendDeps(sb, memo.Dependencies);
                    sb.Append(')');
                    break;
                case PortalNode portal:
                    // Whichever of the three is set names the target. The element's identity has to take
                    // part: a body that evaluates to a fresh container each render is exactly the impurity
                    // this exists to surface, and it now costs a full remount of the portal subtree, since
                    // ReconcileKeying refuses to patch across containers.
                    sb.Append("Portal(").Append(node.Key).Append('|')
                        .Append(portal.TargetId ?? portal.Layer?.ToString()).Append('|')
                        .Append(portal.TargetElement == null
                            ? string.Empty
                            : RuntimeHelpers.GetHashCode(portal.TargetElement).ToString(CultureInfo.InvariantCulture))
                        .Append('|');
                    AppendTree(sb, portal.Children);
                    sb.Append(')');
                    break;
                case WorldSpaceNode worldSpace:
                    sb.Append("WS(").Append(node.Key).Append('|').Append(worldSpace.Position).Append('|')
                        .Append(worldSpace.Rotation).Append('|').Append(worldSpace.PanelSize).Append('|');
                    AppendTree(sb, worldSpace.Children);
                    sb.Append(')');
                    break;
                case SuspenseNode suspense:
                    sb.Append("S(").Append(node.Key).Append('|');
                    AppendTree(sb, suspense.Children);
                    sb.Append(')');
                    break;
                case AnimatePresenceNode presence:
                    sb.Append("AP(").Append(node.Key).Append('|');
                    AppendTree(sb, presence.Children);
                    sb.Append(')');
                    break;
                default:
                    sb.Append(node.GetType().Name).Append('(').Append(node.Key).Append(')');
                    break;
            }
        }

        private static void AppendProps(StringBuilder sb, FiberElementProps? props)
        {
            // Value-bearing content of the element. Impure renders most often diverge here (e.g. a
            // Label whose text is derived from mutated module state), so the signature must capture
            // these alongside the structural shape. Callbacks / events / styles are excluded: they are
            // allocated fresh each render and their identity is not a purity signal.
            sb.Append("p(");
            if (props != null)
            {
                sb.Append(props.Text).Append('|')
                    .Append(props.Tooltip).Append('|')
                    .Append(props.Enabled).Append('|')
                    .Append(props.Visible).Append('|')
                    .Append(props.FieldValue).Append('|')
                    .Append(props.Focusable).Append('|');
                // Data / aria attributes are value-bearing content too, so the signature must capture their
                // VALUES, not just the entry count: an impure render may flip data-[state] from "open" to
                // "closed" (or rewrite aria-[label]) while the count stays constant. Entries are emitted
                // sorted by key so the signal stays independent of a map's non-deterministic iteration order —
                // two equal maps hash identically, while any key OR value difference diverges.
                AppendAttributes(sb, props.Data);
                sb.Append('|');
                AppendAttributes(sb, props.Aria);
            }
            sb.Append(')');
        }

        // Appends an attribute map as a key-sorted "k=v;" run: captures every key and value yet stays
        // independent of the map's iteration order (sorting makes two equal maps produce the same text).
        private static void AppendAttributes(StringBuilder sb, IReadOnlyDictionary<string, string>? attrs)
        {
            sb.Append('a').Append('(');
            if (attrs != null && attrs.Count > 0)
            {
                var keys = new string[attrs.Count];
                var i = 0;
                foreach (var key in attrs.Keys)
                {
                    keys[i++] = key;
                }
                Array.Sort(keys, StringComparer.Ordinal);
                for (var k = 0; k < keys.Length; k++)
                {
                    sb.Append(keys[k]).Append('=').Append(attrs[keys[k]]).Append(';');
                }
            }
            sb.Append(')');
        }

        private static void AppendClassNames(StringBuilder sb, string[] classNames)
        {
            sb.Append('{');
            if (classNames != null)
            {
                for (var i = 0; i < classNames.Length; i++)
                {
                    if (i > 0) sb.Append(' ');
                    sb.Append(classNames[i]);
                }
            }
            sb.Append('}');
        }

        private static void AppendDeps(StringBuilder sb, object?[]? deps)
        {
            sb.Append('<');
            if (deps != null)
            {
                for (var i = 0; i < deps.Length; i++)
                {
                    if (i > 0) sb.Append(' ');
                    sb.Append(deps[i]);
                }
            }
            sb.Append('>');
        }
    }

    // The double invocation React makes of what a commit placed (commitDoubleInvokeEffectsInDEV): for each placed
    // subtree in turn, its layout effects and refs are taken down parents first, then its passive effects, and both are
    // set up again children first. It runs once the commit's passive effects have, or as the commit ends where none are
    // pending.
    internal sealed class StrictMounts
    {
        // A fiber the commit mounted, with the effects its mount queued, or a ref it attached to an element it created.
        private readonly record struct Mounted(ComponentFiber? Fiber, VisualElement? Element,
            List<HookEffectSlot>? Layout = null, List<HookEffectSlot>? Passive = null)
        {
            internal object Node => (object?)Fiber ?? Element!;
        }

        // The component whose render created each element, until a commit leaves nothing waiting.
        private readonly Dictionary<VisualElement, ComponentFiber?> _created = new();

        // What the layout commits have reached, in the order of React's layout phase.
        private readonly List<Mounted> _reached = new();

        // One placed subtree each: its members parents first, and children first.
        private readonly List<(List<Mounted> Down, List<Mounted> Up)> _placed = new();

        // A ref sits on the element itself, which a z-* placeholder or a clip-path wrapper stands in the slot for.
        internal void NoteCreated(ReconcilerContext ctx, VisualElement element, ComponentFiber? owner)
        {
            if (!FiberStrictMode.Enabled) return;
            _created[element] = owner;
            if (ctx.ZLayerPlaceholders.TryGetValue(element, out var real)) _created[element = real] = owner;
            if (ctx.WrapperToInnerMap.TryGetValue(element, out var inner)) _created[inner] = owner;
        }

        internal int Mark => _reached.Count;

        // Read while the mount's effects are still queued: the queued lists, rather than the fiber's registered
        // effects, hold the subscriptions a store hook makes too.
        internal void Reach(ComponentFiber fiber)
        {
            if (!FiberStrictMode.Enabled) return;
            _reached.Add(new Mounted(fiber, null,
                fiber.PendingLayoutEffects is { } layout ? new List<HookEffectSlot>(layout) : null,
                fiber.PendingEffects is { } passive ? new List<HookEffectSlot>(passive) : null));
        }

        internal void Reach(VisualElement element)
        {
            if (_created.ContainsKey(element)) _reached.Add(new Mounted(null, element));
        }

        // Groups what a layout commit reached since mark by the subtree it was placed with, while the tree still reads
        // as that commit left it.
        internal void Gather(ReconcilerContext ctx, int mark, bool nothingWaits)
        {
            if (_reached.Count > mark) Group(ctx, mark);
            if (nothingWaits) _created.Clear();
        }

        private void Group(ReconcilerContext ctx, int mark)
        {
            var mounted = new HashSet<ComponentFiber>();
            var members = new HashSet<object>();
            for (var i = mark; i < _reached.Count; i++)
            {
                // A mount root stands for React's host root, which no commit places.
                if (_reached[i].Fiber is { IsMountRoot: false } fiber) mounted.Add(fiber);
                members.Add(_reached[i].Node);
            }
            var tree = LogicalElementTree.Rent(ctx);
            var groups = new Dictionary<object, List<Mounted>>();
            var order = new List<List<Mounted>>();
            var under = new Dictionary<object, object>();
            for (var i = mark; i < _reached.Count; i++)
            {
                var node = _reached[i].Node;
                var top = node;
                for (var above = Above(tree, node); above != null && IsNew(above, mounted); above = Above(tree, above))
                {
                    top = above;
                    if (!under.ContainsKey(node) && members.Contains(above)) under[node] = above;
                }
                if (!groups.TryGetValue(top, out var group))
                {
                    group = new List<Mounted>();
                    groups[top] = group;
                    order.Add(group);
                }
                group.Add(_reached[i]);
            }
            tree.Return();
            foreach (var up in order) _placed.Add((ParentsFirst(up, under), up));
            _reached.RemoveRange(mark, _reached.Count - mark);
        }

        private bool IsNew(object node, HashSet<ComponentFiber> mounted)
            => node is ComponentFiber fiber ? mounted.Contains(fiber) : _created.ContainsKey((VisualElement)node);

        // What React's fiber for node sits under: the element its component rendered it into, or else the component.
        private object? Above(LogicalElementTree tree, object node)
        {
            if (node is ComponentFiber fiber)
            {
                return tree.RowParentOf(fiber).ElementOrNull() is { } mount && _created.TryGetValue(mount, out var renderer)
                    && ReferenceEquals(renderer, fiber.Parent)
                    ? mount
                    : fiber.Parent;
            }
            var element = (VisualElement)node;
            _created.TryGetValue(element, out var owner);
            return tree.ParentOf(element.AsInstance()).ElementOrNull() is { } parent && _created.TryGetValue(parent, out var above)
                && ReferenceEquals(above, owner)
                ? parent
                : owner;
        }

        // The pre-order of the forest whose post-order is given, each member under the nearest member above it.
        private static List<Mounted> ParentsFirst(List<Mounted> postOrder, Dictionary<object, object> under)
        {
            var children = new Dictionary<object, List<Mounted>>();
            var pending = new Stack<Mounted>();
            var roots = new List<Mounted>();
            foreach (var member in postOrder)
            {
                if (!under.TryGetValue(member.Node, out var parent))
                {
                    roots.Add(member);
                    continue;
                }
                if (!children.TryGetValue(parent, out var list)) children[parent] = list = new List<Mounted>();
                list.Add(member);
            }
            for (var i = roots.Count - 1; i >= 0; i--) pending.Push(roots[i]);
            var result = new List<Mounted>(postOrder.Count);
            while (pending.Count > 0)
            {
                var member = pending.Pop();
                result.Add(member);
                if (!children.TryGetValue(member.Node, out var list)) continue;
                for (var i = list.Count - 1; i >= 0; i--) pending.Push(list[i]);
            }
            return result;
        }

        internal void Run(ReconcilerContext ctx)
        {
            if (_placed.Count == 0) return;
            var placed = _placed.ToArray();
            _placed.Clear();
            ctx.EffectCommitDepth++;
            try
            {
                foreach (var (down, up) in placed) Run(ctx, down, up);
            }
            finally
            {
                ctx.EffectCommitDepth--;
            }
        }

        private static void Run(ReconcilerContext ctx, List<Mounted> down, List<Mounted> up)
        {
            var refs = new Dictionary<VisualElement, (System.Func<VisualElement, System.Action> Callback, ComponentFiber? Owner)>();
            foreach (var (fiber, element, layout, _) in down)
            {
                if (element != null)
                {
                    if (ctx.TakeRefDown(element.AsInstance()) is { } taken) refs[element] = taken;
                }
                else if (IsShown(fiber!))
                {
                    FiberWorkLoop.RunAsMutationOrLayoutWork(
                        (fiber!, layout), static s => TakeLayoutEffectsDown(s.Item1, s.layout));
                }
            }
            foreach (var (fiber, _, _, passive) in down)
            {
                if (fiber != null && IsShown(fiber)) HookEffectExecutor.RunCleanups(fiber, passive);
            }
            foreach (var (fiber, element, layout, _) in up)
            {
                if (element != null)
                {
                    if (refs.TryGetValue(element, out var taken)) ctx.PutRefBack(element.AsInstance(), taken.Callback, taken.Owner);
                }
                else if (IsShown(fiber!))
                {
                    if (FiberLayoutReflow.ReadsLayout(fiber!)) FiberLayoutReflow.LayOutFor(ctx, fiber!);
                    FiberWorkLoop.RunAsMutationOrLayoutWork(
                        (fiber!, layout), static s => SetLayoutEffectsUp(s.Item1, s.layout));
                }
            }
            foreach (var (fiber, _, _, passive) in up)
            {
                if (passive == null || !IsShown(fiber!)) continue;
                HookEffectExecutor.RunFactoriesAndClear(fiber!, new List<HookEffectSlot>(passive));
            }
        }

        private static bool IsShown(ComponentFiber fiber) => fiber.IsMounted && !fiber.LayoutEffectsHidden;

        private static void TakeLayoutEffectsDown(ComponentFiber fiber, List<HookEffectSlot>? layout)
        {
            HookEffectExecutor.RunCleanups(fiber, layout);
            if (fiber.ImperativeHandleSlots == null) return;
            foreach (var slot in fiber.ImperativeHandleSlots) slot.HandleRef?.Set(null);
        }

        private static void SetLayoutEffectsUp(ComponentFiber fiber, List<HookEffectSlot>? layout)
        {
            if (fiber.ImperativeHandleSlots != null)
            {
                foreach (var slot in fiber.ImperativeHandleSlots)
                {
                    slot.NextFactory = slot.Factory;
                    slot.NextHandleRef = slot.HandleRef;
                    slot.NextNeedsRecompute = true;
                }
            }
            HookEffectExecutor.RunFactoriesAndClear(
                fiber, layout == null ? null : new List<HookEffectSlot>(layout),
                withImperativeHandles: true);
        }
    }
}
#endif
