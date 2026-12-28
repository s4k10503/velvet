#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // Tailwind v4 generates a utility for each variable a theme declares in a namespace (`--color-brand` makes
    // `bg-brand`, `--radius-pill` makes `rounded-pill`): https://tailwindcss.com/docs/theme#theme-variable-namespaces.
    // The class is written as the bracketed utility reading that variable, which StyleCustomProperties resolves on
    // the element, so a theme class redeclaring the variable is followed. Variants, importance and the rule order
    // are those of the bracketed utility.
    internal static class StyleThemeClass
    {
        private readonly struct Family
        {
            public readonly string Prefix;
            public readonly string Namespace;
            public readonly string? Hint;

            public Family(string prefix, string ns, string? hint)
            {
                Prefix = prefix;
                Namespace = ns;
                Hint = hint;
            }
        }

        // The utilities Tailwind derives from --spacing, longest prefix first within a family.
        private static readonly string[] SpacingPrefixes =
        {
            "inset-x-", "inset-y-", "space-x-", "space-y-", "translate-x-", "translate-y-", "gap-x-", "gap-y-", "min-w-",
            "min-h-", "max-w-", "max-h-", "scroll-px-", "scroll-py-", "scroll-pt-", "scroll-pr-", "scroll-pb-", "scroll-pl-",
            "scroll-ps-", "scroll-pe-", "scroll-mx-", "scroll-my-", "scroll-mt-", "scroll-mr-", "scroll-mb-", "scroll-ml-",
            "scroll-ms-", "scroll-me-", "scroll-p-", "scroll-m-", "basis-", "size-", "ps-", "pe-", "pbs-", "pbe-", "ms-", "me-",
            "mbs-", "mbe-", "px-", "py-", "pt-", "pr-", "pb-", "pl-", "p-", "mx-", "my-", "mt-", "mr-", "mb-", "ml-", "m-",
            "gap-", "start-", "end-", "top-", "right-", "bottom-", "left-", "inset-bs-", "inset-be-", "inset-s-", "inset-e-",
            "inset-", "translate-", "w-", "h-",
        };

        private static readonly string[] s_containerPrefixes = { "max-w-", "min-w-", "basis-", "w-" };

        // Longest prefix first, so border-b-primary reads the colour of the bottom side before border- could take
        // `b-primary` as a name. A prefix several namespaces share (text-, shadow-, font-) lists them in the order
        // Tailwind asks them, and the first holding the name, in the project's theme or the default one, is the one read.
        private static readonly Family[] s_families = BuildFamilies();

        private static Family[] BuildFamilies()
        {
            var list = new List<Family>
            {
                new("shadow-", "shadow-", null),
                new("inset-shadow-", "inset-shadow-", null),
                new("drop-shadow-", "drop-shadow-", null),
            };
            foreach (var prefix in new[]
            {
                "border-bs-", "border-be-", "border-t-", "border-r-", "border-b-", "border-l-", "border-x-", "border-y-",
                "border-s-", "border-e-", "ring-offset-", "inset-ring-", "inset-shadow-", "drop-shadow-", "border-", "outline-",
                "divide-", "caret-", "shadow-", "ring-", "from-", "via-", "to-", "text-", "bg-",
            })
            {
                list.Add(new Family(prefix, "color-", "color"));
            }
            list.Add(new Family("text-", "text-", "length"));
            list.Add(new Family("font-", "font-", "family-name"));
            list.Add(new Family("font-", "font-weight-", "weight"));
            list.Add(new Family("tracking-", "tracking-", null));
            list.Add(new Family("leading-", "leading-", null));
            list.Add(new Family("leading-", "spacing-", "length"));
            list.Add(new Family("blur-", "blur-", null));
            list.Add(new Family("aspect-", "aspect-", null));
            list.Add(new Family("ease-", "ease-", null));
            foreach (var prefix in new[]
            {
                "rounded-tl-", "rounded-tr-", "rounded-br-", "rounded-bl-", "rounded-ss-", "rounded-se-", "rounded-ee-",
                "rounded-es-", "rounded-t-", "rounded-r-", "rounded-b-", "rounded-l-", "rounded-s-", "rounded-e-", "rounded-",
            })
            {
                list.Add(new Family(prefix, "radius-", null));
            }
            // Tailwind reads these from --spacing (the one multiplier) and the named --spacing-* keys; --container-* is
            // read after them, and ahead of the multiplier, where a utility takes both.
            foreach (var prefix in SpacingPrefixes)
            {
                list.Add(new Family(prefix, "spacing-", "length"));
            }
            foreach (var prefix in s_containerPrefixes)
            {
                list.Add(new Family(prefix, "container-", "length"));
            }
            return list.ToArray();
        }

        // Whether a project variable of this name, without the dashes in front, can change what a class means.
        internal static bool IsClassVariable(string name)
        {
            if (name == "spacing" || Array.Exists(s_families, family => name.StartsWith(family.Namespace, StringComparison.Ordinal)))
            {
                return true;
            }
            foreach (var ns in s_builtIns.Keys)
            {
                if (name.StartsWith(ns, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        // The first segment of every family prefix, so a class like `flex` or `hidden` is turned away without a lookup.
        // An array rather than a set: IsHead compares a span of the class against each, where a set would need the
        // segment cut out as a string first.
        private static readonly string[] s_heads = BuildHeads();

        private static string[] BuildHeads()
        {
            var heads = new HashSet<string>(StringComparer.Ordinal);
            foreach (var family in s_families)
            {
                heads.Add(family.Prefix.Substring(0, family.Prefix.IndexOf('-')));
            }
            var distinct = new string[heads.Count];
            heads.CopyTo(distinct);
            return distinct;
        }

        private static bool IsHead(ReadOnlySpan<char> segment)
        {
            foreach (var head in s_heads)
            {
                if (segment.SequenceEqual(head.AsSpan()))
                {
                    return true;
                }
            }
            return false;
        }

        // Whether core, read from start, opens with the first segment of a family prefix and a dash after it. Classes
        // no theme variable makes pass it too (scroll-smooth): it is the cheap test ahead of the lookups, not their
        // answer.
        private static bool IsFamilyShaped(string core, int start)
        {
            var head = start < core.Length && core[start] == '-' ? start + 1 : start;
            var dash = core.IndexOf('-', head);
            return dash != -1 && IsHead(core.AsSpan(head, dash - head));
        }

        // IsFamilyShaped asked of a class as written, its utility read past the last ':' and a bang that opens it. It fails
        // only where it fails on the class StripImportant hands on too, so a caller asks it ahead of that copy.
        internal static bool MayBeFamilyShapedAsWritten(string className)
        {
            var start = className.LastIndexOf(':') + 1;
            if (className.IndexOf('!', start) == start)
            {
                start++;
            }
            return IsFamilyShaped(className, start);
        }

        // Whether a class with none of the special characters is one a theme variable makes or a namespace's initial
        // removes, which the custom-property pass owns rather than the class list.
        internal static bool OwnsPlainToken(string core) => Normalize(core) != null || IsClearedBundled(core);

        // The classes of written that stand in next too and mean the same in both scopes; written itself where all do. A
        // class behind variants that does not leaves them, all of them, with a payload that writes nothing, so the
        // manipulators that hold their state (the element is focused) are there when next gives it one again.
        internal static string[] KeptAcross(string[] written, string[] next, StyleThemeTokens.Scope a, StyleThemeTokens.Scope z)
        {
            var kept = new List<string>(written.Length);
            var moved = false;
            foreach (var token in written)
            {
                if (Array.IndexOf(next, token) >= 0 && ReadsAlike(token, a, z))
                {
                    kept.Add(token);
                    continue;
                }
                moved = true;
                var core = StyleArbitraryValueResolver.StripImportant(token, out _);
                var variants = StyleSpacingPrecedence.VariantsLength(core);
                if (variants > 0)
                {
                    kept.Add(core.Substring(0, variants) + NoPayload);
                }
            }
            return moved ? kept.ToArray() : written;
        }

        // A bang with no class behind it, which StyleVariantPayload.Apply passes over.
        private const string NoPayload = "!";

        // Whether written is next and each of its classes means the same in both scopes.
        internal static bool SameAcross(string[] written, string[] next, StyleThemeTokens.Scope a, StyleThemeTokens.Scope z)
            => written.Length == next.Length && ReferenceEquals(KeptAcross(written, next, a, z), written);

        private static bool ReadsAlike(string token, StyleThemeTokens.Scope a, StyleThemeTokens.Scope z)
        {
            if (!MayBeFamilyShapedAsWritten(token))
            {
                return true;
            }
            var core = StyleArbitraryValueResolver.StripImportant(token, out _);
            core = core.Substring(StyleSpacingPrecedence.VariantsLength(core));
            return Read(core, a) == Read(core, z) && IsClearedBundled(core, a) == IsClearedBundled(core, z);
        }

        // The scale names Tailwind and the bundled sheets give a namespace by default, which its `initial` removes.
        internal static bool IsBuiltInName(string ns, string name)
            => s_builtIns.TryGetValue(ns, out var names) && names.Contains(name);

        // Names whose utilities Tailwind writes with no theme variable, which a namespace's `initial` therefore leaves.
        // Fixed ones ignore a variable of their name; the others read it first.
        internal static bool IsStaticName(string ns, string name)
            => ns switch
            {
                "leading-" or "blur-" or "animate-" => name == "none",
                "radius-" => name is "none" or "full",
                "aspect-" => name is "auto" or "square",
                _ => IsFixedName(ns, name),
            };

        private static bool IsFixedName(string ns, string name) => ns switch
        {
            "color-" => name is "transparent" or "current" or "inherit",
            "shadow-" or "inset-shadow-" or "drop-shadow-" => name == "none",
            _ => false,
        };

        private static readonly Dictionary<string, HashSet<string>> s_builtIns = new(StringComparer.Ordinal)
        {
            ["shadow-"] = new(StringComparer.Ordinal) { "2xs", "xs", "sm", "md", "lg", "xl", "2xl", "none" },
            ["inset-shadow-"] = new(StringComparer.Ordinal) { "2xs", "xs", "sm", "none" },
            ["drop-shadow-"] = new(StringComparer.Ordinal) { "xs", "sm", "md", "lg", "xl", "2xl", "none" },
            ["blur-"] = new(StringComparer.Ordinal) { "xs", "sm", "md", "lg", "xl", "2xl", "3xl", "none" },
            ["font-weight-"] = new(StringComparer.Ordinal)
                { "thin", "extralight", "light", "normal", "medium", "semibold", "bold", "extrabold", "black" },
            ["font-"] = new(StringComparer.Ordinal) { "sans", "serif", "mono" },
            ["tracking-"] = new(StringComparer.Ordinal) { "tighter", "tight", "normal", "wide", "wider", "widest" },
            ["leading-"] = new(StringComparer.Ordinal) { "none", "tight", "snug", "normal", "relaxed", "loose" },
            ["aspect-"] = new(StringComparer.Ordinal) { "square", "video", "auto" },
            ["ease-"] = new(StringComparer.Ordinal) { "in", "out", "in-out" },
            ["container-"] = new(StringComparer.Ordinal)
                { "3xs", "2xs", "xs", "sm", "md", "lg", "xl", "2xl", "3xl", "4xl", "5xl", "6xl", "7xl" },
            ["animate-"] = new(StringComparer.Ordinal) { "spin", "ping", "pulse", "bounce", "none" },
            ["breakpoint-"] = new(StringComparer.Ordinal) { "sm", "md", "lg", "xl", "2xl" },
        };

        private const int MaxCached = 4096;

        // The bracketed utility core stands for, or null where core is no utility a declared theme variable makes.
        // core carries no important bang and no variant. Null as well outside a mount's pass (StyleThemeTokens.Use).
        internal static string? Normalize(string core) => Read(core).Utility;

        // The second utility Tailwind writes for a core, null where it writes one. With `--spacing-s-5` declared,
        // inset-s-5 is `inset-s-` of 5, which Normalize gives, and `inset-` of s-5, which this gives. Tailwind emits each
        // where its own property sorts, so this one, whose prefix is the shorter, comes first. With `--color-x-2` declared,
        // border-x-2 keeps its own rule and its place on the class list: Normalize gives null and this the colour.
        internal static string? General(string core) => Read(core).General;

        // Whether a theme variable makes the class write something, in place of its rule or beside it.
        internal static bool IsRead(string core) => Read(core) != (null, null);

        // Puts into replaced the gate tokens of classNames whose default meaning the theme replaced or removed. A text
        // size it declares is not one: the line height paired with it is read off the class.
        internal static void CollectReplacedGates(string[] classNames, List<string> replaced)
        {
            foreach (var className in classNames)
            {
                if (string.IsNullOrEmpty(className) || !MayBeFamilyShapedAsWritten(className))
                {
                    continue;
                }
                var core = StyleArbitraryValueResolver.StripImportant(className, out _);
                if (OwnsPlainToken(core) && Normalize(core)?.StartsWith("text-[length:", StringComparison.Ordinal) != true
                    && StyleVariantPayload.IsVariantGateToken(core))
                {
                    replaced.Add(core);
                }
            }
        }

        private static (string? Utility, string? General) Read(string core)
            => StyleThemeTokens.Current is { } scope ? Read(core, scope) : (null, null);

        private static (string? Utility, string? General) Read(string core, StyleThemeTokens.Scope scope)
        {
            if (core.Length < 3 || core.IndexOf('[') >= 0 || core.IndexOf('(') >= 0)
            {
                return (null, null);
            }
            if (!scope.ReadClasses.TryGetValue(core, out var read))
            {
                read = Resolve(core, scope);
                if (scope.ReadClasses.Count < MaxCached)
                {
                    scope.ReadClasses[core] = read;
                }
            }
            return read;
        }

        private static (string? Utility, string? General) Resolve(string core, StyleThemeTokens.Scope scope)
        {
            var negative = core[0] == '-';
            var unsigned = negative ? core.Substring(1) : core;
            string? longest = null;
            string? builtIn = null;
            string? utility = null;
            // The prefix a family of which holds the name, whose other families are not asked.
            string? settled = null;
            var read = default(Family);
            foreach (var family in s_families)
            {
                if (!unsigned.StartsWith(family.Prefix, StringComparison.Ordinal) || family.Prefix == settled
                    || (negative && family.Namespace != "spacing-"))
                {
                    continue;
                }
                longest ??= family.Prefix;
                var rest = unsigned.Substring(family.Prefix.Length);
                // A ring offset's bare number is its width, whatever colour the project names by it.
                if (family.Prefix == "ring-offset-" && IsMultiple(rest))
                {
                    settled = family.Prefix;
                    continue;
                }
                if (TryRewrite(scope, family, rest, negative, out var rewritten))
                {
                    if (utility != null)
                    {
                        return (utility, rewritten);
                    }
                    (utility, settled, read) = (rewritten, family.Prefix, family);
                    continue;
                }
                if (family.Prefix == longest)
                {
                    builtIn ??= BuiltIn(scope, family, rest, negative);
                }
                if (HoldsByDefault(scope, family, rest))
                {
                    settled = family.Prefix;
                }
            }
            if (utility == null)
            {
                return (null, null);
            }
            var own = read.Prefix == longest;
            builtIn = own ? BareRadius(scope, unsigned) : builtIn;
            return builtIn != null ? (builtIn, utility)
                : KeepsItsRule(scope, core, unsigned, read, own) ? (null, utility)
                : (utility, null);
        }

        // Whether the default theme has the name in the family's namespace.
        private static bool HoldsByDefault(StyleThemeTokens.Scope scope, in Family family, string rest)
        {
            var slash = rest.IndexOf('/');
            var name = slash < 0 ? rest : rest.Substring(0, slash);
            return !scope.ClearsBundled(family.Namespace, name)
                && (scope.Bundled.Contains("--" + family.Namespace + name) || IsBuiltInName(family.Namespace, name))
                // leading-none asks --spacing-none before it falls back to 1.
                && (family.Namespace != "leading-" || name != "none");
        }

        // `rounded-t`, whose rule reads the default radius, as the bracketed utility a project's `--radius-t` comes ahead of.
        private static string? BareRadius(StyleThemeTokens.Scope scope, string core)
        {
            foreach (var family in s_families)
            {
                if (family.Namespace == "radius-" && family.Prefix.Length == core.Length + 1
                    && family.Prefix.StartsWith(core, StringComparison.Ordinal) && !scope.ClearsBundled("radius-", "default"))
                {
                    return family.Prefix + "[var(--radius-default)]";
                }
            }
            return null;
        }

        // Whether the rule core has without the project's variable is one Tailwind goes on writing beside the utility the
        // variable gives. It is where another prefix gives it (border-x-2 beside `--color-x-2`) or the whole name does
        // (text-center beside `--color-center`), and is not where it is the value the prefix read falls back to (border-2
        // beside `--color-2`, text-lg beside `--color-lg`).
        private static bool KeepsItsRule(StyleThemeTokens.Scope scope, string core, string unsigned, in Family read, bool own)
        {
            if (IsClearedBundled(core) || !HasRule(core))
            {
                return false;
            }
            if (!own)
            {
                return true;
            }
            var name = unsigned.Substring(read.Prefix.Length);
            if (read.Namespace is not ("color-" or "text-") || name.IndexOf('/') >= 0 || IsMultiple(name))
            {
                return false;
            }
            foreach (var family in s_families)
            {
                if (family.Prefix == read.Prefix && HoldsByDefault(scope, family, name))
                {
                    return false;
                }
            }
            return true;
        }

        // Whether core means something without a theme variable: a bundled rule, a value written inline, or a name a C#
        // painter reads.
        private static bool HasRule(string core)
        {
            if (StyleUtilityProperties.TryGet(core, out _) || Array.IndexOf(s_painted, core) >= 0
                || (core.StartsWith("bg-", StringComparison.Ordinal) && StyleGradientClass.IsGradientClass(core))
                || StyleArbitraryValueResolver.TryParseLayerQuietly(core, out _))
            {
                return true;
            }
            foreach (var prefix in s_paintedSteps)
            {
                if (core.StartsWith(prefix, StringComparison.Ordinal) && IsMultiple(core.Substring(prefix.Length)))
                {
                    return true;
                }
            }
            return core.StartsWith(InsetShadowPrefix, StringComparison.Ordinal)
                && IsBuiltInName(InsetShadowPrefix, core.Substring(InsetShadowPrefix.Length));
        }

        private const string InsetShadowPrefix = "inset-shadow-";

        private static readonly string[] s_painted =
        {
            "border-solid", "border-dashed", "border-dotted", "ring-inset", "inset-ring", "outline-none",
            "divide-x", "divide-y", "divide-x-reverse", "divide-y-reverse", "divide-solid", "divide-dashed", "divide-dotted",
            "text-wrap", "text-nowrap", "text-balance", "text-pretty",
        };

        private static readonly string[] s_paintedSteps =
        {
            "divide-x-", "divide-y-", "inset-ring-", "ring-offset-", "outline-offset-",
        };

        // The bracketed utility a class of the default theme stands for, null where family reads none from rest or the
        // project cleared it.
        private static string? BuiltIn(StyleThemeTokens.Scope scope, in Family family, string rest, bool negative)
        {
            var slash = rest.IndexOf('/');
            var name = slash < 0 ? rest : rest.Substring(0, slash);
            if (scope.ClearsBundled(family.Namespace, name))
            {
                return null;
            }
            if (family.Namespace != "spacing-")
            {
                var property = "--" + family.Namespace + name;
                return scope.Bundled.Contains(property)
                    ? family.Prefix + "[" + (family.Hint == null ? string.Empty : family.Hint + ":") + "var(" + property + ")]"
                        + (slash < 0 ? string.Empty : rest.Substring(slash))
                    : null;
            }
            if (slash >= 0 || ClearsNumericSpacing(scope, name))
            {
                return null;
            }
            var inset = family.Prefix.StartsWith("inset-", StringComparison.Ordinal);
            var value = StyleArbitraryValueResolver.TryGetSpacingPx(name, out var px) ? Px(px)
                : name == "full" && (inset || family.Prefix.StartsWith("translate-", StringComparison.Ordinal)) ? "100%"
                : name == "auto" && inset && !negative ? "auto"
                : null;
            return value == null ? null : (negative ? "-" : string.Empty) + family.Prefix + "[" + value + "]";
        }

        private static bool TryRewrite(StyleThemeTokens.Scope scope, in Family family, string rest, bool negative, out string rewritten)
        {
            rewritten = string.Empty;
            var slash = rest.IndexOf('/');
            var name = slash < 0 ? rest : rest.Substring(0, slash);
            // A colour takes an opacity modifier, and a font size a line height (text-lg/7).
            if (name.Length == 0 || !IsName(name) || (slash >= 0 && family.Namespace != "color-" && family.Namespace != "text-")
                || IsFixedName(family.Namespace, name) || scope.ClearsBundled(family.Namespace, name))
            {
                return false;
            }
            var hint = family.Hint == null ? string.Empty : family.Hint + ":";
            var property = "--" + family.Namespace + name;
            var sign = negative ? "-" : string.Empty;
            var core = family.Prefix + rest;
            if (family.Namespace == "spacing-" && TryRewriteSpacing(scope, family, name, sign, Generates(scope, core, family, name, false, property), out rewritten))
            {
                return true;
            }
            if (Generates(scope, core, family, name, slash >= 0, property))
            {
                // An easing function a sheet declares once is written into the class, as read from the sheet.
                if (family.Namespace == "ease-" && scope.Counts.TryGetValue(property, out var declared) && declared == 1
                    && scope.Values.TryGetValue(property, out var easing))
                {
                    rewritten = family.Prefix + "[" + easing.Trim().Replace(' ', '_') + "]";
                    return true;
                }
                rewritten = sign + family.Prefix + "[" + hint + "var(" + property + ")]" + (slash < 0 ? string.Empty : rest.Substring(slash));
                return true;
            }
            return false;
        }

        // A variable the bundled sheets declare already has its utilities where the sheet or a palette name gives
        // them; the class is read here when it is a form those do not give (a modifier, a border side), or when a
        // project sheet declares a variable the class's rule does not read. A named spacing key is read before the
        // multiplier, so it overrides the bundled numeric utility of its name.
        private static bool Generates(StyleThemeTokens.Scope scope, string core, in Family family, string name, bool modified, string property)
        {
            if (scope.Project.Contains(property))
            {
                return modified || family.Namespace == "spacing-" || family.Namespace == "ease-"
                    || !scope.Bundled.Contains(property) || !StyleUtilityProperties.TryGet(core, out _);
            }
            if (family.Namespace != "color-" || !scope.Bundled.Contains(property))
            {
                return false;
            }
            return !VelvetPalette.TryGet(name, out _) && (modified || !StyleUtilityProperties.TryGet(core, out _));
        }

        // The variable reading of a class a bundled rule writes with a variable the project declares again (rounded-lg
        // beside the project's own --radius-lg), whose value the names' static scales no longer give. Normalize leaves
        // such a class to its rule.
        internal static string? Redeclared(string core)
        {
            if (StyleThemeTokens.Current is not { } scope || !StyleUtilityProperties.TryGet(core, out _))
            {
                return null;
            }
            foreach (var family in s_families)
            {
                if (family.Namespace != "spacing-" && core.StartsWith(family.Prefix, StringComparison.Ordinal)
                    && scope.Project.Contains("--" + family.Namespace + core.Substring(family.Prefix.Length))
                    && scope.Bundled.Contains("--" + family.Namespace + core.Substring(family.Prefix.Length)))
                {
                    return family.Prefix + "[" + (family.Hint == null ? string.Empty : family.Hint + ":")
                        + "var(--" + family.Namespace + core.Substring(family.Prefix.Length) + ")]";
                }
            }
            return null;
        }

        // Tailwind's spacing scale: a named --spacing-<name> key is read first, and a number is that many of the one
        // --spacing unit. Written with the literal where one rule declares the variable, so the class is a fixed value
        // that nothing watches; otherwise as a var() the element reads.
        private static bool TryRewriteSpacing(StyleThemeTokens.Scope scope, in Family family, string name, string sign,
            bool keyed, out string rewritten)
        {
            rewritten = string.Empty;
            var hint = family.Hint + ":";
            var property = "--spacing-" + name;
            if (keyed && scope.TryGetSinglePx(property, out var named))
            {
                rewritten = sign + family.Prefix + "[" + hint + Px(named) + "]";
                return true;
            }
            if (keyed || !scope.Project.Contains("--spacing") || scope.Project.Contains(property)
                || CountOf(name) is not { } count
                || (Array.IndexOf(s_containerPrefixes, family.Prefix) >= 0 && scope.Project.Contains("--container-" + name)))
            {
                return false;
            }
            rewritten = sign + family.Prefix + "[" + hint + Multiple(scope, count) + "]";
            return true;
        }

        private static string Multiple(StyleThemeTokens.Scope scope, string count)
            => scope.TryGetSinglePx("--spacing", out var unit)
                ? Px(unit * (float)double.Parse(count, System.Globalization.CultureInfo.InvariantCulture))
                : "calc(var(--spacing)*" + count + ")";

        // The leading utility the slash of a text size stands for (text-sm/6), null where the theme gives the suffix
        // none. It reads a `--leading-*` key and a multiple of `--spacing`; unlike leading-*, no `--spacing-*` key.
        internal static string? SlashLeading(string suffix, out bool cleared)
        {
            cleared = false;
            if (StyleThemeTokens.Current is not { } scope)
            {
                return null;
            }
            var leading = "leading-" + suffix;
            if (scope.Project.Contains("--" + leading))
            {
                return Normalize(leading);
            }
            if (CountOf(suffix) is not { } count)
            {
                cleared = scope.ClearsBundled("leading-", suffix);
                return null;
            }
            if (scope.Project.Contains("--spacing"))
            {
                return "leading-[length:" + Multiple(scope, count) + "]";
            }
            cleared = scope.Cleared.Contains("all-");
            return null;
        }

        private static string Px(float value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "px";

        private static bool IsMultiple(string name)
            => double.TryParse(name, System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out _);

        // The count of --spacing units a spacing name gives, null for one that gives none: a multiple of 0.25, or a step
        // the bundled sheets spell with a dash (`0-5` for 0.5).
        private static string? CountOf(string name)
            => name != "px" && StyleArbitraryValueResolver.TryGetSpacingPx(name, out _) ? name.Replace('-', '.') : null;

        // Whether the class is a utility the bundled sheets or Velvet give a name in a namespace a project sheet set to
        // initial and declares no token for, which that namespace's `initial` removes.
        internal static bool IsClearedBundled(string core)
            => StyleThemeTokens.Current is { } scope && IsClearedBundled(core, scope);

        private static bool IsClearedBundled(string core, StyleThemeTokens.Scope scope)
        {
            if (scope.Cleared.Count == 0 || core.Length < 3 || core.IndexOf('[') >= 0)
            {
                return false;
            }
            var unsigned = core[0] == '-' ? core.Substring(1) : core;
            foreach (var family in s_families)
            {
                if (!unsigned.StartsWith(family.Prefix, StringComparison.Ordinal))
                {
                    continue;
                }
                var rest = unsigned.Substring(family.Prefix.Length);
                var slash = rest.IndexOf('/');
                var name = slash < 0 ? rest : rest.Substring(0, slash);
                if (name.Length > 0 && IsName(name) && (scope.ClearsBundled(family.Namespace, name)
                    || (family.Namespace == "spacing-" && ClearsNumericSpacing(scope, name))))
                {
                    return true;
                }
            }
            return false;
        }

        // `--*: initial` removes the multiplier and the bundled numeric steps with it, unless the project declares
        // --spacing itself.
        private static bool ClearsNumericSpacing(StyleThemeTokens.Scope scope, string name)
            => scope.Cleared.Contains("all-") && !scope.Project.Contains("--spacing") && !scope.Project.Contains("--spacing-" + name)
                && CountOf(name) != null;

        private static bool IsName(string name)
        {
            foreach (var c in name)
            {
                if (!(c >= 'a' && c <= 'z') && !(c >= 'A' && c <= 'Z') && !(c >= '0' && c <= '9') && c != '-' && c != '.')
                {
                    return false;
                }
            }
            return true;
        }
    }
}
