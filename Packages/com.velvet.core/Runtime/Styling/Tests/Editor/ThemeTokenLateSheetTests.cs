using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what an element shows once a sheet that declares a theme variable is attached, edited or removed after
    /// it was mounted: what it shows when mounted with those sheets.
    /// </summary>
    internal sealed class ThemeTokenLateSheetTests : PanelTestBase
    {
        // Written from this file, since base_red_check.py carries a test's .cs to the merge base without a sheet beside it.
        private const string SheetPath = "Assets/VelvetThemeTokenLateSheet.uss";
        private const string Neutral = "--unread: 1px;";

        private static StateUpdater<string> s_setClass;

        [Component]
        private static VNode RenderSwitchable()
        {
            var (className, setClass) = Hooks.UseState("border-2 p-4");
            s_setClass = setClass;
            return V.Div(name: "leaf", className: className);
        }

        public override void TearDown()
        {
            s_setClass = default;
            s_setShown = default;
            VelvetTheme.IsDark = false;
            try
            {
                base.TearDown();
            }
            finally
            {
                AssetDatabase.DeleteAsset(SheetPath);
            }
        }

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        private static StyleSheet Sheet(string declarations)
        {
            File.WriteAllText(SheetPath, ":root {\n    " + declarations + "\n}\n");
            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath);
        }

        private void Attach(string declarations) => _window.rootVisualElement.styleSheets.Add(Sheet(declarations));

        // A class behind [&>*]: goes on a container, and what is read is its child.
        private VisualElement Mount(string className)
        {
            var leaf = V.Div(name: "leaf", className: className.StartsWith("[&>*]:") ? "" : className + " w-[100px] h-[100px]");
            _mounted = V.Mount(_window.rootVisualElement,
                V.Div(className: className.StartsWith("[&>*]:") ? className : "", children: new VNode?[] { leaf }));
            ForcePanelUpdate(_window.rootVisualElement.panel);
            return _window.rootVisualElement.Q<VisualElement>("leaf");
        }

        // Past the next poll of the sheets, and the frames that follow it.
        private void Settle()
        {
            var panel = _window.rootVisualElement.panel;
            ForcePanelUpdate(panel);
            System.Threading.Thread.Sleep(110);
            for (var i = 0; i < 3; i++)
            {
                EditorPanelTestHelpers.DriveSchedulerOnce(panel);
                ForcePanelUpdate(panel);
            }
        }

        private string Shown(VisualElement leaf, string property) => property switch
        {
            "gap" => _mounted.Root.Reconciler.HostContext().Host.Styling.GapManipulators.ContainsKey(leaf) ? "drawn" : "none",
            "background" => leaf.resolvedStyle.backgroundColor == Color.red ? "red" : "other",
            "ring" => RingOverlay.TryGet(leaf) == null ? "none" : "drawn",
            "shadow" => _mounted.Root.Reconciler.HostContext().Host.Paint.ShadowBindings.ContainsKey(leaf) ? "drawn" : "none",
            "border" => leaf.resolvedStyle.borderLeftWidth.ToString(),
            "padding" => leaf.resolvedStyle.paddingLeft.ToString(),
            "padding-top" => leaf.resolvedStyle.paddingTop.ToString(),
            "radius" => leaf.resolvedStyle.borderBottomLeftRadius.ToString(),
            "border-colour" => leaf.resolvedStyle.borderLeftColor == Color.red ? "red" : "other",
            "colour" => leaf.resolvedStyle.color == Color.red ? "red" : "inherited",
            _ => throw new ArgumentOutOfRangeException(nameof(property)),
        };

        [TestCase("ring-2", "ring", "--color-2: #ff0000;", "none")]
        [TestCase("shadow-md", "shadow", "--shadow-*: initial;", "none")]
        [TestCase("border-2", "border", "--color-2: #ff0000;", "0")]
        [TestCase("first:border-2", "border", "--color-2: #ff0000;", "0")]
        [TestCase("[&>*]:border-2", "border", "--color-2: #ff0000;", "0")]
        [TestCase("p-4", "padding", "--spacing: 3px;", "12")]
        [TestCase("[&>*]:p-4", "padding", "--spacing: 3px;", "12")]
        [TestCase("p-13 pt-2", "padding-top", "--spacing: 3px;", "6")]
        [TestCase("text-center", "colour", "--color-center: #ff0000;", "red")]
        [TestCase("rounded-t-lg", "radius", "--radius-t-lg: 20px;", "20")]
        public void Given_AMountedClass_When_ASheetDeclaringItsKeyIsAttached_Then_TheElementShowsTheKeysMeaning(
            string className, string property, string declaration, string expected)
        {
            // Arrange
            var leaf = Mount(className);
            Settle();

            // Act
            Attach(declaration);
            Settle();

            // Assert
            Assert.That(Shown(leaf, property), Is.EqualTo(expected));
        }

        [TestCase("ring-2", "ring", "--color-2: #ff0000;", "none")]
        [TestCase("shadow-md", "shadow", "--shadow-*: initial;", "none")]
        [TestCase("border-2", "border", "--color-2: #ff0000;", "0")]
        [TestCase("[&>*]:border-2", "border", "--color-2: #ff0000;", "0")]
        [TestCase("p-4", "padding", "--spacing: 3px;", "12")]
        [TestCase("[&>*]:p-4", "padding", "--spacing: 3px;", "12")]
        [TestCase("p-13 pt-2", "padding-top", "--spacing: 3px;", "6")]
        [TestCase("text-center", "colour", "--color-center: #ff0000;", "red")]
        [TestCase("rounded-t-lg", "radius", "--radius-t-lg: 20px;", "20")]
        public void Given_AMountedClass_When_ItsSheetIsEditedToDeclareItsKey_Then_TheElementShowsTheKeysMeaning(
            string className, string property, string declaration, string expected)
        {
            // Arrange
            Attach(Neutral);
            var leaf = Mount(className);
            Settle();

            // Act
            Sheet(declaration);
            Settle();

            // Assert
            Assert.That(Shown(leaf, property), Is.EqualTo(expected));
        }

        [TestCase("ring-2", "ring", "--color-2: #ff0000;", "none", "drawn")]
        [TestCase("shadow-md", "shadow", "--shadow-*: initial;", "none", "drawn")]
        [TestCase("border-2", "border", "--color-2: #ff0000;", "0", "2")]
        [TestCase("first:border-2", "border", "--color-2: #ff0000;", "0", "2")]
        [TestCase("[&>*]:border-2", "border", "--color-2: #ff0000;", "0", "2")]
        [TestCase("p-4", "padding", "--spacing: 3px;", "12", "16")]
        [TestCase("[&>*]:p-4", "padding", "--spacing: 3px;", "12", "16")]
        [TestCase("p-13 pt-2", "padding-top", "--spacing: 3px;", "6", "8")]
        [TestCase("text-center", "colour", "--color-center: #ff0000;", "red", "inherited")]
        [TestCase("rounded-t-lg", "radius", "--radius-t-lg: 20px;", "20", "0")]
        public void Given_AClassMountedWithItsKey_When_TheSheetIsRemoved_Then_TheElementShowsTheDefaultMeaning(
            string className, string property, string declaration, string with, string expected)
        {
            // Arrange
            Attach(declaration);
            var leaf = Mount(className);
            Settle();
            var before = Shown(leaf, property);

            // Act
            _window.rootVisualElement.styleSheets.Remove(AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath));
            Settle();

            // Assert
            Assert.That(before == with ? Shown(leaf, property) : "before: " + before, Is.EqualTo(expected));
        }

        [TestCase("ring-2", "ring", "--color-2: #ff0000;", "drawn")]
        [TestCase("shadow-md", "shadow", "--shadow-*: initial;", "drawn")]
        [TestCase("border-2", "border", "--color-2: #ff0000;", "2")]
        [TestCase("p-13 pt-2", "padding-top", "--spacing: 3px;", "8")]
        public void Given_AKeyAttachedAfterTheMount_When_ItsSheetIsRemovedAgain_Then_TheElementShowsTheDefaultMeaning(
            string className, string property, string declaration, string expected)
        {
            // Arrange
            var leaf = Mount(className);
            Settle();
            var mounted = Shown(leaf, property);
            Attach(declaration);
            Settle();
            var changed = Shown(leaf, property) != mounted;

            // Act
            _window.rootVisualElement.styleSheets.Remove(AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath));
            Settle();

            // Assert
            Assert.That(changed ? Shown(leaf, property) : "never followed the key", Is.EqualTo(expected));
        }

        [Test]
        public void Given_AMountedSpacingClass_When_ItsUnitIsEdited_Then_TheElementTakesTheNewStep()
        {
            // Arrange
            Attach("--spacing: 3px;");
            var leaf = Mount("p-13 pt-2");
            Settle();

            // Act
            Sheet("--spacing: 5px;");
            Settle();

            // Assert
            Assert.That(leaf.resolvedStyle.paddingTop, Is.EqualTo(10f));
        }

        [Test]
        public void Given_ASheetAttachedAfterTheMount_When_ARenderChangesTheClassListBeforeTheNextPoll_Then_TheClassesLeftReadTheKey()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Component(RenderSwitchable, key: "switchable"));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            ForcePanelUpdate(leaf.panel);
            Attach("--color-2: #ff0000;");

            // Act
            s_setClass.Invoke("border-2 p-6");
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            ForcePanelUpdate(leaf.panel);

            // Assert — the padding says the render reached the element.
            Assert.That(leaf.resolvedStyle.paddingLeft == 24f ? leaf.resolvedStyle.borderLeftWidth : float.NaN, Is.Zero);
        }

        [Test]
        public void Given_ASheetThePollHasFound_When_ARenderChangesTheClassListBeforeTheNextTick_Then_TheClassesLeftReadTheKey()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Component(RenderSwitchable, key: "switchable"));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            Settle();
            Attach("--color-2: #ff0000;");
            ForcePanelUpdate(leaf.panel);
            System.Threading.Thread.Sleep(110);
            EditorPanelTestHelpers.DriveSchedulerOnce(leaf.panel);

            // Act
            s_setClass.Invoke("border-2 p-6");
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Settle();

            // Assert — the padding says the render reached the element.
            Assert.That(leaf.resolvedStyle.paddingLeft == 24f ? leaf.resolvedStyle.borderLeftWidth : float.NaN, Is.Zero);
        }

        [Test]
        public void Given_ASheetARenderFoundBeforeItsStylesRan_When_TheyHaveRun_Then_TheElementShowsTheKeysValue()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Component(RenderSwitchable, key: "switchable"));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            Settle();
            Attach("--color-center: #ff0000;");
            s_setClass.Invoke("text-center p-6");
            _mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Act
            Settle();

            // Assert
            Assert.That(Shown(leaf, "colour"), Is.EqualTo("red"));
        }

        [Test]
        public void Given_AMountedColourClass_When_ItsKeyIsEditedToAnotherColour_Then_TheElementTakesIt()
        {
            // Arrange
            Attach("--color-center: #0000ff;");
            var leaf = Mount("text-center");
            Settle();

            // Act
            Sheet("--color-center: #ff0000;");
            Settle();

            // Assert
            Assert.That(Shown(leaf, "colour"), Is.EqualTo("red"));
        }

        // GREEN_ON_BASE(characterization): the base binds a class a new key makes, important or not, to a mounted element.
        [TestCase("bg-brandtest")]
        [TestCase("!bg-brandtest")]
        public void Given_AMountedClassNothingDefines_When_ASheetDeclaringItsKeyIsAttached_Then_TheElementShowsIt(string className)
        {
            // Arrange
            var leaf = Mount(className);
            Settle();

            // Act
            Attach("--color-brandtest: #ff0000;");
            Settle();

            // Assert
            Assert.That(Shown(leaf, "background"), Is.EqualTo("red"));
        }

        // What a mounted list of className shows of property once --spacing is declared; the padding says it reached the list.
        private string ShownByAListWithASpacingUnit(string className, string property)
        {
            _mounted = V.Mount(_window.rootVisualElement, V.VirtualList(new[] { "a", "b" }, item => item, 10f,
                item => V.Div(name: item), className: className, name: "leaf"));
            var list = _window.rootVisualElement.Q<ScrollView>();
            Settle();

            Attach("--spacing: 3px;");
            Settle();
            return list.resolvedStyle.paddingLeft == 12f ? Shown(list, property) : "not reached";
        }

        [Test]
        public void Given_AGapOnAVirtualList_When_ASheetDeclaringTheSpacingUnitIsAttached_Then_TheListsOwnChildrenTakeNone()
        {
            // Act
            var shown = ShownByAListWithASpacingUnit("p-4 gap-4", "gap");

            // Assert
            Assert.That(shown, Is.EqualTo("none"));
        }

        // GREEN_ON_BASE(characterization): the base binds a list's theme classes again and runs none of the passes its mount leaves out.
        [Test]
        public void Given_AShadowOnAVirtualList_When_ASheetDeclaringTheSpacingUnitIsAttached_Then_TheListStillDrawsNone()
        {
            // Act
            var shown = ShownByAListWithASpacingUnit("p-4 shadow-md", "shadow");

            // Assert
            Assert.That(shown, Is.EqualTo("none"));
        }

        [TestCase("", "focus:p-4", "leaf")]
        [TestCase("has-[:focus]:p-4", "", "parent")]
        [TestCase("[&>*]:focus:p-4", "", "leaf")]
        public void Given_AFocusedElementsVariant_When_ASheetGivesItsClassAnotherMeaning_Then_TheElementShowsThatMeaning(
            string parentClass, string className, string shownBy)
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Div(name: "parent", className: parentClass,
                children: new VNode?[] { V.Button(name: "leaf", className: className) }));
            _window.rootVisualElement.Q<Button>("leaf").Focus();
            Settle();
            var shown = _window.rootVisualElement.Q<VisualElement>(shownBy);
            var lit = Shown(shown, "padding");

            // Act
            Attach("--spacing: 3px;");
            Settle();

            // Assert
            Assert.That(lit == "16" ? Shown(shown, "padding") : "before: " + lit, Is.EqualTo("12"));
        }

        // GREEN_ON_BASE(characterization): a payload shown after the sheet came reads its key on the base too.
        [Test]
        public void Given_AFocusedElementsClassBehindAClosedVariant_When_ASheetGivesItAnotherMeaning_Then_OpeningTheVariantShowsIt()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Button(name: "leaf", className: "dark:focus:p-4"));
            var leaf = _window.rootVisualElement.Q<Button>("leaf");
            leaf.Focus();
            Settle();
            Attach("--spacing: 3px;");
            Settle();

            // Act
            VelvetTheme.IsDark = true;
            Settle();

            // Assert
            Assert.That(Shown(leaf, "padding"), Is.EqualTo("12"));
        }

        [Test]
        public void Given_AHoveredElementsClassBehindTwoVariants_When_ASheetMovesItsMeaningAndTheOuterOneReopens_Then_TheElementShowsIt()
        {
            // Arrange
            VelvetTheme.IsDark = true;
            _mounted = V.Mount(_window.rootVisualElement, V.Div(name: "leaf", className: "dark:md:hover:p-4"));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            Settle();
            using (var over = PointerOverEvent.GetPooled())
            {
                leaf.SimulateEvent(over);
            }
            Settle();
            var lit = Shown(leaf, "padding");
            Attach("--spacing: 3px;");
            Settle();

            // Act
            VelvetTheme.IsDark = false;
            Settle();
            VelvetTheme.IsDark = true;
            Settle();

            // Assert
            Assert.That(lit == "16" ? Shown(leaf, "padding") : "before: " + lit, Is.EqualTo("12"));
        }

        // An error the engine logs for a value read out of the sheet as it was fails the case.
        [Test]
        public void Given_ASheetEditedUnderAMountedClass_When_AnotherElementIsRenderedBeforeTheStylesRun_Then_TheClassTakesTheKeyWithoutAnError()
        {
            // Arrange
            Attach(Neutral);
            _mounted = V.Mount(_window.rootVisualElement, V.Div(children: new VNode?[]
            {
                V.Div(name: "still", className: "text-center"), V.Component(RenderSwitchable, key: "switchable"),
            }));
            Settle();
            Sheet("--color-center: #ff0000;");

            // Act
            s_setClass.Invoke("border-2 p-6");
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Settle();

            // Assert
            Assert.That(Shown(_window.rootVisualElement.Q<VisualElement>("still"), "colour"), Is.EqualTo("red"));
        }

        private Button MountGestures(string whileFocus = "", string whileHover = "", string whileTap = "")
        {
            _mounted = V.Mount(_window.rootVisualElement, V.Button(name: "leaf", className: "border-0",
                whileFocusClass: whileFocus, whileHoverClass: whileHover, whileTapClass: whileTap));
            Settle();
            return _window.rootVisualElement.Q<Button>("leaf");
        }

        private static void Light(VisualElement leaf, string gesture)
        {
            switch (gesture)
            {
                case "focus":
                    leaf.Focus();
                    break;
                case "hover":
                    using (var over = PointerOverEvent.GetPooled())
                    {
                        leaf.SimulateEvent(over);
                    }
                    break;
                default:
                    using (var down = PointerDownEvent.GetPooled())
                    {
                        leaf.SimulateEvent(down);
                    }
                    break;
            }
        }

        [TestCase("focus", "border", "0")]
        [TestCase("focus", "border-colour", "red")]
        [TestCase("hover", "border", "0")]
        [TestCase("tap", "border", "0")]
        public void Given_ALitGestureClass_When_ASheetGivesItAnotherMeaning_Then_TheElementShowsThatMeaning(
            string gesture, string property, string expected)
        {
            // Arrange
            var leaf = MountGestures(gesture == "focus" ? "border-2" : "", gesture == "hover" ? "border-2" : "",
                gesture == "tap" ? "border-2" : "");
            Light(leaf, gesture);
            Settle();
            var lit = Shown(leaf, "border");

            // Act
            Attach("--color-2: #ff0000;");
            Settle();

            // Assert
            Assert.That(lit == "2" ? Shown(leaf, property) : "before: " + lit, Is.EqualTo(expected));
        }

        // What a focused element shows of property once a sheet gave its border-2 the other meaning and it blurred.
        private string ShownAfterABlur(string property)
        {
            var leaf = MountGestures("border-2");
            leaf.Focus();
            Settle();
            var lit = Shown(leaf, "border");
            Attach("--color-2: #ff0000;");
            Settle();
            leaf.Blur();
            Settle();
            return lit == "2" ? Shown(leaf, property) : "before: " + lit;
        }

        [Test]
        public void Given_AFocusClassASheetTurnedToAColourWhileLit_When_TheElementBlurs_Then_NoWidthIsLeft()
        {
            // Act
            var shown = ShownAfterABlur("border");

            // Assert
            Assert.That(shown, Is.EqualTo("0"));
        }

        // GREEN_ON_BASE(characterization): the base never shows the colour, so it leaves none.
        [Test]
        public void Given_AFocusClassASheetTurnedToAColourWhileLit_When_TheElementBlurs_Then_NoColourIsLeft()
        {
            // Act
            var shown = ShownAfterABlur("border-colour");

            // Assert
            Assert.That(shown, Is.EqualTo("other"));
        }

        // A focused element whose border-2 read a key until its sheet was removed; null where it did not show the colour.
        private Button UnthemedWhileLit()
        {
            Attach("--color-2: #ff0000;");
            var leaf = MountGestures("border-2");
            leaf.Focus();
            Settle();
            var lit = Shown(leaf, "border-colour");
            _window.rootVisualElement.styleSheets.Remove(AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath));
            Settle();
            return lit == "red" ? leaf : null;
        }

        [Test]
        public void Given_ALitFocusClassReadingAKey_When_TheSheetIsRemoved_Then_TheElementShowsTheDefaultMeaning()
        {
            // Act
            var leaf = UnthemedWhileLit();

            // Assert
            Assert.That(leaf?.resolvedStyle.borderLeftWidth, Is.EqualTo(2f));
        }

        // GREEN_ON_BASE(characterization): the base takes the colour off with its sheet and never shows the width.
        [TestCase("border", "0")]
        [TestCase("border-colour", "other")]
        public void Given_AFocusClassWhoseSheetWasRemovedWhileLit_When_TheElementBlurs_Then_NothingOfItIsLeft(
            string property, string expected)
        {
            // Arrange
            var leaf = UnthemedWhileLit();

            // Act
            leaf?.Blur();
            Settle();

            // Assert
            Assert.That(leaf == null ? null : Shown(leaf, property), Is.EqualTo(expected));
        }

        [Test]
        public void Given_ALitHoverClassOnAFieldsInputBox_When_ASheetGivesItAnotherMeaning_Then_TheBoxShowsThatMeaning()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.TextField(name: "field", whileHoverClass: "p-4"));
            var box = _window.rootVisualElement.Q(className: "unity-base-field__input");
            Settle();
            Light(box, "hover");
            Settle();
            var lit = Shown(box, "padding");

            // Act
            Attach("--spacing: 3px;");
            Settle();

            // Assert
            Assert.That(lit == "16" ? Shown(box, "padding") : "before: " + lit, Is.EqualTo("12"));
        }

        // A sheet that takes a lit shadow's meaning away and gives the element's own classes one.
        private const string UnderAShadow = "--shadow-*: initial; --text-lg--line-height: 60px; "
            + "--animate-latetest: kf-latetest 2s linear infinite;";

        // GREEN_ON_BASE(characterization): the text takes the line height on the base too, which taking the shadow off must keep.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_ALitShadow_When_ASheetClearsItAndGivesTheElementsSizeALineHeight_Then_TheTextTakesTheLineHeight(bool blurs)
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Button(name: "leaf", className: "text-lg", text: "hi",
                whileFocusClass: "shadow-lg"));
            var leaf = _window.rootVisualElement.Q<Button>("leaf");
            leaf.Focus();
            Settle();
            var lit = Shown(leaf, "shadow");

            // Act
            Attach(UnderAShadow);
            Settle();
            if (blurs)
            {
                leaf.Blur();
                Settle();
            }

            // Assert
            Assert.That(lit == "drawn" ? RenderedTextProbe.Of(leaf) : "before: " + lit, Does.Contain("line-height=60px"));
        }

        // GREEN_ON_BASE(characterization): the gap stands on the base too, which moving the lit class must keep.
        [Test]
        public void Given_AnImportantGapBesideALitHoverClass_When_ASheetGivesThatClassAnotherMeaning_Then_TheGapStands()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Div(name: "leaf", className: "flex flex-row !gap-4 gap-2",
                whileHoverClass: "border-2", children: new VNode?[]
                {
                    V.Div(name: "first", className: "w-[10px] h-[10px]"), V.Div(name: "second", className: "w-[10px] h-[10px]"),
                }));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            Settle();
            Light(leaf, "hover");
            Settle();
            var lit = Shown(leaf, "border");

            // Act
            Attach("--color-2: #ff0000;");
            Settle();

            // Assert
            var gap = leaf.Q<VisualElement>("second").layout.xMin - leaf.Q<VisualElement>("first").layout.xMax;
            Assert.That(lit == "2" ? gap : float.NaN, Is.EqualTo(16f));
        }

        // Whether what light returns plays its animate-latetest once a sheet that clears the shadow it shows declares it;
        // null where it showed none.
        private bool? PlaysUnderAShadow(Func<VisualElement> light)
        {
            VelvetKeyframes.Register("kf-latetest", new[] { new KeyframeStop(0.5f) { RotateDeg = 10f } });
            try
            {
                var shown = light();
                var lit = Shown(shown, "shadow");
                Attach(UnderAShadow);
                Settle();
                return lit == "drawn" ? _mounted.Root.Reconciler.HostContext().Host.Paint.AnimationBindings.ContainsKey(shown) : null;
            }
            finally
            {
                VelvetKeyframes.Unregister("kf-latetest");
            }
        }

        [Test]
        public void Given_AShadowAFocusShows_When_ASheetClearsItAndDeclaresTheElementsAnimation_Then_TheElementPlaysIt()
        {
            // Act
            var plays = PlaysUnderAShadow(() =>
            {
                _mounted = V.Mount(_window.rootVisualElement, V.Button(name: "leaf", className: "animate-latetest",
                    whileFocusClass: "shadow-lg"));
                var leaf = _window.rootVisualElement.Q<Button>("leaf");
                leaf.Focus();
                Settle();
                return leaf;
            });

            // Assert
            Assert.That(plays, Is.EqualTo((bool?)true));
        }

        // GREEN_ON_BASE(characterization): the element plays it on the base too, which taking the shadow off must keep.
        [TestCase("dragging")]
        [TestCase("over")]
        [TestCase("active")]
        public void Given_AShadowADragShows_When_ASheetClearsItAndDeclaresTheElementsAnimation_Then_TheElementPlaysIt(string channel)
        {
            // Act
            var plays = PlaysUnderAShadow(() => DragOverTheSlot(channel, "shadow-lg", "animate-latetest"));

            // Assert
            Assert.That(plays, Is.EqualTo((bool?)true));
        }

        private static StateUpdater<bool> s_setShown;

        [Component]
        private static VNode RenderRemovable()
        {
            var (shown, setShown) = Hooks.UseState(true);
            s_setShown = setShown;
            return V.Div(children: new VNode?[]
            {
                shown ? V.Button(key: "leaf", name: "leaf", className: "border-0", whileFocusClass: "border-2") : null,
            });
        }

        // GREEN_ON_BASE(characterization): nothing is left on the base either, which moving the lit classes must keep.
        [Test]
        public void Given_AGestureLitWhileItsMeaningMoved_When_TheElementUnmountsAndOneIsMountedAgain_Then_NothingOfItIsLeft()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Component(RenderRemovable, key: "removable"));
            _window.rootVisualElement.Q<Button>("leaf").Focus();
            Settle();
            var lit = Shown(_window.rootVisualElement.Q<Button>("leaf"), "border");
            Attach("--color-2: #ff0000;");
            Settle();

            // Act
            s_setShown.Invoke(false);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Settle();
            s_setShown.Invoke(true);
            _mounted.GetSchedulerForTest().DrainImmediateForTest();
            Settle();

            // Assert
            var leaf = _window.rootVisualElement.Q<Button>("leaf");
            Assert.That(lit == "2" ? Shown(leaf, "border") + " " + Shown(leaf, "border-colour") : "before: " + lit,
                Is.EqualTo("0 other"));
        }

        private static VNode DragScene(string channel, string shows, string own) => V.DndContext(
            activation: new DragActivation(Distance: 4f), className: "w-[300px] h-[300px]", children: new VNode?[]
            {
                V.Draggable("item", key: "item", name: "dragging", whileDraggingClass: channel == "dragging" ? shows : null,
                    className: "absolute left-[0px] top-[0px] w-[50px] h-[50px] " + own),
                V.Droppable("slot", key: "slot", name: "slot", whileOverClass: channel == "over" ? shows : null,
                    whileDragActiveClass: channel == "active" ? shows : null,
                    className: "absolute left-[150px] top-[0px] w-[100px] h-[100px] " + own),
            });

        // The element channel shows on, while the drag is over the slot.
        private VisualElement DragOverTheSlot(string channel, string shows = "border-2", string own = "")
        {
            _mounted = V.Mount(_window.rootVisualElement, DragScene(channel, shows, own));
            Settle();
            var item = _window.rootVisualElement.Q<VisualElement>("dragging");
            item.SendPointerDownEvent(new Vector2(10, 10));
            item.SendPointerMoveEvent(new Vector2(20, 10));
            item.SendPointerMoveEvent(new Vector2(190, 30));
            Settle();
            return channel == "dragging" ? item : _window.rootVisualElement.Q<VisualElement>("slot");
        }

        [TestCase("dragging")]
        [TestCase("over")]
        [TestCase("active")]
        public void Given_ADragsClass_When_ASheetGivesItAnotherMeaningMidDrag_Then_TheElementShowsThatMeaning(string channel)
        {
            // Arrange
            var shown = DragOverTheSlot(channel);
            var lit = Shown(shown, "border");

            // Act
            Attach("--color-2: #ff0000;");
            Settle();

            // Assert
            Assert.That(lit == "2" ? Shown(shown, "border") + " " + Shown(shown, "border-colour") : "before: " + lit,
                Is.EqualTo("0 red"));
        }

        [TestCase("dragging")]
        [TestCase("over")]
        [TestCase("active")]
        public void Given_ADragsClassReadingAKey_When_TheSheetIsRemovedMidDrag_Then_TheElementShowsTheDefaultMeaning(string channel)
        {
            // Arrange
            Attach("--color-2: #ff0000;");
            var shown = DragOverTheSlot(channel);
            var lit = Shown(shown, "border-colour");

            // Act
            _window.rootVisualElement.styleSheets.Remove(AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath));
            Settle();

            // Assert
            Assert.That(lit == "red" ? Shown(shown, "border") : "before: " + lit, Is.EqualTo("2"));
        }

        [TestCase("dragging")]
        [TestCase("over")]
        [TestCase("active")]
        public void Given_ADragsClassASheetTurnedToAColourMidDrag_When_TheDragEnds_Then_NoWidthIsLeft(string channel)
        {
            // Arrange
            var shown = DragOverTheSlot(channel);
            var lit = Shown(shown, "border");
            Attach("--color-2: #ff0000;");
            Settle();

            // Act
            _window.rootVisualElement.Q<VisualElement>("dragging").SendPointerUpEvent(new Vector2(190, 30));
            Settle();

            // Assert
            Assert.That(lit == "2" ? Shown(shown, "border") : "before: " + lit, Is.EqualTo("0"));
        }

        // An error the engine logs for a value read out of the sheet as it was fails the case.
        [Test]
        public void Given_ASheetEditedAgainAfterThePollFoundIt_When_TheStylesRun_Then_TheClassTakesTheLastKeyWithoutAnError()
        {
            // Arrange
            Attach(Neutral);
            var leaf = Mount("text-center");
            Settle();
            Sheet("--color-center: #0000ff;");
            System.Threading.Thread.Sleep(110);
            EditorPanelTestHelpers.DriveSchedulerOnce(leaf.panel);
            ForcePanelUpdate(leaf.panel);
            Sheet("--color-center: #ff0000;");

            // Act
            EditorPanelTestHelpers.DriveSchedulerOnce(leaf.panel);
            Settle();

            // Assert
            Assert.That(Shown(leaf, "colour"), Is.EqualTo("red"));
        }

        [Test]
        public void Given_AMountOffEveryPanel_When_ItsSheetIsEditedBeforeARender_Then_TheRenderReadsTheEdit()
        {
            // Arrange
            var root = new VisualElement();
            root.styleSheets.Add(Sheet(Neutral));
            _mounted = V.Mount(root, V.Component(RenderSwitchable, key: "switchable"));
            var leaf = root.Q<VisualElement>("leaf");
            var before = leaf.ClassListContains("border-2");
            Sheet("--color-2: #ff0000;");

            // Act
            s_setClass.Invoke("border-2 p-6");
            _mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(before ? leaf.ClassListContains("border-2") : (bool?)null, Is.EqualTo((bool?)false));
        }

        // GREEN_ON_BASE(characterization): the base decides a class list in the parse step, before it knows the theme.
        [Test]
        public void Given_ATransitionAThemedMountHasPlayed_When_AMountWithoutTheThemePlaysIt_Then_ItsPoseIsTheDefaultThemes()
        {
            // Arrange
            var transition = new StyleTransitionConfig { DurationSec = 0.3f, EnterFromClass = "p-13 pt-2", EnterToClass = "p-0" };
            VNode Playing() => V.AnimatePresence(children: new VNode[] { V.Motion(key: "m", name: "m", transition: transition) });
            var (themed, plain) = (new VisualElement(), new VisualElement());
            _window.rootVisualElement.Add(themed);
            _window.rootVisualElement.Add(plain);
            themed.styleSheets.Add(Sheet("--spacing: 3px;"));
            _mounted = V.Mount(themed, Playing());

            // Act
            using var second = V.Mount(plain, Playing());
            ForcePanelUpdate(plain.panel);

            // Assert
            Assert.That(plain.Q<VisualElement>("m").resolvedStyle.paddingTop, Is.EqualTo(8f));
        }

        [Test]
        public void Given_AMotionRestingInAPose_When_ASheetDeclaringAKeyOfItsPoseIsAttached_Then_ThePoseReadsTheKey()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Motion(name: "leaf",
                variants: new Dictionary<string, MotionVariant> { ["shown"] = "p-13 pt-2" }, initial: "shown", animate: "shown",
                enterOnMount: false));
            var leaf = _window.rootVisualElement.Q<VisualElement>("leaf");
            Settle();

            // Act
            Attach("--spacing: 3px;");
            Settle();

            // Assert
            Assert.That(leaf.resolvedStyle.paddingTop, Is.EqualTo(6f));
        }
    }
}
