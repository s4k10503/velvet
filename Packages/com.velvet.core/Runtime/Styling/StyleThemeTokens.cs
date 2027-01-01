using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;
#nullable enable

namespace Velvet
{
    // The custom properties the stylesheets at or above a mount's theme root declare, which StyleThemeClass reads as
    // Tailwind v4 reads the variables of an @theme block: a declared `--color-brand` makes bg-brand, text-brand and
    // the other colour utilities, whatever rule or theme class declares it. Only the names are held: the value is
    // read from the element when the utility resolves (StyleCustomProperties), so a theme class that redeclares a
    // token changes what the utility draws. Each mount holds its own set, rebuilt when a sheet at or above its root
    // is attached, removed or changes.
    internal static class StyleThemeTokens
    {
        private static readonly PropertyInfo? s_rules = EngineMember.StyleSheetRules.ResolveProperty();
        private static readonly PropertyInfo? s_properties = EngineMember.StyleRuleProperties.ResolveProperty();
        private static readonly PropertyInfo? s_name = EngineMember.StylePropertyName.ResolveProperty();
        private static readonly PropertyInfo? s_values = EngineMember.StylePropertyValues.ResolveProperty();
        private static readonly PropertyInfo? s_complex = EngineMember.StyleRuleComplexSelectors.ResolveProperty();
        private static readonly PropertyInfo? s_selectors = EngineMember.StyleComplexSelectorSelectors.ResolveProperty();
        private static readonly PropertyInfo? s_parts = EngineMember.StyleSelectorParts.ResolveProperty();
        private static readonly PropertyInfo? s_value = EngineMember.StyleSelectorPartValue.ResolveProperty();
        private static readonly PropertyInfo? s_type = EngineMember.StyleSelectorPartType.ResolveProperty();

        internal sealed class Scope
        {
            public readonly HashSet<string> Project = new(StringComparer.Ordinal);
            public readonly HashSet<string> Bundled = new(StringComparer.Ordinal);
            // Namespaces a project sheet sets to initial (`--color-*: initial`, as "color-"; `--*: initial` as "all-").
            public readonly HashSet<string> Cleared = new(StringComparer.Ordinal);
            // The classes StyleThemeClass has read against these names.
            public readonly Dictionary<string, (string? Utility, string? General)> ReadClasses = new(StringComparer.Ordinal);
            public int Signature = int.MinValue;
            // The sheets read, each with its content hash then.
            public readonly List<(StyleSheet Sheet, int ContentHash)> SheetsRead = new();
            // Whether the project declares a variable or clears a namespace that can change what a class means.
            public bool DecidesClasses;
            // The class lists Decide settled here, each going with the array it was asked for.
            public readonly ConditionalWeakTable<string[], string[]> Decided = new();
            // The field class lists StyleInputBoxSurface.RouteThemed routed here.
            public readonly ConditionalWeakTable<string[], string[]> Routed = new();
            public ElementPoll? Poll;

            // The last value a project sheet declares for each --breakpoint-*, --container-* and --animate-* name,
            // as CSS text: what a reader holding no element falls back to.
            public readonly Dictionary<string, string> Values = new(StringComparer.Ordinal);

            // Derived from Values at the end of Refresh, the only path that writes Values; a write on any other path would
            // leave this stale.
            public readonly HashSet<string> LineHeightClasses = new(StringComparer.Ordinal);

            // How many declarations the project sheets make of each name in Values.
            public readonly Dictionary<string, int> Counts = new(StringComparer.Ordinal);
            public readonly Dictionary<string, int> RootCounts = new(StringComparer.Ordinal);

            // The length the one declaration of the variable gives, where a single rule declares it: every element
            // reads that value, so a utility can be written with the literal.
            public bool TryGetSinglePx(string property, out float px)
            {
                px = 0f;
                return Counts.TryGetValue(property, out var count) && count == 1 && RootCounts.TryGetValue(property, out var root) && root == 1 && Values.TryGetValue(property, out var text)
                    && StyleArbitraryValueResolver.TryParsePixels(text.AsSpan(), out px);
            }

