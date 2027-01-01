using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the contract of the custom filter registry and the <c>filter-[name:args]</c> utility:
    /// <list type="bullet">
    /// <item>A registered name resolves to a <see cref="FilterFunctionType.Custom"/> function carrying the
    /// registered <see cref="FilterFunctionDefinition"/>. Colon-separated arguments fill the definition's
    /// declared parameters in order and are parsed by each slot's DECLARED type (float slots take signed
    /// floats, color slots take the color grammar); a missing tail is padded from the declaration's
    /// defaults (the same values the USS parser pads with), so the composed function always carries the
    /// full declared parameter count — an under-supplied function would otherwise read stale
    /// material-property state at render time.</item>
    /// <item>Custom functions compose into the one inline <c>filter</c> list with the built-in filter
    /// utilities — built-ins first (canonical CSS order), then customs in first-application order; a
    /// repeated name replaces its own layer (and keeps its compose slot) instead of stacking a duplicate
    /// or re-slotting to the end.</item>
    /// <item>Custom filters participate in per-property layer priority like every other arbitrary value:
    /// a variant layer (hover:) over the same name wins while active and restores the base on clear.</item>
    /// <item>An argument that fails its declared slot's grammar, more arguments than the declaration, or a
    /// malformed argument leaves the token composing nothing, and the variant tokenizer never mistakes the
    /// colon inside the brackets for a variant separator. A name no live definition answers —
    /// never registered, unregistered, or destroyed — leaves the element drawing no filter at all.</item>
    /// <item>Registering, re-registering or unregistering a name resolves every element carrying it again,
    /// and clearing an applied token removes its layer whatever the registry holds.</item>
    /// <item>Registration validates its inputs: reserved built-in family names (case-insensitively), null
    /// definitions and malformed names are rejected with a warning; a duplicate registration warns and
    /// overwrites.</item>
    /// </list>
    /// </summary>
    internal sealed class CustomFilterRegistryTests
    {
        private FilterFunctionDefinition _dissolveDef;
        private FilterFunctionDefinition _glowDef;
        private FilterFunctionDefinition _fadeDef;
        private FilterFunctionDefinition _waveDef;
        private readonly List<Object> _spawned = new();
        private readonly List<string> _registered = new();
        private readonly Dictionary<string, FilterFunctionDefinition> _definitions =
            (Dictionary<string, FilterFunctionDefinition>)typeof(VelvetFilters).GetField("s_definitions",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        private readonly HashSet<string> _warnedNames =
            (HashSet<string>)typeof(StyleFilterValueParser).GetField("s_warnedUnregistered",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        private readonly System.Collections.IDictionary? _customFilterHosts = CustomFilterHosts();
        private Dictionary<string, FilterFunctionDefinition> _definitionsBefore = null!;
        private List<System.Collections.DictionaryEntry> _customFilterHostsBefore = null!;
        private HashSet<string> _warnedBefore = null!;

        [SetUp]
        public void SetUp()
        {
            _definitionsBefore = new Dictionary<string, FilterFunctionDefinition>(_definitions);
            _warnedBefore = new HashSet<string>(_warnedNames);
            _customFilterHostsBefore = _customFilterHosts?.Cast<System.Collections.DictionaryEntry>().ToList()
                ?? new List<System.Collections.DictionaryEntry>();
            _definitions.Clear();
            _warnedNames.Clear();
            try
            {
                // Declarations model real definitions: dissolve/fade/wave declare one float slot, glow
                // declares a color slot then a float slot — argument parsing and padding are driven by them.
                _dissolveDef = CreateDefinition(new FilterParameter(0.25f));
                _glowDef = CreateDefinition(new FilterParameter(Color.white), new FilterParameter(1f));
                _fadeDef = CreateDefinition(new FilterParameter(1f));
                _waveDef = CreateDefinition(new FilterParameter(0f));
                RegisterForTestRun("dissolve", _dissolveDef);
                RegisterForTestRun("glow", _glowDef);
                RegisterForTestRun("fade", _fadeDef);
                RegisterForTestRun("wave", _waveDef);
            }
            catch
            {
                // NUnit need not run TearDown when this SetUp fails.
                TearDown();
                throw;
            }
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                foreach (var name in _registered)
                {
                    VelvetFilters.Unregister(name);
                }
                _registered.Clear();
                foreach (var obj in _spawned)
                {
                    if (obj != null) Object.DestroyImmediate(obj);
                }
                _spawned.Clear();
            }
            finally
            {
                _definitions.Clear();
                foreach (var entry in _definitionsBefore) _definitions.Add(entry.Key, entry.Value);
                _warnedNames.Clear();
                _warnedNames.UnionWith(_warnedBefore);
                if (_customFilterHosts != null)
                {
                    _customFilterHosts.Clear();
                    foreach (var entry in _customFilterHostsBefore) _customFilterHosts[entry.Key] = entry.Value;
                }
            }
        }

        // Each parameterDefault becomes one declared parameter slot whose TYPE and padding default the
        // resolver must honor (a float FilterParameter declares a float slot, a color one a color slot).
        private FilterFunctionDefinition CreateDefinition(params FilterParameter[] parameterDefaults)
        {
            var def = ScriptableObject.CreateInstance<FilterFunctionDefinition>();
            if (parameterDefaults.Length > 0)
            {
                var declarations = new FilterParameterDeclaration[parameterDefaults.Length];
                for (var i = 0; i < parameterDefaults.Length; i++)
                {
                    declarations[i] = new FilterParameterDeclaration
                    {
                        name = "p" + i,
                        interpolationDefaultValue = parameterDefaults[i],
                    };
                }
                def.parameters = declarations;
            }
            _spawned.Add(def);
            return def;
        }

        private void RegisterForTestRun(string name, FilterFunctionDefinition def)
        {
            VelvetFilters.Register(name, def);
            _registered.Add(name);
        }

        #region Resolution and composition

        [Test]
        public void Given_ARegisteredCustomFilter_When_TheBracketTokenIsApplied_Then_TheInlineFilterCarriesTheCustomFunction()
        {
            // Arrange
            var el = new VisualElement();
            Assume.That(StyleArbitraryValueResolver.TryParse("filter-[dissolve:0.4]", out _), Is.True,
                "Precondition: a registered filter-[name:arg] token is claimed by the resolver");

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.4]", StyleLayerPriority.Base);

            // Assert — one Custom function bound to the registered definition, carrying the float argument.
            var f = el.style.filter.value;
            Assert.That((f.Count, f[0].type, f[0].customDefinition, f[0].GetParameter(0).floatValue),
                Is.EqualTo((1, FilterFunctionType.Custom, _dissolveDef, 0.4f)));
        }

        [Test]
        public void Given_ACustomFilterStackedWithABuiltIn_When_Applied_Then_BuiltInsComposeBeforeTheCustom()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.4]", StyleLayerPriority.Base);

            // Act — the built-in arrives after the custom, yet must still compose ahead of it.
            StyleArbitraryValueResolver.ApplyClassToken(el, "blur-[2px]", StyleLayerPriority.Base);

            // Assert
            var f = el.style.filter.value;
            Assert.That((f.Count, f[0].type, f[1].type),
                Is.EqualTo((2, FilterFunctionType.Blur, FilterFunctionType.Custom)));
        }

        [Test]
        public void Given_TwoCustomFilters_When_Applied_Then_TheyComposeInApplicationOrder()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[fade:1]", StyleLayerPriority.Base);

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.4]", StyleLayerPriority.Base);

            // Assert — application order is preserved (fade first), keyed by their definitions.
            var f = el.style.filter.value;
            Assert.That((f.Count, f[0].customDefinition, f[1].customDefinition),
                Is.EqualTo((2, _fadeDef, _dissolveDef)));
        }

        [Test]
        public void Given_ARepeatedCustomFilterName_When_ReApplied_Then_TheLatestArgumentsWin()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.2]", StyleLayerPriority.Base);

            // Act — the same name again replaces its layer instead of stacking a second function.
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.7]", StyleLayerPriority.Base);

            // Assert
            var f = el.style.filter.value;
            Assert.That((f.Count, f[0].GetParameter(0).floatValue), Is.EqualTo((1, 0.7f)));
        }

        [Test]
        public void Given_ACustomFilterCleared_When_ABuiltInSurvives_Then_TheListKeepsOnlyTheBuiltIn()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "blur-[2px]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.4]", StyleLayerPriority.Base);

            // Act
            StyleArbitraryValueResolver.ClearClassToken(el, "filter-[dissolve:0.4]", StyleLayerPriority.Base);

            // Assert
            var f = el.style.filter.value;
            Assert.That((f.Count, f[0].type), Is.EqualTo((1, FilterFunctionType.Blur)));
        }

        [Test]
        public void Given_ABuiltInCleared_When_ACustomSurvives_Then_TheListKeepsOnlyTheCustom()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "blur-[2px]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.4]", StyleLayerPriority.Base);

            // Act — clearing any filter member rewrites the shared list; the custom must survive the rewrite.
            StyleArbitraryValueResolver.ClearClassToken(el, "blur-[2px]", StyleLayerPriority.Base);

            // Assert
            var f = el.style.filter.value;
            Assert.That((f.Count, f[0].customDefinition), Is.EqualTo((1, _dissolveDef)));
        }

        [Test]
        public void Given_ASameNameArgumentChangeThroughClearAndReapply_When_Recomposed_Then_TheComposeSlotIsKept()
        {
            // Arrange — the class-diff path replaces a changed token by clearing the old one and applying
            // the new one; the name's compose slot must survive that churn or two co-applied custom
            // filters silently swap order on the first argument update.
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.4]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[fade:1]", StyleLayerPriority.Base);

            // Act
            StyleArbitraryValueResolver.ClearClassToken(el, "filter-[dissolve:0.4]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.9]", StyleLayerPriority.Base);

            // Assert — dissolve keeps its first-application slot ahead of fade.
            var f = el.style.filter.value;
            Assert.That((f.Count, f[0].customDefinition, f[1].customDefinition),
                Is.EqualTo((2, _dissolveDef, _fadeDef)));
        }

        [Test]
        public void Given_AHoverLayeredCustomFilter_When_TheHoverLayerClears_Then_TheBaseArgumentsAreRestored()
        {
            // Arrange — the same name layered at Base and at Hover; the hover layer wins while active.
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.3]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.9]", StyleLayerPriority.Hover);
            Assume.That(el.style.filter.value[0].GetParameter(0).floatValue, Is.EqualTo(0.9f),
                "Precondition: the hover layer overrides the base while active");

            // Act
            StyleArbitraryValueResolver.ClearClassToken(el, "filter-[dissolve:0.9]", StyleLayerPriority.Hover);

            // Assert
            Assert.That(el.style.filter.value[0].GetParameter(0).floatValue, Is.EqualTo(0.3f));
        }

        #endregion

        #region Argument grammar

        [Test]
        public void Given_ANoArgumentCustomFilter_When_Applied_Then_TheDeclaredDefaultsArePadded()
        {
            // Arrange
            var el = new VisualElement();

            // Act — a bare name applies the filter with the declaration's own defaults filled in, the same
            // values the USS parser pads with; an under-filled function would read stale material-property
            // state at render time instead of the declared defaults.
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve]", StyleLayerPriority.Base);

            // Assert
            var f = el.style.filter.value;
            Assert.That((f.Count, f[0].type, f[0].parameterCount, f[0].GetParameter(0).floatValue),
                Is.EqualTo((1, FilterFunctionType.Custom, 1, 0.25f)));
        }

        [Test]
        public void Given_AnUnderSuppliedArgumentList_When_Applied_Then_TheMissingTailIsPaddedFromTheDeclaration()
        {
            // Arrange — glow declares (color, float); only the color is supplied.
            var el = new VisualElement();

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[glow:#ff0000]", StyleLayerPriority.Base);

            // Assert — the float slot carries the declaration's default, not an unset zero.
            var fn = el.style.filter.value[0];
            Assert.That((fn.parameterCount, fn.GetParameter(1).floatValue), Is.EqualTo((2, 1f)));
        }

        // GREEN_ON_BASE(characterization): the base leaves each of these an inert class, which composes nothing
        // either; the layer each now holds, kept for a later registration to read, has to compose nothing too.
        [TestCase("filter-[dissolve:0.5:0.6]", TestName = "Given_MoreArgumentsThanTheDeclaration_When_Applied_Then_TheClassComposesNothing")]
        [TestCase("filter-[glow:2]", TestName = "Given_AFloatArgumentForADeclaredColorSlot_When_Applied_Then_TheClassComposesNothing")]
        [TestCase("filter-[dissolve:#ff0000]", TestName = "Given_AColorArgumentForADeclaredFloatSlot_When_Applied_Then_TheClassComposesNothing")]
        [TestCase("filter-[dissolve:abc]", TestName = "Given_AMalformedArgument_When_Applied_Then_TheClassComposesNothing")]
        public void Given_ArgumentsTheDeclarationRefuses_When_Applied_Then_TheClassComposesNothing(string token)
        {
            // Arrange — dissolve declares one float slot and glow a colour then a float.
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "blur-[2px]", StyleLayerPriority.Base);

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(el, token, StyleLayerPriority.Base);

            // Assert
            Assert.That(el.style.filter.value?.Select(f => f.type), Is.EqualTo(new[] { FilterFunctionType.Blur }));
        }

        // GREEN_ON_BASE(characterization): the base left each of these an inert class beside the rest of the chain;
        // a body that is CSS filter syntax rather than a name has to stay one, not read as a missing filter.
        [TestCase("filter-[blur(4px)]", TestName = "Given_ACssFilterFunctionInTheBrackets_When_Applied_Then_TheRestOfTheChainStillDraws")]
        [TestCase("filter-[url(#x)]", TestName = "Given_ACssUrlInTheBrackets_When_Applied_Then_TheRestOfTheChainStillDraws")]
        [TestCase("filter-[none]", TestName = "Given_TheCssNoneKeywordInTheBrackets_When_Applied_Then_TheRestOfTheChainStillDraws")]
        public void Given_ACssFilterBodyInTheBrackets_When_Applied_Then_TheRestOfTheChainStillDraws(string token)
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "blur-[2px]", StyleLayerPriority.Base);

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(el, token, StyleLayerPriority.Base);

            // Assert
            Assert.That(el.style.filter.value?.Select(f => f.type), Is.EqualTo(new[] { FilterFunctionType.Blur }));
        }

        [Test]
        public void Given_AColorArgument_When_Applied_Then_TheParameterCarriesTheColor()
        {
            // Arrange
            var el = new VisualElement();

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[glow:#ff0000]", StyleLayerPriority.Base);

            // Assert
            Assert.That(el.style.filter.value[0].GetParameter(0).colorValue,
                Is.EqualTo(new Color(1f, 0f, 0f, 1f)));
        }

        [Test]
        public void Given_AColorFunctionArgument_When_Parsed_Then_TheParameterCarriesItsColor()
        {
            // Act
            var ok = StyleArbitraryValueResolver.TryParse("filter-[glow:hsl(0_100%_50%_/_50%)]", out var style);

            // Assert
            Assert.That(ok ? style.Custom!.Args[0].colorValue : new Color(float.NaN, float.NaN, float.NaN, float.NaN),
                Is.EqualTo(new Color(1f, 0f, 0f, 0.5f)));
        }

        [Test]
        public void Given_MixedColorAndFloatArguments_When_Applied_Then_ParametersKeepTokenOrder()
        {
            // Arrange
            var el = new VisualElement();

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[glow:#ff0000:2]", StyleLayerPriority.Base);

            // Assert
            var fn = el.style.filter.value[0];
            Assert.That((fn.parameterCount, fn.GetParameter(0).colorValue, fn.GetParameter(1).floatValue),
                Is.EqualTo((2, new Color(1f, 0f, 0f, 1f), 2f)));
        }

        [Test]
        public void Given_ANegativeFloatArgument_When_Applied_Then_TheParameterCarriesTheSignedValue()
        {
            // Arrange
            var el = new VisualElement();

            // Act — shader parameters are signed, so the argument grammar must accept a leading minus.
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[wave:-0.5]", StyleLayerPriority.Base);

            // Assert
            Assert.That(el.style.filter.value[0].GetParameter(0).floatValue, Is.EqualTo(-0.5f));
        }

        [Test]
        public void Given_AnUnregisteredNameBesideABuiltIn_When_Applied_Then_NoFilterIsDrawn()
        {
            // Arrange — CSS ignores the whole chain when a url() names no filter.
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "blur-[2px]", StyleLayerPriority.Base);

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[never-registered:1]", StyleLayerPriority.Base);

            // Assert
            Assert.That(el.style.filter.value?.Count ?? 0, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): the base already warns once per unregistered name.
        [Test]
        public void Given_AnUnregisteredCustomFilterNameParsedTwice_When_Parsed_Then_ItWarnsOnce()
        {
            // Arrange
            var warnings = 0;
            void CountWarning(string message, string stack, LogType type)
            {
                if (type == LogType.Warning && message.Contains("[VelvetFilters] \"twice-unregistered\" is not registered")) warnings++;
            }
            Application.logMessageReceived += CountWarning;

            // Act
            try
            {
                StyleArbitraryValueResolver.TryParse("filter-[twice-unregistered:1]", out _);
                StyleArbitraryValueResolver.TryParse("filter-[twice-unregistered:2]", out _);
            }
            finally
            {
                Application.logMessageReceived -= CountWarning;
            }

            // Assert
            Assert.That(warnings, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): pins the engine cap the registry's four-parameter check exists for.
        // When UI Toolkit lifts it, this reddens and the registry's check can go.
        [Test]
        public void Given_AFilterFunctionHoldingFourParameters_When_AFifthIsAdded_Then_TheEngineThrows()
        {
            // Arrange
            var fn = new FilterFunction(FilterFunctionType.Custom);
            for (var i = 0; i < 4; i++)
            {
                fn.AddParameter(new FilterParameter(0f));
            }

            // Act
            TestDelegate addFifth = () => fn.AddParameter(new FilterParameter(0f));

            // Assert
            Assert.That(addFifth, Throws.TypeOf<System.ArgumentOutOfRangeException>());
        }

        [Test]
        public void Given_ADefinitionDeclaringMoreThanFourParameters_When_Registered_Then_TheRegistrationIsRejected()
        {
            // Arrange — a filter function holds at most 4 parameters (the case above pins the engine's cap), so
            // a definition declaring more can never compose; rejecting it at registration keeps the failure at
            // the API boundary instead of a throw during style resolution.
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*4"));
            var wide = CreateDefinition(new FilterParameter(0f), new FilterParameter(0f),
                new FilterParameter(0f), new FilterParameter(0f), new FilterParameter(0f));

            // Act
            VelvetFilters.Register("wide-x", wide);

            // Assert
            Assert.That(VelvetFilters.Unregister("wide-x"), Is.False);
        }

        #endregion

        #region Tokenization and reapply

        [Test]
        public void Given_AHoverPrefixedCustomFilterToken_When_VariantSplit_Then_ThePayloadKeepsTheBracketColon()
        {
            // Act
            var ok = StyleVariantClass.TryParse("hover:filter-[dissolve:0.4]", out var kind, out var payload);

            // Assert — the variant separator is the FIRST colon; the bracket colon stays in the payload.
            Assume.That(ok, Is.True, "Precondition: the hover-prefixed token is a variant token");
            Assert.That((kind, payload), Is.EqualTo((StyleVariantKind.Hover, "filter-[dissolve:0.4]")));
        }

        [Test]
        public void Given_APlainCustomFilterToken_When_VariantChecked_Then_TheBracketColonIsNotAVariantSeparator()
        {
            // Act — the colon inside the brackets must never make the token read as a variant.
            var isVariant = StyleVariantClass.IsVariant("filter-[dissolve:0.4]");

            // Assert
            Assert.That(isVariant, Is.False);
        }

        // GREEN_ON_BASE(refactor): drops a list clear the pool scrub no longer performs.
        // A Null assignment already leaves no inline filter list to clear.
        [Test]
        public void Given_AScrubbedElement_When_ReappliedFromItsClassList_Then_TheCustomFilterIsRestored()
        {
            // Arrange — simulate the pool-reset scrub: layers dropped, inline filter emptied.
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[fade:1]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ClearAll(el);
            el.style.filter = StyleKeyword.Null;

            // Act — the class-diff reapply path rebuilds inline values from the surviving class list.
            FiberNodePatcher.ReapplyArbitraryValues(el, new[] { "filter-[fade:1]", "w-[10px]" });

            // Assert
            var f = el.style.filter.value;
            Assert.That((f.Count, f[0].customDefinition), Is.EqualTo((1, _fadeDef)));
        }

        #endregion

        #region Lifecycle

        // The element holds a class naming a registration that is then dropped; reorder re-reconciles it with
        // its classes in another order, which recomposes every filter the element carries.
        private VisualElement ElementWhoseNameIsUnregistered(Reconciler reconciler, bool reorder, out int warnings)
        {
            // The name is struck from the warned set the unregister filled, so a replay that parsed the token
            // again would warn.
            var root = new VisualElement();
            RegisterForTestRun("ghost-x", CreateDefinition(new FilterParameter(0f)));
            var oldTree = new VNode[] { V.Div("filter-[ghost-x:0.5] p-[8px] pt-[2px]") };
            reconciler.Reconcile(root, System.Array.Empty<VNode>(), oldTree);
            var el = root.ElementAt(0);
            VelvetFilters.Unregister("ghost-x");
            _warnedNames.Remove("ghost-x");
            var seen = 0;
            void CountWarning(string message, string stack, LogType type)
            {
                if (type == LogType.Warning && message.Contains("[VelvetFilters] \"ghost-x\" is not registered")) seen++;
            }

            Application.logMessageReceived += CountWarning;
            try
            {
                if (reorder)
                {
                    var newTree = new VNode[] { V.Div("filter-[ghost-x:0.5] pt-[2px] p-[8px]") };
                    reconciler.Reconcile(root, oldTree, newTree);
                }
            }
            finally
            {
                Application.logMessageReceived -= CountWarning;
            }
            warnings = seen;
            return el;
        }

        [Test]
        public void Given_ANameUnregisteredAfterApply_When_TheClassesAreReordered_Then_NoFilterIsDrawn()
        {
            // Arrange
            using var reconciler = HostReconciler.Create();

            // Act
            var el = ElementWhoseNameIsUnregistered(reconciler, reorder: true, out _);

            // Assert
            Assert.That(el.style.filter.value?.Count ?? 0, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): the base drops no chain, so the padding beside it applies there too.
        // The drop this branch adds on an unregistered name has to leave the padding applying as well.
        [Test]
        public void Given_ANameUnregisteredAfterApply_When_TheClassesAreReordered_Then_TheOtherUtilitiesStillApply()
        {
            // Arrange
            using var reconciler = HostReconciler.Create();

            // Act — the dropped chain must not take the padding utilities with it.
            var el = ElementWhoseNameIsUnregistered(reconciler, reorder: true, out _);

            // Assert
            Assert.That(el.style.paddingTop.value.value, Is.EqualTo(2f));
        }

        // GREEN_ON_BASE(characterization): the base logs no unregistered-name warning on this replay either.
        // The re-resolution this branch adds on unregister has to keep the replay silent.
        [Test]
        public void Given_ANameUnregisteredAfterApply_When_TheClassesAreReordered_Then_NothingWarns()
        {
            // Arrange
            using var reconciler = HostReconciler.Create();

            // Act
            ElementWhoseNameIsUnregistered(reconciler, reorder: true, out var warnings);

            // Assert
            Assert.That(warnings, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): the base drops no chain, so a blur applied after the clear draws there.
        // The drop this branch adds on an unregistered name has to end with the class that caused it.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_ANameUnregisteredAfterApply_When_ClearedAndABlurApplied_Then_OnlyTheBlurIsDrawn(bool reorder)
        {
            // Arrange — the clear has to remove the layer whatever the registry now holds under its name, or an
            // unregister-while-applied leaves the chain dropped after the class is gone.
            using var reconciler = HostReconciler.Create();
            var el = ElementWhoseNameIsUnregistered(reconciler, reorder, out _);

            // Act
            StyleArbitraryValueResolver.ClearClassToken(el, "filter-[ghost-x:0.5]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ApplyClassToken(el, "blur-[2px]", StyleLayerPriority.Base);

            // Assert
            Assert.That(string.Join(",", el.style.filter.value?.Select(f => f.type) ?? Enumerable.Empty<FilterFunctionType>()),
                Is.EqualTo("Blur"));
        }

        [Test]
        public void Given_ANameUnregisteredWhileAHoverLayerIsActive_When_TheHoverTogglesOffAndTheNameReturns_Then_TheBaseArgumentsCompose()
        {
            // Arrange — the off-toggle has to remove the hover layer while the name resolves to nothing, or the
            // hover arguments come back with the registration.
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.3]", StyleLayerPriority.Base);
            StyleVariantPayload.Apply(el, new[] { "filter-[dissolve:0.9]" }, on: true, StyleLayerPriority.Hover,
                declarations: new[] { 1 });
            VelvetFilters.Unregister("dissolve");
            StyleVariantPayload.Apply(el, new[] { "filter-[dissolve:0.9]" }, on: false, StyleLayerPriority.Hover,
                declarations: new[] { 1 });

            var returning = CreateDefinition(new FilterParameter(0f));

            // Act — under another definition, so only a layer read again on its return can compose it.
            VelvetFilters.Register("dissolve", returning);

            // Assert
            var f = el.style.filter.value;
            Assert.That(f?.Count == 1 && f[0].customDefinition == returning ? f[0].GetParameter(0).floatValue : float.NaN,
                Is.EqualTo(0.3f));
        }

        [Test]
        public void Given_ADefinitionDestroyedAfterApply_When_TheFilterRecomposes_Then_NoFilterIsDrawn()
        {
            // Arrange — a destroyed definition compares equal to null, so the layer names no live filter.
            var el = new VisualElement();
            var doomed = CreateDefinition(new FilterParameter(0f));
            RegisterForTestRun("doomed-x", doomed);
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[doomed-x:0.5]", StyleLayerPriority.Base);
            Object.DestroyImmediate(doomed);

            // Act — an unrelated filter change forces the recompose that reads the cached layer.
            StyleArbitraryValueResolver.ApplyClassToken(el, "blur-[2px]", StyleLayerPriority.Base);

            // Assert
            Assert.That(el.style.filter.value?.Count ?? 0, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): the base never claimed the refused hover token, so the base layer drew
        // on; the refused layer this branch keeps has to leave it drawing too.
        [Test]
        public void Given_ARefusedHoverLayerOverAResolvedBase_When_Composed_Then_TheBaseStillDraws()
        {
            // Arrange — CSS drops an invalid declaration at parse time, so the rule under it applies.
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dissolve:0.3]", StyleLayerPriority.Base);

            // Act
            StyleVariantPayload.Apply(el, new[] { "filter-[dissolve:0.5:0.6]" }, on: true, StyleLayerPriority.Hover,
                declarations: new[] { 1 });

            // Assert
            var f = el.style.filter.value;
            Assert.That(f?.Count == 1 ? f[0].GetParameter(0).floatValue : float.NaN, Is.EqualTo(0.3f));
        }

        #endregion

        #region Registration reaching mounted elements

        [Test]
        public void Given_AClassAppliedBeforeItsNameWasRegistered_When_Registered_Then_ItResolvesWithItsArguments()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[late-x:0.6]", StyleLayerPriority.Base);

            // Act
            RegisterForTestRun("late-x", _fadeDef);

            // Assert
            var f = el.style.filter.value;
            Assert.That(f?.Count == 1 ? f[0].GetParameter(0).floatValue : float.NaN, Is.EqualTo(0.6f));
        }

        [Test]
        public void Given_TwoNamesAppliedBeforeRegistration_When_RegisteredInTheOtherOrder_Then_TheyComposeInTheOrderApplied()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[late-first:1]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[late-second:1]", StyleLayerPriority.Base);

            // Act
            RegisterForTestRun("late-second", _waveDef);
            RegisterForTestRun("late-first", _fadeDef);

            // Assert
            Assert.That(el.style.filter.value?.Select(f => f.customDefinition), Is.EqualTo(new[] { _fadeDef, _waveDef }));
        }

        [Test]
        public void Given_AResolvedName_When_Unregistered_Then_NoFilterIsDrawn()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "blur-[2px]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[fade:1]", StyleLayerPriority.Base);

            // Act
            VelvetFilters.Unregister("fade");

            // Assert
            Assert.That(el.style.filter.value?.Count ?? 0, Is.EqualTo(0));
        }

        [Test]
        public void Given_AResolvedName_When_RegisteredAgainUnderAnotherDefinition_Then_TheElementComposesTheNewOne()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[fade:1]", StyleLayerPriority.Base);
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*already registered"));

            // Act
            VelvetFilters.Register("fade", _waveDef);

            // Assert
            Assert.That(el.style.filter.value?.Single().customDefinition, Is.EqualTo(_waveDef));
        }

        [Test]
        public void Given_ANameRegisteredAgainUnderADefinitionRefusingItsArguments_When_Recomposed_Then_TheBuiltInsAloneCompose()
        {
            // Arrange — glow takes a colour then a float, and dissolve one float, so the arguments no longer fit.
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "blur-[2px]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[glow:#ff0000:2]", StyleLayerPriority.Base);
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*already registered"));

            // Act
            VelvetFilters.Register("glow", _dissolveDef);

            // Assert
            Assert.That(el.style.filter.value?.Select(f => f.type), Is.EqualTo(new[] { FilterFunctionType.Blur }));
        }

        [Test]
        public void Given_ARefusedClass_When_ADefinitionAcceptingItsArgumentsIsRegistered_Then_ItResolvesAgain()
        {
            // Arrange — the class keeps the arguments a refusing registration could not read.
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[glow:#ff0000:2]", StyleLayerPriority.Base);
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*already registered"));
            VelvetFilters.Register("glow", _dissolveDef);
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*already registered"));
            var accepting = CreateDefinition(new FilterParameter(Color.white), new FilterParameter(1f));

            // Act — a definition the class never resolved against, so only reading the class again composes it.
            VelvetFilters.Register("glow", accepting);

            // Assert
            var f = el.style.filter.value;
            Assert.That(f?.Count == 1 && f[0].customDefinition == accepting ? f[0].GetParameter(1).floatValue : float.NaN,
                Is.EqualTo(2f));
        }

        // Null rather than a throw where the resolver keeps no host list, as a tree from before it does: the
        // fixture's construction reaches this, so a throw there fails every case before its body runs, where
        // HostsListedFor's -1 lets the cases reading the list disagree.
        private static System.Collections.IDictionary? CustomFilterHosts() =>
            typeof(StyleArbitraryValueResolver).GetField("s_customFilterHosts",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null)
                as System.Collections.IDictionary;

        // The elements the registry would re-resolve for a name, or -1 where it keeps no such list.
        private static int HostsListedFor(string name)
        {
            var hosts = CustomFilterHosts();
            if (hosts == null || !hosts.Contains(name))
            {
                return hosts == null ? -1 : 0;
            }
            var entry = hosts[name]!;
            var list = entry.GetType().GetField("Item1")?.GetValue(entry) as System.Collections.IList;
            return list?.Count ?? -1;
        }

        [Test]
        public void Given_AnElementClearedForReuseAndStyledAgain_When_ItsNameIsRead_Then_ItIsListedOnce()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[fade-reuse:1]", StyleLayerPriority.Base);
            StyleArbitraryValueResolver.ClearAll(el);

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[fade-reuse:1]", StyleLayerPriority.Base);

            // Assert
            Assert.That(HostsListedFor("fade-reuse"), Is.EqualTo(1));
        }

        [Test]
        public void Given_AnElementCleared_When_ItsNameIsRead_Then_ItIsNoLongerListed()
        {
            // Arrange
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[fade-cleared:1]", StyleLayerPriority.Base);

            // Act
            StyleArbitraryValueResolver.ClearAll(el);

            // Assert
            Assert.That(HostsListedFor("fade-cleared"), Is.EqualTo(0));
        }

        // Styles elements nothing keeps, so a collection can take them while their name still lists them. A method
        // of its own so that no frame of the caller's holds one.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void StyleCollectible(string name, int count)
        {
            for (var i = 0; i < count; i++)
            {
                StyleArbitraryValueResolver.ApplyClassToken(new VisualElement(), $"filter-[{name}:1]", StyleLayerPriority.Base);
            }
        }

        private static List<VisualElement> StyleHeld(string name, int count)
        {
            var held = new List<VisualElement>();
            for (var i = 0; i < count; i++)
            {
                held.Add(new VisualElement());
                StyleArbitraryValueResolver.ApplyClassToken(held[i], $"filter-[{name}:1]", StyleLayerPriority.Base);
            }
            return held;
        }

        private static void Collect()
        {
            System.GC.Collect();
            System.GC.WaitForPendingFinalizers();
            System.GC.Collect();
        }

        [Test]
        public void Given_SixteenCollectedHostsUnderANameNeverPruned_When_AnotherElementTakesIt_Then_TheCollectedAreDropped()
        {
            // Arrange — sixteen is the size at which a name that has never been pruned prunes on its next add.
            RegisterForTestRun("prune-add", _fadeDef);
            StyleCollectible("prune-add", 16);
            Collect();

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(new VisualElement(), "filter-[prune-add:1]", StyleLayerPriority.Base);

            // Assert — the range leaves the collector free to keep some, so long as it took one.
            Assert.That(HostsListedFor("prune-add"), Is.InRange(1, 16));
        }

        [Test]
        public void Given_ANamePrunedWithSixteenLiveHosts_When_TenMoreAreCollectedBeforeItDoubles_Then_TheyStayListed()
        {
            // Arrange — the seventeenth add prunes and finds all sixteen live, so the next prune waits for thirty-two.
            RegisterForTestRun("prune-doubling", _fadeDef);
            var held = StyleHeld("prune-doubling", 17);
            StyleCollectible("prune-doubling", 10);
            Collect();

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(new VisualElement(), "filter-[prune-doubling:1]", StyleLayerPriority.Base);
            System.GC.KeepAlive(held);

            // Assert
            Assert.That(HostsListedFor("prune-doubling"), Is.EqualTo(28));
        }

        [Test]
        public void Given_CollectedHostsUnderAName_When_ItIsRegistered_Then_TheCollectedAreDropped()
        {
            // Arrange — twelve stay under the sixteen at which an add would prune them first.
            StyleCollectible("prune-reresolve", 12);
            var held = StyleHeld("prune-reresolve", 1);
            Collect();

            // Act
            RegisterForTestRun("prune-reresolve", _fadeDef);
            System.GC.KeepAlive(held);

            // Assert — the range leaves the collector free to keep some, so long as it took one.
            Assert.That(HostsListedFor("prune-reresolve"), Is.InRange(1, 12));
        }

        [Test]
        public void Given_ANameRegisteredOverNineLiveHosts_When_SevenMoreAreCollectedBeforeItDoubles_Then_TheyStayListed()
        {
            // Arrange — the registration records nine, so the next prune waits for eighteen rather than sixteen.
            var held = StyleHeld("prune-registered", 9);
            RegisterForTestRun("prune-registered", _fadeDef);
            StyleCollectible("prune-registered", 7);
            Collect();

            // Act
            StyleArbitraryValueResolver.ApplyClassToken(new VisualElement(), "filter-[prune-registered:1]", StyleLayerPriority.Base);
            System.GC.KeepAlive(held);

            // Assert
            Assert.That(HostsListedFor("prune-registered"), Is.EqualTo(17));
        }

        #endregion

        #region Registration contract

        [Test]
        public void Given_ADuplicateRegistration_When_RegisteredAgain_Then_TheLaterDefinitionWinsWithAWarning()
        {
            // Arrange
            var first = CreateDefinition(new FilterParameter(0f));
            var second = CreateDefinition(new FilterParameter(0f));
            RegisterForTestRun("dup-name", first);
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*already registered"));

            // Act
            VelvetFilters.Register("dup-name", second);

            // Assert — the overwrite is observable through resolution.
            var el = new VisualElement();
            StyleArbitraryValueResolver.ApplyClassToken(el, "filter-[dup-name:1]", StyleLayerPriority.Base);
            Assert.That(el.style.filter.value[0].customDefinition, Is.EqualTo(second));
        }

        // GREEN_ON_BASE(characterization): the base refuses the registration too. A name nothing is registered
        // under now parses, as a reference to a missing filter, so the registry is asked rather than the parse.
        [Test]
        public void Given_AReservedBuiltInName_When_Registered_Then_TheRegistrationIsRejected()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*reserved"));

            // Act
            VelvetFilters.Register("blur", CreateDefinition());

            // Assert
            Assert.That(VelvetFilters.TryGet("blur", out _), Is.False);
        }

        [Test]
        public void Given_TheDropShadowFamilyName_When_Registered_Then_TheRegistrationIsRejected()
        {
            // Arrange — the teardown unregisters the name should the registration be accepted.
            _registered.Add("drop-shadow");
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*reserved"));

            // Act
            VelvetFilters.Register("drop-shadow", CreateDefinition());

            // Assert
            Assert.That(VelvetFilters.TryGet("drop-shadow", out _), Is.False);
        }

        [Test]
        public void Given_ACaseVariantOfAReservedName_When_Registered_Then_TheRegistrationIsRejected()
        {
            // Arrange — the reservation is a contract about the FAMILY name, so a case-varied spelling
            // must not slip past it.
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*reserved"));

            // Act
            VelvetFilters.Register("Blur", CreateDefinition());

            // Assert — nothing was stored under the case-varied name.
            Assert.That(VelvetFilters.Unregister("Blur"), Is.False);
        }

        [Test]
        public void Given_ANullDefinition_When_Registered_Then_TheRegistrationIsRejected()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*null definition"));

            // Act
            VelvetFilters.Register("null-def-test", null);

            // Assert — nothing was stored under the rejected name.
            Assert.That(VelvetFilters.Unregister("null-def-test"), Is.False);
        }

        [Test]
        public void Given_ANameWithABracketColonCharacter_When_Registered_Then_TheRegistrationIsRejected()
        {
            // Arrange — a ':' in the name would be unreachable from the token grammar (it reads as an argument
            // separator), so registration rejects it up front instead of storing a dead entry.
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*must be non-empty"));

            // Act
            VelvetFilters.Register("bad:name", CreateDefinition());

            // Assert
            Assert.That(VelvetFilters.Unregister("bad:name"), Is.False);
        }

        [TestCase("blur(4px)", TestName = "Given_ANameHoldingParentheses_When_Registered_Then_TheRegistrationIsRejected")]
        [TestCase("none", TestName = "Given_TheCssNoneKeyword_When_Registered_Then_TheRegistrationIsRejected")]
        [TestCase("None", TestName = "Given_TheCssNoneKeywordInAnotherCase_When_Registered_Then_TheRegistrationIsRejected")]
        public void Given_ANameTheBracketsReadAsCss_When_Registered_Then_TheRegistrationIsRejected(string name)
        {
            // Arrange — a filter-[...] body of this shape is CSS syntax, so a registration under it could never be reached.
            LogAssert.Expect(LogType.Warning, new Regex(@"\[VelvetFilters\].*must be non-empty"));

            // Act
            VelvetFilters.Register(name, CreateDefinition());

            // Assert
            Assert.That(VelvetFilters.Unregister(name), Is.False);
        }

        [Test]
        public void Given_AReservedNameInUppercase_When_Registered_Then_TheWarningNamesTheCanonicalFamily()
        {
            // Arrange — the warning teaches which utility family owns the name, so it must spell the
            // canonical lowercase family, not echo the caller's casing back as a nonexistent "BLUR-*".
            LogAssert.Expect(LogType.Warning,
                "[VelvetFilters] Cannot register \"BLUR\": the name is reserved by the built-in blur-* utilities.");

            // Act
            VelvetFilters.Register("BLUR", CreateDefinition());

            // Assert — rejected: the reserved spelling never entered the registry.
            Assert.That(VelvetFilters.Unregister("BLUR"), Is.False);
        }

        [Test]
        public void Given_TheSameDefinitionReference_When_RegisteredAgain_Then_NoOverwriteWarningIsLogged()
        {
            // Arrange — re-registering the exact same name/definition pair is a true no-op, so the
            // "overwriting" warning would be noise pointing at a conflict that does not exist.
            RegisterForTestRun("pulse", _fadeDef);

            // Act
            VelvetFilters.Register("pulse", _fadeDef);
            LogAssert.NoUnexpectedReceived();

            // Assert — the registration is intact after the silent no-op.
            Assert.That(VelvetFilters.Unregister("pulse"), Is.True);
        }

        [Test]
        public void Given_AnElementCarryingARegisteredName_When_TheSubsystemResetRuns_Then_NoHostIsListedUnderIt()
        {
            // Arrange — TearDown puts the process-wide hosts back.
            StyleArbitraryValueResolver.ApplyClassToken(new VisualElement(), "filter-[dissolve:0.4]", StyleLayerPriority.Base);
            var reset = typeof(StyleArbitraryValueResolver).GetMethod("ResetCustomFilterHosts",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);

            // Act
            reset?.Invoke(null, null);

            // Assert
            Assert.That(HostsListedFor("dissolve"), Is.Zero);
        }

        #endregion
    }
}
