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
    // Runtime-built copies of the stylesheet rules of a Motion's classes, attached to its element. StyleClassProjection takes
    // a bundled class off the element where a higher one writes what it writes; a class of an application's stays listed,
    // since other rules can name it, and which of its rules match turns on a state. So where such a class meets another of
    // another rank, each rule of theirs is copied with its own selector, cut to what both write, and ranked by the class.
    // The engine then picks among the copies as it restyles the element.
    //
    // A play moves the values of one class apart too, where a class list holds or drops them together: ShowPart lists some
    // of them, and HideOf shows what the element has without some.
    internal static class MotionPoseSheets
    {
        internal const string SheetName = "velvet-motion-pose";

        // On an element with a copy over an inline value, for the event that tells its rules may have changed.
        internal const string WatchClass = "velvet-motion-watch";

        private const string WatchProperty = "--velvet-motion-watch";

        private const string MarkPrefix = "velvet-motion-mark-";

        // What a rank adds to the specificity of the rule copied, over what a selector reaches by its own parts.
        private const int Rank = 1 << 16;

        // Within one rank, added to a rule of a control theme's and to one over those, as their flag orders them.
        private const int OfATheme = 1 << 14;
        private const int OverThemes = 1 << 15;

        // The rank of what HideOf shows, below every other.
        private const long Hidden = long.MinValue;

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
        private static readonly MethodInfo? s_setRules = EngineMember.StyleSheetSetRules.ResolveMethod();
        private static readonly PropertyInfo? s_isDefault = EngineMember.StyleSheetIsDefault.ResolveProperty();
        private static readonly FieldInfo? s_imports = EngineMember.StyleSheetImports.ResolveField();
        private static readonly MethodInfo? s_flatten = EngineMember.StyleSheetFlattenImports.ResolveMethod();

        private static readonly Type? s_builderType = EngineMember.StyleSheetBuilderConstruct.ResolveType();
        private static readonly MethodInfo? s_beginRule = EngineMember.StyleSheetBuilderBeginRule.ResolveMethod();
        private static readonly MethodInfo? s_beginSelector = EngineMember.StyleSheetBuilderBeginComplexSelector.ResolveMethod();
        private static readonly MethodInfo? s_addSelector = EngineMember.StyleSheetBuilderAddSimpleSelector.ResolveMethod();
        private static readonly MethodInfo? s_endSelector = EngineMember.StyleSheetBuilderEndComplexSelector.ResolveMethod();
        private static readonly MethodInfo? s_endRule = EngineMember.StyleSheetBuilderEndRule.ResolveMethod();
        private static readonly MethodInfo? s_beginProperty = EngineMember.StyleSheetBuilderBeginProperty.ResolveMethod();
        private static readonly MethodInfo? s_addKeyword = EngineMember.StyleSheetBuilderAddKeyword.ResolveMethod();
        private static readonly FieldInfo? s_unsetKeyword = EngineMember.StyleValueKeywordUnset.ResolveField();
        private static readonly MethodInfo? s_endProperty = EngineMember.StyleSheetBuilderEndProperty.ResolveMethod();
        private static readonly MethodInfo? s_buildTo = EngineMember.StyleSheetBuilderBuildTo.ResolveMethod();

        internal static bool Builds { get; } = new MemberInfo?[]
        {
            s_rules, s_properties, s_name, s_complex, s_simple, s_specificity, s_relationship, s_parts, s_partValue, s_partType,
            s_createClass, s_setProperties, s_setRules, s_isDefault, s_imports, s_flatten, s_builderType, s_beginRule,
            s_beginSelector, s_addSelector, s_endSelector, s_endRule, s_beginProperty, s_addKeyword, s_unsetKeyword, s_endProperty, s_buildTo,
        }.All(static member => member != null);

        // What declarations write: longhands, and custom properties, which no longhand stands for.
        private sealed class Values
        {
            public StyleLonghandSet Longhands;
            public readonly SortedSet<string> Variables = new(StringComparer.Ordinal);

            public static Values Of(StyleLonghandSet longhands) => new() { Longhands = longhands };

            public static Values OfDeclaration(string name)
            {
                var values = Of(MotionNativeTransitionGuard.LonghandsNamed(name));
                if (name.StartsWith("--", StringComparison.Ordinal)) values.Variables.Add(name);
                return values;
            }

            public bool IsEmpty => Longhands.IsEmpty && Variables.Count == 0;

            public void Add(Values other)
            {
                Longhands = Longhands.Union(other.Longhands);
                Variables.UnionWith(other.Variables);
            }

            public bool Overlaps(Values other)
                => Longhands.Overlaps(other.Longhands) || Variables.Overlaps(other.Variables);

            public bool Holds(Values other)
                => Longhands.Union(other.Longhands) == Longhands && Variables.IsSupersetOf(other.Variables);

            public Values Shared(Values other)
            {
                var shared = Of(SharedOf(Longhands, other.Longhands));
                shared.Variables.UnionWith(Variables.Intersect(other.Variables));
                return shared;
            }

            public Values Without(StyleLonghandSet longhands)
            {
                var left = Of(StyleTransitionHold.Moved.Except(Longhands, longhands));
                left.Variables.UnionWith(Variables);
                return left;
            }

            public override string ToString()
                => string.Join(",", Enumerable.Range(0, StyleUtilityProperties.LonghandCount)
                    .Where(i => Longhands.Contains((StyleLonghand)i)).Select(static i => i.ToString()).Concat(Variables));
        }

        internal static StyleLonghandSet SharedOf(StyleLonghandSet a, StyleLonghandSet b)
            => StyleTransitionHold.Moved.Except(a, StyleTransitionHold.Moved.Except(a, b));

        private sealed class Held
        {
            public readonly List<Shown> Shown = new();
            // By the class each is of: what a play shows of one it does not list, or hides of one it does.
            public readonly Dictionary<string, Part> Parts = new(StringComparer.Ordinal);
            public EventCallback<AttachToPanelEvent> OnAttached = null!;
            public EventCallback<CustomStyleResolvedEvent> OnStyled = null!;
            // What lays the element out in its place (ClipPathLayoutBox), and the sheets of Shown it has.
            public VisualElement? Box;
            public readonly List<StyleSheet> BoxSheets = new();
        }

        private sealed record Part(StyleLonghandSet Only, long Priority);

        // Copies an element holds, and the class that lists them.
        private sealed record Shown(string Mark, List<StyleSheet> Sheets, long Priority);

        // A class on the element at its highest rank, and what each of its declarations writes.
        private sealed record Ranked(string Class, long Priority, List<Values> Declarations, Values Writes);

        // Classes of one rank copied together, for the order their stylesheets give them.
        private sealed record Group(long Priority, List<string> Classes, Values Only);

        private static readonly ConditionalWeakTable<VisualElement, Held> s_held = new();

        // What is read of a stylesheet and the copies made of it, until its content changes.
        private sealed class Source
        {
            private readonly Dictionary<string, List<int>> _byClass = new(StringComparer.Ordinal);
            private readonly Dictionary<string, List<Values>> _declared = new(StringComparer.Ordinal);
            private readonly StyleSheet _sheet;
            private Dictionary<string, List<int>>? _byName;
            private StyleSheet? _whole, _bare;
            private Array _rules = Array.Empty<object>();
            private int _contentHash;
            private bool _read;

            // By what each was made for.
            public readonly Dictionary<string, StyleSheet?> Made = new(StringComparer.Ordinal);
            // Those of an earlier content among them, which an element can still hold.
            public readonly List<StyleSheet> All = new();

            public Source(StyleSheet sheet) => _sheet = sheet;

            public void Read()
            {
                if (_read && _contentHash == _sheet.contentHash) return;
                (_read, _contentHash, _rules) = (true, _sheet.contentHash, (Array)s_rules!.GetValue(_sheet));
                (_byName, _whole, _bare) = (null, null, null);
                _byClass.Clear();
                _declared.Clear();
                Made.Clear();
                for (var i = 0; i < _rules.Length; i++)
                {
                    foreach (var complex in (Array)s_complex!.GetValue(_rules.GetValue(i)!))
                    {
                        foreach (var cls in ClassesOf(complex)) Note(_byClass, cls, i);
                    }
                }
            }

            private static void Note(Dictionary<string, List<int>> index, string key, int rule)
            {
                if (!index.TryGetValue(key, out var rules)) index[key] = rules = new List<int>();
                if (rules.Count == 0 || rules[^1] != rule) rules.Add(rule);
            }

            // What each declaration of a rule for cls writes, whatever else the rule asks for.
            public List<Values> DeclaredBy(string cls)
            {
                if (_declared.TryGetValue(cls, out var declared)) return declared;
                _declared[cls] = declared = new List<Values>();
                foreach (var rule in RulesOf(cls))
                {
                    foreach (var name in NamesOf(_rules.GetValue(rule)!)) declared.Add(Values.OfDeclaration(name));
                }
                return declared;
            }

            private List<int> RulesOf(string cls) => _byClass.TryGetValue(cls, out var rules) ? rules : new List<int>();

            // The rules for classes, each of their last compounds listed by mark in place of the class.
            public StyleSheet? Copy(List<string> classes, string mark, int rank, Values only)
                => Build(classes.SelectMany(RulesOf).Distinct().OrderBy(static rule => rule), mark, rank, only,
                    complex => ClassesOf(complex).Exists(classes.Contains), classes);

            // The rules but those for cls, each asking for mark besides.
            public StyleSheet? CopyOthers(string cls, string mark, int rank, Values only)
            {
                if (_byName == null)
                {
                    _byName = new Dictionary<string, List<int>>(StringComparer.Ordinal);
                    for (var i = 0; i < _rules.Length; i++)
                    {
                        foreach (var name in NamesOf(_rules.GetValue(i)!)) Note(_byName, name, i);
                    }
                }
                var rules = _byName.Where(named => Values.OfDeclaration(named.Key).Overlaps(only))
                    .SelectMany(static named => named.Value).Distinct().OrderBy(static rule => rule);
                return Build(rules, mark, rank, only, complex => !ClassesOf(complex).Contains(cls), replaced: null);
            }

            private StyleSheet? Build(IEnumerable<int> rules, string mark, int rank, Values only, Predicate<object> takes,
                List<string>? replaced)
            {
                var built = new List<object>();
                rank += (bool)s_isDefault!.GetValue(_sheet) ? OfATheme : OverThemes;
                foreach (var index in rules)
                {
                    var selectors = ((Array)s_complex!.GetValue(Whole().GetValue(index)!)).Cast<object>()
                        .Where(complex => takes(complex)).ToList();
                    if (selectors.Count == 0) continue;
                    var properties = PropertiesOf(Whole().GetValue(index)!, only);
                    if (properties.Length == 0) continue;
                    var builder = Activator.CreateInstance(s_builderType!)!;
                    var rule = s_beginRule!.Invoke(builder, new object[] { 0 });
                    foreach (var complex in selectors) AddSelector(builder, complex, mark, rank, replaced);
                    s_endRule!.Invoke(builder, null);
                    s_setProperties!.Invoke(rule, new object[] { properties });
                    built.Add(rule);
                }
                if (built.Count == 0) return null;
                var array = Array.CreateInstance(built[0].GetType(), built.Count);
                for (var i = 0; i < built.Count; i++) array.SetValue(built[i], i);
                // A value's handle is an index into its stylesheet, so a copy keeps the source's.
                var sheet = Keep(UnityEngine.Object.Instantiate(_bare!));
                s_setRules!.Invoke(sheet, new object[] { array });
                s_isDefault.SetValue(sheet, false);
                // The engine caches the styles it computes under this and the index of each rule matched, and Instantiate keeps the
                // source's.
                sheet.contentHash = unchecked(_contentHash + (++s_made * 486187739));
                return sheet;
            }

            // The rules of a copy of the source, which an edit of it in place leaves alone, and with it _bare, which has none.
            private Array Whole()
            {
                if (_whole == null)
                {
                    _whole = Keep(UnityEngine.Object.Instantiate(_sheet));
                    s_imports!.SetValue(_whole, Array.CreateInstance(s_imports.FieldType.GetElementType()!, 0));
                    s_flatten!.Invoke(_whole, null);
                    _bare = Keep(UnityEngine.Object.Instantiate(_whole));
                    s_setRules!.Invoke(_bare, new object[] { Array.CreateInstance(_rules.GetType().GetElementType()!, 0) });
                }
                return (Array)s_rules!.GetValue(_whole);
            }

            private StyleSheet Keep(StyleSheet sheet)
            {
                sheet.name = SheetName;
                sheet.hideFlags = HideFlags.HideAndDontSave;
                All.Add(sheet);
                return sheet;
            }
        }

        private static readonly List<(WeakReference<StyleSheet> Sheet, List<StyleSheet> Copies)> s_copied = new();

        // Destroys the copies of a stylesheet that no longer exists.
        private static void DestroyOrphans()
        {
            for (var i = s_copied.Count - 1; i >= 0; i--)
            {
                if (s_copied[i].Sheet.TryGetTarget(out var source) && source != null) continue;
                foreach (var sheet in s_copied[i].Copies) RadiusWatchSheets.Destroy(sheet);
                s_copied.RemoveAt(i);
            }
        }

        private static readonly ConditionalWeakTable<StyleSheet, Source> s_sources = new();

        private static Source SourceOf(StyleSheet sheet)
        {
            if (!s_sources.TryGetValue(sheet, out var source))
            {
                s_sources.Add(sheet, source = new Source(sheet));
                s_copied.Add((new WeakReference<StyleSheet>(sheet), source.All));
            }
            source.Read();
            return source;
        }

        // The class an element shows a copy by, for what the copy was made for: a copy reaches the elements below its own too.
        private static readonly Dictionary<string, string> s_marks = new(StringComparer.Ordinal);

        private static string MarkOf(string key)
        {
            if (!s_marks.TryGetValue(key, out var mark)) s_marks[key] = mark = MarkPrefix + s_marks.Count;
            return mark;
        }

        private static int s_made;

        // The rules HideOf falls back to where no other matches, by mark.
        private static readonly Dictionary<string, StyleSheet> s_unset = new(StringComparer.Ordinal);

        private static StyleSheet? s_watch;

        private static int s_batches;
        private static readonly HashSet<VisualElement> s_moved = new();

        // Leaves what the writes of a swap rank to its end (EndBatch), which takes the depth returned and ends one once.
        internal static int BeginBatch() => ++s_batches;

        internal static void EndBatch(int depth)
        {
            if (s_batches < depth) return;
            s_batches = depth - 1;
            if (s_batches > 0 || s_moved.Count == 0) return;
            var moved = s_moved.ToArray();
            s_moved.Clear();
            foreach (var element in moved) Follow(element);
        }

        internal static bool Holds(VisualElement element) => s_held.TryGetValue(element, out _);

        // Has the stylesheet classes of element ranked from now on.
        internal static void Hold(VisualElement element)
        {
            if (!Builds || Holds(element)) return;
            var held = new Held();
            held.OnAttached = _ => Refresh(element);
            held.OnStyled = _ => ShowOverInline(element, held);
            s_held.Add(element, held);
            element.RegisterCallback(held.OnAttached);
            element.RegisterCallback(held.OnStyled);
            if (StyleArbitraryValueResolver.TryGetProjection(element) is not { } model) return;
            model.Ruled = true;
            model.Recompute(element);
        }

        // Has element show the copies what was written on it asks for.
        internal static void Follow(VisualElement element)
        {
            if (!s_held.TryGetValue(element, out var held)) return;
            if (s_batches > 0) s_moved.Add(element);
            else Attach(element, held);
        }

        // Ranks element's classes again by the stylesheets above it, which changed or were not known before.
        internal static void Refresh(VisualElement element)
        {
            if (!Holds(element)) return;
            if (StyleArbitraryValueResolver.TryGetProjection(element) is { } model) model.Recompute(element);
            else Follow(element);
        }

        private static string Listed(string cls) => StyleArbitraryValueResolver.StripImportant(cls, out _);

        private static void Attach(VisualElement element, Held held)
        {
            // The stylesheets above it are not known before.
            if (element.panel == null) return;
            BorderPreflight.WatchSheets(element, self: true);
            DestroyOrphans();
            var model = StyleArbitraryValueResolver.TryGetProjection(element);
            var wanted = CopiesOf(element, GroupsOf(element, held, model));
            if (wanted.Exists(shown => model?.InlineBelow(shown.Priority).IsEmpty == false))
            {
                if (Watch() is { } watch) wanted.Add(new Shown(WatchClass, new List<StyleSheet> { watch }, Hidden));
            }
            if (!wanted.Select(static shown => shown.Mark).SequenceEqual(held.Shown.Select(static shown => shown.Mark))
                || !wanted.SelectMany(static shown => shown.Sheets).SequenceEqual(held.Shown.SelectMany(static shown => shown.Sheets)))
            {
                Detach(element, held);
                held.Shown.AddRange(wanted);
                foreach (var shown in wanted)
                {
                    foreach (var sheet in shown.Sheets) element.styleSheets.Add(sheet);
                    element.AddToClassList(shown.Mark);
                }
                ClipPathLayoutBox.SyncClasses(element);
            }
            ShowOverInline(element, held);
        }

        // For the box that lays element out from now on, null where the element does so itself. The marks are among the classes
        // the box mirrors.
        internal static void FollowBox(VisualElement element, VisualElement? box)
        {
            if (!s_held.TryGetValue(element, out var held)) return;
            var wanted = new List<StyleSheet>();
            if (box != null) wanted.AddRange(held.Shown.SelectMany(static shown => shown.Sheets));
            if (held.Box == box && held.BoxSheets.SequenceEqual(wanted)) return;
            if (held.Box is { } before) TakeOff(before, held.BoxSheets);
            held.Box = box;
            held.BoxSheets.Clear();
            held.BoxSheets.AddRange(wanted);
            foreach (var sheet in wanted) box!.styleSheets.Add(sheet);
        }

        private static StyleSheet? Watch() => s_watch != null ? s_watch : s_watch = MarkerSheets.Build(WatchClass, WatchProperty);

        // Tells the projection what the copies that match show now of what an inline value writes: no stylesheet covers one.
        private static void ShowOverInline(VisualElement element, Held held)
        {
            if (StyleArbitraryValueResolver.TryGetProjection(element) is not { } model) return;
            Dictionary<long, StyleLonghandSet>? shown = null;
            if (held.Shown.Count > 0 && held.Shown[^1].Mark == WatchClass && BorderPreflight.CanMatch)
            {
                shown = new Dictionary<long, StyleLonghandSet>();
                foreach (var (sheet, _, name) in BorderPreflight.AuthorProperties(element))
                {
                    if (held.Shown.Find(copies => copies.Sheets.Contains((StyleSheet)sheet)) is not { } copy) continue;
                    if (copy.Priority == Hidden) continue;
                    shown[copy.Priority] = shown.GetValueOrDefault(copy.Priority)
                        .Union(MotionNativeTransitionGuard.LonghandsNamed(name));
                }
            }
            model.ShowRules(element, shown);
        }

        #region What is copied
        // The classes of element that meet another of another rank where a stylesheet has to settle it, lowest first. Those of
        // the base rank need no copy: their own rules rank below every copy.
        private static List<Group> GroupsOf(VisualElement element, Held held, StyleClassProjection.Model? model)
        {
            var (ranked, sheets) = (new List<Ranked>(), SheetsAbove(element, StyleSheetClassRules.IsApplications));
            foreach (var (cls, priority) in model?.TopRanks() ?? new Dictionary<string, long>())
            {
                var declarations = DeclaredBy(sheets, cls);
                var writes = new Values();
                foreach (var declared in declarations) writes.Add(declared);
                if (HiddenOf(held, cls) is { } hidden) writes = writes.Without(hidden);
                if (!writes.IsEmpty) ranked.Add(new Ranked(cls, priority, declarations, writes));
            }
            var contested = ContestedAmong(ranked, held, model);
            var groups = new List<Group>();
            foreach (var (cls, part) in held.Parts) groups.Add(new Group(part.Priority, new List<string> { cls }, Values.Of(part.Only)));
            foreach (var same in ranked.Where(cls => cls.Priority != StyleLayerPriority.Base && cls.Writes.Overlaps(contested))
                .GroupBy(static cls => cls.Priority))
            {
                var whole = same.Where(cls => HiddenOf(held, cls.Class) == null).Select(static cls => cls.Class)
                    .OrderBy(static cls => cls, StringComparer.Ordinal).ToList();
                if (whole.Count > 0) groups.Add(new Group(same.Key, whole, contested));
                foreach (var cls in same)
                {
                    if (HiddenOf(held, cls.Class) is { } hidden)
                    {
                        groups.Add(new Group(same.Key, new List<string> { cls.Class }, contested.Without(hidden)));
                    }
                }
            }
            return groups.OrderBy(static group => group.Priority).ToList();
        }

        private static StyleLonghandSet? HiddenOf(Held held, string cls)
            => held.Parts.TryGetValue(cls, out var part) && part.Priority == Hidden ? part.Only : null;

        // What two classes of different ranks both write, one of them an application's, and what one writes over an inline
        // value. A declaration written in part is written whole, and so then is what it meets.
        private static Values ContestedAmong(List<Ranked> ranked, Held held, StyleClassProjection.Model? model)
        {
            var contested = new Values();
            foreach (var cls in ranked.FindAll(static cls => StyleTransitionHold.Moved.IsKnownToSheetsAlone(cls.Class)))
            {
                foreach (var other in ranked.FindAll(other => other.Priority != cls.Priority)) contested.Add(cls.Writes.Shared(other.Writes));
                contested.Add(cls.Writes.Shared(Values.Of(model!.InlineBelow(cls.Priority))));
            }
            foreach (var part in held.Parts.Values)
            {
                foreach (var cls in ranked) contested.Add(cls.Writes.Shared(Values.Of(part.Only)));
            }
            for (var grown = true; grown;)
            {
                grown = false;
                foreach (var declared in ranked.SelectMany(static cls => cls.Declarations))
                {
                    if (!declared.Overlaps(contested) || contested.Holds(declared)) continue;
                    contested.Add(declared);
                    grown = true;
                }
            }
            return contested;
        }

        // A bundled class writes what its table says, and what an application's stylesheet gives its name besides.
        private static List<Values> DeclaredBy(List<StyleSheet> sheets, string cls)
        {
            var declared = new List<Values>();
            if (StyleUtilityProperties.TryGet(cls, out var rule)) declared.Add(Values.Of(rule.Properties));
            foreach (var sheet in sheets) declared.AddRange(SourceOf(sheet).DeclaredBy(cls));
            return declared;
        }

        // What any rule for cls of a stylesheet at or above element writes, in whatever state.
        internal static StyleLonghandSet WrittenBy(VisualElement element, string cls)
            => DeclaredBy(SheetsAbove(element, StyleSheetClassRules.IsApplications), cls).Aggregate(StyleLonghandSet.Empty, static (all, declared) => all.Union(declared.Longhands));

        private static List<Shown> CopiesOf(VisualElement element, List<Group> groups)
        {
            var copies = new List<Shown>();
            // The first is that of the rules HideOf shows.
            var (rank, last) = (1, Hidden);
            foreach (var group in groups)
            {
                if (group.Priority != last) (rank, last) = (rank + 1, group.Priority);
                var mark = MarkOf(rank + " " + string.Join(" ", group.Classes) + "|" + group.Only);
                copies.Add(new Shown(mark, group.Priority == Hidden
                    ? OthersThan(element, group, mark) : RulesOf(element, group, mark, rank * Rank), group.Priority));
            }
            return copies;
        }

        private static List<StyleSheet> RulesOf(VisualElement element, Group group, string mark, int rank)
        {
            var bundled = group.Classes.Exists(static cls => StyleUtilityProperties.TryGet(cls, out _));
            return Made(element, mark, sheet => StyleSheetClassRules.IsApplications(sheet) || (bundled && IsBundled(sheet)),
                source => source.Copy(group.Classes, mark, rank, group.Only));
        }

        private static bool IsBundled(StyleSheet sheet) => VelvetStyleUtilities.IsSheet(sheet) || VelvetStyleUtilities.IsUtilities(sheet);

        private static List<StyleSheet> OthersThan(VisualElement element, Group group, string mark)
        {
            var copies = Made(element, mark, static sheet => StyleSheetClassRules.IsApplications(sheet) || IsBundled(sheet),
                source => source.CopyOthers(group.Classes[0], mark, Rank, group.Only));
            if (!s_unset.TryGetValue(mark, out var unset) || unset == null) s_unset[mark] = unset = Unset(mark, group.Only);
            copies.Add(unset);
            return copies;
        }

        // The copy of each stylesheet above element that has one, in the order they apply.
        private static List<StyleSheet> Made(VisualElement element, string mark, Predicate<StyleSheet> takes,
            Func<Source, StyleSheet?> copy)
        {
            var copies = new List<StyleSheet>();
            foreach (var sheet in SheetsAbove(element, takes))
            {
                var source = SourceOf(sheet);
                if (!source.Made.TryGetValue(mark, out var made) || (made is not null && made == null)) source.Made[mark] = made = copy(source);
                if (made != null && !copies.Contains(made)) copies.Add(made);
            }
            return copies;
        }

        // The stylesheets at and above element, and what they import, in the order they apply.
        private static List<StyleSheet> SheetsAbove(VisualElement element, Predicate<StyleSheet> takes)
        {
            var sheets = new List<StyleSheet>();
            var holders = new Stack<VisualElement>();
            for (var holder = element; holder != null; holder = holder.hierarchy.parent) holders.Push(holder);
            foreach (var holder in holders)
            {
                for (var i = 0; i < holder.styleSheets.count; i++) Add(holder.styleSheets[i]);
            }
            return sheets;

            void Add(StyleSheet sheet)
            {
                if (sheet == null || !takes(sheet)) return;
                foreach (var imported in VelvetStyleUtilities.ImportsOf(sheet)) Add(imported);
                sheets.Add(sheet);
            }
        }
        #endregion

        // Shows the values of cls that only names and none other of it, at priority, whether or not the class is listed.
        internal static void ShowPart(VisualElement element, string cls, StyleLonghandSet only, long priority)
        {
            if (!Builds || element.panel == null) return;
            Hold(element);
            s_held.GetOrCreateValue(element).Parts[Listed(cls)] = new Part(only, priority);
            Follow(element);
        }

        // Has cls, which stays listed, give element none of the values only names.
        internal static void HideOf(VisualElement element, string cls, StyleLonghandSet only) => ShowPart(element, cls, only, Hidden);

        // Ends either.
        internal static void HidePart(VisualElement element, string cls)
        {
            if (!s_held.TryGetValue(element, out var held) || !held.Parts.Remove(Listed(cls))) return;
            Follow(element);
        }

        internal static void Forget(VisualElement element)
        {
            FollowBox(element, null);
            if (!s_held.TryGetValue(element, out var held)) return;
            s_held.Remove(element);
            s_moved.Remove(element);
            element.UnregisterCallback(held.OnAttached);
            element.UnregisterCallback(held.OnStyled);
            Detach(element, held);
        }

        private static void Detach(VisualElement element, Held held)
        {
            foreach (var shown in held.Shown) element.RemoveFromClassList(shown.Mark);
            var sheets = held.Shown.SelectMany(static shown => shown.Sheets).ToList();
            held.Shown.Clear();
            TakeOff(element, sheets);
        }

        private static void TakeOff(VisualElement element, List<StyleSheet> sheets)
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

        // Whether a part of what cls writes on element can be shown apart: no declaration of it writes on both sides of only.
        internal static bool Parts(VisualElement element, string cls, StyleLonghandSet only)
        {
            if (!Builds || element.panel == null) return false;
            return DeclaredBy(SheetsAbove(element, StyleSheetClassRules.IsApplications), Listed(cls)).TrueForAll(declared => !declared.Longhands.Overlaps(only)
                || declared.Longhands.Union(only) == only);
        }

        #region Rules
        private static IEnumerable<string> NamesOf(object rule)
            => ((Array)s_properties!.GetValue(rule)).Cast<object>().Select(static property => s_name!.GetValue(property)).OfType<string>();

        // The declarations of rule that write one of only. Parts is asked ahead whether one writes on both sides of it, and a
        // stylesheet edited since can hold one that does, which both sides then show.
        private static Array PropertiesOf(object rule, Values only)
        {
            var all = (Array)s_properties!.GetValue(rule);
            var kept = all.Cast<object>().Where(property => Values.OfDeclaration(s_name!.GetValue(property) as string ?? "")
                .Overlaps(only)).ToArray();
            var array = Array.CreateInstance(all.GetType().GetElementType()!, kept.Length);
            Array.Copy(kept, array, kept.Length);
            return array;
        }

        // The classes the last compound of complex asks for.
        private static List<string> ClassesOf(object complex)
        {
            var simples = (Array)s_simple!.GetValue(complex);
            var classes = new List<string>();
            if (simples.Length == 0) return classes;
            foreach (var part in (Array)s_parts!.GetValue(simples.GetValue(simples.Length - 1)))
            {
                if (IsClass(part)) classes.Add((string)s_partValue!.GetValue(part));
            }
            return classes;
        }

        private static bool IsClass(object part) => s_partType!.GetValue(part)?.ToString() == "Class";

        // complex ranked rank higher, its last compound asking for mark in place of each of replaced, or besides where that is
        // null.
        private static void AddSelector(object builder, object complex, string mark, int rank, List<string>? replaced)
        {
            s_beginSelector!.Invoke(builder, new object[] { (int)s_specificity!.GetValue(complex) + rank });
            var simples = (Array)s_simple!.GetValue(complex);
            for (var i = 0; i < simples.Length; i++)
            {
                var simple = simples.GetValue(i)!;
                var parts = (Array)((Array)s_parts!.GetValue(simple)).Clone();
                if (i == simples.Length - 1) parts = Marked(parts, mark, replaced);
                s_addSelector!.Invoke(builder, new[] { parts, s_relationship!.GetValue(simple) });
            }
            s_endSelector!.Invoke(builder, null);
        }

        private static Array Marked(Array parts, string mark, List<string>? replaced)
        {
            var part = s_createClass!.Invoke(null, new object[] { mark });
            if (replaced == null)
            {
                var wider = Array.CreateInstance(parts.GetType().GetElementType()!, parts.Length + 1);
                Array.Copy(parts, wider, parts.Length);
                wider.SetValue(part, parts.Length);
                return wider;
            }
            for (var i = 0; i < parts.Length; i++)
            {
                var old = parts.GetValue(i)!;
                if (IsClass(old) && replaced.Contains((string)s_partValue!.GetValue(old))) parts.SetValue(part, i);
            }
            return parts;
        }

        // A rule that leaves each of only as it is where nothing writes it, under every other of its rank.
        private static StyleSheet Unset(string mark, Values only)
        {
            var builder = Activator.CreateInstance(s_builderType!)!;
            s_beginRule!.Invoke(builder, new object[] { 0 });
            s_beginSelector!.Invoke(builder, new object[] { Rank });
            var parts = Array.CreateInstance(s_createClass!.ReturnType, 1);
            parts.SetValue(s_createClass.Invoke(null, new object[] { mark }), 0);
            s_addSelector!.Invoke(builder, new[] { parts, Enum.ToObject(s_addSelector.GetParameters()[1].ParameterType, 0) });
            s_endSelector!.Invoke(builder, null);
            var unset = s_unsetKeyword!.GetValue(null);
            for (var i = 0; i < StyleUtilityProperties.LonghandCount; i++)
            {
                if (!only.Longhands.Contains((StyleLonghand)i)) continue;
                s_beginProperty!.Invoke(builder, new object[] { StyleUtilityProperties.UssName((StyleLonghand)i), -1 });
                s_addKeyword!.Invoke(builder, new[] { unset });
                s_endProperty!.Invoke(builder, null);
            }
            s_endRule!.Invoke(builder, null);
            var sheet = ScriptableObject.CreateInstance<StyleSheet>();
            (sheet.name, sheet.hideFlags) = (SheetName, HideFlags.HideAndDontSave);
            s_buildTo!.Invoke(builder, new object[] { sheet });
            return sheet;
        }
        #endregion
    }
}