            // Whether a project sheet declares the variable ns + name, asked without building its name.
            public bool DeclaresValue(string ns, ReadOnlySpan<char> name)
            {
                foreach (var property in Values.Keys)
                {
                    if (property.StartsWith(ns, StringComparison.Ordinal) && property.AsSpan(ns.Length).SequenceEqual(name))
                    {
                        return true;
                    }
                }
                return false;
            }

            // The value of the variable as the reading in progress gets it. An element reads what the cascade gives it and
            // nothing else: a value declared under a selector it does not match is not its own. A reader holding no
            // element (a class being parsed), and an element whose style pass has not run, reads the last value any rule
            // declares.
            public bool TryGetText(string property, out string text)
            {
                string? found = null;
                if (!Values.ContainsKey(property))
                {
                    text = string.Empty;
                    return false;
                }
                var cascade = s_element != null && StyleCustomProperties.HasStylesheetContext(s_element);
                if (cascade ? !StyleCustomProperties.TryStylesheetValue(s_element!, property, out found)
                    : !Values.TryGetValue(property, out found))
                {
                    text = string.Empty;
                    return false;
                }
                text = found ?? string.Empty;
                return found != null;
            }

            // A length the variable holds, in px.
            public bool TryGetPx(string property, out float px)
            {
                px = 0f;
                return TryGetText(property, out var text) && StyleArbitraryValueResolver.TryParsePixels(text.AsSpan(), out px);
            }

            public bool ClearsNamespace(string ns) => Cleared.Contains(ns) || Cleared.Contains("all-");

            // Whether name in the namespace (such as "color-") is a token of the bundled sheets that its namespace's
            // initial removes: not one the project declares itself.
            public bool ClearsBundled(string ns, string name)
                => ClearsNamespace(ns) && !Project.Contains("--" + ns + name) && !StyleThemeClass.IsStaticName(ns, name)
                    && (Bundled.Contains("--" + ns + name) || (ns == "color-" && name is "white" or "black")
                        || StyleThemeClass.IsBuiltInName(ns, name));
        }

        // A class list as its node holds it, the list the scope decided it to, which is the one written, and that scope.
        internal readonly struct ThemedClassList
        {
            public readonly string[] Declared;
            public readonly string[] Written;
            public readonly Scope Scope;

            public ThemedClassList(string[] declared, string[] written, Scope scope)
            {
                Declared = declared;
                Written = written;
                Scope = scope;
            }
        }

        private sealed class Read
        {
            public int ContentHash;
            public string[] Names = Array.Empty<string>();
            public readonly List<string> Cleared = new();
            public readonly Dictionary<string, int> Counts = new(StringComparer.Ordinal);
            public readonly Dictionary<string, int> RootCounts = new(StringComparer.Ordinal);
            public readonly Dictionary<string, string> Values = new(StringComparer.Ordinal);
        }

        private static readonly ConditionalWeakTable<StyleSheet, Read> s_reads = new();
        private static Scope? s_current;
        private static VisualElement? s_element;

