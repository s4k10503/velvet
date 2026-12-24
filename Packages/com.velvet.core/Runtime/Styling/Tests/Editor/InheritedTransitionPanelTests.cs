using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.Editor;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins CSS's transition of a property an element inherits while its ancestor transitions it: the element runs its
    /// own from the ancestor's style change, to the value the ancestor transitions to, and once that is over shows what
    /// the ancestor shows. The changes are from black to white, so a colour's red channel is how far along it is.
    /// </summary>
    internal sealed class InheritedTransitionPanelTests : PanelTestBase
    {
        private const string Second = "transition-all duration-1000 ease-linear";
        private const string Fifth = "transition-all duration-[200ms] ease-linear";
        private const string TwoSeconds = "transition-all duration-[2000ms] ease-linear";

        private const string Rules =
            ".app-black { color: rgb(0, 0, 0); } .app-white { color: rgb(255, 255, 255); }"
            + " .app-own { color: rgb(255, 0, 0); } .app-delay-half { transition-delay: 0.5s; }"
            + " .app-timed { transition-property: all; transition-duration: 400ms; transition-timing-function: linear; }"
            + " .app-timed-second { transition-property: all; transition-duration: 1s;"
            + " transition-timing-function: linear; }"
            + " .app-from { font-size: 10px; letter-spacing: 0px; word-spacing: 0px; -unity-paragraph-spacing: 0px;"
            + " -unity-text-outline-color: rgb(0, 0, 0); -unity-text-outline-width: 0px;"
            + " -unity-font-style: normal; text-shadow: 0px 0px 0px rgb(0, 0, 0); }"
            + " .app-to { font-size: 30px; letter-spacing: 20px; word-spacing: 20px; -unity-paragraph-spacing: 20px;"
            + " -unity-text-outline-color: rgb(255, 255, 255); -unity-text-outline-width: 20px;"
            + " -unity-font-style: bold; text-shadow: 0px 0px 20px rgb(0, 0, 0); }";

        private StyleSheet _sheet;
        private StyleSheet _attribute;
        private double _now;

        protected override void LoadStyleSheets()
        {
            VelvetStyleUtilities.AttachTo(_window.rootVisualElement);
            _sheet = Sheet(Rules);
            _attribute = Sheet("VisualElement { color: rgb(255, 0, 0); }");
            _window.rootVisualElement.styleSheets.Add(_sheet);
        }

        private static StyleSheet Sheet(string rules)
        {
            var sheet = ScriptableObject.CreateInstance<StyleSheet>();
            var impl = Activator.CreateInstance(StockStyleSheetImport.Impl!, true)!;
            try
            {
                StockStyleSheetImport.Import!.Invoke(impl, new object[] { sheet, rules });
            }
            catch (TargetInvocationException)
            {
                // As TransitionDiscretePanelTests.AttachSheet takes the sheet.
            }
            return sheet;
        }

        public override void TearDown()
        {
            if (_sheet != null)
            {
                UnityEngine.Object.DestroyImmediate(_sheet);
                _sheet = null;
            }
            if (_attribute != null)
            {
                UnityEngine.Object.DestroyImmediate(_attribute);
                _attribute = null;
            }
            base.TearDown();
        }

        // A parent given parentClasses holding one child given childClasses, styled on a clock this fixture moves.
        private VisualElement MountedPair(string parentClasses, string childClasses, out VisualElement parent)
        {
            _mounted = V.Mount(_window.rootVisualElement, V.Div(name: "leaf", className: parentClasses,
                children: new VNode[] { V.Div(name: "child", className: childClasses) }));
            parent = Attached(_window.rootVisualElement.Q<VisualElement>("leaf"));
            return parent.Q<VisualElement>("child");
        }

        private VisualElement Attached(VisualElement element)
        {
            _now = 100.0;
            EditorPanelTestHelpers.SetPanelTimeFunction(element.panel, () => _now);
            ForcePanelUpdate(element.panel);
            EditorPanelTestHelpers.DriveAnimationsOnce(element.panel);
            return element;
        }

        // The style pass that starts what a change asks for, then an animation update and a style pass each tenth of a
        // second.
        private void Advance(VisualElement element, int tenths)
        {
            ForcePanelUpdate(element.panel);
            for (var i = 0; i < tenths; i++)
            {
                _now += 0.1;
                EditorPanelTestHelpers.DriveAnimationsOnce(element.panel);
                ForcePanelUpdate(element.panel);
            }
        }

        private static void Swap(VisualElement element, string from, string to)
        {
            element.RemoveFromClassList(from);
            element.AddToClassList(to);
        }

        private float RedAfter(string parentClasses, string childClasses, int tenths)
        {
            var child = MountedPair(parentClasses + " app-black", childClasses, out var parent);
            Swap(parent, "app-black", "app-white");
            Advance(parent, tenths);
            return child.resolvedStyle.color.r;
        }

        // GREEN_ON_BASE(characterization): the change the other cases read through is one the parent makes on the base.
        [Test]
        public void Given_AParentTransitioningItsColour_When_HalfASecondHasPassed_Then_ItIsHalfWay()
        {
            // Arrange
            MountedPair(Second + " app-black", Second, out var parent);
            Swap(parent, "app-black", "app-white");

            // Act
            Advance(parent, 5);

            // Assert
            Assert.That(parent.resolvedStyle.color.r, Is.EqualTo(0.5f).Within(0.02f));
        }

        [Test]
        public void Given_AChildTimedAsItsParent_When_TheParentTurnsWhite_Then_HalfASecondInTheChildIsHalfWay()
        {
            // Act
            var red = RedAfter(Second, Second, 5);

            // Assert
            Assert.That(red, Is.EqualTo(0.5f).Within(0.02f));
        }

        [Test]
        public void Given_AChildTimedAsItsParent_When_ASecondHasPassed_Then_TheChildIsWhite()
        {
            // Act
            var red = RedAfter(Second, Second, 10);

            // Assert
            Assert.That(red, Is.EqualTo(1f).Within(0.02f));
        }

        [Test]
        public void Given_AChildQuickerThanItsParent_When_HalfItsDurationHasPassed_Then_TheChildIsHalfWay()
        {
            // Act
            var red = RedAfter(Second, Fifth, 1);

            // Assert
            Assert.That(red, Is.EqualTo(0.5f).Within(0.02f));
        }

        [Test]
        public void Given_AChildQuickerThanItsParent_When_ItsRunIsOverAndTheParentsIsNot_Then_TheChildShowsTheParents()
        {
            // Act
            var red = RedAfter(Second, Fifth, 6);

            // Assert
            Assert.That(red, Is.EqualTo(0.6f).Within(0.02f));
        }

        [Test]
        public void Given_AChildSlowerThanItsParent_When_HalfASecondHasPassed_Then_TheChildIsAQuarterOfTheWay()
        {
            // Act
            var red = RedAfter(Second, TwoSeconds, 5);

            // Assert
            Assert.That(red, Is.EqualTo(0.25f).Within(0.02f));
        }

        [Test]
        public void Given_AChildSlowerThanItsParent_When_TheParentsRunIsOver_Then_TheChildRunsOnItsOwn()
        {
            // Act
            var red = RedAfter(Second, TwoSeconds, 15);

            // Assert
            Assert.That(red, Is.EqualTo(0.75f).Within(0.02f));
        }

        [Test]
        public void Given_ADelayedParent_When_AChildWithNoDelayIsThreeTenthsIn_Then_TheChildIsThreeTenthsOfTheWay()
        {
            // Act — three tenths, inside the parent's delay.
            var red = RedAfter(Second + " app-delay-half", Second, 3);

            // Assert
            Assert.That(red, Is.EqualTo(0.3f).Within(0.02f));
        }

        [Test]
        public void Given_ADelayedChild_When_ItsDelayAndThreeTenthsOfItsRunHavePassed_Then_TheChildIsThreeTenthsOfTheWay()
        {
            // Act
            var red = RedAfter(Second, Second + " app-delay-half", 8);

            // Assert
            Assert.That(red, Is.EqualTo(0.3f).Within(0.02f));
        }

        [Test]
        public void Given_AChildSlowerThanItsParent_When_TheParentTurnsBackHalfWay_Then_TheChildReversesItsOwnRun()
        {
            // Arrange — the child is two fifths of the way when the parent turns back, so CSS's reversal of its two
            // seconds lasts four fifths of one.
            var child = MountedPair(Second + " app-black", TwoSeconds, out var parent);
            Swap(parent, "app-black", "app-white");
            Advance(parent, 8);
            Swap(parent, "app-white", "app-black");

            // Act
            Advance(parent, 6);

            // Assert — six of the reversal's eight tenths from two fifths back to black.
            Assert.That(child.resolvedStyle.color.r, Is.EqualTo(0.1f).Within(0.02f));
        }

        [Test]
        public void Given_AGrandchildUnderAChildWithNoTransition_When_HalfItsDurationHasPassed_Then_ItIsHalfWay()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Div(name: "leaf", className: Second + " app-black",
                children: new VNode[]
                {
                    V.Div(children: new VNode[] { V.Div(name: "bottom", className: Fifth) }),
                }));
            var top = Attached(_window.rootVisualElement.Q<VisualElement>("leaf"));
            var bottom = top.Q<VisualElement>("bottom");
            Swap(top, "app-black", "app-white");

            // Act
            Advance(top, 1);

            // Assert
            Assert.That(bottom.resolvedStyle.color.r, Is.EqualTo(0.5f).Within(0.02f));
        }

        // GREEN_ON_BASE(characterization): a child declaring the property inherits nothing on the base either. Leaving
        // the RulesDeclare test out of StyleInheritedTransition.Next reddens it.
        [Test]
        public void Given_AChildDeclaringItsOwnColour_When_TheParentTurnsWhite_Then_TheChildKeepsItsOwn()
        {
            // Arrange
            var child = MountedPair(Second + " app-black", Fifth + " app-own", out var parent);
            Swap(parent, "app-black", "app-white");

            // Act — half way through the run the child would start if it inherited.
            Advance(parent, 1);

            // Assert
            Assert.That(child.resolvedStyle.color, Is.EqualTo(new Color(1f, 0f, 0f, 1f)));
        }

        // GREEN_ON_BASE(characterization): the base writes no inline value. Leaving out
        // StyleInheritedTransition.Release's clear reddens it.
        [Test]
        public void Given_AChildSlowerThanItsParent_When_ItsRunIsOver_Then_ItHoldsNoInlineColour()
        {
            // Arrange
            var child = MountedPair(Second + " app-black", TwoSeconds, out var parent);
            Swap(parent, "app-black", "app-white");
            Advance(parent, 15);

            // Act — past the child's end, and an update more for its end event.
            Advance(parent, 7);

            // Assert
            Assert.That(child.style.color.keyword, Is.EqualTo(StyleKeyword.Null));
        }

        [Test]
        public void Given_ADelayedParentFadingIn_When_AChildWithNoDelayIsInsideTheParentsDelay_Then_TheChildIsVisible()
        {
            // Arrange
            var child = MountedPair("invisible app-delay-half " + Second, Second, out var parent);
            Swap(parent, "invisible", "visible");

            // Act
            Advance(parent, 3);

            // Assert
            Assert.That(child.resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
        }

        private float SpacingAfterTheParentDropsIt(string childClasses, int tenths)
        {
            var child = MountedPair(Second + " app-to", childClasses, out var parent);
            parent.RemoveFromClassList("app-to");
            Advance(parent, tenths);
            return child.resolvedStyle.letterSpacing;
        }

        [Test]
        public void Given_AParentGoingBackToTheInitialSpacing_When_HalfTheChildsDurationHasPassed_Then_TheChildIsHalfWay()
        {
            // Act
            var spacing = SpacingAfterTheParentDropsIt(Fifth, 1);

            // Assert
            Assert.That(spacing, Is.EqualTo(10f).Within(0.02f));
        }

        [Test]
        public void Given_AChildSlowerThanAParentGoingBackToTheInitialSpacing_When_TheParentsRunIsOver_Then_ItRunsOn()
        {
            // Act
            var spacing = SpacingAfterTheParentDropsIt(TwoSeconds, 15);

            // Assert — three quarters of the way from 20 to the initial 0.
            Assert.That(spacing, Is.EqualTo(5f).Within(0.02f));
        }

        [Test]
        public void Given_AChildTimedByAStylesheetAlone_When_HalfItsDurationHasPassed_Then_ItIsHalfWay()
        {
            // Act
            var red = RedAfter(Second, "app-timed", 2);

            // Assert
            Assert.That(red, Is.EqualTo(0.5f).Within(0.02f));
        }

        [Test]
        public void Given_AParentAndChildTimedByAStylesheetAlone_When_HalfTheChildsDurationHasPassed_Then_ItIsHalfWay()
        {
            // Act
            var red = RedAfter("app-timed-second", "app-timed", 2);

            // Assert
            Assert.That(red, Is.EqualTo(0.5f).Within(0.02f));
        }

        // GREEN_ON_BASE(characterization): the base dates a visibility run back to the parent's change. Leaving out
        // StyleTransitionBehavior.OnRun's call of StyleInheritedTransition.Reach reddens it.
        [Test]
        public void Given_AChildTimedByAStylesheetAlone_When_ASecondHasPassedSinceItsParentHid_Then_ItIsHidden()
        {
            // Arrange
            var child = MountedPair(Second, "app-timed-second", out var parent);
            parent.AddToClassList("invisible");

            // Act
            Advance(parent, 11);

            // Assert
            Assert.That(child.resolvedStyle.visibility, Is.EqualTo(Visibility.Hidden));
        }

        // GREEN_ON_BASE(characterization): the base never takes a class's write off. Leaving the ClassHolds test out of
        // StyleInheritedTransition.Release reddens it.
        [Test]
        public void Given_AClassWritingTheValueTheRunHolds_When_TheRunIsOver_Then_TheClasssColourStays()
        {
            // Arrange
            var child = MountedPair(Second + " app-black", Second, out var parent);
            Swap(parent, "app-black", "app-white");
            Advance(parent, 5);
            StyleArbitraryValueResolver.Apply(child, new ArbitraryStyle(ArbitraryProperty.TextColor, Color.white));

            // Act
            Advance(parent, 7);

            // Assert
            Assert.That(child.style.color.keyword, Is.EqualTo(StyleKeyword.Undefined));
        }

        // GREEN_ON_BASE(characterization): the base never takes a class's write off. Leaving out
        // StyleFontResolver.ApplyResolved's ClassWrote of the font style reddens it.
        [Test]
        public void Given_AFontClassWritingTheWeightTheRunHolds_When_TheRunIsOver_Then_TheClasssBoldStays()
        {
            // Arrange
            var child = MountedPair(Second + " app-from", Second, out var parent);
            Swap(parent, "app-from", "app-to");
            Advance(parent, 5);
            StyleFontResolver.ApplyResolved(child, new FontIntent(null, false, VelvetFontWeight.Bold,
                true, false, false), inherited: null, foreign: true);

            // Act
            Advance(parent, 7);

            // Assert
            Assert.That(child.style.unityFontStyleAndWeight.keyword, Is.EqualTo(StyleKeyword.Undefined));
        }

        // GREEN_ON_BASE(characterization): the base never writes over a class's value. Leaving the ClassHolds test out of
        // StyleInheritedTransition.Next reddens it.
        [Test]
        public void Given_AClassWritingTheValueTheRunHolds_When_TheParentTurnsBack_Then_TheClasssColourStays()
        {
            // Arrange
            var child = MountedPair(Second + " app-black", Second, out var parent);
            Swap(parent, "app-black", "app-white");
            Advance(parent, 5);
            StyleArbitraryValueResolver.Apply(child, new ArbitraryStyle(ArbitraryProperty.TextColor, Color.white));
            Swap(parent, "app-white", "app-black");

            // Act
            Advance(parent, 12);

            // Assert
            Assert.That(child.style.color.value.r, Is.EqualTo(1f).Within(0.02f));
        }

        // Gives the element a declaration as a UXML style attribute does: in the rule below its inline values.
        private void DeclareAsAttribute(VisualElement element)
        {
            var rules = (Array)EngineMember.StyleSheetRules.ResolveProperty()!.GetValue(_attribute);
            EngineMember.ElementSetInlineRule.ResolveMethod()!.Invoke(element,
                new[] { (object)_attribute, rules.GetValue(0) });
        }

        // GREEN_ON_BASE(characterization): the base writes no value over the attribute's. Returning null from
        // StyleInheritedTransition.InlineRuleDeclares reddens it.
        [Test]
        public void Given_AChildWhoseStyleAttributeDeclaresTheColour_When_TheParentTurnsWhite_Then_TheChildKeepsItsOwn()
        {
            // Arrange
            var child = MountedPair(Second + " app-black", Second, out var parent);
            DeclareAsAttribute(child);
            Swap(parent, "app-black", "app-white");

            // Act
            Advance(parent, 5);

            // Assert
            Assert.That(child.resolvedStyle.color, Is.EqualTo(new Color(1f, 0f, 0f, 1f)));
        }

        // GREEN_ON_BASE(characterization): the base writes no value over the attribute's. Returning null from
        // StyleInheritedTransition.InlineRuleDeclares reddens it.
        [Test]
        public void Given_AStyleAttributeBetweenTheTwo_When_TheParentTurnsWhite_Then_TheGrandchildShowsTheAttributes()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Div(name: "leaf", className: Second + " app-black",
                children: new VNode[]
                {
                    V.Div(name: "child", children: new VNode[] { V.Div(name: "grandchild", className: Second) }),
                }));
            var parent = Attached(_window.rootVisualElement.Q<VisualElement>("leaf"));
            var between = parent.Q<VisualElement>("child");
            DeclareAsAttribute(between);
            // SetInlineRule restyles its own element alone: the class restyles the grandchild too, whose run toward the
            // attribute's colour is over before the parent's starts.
            between.AddToClassList("app-restyle");
            Advance(parent, 12);
            Swap(parent, "app-black", "app-white");

            // Act
            Advance(parent, 5);

            // Assert
            Assert.That(parent.Q<VisualElement>("grandchild").resolvedStyle.color, Is.EqualTo(new Color(1f, 0f, 0f, 1f)));
        }

        private static readonly TestCaseData[] LengthAndColourLonghands =
        {
            Longhand("font-size", style => style.fontSize, 20f),
            Longhand("letter-spacing", style => style.letterSpacing, 10f),
            Longhand("word-spacing", style => style.wordSpacing, 10f),
            Longhand("-unity-paragraph-spacing", style => style.unityParagraphSpacing, 10f),
            Longhand("-unity-text-outline-color", style => style.unityTextOutlineColor.r, 0.5f),
            Longhand("-unity-text-outline-width", style => style.unityTextOutlineWidth, 10f),
        };

        private static TestCaseData Longhand(string name, Func<IResolvedStyle, float> read, float halfway)
            => new TestCaseData(read, halfway).SetName(
                $"Given_AChildQuickerThanItsParent_When_HalfItsDurationHasPassed_Then_ItIsHalfWay({name})");

        [TestCaseSource(nameof(LengthAndColourLonghands))]
        public void Given_AChildQuickerThanItsParent_When_HalfItsDurationHasPassed_Then_ItIsHalfWay(
            Func<IResolvedStyle, float> read, float halfway)
        {
            // Arrange
            var child = MountedPair(Second + " app-from", Fifth, out var parent);
            Swap(parent, "app-from", "app-to");

            // Act
            Advance(parent, 1);

            // Assert
            Assert.That(read(child.resolvedStyle), Is.EqualTo(halfway).Within(0.02f));
        }

        [Test]
        public void Given_AChildQuickerThanItsParent_When_TheParentTurnsBold_Then_TheChildIsBoldBeforeItsParent()
        {
            // Arrange — the face is emboldened from a weight of 600, two thirds of the way, which a tenth of a second
            // takes the child past and leaves the parent short of.
            var child = MountedPair(Second + " app-from", "transition-all duration-[130ms] ease-linear", out var parent);
            Swap(parent, "app-from", "app-to");

            // Act
            Advance(parent, 1);

            // Assert
            Assert.That(child.resolvedStyle.unityFontStyleAndWeight, Is.EqualTo(FontStyle.Bold));
        }

        [Test]
        public void Given_AChildQuickerThanItsParent_When_HalfItsDurationHasPassed_Then_ItsTextShadowIsHalfWay()
        {
            // Arrange
            var child = MountedPair(Second + " app-from", Fifth, out var parent);
            Swap(parent, "app-from", "app-to");

            // Act
            Advance(parent, 1);

            // Assert
            var shadow = (TextShadow)EngineMember.ComputedStyleTextShadow.ResolveProperty()!
                .GetValue(StyleCascade.Computed(child));
            Assert.That(shadow.blurRadius, Is.EqualTo(10f).Within(0.02f));
        }
    }
}
