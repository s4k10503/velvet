#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// An engine member Velvet reaches by name rather than by a compiled reference, with the shape every read of it
    /// depends on. The instances are this type's own static fields and nothing else can construct one, so the set
    /// the build's linker step keeps (<c>EngineMemberLinkerKeep</c>) and the set <c>EngineMemberResolutionTests</c>
    /// resolves against the editor it runs in are the set the runtime reads. <c>EngineMemberRegistryTests</c>
    /// checks the named-reflection source spellings documented in the player-builds guide.
    /// </summary>
    internal sealed class EngineMember
    {
        private static readonly Assembly UIElements = typeof(VisualElement).Assembly;
        private static readonly Assembly IMGUI = typeof(UnityEngine.GUIUtility).Assembly;
        private static readonly Assembly TextCore = typeof(UnityEngine.TextCore.Text.FontAsset).Assembly;

        private const string FocusControllerType = "UnityEngine.UIElements.FocusController";
        private const string VisualElementType = "UnityEngine.UIElements.VisualElement";
        private const string FocusableType = "UnityEngine.UIElements.Focusable";
        private const string StyleSheetType = "UnityEngine.UIElements.StyleSheet";
        private const string ComputedStyleType = "UnityEngine.UIElements.ComputedStyle";
        private const string PseudoStatesType = "UnityEngine.UIElements.PseudoStates";
        private const string PseudoStatesShape = "enum:" + PseudoStatesType;

        // PanelFocusMemory's scrub.
        internal static readonly EngineMember LastFocusedElement =
            Field(UIElements, FocusControllerType, "m_LastFocusedElement", FocusableType);

        internal static readonly EngineMember LastPendingFocusedElement =
            Field(UIElements, FocusControllerType, "m_LastPendingFocusedElement", FocusableType);

        internal static readonly EngineMember SelectedTextElement = WrittenProperty(UIElements, FocusControllerType,
            "selectedTextElement", "UnityEngine.UIElements.TextElement");

        internal static readonly EngineMember FocusedElements = Field(UIElements, FocusControllerType,
            "m_FocusedElements", "System.Collections.Generic.List`1[UnityEngine.UIElements.FocusController+FocusedElement]");

        internal static readonly EngineMember FocusedElementEntry =
            Field(UIElements, FocusControllerType + "+FocusedElement", "m_FocusedElement", VisualElementType);

        internal static readonly EngineMember PseudoStates =
            WrittenProperty(UIElements, VisualElementType, "pseudoStates", PseudoStatesShape);

        internal static readonly EngineMember FocusPseudoState = Field(UIElements, PseudoStatesType, "Focus", PseudoStatesShape);

        // DelegatedFocusRing, which replaces the panel's ring.
        internal static readonly EngineMember FocusRing = Field(UIElements, FocusControllerType,
            "<focusRing>k__BackingField", "UnityEngine.UIElements.IFocusRing");

        internal static readonly EngineMember PendingFocusCount =
            Field(UIElements, FocusControllerType, "m_PendingFocusCount", "System.Int32");

        // FiberElementCleaner.DetachBegan.
        private const string VisualElementFlagsShape = "enum:UnityEngine.UIElements.VisualElementFlags";

        internal static readonly EngineMember ElementFlags = Field(UIElements, VisualElementType, "m_Flags", VisualElementFlagsShape);

        internal static readonly EngineMember DetachedDataSourceFlag =
            Field(UIElements, "UnityEngine.UIElements.VisualElementFlags", "DetachedDataSource", VisualElementFlagsShape);

        // DndActiveDrag's claim on a move, which a reorderable collection view's dragger and a touch ScrollView read.
        internal static readonly EngineMember PointerMoveHandledByDraggable = WrittenProperty(UIElements,
            "UnityEngine.UIElements.PointerMoveEvent", "isHandledByDraggable", "System.Boolean");

        // FocusWalk's composite-field unit.
        internal static readonly EngineMember IsCompositeRoot =
            ReadProperty(UIElements, VisualElementType, "isCompositeRoot", "System.Boolean");

        // FiberButtonPoolHelper's scrub of a pooled Button's Clickable: the backing fields of its two events, which
        // nothing outside can clear without holding every delegate added, and the pressed state.
        internal static readonly EngineMember ClickableClicked =
            Field(UIElements, "UnityEngine.UIElements.Clickable", "clicked", "System.Action");

        internal static readonly EngineMember ClickableClickedWithEventInfo = Field(UIElements,
            "UnityEngine.UIElements.Clickable", "clickedWithEventInfo",
            "System.Action`1[UnityEngine.UIElements.EventBase]");

        internal static readonly EngineMember ClickableActive =
            WrittenProperty(UIElements, "UnityEngine.UIElements.Clickable", "active", "System.Boolean");

        // V.TextField's onSubmit: — the input's record of an open IME composition.
        internal static readonly EngineMember TextEditingManipulator = ReadProperty(UIElements,
            "UnityEngine.UIElements.TextElement", "editingManipulator", "UnityEngine.UIElements.TextEditingManipulator");

        internal static readonly EngineMember TextEditingUtilities = Field(UIElements,
            "UnityEngine.UIElements.TextEditingManipulator", "editingUtilities", "UnityEngine.TextEditingUtilities");

        internal static readonly EngineMember TextCompositionActive =
            Field(IMGUI, "UnityEngine.TextEditingUtilities", "isCompositionActive", "System.Boolean");

        // EnabledSelfWrites.
        internal static readonly EngineMember PropertyChangedEvent = ConstructedType(UIElements,
            "UnityEngine.UIElements.PropertyChangedEvent",
            "UnityEngine.UIElements.EventBase`1[UnityEngine.UIElements.PropertyChangedEvent]");

        // VelvetStyleUtilities' import walk.
        internal static readonly EngineMember StyleSheetImports =
            Field(UIElements, StyleSheetType, "imports", "UnityEngine.UIElements.StyleSheet+ImportStruct[]");

        internal static readonly EngineMember ImportedStyleSheet =
            Field(UIElements, StyleSheetType + "+ImportStruct", "styleSheet", StyleSheetType);

        // BundledClassTransform's scan of the rules a stylesheet declares transforms in.
        internal static readonly EngineMember StyleSheetRules =
            ReadProperty(UIElements, StyleSheetType, "rules", "UnityEngine.UIElements.StyleRule[]");

        internal static readonly EngineMember StyleRuleProperties = ReadProperty(UIElements, "UnityEngine.UIElements.StyleRule",
            "properties", "UnityEngine.UIElements.StyleProperty[]");

        internal static readonly EngineMember StyleRuleComplexSelectors = ReadProperty(UIElements,
            "UnityEngine.UIElements.StyleRule", "complexSelectors", "UnityEngine.UIElements.StyleComplexSelector[]");

        internal static readonly EngineMember StylePropertyName =
            ReadProperty(UIElements, "UnityEngine.UIElements.StyleProperty", "name", "System.String");

        internal static readonly EngineMember StylePropertyValues =
            ReadProperty(UIElements, "UnityEngine.UIElements.StyleProperty", "values", "UnityEngine.UIElements.StyleValueHandle[]");

        // RadiusWatchSheets' copy of a radius rule's selectors: their specificity and the relationship each simple selector
        // has to the one before it, the builder's float value, and the count of variables a rule declares, which its sheet
        // sets to none.
        internal static readonly EngineMember StyleComplexSelectorSpecificity =
            ReadProperty(UIElements, "UnityEngine.UIElements.StyleComplexSelector", "specificity", "System.Int32");

        internal static readonly EngineMember StyleRuleCustomPropertiesCount =
            Field(UIElements, "UnityEngine.UIElements.StyleRule", "customPropertiesCount", "System.Int32");

        internal static readonly EngineMember StyleSelectorPreviousRelationship = ReadProperty(UIElements,
            "UnityEngine.UIElements.StyleSelector", "previousRelationship", "enum:UnityEngine.UIElements.StyleSelectorRelationship");

        internal static readonly EngineMember StyleComplexSelectorSelectors = ReadProperty(UIElements,
            "UnityEngine.UIElements.StyleComplexSelector", "selectors", "UnityEngine.UIElements.StyleSelector[]");

        internal static readonly EngineMember StyleSelectorParts = ReadProperty(UIElements,
            "UnityEngine.UIElements.StyleSelector", "parts", "UnityEngine.UIElements.StyleSelectorPart[]");

        internal static readonly EngineMember StyleSelectorPartValue =
            ReadProperty(UIElements, "UnityEngine.UIElements.StyleSelectorPart", "value", "System.String");

        internal static readonly EngineMember StyleSelectorPartType = ReadProperty(UIElements,
            "UnityEngine.UIElements.StyleSelectorPart", "type", "enum:UnityEngine.UIElements.StyleSelectorType");

        internal static readonly EngineMember ElementComputedStyle =
            Field(UIElements, VisualElementType, "m_Style", ComputedStyleType);

        internal static readonly EngineMember ComputedStyleMatchingRulesHash =
            Field(UIElements, ComputedStyleType, "matchingRulesHash", "System.Int64");

        // InheritedStyleHash's refresh of an element's hash where Velvet may have written an inherited property on it, and
        // the data it hashes.
        internal static readonly EngineMember ElementInheritedStylesHash =
            Field(UIElements, VisualElementType, "inheritedStylesHash", "System.Int32");

        internal static readonly EngineMember ComputedStyleInheritedData = Field(UIElements, ComputedStyleType,
            "inheritedData", "UnityEngine.UIElements.StyleDataRef`1[UnityEngine.UIElements.InheritedData]");

        internal static readonly EngineMember TryGetComputedStyle = Method(UIElements,
            "UnityEngine.UIElements.StyleCache", "TryGetValue", "System.Boolean", "System.Int64", ComputedStyleType + "&");

        internal static readonly EngineMember ComputedStyleOpacity =
            ReadProperty(UIElements, ComputedStyleType, "opacity", "System.Single");

        internal static readonly EngineMember ComputedStyleRotate =
            ReadProperty(UIElements, ComputedStyleType, "rotate", "UnityEngine.UIElements.Rotate");

        internal static readonly EngineMember ComputedStyleScale =
            ReadProperty(UIElements, ComputedStyleType, "scale", "UnityEngine.UIElements.Scale");

        internal static readonly EngineMember ComputedStyleTranslate =
            ReadProperty(UIElements, ComputedStyleType, "translate", "UnityEngine.UIElements.Translate");

        internal static readonly EngineMember ComputedStyleBorderLeftColor =
            ReadProperty(UIElements, ComputedStyleType, "borderLeftColor", "UnityEngine.Color");

        internal static readonly EngineMember ComputedStyleBorderRightColor =
            ReadProperty(UIElements, ComputedStyleType, "borderRightColor", "UnityEngine.Color");

        internal static readonly EngineMember ComputedStyleBorderTopColor =
            ReadProperty(UIElements, ComputedStyleType, "borderTopColor", "UnityEngine.Color");

        internal static readonly EngineMember ComputedStyleBorderBottomColor =
            ReadProperty(UIElements, ComputedStyleType, "borderBottomColor", "UnityEngine.Color");

        internal static readonly EngineMember ComputedStyleTransitionProperty = ReadProperty(UIElements,
            ComputedStyleType, "transitionProperty", "System.Collections.Generic.List`1[UnityEngine.UIElements.StylePropertyName]");

        internal static readonly EngineMember ComputedStyleTransitionDuration = ReadProperty(UIElements,
            ComputedStyleType, "transitionDuration", "System.Collections.Generic.List`1[UnityEngine.UIElements.TimeValue]");

        internal static readonly EngineMember ComputedStyleTransitionDelay = ReadProperty(UIElements,
            ComputedStyleType, "transitionDelay", "System.Collections.Generic.List`1[UnityEngine.UIElements.TimeValue]");

        internal static readonly EngineMember ComputedStyleTransitionTimingFunction = ReadProperty(UIElements,
            ComputedStyleType, "transitionTimingFunction", "System.Collections.Generic.List`1[UnityEngine.UIElements.EasingFunction]");

        internal static readonly EngineMember HasRunningStyleAnimation = Method(UIElements,
            VisualElementType, "HasRunningAnimation", "System.Boolean", "enum:UnityEngine.UIElements.StyleSheets.StylePropertyId");

        // RunningStyleAnimations' read of whether a transition runs on an element at all.
        internal static readonly EngineMember HasRunningStyleAnimations =
            ReadProperty(UIElements, VisualElementType, "hasRunningAnimations", "System.Boolean");

        // StyleAnimationScheduler's wait for a tween enter's or exit's from-pose to be styled, and which it clears
        // to have an element styled before an enter takes that pose as a first style.
        internal static readonly EngineMember ElementStyleInitialized =
            WrittenProperty(UIElements, VisualElementType, "styleInitialized", "System.Boolean");

        // StyleFilterEngineWrite's filter write past a running transform-origin transition.
        internal static readonly EngineMember CancelStyleAnimation = Method(UIElements,
            VisualElementType, "CancelAnimation", "System.Void", "enum:UnityEngine.UIElements.StyleSheets.StylePropertyId");

        internal static readonly EngineMember StylePropertyNameId = ReadProperty(UIElements,
            "UnityEngine.UIElements.StylePropertyName", "id", StylePropertyIdShape);

        // StyleCascade's cascaded corner radii, and the longhands a shorthand in a transition list stands for.
        internal static readonly EngineMember ComputedStyleBorderTopLeftRadius =
            ReadProperty(UIElements, ComputedStyleType, "borderTopLeftRadius", "UnityEngine.UIElements.Length");

        internal static readonly EngineMember ComputedStyleBorderTopRightRadius =
            ReadProperty(UIElements, ComputedStyleType, "borderTopRightRadius", "UnityEngine.UIElements.Length");

        internal static readonly EngineMember ComputedStyleBorderBottomRightRadius =
            ReadProperty(UIElements, ComputedStyleType, "borderBottomRightRadius", "UnityEngine.UIElements.Length");

        internal static readonly EngineMember ComputedStyleBorderBottomLeftRadius =
            ReadProperty(UIElements, ComputedStyleType, "borderBottomLeftRadius", "UnityEngine.UIElements.Length");

        // ProjectedCornerFace's reading of the face its rules give an element beneath the inline slots it writes, with the
        // border colours above.
        internal static readonly EngineMember ComputedStyleBackgroundColor =
            ReadProperty(UIElements, ComputedStyleType, "backgroundColor", "UnityEngine.Color");

        internal static readonly EngineMember ComputedStyleBackgroundImage =
            ReadProperty(UIElements, ComputedStyleType, "backgroundImage", "UnityEngine.UIElements.Background");

        internal static readonly EngineMember ComputedStyleBackgroundPositionX =
            ReadProperty(UIElements, ComputedStyleType, "backgroundPositionX", "UnityEngine.UIElements.BackgroundPosition");

        internal static readonly EngineMember ComputedStyleBackgroundPositionY =
            ReadProperty(UIElements, ComputedStyleType, "backgroundPositionY", "UnityEngine.UIElements.BackgroundPosition");

        internal static readonly EngineMember ComputedStyleBackgroundRepeat =
            ReadProperty(UIElements, ComputedStyleType, "backgroundRepeat", "UnityEngine.UIElements.BackgroundRepeat");

        internal static readonly EngineMember ComputedStyleBackgroundSize =
            ReadProperty(UIElements, ComputedStyleType, "backgroundSize", "UnityEngine.UIElements.BackgroundSize");

        // TextLineBox's and FieldLineBox's reading of the alignment beneath the middle-* one they write inline.
        internal static readonly EngineMember ComputedStyleUnityTextAlign =
            ReadProperty(UIElements, ComputedStyleType, "unityTextAlign", "enum:UnityEngine.TextAnchor");

        // ProjectedCornerFace's reading of whether an element clips its content: the element's own computed style, inline
        // style included, since IResolvedStyle carries no overflow.
        internal static readonly EngineMember ComputedStyleOverflow =
            ReadProperty(UIElements, ComputedStyleType, "overflow", "enum:UnityEngine.UIElements.OverflowInternal");

        // BackdropFilterLayer's mapping of an element onto the target UI Toolkit is drawing it into: the viewport and
        // projection the renderer has set while it runs an immediate-mode element, and the rectangle it clips that
        // element to.
        private const string RendererUtilityType = "UnityEngine.UIElements.UIR.Utility";

        internal static readonly EngineMember RendererActiveViewport =
            Method(UIElements, RendererUtilityType, "GetActiveViewport", "UnityEngine.RectInt");

        internal static readonly EngineMember RendererProjection =
            Method(UIElements, RendererUtilityType, "GetUnityProjectionMatrix", "UnityEngine.Matrix4x4");

        internal static readonly EngineMember ElementWorldClip =
            ReadProperty(UIElements, VisualElementType, "worldClip", "UnityEngine.Rect");

        // The stencil test the renderer draws an element's children under, which a masking ancestor (a rounded overflow
        // clip, a clip-path wrapper) changes: an element's render data, the one its filter roots its children in where
        // it has one, and that data's reference and mask depth.
        private const string RenderDataType = "UnityEngine.UIElements.UIR.RenderData";

        internal static readonly EngineMember ElementRenderData = Field(UIElements, VisualElementType, "renderData", RenderDataType);

        internal static readonly EngineMember ElementNestedRenderData =
            Field(UIElements, VisualElementType, "nestedRenderData", RenderDataType);

        internal static readonly EngineMember RenderDataChildrenStencilRef =
            Field(UIElements, RenderDataType, "childrenStencilRef", "System.Int32");

        internal static readonly EngineMember RenderDataChildrenMaskDepth =
            Field(UIElements, RenderDataType, "childrenMaskDepth", "System.Int32");

        internal static readonly EngineMember IsMatchingShorthand = Method(UIElements,
            "UnityEngine.UIElements.StyleSheets.StylePropertyUtil", "IsMatchingShorthand", "System.Boolean",
            StylePropertyIdShape, StylePropertyIdShape);

        // The transitions a panel's style animation system is running, read by NativeTransitionVelocity (a running
        // transition's timing and values), RunningStyleTransition (the same, and what a reversal of it runs back to) and
        // StyleTransitionInterpolation (the same, and the factor a reversal of it is shortened by).
        // The generic members declare the shape "*", which any type satisfies, because a field typed by a generic
        // parameter has no spelling.
        private const string AnimationSystemType = "UnityEngine.UIElements.StylePropertyAnimationSystem";
        private const string StylePropertyIdType = "UnityEngine.UIElements.StyleSheets.StylePropertyId";
        private const string StylePropertyIdShape = "enum:" + StylePropertyIdType;

        internal static readonly EngineMember PanelStyleAnimationSystem = ReadProperty(UIElements,
            "UnityEngine.UIElements.BaseVisualElementPanel", "styleAnimationSystem",
            "UnityEngine.UIElements.IStylePropertyAnimationSystem");

        internal static readonly EngineMember AnimationSystemValues = Field(UIElements, AnimationSystemType,
            "m_PropertyToValues", "System.Collections.Generic.Dictionary`2[" + StylePropertyIdShape + ","
            + AnimationSystemType + "+Values]");

        internal static readonly EngineMember AnimationSystemFloats =
            Field(UIElements, AnimationSystemType, "m_Floats", AnimationSystemType + "+ValuesFloat");

        internal static readonly EngineMember AnimationSystemRotates =
            Field(UIElements, AnimationSystemType, "m_Rotate", AnimationSystemType + "+ValuesRotate");

        internal static readonly EngineMember AnimationSystemTranslates =
            Field(UIElements, AnimationSystemType, "m_Translate", AnimationSystemType + "+ValuesTranslate");

        internal static readonly EngineMember AnimationSystemScales =
            Field(UIElements, AnimationSystemType, "m_Scale", AnimationSystemType + "+ValuesScale");

        internal static readonly EngineMember AnimationSystemTime =
            Field(UIElements, AnimationSystemType, "m_CurrentTime", "System.Double");

        internal static readonly EngineMember AnimationSystemLengths =
            Field(UIElements, AnimationSystemType, "m_Lengths", AnimationSystemType + "+ValuesLength");

        internal static readonly EngineMember AnimationValuesRunning =
            Field(UIElements, AnimationSystemType + "+Values`1", "running", "*");

        internal static readonly EngineMember AnimationDataSetIndexOf = Method(UIElements,
            AnimationSystemType + "+AnimationDataSet`2", "IndexOf", "System.Boolean",
            "UnityEngine.UIElements.VisualElement", StylePropertyIdShape, "System.Int32&");

        // RunningStyleTransition.Retime's and StyleTransitionInterpolation.Take's write of a retimed transition's current
        // frame.
        internal static readonly EngineMember AnimationValuesUpdateValues =
            Method(UIElements, AnimationSystemType + "+Values", "UpdateValues", "System.Void");

        internal static readonly EngineMember AnimationValuesUpdateComputedStyleAt =
            Method(UIElements, AnimationSystemType + "+Values", "UpdateComputedStyle", "System.Void", "System.Int32");

        internal static readonly EngineMember AnimationValuesStartTransition = Method(UIElements,
            AnimationSystemType + "+Values`1", "StartTransition", "System.Boolean", "UnityEngine.UIElements.VisualElement",
            StylePropertyIdShape, "*", "*", "System.Single", "System.Single",
            "System.Func`2[System.Single,System.Single]", "System.Double");

        // CancelledTransitionEvents' reads of the events a set of transitions has waiting for its next update.
        internal static readonly EngineMember AnimationValuesNextEvents =
            Field(UIElements, AnimationSystemType + "+Values`1", "m_NextFrameEventsState", "*");

        internal static readonly EngineMember AnimationEventsStateChanged = Method(UIElements,
            AnimationSystemType + "+Values`1+TransitionEventsFrameState", "StateChanged", "System.Boolean");

        internal static readonly EngineMember AnimationEventsClear = Method(UIElements,
            AnimationSystemType + "+Values`1+TransitionEventsFrameState", "Clear", "System.Void");

        internal static readonly EngineMember AnimationDataSetTiming =
            Field(UIElements, AnimationSystemType + "+AnimationDataSet`2", "timing", "*");

        internal static readonly EngineMember AnimationDataSetStyle =
            Field(UIElements, AnimationSystemType + "+AnimationDataSet`2", "style", "*");

        internal static readonly EngineMember AnimationTimingStart =
            Field(UIElements, AnimationSystemType + "+Values`1+TimingData", "startTime", "System.Double");

        internal static readonly EngineMember AnimationTimingDuration =
            Field(UIElements, AnimationSystemType + "+Values`1+TimingData", "duration", "System.Single");

        internal static readonly EngineMember AnimationTimingEasing = Field(UIElements,
            AnimationSystemType + "+Values`1+TimingData", "easingCurve", "System.Func`2[System.Single,System.Single]");

        internal static readonly EngineMember AnimationTimingEased =
            Field(UIElements, AnimationSystemType + "+Values`1+TimingData", "easedProgress", "System.Single");

        internal static readonly EngineMember AnimationTimingReversingShortening = Field(UIElements,
            AnimationSystemType + "+Values`1+TimingData", "reversingShorteningFactor", "System.Single");

        internal static readonly EngineMember AnimationTimingDelay =
            Field(UIElements, AnimationSystemType + "+Values`1+TimingData", "delay", "System.Single");

        internal static readonly EngineMember AnimationStyleStart =
            Field(UIElements, AnimationSystemType + "+Values`1+StyleData", "startValue", "*");

        internal static readonly EngineMember AnimationStyleEnd =
            Field(UIElements, AnimationSystemType + "+Values`1+StyleData", "endValue", "*");

        internal static readonly EngineMember AnimationStyleReversingStart = Field(UIElements,
            AnimationSystemType + "+Values`1+StyleData", "reversingAdjustedStartValue", "*");

        internal static readonly EngineMember AnimationCurrentValue =
            Field(UIElements, AnimationSystemType + "+Values`1+StyleData", "currentValue", "*");

        internal static readonly EngineMember OpacityPropertyId =
            Field(UIElements, StylePropertyIdType, "Opacity", StylePropertyIdShape);

        internal static readonly EngineMember RotatePropertyId =
            Field(UIElements, StylePropertyIdType, "Rotate", StylePropertyIdShape);

        internal static readonly EngineMember TranslatePropertyId =
            Field(UIElements, StylePropertyIdType, "Translate", StylePropertyIdShape);

        internal static readonly EngineMember ScalePropertyId =
            Field(UIElements, StylePropertyIdType, "Scale", StylePropertyIdShape);

        internal static readonly EngineMember BorderTopLeftRadiusPropertyId =
            Field(UIElements, StylePropertyIdType, "BorderTopLeftRadius", StylePropertyIdShape);

        internal static readonly EngineMember BorderTopRightRadiusPropertyId =
            Field(UIElements, StylePropertyIdType, "BorderTopRightRadius", StylePropertyIdShape);

        internal static readonly EngineMember BorderBottomRightRadiusPropertyId =
            Field(UIElements, StylePropertyIdType, "BorderBottomRightRadius", StylePropertyIdShape);

        internal static readonly EngineMember BorderBottomLeftRadiusPropertyId =
            Field(UIElements, StylePropertyIdType, "BorderBottomLeftRadius", StylePropertyIdShape);

        // OutlineHosting: whether an element clips what it holds, and whether the panel's hierarchy changed.
        internal static readonly EngineMember PanelHierarchyVersion =
            ReadProperty(UIElements, "UnityEngine.UIElements.BaseVisualElementPanel", "hierarchyVersion", "System.UInt32");

        internal static readonly EngineMember ElementShouldClip =
            Method(UIElements, VisualElementType, "ShouldClip", "System.Boolean");

        // StyleFontUnits: the font asset an element's text is drawn with.
        internal static readonly EngineMember ElementFontAsset = Method(UIElements, "UnityEngine.UIElements.TextUtilities",
            "GetFontAsset", "UnityEngine.TextCore.Text.FontAsset", VisualElementType);

        // FiberLayoutReflow's layout computation ahead of a commit's layout reads.
        private const string UpdatePhaseType = "UnityEngine.UIElements.VisualTreeUpdatePhase";
        private const string UpdatePhaseShape = "enum:" + UpdatePhaseType;
        private const string LayoutNodeType = "UnityEngine.UIElements.Layout.LayoutNode";
        private const string VersionChangeType = "UnityEngine.UIElements.VersionChangeType";

        internal static readonly EngineMember PanelGetUpdater = Method(UIElements, "UnityEngine.UIElements.Panel",
            "GetUpdater", "UnityEngine.UIElements.IVisualTreeUpdater", UpdatePhaseShape);

        // Also RelationalTreeWatch's poll: whether the panel changed since the poll last re-derived.
        internal static readonly EngineMember PanelVersion =
            ReadProperty(UIElements, "UnityEngine.UIElements.Panel", "version", "System.UInt32");

        // PanelStyleChanges' hearing of each change of an element's style.
        internal static readonly EngineMember PanelChangeReceiver = Field(UIElements, "UnityEngine.UIElements.Panel",
            "m_PanelChangeReceiver", "UnityEngine.UIElements.IDebugPanelChangeReceiver");

        internal static readonly EngineMember PanelChangeReceiverRead = ReadProperty(UIElements, "UnityEngine.UIElements.Panel",
            "panelChangeReceiver", "UnityEngine.UIElements.IDebugPanelChangeReceiver");

        internal static readonly EngineMember StyleUpdaterApplying =
            Field(UIElements, "UnityEngine.UIElements.VisualTreeStyleUpdater", "m_IsApplyingStyles", "System.Boolean");

        internal static readonly EngineMember StylesUpdatePhase = Field(UIElements, UpdatePhaseType, "Styles", UpdatePhaseShape);

        internal static readonly EngineMember StyleUpdaterUpdate =
            Method(UIElements, "UnityEngine.UIElements.VisualTreeStyleUpdater", "Update", "System.Void");

        internal static readonly EngineMember ElementLayoutNode =
            Field(UIElements, VisualElementType, "m_LayoutNode", LayoutNodeType);

        internal static readonly EngineMember LayoutNodeCalculate =
            Method(UIElements, LayoutNodeType, "CalculateLayout", "System.Void", "System.Single", "System.Single");

        internal static readonly EngineMember LayoutNodeDirty =
            WrittenProperty(UIElements, LayoutNodeType, "IsDirty", "System.Boolean");

        internal static readonly EngineMember LayoutNodeHasNewLayout =
            ReadProperty(UIElements, LayoutNodeType, "HasNewLayout", "System.Boolean");

        internal static readonly EngineMember LayoutNodeCopyStyle =
            Method(UIElements, LayoutNodeType, "CopyStyle", "System.Void", LayoutNodeType);

        // ChildLayoutOrder's rebuild of a parent's layout children in an order other than its paint order.
        internal static readonly EngineMember LayoutNodeClear = Method(UIElements, LayoutNodeType, "Clear", "System.Void");

        internal static readonly EngineMember LayoutNodeInsert =
            Method(UIElements, LayoutNodeType, "Insert", "System.Void", "System.Int32", LayoutNodeType);

        internal static readonly EngineMember ElementLastLayout = Field(UIElements, VisualElementType, "lastLayout", "UnityEngine.Rect");

        internal static readonly EngineMember ElementIncrementVersion = Method(UIElements, VisualElementType,
            "IncrementVersion", "System.Void", "enum:" + VersionChangeType);

        internal static readonly EngineMember TransformVersionChange =
            Field(UIElements, VersionChangeType, "Transform", "enum:" + VersionChangeType);

        // LineBoxFontOwner's reading of the font an element's rules and parent give it beneath its inline value, as
        // UI Toolkit's own TextUtilities.GetFontAsset reads it.
        // StyleInheritedTransition's reads of the inherited longhands UI Toolkit interpolates.
        internal static readonly EngineMember ComputedStyleColor =
            ReadProperty(UIElements, ComputedStyleType, "color", "UnityEngine.Color");

        internal static readonly EngineMember ComputedStyleFontSize =
            ReadProperty(UIElements, ComputedStyleType, "fontSize", "UnityEngine.UIElements.Length");

        internal static readonly EngineMember ComputedStyleLetterSpacing =
            ReadProperty(UIElements, ComputedStyleType, "letterSpacing", "UnityEngine.UIElements.Length");

        internal static readonly EngineMember ComputedStyleWordSpacing =
            ReadProperty(UIElements, ComputedStyleType, "wordSpacing", "UnityEngine.UIElements.Length");

        internal static readonly EngineMember ComputedStyleUnityParagraphSpacing =
            ReadProperty(UIElements, ComputedStyleType, "unityParagraphSpacing", "UnityEngine.UIElements.Length");

        internal static readonly EngineMember ComputedStyleUnityTextOutlineColor =
            ReadProperty(UIElements, ComputedStyleType, "unityTextOutlineColor", "UnityEngine.Color");

        internal static readonly EngineMember ComputedStyleUnityTextOutlineWidth =
            ReadProperty(UIElements, ComputedStyleType, "unityTextOutlineWidth", "System.Single");

        internal static readonly EngineMember ComputedStyleTextShadow =
            ReadProperty(UIElements, ComputedStyleType, "textShadow", "UnityEngine.UIElements.TextShadow");

        internal static readonly EngineMember ComputedStyleVisibility =
            ReadProperty(UIElements, ComputedStyleType, "visibility", "enum:UnityEngine.UIElements.Visibility");

        internal static readonly EngineMember ComputedStyleUnityFontStyleAndWeight =
            ReadProperty(UIElements, ComputedStyleType, "unityFontStyleAndWeight", "enum:UnityEngine.FontStyle");

        internal static readonly EngineMember ComputedStyleUnityMaterial =
            ReadProperty(UIElements, ComputedStyleType, "unityMaterial", "UnityEngine.UIElements.MaterialDefinition");

        internal static readonly EngineMember ComputedStyleUnityFontDefinition =
            ReadProperty(UIElements, ComputedStyleType, "unityFontDefinition", "UnityEngine.UIElements.FontDefinition");

        internal static readonly EngineMember ComputedStyleUnityFont =
            ReadProperty(UIElements, ComputedStyleType, "unityFont", "UnityEngine.Font");

        internal static readonly EngineMember TextSettingsOfElement = Method(UIElements, "UnityEngine.UIElements.TextUtilities",
            "GetTextSettingsFrom", "UnityEngine.TextCore.Text.TextSettings", VisualElementType);

        internal static readonly EngineMember TextSettingsCachedFontAsset = Method(TextCore,
            "UnityEngine.TextCore.Text.TextSettings", "GetCachedFontAsset", "UnityEngine.TextCore.Text.FontAsset", "UnityEngine.Font");

        // LineBoxFont's upload of the atlases the text system queued, before it destroys one of them.
        internal static readonly EngineMember FontAssetUpdateAtlasTexturesInQueue = Method(TextCore,
            "UnityEngine.TextCore.Text.FontAsset", "UpdateAtlasTexturesInQueue", "System.Void");

        // LineBoxFont's hand-over of a copy's rewritten fallback and weight tables to a native asset created already.
        internal static readonly EngineMember FontAssetNativeFontAsset =
            Field(TextCore, "UnityEngine.TextCore.Text.FontAsset", "m_NativeFontAsset", "System.IntPtr");

        internal static readonly EngineMember FontAssetUpdateFallbacks = Method(TextCore,
            "UnityEngine.TextCore.Text.FontAsset", "UpdateFallbacks", "System.Void");

        internal static readonly EngineMember FontAssetUpdateWeightFallbacks = Method(TextCore,
            "UnityEngine.TextCore.Text.FontAsset", "UpdateWeightFallbacks", "System.Void");

        // LineBoxFont's reading of whether a dynamic asset without a source font can still rasterise from a file path.
        internal static readonly EngineMember FontAssetSourceFontFilePath =
            Field(TextCore, "UnityEngine.TextCore.Text.FontAsset", "m_SourceFontFilePath", "System.String");

        // TextLineBox's request for a fresh measure of an element whose line height changed under it.
        internal static readonly EngineMember LayoutVersionChange =
            Field(UIElements, VersionChangeType, "Layout", "enum:" + VersionChangeType);

        internal static readonly EngineMember PanelDuringLayoutPhase = ReadProperty(UIElements,
            "UnityEngine.UIElements.BaseVisualElementPanel", "duringLayoutPhase", "System.Boolean");

        // RelationalTreeWatch's hearing of a hierarchy change made outside a pass.
        private const string PanelType = "UnityEngine.UIElements.BaseVisualElementPanel";
        private const string HierarchyEventType = "UnityEngine.UIElements.HierarchyEvent";
        private const string HierarchyChangeType = "UnityEngine.UIElements.HierarchyChangeType";
        private const string HierarchyChangeShape = "enum:" + HierarchyChangeType;

        internal static readonly EngineMember PanelHierarchyChangedAdd =
            Method(UIElements, PanelType, "add_hierarchyChanged", "System.Void", HierarchyEventType);

        internal static readonly EngineMember PanelHierarchyChangedRemove =
            Method(UIElements, PanelType, "remove_hierarchyChanged", "System.Void", HierarchyEventType);

        internal static readonly EngineMember HierarchyAddedToParent =
            Field(UIElements, HierarchyChangeType, "AddedToParent", HierarchyChangeShape);

        internal static readonly EngineMember HierarchyRemovedFromParent =
            Field(UIElements, HierarchyChangeType, "RemovedFromParent", HierarchyChangeShape);

        internal static readonly EngineMember HierarchyChildrenReordered =
            Field(UIElements, HierarchyChangeType, "ChildrenReordered", HierarchyChangeShape);

        // A shape every type satisfies, for a member typed by a generic parameter.
        private const string AnyShape = "*";
        // StyleCustomProperties' reading of the custom properties a stylesheet declares.
        private const string VariableContextType = "UnityEngine.UIElements.StyleVariableContext";
        private const string StyleVariableType = "UnityEngine.UIElements.StyleVariable";
        private const string StyleValueHandleType = "UnityEngine.UIElements.StyleValueHandle";

        internal static readonly EngineMember ElementVariableContext =
            Field(UIElements, VisualElementType, "variableContext", VariableContextType);

        internal static readonly EngineMember VariableContextConstruct =
            ConstructedType(UIElements, VariableContextType, "System.Object");

        internal static readonly EngineMember VariableContextVariables = ReadProperty(UIElements, VariableContextType,
            "variables", "System.Collections.Generic.List`1[" + StyleVariableType + "]");

        internal static readonly EngineMember StyleVariableName = Field(UIElements, StyleVariableType, "name", "System.String");

        internal static readonly EngineMember StyleVariableSheet = Field(UIElements, StyleVariableType, "sheet", StyleSheetType);

        internal static readonly EngineMember StyleVariableHandles =
            Field(UIElements, StyleVariableType, "handles", StyleValueHandleType + "[]");

        internal static readonly EngineMember StyleValueHandleKind = ReadProperty(UIElements, StyleValueHandleType,
            "valueType", "enum:UnityEngine.UIElements.StyleValueType");

        internal static readonly EngineMember StyleSheetReadAsString = Method(UIElements,
            "UnityEngine.UIElements.StyleSheets.StyleSheetExtensions", "ReadAsString", "System.String", StyleSheetType,
            StyleValueHandleType);

        internal static readonly EngineMember StyleSheetReadColor =
            Method(UIElements, StyleSheetType, "ReadColor", "UnityEngine.Color", StyleValueHandleType);

        internal static readonly EngineMember StyleSheetReadFloat =
            Method(UIElements, StyleSheetType, "ReadFloat", "System.Single", StyleValueHandleType);

        // BorderPreflight's read of the rules that match an element: the matcher the UI Builder's inspector drives,
        // and the records it leaves.
        private const string MatchedRulesExtractorType = "UnityEngine.UIElements.MatchedRulesExtractor";
        private const string SelectorMatchRecordType = "UnityEngine.UIElements.StyleSheets.SelectorMatchRecord";

        // BorderPreflight also reads whether a rule's border width is zero, through StylePropertyValues and these.
        internal static readonly EngineMember StyleSheetReadDimension = Method(UIElements, StyleSheetType, "ReadDimension",
            "UnityEngine.UIElements.StyleSheets.Dimension", StyleValueHandleType);

        internal static readonly EngineMember DimensionValue =
            Field(UIElements, "UnityEngine.UIElements.StyleSheets.Dimension", "value", "System.Single");

        internal static readonly EngineMember StyleSheetReadKeyword = Method(UIElements, StyleSheetType, "ReadKeyword",
            "enum:UnityEngine.UIElements.StyleValueKeyword", StyleValueHandleType);

        // The name a type selector matches an element by.
        internal static readonly EngineMember ElementTypeName =
            ReadProperty(UIElements, VisualElementType, "typeName", "System.String");

        internal static readonly EngineMember MatchedRulesExtractorConstruct = Constructor(UIElements,
            MatchedRulesExtractorType, "System.Func`2[UnityEngine.UIElements.StyleSheet,System.String]");

        internal static readonly EngineMember MatchedRulesExtractorFind =
            Method(UIElements, MatchedRulesExtractorType, "FindMatchingRules", "System.Void", VisualElementType);

        internal static readonly EngineMember MatchedRulesExtractorClear =
            Method(UIElements, MatchedRulesExtractorType, "Clear", "System.Void");

        internal static readonly EngineMember MatchedRulesExtractorRecords = Field(UIElements, MatchedRulesExtractorType,
            "matchRecords", "System.Collections.Generic.List`1[" + SelectorMatchRecordType + "]");

        internal static readonly EngineMember SelectorMatchRecordSheet =
            Field(UIElements, SelectorMatchRecordType, "sheet", StyleSheetType);

        internal static readonly EngineMember SelectorMatchRecordSelector = Field(UIElements, SelectorMatchRecordType,
            "complexSelector", "UnityEngine.UIElements.StyleComplexSelector");

        internal static readonly EngineMember StyleComplexSelectorRule = ReadProperty(UIElements,
            "UnityEngine.UIElements.StyleComplexSelector", "rule", "UnityEngine.UIElements.StyleRule");

        // The flag that ranks a sheet's rules below those of every sheet without it; a control theme carries it.
        internal static readonly EngineMember StyleSheetIsDefault =
            WrittenProperty(UIElements, StyleSheetType, "isDefaultStyleSheet", "System.Boolean");

        // SnappedBorderSheets' build of a stylesheet at run time: the builder the importer drives, with the selector
        // part and the dimension it takes.
        private const string StyleSheetBuilderType = "UnityEngine.UIElements.StyleSheets.StyleSheetBuilder";
        private const string StyleSelectorPartTypeName = "UnityEngine.UIElements.StyleSelectorPart";
        private const string DimensionType = "UnityEngine.UIElements.StyleSheets.Dimension";

        internal static readonly EngineMember StyleSheetBuilderConstruct =
            ConstructedType(UIElements, StyleSheetBuilderType, "System.Object");

        internal static readonly EngineMember StyleSheetBuilderBeginRule = Method(UIElements, StyleSheetBuilderType,
            "BeginRule", "UnityEngine.UIElements.StyleRule", "System.Int32");

        internal static readonly EngineMember StyleSheetBuilderBeginComplexSelector = Method(UIElements,
            StyleSheetBuilderType, "BeginComplexSelector", StyleSheetBuilderType + "+ComplexSelectorScope", "System.Int32");

        internal static readonly EngineMember StyleSheetBuilderAddSimpleSelector = Method(UIElements,
            StyleSheetBuilderType, "AddSimpleSelector", "System.Void", StyleSelectorPartTypeName + "[]",
            "enum:UnityEngine.UIElements.StyleSelectorRelationship");

        internal static readonly EngineMember StyleSheetBuilderEndComplexSelector =
            Method(UIElements, StyleSheetBuilderType, "EndComplexSelector", "System.Void");

        internal static readonly EngineMember StyleSheetBuilderBeginProperty = Method(UIElements, StyleSheetBuilderType,
            "BeginProperty", "UnityEngine.UIElements.StyleProperty", "System.String", "System.Int32");

        internal static readonly EngineMember StyleSheetBuilderAddDimension =
            Method(UIElements, StyleSheetBuilderType, "AddValue", "System.Void", DimensionType);

        internal static readonly EngineMember StyleSheetBuilderAddFloat =
            Method(UIElements, StyleSheetBuilderType, "AddValue", "System.Void", "System.Single");

        internal static readonly EngineMember StyleSheetBuilderAddKeyword = Method(UIElements, StyleSheetBuilderType,
            "AddValue", "System.Void", "enum:UnityEngine.UIElements.StyleValueKeyword");

        internal static readonly EngineMember StyleSheetBuilderEndProperty =
            Method(UIElements, StyleSheetBuilderType, "EndProperty", "System.Void");

        internal static readonly EngineMember StyleSheetBuilderEndRule =
            Method(UIElements, StyleSheetBuilderType, "EndRule", "System.Int32");

        internal static readonly EngineMember StyleSheetBuilderBuildTo =
            Method(UIElements, StyleSheetBuilderType, "BuildTo", "System.Void", StyleSheetType);

        internal static readonly EngineMember StyleSelectorPartCreateClass = Method(UIElements, StyleSelectorPartTypeName,
            "CreateClass", StyleSelectorPartTypeName, "System.String");

        internal static readonly EngineMember StyleValueKeywordUnset = Field(UIElements,
            "UnityEngine.UIElements.StyleValueKeyword", "Unset", "enum:UnityEngine.UIElements.StyleValueKeyword");

        internal static readonly EngineMember DimensionUnitPixel =
            Field(UIElements, DimensionType + "+Unit", "Pixel", "enum:" + DimensionType + "+Unit");

        // PreflightInlineRule's colours: the rule an element's inline style holds below its inline values (the one a UXML
        // style attribute fills), built with the same builder and given the colour the builder takes, and the inline
        // style's own per-property write and revert.
        private const string StyleRuleTypeName = "UnityEngine.UIElements.StyleRule";
        private const string StylePropertyTypeName = "UnityEngine.UIElements.StyleProperty";
        private const string InlineStyleAccessType = "UnityEngine.UIElements.InlineStyleAccess";
        private const string InlineRuleType = InlineStyleAccessType + "+InlineRule";
        private const string StyleValueTypeName = "UnityEngine.UIElements.StyleSheets.StyleValue";
        private const string ColorType = "UnityEngine.Color";

        internal static readonly EngineMember StyleSheetBuilderAddColor =
            Method(UIElements, StyleSheetBuilderType, "AddValue", "System.Void", ColorType);

        internal static readonly EngineMember StyleSheetColors = Field(UIElements, StyleSheetType, "colors", ColorType + "[]");

        internal static readonly EngineMember StyleRuleSetProperties =
            Method(UIElements, StyleRuleTypeName, "SetProperties", "System.Void", StylePropertyTypeName + "[]");

        // MotionPoseSheets' cut of a copied stylesheet down to the rules it is for.
        internal static readonly EngineMember StyleSheetSetRules =
            Method(UIElements, StyleSheetType, "SetRules", "System.Void", StyleRuleTypeName + "[]");

        internal static readonly EngineMember StyleSheetFlattenImports =
            Method(UIElements, StyleSheetType, "FlattenImportedStyleSheetsRecursive", "System.Void");

        internal static readonly EngineMember ElementSetInlineRule =
            Method(UIElements, VisualElementType, "SetInlineRule", "System.Void", StyleSheetType, StyleRuleTypeName);

        internal static readonly EngineMember ElementInlineStyleAccess =
            Field(UIElements, VisualElementType, "inlineStyleAccess", InlineStyleAccessType);

        internal static readonly EngineMember InlineStyleAccessInlineRule =
            ReadProperty(UIElements, InlineStyleAccessType, "inlineRule", InlineRuleType);

        internal static readonly EngineMember InlineRuleSheet = Field(UIElements, InlineRuleType, "sheet", StyleSheetType);

        internal static readonly EngineMember InlineRuleRule = Field(UIElements, InlineRuleType, "rule", StyleRuleTypeName);

        internal static readonly EngineMember InlineStyleAccessApplyValue =
            Method(UIElements, InlineStyleAccessType, "ApplyStyleValue", "System.Void", StyleValueTypeName);

        internal static readonly EngineMember InlineStyleAccessRemoveValue =
            Method(UIElements, InlineStyleAccessType, "RemoveInlineStyle", "System.Boolean", StylePropertyIdShape);

        internal static readonly EngineMember StyleValueId = Field(UIElements, StyleValueTypeName, "id", StylePropertyIdShape);

        internal static readonly EngineMember StyleValueColor = Field(UIElements, StyleValueTypeName, "color", ColorType);

        internal static readonly EngineMember BorderTopColorPropertyId =
            Field(UIElements, StylePropertyIdType, "BorderTopColor", StylePropertyIdShape);

        internal static readonly EngineMember BorderRightColorPropertyId =
            Field(UIElements, StylePropertyIdType, "BorderRightColor", StylePropertyIdShape);

        internal static readonly EngineMember BorderBottomColorPropertyId =
            Field(UIElements, StylePropertyIdType, "BorderBottomColor", StylePropertyIdShape);

        internal static readonly EngineMember BorderLeftColorPropertyId =
            Field(UIElements, StylePropertyIdType, "BorderLeftColor", StylePropertyIdShape);

        // ProjectedCornerFace's reading of the inline background-image entry an element holds.
        internal static readonly EngineMember StyleValueCollectionTryGetValue = Method(UIElements,
            "UnityEngine.UIElements.StyleValueCollection", "TryGetStyleValue", "System.Boolean", StylePropertyIdShape,
            StyleValueTypeName + "&");

        internal static readonly EngineMember StyleValueKeyword =
            Field(UIElements, StyleValueTypeName, "keyword", "enum:UnityEngine.UIElements.StyleKeyword");

        internal static readonly EngineMember StyleValueResource =
            Field(UIElements, StyleValueTypeName, "resource", "System.Runtime.InteropServices.GCHandle");

        internal static readonly EngineMember BackgroundImagePropertyId =
            Field(UIElements, StylePropertyIdType, "BackgroundImage", StylePropertyIdShape);

        // VelvetPreviewPanel.Render's frame: the screen-space runtime panels in sorting order, and the update, repaint
        // and render it calls on those drawing into its texture, with the end of the repaint pass.
        private const string RuntimeUtilityType = "UnityEngine.UIElements.UIElementsRuntimeUtility";
        private const string RuntimePanelType = "UnityEngine.UIElements.BaseRuntimePanel";

        internal static readonly EngineMember SortedScreenOverlayPanels = Method(UIElements, RuntimeUtilityType,
            "GetSortedScreenOverlayPlayerPanels", "System.Collections.Generic.List`1[" + RuntimePanelType + "]");

        internal static readonly EngineMember RuntimePanelUpdate = Method(UIElements, RuntimePanelType, "Update", "System.Void");

        internal static readonly EngineMember RepaintRuntimePanel =
            Method(UIElements, RuntimeUtilityType, "RepaintPanel", "System.Void", RuntimePanelType);

        internal static readonly EngineMember RuntimePanelRender = Method(UIElements, RuntimePanelType, "Render", "System.Void");

        internal static readonly EngineMember TextGenerationRepaintEnd =
            Method(TextCore, "UnityEngine.TextCore.Text.TextGenerationInfo", "OnRepaintEnd", "System.Void");

        // The clock Render moves on by a frame per pass: the function a panel reads its time through, and the time it
        // reads without one.
        private const string BasePanelType = "UnityEngine.UIElements.BaseVisualElementPanel";

        internal static readonly EngineMember PanelTimeFunction = WrittenProperty(UIElements, BasePanelType,
            "TimeSinceStartupFunc", "UnityEngine.UIElements.TimeFunction");

        internal static readonly EngineMember PanelDefaultTime =
            Method(UIElements, BasePanelType, "DefaultTimeSinceStartup", "System.Double");

        private const BindingFlags OwnMembers = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        internal readonly Assembly Assembly;

        /// <summary>The declaring type's <see cref="Type.FullName"/>, with <c>+</c> before a nested type.</summary>
        internal readonly string TypeName;

        internal readonly MemberTypes Kind;

        /// <summary>The member's name; for <see cref="MemberTypes.TypeInfo"/>, the same as <see cref="TypeName"/>.</summary>
        internal readonly string Name;

        /// <summary>A field's or a property's type, a type's base type, or a method's return type followed by its
        /// parameter types in parentheses. Names use <see cref="Type.FullName"/>, generic arguments use brackets,
        /// arrays use <c>[]</c>, and by-ref parameters use <c>&amp;</c>; <c>*</c> accepts any type. An <c>enum:</c> prefix requires an enum type.</summary>
        internal readonly string Shape;

        /// <summary>A property whose setter is called as well as its getter.</summary>
        internal readonly bool Writable;

        private EngineMember(Assembly assembly, string typeName, MemberTypes kind, string name, string shape,
            bool writable = false)
        {
            Assembly = assembly;
            TypeName = typeName;
            Kind = kind;
            Name = name;
            Shape = shape;
            Writable = writable;
        }

        private static EngineMember Field(Assembly assembly, string typeName, string name, string fieldType)
            => new(assembly, typeName, MemberTypes.Field, name, fieldType);

        private static EngineMember ReadProperty(Assembly assembly, string typeName, string name, string propertyType)
            => new(assembly, typeName, MemberTypes.Property, name, propertyType);

        private static EngineMember WrittenProperty(Assembly assembly, string typeName, string name, string propertyType)
            => new(assembly, typeName, MemberTypes.Property, name, propertyType, writable: true);

        // Return and parameter shapes distinguish overloads, including by-ref parameters.
        private static EngineMember Method(Assembly assembly, string typeName, string name, string returnType,
            params string[] parameterTypes)
            => new(assembly, typeName, MemberTypes.Method, name, Signature(returnType, parameterTypes));

        private static string Signature(string returnType, IEnumerable<string> parameterTypes)
            => $"{returnType}({string.Join(",", parameterTypes)})";

        // A constructor taking parameters, for a type that has no parameterless one (ConstructedType).
        private static EngineMember Constructor(Assembly assembly, string typeName, params string[] parameterTypes)
            => new(assembly, typeName, MemberTypes.Constructor, typeName, Signature("System.Void", parameterTypes));

        private static EngineMember ConstructedType(Assembly assembly, string typeName, string baseType)
            => new(assembly, typeName, MemberTypes.TypeInfo, typeName, baseType);

        /// <summary>Every member declared above, read off this type's own static fields so a new declaration needs no
        /// list of its own.</summary>
        internal static IEnumerable<EngineMember> Declared()
            => typeof(EngineMember).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
                .Where(field => field.FieldType == typeof(EngineMember))
                .Select(field => (EngineMember)field.GetValue(null));

        internal FieldInfo? ResolveField() => Resolve() as FieldInfo;

        internal PropertyInfo? ResolveProperty() => Resolve() as PropertyInfo;

        // Open-instance delegates over the property's getter or over the method, which read a value-typed result without
        // the box an invocation through the reflected member returns; null where the member does not resolve or the
        // runtime refuses to bind it (EngineMemberResolutionTests names each bind the runtime makes).
        internal TGetter? ResolveGetter<TGetter>() where TGetter : Delegate => Bound<TGetter>(ResolveProperty()?.GetMethod);

        internal TMethod? ResolveOpenDelegate<TMethod>() where TMethod : Delegate => Bound<TMethod>(ResolveMethod());

        // A delegate over the property's getter bound to target; null where the member does not resolve, target is not
        // of the type declaring it, or the runtime refuses the bind.
        internal TGetter? ResolveGetterOn<TGetter>(object target) where TGetter : Delegate
        {
            var getter = ResolveProperty()?.GetMethod;
            if (getter == null || !getter.DeclaringType!.IsInstanceOfType(target))
            {
                return null;
            }
            try
            {
                return (TGetter)Delegate.CreateDelegate(typeof(TGetter), target, getter);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        // Any exception: one escaping here fails the static initializer of RunningStyleAnimations, which holds the
        // delegates, and with it every read of either.
        private static TDelegate? Bound<TDelegate>(MethodInfo? method) where TDelegate : Delegate
        {
            try
            {
                return method == null ? null : (TDelegate)Delegate.CreateDelegate(typeof(TDelegate), method);
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal Type? ResolveType() => Resolve() as Type;

        internal MethodInfo? ResolveMethod() => Resolve() as MethodInfo;

        internal ConstructorInfo? ResolveConstructor() => Resolve() as ConstructorInfo;

        public override string ToString() => $"{TypeName}.{Name} ({Kind}: {Shape}{(Writable ? ", writable" : "")})";

        // Null rather than a throw when the member is missing or has changed shape, so a later engine leaves the
        // feature that reads it undone instead of failing the code around it. VelvetPreviewPanel.Render, called for
        // nothing but the frame its members draw, throws on that null instead.
        internal MemberInfo? Resolve()
        {
            var type = Assembly.GetType(TypeName);
            if (type == null) return null;

            if (Kind == MemberTypes.TypeInfo)
            {
                return MatchesType(type.BaseType, Shape) && type.GetConstructor(Type.EmptyTypes) != null ? type : null;
            }

            if (Kind == MemberTypes.Constructor)
            {
                return type.GetConstructors(OwnMembers).FirstOrDefault(constructor => MatchesParameters(constructor.GetParameters(), Shape));
            }

            if (Kind == MemberTypes.Method)
            {
                return type.GetMethods(OwnMembers).FirstOrDefault(method => method.Name == Name && MatchesMethod(method, Shape));
            }

            if (Kind == MemberTypes.Field)
            {
                return type.GetField(Name, OwnMembers) is { } field && MatchesType(field.FieldType, Shape) ? field : null;
            }

            return type.GetProperty(Name, OwnMembers) is { GetMethod: not null } property
                   && MatchesType(property.PropertyType, Shape)
                   && (!Writable || property.SetMethod != null)
                ? property
                : null;
        }

        private static bool MatchesParameters(ParameterInfo[] actual, string shape)
        {
            var opening = shape.IndexOf('(');
            if (opening < 0 || !shape.EndsWith(")", StringComparison.Ordinal)) return false;
            var expected = SplitShapes(shape.Substring(opening + 1, shape.Length - opening - 2));
            return actual.Length == expected.Length
                && actual.Select((parameter, index) => MatchesType(parameter.ParameterType, expected[index])).All(matches => matches);
        }

        private static bool MatchesMethod(MethodInfo method, string shape)
        {
            var opening = shape.IndexOf('(');
            // MUTANT_SURVIVES(equivalent): < -> <= feeds an empty return shape to MatchesType at opening zero; its element, generic and FullName checks still refuse that shape.
            // The first || -> && leaves both leading checks false: Signature supplies an opening parenthesis and appends the closing one.
            if (opening < 0 || !shape.EndsWith(")", StringComparison.Ordinal)
                || !MatchesType(method.ReturnType, shape.Substring(0, opening))) return false;
            var expected = SplitShapes(shape.Substring(opening + 1, shape.Length - opening - 2));
            var actual = method.GetParameters();
            return actual.Length == expected.Length
                && actual.Select((parameter, index) => MatchesType(parameter.ParameterType, expected[index])).All(matches => matches);
        }

        private static bool MatchesType(Type? type, string shape)
        {
            if (type == null) return false;
            if (shape == AnyShape) return true;
            if (shape.StartsWith("enum:", StringComparison.Ordinal))
                return type.IsEnum && MatchesType(type, shape.Substring(5));
            if (shape.EndsWith("&", StringComparison.Ordinal))
                return type.IsByRef && MatchesType(type.GetElementType(), shape.Substring(0, shape.Length - 1));
            if (shape.EndsWith("[]", StringComparison.Ordinal))
                return type.IsSZArray
                    && MatchesType(type.GetElementType(), shape.Substring(0, shape.Length - 2));
            var opening = shape.IndexOf('[');
            // MUTANT_SURVIVES(equivalent, boundary): an opening at zero still compares an empty prefix with the nonempty definition names required by the positive generic-resolution controls.
            if (opening < 0)
                return !type.HasElementType && !type.IsGenericType && type.FullName == shape;
            if (!type.IsGenericType || !shape.EndsWith("]", StringComparison.Ordinal)
                || type.GetGenericTypeDefinition().FullName != shape.Substring(0, opening)) return false;
            var expected = SplitShapes(shape.Substring(opening + 1, shape.Length - opening - 2));
            var actual = type.GetGenericArguments();
            return actual.Length == expected.Length
                && actual.Select((argument, index) => MatchesType(argument, expected[index])).All(matches => matches);
        }

        private static string[] SplitShapes(string shapes)
        {
            if (shapes.Length == 0) return Array.Empty<string>();
            var parts = new List<string>();
            var depth = 0;
            var from = 0;
            for (var i = 0; i < shapes.Length; i++)
            {
                if (shapes[i] == '[') depth++;
                if (shapes[i] == ']') depth--;
                if (shapes[i] != ',' || depth != 0) continue;
                parts.Add(shapes.Substring(from, i - from));
                from = i + 1;
            }
            parts.Add(shapes.Substring(from));
            return parts.ToArray();
        }
    }
}
