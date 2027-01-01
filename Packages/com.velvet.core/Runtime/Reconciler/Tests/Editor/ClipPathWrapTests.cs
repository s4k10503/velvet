using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the shape/outline utility-className → reconciler structure contract, covering the
    /// <c>clip-path-*</c> stencil-mask wrapper and the <c>ring-*</c> / <c>outline-*</c> band together,
    /// since a clip suppresses a ring and that precedence is part of the contract.
    /// <list type="bullet">
    /// <item><c>clip-path-*</c>: UI Toolkit (6000.3) has no USS <c>clip-path</c>; its supported
    /// arbitrary-shape mask is an overflow-hidden element with a vector background, so a
    /// <c>clip-path-[…]</c> class makes Velvet wrap the element in a masking wrapper
    /// (<see cref="FiberWrapperElementAppliers.ClipPathWrapperClass"/>) that carries the baked shape. It is
    /// the only remaining structural wrapper.</item>
    /// <item><c>ring-*</c> / <c>outline-*</c>: UI Toolkit (6000.3) has no CSS box-shadow / outline either,
    /// so Velvet paints the band on a native-border overlay hosted as a reconciler-invisible SIBLING of the
    /// ringed element (<see cref="RingOverlay"/>) — no GPU shader, unlike the soft drop shadow, and nothing
    /// added to the element's own slot. Width / color come from the utility scale; the corner radius follows
    /// the element's rounded-*.</item>
    /// <item>An active clip suppresses both the ring and the drop-shadow paint (CSS clip-path clips an
    /// outline and a box-shadow alike). Neither of those two is a wrapper, so they compose freely with each
    /// other and with a user <c>wrapElement</c>.</item>
    /// <item>Removing the class (or unmounting) destroys any baked resource (the VectorImage for clip),
    /// removes the wrapper, and takes the ring overlay out of the parent, with no residue.</item>
    /// </list>
    /// GWT, one assert per case.
    /// </summary>
    [TestFixture]
    internal sealed class ClipPathWrapTests
    {
        // A case asserting only that something is ABSENT holds equally against a layer that produces
        // nothing at all, so every negative here compares that absence against a term the working layer
        // RESOLVES — a wrapper around a sibling, a hosted band, a bound element. The control has to come
        // from the layer the case is aimed at: the shadow / ring suppression
        // gates all read the PARSERS, so each of them stays true with the wrapper and band appliers dead
        // and controls nothing about them.
        private const string Triangle = "clip-path-[polygon(50%_0%,100%_100%,0%_100%)]";

        private static VisualElement Wrapper(VisualElement root) => root[0];

        // Reads the element's own parent rather than a fixed root slot, so one case can ask this of two
        // siblings whose clip state puts them at different depths.
        private static bool IsClipWrapped(VisualElement element)
            => element.parent != null
                && element.parent.ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass);

        // The ring band is a sibling of the ringed element, not a child of a wrapper, so it is found by its
        // marker rather than at a fixed index.
        private static VisualElement RingOverlayIn(VisualElement host)
        {
            for (var i = 0; i < host.childCount; i++)
            {
                if (host[i].ClassListContains(RingOverlay.MarkerClass))
                {
                    return host[i];
                }
            }
            return null;
        }

        private static void Mount(ReconcilerScope scope, VNode[] tree)
            => scope.Reconciler.Reconcile(scope.Root, Array.Empty<VNode>(), tree);

        // Creation

        [Test]
        public void Given_AClipClass_When_Reconciled_Then_ElementIsWrappedInAClipWrapper()
        {
            // Arrange
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: Triangle, name: "card") });

            // Assert
            Assert.That(Wrapper(scope.Root).ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass), Is.True);
        }

        [Test]
        public void Given_AClipClass_When_Reconciled_Then_WrapperHidesOverflow()
        {
            // Arrange
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: Triangle, name: "card") });

            // Assert: overflow:hidden is half of the stencil-mask combination (vector bg + hidden).
            Assert.That(Wrapper(scope.Root).style.overflow.value, Is.EqualTo(Overflow.Hidden));
        }

        [Test]
        public void Given_AClipClass_When_Reconciled_Then_TheInnerElementIsTheWrappersChild()
        {
            // Arrange
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: Triangle, name: "card") });

            // Assert
            Assert.That(Wrapper(scope.Root)[0].name, Is.EqualTo("card"));
        }

        [Test]
        public void Given_AClipClass_When_Reconciled_Then_ABindingIsTracked()
        {
            // Arrange
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: Triangle, name: "card") });

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.ClipPathBindings.Count, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(refactor): each row is a case the base runs as a method of its own.
        [TestCase("rounded-2xl", TestName = "Given_NoClipClass_When_Reconciled_Then_ElementIsNotWrapped")]
        [TestCase("clip-path-none", TestName = "Given_ClipPathNone_When_Reconciled_Then_ElementIsNotWrapped")]
        public void Given_NoClipPath_When_Reconciled_Then_ElementIsNotWrapped(string className)
        {
            // Arrange
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[]
            {
                V.Div(className: className, name: "plain", key: "p"),
                V.Div(className: Triangle, name: "clipped", key: "c"),
            });

            // Assert
            Assert.That(
                (IsClipWrapped(scope.Root.Q<VisualElement>("plain")),
                    IsClipWrapped(scope.Root.Q<VisualElement>("clipped"))),
                Is.EqualTo((false, true)));
        }

        [Test]
        public void Given_ClipOnMotion_When_Reconciled_Then_TheMotionIsClipWrappedLikeADiv()
        {
            // Arrange — a Motion and a Div carrying the same clip-path utility.
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[]
            {
                V.Motion(Triangle, key: "m", name: "motion"),
                V.Div(className: Triangle, name: "card", key: "c"),
            });

            // Assert
            Assert.That(
                (IsClipWrapped(scope.Root.Q<VisualElement>("motion")),
                    IsClipWrapped(scope.Root.Q<VisualElement>("card"))),
                Is.EqualTo((true, true)));
        }

        [Test]
        public void Given_AMotion_When_APatchAddsAClip_Then_TheMotionIsClipWrapped()
        {
            // Arrange — the create path and the patch path each decide whether a Motion is wrapped.
            using var scope = new ReconcilerScope();
            Mount(scope, new VNode[] { V.Motion("", key: "m", name: "motion") });

            // Act
            scope.Reconciler.Reconcile(scope.Root, new VNode[] { V.Motion("", key: "m", name: "motion") },
                new VNode[] { V.Motion(Triangle, key: "m", name: "motion") });

            // Assert
            Assert.That(IsClipWrapped(scope.Root.Q<VisualElement>("motion")), Is.True);
        }

        // Clip suppresses the shadow paint (CSS clip-path clips the box-shadow too)

        [Test]
        public void Given_ClipAndShadowClasses_When_Reconciled_Then_TheClipWrapperWins()
        {
            // Arrange: the clip is a structural wrapper; the shadow is a paint suppressed while clipped.
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: $"shadow-lg {Triangle}", name: "card") });

            // Assert
            Assert.That(Wrapper(scope.Root).ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass), Is.True);
        }

        [Test]
        public void Given_ClipAndShadowClasses_When_Reconciled_Then_NoShadowPaintIsAttached()
        {
            // Arrange: CSS clip-path clips the box-shadow too, so the shadow paint self-suppresses on the clip.
            // A shadowed sibling with no clip is mounted alongside, because the absent thing here belongs to
            // the SHADOW layer while the wrapper term belongs to the clip layer: with the shadow create path
            // wholly dead the count is zero for a reason that has nothing to do with the clip, and the case
            // would still pass. The sibling makes the surviving binding the control.
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[]
            {
                V.Div(className: $"shadow-lg {Triangle}", name: "card"),
                V.Div(className: "shadow-lg", name: "plain"),
            });

            // Assert: the clip took, and exactly one shadow binding exists — the sibling's. Zero says the
            // shadow layer is dead; two says the clip did not suppress.
            Assert.That(
                (IsClipWrapped(scope.Root.Q<VisualElement>("card")),
                    scope.Reconciler.HostContext().Host.Paint.ShadowBindings.Count),
                Is.EqualTo((true, 1)));
        }

        [Test]
        public void Given_AShadowedElement_When_ClipClassAddedByPatch_Then_TheShadowPaintIsDetached()
        {
            // Arrange: shadow paint first, then a patch adds the clip — the clip clips the box-shadow, so the
            // shadow patch (running after the clip patch, seeing clipActive) detaches the paint.
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: "shadow-lg", name: "card") };
            Mount(scope, before);
            var boundBeforeClip = scope.Reconciler.HostContext().Host.Paint.ShadowBindings.Count;

            // Act
            scope.Reconciler.Reconcile(scope.Root, before,
                new VNode[] { V.Div(className: $"shadow-lg {Triangle}", name: "card") });

            // Assert
            Assert.That((boundBeforeClip, scope.Reconciler.HostContext().Host.Paint.ShadowBindings.Count), Is.EqualTo((1, 0)));
        }

        [Test]
        public void Given_AClippedElement_When_ClipReplacedByShadowOnPatch_Then_TheShadowPaintTakesOver()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: Triangle, name: "card") };
            Mount(scope, before);
            var clippedBeforePatch = scope.Reconciler.HostContext().Host.Paint.ClipPathBindings.Count;

            // Act: the clip class goes away and a shadow class appears in the same render.
            scope.Reconciler.Reconcile(scope.Root, before,
                new VNode[] { V.Div(className: "shadow-lg", name: "card") });

            // Assert: clipped first, then shadowed — asserting only the shadow would hold equally for an
            // element that was never clipped, which is a plain shadow mount rather than a hand-over.
            Assert.That((clippedBeforePatch, scope.Reconciler.HostContext().Host.Paint.ShadowBindings.Count), Is.EqualTo((1, 1)));
        }

        // Patch: spec change

        [Test]
        public void Given_AClippedElement_When_ShapeChangedByPatch_Then_TheBindingSpecFollows()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: Triangle, name: "card") };
            Mount(scope, before);

            // Act: triangle → circle on the same element (linear patch, no key change).
            scope.Reconciler.Reconcile(scope.Root, before,
                new VNode[] { V.Div(className: "clip-path-[circle(50%)]", name: "card") });

            // Assert
            var inner = Wrapper(scope.Root)[0];
            Assert.That(scope.Reconciler.HostContext().Host.Paint.ClipPathBindings[inner].Spec.Kind,
                Is.EqualTo(ClipPathKind.Circle));
        }

        [Test]
        public void Given_AnImportantClipBeforeAPlainOne_When_Reconciled_Then_TheImportantShapeHolds()
        {
            // Arrange
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: "!" + Triangle + " clip-path-[circle(50%)]", name: "card") });

            // Assert
            var inner = scope.Root.Q<VisualElement>("card");
            Assert.That(scope.Reconciler.HostContext().Host.Paint.ClipPathBindings.TryGetValue(inner, out var binding)
                ? binding.Spec?.Kind.ToString()
                : "unbound", Is.EqualTo(ClipPathKind.Polygon.ToString()));
        }

        // Patch: class addition / removal

        [Test]
        public void Given_APlainElement_When_ClipClassAddedByPatch_Then_ElementIsWrappedInPlace()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: "", name: "card") };
            Mount(scope, before);
            var wrappedWhilePlain = scope.Root[0].ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass);

            // Act
            scope.Reconciler.Reconcile(scope.Root, before,
                new VNode[] { V.Div(className: Triangle, name: "card") });

            // Assert: unwrapped, then wrapped — a create path that wrapped EVERY element would satisfy
            // "wrapped after" on its own, while the patch under test did nothing.
            Assert.That(
                (wrappedWhilePlain,
                    Wrapper(scope.Root).ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass)),
                Is.EqualTo((false, true)));
        }

        [Test]
        public void Given_AClippedElement_When_ClipClassRemovedByPatch_Then_WrapperIsRemoved()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: Triangle, name: "card") };
            Mount(scope, before);
            var wrappedBeforeRemoval =
                Wrapper(scope.Root).ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass);

            // Act
            scope.Reconciler.Reconcile(scope.Root, before,
                new VNode[] { V.Div(className: "", name: "card") });

            // Assert: the inner element took the wrapper's slot; no wrapper residue.
            Assert.That(
                (wrappedBeforeRemoval,
                    scope.Root[0].ClassListContains(FiberWrapperElementAppliers.ClipPathWrapperClass)),
                Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_AClippedElement_When_ClipClassRemovedByPatch_Then_BindingIsUntracked()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: Triangle, name: "card") };
            Mount(scope, before);
            var boundBeforeRemoval = scope.Reconciler.HostContext().Host.Paint.ClipPathBindings.Count;

            // Act
            scope.Reconciler.Reconcile(scope.Root, before,
                new VNode[] { V.Div(className: "", name: "card") });

            // Assert
            Assert.That((boundBeforeRemoval, scope.Reconciler.HostContext().Host.Paint.ClipPathBindings.Count), Is.EqualTo((1, 0)));
        }

        // Patch: steady state

        [Test]
        public void Given_AClippedElement_When_RepatchedWithTheSameClass_Then_TheSpecInstanceIsReused()
        {
            // Arrange: the patch fast path compares the winning clip token against the live binding's
            // Spec.Source before parsing — an unchanged class list must not rebuild the spec.
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: Triangle, name: "card") };
            Mount(scope, before);
            var inner = Wrapper(scope.Root)[0];
            var specBefore = scope.Reconciler.HostContext().Host.Paint.ClipPathBindings[inner].Spec;

            // Act: a re-render carries the identical clip class.
            scope.Reconciler.Reconcile(scope.Root, before,
                new VNode[] { V.Div(className: Triangle, name: "card") });

            // Assert
            Assert.That(ReferenceEquals(specBefore, scope.Reconciler.HostContext().Host.Paint.ClipPathBindings[inner].Spec), Is.True);
        }

        // Reconciler disposal

        [Test]
        public void Given_AClippedElement_When_ReconcilerDisposed_Then_ClipBindingsAreReleased()
        {
            // Arrange — a still-mounted clipped element. Root disposal never routes live elements
            // through FiberElementCleaner, so Dispose itself must release the clip bindings (and
            // destroy any baked VectorImage), symmetric with its ShadowBindings teardown.
            var scope = new ReconcilerScope();
            Mount(scope, new VNode[] { V.Div(className: Triangle, name: "card") });
            var boundWhileMounted = scope.Reconciler.HostContext().Host.Paint.ClipPathBindings.Count;

            // Act
            scope.Dispose();

            // Assert
            Assert.That((boundWhileMounted, scope.Reconciler.HostContext().Host.Paint.ClipPathBindings.Count), Is.EqualTo((1, 0)));
        }

        // Unmount

        [Test]
        public void Given_AClippedElement_When_Unmounted_Then_BindingIsUntracked()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: Triangle, name: "card") };
            Mount(scope, before);
            var boundWhileMounted = scope.Reconciler.HostContext().Host.Paint.ClipPathBindings.Count;

            // Act
            scope.Reconciler.Reconcile(scope.Root, before, Array.Empty<VNode>());

            // Assert
            Assert.That((boundWhileMounted, scope.Reconciler.HostContext().Host.Paint.ClipPathBindings.Count), Is.EqualTo((1, 0)));
        }

        [Test]
        public void Given_AClippedElement_When_Unmounted_Then_WrapperToInnerMapIsEmpty()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: Triangle, name: "card") };
            Mount(scope, before);
            var mappedWhileMounted = scope.Reconciler.HostContext().Host.Occupants.WrapperToInnerMap.Count;

            // Act
            scope.Reconciler.Reconcile(scope.Root, before, Array.Empty<VNode>());

            // Assert
            Assert.That((mappedWhileMounted, scope.Reconciler.HostContext().Host.Occupants.WrapperToInnerMap.Count), Is.EqualTo((1, 0)));
        }

        // User wrapElement opt-out

        [Test]
        public void Given_AUserWrapElementWithClipClass_When_Patched_Then_NotDoubleWrapped()
        {
            // Arrange: an element with BOTH a user wrapElement and a clip-path class. The create path
            // returns the user's wrapper and opts out of the className clip (no ClipPathBinding).
            using var scope = new ReconcilerScope();
            Func<VisualElement, VisualElement> wrap = el =>
            {
                var w = new VisualElement();
                w.Add(el);
                return w;
            };
            var before = new VNode[]
            {
                V.Button(className: Triangle, wrapElement: wrap, key: "b", name: "user"),
                V.Div(className: Triangle, name: "plain", key: "p"),
            };
            Mount(scope, before);

            // Act: a re-render patches the same elements.
            scope.Reconciler.Reconcile(scope.Root, before, new VNode[]
            {
                V.Button(className: Triangle, wrapElement: wrap, key: "b", name: "user"),
                V.Div(className: Triangle, name: "plain", key: "p"),
            });

            // Assert: patch must honor the opt-out and NOT stack a clip wrapper on the user wrapper. This
            // also covers the CREATE-path opt-out, which nothing else in the suite pins — a create that
            // ignored it binds the element, and the patch then leaves that binding in place for this to find.
            var bindings = scope.Reconciler.HostContext().Host.Paint.ClipPathBindings;
            Assert.That(
                (bindings.ContainsKey(scope.Root.Q<VisualElement>("user")),
                    bindings.ContainsKey(scope.Root.Q<VisualElement>("plain"))),
                Is.EqualTo((false, true)));
        }

        // Ring / outline overlay

        [Test]
        public void Given_Ring2_When_Reconciled_Then_TheElementItselfStillOccupiesItsSlot()
        {
            // The property the sibling-overlay model exists for: a ring adds nothing to the element's own
            // slot, so every layout relationship it has with its parent is the one it declared. The hosted
            // band is the control — an unringed element occupies slot 0 too.
            using var scope = new ReconcilerScope();

            Mount(scope, new VNode[] { V.Div(className: "ring-2", name: "card") });

            Assert.That((RingOverlayIn(scope.Root) != null, scope.Root[0].name), Is.EqualTo((true, "card")));
        }

        [Test]
        public void Given_Ring2_When_Reconciled_Then_TheOverlayIsHostedBesideTheElement()
        {
            using var scope = new ReconcilerScope();

            Mount(scope, new VNode[] { V.Div(className: "ring-2", name: "card") });

            Assert.That(RingOverlayIn(scope.Root), Is.Not.Null);
        }

        // GREEN_ON_BASE(refactor): the count is read through ChildListWrites, which answered it on the base too.
        [Test]
        public void Given_ARingedElement_When_Reconciled_Then_TheOverlayIsNotCountedAsARenderedChild()
        {
            // The overlay rides SilhouetteBoundsSpacer's reconciler-invisible-child predicate, which is what
            // keeps the child reconciler's slot indexing, the structural variants and [&>*]: from seeing it.
            // The physical count is the control: it has to be the one the predicate discounts, since a band
            // that was never hosted leaves the rendered count at 1 as well.
            using var scope = new ReconcilerScope();

            Mount(scope, new VNode[] { V.Div(className: "ring-2", name: "card") });

            Assert.That((scope.Root.childCount, ElementLists.RenderedCount(scope.Root)),
                Is.EqualTo((2, 1)));
        }

        [Test]
        public void Given_Ring2_When_Reconciled_Then_TheBindingCarriesTheRingWidth()
        {
            using var scope = new ReconcilerScope();

            Mount(scope, new VNode[] { V.Div(className: "ring-2", name: "card") });

            Assert.That(scope.Reconciler.HostContext().Host.Paint.RingBindings[scope.Root.Q<VisualElement>("card")].Spec.Ring.Width,
                Is.EqualTo(2f));
        }

        [Test]
        public void Given_BareRing_When_Reconciled_Then_TheBindingCarriesTheOnePixelDefaultWidth()
        {
            // Arrange
            using var scope = new ReconcilerScope();

            // Act
            Mount(scope, new VNode[] { V.Div(className: "ring", name: "card") });

            // Assert
            Assert.That(scope.Reconciler.HostContext().Host.Paint.RingBindings[scope.Root.Q<VisualElement>("card")].Spec.Ring.Width,
                Is.EqualTo(1f));
        }

        [Test]
        public void Given_RingWithColor_When_Reconciled_Then_TheRingIsPaintedInThatColor()
        {
            using var scope = new ReconcilerScope();
            VelvetPalette.TryResolveColorToken("red-500", out var red);

            Mount(scope, new VNode[] { V.Div(className: "ring-2 ring-red-500", name: "card") });

            Assert.That(scope.Reconciler.HostContext().Host.Paint.RingBindings[scope.Root.Q<VisualElement>("card")].RingTint,
                Is.EqualTo(red));
        }

        [Test]
        public void Given_Outline2_When_Reconciled_Then_TheOverlayIsHosted()
        {
            using var scope = new ReconcilerScope();

            Mount(scope, new VNode[] { V.Div(className: "outline-2", name: "card") });

            Assert.That(RingOverlayIn(scope.Root), Is.Not.Null);
        }

        [Test]
        public void Given_ARingedElement_When_RingClassRemovedByPatch_Then_TheOverlayLeavesTheParent()
        {
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: "ring-2", name: "card") };
            Mount(scope, before);
            var hostedWhileRinged = RingOverlayIn(scope.Root) != null;

            scope.Reconciler.Reconcile(scope.Root, before, new VNode[] { V.Div(className: "", name: "card") });

            // Hosted, then gone — one comparison, because asserting only "gone" would pass equally against
            // a ring that was never hosted at all.
            Assert.That((hostedWhileRinged, RingOverlayIn(scope.Root) != null), Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_ShadowAndRingTogether_When_Reconciled_Then_BothLayersAttach()
        {
            // Neither layer is a wrapper any more, so they compose with no precedence between them at all.
            using var scope = new ReconcilerScope();

            Mount(scope, new VNode[] { V.Div(className: "shadow-lg ring-2", name: "card") });

            Assert.That((RingOverlayIn(scope.Root) != null, BoxShadowSilhouette.TryGet(scope.Root[0]) != null),
                Is.EqualTo((true, true)));
        }

        [Test]
        public void Given_RingOnMotion_When_Reconciled_Then_TheMotionIsRingedLikeADiv()
        {
            // The band follows its element's transform, so a Motion's slide or scale carries it too.
            using var scope = new ReconcilerScope();

            Mount(scope, new VNode[]
            {
                V.Motion("ring-2", key: "m", name: "motion"),
                V.Div(className: "ring-2", name: "card", key: "c"),
            });

            var bindings = scope.Reconciler.HostContext().Host.Paint.RingBindings;
            Assert.That(
                (bindings.ContainsKey(scope.Root.Q<VisualElement>("motion")),
                    bindings.ContainsKey(scope.Root.Q<VisualElement>("card"))),
                Is.EqualTo((true, true)));
        }

        [Test]
        public void Given_AMotion_When_APatchAddsARing_Then_TheMotionIsRinged()
        {
            // The create path and the patch path each decide whether a Motion is ringed.
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Motion("", key: "m", name: "motion") };
            Mount(scope, before);

            scope.Reconciler.Reconcile(scope.Root, before, new VNode[] { V.Motion("ring-2", key: "m", name: "motion") });

            Assert.That(scope.Reconciler.HostContext().Host.Paint.RingBindings.ContainsKey(scope.Root.Q<VisualElement>("motion")),
                Is.True);
        }

        [Test]
        public void Given_AMountedRingedElement_When_TheReconcilerIsDisposed_Then_TheBandLeaves()
        {
            // The element stays where it is at root disposal; the band beside it, and the per-frame tick it
            // owns, go with the binding.
            var scope = new ReconcilerScope();
            Mount(scope, new VNode[] { V.Div(className: "ring-2", name: "card") });
            var hosted = RingOverlayIn(scope.Root) != null;

            scope.Reconciler.Dispose();

            Assert.That((hosted, RingOverlayIn(scope.Root) != null), Is.EqualTo((true, false)));
        }

        [Test]
        public void Given_APlainElement_When_RingClassAddedByPatch_Then_TheOverlayIsHosted()
        {
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: "", name: "card") };
            Mount(scope, before);
            var hostedWhileRingless = RingOverlayIn(scope.Root) != null;

            scope.Reconciler.Reconcile(scope.Root, before, new VNode[] { V.Div(className: "ring-2", name: "card") });

            Assert.That((hostedWhileRingless, RingOverlayIn(scope.Root) != null), Is.EqualTo((false, true)));
        }

        [Test]
        public void Given_ARingedElement_When_ShadowClassAddedByPatch_Then_TheRingOverlayIsKept()
        {
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: "ring-2", name: "card") };
            Mount(scope, before);
            var hostedBeforeShadow = RingOverlayIn(scope.Root) != null;

            scope.Reconciler.Reconcile(scope.Root, before,
                new VNode[] { V.Div(className: "ring-2 shadow-lg", name: "card") });

            // Hosted before AND after: "hosted after" alone would also hold if the ring had only just been
            // created by this patch, which is not what the case is about.
            Assert.That((hostedBeforeShadow, RingOverlayIn(scope.Root) != null), Is.EqualTo((true, true)));
        }

        [Test]
        public void Given_ARingedElement_When_ClipClassAddedByPatch_Then_TheRingIsSuppressed()
        {
            // clip-path clips an outline in CSS, so the clip suppresses the ring — now a plain suppression
            // gate rather than a contest for the one structural wrapper slot.
            using var scope = new ReconcilerScope();
            var before = new VNode[] { V.Div(className: "ring-2", name: "card") };
            Mount(scope, before);
            var boundBeforeClip = scope.Reconciler.HostContext().Host.Paint.RingBindings.Count;

            scope.Reconciler.Reconcile(scope.Root, before, new VNode[]
            {
                V.Div(className: "ring-2 " + Triangle, name: "card"),
            });

            Assert.That((boundBeforeClip, scope.Reconciler.HostContext().Host.Paint.RingBindings.Count), Is.EqualTo((1, 0)));
        }

        [Test]
        public void Given_TwoRingedSiblings_When_Reconciled_Then_EachBandSitsDirectlyAfterItsOwnElement()
        {
            // Adjacent child order is what gives a band its own element's paint position rather than a
            // position above every later sibling. It is a NECESSARY condition for that, not a sufficient
            // one — whether UI Toolkit paints an absolutely-positioned sibling in child order against an
            // in-flow one is a separate, unmeasured question — so this pins the structure only.
            using var scope = new ReconcilerScope();

            Mount(scope, new VNode[]
            {
                V.Div(className: "ring-2", name: "a", key: "a"),
                V.Div(className: "ring-2", name: "b", key: "b"),
            });

            var order = new List<string>();
            for (var i = 0; i < scope.Root.childCount; i++)
            {
                order.Add(scope.Root[i].ClassListContains(RingOverlay.MarkerClass)
                    ? "band"
                    : scope.Root[i].name);
            }
            Assert.That(order, Is.EqualTo(new[] { "a", "band", "b", "band" }));
        }

        // GREEN_ON_BASE(refactor): the count is read through ChildListWrites, which answered it on the base too.
        [Test]
        public void Given_TwoRingedSiblings_When_Reconciled_Then_NeitherBandIsCountedAsARenderedChild()
        {
            // ElementLists.RenderedCount, not a physical count: the bands sit
            // ADJACENT to their elements rather than in a trailing run — which is what gives each band its
            // own element's paint position — and a count that only trims a trailing run reports 3 here.
            // Same control as the single-element case next door: the two discounted children.
            using var scope = new ReconcilerScope();

            Mount(scope, new VNode[]
            {
                V.Div(className: "ring-2", name: "a", key: "a"),
                V.Div(className: "ring-2", name: "b", key: "b"),
            });

            Assert.That((scope.Root.childCount, ElementLists.RenderedCount(scope.Root)), Is.EqualTo((4, 2)));
        }

        [Test]
        public void Given_ThreeRingedSiblings_When_TheMiddleOneIsRemoved_Then_TheSurvivorsKeepTheirSlotsAndBands()
        {
            // A keyed removal is where a miscounted invisible child surfaces: the reconciler addresses slots
            // [0, ElementLists.RenderedCount), so a band counted as a rendered child mis-pairs the survivors —
            // measured, an adjacent-placement build left slot 1 holding "c" instead of a band. Pins the
            // surviving children AND the band count together, since either can be right while the other is not.
            using var scope = new ReconcilerScope();
            var before = new VNode[]
            {
                V.Div(className: "ring-2", name: "a", key: "a"),
                V.Div(className: "ring-2", name: "b", key: "b"),
                V.Div(className: "ring-2", name: "c", key: "c"),
            };
            Mount(scope, before);

            scope.Reconciler.Reconcile(scope.Root, before, new VNode[]
            {
                V.Div(className: "ring-2", name: "a", key: "a"),
                V.Div(className: "ring-2", name: "c", key: "c"),
            });

            var rendered = new List<string>();
            var bands = 0;
            for (var i = 0; i < scope.Root.childCount; i++)
            {
                if (scope.Root[i].ClassListContains(RingOverlay.MarkerClass))
                {
                    bands++;
                }
                else
                {
                    rendered.Add(scope.Root[i].name);
                }
            }
            Assert.That((string.Join(",", rendered), bands), Is.EqualTo(("a,c", 2)));
        }

        [Test]
        public void Given_AZManagedRingedElement_When_Reconciled_Then_TheBandFollowsItIntoItsFrontBand()
        {
            // A z-* absolute element is relocated out of its ordinary slot into its parent's front band, leaving
            // a placeholder behind. The band is placed directly after the element, so it has to follow it there
            // — the arrangement keeps a band after the element it sits after.
            using var scope = new ReconcilerScope();

            Mount(scope, new VNode[] { V.Div(className: "absolute z-10 ring-2", name: "card") });

            // Relocated AND accompanied: the band sits after the element in its ordinary slot too, so asking only
            // where the band is holds equally for an element that never left.
            var card = scope.Root.Q<VisualElement>("card");
            Assert.That(ZBandProbe.Names(ZBandProbe.Band(card.parent, front: true)), Is.EqualTo("card,band"));
        }

        [Test]
        public void Given_ARingedElement_When_Unmounted_Then_NoRingBindingResidueRemains()
        {
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.Div(className: "ring-2", name: "card") };
            Mount(scope, tree);
            var boundWhileMounted = scope.Reconciler.HostContext().Host.Paint.RingBindings.Count;

            scope.Reconciler.Reconcile(scope.Root, tree, Array.Empty<VNode>());

            Assert.That((boundWhileMounted, scope.Reconciler.HostContext().Host.Paint.RingBindings.Count), Is.EqualTo((1, 0)));
        }

        [Test]
        public void Given_ARingedElement_When_Unmounted_Then_TheOverlayLeavesTheParent()
        {
            // The overlay lives in the PARENT, not in the unmounted element's own subtree, so it does not
            // leave with it — a teardown that only dropped the binding would strand a live band.
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.Div(className: "ring-2", name: "card") };
            Mount(scope, tree);
            var hostedWhileMounted = RingOverlayIn(scope.Root) != null;

            scope.Reconciler.Reconcile(scope.Root, tree, Array.Empty<VNode>());

            Assert.That((hostedWhileMounted, RingOverlayIn(scope.Root) != null), Is.EqualTo((true, false)));
        }

        // GREEN_ON_BASE(characterization): the base detaches the wrapped inner before it reaches the pool. Drop
        // `ElementLists.RemoveFromHierarchy(poolable);` and the inner is still the dead wrapper's child.
        [Test]
        public void Given_AClippedButton_When_Unmounted_Then_TheInnerButtonLeavesTheDeadWrapper()
        {
            // Arrange
            using var scope = new ReconcilerScope();
            var tree = new VNode[] { V.Button(className: Triangle, name: "card") };
            Mount(scope, tree);
            var inner = scope.Root.Q<Button>("card");
            var wrapped = IsClipWrapped(inner);

            // Act
            scope.Reconciler.Reconcile(scope.Root, tree, Array.Empty<VNode>());

            // Assert — a button the clip never wrapped has no wrapper to leave, so the value read is one that is
            // not null for it.
            Assert.That(wrapped ? inner.parent : scope.Root, Is.Null);
        }

        // GREEN_ON_BASE(characterization): the base detaches the inner of a wrapper that has no parent. Drop
        // `ElementLists.RemoveFromHierarchy(element);` in the branch for a wrapper without a parent and the inner
        // stays inside it.
        [Test]
        public void Given_AClipWrapperWithNoParent_When_ItsInnerIsRestored_Then_TheInnerLeavesTheWrapper()
        {
            // Arrange
            var wrapper = new VisualElement();
            var inner = new VisualElement();
            wrapper.Add(inner);

            // Act
            WrapperInfrastructure.RemoveWrapperRestoreInner(inner, wrapper);

            // Assert
            Assert.That(inner.parent, Is.Null);
        }
    }
}
