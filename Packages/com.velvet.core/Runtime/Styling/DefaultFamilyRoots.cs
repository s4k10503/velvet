#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Velvet
{
    // VelvetFonts.DefaultFamily written inline on the elements Velvet renders into, for what is under them to inherit,
    // as what is in a page inherits the font-family Tailwind's preflight gives html: the element a tree is mounted on,
    // a layer or world-space panel's root, and each row a same-panel portal puts in its target, whose other children
    // are not Velvet's to restyle. One of them inside another is left to inherit, so a family an element between the
    // two names reaches what is under it.
    //
    // The preflight's rule loses to an author's, so nothing is written on one of them where the font that would show
    // without the write is one an author gave it or an element above it, by a rule of a stylesheet other than a default
    // one or inline (AuthorFont): that font is inherited instead. The rules are asked of the engine's matcher through
    // BorderPreflight.AuthorRuleSets, and where the matcher cannot be built only inline fonts are read. An inline font
    // somebody else wrote on one of them is theirs and stays, as does StyleFontResolver's on a portal row
    // (Overwritten); the value written here is taken back only while it is still the one written here.
    //
    // What decides all of this is read again at each hold, each release and each change to the registry, and, while a
    // default family resolves, at each run of the element's poll (PanelTicker) that finds the stamp of its chain moved.
    internal static class DefaultFamilyRoots
    {
        private sealed class Root
        {
            // Weak, so a tree nobody disposed does not keep the element it was mounted on alive through this.
            public readonly WeakReference<VisualElement> Element;
            public int Holds;
            public readonly long HeldAt = s_heldCount++;

            // Set by the release that took the last hold. s_held keeps the entry until the next prune rather than
            // searching for it, so the release costs the same whatever else is held.
            public bool Released;

            // What the last write here put on the element, or null for a write taking it back.
            public FontAsset? Written;

            // Whether the element is followed from panel to panel, which it is only while a default family resolves and it
            // is held, and the poll on the panel it is on (PanelTicker).
            public bool Followed;
            public PanelTicker.Poll? Poll;
            public int Stamp;
            public readonly Action Tick;

            public Root(VisualElement element)
            {
                Element = new WeakReference<VisualElement>(element);
                Tick = () =>
                {
                    if (!Element.TryGetTarget(out var held)) return;

                    if (ChainStamp(held) != Stamp)
                    {
                        Decide(held, this, DefaultAsset());
                    }
                };
            }

            // Stopped first, since an element held while its ancestor is attaching is on the panel already, and is still
            // to be told of it.
            public void StartPoll(IPanel panel)
            {
                StopPoll();
                Poll = PanelTicker.Start(panel, Tick, 0, onChange: true);
            }

            public void StopPoll() => Poll?.Stop();
        }

        private static readonly ConditionalWeakTable<VisualElement, Root> s_roots = new();
        private static readonly List<Root> s_held = new();
        private static readonly List<Root> s_scoped = new();
        private static readonly Comparison<Root> s_byHeldOrder = static (a, b) => a.HeldAt.CompareTo(b.HeldAt);
        private static long s_heldCount;
        private static int s_pruneAt = 32;
        private static readonly Predicate<Root> s_collected =
            // MUTANT_SURVIVES(equivalent, clause removed): a collected element's entry is skipped by the unscoped loop
            // whether or not it is pruned; pruning keeps the entries of trees nobody disposed from piling up.
            static root => root.Released || !root.Element.TryGetTarget(out _);

        private static readonly string[] s_definition = { "-unity-font-definition" };
        private static readonly string[] s_legacy = { "-unity-font" };

        static DefaultFamilyRoots() => VelvetFonts.FontsChanged += () => Apply();

        // StyleFontResolver wrote element's inline font from its classes, or cleared it: what is there is not this
        // class's to take back, and where it was cleared the default family may be written again.
        internal static void Overwritten(VisualElement element)
        {
            if (!s_roots.TryGetValue(element, out var root)) return;

            root.Written = null;
            Decide(element, root, DefaultAsset());
        }

        internal static IDisposable Hold(VisualElement element)
        {
            if (!s_roots.TryGetValue(element, out var root))
            {
                root = new Root(element);
                s_roots.Add(element, root);
                s_held.Add(root);
            }

            root.Holds++;
            Apply(element);
            return new Release(element, root);
        }

        // No guard against a second Dispose: a MountedTree disposes this on its first Dispose alone, ReconcilerContext
        // drops a portal row's from its table as it releases it, and a panel host's record releases its own once and
        // drops it.
        private sealed class Release : IDisposable
        {
            private readonly VisualElement _element;
            private readonly Root _root;

            public Release(VisualElement element, Root root)
            {
                _element = element;
                _root = root;
            }

            public void Dispose()
            {
                if (--_root.Holds == 0)
                {
                    s_roots.Remove(_element);
                    _root.Released = true;
                    Decide(_element, _root, null);
                }

                Apply(_element);
            }
        }

        private static readonly HashSet<IPanel?> s_panelsHeldOn = new();

        // Every element a tree renders into is held here, so a panel with none held has nothing left for BorderPreflight
        // to watch stylesheets for. Every watched panel is asked about rather than the disposed tree's, which its target
        // may have left before the disposal and which is not the only one its portals reach.
        internal static void StopSheetWatchesWithoutRoots()
        {
            foreach (var root in s_held)
            {
                if (!root.Released && root.Element.TryGetTarget(out var element))
                {
                    s_panelsHeldOn.Add(element.panel);
                }
            }
            BorderPreflight.StopWatchingSheetsExceptOn(s_panelsHeldOn);
            // Emptied so that no panel is kept alive from here.
            s_panelsHeldOn.Clear();
        }

        private static FontAsset? DefaultAsset()
            => VelvetFonts.Resolve(null, VelvetFontWeight.Normal, italic: false).Asset;

        // Decides again each held element a hold or release of scope can change the decision of: scope itself and the
        // elements below it, whose InsideAnother and AuthorFont read scope, in the order they were held. Without a
        // scope, every held element, which is what a change of the default family needs.
        private static void Apply(VisualElement? scope = null)
        {
            var asset = DefaultAsset();
            // MUTANT_SURVIVES(equivalent, boundary): which count prunes moves no decision; a scoped call reads the
            // subtree, not this list.
            if (scope == null || s_held.Count >= s_pruneAt)
            {
                // What the unscoped loop below reads is what this leaves, so a released root is taken out here: it
                // would be decided again, and its element written, otherwise.
                s_held.RemoveAll(s_collected);
                // MUTANT_SURVIVES(equivalent, line removed): the threshold only spaces the prunes of a scoped call.
                s_pruneAt = Math.Max(32, s_held.Count * 2);
            }

            if (scope == null)
            {
                foreach (var root in s_held)
                {
                    if (root.Element.TryGetTarget(out var element))
                    {
                        Decide(element, root, asset);
                    }
                }

                return;
            }

            s_scoped.Clear();
            CollectHeldAtOrUnder(scope);
            s_scoped.Sort(s_byHeldOrder);
            foreach (var root in s_scoped)
            {
                if (root.Element.TryGetTarget(out var element))
                {
                    Decide(element, root, asset);
                }
            }

            s_scoped.Clear();
        }

        // Read off the subtree rather than tested root by root, so a hold costs what its own rows are rather than
        // every element held.
        private static void CollectHeldAtOrUnder(VisualElement element)
        {
            if (s_roots.TryGetValue(element, out var root)) s_scoped.Add(root);
            var count = ChildListWrites.HierarchyCount(element);
            for (var i = 0; i < count; i++)
            {
                CollectHeldAtOrUnder(ChildListWrites.HierarchyChild(element, i));
            }
        }

        private static void Decide(VisualElement element, Root root, FontAsset? asset)
        {
            Write(element, root, asset == null || InsideAnother(element) || AuthorFont(element) ? null : asset);
            if (asset == null)
            {
                Unfollow(element, root);
                return;
            }

            // MUTANT_SURVIVES(equivalent, line removed): with no stamp kept, each run decides again and writes what
            // the last decision wrote; keeping it is what lets a run that finds nothing moved allocate nothing.
            root.Stamp = ChainStamp(element);
            Follow(element, root);
        }

        private static readonly EventCallback<AttachToPanelEvent, Root> s_onAttached =
            static (evt, root) => root.StartPoll(evt.destinationPanel);

        private static readonly EventCallback<DetachFromPanelEvent, Root> s_onDetached =
            static (_, root) => root.StopPoll();

        private static void Follow(VisualElement element, Root root)
        {
            if (root.Followed) return;

            root.Followed = true;
            element.RegisterCallback(s_onAttached, root);
            element.RegisterCallback(s_onDetached, root);
            if (element.panel != null) root.StartPoll(element.panel);
        }

        private static void Unfollow(VisualElement element, Root root)
        {
            root.Followed = false;
            element.UnregisterCallback(s_onAttached);
            element.UnregisterCallback(s_onDetached);
            root.StopPoll();
        }

        private static void Write(VisualElement element, Root root, FontAsset? asset)
        {
            var inline = element.style.unityFontDefinition;
            // LineBoxFont shows the element's font through a copy of it, which is the write here where it copies that,
            // and stands for no inline value where it copies an inherited one.
            var shown = inline.value.fontAsset;
            var source = LineBoxFont.SourceOf(shown);
            var ours = root.Written != null && (shown == root.Written || source == root.Written);
            if (!ours && inline.keyword != StyleKeyword.Null
                && (asset == null || !LineBoxFontOwner.CopiesInherited(element))) return;
            // Written again over its own copy, the copy would be made again, and the write after it, at every update.
            if (ours && source != null && source == asset) return;

            root.Written = asset;
            element.style.unityFontDefinition = asset == null
                ? new StyleFontDefinition(StyleKeyword.Null)
                : new StyleFontDefinition(FontDefinition.FromSDFFont(asset));
            InlineFontLedger.Wrote(element, asset);
        }

        private static bool InsideAnother(VisualElement element)
        {
            for (var ancestor = element.hierarchy.parent; ancestor != null; ancestor = ancestor.hierarchy.parent)
            {
                if (s_roots.TryGetValue(ancestor, out _)) return true;
            }

            return false;
        }

        // Whether the font that would show on element without the write here is an author's: a definition a rule gives
        // element or an element above it, or that an ancestor holds inline (the element's own is Write's to keep); or a
        // legacy Font so given, or held inline on element itself, where no definition applies there or is inherited
        // into it, since UI Toolkit draws a definition ahead of a legacy Font.
        private static bool AuthorFont(VisualElement element)
        {
            for (var link = element; link != null; link = link.hierarchy.parent)
            {
                if (link != element && link.style.unityFontDefinition.keyword != StyleKeyword.Null) return true;
                if (BorderPreflight.AuthorRuleSets(link, s_definition) == true) return true;
                if (Defined(element, link)) continue;
                if (link.style.unityFont.keyword != StyleKeyword.Null) return true;
                if (BorderPreflight.AuthorRuleSets(link, s_legacy) == true) return true;
            }

            return false;
        }

        // Whether a font definition applies at link or is inherited into it, the one written here on element aside.
        private static bool Defined(VisualElement element, VisualElement link)
        {
            var definition = link != element
                ? link.resolvedStyle.unityFontDefinition
                : StyleCascade.RulesFontDefinition(element)
                    ?? element.hierarchy.parent?.resolvedStyle.unityFontDefinition
                    ?? default;
            return definition != default;
        }

        // What the decision reads off the chain from element up: each element, its name, classes, stylesheets and
        // matched rules, which a pseudo-state moves, and its inline font. Read at every run of the poll, so nothing
        // here allocates once each element of the chain and each of its stylesheets has been read before, where
        // StyleCascade.RulesHash reads through its compiled accessor.
        private static int ChainStamp(VisualElement element)
        {
            var stamp = 0;
            for (var link = element; link != null; link = link.hierarchy.parent)
            {
                var style = link.style;
                var definition = style.unityFontDefinition;
                stamp = HashCode.Combine(stamp, link, link.name, (int)definition.keyword, definition.value.fontAsset,
                    definition.value.font, (int)style.unityFont.keyword, style.unityFont.value);
                stamp = HashCode.Combine(stamp, StyleCascade.RulesHash(link));
                stamp = VelvetStyleUtilities.ClassStamp(stamp, link);
                for (var i = 0; i < link.styleSheets.count; i++)
                {
                    stamp = VelvetStyleUtilities.SheetStamp(stamp, link.styleSheets[i]);
                }
            }

            return stamp;
        }
    }
}
