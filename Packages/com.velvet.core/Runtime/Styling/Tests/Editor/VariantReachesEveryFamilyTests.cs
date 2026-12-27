using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Holds that a payload family written behind a variant reaches the same state as the same utility
    /// written bare, over the product of variant categories and payload families.
    /// <para>
    /// The failure this exists for is a family that works bare and is inert behind a variant, with no
    /// diagnostic. The sibling fixtures each drive a chosen variant against a chosen payload, which leaves
    /// the product between them.
    /// </para>
    /// <para>
    /// The families are read out of the payload dispatcher rather than listed here. What cannot be derived
    /// is a utility that stands for a family — the dispatcher answers about a token, not about which token
    /// to write — so each is declared, and the derived and declared sets are held equal in both directions,
    /// which turns a family added tomorrow into a red test demanding one.
    /// </para>
    /// <para>
    /// The assertion compares the variant form against the BARE form rather than an expected value, so it
    /// states "a variant does not change what a utility does" and needs no per-family oracle. A family whose
    /// representative changes nothing observable would satisfy that vacuously, which the baseline term rules
    /// out.
    /// </para>
    /// </summary>
    [TestFixture]
    internal sealed class VariantReachesEveryFamilyTests : PanelTestBase
    {
        private const string DispatcherPath = "Packages/com.velvet.core/Runtime/Styling/StyleVariantPayload.cs";

        // Each family the payload dispatcher asks about, in the form it is written there. Deliberately not
        // anchored on the "Class" suffix: the inline-resolved arbitrary values are gated by a resolver whose
        // name does not carry it, and an anchor that excluded them would have kept the largest family out of
        // the matrix while reporting nothing missing.
        private static readonly Regex FamilyPattern =
            new(@"(?<excluded>!\s*)?(?<family>Style\w+\.Is\w+)\(core\)", RegexOptions.Compiled);

        // A utility that stands for each family. Declared because the dispatcher answers "is this token
        // mine", not "write this one" — and stated per family so a reader can see what is being exercised.
        private static readonly Dictionary<string, string> Representatives = new(StringComparer.Ordinal)
        {
            ["StyleArbitraryValueResolver.IsInlineResolved"] = "w-[200px]",
            ["StyleBackgroundImageResolver.IsImageToken"] = "bg-[addr:" + ImageKey + "]",
            ["StyleClipPathClass.IsClipPathClass"] = "clip-path-[circle(40%)]",
            ["StyleFontClass.IsArbitraryFontClass"] = "font-[550]",
            ["StyleTextEffectClass.IsArbitraryLeadingClass"] = "leading-[3px]",
            ["StyleGapClass.IsGapToken"] = "gap-4",
            ["StyleGridClass.IsGridToken"] = "grid-cols-2",
            ["StyleDivideClass.IsDivideToken"] = "divide-y",
            ["StylePointerEventsClass.IsPointerEventsToken"] = "pointer-events-none",
            ["StyleSkewClass.IsSkewClass"] = "skew-x-6",
            ["StyleShadowClass.IsShadowClass"] = "shadow-lg",
            ["StyleShadowClass.IsInsetBoxShadowClass"] = "inset-ring-[length:2]",
            ["StyleGradientClass.IsGradientClass"] = "bg-gradient-to-r from-red-500 to-blue-500",
            ["StyleAnimateClass.IsAnimateClass"] = "animate-pulse",
            ["StyleBorderStyleClass.IsBorderStyleClass"] = "border-dashed",
            ["StyleRingClass.IsRingClass"] = "ring-2",
            ["StyleBackdropClass.IsBackdropClass"] = "backdrop-blur-sm",
            ["StyleFontClass.IsFontToken"] = "italic",
            ["StyleTextEffectClass.IsTextEffectToken"] = "uppercase",
            ["StyleCustomPropertyClass.IsCustomPropertyToken"] = "[width:120px]",
            ["StyleOrderClass.IsOrderToken"] = "order-2",
        };

        // Seeded into the resolver's cache, EditMode having no Addressables group to load an image from.
        private const string ImageKey = "every-family";

        private static readonly Dictionary<string, Texture2D> s_imageCache =
            (Dictionary<string, Texture2D>)typeof(StyleBackgroundImageResolver)
                .GetField("_cache", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .GetValue(null);

        // A ratchet on the declaration, because the two-directional check alone is satisfied by deleting a
        // family from the dispatcher AND its representative here — one plausible cleanup edit that removes a
        // family's coverage with both tests green.
        private const int FamilyFloor = 20;

        // What a family's representative acts on, written bare in every render of that family's cells. Velvet
        // draws no inset ring, so what the inset representative changes is the box-shadow its rejected width discards.
        private static readonly Dictionary<string, string> Contexts = new(StringComparer.Ordinal)
        {
            ["StyleShadowClass.IsInsetBoxShadowClass"] = "shadow-md",
        };

        // The class a family's representative needs on the group root holding the carriers, where the utility only
        // acts on a child of such a parent: a flex order moves flex and grid items alone.
        private static readonly Dictionary<string, string> ParentClasses = new(StringComparer.Ordinal)
        {
            ["StyleOrderClass.IsOrderToken"] = "flex",
        };

        private static string ParentOf(string family)
            => ParentClasses.TryGetValue(family, out var parentClass) ? parentClass : string.Empty;

        private static string InContext(string family, string utility)
            => Contexts.TryGetValue(family, out var context) ? context + " " + utility : utility;

        /// <summary>The variants posed, with what opens each one's gate.</summary>
        /// <remarks>
        /// One per manipulator that carries a gate, rather than one per spelling: a defect in the routing is
        /// a property of how a payload is delivered, so the cost grows with the families rather than with
        /// the kinds. State and relational are separate entries although one pointer edge opens both,
        /// because they reach the dispatcher through different manipulators.
        /// <para>
        /// What this does NOT reach: the payload forms the reconciler routes from its own side tables —
        /// child-combinator, structural, attribute, supports and has-. They have no gate to open and their
        /// payload can land on an element other than the one carrying the class, so the bare form is not
        /// their comparison; posing them wants a second shape rather than a sixth entry here.
        /// </para>
        /// </remarks>
        private static readonly (string Prefix, Action<VariantReachesEveryFamilyTests, VisualElement> Open)[]
            Variants =
            {
                ("md:", (fixture, host) => fixture.ResolveAt(WidePanel, host)),
                // 768px: between the narrow and the wide panel, and the group root that is the container fills
                // the host.
                ("@3xl:", (fixture, host) => fixture.ResolveContainerAt(WidePanel, host)),
                ("dark:", (fixture, host) => VelvetTheme.IsDark = true),
                ("hover:", (fixture, host) => Hover(host)),
                ("group-hover:", (fixture, host) => Hover(host)),
                ("dark:hover:", (fixture, host) =>
                {
                    VelvetTheme.IsDark = true;
                    Hover(host);
                }),
            };

        private const float NarrowPanel = 500f;
        private const float WidePanel = 1000f;

        // Below the md breakpoint at rest, so the responsive gate starts shut. That it IS shut is measured
        // per cell rather than trusted — see the shut render in the matrix.
        protected override Rect WindowSize => new Rect(0, 0, NarrowPanel, 600);

        private bool _darkBefore;
        private double _clock;

        // The bundled sheet, because the families realised from USS rather than from C# write nothing an
        // unstyled panel can show: without it their representatives read as inert and the matrix would
        // exercise only the half Velvet resolves itself.
        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();
            EditorPanelTestHelpers.SetPanelTimeFunction(_window.rootVisualElement.panel, () => _clock);
            _darkBefore = VelvetTheme.IsDark;
            VelvetTheme.IsDark = false;
            s_imageCache[ImageKey] = new Texture2D(4, 4) { name = ImageKey };
        }

        [TearDown]
        public override void TearDown()
        {
            VelvetTheme.IsDark = _darkBefore;
            base.TearDown();
            if (s_imageCache.Remove(ImageKey, out var image))
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        private static IReadOnlyList<string> Families() =>
            Families(File.ReadAllText(Path.GetFullPath(DispatcherPath)));

        private static IReadOnlyList<string> Families(string source) =>
            FamilyPattern.Matches(source)
                .Where(match => !match.Groups["excluded"].Success)
                .Select(match => match.Groups["family"].Value)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();

        // GREEN_ON_BASE(characterization): the gate strings below are literals fed to the family reader, none of them the image family added to the table.
        [TestCase("StyleGapClass.IsGapToken(core)", "StyleGapClass.IsGapToken")]
        [TestCase("StyleGapClass.IsGapToken(core) && !StyleGapClass.IsSpaceToken(core)",
            "StyleGapClass.IsGapToken")]
        [TestCase("StyleGapClass.IsGapToken(core) && ! StyleGapClass.IsSpaceToken(core)",
            "StyleGapClass.IsGapToken")]
        [TestCase("StyleGapClass.IsGapToken(core) || StyleGridClass.IsGridToken(core)",
            "StyleGapClass.IsGapToken\nStyleGridClass.IsGridToken")]
        public void Given_AFamilyGate_When_ItsFamiliesAreDerived_Then_OnlyAcceptedFamiliesRemain(
            string source, string expected)
        {
            // Arrange
            var dispatcher = source;

            // Act
            var families = Families(dispatcher);

            // Assert
            Assert.That(string.Join("\n", families), Is.EqualTo(expected));
        }

        /// <remarks>
        /// Both directions, because the matrix below is driven by the DECLARED set. A one-way check that the
        /// dispatcher's families are all declared would let a deleted family delete its own coverage: it
        /// leaves the derived set, the matrix stops posing it, and the deletion — the exact defect this
        /// fixture exists for — passes. Dropping one now leaves a representative naming nothing.
        /// </remarks>
        // GREEN_ON_BASE(refactor): the helper it runs through now reads the shown string, which the base keeps in the text.
        [Test]
        public void Given_ThePayloadDispatcher_When_ItsFamiliesAreDerived_Then_TheyAreExactlyTheDeclaredOnes()
        {
            // Arrange
            var families = Families();

            // Act
            var undeclared = families.Where(family => !Representatives.ContainsKey(family));
            var orphaned = Representatives.Keys.Where(family => !families.Contains(family));

            // Assert — the ratchet is the paired-deletion guard stated above; the string term alone already
            // fails on a file that yielded no families, since every declaration is then orphaned.
            Assert.That((Representatives.Count >= FamilyFloor, string.Join("\n", undeclared.Concat(orphaned))),
                Is.EqualTo((true, string.Empty)),
                "the families the dispatcher gates and the families this fixture stands a utility for have "
                + "drifted apart, so the matrix below poses a different question than the code answers");
        }

        // GREEN_ON_BASE(refactor): the helper it runs through now reads the shown string, which the base keeps in the text.
        [Test]
        public void Given_EveryPayloadFamily_When_WrittenBehindEachVariantCategory_Then_ItReachesWhatTheBareFormReaches()
        {
            // Arrange
            var families = Representatives.Keys.OrderBy(family => family, StringComparer.Ordinal).ToList();

            // Act
            var divergent = new List<string>();
            var inert = new List<string>();
            var ungated = new List<string>();
            foreach (var (prefix, open) in Variants)
            {
                // Every render runs the opener, the bare ones included, so the only difference between the
                // two sides is where the utility sits — not that one of them saw a theme flip, a pointer
                // edge or a resize the other did not.
                var none = Observe(string.Empty, open);
                foreach (var family in families)
                {
                    var utility = Representatives[family];
                    var parentClass = ParentOf(family);
                    Contexts.TryGetValue(family, out var context);
                    var baseline = context != null || parentClass.Length > 0
                        ? Observe(context ?? string.Empty, open, parentClass)
                        : none;
                    var bare = Observe(InContext(family, utility), open, parentClass);
                    var gated = Observe(InContext(family, Gated(utility, prefix)), open, parentClass);
                    var shut = Observe(InContext(family, Gated(utility, prefix)), open: null, parentClass);

                    if (StripClasses(bare) == StripClasses(baseline))
                    {
                        inert.Add($"{prefix} {family}: '{utility}' changes nothing a bare render shows");
                    }
                    else if (StripClasses(shut) == StripClasses(gated))
                    {
                        ungated.Add($"{prefix} {family}: '{utility}' reads the same whether or not the "
                            + "opener ran, so this cell measures no gate");
                    }
                    else if (bare != gated)
                    {
                        divergent.Add($"{prefix} {family}: '{utility}'\n  bare  {bare}\n  {prefix} {gated}");
                    }
                }
            }

            // Assert — the three buckets are reported together because they are one failure seen from three
            // sides: a representative that measures nothing, a gate that was open (or shut) either way, and
            // a payload that did not arrive all leave the cell proving nothing.
            Assert.That(
                (Representatives.Count >= FamilyFloor,
                    string.Join("\n", inert.Concat(ungated).Concat(divergent))),
                Is.EqualTo((true, string.Empty)),
                "a utility behind a variant does not reach what the same utility reaches written bare");
        }

        // Every token of a representative behind the gate, not just its head: a representative that needs
        // more than one utility to do anything (a gradient without its stops paints nothing) would otherwise
        // have its tail applied unconditionally and its head alone gated.
        private static string Gated(string utility, string prefix) =>
            string.Join(" ", utility.Split(' ').Select(token => prefix + token));

        // The class terms dropped, because the vacuity check needs a representative to move something a
        // reader would SEE, and for most families the utility's own class lands on the live list whether or
        // not the payload was resolved.
        private static string StripClasses(string fingerprint) =>
            string.Join(" ", fingerprint.Split(' ').Where(term => !term.Contains("/cls=", StringComparison.Ordinal)));

        // Every inline style a family could write, read off the interface rather than listed. A hand-listed
        // set is the per-family oracle this fixture exists to avoid: two representatives were reported inert
        // for writing a longhand the list happened not to name.
        private static readonly System.Reflection.PropertyInfo[] StyleProperties =
            typeof(IStyle).GetProperties().OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();

        // The resolved side as well, since a USS-realised family writes no inline style at all — its whole
        // effect is what the cascade computes.
        private static readonly System.Reflection.PropertyInfo[] ResolvedProperties =
            typeof(IResolvedStyle).GetProperties().OrderBy(property => property.Name, StringComparer.Ordinal)
                .ToArray();

        /// <summary>What one render of <paramref name="className"/> shows, in terms no single family owns.</summary>
        /// <remarks>
        /// Compared whole rather than per family, so adding a family needs no oracle written for it.
        /// </remarks>
        private string Observe(
            string className, Action<VariantReachesEveryFamilyTests, VisualElement>? open, string parentClass = "")
        {
            VelvetTheme.IsDark = false;
            _clock = 0.0;
            _window.position = new Rect(0, 0, NarrowPanel, 600);
            var host = new VisualElement();
            _window.rootVisualElement.Add(host);
            // Laid out before anything mounts, because a gate that reads a resolved width would otherwise
            // attach against the previous render's — and the widest render of the matrix precedes this one.
            ForcePanelUpdate(host.panel);
            try
            {
                // Two carriers under a group, because a family's payload can require one shape or the other:
                // the spacing and paint families need an element with children, the text families need a text
                // element, and a relational payload needs a group ancestor. All three are rendered for every
                // family so the choice stays out of the declarations.
                using var mounted = V.Mount(host, V.Div(className: ("group @container " + parentClass).TrimEnd(), children: new VNode?[]
                {
                    V.Div(className: className,
                        children: new VNode?[] { V.Label(text: "a"), V.Label(text: "b") }),
                    V.Div(className: "w-[160px]", children: new VNode?[]
                    {
                        // Narrow enough that the sentence wraps, which is the state a text family acts in.
                        V.Label(className: className, text: "the quick brown fox jumps over the lazy dog"),
                    }),
                }));

                // Laid out on both sides of the gate, because a family whose payload is applied from a
                // geometry callback bakes nothing at NaN size: at no size, its at-rest form and its variant
                // form differ for want of a layout pass rather than for want of the variant reaching it.
                ForcePanelUpdate(host.panel);
                // Opened AFTER the mount, so what the matrix exercises is the re-sync a live gate change
                // drives rather than the create-time pass, which the reconciled array already covers. A null
                // opener is the shut reading each cell is also taken at, which is what turns "the gate was
                // closed at mount" from a claim into a term.
                open?.Invoke(this, host);
                ForcePanelUpdate(host.panel);

                var registries = Registries(mounted);

                _clock = 1.0;
                Tick(host.panel);
                var first = Fingerprint(host, registries);

                // A second reading after real time has moved, because the animate driver derives its phase
                // from the wall clock rather than the panel's: freezing the panel clock does not align the
                // two sides, and the gated render starts its loop later than the bare one by however long
                // the fixture took to get there. Comparing samples would then report a phase difference as a
                // variant failure. Whatever moved between the two readings is time-driven, and the
                // fingerprint keeps that fact in place of the value — which is the term that discriminates
                // anyway, since a family the variant never reached writes nothing at all.
                System.Threading.Thread.Sleep(DrivenSampleGapMs);
                _clock = 2.0;
                Tick(host.panel);
                var second = Fingerprint(host, registries);

                return string.Join(" ", first.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry =>
                    entry.Key + "="
                    + (second.TryGetValue(entry.Key, out var later) && later == entry.Value
                        ? entry.Value
                        : "<driven>")));
            }
            finally
            {
                host.RemoveFromHierarchy();
            }
        }

        // Long enough that a wall-clock-driven property lands on a different float, short enough that the
        // matrix pays it once per render without being felt.
        private const int DrivenSampleGapMs = 40;

        // Fired on every element rather than on one and left to bubble, because the state and relational
        // signals read the edge on different elements — the payload's own carrier and its group ancestor.
        private static void Hover(VisualElement root)
        {
            // An element nothing ever registered a callback on has no handler for this edge, and the
            // simulator refuses rather than no-opping — so skipping it is the same delivery, not a gap.
            if (CallbackRegistry.GetValue(root) != null)
            {
                using var evt = PointerOverEvent.GetPooled();
                root.SimulateEvent(evt);
            }
            for (var index = 0; index < root.childCount; index++)
            {
                Hover(root[index]);
            }
        }

        private static readonly System.Reflection.FieldInfo CallbackRegistry =
            typeof(CallbackEventHandler).GetField("m_CallbackRegistry",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        // Sets the panel width, lays out, then fires the geometry event the responsive manipulator re-reads
        // its width source from.
        private void ResolveAt(float width, VisualElement host)
        {
            _window.position = new Rect(0, 0, width, 600);
            ForcePanelUpdate(host.panel);
            var tree = host.panel.visualTree;
            // Same skip as the pointer edge: nothing registered on the tree means no width source is
            // listening, and the simulator refuses rather than no-opping.
            if (CallbackRegistry.GetValue(tree) != null)
            {
                using var evt = EventBase<GeometryChangedEvent>.GetPooled();
                tree.SimulateEvent(evt);
            }
        }

        // Sets the panel width, lays out, then fires the geometry event the container variants re-read their
        // container's width from: the mounted group root, which fills the host.
        private void ResolveContainerAt(float width, VisualElement host)
        {
            _window.position = new Rect(0, 0, width, 600);
            ForcePanelUpdate(host.panel);
            var container = host[0];
            // Same skip as the tree above: nothing registered on the container means no query is listening.
            if (CallbackRegistry.GetValue(container) != null)
            {
                using var evt = EventBase<GeometryChangedEvent>.GetPooled();
                container.SimulateEvent(evt);
            }
        }

        private static void Tick(IPanel panel)
        {
            EditorPanelTestHelpers.DriveSchedulerOnce(panel);
            EditorPanelTestHelpers.DriveAnimationsOnce(panel);
        }

        private static Dictionary<string, string> Fingerprint(
            VisualElement root, IReadOnlyDictionary<VisualElement, string> registries)
        {
            var reading = new Dictionary<string, string>(StringComparer.Ordinal);
            Read(root, "0", reading, registries);
            return reading;
        }

        /// <summary>Which of the reconciler's per-element registries hold each element.</summary>
        /// <remarks>
        /// A family whose whole effect at this layer is that a manipulator got attached shows nothing in a
        /// reading of styles, and would be reported inert while the variant path was in fact reaching it. Membership is generic — one term derived from whatever registries
        /// the context declares — so a family added later is covered without a term written for it.
        /// </remarks>
        private static Dictionary<VisualElement, string> Registries(MountedTree mounted)
        {
            var context = mounted.GetType().GetField("Root", Instance)!.GetValue(mounted);
            context = context!.GetType().GetProperty("Reconciler", Instance)!.GetValue(context);
            context = context!.GetType().GetProperty("Context", Instance)!.GetValue(context);

            var byElement = new Dictionary<VisualElement, List<string>>();
            foreach (var property in context!.GetType().GetProperties()
                         .Where(property => typeof(System.Collections.IDictionary)
                             .IsAssignableFrom(property.PropertyType))
                         // The variant machinery's own bookkeeping, which a gated render enters by being
                         // gated at all and a bare one never does. It is the premise of the comparison
                         // rather than a payload's effect. Substring rather than a list, which costs a
                         // family registry its term should one ever be named for a variant.
                         .Where(property => !property.Name.Contains("Variant", StringComparison.Ordinal))
                         // The record of the custom-property tokens a reconcile toggled from the class list
                         // itself, which only a bare render enters: a gated one reaches the same reader through
                         // the dispatcher, and what the reader writes is compared in the styles.
                         .Where(property => property.Name != "CustomPropertyClasses")
                         .OrderBy(property => property.Name, StringComparer.Ordinal))
            {
                if (property.GetValue(context) is not System.Collections.IDictionary registry)
                {
                    continue;
                }
                foreach (var key in registry.Keys)
                {
                    if (key is not VisualElement element)
                    {
                        continue;
                    }
                    if (!byElement.TryGetValue(element, out var names))
                    {
                        byElement[element] = names = new List<string>();
                    }
                    names.Add(property.Name);
                }
            }
            return byElement.ToDictionary(entry => entry.Key, entry => string.Join(",", entry.Value));
        }

        private const System.Reflection.BindingFlags Instance =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic;

        // The whole mounted subtree from the container down, because half the families write somewhere other
        // than the element carrying the class: gap writes the CHILDREN's margins and ring places an overlay
        // BESIDE it, and a reading of that element alone reported both as reached while their gate was
        // deleted.
        private static void Read(VisualElement element, string path, Dictionary<string, string> reading,
            IReadOnlyDictionary<VisualElement, string> registries)
        {
            reading[path + "/reg"] = registries.TryGetValue(element, out var names) ? names : string.Empty;
            reading[path + "/cls"] =
                string.Join(",", element.GetClasses().OrderBy(name => name, StringComparer.Ordinal));
            reading[path + "/kids"] = element.childCount.ToString();
            // Spaces out, because the fingerprint is a space-joined list of terms and a wrapped sentence
            // would split into several of them.
            reading[path + "/text"] = (element is TextElement ? RenderedTextProbe.Of(element) : string.Empty).Replace(' ', '_');
            var style = element.style;
            foreach (var property in StyleProperties)
            {
                reading[path + "/" + property.Name] = property.GetValue(style)?.ToString() ?? string.Empty;
            }
            var resolved = element.resolvedStyle;
            foreach (var property in ResolvedProperties)
            {
                reading[path + "/~" + property.Name] = property.GetValue(resolved)?.ToString() ?? string.Empty;
            }
            for (var index = 0; index < element.childCount; index++)
            {
                Read(element[index], path + "." + index, reading, registries);
            }
        }
    }
}
