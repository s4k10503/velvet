#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace Velvet
{
    // What a class writes through the stylesheets attached at or above an element, for one no bundled table lists, which
    // leaves the bundled sheet itself out. A rule
    // counts where the class is one of those its last compound selector requires and the element's ancestors, name and
    // type meet the rest; the other classes that compound requires are taken to be there. A rule under a pseudo-class but
    // :root is left out, as a class under a variant prefix is.
    internal static class StyleSheetClassRules
    {
        private static readonly PropertyInfo? s_rules = EngineMember.StyleSheetRules.ResolveProperty();
        private static readonly PropertyInfo? s_properties = EngineMember.StyleRuleProperties.ResolveProperty();
        private static readonly PropertyInfo? s_name = EngineMember.StylePropertyName.ResolveProperty();
        private static readonly PropertyInfo? s_complex = EngineMember.StyleRuleComplexSelectors.ResolveProperty();
        private static readonly PropertyInfo? s_selectors = EngineMember.StyleComplexSelectorSelectors.ResolveProperty();
        private static readonly PropertyInfo? s_relationship = EngineMember.StyleSelectorPreviousRelationship.ResolveProperty();
        private static readonly PropertyInfo? s_parts = EngineMember.StyleSelectorParts.ResolveProperty();
        private static readonly PropertyInfo? s_value = EngineMember.StyleSelectorPartValue.ResolveProperty();
        private static readonly PropertyInfo? s_type = EngineMember.StyleSelectorPartType.ResolveProperty();
        private static readonly PropertyInfo? s_values = EngineMember.StylePropertyValues.ResolveProperty();

        private static readonly PropertyInfo? s_specificity = EngineMember.StyleComplexSelectorSpecificity.ResolveProperty();

        private sealed class Compound
        {
            // Whether the compound before it matches the parent alone.
            public bool OfParent;
            public readonly List<string> Classes = new();
            public readonly List<string> Names = new();
            public readonly List<string> Types = new();

            public bool Matches(VisualElement element, bool classes)
            {
                return Names.TrueForAll(name => name == element.name)
                    && Types.TrueForAll(type => type == element.GetType().Name)
                    && (!classes || Classes.TrueForAll(element.ClassListContains));
            }
        }

        internal readonly struct Writes
        {
            public Writes(StyleLonghandSet longhands, bool filter, bool variables, StyleLonghandSet hides)
                => (Longhands, Filter, Variables, Hides) = (longhands, filter, variables, hides);

            public readonly StyleLonghandSet Longhands;
            public readonly bool Filter;
            // Custom properties, whose readers are not known.
            public readonly bool Variables;
            // Which of display and visibility it takes the element away with.
            public readonly StyleLonghandSet Hides;

            public Writes And(Writes other)
                => new(Longhands.Union(other.Longhands), Filter || other.Filter, Variables || other.Variables,
                    Hides.Union(other.Hides));
        }

        private sealed class Rule
        {
            public List<Compound> Selector = null!;
            public int Specificity;
            public Writes Writes;
            // Its transform longhands as they are written, by name.
            public Dictionary<string, string>? Transform;
        }

        private sealed class Scan
        {
            public int ContentHash;
            // By each class the last compound selector requires.
            public readonly Dictionary<string, List<Rule>> Rules = new(StringComparer.Ordinal);
        }

        private static readonly ConditionalWeakTable<StyleSheet, Scan> s_scans = new();

        // False where the engine's rules cannot be read.
        internal static bool TryRead(VisualElement element, string cls, out Writes writes)
        {
            writes = default;
            if (s_rules == null || s_properties == null || s_name == null || s_complex == null || s_selectors == null
                || s_relationship == null || s_parts == null || s_value == null || s_type == null)
            {
                return false;
            }
            for (var holder = element; holder != null; holder = holder.hierarchy.parent)
            {
                for (var i = 0; i < holder.styleSheets.count; i++)
                {
                    foreach (var rule in RulesOf(holder.styleSheets[i], element, cls)) writes = writes.And(rule.Writes);
                }
            }
            return true;
        }

        // What the class declares of `scale` or `rotate`, as it is written; null where it declares none.
        internal static string? TransformOf(VisualElement element, string cls, string name)
        {
            if (!TryRead(element, cls, out _)) return null;
            Rule? shown = null;
            var holders = new Stack<VisualElement>();
            for (var holder = element; holder != null; holder = holder.hierarchy.parent) holders.Push(holder);
            foreach (var holder in holders)
            {
                for (var i = 0; i < holder.styleSheets.count; i++)
                {
                    foreach (var rule in RulesOf(holder.styleSheets[i], element, cls))
                    {
                        if (rule.Transform?.ContainsKey(name) == true && rule.Specificity >= (shown?.Specificity ?? 0)) shown = rule;
                    }
                }
            }
            return shown?.Transform![name];
        }

        // The rules of a class that meet the element, in the order the cascade reads those of one specificity.
        private static IEnumerable<Rule> RulesOf(StyleSheet sheet, VisualElement element, string cls)
        {
            if (sheet == null || !IsApplications(sheet)) yield break;
            foreach (var imported in VelvetStyleUtilities.ImportsOf(sheet))
            {
                foreach (var rule in RulesOf(imported, element, cls)) yield return rule;
            }
            if (!ScanOf(sheet).Rules.TryGetValue(cls, out var rules)) yield break;
            foreach (var rule in rules)
            {
                if (Matches(rule.Selector, rule.Selector.Count - 1, element)) yield return rule;
            }
        }

        // Whether a stylesheet is none of Velvet's.
        internal static bool IsApplications(StyleSheet sheet)
            => !VelvetStyleUtilities.IsSheet(sheet) && !MarkerSheets.IsMarker(sheet) && !RadiusWatchSheets.IsWatch(sheet)
                && !SnappedBorderSheets.IsSnapped(sheet);

        private static bool Matches(List<Compound> selector, int index, VisualElement element)
        {
            if (!selector[index].Matches(element, classes: index < selector.Count - 1))
            {
                return false;
            }
            if (index == 0)
            {
                return true;
            }
            for (var above = element.hierarchy.parent; above != null; above = above.hierarchy.parent)
            {
                if (Matches(selector, index - 1, above)) return true;
                if (selector[index].OfParent) return false;
            }
            return false;
        }

        private static Scan ScanOf(StyleSheet sheet)
        {
            if (s_scans.TryGetValue(sheet, out var scan) && scan.ContentHash == sheet.contentHash)
            {
                return scan;
            }
            s_scans.Remove(sheet);
            scan = new Scan { ContentHash = sheet.contentHash };
            foreach (var rule in Items(s_rules!, sheet))
            {
                var writes = WritesOf(sheet, rule);
                var transform = TransformIn(sheet, rule);
                foreach (var complex in Items(s_complex!, rule))
                {
                    if (SelectorOf(complex) is not { } selector) continue;
                    foreach (var cls in selector[^1].Classes)
                    {
                        if (!scan.Rules.TryGetValue(cls, out var rules)) scan.Rules[cls] = rules = new();
                        rules.Add(new Rule
                        {
                            Selector = selector, Writes = writes, Transform = transform,
                            Specificity = s_specificity?.GetValue(complex) is int specificity ? specificity : 0,
                        });
                    }
                }
            }
            s_scans.Add(sheet, scan);
            return scan;
        }

        private static Array Items(PropertyInfo of, object owner) => (Array?)of.GetValue(owner) ?? Array.Empty<object>();

        private static Writes WritesOf(StyleSheet sheet, object rule)
        {
            var writes = default(Writes);
            foreach (var property in Items(s_properties!, rule))
            {
                if (s_name!.GetValue(property) is not string name) continue;
                var longhands = MotionNativeTransitionGuard.LonghandsNamed(name);
                writes = writes.And(new Writes(longhands, name == "filter", name.StartsWith("--", StringComparison.Ordinal),
                    Hides(sheet, property, name) ? longhands : StyleLonghandSet.Empty));
            }
            return writes;
        }

        private static Dictionary<string, string>? TransformIn(StyleSheet sheet, object rule)
        {
            Dictionary<string, string>? transform = null;
            foreach (var property in Items(s_properties!, rule))
            {
                if (s_name!.GetValue(property) is "scale" or "rotate" && s_values?.GetValue(property) is Array handles
                    && StyleCustomProperties.Spell(sheet, handles) is { } text)
                {
                    (transform ??= new(StringComparer.Ordinal))[(string)s_name.GetValue(property)!] = text.Trim();
                }
            }
            return transform;
        }

        private static bool Hides(StyleSheet sheet, object property, string name)
        {
            if (name is not ("display" or "visibility")) return false;
            if (s_values?.GetValue(property) is not Array handles) return false;
            return StyleCustomProperties.Spell(sheet, handles)?.Trim() is "none" or "hidden";
        }

        // Null for a selector under a pseudo-class but :root.
        private static List<Compound>? SelectorOf(object complex)
        {
            var selector = new List<Compound>();
            foreach (var simple in Items(s_selectors!, complex))
            {
                var compound = new Compound { OfParent = s_relationship!.GetValue(simple)?.ToString() == "Child" };
                foreach (var part in Items(s_parts!, simple))
                {
                    var value = s_value!.GetValue(part) as string ?? "";
                    switch (s_type!.GetValue(part)?.ToString())
                    {
                        case "Class": compound.Classes.Add(value); break;
                        case "ID": compound.Names.Add(value); break;
                        case "Type": compound.Types.Add(value); break;
                        case "PseudoClass" when value != "root": return null;
                    }
                }
                selector.Add(compound);
            }
            return selector.Count > 0 ? selector : null;
        }
    }
}
