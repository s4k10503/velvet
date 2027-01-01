using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins <c>bg-[addr:…]</c> behind a variant: the image shows while the variant matches and what it covered comes
    /// back after, ranked against the element's other images as Tailwind ranks the rules. An image is
    /// read off the panel's resolved style, by its texture's name.
    /// </summary>
    [TestFixture]
    internal sealed class VariantBackgroundImagePanelTests : PanelTestBase
    {
        private const float NarrowPanel = 500f;
        private const float WidePanel = 1000f;
        private const string Gradient = "w-[100px] h-[40px] bg-gradient-to-r from-red-500 to-blue-500";

        private static readonly string[] s_images = { "base", "lit", "other" };

        private static StateUpdater<int> s_setStep;
        private static Func<int, VNode> s_nodeFor;

        private readonly List<Texture2D> _textures = new();
        private bool _darkBefore;

        protected override Rect WindowSize => new Rect(0, 0, NarrowPanel, 600);

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        // EditMode has no Addressables group to load from, so seeding the resolver's cache stands in for a loaded image.
        private static Dictionary<string, Texture2D> AddressCache()
            => (Dictionary<string, Texture2D>)typeof(StyleBackgroundImageResolver)
                .GetField("_cache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null);

        [SetUp]
        public override void SetUp()
        {
            base.SetUp();
            _darkBefore = VelvetTheme.IsDark;
            VelvetTheme.IsDark = false;
            s_setStep = default;
            foreach (var name in s_images)
            {
                var texture = new Texture2D(4, 4) { name = name };
                _textures.Add(texture);
                AddressCache()["variant-" + name] = texture;
            }
            AddressCache()["variant-missing"] = null;
        }

        [TearDown]
        public override void TearDown()
        {
            VelvetTheme.IsDark = _darkBefore;
            base.TearDown();
            foreach (var name in s_images)
            {
                AddressCache().Remove("variant-" + name);
            }
            AddressCache().Remove("variant-missing");
            foreach (var texture in _textures)
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
            _textures.Clear();
        }

        [Component]
        private static VNode RenderHost()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Div(name: "group", className: "group", children: new VNode[] { s_nodeFor(step) });
        }

        private void Mount(Func<int, VNode> nodeFor)
        {
            s_nodeFor = nodeFor;
            _mounted = V.Mount(_window.rootVisualElement, V.Component(RenderHost));
        }

        private void Mount(string className, StyleOverrides styles = null, string whileHoverClass = null)
            => Mount(_ => V.Div(name: "leaf", className: className, styles: styles, whileHoverClass: whileHoverClass));

        private void Step(int n)
        {
            s_setStep.Invoke(n);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
        }

        private VisualElement Named(string name) => _window.rootVisualElement.Q<VisualElement>(name);

        private VisualElement Leaf => Named("leaf");

        private static string Shown(VisualElement element)
        {
            ForcePanelUpdate(element.panel);
            var texture = element.resolvedStyle.backgroundImage.texture;
            return texture == null ? "none" : Array.IndexOf(s_images, texture.name) >= 0 ? texture.name : "gradient";
        }

        private static void Hover(VisualElement element, bool on)
        {
            if (on)
            {
                using var over = PointerOverEvent.GetPooled();
                element.SimulateEvent(over);
                return;
            }
            using var left = PointerOutEvent.GetPooled();
            element.SimulateEvent(left);
        }

        private void ResizePanel(float width)
        {
            _window.position = new Rect(0, 0, width, 600);
            // Pinned as well as requested: the host window does not always get the width it asks for.
            Leaf.panel.visualTree.style.width = width;
            ForcePanelUpdate(Leaf.panel);
            using var evt = EventBase<GeometryChangedEvent>.GetPooled();
            Leaf.panel.visualTree.SimulateEvent(evt);
        }

        private void Gate(string variant, bool on)
        {
            switch (variant)
            {
                case "hover:":
                    Hover(Leaf, on);
                    break;
                case "group-hover:":
                    Hover(Named("group"), on);
                    break;
                case "dark:":
                    VelvetTheme.IsDark = on;
                    break;
                case "md:":
                    ResizePanel(on ? WidePanel : NarrowPanel);
                    break;
                default:
                    Step(on ? 1 : 0);
                    break;
            }
        }

        // What the leaf shows at rest, with the variants on, and once they are off again.
        private string ShownAround(params string[] variants)
        {
            foreach (var variant in variants)
            {
                Gate(variant, on: false);
            }
            var rest = Shown(Leaf);
            foreach (var variant in variants)
            {
                Gate(variant, on: true);
            }
            var lit = Shown(Leaf);
            foreach (var variant in variants)
            {
                Gate(variant, on: false);
            }
            return rest + " " + lit + " " + Shown(Leaf);
        }

        private static StyleOverrides Override()
            => new() { BackgroundImage = new StyleBackground(AddressCache()["variant-other"]) };

        [TestCase("hover:", "bg-[addr:variant-base]", "base lit base")]
        [TestCase("hover:", "", "none lit none")]
        [TestCase("dark:", "bg-[addr:variant-base]", "base lit base")]
        [TestCase("dark:", "", "none lit none")]
        [TestCase("md:", "bg-[addr:variant-base]", "base lit base")]
        [TestCase("group-hover:", "bg-[addr:variant-base]", "base lit base")]
        [TestCase("data-[state=open]:", "bg-[addr:variant-base]", "base lit base")]
        [TestCase("data-[state=open]:", "", "none lit none")]
        public void Given_AnImageBehindAVariant_When_TheVariantMatchesAndStops_Then_TheImageShowsOnlyMeanwhile(
            string variant, string baseClass, string expected)
        {
            // Arrange
            Mount(step => V.Div(name: "leaf", className: baseClass + " " + variant + "bg-[addr:variant-lit]",
                data: new Dictionary<string, string> { ["state"] = step == 1 ? "open" : "closed" }));

            // Act
            var shown = ShownAround(variant);

            // Assert
            Assert.That(shown, Is.EqualTo(expected));
        }

        [Test]
        public void Given_ImagesBehindTwoVariants_When_BothMatch_Then_TheOneTailwindRanksHigherShows()
        {
            // Arrange
            Mount("hover:bg-[addr:variant-lit] dark:bg-[addr:variant-other]");
            Gate("hover:", on: true);

            // Act
            Gate("dark:", on: true);

            // Assert — then the weaker one, once the stronger stops matching.
            var both = Shown(Leaf);
            Gate("hover:", on: false);
            Assert.That(both + " " + Shown(Leaf), Is.EqualTo("lit other"));
        }

        // GREEN_ON_BASE(characterization): the base shows no image behind a variant at all. This pins that an important
        // base image outranks one; writing the payload's layer at `StyleLayerPriority.Exit` reddens it.
        [Test]
        public void Given_AnImportantImage_When_AnOrdinaryOneMatchesBehindAVariant_Then_TheImportantOneStays()
        {
            // Arrange
            Mount("!bg-[addr:variant-base] hover:bg-[addr:variant-lit]");

            // Act
            var shown = ShownAround("hover:");

            // Assert
            Assert.That(shown, Is.EqualTo("base base base"));
        }

        [Test]
        public void Given_AnImportantImage_When_AnImportantOneMatchesBehindAVariant_Then_TheVariantsShows()
        {
            // Arrange
            Mount("!bg-[addr:variant-base] hover:!bg-[addr:variant-lit]");

            // Act
            var shown = ShownAround("hover:");

            // Assert
            Assert.That(shown, Is.EqualTo("base lit base"));
        }

        // GREEN_ON_BASE(characterization): the base shows no image behind a variant at all. This pins that an image
        // override outranks one; dropping `StyleLayerPriority.InlineStyle > key` from the ranking reddens it.
        [Test]
        public void Given_AnImageOverride_When_AnImageMatchesBehindAVariant_Then_TheOverrideStays()
        {
            // Arrange
            Mount("hover:bg-[addr:variant-lit]", Override());

            // Act
            var shown = ShownAround("hover:");

            // Assert
            Assert.That(shown, Is.EqualTo("other other other"));
        }

        [Test]
        public void Given_AnImageOverride_When_AnImportantImageMatchesBehindAVariant_Then_TheVariantsShows()
        {
            // Arrange
            Mount("hover:!bg-[addr:variant-lit]", Override());

            // Act
            var shown = ShownAround("hover:");

            // Assert
            Assert.That(shown, Is.EqualTo("other lit other"));
        }

        [Test]
        public void Given_AnImageOverride_When_AWhileHoverImageIsOn_Then_TheWhileHoverImageShows()
        {
            // Arrange
            Mount("w-[100px]", Override(), whileHoverClass: "bg-[addr:variant-lit]");

            // Act
            var shown = ShownAround("hover:");

            // Assert
            Assert.That(shown, Is.EqualTo("other lit other"));
        }

        [Test]
        public void Given_AGradient_When_AnImageMatchesBehindAVariant_Then_TheGradientComesBackAfter()
        {
            // Arrange
            Mount(Gradient + " hover:bg-[addr:variant-lit]");

            // Act
            var shown = ShownAround("hover:");

            // Assert
            Assert.That(shown, Is.EqualTo("gradient lit gradient"));
        }

        [Test]
        public void Given_AnImage_When_AGradientMatchesBehindAVariant_Then_TheImageComesBackAfter()
        {
            // Arrange
            Mount("w-[100px] h-[40px] bg-[addr:variant-base] hover:bg-gradient-to-r hover:from-red-500 hover:to-blue-500");

            // Act
            var shown = ShownAround("hover:");

            // Assert
            Assert.That(shown, Is.EqualTo("base gradient base"));
        }

        [Test]
        public void Given_AnImageAndAGradientBehindOneVariant_When_ItMatches_Then_TheImageShows()
        {
            // Arrange — Tailwind emits the gradient's rule first.
            Mount("w-[100px] h-[40px] hover:bg-[addr:variant-lit] hover:bg-linear-to-r hover:from-red-500 hover:to-blue-500");

            // Act
            var shown = ShownAround("hover:");

            // Assert
            Assert.That(shown, Is.EqualTo("none lit none"));
        }

        [Test]
        public void Given_AnImageBehindDarkAndAGradientBehindHover_When_BothMatch_Then_TheGradientShows()
        {
            // Arrange
            Mount("w-[100px] h-[40px] dark:bg-[addr:variant-lit] hover:bg-linear-to-r hover:from-red-500 hover:to-blue-500");
            Gate("dark:", on: true);
            var dark = Shown(Leaf);

            // Act
            Gate("hover:", on: true);

            // Assert
            Assert.That(dark + " " + Shown(Leaf), Is.EqualTo("lit gradient"));
        }

        [Test]
        public void Given_AGradientUnderADarkImage_When_ItsOwnShapeMatchesBehindHover_Then_TheGradientShowsMeanwhile()
        {
            // Arrange — the payload names the shape the gradient already has, so its rank alone changes.
            Mount(Gradient + " dark:bg-[addr:variant-lit] hover:bg-gradient-to-r");
            Gate("dark:", on: true);

            // Act
            var shown = ShownAround("hover:");

            // Assert
            Assert.That(shown, Is.EqualTo("lit gradient lit"));
        }

        [Test]
        public void Given_AGradient_When_AnImageCoversItBehindAVariant_Then_TheGradientSizesNothingMeanwhile()
        {
            // Arrange
            Mount(Gradient + " hover:bg-[addr:variant-lit]");
            var rest = Leaf.style.backgroundSize.keyword;

            // Act
            Gate("hover:", on: true);

            // Assert — the size is the gradient's own again once the image goes.
            var covered = Leaf.style.backgroundSize.keyword;
            Gate("hover:", on: false);
            Assert.That(rest + " " + covered + " " + Leaf.style.backgroundSize.keyword,
                Is.EqualTo("Undefined Null Undefined"));
        }

        [Test]
        public void Given_APanningGradient_When_AnImageCoversItBehindAVariant_Then_NothingPans()
        {
            // Arrange
            Mount(Gradient + " animate-gradient hover:bg-[addr:variant-lit]");
            var bindings = _mounted.Root.Reconciler.HostContext().Host.Paint.AnimationBindings;
            var panned = bindings.ContainsKey(Leaf);

            // Act
            Gate("hover:", on: true);

            // Assert
            Assert.That(panned + " " + bindings.ContainsKey(Leaf), Is.EqualTo("True False"));
        }

        [Test]
        public void Given_AFieldControl_When_AnImageMatchesBehindAVariant_Then_ItsInputBoxShowsItOverItsOwn()
        {
            // Arrange
            Mount(_ => V.TextField(name: "leaf", className: "bg-[addr:variant-base] hover:bg-[addr:variant-lit]"));
            var box = Leaf.Q<VisualElement>(className: "unity-base-field__input");
            var rest = Shown(box);
            Hover(box, on: true);
            var lit = Shown(box);

            // Act
            Hover(box, on: false);

            // Assert
            Assert.That(rest + " " + lit + " " + Shown(box), Is.EqualTo("base lit base"));
        }

        [Test]
        public void Given_AnImageMatchingBehindAVariant_When_ItsLabelIsRecycled_Then_TheNextLabelShowsNoImage()
        {
            // Arrange — the image is up when the label goes back to the pool.
            Mount(step => step switch
            {
                0 => V.Label(name: "leaf", key: "a", className: "hover:bg-[addr:variant-lit]", text: "a"),
                1 => V.Div(key: "between"),
                _ => V.Label(name: "leaf", key: "b", text: "b"),
            });
            var first = Leaf;
            Gate("hover:", on: true);
            var lit = Shown(first);
            Step(1);

            // Act
            Step(2);

            // Assert
            Assert.That(lit + " " + ReferenceEquals(Leaf, first) + " " + Shown(Leaf), Is.EqualTo("lit True none"));
        }

        [Test]
        public void Given_AnImageThatDoesNotLoad_When_ItsVariantMatches_Then_ItsTokenIsPutOnNoClassList()
        {
            // Arrange
            Mount("bg-[addr:variant-base] hover:bg-[addr:variant-missing]");

            // Act
            Gate("hover:", on: true);

            // Assert
            Assert.That(Leaf.ClassListContains("bg-[addr:variant-missing]"), Is.False);
        }

        [Test]
        public void Given_AnImageBesideAGradient_When_Mounted_Then_TheImageShows()
        {
            // Arrange / Act
            Mount(Gradient + " bg-[addr:variant-base]");

            // Assert
            Assert.That(Shown(Leaf), Is.EqualTo("base"));
        }

        [Test]
        public void Given_AnImageBesideAGradient_When_TheImageIsRemoved_Then_TheGradientShows()
        {
            // Arrange
            Mount(step => V.Div(name: "leaf", className: step == 0 ? Gradient + " bg-[addr:variant-base]" : Gradient));

            // Act
            Step(1);

            // Assert
            Assert.That(Shown(Leaf), Is.EqualTo("gradient"));
        }

        [Test]
        public void Given_ALitVariantsImageOverABaseOne_When_ALoopEndsAndTheVariantStops_Then_TheBaseImageComesBack()
        {
            // Arrange
            Mount(step => V.Div(name: "leaf",
                className: "bg-[addr:variant-base] dark:bg-[addr:variant-lit]" + (step == 0 ? " animate-pulse" : "")));
            Gate("dark:", on: true);
            Step(1);
            var lit = Shown(Leaf);

            // Act
            Gate("dark:", on: false);

            // Assert
            Assert.That(lit + " " + Shown(Leaf), Is.EqualTo("lit base"));
        }

        [TestCase("", "lit none")]
        [TestCase("bg-[addr:variant-base] ", "lit base")]
        public void Given_ALitVariantsImage_When_AnotherVariantsLoopEndsAndTheVariantStops_Then_TheImageBeneathShows(
            string beneath, string expected)
        {
            // Arrange
            Mount(beneath + "dark:bg-[addr:variant-lit] hover:animate-pulse");
            Gate("dark:", on: true);
            Gate("hover:", on: true);
            Gate("hover:", on: false);
            var lit = Shown(Leaf);

            // Act
            Gate("dark:", on: false);

            // Assert
            Assert.That(lit + " " + Shown(Leaf), Is.EqualTo(expected));
        }

        [Test]
        public void Given_AnOverrideOverAGradientLitTwice_When_TheImportantOneMatches_Then_TheGradientShowsMeanwhile()
        {
            // Arrange — both payloads name one shape, so the second moves the shape's rank and nothing else.
            Mount("w-[100px] h-[40px] from-red-500 to-blue-500 hover:bg-linear-to-r dark:!bg-linear-to-r", Override());
            Hover(Leaf, on: true);

            // Act
            var shown = ShownAround("dark:");

            // Assert
            Assert.That(shown, Is.EqualTo("other gradient other"));
        }

        [TestCase("", TestName = "OverAnImageAlone")]
        [TestCase(Gradient + " ", TestName = "OverAnImageAndAGradient")]
        public void Given_AnImage_When_APlayDrawsAGradientAndEnds_Then_TheGradientShowsOnlyMeanwhile(string own)
        {
            // Arrange
            Mount(own + "bg-[addr:variant-base]");
            var rest = Shown(Leaf);
            var lease = _mounted.Root.Reconciler.HostContext().Host.Paint.PaintLeases.Open(Leaf,
                new[] { "bg-gradient-to-r", "from-green-500", "to-blue-500" }, Array.Empty<string>(), isExit: false);
            var played = Shown(Leaf);

            // Act
            lease.Apply(1f);
            lease.Release();

            // Assert
            Assert.That(rest + " " + played + " " + Shown(Leaf), Is.EqualTo("base gradient base"));
        }

        [Test]
        public void Given_AnImageClass_When_ACallerAppliesAnImageAndClearsIt_Then_TheClasssImageComesBack()
        {
            // Arrange
            Mount("bg-[addr:variant-base]");
            StyleBackgroundImageResolver.Apply(Leaf, AddressCache()["variant-lit"]);
            var applied = Shown(Leaf);

            // Act
            StyleBackgroundImageResolver.Clear(Leaf);

            // Assert
            Assert.That(applied + " " + Shown(Leaf), Is.EqualTo("lit base"));
        }

        [Test]
        public void Given_AnImage_When_AnEnterPlaysFromAnother_Then_TheOtherShowsOnlyMeanwhile()
        {
            // Arrange
            UseFrameFakeClockHost.Reset();
            EditorPanelTestHelpers.SetPanelTimeFunction(_window.rootVisualElement.panel, UseFrameFakeClockHost.ReadFakeClock);
            Mount(_ => V.AnimatePresence(children: new VNode[]
            {
                V.Motion(key: "leaf", name: "leaf", className: "w-[20px] h-[20px] bg-[addr:variant-base]",
                    transition: new StyleTransitionConfig
                    {
                        DurationSec = 0.2f, EnterFromClass = "bg-[addr:variant-lit]", EnterToClass = "opacity-100",
                    }),
            }));
            var entering = Shown(Leaf);

            // Act — the class swap, then the completion.
            for (var i = 0; i < 2; i++)
            {
                UseFrameFakeClockHost.Ms += 1000;
                EditorPanelTestHelpers.DriveSchedulerOnce(Leaf.panel);
            }

            // Assert
            Assert.That(entering + " " + Shown(Leaf), Is.EqualTo("lit base"));
        }

        [TestCase("hover:bg-linear-to-r", "hover:bg-conic")]
        [TestCase("dark:bg-conic", "dark:bg-[addr:a]")]
        public void Given_TwoBackgroundImagesBehindOneVariant_When_Ordered_Then_TheOneTailwindEmitsLastIsLater(
            string earlier, string later)
        {
            // Act
            var forward = StyleRuleOrder.OrdinalsOf(new[] { earlier, later });
            var reversed = StyleRuleOrder.OrdinalsOf(new[] { later, earlier });

            // Assert
            Assert.That(string.Join(",", forward) + "|" + string.Join(",", reversed), Is.EqualTo("0,1|1,0"));
        }
    }
}
