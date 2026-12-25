using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies what a patch's second half reads of the first within one pass: the stacking classes a variant lights
    /// while the node's own classes are written.
    /// </summary>
    [TestFixture]
    internal sealed class PatchReadBackTests
    {
        private Reconciler _reconciler = null!;
        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _reconciler = new Reconciler();
            _root = new VisualElement();
        }

        [TearDown]
        public void TearDown() => _reconciler.Dispose();

        private static VNode[] Tree(string state)
            => new VNode[]
            {
                V.Div(name: "parent", className: "relative", children: new VNode[]
                {
                    V.Div(name: "lit", className: "data-[state=open]:absolute data-[state=open]:z-10",
                        data: new Dictionary<string, string> { ["state"] = state }),
                    V.Div(name: "ordinary"),
                }),
            };

        // GREEN_ON_BASE(characterization): the base writes the class and the variant's payload at once, so the stacking
        // classes the relocation reads are the ones the patch just lit; the case pins that read.
        [Test]
        public void Given_AVariantThatLightsAStackingClassInThePatch_When_ThePatchRuns_Then_TheElementIsRelocatedInThePass()
        {
            // Arrange
            var before = Tree("closed");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var lit = _root.Q<VisualElement>("lit");

            // Act
            _reconciler.Reconcile(_root, before, Tree("open"));

            // Assert
            Assert.That(FiberZLayerCoordinator.PlaceholderOf(_reconciler.Context, lit), Is.Not.Null);
        }

        private static VNode[] KeyedRows(bool lifted, params string[] keys)
        {
            var rows = new List<VNode>();
            foreach (var key in keys)
            {
                rows.Add(V.Div(key: key, name: key, className: lifted && key == "a" ? "absolute z-10" : null));
            }
            return new VNode[] { V.Div(name: "parent", className: "relative", children: rows.ToArray()) };
        }

        // GREEN_ON_BASE(refactor): the base relocates the row inside its patch and the reorder then moves the placeholder
        // with the declared slot; what the case pins is that the same order results where the relocation waits for the
        // end of the pass and the reorder moves the row itself.
        [Test]
        public void Given_ARowPatchedToAbsoluteZ10_When_ThePassAlsoReordersItAmongKeyedSiblings_Then_TheSlotsAndTheFrontBandHoldTheFinalOrder()
        {
            // Arrange
            var before = KeyedRows(false, "a", "b", "c");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var parent = _root.Q<VisualElement>("parent");

            // Act
            _reconciler.Reconcile(_root, before, KeyedRows(true, "c", "a", "b"));

            // Assert
            var order = new List<string>();
            foreach (var child in parent.Children())
            {
                order.Add(_reconciler.Context.ZLayerPlaceholders.ContainsKey(child) ? "placeholder" : child.name);
            }
            Assert.That(string.Join(",", order), Is.EqualTo("c,placeholder,b,a"));
        }

        private static VNode[] FirstRows(params string[] keys)
        {
            var rows = new List<VNode>();
            foreach (var key in keys)
            {
                rows.Add(V.Div(key: key, name: key, className: key == "a" ? "first:absolute first:z-10" : null));
            }
            return new VNode[] { V.Div(name: "parent", className: "relative", children: rows.ToArray()) };
        }

        // GREEN_ON_BASE(characterization): the base settles the row where it is patched and the parent's structural
        // pass then returns it to its slot, so the row ends in order; the case pins that a settle queued by the patch
        // does not replay the facts the structural pass has since replaced.
        [Test]
        public void Given_APatchedRowWhoseStructuralVariantTheSamePassTurnsOff_When_ThePassEnds_Then_TheRowHoldsItsDeclaredSlot()
        {
            // Arrange
            var before = FirstRows("a");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var parent = _root.Q<VisualElement>("parent");

            // Act
            _reconciler.Reconcile(_root, before, FirstRows("x", "a"));

            // Assert
            var order = new List<string>();
            foreach (var child in parent.Children())
            {
                order.Add(_reconciler.Context.ZLayerPlaceholders.ContainsKey(child) ? "placeholder" : child.name);
            }
            Assert.That(string.Join(",", order), Is.EqualTo("x,a"));
        }

        private static VNode[] ClassTree(string className, VNode? later = null)
        {
            var rows = new List<VNode>
            {
                V.Div(name: "box", className: className, children: className.Contains("rounded")
                    ? new VNode[] { V.Div(name: "inserted") }
                    : Array.Empty<VNode>()),
            };
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        [Test]
        public void Given_AnElementWhoseClassChangesAndWhoseChildIsInserted_When_ALaterRowIsCreatedInThePass_Then_ItStillHoldsTheOldClass()
        {
            // Arrange
            var before = ClassTree("p-1");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var box = _root.Q<VisualElement>("box");
            var seen = true;

            // Act
            _reconciler.Reconcile(_root, before, ClassTree("p-1 rounded", V.ScrollView(onCreated: _ => seen = box.ClassListContains("rounded"))));

            // Assert
            Assert.That(seen, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base writes the class as the patch runs; what the case pins is that the
        // class is on the element once the reconcile returns, where the write waits for the end of the pass.
        [Test]
        public void Given_AnElementWhoseClassChangesAndWhoseChildIsInserted_When_TheReconcileReturns_Then_ItHoldsTheNewClass()
        {
            // Arrange
            var before = ClassTree("p-1");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);

            // Act
            _reconciler.Reconcile(_root, before, ClassTree("p-1 rounded"));

            // Assert
            Assert.That(_root.Q<VisualElement>("box").ClassListContains("rounded"), Is.True);
        }

        private static VNode[] LiftedTree(bool motion, string extra, VNode? later = null)
        {
            var className = "absolute z-10 " + extra;
            var rows = new List<VNode>
            {
                V.Div(name: "parent", className: "relative", children: new VNode[]
                {
                    motion ? V.Motion(name: "lifted", className: className) : V.Div(name: "lifted", className: className),
                    V.Div(name: "ordinary"),
                }),
            };
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_ARelocatedRowWhoseClassChanges_When_ALaterRowIsCreatedInThePass_Then_ItStillHoldsTheOldClass(
            bool motion)
        {
            // Arrange
            var before = LiftedTree(motion, "p-1");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var lifted = _root.Q<VisualElement>("lifted");
            var relocated = FiberZLayerCoordinator.PlaceholderOf(_reconciler.Context, lifted) != null;
            var seen = true;

            // Act
            _reconciler.Reconcile(_root, before,
                LiftedTree(motion, "p-2", V.ScrollView(onCreated: _ => seen = lifted.ClassListContains("p-2"))));

            // Assert — null where the element was not relocated ahead of the second pass
            Assert.That(relocated ? seen : (bool?)null, Is.False);
        }

        private static readonly string[] ListItems = { "a" };

        private static VNode[] ListTree(string className, VNode? later = null)
        {
            var rows = new List<VNode>
            {
                V.VirtualList(ListItems, item => item, 20f, item => V.Label(text: item), name: "list",
                    className: className),
            };
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        [Test]
        public void Given_AVirtualListWhoseClassChanges_When_ALaterRowIsCreatedInThePass_Then_ItsScrollViewStillHoldsTheOldClass()
        {
            // Arrange
            var before = ListTree("p-1");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var list = _root.Q<ScrollView>("list");
            var seen = true;

            // Act
            _reconciler.Reconcile(_root, before,
                ListTree("p-2", V.ScrollView(onCreated: _ => seen = list.ClassListContains("p-2"))));

            // Assert
            Assert.That(seen, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base writes the class as the patch runs; what the case pins is that the
        // recorded write reaches the ScrollView by the time the reconcile returns.
        [Test]
        public void Given_AVirtualListWhoseClassChanges_When_TheReconcileReturns_Then_ItsScrollViewHoldsTheNewClass()
        {
            // Arrange
            var before = ListTree("p-1");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);

            // Act
            _reconciler.Reconcile(_root, before, ListTree("p-2"));

            // Assert
            Assert.That(_root.Q<ScrollView>("list").ClassListContains("p-2"), Is.True);
        }

        private static void PressPointer(VisualElement target)
        {
            using var evt = PointerDownEvent.GetPooled();
            target.SimulateEvent(evt);
        }

        private static VNode[] HandlerTree(Action handler, VNode? later = null)
        {
            var rows = new List<VNode>
            {
                V.VirtualList(ListItems, item => item, 20f, item => V.Label(text: item), name: "list",
                    events: new FiberEventBinding[] { new PointerDownBinding { Handler = _ => handler() } }),
            };
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        [Test]
        public void Given_AVirtualListWhoseHandlerChanges_When_ALaterRowIsCreatedInThePass_Then_TheOldHandlerStillRuns()
        {
            // Arrange
            var ran = "nothing";
            var before = HandlerTree(() => ran = "old");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var list = _root.Q<ScrollView>("list");

            // Act
            _reconciler.Reconcile(_root, before, HandlerTree(() => ran = "new",
                V.ScrollView(onCreated: _ => PressPointer(list))));

            // Assert
            Assert.That(ran, Is.EqualTo("old"));
        }

        private const string Circle = "clip-path-[circle(50%)] ";

        private static VNode[] CardTree(bool motion, string? className, string? layoutId, VNode? later = null)
        {
            var rows = new List<VNode>();
            if (className != null)
            {
                rows.Add(motion
                    ? V.Motion(key: "card", name: "card", className: className, layoutId: layoutId)
                    : V.Div(key: "card", name: "card", className: className));
            }
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        private static bool IsWrapped(VisualElement card)
            => card.parent.ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass);

        [TestCase(false, Circle + "p-1", Circle + "p-2", null)]
        [TestCase(false, "p-1", Circle + "p-2", null)]
        [TestCase(false, Circle + "p-1", "p-2", null)]
        [TestCase(true, Circle + "p-1", Circle + "p-2", null)]
        [TestCase(true, "p-1", "p-2", "card")]
        public void Given_ACardWithAClipOrALayoutId_When_ALaterRowIsCreatedInThePass_Then_ItStillHoldsTheOldClass(
            bool motion, string from, string to, string? layoutId)
        {
            // Arrange
            var before = CardTree(motion, from, layoutId);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var card = _root.Q<VisualElement>("card");
            var seen = true;

            // Act
            _reconciler.Reconcile(_root, before,
                CardTree(motion, to, layoutId, V.ScrollView(onCreated: _ => seen = card.ClassListContains("p-2"))));

            // Assert
            Assert.That(seen, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base wraps or unwraps as the patch runs; what the case pins is that the
        // wrapper still follows the classes where their write waits for the end of the pass.
        [TestCase("p-1", Circle + "p-2", true)]
        [TestCase(Circle + "p-1", "p-2", false)]
        public void Given_ACardWhoseClipChanges_When_TheReconcileReturns_Then_ItsWrapperFollows(
            string from, string to, bool wrapped)
        {
            // Arrange
            var before = CardTree(false, from, null);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var card = _root.Q<VisualElement>("card");

            // Act
            _reconciler.Reconcile(_root, before, CardTree(false, to, null));

            // Assert
            Assert.That(IsWrapped(card), Is.EqualTo(wrapped));
        }

        // GREEN_ON_BASE(characterization): the base names the slot by the wrapper once the patch has put it on; what the
        // case pins is that the diff still does where the element's writes wait, so the removal takes the wrapper.
        [Test]
        public void Given_ACardThatGainedAClip_When_ItIsRemoved_Then_NothingIsLeftInItsSlot()
        {
            // Arrange
            var before = CardTree(false, "p-1", null);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var clipped = CardTree(false, Circle + "p-1", null);
            _reconciler.Reconcile(_root, before, clipped);

            // Act
            _reconciler.Reconcile(_root, clipped, CardTree(false, null, null));

            // Assert
            Assert.That(_root.childCount, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): the base reads the new shape as the patch runs; what the case pins is that the
        // mask reads it once the waiting class write has landed.
        [Test]
        public void Given_AClippedCardWhoseShapeChanges_When_TheReconcileReturns_Then_ItsMaskReadsTheNewShape()
        {
            // Arrange
            var before = CardTree(false, Circle, null);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var card = _root.Q<VisualElement>("card");

            // Act
            _reconciler.Reconcile(_root, before, CardTree(false, "clip-path-[circle(20%)]", null));

            // Assert
            Assert.That(_reconciler.Context.ClipPathBindings[card].Spec?.Source, Does.Contain("20%"));
        }

        private static VNode[] PortalRowsTree(VisualElement target, VNode? later, params string[] keys)
        {
            var portalRows = new List<VNode>();
            foreach (var key in keys)
            {
                portalRows.Add(V.Div(key: key, name: key, className: "last:on"));
            }
            var rows = new List<VNode> { V.Portal(target, portalRows.ToArray()) };
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        [Test]
        public void Given_APortalThatAppendsARow_When_ALaterRowIsCreatedInThePass_Then_ThePreviousLastRowStillMatches()
        {
            // Arrange
            var target = new VisualElement();
            var before = PortalRowsTree(target, null, "a");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var first = target.Q<VisualElement>("a");
            var seen = false;

            // Act
            _reconciler.Reconcile(_root, before, PortalRowsTree(target,
                V.ScrollView(onCreated: _ => seen = first.ClassListContains("on")), "a", "b"));

            // Assert
            Assert.That(seen, Is.True);
        }

        private static readonly ComponentContext<int> s_provided = ComponentContext<int>.Create(0);

        private static VNode[] ProvidedRowsTree(VNode? later, params string[] keys)
        {
            var provided = new List<VNode>();
            foreach (var key in keys)
            {
                provided.Add(V.Div(key: key, name: key, className: "last:on"));
            }
            var rows = new List<VNode> { V.Provider(s_provided, 1, provided.ToArray(), key: "provider") };
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        [Test]
        public void Given_AProviderThatAppendsARow_When_ALaterRowIsCreatedInThePass_Then_ThePreviousLastRowStillMatches()
        {
            // Arrange
            var before = ProvidedRowsTree(null, "a");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var first = _root.Q<VisualElement>("a");
            var seen = false;

            // Act
            _reconciler.Reconcile(_root, before,
                ProvidedRowsTree(V.ScrollView(onCreated: _ => seen = first.ClassListContains("on")), "a", "b"));

            // Assert
            Assert.That(seen, Is.True);
        }

        private static VNode[] LayerTree(PanelFocusOrder order, VNode? later = null)
        {
            var rows = new List<VNode> { V.Portal(UILayer.Overlay, focusOrder: order, key: "layer") };
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        [Test]
        public void Given_ALayerPortalThatBecomesChained_When_ALaterRowIsCreatedInThePass_Then_ItsPlaceholderIsNotYetAStop()
        {
            // Arrange
            using var host = new HeadlessEditorPanelHost();
            var before = LayerTree(PanelFocusOrder.Appended);
            _reconciler.Reconcile(host.Root, Array.Empty<VNode>(), before);
            var placeholder = host.Root[0];
            var seen = true;

            // Act
            _reconciler.Reconcile(host.Root, before,
                LayerTree(PanelFocusOrder.Chained, V.ScrollView(onCreated: _ => seen = placeholder.focusable)));

            // Assert
            Assert.That(seen, Is.False);
        }

        private static VNode[] WorldTree(Vector3 position, VNode? later = null)
        {
            var rows = new List<VNode> { V.WorldSpace(position, key: "world") };
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        [Test]
        public void Given_AWorldSpaceThatMoves_When_ALaterRowIsCreatedInThePass_Then_ItsHostHasNotMoved()
        {
            // Arrange
            using var host = new HeadlessEditorPanelHost();
            var before = WorldTree(Vector3.zero);
            _reconciler.Reconcile(host.Root, Array.Empty<VNode>(), before);
            var document = _reconciler.Context.WorldSpaceBindings.Values.Single().Document;
            var seen = Vector3.down;

            // Act
            _reconciler.Reconcile(host.Root, before,
                WorldTree(Vector3.one, V.ScrollView(onCreated: _ => seen = document.transform.position)));

            // Assert
            Assert.That(seen, Is.EqualTo(Vector3.zero));
        }

        // GREEN_ON_BASE(characterization): the base moves the host as the patch runs; what the case pins is that the
        // waiting move lands.
        [Test]
        public void Given_AWorldSpaceThatMoves_When_TheReconcileReturns_Then_ItsHostHasMoved()
        {
            // Arrange
            using var host = new HeadlessEditorPanelHost();
            var before = WorldTree(Vector3.zero);
            _reconciler.Reconcile(host.Root, Array.Empty<VNode>(), before);
            var document = _reconciler.Context.WorldSpaceBindings.Values.Single().Document;

            // Act
            _reconciler.Reconcile(host.Root, before, WorldTree(Vector3.one));

            // Assert
            Assert.That(document.transform.position, Is.EqualTo(Vector3.one));
        }

        private static VNode[] MotionTree(bool active)
            => new VNode[]
            {
                V.Motion(name: "motion", className: "has-[.on]:bg-red-500", children: new VNode[]
                {
                    V.Div(className: active ? "on" : string.Empty),
                }),
            };

        private static VNode[] MotionClassTree(string className, VNode? later = null)
        {
            var rows = new List<VNode>
            {
                V.Motion(name: "motion", className: className, children: className.Contains("rounded")
                    ? new VNode[] { V.Div(name: "inserted") }
                    : Array.Empty<VNode>()),
            };
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        [Test]
        public void Given_AMotionWhoseClassChangesAndWhoseChildIsInserted_When_ALaterRowIsCreatedInThePass_Then_ItStillHoldsTheOldClass()
        {
            // Arrange
            var before = MotionClassTree("p-1");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var motion = _root.Q<VisualElement>("motion");
            var seen = true;

            // Act
            _reconciler.Reconcile(_root, before, MotionClassTree("p-1 rounded", V.ScrollView(onCreated: _ => seen = motion.ClassListContains("rounded"))));

            // Assert
            Assert.That(seen, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base writes the Motion's class as its patch runs, so the class is on
        // the element once the reconcile returns; the case pins that the write has landed by then, where it waits
        // for the end of the pass.
        [Test]
        public void Given_AMotionWhoseClassChangesAndWhoseChildIsInserted_When_TheReconcileReturns_Then_ItHoldsTheNewClass()
        {
            // Arrange
            var before = MotionClassTree("p-1");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);

            // Act
            _reconciler.Reconcile(_root, before, MotionClassTree("p-1 rounded"));

            // Assert
            Assert.That(_root.Q<VisualElement>("motion").ClassListContains("rounded"), Is.True);
        }

        // GREEN_ON_BASE(characterization): the base writes the child's class while it patches, so the Motion's has scan,
        // which runs after its children, sees it.
        [Test]
        public void Given_AMotionWithAHasClassVariant_When_AChildGainsTheClassWithNoInsert_Then_TheMotionHoldsThePayload()
        {
            // Arrange
            var before = MotionTree(false);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);

            // Act
            _reconciler.Reconcile(_root, before, MotionTree(true));

            // Assert
            Assert.That(_root.Q<VisualElement>("motion").ClassListContains("bg-red-500"), Is.True);
        }

        private static VNode[] LiftTree(bool on, bool withLastRow)
        {
            var rows = new List<VNode>
            {
                V.Div(name: "m", className: "has-[.on]:absolute has-[.on]:z-10", children: new VNode[]
                {
                    V.Div(className: on ? "on" : string.Empty),
                }),
                V.Div(name: "x", className: "last:bg-red-500"),
            };
            if (withLastRow) rows.Add(V.Div(name: "y", className: "last:bg-red-500"));
            return new VNode[] { V.Div(name: "parent", className: "relative", children: rows.ToArray()) };
        }

        // GREEN_ON_BASE(characterization): the base applies the recorded insert of the last row ahead of the structural
        // pass of the parent, so the pass reads the row; the case pins that the relocated element's return to its slot
        // does not drop it from what the pass reads.
        [Test]
        public void Given_ARelocatedElementWhoseHasPayloadGoesOff_When_ThePassAlsoAppendsTheLastRow_Then_TheLastRowHoldsTheLastPayload()
        {
            // Arrange
            var before = LiftTree(true, false);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);

            // Act
            _reconciler.Reconcile(_root, before, LiftTree(false, true));

            // Assert
            Assert.That(_root.Q<VisualElement>("y").ClassListContains("bg-red-500"), Is.True);
        }

        private static VNode[] AnchoredTree(bool motion)
            => new VNode[]
            {
                V.Div(name: "parent", className: "relative", children: new VNode[]
                {
                    motion
                        ? V.Motion(name: "a", props: new FiberElementProps { Anchored = new AnchoredSettings(null) })
                        : V.Anchored(target: null, name: "a"),
                    V.Div(name: "b"),
                }),
            };

        // GREEN_ON_BASE(characterization): the base records the anchored element's facts where it patches it, so it stays
        // in front of the unpositioned row after it.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_AnAnchoredElementLiftedInFrontOfAnUnpositionedRow_When_ItIsPatchedWithNoStackingClass_Then_ItStaysInFrontOfTheRow(bool motion)
        {
            // Arrange
            var before = AnchoredTree(motion);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);

            // Act
            _reconciler.Reconcile(_root, before, AnchoredTree(motion));

            // Assert
            var parent = _root.Q<VisualElement>("parent");
            var anchored = _root.Q<VisualElement>("a");
            var slot = motion ? anchored : anchored.parent;
            Assert.That(parent.IndexOf(slot), Is.GreaterThan(parent.IndexOf(_root.Q<VisualElement>("b"))));
        }

        private static VNode[] DivTree(bool active)
            => new VNode[]
            {
                V.Div(name: "box", className: "has-[.on]:bg-red-500", children: new VNode[]
                {
                    V.Div(className: active ? "on" : string.Empty),
                }),
            };

        // GREEN_ON_BASE(characterization): the base applies the child's recorded class where the pass ends, ahead of the
        // second half of the Div's own patch, which scans the children for it.
        [Test]
        public void Given_ADivWithAHasClassVariant_When_AChildGainsTheClassWithNoInsert_Then_TheDivHoldsThePayload()
        {
            // Arrange
            var before = DivTree(false);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);

            // Act
            _reconciler.Reconcile(_root, before, DivTree(true));

            // Assert
            Assert.That(_root.Q<VisualElement>("box").ClassListContains("bg-red-500"), Is.True);
        }

        private static VNode[] LayoutIdTree(bool active)
            => new VNode[]
            {
                V.Motion(name: "card", layoutId: "card", className: "has-[.on]:scale-110", children: new VNode[]
                {
                    V.Div(className: active ? "on" : string.Empty),
                }),
            };

        // GREEN_ON_BASE(characterization): the base ran the post-children passes in the walk ahead of the layoutId
        // driver, so the class list it observes holds the payload their has- variant gave the Motion.
        [Test]
        public void Given_ALayoutIdMotionWithAHasClassVariant_When_AChildGainsTheClass_Then_TheDriverObservedThePayloadsScale()
        {
            // Arrange
            VelvetStyleUtilities.AttachTo(_root);
            var before = LayoutIdTree(false);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);

            // Act
            _reconciler.Reconcile(_root, before, LayoutIdTree(true));

            // Assert
            Assert.That(BundledClassTransform.DeclaredScale(_root.Q<VisualElement>("card"))?.x ?? float.NaN,
                Is.EqualTo(1.1f).Within(1e-4f));
        }

        private static VNode[] DelayedFieldTree(string name, VNode? later = null)
        {
            var rows = new List<VNode> { V.TextField(name: name, isDelayed: true) };
            if (later != null) rows.Add(later);
            return rows.ToArray();
        }

        [Test]
        public void Given_ADelayedTextFieldThatIsRenamed_When_ALaterRowIsCreatedInThePass_Then_TheFieldStillHoldsTheOldName()
        {
            // Arrange
            var before = DelayedFieldTree("before");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var field = (TextField)_root[0];
            var seen = "unset";

            // Act
            _reconciler.Reconcile(_root, before, DelayedFieldTree("after", V.ScrollView(onCreated: _ => seen = field.isDelayed + field.name)));

            // Assert
            Assert.That(seen, Is.EqualTo("Truebefore"));
        }

        // GREEN_ON_BASE(characterization): the base drops a recorded patch of an element cleaned after the patch was recorded.
        // The case pins that phase gate: a cleanup in the walk writes at once, so a staged write recorded before it must
        // not land on the element afterwards, where it may already serve a new tenant.
        [Test]
        public void Given_ARecordedPatchOfAnElement_When_TheElementIsCleanedBeforeThePassApplies_Then_TheStagedClassNeverLands()
        {
            // Arrange
            var before = ClassTree("p-1");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), before);
            var box = _root.Q<VisualElement>("box");
            var patcher = new FiberNodePatcher(_reconciler.Context);
            var pending = new PendingPatch(patcher, box,
                new ElementNode { Name = "box", ClassNames = new[] { "p-1" } },
                new ElementNode { Name = "box", ClassNames = new[] { "p-1", "rounded" } },
                _reconciler.Context.CleanupSerial);
            var pass = _reconciler.Context.Pass;
            ChildListWrites.BeginRecording(pass);
            ChildListWrites.RecordPatchPre(pending);
            _reconciler.Context.ClearElementSideTables(box);

            // Act
            ChildListWrites.EndRecording(pass);

            // Assert
            Assert.That(box.ClassListContains("rounded"), Is.False);
        }
    }
}
