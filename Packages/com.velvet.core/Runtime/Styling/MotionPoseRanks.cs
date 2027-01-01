#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // Ranks the classes of the pose a Motion rests at above its own (StyleLayerPriority.Pose): Framer Motion writes the
    // value of a pose into the style attribute, where no class and no style of the element's own outranks it. What a play, a
    // gesture and an exit put on the element rank above it again, and StyleClassProjection orders them all.
    //
    // A pose ranks only where something of the element's own may write what it writes. The classes that rank are the ones
    // the class sync wrote for a pose, less those a play took off the element since.
    internal static class MotionPoseRanks
    {
        private sealed class Ranks
        {
            // What the class sync last wrote that is no class of the Motion's own, or is one its pose names too. A variant
            // among them is ranked where it is applied (StyleRuleOrder.Posing).
            public string[] Pose = Array.Empty<string>();
            public bool Contested;
            public string[] Ranked = Array.Empty<string>();
        }

        private static readonly ConditionalWeakTable<VisualElement, Ranks> s_ranks = new();

        // For the class sync, which wrote classes on element. changed: whether it moved a class.
        internal static void Written(ReconcilerContext ctx, VisualElement element, string[] classes, bool changed)
        {
            if (!ctx.MotionNodes.TryGetValue(element, out var node))
            {
                if (s_ranks.TryGetValue(element, out var left)) Rank(ctx, element, left, Array.Empty<string>());
                return;
            }
            Note(ctx, element, node, classes, changed);
        }

        // Apart from Written, which each element patched comes to and none may allocate in (RetextAllocationTests).
        private static void Note(ReconcilerContext ctx, VisualElement element, MotionNode node, string[] classes, bool changed)
        {
            var own = StyleThemeTokens.Decide(node.ClassNames ?? Array.Empty<string>());
            var resting = StyleThemeTokens.Decide(PoseOf(ctx, element));
            classes = StyleThemeTokens.Decide(classes);
            if (changed && Array.Exists(new[] { own, resting, classes }, static some => Array.Exists(some, IsOfSheets)))
            {
                MotionPoseSheets.Hold(element);
            }
            if (node.Variants == null)
            {
                if (s_ranks.TryGetValue(element, out var left)) Rank(ctx, element, left, Array.Empty<string>());
                return;
            }
            var pose = Array.FindAll(classes, cls => !FiberNodePatcher.IsVariantToken(cls)
                && (Array.IndexOf(own, cls) < 0 || Array.IndexOf(resting, cls) >= 0));
            if (!s_ranks.TryGetValue(element, out var ranks))
            {
                if (pose.Length == 0) return;
                ranks = s_ranks.GetOrCreateValue(element);
            }
            ranks.Pose = pose;
            ranks.Contested = Contests(own, pose);
            Follow(ctx, element, ranks);
        }

        // The classes of the pose a Motion of variants rests at.
        internal static string[] PoseOf(ReconcilerContext ctx, VisualElement element)
            => ctx.MotionAppliedClasses.TryGetValue(element, out var applied) ? applied.VariantClasses ?? Array.Empty<string>()
                : Array.Empty<string>();

        private static bool IsOfSheets(string? cls) => cls != null && StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls);

        // For payloads of a variant, the element's own or its container's, or of a gesture, about to be put on element.
        internal static void Contest(ReconcilerContext? ctx, VisualElement element, string?[] payloads, long priority, bool on)
        {
            if (!on || ctx == null || StyleLayerPriority.IsPose(priority)) return;
            if (!ctx.MotionNodes.ContainsKey(element)) return;
            if (!MotionPoseSheets.Holds(element) && Array.Exists(payloads, IsOfSheets)) MotionPoseSheets.Hold(element);
            if (StyleLayerPriority.IsGesture(priority)) return;
            if (!s_ranks.TryGetValue(element, out var ranks) || ranks.Contested) return;
            ranks.Contested = true;
            Follow(ctx, element, ranks);
        }

        // For a play about to put cls on element, which no class sync may have written.
        internal static void Adding(ReconcilerContext? ctx, VisualElement element, string cls)
        {
            if (ctx == null || MotionPoseSheets.Holds(element)) return;
            if (ctx.MotionNodes.ContainsKey(element) && IsOfSheets(cls)) MotionPoseSheets.Hold(element);
        }

        // For a play, which took cls off element or put it back, or left it there as the Motion's own alone.
        internal static void Moved(ReconcilerContext? ctx, VisualElement element, string cls, bool on)
        {
            if (ctx == null) return;
            if (!s_ranks.TryGetValue(element, out var ranks)) return;
            if (!ranks.Contested) return;
            if (FiberNodePatcher.IsInlineResolved(cls) || Array.IndexOf(ranks.Pose, cls) < 0) return;
            var ranked = Array.IndexOf(ranks.Ranked, cls) >= 0;
            if (on)
            {
                // The write dropped what else ranked the class.
                Toggle(ctx, element, cls, on: true);
                if (!ranked) ranks.Ranked = ranks.Ranked.Append(cls).ToArray();
            }
            else if (ranked)
            {
                Toggle(ctx, element, cls, on: false);
                ranks.Ranked = Array.FindAll(ranks.Ranked, other => other != cls);
            }
        }

        // For a class sync about to give the classes of element another meaning, which ranks them again (Written).
        internal static void Leave(ReconcilerContext ctx, VisualElement element)
        {
            if (s_ranks.TryGetValue(element, out var ranks)) Rank(ctx, element, ranks, Array.Empty<string>());
        }

        internal static void Forget(VisualElement element) => s_ranks.Remove(element);

        private static void Follow(ReconcilerContext ctx, VisualElement element, Ranks ranks)
            => Rank(ctx, element, ranks, ranks.Contested
                ? Array.FindAll(ranks.Pose, cls => IsOn(element, cls))
                : Array.Empty<string>());

        // A play can have a class of the pose off the element, and puts it back itself (Moved).
        private static bool IsOn(VisualElement element, string cls)
        {
            if (FiberNodePatcher.IsInlineResolved(cls)) return true;
            var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
            if (StyleThemeClass.OwnsPlainToken(core)) return true;
            var holder = StyleInputBoxSurface.DestinationFor(element, core);
            return StyleAnimationClassUtils.Lists(holder, cls) || StyleClassProjection.SuppressesOwnClass(holder, core);
        }

        private static void Rank(ReconcilerContext ctx, VisualElement element, Ranks ranks, string[] ranked)
        {
            if (ranks.Ranked.SequenceEqual(ranked)) return;
            var before = ranks.Ranked;
            ranks.Ranked = ranked;
            foreach (var cls in before)
            {
                // One whose layer the next takes over keeps it until then, so that what it covers is never written.
                if (Array.IndexOf(ranked, cls) < 0 && !IsTakenOver(cls, ranked)) Toggle(ctx, element, cls, on: false);
            }
            // All of them, as of two that write one property the one written last shows.
            foreach (var cls in ranked) Toggle(ctx, element, cls, on: true);
        }

        private static bool IsTakenOver(string cls, string[] ranked)
        {
            var write = FiberNodePatcher.InlineWriteOf(cls);
            if (write == null) return false;
            return Array.Exists(ranked, next => FiberNodePatcher.InlineWriteOf(next) == write);
        }

        private static void Toggle(ReconcilerContext ctx, VisualElement element, string cls, bool on)
            => StyleVariantPayload.Apply(element, new[] { cls }, on, StyleLayerPriority.Pose, ctx);

        private static bool Contests(string[] own, string[] pose)
        {
            if (pose.Length == 0 || own.Length == 0) return false;
            // What a class of a stylesheet writes can turn on a state, and on where the element comes to be.
            if (Array.Exists(own, IsOfSheets) || Array.Exists(pose, IsOfSheets)) return true;
            if (Array.Exists(own, FiberNodePatcher.IsVariantToken)) return true;
            if (Array.Exists(own, IsRead) && Array.Exists(pose, IsRead)) return true;
            return FiberNodePatcher.LonghandsOf(own).Overlaps(FiberNodePatcher.LonghandsOf(pose));
        }

        // Whether cls is read by a class pass or binds a custom property, so that no longhand tells what it writes.
        private static bool IsRead(string cls)
        {
            var core = StyleArbitraryValueResolver.StripImportant(cls, out _);
            return StyleVariantPayload.IsVariantGateToken(core) || StyleCustomPropertyClass.IsBound(core);
        }
    }
}
