using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies where the surface utilities written on a field control land: on the box the control draws its
    /// value in, as they do on an <c>&lt;input&gt;</c> or a <c>&lt;select&gt;</c>, with every other utility left on
    /// the outer control. <see cref="StyleInputBoxSurface"/> rewrites the class list and redirects the payloads a
    /// condition on the control decides; <see cref="StyleChildVariantManipulator"/> applies the rewritten ones.
    /// </summary>
    [TestFixture]
    internal sealed class InputBoxSurfaceTests
    {
        private const string Scoped = "[&>.unity-base-field__input]:";

        private static VisualElement Box(VisualElement field)
            => field.Q<VisualElement>(className: StyleChildVariantClass.InputBoxClass);

        private static string Joined(string[] classNames) => string.Join("|", classNames);

        // StyleAnimationClassUtils.ClipStays names the utilities that imply the box's clip; the bundled table is what
        // decides which those are.
        [Test]
        public void Given_TheBundledUtilities_When_TheOnesImplyingTheBoxClipAreCollected_Then_TheyAreTheOnesAPlayKeepsTheClipFor()
        {
            // Arrange
            var table = (System.Collections.IDictionary)typeof(StyleUtilityProperties)
                .GetField("ByClassName", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .GetValue(null);
            // Empty where the list is missing, which the bundled table's implying utilities never match.
            var named = typeof(StyleAnimationClassUtils)
                .GetField("s_clipping", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                ?.GetValue(null) as string[] ?? Array.Empty<string>();

            // Act
            var implying = new List<string>();
            foreach (string cls in table.Keys)
            {
                if (StyleInputBoxSurface.ImpliesBoxClip(cls)) implying.Add(cls);
            }
            implying.Sort(StringComparer.Ordinal);
            var sorted = new List<string>(named);
            sorted.Sort(StringComparer.Ordinal);

            // Assert
            Assert.That(string.Join("|", sorted), Is.EqualTo(string.Join("|", implying)));
        }

        #region Routing

        [TestCase("bg-red-500")]
        [TestCase("bg-[#ff0000]")]
        [TestCase("bg-gradient-to-r")]
        [TestCase("bg-linear-to-r")]
        [TestCase("from-blue-500")]
        [TestCase("border")]
        [TestCase("border-2")]
        [TestCase("border-slate-600")]
        [TestCase("border-t-[3px]")]
        [TestCase("border-solid")]
        [TestCase("border-dashed")]
        [TestCase("border-dotted")]
        [TestCase("rounded")]
        [TestCase("rounded-lg")]
        [TestCase("rounded-t-lg")]
        [TestCase("p-4")]
        [TestCase("px-2")]
        [TestCase("py-2")]
        [TestCase("pt-1")]
        [TestCase("pr-1")]
        [TestCase("pb-1")]
        [TestCase("pl-1")]
        [TestCase("ps-3")]
        [TestCase("pe-3")]
        [TestCase("pbs-3")]
        [TestCase("pbe-3")]
        [TestCase("shadow-lg")]
        [TestCase("inset-shadow-sm")]
        [TestCase("ring-2")]
        [TestCase("outline-2")]
        [TestCase("hover:bg-red-500")]
        [TestCase("focus:border-blue-500")]
        [TestCase("dark:md:p-2")]
        [TestCase("group-hover:bg-red-500")]
        [TestCase("peer-checked:bg-red-500")]
        [TestCase("bg-red-500!")]
        public void Given_ASurfaceUtilityOnATextField_When_TheNodeIsBuilt_Then_ItIsScopedToTheInputBox(string token)
        {
            // Act
            var classNames = V.TextField(className: token).ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(Scoped + token));
        }

        [TestCase("slice-[12]")]
        [TestCase("slice-t-[3]")]
        [TestCase("slice-scale-[2]")]
        [TestCase("slice-tiled")]
        [TestCase("hover:slice-[4]")]
        public void Given_ANineSliceUtilityOnATextField_When_TheNodeIsBuilt_Then_ItIsScopedToTheInputBox(string token)
        {
            // Act
            var classNames = V.TextField(className: token).ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(Scoped + token));
        }

        [TestCase("blur-sm")]
        [TestCase("-hue-rotate-15")]
        [TestCase("hover:grayscale")]
        [TestCase("filter-[glow:2]")]
        public void Given_AFilterUtilityOnATextField_When_TheNodeIsBuilt_Then_ItIsScopedToTheInputBox(string token)
        {
            // Act
            var classNames = V.TextField(className: token).ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(Scoped + token));
        }

        [TestCase("opacity-50")]
        [TestCase("text-red-500")]
        [TestCase("text-[#ff0000]")]
        [TestCase("translate-x-4")]
        [TestCase("rotate-45")]
        [TestCase("scale-105")]
        [TestCase("origin-center")]
        [TestCase("skew-x-6")]
        [TestCase("animate-spin")]
        [TestCase("animate-hue")]
        [TestCase("hover:opacity-50")]
        [TestCase("font-bold")]
        [TestCase("font-mono")]
        [TestCase("italic")]
        [TestCase("text-sm")]
        [TestCase("text-[14px]")]
        [TestCase("text-center")]
        [TestCase("tracking-wide")]
        [TestCase("uppercase")]
        [TestCase("underline")]
        [TestCase("truncate")]
        public void Given_AColourOpacityOrTransformUtilityOnATextField_When_TheNodeIsBuilt_Then_ItIsScopedToTheInputBox(
            string token)
        {
            // Act
            var classNames = V.TextField(className: token).ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(Scoped + token));
        }

        [TestCase("transition-all")]
        [TestCase("transition-filter")]
        [TestCase("duration-300")]
        [TestCase("ease-out")]
        [TestCase("hover:duration-300")]
        public void Given_ATransitionUtilityOnATextField_When_TheNodeIsBuilt_Then_TheControlKeepsItAndTheInputBoxTakesIt(
            string token)
        {
            // Act
            var classNames = V.TextField(className: token).ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(token + "|" + Scoped + token));
        }

        [TestCase("transition-discrete")]
        [TestCase("transition-normal")]
        [TestCase("md:transition-discrete")]
        public void Given_ATransitionBehaviourOnATextField_When_TheNodeIsBuilt_Then_TheControlKeepsItAndTheInputBoxTakesIt(
            string token)
        {
            // Act
            var classNames = V.TextField(className: token).ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(token + "|" + Scoped + token));
        }

        [Test]
        public void Given_ATextFieldBuiltTwiceWithTheSameClasses_When_ItsClassesAreRouted_Then_BothBuildsShareOneArray()
        {
            // Arrange
            const string classes = "bg-red-500 w-64 rounded-[7px]";
            var first = V.TextField(className: classes).ClassNames;

            // Act
            var second = V.TextField(className: classes).ClassNames;

            // Assert
            Assert.That(second, Is.SameAs(first));
        }

        [Test]
        public void Given_SurfaceAndLayoutUtilities_When_TheNodeIsBuilt_Then_OnlyTheSurfaceOnesAreScoped()
        {
            // Act
            var classNames = V.TextField(className: "w-64 bg-red-500 mt-2 rounded-lg").ClassNames;

            // Assert
            Assert.That(Joined(classNames),
                Is.EqualTo("w-64|" + Scoped + "bg-red-500|mt-2|" + Scoped + "rounded-lg"));
        }

        // GREEN_ON_BASE(characterization): the base leaves every one of these on the outer control, the height too.
        // They are the utilities that are not surface ones, and the conditions the control itself decides, which
        // StyleInputBoxSurface.DestinationFor redirects while the payload is applied and Route never rewrites.
        [TestCase("w-64")]
        [TestCase("h-10")]
        [TestCase("mt-2")]
        [TestCase("flex")]
        [TestCase("first:bg-red-500")]
        [TestCase("has-[:checked]:bg-red-500")]
        [TestCase("data-[state=open]:bg-red-500")]
        [TestCase("supports-[display:flex]:bg-red-500")]
        [TestCase("[&>*]:bg-red-500")]
        public void Given_ATokenThatIsNotRewritten_When_TheNodeIsBuilt_Then_ItStaysOnTheOuterControl(string token)
        {
            // Act
            var classNames = V.TextField(className: token).ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(token));
        }

        [Test]
        public void Given_ASurfaceUtilityOnAnIntegerField_When_TheNodeIsBuilt_Then_ItIsScopedToTheInputBox()
        {
            // Act
            var classNames = V.IntegerField(className: "bg-red-500").ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(Scoped + "bg-red-500"));
        }

        [Test]
        public void Given_ASurfaceUtilityOnADropdownField_When_TheNodeIsBuilt_Then_ItIsScopedToTheBox()
        {
            // Act
            var classNames = V.DropdownField(className: "bg-red-500").ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(Scoped + "bg-red-500"));
        }

        [Test]
        public void Given_ASurfaceUtilityOnACustomTextInputField_When_TheNodeIsBuilt_Then_ItIsScopedToTheInputBox()
        {
            // Act
            var classNames = V.Custom<FloatField>(className: "bg-red-500").ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(Scoped + "bg-red-500"));
        }

        [Test]
        public void Given_ASurfaceUtilityOnACustomPopupField_When_TheNodeIsBuilt_Then_ItIsScopedToTheBox()
        {
            // Act
            var classNames = V.Custom<PopupField<string>>(className: "bg-red-500").ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo(Scoped + "bg-red-500"));
        }

        // GREEN_ON_BASE(characterization): the base routes nothing for a control that is not a field; the case
        // pins that the rewrite belongs to the field controls alone.
        [Test]
        public void Given_ASurfaceUtilityOnACustomNonFieldControl_When_TheNodeIsBuilt_Then_ItIsNotScoped()
        {
            // Act
            var classNames = V.Custom<Foldout>(className: "bg-red-500").ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo("bg-red-500"));
        }

        // GREEN_ON_BASE(characterization): the base routes nothing on a Div; the case pins that the rewrite
        // belongs to the field factories alone.
        [Test]
        public void Given_ASurfaceUtilityOnADiv_When_TheNodeIsBuilt_Then_ItIsNotScoped()
        {
            // Act
            var classNames = V.Div(className: "bg-red-500").ClassNames;

            // Assert
            Assert.That(Joined(classNames), Is.EqualTo("bg-red-500"));
        }

        // Names a member the base does not have, so no base run answers it; setting the literal in
        // `StyleChildVariantClass.InputBoxClass` to another name is what reddens it.
        [Test]
        public void Given_TheInputBoxScope_When_ComparedWithTheEnginesInputClass_Then_TheyAgree()
        {
            // Assert
            Assert.That(StyleChildVariantClass.InputBoxClass, Is.EqualTo(BaseField<string>.inputUssClassName));
        }

        #endregion

        #region Parse

        [Test]
        public void Given_AnInputBoxScopedToken_When_Parsed_Then_ThePayloadAndTheScopeAreReported()
        {
            // Act
            var ok = StyleChildVariantClass.TryParse(Scoped + "hover:bg-red-500", out var payload,
                out var inputBoxOnly);

            // Assert
            Assert.That((ok, payload, inputBoxOnly), Is.EqualTo((true, "hover:bg-red-500", true)));
        }

        [Test]
        public void Given_AnAllChildrenToken_When_Parsed_Then_TheScopeIsNotTheInputBox()
        {
            // Act
            StyleChildVariantClass.TryParse("[&>*]:bg-red-500", out _, out var inputBoxOnly);

            // Assert
            Assert.That(inputBoxOnly, Is.False);
        }

        [Test]
        public void Given_AnInputBoxScopeNestedInAChildVariant_When_Parsed_Then_Declines()
        {
            // Act — a child is never the container the inner scope would walk.
            var ok = StyleChildVariantClass.TryParse("[&>*]:" + Scoped + "bg-red-500", out _);

            // Assert
            Assert.That(ok, Is.False);
        }

        #endregion

        #region Reconciled

        [Test]
        public void Given_ABackgroundClassOnATextField_When_Reconciled_Then_OnlyTheInputBoxTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "bg-red-500") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(
                (Box(scope.Root[0]).ClassListContains("bg-red-500"), scope.Root[0].ClassListContains("bg-red-500")),
                Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_AnArbitraryBackgroundOnATextField_When_Reconciled_Then_OnlyTheInputBoxIsPainted()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "bg-[#ff0000]") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(
                (Box(scope.Root[0]).style.backgroundColor.value, scope.Root[0].style.backgroundColor.keyword),
                Is.EqualTo((Color.red, StyleKeyword.Null)));
        }

        [Test]
        public void Given_ABackgroundOnALabelledTextField_When_Reconciled_Then_TheLabelIsLeftAlone()
        {
            // Arrange — the all-children form reaches the label as well; a field's own surface utility is the
            // box's alone.
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "bg-red-500", label: "Name") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);
            var field = (TextField)scope.Root[0];

            // Assert
            Assert.That(
                (Box(field).ClassListContains("bg-red-500"), field.labelElement.ClassListContains("bg-red-500")),
                Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_ABackgroundOnAnIntegerField_When_Reconciled_Then_OnlyTheInputBoxTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.IntegerField(className: "bg-red-500") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(
                (Box(scope.Root[0]).ClassListContains("bg-red-500"), scope.Root[0].ClassListContains("bg-red-500")),
                Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_ABackgroundOnADropdownField_When_Reconciled_Then_OnlyTheBoxTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[]
            {
                V.DropdownField(className: "bg-red-500", choices: new List<string> { "a", "b" }, value: "a"),
            };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(
                (Box(scope.Root[0]).ClassListContains("bg-red-500"), scope.Root[0].ClassListContains("bg-red-500")),
                Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_ABackgroundOnACustomFloatField_When_Reconciled_Then_OnlyTheInputBoxTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.Custom<FloatField>(className: "bg-red-500") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(
                (Box(scope.Root[0]).ClassListContains("bg-red-500"), scope.Root[0].ClassListContains("bg-red-500")),
                Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_ABackgroundDroppedOnARerender_When_Reconciled_Then_TheInputBoxGivesItUp()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var first = new VNode[] { V.TextField(className: "bg-red-500") };
            var second = new VNode[] { V.TextField(className: "w-64") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), first);
            var had = Box(scope.Root[0]).ClassListContains("bg-red-500");

            // Act
            scope.Reconciler.Reconcile(scope.Root, first, second);

            // Assert
            Assert.That((had, Box(scope.Root[0]).ClassListContains("bg-red-500")), Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_ABackgroundSwappedOnARerender_When_Reconciled_Then_TheInputBoxHoldsTheNewOneAlone()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var first = new VNode[] { V.TextField(className: "bg-red-500") };
            var second = new VNode[] { V.TextField(className: "bg-blue-500") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), first);

            // Act
            scope.Reconciler.Reconcile(scope.Root, first, second);
            var box = Box(scope.Root[0]);

            // Assert
            Assert.That((box.ClassListContains("bg-red-500"), box.ClassListContains("bg-blue-500")),
                Is.EqualTo((false, true)));
        }

        [Test]
        public void Given_AHoverBackgroundOnATextField_When_ThePointerEntersTheBox_Then_OnlyTheBoxTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "hover:bg-red-500") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);
            var box = Box(scope.Root[0]);
            var before = box.ClassListContains("bg-red-500");

            // Act
            using (var over = PointerOverEvent.GetPooled())
            {
                box.SimulateEvent(over);
            }

            // Assert
            Assert.That((before, box.ClassListContains("bg-red-500"), scope.Root[0].ClassListContains("bg-red-500")),
                Is.EqualTo((false, true, false)));
        }

        [Test]
        public void Given_AWhileHoverSurfaceClassOnATextField_When_ThePointerEntersTheBox_Then_OnlyTheBoxTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(whileHoverClass: "bg-red-500") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);
            var box = Box(scope.Root[0]);

            // Act
            using (var over = PointerOverEvent.GetPooled())
            {
                box.SimulateEvent(over);
            }

            // Assert
            Assert.That((box.ClassListContains("bg-red-500"), scope.Root[0].ClassListContains("bg-red-500")),
                Is.EqualTo((true, false)));
        }

        // GREEN_ON_BASE(characterization): the base puts every while-hover class on the control. The case pins
        // that a class that is not a surface utility keeps going there.
        [Test]
        public void Given_AWhileHoverLayoutClassOnATextField_When_ThePointerEntersTheField_Then_OnlyTheFieldTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(whileHoverClass: "w-64") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Act
            using (var over = PointerOverEvent.GetPooled())
            {
                scope.Root[0].SimulateEvent(over);
            }

            // Assert
            Assert.That((scope.Root[0].ClassListContains("w-64"), Box(scope.Root[0]).ClassListContains("w-64")),
                Is.EqualTo((true, false)));
        }

        // The conditions below are the control's: the first field is the first child, the second is not.
        [Test]
        public void Given_AFirstChildBackgroundOnTextFields_When_Reconciled_Then_OnlyTheFirstFieldsBoxTakesIt()
        {
            // Arrange — the fields sit in a container: a first: rule is evaluated by its parent's post-children
            // pass, which the reconciler's root does not run.
            using var scope = new ReconcilerScope();
            var tree = new VNode[]
            {
                V.Div(children: new VNode?[]
                {
                    V.TextField(className: "first:bg-red-500"),
                    V.TextField(className: "first:bg-red-500"),
                }),
            };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            var fields = scope.Root[0];
            Assert.That(
                (Box(fields[0]).ClassListContains("bg-red-500"), Box(fields[1]).ClassListContains("bg-red-500"),
                    fields[0].ClassListContains("bg-red-500")),
                Is.EqualTo((true, false, false)));
        }

        [Test]
        public void Given_ADataBackgroundOnATextField_When_TheFieldCarriesTheAttribute_Then_TheInputBoxTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[]
            {
                V.TextField(className: "data-[state=open]:bg-red-500",
                    data: new Dictionary<string, string> { ["state"] = "open" }),
            };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(
                (Box(scope.Root[0]).ClassListContains("bg-red-500"), scope.Root[0].ClassListContains("bg-red-500")),
                Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_AContainerPayloadForEveryChild_When_ItLandsOnATextField_Then_OnlyTheInputBoxTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.Div("[&>*]:bg-red-500", V.TextField()) };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);
            var field = scope.Root[0][0];

            // Assert
            Assert.That((Box(field).ClassListContains("bg-red-500"), field.ClassListContains("bg-red-500")),
                Is.EqualTo((true, false)));
        }

        // Whether the control's box, or the text in it, holds a background or a class of the payloads below.
        private static bool HoldsPayload(VisualElement field)
        {
            var box = Box(field);
            var text = box.Q<TextElement>();
            return box.style.backgroundColor.keyword != StyleKeyword.Null || box.ClassListContains("bg-red-500")
                || text.ClassListContains("text-ellipsis") || text.ClassListContains("overflow-hidden");
        }

        [TestCase("data-[state=open]:bg-[#ff0000]", false)]
        [TestCase("aria-[busy=true]:bg-[#ff0000]", false)]
        [TestCase("first:bg-[#ff0000]", false)]
        [TestCase("has-[.unity-text-element]:bg-[#ff0000]", false)]
        [TestCase("supports-[display:flex]:bg-[#ff0000]", false)]
        [TestCase("data-[state=open]:bg-red-500", false)]
        [TestCase("data-[state=open]:text-ellipsis", false)]
        [TestCase("data-[state=open]:bg-[#ff0000]", true)]
        public void Given_APayloadTheControlDecides_When_TheFieldIsUnmountedWithItOn_Then_ItsInputBoxLetsGoOfIt(
            string className, bool dropdown)
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var data = new Dictionary<string, string> { ["state"] = "open" };
            var aria = new Dictionary<string, string> { ["busy"] = "true" };
            var tree = new VNode[]
            {
                V.Div(children: new VNode[]
                {
                    dropdown ? V.DropdownField(className: className, data: data, aria: aria)
                        : V.TextField(className: className, data: data, aria: aria),
                }),
            };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);
            var field = scope.Root[0][0];
            var mounted = HoldsPayload(field);

            // Act
            scope.Reconciler.Reconcile(scope.Root, tree, new VNode[] { V.Div() });

            // Assert
            Assert.That(mounted + " " + HoldsPayload(field), Is.EqualTo("True False"));
        }

        #endregion

        #region Paint families

        [Test]
        public void Given_AShadowOnATextField_When_Reconciled_Then_TheShadowIsPaintedOnTheInputBox()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "shadow-lg") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);
            var shadows = scope.Reconciler.HostContext().Host.Paint.ShadowBindings;

            // Assert
            Assert.That((shadows.ContainsKey(Box(scope.Root[0])), shadows.ContainsKey(scope.Root[0])),
                Is.EqualTo((true, false)));
        }

        // GREEN_ON_BASE(characterization): the base paints a shadow a play shows on a text field on its input box.
        [Test]
        public void Given_ATextField_When_APlayShowsAShadowClassOnIt_Then_TheShadowIsPaintedOnTheInputBox()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), new VNode[] { V.TextField() });
            var field = scope.Root[0];

            // Act
            StyleAnimationClassUtils.AddClasses(field, new[] { "shadow-lg" }, StyleLayerPriority.Animation,
                scope.Reconciler.HostContext());

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.ShadowBindings.ContainsKey(Box(field)), Is.True);
        }

        [Test]
        public void Given_ARingOnATextField_When_Reconciled_Then_TheRingSitsBesideTheInputBox()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "ring-2") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);
            var field = scope.Root[0];
            var box = Box(field);

            // Assert
            Assert.That(
                (scope.Reconciler.HostContext().Host.Paint.RingBindings.TryGetValue(box, out var ring)
                    && ring.Overlay.parent == field && field.IndexOf(ring.Overlay) == field.IndexOf(box) + 1,
                    scope.Reconciler.HostContext().Host.Paint.RingBindings.ContainsKey(field)),
                Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_ADashedBorderOnATextField_When_Reconciled_Then_TheLineStyleBelongsToTheInputBox()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "border border-dashed") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);
            var borders = scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings;

            // Assert
            Assert.That((borders.ContainsKey(Box(scope.Root[0])), borders.ContainsKey(scope.Root[0])),
                Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_AShadowDroppedOnARerender_When_Reconciled_Then_TheInputBoxReleasesItsPainter()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var first = new VNode[] { V.TextField(className: "shadow-lg") };
            var second = new VNode[] { V.TextField(className: "w-64") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), first);
            var painted = scope.Reconciler.HostContext().Host.Paint.ShadowBindings.ContainsKey(Box(scope.Root[0]));

            // Act
            scope.Reconciler.Reconcile(scope.Root, first, second);

            // Assert
            Assert.That((painted, scope.Reconciler.HostContext().Host.Paint.ShadowBindings.Count), Is.EqualTo((true, 0)));
        }

        #endregion

        #region Filters

        private static string FilterTypes(VisualElement element)
        {
            var filter = element.style.filter.value;
            if (filter == null || filter.Count == 0)
            {
                return "none";
            }
            var types = new string[filter.Count];
            for (var i = 0; i < filter.Count; i++)
            {
                types[i] = filter[i].type.ToString();
            }
            return string.Join(" ", types);
        }

        [TestCase("blur-sm", "Blur")]
        [TestCase("drop-shadow-lg", "Custom")]
        public void Given_AFilterOnALabelledTextField_When_Reconciled_Then_TheInputBoxIsFiltered(string token, string expected)
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: token, label: "Name") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(FilterTypes(Box(scope.Root[0])), Is.EqualTo(expected));
        }

        [TestCase("blur-sm")]
        [TestCase("drop-shadow-lg")]
        public void Given_AFilterOnALabelledTextField_When_Reconciled_Then_TheControlIsNotFiltered(string token)
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: token, label: "Name") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(FilterTypes(scope.Root[0]), Is.EqualTo("none"));
        }

        [Test]
        public void Given_AShadowBesideAFilterOnATextField_When_Reconciled_Then_TheInputBoxsShadowReservesItsBounds()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "shadow-lg blur-sm") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.ShadowBindings[Box(scope.Root[0])].WantSpacer, Is.True);
        }

        [Test]
        public void Given_AShadowBesideAHoverFilterOnATextField_When_Reconciled_Then_TheInputBoxsShadowReservesItsBounds()
        {
            // Arrange — the filter is not applied, as an inactive variant's is not on any other element.
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "shadow-lg hover:blur-sm") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.ShadowBindings[Box(scope.Root[0])].WantSpacer, Is.True);
        }

        [Test]
        public void Given_AShadowedTextField_When_AHoverFilterIsAdded_Then_TheInputBoxsShadowReservesItsBounds()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var first = new VNode[] { V.TextField(className: "shadow-lg") };
            var second = new VNode[] { V.TextField(className: "shadow-lg hover:blur-sm") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), first);

            // Act
            scope.Reconciler.Reconcile(scope.Root, first, second);

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.ShadowBindings[Box(scope.Root[0])].WantSpacer, Is.True);
        }

        [Test]
        public void Given_AnimateHueOnATextField_When_Reconciled_Then_TheInputBoxRunsTheMotion()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "animate-hue") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.AnimationBindings.ContainsKey(Box(scope.Root[0])), Is.True);
        }

        [Test]
        public void Given_AnimateHueOnATextField_When_Reconciled_Then_TheControlRunsNoMotion()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "animate-hue") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.AnimationBindings.ContainsKey(scope.Root[0]), Is.False);
        }

        #endregion

        #region Label

        [TestCase("opacity-50")]
        [TestCase("text-red-500")]
        [TestCase("rotate-45")]
        [TestCase("font-bold")]
        [TestCase("text-sm")]
        [TestCase("text-center")]
        [TestCase("truncate")]
        public void Given_AUtilityOnALabelledTextField_When_Reconciled_Then_TheInputBoxTakesIt(string token)
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: token, label: "Name") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(Box(scope.Root[0]).ClassListContains(token), Is.True);
        }

        [TestCase("opacity-50")]
        [TestCase("text-red-500")]
        [TestCase("rotate-45")]
        [TestCase("font-bold")]
        [TestCase("text-sm")]
        [TestCase("text-center")]
        [TestCase("truncate")]
        public void Given_AUtilityOnALabelledTextField_When_Reconciled_Then_TheControlDoesNotTakeIt(string token)
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: token, label: "Name") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(scope.Root[0].ClassListContains(token), Is.False);
        }

        [Test]
        public void Given_TruncateOnATextField_When_Reconciled_Then_TheTextTheInputBoxDrawsTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "truncate") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(Box(scope.Root[0]).Q<TextElement>().ClassListContains("truncate"), Is.True);
        }

        [Test]
        public void Given_AFieldMotionRestingAtAPoseWithABackgroundClass_When_Reconciled_Then_ItsInputBoxTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var variants = new Dictionary<string, MotionVariant> { ["on"] = new MotionVariant("bg-red-500", null) };
            var tree = new VNode[] { V.Motion(elementType: typeof(TextField), variants: variants, animate: "on", enterOnMount: false, transition: StyleTransition.Fade) };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(Box(scope.Root[0]).ClassListContains("bg-red-500"), Is.True);
        }

        [TestCase("text-ellipsis")]
        [TestCase("text-clip")]
        public void Given_ATextOverflowUtilityOnATextField_When_Reconciled_Then_TheInputBoxClips(string token)
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: token) };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(Box(scope.Root[0]).ClassListContains("overflow-hidden"), Is.True);
        }

        [TestCase("text-ellipsis")]
        [TestCase("text-clip")]
        public void Given_ATextOverflowUtilityOnATextField_When_Reconciled_Then_TheTextTheInputBoxDrawsClips(string token)
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: token) };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(Box(scope.Root[0]).Q<TextElement>().ClassListContains("overflow-hidden"), Is.True);
        }

        // GREEN_ON_BASE(characterization): the base never clipped the text for an ellipsis, so it had no clip to give up.
        [Test]
        public void Given_AnEllipsisOnATextField_When_ItIsDropped_Then_TheTextGivesUpItsClip()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var first = new VNode[] { V.TextField(className: "text-ellipsis") };
            var second = new VNode[] { V.TextField(className: "w-64") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), first);
            var text = Box(scope.Root[0]).Q<TextElement>();

            // Act
            scope.Reconciler.Reconcile(scope.Root, first, second);

            // Assert
            Assert.That(text.ClassListContains("overflow-hidden"), Is.False);
        }

        // GREEN_ON_BASE(characterization): the base put no truncate on that text, so none is left to give up; the
        // case before this one holds that the box's text takes it.
        [Test]
        public void Given_ATruncatedTextField_When_TruncateIsDropped_Then_TheTextTheInputBoxDrawsGivesItUp()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var first = new VNode[] { V.TextField(className: "truncate") };
            var second = new VNode[] { V.TextField(className: "w-64") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), first);
            var text = Box(scope.Root[0]).Q<TextElement>();

            // Act
            scope.Reconciler.Reconcile(scope.Root, first, second);

            // Assert
            Assert.That(text.ClassListContains("truncate"), Is.False);
        }

        [Test]
        public void Given_ATransitionOnATextField_When_Reconciled_Then_TheInputBoxTakesIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "transition-all") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(Box(scope.Root[0]).ClassListContains("transition-all"), Is.True);
        }

        // GREEN_ON_BASE(characterization): the base put the transition utilities on the control alone.
        [Test]
        public void Given_ATransitionOnATextField_When_Reconciled_Then_TheControlKeepsIt()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "transition-all") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(scope.Root[0].ClassListContains("transition-all"), Is.True);
        }

        #endregion

        #region Teardown

        [Test]
        public void Given_AFilterTweenTheWriteHookBoundOnTheInputBox_When_TheFieldIsRemoved_Then_TheBindingIsReleased()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField() };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);
            var box = Box(scope.Root[0]);
            var bound = StyleFilterTransitionDriver.Bind(box);

            // Act
            scope.Reconciler.Reconcile(scope.Root, tree, Array.Empty<VNode>());

            // Assert — Bind hands back the binding still registered, or a fresh one once it is released.
            Assert.That(StyleFilterTransitionDriver.Bind(box), Is.Not.SameAs(bound));
        }

        [Test]
        public void Given_AnimateHueOnAnIntegerField_When_Reconciled_Then_TheInputBoxRunsTheMotion()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.IntegerField(className: "animate-hue") };

            // Act
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.AnimationBindings.ContainsKey(Box(scope.Root[0])), Is.True);
        }

        // GREEN_ON_BASE(characterization): the base bound no motion to the box, so none can outlive it there; the
        // case before this one holds that the box carries one now.
        [Test]
        public void Given_AnimateHueOnAnIntegerField_When_TheFieldIsRemoved_Then_NoMotionRemains()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.IntegerField(className: "animate-hue") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

            // Act
            scope.Reconciler.Reconcile(scope.Root, tree, Array.Empty<VNode>());

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.AnimationBindings.Count, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): the base sweeps the box's own stacked manipulators through the
        // descendant pass of an ordinary removal. The case pins that the routed ones go the same way.
        [Test]
        public void Given_AHoverBackgroundOnAPooledTextField_When_ItIsMountedAndRemovedRepeatedly_Then_NoStackedManipulatorRemains()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var field = new VNode[] { V.TextField(className: "hover:bg-red-500 focus:border-blue-500") };
            var none = Array.Empty<VNode>();

            // Act
            for (var round = 0; round < 3; round++)
            {
                scope.Reconciler.Reconcile(scope.Root, none, field);
                scope.Reconciler.Reconcile(scope.Root, field, none);
            }

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.StackedVariants.StackedVariantManipulators.Count, Is.EqualTo(0));
        }

        [Test]
        public void Given_ARolledBackTextFieldWithBoxPaintAndStates_When_ItsOrphanIsReturned_Then_TheBoxKeepsNoBinding()
        {
            // Arrange — the orphan path reclaims a TextField without walking its descendants by itself.
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.TextField(className: "shadow-lg hover:bg-red-500") };
            scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);
            var context = scope.Reconciler.HostContext();
            var held = (context.Host.Paint.ShadowBindings.Count, context.Host.StackedVariants.StackedVariantManipulators.Count);

            // Act
            var field = scope.Root[0];
            field.RemoveFromHierarchy();
            new FiberElementCleaner(context).ReturnRolledBackOrphan(field.AsInstance());

            // Assert
            Assert.That((held, context.Host.Paint.ShadowBindings.Count, context.Host.StackedVariants.StackedVariantManipulators.Count),
                Is.EqualTo(((1, 1), 0, 0)));
        }

        #endregion
    }
}
