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
    internal static class MotionPoseSheets
    {
        internal const string SheetName = "velvet-motion-pose";

        private const string MarkPrefix = "velvet-motion-mark-";

        // Added to the specificity of the rule copied, over what a selector reaches by its own parts.
        private const int PoseRank = 1 << 16;
        private const int ExitRank = 2 << 16;
        private const int PartRank = 3 << 16;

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
            public string[] Pose = Array.Empty<string>();
            public string[] Exits = Array.Empty<string>();
            // Those of the pose, then those of the exit.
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

        // Has the classes of the pose a Motion shows rank over its own, where stylesheets alone know both. Another pose's would
        // rank with them where the Motion's own className names one.
        internal static void RankPose(VisualElement element, string[]? own, string[] shown)
        {
            if (!Builds) return;
            var ranked = own != null && Array.Exists(own, StyleTransitionHold.Moved.IsKnownToSheetsAlone)
                ? shown.Where(StyleTransitionHold.Moved.IsKnownToSheetsAlone).Select(Listed).Distinct().ToArray()
                : Array.Empty<string>();
            if (ranked.Length == 0 && !s_held.TryGetValue(element, out _)) return;
            var held = s_held.GetOrCreateValue(element);
            if (ranked.SequenceEqual(held.Pose)) return;
            held.Pose = ranked;
            Attach(element, held);
        }

        // Has the classes an exit goes to rank over the pose it leaves, which stays for the values the exit omits.
        internal static void RankExit(VisualElement element, IEnumerable<string> resting, string[] exit)
        {
            if (!Builds) return;
            var ranked = resting.Any(StyleTransitionHold.Moved.IsKnownToSheetsAlone)
                ? exit.Where(StyleTransitionHold.Moved.IsKnownToSheetsAlone).Select(Listed).ToArray()
                : Array.Empty<string>();
            if (ranked.Length == 0 && !s_held.TryGetValue(element, out _)) return;
            var held = s_held.GetOrCreateValue(element);
            if (ranked.SequenceEqual(held.Exits)) return;
            held.Exits = ranked;
            Attach(element, held);
        }

        // For an element that shows its pose again.
        internal static void EndExit(VisualElement element) => RankExit(element, Array.Empty<string>(), Array.Empty<string>());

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
            BorderPreflight.WatchSheets(element, self: true);
            var (wanted, marks) = (new List<StyleSheet>(), new List<string>());
            Want("pose", held.Pose, PoseRank);
            Want("exit", held.Exits, ExitRank);
            if (wanted.SequenceEqual(held.Ranked)) return;
            Detach(element, held.Ranked);
            foreach (var mark in held.Marks) element.RemoveFromClassList(mark);
            (held.Ranked, held.Marks) = (wanted, marks);
            foreach (var sheet in wanted) element.styleSheets.Add(sheet);
            foreach (var mark in marks) element.AddToClassList(mark);

            void Want(string kind, string[] classes, int rank)
            {
                if (classes.Length == 0) return;
                var mark = MarkOf(kind + " " + string.Join(" ", classes));
                wanted.AddRange(CopiesFor(element, mark, source => Copy(source, classes, mark, rank, null)));
                marks.Add(mark);
            }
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
