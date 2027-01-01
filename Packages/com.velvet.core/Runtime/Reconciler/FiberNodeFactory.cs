using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // VNode → VisualElement creation.
    internal sealed class FiberNodeFactory
    {
        private readonly ReconcilerContext _ctx;
        private readonly FiberNodePatcher _patcher;
        private readonly FiberElementCleaner _cleaner;
        private IReconcilerHost _host = null!;

        // The reserved key prefix for unkeyed AnimatePresence children (BuildKeyedMapCopy). Internal so
        // FiberContextSpine can replicate the same keying when descending into a DOM-less AnimatePresence
        // to reconstruct context for a wrapper-hosted descendant's isolated re-render.
        internal const string AutoKeyPrefix = "__ap_auto_";

        // USS class added to the wrapper VisualElement emitted for a
        // ContextProviderNode: the class lets tests and consumers identify Provider boundaries in the DOM.
        internal const string ContextProviderClassName = "velvet-context-provider";

        public FiberNodeFactory(ReconcilerContext ctx, FiberNodePatcher patcher, FiberElementCleaner cleaner)
        {
            _ctx = ctx;
            _patcher = patcher;
            _cleaner = cleaner;
        }

        internal void SetHost(IReconcilerHost host)
        {
            if (_host != null)
            {
                throw new System.InvalidOperationException("[FiberNodeFactory] SetHost called twice");
            }
            _host = host;
        }

        // The component is read where the element is created rather than where its insert is recorded: the general walk
        // records the insert once its container's walk has emitted every leaf (GeneralPathReconciler.FinalizeGeneralCommit),
        // after the component that rendered the element has come off the stack.
        public VisualElement CreateElement(VNode? node)
        {
            var element = CreateUnownedElement(node);
            _ctx.RecordElementNode(_ctx.HostConfig.NodeInstanceOf(element.AsInstance()), node);
            var owner = _ctx.FiberStack.Current;
#if UNITY_EDITOR
            _ctx.StrictMounts.NoteCreated(_ctx, element, owner);
#endif
            if (_ctx.WaveRecords && owner != null)
            {
                _ctx.Pass.Owners[element.AsInstance()] = (owner, _ctx.CurrentPortalPlaceholder, _ctx.Pass.PlaceBehindRecorded);
            }
            return element;
        }

        private VisualElement CreateUnownedElement(VNode? node)
        {
            if (node == null)
            {
                throw new ArgumentNullException(nameof(node));
            }

            switch (node)
            {
                case ElementNode elementNode:
                    return CreateForElementNode(elementNode);
                case MotionNode motionNode:
                    return CreateForMotionNode(motionNode);
                case AnimatePresenceNode:
                    // AnimatePresence is DOM-less: it never becomes a single element.
                    // GeneralPathReconciler.ExpandAnimatePresenceInline expands its keyed children directly into
                    // the parent's slot range, so CreateElement is never invoked on it.
                    throw new System.InvalidOperationException(
                        "[FiberNodeFactory] AnimatePresenceNode is DOM-less and must be inline-expanded, not created as an element.");
                case PortalNode portalNode:
                    return CreateForPortalNode(portalNode);
                case WorldSpaceNode worldSpaceNode:
                    return StagePortal(worldSpaceNode, worldSpaceNode.Children, target: null, targetId: null);
                case VirtualListNode virtualListNode:
                    return CreateForVirtualListNode(virtualListNode);
                case TextNode textNode:
                    return CreateForTextNode(textNode);
                case ComponentNode componentNode:
                    return CreateForComponentNode(componentNode);
                case ContextProviderNode providerNode:
                    return CreateForContextProviderNode(providerNode);
                default:
                    // Unknown VNode type: FragmentNode (which should have been expanded by the parent),
                    // null, or a missing branch for a newly added VNode type. Log a warning for debuggability.
                    FiberLogger.LogWarning("FiberNodeFactory",
                        $"Unsupported VNode type: {node?.GetType().Name ?? "null"}. Returning empty VisualElement.");
                    return new VisualElement();
            }
        }

        // A throw out of the children of an element being created reaches no caller holding the element, so
        // what those children left against it — a ref setup the next drain would run, a fiber mounted under
        // it — is released before the throw goes on. AbandonOnSuspend owns what a suspend does.
        private void ReconcileChildrenOfNewElement(VisualElement element, VisualElement childContainer, VNode?[] children,
            string[]? classNames = null)
        {
            ChildListWrites.MarkCreated(childContainer);
            ChildListWrites.MarkCreated(element);
            using var host = _ctx.OpenChildVariantHost(
                classNames != null && StyleChildVariantClass.HasChildVariantClass(classNames));
            try
            {
                _host.ReconcileChildren(childContainer, Array.Empty<VNode>(), children);
            }
            catch (FiberSuspendSignal)
            {
                AbandonOnSuspend(element, element);
                throw;
            }
            catch
            {
                _cleaner.CleanupElement(element);
                throw;
            }
        }

        // A callback of an element being created fails while the render that creates it is still going on, so a
        // boundary whose output that render is expanding catches it there, as it catches a render error, and the
        // rest of that render goes on around its fallback, as React commits the siblings of a boundary that caught.
        // No caller holds the element once that catch unwinds, so it is released first, with what it built and a ref
        // the wrap path has already queued for it.
        private void ContainCreationCallbackFailure(VisualElement element, Exception exception)
        {
            try
            {
                ComponentBoundarySearch.PropagateFromOwner(_ctx.FiberStack.Current, exception, isRenderError: true);
            }
            catch (BoundaryCaughtSignal)
            {
                _cleaner.CleanupElement(element);
                throw;
            }
        }

        private VisualElement CreateForElementNode(ElementNode elementNode)
        {
            var element = _ctx.FiberElementFactory.Create(elementNode);
            // The ComponentFiber whose Body is mid-render right now, the element's logical owner, reset to null on pool
            // reuse (FiberElementPoolReset.ResetCommonState). SharedRowContainers.AddCreators reads it to name the context
            // whose walk reconciles the element's rows, and walks on past an element the application wrote over.
            element.userData = _ctx.FiberStack.Current;
            CaptureOwnRawText(element, elementNode.Props);
            // An element that declares no children has nothing to reconcile into it.
            if (elementNode.Children is { Length: > 0 })
            {
                var childContainer = FiberNodePatcher.GetChildContainer(element);
                // ReconcileChildren (= GeneralPathReconciler.ExpandInlineRecursive) inline-expands
                // ComponentNode / ContextProviderNode / FragmentNode so children appear as
                // direct siblings under <paramref name="childContainer"/>. These node kinds
                // produce no DOM element of their own. The same path is used
                // on patch (NodePatchWalk) so initial-mount and patch DOM layouts stay
                // symmetric — both omit the per-Component wrapper VE.
                ReconcileChildrenOfNewElement(element, childContainer, elementNode.Children, elementNode.ClassNames);
            }
            try
            {
                elementNode.OnCreated?.Invoke(element);
            }
            catch (Exception exception)
            {
                ContainCreationCallbackFailure(element, exception);
            }
            _ctx.SyncRefCallback(element.AsInstance(), elementNode.RefCallback);
            _patcher.Appliers.ApplyGestureManipulator(element, elementNode.WhileHoverClass, elementNode.WhileTapClass, elementNode.WhileFocusClass);
            _patcher.Appliers.ExpectDragGates(element, elementNode.Props);
            _patcher.ApplyVariantManipulators(element, elementNode.ClassNames);
            var classNames = _patcher.WrittenClasses(element, elementNode.ClassNames);
            // After ApplyVariantManipulators (which registers the data-/aria- variant rules): seed the
            // attribute store from the props and evaluate, so a data-[..]/aria-[..] variant lights from
            // the element's carried attribute values at mount.
            _patcher.ApplyAttributes(element, elementNode.Props);
            _patcher.ApplyFontLayerOnCreate(element, classNames);
            // After ReconcileChildren so the gap / divide manipulators see the final child list.
            // [&>*]: runs before gap / divide / grid so those win a shared child edge (see
            // ApplyPostChildrenClassPasses for the same ordering on the patch path).
            _patcher.ApplyChildVariantManipulator(element, classNames);
            _patcher.ApplyLayoutManipulators(element, classNames);
            // Same post-children timing: structural variants (first:/last:/odd:/…) need the placed children.
            _patcher.ApplyStructuralVariants(element);
            // has-[.class]: (element as subject) likewise needs the placed children to scan.
            _patcher.ApplyHasClassVariants(element);
            // has-[:checked]: / has-[:focus]: re-scan: an already-checked descendant mounted under this
            // element fires no ChangeEvent, so re-derive the manipulator from the placed children.
            _patcher.ApplyHasVariantManipulators(element);
            // text-transform / -decoration cascade: after children are placed so it can reach descendant
            // text leaves, and after the element's own text is set so it transforms the final value.
            _patcher.ApplyTextEffectsOnCreate(element, classNames);

            // The paint layers read a class source that also carries what the passes above have already
            // written onto the live class list, so a payload ALREADY LIT at this point paints from the
            // first frame instead of waiting for an unrelated re-render to bring the token in
            // literally. That means the families resolved from this element's own placed subtree a few
            // lines up — has-[.class]:shadow-lg over a matching child, structural, data-/aria-,
            // supports- — and not dark: or md:, which are still off while the element is detached and
            // arrive later through attach.
            _ctx.ExpectPlayGates(element, null);
            var paintClasses = _patcher.ResolveVariantClassesOnCreate(element, classNames);
            // Skew is wrapper-less (the element's own inline rotate and scale), so it attaches before — and
            // composes with — any wrap layer below, including a user wrapElement.
            _patcher.Appliers.ApplySkewOnCreate(element, paintClasses);
            // Gradient is also wrapper-less (baked texture set as the element's own
            // background-image, clipped to its border-radius), so it attaches on the element too.
            _patcher.Appliers.ApplyGradientOnCreate(element, paintClasses);
            // animate-* motion (gradient pan / hue cycle) drives the element's own inline style; runs
            // after the gradient so a pan mode sees the baked gradient already applied.
            _patcher.Appliers.ApplyAnimateOnCreate(element, paintClasses);
            // transition-filter: bind the filter tween so teardown can pause its tick (FiberFilterTransitionApplier).
            _patcher.Appliers.ApplyFilterTransitionOnCreate(element, paintClasses);
            _patcher.Appliers.ApplyEaseCurveOnCreate(element, paintClasses);
            // Drop shadow is wrapper-less too (the baked shadow texture is painted behind the
            // element's own content, bleeding outside the box) — a non-structural paint like CSS
            // box-shadow, so it composes with any wrap layer below and a user wrapElement. The paint
            // self-suppresses while an active clip-path-* is present (clip-path clips the box-shadow).
            _patcher.Appliers.ApplyShadowOnCreate(element, paintClasses);
            // border-dashed / border-dotted: another wrapper-less paint (the dashed outline is the
            // element's own generateVisualContent; only the border color is suppressed). Attaches after
            // skew / shadow so it can defer to whichever owns the face.
            _patcher.Appliers.ApplyBorderStyleOnCreate(element, paintClasses);
            BorderPreflight.OnClassesResolved(element, paintClasses, classesChanged: true);
            // ring-* / outline-*: the band is a native-border overlay hosted as a reconciler-invisible
            // SIBLING of this element (RingOverlay), so nothing is added to the element's own slot and it
            // composes with every layer above and with a user wrapElement. The element has no parent yet at
            // this point; the overlay places itself when the reconcile boundary drains.
            _patcher.Appliers.ApplyRingOnCreate(element, paintClasses);
            // backdrop-*: an immediate-mode sibling placed before this element (BackdropFilterLayer), placed at the
            // drain as the ring band is.
            _patcher.Appliers.ApplyBackdropOnCreate(element, paintClasses);
            ApplyOptionalCreateBindings(element, elementNode.Props, classNames);

            VisualElement outer;
            if (elementNode.WrapElement != null)
            {
                VisualElement? wrapper = null;
                try
                {
                    wrapper = elementNode.WrapElement(element);
                }
                catch (Exception exception)
                {
                    // Unless a catch in the walk unwinds it, the element itself takes the slot when the wrap
                    // fails. Leaving the throw here left the slot empty instead, with the element fully built
                    // and its ref already queued against it by the sync above.
                    ContainCreationCallbackFailure(element, exception);
                }
                if (wrapper != null && wrapper != element)
                {
                    _ctx.Host.Occupants.WrapperToInnerMap[wrapper] = element;
                    outer = wrapper;
                }
                else
                {
                    outer = element;
                }
            }
            else
            {
                // No explicit wrapElement: a clip-path-* class auto-wraps the element in a stencil-
                // masking container. It is the only remaining structural wrapper — the shadow and ring
                // layers are wrapper-less and attached above, and both self-suppress on an active clip
                // (CSS clip-path clips a box-shadow and an outline alike).
                outer = _patcher.Appliers.ApplyClipPathOnCreate(element, classNames);
            }

            // Stacking: the OUTERMOST element is what relocates — a clip-path-*/wrapElement wrapper is what
            // physically occupies the slot. An element whose classes name no z, order or position (the
            // overwhelming majority) returns `outer` unchanged at the cost of one prefix scan.
            return FiberZLayerCoordinator.OnCreated(_ctx, outer, element, elementNode.ClassNames, paintClasses,
                elementNode.Props?.Anchored != null);
        }

        // Runs before either create path's text-effect pass: that pass rewrites the element's displayed text
        // from the raw value tracked here, and the element factory has just written the Text prop straight
        // onto the element. FiberNodePatcher.PatchBaseElement is the same seam on the patch side.
        private void CaptureOwnRawText(VisualElement element, FiberElementProps? props)
        {
            if (element is TextElement && props?.Text != null)
            {
                StyleTextEffectResolver.CaptureRaw(_ctx, element, props.Text);
            }
        }

        private VisualElement CreateForMotionNode(MotionNode motionNode)
        {
            // Resolve the applied classes against the effective label (own Animate, else the nearest
            // ancestor Motion's label read from MotionContext) — the variant-inheritance model.
            var motionAmbient = _ctx.ComponentContextStack.Get(MotionContext.ActiveLabel);
            // The create path plays no swap between two poses (the element is built already carrying the
            // resting variant), so the resolved variant's own transition is not read here — the mount enter
            // further down resolves the one for its OWN target label instead.
            // A Motion a presence mounts already leaving rests at its initial pose, where its exit starts.
            string[] variantClasses;
            string[] appliedClasses;
            using (StyleThemeTokens.Use(_ctx))
            {
                appliedClasses = _ctx.PresenceMountsLeaving
                    ? MotionVariantResolver.ResolveAppliedAt(motionNode,
                        MotionVariantResolver.InitialLabel(motionNode, _ctx.ComponentContextStack.Get(MotionContext.InitialLabel)),
                        out variantClasses, out _)
                    : MotionVariantResolver.ResolveApplied(motionNode, motionAmbient, out variantClasses, out _);
            }
            var writtenClasses = StyleInputBoxSurface.IsControlType(motionNode.ElementType)
                ? StyleInputBoxSurface.Route(appliedClasses)
                : appliedClasses;
            var element = _ctx.FiberElementFactory.CreateMotion(motionNode, writtenClasses);
            _ctx.MotionNodes[element] = motionNode;
            // The presence expansion dispatches this anchor Motion's variant enter/exit against the
            // Motion's OWN element (the resting variant classes live here, not on a wrapper) — record
            // it for the expansion that is emitting this keyed child right now.
            if (ReferenceEquals(motionNode, _ctx.PresenceAnchorMotion))
            {
                _ctx.PresenceAnchorMotionElement = element.AsInstance();
                _ctx.PresenceAnchorCreated = true;
            }
            // The same stamp as CreateForElementNode's.
            element.userData = _ctx.FiberStack.Current;
            // Only record applied-class bookkeeping when a variant actually merged; the variant-less
            // majority needs no entry (patch falls back to oldNode.ClassNames for the diff baseline).
            if (variantClasses.Length > 0)
            {
                _ctx.MotionAppliedClasses[element] = new MotionAppliedClassSet(appliedClasses, variantClasses);
            }
            using (StyleThemeTokens.Use(_ctx)) MotionPoseRanks.Written(_ctx, element, appliedClasses, changed: true);
            // Record the label propagated to children now (regardless of whether this Motion currently
            // has any) so the FIRST patch on this element has an accurate baseline: PrepareMotion diffs
            // against this stored value to detect an ACTUAL label change before it (re-)triggers
            // staggerChildren/delayChildren orchestration — without seeding it here, that first patch
            // would see no previous entry and could misfire even when the label held steady across
            // mount and the first re-render. A null childLabel needs no
            // removal here: a brand-new element was never in this map, and a pooled one already had its
            // entry cleared by ReconcilerContext.ClearElementSideTables when it was returned (see
            // MotionChildLabel's own doc).
            var childLabel = MotionVariantResolver.LabelForChildren(motionNode, motionAmbient);
            if (childLabel != null)
            {
                _ctx.MotionChildLabel[element] = childLabel;
            }
            CaptureOwnRawText(element, motionNode.Props);
            // Resolved before the children reconcile, because a mount enter orchestrates the enters of the
            // inheriting descendants created under it the way a label change orchestrates their swaps.
            var enter = ResolveMountEnter(motionNode, motionAmbient);
            var childOrchestration = ReconcileMotionChildren(element, motionNode, childLabel, writtenClasses, in enter);
            _ctx.SyncRefCallback(element.AsInstance(), motionNode.RefCallback);
            _patcher.Appliers.ApplyGestureManipulator(element, motionNode.WhileHoverClass, motionNode.WhileTapClass, motionNode.WhileFocusClass);
            _patcher.Appliers.ExpectDragGates(element, motionNode.Props);
            _patcher.ApplyVariantManipulators(element, writtenClasses);
            var classNames = _patcher.WrittenClasses(element, writtenClasses);
            _patcher.ApplyAttributes(element, motionNode.Props);
            ApplyOptionalCreateBindings(element, motionNode.Props, classNames);
            _patcher.ApplyFontLayerOnCreate(element, classNames);
            _patcher.ApplyChildVariantManipulator(element, classNames);
            _patcher.ApplyLayoutManipulators(element, classNames);
            _patcher.ApplyStructuralVariants(element);
            _patcher.ApplyHasClassVariants(element);
            _patcher.ApplyHasVariantManipulators(element);
            _patcher.ApplyTextEffectsOnCreate(element, classNames);
            // The element path's sequence, from the same composed source. The shadow and the ring take their
            // patch-time entries rather than ApplyShadowOnCreate / ApplyRingOnCreate.
            _ctx.ExpectPlayGates(element, motionNode);
            var motionPaintClasses = _patcher.ResolveVariantClassesOnCreate(element, classNames);
            _patcher.Appliers.ApplySkewOnCreate(element, motionPaintClasses);
            _patcher.Appliers.ApplyGradientOnCreate(element, motionPaintClasses);
            _patcher.Appliers.ApplyAnimateOnCreate(element, motionPaintClasses);
            // transition-filter on a Motion host, as on a plain element above.
            _patcher.Appliers.ApplyFilterTransitionOnCreate(element, motionPaintClasses);
            _patcher.Appliers.ApplyEaseCurveOnCreate(element, motionPaintClasses);
            // A clip-path-* class wraps the element in the stencil container, as an element's does; the shadow and the
            // ring then stand down for the clip.
            var motionOuter = _patcher.Appliers.ApplyClipPathOnCreate(element, classNames);
            var clipActive = !ReferenceEquals(motionOuter, element);
            _patcher.Appliers.ApplyShadowOnPatch(element, motionPaintClasses, clipActive);
            _patcher.Appliers.ApplyBorderStyleOnCreate(element, motionPaintClasses);
            BorderPreflight.OnClassesResolved(element, motionPaintClasses, classesChanged: true);
            _patcher.Appliers.ApplyRingOnPatch(element, motionPaintClasses, clipActive);
            WarnInertMotionExit(motionNode);
            _patcher.Appliers.ApplyBackdropOnPatch(element, motionPaintClasses);
            // Standalone `initial` enter: outside AnimatePresence this Motion still plays its own
            // mount animation, the same variant enter the presence expansion drives
            // (GeneralPathReconciler.ExpandAnimatePresenceInline). The element above was created carrying the
            // resting variants[animate] classes (appliedClasses), with MotionAppliedClasses already
            // recorded against that resting state, so PlayVariantEnter's synchronous strip-to-`initial` is
            // purely a transient visual state: a later patch (PrepareMotion) always diffs against the
            // resting baseline and never replays this entrance.
            // The presence expansion plays the variant enter of its anchor Motion (PresenceAnchorMotion, set by
            // GeneralPathReconciler around the exact EmitPresenceChild call whose enter/exit it dispatches) where
            // that Motion names its own animate; this plays every other one, and says so for the anchor through
            // PresenceAnchorEnterHandled so the expansion plays nothing over it.
            var isAnchor = ReferenceEquals(motionNode, _ctx.PresenceAnchorMotion);
            ReportEnterEnd(element, motionNode, in enter, childOrchestration);
            if (isAnchor)
            {
                _ctx.PresenceAnchorEnterStart = MotionOrchestrationWait.PlayStart(childOrchestration, enter.Claimed);
            }
            if (!isAnchor || motionNode.Animate == null)
            {
                if (enter.Resolved)
                {
                    _ctx.PresenceAnchorEnterHandled |= isAnchor;
                    // Contained on the same terms the presence expansion's own enters are: logged where it throws.
                    if (EntersBlocked || !motionNode.EnterOnMount)
                    {
                        // The same completion a suppressed anchor enter reports, and deferred as that one is.
                        _ctx.CompleteEnterAfterThePass(motionNode, _ctx.FiberStack.Current);
                    }
                    else
                    {
                        var start = MotionOrchestrationWait.PlayStart(childOrchestration, enter.Claimed);
                        var playback = MotionVariantResolver.PlaybackForChildren(motionNode,
                            _ctx.ComponentContextStack.Get(MotionContext.Playback));
                        var owner = _ctx.FiberStack.Current;
                        if (_ctx.HoldsAnActivity) EnterInAnActivity(element, motionNode, enter, start, playback, owner);
                        else if (start.IsKnown) PlayMountEnter(element, motionNode, enter, start, playback, owner);
                        else PlayMountEnterOnceMeasured(element, motionNode, enter, start, playback, owner);
                    }
                }
                else if (motionNode.Initial != null && motionNode.Animate != null
                    && (motionNode.Variants != null || motionNode.Children == null))
                {
                    // Both labels declared and no enter between them: the initial label is missing from
                    // Variants, or neither the target variant nor this Motion carries a transition to play on.
                    // Warn instead of silently mounting inert. An initial with no animate is a pose to rest at.
                    FiberLogger.LogWarning("Motion",
                        "initial is set but has no resolvable enter: this Motion needs variants holding a "
                        + "pose for its initial label, and a transition, for a mount enter.");
                }
            }
            // A rotated layoutId Motion created inside another is drawn through a correction wrapper from its first
            // frame: inside one still being created, which is not registered yet, by the depth count, else by the
            // parent the reconcile places it under.
            var outer = WantsLayoutIdCorrection(motionNode, appliedClasses, clipActive)
                ? _patcher.Appliers.WrapLayoutIdCorrection(element)
                : motionOuter;
            // Shared-element layout animation (layoutId) on a freshly-created element, which never
            // routes through TrackLayoutId's own registration.
            if (motionNode.LayoutId != null)
            {
                RegisterLayoutIdAtCommit(element, motionNode.LayoutId, LayoutIdTiming.From(motionNode.LayoutTransition));
            }
            // Classified from the applied classes, the set FiberNodePatcher.CommitTail reads back.
            var stackingClasses = _patcher.ResolveStackingClasses(element, appliedClasses);
            return FiberZLayerCoordinator.OnCreated(_ctx, outer, element, appliedClasses, stackingClasses,
                motionNode.Props?.Anchored != null);
        }

        private void PlayMountEnter(VisualElement element, MotionNode motionNode, in MountEnter enter,
            OrchestrationStart start, MotionPlayback? playback, ComponentFiber? owner)
        {
            _patcher.LandInlineHold(element);
            var onSwap = _patcher.HoldInlineForEnter(element, motionNode.ClassNames, enter.From!, enter.Transition!,
                start);
            _ctx.StyleAnimationScheduler.PlayVariantEnter(element, enter.From, enter.To, enter.Transition!,
                _ctx.EnterCompletion(motionNode, owner), start.SlotSec, onSwap, playback: playback,
                waitSec: start.WaitSec);
        }

        private void EnterInAnActivity(VisualElement element, MotionNode motionNode, MountEnter enter,
            OrchestrationStart start, MotionPlayback? playback, ComponentFiber? owner)
            => _ctx.Motions!.Enter(element, new ActivityMotions.Entry
            {
                Owner = owner, Enters = true, InitialLabel = enter.InitialLabel,
                PresenceDelaySec = ReferenceEquals(motionNode, _ctx.PresenceAnchorMotion) ? _ctx.PresenceAnchorEnterDelaySec : 0f,
            }, () =>
            {
                if (start.IsKnown) PlayMountEnter(element, motionNode, enter, start, playback, owner);
                else PlayMountEnterOnceMeasured(element, motionNode, enter, start, playback, owner);
            });

        // Behind the measurements the frames above have recorded, and ahead of the op that puts the element in the tree.
        private void PlayMountEnterOnceMeasured(VisualElement element, MotionNode motionNode, MountEnter enter,
            OrchestrationStart start, MotionPlayback? playback, ComponentFiber? owner)
        {
            var serial = _ctx.CleanupSerial;
            ChildListWrites.BeforeTheOps(() =>
            {
                if (_ctx.CleanedSince(element.AsInstance(), serial)) return;
                MotionOrchestrationWait.PlayOnceMeasured(_ctx, element, start,
                    measured => PlayMountEnter(element, motionNode, enter, measured, playback, owner));
            });
        }

        // Behind the teardowns the walk recorded ahead of this creation, so a member leaving in the same render has left
        // the id when this one joins it. Kept out of the caller, whose every call would otherwise build the closure.
        private void RegisterLayoutIdAtCommit(VisualElement element, string layoutId, LayoutIdTiming timing)
        {
            if (!ChildListWrites.IsRecording)
            {
                MotionLayoutIdDriver.OnPatched(element, layoutId, timing, _ctx);
                return;
            }
            var serial = _ctx.CleanupSerial;
            ChildListWrites.RecordWrite(() =>
            {
                if (!_ctx.CleanedSince(element.AsInstance(), serial)) MotionLayoutIdDriver.OnPatched(element, layoutId, timing, _ctx);
            });
        }

        // A clip wrapper is already the box the layoutId driver reads and writes, so a clipped Motion
        // takes no correction wrapper on top of it.
        private bool WantsLayoutIdCorrection(MotionNode motionNode, string[] appliedClasses, bool clipActive)
        {
            if (clipActive || motionNode.LayoutId == null || !MotionLayoutIdDriver.Corrects(appliedClasses)) return false;
            var parent = _ctx.ReconcileParent.Value is PortalContainer portal ? portal.Target.AsInstance() : _ctx.ReconcileParent;
            return _ctx.LayoutIdMotionDepth > 0 || MotionLayoutIdDriver.HasLayoutIdAncestor(parent.ElementOrNull(), _ctx);
        }

        // The variant enter a Motion plays as it mounts, from its own labels or inherited ones. Claimed is the
        // slot a variant child claims from an ancestor's entering orchestration, plus, for the presence's anchor
        // Motion, the slot the presence enters its keyed child in.
        private MountEnter ResolveMountEnter(MotionNode motionNode, string? motionAmbient)
        {
            var initialLabel = MotionVariantResolver.InitialLabel(motionNode,
                _ctx.ComponentContextStack.Get(MotionContext.InitialLabel));
            var ambient = _ctx.ComponentContextStack.Get(MotionContext.Orchestration);
            var animateLabel = MotionVariantResolver.LabelForChildren(motionNode, motionAmbient);
            var resolved = GeneralPathReconciler.TryResolveVariantEnter(motionNode, initialLabel, animateLabel,
                out var from, out var to, out var transition);
            // A Motion with nothing to enter to still orchestrates its children's enters, as Framer's animateVariant does
            // where the label resolves no variant.
            var orchestrates = resolved;
            if (!resolved && animateLabel != null && animateLabel != initialLabel)
            {
                orchestrates = motionNode.Variants != null || MotionVariantResolver.IsControlling(motionNode);
                transition = motionNode.PoseTransition(motionNode.Variants?.GetValueOrDefault(animateLabel).Transition);
                (from, to) = (Array.Empty<string>(), Array.Empty<string>());
            }
            var claims = MotionVariantResolver.IsVariantChild(motionNode) && ambient != null;
            var claimed = claims ? ambient!.ClaimNextChildDelaySec() : default;
            if (ReferenceEquals(motionNode, _ctx.PresenceAnchorMotion))
            {
                claimed = claimed with { SlotSec = claimed.SlotSec + OrchestrationSec.Of(_ctx.PresenceAnchorEnterDelaySec) };
            }
            return new MountEnter
            {
                From = from, To = to, Transition = transition, InitialLabel = initialLabel, Ambient = ambient,
                Resolved = resolved, Orchestrates = orchestrates, Claimed = claimed,
            };
        }

        private MotionOrchestrationFrame? ReconcileMotionChildren(VisualElement element, MotionNode motionNode,
            string? childLabel, string[] writtenClasses, in MountEnter enter)
            => _patcher.ReconcileUnderMotion(
                new FiberNodePatcher.MotionChildScope
                {
                    Node = motionNode, Element = element,
                    ChildLabel = motionNode.Children != null ? childLabel : null,
                    InitialLabel = enter.InitialLabel,
                    Playback = MotionVariantResolver.PlaybackForChildren(motionNode,
                        _ctx.ComponentContextStack.Get(MotionContext.Playback)),
                    Transition = enter.Transition, Orchestrates = enter.Orchestrates, Ambient = enter.Ambient,
                    Claimed = enter.Claimed, From = enter.From, To = enter.To,
                },
                (factory: this, element, children: motionNode.Children, holdsId: motionNode.LayoutId != null,
                    classes: writtenClasses),
                static s =>
                {
                    if (s.children != null)
                    {
                        using var inside = new LayoutIdMotionScope(s.factory._ctx, s.holdsId);
                        s.factory.ReconcileChildrenOfNewElement(s.element, FiberNodePatcher.GetChildContainer(s.element),
                            s.children, s.classes);
                    }
                });

        // The end of the mount enter a variant child plays, reported to the frame it claimed its slot from: nothing
        // plays where the enter is withheld or resolves to none.
        private void ReportEnterEnd(VisualElement element, MotionNode motionNode, in MountEnter enter,
            MotionOrchestrationFrame? ownFrame)
            => _patcher.ReportPlayEnd(element, motionNode, enter.Ambient, ownFrame,
                enter.Resolved && !EntersBlocked && motionNode.EnterOnMount ? enter.Transition : null,
                MotionOrchestrationWait.PlayStart(ownFrame, enter.Claimed).Sec, enter.From, enter.To);

        private bool EntersBlocked
            => _ctx.ComponentContextStack.Get(MotionContext.EntersWithheld)
                || (_ctx.ComponentContextStack.Get(MotionContext.EntersBlocked)
                    ?? _ctx.FiberStack.Current?.BlocksInitialEnters ?? false);

        private readonly struct MountEnter
        {
            internal string[]? From { get; init; }
            internal string[]? To { get; init; }
            internal StyleTransitionConfig? Transition { get; init; }
            internal string? InitialLabel { get; init; }
            internal MotionOrchestrationFrame? Ambient { get; init; }
            internal bool Resolved { get; init; }
            internal bool Orchestrates { get; init; }
            internal OrchestrationStart Claimed { get; init; }
        }

        // Exit plays only when an AnimatePresence removal defers the unmount, so it is inert outside one.
        // Warned only where this reconciler holds no presence at all: a Motion a component inside a
        // presence child mounts on its own re-render is created with no presence
        // expansion on the stack and still exits.
        private void WarnInertMotionExit(MotionNode motionNode)
        {
            if (_ctx.PresenceStates.Count == 0 && motionNode.Exit != null)
            {
                FiberLogger.LogWarning("Motion",
                    "exit on a Motion outside AnimatePresence is inert: exit tweens are driven by the "
                    + "AnimatePresence expansion. Wrap the Motion in V.AnimatePresence (or drop exit).");
            }
        }

        private VisualElement CreateForPortalNode(PortalNode portalNode)
        {
            // TargetId, Layer and TargetElement are a one-of triple; a hand-built node violating
            // that has no meaningful routing, so it warns and mounts an inert placeholder rather
            // than silently picking a side.
            var hasTargetId = !string.IsNullOrEmpty(portalNode.TargetId);
            var hasLayer = portalNode.Layer != null;
            var hasElement = portalNode.TargetElement != null;
            var kinds = (hasTargetId ? 1 : 0) + (hasLayer ? 1 : 0) + (hasElement ? 1 : 0);
            if (kinds != 1)
            {
                FiberLogger.LogWarning("Portal",
                    "A PortalNode must set exactly one of TargetId, Layer or TargetElement (they are a one-of triple). Children will not be rendered.");
                return CreateHiddenPlaceholder();
            }

            // A layer portal resolves its target where the pass places its children
            // (ChildReconciler.PlacePortalMounts) — the framework layer host is
            // created lazily there, once the placeholder is attached and the declaring panel
            // is therefore known. The other two resolve here, keeping the registry portal's
            // not-registered warning a mount-time signal.
            VisualElement? target = null;
            if (hasElement)
            {
                // Already resolved by the caller. Nothing can be missing and nothing heals later:
                // a container that changes is a different portal, which ReconcileKeying.CanPatch
                // turns into a remount rather than a patch.
                target = FiberNodePatcher.PortalContainerOf(portalNode.TargetElement);
            }
            else if (!hasLayer)
            {
                target = FiberNodePatcher.PortalContainerOf(FiberPortalRegistry.Get(portalNode.TargetId!));
                if (target == null)
                {
                    FiberLogger.LogWarning("Portal", $"Target \"{portalNode.TargetId}\" is not registered. Its children mount once an element is registered under that id.");
                    var placeholder = CreateHiddenPlaceholder();
                    _ctx.PortalState[placeholder.AsInstance()] = new PortalRecord(
                        Container: null, Target: default, portalNode.TargetId, _ctx.FiberStack.Current, _ctx.PortalState.NextOrder());
                    return placeholder;
                }
            }

            return StagePortal(portalNode, portalNode.Children, target, portalNode.TargetId);
        }

        private VisualElement CreateForVirtualListNode(VirtualListNode virtualListNode)
        {
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            var bridge = _ctx.ReconcilerBridge;
            // Capture the host fiber rendering this list and what the live cursor holds around it (correct
            // mid-reconcile, in this commit walk) so the controller can mount items under the host's shared
            // context — the rows a scroll renders mount outside any reconcile pass, where the cursor is empty.
            var detachedHost = new DetachedHost(_ctx.FiberStack.Current, takesTops: true);
            detachedHost.Capture(_ctx, null);
            var controller = new FiberVirtualListController(
                scrollView, virtualListNode, bridge, _ctx.FiberStack.Current, detachedHost,
                _ctx.CurrentPortalPlaceholder.ElementOrNull());
            _ctx.VirtualListControllers[scrollView] = controller;
            _ctx.FiberElementFactory.ApplyEvents(scrollView, virtualListNode.Events);

            // Apply class-driven styling the same way the ElementNode path does, so a virtualized
            // list container honours variants, the font layer and pointer-events.
            _patcher.ApplyVariantManipulators(scrollView, virtualListNode.ClassNames);
            var classNames = _patcher.WrittenClasses(scrollView, virtualListNode.ClassNames);
            _patcher.ApplyFontLayerOnCreate(scrollView, classNames);
            _patcher.ApplyPointerEventsOfList(scrollView, classNames);
            return scrollView;
        }

        private VisualElement CreateForTextNode(TextNode textNode)
        {
            var label = _ctx.FiberElementFactory.CreateText(textNode);
            // Capture the raw text (and apply any already-resolved ancestor effect) so a text-transform /
            // -decoration carried by an ANCESTOR cascades onto this leaf — a TextNode has no class of its
            // own. At mount the ancestor's own effect is parsed in its later post-children pass, which
            // re-applies; OnTextSet here makes an isolated later leaf re-render self-sufficient.
            StyleTextEffectResolver.OnTextSet(_ctx, label, textNode.Text);
            _patcher.ApplyFlexMinSizeManipulator(label, System.Array.Empty<string>());
            return label;
        }

        private VisualElement CreateForComponentNode(ComponentNode componentNode)
        {
            // Wrapper-mount path, reached from a VirtualList item and nothing else: the item renderer's
            // return goes to IReconcilerBridge.CreateElementForController unexpanded, while a reconcile
            // rules a ComponentNode out on both of its paths — the fast one runs only where
            // GeneralPathReconciler.NeedsExpansion found none, and the general one expands each one it
            // reaches, a Memo's resolved inner and an AnimatePresence keyed entry included.
            // A Component does not emit a DOM element; its rendered tree attaches
            // directly to the parent. Velvet needs an anchor element for fiber tracking, and
            // CreateItemMountContainer owns how that element takes part in the item container's layout.
            var wrapper = CreateItemMountContainer();
            _patcher.HandleComponentMount(wrapper, componentNode);
            return wrapper;
        }

        private VisualElement CreateForContextProviderNode(ContextProviderNode providerNode)
        {
            // A context Provider emits no DOM element of its own; descendants attach directly to
            // the parent fiber's host. This path is asked for an element regardless, so an anchor
            // stands in for the Provider.
            // Reached the one way CreateForComponentNode above is, and ruled out on the reconcile
            // paths for the same reason, so CreateItemMountContainer applies here unchanged.
            var container = CreateItemMountContainer();
            container.AddToClassList(ContextProviderClassName);

            providerNode.PushContext(_ctx.ComponentContextStack);
            try
            {
                if (providerNode.Children != null)
                {
                    ReconcileChildrenOfNewElement(container, container, providerNode.Children);
                    _patcher.ApplyStructuralVariants(container);
                }
            }
            finally
            {
                providerNode.PopContext(_ctx.ComponentContextStack);
            }
            return container;
        }

        // The optional bindings shared by ElementNode and MotionNode's create paths — a Motion can host
        // any element type, so each of these must attach on its create path exactly like the plain
        // element path. classNames is the classes actually applied to element (the declared ClassNames
        // for a plain element, or the variant-resolved appliedClasses for a Motion), since
        // ApplyParticlesSpacer reads the utility classes off it.
        private void ApplyOptionalCreateBindings(VisualElement element, FiberElementProps? props, string[] classNames)
        {
            // SceneView (V.SceneView): wire the camera-output binding. The element has no panel
            // yet, so the first real texture sync runs from the binding's geometry callback once
            // layout settles; later camera swaps arrive through the props diff.
            if (props?.SceneView != null)
            {
                _patcher.Appliers.ApplySceneView(element, props.SceneView);
            }
            // Particles (V.Particles): wire the simulation host + painter binding. The host is
            // panel-independent (only the draw needs one); later effect swaps arrive through the
            // props diff.
            if (props?.Particles != null)
            {
                _patcher.Appliers.ApplyParticles(element, props.Particles);
                // After ApplyParticles: the spacer sync needs the binding that call creates.
                _patcher.Appliers.ApplyParticlesSpacer(element, classNames);
            }
            // Anchored (V.Anchored): wire the per-frame screen-projection tick. Panel-independent at
            // creation (Attach's own synchronous Sync call bails cleanly if the element has no panel
            // yet); the first real tick fires once mounted.
            if (props?.Anchored != null)
            {
                _patcher.Appliers.ApplyAnchored(element, props.Anchored);
            }
            // Focus scope (V.FocusScope / props.FocusScope): register the scope binding. AutoFocus
            // and the lazy navigator attach ride the binding's own AttachToPanelEvent, so an
            // off-panel create is fine here.
            if (props?.FocusScope != null)
            {
                _patcher.Appliers.ApplyFocusScope(element, props.FocusScope);
            }
            // Drag-and-drop slots: register the bindings. Panel-independent at creation — the
            // draggable's pointer-down armer and the overlay's positioning resolve panels at
            // event time.
            if (props?.DndContext != null)
            {
                _patcher.Appliers.ApplyDndContext(element, props.DndContext);
            }
            if (props?.Draggable != null)
            {
                _patcher.Appliers.ApplyDraggable(element, props.Draggable);
            }
            if (props?.Droppable != null)
            {
                _patcher.Appliers.ApplyDroppable(element, props.Droppable);
            }
            if (props?.DragOverlay != null)
            {
                _patcher.Appliers.ApplyDragOverlay(element, props.DragOverlay);
            }
            if (props?.NoDrag == true)
            {
                _patcher.Appliers.ApplyNoDrag(element, true);
            }
        }

        // The invisible stand-in a deferred-host node (Portal / WorldSpace) leaves at its own tree
        // position while its children live elsewhere.
        private static PortalPlaceholder CreateHiddenPlaceholder() => new()
        {
            style =
            {
                display = DisplayStyle.None
            }
        };

        // The mount of a Portal or a WorldSpace: a hidden placeholder holds the node's tree position, and the children
        // render here, in tree order and under the context of that position, into the PortalContainer that
        // ChildReconciler.PlacePortalMounts empties into the target. Queued ahead of the children's walk, whose own
        // Portals and relocated elements then find their parents on the target.
        private VisualElement StagePortal(VNode node, VNode?[]? children, VisualElement? target, string? targetId)
        {
            var placeholder = CreateHiddenPlaceholder();
            var staging = new PortalContainer(placeholder, node, target);
            ChildListWrites.MarkCreated(placeholder);
            ChildListWrites.MarkCreated(staging);
            _ctx.PortalState[placeholder.AsInstance()] = new PortalRecord(
                staging, Target: default, targetId, _ctx.FiberStack.Current, _ctx.PortalState.NextOrder());
            _ctx.PendingHostPlaceholders.Add(placeholder);
            _ctx.PendingPortalMounts.Add((placeholder.AsInstance(), default));
            using var host = _ctx.OpenChildVariantHost(_ctx.HostsChildVariant(target));
            try
            {
                _patcher.MountPortalChildren(placeholder, staging, children ?? Array.Empty<VNode>());
            }
            catch (FiberSuspendSignal)
            {
                AbandonOnSuspend(placeholder, staging);
                throw;
            }
            catch
            {
                _cleaner.CleanupElement(placeholder);
                throw;
            }
            ChildListWrites.RecordPortalEnd(placeholder.AsInstance(), _ctx.FiberStack.Current);
            return placeholder;
        }

        // What a suspend out of an element being created leaves of it: no caller holds the element, so no Portal in it is
        // placed. With a Suspense primary open the rest is left as it is, and with none the pass is abandoned and the
        // retry creates the element again, so what was mounted under it is released but for the reader, whose resolve is
        // what asks for the retry. ElementCreationFailureTests holds the first of the two.
        private void AbandonOnSuspend(VisualElement element, VisualElement childContainer)
        {
            if (_ctx.SuspensePrimaryDepth == 0)
            {
                if (ChildListWrites.Undoable) _ctx.Pass.Unfinished.Add(element.AsInstance());
                _ctx.ComponentRegistry.DiscardSuspendedMountUnder(childContainer.AsInstance(), _ctx.SuspendingReader);
                return;
            }
            // The attempt it was created in is taken back whole (PassSpan).
            if (_ctx.Pass.Span != null && ChildListWrites.Undoable) _ctx.Pass.Unfinished.Add(element.AsInstance());
            if (_ctx.PendingHostPlaceholders.Count == 0) return;
            foreach (var placeholder in new List<VisualElement>(_ctx.PendingHostPlaceholders))
            {
                if (!IsAtOrUnder(placeholder, element)) continue;
                _ctx.PendingHostPlaceholders.Remove(placeholder);
                _ctx.PortalState.Remove(placeholder.AsInstance());
            }
        }

        private static bool IsAtOrUnder(VisualElement element, VisualElement ancestor)
        {
            for (VisualElement? at = element; at != null; at = ChildListWrites.ParentOf(at))
            {
                if (ReferenceEquals(at, ancestor)) return true;
            }
            return false;
        }

        // Converts a children array into a keyed list, copying into a list rented from the pool.
        // The returned list must be returned via
        // ReconcilerBufferPool.Return after use.
        // Nested AnimatePresence does not corrupt this list because BufferPool provides recursion safety.
        internal List<(string key, VNode node)> BuildKeyedMapCopy(VNode?[] children)
        {
            var result = _ctx.BufferPool.RentKeyedList();
            if (children == null)
            {
                return result;
            }

            var indexByKey = _ctx.BufferPool.RentIndexByKeyMap();
            try
            {
                var autoIndex = 0;
                foreach (var child in children)
                {
                    if (child == null)
                    {
                        continue;
                    }

                    if (child.Key != null && child.Key.StartsWith(AutoKeyPrefix))
                    {
                        FiberLogger.LogWarning("FiberNodeFactory",
                            $"Key \"{child.Key}\" uses reserved prefix \"{AutoKeyPrefix}\". This may conflict with auto-generated keys.");
                    }
                    var mapKey = PresenceChildMapKey(child.Key, ref autoIndex, indexByKey, out var firstChoice);
                    if (mapKey != firstChoice)
                    {
                        FiberLogger.LogWarning("FiberNodeFactory",
                            $"Duplicate key \"{firstChoice}\" detected. Both children render; give each child a unique key.");
                    }
                    result.Add((mapKey, child));
                }
                return result;
            }
            finally
            {
                _ctx.BufferPool.ReturnIndexByKeyMap(indexByKey);
            }
        }

        // The first occurrence keeps the key it was given. A later one is stored under a map key of its own,
        // numbered among the repeats of that key: on one shared key the extra child is removed on the
        // reconcile that drops it, rather than tracked as its own exit, and numbering by repeat rather than
        // by position keeps a repeat's key when an unrelated sibling is inserted ahead of it. Each key taken
        // holds the number of repeats it has had, and a spelling already taken, by a key given earlier or by
        // an earlier repeat, is skipped, so no repeat shares a map key with another child.
        // FiberContextSpine.PushPresenceChildren calls this same method.
        internal static string PresenceChildMapKey(
            string? childKey, ref int autoIndex, Dictionary<string, int> taken, out string firstChoice)
        {
            firstChoice = childKey ?? $"{AutoKeyPrefix}{autoIndex++}";
            if (taken.TryAdd(firstChoice, 0)) return firstChoice;
            var repeats = taken[firstChoice];
            // MUTANT_SURVIVES(equivalent, boundary): firstChoice is taken but is no candidate, so at most
            // Count - 1 candidates are taken and Count attempts always find a free one; one more changes nothing.
            for (var attempt = 0; attempt < taken.Count; attempt++)
            {
                var repeat = $"{AutoKeyPrefix}dup{++repeats}_{firstChoice}";
                if (!taken.TryAdd(repeat, 0)) continue;
                taken[firstChoice] = repeats;
                return repeat;
            }
            throw new InvalidOperationException($"No free map key for a repeat of \"{firstChoice}\".");
        }

        // The anchor a VirtualList item's Component / Provider root mounts on. It takes a slot in the
        // visible-items container rather than covering it: FiberVirtualListController stacks the visible
        // items in that container, so a container pinned to its parent's edges puts every one of them at
        // that parent's origin, one over another. Dropping the insets hands the cross axis to that
        // container to decide, which VirtualListItemMountTests pins alongside the stacking.
        // The anchor is not the author's element, which is why it declines picking.
        private static VisualElement CreateItemMountContainer()
            => new VisualElement
            {
                pickingMode = PickingMode.Ignore,
                style = { overflow = Overflow.Visible },
                userData = new ItemMountPlace(),
            };

        // Walks node and returns the first MotionNode descendant
        // reachable through transparent wrappers — ContextProviderNode, FragmentNode, and a z-managed
        // ElementNode. Returns the node itself when it is already a MotionNode, or
        // null when no MotionNode exists in this transparent-wrapper chain. Used by
        // AnimatePresence's else-branch
        // (Initial=false) where no warning should be emitted — so a Provider-wrapped Motion
        // contributes its transition / OnEnterComplete to the keyed entry: AnimatePresence tracks
        // the outer wrapper element while transitions remain on the inner motion components.
        internal static MotionNode? FindFirstMotionDescendant(VNode? node)
        {
            if (node == null) return null;
            if (node is MotionNode motion)
            {
                return motion;
            }
            // The transparent wrappers whose children can carry the Motion: a Provider, a Fragment, or a
            // z-managed ElementNode. The z-managed case is a narrow, deliberate carve-out that keeps a Motion
            // wrapped in a z-managed Div anchoring the presence. An ORDINARY (non-z) ElementNode is
            // deliberately NOT walked into: unlike Provider/Fragment it emits its own real DOM element, so
            // silently treating any Motion nested anywhere inside it as the presence anchor would surprise a
            // caller who wrapped a Motion in a plain structural Div for unrelated styling reasons.
            // The expansion treats a Component, a Memo and a Suspense as transparent too, and this walk still
            // stops at each: the first two hold a render function rather than children, and which of a
            // Suspense's two branches is emitted is settled inside the expansion this walk runs ahead of.
            var children = node switch
            {
                ContextProviderNode provider => provider.Children,
                FragmentNode fragment => fragment.Children,
                ElementNode elementNode when FiberZLayerCoordinator.TryClassify(elementNode.ClassNames, out _)
                    => elementNode.Children,
                _ => null,
            };
            if (children != null)
            {
                foreach (var child in children)
                {
                    var found = FindFirstMotionDescendant(child);
                    if (found != null) return found;
                }
            }
            return null;
        }
    }
}
