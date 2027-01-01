using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the <c>border-dashed</c> / <c>border-dotted</c> className → dashed-outline reconciler contract.
    /// The outline is wrapper-less (the element's own <c>generateVisualContent</c>): a bordered element keeps its
    /// DOM slot, gets a tracked <see cref="BorderStyleBinding"/>, suppresses only the border COLOR (the width
    /// stays real so layout is unchanged), and detaches cleanly. A shadow owns the whole face and
    /// repaints its border itself, in its line style, so a shadowed element tracks NO border-style binding. A pooled element sheds the binding so a recycle cannot ghost a
    /// dashed outline. GWT, one assert per case.
    /// </summary>
    [TestFixture]
    internal sealed class BorderStylePatchTests : VariantCleanupTestsBase
    {
        private static void Mount(ReconcilerScope scope, VNode[] tree)
            => scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

        [Test]
        public void Given_ABorderDashedClass_When_Reconciled_Then_ABindingIsTracked()
        {
            // Arrange
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: "border-dashed", name: "card") });

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings.Count, Is.EqualTo(1));
        }

        [Test]
        public void Given_ABorderDashedClass_When_Reconciled_Then_TheElementIsNotWrapped()
        {
            // Arrange
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: "border-dashed", name: "card") });

            // Assert — the outline paints on the element itself; the DOM slot holds the element directly.
            Assert.That(scope.Root[0].name, Is.EqualTo("card"));
        }

        [Test]
        public void Given_ABorderDashedColoredElement_When_Mounted_Then_TheBorderColorReadsTheSentinel()
        {
            // Arrange — an inline border color (the border-[…] case) is captured, then masked so only the dashed
            // repaint shows. The width is never masked, so the box keeps reserving its border gutter.
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: "border-dashed border-[#FFFFFF]", name: "card") });

            // Assert
            Assert.That(SilhouetteFace.IsSentinel(scope.Root[0].style.borderLeftColor.value), Is.True);
        }

        [Test]
        public void Given_BorderDashedOnMotion_When_Reconciled_Then_ABorderStyleBindingIsCreated()
        {
            // Arrange
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Motion("border-2 border-dashed", key: "m") });

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings.ContainsKey(scope.Root[0]), Is.True);
        }

        [Test]
        public void Given_AMotion_When_BorderDashedAddedByPatch_Then_ABorderStyleBindingIsCreated()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Motion("border-2", key: "m") };
            Mount(scope, before);
            // Whether the create path bound nothing for a Motion with a solid border.
            var unbound = !scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings.ContainsKey(scope.Root[0]);

            // Act
            scope.Reconciler.Reconcile(scope.Root, before, new VNode[] { V.Motion("border-2 border-dotted", key: "m") });

            // Assert — read as null where the create path had bound one already, so the patch is what binds it.
            Assert.That(unbound ? scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings.ContainsKey(scope.Root[0]) : (bool?)null,
                Is.True);
        }

        [Test]
        public void Given_AShadowedBorderDashedElement_When_Reconciled_Then_NoBorderStyleBindingIsTracked()
        {
            // Arrange — the upright drop shadow also owns the face (it repaints the border over its shadow quad),
            // so the dashed layer defers to it too.
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: "shadow-md border-dashed", name: "card") });

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings.Count, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): the base already repaints it dotted; deleting `NoteFaceBorderStyle(element, newClassNames);` from ApplyBorderStyleOnPatch reddens it.
        [Test]
        public void Given_AShadowedBorderDashedElement_When_ThePatchMakesItDotted_Then_TheShadowRepaintsTheBorderDotted()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var oldTree = new VNode[] { V.Div(className: "shadow-md border-dashed", name: "card") };
            Mount(scope, oldTree);

            // Act
            scope.Reconciler.Reconcile(scope.Root, oldTree,
                new VNode[] { V.Div(className: "shadow-md border-dotted", name: "card") });

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.ShadowBindings[scope.Root[0]].BorderStyle, Is.EqualTo(BorderLineStyle.Dotted));
        }

        // Face handoff: adding a shadow to an already border-dashed element in ONE patch moves face
        // ownership to the shadow silhouette. The dashed layer defers (detaches) LAST in the patch, but it
        // must hand the captured border color to the new owner and leave the suppression in place — a plain
        // release would null the shared inline border slot the new owner's suppression now depends on, re-exposing
        // the native rectangular border behind the shadowed face.

        [Test]
        public void Given_ABorderDashedElementWithATopColorOfItsOwn_When_Mounted_Then_ItsOutlineKeepsTheTopColor()
        {
            // Arrange
            ColorUtility.TryParseHtmlString("#0000FF", out var blue);
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: "border-dashed border-[#FF0000] border-t-[#0000FF]", name: "card") });

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings[scope.Root[0]].Face.BorderColors[(int)DivideEdge.Top],
                Is.EqualTo(blue));
        }

        [Test]
        public void Given_ABorderDashedColoredElement_When_ShadowIsAddedInOnePatch_Then_TheShadowFaceAdoptsTheBorderColor()
        {
            // Arrange — an upright drop shadow also owns the whole face (it repaints the border over its shadow
            // quad), so it is the second layer this handoff must serve.
            ColorUtility.TryParseHtmlString("#FF0000", out var red);
            using var scope = new ReconcilerScope();
            var oldTree = new VNode[] { V.Div(className: "border-dashed border-[#FF0000]", name: "card") };
            Mount(scope, oldTree);
            Assume.That(scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings.Count, Is.EqualTo(1), "Precondition: the dashed border is tracked");

            // Act — add a shadow to the same element in a single reconcile.
            scope.Reconciler.Reconcile(scope.Root, oldTree,
                new VNode[] { V.Div(className: "shadow-md border-dashed border-[#FF0000]", name: "card") });

            // Assert — the shadow's repainted upright face carries the handed-off border color.
            Assert.That(scope.Reconciler.HostContext().Host.Paint.ShadowBindings[scope.Root[0]].Face.BorderColor, Is.EqualTo(red));
        }

        [Test]
        public void Given_ABorderDashedElement_When_TheClassIsRemovedByPatch_Then_TheBindingIsUntracked()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var oldTree = new VNode[] { V.Div(className: "border-dashed", name: "card") };
            Mount(scope, oldTree);
            Assume.That(scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings.Count, Is.EqualTo(1), "Precondition: bound");

            // Act
            scope.Reconciler.Reconcile(scope.Root, oldTree, new VNode[] { V.Div(className: "w-full", name: "card") });

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings.Count, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(characterization): a patch that leaves a dashed border's classes as they were repaints nothing.
        // Turn the `&&` that sets `has` in ApplyBorderStyleOnPatch into `||` and the winner stays null, so the patch
        // writes the spec back and marks the element for repaint.
        [Test]
        public void Given_ADashedBorderOnAPanel_When_APatchLeavesItsClassesAsTheyWere_Then_TheElementIsNotRepainted()
        {
            // Arrange — both trees parse one class string, which hands the patch the array the mount read.
            TestGraphics.IgnoreIfHeadless("a repaint");
            using var host = new HeadlessEditorPanelHost();
            using var scope = new ReconcilerScope();
            host.Root.Add(scope.Root);
            var before = new VNode[] { V.Div(className: "w-[40px] h-[20px] border-dashed", name: "card") };
            var after = new VNode[] { V.Div(className: "w-[40px] h-[20px] border-dashed", name: "card") };
            Mount(scope, before);
            var card = scope.Root.Q<VisualElement>("card");
            var repaints = 0;
            card.generateVisualContent += _ => repaints++;
            EditorPanelTestHelpers.ForcePanelUpdate(host.Panel);
            EditorPanelTestHelpers.ForcePanelUpdate(host.Panel);
            repaints = 0;
            card.MarkDirtyRepaint();
            EditorPanelTestHelpers.ForcePanelUpdate(host.Panel);
            var counted = repaints;
            repaints = 0;

            // Act
            scope.Reconciler.Reconcile(scope.Root, before, after);
            EditorPanelTestHelpers.ForcePanelUpdate(host.Panel);

            // Assert — read as -1 where a repaint asked for by hand never reached the counter.
            Assert.That(counted > 0 ? repaints : -1, Is.Zero);
        }

        [Test]
        public void Given_ABorderDashedElement_When_TheTreeUnmounts_Then_NoBindingRemains()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var oldTree = new VNode[] { V.Div(className: "border-dashed", name: "card") };
            Mount(scope, oldTree);

            // Act
            scope.Reconciler.Reconcile(scope.Root, oldTree, Array.Empty<VNode>());

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.BorderStyleBindings.Count, Is.EqualTo(0));
        }

        // Pool reuse: without FiberElementCleaner's teardown a recycled element ghosts the prior consumer's
        // binding, which is the entry asserted below.

        [Component]
        private static VNode PoolHost()
        {
            var mode = Hooks.UseStore(s_store, s => s.Mode);
            VNode child = mode == 0
                ? V.Button(name: "b", className: "border-dashed border-[#FFFFFF]", text: "x")
                : mode == 2
                    ? V.Button(name: "b", text: "x")
                    : (VNode)V.Fragment(Array.Empty<VNode>());
            return V.Div(name: "host", children: new VNode[] { child });
        }

        [Test]
        public void Given_ABorderDashedElementWasRemoved_When_APlainOneIsRecreatedFromThePool_Then_NoStaleBindingLingers()
        {
            // Arrange — a border-dashed button mounted (binding tracked), then removed and returned to the pool.
            using var store = new ModeStore();
            s_store = store;
            using var mounted = V.Mount(_root, V.Component(PoolHost, key: "host"));
            var ctx = mounted.Root.Reconciler.HostContext();
            var scheduler = ctx.BatchScheduler;
            Assume.That(ctx.Host.Paint.BorderStyleBindings.Count, Is.EqualTo(1), "Precondition: the dashed button is tracked");
            store.Set(1);
            scheduler.DrainImmediateForTest();

            // Act — a plain button (no border-dashed) renting the pooled button back.
            store.Set(2);
            scheduler.DrainImmediateForTest();

            // Assert — the recycled button carries no leftover border-style binding.
            Assert.That(ctx.Host.Paint.BorderStyleBindings.ContainsKey(_root.Q<Button>("b")), Is.False);
        }
    }
}
