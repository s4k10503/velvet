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

        private const string PoseMark = "velvet-motion-pose";
        private const string PartPrefix = "velvet-motion-part-";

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
            public string[] Poses = Array.Empty<string>();
            public string[] Exits = Array.Empty<string>();
            // Those of the poses, then those of the exit.
            public readonly List<StyleSheet> Ranked = new();
            // By the class each stands for.
            public readonly Dictionary<string, (string Mark, List<StyleSheet> Sheets)> Parts = new(StringComparer.Ordinal);
            public EventCallback<AttachToPanelEvent>? OnAttached;
        }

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

        private static readonly Dictionary<string, string> s_partMarks = new(StringComparer.Ordinal);

        // Has the classes of a Motion's poses rank over its own, where stylesheets alone know both.
        internal static void RankPoses(VisualElement element, MotionNode node)
        {
            if (!Builds) return;
            var ranked = node.Variants != null && node.ClassNames != null
                && Array.Exists(node.ClassNames, StyleTransitionHold.Moved.IsKnownToSheetsAlone)
                ? node.Variants.Values.SelectMany(static pose => V.ParseClassNames(pose.ClassName))
                    .Where(StyleTransitionHold.Moved.IsKnownToSheetsAlone).Distinct().ToArray()
                : Array.Empty<string>();
            if (ranked.Length == 0 && !s_held.TryGetValue(element, out _)) return;
            var held = s_held.GetOrCreateValue(element);
            if (ranked.SequenceEqual(held.Poses)) return;
            held.Poses = ranked;
            Attach(element, held);
        }

        // Has the classes an exit goes to rank over the pose it leaves, which stays for the values the exit omits.
        internal static void RankExit(VisualElement element, IEnumerable<string> resting, string[] exit)
        {
            if (!Builds) return;
            var ranked = resting.Any(StyleTransitionHold.Moved.IsKnownToSheetsAlone)
                ? Array.FindAll(exit, StyleTransitionHold.Moved.IsKnownToSheetsAlone)
                : Array.Empty<string>();
            if (ranked.Length == 0 && !s_held.TryGetValue(element, out _)) return;
            var held = s_held.GetOrCreateValue(element);
            if (ranked.SequenceEqual(held.Exits)) return;
            held.Exits = ranked;
            Attach(element, held);
        }

        private static void Attach(VisualElement element, Held held)
        {
            if (held.OnAttached == null)
            {
                held.OnAttached = _ => Attach(element, held);
                element.RegisterCallback(held.OnAttached);
            }
            // The stylesheets above it are not known before.
            if (element.panel == null) return;
            var wanted = new List<StyleSheet>();
            if (held.Poses.Length > 0)
            {
                wanted.AddRange(CopiesFor(element, "pose " + string.Join(" ", held.Poses),
                    source => Copy(source, held.Poses, mark: null, PoseRank, null)));
            }
            if (held.Exits.Length > 0)
            {
                wanted.AddRange(CopiesFor(element, "exit " + string.Join(" ", held.Exits),
                    source => Copy(source, held.Exits, mark: null, ExitRank, null)));
            }
            if (wanted.SequenceEqual(held.Ranked)) return;
            Detach(element, held.Ranked);
            held.Ranked.Clear();
            held.Ranked.AddRange(wanted);
            foreach (var sheet in wanted) element.styleSheets.Add(sheet);
            element.EnableInClassList(PoseMark, wanted.Count > 0);
        }

        // Shows the values of cls that only names and none other of it, whether or not the class is listed; filter: its
        // filter with them. Returns whether it can.
        internal static bool ShowPart(VisualElement element, string cls, StyleLonghandSet only, bool filter = false)
        {
            if (!Builds || element.panel == null) return false;
            var key = cls + "|" + filter + "|" + string.Join(",", Enumerable.Range(0, StyleUtilityProperties.LonghandCount)
                .Where(i => only.Contains((StyleLonghand)i)));
            if (!s_partMarks.TryGetValue(key, out var mark)) s_partMarks[key] = mark = PartPrefix + s_partMarks.Count;
            var sheets = CopiesFor(element, mark, source => Copy(source, new[] { cls }, mark, PartRank, (only, filter)));
            if (sheets.Count == 0) return false;
            if (s_held.TryGetValue(element, out var held) && held.Parts.TryGetValue(cls, out var shown) && shown.Mark == mark)
            {
                return true;
            }
            HidePart(element, cls);
            s_held.GetOrCreateValue(element).Parts[cls] = (mark, sheets);
            foreach (var sheet in sheets) element.styleSheets.Add(sheet);
            element.AddToClassList(mark);
            return true;
        }

        internal static void HidePart(VisualElement element, string cls)
        {
            if (!s_held.TryGetValue(element, out var held) || !held.Parts.Remove(cls, out var part)) return;
            element.RemoveFromClassList(part.Mark);
            Detach(element, part.Sheets);
        }

        internal static void Forget(VisualElement element)
        {
            if (!s_held.TryGetValue(element, out var held)) return;
            s_held.Remove(element);
            if (held.OnAttached != null) element.UnregisterCallback(held.OnAttached);
            element.RemoveFromClassList(PoseMark);
            Detach(element, held.Ranked);
            foreach (var (mark, sheets) in held.Parts.Values)
            {
                element.RemoveFromClassList(mark);
                Detach(element, sheets);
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

        // source's rules for classes, ranked rank higher; those of only's values where it is given. mark: the class the copy
        // is for in place of the one copied, null to keep that and ask for PoseMark beside it.
        private static StyleSheet? Copy(StyleSheet source, string[] classes, string? mark, int rank,
            (StyleLonghandSet Longhands, bool Filter)? only)
        {
            var kept = new List<(int Index, object[] Selectors, Array? Properties)>();
            var rules = (Array)s_rules!.GetValue(source);
            for (var i = 0; i < rules.Length; i++)
            {
                var rule = rules.GetValue(i)!;
                var selectors = ((Array)s_complex!.GetValue(rule)).Cast<object>()
                    .Select(complex => Selector(complex, classes, mark, rank)).OfType<object>().ToArray();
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
            return sheet;
        }

        // The declarations of rule that write nothing beyond only. Parts is false where one writes on both sides of it.
        private static Array PropertiesOf(object rule, (StyleLonghandSet Longhands, bool Filter) only)
        {
            var all = (Array)s_properties!.GetValue(rule);
            var kept = new List<object>();
            foreach (var property in all)
            {
                if (s_name!.GetValue(property) is not string name) continue;
                var longhands = MotionNativeTransitionGuard.LonghandsNamed(name);
                if (name == "filter" ? only.Filter : !longhands.IsEmpty && longhands.Union(only.Longhands) == only.Longhands)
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
        private static object? Selector(object complex, string[] classes, string? mark, int rank)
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
                if (i == simples.Length - 1) parts = Marked(parts, classes, mark);
                s_addSelector!.Invoke(builder, new[] { parts, s_relationship!.GetValue(simple) });
            }
            s_endSelector!.Invoke(builder, null);
            s_endRule!.Invoke(builder, null);
            return ((Array)s_complex!.GetValue(rule)).GetValue(0);
        }

        private static Array Marked(Array parts, string[] classes, string? mark)
        {
            if (mark == null)
            {
                var wider = Array.CreateInstance(parts.GetType().GetElementType()!, parts.Length + 1);
                Array.Copy(parts, wider, parts.Length);
                wider.SetValue(s_createClass!.Invoke(null, new object[] { PoseMark }), parts.Length);
                return wider;
            }
            for (var i = 0; i < parts.Length; i++)
            {
                if (Array.Exists(classes, cls => IsClass(parts.GetValue(i)!, cls)))
                {
                    parts.SetValue(s_createClass!.Invoke(null, new object[] { mark }), i);
                }
            }
            return parts;
        }
    }
}
