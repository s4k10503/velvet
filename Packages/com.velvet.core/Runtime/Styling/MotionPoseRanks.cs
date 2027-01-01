#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // Ranks the classes of the pose a Motion shows above its own, at rest as while it plays: Framer Motion writes the value
    // of a pose into the style attribute, where no class and no style of the element's own outranks it. Two classes only
    // stylesheets know are ranked by MotionPoseSheets.
    //
    // A pose ranks only where something of the element's own writes what it writes. The classes that rank are the ones the
    // class sync wrote for a pose, less those a play took off the element since.
    internal static class MotionPoseRanks
    {
        private sealed class Ranks
        {
            // What the class sync last wrote that is no class of the Motion's own, or is one its pose names too.
            public string[] Pose = Array.Empty<string>();
            public bool Contested;
            // Whether those only stylesheets know rank too.
            public bool Sheets;
            public string[] Ranked = Array.Empty<string>();
        }

        private static readonly ConditionalWeakTable<VisualElement, Ranks> s_ranks = new();

        // For the class sync, which wrote classes on element.
        internal static void Written(ReconcilerContext ctx, VisualElement element, string[] classes)
        {
            if (ctx.MotionNodes.GetValueOrDefault(element) is not { Variants: not null } node)
            {
                if (s_ranks.TryGetValue(element, out var left)) Rank(ctx, element, left, Array.Empty<string>());
                return;
            }
            Note(ctx, element, node, classes);
        }

        // Apart from Written, as MotionPoseSheets.NotePose is from PoseWritten.
        private static void Note(ReconcilerContext ctx, VisualElement element, MotionNode node, string[] classes)
        {
            classes = StyleThemeTokens.Decide(classes);
            var own = StyleThemeTokens.Decide(node.ClassNames ?? Array.Empty<string>());
            var resting = StyleThemeTokens.Decide(ctx.MotionAppliedClasses.GetValueOrDefault(element).VariantClasses ?? Array.Empty<string>());
            var pose = Array.FindAll(classes, cls => Array.IndexOf(own, cls) < 0 || Array.IndexOf(resting, cls) >= 0);
            if (!s_ranks.TryGetValue(element, out var ranks))
            {
                if (pose.Length == 0) return;
                ranks = s_ranks.GetOrCreateValue(element);
            }
            ranks.Pose = WithoutVariants(pose);
            ranks.Contested = ranks.Sheets || Contests(own, ranks.Pose);
            Follow(ctx, element, ranks);
        }

        // For a payload of a variant, the element's own or its container's, about to be put on element.
        internal static void Contest(ReconcilerContext? ctx, VisualElement element, long priority, bool on)
        {
            if (!on || ctx == null) return;
            if (StyleLayerPriority.IsPose(priority) || StyleLayerPriority.IsGesture(priority)) return;
            if (!s_ranks.TryGetValue(element, out var ranks) || ranks.Contested) return;
            ranks.Contested = true;
            Follow(ctx, element, ranks);
        }

        // For a class of the pose only stylesheets know that writes what an inline value of the element's own does.
        internal static void ContestSheets(ReconcilerContext ctx, VisualElement element)
        {
            if (!s_ranks.TryGetValue(element, out var ranks) || ranks.Sheets) return;
            (ranks.Sheets, ranks.Contested) = (true, true);
            Follow(ctx, element, ranks);
        }

        // For a play, which took cls off element or put it back.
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

        internal static void Forget(VisualElement element) => s_ranks.Remove(element);

        private static void Follow(ReconcilerContext ctx, VisualElement element, Ranks ranks)
            => Rank(ctx, element, ranks, ranks.Contested
                ? Array.FindAll(ranks.Pose, cls => MayRank(ranks, cls) && IsOn(element, cls))
                : Array.Empty<string>());

        private static bool MayRank(Ranks ranks, string cls)
            => ranks.Sheets || !StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls);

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

        // A variant of a pose ranks as the variant it is, and so does the plain class it stands over.
        private static string[] WithoutVariants(string[] pose)
        {
            var variants = Array.FindAll(pose, FiberNodePatcher.IsVariantToken);
            if (variants.Length == 0) return pose;
            var over = FiberNodePatcher.LonghandsOf(Array.ConvertAll(variants, StyleVariantPayload.PayloadOf));
            return Array.FindAll(pose, cls => !FiberNodePatcher.IsVariantToken(cls)
                && !FiberNodePatcher.LonghandsOf(new[] { cls }).Overlaps(over));
        }

        private static bool Contests(string[] own, string[] pose)
        {
            if (pose.Length == 0 || own.Length == 0) return false;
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
