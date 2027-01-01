using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.Editor;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins CSS's transition-behavior on what Velvet renders: a transition UI Toolkit starts for justify-content, which
    /// it can only switch, lands the new value in the style pass or at the inline write that starts it, whatever gave the
    /// element its transition and whoever created it, unless transition-discrete outranks transition-normal on the element.
    /// </summary>
    internal sealed class TransitionDiscretePanelTests : PanelTestBase
    {
        private const BindingFlags Internal = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
            | BindingFlags.Instance;

        private const string OneSecond = "duration-1000 ease-linear";

        // StyleTransitionBehavior.WatchClass, spelled out so that the fixture builds on a tree without it.
        private const string Watch = "velvet-transition-watch";

        // Where no transition of justify-content ran, so that a change nothing transitioned cannot pass for one
        // landed or held back.
        private const Justify NoneRan = (Justify)(-1);

        private readonly List<MountedTree> _mounts = new();
        private readonly List<(FieldInfo Field, object Bound)> _reads = new();
        private StyleSheet _sheet;
        private double _now;

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        public override void TearDown()
        {
            foreach (var (field, bound) in _reads)
            {
                field.SetValue(null, bound);
            }
            _reads.Clear();
            VelvetTheme.IsDark = false;
            foreach (var mount in _mounts)
            {
                mount.Dispose();
            }
            _mounts.Clear();
            if (_sheet != null)
            {
                UnityEngine.Object.DestroyImmediate(_sheet);
                _sheet = null;
            }
            base.TearDown();
        }

        // An element of its own under the window's root, for a tree to be mounted on or a portal to render into.
        private VisualElement NewRoot()
        {
            var root = new VisualElement();
            _window.rootVisualElement.Add(root);
            return root;
        }

        private MountedTree Mount(VisualElement root, VNode tree)
        {
            var mounted = V.Mount(root, tree);
            _mounts.Add(mounted);
            return mounted;
        }

        // An element a className gives classNames, in a tree mounted on an element of its own.
        private VisualElement Mounted(string classNames)
        {
            var root = NewRoot();
            Mount(root, V.Div(name: "leaf", className: classNames));
            return Attached(root.Q<VisualElement>("leaf"));
        }

        // An element carrying classNames on its class list, under an element no tree is mounted on.
        private VisualElement Unmounted(string classNames, VisualElement root) => Unmounted(new VisualElement(), classNames, root);

        private VisualElement Unmounted(VisualElement element, string classNames, VisualElement root)
        {
            foreach (var className in classNames.Split(' '))
            {
                element.AddToClassList(className);
            }
            root.Add(element);
            return Attached(element);
        }

        private VisualElement Attached(VisualElement element)
        {
            _now = 100.0;
            EditorPanelTestHelpers.SetPanelTimeFunction(element.panel, () => _now);
            ForcePanelUpdate(element.panel);
            EditorPanelTestHelpers.DriveAnimationsOnce(element.panel);
            return element;
        }

        private void RunFor(VisualElement element, double seconds)
        {
            ForcePanelUpdate(element.panel);
            _now += seconds;
            EditorPanelTestHelpers.DriveAnimationsOnce(element.panel);
            ForcePanelUpdate(element.panel);
        }

        // A quarter of the way into the one-second transitions the cases declare.
        private void RunAQuarterSecond(VisualElement element) => RunFor(element, 0.25);

        private static void Swap(VisualElement element, string from, string to)
        {
            element.RemoveFromClassList(from);
            element.AddToClassList(to);
        }

        private static bool Runs(VisualElement element, string property = "justify-content")
        {
            var id = EngineMember.StylePropertyNameId.ResolveProperty()!.GetValue(new StylePropertyName(property));
            return (bool)EngineMember.HasRunningStyleAnimation.ResolveMethod()!.Invoke(element, new[] { id });
        }

        // The resolved justify-content after the style pass that starts the transitions a change asks for and the
        // panel's animation update after it, with the clock where it was; NoneRan where no transition of it started.
        private static Justify AfterTheNextAnimationUpdate(VisualElement element)
        {
            ForcePanelUpdate(element.panel);
            var started = Runs(element);
            EditorPanelTestHelpers.DriveAnimationsOnce(element.panel);
            return started ? element.resolvedStyle.justifyContent : NoneRan;
        }

        // The resolved justify-content after the style pass a change asks for, before any animation update; NoneRan
        // where the transition of control that change also asks for is not running, so that a change nothing
        // transitioned cannot pass for one landed in the pass.
        private static Justify AfterTheStylePass(VisualElement element, string control = "opacity")
        {
            ForcePanelUpdate(element.panel);
            return Runs(element, control) ? element.resolvedStyle.justifyContent : NoneRan;
        }

        // The resolved justify-content as soon as an inline write of it returns, before any style pass; NoneRan where the
        // same writer's opacity starts no transition, so that a write nothing transitions cannot pass for one landed.
        private static Justify AfterWritingInline(VisualElement element, StyleEnum<Justify> value)
        {
            element.style.opacity = element.resolvedStyle.opacity > 0.5f ? 0f : 1f;
            element.style.justifyContent = value;
            return Runs(element, "opacity") ? element.resolvedStyle.justifyContent : NoneRan;
        }

        // The transition events of justify-content and of opacity targeting an element that reach a listener on it.
        private sealed class Heard
        {
            private static readonly StylePropertyName s_justify = new("justify-content");
            private static readonly StylePropertyName s_opacity = new("opacity");

            private readonly VisualElement _element;

            public int Justify;
            public int Opacity;
            public int JustifyCancels;

            public Heard(VisualElement element)
            {
                _element = element;
                element.RegisterCallback<TransitionRunEvent>(evt => Count(evt.target, evt.stylePropertyNames));
                element.RegisterCallback<TransitionStartEvent>(evt => Count(evt.target, evt.stylePropertyNames));
                element.RegisterCallback<TransitionEndEvent>(evt => Count(evt.target, evt.stylePropertyNames));
                element.RegisterCallback<TransitionCancelEvent>(evt =>
                {
                    Count(evt.target, evt.stylePropertyNames);
                    JustifyCancels += ReferenceEquals(evt.target, element) && evt.stylePropertyNames.Contains(s_justify) ? 1 : 0;
                });
            }

            private void Count(IEventHandler reached, StylePropertyNameCollection names)
            {
                if (!ReferenceEquals(reached, _element))
                {
                    return;
                }
                Justify += names.Contains(s_justify) ? 1 : 0;
                Opacity += names.Contains(s_opacity) ? 1 : 0;
            }
        }

        private static Heard On(VisualElement element) => new(element);

        private static void Swap(VisualElement element, params (string From, string To)[] swaps)
        {
            foreach (var (from, to) in swaps)
            {
                Swap(element, from, to);
            }
        }

        private static Justify WhileItsTransitionRuns(VisualElement element)
            => Runs(element) ? element.resolvedStyle.justifyContent : NoneRan;

        // A stylesheet of the application's own, attached after the bundled one.
        private void AttachSheet(string uss)
        {
            _sheet = ScriptableObject.CreateInstance<StyleSheet>();
            var impl = Activator.CreateInstance(StockStyleSheetImport.Impl!, true)!;
            try
            {
                StockStyleSheetImport.Import!.Invoke(impl, new object[] { _sheet, uss });
            }
            catch (TargetInvocationException)
            {
                // The importer reports through its context, which this instance has none of; what it stored is used.
            }
            _window.rootVisualElement.styleSheets.Add(_sheet);
        }

        [Test]
        public void Given_AnElementTransitioningAll_When_ItsJustifyContentClassChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange
            var element = Mounted("transition-all justify-start opacity-100 " + OneSecond);
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_AnElementTransitioningAll_When_ItsJustifyContentClassChanges_Then_ItHearsNoTransitionEventForIt()
        {
            // Arrange — two updates, so that a cancel event a first one would queue is sent as well.
            var element = Mounted("transition-all justify-start opacity-100 " + OneSecond);
            var heard = On(element);
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            RunAQuarterSecond(element);
            RunAQuarterSecond(element);

            // Assert — the opacity the same change transitions shows the element hears its transitions' events.
            Assert.That(heard.Opacity > 0 ? heard.Justify : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_AContainerTransitioningAll_When_ItsWhiteSpaceClassChanges_Then_ItsChildInheritsTheNewValueInThatStylePass()
        {
            // Arrange — white-space is inherited, and the child has no transition of its own.
            var root = NewRoot();
            Mount(root, V.Div(name: "container", className: "transition-all whitespace-normal opacity-100 " + OneSecond,
                children: new VNode[] { V.Div(name: "child") }));
            var container = Attached(root.Q<VisualElement>("container"));
            var child = root.Q<VisualElement>("child");
            Swap(container, ("whitespace-normal", "whitespace-nowrap"), ("opacity-100", "opacity-0"));

            // Act
            ForcePanelUpdate(container.panel);

            // Assert
            Assert.That(Runs(container, "opacity") ? child.resolvedStyle.whiteSpace : (WhiteSpace)(-1),
                Is.EqualTo(WhiteSpace.NoWrap));
        }

        [Test]
        public void Given_AnElementTransitioningAll_When_ItsJustifyContentIsWrittenInline_Then_TheWriteLandsTheNewValue()
        {
            // Arrange
            var element = Mounted("transition-all " + OneSecond);

            // Act
            var landed = AfterWritingInline(element, Justify.FlexEnd);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_AnInlineJustifyContentOnAnElementTransitioningAll_When_ItIsCleared_Then_TheClassesValueShowsAtOnce()
        {
            // Arrange — written before the element is on a panel, where nothing transitions.
            var element = new VisualElement();
            element.style.justifyContent = Justify.FlexEnd;
            Unmounted(element, "transition-all justify-center " + OneSecond, Mounted("flex"));

            // Act
            var landed = AfterWritingInline(element, StyleKeyword.Null);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.Center));
        }

        [Test]
        public void Given_AContainerTimedInline_When_ItsWhiteSpaceIsWrittenInline_Then_ItsChildInheritsTheNewValueInTheNextStylePass()
        {
            // Arrange
            var root = NewRoot();
            Mount(root, V.Div(name: "container", children: new VNode[] { V.Div(name: "child") }));
            var container = Attached(root.Q<VisualElement>("container"));
            container.style.transitionDuration = new List<TimeValue> { new(1f, TimeUnit.Second) };
            ForcePanelUpdate(container.panel);
            var child = root.Q<VisualElement>("child");
            container.style.opacity = 0f;
            container.style.whiteSpace = WhiteSpace.NoWrap;

            // Act
            ForcePanelUpdate(container.panel);

            // Assert
            Assert.That(Runs(container, "opacity") ? child.resolvedStyle.whiteSpace : (WhiteSpace)(-1),
                Is.EqualTo(WhiteSpace.NoWrap));
        }

        [Test]
        public void Given_ATweenSwappingJustifyContent_When_ItsSwapHasStartedTheTransition_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange — the frame the tween swaps its classes in, up to the scheduler tick that swaps them.
            var element = Mounted("justify-start bg-red-500");
            new StyleAnimationScheduler().PlayVariantEnter(element, new[] { "justify-start", "bg-red-500" },
                new[] { "justify-end", "bg-blue-500" }, durationSec: 1f, easing: EasingMode.Linear, delaySec: 0f);
            ForcePanelUpdate(element.panel);
            _now += 0.016;
            EditorPanelTestHelpers.DriveSchedulerOnce(element.panel);

            // Act
            var landed = AfterTheStylePass(element, "background-color");

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        // GREEN_ON_BASE(characterization): the base transitions opacity under transition-all as this change does.
        // Adding `opacity` to StyleTransitionBehavior.LandedAtOnce reddens this case.
        [Test]
        public void Given_AnElementTransitioningAllOnItsOwnDuration_When_ItsOpacityClassChanges_Then_AQuarterOfTheWayInItIsAQuarterOfTheWay()
        {
            // Arrange — transition-all's own duration, the sheet's 0.15s, so that nothing else gives the element one.
            var element = Mounted("transition-all ease-linear opacity-100");
            Swap(element, "opacity-100", "opacity-0");

            // Act
            RunFor(element, 0.15 / 4);

            // Assert
            Assert.That(element.resolvedStyle.opacity, Is.EqualTo(0.75f).Within(0.01f));
        }

        // GREEN_ON_BASE(characterization): the base cancels no transition UI Toolkit runs of justify-content.
        // Dropping the `AllowsDiscrete(element)` branch from StyleTransitionBehavior.CancelUnlessAllowed reddens this case.
        [Test]
        public void Given_TransitionAllWithTransitionDiscrete_When_JustifyContentIsWrittenInline_Then_AQuarterSecondInItKeepsTheOldValue()
        {
            // Arrange
            var element = Mounted("transition-all transition-discrete " + OneSecond);

            // Act
            element.style.justifyContent = Justify.FlexEnd;
            RunAQuarterSecond(element);

            // Assert
            Assert.That(WhileItsTransitionRuns(element), Is.EqualTo(Justify.FlexStart));
        }

        // GREEN_ON_BASE(characterization): the engine switches a property it cannot interpolate before its end, on the base too.
        // Nothing in Velvet reddens this case: it fails when the engine stops switching by three quarters of the way.
        [Test]
        public void Given_TransitionAllWithTransitionDiscrete_When_JustifyContentIsWrittenInline_Then_ThreeQuartersInItHoldsTheNewValue()
        {
            // Arrange
            var element = Mounted("transition-all transition-discrete " + OneSecond);
            element.style.justifyContent = Justify.FlexEnd;
            RunAQuarterSecond(element);

            // Act
            RunFor(element, 0.5);

            // Assert
            Assert.That(element.resolvedStyle.justifyContent, Is.EqualTo(Justify.FlexEnd));
        }

        // GREEN_ON_BASE(characterization): the base cancels no transition in the style pass that starts it.
        // Calling the cancel in StyleTransitionBehavior.Decide without CancelUnlessAllowed's checks reddens this case.
        [Test]
        public void Given_TransitionAllWithTransitionDiscrete_When_TheJustifyContentClassChanges_Then_AQuarterSecondInItKeepsTheOldValue()
        {
            // Arrange
            var element = Mounted("transition-all transition-discrete justify-start " + OneSecond);
            Swap(element, "justify-start", "justify-end");

            // Act
            RunAQuarterSecond(element);

            // Assert
            Assert.That(WhileItsTransitionRuns(element), Is.EqualTo(Justify.FlexStart));
        }

        // GREEN_ON_BASE(characterization): the base stops no transition event.
        // Returning true where StyleTransitionBehavior.CancelUnlessAllowed finds the transition it let run reddens this case.
        [Test]
        public void Given_TransitionAllWithTransitionDiscrete_When_TheJustifyContentClassChanges_Then_TheElementHearsItsRunAndStart()
        {
            // Arrange
            var element = Mounted("transition-all transition-discrete justify-start " + OneSecond);
            var heard = On(element);
            Swap(element, "justify-start", "justify-end");

            // Act
            RunAQuarterSecond(element);

            // Assert
            Assert.That(heard.Justify, Is.EqualTo(2));
        }

        // GREEN_ON_BASE(characterization): the base stops no transition event.
        // Returning true where StyleTransitionBehavior.CancelUnlessAllowed finds transition-discrete applies reddens this case.
        [Test]
        public void Given_TransitionAllWithTransitionDiscrete_When_JustifyContentIsWrittenInline_Then_TheElementHearsItsRunAndStart()
        {
            // Arrange
            var element = Mounted("transition-all transition-discrete " + OneSecond);
            var heard = On(element);
            element.style.justifyContent = Justify.FlexEnd;

            // Act
            RunAQuarterSecond(element);

            // Assert
            Assert.That(heard.Justify, Is.EqualTo(2));
        }

        // GREEN_ON_BASE(characterization): the base decides a transition only at its run event, so a style pass leaves it.
        // Reading no recorded decision in StyleTransitionBehavior.CancelUnlessAllowed reddens this case.
        [Test]
        public void Given_AJustifyContentTransitionTransitionDiscreteLetRun_When_TransitionNormalIsAddedAQuarterSecondIn_Then_ItKeepsRunning()
        {
            // Arrange
            var element = Mounted("transition-all transition-discrete justify-start " + OneSecond);
            Swap(element, "justify-start", "justify-end");
            RunAQuarterSecond(element);

            // Act
            element.AddToClassList("transition-normal");
            ForcePanelUpdate(element.panel);

            // Assert — NoneRan where transition-normal is not on the element, which would leave the decision nothing to
            // outlast.
            Assert.That(element.ClassListContains("transition-normal") ? WhileItsTransitionRuns(element) : NoneRan,
                Is.EqualTo(Justify.FlexStart));
        }

        [Test]
        public void Given_AJustifyContentTransitionTransitionDiscreteLetRun_When_ItsEndChangesOnceTransitionNormalOutranksIt_Then_TheStylePassThatRestylesItLandsTheNewEnd()
        {
            // Arrange — the change retargets the running transition, which UI Toolkit replaces by one to the new end.
            var element = Mounted("transition-all transition-discrete justify-start opacity-100 " + OneSecond);
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));
            RunAQuarterSecond(element);
            element.AddToClassList("transition-normal");
            ForcePanelUpdate(element.panel);
            Swap(element, ("justify-end", "justify-center"), ("opacity-0", "opacity-100"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.Center));
        }

        [Test]
        public void Given_AJustifyContentTransitionTransitionDiscreteLetRun_When_ItsEndChangesUnderTransitionNormalBeforeAnAnimationUpdate_Then_TheStylePassThatRestylesItLandsTheNewEnd()
        {
            // Arrange — no animation update between the two style passes, so UI Toolkit starts both transitions at one
            // time; the opacity the first starts is still running in the second.
            var element = Mounted("transition-all transition-discrete justify-start opacity-100 " + OneSecond);
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));
            ForcePanelUpdate(element.panel);
            Swap(element, ("transition-discrete", "transition-normal"), ("justify-end", "justify-center"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.Center));
        }

        [Test]
        public void Given_AnEndedTransitionDiscreteRunToFlexEnd_When_AnotherToFlexEndStartsUnderTransitionNormal_Then_TheStylePassThatRestylesItLandsFlexEnd()
        {
            // Arrange — the run ends a second and a quarter in, and justify-content leaves flex-end while no transition
            // of it is listed, so nothing decides on it between the two runs.
            var element = Mounted("transition-all transition-discrete justify-start opacity-100 " + OneSecond);
            Swap(element, "justify-start", "justify-end");
            RunAQuarterSecond(element);
            RunFor(element, 1.0);
            Swap(element, "transition-all", "transition-opacity");
            ForcePanelUpdate(element.panel);
            Swap(element, "justify-end", "justify-start");
            ForcePanelUpdate(element.panel);
            Swap(element, ("transition-opacity", "transition-all"), ("transition-discrete", "transition-normal"),
                ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_ATransitionDiscreteRunWhoseEndEventAHandlerStops_When_TheJustifyContentClassChangesUnderTransitionNormal_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange — the run ends a second and a quarter in, its end event stopped on the element, below the hold.
            var element = Mounted("transition-all transition-discrete justify-start opacity-100 " + OneSecond);
            element.RegisterCallback<TransitionEndEvent>(evt => evt.StopPropagation());
            Swap(element, "justify-start", "justify-end");
            RunAQuarterSecond(element);
            RunFor(element, 1.0);
            Swap(element, ("transition-discrete", "transition-normal"), ("justify-end", "justify-start"),
                ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexStart));
        }

        [Test]
        public void Given_ATransitionDiscreteRunAMoveUnderTheHoldCancels_When_TheJustifyContentClassChangesUnderTransitionNormal_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange — the move takes the element off its parent before off its panel, so the cancel UI Toolkit sends it
            // reaches no element above it.
            var element = Mounted("transition-all transition-discrete justify-start opacity-100 " + OneSecond);
            Swap(element, "justify-start", "justify-end");
            RunAQuarterSecond(element);
            var parent = element.hierarchy.parent;
            element.RemoveFromHierarchy();
            parent.Add(element);
            ForcePanelUpdate(element.panel);
            Swap(element, ("transition-discrete", "transition-normal"), ("justify-end", "justify-start"),
                ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexStart));
        }

        [Test]
        public void Given_ATrickleDownRunListenerARefRegistered_When_JustifyContentIsWrittenInline_Then_ItHearsNoRunOfIt()
        {
            // Arrange
            var (justify, opacity) = (0, 0);
            var root = NewRoot();
            Mount(root, V.Div(name: "leaf", refCallback: element =>
            {
                element.style.transitionDuration = new List<TimeValue> { new(1f, TimeUnit.Second) };
                element.RegisterCallback<TransitionRunEvent>(evt =>
                {
                    justify += evt.AffectsProperty("justify-content") ? 1 : 0;
                    opacity += evt.AffectsProperty("opacity") ? 1 : 0;
                }, TrickleDown.TrickleDown);
                return null;
            }));
            var leaf = Attached(root.Q<VisualElement>("leaf"));
            AfterWritingInline(leaf, Justify.FlexEnd);

            // Act — with no style pass between the write and the update.
            EditorPanelTestHelpers.DriveAnimationsOnce(leaf.panel);

            // Assert — -1 where the listener heard no run of the opacity written with it.
            Assert.That(opacity > 0 ? justify : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_TransitionDiscreteAndTransitionNormalOnOneRank_When_JustifyContentIsWrittenInline_Then_TheWriteLandsTheNewValue()
        {
            // Arrange
            var element = Mounted("transition-all transition-discrete transition-normal " + OneSecond);

            // Act
            var landed = AfterWritingInline(element, Justify.FlexEnd);

            // Assert — the tie is only one where transition-discrete is on the element.
            Assert.That(element.ClassListContains("transition-discrete") ? landed : NoneRan, Is.EqualTo(Justify.FlexEnd));
        }

        // GREEN_ON_BASE(characterization): the base cancels no transition UI Toolkit runs of justify-content.
        // Ranking transition-normal over transition-discrete whatever their keys reddens this case.
        [Test]
        public void Given_TransitionNormalAndADarkTransitionDiscrete_When_TheThemeIsDark_Then_AQuarterSecondIntoAWriteKeepsTheOldValue()
        {
            // Arrange
            var element = Mounted("transition-all transition-normal dark:transition-discrete " + OneSecond);
            VelvetTheme.IsDark = true;
            ForcePanelUpdate(element.panel);

            // Act
            element.style.justifyContent = Justify.FlexEnd;
            RunAQuarterSecond(element);

            // Assert
            Assert.That(WhileItsTransitionRuns(element), Is.EqualTo(Justify.FlexStart));
        }

        [Test]
        public void Given_TransitionDiscreteAndADarkTransitionNormal_When_TheThemeIsDark_Then_AWriteLandsAtOnce()
        {
            // Arrange
            var element = Mounted("transition-all transition-discrete dark:transition-normal " + OneSecond);
            VelvetTheme.IsDark = true;
            ForcePanelUpdate(element.panel);

            // Act
            var landed = AfterWritingInline(element, Justify.FlexEnd);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        // GREEN_ON_BASE(characterization): the base cancels no transition UI Toolkit runs of justify-content.
        // Leaving a play's ranking-only entries out of StyleClassProjection.Model.HighestKey reddens this case.
        [Test]
        public void Given_TransitionAllUnderADarkTransitionNormal_When_APlayShowsTransitionDiscrete_Then_AQuarterSecondIntoAWriteKeepsTheOldValue()
        {
            // Arrange — the dark payload builds the element's projection model before the play shows anything.
            var element = Mounted("transition-all dark:transition-normal " + OneSecond);
            VelvetTheme.IsDark = true;
            ForcePanelUpdate(element.panel);
            StyleAnimationClassUtils.AddClasses(element, new[] { "transition-discrete" }, StyleLayerPriority.Animation);
            ForcePanelUpdate(element.panel);

            // Act
            element.style.justifyContent = Justify.FlexEnd;
            RunAQuarterSecond(element);

            // Assert — the play outranks a transition-normal only where the dark payload put one on.
            Assert.That(element.ClassListContains("transition-normal") ? WhileItsTransitionRuns(element) : NoneRan,
                Is.EqualTo(Justify.FlexStart));
        }

        [Test]
        public void Given_TransitionAllUnderADarkTransitionDiscrete_When_APlayShowsTransitionNormal_Then_AWriteLandsAtOnce()
        {
            // Arrange
            var element = Mounted("transition-all dark:transition-discrete " + OneSecond);
            VelvetTheme.IsDark = true;
            ForcePanelUpdate(element.panel);
            StyleAnimationClassUtils.AddClasses(element, new[] { "transition-normal" }, StyleLayerPriority.Animation);
            ForcePanelUpdate(element.panel);

            // Act
            var landed = AfterWritingInline(element, Justify.FlexEnd);

            // Assert — the play outranks a transition-discrete only where the dark payload put one on.
            Assert.That(element.ClassListContains("transition-discrete") ? landed : NoneRan, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_ADurationWithNoTransitionUtility_When_TheJustifyContentClassChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange — no rule names a transition-property, so UI Toolkit's initial `all` stands.
            var element = Mounted("justify-start opacity-100 " + OneSecond);
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_AnArbitraryDurationAlone_When_TheJustifyContentClassChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange — the duration is written inline, and no utility of the element declares one.
            var element = Mounted("justify-start opacity-100 ease-linear duration-[1000ms]");
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        private const string AppTimed = ".app-justify { transition-property: justify-content, opacity; transition-duration: 1s; }";

        [TestCase(AppTimed)]
        [TestCase(".app-justify { transition: justify-content 1s, opacity 1s; }")]
        [TestCase(".app-justify { transition-property: justify-content, opacity; transition-delay: 1s; }")]
        public void Given_AnElementOnlyAnApplicationRuleTimes_When_TheJustifyContentClassFirstChanges_Then_TheStylePassThatRestylesItLandsTheNewValue(string uss)
        {
            // Arrange
            AttachSheet(uss);
            var element = Mounted("app-justify justify-start opacity-100");
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_AnElementOnlyAnApplicationRuleTimes_When_ItsJustifyContentClassFirstChanges_Then_ItHearsNoTransitionEventForIt()
        {
            // Arrange — opacity changes on a second element, since a run event of the first one's own for another property
            // can have it watched ahead of justify-content's.
            AttachSheet(AppTimed);
            var element = Mounted("app-justify justify-start");
            var fading = Mounted("app-justify opacity-100");
            var (heard, control) = (On(element), On(fading));
            Swap(element, "justify-start", "justify-end");
            Swap(fading, "opacity-100", "opacity-0");

            // Act
            RunAQuarterSecond(element);
            RunAQuarterSecond(element);

            // Assert — -1 where the second element heard no event of its transition.
            Assert.That(control.Opacity > 0 ? heard.Justify : -1, Is.EqualTo(0));
        }

        // An application's receiver of a panel's changes, which PanelSettings.SetPanelChangeReceiver puts in the field.
        private sealed class AppReceiver : IDebugPanelChangeReceiver
        {
            public int Heard;

            public void OnVisualElementChange(VisualElement element, VersionChangeType changeType) => Heard++;
        }

        // Reached by name, so that the fixture builds on a tree whose EngineMember does not declare it.
        private static readonly FieldInfo s_receiver = typeof(VisualElement).Assembly
            .GetType("UnityEngine.UIElements.Panel")!.GetField("m_PanelChangeReceiver", Internal)!;

        // GREEN_ON_BASE(characterization): the base cancels every inline write's transition from its run event.
        // Leaving out StyleTransitionBehavior.FollowRules' registration of s_onRunHere reddens this case.
        [Test]
        public void Given_AReceiverAnApplicationPutInVelvetsPlace_When_ItsHandlerStopsTheRunEventOfAnInlineWrite_Then_TheNextAnimationUpdateLandsTheNewValue()
        {
            // Arrange
            AttachSheet(AppTimed);
            var element = Mounted("app-justify justify-start");
            element.RegisterCallback<TransitionRunEvent>(evt => evt.StopImmediatePropagation());
            s_receiver.SetValue(element.panel, new AppReceiver());
            element.style.justifyContent = Justify.FlexEnd;
            var started = Runs(element);

            // Act
            EditorPanelTestHelpers.DriveAnimationsOnce(element.panel);

            // Assert
            Assert.That(started ? element.resolvedStyle.justifyContent : NoneRan, Is.EqualTo(Justify.FlexEnd));
        }

        // GREEN_ON_BASE(characterization): the base cancels a marked element's transition in the style pass that starts it.
        // Having StyleTransitionBehavior.Restyled cancel the font longhands alone reddens this case.
        [Test]
        public void Given_AReceiverAnApplicationPutInVelvetsPlace_When_AMarkedElementsJustifyContentClassChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange
            var element = Mounted("transition-all justify-start opacity-100 " + OneSecond);
            s_receiver.SetValue(element.panel, new AppReceiver());
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        // An element nothing of Velvet's marks: only an inline duration of the application's times it.
        private VisualElement TimedInline()
        {
            var element = Mounted("flex");
            element.style.transitionDuration = new List<TimeValue> { new(1f, TimeUnit.Second) };
            ForcePanelUpdate(element.panel);
            return element;
        }

        private void Tick(VisualElement element)
        {
            _now += 0.016;
            EditorPanelTestHelpers.DriveSchedulerOnce(element.panel);
        }

        [Test]
        public void Given_AReceiverAnApplicationPutInVelvetsPlace_When_TheSchedulerTicksAfterAnInlineWrite_Then_TheNewValueShows()
        {
            // Arrange
            var element = TimedInline();
            s_receiver.SetValue(element.panel, new AppReceiver());
            element.style.opacity = 0f;
            element.style.justifyContent = Justify.FlexEnd;

            // Act
            Tick(element);

            // Assert
            Assert.That(Runs(element, "opacity") ? element.resolvedStyle.justifyContent : NoneRan, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_AReceiverAnApplicationPutInVelvetsPlace_When_AWriteLandsAfterTheSchedulerTicks_Then_TheReceiverHearsIt()
        {
            // Arrange
            var element = TimedInline();
            var receiver = new AppReceiver();
            s_receiver.SetValue(element.panel, receiver);
            Tick(element);
            receiver.Heard = 0;

            // Act
            var landed = AfterWritingInline(element, Justify.FlexEnd);

            // Assert — -1 where Velvet did not hear the write.
            Assert.That(landed == Justify.FlexEnd ? receiver.Heard : -1, Is.GreaterThan(0));
        }

        [Test]
        public void Given_APanelUnderAMount_When_TheEnginesGetterOfItsReceiverIsBoundToIt_Then_ItReadsVelvets()
        {
            // Arrange
            var panel = Mounted("flex").panel;
            var member = EngineMember.Declared().SingleOrDefault(declared => declared.Name == "panelChangeReceiver");

            // Act
            var read = member?.ResolveGetterOn<Func<IDebugPanelChangeReceiver>>(panel)?.Invoke();

            // Assert
            Assert.That(read, Is.TypeOf<PanelStyleChanges>());
        }

        // An application's receiver that passes each change on to the one it replaced. It gives up at a small depth, since
        // an overflow would end the test run.
        private sealed class ForwardingReceiver : IDebugPanelChangeReceiver
        {
            private readonly IDebugPanelChangeReceiver _replaced;
            private int _depth;
            public bool Recursed;

            public ForwardingReceiver(IDebugPanelChangeReceiver replaced) => _replaced = replaced;

            public void OnVisualElementChange(VisualElement element, VersionChangeType changeType)
            {
                if (_depth == 8)
                {
                    Recursed = true;
                    return;
                }
                _depth++;
                _replaced?.OnVisualElementChange(element, changeType);
                _depth--;
            }
        }

        [Test]
        public void Given_AReceiverThatForwardsToVelvets_When_VelvetsHasTakenItsPlaceBack_Then_AWriteLandsWithoutRecursing()
        {
            // Arrange
            var element = TimedInline();
            var receiver = new ForwardingReceiver((IDebugPanelChangeReceiver)s_receiver.GetValue(element.panel));
            s_receiver.SetValue(element.panel, receiver);
            Tick(element);

            // Act
            var landed = AfterWritingInline(element, Justify.FlexEnd);

            // Assert
            Assert.That(receiver.Recursed ? NoneRan : landed, Is.EqualTo(Justify.FlexEnd));
        }

        // An application's receiver that answers the first change it hears once armed with a write of its own.
        private sealed class WritingReceiver : IDebugPanelChangeReceiver
        {
            public Action Write;

            public void OnVisualElementChange(VisualElement element, VersionChangeType changeType)
            {
                var write = Write;
                Write = null;
                write?.Invoke();
            }
        }

        [Test]
        public void Given_AReceiverThatWritesAStyleAsItHearsAChange_When_AnotherElementChanges_Then_ItsWriteLands()
        {
            // Arrange
            var element = TimedInline();
            var written = TimedInline();
            var receiver = new WritingReceiver();
            s_receiver.SetValue(element.panel, receiver);
            Tick(element);
            var landed = NoneRan;
            receiver.Write = () => landed = AfterWritingInline(written, Justify.FlexEnd);

            // Act
            element.style.opacity = 0f;

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_AReceiverAnApplicationSetBeforeTheMount_When_AnElementLandsAWrite_Then_ItStillHearsThePanelsChanges()
        {
            // Arrange
            var receiver = new AppReceiver();
            s_receiver.SetValue(_window.rootVisualElement.panel, receiver);
            var element = Mounted("transition-all " + OneSecond);
            receiver.Heard = 0;

            // Act
            var landed = AfterWritingInline(element, Justify.FlexEnd);

            // Assert — -1 where Velvet did not hear the write.
            Assert.That(landed == Justify.FlexEnd ? receiver.Heard : -1, Is.GreaterThan(0));
        }

        [Test]
        public void Given_AReceiverAnApplicationSetBeforeTheMount_When_TheTreeIsDisposed_Then_ThePanelHasItBack()
        {
            // Arrange
            var receiver = new AppReceiver();
            var panel = _window.rootVisualElement.panel;
            s_receiver.SetValue(panel, receiver);
            var mounted = V.Mount(NewRoot(), V.Div());
            var replaced = !ReferenceEquals(s_receiver.GetValue(panel), receiver);

            // Act
            mounted.Dispose();

            // Assert — null where the mount took no receiver's place.
            Assert.That(replaced ? s_receiver.GetValue(panel) : null, Is.SameAs(receiver));
        }

        [Test]
        public void Given_AnElementWithNoTransitionUnderAMount_When_AChangeOfItsStyleIsReported_Then_NothingIsAllocated()
        {
            // Arrange
            var element = Mounted("justify-start");
            var receiver = (IDebugPanelChangeReceiver)s_receiver.GetValue(element.panel);
            receiver?.OnVisualElementChange(element, VersionChangeType.Styles | VersionChangeType.Layout);
            var canary = GCAllocationProbe.MedianBlocksDuring(() => s_sink = new object());

            // Act
            var blocks = receiver == null ? -1 : GCAllocationProbe.MedianBlocksDuring(
                () => receiver.OnVisualElementChange(element, VersionChangeType.Styles | VersionChangeType.Layout));

            // Assert — -1 where nothing hears the panel's changes, or where the probe sees no allocation at all.
            Assert.That(canary > 0 ? blocks : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_AnElementRunningAnOpacityTransition_When_AChangeOfItsStyleIsReported_Then_NothingIsAllocated()
        {
            // Arrange
            var element = Mounted("transition-all " + OneSecond);
            element.style.opacity = 0f;
            var receiver = (IDebugPanelChangeReceiver)s_receiver.GetValue(element.panel);
            receiver?.OnVisualElementChange(element, VersionChangeType.Styles | VersionChangeType.Transform);
            var canary = GCAllocationProbe.MedianBlocksDuring(() => s_sink = new object());

            // Act
            var blocks = receiver == null || !Runs(element, "opacity") ? -1 : GCAllocationProbe.MedianBlocksDuring(
                () => receiver.OnVisualElementChange(element, VersionChangeType.Styles | VersionChangeType.Transform));

            // Assert — -1 where nothing hears the panel's changes, or where the probe sees no allocation at all.
            Assert.That(canary > 0 ? blocks : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_AMountedTree_When_TheSchedulerTickLooksForVelvetsReceiver_Then_NothingIsAllocated()
        {
            // Arrange
            var element = Mounted("flex");
            var receiver = s_receiver.GetValue(element.panel);
            var keep = receiver?.GetType().GetMethod("Keep", Internal) is { } method
                ? (Action)Delegate.CreateDelegate(typeof(Action), receiver, method)
                : null;
            keep?.Invoke();
            var canary = GCAllocationProbe.MedianBlocksDuring(() => s_sink = new object());

            // Act
            var blocks = keep == null ? -1 : GCAllocationProbe.MedianBlocksDuring(keep);

            // Assert — -1 where no receiver of Velvet's ticks, or where the probe sees no allocation at all.
            Assert.That(canary > 0 ? blocks : -1, Is.EqualTo(0));
        }

        // How many elements' records of transition events the engine holds for the type of value the property is, or -1
        // where it has transitioned none.
        private static int EventRecords(IPanel panel, string property)
        {
            var system = EngineMember.PanelStyleAnimationSystem.ResolveProperty()!.GetValue(panel);
            var byProperty = (System.Collections.IDictionary)EngineMember.AnimationSystemValues.ResolveField()!.GetValue(system);
            var id = EngineMember.StylePropertyNameId.ResolveProperty()!.GetValue(new StylePropertyName(property));
            var values = byProperty[id!];
            for (var type = values?.GetType(); type != null; type = type.BaseType)
            {
                if (type.GetField("m_NextFrameEventsState", Internal | BindingFlags.DeclaredOnly) is { } next)
                {
                    var state = next.GetValue(values);
                    var records = state.GetType().GetField("elementPropertyStateDelta", Internal)!.GetValue(state);
                    return ((System.Collections.ICollection)records).Count;
                }
            }
            return -1;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Given_ATransitionCancelledAsItStarted_When_ItsTreeIsUnmounted_Then_TheEngineKeepsNoRecordOfIt(bool inline)
        {
            // Arrange
            var panel = _window.rootVisualElement.panel;
            var landed = true;

            // Act
            for (var i = 0; i < 3; i++)
            {
                var element = Mounted("transition-all justify-start opacity-100 " + OneSecond);
                if (inline)
                {
                    landed &= AfterWritingInline(element, Justify.FlexEnd) == Justify.FlexEnd;
                }
                else
                {
                    Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));
                    landed &= AfterTheStylePass(element) == Justify.FlexEnd;
                }
                _mounts[^1].Dispose();
                _mounts.RemoveAt(_mounts.Count - 1);
            }

            // Assert — -1 where a write did not land.
            Assert.That(landed ? EventRecords(panel, "justify-content") : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_AFilterTransitionAWriteStarted_When_MotionCancelsItBeforeItsRunEvent_Then_TheEngineKeepsNoRecordOfIt()
        {
            // Arrange
            static List<FilterFunction> Blur(float radius)
            {
                var blur = new FilterFunction(FilterFunctionType.Blur);
                blur.AddParameter(new FilterParameter(radius));
                return new List<FilterFunction> { blur };
            }
            var element = Mounted("transition-all " + OneSecond);
            element.style.filter = Blur(2f);
            RunFor(element, 2.0);
            element.style.filter = Blur(8f);
            var started = Runs(element, "filter");

            // Act
            MotionSlotContext.CancelNativeTransition(element, StyleLonghand.Filter);

            // Assert — -1 where the write started no transition.
            Assert.That(started ? EventRecords(element.panel, "filter") : -1, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): UI Toolkit cancels the run a retarget replaces, on the base too.
        // Clearing the engine's record in CancelledTransitionEvents.Forget while an event waits in it reddens this case.
        [Test]
        public void Given_ATransitionDiscreteRunItsElementHeardOf_When_ItsEndChangesUnderTransitionNormal_Then_TheElementHearsItsCancel()
        {
            // Arrange
            var element = Mounted("transition-all transition-discrete justify-start " + OneSecond);
            Swap(element, "justify-start", "justify-end");
            RunAQuarterSecond(element);
            var heard = On(element);
            element.AddToClassList("transition-normal");
            ForcePanelUpdate(element.panel);
            Swap(element, "justify-end", "justify-center");

            // Act
            RunAQuarterSecond(element);

            // Assert — -1 where the change of end left a transition running.
            Assert.That(Runs(element) ? -1 : heard.JustifyCancels, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): the base cancels nothing from inside an animation update.
        // Dropping the VersionChangeType.Styles test from PanelStyleChanges reddens this case.
        [Test]
        public void Given_TransitionsUnderWayBeforeATreeIsMounted_When_AnUpdateSwitchesThem_Then_NothingThrows()
        {
            // Arrange — two of them, so that the update has one left to write once the first has switched.
            var root = NewRoot();
            var first = Unmounted("transition-all justify-start " + OneSecond, root);
            var second = Unmounted("transition-all justify-start " + OneSecond, root);
            Swap(first, "justify-start", "justify-end");
            Swap(second, "justify-start", "justify-end");
            RunAQuarterSecond(first);
            var running = Runs(first) && Runs(second);
            using var hold = StyleTransitionBehavior.Hold(root);
            _now += 0.5;

            // Act
            TestDelegate update = () => EditorPanelTestHelpers.DriveAnimationsOnce(root.panel);

            // Assert
            Assert.That(running ? update : () => throw new InvalidOperationException("no transition ran"), Throws.Nothing);
        }

        [Test]
        public void Given_AnElementUnderAMount_When_AStylesheetAttachedWithAChangeTimesIt_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange
            var element = Mounted("app-justify justify-start opacity-100");
            AttachSheet(AppTimed);
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_ATransitionDurationAnApplicationWroteInline_When_TheJustifyContentClassChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange
            var element = Mounted("justify-start opacity-100");
            element.style.transitionDuration = new List<TimeValue> { new(1f, TimeUnit.Second) };
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_ADurationUtilityAnApplicationAddedThroughARef_When_TheJustifyContentClassChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange
            var element = Mounted("justify-start opacity-100");
            element.AddToClassList("duration-1000");
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_AnElementAnApplicationAddedUnderAMountedOne_When_ItsJustifyContentClassFirstChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange
            AttachSheet(AppTimed);
            var element = Unmounted("app-justify justify-start opacity-100", Mounted("flex"));
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        // GREEN_ON_BASE(characterization): the base cancels nothing outside what Velvet renders into.
        // Dropping the Held test from StyleTransitionBehavior.Decide reddens this case.
        [Test]
        public void Given_AnElementBesideAMountOnItsPanel_When_ItsJustifyContentIsWrittenInline_Then_UIToolkitRunsItsTransition()
        {
            // Arrange
            Mounted("flex");
            var element = Unmounted("transition-all " + OneSecond, NewRoot());

            // Act
            var shown = AfterWritingInline(element, Justify.FlexEnd);

            // Assert
            Assert.That(shown, Is.EqualTo(Justify.FlexStart));
        }

        // A part a control builds: a slider's dragger, and the text input a selection: utility draws over.
        [TestCase("slider", ".unity-base-slider__dragger")]
        [TestCase("text", "." + StyleTextInputColors.InputTextClass)]
        public void Given_APartAControlBuildsThatOnlyAnApplicationRuleTimes_When_ItsJustifyContentFirstChanges_Then_TheStylePassThatRestylesItLandsTheNewValue(string kind, string part)
        {
            // Arrange
            AttachSheet(".app-field " + part + " { justify-content: flex-start; opacity: 1;"
                + " transition-property: justify-content, opacity; transition-duration: 1s; }"
                + " .app-field.app-end " + part + " { justify-content: flex-end; opacity: 0; }");
            var root = NewRoot();
            Mount(root, kind == "text"
                ? V.TextField(name: "field", className: "app-field selection:text-red-500")
                : AppField(kind));
            var field = root.Q<VisualElement>("field");
            var built = Attached(field.Q<VisualElement>(className: part.Substring(1)));
            field.AddToClassList("app-end");

            // Act
            var landed = AfterTheStylePass(built);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        // Puts two images in the resolver's cache, since the project registers no address, for the length of a case.
        private bool ImageRunsAfter(string from, string to)
        {
            var cache = (Dictionary<string, Texture2D>)typeof(StyleBackgroundImageResolver)
                .GetField("_cache", Internal)!.GetValue(null);
            var (before, after) = (new Texture2D(2, 2), new Texture2D(2, 2));
            cache["test/before"] = before;
            cache["test/after"] = after;
            try
            {
                var root = NewRoot();
                var mounted = Mount(root, V.Div(name: "leaf", className: from));
                var element = Attached(root.Q<VisualElement>("leaf"));
                mounted.Render(V.Div(name: "leaf", className: to));
                return Runs(element, "background-image");
            }
            finally
            {
                cache.Remove("test/before");
                cache.Remove("test/after");
                UnityEngine.Object.DestroyImmediate(before);
                UnityEngine.Object.DestroyImmediate(after);
            }
        }

        // GREEN_ON_BASE(characterization): the base decides an inline write's transition after the render that made it.
        // Leaving StyleTransitionBehavior.Batch out of FiberNodePatcher.SyncClassDrivenStyling reddens this case.
        [Test]
        public void Given_AnElementTransitioningAll_When_ARenderChangesItsImageAheadOfAddingTransitionDiscrete_Then_ItsImageTransitions()
        {
            // Arrange
            const string Timed = " transition-all " + OneSecond;

            // Act
            var runs = ImageRunsAfter("bg-[addr:test/before]" + Timed, "bg-[addr:test/after] transition-discrete" + Timed);

            // Assert
            Assert.That(runs, Is.True);
        }

        [Test]
        public void Given_AToggleOnlyAnApplicationRuleTimes_When_ItsJustifyContentClassFirstChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange — a type Velvet creates that hands CornerRadiusFit no events of its own.
            AttachSheet(AppTimed);
            var root = NewRoot();
            Mount(root, V.Toggle(name: "toggle", className: "app-justify justify-start opacity-100"));
            var toggle = Attached(root.Q<Toggle>("toggle"));
            Swap(toggle, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(toggle);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        private static VNode AppField(string kind) => kind switch
        {
            "text" => V.TextField(name: "field", className: "app-field"),
            "dropdown" => V.DropdownField(name: "field", className: "app-field"),
            "toggle" => V.Toggle(name: "field", className: "app-field"),
            "slider" => V.Slider(name: "field", className: "app-field"),
            "radio" => V.RadioButton(name: "field", className: "app-field"),
            _ => V.RadioButtonGroup(name: "field", className: "app-field"),
        };

        [TestCase("text")]
        [TestCase("dropdown")]
        [TestCase("toggle")]
        [TestCase("slider")]
        [TestCase("radio")]
        [TestCase("radio-group")]
        public void Given_AFieldWhoseInputBoxOnlyAnApplicationRuleTimes_When_TheBoxesJustifyContentFirstChanges_Then_TheStylePassThatRestylesItLandsTheNewValue(string kind)
        {
            // Arrange
            AttachSheet(".app-field > .unity-base-field__input { justify-content: flex-start; opacity: 1;"
                + " transition-property: justify-content, opacity; transition-duration: 1s; }"
                + " .app-field.app-end > .unity-base-field__input { justify-content: flex-end; opacity: 0; }");
            var root = NewRoot();
            Mount(root, AppField(kind));
            var field = root.Q<VisualElement>("field");
            var box = Attached(field.Q<VisualElement>(className: StyleChildVariantClass.InputBoxClass));
            field.AddToClassList("app-end");

            // Act
            var landed = AfterTheStylePass(box);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        // GREEN_ON_BASE(characterization): the base puts no trickle-down callback on such an element.
        // Having FollowRules go on where the element has no WatchProperty reddens this case.
        [Test]
        public void Given_AnElementOnlyARadiusRuleMatches_When_AStylePassReachesIt_Then_ItListensForNoTransitionEventOnItsWayDown()
        {
            // Arrange
            AttachSheet(".app-round { border-radius: 4px; }");
            var element = Mounted("flex");
            var styled = 0;
            element.RegisterCallback<CustomStyleResolvedEvent>(_ => styled++);
            element.AddToClassList("app-round");

            // Act
            ForcePanelUpdate(element.panel);

            // Assert — -1 where the pass sent the element no style event.
            Assert.That(styled > 0 ? CallbackRegistryProbe.TrickleDownCallbackCount(element) : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_ATextChildOnlyAnApplicationRuleTimes_When_ItsJustifyContentClassFirstChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange — a fresh label, since one out of the pool can still be watched by the radius fit.
            VNodePoolTestAccess.ClearLabelPoolForTest();
            AttachSheet(".velvet-label { transition-property: justify-content, opacity; transition-duration: 1s; }");
            var root = NewRoot();
            Mount(root, V.Div(children: new VNode[] { V.Text("text") }));
            var label = Attached(root.Q<Label>());
            label.AddToClassList("justify-end");
            label.AddToClassList("opacity-0");

            // Act
            var landed = AfterTheStylePass(label);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_AnApplicationRuleThatRanATransition_When_TheJustifyContentClassChangesAgain_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange
            AttachSheet(".app-justify { transition-property: justify-content, opacity; transition-duration: 1s; }");
            var element = Mounted("app-justify justify-start opacity-100");
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));
            RunAQuarterSecond(element);
            Swap(element, ("justify-end", "justify-center"), ("opacity-0", "opacity-100"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert — a third value, which the transition the change starts shows only once it has landed.
            Assert.That(landed, Is.EqualTo(Justify.Center));
        }

        [Test]
        public void Given_ARowAPortalRendersOutsideTheMount_When_ItsJustifyContentClassChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange
            var container = NewRoot();
            Mount(NewRoot(), V.Div(children: new VNode[]
            {
                V.Portal(container, new VNode[]
                {
                    V.Div(name: "ported", className: "transition-all justify-start opacity-100 " + OneSecond),
                }),
            }));
            var element = Attached(container.Q<VisualElement>("ported"));
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_AnElementALayerPortalRenders_When_ItsJustifyContentIsWrittenInline_Then_TheWriteLandsTheNewValue()
        {
            // Arrange — a transition given inline, which needs no stylesheet on the layer's panel.
            Mount(NewRoot(), V.Portal(UILayer.Overlay, new VNode[] { V.Div(name: "overlaid") }));
            var element = Resources.FindObjectsOfTypeAll<UIDocument>()
                .Select(document => document.rootVisualElement?.Q<VisualElement>("overlaid"))
                .First(found => found != null);
            element.style.transitionDuration = new List<TimeValue> { new(1f, TimeUnit.Second) };
            Attached(element);

            // Act
            var landed = AfterWritingInline(element, Justify.FlexEnd);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        // GREEN_ON_BASE(characterization): the base cancels no transition UI Toolkit runs of justify-content.
        // Holding StyleTransitionBehavior on the panel's root rather than on what Velvet renders into reddens this case.
        [Test]
        public void Given_AnElementUnderNoMount_When_ItsJustifyContentClassChanges_Then_UIToolkitRunsItsTransition()
        {
            // Arrange
            var element = Unmounted("transition-all justify-start " + OneSecond, NewRoot());
            Swap(element, "justify-start", "justify-end");

            // Act
            var after = AfterTheNextAnimationUpdate(element);

            // Assert
            Assert.That(after, Is.EqualTo(Justify.FlexStart));
        }

        // GREEN_ON_BASE(characterization): the base cancels no transition UI Toolkit runs of justify-content.
        // Leaving out MountedTree.Dispose's release of its StyleTransitionBehavior hold reddens this case.
        [Test]
        public void Given_ATreeUnmountedFromAnElement_When_AnElementAddedUnderItChangesJustifyContent_Then_UIToolkitRunsItsTransition()
        {
            // Arrange
            var root = NewRoot();
            V.Mount(root, V.Div()).Dispose();
            var element = Unmounted("transition-all justify-start " + OneSecond, root);
            Swap(element, "justify-start", "justify-end");

            // Act
            var after = AfterTheNextAnimationUpdate(element);

            // Assert
            Assert.That(after, Is.EqualTo(Justify.FlexStart));
        }

        private int WatchSheetsOnThePanelRoot()
        {
            var sheets = _window.rootVisualElement.panel.visualTree.styleSheets;
            var count = 0;
            for (var i = 0; i < sheets.count; i++)
            {
                count += sheets[i] != null && sheets[i].name == Watch ? 1 : 0;
            }
            return count;
        }

        [Test]
        public void Given_ATreeMountedOnThePanel_When_ItIsDisposed_Then_ThePanelsRootCarriesNoWatchSheet()
        {
            // Arrange
            var mounted = V.Mount(NewRoot(), V.Div());
            var placed = WatchSheetsOnThePanelRoot() > 0;

            // Act
            mounted.Dispose();

            // Assert — -1 where the mount put no watch sheet there to take off.
            Assert.That(placed ? WatchSheetsOnThePanelRoot() : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_AMountRootOnThePanel_When_ItLeavesThePanel_Then_ThePanelsRootCarriesNoWatchSheet()
        {
            // Arrange
            var root = NewRoot();
            Mount(root, V.Div());
            var placed = WatchSheetsOnThePanelRoot() > 0;

            // Act
            root.RemoveFromHierarchy();

            // Assert — -1 where the mount put no watch sheet there to take off.
            Assert.That(placed ? WatchSheetsOnThePanelRoot() : -1, Is.EqualTo(0));
        }

        [Test]
        public void Given_AMountRootTakenOffThePanelAndPutBack_When_ItsElementsJustifyContentClassChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange
            var root = NewRoot();
            Mount(root, V.Div(name: "leaf", className: "transition-all justify-start opacity-100 " + OneSecond));
            root.RemoveFromHierarchy();
            _window.rootVisualElement.Add(root);
            var element = Attached(root.Q<VisualElement>("leaf"));
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert
            Assert.That(landed, Is.EqualTo(Justify.FlexEnd));
        }

        private sealed class Shown : Store<bool>
        {
            public Shown() : base(true) { }

            public void Hide() => SetState(_ => false);

            protected override void ResetCore() => SetState(_ => true);
        }

        private static Shown s_shown;
        private static VisualElement s_portalTarget;

        [Component]
        private static VNode PortalHost() => V.Div(children: new VNode[]
        {
            V.Portal(s_portalTarget,
                Hooks.UseStore(s_shown, shown => shown) ? new VNode[] { V.Div(name: "ported") } : Array.Empty<VNode>()),
        });

        // GREEN_ON_BASE(characterization): the base cancels no transition UI Toolkit runs of justify-content.
        // Leaving out RowHolds' release of its StyleTransitionBehavior hold reddens this case.
        [Test]
        public void Given_ARowAPortalStoppedRendering_When_ItChangesJustifyContentUnderNoMount_Then_UIToolkitRunsItsTransition()
        {
            // Arrange
            s_shown = new Shown();
            s_portalTarget = NewRoot();
            var mounted = Mount(NewRoot(), V.Component(PortalHost, key: "host"));
            var row = s_portalTarget.Q<VisualElement>("ported");
            s_shown.Hide();
            mounted.FlushStateForTest();
            var released = s_portalTarget.Q<VisualElement>("ported") == null;
            var element = Unmounted(row, "transition-all justify-start " + OneSecond, NewRoot());
            Swap(element, "justify-start", "justify-end");

            // Act
            var after = AfterTheNextAnimationUpdate(element);

            // Assert — the portal gave the row back only where it left the target.
            Assert.That(released ? after : NoneRan, Is.EqualTo(Justify.FlexStart));
        }

        private const string Triangle = "clip-path-[polygon(50%_0%,100%_100%,0%_100%)]";

        private static string Clipped(string classes) => Triangle + " transition-all " + OneSecond + " " + classes;

        [Test]
        public void Given_AClippedElementTransitioningAll_When_ItsAlignSelfClassChanges_Then_TheStylePassThatRestylesItsWrapperLandsTheNewValue()
        {
            // Arrange — the clip wrapper takes the element's place in its parent's layout, align-self and width with
            // it, from the classes it mirrors.
            var root = NewRoot();
            var mounted = Mount(root, V.Div(name: "clipped", className: Clipped("self-start w-4")));
            var wrapper = Attached(root.Q<VisualElement>("clipped")).parent;
            mounted.Render(V.Div(name: "clipped", className: Clipped("self-end w-8")));

            // Act
            ForcePanelUpdate(wrapper.panel);

            // Assert — (Align)(-1) where no wrapper holds the element or the width it mirrors does not transition.
            Assert.That(wrapper.ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass) && Runs(wrapper, "width")
                ? wrapper.resolvedStyle.alignSelf : (Align)(-1), Is.EqualTo(Align.FlexEnd));
        }

        [Test]
        public void Given_AClippedElementOnlyAnApplicationRuleTimes_When_ItsAlignSelfClassFirstChanges_Then_TheStylePassThatRestylesItsWrapperLandsTheNewValue()
        {
            // Arrange
            AttachSheet(".app-align { transition-property: align-self, width; transition-duration: 1s; }");
            var root = NewRoot();
            var mounted = Mount(root, V.Div(name: "clipped", className: Triangle + " app-align self-start w-4"));
            var wrapper = Attached(root.Q<VisualElement>("clipped")).parent;
            mounted.Render(V.Div(name: "clipped", className: Triangle + " app-align self-end w-8"));

            // Act
            ForcePanelUpdate(wrapper.panel);

            // Assert — (Align)(-1) where no wrapper holds the element or the width it mirrors does not transition.
            Assert.That(wrapper.ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass) && Runs(wrapper, "width")
                ? wrapper.resolvedStyle.alignSelf : (Align)(-1), Is.EqualTo(Align.FlexEnd));
        }

        [Test]
        public void Given_AnElementWithAnArbitraryDurationThatGainsAClipPath_When_ItsAlignSelfClassChanges_Then_TheStylePassThatRestylesItsWrapperLandsTheNewValue()
        {
            // Arrange — the duration is written inline on the element, and the wrapper takes a copy of it as it wraps the
            // element; no class gives either a transition.
            const string Timed = " ease-linear duration-[1000ms] ";
            var root = NewRoot();
            var mounted = Mount(root, V.Div(name: "clipped", className: Timed + "self-start w-4"));
            var element = Attached(root.Q<VisualElement>("clipped"));
            mounted.Render(V.Div(name: "clipped", className: Triangle + Timed + "self-start w-4"));
            var wrapper = element.parent;
            ForcePanelUpdate(wrapper.panel);
            mounted.Render(V.Div(name: "clipped", className: Triangle + Timed + "self-end w-8"));

            // Act
            ForcePanelUpdate(wrapper.panel);

            // Assert — (Align)(-1) where no wrapper holds the element or the width it mirrors does not transition.
            Assert.That(wrapper.ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass) && Runs(wrapper, "width")
                ? wrapper.resolvedStyle.alignSelf : (Align)(-1), Is.EqualTo(Align.FlexEnd));
        }

        private static VNode LabelIn(string name, string classes)
            => V.Div(children: new VNode[] { V.Label(name: name, text: name, className: classes + " " + OneSecond) });

        [Test]
        public void Given_APooledLabelTornDownAsItsTransitionDiscreteRunStarts_When_ItsNextConsumersTextAlignClassChangesWithNoTimePassing_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange — no time passes between the two runs, so the second starts when the first did, to the same end.
            VNodePoolTestAccess.ClearLabelPoolForTest();
            var root = NewRoot();
            var mounted = Mount(root, LabelIn("first", "transition-all transition-discrete text-left"));
            var first = Attached(root.Q<Label>("first"));
            mounted.Render(LabelIn("first", "transition-all transition-discrete text-right"));
            ForcePanelUpdate(first.panel);
            mounted.Render(V.Div());
            mounted.Render(LabelIn("second", "transition-all text-left opacity-100"));
            var second = root.Q<Label>("second");
            ForcePanelUpdate(second.panel);
            mounted.Render(LabelIn("second", "transition-all text-right opacity-0"));

            // Act
            ForcePanelUpdate(second.panel);

            // Assert — (TextAnchor)(-1) where the pool did not hand the label back or its opacity does not transition.
            Assert.That(ReferenceEquals(first, second) && Runs(second, "opacity")
                ? second.resolvedStyle.unityTextAlign : (TextAnchor)(-1), Is.EqualTo(TextAnchor.MiddleRight));
        }

        // Binds a delegate that throws in place of one of RunningStyleAnimations' reads, until TearDown puts the bound
        // one back; false where there is no such read, which RunningStyleAnimations is reached by name to allow.
        private bool Throwing(string field, Delegate throwing)
        {
            var read = typeof(V).Assembly.GetType("Velvet.RunningStyleAnimations")
                ?.GetField(field, BindingFlags.NonPublic | BindingFlags.Static);
            if (read == null)
            {
                return false;
            }
            _reads.Add((read, read.GetValue(null)));
            read.SetValue(null, throwing);
            return true;
        }

        [Test]
        public void Given_ARunningAnimationFlagThatThrows_When_AWatchedElementsJustifyContentClassChanges_Then_TheNextAnimationUpdateLandsTheNewValue()
        {
            // Arrange
            var element = Mounted("transition-all justify-start " + OneSecond);
            var replaced = Throwing("s_any", (Func<VisualElement, bool>)(_ => throw new InvalidOperationException()));
            Swap(element, "justify-start", "justify-end");

            // Act
            var landed = AfterTheNextAnimationUpdate(element);

            // Assert — NoneRan where there was no read to replace.
            Assert.That(replaced ? landed : NoneRan, Is.EqualTo(Justify.FlexEnd));
        }

        [Test]
        public void Given_ARunningAnimationTestThatThrows_When_AWatchedElementsJustifyContentClassChanges_Then_TheStylePassThatRestylesItLandsTheNewValue()
        {
            // Arrange
            var element = Mounted("transition-all justify-start opacity-100 " + OneSecond);
            var replaced = Throwing("s_of", (Func<VisualElement, int, bool>)((_, _) => throw new InvalidOperationException()));
            Swap(element, ("justify-start", "justify-end"), ("opacity-100", "opacity-0"));

            // Act
            var landed = AfterTheStylePass(element);

            // Assert — NoneRan where there was no read to replace.
            Assert.That(replaced ? landed : NoneRan, Is.EqualTo(Justify.FlexEnd));
        }

        // GREEN_ON_BASE(characterization): the base's watched element allocates as an unwatched one does.
        // Reading the running-animation flag by reflection in RunningStyleAnimations.Any reddens this case.
        [Test]
        public void Given_AWatchedElementATransitionRunsOn_When_AClassNoRuleNamesToggles_Then_ItsStylePassesAllocateAsAnUnwatchedOnesDo()
        {
            // Arrange — both run an opacity transition under transition-property `all`, the watched one's given by
            // utilities and the other's by an application rule on an element Velvet did not create. `all` on both, since a restyle under it allocates where one under `opacity` alone does not (the
            // case after this one).
            AttachSheet(".app-all { transition-property: all; transition-duration: 1s; transition-timing-function: linear; }");
            var watchedElement = Mounted("transition-all opacity-100 " + OneSecond);
            var unwatchedElement = Unmounted("app-all opacity-100", NewRoot());
            Swap(watchedElement, "opacity-100", "opacity-0");
            Swap(unwatchedElement, "opacity-100", "opacity-0");
            ForcePanelUpdate(watchedElement.panel);
            var watched = Toggled(watchedElement);
            var unwatched = Toggled(unwatchedElement);
            var apart = Runs(watchedElement, "opacity") && Runs(unwatchedElement, "opacity")
                && CallbackRegistryProbe.TrickleDownCallbackCount(watchedElement)
                > CallbackRegistryProbe.TrickleDownCallbackCount(unwatchedElement);
            var canary = GCAllocationProbe.MedianBlocksDuring(() => s_sink = new object());

            // Act
            var extra = GCAllocationProbe.MedianBlocksDuring(watched) - GCAllocationProbe.MedianBlocksDuring(unwatched);

            // Assert — -1 where the watch is not what sets the two apart, or where the probe sees no allocation at all.
            Assert.That(canary > 0 && apart ? extra : -1, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): the base's engine restyles under `all` as this change's does.
        // Nothing in Velvet reddens this case: it fails when a restyle UI Toolkit makes under `all` of an element running
        // a transition stops allocating more than one under `opacity` alone.
        [Test]
        public void Given_TwoUnwatchedElementsRunningAnOpacityTransition_When_AClassNoRuleNamesToggles_Then_TheOneUnderTransitionPropertyAllAllocatesMore()
        {
            // Arrange — on elements Velvet did not create, which nothing watches.
            AttachSheet(".app-all { transition-property: all; transition-duration: 1s; transition-timing-function: linear; }"
                + " .app-fade { transition-property: opacity; transition-duration: 1s; transition-timing-function: linear; }");
            var underAll = Unmounted("app-all opacity-100", NewRoot());
            var underOpacity = Unmounted("app-fade opacity-100", NewRoot());
            Swap(underAll, "opacity-100", "opacity-0");
            Swap(underOpacity, "opacity-100", "opacity-0");
            ForcePanelUpdate(underAll.panel);
            var all = Toggled(underAll);
            var opacity = Toggled(underOpacity);
            var running = Runs(underAll, "opacity") && Runs(underOpacity, "opacity");

            // Act
            var extra = GCAllocationProbe.MedianBlocksDuring(all) - GCAllocationProbe.MedianBlocksDuring(opacity);

            // Assert — -1 where either transition is not running.
            Assert.That(running ? extra : -1, Is.GreaterThan(0));
        }

        [Component]
        private static VNode LeafHost() => V.Div(children: new VNode[]
        {
            Hooks.UseStore(s_shown, shown => shown) ? V.Div(name: "leaf", className: "transition-all " + OneSecond) : null,
        });

        [Test]
        public void Given_AnElementATransitionUtilityGaveATransition_When_ItIsRemoved_Then_ItKeepsNoStyleCallbackOnItsWayDown()
        {
            // Arrange
            s_shown = new Shown();
            var root = NewRoot();
            var mounted = Mount(root, V.Component(LeafHost, key: "host"));
            var leaf = root.Q<VisualElement>("leaf");
            var watched = CallbackRegistryProbe.TrickleDownCallbackCount(leaf) > 0;

            // Act
            s_shown.Hide();
            mounted.FlushStateForTest();

            // Assert — -1 where nothing registered one while the element was rendered.
            Assert.That(watched ? CallbackRegistryProbe.TrickleDownCallbackCount(leaf) : -1, Is.EqualTo(0));
        }

        [Component]
        private static VNode FieldHost() => V.Div(children: new VNode[]
        {
            Hooks.UseStore(s_shown, shown => shown) ? V.TextField(name: "field", className: "transition-all") : null,
        });

        [Test]
        public void Given_ATextFieldWhoseInputATransitionUtilityGaveATransition_When_TheFieldIsRemoved_Then_ItsInputIsNoLongerMarked()
        {
            // Arrange — the input keeps its own classes through the pool (FiberTextFieldPoolHelper).
            s_shown = new Shown();
            var root = NewRoot();
            var mounted = Mount(root, V.Component(FieldHost, key: "host"));
            var input = root.Q<TextField>("field").Q<VisualElement>(className: StyleChildVariantClass.InputBoxClass);
            var marked = input.ClassListContains(Watch);

            // Act
            s_shown.Hide();
            mounted.FlushStateForTest();

            // Assert — null where the input was not marked while the field was rendered.
            Assert.That(marked ? input.ClassListContains(Watch) : (bool?)null, Is.False);
        }

        private static object s_sink;

        // A class no rule names, on and off, each change matched again by a style pass; nothing it changes transitions.
        private static Action Toggled(VisualElement element)
        {
            var applyStyles = (Action)Delegate.CreateDelegate(typeof(Action), element.panel,
                element.panel.GetType().GetMethod("ApplyStyles", Internal, null, Type.EmptyTypes, null)!);
            return () =>
            {
                element.AddToClassList("app-marker");
                applyStyles();
                element.RemoveFromClassList("app-marker");
                applyStyles();
            };
        }

        // GREEN_ON_BASE(characterization): the base's transition-all adds no allocation to a style pass changing nothing.
        // Listing transition-all's longhands in _effects.uss in place of `all` reddens this case.
        [Test]
        public void Given_ATransitionAllElementAndAPlainOneUnderAMount_When_AClassNoRuleNamesToggles_Then_TheirStylePassesAllocateAlike()
        {
            // Arrange
            var transitioning = Toggled(Mounted("transition-all"));
            var plain = Toggled(Mounted("app-plain"));
            var canary = GCAllocationProbe.MedianBlocksDuring(() => s_sink = new object());

            // Act
            var extra = GCAllocationProbe.MedianBlocksDuring(transitioning) - GCAllocationProbe.MedianBlocksDuring(plain);

            // Assert
            Assert.That(canary > 0 ? extra : -1, Is.EqualTo(0));
        }
    }
}
