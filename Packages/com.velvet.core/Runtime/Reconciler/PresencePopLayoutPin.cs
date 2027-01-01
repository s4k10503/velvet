#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // The PopLayout pin of an exiting child and its restore. The walk measures, and the pass's commit writes
    // (HostCommitQueue.WritePresence).
    internal static class PresencePopLayoutPin
    {
        // AnimatePresenceMode.PopLayout: the instant a child's exit starts, pull it out of layout flow and pin
        // it via absolute positioning at the last rect Yoga resolved for it in-flow (anchor.layout is parent-
        // relative), so still-present siblings reflow into its place immediately while the exit animation
        // finishes on top. Skipped when any component is non-finite (an EditMode pass with no forced layout
        // leaves `.layout` at NaN) — the child then degrades to a normal in-flow exit rather than being pinned
        // to garbage coordinates.
        //
        // layout.x/y is a flow-resolved position that already bakes in the child's own leading margin (an
        // explicit m-* utility, or the inter-child margin StyleGapManipulator writes for gap-*) — the box
        // simply renders shifted by that margin. Absolute positioning keeps the margin active too (UI Toolkit
        // offsets the border box by left/top AND the still-set margin, matching CSS), so pinning at the raw
        // layout rect would apply the same margin twice and jump the child by it the instant the exit starts.
        // Subtracting the resolved margin back out of left/top cancels exactly that double count, so the
        // pinned rect reproduces the in-flow position pixel for pixel.
        internal static bool TryMeasure(VisualElement anchor, out Rect pinned)
        {
            pinned = default;
            var rect = anchor.layout;
            if (!float.IsFinite(rect.x) || !float.IsFinite(rect.y)
                || !float.IsFinite(rect.width) || !float.IsFinite(rect.height))
            {
                return false;
            }

            var resolved = anchor.resolvedStyle;
            pinned = new Rect(rect.x - resolved.marginLeft, rect.y - resolved.marginTop, rect.width, rect.height);
            return true;
        }

        // What a pin holds of the values a play can move.
        internal static readonly StyleLonghandSet Longhands = StyleLonghandSet.Of(StyleLonghand.Left)
            .Union(StyleLonghandSet.Of(StyleLonghand.Top)).Union(StyleLonghandSet.Of(StyleLonghand.Width))
            .Union(StyleLonghandSet.Of(StyleLonghand.Height));

        // The rect a presence child is pinned at, null where it is not: Pin is what writes an inline position on one.
        internal static Rect? Of(VisualElement anchor)
        {
            var style = anchor.style;
            return style.position.keyword == StyleKeyword.Undefined && style.position.value == Position.Absolute
                && Holds(style.left) && Holds(style.top) && Holds(style.width) && Holds(style.height)
                ? new Rect(style.left.value.value, style.top.value.value, style.width.value.value, style.height.value.value)
                : null;

            static bool Holds(StyleLength length) => length.keyword == StyleKeyword.Undefined;
        }

        private static bool Pins(VisualElement element) => Of(ClipPathLayoutBox.Of(element)) != null;

        // Of what an exit writes on element, what its pin leaves to it: motion.dev pins with !important, over the animation.
        internal static MotionSpringClassParser.SpringPlan LeftOf(VisualElement element, MotionSpringClassParser.SpringPlan plan)
            => !Pins(element) ? plan
                : MotionSpringClassParser.Keeping(plan, StyleTransitionHold.Moved.Except(null, Longhands));

        internal static string[] LeftOf(VisualElement element, string[] classes)
            => !Pins(element) ? classes
                : System.Array.FindAll(classes, static cls => !FiberNodePatcher.LonghandsOf(new[] { cls }).Overlaps(Longhands));

        internal static void Pin(VisualElement anchor, Rect pinned)
        {
            anchor.style.position = Position.Absolute;
            anchor.style.left = pinned.x;
            anchor.style.top = pinned.y;
            anchor.style.width = pinned.width;
            anchor.style.height = pinned.height;
        }

        // Reverses Pin when a PopLayout exit is cancelled (its key re-added before the
        // exit finished): clears the same five inline styles back to StyleKeyword.Null so the child rejoins
        // its parent's normal layout flow. A no-op (harmless) when the exit was never pinned (non-finite
        // layout at exit-start), since clearing an already-null style is idempotent.
        //
        // Nulling width/height erases whatever geometry a resolver-applied arbitrary-value class (w-[..],
        // h-[..]) owns — those live in the SAME inline slots this method clears and have no USS rule to fall
        // back to, unlike a named utility (w-full) whose class rule keeps applying underneath. classNames is
        // the re-added ANCHOR's OWN class array (not anchor.GetClasses(): arbitrary-value tokens resolve
        // straight to inline style and are deliberately never added to the USS class list, so the element's
        // class list itself never contains them) — the anchor's own declared classes, not necessarily the
        // Motion's: Pin always pins the ANCHOR (the keyed child's own top-level
        // element), which for a z-managed presence child wrapping a Motion in a Div is the Div, with its own,
        // separate class list from the nested Motion's. The caller passes the re-added node's, so a re-add
        // that also changed props re-applies the new value rather than a stale pre-pin one.
        //
        // CancelExit (the walk's, ahead of this write) deliberately leaves transition-property: all /
        // transition-duration active on this exact element so the variant's OWN reversal (e.g. opacity
        // fading back toward its resting value) keeps interpolating instead of popping. This geometry fixup
        // is bookkeeping, not an animated property, but with that transition still live any value it passes
        // through — including the Null this method itself writes before re-asserting the resting one — is
        // just as eligible to animate, so the position/left/top/width/height correction would visibly tween
        // in on top of the resting geometry instead of landing on it immediately. Suspending the transition
        // for exactly this method's writes and restoring it immediately after keeps the reversal (which never
        // touches these five properties) running untouched while the geometry itself snaps.
        internal static void Restore(VisualElement anchor, string[]? classNames)
        {
            var inner = ClipPathLayoutBox.InnerOf(anchor);
            var hold = new StyleRelativeLengths.TransitionHold(inner);

            anchor.style.position = StyleKeyword.Null;
            anchor.style.left = StyleKeyword.Null;
            anchor.style.top = StyleKeyword.Null;
            anchor.style.width = StyleKeyword.Null;
            anchor.style.height = StyleKeyword.Null;
            // A clip wrapper is handed its inner's classNames. Reapplied to the inner, the values that place or
            // size it land back on the wrapper and the rest stay on the inner.
            if (classNames != null)
            {
                FiberNodePatcher.ReapplyArbitraryValues(inner, classNames);
            }
            // classNames holds none of the values a variant turned on, or a shorthand of one, wrote to the same slots.
            StyleArbitraryValueResolver.ReapplyLayeredValues(inner, Longhands);

            hold.Release();
        }
    }
}
