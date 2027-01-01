using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Regression coverage for pooled-element state ghosting: a primitive returned to <see cref="VNodePool"/>
    /// must be reset so it cannot carry state its previous node set onto its next consumer. The inline-style
    /// cases pin the inline-style clear in <c>FiberElementPoolReset.ResetCommonState</c>, which must remove EVERY
    /// inline property Velvet may set, including <c>letterSpacing</c> (written by the <c>tracking-[Npx]</c> arbitrary) — omitting it
    /// would let a recycled label keep its previous letter spacing and ghost it onto the next consumer whose
    /// node declares no <c>tracking-*</c> (the fresh node's empty oldClasses diff never clears it). The widget
    /// cases pin the per-widget reset helpers (<see cref="FiberTogglePoolHelper"/>,
    /// <see cref="FiberSliderPoolHelper"/>, <see cref="FiberTextFieldPoolHelper"/>) end-to-end through the
    /// reconciler: a Toggle / Slider / TextField rendered with non-default state, removed, and then recreated
    /// as a PLAIN widget rents the same pooled instance back, and the reset must scrub every widget-specific
    /// field or the plain node — which declares no value/label/range and so never overwrites them — observes
    /// the previous consumer's state (TextField additionally carries a PII security contract: a recycled
    /// field must not surface a prior password / value). All three are the same pooled-reuse ghosting class
    /// as the Button-children bug. GWT, one assert per case.
    /// The structural case pins the FULL reset surface: every settable inline style property is written and then
    /// compared against a freshly constructed element, so a property the reset leaves behind fails a test.
    /// Cases additionally reset an element that is still ATTACHED to a panel: clearing an inline value goes
    /// through the transition system, so the reset must not turn itself into a running animation that keeps
    /// painting what it just removed. They hold that for opacity and for rotate under a stylesheet's transition,
    /// the two properties the cases reach. Today's callers detach before
    /// resetting, which suppresses that path on its own; the cases pin the helper independently of that ordering.
    /// </summary>
    [TestFixture]
    internal sealed class PooledElementStyleGhostTests : VariantCleanupTestsBase
    {
        // Unit: the reset helper

        [Test]
        public void Given_ALabelWithInlineLetterSpacing_When_ResetForReuse_Then_LetterSpacingIsCleared()
        {
            // Arrange — a label carrying an inline letterSpacing, as tracking-[Npx] leaves on a removed label.
            var label = new Label();
            label.style.letterSpacing = 4f;
            Assume.That(label.style.letterSpacing.keyword, Is.Not.EqualTo(StyleKeyword.Null),
                "Precondition: the label starts with an inline letterSpacing");

            // Act — it is reset for reuse.
            FiberLabelPoolHelper.ResetLabelForReuse(label);

            // Assert — the letterSpacing is cleared, so the recycled label cannot ghost it onto the next consumer.
            Assert.AreEqual(StyleKeyword.Null, label.style.letterSpacing.keyword);
        }

        [Test]
        public void Given_AnAttachedElementWithATransitionedOpacity_When_ResetForReuse_Then_TheOpacityIsAlreadyBack()
        {
            // Arrange — filter is not special: EVERY inline clear in the scrub restores its matched-rules value
            // through the transition system, so the neutralising write has to land before the whole scrub, not
            // merely before the filter clear. opacity is the probe because it is cleared early in the scrub, so
            // a write placed later would leave this one animating.
            using var host = new HeadlessEditorPanelHost();
            var now = 100.0;
            EditorPanelTestHelpers.SetPanelTimeFunction(host.Panel, () => now);
            var element = new VisualElement();
            element.style.transitionDuration = new StyleList<TimeValue>(new List<TimeValue> { new TimeValue(0.3f) });
            host.Root.Add(element);
            EditorPanelTestHelpers.ForcePanelUpdate(host.Panel);
            element.style.opacity = 0.2f;
            now += 1.0;
            EditorPanelTestHelpers.DriveAnimationsOnce(host.Panel);
            Assume.That(element.resolvedStyle.opacity, Is.EqualTo(0.2f).Within(1e-3f),
                "Precondition: the element paints its inline opacity before the reset");

            // Act
            FiberElementPoolReset.ResetCommonState(element);
            now += 0.15;
            EditorPanelTestHelpers.DriveAnimationsOnce(host.Panel);

            // Assert — fully back to the default, not part-way through fading back to it.
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(1f).Within(1e-3f));
        }

        // Integration: reconcile remove → recreate a plain label from the pool

        // Mode 0 renders a label styled with tracking-[4px] (inline letterSpacing); mode 1 renders nothing
        // (the styled label is removed and returned to the pool); mode 2 renders a PLAIN label that declares no
        // tracking, so it rents the pooled tracking-styled label back.
        [Component]
        private static VNode Host()
        {
            var mode = Hooks.UseStore(s_store, s => s.Mode);
            VNode child = mode == 0
                ? V.Label(name: "text", className: "tracking-[4px]", text: "hi")
                : mode == 2
                    ? V.Label(name: "text", text: "hi")
                    : (VNode)V.Fragment(Array.Empty<VNode>());
            return V.Div(name: "host", children: new VNode[] { child });
        }

        [Test]
        public void Given_ATrackingStyledLabelWasRemoved_When_APlainLabelIsRecreatedFromThePool_Then_ItHasNoStaleLetterSpacing()
        {
            // Arrange — a tracking-[4px] label mounted (inline letterSpacing set), then removed and pooled.
            using var store = new ModeStore();
            s_store = store;
            using var mounted = V.Mount(_root, V.Component(Host, key: "host"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            store.Set(1);
            scheduler.DrainImmediateForTest();

            // Act — a plain label (no tracking) is rendered, renting the pooled label back.
            store.Set(2);
            scheduler.DrainImmediateForTest();

            // Assert — the recycled label carries no leftover letter spacing.
            Assert.AreEqual(StyleKeyword.Null, _root.Q<Label>("text").style.letterSpacing.keyword);
        }

        // Integration: the most common arbitrary value (w-[Npx]) across the same recycle

        // Mode 0 renders a label sized with w-[200px] (inline width); mode 1 renders nothing (the sized label is
        // removed and pooled); mode 2 renders a PLAIN label that declares no width, renting the pooled label back.
        [Component]
        private static VNode WidthHost()
        {
            var mode = Hooks.UseStore(s_store, s => s.Mode);
            VNode child = mode == 0
                ? V.Label(name: "text", className: "w-[200px]", text: "hi")
                : mode == 2
                    ? V.Label(name: "text", text: "hi")
                    : (VNode)V.Fragment(Array.Empty<VNode>());
            return V.Div(name: "host", children: new VNode[] { child });
        }

        [Test]
        public void Given_AWidthSizedLabelWasRemoved_When_APlainLabelIsRecreatedFromThePool_Then_ItHasNoStaleWidth()
        {
            // Arrange — a w-[200px] label mounted (inline width set), then removed and pooled.
            using var store = new ModeStore();
            s_store = store;
            using var mounted = V.Mount(_root, V.Component(WidthHost, key: "host"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            store.Set(1);
            scheduler.DrainImmediateForTest();

            // Act — a plain label (no width) is rendered, renting the pooled label back.
            store.Set(2);
            scheduler.DrainImmediateForTest();

            // Assert — the recycled label carries no leftover inline width (arbitrary values do not ghost across reuse).
            Assert.AreEqual(StyleKeyword.Null, _root.Q<Label>("text").style.width.keyword);
        }

        // Mode 0 renders a label carrying slice-[12] (the four inline slice insets); mode 1 renders nothing; mode
        // 2 renders a PLAIN label, renting the pooled one back.
        [Component]
        private static VNode SliceHost()
        {
            var mode = Hooks.UseStore(s_store, s => s.Mode);
            VNode child = mode == 0
                ? V.Label(name: "text", className: "slice-[12]", text: "hi")
                : mode == 2
                    ? V.Label(name: "text", text: "hi")
                    : (VNode)V.Fragment(Array.Empty<VNode>());
            return V.Div(name: "host", children: new VNode[] { child });
        }

        [Test]
        public void Given_ASlicedLabelWasRemoved_When_APlainLabelIsRecreatedFromThePool_Then_ItHasNoStaleSliceInset()
        {
            // Arrange — the inset is read while the sliced label is mounted, so a class that never reached the
            // inline slot cannot pass for a scrubbed one, and the label is kept so a rent that missed the pool
            // cannot either.
            using var store = new ModeStore();
            s_store = store;
            using var mounted = V.Mount(_root, V.Component(SliceHost, key: "host"));
            var sliced = _root.Q<Label>("text");
            var mountedInset = sliced.style.unitySliceTop;
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            store.Set(1);
            scheduler.DrainImmediateForTest();

            // Act
            store.Set(2);
            scheduler.DrainImmediateForTest();

            // Assert
            var recycled = _root.Q<Label>("text");
            Assert.That(
                (mountedInset.keyword, mountedInset.value, ReferenceEquals(recycled, sliced),
                    recycled.style.unitySliceTop.keyword),
                Is.EqualTo((StyleKeyword.Undefined, 12, true, StyleKeyword.Null)));
        }

        // Structural: every inline style property, compared against a fresh element

        [Test]
        public void Given_EveryInlineStylePropertyWritten_When_ResetForReuse_Then_EveryPropertyReadsAsFresh()
        {
            // Arrange — every settable IStyle property written as a real inline entry, the ones the reset once
            // named and the ones it never did.
            var element = new VisualElement();
            var fresh = new VisualElement();
            var properties = WritableInlineProperties();
            var unsettable = WriteEveryInlineProperty(element, properties);

            // Act — the shared pool reset runs.
            FiberElementPoolReset.ResetCommonState(element);

            // Assert — a property no sentinel could be written for is a gap in the case, so it reports too.
            var ghosts = properties
                .Where(p => !Equals(p.GetValue(element.style), p.GetValue(fresh.style)))
                .Select(p => $"not scrubbed by the reset (pool-reuse ghost): {p.Name}")
                .Concat(unsettable.Select(name => $"no value to write, unmeasured: {name}"))
                .ToList();
            Assert.That(ghosts, Is.Empty);
        }

        private static readonly (string Name, Action<IStyle> Write)[] LaidOutWrites =
        {
            (nameof(IStyle.alignItems), style => style.alignItems = Align.FlexEnd),
            (nameof(IStyle.alignSelf), style => style.alignSelf = Align.FlexEnd),
            (nameof(IStyle.borderBottomWidth), style => style.borderBottomWidth = 7f),
            (nameof(IStyle.borderLeftWidth), style => style.borderLeftWidth = 7f),
            (nameof(IStyle.borderRightWidth), style => style.borderRightWidth = 7f),
            (nameof(IStyle.borderTopWidth), style => style.borderTopWidth = 7f),
            (nameof(IStyle.display), style => style.display = DisplayStyle.None),
            (nameof(IStyle.flexBasis), style => style.flexBasis = 70f),
            (nameof(IStyle.flexDirection), style => style.flexDirection = FlexDirection.RowReverse),
            (nameof(IStyle.flexGrow), style => style.flexGrow = 1f),
            (nameof(IStyle.height), style => style.height = 70f),
            (nameof(IStyle.left), style => style.left = 7f),
            (nameof(IStyle.marginBottom), style => style.marginBottom = 7f),
            (nameof(IStyle.marginLeft), style => style.marginLeft = 7f),
            (nameof(IStyle.marginRight), style => style.marginRight = 7f),
            (nameof(IStyle.marginTop), style => style.marginTop = 7f),
            (nameof(IStyle.maxHeight), style => style.maxHeight = 5f),
            (nameof(IStyle.maxWidth), style => style.maxWidth = 7f),
            (nameof(IStyle.minHeight), style => style.minHeight = 70f),
            (nameof(IStyle.minWidth), style => style.minWidth = 7000f),
            (nameof(IStyle.paddingBottom), style => style.paddingBottom = 7f),
            (nameof(IStyle.paddingLeft), style => style.paddingLeft = 7f),
            (nameof(IStyle.paddingRight), style => style.paddingRight = 7f),
            (nameof(IStyle.paddingTop), style => style.paddingTop = 7f),
            (nameof(IStyle.position), style => style.position = Position.Absolute),
            (nameof(IStyle.top), style => style.top = 7f),
            (nameof(IStyle.width), style => style.width = 70f),
        };

        // An element with the same classes matches the same rules on its next mount, where the engine lays it out with what
        // it was last given.
        [Test]
        public void Given_AShownElementWithAnInlineLayoutProperty_When_ResetAndShownAgain_Then_ItIsLaidOutAsAFreshOne()
        {
            // Arrange
            using var host = new HeadlessEditorPanelHost();
            string LaidOut(VisualElement element)
            {
                var child = new VisualElement();
                child.style.width = child.style.height = 10f;
                element.Add(child);
                host.Root.Add(element);
                EditorPanelTestHelpers.ForcePanelUpdate(host.Panel);
                var style = element.resolvedStyle;
                var at = $"{element.layout} {child.layout} {style.marginLeft} {style.marginTop} {style.marginRight} {style.marginBottom}";
                element.RemoveFromHierarchy();
                element.Clear();
                return at;
            }
            var fresh = LaidOut(new VisualElement());

            // Act
            var ghosts = LaidOutWrites.Where(write =>
            {
                var element = new VisualElement();
                write.Write(element.style);
                LaidOut(element);
                FiberElementPoolReset.ResetCommonState(element);
                return LaidOut(element) != fresh;
            }).Select(write => write.Name).ToArray();

            // Assert
            Assert.That(ghosts, Is.Empty);
        }

        // Structural: a plain VisualElement through ResetCommonState. Every field probed below is also a
        // compared slot in PooledElementSurfaceResetTests, which walks widgets; what only this one holds is
        // that they are reset by the SHARED method, so moving one into all five widget helpers fails here
        // and nowhere else.

        private static readonly (string Name, Func<VisualElement, object> Read)[] CommonStateProbes =
        {
            ("userData", e => e.userData),
            ("name", e => e.name),
            ("tooltip", e => e.tooltip),
            ("focusable", e => e.focusable),
            ("pickingMode", e => e.pickingMode),
            ("viewDataKey", e => e.viewDataKey),
            ("enabledSelf", e => e.enabledSelf),
        };

        [Test]
        public void Given_EveryCommonStateFieldMutated_When_ResetForReuse_Then_ElementMatchesAFreshInstance()
        {
            // Arrange — mutate the sampled fields.
            var element = new VisualElement
            {
                userData = new object(),
                name = "stale-name",
                tooltip = "stale-tooltip",
                focusable = true,
                pickingMode = PickingMode.Ignore,
                viewDataKey = "stale-view-data",
            };
            element.SetEnabled(false);
            var fresh = new VisualElement();

            // Act
            FiberElementPoolReset.ResetCommonState(element);

            // Assert — every probed field reads identically to a freshly constructed element.
            var mismatches = CommonStateProbes
                .Where(probe => !Equals(probe.Read(element), probe.Read(fresh)))
                .Select(probe => probe.Name)
                .ToList();
            Assert.That(mismatches, Is.Empty);
        }

        private const string FadeSheet = "Packages/com.velvet.core/Runtime/Reconciler/Tests/Editor/LayoutIdTestRules.uss";
        private const string SizedSheet = "Packages/com.velvet.core/Runtime/Reconciler/Tests/Editor/PooledElementSizedTransitionRules.uss";

        // The inline value `write` gives the element settles under the sheet's one-second linear transition, the
        // reset runs, and half a second later `read` is returned. NaN where the value never settled at `settled`,
        // which no expected value equals.
        private static float ReadHalfASecondAfterResetUnderASheetTransition(
            string transitionClass, Action<VisualElement> write, Func<VisualElement, float> read, float settled)
        {
            using var host = new HeadlessEditorPanelHost();
            var now = 100.0;
            EditorPanelTestHelpers.SetPanelTimeFunction(host.Panel, () => now);
            host.Root.styleSheets.Add(UnityEditor.AssetDatabase.LoadAssetAtPath<StyleSheet>(FadeSheet));
            host.Root.styleSheets.Add(UnityEditor.AssetDatabase.LoadAssetAtPath<StyleSheet>(SizedSheet));
            var element = new VisualElement();
            element.AddToClassList(transitionClass);
            host.Root.Add(element);
            EditorPanelTestHelpers.ForcePanelUpdate(host.Panel);
            write(element);
            now += 2.0;
            EditorPanelTestHelpers.DriveAnimationsOnce(host.Panel);
            var before = read(element);

            FiberElementPoolReset.ResetCommonState(element);
            now += 0.5;
            EditorPanelTestHelpers.DriveAnimationsOnce(host.Panel);

            return Mathf.Approximately(before, settled) ? read(element) : float.NaN;
        }

        // GREEN_ON_BASE(characterization): the enumeration nulls the opacity ahead of the transition longhands, so
        // the zero duration the reset writes first already stops the fade on the base; the case holds that the
        // switch to Clear() keeps it for a property Clear removes among its first group.
        [Test]
        public void Given_AnElementUnderASheetsOpacityTransition_When_ResetForReuse_Then_NoTransitionStarts()
        {
            // Arrange / Act — the rule fades opacity over a second, so a clear that starts a transition leaves the
            // opacity part-way after half of it.
            var opacity = ReadHalfASecondAfterResetUnderASheetTransition("layout-id-test-fade",
                element => element.style.opacity = 0.2f, element => element.resolvedStyle.opacity, 0.2f);

            // Assert
            Assert.That(opacity, Is.EqualTo(1f).Within(1e-3f));
        }

        // GREEN_ON_BASE(characterization): the enumeration nulls the rotate ahead of the transition longhands too.
        // Clear removes rotate in a later group than opacity, after the inline duration is gone, so the reset
        // clears that group itself while the zero duration still applies; without that this case reddens.
        [Test]
        public void Given_AnElementUnderASheetsRotateTransition_When_ResetForReuse_Then_NoTransitionStarts()
        {
            // Arrange / Act
            var degrees = ReadHalfASecondAfterResetUnderASheetTransition("layout-id-test-turn",
                element => element.style.rotate = new Rotate(new Angle(90f, AngleUnit.Degree)),
                element => element.resolvedStyle.rotate.angle.ToDegrees(), 90f);

            // Assert — fully back to no rotation, not part-way back.
            Assert.That(degrees, Is.EqualTo(0f).Within(1e-3f));
        }

        // FiberElementPoolReset.ClearLateClearedStyle leaves the text auto size to IStyle.Clear on the strength of this
        // case and the next: the engine animates no such property, so its clear needs no zero duration around it.
        // GREEN_ON_BASE(characterization): the engine's animatable property set holds no text auto size, which is the fact the base's reset leans on.
        // No cut of this repository reddens it, since it reads only the engine; it reddens when an editor update adds
        // the property to that set.
        [Test]
        public void Given_TheEnginesAnimatablePropertySet_When_ItIsReadForTextAutoSize_Then_TextAutoSizeIsNotInIt()
        {
            // Arrange
            var util = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.StyleSheets.StylePropertyUtil", throwOnError: true)!;
            var set = (System.Collections.IEnumerable)util
                .GetField("s_AnimatableProperties", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            var names = new List<string>();
            foreach (var id in set) names.Add(id.ToString());

            // Act
            var holdsTextAutoSize = names.Contains("UnityTextAutoSize");

            // Assert — a set that read without opacity was not read, and reports as such rather than as absent.
            Assert.AreEqual("False", names.Contains("Opacity") ? holdsTextAutoSize.ToString() : "set unread");
        }

        // GREEN_ON_BASE(characterization): the engine's Clear removes an inline text auto size, which is the fact the base's reset leans on.
        // No cut of this repository reddens it, since it reads only the engine; it reddens when an editor update
        // stops Clear removing the property.
        [Test]
        public void Given_AnInlineTextAutoSize_When_StyleIsCleared_Then_TheKeywordReadsAsUnset()
        {
            // Arrange
            var element = new VisualElement();
            element.style.unityTextAutoSize = StyleKeyword.Initial;

            // Act
            element.style.Clear();

            // Assert
            Assert.AreEqual(StyleKeyword.Null, element.style.unityTextAutoSize.keyword);
        }

        // GREEN_ON_BASE(characterization): the base clears an inline background size while the reset's zero transition duration still applies.
        // Drop `style.backgroundSize = StyleKeyword.Null;` from ClearLateClearedStyle and Clear removes it after the
        // duration, so the sheet's transition runs.
        [Test]
        public void Given_AnElementUnderASheetsBackgroundSizeTransition_When_ResetForReuse_Then_NoTransitionStarts()
        {
            // Arrange / Act — Clear removes the inline background size after the inline zero duration, so the
            // reset clears it itself while the zero still applies; the sheet's size is 50px.
            var width = ReadHalfASecondAfterResetUnderASheetTransition("layout-id-test-sized",
                element => element.style.backgroundSize = new BackgroundSize(150f, 150f),
                element => element.resolvedStyle.backgroundSize.x.value, 150f);

            // Assert — back at the sheet's size, not part-way from the inline one.
            Assert.That(width, Is.EqualTo(50f).Within(1e-3f));
        }

        // The inline rule a source asset gives an element; no element Velvet builds from C# has one, which is why
        // Clear's source-asset flag changes nothing for the pool. Built by hand here because only a UXML-made
        // element carries one.
        private static bool CarriesSourceAsset(VisualElement element)
        {
            var access = typeof(VisualElement).GetField(
                "inlineStyleAccess", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(element);
            if (access == null)
            {
                return false;
            }
            var rule = access.GetType().GetProperty("inlineRule")!.GetValue(access);
            return rule.GetType().GetField("sheet")!.GetValue(rule) != null;
        }

        // GREEN_ON_BASE(characterization): the positive control of the case below; it reads the probe and no production code.
        [Test]
        public void Given_AnElementWithAnInlineRuleFromASheet_When_TheProbeReadsIt_Then_ItCarriesASourceAsset()
        {
            // Arrange
            var element = new VisualElement();
            var sheet = ScriptableObject.CreateInstance<StyleSheet>();
            var ruleType = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.StyleRule")!;
            var rule = Activator.CreateInstance(
                ruleType, BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { sheet }, null);
            typeof(VisualElement).GetMethod("SetInlineRule", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(element, new[] { sheet, rule });

            // Act
            var carries = CarriesSourceAsset(element);

            // Assert
            Assert.That(carries, Is.True);
            UnityEngine.Object.DestroyImmediate(sheet);
        }

        // GREEN_ON_BASE(characterization): what Clear's source-asset flag would act on is absent from a tree the reconciler builds.
        [Test]
        public void Given_AMountedTreeOfPrimitives_When_EachElementIsProbedForASourceAsset_Then_NoneCarriesOne()
        {
            // Arrange — a tree the reconciler builds from C#, not from an asset.
            using var mounted = V.Mount(_root, V.Div(name: "tree", className: "w-[10px]", children: new VNode[]
            {
                V.Label(name: "label", text: "a", className: "tracking-[2px]"),
                V.Button(name: "button", text: "b"),
                V.TextField(name: "field"),
                V.Toggle(name: "toggle"),
                V.Slider(name: "slider"),
                V.ScrollView(name: "scroll"),
            }));

            // Act
            var carrying = _root.Query<VisualElement>().Build().ToList()
                .Where(CarriesSourceAsset)
                .Select(element => element.name)
                .ToList();

            // Assert
            Assert.That(carrying, Is.Empty);
        }

        // Obsolete properties are excluded: they are synthetic shims whose getters derive from the real background
        // properties instead of owning storage, so they would always read equal to fresh. unityMaterial is also
        // excluded: its inline getter returns StyleKeyword.Null whenever the stored material object is null, so a
        // keyword-only sentinel cannot round-trip and the property is indistinguishable from fresh without a live
        // Material. Velvet's styling layer never writes it inline.
        private static PropertyInfo[] WritableInlineProperties()
            => typeof(IStyle).GetProperties()
                .Where(p => p.CanWrite && !p.IsDefined(typeof(ObsoleteAttribute))
                    && p.Name != nameof(IStyle.unityMaterial))
                .ToArray();

        // Writes every property as a real inline entry. StyleKeyword.Initial is the sentinel because it is
        // distinguishable from the unset state (which reads back as StyleKeyword.Null), so "reads equal to a fresh
        // element" afterwards means exactly "scrubbed". Returns the names of the properties no sentinel could be
        // built for, which stay unwritten.
        private static List<string> WriteEveryInlineProperty(VisualElement element, PropertyInfo[] properties)
        {
            var unsettable = new List<string>();
            foreach (var property in properties)
            {
                var sentinel = MakeStyleValue(property.PropertyType, StyleKeyword.Initial);
                if (sentinel == null)
                {
                    unsettable.Add(property.Name);
                    continue;
                }
                property.SetValue(element.style, sentinel);
            }
            return unsettable;
        }

        // Resolves a boxed style value carrying the given keyword for any IStyle property type. Every
        // Unity style struct exposes either a StyleKeyword constructor or an implicit conversion from
        // StyleKeyword; returns null when a (future) type exposes neither, surfacing it as unsettable.
        //
        // List-typed properties (StyleList<T>: filter, transition*) are the one exception: their
        // StyleKeyword-only constructor stores a null backing List<T>. Unity's inline-style write path
        // only reads that list when it is non-null (it clears/appends into it in place); when it is
        // null it stores null on the underlying StyleValueManaged and defers to a copy-from-initial-style
        // step that dereferences a per-element destination list which is not guaranteed to be allocated
        // yet on a fresh, panel-less element — a NullReferenceException. Building a real (non-null)
        // List<T> instead keeps the value in the safe, direct-store path while still reading back as
        // "set" (distinguishable from a fresh element), so it still exercises the same reset contract.
        private static object MakeStyleValue(Type styleType, StyleKeyword keyword)
        {
            if (styleType.IsGenericType && styleType.GetGenericTypeDefinition() == typeof(StyleList<>))
            {
                var elementType = styleType.GetGenericArguments()[0];
                var listType = typeof(List<>).MakeGenericType(elementType);
                var list = Activator.CreateInstance(listType);
                listType.GetMethod("Add")!.Invoke(list, new[] { Activator.CreateInstance(elementType) });
                var listCtor = styleType.GetConstructor(new[] { listType });
                return listCtor?.Invoke(new[] { list });
            }

            var ctor = styleType.GetConstructor(new[] { typeof(StyleKeyword) });
            if (ctor != null)
            {
                return ctor.Invoke(new object[] { keyword });
            }

            var implicitOperator = styleType.GetMethod(
                "op_Implicit", BindingFlags.Public | BindingFlags.Static, binder: null,
                new[] { typeof(StyleKeyword) }, modifiers: null);
            return implicitOperator?.Invoke(null, new object[] { keyword });
        }

        // Integration: pooled-widget state ghosting across a real reconcile recycle

        // Mode 0 renders the configured widget; mode 1 renders nothing (the widget is removed and pooled, running
        // the reset helper); mode 2 renders a PLAIN widget that declares no state, renting the pooled one back.
        // Named distinctly from Host/WidthHost above (a topical collision on merge): those render a fixed Label
        // shape, this one renders whatever s_render supplies for the widget under test.
        [Component]
        private static VNode WidgetHost()
        {
            var mode = Hooks.UseStore(s_store, s => s.Mode);
            return V.Div(name: "host", children: new VNode[] { s_render(mode) });
        }

        // Drives a configured → removed → plain recycle. Whether the configured widget actually went away is
        // handed back rather than assumed: each caller's assertion reads default state, which a widget that
        // was never removed and never reset can also carry, so the two only pin the reset together.
        private (bool RemovedWhileHidden, T Recycled) Recycle<T>(Func<int, VNode> render, string name)
            where T : VisualElement
        {
            s_render = render;
            using var store = new ModeStore();
            s_store = store;
            using var mounted = V.Mount(_root, V.Component(WidgetHost, key: "host"));
            var scheduler = mounted.Root.Reconciler.Context.BatchScheduler;
            store.Set(1);
            scheduler.DrainImmediateForTest();
            var removedWhileHidden = _root.Q<T>(name) == null;
            store.Set(2);
            scheduler.DrainImmediateForTest();
            return (removedWhileHidden, _root.Q<T>(name));
        }

        [Test]
        public void Given_AnElementWithName_When_ReconciledInPlaceToNoName_Then_TheNameIsCleared()
        {
            // In-place reuse (same position, no pool round-trip): a named element reconciled to an unnamed one of
            // the same type reuses the element. The name must clear on removal (parity with every other attribute);
            // otherwise a later Q("panel") mis-hits the stale identifier left on the reused element.
            using var scope = new ReconcilerScope();
            scope.Reconciler.Reconcile(scope.Root, System.Array.Empty<VNode>(), new VNode[] { V.Div(name: "panel") });
            Assume.That(scope.Root.Q("panel"), Is.Not.Null, "Precondition: the named element is found");

            scope.Reconciler.Reconcile(scope.Root, new VNode[] { V.Div(name: "panel") }, new VNode[] { V.Div() });

            // Assert
            Assert.That(scope.Root.Q("panel"), Is.Null,
                "Removing the name prop clears it on in-place reuse (no stale identifier left on the reused element)");
        }

        // Toggle

        [Test]
        public void Given_ACheckedToggleWasRemoved_When_APlainToggleIsRecreatedFromThePool_Then_ItIsUnchecked()
        {
            // Arrange/Act — a checked toggle is pooled and a plain toggle (no value) is rented back.
            var (removedWhileHidden, toggle) = Recycle<Toggle>(
                mode => mode == 0 ? V.Toggle(name: "t", value: true)
                      : mode == 2 ? V.Toggle(name: "t")
                      : V.Fragment(Array.Empty<VNode>()),
                "t");

            // Assert — the recycled toggle does not ghost the prior checked state.
            Assert.That((removedWhileHidden, toggle.value), Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_ALabelledToggleWasRemoved_When_APlainToggleIsRecreatedFromThePool_Then_ItHasNoLabel()
        {
            // Arrange/Act — a labelled toggle is pooled and a plain toggle (no label) is rented back.
            var (removedWhileHidden, toggle) = Recycle<Toggle>(
                mode => mode == 0 ? V.Toggle(name: "t", label: "Stale")
                      : mode == 2 ? V.Toggle(name: "t")
                      : V.Fragment(Array.Empty<VNode>()),
                "t");

            // Assert — the recycled toggle carries no leftover label.
            Assert.That((removedWhileHidden, toggle.label), Is.EqualTo((true, string.Empty)));
        }

        // TextField (security-critical)

        [Test]
        public void Given_ATextFieldHeldPii_When_APlainTextFieldIsRecreatedFromThePool_Then_ItHasNoStaleValue()
        {
            // Arrange/Act — a field holding PII is pooled and a plain field (no value) is rented back.
            var (removedWhileHidden, field) = Recycle<TextField>(
                mode => mode == 0 ? V.TextField(name: "tf", value: "secret@example.com")
                      : mode == 2 ? V.TextField(name: "tf")
                      : V.Fragment(Array.Empty<VNode>()),
                "tf");

            // Assert — the recycled field surfaces no prior value (PII must not ghost across pool reuse).
            Assert.That((removedWhileHidden, field.value), Is.EqualTo((true, string.Empty)));
        }

        [Test]
        public void Given_APasswordTextFieldWasRemoved_When_APlainTextFieldIsRecreatedFromThePool_Then_ItIsNotMasked()
        {
            // Arrange/Act — a password (masked) field is pooled and a plain field is rented back.
            var (removedWhileHidden, field) = Recycle<TextField>(
                mode => mode == 0 ? V.TextField(name: "tf", value: "pw", isPasswordField: true)
                      : mode == 2 ? V.TextField(name: "tf")
                      : V.Fragment(Array.Empty<VNode>()),
                "tf");

            // Assert — the recycled field is not still masking input from the previous consumer.
            Assert.That((removedWhileHidden, field.textEdition.isPassword), Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_ALabelledTextFieldWasRemoved_When_APlainTextFieldIsRecreatedFromThePool_Then_ItHasNoLabel()
        {
            // Arrange/Act — a labelled field is pooled and a plain field (no label) is rented back.
            var (removedWhileHidden, field) = Recycle<TextField>(
                mode => mode == 0 ? V.TextField(name: "tf", label: "Email")
                      : mode == 2 ? V.TextField(name: "tf")
                      : V.Fragment(Array.Empty<VNode>()),
                "tf");

            // Assert — the recycled field carries no leftover label.
            Assert.That((removedWhileHidden, field.label), Is.EqualTo((true, string.Empty)));
        }

        // Slider

        [Test]
        public void Given_ASliderWithCustomRangeWasRemoved_When_APlainSliderIsRecreatedFromThePool_Then_ItHasTheDefaultHighValue()
        {
            // Arrange/Act — a slider with a widened range is pooled and a plain slider (default range) is rented back.
            var (removedWhileHidden, slider) = Recycle<Slider>(
                mode => mode == 0 ? V.Slider(name: "s", value: 80f, lowValue: 0f, highValue: 100f)
                      : mode == 2 ? V.Slider(name: "s")
                      : V.Fragment(Array.Empty<VNode>()),
                "s");

            // Assert — the recycled slider is restored to Unity's default highValue (10), not the prior 100.
            Assert.That((removedWhileHidden, slider.highValue), Is.EqualTo((true, 10f)));
        }

        [Test]
        public void Given_ASliderWithAValueWasRemoved_When_APlainSliderIsRecreatedFromThePool_Then_ItHasNoStaleValue()
        {
            // Arrange/Act — a slider carrying a value is pooled and a plain slider (no value) is rented back.
            var (removedWhileHidden, slider) = Recycle<Slider>(
                mode => mode == 0 ? V.Slider(name: "s", value: 7f, lowValue: 0f, highValue: 10f)
                      : mode == 2 ? V.Slider(name: "s")
                      : V.Fragment(Array.Empty<VNode>()),
                "s");

            // Assert — the recycled slider does not ghost the prior value.
            Assert.That((removedWhileHidden, slider.value), Is.EqualTo((true, 0f)));
        }
    }
}
