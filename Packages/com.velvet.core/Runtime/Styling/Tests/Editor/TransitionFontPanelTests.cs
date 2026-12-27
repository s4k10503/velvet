using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using Velvet.Editor;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins CSS's transition of a font on what Velvet renders: a family or a style changes at once unless
    /// transition-discrete applies, and a weight changes face where the interpolated weight starts matching the other.
    /// </summary>
    internal sealed class TransitionFontPanelTests : PanelTestBase
    {
        private const string All = "transition-all duration-1000 ease-linear ";

        private const string Rules =
            ".app-bold { -unity-font-style: bold; } .app-italic { -unity-font-style: italic; }";

        private readonly List<FontAsset> _assets = new();
        private FontAsset _sans;
        private FontAsset _sansBold;
        private FontAsset _serif;
        private FontAsset _serifBold;
        private FontAsset _mono;
        private FontAsset _triNormal;
        private FontAsset _triThin;
        private FontAsset _triBlack;
        private readonly object _lineBox = new();
        private readonly List<FontAsset> _copies = new();
        private StyleSheet _sheet;
        private double _now;

        protected override void LoadStyleSheets()
        {
            VelvetFonts.Clear();
            _sans = NewAsset();
            _sansBold = NewAsset();
            _serif = NewAsset();
            _serifBold = NewAsset();
            _mono = NewAsset();
            _triNormal = NewAsset();
            _triThin = NewAsset();
            _triBlack = NewAsset();
            Register("sans", (VelvetFontWeight.Normal, _sans), (VelvetFontWeight.Bold, _sansBold));
            Register("serif", (VelvetFontWeight.Normal, _serif), (VelvetFontWeight.Bold, _serifBold));
            Register("mono", (VelvetFontWeight.Normal, _mono));
            Register("tri", (VelvetFontWeight.Thin, _triThin), (VelvetFontWeight.Normal, _triNormal),
                (VelvetFontWeight.Black, _triBlack));
            VelvetStyleUtilities.AttachTo(_window.rootVisualElement);
            _sheet = ScriptableObject.CreateInstance<StyleSheet>();
            var impl = Activator.CreateInstance(StockStyleSheetImport.Impl!, true)!;
            try
            {
                StockStyleSheetImport.Import!.Invoke(impl, new object[] { _sheet, Rules });
            }
            catch (TargetInvocationException)
            {
                // As TransitionDiscretePanelTests.AttachSheet takes the sheet.
            }
            _window.rootVisualElement.styleSheets.Add(_sheet);
        }

        public override void TearDown()
        {
            try
            {
                base.TearDown();
            }
            finally
            {
                VelvetFonts.Clear();
                foreach (var copy in _copies)
                {
                    LineBoxFont.Release(_lineBox, copy);
                }
                _copies.Clear();
                if (_sheet != null)
                {
                    UnityEngine.Object.DestroyImmediate(_sheet);
                }
                foreach (var asset in _assets)
                {
                    UnityEngine.Object.DestroyImmediate(asset);
                }
                _assets.Clear();
            }
        }

        private FontAsset NewAsset()
        {
            var asset = FontAsset.CreateFontAsset(Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
            _assets.Add(asset);
            return asset;
        }

        private static void Register(string family, params (VelvetFontWeight Weight, FontAsset Asset)[] faces)
            => VelvetFonts.Register(new VelvetFontFamily(family, Array.ConvertAll(faces,
                face => new VelvetFontWeightEntry { weight = face.Weight, upright = face.Asset })));

        private static VNode Leaf(string classNames, string childClassNames = "") =>
            V.Div(name: "leaf", className: classNames,
                children: new VNode[] { V.Div(name: "child", className: childClassNames) });

        private VisualElement Mounted(string classNames, string childClassNames = "")
        {
            _mounted = V.Mount(_window.rootVisualElement, Leaf(classNames, childClassNames));
            var element = _window.rootVisualElement.Q<VisualElement>("leaf");
            _now = 100.0;
            EditorPanelTestHelpers.SetPanelTimeFunction(element.panel, () => _now);
            ForcePanelUpdate(element.panel);
            EditorPanelTestHelpers.DriveAnimationsOnce(element.panel);
            return element;
        }

        // The element mounted with one class list and rendered with another, seconds into what that starts.
        private VisualElement RenderedOver(string from, string to, double seconds)
        {
            var element = Mounted(All + from);
            _mounted.Render(Leaf(All + to));
            RunFor(element, seconds);
            return element;
        }

        private void RunFor(VisualElement element, double seconds)
        {
            ForcePanelUpdate(element.panel);
            _now += seconds;
            EditorPanelTestHelpers.DriveAnimationsOnce(element.panel);
            ForcePanelUpdate(element.panel);
        }

        private StyleFontDefinition LineBoxCopy(FontAsset source)
        {
            var copy = LineBoxFont.Acquire(_lineBox, source, 24f, 16f);
            _copies.Add(copy);
            return new StyleFontDefinition(FontDefinition.FromSDFFont(copy));
        }

        private static FontAsset Face(VisualElement element) => element.resolvedStyle.unityFontDefinition.fontAsset;

        private static FontStyle Styled(VisualElement element) => element.resolvedStyle.unityFontStyleAndWeight;

        [Test]
        public void Given_AnElementTransitioningAll_When_ItsFamilyChanges_Then_TheNewFaceShowsInTheFirstFrame()
        {
            // Arrange
            // Act
            var element = RenderedOver("font-sans", "font-serif", 0.1);

            // Assert
            Assert.That(Face(element), Is.SameAs(_serif));
        }

        [Test]
        public void Given_AnElementTransitioningAll_When_ItsFamilyChanges_Then_NoTransitionOfTheDefinitionRuns()
        {
            // Arrange
            // Act
            var element = RenderedOver("font-sans", "font-serif", 0.1);

            // Assert
            var id = EngineMember.StylePropertyNameId.ResolveProperty()!
                .GetValue(new StylePropertyName("-unity-font-definition"));
            Assert.That(EngineMember.HasRunningStyleAnimation.ResolveMethod()!.Invoke(element, new[] { id }),
                Is.EqualTo(false));
        }

        [Test]
        public void Given_AContainerTransitioningAll_When_ItsFamilyChanges_Then_ItsChildShowsTheNewFaceInTheFirstFrame()
        {
            // Arrange
            // Act
            var element = RenderedOver("font-sans", "font-serif", 0.1);

            // Assert
            Assert.That(Face(element.Q<VisualElement>("child")), Is.SameAs(_serif));
        }

        [Test]
        public void Given_AnElementARefTimes_When_ARenderFirstChangesItsFamily_Then_TheStylePassAfterItShowsTheNewFace()
        {
            // Arrange — the ref's duration is no write of Velvet's, so nothing marks the element.
            VNode Timed(string classNames) => V.Div(name: "leaf", className: classNames, refCallback: element =>
            {
                element.style.transitionDuration = new List<TimeValue> { new(1f, TimeUnit.Second) };
                return null;
            });
            _mounted = V.Mount(_window.rootVisualElement, Timed("font-sans"));
            var element = _window.rootVisualElement.Q<VisualElement>("leaf");
            ForcePanelUpdate(element.panel);
            EditorPanelTestHelpers.DriveAnimationsOnce(element.panel);
            _mounted.Render(Timed("font-serif"));

            // Act
            ForcePanelUpdate(element.panel);

            // Assert
            Assert.That(Face(element), Is.SameAs(_serif));
        }

        [Test]
        public void Given_AnElementTransitioningAll_When_ItsFamilyIsWrittenInline_Then_TheWriteShowsTheNewFace()
        {
            // Arrange
            var element = Mounted(All + "font-sans");

            // Act
            element.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_serif));

            // Assert
            Assert.That(Face(element), Is.SameAs(_serif));
        }

        // GREEN_ON_BASE(characterization): the base decides an inline font write at its run event.
        // Returning true from StyleFontTransition.Plan.Lands reddens this case.
        [Test]
        public void Given_AFamilyOfTwoFaces_When_ItsBoldFaceIsWrittenInline_Then_TheRegularFaceShowsShortOfAThird()
        {
            // Arrange
            var element = Mounted(All + "font-sans");
            element.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_sansBold));

            // Act
            RunFor(element, 0.2);

            // Assert
            Assert.That(Face(element), Is.SameAs(_sans));
        }

        // GREEN_ON_BASE(characterization): transition-discrete leaves the family to switch at half, as before.
        [Test]
        public void Given_TransitionDiscrete_When_TheFamilyChanges_Then_TheOldFaceShowsAQuarterIn()
        {
            // Arrange
            // Act
            var element = RenderedOver("transition-discrete font-sans", "transition-discrete font-serif", 0.25);

            // Assert
            Assert.That(Face(element), Is.SameAs(_sans));
        }

        [Test]
        public void Given_AFamilyOfTwoFaces_When_NormalBecomesBold_Then_TheBoldFaceShowsPastAThird()
        {
            // Arrange — 400 to 700 passes 500 a third of the way.
            // Act
            var element = RenderedOver("font-sans font-normal", "font-sans font-bold", 0.4);

            // Assert
            Assert.That(Face(element), Is.SameAs(_sansBold));
        }

        [Test]
        public void Given_AFamilyOfTwoFaces_When_BoldBecomesNormal_Then_TheBoldFaceStillShowsShortOfTwoThirds()
        {
            // Arrange
            // Act
            var element = RenderedOver("font-sans font-bold", "font-sans font-normal", 0.6);

            // Assert
            Assert.That(Face(element), Is.SameAs(_sansBold));
        }

        [Test]
        public void Given_TransitionDiscrete_When_NormalBecomesBold_Then_TheBoldFaceShowsPastAThird()
        {
            // Arrange
            // Act
            var element = RenderedOver("transition-discrete font-sans font-normal",
                "transition-discrete font-sans font-bold", 0.4);

            // Assert
            Assert.That(Face(element), Is.SameAs(_sansBold));
        }

        [Test]
        public void Given_AFamilyOfOneFace_When_NormalBecomesBold_Then_ItIsNotEmboldenedShortOfSixHundred()
        {
            // Arrange — 400 to 700 reaches 600 two thirds of the way.
            // Act
            var element = RenderedOver("font-mono font-normal", "font-mono font-bold", 0.55);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Normal));
        }

        [Test]
        public void Given_AFamilyOfOneFace_When_NormalBecomesSemibold_Then_ItIsNotEmboldenedBeforeItsEnd()
        {
            // Arrange
            // Act
            var element = RenderedOver("font-mono font-normal", "font-mono font-semibold", 0.9);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Normal));
        }

        [Test]
        public void Given_ASemiboldThatReplacedABlack_When_TheClassIsRemoved_Then_ItIsNotEmboldenedOnTheWayDown()
        {
            // Arrange — the two show one emboldened face, and the transition back starts at the later one's 600.
            var element = Mounted(All + "font-black");
            _mounted.Render(Leaf(All + "font-semibold"));
            RunFor(element, 0.1);
            _mounted.Render(Leaf(All));

            // Act
            RunFor(element, 0.1);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Normal));
        }

        [Test]
        public void Given_AFamilyOfThreeFaces_When_ThinBecomesBlack_Then_TheMiddleFaceShowsHalfWay()
        {
            // Arrange
            // Act
            var element = RenderedOver("font-tri font-thin", "font-tri font-black", 0.5);

            // Assert
            Assert.That(Face(element), Is.SameAs(_triNormal));
        }

        [Test]
        public void Given_AnElementTransitioningAll_When_FamilyAndWeightChange_Then_TheNewFamilysRegularShowsFirst()
        {
            // Arrange
            // Act
            var element = RenderedOver("font-sans font-normal", "font-serif font-bold", 0.1);

            // Assert
            Assert.That(Face(element), Is.SameAs(_serif));
        }

        [Test]
        public void Given_ABoldingFourFifthsIn_When_ItIsReversed_Then_ItIsNormalOnceTheWeightReachedFallsUnderSixHundred()
        {
            // Arrange — the reversal starts at 640 and runs 0.8s, passing 600 a sixth of the way; from 700, a third.
            var element = RenderedOver("font-mono font-normal", "font-mono font-bold", 0.8);
            _mounted.Render(Leaf(All + "font-mono font-normal"));

            // Act
            RunFor(element, 0.2);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Normal));
        }

        [Test]
        public void Given_AStylesheetsBoldAfterAClassBlackWasReplaced_When_ItApplies_Then_ItIsNotEmboldenedEarly()
        {
            // Arrange — 400 to the stylesheet's 700 reaches 600 two thirds of the way; to the black's 900, two fifths.
            var element = RenderedOver("font-mono font-black", "font-mono font-normal", 2.0);
            element.AddToClassList("app-bold");

            // Act
            RunFor(element, 0.55);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Normal));
        }

        [Test]
        public void Given_TwoLineBoxCopies_When_TheWeightPassesAFaceBetweenThem_Then_ThatFaceIsCopiedToo()
        {
            // Arrange
            var element = Mounted(All);
            element.style.unityFontDefinition = LineBoxCopy(_triThin);
            RunFor(element, 2.0);
            element.style.unityFontDefinition = LineBoxCopy(_triBlack);

            // Act
            RunFor(element, 0.5);

            // Assert
            Assert.That(LineBoxFont.SourceOf(Face(element)), Is.SameAs(_triNormal));
        }

        // GREEN_ON_BASE(characterization): a family run started under transition-discrete already goes on when the class is taken off.
        [Test]
        public void Given_ADiscreteFamilyRunAndALaterItalic_When_TransitionDiscreteIsTakenOff_Then_TheFamilyRunGoesOn()
        {
            // Arrange
            var element = RenderedOver("transition-discrete font-sans", "transition-discrete font-serif", 0.1);
            element.AddToClassList("app-italic");
            RunFor(element, 0.1);
            _mounted.Render(Leaf(All + "font-serif"));

            // Act
            RunFor(element, 0.1);

            // Assert
            Assert.That(Face(element), Is.SameAs(_sans));
        }

        [Test]
        public void Given_ABoldingHalfWay_When_SemiboldReplacesBold_Then_PastTheFirstEndItIsStillNotEmboldened()
        {
            // Arrange — both end emboldened; from the 550 reached, a new second to 600 passes it only at its end.
            var element = RenderedOver("font-mono font-normal", "font-mono font-bold", 0.5);
            _mounted.Render(Leaf(All + "font-mono font-semibold"));

            // Act
            RunFor(element, 0.7);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Normal));
        }

        [Test]
        public void Given_ABoldToMediumRun_When_TheClassIsRemoved_Then_ItHeadsForNormalFromTheWeightReached()
        {
            // Arrange — from the 660 reached, 400 passes 600 at 0.23 of a new second; 500 would at 0.5 of the old one.
            var element = RenderedOver("font-bold", "font-medium", 0.2);
            _mounted.Render(Leaf(All));

            // Act
            RunFor(element, 0.28);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Normal));
        }

        [Test]
        public void Given_AChildsOwnBoldingOfAnInheritedFont_When_SemiboldReplacesBold_Then_TheChildFollows()
        {
            // Arrange — the parent transitions nothing, so the one run under way is the child's.
            var element = Mounted("font-mono font-normal", All);
            var child = element.Q<VisualElement>("child");
            _mounted.Render(Leaf("font-mono font-bold", All));
            RunFor(element, 0.5);
            _mounted.Render(Leaf("font-mono font-semibold", All));

            // Act
            RunFor(element, 0.7);

            // Assert
            Assert.That(Styled(child), Is.EqualTo(FontStyle.Normal));
        }

        // GREEN_ON_BASE(characterization): the reversal of a run is already shortened.
        [Test]
        public void Given_ABlackeningMostOfTheWay_When_TheClassIsRemoved_Then_TheReversalIsShortened()
        {
            // Arrange — from the 800 reached, 0.8 of a second back to 400 passes 600 at 0.4; a whole second at 0.5.
            var element = RenderedOver("", "font-black", 0.8);
            _mounted.Render(Leaf(All));

            // Act
            RunFor(element, 0.45);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Normal));
        }

        // GREEN_ON_BASE(characterization): a waiting family switch already keeps its time when only the weight is replaced.
        [Test]
        public void Given_ADiscreteFamilyChangeWaiting_When_OnlyTheWeightIsReplaced_Then_TheFamilyFlipsWhenItWouldHave()
        {
            // Arrange — the family waits for half of the first second, 0.1 after the weight is replaced.
            var element = RenderedOver("transition-discrete font-sans font-normal",
                "transition-discrete font-mono font-bold", 0.4);
            _mounted.Render(Leaf(All + "transition-discrete font-mono font-semibold"));

            // Act
            RunFor(element, 0.2);

            // Assert
            Assert.That(Face(element), Is.SameAs(_mono));
        }

        [Test]
        public void Given_ABoldToMediumRun_When_TheClassGoesAsTheDurationShortens_Then_TheNewDurationTimesIt()
        {
            // Arrange — from the 660 reached, 0.06 of 0.2 seconds toward 400 is 582; of a whole second, 644.
            var element = RenderedOver("font-bold", "font-medium", 0.2);
            _mounted.Render(Leaf("transition-all duration-200 ease-linear"));

            // Act
            RunFor(element, 0.06);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Normal));
        }

        [Test]
        public void Given_AStylesheetsBoldOnAFamilyWithABoldFace_When_ItApplies_Then_ItIsNotEmboldenedShortOfSixHundred()
        {
            // Arrange — the engine emboldens the regular face, which font matching would not have chosen.
            var element = Mounted(All + "font-sans");
            element.AddToClassList("app-bold");

            // Act
            RunFor(element, 0.55);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Normal));
        }

        [Test]
        public void Given_AnElementTransitioningAll_When_AStylesheetsItalicApplies_Then_ItShowsInTheFirstFrame()
        {
            // Arrange
            var element = Mounted(All + "font-sans");
            element.AddToClassList("app-italic");

            // Act
            RunFor(element, 0.1);

            // Assert
            Assert.That(Styled(element), Is.EqualTo(FontStyle.Italic));
        }
    }
}
