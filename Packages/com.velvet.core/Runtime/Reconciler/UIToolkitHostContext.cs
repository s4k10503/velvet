#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // What host code alone reads for one mounted tree, a section to each feature.
    internal sealed class UIToolkitHostContext
    {
        internal DragAndDropState DragAndDrop { get; } = new();
        internal StylingState Styling { get; } = new();
    }

    internal sealed class StylingState
    {
        // Each element's own parsed text-transform, text-decoration, whitespace and leading
        // (StyleTextEffectResolver), which the cascade reads.
        public ElementSideTable<TextEffect> TextEffects { get; } = new();

        // Two of the three per-child claim tables, the third being ChildVariantOwners below —
        // StyleChildOwnership owns why they exist and why they are split by property domain rather than by
        // manipulator. Each is enrolled because its value is a claim marker: the manipulators' own lifetimes are
        // held elsewhere, so dropping the entry is the whole of a claim's teardown.
        //
        // The child's own box — the margins StyleGapManipulator writes, and the width plus four margins
        // StyleGridManipulator writes. Shared by those two because a grid container and a gap container
        // write the same margin slots on whichever child they hold.
        public ElementSideTable<Manipulator> ChildBoxOwners { get; } = new();

        // The divider border StyleDivideManipulator writes on a child, along with the dashed-stroke paint
        // binding that rides on the same edge.
        public ElementSideTable<Manipulator> ChildDividerOwners { get; } = new();

        // The RelationalSourceSets hooking each relational source element (see RelationalSourceSet).
        public Dictionary<VisualElement, List<RelationalSourceSet>> RelationalVariantSources { get; } = new();

        // Elements this context put children into, or may have changed a pointer-events utility under, since the
        // pointer-events scopes were last walked: the element each top-level pass reconciled into, each Portal
        // target a mount or patch reconciled into, and the mount target and Portal targets a request outside a pass
        // names (PointerEventsScope.NoteReconciledInto). Every walk (PointerEventsScope.WalkAll) empties it.
        public HashSet<VisualElement> PointerEventsAnchors { get; } = new();

        public Dictionary<VisualElement, StyleGestureClassManipulator> GestureManipulators { get; } = new();
        public Dictionary<VisualElement, StyleVariantManipulator> VariantManipulators { get; } = new();
        public Dictionary<VisualElement, StyleConditionalVariantManipulator> ConditionalVariantManipulators { get; } = new();
        public Dictionary<VisualElement, StyleContainerVariantManipulator> ContainerVariantManipulators { get; } = new();
        public Dictionary<VisualElement, StyleRelationalVariantManipulator> RelationalVariantManipulators { get; } = new();

        // Structural variants (first:/last:/odd:/even:/only:/[&:nth-child(N)]:) declared on a CHILD but
        // evaluated against its position among siblings. Each such child registers its parsed rules here at
        // config time; the container's post-children pass (ApplyStructuralVariants) re-derives every rule's
        // match from the live sibling order. Cleared on element cleanup / reconciler dispose.
        public ElementSideTable<List<(StyleStructuralKind Kind, int N, string[] Payloads,
            int[] Declarations, long Priority)>> StructuralVariants { get; } = new();

        // has-[:checked]: / has-[:focus]: — an element styled by an event-driven descendant condition. The
        // manipulator lives on the element and listens to bubbling descendant events (ChangeEvent<bool> for
        // checked, FocusIn/Out for focus-within). Mirrors VariantManipulators. The has-[.class]: form is NOT
        // here — it is a side-table (HasClassVariants) re-evaluated by the container post-children pass.
        public Dictionary<VisualElement, StyleHasVariantManipulator> HasVariantManipulators { get; } = new();

        // What RelationalTreeWatch's poll asks for a checked value (ICheckedReader): the bool control of each checked:
        // consumer, each bool control or source a stacked checked or peer-checked inner hooks, every bool source a peer
        // binding hooks whatever its payloads, and each has-[:checked]: element whose last scan found a control under it.
        public HashSet<ICheckedReader> CheckedReaders { get; } = new();

        // has-[.class]: — an element styled when one of its DESCENDANTS carries the named class. Unlike the
        // event-driven has- forms there is no signal to listen to, so each such element registers its parsed
        // (className, payload) rules here at config time; the element's own post-children pass
        // (ApplyHasClassVariants, the same hook ApplyStructuralVariants uses but with the element as subject)
        // re-derives every rule from a fresh descendant query, so a child added / removed re-derives it.
        // Cleared on element cleanup / reconciler dispose.
        public ElementSideTable<List<FiberNodePatcher.HasClassRule>> HasClassVariants { get; } = new();

        // data-[key=value]: / data-[key]: / aria-[...]: — an element styled by its OWN carried attribute
        // values (UI Toolkit has no HTML attributes, so the element supplies them via the Data / Aria props).
        // Two side-tables, both keyed by the element:
        //   DataAttributes — the live attribute store, namespaced by an "data:"/"aria:" key prefix so one map
        //     holds both families. Updated on mount and on the props (DiffProps) path; the single source the
        //     variant matches against.
        //   AttributeVariants — the parsed (namespace, key, expectedValue, payload) rules, registered at
        //     config time from the class list, re-evaluated against DataAttributes whenever the class list OR
        //     the attribute store changes. There is no UI-Toolkit signal to listen to (no attribute-changed
        //     event), so the props path drives the re-evaluation, mirroring the has-[.class]: side-table.
        // Both cleared on element cleanup / reconciler dispose.
        public ElementSideTable<Dictionary<string, string>> DataAttributes { get; } = new();
        public ElementSideTable<List<(StyleAttributeNamespace Ns, string Key, string? ExpectedValue,
            string[] Payloads, int[] Declarations)>> AttributeVariants { get; } = new();

        // supports-[prop:value]: — an element styled by a CSS feature query. UI Toolkit targets one fixed
        // engine, so a feature query is STATIC: a well-formed token is always-applied (see
        // StyleSupportsVariantClass). There is no reactive signal and nothing to re-derive, so this table
        // exists only to remember the applied payloads: it is written once at config time (payload applied
        // immediately, always-on) and read solely so a later class-list change can clear the prior payload
        // before re-deriving. Cleared on element cleanup / reconciler dispose.
        public ElementSideTable<List<(string[] Payloads, int[] Declarations)>> SupportsVariants { get; } = new();

        // The element's own custom-property tokens as FiberNodePatcher.ApplyCustomPropertyConfig last applied them,
        // so a class-list change toggles only the ones that moved. Cleared on element cleanup / reconciler dispose.
        public ElementSideTable<List<(string Core, long Priority, int Declaration, int Order)>> CustomPropertyClasses { get; } = new();

        // text-transform / text-decoration / whitespace-pre-line / leading-* (uppercase / underline / … / the
        // pre-line collapse / line-height). UI Toolkit has no property for any of them, so they are realised
        // in the string the leaf shows (StyleTextEffectResolver). TextEffects holds each element's OWN
        // parsed effect (the cascade source, now four axes — Leading rides the same table, see LeadingUnit);
        // TextRawText holds the text the app gave, captured at the text-set seams so the effect re-applies
        // idempotently. TextWhitespaceOwned is set-shaped (a Dictionary with a trivial bool
        // value): presence means this element's CURRENT inline style.whiteSpace was written by the resolver
        // itself, so a later resolve that writes nothing clears only what the resolver owns — never a
        // value set directly by other means (e.g. a refCallback, a pattern the framework treats as legitimate
        // — see ReconcilerContext.RefCallbacks). All of them are pure (teardown = Remove(element)).
        public ElementSideTable<string> TextRawText { get; } = new();
        public ElementSideTable<bool> TextWhitespaceOwned { get; } = new();

        // The string a text leaf shows when the resolver has handed the engine one other than the leaf's text
        // (StyleTextEffectResolver.ShowText), with the text it was made from. Absent while the leaf shows its
        // text. Pure too.
        public ElementSideTable<(string Raw, string Shown)> TextRendered { get; } = new();

        // Pure, and set-shaped like TextWhitespaceOwned: presence means the reconciler made this
        // element for a TextNode, so its own reconcile applies no class of its own — ever, not merely not
        // yet. That is what lets the variant re-sync resolve a parent's [&>*]: payload for it from the
        // payload alone: for every other element an absent reconciled array means "its own pass has not run
        // yet", and resolving without it would overwrite the font or leading that element declares. Written
        // at the TextNode text-set seam (StyleTextEffectResolver.OnTextSet), which the Text-prop seam
        // (CaptureRaw) deliberately does not share.
        public ElementSideTable<bool> TextNodeElements { get; } = new();

        // The claims on the [&>*]: walk's payload, beside the two per-child claim tables above. An arbitrary
        // payload does not need the two containers to carry the same token: an inline layer is keyed by property and
        // priority, so [&>*]:w-[8px] takes [&>*]:w-[12px]'s layer away.
        public ElementSideTable<Manipulator> ChildVariantOwners { get; } = new();

        // The one table for this subsystem that is NOT pure, backing the Decoration axis's Overline value
        // specifically:
        // UI Toolkit rich text has no overline tag (unlike Underline/LineThrough, which rewrite the string
        // with <u>/<s>), so Overline is realised as a generateVisualContent PAINT binding on the leaf
        // TextElement instead — see TextOverlineBinding / TextOverlineSilhouette. Unlike the pure
        // tables above, an entry here owns a live delegate subscription (like ReconcilerContext's ShadowBindings and
        // BorderStyleBindings), so it is deliberately NOT enrolled —
        // FiberElementCleaner detaches the callback explicitly before an element is torn down or returned to
        // the pool, mirroring exactly how those paint bindings are swept.
        public Dictionary<VisualElement, TextOverlineBinding> TextOverlineBindings { get; } = new();

        // Elements declaring an em or percentage leading-[…], each with the probe reading its font size. Not
        // pure for the reason TextOverlineBindings is not: an entry owns live callbacks, which
        // FiberElementCleaner detaches.
        public Dictionary<VisualElement, LeadingLengthProbe> LeadingLengthProbes { get; } = new();

        // Text leaves whose shown string differs from their text, each with the callback that notices what it
        // was built under moving (TextShownWatch). Not pure for the same reason: FiberElementCleaner detaches it.
        public Dictionary<VisualElement, TextShownWatch> TextShownWatches { get; } = new();

        public Dictionary<VisualElement, StyleCompositeFlowManipulator> CompositeFlowManipulators { get; } = new();

        // The line-breaking manipulator of each text leaf whose resolved text-wrap-style is balance or pretty
        // (StyleTextEffectResolver attaches it). Mirrors ReconcilerContext.GapManipulators / GridManipulators; removed on
        // cleanup / dispose.
        public Dictionary<VisualElement, StyleTextBalanceManipulator> TextBalanceManipulators { get; } = new();
        // The automatic minimum size of a text flex item, one per Label / Button the reconciler creates.
        // Removed on cleanup / dispose like the manipulators above.
        public Dictionary<VisualElement, StyleFlexMinSizeManipulator> FlexMinSizeManipulators { get; } = new();

        internal void RescanFlexMinSize(VisualElement element)
        {
            if (FlexMinSizeManipulators.TryGetValue(element, out var manipulator))
            {
                manipulator.Rescan();
            }
        }
        // Each element whose own class list carries pointer-events-none or pointer-events-auto. Not a pure
        // side-table: a scope holds picking off across a subtree, released on cleanup / dispose.
        public Dictionary<VisualElement, PointerEventsScope> PointerEventsScopes { get; } = new();
        // Above zero from the start of Reconciler.FinishTopLevelPass until the pointer-events walk near its end. In
        // that span SharedReconcileDepth is already back at zero, while the relational retarget can still toggle
        // payloads that request a walk (PointerEventsScope.RequestSyncAll).
        internal int PointerEventsWalkHeld { get; set; }

        // The family each element's font layer named or inherited (FiberFontScope). Families is a pure side-table,
        // enrolled below. Inheritors is not, for the reason TextOverlineBindings is not: an entry holds a class, a sheet
        // and a callback on its element, which FiberElementCleaner and Reconciler.Dispose take off (Forget, ForgetAll).
        internal FiberFontScope FontScope { get; } = new();

        // The theme names this mount's sheets declare (StyleThemeTokens), null before the first reading.
        internal StyleThemeTokens.Scope? ThemeScope { get; set; }

        // The class list last written to each element holding a class a theme variable can reach.
        internal ElementSideTable<StyleThemeTokens.ThemedClassList> ThemedClasses { get; } = new();

        internal void Enroll(ElementSideTables pure)
        {
            pure.Enroll(TextEffects);
            pure.Enroll(ChildBoxOwners);
            pure.Enroll(ChildDividerOwners);
            pure.Enroll(StructuralVariants);
            pure.Enroll(HasClassVariants);
            pure.Enroll(DataAttributes);
            pure.Enroll(AttributeVariants);
            pure.Enroll(SupportsVariants);
            pure.Enroll(CustomPropertyClasses);
            pure.Enroll(TextRawText);
            pure.Enroll(TextWhitespaceOwned);
            pure.Enroll(TextRendered);
            pure.Enroll(TextNodeElements);
            pure.Enroll(ChildVariantOwners);
            pure.Enroll(FontScope.Families);
            pure.Enroll(ThemedClasses);
        }
    }

    internal sealed class DragAndDropState
    {
        // Drag-and-drop registries (V.DndContext / V.Draggable / V.Droppable / V.DragOverlay), keyed by
        // the carrying element. None are pure side-tables: the draggable binding owns a registered
        // pointer-down armer, the overlay owns forced inline picking/position state, and all four are
        // torn down explicitly by FiberElementCleaner and swept by Release.
        public Dictionary<VisualElement, DndScopeBinding> DndScopeBindings { get; } = new();
        public Dictionary<VisualElement, DndDraggableBinding> DraggableBindings { get; } = new();
        public Dictionary<VisualElement, DndDroppableBinding> DroppableBindings { get; } = new();
        // Next DndDroppableBinding.Order; only ever increases.
        public long NextDroppableOrder;
        public Dictionary<VisualElement, DndOverlayBinding> DragOverlayBindings { get; } = new();
        // Elements carrying FiberElementProps.NoDrag. A side-table only: nothing is written to the element.
        public HashSet<VisualElement> NoDragElements { get; } = new();

        internal void Release(ReconcilerContext ctx)
        {
            foreach (var (element, binding) in DraggableBindings)
            {
                DndDraggableDriver.Detach(element, binding, ctx);
            }
            DraggableBindings.Clear();
            foreach (var (element, _) in DragOverlayBindings)
            {
                DndOverlayDriver.Detach(element, ctx);
            }
            DragOverlayBindings.Clear();
            DndScopeBindings.Clear();
            DroppableBindings.Clear();
            // MUTANT_SURVIVES(equivalent, line removed): the set is read only by DndActiveDrag.Offer and the walk
            // it calls, reached only from a draggable's sensor offers; the loop above detaches every offer still registered, and
            // Reconcile returns on the context marked disposed at the top of Dispose, so none attaches
            // again. The clear only drops references to elements the unmount cleaner did not reach.
            NoDragElements.Clear();
        }
    }
}
