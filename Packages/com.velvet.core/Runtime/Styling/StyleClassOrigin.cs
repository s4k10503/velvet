#nullable enable
using System;
using System.Runtime.CompilerServices;

namespace Velvet
{
    // What a class list handed to a node was made from, so a mount whose theme gives its classes another meaning can make
    // it again (StyleThemeTokens.Decide). A node is built outside any one mount's theme and holds the list the default
    // theme gives; the tokens as written are kept beside it here, and go with it.
    internal static class StyleClassOrigin
    {
        private sealed class Origin
        {
            // The list Step reads, null for a list that is its own source.
            public readonly string[]? Source;
            public readonly Func<string[], string[]> Step;

            public Origin(string[]? source, Func<string[], string[]> step)
            {
                Source = source;
                Step = step;
            }
        }

        private static readonly ConditionalWeakTable<string[], Origin> s_origins = new();

        // The class list of tokens as written, decided under the default theme.
        internal static string[] Parsed(string[] written)
        {
            using var theme = StyleThemeTokens.UseNone();
            var decided = StyleSpacingPrecedence.Normalize(written);
            if (written.Length > 1 && Array.Exists(written, MayBeThemed))
            {
                Record(decided, written, static tokens => StyleSpacingPrecedence.Normalize(tokens));
            }
            return decided;
        }

        private static bool MayBeThemed(string token)
            => token.IndexOf('[') < 0 && StyleThemeClass.MayBeFamilyShapedAsWritten(token);

        // An empty list may be the one array every empty list shares, and has no class to decide.
        internal static void Record(string[] derived, string[] source, Func<string[], string[]> step)
        {
            if (derived.Length > 0)
            {
                s_origins.Add(derived, new Origin(ReferenceEquals(derived, source) ? null : source, step));
            }
        }

        private sealed class StackingSplit
        {
            public string[] Stacking = Array.Empty<string>();
            public string[] Content = Array.Empty<string>();
        }

        private static readonly ConditionalWeakTable<string[], StackingSplit> s_stackingSplits = new();

        // The z-* classes of a node's list and the rest of it, the same two arrays each time the list is split.
        internal static (string[] Stacking, string[] Content) SplitStacking(string[] classNames)
        {
            if (!s_stackingSplits.TryGetValue(classNames, out var split))
            {
                split = new StackingSplit
                {
                    Stacking = Array.FindAll(classNames, StyleZIndexClass.IsZIndexClass),
                    Content = WithoutStacking(classNames),
                };
                Record(split.Content, classNames, WithoutStacking);
                s_stackingSplits.Add(classNames, split);
            }
            return (split.Stacking, split.Content);
        }

        private static string[] WithoutStacking(string[] classNames)
            => Array.FindAll(classNames, token => !StyleZIndexClass.IsZIndexClass(token));

        // classNames made again under the theme in progress; classNames itself where that gives the same tokens, and for
        // a list with no recorded origin, which another decision or a merge made.
        internal static string[] DecideAgain(string[] classNames)
        {
            if (!s_origins.TryGetValue(classNames, out var origin))
            {
                return classNames;
            }
            var decided = origin.Step(origin.Source == null ? classNames : StyleThemeTokens.Decide(origin.Source));
            return decided.AsSpan().SequenceEqual(classNames) ? classNames : decided;
        }
    }
}
