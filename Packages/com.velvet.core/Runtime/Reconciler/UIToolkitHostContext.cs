#nullable enable
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // What host code alone reads for one mounted tree, a section to each feature.
    internal sealed class UIToolkitHostContext
    {
        internal OccupantState Occupants { get; } = new();
        internal DragAndDropState DragAndDrop { get; } = new();
        internal StylingState Styling { get; }
        internal StackedVariants StackedVariants { get; }
        internal VariantGates VariantGates { get; }
        internal PaintState Paint { get; } = new();
        internal SceneState Scene { get; } = new();
        internal MotionState Motion { get; }
        internal ElementsState Elements { get; }
        internal FocusState Focus { get; } = new();
        internal LayoutIdState LayoutId { get; } = new();
        internal ZLayerState ZLayers { get; } = new();
        internal PanelState Panels { get; }

        internal UIToolkitHostContext(ReconcilerContext ctx)
        {
            Panels = new PanelState(ctx);
            Elements = new ElementsState(ctx.BatchScheduler);
            Motion = new MotionState(ctx);
            Styling = new StylingState(ctx);
            StackedVariants = new StackedVariants(ctx);
            VariantGates = new VariantGates(ctx);
        }

        internal void Enroll(ElementSideTables tables)
        {
            Styling.Enroll(tables);
            Paint.Enroll(tables);
            Motion.Enroll(tables);
            tables.Enroll(VariantGates.VariantGateClasses);
            LayoutId.Enroll(tables);
            tables.Enroll(DragAndDrop.NoDragElements);
            ZLayers.Enroll(tables);
            EnrollReleased(tables);
        }

        // The tables whose entries hold something on their element, in the order its teardown lets go of them.
        private void EnrollReleased(ElementSideTables tables)
        {
            const TeardownStage variants = TeardownStage.Variants;
            EnrollManipulators(tables, Styling.GestureManipulators, variants);
            EnrollManipulators(tables, Styling.VariantManipulators, variants);
            EnrollManipulators(tables, Styling.ConditionalVariantManipulators, variants);
            EnrollManipulators(tables, Styling.ContainerVariantManipulators, variants);
            EnrollManipulators(tables, Styling.RelationalVariantManipulators, variants);
            EnrollManipulators(tables, Styling.HasVariantManipulators, variants);

            const TeardownStage layout = TeardownStage.Layout;
            EnrollManipulators(tables, Styling.GapManipulators, layout);
            EnrollManipulators(tables, Styling.CompositeFlowManipulators, layout);
            EnrollManipulators(tables, Styling.DivideManipulators, layout);
            EnrollManipulators(tables, Styling.GridManipulators, layout);
            EnrollManipulators(tables, Styling.TextBalanceManipulators, layout);
            EnrollManipulators(tables, Styling.FlexMinSizeManipulators, layout);
            EnrollManipulators(tables, Styling.ChildVariantManipulators, layout);
            tables.Enroll(Styling.PointerEventsScopes, layout, static (_, _, scope) => scope.Release());

            const TeardownStage paint = TeardownStage.Paint;
            tables.Enroll(Paint.ShadowBindings, paint, static (_, element, binding) => BoxShadowSilhouette.Detach(element, binding));
            tables.Enroll(Paint.ClipPathBindings, paint, static (_, element, binding) =>
            {
                // Off a panel no DetachFromPanelEvent comes to release the image.
                binding.DisposeImage();
                if (binding.OnGeometry != null) element.UnregisterCallback(binding.OnGeometry);
            });
            tables.Enroll(Paint.RingBindings, paint, static (_, element, binding) => RingOverlay.Detach(element, binding));
            tables.Enroll(Paint.BackdropBindings, paint, static (_, element, binding) => BackdropFilterLayer.Detach(element, binding));
            tables.Enroll(Paint.BorderStyleBindings, paint,
                static (_, element, binding) => BorderStyleSilhouette.Detach(element, binding));
            // Keyed by the divided child, which can leave without its container's manipulator running again.
            tables.Enroll(Styling.DivideDashBindings, paint, static (_, element, binding) => DivideDashPainter.Detach(element, binding));
            tables.Enroll(Styling.TextOverlineBindings, paint,
                static (_, element, binding) => TextOverlineSilhouette.Detach(element, binding));
            tables.Enroll(Styling.LeadingLengthProbes, paint,
                static (context, element, probe) => LeadingLengthProbe.Detach((ReconcilerContext)context, element, probe));
            tables.Enroll(Styling.TextShownWatches, paint,
                static (context, element, _) => TextShownWatch.Detach((ReconcilerContext)context, element));

            const TeardownStage drivers = TeardownStage.Drivers;
            tables.Enroll(Paint.GradientBackgrounds, drivers, static (_, element, binding) =>
            {
                GradientBackground.Detach(element, binding);
                GradientBackground.Clear(element);
            });
            tables.Enroll(Paint.AnimationBindings, drivers, static (_, element, binding) => StyleAnimateDriver.Detach(element, binding));
            tables.Enroll(Paint.FilterTransitionBindings, drivers,
                static (_, element, binding) => StyleFilterTransitionDriver.Detach(element, binding));
            tables.Enroll(Scene.SceneViewBindings, drivers, static (_, element, binding) => SceneViewDriver.Detach(element, binding));
            tables.Enroll(Scene.ParticlesBindings, drivers, static (_, element, binding) => ParticlesDriver.Detach(element, binding));
            tables.Enroll(Scene.AnchoredBindings, drivers, static (_, element, binding) => AnchoredDriver.Detach(element, binding));

            const TeardownStage dragAndDrop = TeardownStage.DragAndDrop;
            tables.Enroll(DragAndDrop.DndScopeBindings, dragAndDrop,
                static (context, element, _) => DndScopeDriver.Detach(element, (ReconcilerContext)context));
            tables.Enroll(DragAndDrop.DraggableBindings, dragAndDrop,
                static (context, element, binding) => DndDraggableDriver.Detach(element, binding, (ReconcilerContext)context));
            tables.Enroll(DragAndDrop.DroppableBindings, dragAndDrop,
                static (context, element, _) => DndDroppableDriver.Detach(element, (ReconcilerContext)context));
            tables.Enroll(DragAndDrop.DragOverlayBindings, dragAndDrop,
                static (context, element, _) => DndOverlayDriver.Detach(element, (ReconcilerContext)context));
        }

        private static void EnrollManipulators<T>(ElementSideTables tables, ElementSideTable<T> table, TeardownStage stage)
            where T : class, IManipulator
            => tables.Enroll(table, stage, static (_, element, manipulator) => element.RemoveManipulator(manipulator));
    }

    // What stands in the slot of another element: a wrapper around it, or the placeholder of one in a z layer. Two
    // tables, since a wrapped element can be in a z layer as well and some readers want its wrapper.
    internal sealed class OccupantState
    {
        // Wrapper -> the element inside it, for a clip wrapper and a wrapElement one.
        public WalkTable<VisualElement, VisualElement> WrapperToInnerMap { get; } = new();

        // Placeholder -> real element, for a slot whose element FiberZLayerCoordinator relocated within its parent.
        // FiberElementCleaner's CleanupKeptElsewhere consults this (keyed by the PLACEHOLDER, which is what a
        // slot removal or subtree teardown reaches) to tear down the real element. NOT a pure side-table: removing
        // an entry here always accompanies retiring the real element.
        public WalkTable<VisualElement, VisualElement> ZLayerPlaceholders { get; } = new();

        // The element FiberElementCleaner.RemoveElement is tearing down while nothing pools it afterwards: it and
        // everything below it are left to the collector. Null for every other teardown.
        internal VisualElement? DiscardedSubtreeRoot { get; set; }

        // Whether element is below the root of a discarded teardown, as opposed to being that root: a callback
        // registered on it, or on a parent inside the subtree, goes with the subtree, where the root's parent
        // outlives the removal.
        internal bool IsBelowDiscardedRoot(VisualElement element)
        {
            var root = DiscardedSubtreeRoot;
            return root != null && !ReferenceEquals(element, root) && root.Contains(element);
        }
    }

    internal sealed class StylingState
    {
        internal StylingState(ReconcilerContext ctx) => RelationalTreeWatch = new RelationalTreeWatch(ctx);

        // The panels this context renders onto, followed for the changes its own passes do not make.
        public RelationalTreeWatch RelationalTreeWatch { get; }

        public ElementSideTable<StyleGapManipulator> GapManipulators { get; } = new();
        public ElementSideTable<StyleDivideManipulator> DivideManipulators { get; } = new();
        public ElementSideTable<StyleGridManipulator> GridManipulators { get; } = new();

        // Per-divided-child dashed / dotted divider paint (divide-dashed / divide-dotted), keyed by the CHILD
        // element (not the container) — the divider is painted on the child's own generateVisualContent, since
        // a container paints BEHIND its children. Attached / updated by StyleDivideManipulator;
        // FiberElementCleaner detaches it per child (so a keyed-list reorder recycling one child is still
        // caught) and Reconciler.Dispose sweeps the rest.
        public ElementSideTable<DivideDashChildBinding> DivideDashBindings { get; } = new();
        // [&>*]:<utility> child-combinator variant — a manipulator on the CONTAINER that applies the wrapped
        // payload to each direct child. Mirrors GapManipulators / DivideManipulators; removed on cleanup /
        // dispose. The per-child stacked manipulators a state-variant payload spawns live in
        // StackedVariantManipulators (keyed by the child) and are swept with each child, not here.
        public ElementSideTable<StyleChildVariantManipulator> ChildVariantManipulators { get; } = new();

        // Above zero while the children of a container carrying a [&>*]: token are being reconciled, so that each
        // element made or patched there is recorded for the re-sync the container's payload raises
        // (FiberNodePatcher.RecordVariantGateSource). Nested containers raise it further; it is a superset of the
        // direct children, which costs a record per descendant and nothing else.
        internal int ChildVariantHostDepth;

        // Whether parent, as a reconcile target, is the child container of an element that carries a manipulator.
        internal bool HostsChildVariant(VisualElement? parent)
        {
            if (ChildVariantManipulators.Count == 0 || parent == null)
            {
                return false;
            }
            if (ChildVariantManipulators.ContainsKey(parent))
            {
                return true;
            }
            var owner = ElementLists.Above(parent);
            for (var level = 0; owner != null && level < 4; level++, owner = ElementLists.Above(owner))
            {
                if (ChildVariantManipulators.ContainsKey(owner)
                    && ReferenceEquals(FiberNodePatcher.GetChildContainer(owner), parent))
                {
                    return true;
                }
            }
            return false;
        }

        // What FiberNodePatcher.RestyleTreeAround was asked to re-derive while this context's pass was open, which the
        // end of the pass does once its writes have applied (Reconciler.FinishPass).
        internal HashSet<VisualElement> TreeRestyleSeeds { get; } = new();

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
        public ElementSideTable<List<RelationalSourceSet>> RelationalVariantSources { get; } = new();

        // Elements this context put children into, or may have changed a pointer-events utility under, since the
        // pointer-events scopes were last walked: the element each top-level pass reconciled into, each Portal
        // target a mount or patch reconciled into, and the mount target and Portal targets a request outside a pass
        // names (PointerEventsScope.NoteReconciledInto). Every walk (PointerEventsScope.WalkAll) empties it.
        public HashSet<VisualElement> PointerEventsAnchors { get; } = new();

        public ElementSideTable<StyleGestureClassManipulator> GestureManipulators { get; } = new();
        public ElementSideTable<StyleVariantManipulator> VariantManipulators { get; } = new();
        public ElementSideTable<StyleConditionalVariantManipulator> ConditionalVariantManipulators { get; } = new();
        public ElementSideTable<StyleContainerVariantManipulator> ContainerVariantManipulators { get; } = new();
        public ElementSideTable<StyleRelationalVariantManipulator> RelationalVariantManipulators { get; } = new();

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
        public ElementSideTable<StyleHasVariantManipulator> HasVariantManipulators { get; } = new();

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

        // UI Toolkit rich text has no overline tag (unlike Underline/LineThrough, which rewrite the string
        // with <u>/<s>), so Overline is realised as a generateVisualContent paint binding on the leaf
        // TextElement instead (TextOverlineSilhouette).
        public ElementSideTable<TextOverlineBinding> TextOverlineBindings { get; } = new();

        // Elements declaring an em or percentage leading-[…], each with the probe reading its font size.
        public ElementSideTable<LeadingLengthProbe> LeadingLengthProbes { get; } = new();

        // Text leaves whose shown string differs from their text, each with the callback that notices what it
        // was built under moving (TextShownWatch).
        public ElementSideTable<TextShownWatch> TextShownWatches { get; } = new();

        public ElementSideTable<StyleCompositeFlowManipulator> CompositeFlowManipulators { get; } = new();

        // The line-breaking manipulator of each text leaf whose resolved text-wrap-style is balance or pretty
        // (StyleTextEffectResolver attaches it). Mirrors StylingState.GapManipulators / GridManipulators; removed on
        // cleanup / dispose.
        public ElementSideTable<StyleTextBalanceManipulator> TextBalanceManipulators { get; } = new();
        // The automatic minimum size of a text flex item, one per Label / Button the reconciler creates.
        // Removed on cleanup / dispose like the manipulators above.
        public ElementSideTable<StyleFlexMinSizeManipulator> FlexMinSizeManipulators { get; } = new();

        internal void RescanFlexMinSize(VisualElement element)
        {
            if (FlexMinSizeManipulators.TryGetValue(element, out var manipulator))
            {
                manipulator.Rescan();
            }
        }
        // Each element whose own class list carries pointer-events-none or pointer-events-auto. Not a pure
        // side-table: a scope holds picking off across a subtree, released on cleanup / dispose.
        public ElementSideTable<PointerEventsScope> PointerEventsScopes { get; } = new();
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

    internal sealed class PaintState
    {
        // Per-element box-shadow bookkeeping for the shadow-* className layer, keyed by the element
        // itself — the shadow needs NO structural wrapper. Like gradient, the shadow is painted
        // by the element's own generateVisualContent (BoxShadowSilhouette draws the baked shadow texture
        // BEHIND the content, bleeding outside the box), so it composes as a paint, not a wrapper —
        // matching CSS box-shadow (non-structural: it neither alters layout nor escapes a transform on the
        // element). Maintained by FiberNodePatcher's shadow methods and torn down by FiberElementCleaner.
        public ElementSideTable<BoxShadowBinding> ShadowBindings { get; } = new();

        // Per-element clip-path bookkeeping for the clip-path-* className layer, keyed by the INNER
        // (real) element. An entry means the element is wrapped in a stencil-masking clip wrapper
        // (also present in OccupantState.WrapperToInnerMap) whose baked VectorImage must be destroyed when the
        // element is cleaned up or the clip class is removed. Maintained by FiberNodePatcher's
        // clip-path methods and torn down by FiberElementCleaner. The shadow paint is suppressed
        // while a clip is active (CSS clip-path clips the box-shadow too), but that is a paint gate,
        // not a wrapper conflict — the clip wrapper still hosts a now-paint-shadow inner fine.
        public ElementSideTable<ClipPathBinding> ClipPathBindings { get; } = new();

        // Hook to re-resolve a clipped element's mask from its live class list, set by FiberNodePatcher.
        // StyleVariantPayload.Apply invokes it after toggling a clip-path payload on a state change
        // (hover:clip-path-[…] etc.) — a clip class toggle alone does nothing (UITK has no clip-path
        // property), so the clip wrapper's mask must be re-derived. Null until the patcher wires it.
        public System.Action<VisualElement> ClipPathReResolve { get; set; } = null!;

        // Per-element ring-* / outline-* bookkeeping, keyed by the element itself. An entry means a
        // native-border overlay painting the outset (or inset) band is hosted as a reconciler-invisible
        // sibling of the element (RingOverlay). No GPU resource to dispose (unlike clip), but cleanup must
        // still remove the overlay from the hierarchy: it lives in the element's parent, so it does not leave
        // with the element's own subtree. Suppressed by an active clip-path-* (CSS clip-path clips an outline)
        // — a suppression gate, not a competition for a wrapper, since this layer adds none.
        public ElementSideTable<RingBinding> RingBindings { get; } = new();

        // Elements whose ring overlay still needs a host, drained at the top-level reconcile boundary
        // (Reconciler.FinishTopLevelPass, shared with ContinueReconcile so a time-sliced pass places its
        // bands at the slice that finishes it) — the first point at which an element created during it is in its
        // final parent. A create-time attach cannot place the overlay itself: the factory returns the element
        // for the caller to insert, so element.parent is still null while the binding is being built.
        public List<VisualElement> PendingRingPlacements { get; } = new();

        // Per-element backdrop-* bookkeeping (BackdropFilterLayer), every entry placed again where
        // PendingRingPlacements drains. The layer lives in the element's parent, so cleanup has to remove it.
        public ElementSideTable<BackdropBinding> BackdropBindings { get; } = new();

        // The elements whose inline rotate and scale slots carry their skew (FiberSkewApplier), by the skew classes
        // that won on each axis.
        public ElementSideTable<(string? X, string? Y)> SkewTransformed { get; } = new();

        // The angles the classes resolve to for an element whose skew a motion play is drawing, which the play's
        // channels run toward and away from (FiberSkewApplier.Drive).
        public ElementSideTable<(float X, float Y)> SkewDriven { get; } = new();

        // The holds Motion plays take on an element's paint layers (FiberPaintLeases). Set by the wrapper-element
        // appliers, which own the layers' appliers.
        public FiberPaintLeases? PaintLeases { get; set; }

        // Dashed / dotted border outline per element (border-dashed / border-dotted), keyed by the element
        // itself — the outline is painted by the element's own generateVisualContent with no
        // wrapper (only the border color is suppressed; the fill and width are untouched). Defers to the
        // shadow when it owns the face. Maintained by FiberWrapperElementAppliers' border-style methods
        // and torn down by FiberElementCleaner / Reconciler.Dispose.
        public ElementSideTable<BorderStyleBinding> BorderStyleBindings { get; } = new();

        // Active gradient background per element (bg-gradient-to-* + from/via/to). Keyed by the element
        // itself — the gradient is baked to a texture set as the element's own background-image, no
        // wrapper. The stored spec lets the patch path skip a redundant re-bake, and cleanup clears the
        // background-image so a pooled element cannot ghost a prior gradient. The binding also holds the
        // geometry watch a gradient laid out over the box's proportions needs, which cleanup removes.
        public ElementSideTable<GradientBinding> GradientBackgrounds { get; } = new();

        // Per-element animate-* motion (animate-gradient / -shimmer / -hue). Keyed by the element itself — the
        // motion drives the element's own inline style (a background-position pan or a hue-rotate filter) with
        // no wrapper. The binding holds a recurring scheduled tick, so cleanup must PAUSE it (unlike the pure
        // side-tables); FiberElementCleaner / Reconciler.Dispose call StyleAnimateDriver.Detach.
        public ElementSideTable<StyleAnimateBinding> AnimationBindings { get; } = new();

        // Per-element filter-* transition (the transition-filter class), keyed by the element itself — the tween
        // drives the element's own inline filter with no wrapper. The binding holds a one-shot scheduled tick,
        // so cleanup must PAUSE it (unlike the pure side-tables); FiberElementCleaner / Reconciler.Dispose call
        // StyleFilterTransitionDriver.Detach. The driver's own ConditionalWeakTable is the lookup the resolver
        // uses during event callbacks (no context there); this dictionary mirrors the bindings made for
        // transition-filter so the dispose sweep can enumerate them (a CWT is not enumerable).
        public ElementSideTable<StyleFilterTransitionBinding> FilterTransitionBindings { get; } = new();

        internal void Enroll(ElementSideTables pure)
        {
            pure.Enroll(SkewTransformed);
            pure.Enroll(SkewDriven);
        }
    }

    internal sealed class SceneState
    {
        // Per-SceneView-element bookkeeping (V.SceneView), keyed by the element itself. The binding
        // owns a live resource pair — the framework-created RenderTexture and the camera targeting it —
        // so it is NOT a pure side-table: FiberElementCleaner releases both ends on element teardown
        // (geometry callback unregistered, camera politely untargeted, texture destroyed) and
        // Reconciler.Dispose sweeps any binding still live at root disposal.
        public ElementSideTable<SceneViewBinding> SceneViewBindings { get; } = new();

        // Per-Particles-element bookkeeping (V.Particles), keyed by the element itself. The binding
        // owns a live GameObject — the hidden simulation host cloned from the source effect — plus a
        // painter callback and a repaint tick, so it is NOT a pure side-table: FiberElementCleaner
        // destroys the host on element teardown and Reconciler.Dispose sweeps any binding still live
        // at root disposal.
        public ElementSideTable<ParticlesBinding> ParticlesBindings { get; } = new();

        // Per-Anchored-element bookkeeping (V.Anchored), keyed by the element itself. The binding owns a
        // live resource — the recurring per-frame projection tick (AnchoredDriver) — so it is NOT a pure
        // side-table: FiberElementCleaner pauses the tick on element teardown and Reconciler.Dispose sweeps
        // any binding still live at root disposal.
        public ElementSideTable<AnchoredBinding> AnchoredBindings { get; } = new();
    }

    internal sealed class LayoutIdState
    {
        // The element a V.Motion(layoutId:) id is registered to, and the box MotionLayoutIdDriver falls
        // back to when that element gives none. A null element marks a torn-down element's box, which stays until
        // another Motion takes the id. Keyed by the id string, not an element, so it
        // cannot be enrolled with the pure side tables (their sweep clears entries keyed BY
        // a departing element, not entries that happen to reference one as a value) — ElementToLayoutId
        // is the reverse index that makes manual cleanup possible: when an element is torn down, look up
        // its id here, and only then touch the LayoutIdRegistry entry IF it still points at this exact
        // element (a replacement created before the old element's teardown has already taken it over).
        public Dictionary<string, (VisualElement? Element, LayoutIdBox? Box)> LayoutIdRegistry { get; } = new();
        public ElementSideTable<string> ElementToLayoutId { get; } = new();
        // How many layoutId Motions the children being created are inside, which a Motion created with no parent yet
        // reads as an ancestor (MotionLayoutIdDriver.Corrects).
        internal int LayoutIdMotionDepth;

        // The ids whose entry holds a box read under each parent, and the ids whose entry lost its element, oldest
        // first (MotionLayoutIdDriver.SetEntry).
        public Dictionary<VisualElement, HashSet<string>> LayoutIdBoxParents { get; } = new();
        public Queue<string> LayoutIdSnapshotOrder { get; } = new();

        // The live elements holding each id, in the order they joined it; LayoutIdRegistry names the lead among
        // them. Each member's layout transition, for a lead it takes without a patch of its own; the inline
        // visibility each member another leads held before it followed that lead; and the members inside a
        // V.AnimatePresence child whose exit is running, with the element that child's exit started on.
        public Dictionary<string, List<VisualElement>> LayoutIdMembers { get; } = new();
        public ElementSideTable<LayoutIdTiming> LayoutIdTimings { get; } = new();
        public ElementSideTable<StyleEnum<Visibility>> LayoutIdFollows { get; } = new();
        // The ids of the Motions a V.Activity hides, which hold them again when they are shown.
        public ElementSideTable<string> LayoutIdsHidden { get; } = new();
        public ElementSideTable<VisualElement> LayoutIdExiting { get; } = new();
        // The relegated presence children waiting for a lead to land (MotionLayoutIdDriver.Relegate).
        public List<LayoutIdLanding> LayoutIdLandings { get; } = new();
        // The translate, in pixels, the scale and the rotate, in degrees, a projection ended inside this render handed back
        // to its element, which the element's resolved style shows only after the next style pass
        // (MotionLayoutIdDriver.CreateProjection).
        public ElementSideTable<(UnityEngine.Vector3? Translate, UnityEngine.Vector3? Scale, float? Rotate)> LayoutIdRestored { get; } = new();

        // The GeometryChangedEvent callback a layoutId patch waits on for its new rect, with the box it
        // tweens from. A registered callback, so it is removed explicitly at teardown like
        // LayoutIdProjections below rather than enrolled.
        public Dictionary<VisualElement, LayoutIdPendingSettle> LayoutIdPendingSettles { get; } = new();

        // The layoutId Motions whose inline translate and scale MotionLayoutIdDriver currently writes, and
        // the frame that steps and writes them, keyed by the tree it runs on (PanelHostContent.TreeOf). An element's
        // entry is removed by MotionLayoutIdDriver.CancelForTeardown; a frame pauses itself once its tree
        // has none left.
        public Dictionary<VisualElement, LayoutIdProjection> LayoutIdProjections { get; } = new();
        public Dictionary<VisualElement, IVisualElementScheduledItem> LayoutIdFrames { get; } = new();

        internal void Enroll(ElementSideTables pure)
        {
            pure.Enroll(ElementToLayoutId);
            pure.Enroll(LayoutIdTimings);
            pure.Enroll(LayoutIdFollows);
            pure.Enroll(LayoutIdsHidden);
            pure.Enroll(LayoutIdExiting);
            pure.Enroll(LayoutIdRestored);
        }
    }

    internal sealed class FocusState
    {
        // Per-focus-scope bookkeeping (FiberElementProps.FocusScope / V.FocusScope), keyed by the scope
        // root element, or by a V.FocusScope's start sentinel. The binding owns a registered AttachToPanelEvent callback (AutoFocus / lazy
        // navigator attach), so it is NOT a pure side-table: FiberElementCleaner fires RestoreFocus and
        // detaches it on teardown, and Reconciler.Dispose sweeps any binding still live at root disposal.
        // FiberFocusNavigator consults this registry at event time (its ScopeWalk resolves an element's scopes
        // against these keys).
        public Dictionary<VisualElement, FocusScopeBinding> FocusScopeBindings { get; } = new();

        internal List<DeferredAutoFocus> DeferredAutoFocus { get; } = new();

        // Chained-portal focus bookkeeping (PanelFocusOrder.Chained): the DECLARING-panel placeholder that
        // acts as the portal's proxy tab stop → the host record its focus forwards into, plus the reverse
        // index (host panel root → placeholder) the host-edge escape consults. Entries are added in
        // PlacePortalMounts and removed by FiberElementCleaner when the portal unmounts;
        // Reconciler.Dispose sweeps the rest.
        public Dictionary<VisualElement, PanelHostRecord> ChainedPlaceholders { get; } = new();
        public Dictionary<VisualElement, VisualElement> ChainedHostRoots { get; } = new();

        // Appended-portal focus bookkeeping (PanelFocusOrder.Appended): each appended portal's placeholder → its
        // host record, and the hosts in the order their first appended portal mounted, which is the order they
        // follow the tree's own panel in Tab order. Maintained by FiberFocusNavigator.ConfigurePortalFocusOrder and
        // ReleaseAppended; Reconciler.Dispose sweeps the rest.
        public Dictionary<VisualElement, PanelHostRecord> AppendedPlaceholders { get; } = new();
        public List<PanelHostRecord> AppendedHosts { get; } = new();

        // The panel roots FiberFocusNavigator has attached its listeners to, with the registered
        // callbacks retained so Reconciler.Dispose can unregister them (panel roots belong to the user /
        // the host panels and can outlive this reconciler). Keyed by the panel's TRUE root
        // (panel.visualTree), so two attach requests from different elements of one panel dedup.
        public Dictionary<VisualElement, (EventCallback<NavigationMoveEvent> OnMove, EventCallback<NavigationMoveEvent> OnArrow, EventCallback<FocusInEvent> OnFocusIn, EventCallback<FocusOutEvent> OnFocusOut)> NavigatorAttachments { get; } = new();

        // Deferred navigator attachments: elements whose panel was unresolved when EnsureAttached ran (a
        // detached mount root, a placeholder configured before its declaring tree attaches), each holding
        // a self-removing AttachToPanelEvent hook. Tracked so DetachAll can unregister hooks that never
        // fired.
        public List<NavigatorPendingAttach> NavigatorPendingAttachHooks { get; } = new();
    }

    internal sealed class ElementsState
    {
        public Dictionary<VisualElement, FiberVirtualListController> VirtualListControllers { get; } = new();
        public FiberEventBindingManager EventManager { get; }
        public FiberElementFactory FiberElementFactory { get; }

        internal ElementsState(FiberBatchScheduler scheduler)
        {
            EventManager = new FiberEventBindingManager(scheduler);
            FiberElementFactory = new FiberElementFactory(EventManager);
        }
    }

    internal sealed class MotionState
    {
        public StyleAnimationScheduler StyleAnimationScheduler { get; }

        // Per-Motion-element bookkeeping of the class set actually APPLIED (base ClassNames plus any
        // variant classes propagated from an ancestor Motion's active label, PLUS the variant-only classes
        // alone — see MotionAppliedClassSet). The patch path diffs the new applied set against this stored one
        // so a label change swaps the propagated classes even though the node's base ClassNames are unchanged,
        // and replays that swap as a runtime variant transition when the variant-only classes actually
        // changed and the node declares a Transition (see FiberNodePatcher.PlayMotionSwap).
        public ElementSideTable<MotionAppliedClassSet> MotionAppliedClasses { get; } = new();

        // Per-Motion-element hold on a pending tween swap's inline-resolved tokens (see MotionHeldInline).
        public ElementSideTable<MotionHeldInline> MotionHeldInline { get; } = new();

        // Per-Motion-element record of the inline-resolved tokens a variant exit's swap wrote (see
        // FiberNodePatcher.PlanInlineExit).
        public ElementSideTable<string[]> MotionInlineExits { get; } = new();

        // Per-Motion-element bookkeeping of the label last propagated to CHILDREN (Animate ?? ambient) —
        // independent of MotionAppliedClasses above, because a "coordinator" Motion may propagate a label to
        // descendants (for staggerChildren/delayChildren orchestration) while carrying no Variants of its own,
        // and so never gets a MotionAppliedClasses entry at all. FiberNodePatcher.PrepareMotion compares the
        // freshly-resolved child label against this stored one to detect an ACTUAL change (not merely an
        // unrelated re-render that happens to re-propagate the same label) before establishing a fresh
        // MotionOrchestrationFrame — a re-render that keeps the same label must not re-trigger the stagger.
        public ElementSideTable<string> MotionChildLabel { get; } = new();

        // The MotionNode each Motion element was last created or patched from. A keyed AnimatePresence child's
        // removal reads it to find the Motions its committed subtree holds, including those behind a component
        // or a memo, whose nodes the child's own VNode does not contain.
        public ElementSideTable<MotionNode> MotionNodes { get; } = new();

        internal ElementSideTable<ActivityMotions.Entry> MotionsInActivities { get; } = new();

        // The plan each descendant Motion of an exiting presence child belongs to, by that Motion's element, so
        // a descendant torn down before its exit completes stops holding the child, and one torn down at all is
        // left alone by a later re-entry. FiberElementCleaner reaches it; it is not a pure side-table, because
        // its teardown tells the plan.
        public WalkTable<VisualElement, PresenceMotions.ExitPlan> PresenceDescendantExitPlans { get; } = new();

        // The element each Motion's preset enter plays on, where MotionsInActivities holds it.
        internal ElementSideTable<VisualElement> PresetEnterTargets { get; } = new();

        internal ActivityMotions? Motions { get; set; }

        internal MotionState(ReconcilerContext ctx)
            => StyleAnimationScheduler = new StyleAnimationScheduler { Context = ctx };

        internal void Enroll(ElementSideTables pure)
        {
            pure.Enroll(MotionAppliedClasses);
            pure.Enroll(MotionHeldInline);
            pure.Enroll(MotionInlineExits);
            pure.Enroll(MotionChildLabel);
            pure.Enroll(MotionNodes);
            pure.Enroll(MotionsInActivities);
            pure.Enroll(PresetEnterTargets);
        }
    }

    internal sealed class DragAndDropState
    {
        // The one live drag session (pending or active) for this tree, owned by DndActiveDrag itself:
        // null = idle. See DndActiveDrag for the state machine.
        internal DndActiveDrag? ActiveDrag { get; set; }

        // Drag-and-drop registries (V.DndContext / V.Draggable / V.Droppable / V.DragOverlay), keyed by
        // the carrying element. None are pure side-tables: the draggable binding owns a registered
        // pointer-down armer, the overlay owns forced inline picking/position state, and all four are
        // torn down explicitly by FiberElementCleaner and swept by Release.
        public ElementSideTable<DndScopeBinding> DndScopeBindings { get; } = new();
        public ElementSideTable<DndDraggableBinding> DraggableBindings { get; } = new();
        public ElementSideTable<DndDroppableBinding> DroppableBindings { get; } = new();
        // Next DndDroppableBinding.Order; only ever increases.
        public long NextDroppableOrder;
        public ElementSideTable<DndOverlayBinding> DragOverlayBindings { get; } = new();
        // Elements carrying FiberElementProps.NoDrag. A side-table only: nothing is written to the element.
        public ElementSideTable<bool> NoDragElements { get; } = new();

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