        // Whether the mount's sheets declare a value a width-driven variant reads, so its variants listen for the
        // element's custom styles resolving (a theme class toggled above it changes what it reads).
        internal static bool ReadsValues(ReconcilerContext ctx)
        {
            if (ctx.Host.Styling.ThemeScope is not { } scope)
            {
                return false;
            }
            foreach (var name in scope.Values.Keys)
            {
                if (name.StartsWith("--breakpoint-", StringComparison.Ordinal)
                    || name.StartsWith("--container-", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static readonly ConditionalWeakTable<VisualElement, ContextWatch> s_followed = new();

        // Calls evaluate whenever the engine hands element another variable context, for as long as it is followed.
        internal static void Follow(VisualElement element, Action evaluate)
        {
            if (!s_followed.TryGetValue(element, out var watch))
            {
                watch = new ContextWatch(element, evaluate);
                s_followed.Add(element, watch);
            }
            watch.Evaluate = evaluate;
            watch.Start();
        }

        internal static void Unfollow(VisualElement element)
        {
            if (s_followed.TryGetValue(element, out var watch))
            {
                watch.Stop();
                s_followed.Remove(element);
            }
        }

        // Calls evaluate when the engine hands target another variable context, which is how a value its cascade holds
        // changes (a class toggled on an ancestor, the first style pass).
        internal sealed class ContextWatch
        {
            private readonly VisualElement _target;
            private readonly StyleResponsiveScope.ScopeWatch _watch;
            private object? _seen;

            public ContextWatch(VisualElement target, Action evaluate)
            {
                _target = target;
                Evaluate = evaluate;
                _watch = new StyleResponsiveScope.ScopeWatch(target, Moved, () => Evaluate());
            }

            public Action Evaluate { get; set; }

            public void Start() => _watch.Start();

            public void Stop() => _watch.Stop();

            private bool Moved()
            {
                var context = StyleCustomProperties.ContextOf(_target);
                if (ReferenceEquals(context, _seen))
                {
                    return false;
                }
                _seen = context;
                return true;
            }
        }

        // What a width-driven variant manipulator does to follow the theme values it reads: watch its element's
        // variable context while the mount declares a breakpoint or container size, and evaluate again when the mount's
        // sheets change.
        internal sealed class Follower
        {
            private readonly ReconcilerContext _ctx;
            private readonly Func<VisualElement?> _target;
            private readonly Action _evaluate;
            private ContextWatch? _watch;

            public Follower(ReconcilerContext ctx, Func<VisualElement?> target, Action evaluate)
            {
                _ctx = ctx;
                _target = target;
                _evaluate = evaluate;
            }

            public void Attach()
            {
                ScopeChanged += OnChanged;
                Listen();
            }

            public void Detach()
            {
                ScopeChanged -= OnChanged;
                _watch?.Stop();
            }

            private void Listen()
            {
                if (_target() is { } target && ReadsValues(_ctx))
                {
                    (_watch ??= new ContextWatch(target, _evaluate)).Start();
                }
            }

            private void OnChanged(ReconcilerContext ctx)
            {
                if (ReferenceEquals(ctx, _ctx))
                {
                    Listen();
                    _target()?.schedule.Execute(_evaluate);
                }
            }
        }

        // Raised after a rebuild finds the sheets a mount reads changed; readers re-evaluate what they took from them.
        internal static event Action<ReconcilerContext>? ScopeChanged;

        private const long PollMs = 100;

        // Ends what a mount holds here: its poll and its scope.
        internal static void Release(ReconcilerContext? ctx)
        {
            if (ctx == null)
            {
                return;
            }
            ctx.Host.Styling.ThemeScope?.Poll?.Stop();
            ctx.Host.Styling.ThemeScope = null;
            if (ctx.Host.Panels.ThemeRoot != null && s_mounts.TryGetValue(ctx.Host.Panels.ThemeRoot, out var registered) && ReferenceEquals(registered, ctx))
            {
                s_mounts.Remove(ctx.Host.Panels.ThemeRoot);
            }
        }

        // Brings every element whose classes a theme variable can reach to the sheets ctx reads now.
        private static void Reread(ReconcilerContext ctx, Scope before)
        {
            var patcher = new FiberNodePatcher(ctx);
            var elements = new HashSet<VisualElement>();
            foreach (var element in ctx.Host.Styling.ThemedClasses.Keys) elements.Add(element);
            elements.UnionWith(ctx.Host.Motion.StyleAnimationScheduler.ElementsInPlay);
            foreach (var element in elements)
            {
                patcher.FollowTheme(element, before);
            }
            if (before.DecidesClasses || ctx.Host.Styling.ThemeScope?.DecidesClasses == true)
            {
                patcher.Appliers.FollowThemeOfGestures(before);
                ctx.Host.DragAndDrop.ActiveDrag?.FollowTheme(before);
            }
        }

        // The class list the scope in progress gives a parsed one: classNames itself where the project's theme leaves its
        // decision as the parse made it, else one array per scope for as long as classNames is held, which Decide gives
        // back unchanged. The class diff and the memoization read that identity.
        internal static string[] Decide(string[] classNames)
        {
            if (s_current is not { DecidesClasses: true } scope || classNames == null)
            {
                return classNames!;
            }
            if (!scope.Decided.TryGetValue(classNames, out var decided))
            {
                decided = StyleClassOrigin.DecideAgain(classNames);
                scope.Decided.Add(classNames, decided);
            }
            return decided;
        }

        // Decide for a caller that may run outside a pass of ctx.
        internal static string[] Decide(ReconcilerContext ctx, string[] classNames)
        {
            using var scope = Use(ctx);
            return Decide(classNames);
        }

        // The mount each element a mount was made on belongs to, so a reader holding only an element finds its scope.
        private static readonly ConditionalWeakTable<VisualElement, ReconcilerContext> s_mounts = new();

        internal static void RegisterMount(VisualElement mountPoint, ReconcilerContext ctx)
        {
            s_mounts.Remove(mountPoint);
            s_mounts.Add(mountPoint, ctx);
        }

        // The context of the nearest mount point at or above element, null for an element outside every mount.
        internal static ReconcilerContext? ContextOf(VisualElement? element)
        {
            for (; element != null; element = element.hierarchy.parent)
            {
                if (s_mounts.TryGetValue(element, out var ctx))
                {
                    return ctx;
                }
            }
            return null;
        }

        // The scope the reading in progress asks, null outside a pass of a mount and outside Use.
        internal static Scope? Current => s_current;

        // The element the reading in progress holds, null where it holds none.
        internal static VisualElement? Element => s_element;

        // Makes no scope the one asked until the returned handle is disposed, for a reading every mount shares.
        internal static Restore UseNone()
        {
            var restore = new Restore(s_current, s_element);
            (s_current, s_element) = (null, null);
            return restore;
        }

        // Makes ctx's scope the one asked until the returned handle is disposed. A reader that runs outside a render
        // pass (a variant turning on, a custom property resolving again) sets it for itself, with the names the last
        // pass read.
        internal static Restore Use(ReconcilerContext? ctx) => Enter(ctx, false);

        // As Use, for a reader that holds an element and may hold no context: the element's own mount decides, and the
        // values a sheet declares are read as the cascade gives them to that element.
        internal static Restore Use(ReconcilerContext? ctx, VisualElement? element)
        {
            var restore = Enter(ctx ?? ContextOf(element), false);
            s_element = element;
            return restore;
        }

        // Makes an earlier scope of ctx the one its readers ask about element, to take off what was written under it. The
        // handle gives ctx back the scope it has now.
        internal static AsOf Under(Scope earlier, ReconcilerContext ctx, VisualElement element)
        {
            var now = ctx.Host.Styling.ThemeScope;
            ctx.Host.Styling.ThemeScope = earlier;
            return new AsOf(ctx, now, Use(ctx, element));
        }

        internal readonly struct AsOf : IDisposable
        {
            private readonly ReconcilerContext _ctx;
            private readonly Scope? _now;
            private readonly Restore _reading;

            public AsOf(ReconcilerContext ctx, Scope? now, Restore reading)
            {
                _ctx = ctx;
                _now = now;
                _reading = reading;
            }

            public void Dispose()
            {
                _reading.Dispose();
                _ctx.Host.Styling.ThemeScope = _now;
            }
        }

        // Takes a payload of element off under the scope it was put on under, and puts it on under the one ctx has now.
        // toggle does either. The passes a gate token asks for (VariantGates.VariantGatedReSync) wait for the end:
        // run while the earlier scope is asked, they would write what the element's other classes meant in it.
        internal static void Swap(Scope before, ReconcilerContext ctx, VisualElement element, Action<bool> toggle)
        {
            var reSync = ctx.Host.VariantGates.VariantGatedReSync;
            var asked = new HashSet<VisualElement>();
            ctx.Host.VariantGates.VariantGatedReSync = waiting => asked.Add(waiting);
            try
            {
                using (Under(before, ctx, element))
                {
                    toggle(false);
                }
                toggle(true);
            }
            finally
            {
                ctx.Host.VariantGates.VariantGatedReSync = reSync;
            }
            foreach (var waiting in asked)
            {
                reSync?.Invoke(waiting);
            }
        }

        // As Use, reading the sheets again first: a pass of the mount does, so a sheet attached since the last one
        // declares its tokens to it.
        internal static Restore Pass(ReconcilerContext? ctx) => Enter(ctx, true);

        private static Restore Enter(ReconcilerContext? ctx, bool reread)
        {
            var restore = new Restore(s_current, s_element);
            s_element = null;
            if (ctx != null)
            {
                // A pass nested in a pass of the same mount reads what the outer one did.
                var held = ctx.Host.Styling.ThemeScope;
                s_current = held == null || (reread && !ReferenceEquals(held, restore.Scope)) ? Refresh(ctx) : held;
            }
            return restore;
        }

        internal readonly struct Restore : IDisposable
        {
            private readonly Scope? _previous;
            private readonly VisualElement? _element;

            public Restore(Scope? previous, VisualElement? element)
            {
                _previous = previous;
                _element = element;
            }

            public Scope? Scope => _previous;

            public void Dispose()
            {
                s_current = _previous;
                s_element = _element;
            }
        }

        // Rebuilds ctx's names when a sheet at or above its theme root was attached, removed or edited since the last
        // reading, and returns the scope.
        // stylesRan is false for a caller that can come between an edit and the style pass that follows it.
        internal static Scope? Refresh(ReconcilerContext? ctx, bool stylesRan = false)
        {
            if (ctx?.Host.Panels.ThemeRoot == null)
            {
                return null;
            }
            var signature = SignatureAbove(ctx.Host.Panels.ThemeRoot);
            var held = ctx.Host.Styling.ThemeScope;
            // While a pass records, the elements cannot be brought to a new scope, so the next reading finds the change.
            if (held != null && (signature == held.Signature || ChildListWrites.IsRecording))
            {
                return held;
            }
            // Until the style pass, the values an element holds are handles into the sheet as it was before the edit, so
            // the poll takes the edit up after it. A theme root off its panel has neither.
            if (held != null && !stylesRan && ctx.Host.Panels.ThemeRoot.panel != null && HoldsAnEditedSheet(held))
            {
                return held;
            }
            return Rebuild(ctx, held, signature);
        }

        // Apart from Refresh, which every pass asks: the closure below is allocated where a method holding it starts.
        private static Scope Rebuild(ReconcilerContext ctx, Scope? held, int signature)
        {
            var weak = new WeakReference<ReconcilerContext>(ctx);
            RadiusWatchSheets.EnsureAbove(ctx.Host.Panels.ThemeRoot);
            // A scope is not written again once it is read, so an element's record of the one its classes were written
            // under (ThemedClassList) still says what each of them meant.
            var scope = new Scope
            {
                Signature = signature,
                Poll = held?.Poll ?? new ElementPoll(ctx.Host.Panels.ThemeRoot, () =>
                {
                    if (weak.TryGetTarget(out var live))
                    {
                        RefreshAfterStyles(live);
                    }
                }, PollMs, onChange: true),
            };
            scope.Poll.Start();
            for (var element = ctx.Host.Panels.ThemeRoot; element != null; element = element.hierarchy.parent)
            {
                for (var i = 0; i < element.styleSheets.count; i++)
                {
                    var sheet = element.styleSheets[i];
                    if (sheet != null && !IsVelvetsOwn(sheet))
                    {
                        scope.SheetsRead.Add((sheet, sheet.contentHash));
                    }
                    Observe(scope, sheet, false);
                }
            }
            foreach (var name in scope.Values.Keys)
            {
                if (StyleNamedTextSize.LineHeightClassOf(name) is { } lineHeightClass)
                {
                    scope.LineHeightClasses.Add(lineHeightClass);
                }
            }
            scope.DecidesClasses = scope.Cleared.Count > 0;
            foreach (var name in scope.Project)
            {
                scope.DecidesClasses |= StyleThemeClass.IsClassVariable(name.Substring(2));
            }
            ctx.Host.Styling.ThemeScope = scope;
            if (held != null)
            {
                ScopeChanged?.Invoke(ctx);
                // Before anything else runs under the new scope: a render diffs each class list against the one it last
                // wrote, and only the scope that one was written under knows what to take off.
                Reread(ctx, held);
            }
            return scope;
        }

        // Refreshes a tick after the sheets are found changed, once their style pass has run: until then an element still
        // holds the values they gave it before.
        private static void RefreshAfterStyles(ReconcilerContext ctx)
        {
            var found = SignatureAbove(ctx.Host.Panels.ThemeRoot!);
            if (ctx.Host.Styling.ThemeScope == null || found == ctx.Host.Styling.ThemeScope.Signature)
            {
                return;
            }
            ctx.Host.Panels.ThemeRoot!.schedule.Execute(() =>
            {
                if (ctx.Host.Styling.ThemeScope == null)
                {
                    return;
                }
                // Changed again since, so the style pass between was the earlier change's.
                if (SignatureAbove(ctx.Host.Panels.ThemeRoot!) != found)
                {
                    RefreshAfterStyles(ctx);
                    return;
                }
                Refresh(ctx, stylesRan: true);
            });
        }

        private static bool HoldsAnEditedSheet(Scope held)
        {
            foreach (var (sheet, contentHash) in held.SheetsRead)
            {
                if (sheet != null && sheet.contentHash != contentHash)
                {
                    return true;
                }
            }
            return false;
        }

        // A sheet Velvet attaches for its own reading, which declares nothing of the theme.
        private static bool IsVelvetsOwn(StyleSheet sheet) => RadiusWatchSheets.IsWatch(sheet) || MarkerSheets.IsMarker(sheet);

        private static int SignatureAbove(VisualElement root)
        {
            var hash = 17;
            for (var element = root; element != null; element = element.hierarchy.parent)
            {
                for (var i = 0; i < element.styleSheets.count; i++)
                {
                    var sheet = element.styleSheets[i];
                    if (sheet != null && IsVelvetsOwn(sheet))
                    {
                        continue;
                    }
                    hash = unchecked(hash * 31 + (sheet == null ? 0 : RuntimeHelpers.GetHashCode(sheet)) * 7 + (sheet == null ? 0 : sheet.contentHash));
                }
            }
            return hash;
        }

        // A sheet that reaches the bundled utilities through its imports contributes those as bundled.
        private static void Observe(Scope scope, StyleSheet? sheet, bool bundled)
        {
            if (sheet == null || RadiusWatchSheets.IsWatch(sheet))
            {
                return;
            }
            if (MarkerSheets.IsMarker(sheet))
            {
                return;
            }
            var into = bundled || VelvetStyleUtilities.IsUtilities(sheet) ? scope.Bundled : scope.Project;
            var read = ReadOf(sheet);
            if (into == scope.Project)
            {
                foreach (var value in read.Values)
                {
                    scope.Values[value.Key] = value.Value;
                }
                foreach (var count in read.Counts)
                {
                    scope.Counts[count.Key] = (scope.Counts.TryGetValue(count.Key, out var before) ? before : 0) + count.Value;
                }
                foreach (var count in read.RootCounts)
                {
                    scope.RootCounts[count.Key] = (scope.RootCounts.TryGetValue(count.Key, out var before) ? before : 0) + count.Value;
                }
            }
            foreach (var name in read.Names)
            {
                into.Add(name);
            }
            if (into == scope.Project)
            {
                foreach (var ns in read.Cleared)
                {
                    scope.Cleared.Add(ns);
                }
            }
            foreach (var imported in VelvetStyleUtilities.ImportsOf(sheet))
            {
                Observe(scope, imported, into == scope.Bundled);
            }
        }

        private static void ReadDeclaration(StyleSheet sheet, object property, bool rootRule, List<string> names, Read read)
        {
            if (s_name?.GetValue(property) is not string name || !name.StartsWith("--", StringComparison.Ordinal))
            {
                return;
            }
            names.Add(name);
            var wildcard = name.EndsWith("*", StringComparison.Ordinal);
            if (!wildcard && !name.StartsWith("--breakpoint-", StringComparison.Ordinal)
                && !name.StartsWith("--container-", StringComparison.Ordinal)
                && !name.StartsWith("--animate-", StringComparison.Ordinal)
                && !name.StartsWith("--ease-", StringComparison.Ordinal)
                && !name.StartsWith("--leading-", StringComparison.Ordinal)
                && name != "--spacing" && !name.StartsWith("--spacing-", StringComparison.Ordinal)
                && !(name.StartsWith("--text-", StringComparison.Ordinal) && name.EndsWith("--line-height", StringComparison.Ordinal)))
            {
                return;
            }
            if (s_values?.GetValue(property) is not Array handles || StyleCustomProperties.Spell(sheet, handles) is not { } text)
            {
                return;
            }
            if (!wildcard)
            {
                read.Values[name] = text;
                read.Counts[name] = read.Counts.TryGetValue(name, out var seen) ? seen + 1 : 1;
                if (rootRule)
                {
                    read.RootCounts[name] = read.RootCounts.TryGetValue(name, out var roots) ? roots + 1 : 1;
                }
            }
            else if (text.Trim() == "initial")
            {
                // `--color-*: initial` clears the namespace, `--*: initial` every one.
                read.Cleared.Add(name == "--*" ? "all-" : name.Substring(2, name.Length - 3));
            }
        }

        // Whether every selector of the rule is `:root`, the declarations of which every element of the mount reads.
        private static bool IsRootRule(object rule)
        {
            var complex = s_complex?.GetValue(rule) as Array;
            if (complex == null || complex.Length == 0 || s_selectors == null || s_parts == null || s_value == null || s_type == null)
            {
                return false;
            }
            foreach (var selector in complex)
            {
                var selectors = s_selectors.GetValue(selector) as Array;
                var parts = selectors == null || selectors.Length != 1 ? null : s_parts.GetValue(selectors.GetValue(0)) as Array;
                if (parts == null || parts.Length != 1 || s_value.GetValue(parts.GetValue(0)) as string != "root"
                    || s_type.GetValue(parts.GetValue(0))?.ToString().IndexOf("Pseudo", StringComparison.Ordinal) < 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static Read ReadOf(StyleSheet sheet)
        {
            if (s_reads.TryGetValue(sheet, out var read) && read.ContentHash == sheet.contentHash)
            {
                return read;
            }
            s_reads.Remove(sheet);
            read = new Read { ContentHash = sheet.contentHash };
            var names = new List<string>();
            if (s_rules != null && s_properties != null && s_name != null)
            {
                foreach (var rule in (Array?)s_rules.GetValue(sheet) ?? Array.Empty<object>())
                {
                    var rootRule = IsRootRule(rule);
                    foreach (var property in (Array?)s_properties.GetValue(rule) ?? Array.Empty<object>())
                    {
                        ReadDeclaration(sheet, property, rootRule, names, read);
                    }
                }
            }
            read.Names = names.ToArray();
            s_reads.Add(sheet, read);
            return read;
        }
    }
}
