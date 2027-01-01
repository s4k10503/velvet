#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // Runtime-built copies of the rules an application's stylesheets hold for a class of a Motion's pose, attached to the
    // Motion's element. Two classes of an application on one element are ordered by its stylesheets, where a pose shows
    // over the Motion's own classes and an exit's over the pose it leaves; and a play moves the values of one class apart,
    // where a class list holds or drops them together. A copy ranks above every rule of an application's, and one of some
    // of a class's values is listed under a class of its own.
    //
    // What ranks follows the class writes themselves: the class sync (PoseWritten), a play's (StyleAnimationClassUtils) and
    // a gesture's (StyleVariantPayload) each tell what they wrote, and what they tell of is all that ranks.
    internal static class MotionPoseSheets
    {
        internal const string SheetName = "velvet-motion-pose";

        private const string MarkPrefix = "velvet-motion-mark-";

        // Added to the specificity of the rule copied, over what a selector reaches by its own parts.
        private const int PoseRank = 1 << 16;
        private const int GestureRank = 2 << 16;
        private const int ExitRank = 3 << 16;
        private const int PartRank = 4 << 16;

        private static readonly PropertyInfo? s_rules = EngineMember.StyleSheetRules.ResolveProperty();
        private static readonly PropertyInfo? s_properties = EngineMember.StyleRuleProperties.ResolveProperty();
        private static readonly PropertyInfo? s_name = EngineMember.StylePropertyName.ResolveProperty();
        private static readonly PropertyInfo? s_complex = EngineMember.StyleRuleComplexSelectors.ResolveProperty();
        private static readonly PropertyInfo? s_simple = EngineMember.StyleComplexSelectorSelectors.ResolveProperty();
        private static readonly PropertyInfo? s_specificity = EngineMember.StyleComplexSelectorSpecificity.ResolveProperty();
        private static readonly PropertyInfo? s_relationship = EngineMember.StyleSelectorPreviousRelationship.ResolveProperty();
        private static readonly PropertyInfo? s_parts = EngineMember.StyleSelectorParts.ResolveProperty();
        private static readonly PropertyInfo? s_partValue = EngineMember.StyleSelectorPartValue.ResolveProperty();
        private static readonly PropertyInfo? s_partType = EngineMember.StyleSelectorPartType.ResolveProperty();
        private static readonly MethodInfo? s_createClass = EngineMember.StyleSelectorPartCreateClass.ResolveMethod();
        private static readonly MethodInfo? s_setProperties = EngineMember.StyleRuleSetProperties.ResolveMethod();
        private static readonly MethodInfo? s_setSelectors = EngineMember.StyleRuleSetSelectors.ResolveMethod();
        private static readonly MethodInfo? s_setRules = EngineMember.StyleSheetSetRules.ResolveMethod();
        private static readonly FieldInfo? s_imports = EngineMember.StyleSheetImports.ResolveField();
        private static readonly MethodInfo? s_flatten = EngineMember.StyleSheetFlattenImports.ResolveMethod();

        private static readonly Type? s_builderType = EngineMember.StyleSheetBuilderConstruct.ResolveType();
        private static readonly MethodInfo? s_beginRule = EngineMember.StyleSheetBuilderBeginRule.ResolveMethod();
        private static readonly MethodInfo? s_beginSelector = EngineMember.StyleSheetBuilderBeginComplexSelector.ResolveMethod();
        private static readonly MethodInfo? s_addSelector = EngineMember.StyleSheetBuilderAddSimpleSelector.ResolveMethod();
        private static readonly MethodInfo? s_endSelector = EngineMember.StyleSheetBuilderEndComplexSelector.ResolveMethod();
        private static readonly MethodInfo? s_endRule = EngineMember.StyleSheetBuilderEndRule.ResolveMethod();

        internal static bool Builds { get; } = new MemberInfo?[]
        {
            s_rules, s_properties, s_name, s_complex, s_simple, s_specificity, s_relationship, s_parts, s_partValue, s_partType,
            s_createClass, s_setProperties, s_setSelectors, s_setRules, s_imports, s_flatten, s_builderType, s_beginRule,
            s_beginSelector, s_addSelector, s_endSelector, s_endRule,
        }.All(static member => member != null);

        private sealed class Held
        {
            // The pose the class sync last wrote.
            public string[] Written = Array.Empty<string>();
            public ReconcilerContext? Context;
            // The Motion's own className, and whether it names a class only stylesheets know.
            public string[] Own = Array.Empty<string>();
            public bool OwnSheets;
            // Those on the element for a pose, for a gesture and for an exit under way: of the classes only stylesheets know,
            // and beside one of those in the className of the bundled ones.
            public readonly List<string> Poses = new();
            public readonly List<(long Priority, string Class)> Gestures = new();
            public readonly List<string> Exits = new();
            public List<StyleSheet> Ranked = new();
            // What lists them.
            public List<string> Marks = new();
            // By the class each stands for.
            public readonly Dictionary<string, Part> Parts = new(StringComparer.Ordinal);
            public EventCallback<AttachToPanelEvent>? OnAttached;
        }

        private sealed record Part(string Mark, List<StyleSheet> Sheets, StyleLonghandSet Only, bool Filter);

        private static readonly ConditionalWeakTable<VisualElement, Held> s_held = new();

        // The copies made of each source, by what each was made for, until the source's content changes.
        private sealed class Copies
        {
            public int ContentHash;
            public readonly Dictionary<string, StyleSheet?> Made = new(StringComparer.Ordinal);

            // Those of an earlier content among them, which an element can still hold.
            public readonly List<StyleSheet> All = new();
        }

        private static readonly List<(WeakReference<StyleSheet> Source, Copies Copies)> s_sources = new();

        // Destroys the copies of a stylesheet that no longer exists.
        private static void DestroyOrphans()
        {
            for (var i = s_sources.Count - 1; i >= 0; i--)
            {
                if (s_sources[i].Source.TryGetTarget(out var source) && source != null) continue;
                foreach (var sheet in s_sources[i].Copies.All) RadiusWatchSheets.Destroy(sheet);
                s_sources.RemoveAt(i);
            }
        }

        private static readonly ConditionalWeakTable<StyleSheet, Copies> s_copies = new();

        // The class an element shows a copy by, for what the copy was made for: a copy reaches the elements below its own too.
        private static readonly Dictionary<string, string> s_marks = new(StringComparer.Ordinal);

        private static string MarkOf(string key)
        {
            if (!s_marks.TryGetValue(key, out var mark)) s_marks[key] = mark = MarkPrefix + s_marks.Count;
            return mark;
        }

        private static int s_made;

        private static int s_batches;
        private static readonly HashSet<VisualElement> s_moved = new();

        // Leaves what the writes of a swap rank to its end (EndBatch).
        internal static void BeginBatch() => s_batches++;

        internal static void EndBatch()
        {
            if (--s_batches > 0 || s_moved.Count == 0) return;
            var moved = s_moved.ToArray();
            s_moved.Clear();
            foreach (var element in moved) Follow(element);
        }

        // For the class sync, which writes the pose ctx records element at rest in. A play shows another one meanwhile, and
        // a sync that leaves the pose as it was leaves what that play ranks. changed: whether it moved a class.
        internal static void PoseWritten(ReconcilerContext ctx, VisualElement element, bool changed)
        {
            if (!Builds) return;
            if (ctx.MotionNodes.TryGetValue(element, out var node)) NotePose(ctx, element, node, changed);
        }

        // Apart from PoseWritten, which each element patched comes to and none may allocate in (RetextAllocationTests).
        private static void NotePose(ReconcilerContext ctx, VisualElement element, MotionNode node, bool changed)
        {
            var own = node.ClassNames ?? Array.Empty<string>();
            var pose = ctx.MotionAppliedClasses.TryGetValue(element, out var resting) ? resting.VariantClasses : Array.Empty<string>();
            if (!s_held.TryGetValue(element, out var held))
            {
                if (!changed && !Array.Exists(pose, cls => Array.IndexOf(own, cls) >= 0)) return;
                if (pose.Length == 0) return;
                if (!Array.Exists(pose, StyleTransitionHold.Moved.IsKnownToSheetsAlone)
                    && !Array.Exists(own, StyleTransitionHold.Moved.IsKnownToSheetsAlone)) return;
                held = Hold(element);
            }
            if (changed) NoteOwn(held, ctx, own);
            if (!held.Written.SequenceEqual(pose))
            {
                foreach (var cls in held.Written) held.Poses.Remove(Listed(cls));
                foreach (var cls in pose) AddOnce(held, held.Poses, cls);
                held.Written = pose;
            }
            Follow(element);
        }

        // For a class a play puts on element. leaves: it is of the pose an exit has come to.
        internal static bool Added(ReconcilerContext? ctx, VisualElement element, string cls, long priority, bool leaves)
        {
            if (!Builds || ctx == null) return false;
            if (ctx.MotionNodes.GetValueOrDefault(element) is not { Variants: not null } node) return false;
            if (!s_held.TryGetValue(element, out var held))
            {
                if (!StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls)) return false;
                held = Hold(element);
                NoteOwn(held, ctx, node.ClassNames ?? Array.Empty<string>());
            }
            if (leaves)
            {
                AddOnce(held, held.Exits, cls);
                return true;
            }
            // What is put back at rest is the Motion's own but for what its pose names.
            var resting = ctx.MotionAppliedClasses.GetValueOrDefault(element).VariantClasses ?? Array.Empty<string>();
            if (priority == StyleLayerPriority.Animation || Array.IndexOf(resting, cls) >= 0) AddOnce(held, held.Poses, cls);
            return true;
        }

        internal static bool Removed(VisualElement element, string cls)
        {
            if (!s_held.TryGetValue(element, out var held)) return false;
            cls = Listed(cls);
            return held.Poses.Remove(cls) | held.Exits.Remove(cls);
        }

        // For the classes of the Motion's own that stay on element as a pose naming them too is taken off.
        internal static void LeftToOwn(VisualElement element, string[] classes)
        {
            var ranks = false;
            foreach (var cls in classes) ranks |= Removed(element, cls);
            if (ranks) Follow(element);
        }

        // For the classes a variant or a gesture puts on element or takes off; a gesture's alone rank.
        internal static void Gestured(ReconcilerContext? ctx, VisualElement element, string?[] classes, bool on, long priority)
        {
            if (!Builds || !StyleLayerPriority.IsGesture(priority) || ctx?.MotionNodes.ContainsKey(element) != true) return;
            s_held.TryGetValue(element, out var held);
            foreach (var cls in classes)
            {
                if (cls == null) continue;
                if (held == null && !StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls)) continue;
                if (!IsOfASheet(cls)) continue;
                held ??= Hold(element);
                held.Gestures.Remove((priority, Listed(cls)));
                if (on) held.Gestures.Add((priority, Listed(cls)));
            }
            Follow(element);
        }

        private static Held Hold(VisualElement element) => s_held.GetOrCreateValue(element);

        private static void NoteOwn(Held held, ReconcilerContext ctx, string[] own)
        {
            (held.Context, held.Own) = (ctx, own);
            held.OwnSheets = Array.Exists(own, StyleTransitionHold.Moved.IsKnownToSheetsAlone);
        }

        private static bool IsOfASheet(string cls)
            => StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls) || StyleUtilityProperties.TryGet(Listed(cls), out _);

        private static void AddOnce(Held held, List<string> classes, string cls)
        {
            if (held.OwnSheets ? !IsOfASheet(cls) : !StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls)) return;
            cls = Listed(cls);
            if (!classes.Contains(cls)) classes.Add(cls);
        }

        // Has element show the copies what was written on it asks for.
        internal static void Follow(VisualElement element)
        {
            if (!s_held.TryGetValue(element, out var held)) return;
            if (s_batches > 0) s_moved.Add(element);
            else Attach(element, held);
        }

        // Takes the copies element shows from the stylesheets above it again, which changed.
        internal static void Refresh(VisualElement element)
        {
            if (!s_held.TryGetValue(element, out var held)) return;
            Attach(element, held);
            foreach (var (cls, part) in held.Parts.ToArray()) ShowPart(element, cls, part.Only, part.Filter);
        }

        private static string Listed(string cls) => StyleArbitraryValueResolver.StripImportant(cls, out _);

        private static void Attach(VisualElement element, Held held)
        {
            if (held.OnAttached == null)
            {
                held.OnAttached = _ => Attach(element, held);
                element.RegisterCallback(held.OnAttached);
            }
            // The stylesheets above it are not known before.
            if (element.panel == null) return;
            var (wanted, marks) = (new List<StyleSheet>(), new List<string>());
            // Each ranks over what it would otherwise be ordered with by the stylesheets.
            var poses = OverOwn(element, held, held.Poses);
            Want("pose", poses, PoseRank);
            if (poses.Count > 0) Want("gesture", held.Gestures.Select(static gesture => gesture.Class), GestureRank);
            Want("exit", held.Poses.Count > 0 ? held.Exits : OverOwn(element, held, held.Exits), ExitRank);
            if (wanted.SequenceEqual(held.Ranked)) return;
            Detach(element, held.Ranked);
            foreach (var mark in held.Marks) element.RemoveFromClassList(mark);
            (held.Ranked, held.Marks) = (wanted, marks);
            foreach (var sheet in wanted) element.styleSheets.Add(sheet);
            foreach (var mark in marks) element.AddToClassList(mark);

            void Want(string kind, IEnumerable<string> listed, int rank)
            {
                var classes = listed.Distinct().OrderBy(static cls => cls, StringComparer.Ordinal).ToArray();
                if (classes.Length == 0) return;
                BorderPreflight.WatchSheets(element, self: true);
                var mark = MarkOf(kind + " " + string.Join(" ", classes));
                wanted.AddRange(CopiesFor(element, mark, source => Copy(source, classes, mark, rank, null)));
                marks.Add(mark);
            }
        }

        // Those of classes that write what a class of the Motion's own does, none that an important one of its own does. Has
        // MotionPoseRanks rank those that write what an inline value of its own does, which no stylesheet covers.
        private static List<string> OverOwn(VisualElement element, Held held, List<string> classes)
        {
            var over = new List<string>();
            if (classes.Count == 0) return over;
            var (sheets, inline, important) = (StyleLonghandSet.Empty, StyleLonghandSet.Empty, StyleLonghandSet.Empty);
            var unread = false;
            foreach (var cls in held.Own)
            {
                if (StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls))
                {
                    var longhands = StyleTransitionHold.Moved.LonghandsAlone(element, cls);
                    unread |= longhands == null;
                    sheets = sheets.Union(longhands ?? StyleLonghandSet.Empty);
                    continue;
                }
                var written = FiberNodePatcher.LonghandsOf(new[] { StyleVariantPayload.PayloadOf(cls) });
                if (cls.StartsWith("!", StringComparison.Ordinal)) important = important.Union(written);
                else if (FiberNodePatcher.IsInlineResolved(cls)) inline = inline.Union(written);
                else sheets = sheets.Union(written);
            }
            foreach (var cls in classes)
            {
                var written = StyleUtilityProperties.TryGet(cls, out var rule) ? rule.Properties
                    : StyleTransitionHold.Moved.LonghandsAlone(element, cls);
                if (written is not { } longhands)
                {
                    if (held.OwnSheets) over.Add(cls);
                    continue;
                }
                if (longhands.Overlaps(important)) continue;
                if (unread || longhands.Overlaps(sheets)) over.Add(cls);
                if (!longhands.Overlaps(inline) || held.Context == null) continue;
                if (StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls)) MotionPoseRanks.ContestSheets(held.Context, element);
            }
            return over;
        }

        // Shows the values of cls that only names and none other of it, whether or not the class is listed; filter: its
        // filter with them. Returns whether it can.
        internal static bool ShowPart(VisualElement element, string cls, StyleLonghandSet only, bool filter = false)
        {
            if (!Builds || element.panel == null) return false;
            BorderPreflight.WatchSheets(element, self: true);
            cls = Listed(cls);
            var mark = MarkOf(cls + "|" + filter + "|" + string.Join(",", Enumerable.Range(0, StyleUtilityProperties.LonghandCount)
                .Where(i => only.Contains((StyleLonghand)i))));
            var sheets = CopiesFor(element, mark, source => Copy(source, new[] { cls }, mark, PartRank, (only, filter)));
            var held = s_held.GetOrCreateValue(element);
            var shown = held.Parts.GetValueOrDefault(cls);
            if (shown?.Mark == mark && shown.Sheets.SequenceEqual(sheets)) return sheets.Count > 0;
            HidePart(element, cls);
            // Kept where nothing above declares one, for a stylesheet that comes to.
            held.Parts[cls] = new Part(mark, sheets, only, filter);
            foreach (var sheet in sheets) element.styleSheets.Add(sheet);
            element.AddToClassList(mark);
            return sheets.Count > 0;
        }

        internal static void HidePart(VisualElement element, string cls)
        {
            if (!s_held.TryGetValue(element, out var held) || !held.Parts.Remove(Listed(cls), out var part)) return;
            element.RemoveFromClassList(part.Mark);
            Detach(element, part.Sheets);
        }

        internal static void Forget(VisualElement element)
        {
            if (!s_held.TryGetValue(element, out var held)) return;
            s_held.Remove(element);
            s_moved.Remove(element);
            if (held.OnAttached != null) element.UnregisterCallback(held.OnAttached);
            foreach (var mark in held.Marks) element.RemoveFromClassList(mark);
            Detach(element, held.Ranked);
            foreach (var part in held.Parts.Values)
            {
                element.RemoveFromClassList(part.Mark);
                Detach(element, part.Sheets);
            }
        }

        private static void Detach(VisualElement element, List<StyleSheet> sheets)
        {
            // The engine refuses a destroyed stylesheet where one is removed, so the others are put back in their order.
            if (sheets.Exists(static sheet => sheet == null))
            {
                var keep = new List<StyleSheet>();
                for (var i = 0; i < element.styleSheets.count; i++)
                {
                    if (element.styleSheets[i] != null) keep.Add(element.styleSheets[i]);
                }
                element.styleSheets.Clear();
                foreach (var sheet in keep) element.styleSheets.Add(sheet);
            }
            foreach (var sheet in sheets)
            {
                if (sheet != null) element.styleSheets.Remove(sheet);
            }
        }

        // The copy of each stylesheet above element that has one, in the order they apply.
        private static List<StyleSheet> CopiesFor(VisualElement element, string key, Func<StyleSheet, StyleSheet?> copy)
        {
            DestroyOrphans();
            var holders = new List<VisualElement>();
            for (var holder = element; holder != null; holder = holder.hierarchy.parent) holders.Add(holder);
            holders.Reverse();
            var copies = new List<StyleSheet>();
            foreach (var holder in holders)
            {
                for (var i = 0; i < holder.styleSheets.count; i++) Add(holder.styleSheets[i]);
            }
            return copies;

            void Add(StyleSheet source)
            {
                if (source == null || !StyleSheetClassRules.IsApplications(source)) return;
                foreach (var imported in VelvetStyleUtilities.ImportsOf(source)) Add(imported);
                if (!s_copies.TryGetValue(source, out var made))
                {
                    s_copies.Add(source, made = new Copies());
                    s_sources.Add((new WeakReference<StyleSheet>(source), made));
                }
                if (made.ContentHash != source.contentHash)
                {
                    made.ContentHash = source.contentHash;
                    made.Made.Clear();
                }
                if (!made.Made.TryGetValue(key, out var sheet) || (sheet is not null && sheet == null))
                {
                    made.Made[key] = sheet = copy(source);
                    if (sheet != null) made.All.Add(sheet);
                }
                if (sheet != null && !copies.Contains(sheet)) copies.Add(sheet);
            }
        }

        // source's rules for classes, ranked rank higher, for an element that lists mark; those of only's values, and for mark
        // in place of the class copied, where it is given.
        private static StyleSheet? Copy(StyleSheet source, string[] classes, string mark, int rank,
            (StyleLonghandSet Longhands, bool Filter)? only)
        {
            var kept = new List<(int Index, object[] Selectors, Array? Properties)>();
            var rules = (Array)s_rules!.GetValue(source);
            for (var i = 0; i < rules.Length; i++)
            {
                var rule = rules.GetValue(i)!;
                var selectors = ((Array)s_complex!.GetValue(rule)).Cast<object>()
                    .Select(complex => Selector(complex, classes, (mark, only != null), rank)).OfType<object>().ToArray();
                if (selectors.Length == 0) continue;
                var properties = only is { } named ? PropertiesOf(rule, named) : null;
                if (properties?.Length == 0) continue;
                kept.Add((i, selectors, properties));
            }
            if (kept.Count == 0) return null;
            // A value's handle is an index into its stylesheet, so the copy keeps the source's.
            var sheet = UnityEngine.Object.Instantiate(source);
            sheet.name = SheetName;
            sheet.hideFlags = HideFlags.HideAndDontSave;
            s_imports!.SetValue(sheet, Array.CreateInstance(s_imports.FieldType.GetElementType()!, 0));
            s_flatten!.Invoke(sheet, null);
            var copied = (Array)s_rules.GetValue(sheet);
            var left = Array.CreateInstance(copied.GetType().GetElementType()!, kept.Count);
            for (var i = 0; i < kept.Count; i++)
            {
                var (index, selectors, properties) = kept[i];
                var rule = copied.GetValue(index)!;
                var array = Array.CreateInstance(selectors[0].GetType(), selectors.Length);
                Array.Copy(selectors, array, selectors.Length);
                s_setSelectors!.Invoke(rule, new object[] { array });
                if (properties != null) s_setProperties!.Invoke(rule, new object[] { properties });
                left.SetValue(rule, i);
            }
            s_setRules!.Invoke(sheet, new object[] { left });
            // The engine caches the styles it computes under this and the index of each rule matched, and Instantiate keeps the
            // source's.
            sheet.contentHash = unchecked(source.contentHash + (++s_made * 486187739));
            return sheet;
        }

        // The declarations of rule that write one of only. Parts is asked ahead whether one writes on both sides of it, and a
        // stylesheet edited since can hold one that does, which both sides then show.
        private static Array PropertiesOf(object rule, (StyleLonghandSet Longhands, bool Filter) only)
        {
            var all = (Array)s_properties!.GetValue(rule);
            var kept = new List<object>();
            foreach (var property in all)
            {
                if (s_name!.GetValue(property) is not string name) continue;
                var longhands = MotionNativeTransitionGuard.LonghandsNamed(name);
                if (name == "filter" ? only.Filter : longhands.Overlaps(only.Longhands))
                {
                    kept.Add(property);
                }
            }
            var array = Array.CreateInstance(all.GetType().GetElementType()!, kept.Count);
            for (var i = 0; i < kept.Count; i++) array.SetValue(kept[i], i);
            return array;
        }

        // Whether a part of what cls writes on element can be shown apart: no declaration of it writes on both sides of only.
        internal static bool Parts(VisualElement element, string cls, StyleLonghandSet only)
        {
            if (!Builds || element.panel == null) return false;
            cls = Listed(cls);
            for (var holder = element; holder != null; holder = holder.hierarchy.parent)
            {
                for (var i = 0; i < holder.styleSheets.count; i++)
                {
                    if (Straddles(holder.styleSheets[i])) return false;
                }
            }
            return true;

            bool Straddles(StyleSheet sheet)
            {
                if (sheet == null || !StyleSheetClassRules.IsApplications(sheet)) return false;
                if (VelvetStyleUtilities.ImportsOf(sheet).Exists(Straddles)) return true;
                foreach (var rule in (Array)s_rules!.GetValue(sheet))
                {
                    if (!((Array)s_complex!.GetValue(rule)).Cast<object>().Any(complex => Names(complex, cls))) continue;
                    foreach (var property in (Array)s_properties!.GetValue(rule))
                    {
                        if (s_name!.GetValue(property) is not string name) continue;
                        var longhands = MotionNativeTransitionGuard.LonghandsNamed(name);
                        if (longhands.Overlaps(only) && longhands.Union(only) != only) return true;
                    }
                }
                return false;
            }
        }

        private static bool Names(object complex, string cls)
        {
            var selectors = (Array)s_simple!.GetValue(complex);
            return selectors.Length > 0 && ((Array)s_parts!.GetValue(selectors.GetValue(selectors.Length - 1)))
                .Cast<object>().Any(part => IsClass(part, cls));
        }

        private static bool IsClass(object part, string cls)
            => s_partType!.GetValue(part)?.ToString() == "Class" && (string?)s_partValue!.GetValue(part) == cls;

        // Null where the last compound of complex asks for none of classes.
        private static object? Selector(object complex, string[] classes, (string Mark, bool InPlace) shown, int rank)
        {
            if (!Array.Exists(classes, cls => Names(complex, cls))) return null;
            var builder = Activator.CreateInstance(s_builderType!)!;
            var rule = s_beginRule!.Invoke(builder, new object[] { 0 });
            s_beginSelector!.Invoke(builder, new object[] { (int)s_specificity!.GetValue(complex) + rank });
            var simples = (Array)s_simple!.GetValue(complex);
            for (var i = 0; i < simples.Length; i++)
            {
                var simple = simples.GetValue(i)!;
                var parts = (Array)((Array)s_parts!.GetValue(simple)).Clone();
                if (i == simples.Length - 1) parts = Marked(parts, classes, shown);
                s_addSelector!.Invoke(builder, new[] { parts, s_relationship!.GetValue(simple) });
            }
            s_endSelector!.Invoke(builder, null);
            s_endRule!.Invoke(builder, null);
            return ((Array)s_complex!.GetValue(rule)).GetValue(0);
        }

        private static Array Marked(Array parts, string[] classes, (string Mark, bool InPlace) shown)
        {
            var mark = s_createClass!.Invoke(null, new object[] { shown.Mark });
            if (!shown.InPlace)
            {
                var wider = Array.CreateInstance(parts.GetType().GetElementType()!, parts.Length + 1);
                Array.Copy(parts, wider, parts.Length);
                wider.SetValue(mark, parts.Length);
                return wider;
            }
            for (var i = 0; i < parts.Length; i++)
            {
                if (Array.Exists(classes, cls => IsClass(parts.GetValue(i)!, cls)))
                {
                    parts.SetValue(mark, i);
                }
            }
            return parts;
        }
    }
}
