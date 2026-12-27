#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// CSS's transition of a property an element inherits while an ancestor transitions it: the element starts its own,
    /// from what it shows to the value the ancestor transitions to, on its own duration, delay and curve, and once that
    /// is over shows what the ancestor shows. UI Toolkit instead starts a run toward each value the ancestor's passes
    /// through.
    /// </summary>
    /// <remarks>
    /// The element's run is started by writing the ancestor's end value inline, which UI Toolkit transitions to as any
    /// inline write and then leaves the property to, starting nothing in later style passes. The value is taken off once
    /// the run is over, and a run UI Toolkit starts after that, toward the same end, is cancelled in the style pass that
    /// starts it. InheritedTransitionPanelTests holds the timings.
    /// </remarks>
    internal static class StyleInheritedTransition
    {
        internal sealed class Longhand
        {
            public readonly string Name;
            private readonly string? _shorthand;
            private readonly StyleLonghand _longhand;
            private readonly PropertyInfo? _computed;
            public readonly Func<IStyle, object?> Inline;
            public readonly Action<IStyle, object> Write;
            public readonly Action<IStyle> Clear;
            private int? _id;
            private object?[]? _cancelArguments;

            public Longhand(string name, StyleLonghand longhand, EngineMember computed, Func<IStyle, object?> inline,
                Action<IStyle, object> write, Action<IStyle> clear, string? shorthand = null)
            {
                Name = name;
                _longhand = longhand;
                _shorthand = shorthand;
                _computed = computed.ResolveProperty();
                Inline = inline;
                Write = write;
                Clear = clear;
            }

            public bool ClassHolds(VisualElement element) => StyleArbitraryValueResolver.HoldsInline(element, _longhand);

            public bool Declaration(string name) => name == Name || name == _shorthand || name == "all";

            public bool Resolves => _computed != null && Id() != null;

            private int? Id()
            {
                if (_id == null && s_nameId?.GetValue(new StylePropertyName(Name)) is { } boxed)
                {
                    _id = Convert.ToInt32(boxed);
                    _cancelArguments = new[] { boxed };
                }
                return _id;
            }

            // An enum as its number, which is what a running transition holds.
            public object? Computed(VisualElement element)
            {
                var value = StyleCascade.Computed(element) is { } style ? _computed!.GetValue(style) : null;
                return value is Enum number ? Convert.ToInt32(number) : value;
            }

            public bool Runs(VisualElement element) => RunningStyleAnimations.Of(element, Id()!.Value) == true;

            public void Cancel(VisualElement element)
            {
                s_cancel!.Invoke(element, _cancelArguments!);
                CancelledTransitionEvents.Forget(element, _cancelArguments![0]);
            }

            public bool Transitions(VisualElement element)
            {
                var (duration, delay, _) = StyleCascade.Transition(element, Name, _shorthand);
                return Math.Max(duration, 0f) + delay > 0f;
            }
        }

        private sealed class State
        {
            public readonly object Target;
            // Whether the element holds Target inline, as this class wrote it.
            public bool Holding;

            public State(object target) => Target = target;
        }

        private static readonly PropertyInfo? s_nameId = EngineMember.StylePropertyNameId.ResolveProperty();
        private static readonly MethodInfo? s_cancel = EngineMember.CancelStyleAnimation.ResolveMethod();

        /// <summary>
        /// The inherited longhands UI Toolkit interpolates, and visibility. InheritedTransitionLonghandSetTests derives
        /// the set from the engine and fails when this one differs.
        /// </summary>
        internal static readonly Longhand[] Longhands =
        {
            new("color", StyleLonghand.Color, EngineMember.ComputedStyleColor,
                s => s.color.keyword == StyleKeyword.Null ? null : (object)s.color.value,
                (s, v) => s.color = (Color)v, s => s.color = StyleKeyword.Null),
            new("font-size", StyleLonghand.FontSize, EngineMember.ComputedStyleFontSize,
                s => s.fontSize.keyword == StyleKeyword.Null ? null : (object)s.fontSize.value,
                (s, v) => s.fontSize = (Length)v, s => s.fontSize = StyleKeyword.Null),
            new("letter-spacing", StyleLonghand.LetterSpacing, EngineMember.ComputedStyleLetterSpacing,
                s => s.letterSpacing.keyword == StyleKeyword.Null ? null : (object)s.letterSpacing.value,
                (s, v) => s.letterSpacing = (Length)v, s => s.letterSpacing = StyleKeyword.Null),
            new("word-spacing", StyleLonghand.WordSpacing, EngineMember.ComputedStyleWordSpacing,
                s => s.wordSpacing.keyword == StyleKeyword.Null ? null : (object)s.wordSpacing.value,
                (s, v) => s.wordSpacing = (Length)v, s => s.wordSpacing = StyleKeyword.Null),
            new("-unity-paragraph-spacing", StyleLonghand.UnityParagraphSpacing, EngineMember.ComputedStyleUnityParagraphSpacing,
                s => s.unityParagraphSpacing.keyword == StyleKeyword.Null ? null : (object)s.unityParagraphSpacing.value,
                (s, v) => s.unityParagraphSpacing = (Length)v, s => s.unityParagraphSpacing = StyleKeyword.Null),
            new("-unity-text-outline-color", StyleLonghand.UnityTextOutlineColor, EngineMember.ComputedStyleUnityTextOutlineColor,
                s => s.unityTextOutlineColor.keyword == StyleKeyword.Null ? null : (object)s.unityTextOutlineColor.value,
                (s, v) => s.unityTextOutlineColor = (Color)v, s => s.unityTextOutlineColor = StyleKeyword.Null,
                "-unity-text-outline"),
            new("-unity-text-outline-width", StyleLonghand.UnityTextOutlineWidth, EngineMember.ComputedStyleUnityTextOutlineWidth,
                s => s.unityTextOutlineWidth.keyword == StyleKeyword.Null ? null : (object)s.unityTextOutlineWidth.value,
                (s, v) => s.unityTextOutlineWidth = (float)v, s => s.unityTextOutlineWidth = StyleKeyword.Null,
                "-unity-text-outline"),
            new("text-shadow", StyleLonghand.TextShadow, EngineMember.ComputedStyleTextShadow,
                s => s.textShadow.keyword == StyleKeyword.Null ? null : (object)s.textShadow.value,
                (s, v) => s.textShadow = (TextShadow)v, s => s.textShadow = StyleKeyword.Null),
            new("visibility", StyleLonghand.Visibility, EngineMember.ComputedStyleVisibility,
                s => s.visibility.keyword == StyleKeyword.Null ? null : (object)(int)s.visibility.value,
                (s, v) => s.visibility = (Visibility)(int)v, s => s.visibility = StyleKeyword.Null),
            new("-unity-font-definition", StyleLonghand.UnityFontDefinition, EngineMember.ComputedStyleUnityFontDefinition,
                s => s.unityFontDefinition.keyword == StyleKeyword.Null ? null : (object)s.unityFontDefinition.value,
                (s, v) => s.unityFontDefinition = (FontDefinition)v, s => s.unityFontDefinition = StyleKeyword.Null),
            new("-unity-font-style", StyleLonghand.UnityFontStyle, EngineMember.ComputedStyleUnityFontStyleAndWeight,
                s => s.unityFontStyleAndWeight.keyword == StyleKeyword.Null
                    ? null : (object)(int)s.unityFontStyleAndWeight.value,
                (s, v) => s.unityFontStyleAndWeight = (FontStyle)(int)v,
                s => s.unityFontStyleAndWeight = StyleKeyword.Null),
            new("-unity-material", StyleLonghand.UnityMaterial, EngineMember.ComputedStyleUnityMaterial,
                s => s.unityMaterial.keyword == StyleKeyword.Null ? null : (object)s.unityMaterial.value,
                (s, v) => s.unityMaterial = (MaterialDefinition)v, s => s.unityMaterial = StyleKeyword.Null),
        };

        private static readonly FieldInfo? s_accessor = EngineMember.ElementInlineStyleAccess.ResolveField();
        private static readonly PropertyInfo? s_inlineRule = EngineMember.InlineStyleAccessInlineRule.ResolveProperty();
        private static readonly FieldInfo? s_inlineRuleSheet = EngineMember.InlineRuleSheet.ResolveField();
        private static readonly FieldInfo? s_inlineRuleRule = EngineMember.InlineRuleRule.ResolveField();
        private static readonly PropertyInfo? s_ruleProperties = EngineMember.StyleRuleProperties.ResolveProperty();
        private static readonly PropertyInfo? s_propertyName = EngineMember.StylePropertyName.ResolveProperty();

        private static readonly ConditionalWeakTable<VisualElement, State?[]> s_states = new();

        /// <summary>Whether <see cref="Follow"/> has anything to read for the element.</summary>
        internal static bool Concerns(VisualElement element)
        {
            if (s_states.TryGetValue(element, out _))
            {
                return true;
            }
            for (var up = element.hierarchy.parent; up != null; up = up.hierarchy.parent)
            {
                if (RunningStyleAnimations.Any(up) == true)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Brings the element's inherited longhands to what CSS runs for them, once its style pass has resolved them.
        /// Where an engine member does not resolve, UI Toolkit's runs are left as they are.
        /// </summary>
        internal static void Follow(VisualElement element)
        {
            if (s_cancel == null || !BorderPreflight.CanMatch || element.hierarchy.parent is not { } parent)
            {
                return;
            }
            try
            {
                Follow(element, parent);
            }
            catch (Exception exception) when (IsEngineFailure(exception))
            {
                // MUTANT_SURVIVES(unreachable): reached only where an engine member throws, which nothing the suites
                // drive makes it do.
                s_states.Remove(element);
            }
        }

        private static bool IsEngineFailure(Exception exception) => exception is TargetInvocationException
            or TargetException or ArgumentException or MemberAccessException or NotSupportedException
            or InvalidCastException;

        private static void Follow(VisualElement element, VisualElement parent)
        {
            s_states.TryGetValue(element, out var states);
            var wrote = false;
            for (var i = 0; i < Longhands.Length; i++)
            {
                var longhand = Longhands[i];
                var state = states?[i];
                if (!longhand.Resolves || (state == null && !AncestorRuns(element, longhand)))
                {
                    continue;
                }
                var next = Next(element, parent, longhand, state, ref wrote);
                if (next != null || states != null)
                {
                    states ??= s_states.GetValue(element, static _ => new State?[Longhands.Length]);
                    states[i] = next;
                }
            }
            if (states != null && Array.TrueForAll(states, state => state == null))
            {
                s_states.Remove(element);
            }
            // The element's children are styled next, and are cached under this hash.
            if (wrote)
            {
                InheritedStyleHash.Refresh(element);
            }
        }

        private static State? Next(VisualElement element, VisualElement parent, Longhand longhand, State? state,
            ref bool wrote)
        {
            var inline = longhand.Inline(element.style);
            // Someone else's inline value, which declares the property.
            if (inline != null
                && (longhand.ClassHolds(element) || !(state is { Holding: true } && Equals(inline, state.Target))))
            {
                return null;
            }
            if (RulesDeclare(element, longhand) || Target(element, longhand) is not { } target)
            {
                if (state is { Holding: true })
                {
                    longhand.Clear(element.style);
                    wrote = true;
                }
                return null;
            }
            if (state != null && Equals(state.Target, target))
            {
                if (state.Holding)
                {
                    if (!longhand.Runs(element))
                    {
                        Release(element, longhand, state);
                        wrote = true;
                    }
                }
                else if (longhand.Runs(element))
                {
                    longhand.Cancel(element);
                    wrote = true;
                }
                else if (!AncestorRuns(element, longhand))
                {
                    return null;
                }
                return state;
            }
            // Where the parent shows the value being transitioned to, UI Toolkit's own run is CSS's.
            if (state is not { Holding: true } && Equals(longhand.Computed(parent), target))
            {
                return null;
            }
            if (!longhand.Transitions(element))
            {
                if (state is { Holding: true })
                {
                    Release(element, longhand, state);
                    wrote = true;
                }
                return null;
            }
            var next = new State(target) { Holding = true };
            longhand.Write(element.style, target);
            wrote = true;
            if (!longhand.Runs(element))
            {
                Release(element, longhand, next);
            }
            return next;
        }

        private static void Release(VisualElement element, Longhand longhand, State state)
        {
            state.Holding = false;
            // A class that writes the value the element already holds writes nothing UI Toolkit records.
            if (longhand.ClassHolds(element))
            {
                return;
            }
            longhand.Clear(element.style);
            if (longhand.Runs(element))
            {
                longhand.Cancel(element);
            }
        }

        /// <summary>A transition on the element ended: takes off each value whose run is over.</summary>
        internal static void Ended(VisualElement element)
        {
            if (!s_states.TryGetValue(element, out var states))
            {
                return;
            }
            var wrote = false;
            for (var i = 0; i < Longhands.Length; i++)
            {
                if (states[i] is { Holding: true } state && !Longhands[i].Runs(element)
                    && Equals(Longhands[i].Inline(element.style), state.Target))
                {
                    Release(element, Longhands[i], state);
                    wrote = true;
                }
            }
            if (wrote)
            {
                InheritedStyleHash.Refresh(element);
            }
        }

        /// <summary>
        /// A font class wrote the longhand. Where it wrote the value held here, only this tells the two apart.
        /// </summary>
        internal static void ClassWrote(VisualElement element, string name)
        {
            if (s_states.TryGetValue(element, out var states))
            {
                states[Array.FindIndex(Longhands, longhand => longhand.Name == name)] = null;
            }
        }

        /// <summary>
        /// Has each descendant with a transition of its own for a longhand the element runs follow that run. One Velvet
        /// did not create, timed by a stylesheet alone, is not watched until then, and so has had no style pass to follow
        /// from: its run is dated back to the element's style change.
        /// </summary>
        internal static void Reach(VisualElement element)
        {
            if (s_cancel == null || !BorderPreflight.CanMatch)
            {
                return;
            }
            foreach (var longhand in Longhands)
            {
                if (longhand.Resolves && longhand.Runs(element))
                {
                    ReachBelow(element, element);
                    return;
                }
            }
        }

        private static void ReachBelow(VisualElement running, VisualElement parent)
        {
            for (var i = 0; i < parent.hierarchy.childCount; i++)
            {
                var child = parent.hierarchy[i];
                if (!child.ClassListContains(StyleTransitionBehavior.WatchClass) && TransitionsWith(child, running))
                {
                    StyleTransitionBehavior.Watch(child);
                    Follow(child);
                    DateFrom(child, running);
                }
                ReachBelow(running, child);
            }
        }

        private static bool TransitionsWith(VisualElement element, VisualElement running)
        {
            foreach (var longhand in Longhands)
            {
                if (longhand.Resolves && longhand.Runs(running) && longhand.Transitions(element))
                {
                    return true;
                }
            }
            return false;
        }

        private static void DateFrom(VisualElement element, VisualElement running)
        {
            if (!s_states.TryGetValue(element, out var states))
            {
                return;
            }
            for (var i = 0; i < Longhands.Length; i++)
            {
                var property = new StylePropertyName(Longhands[i].Name);
                if (states[i] is { Holding: true }
                    && StyleTransitionInterpolation.Running(running, property) is { } change)
                {
                    StyleTransitionInterpolation.StartFrom(element, property, change.Since);
                }
            }
        }

        internal static void Forget(VisualElement element)
        {
            if (!s_states.TryGetValue(element, out var states))
            {
                return;
            }
            for (var i = 0; i < Longhands.Length; i++)
            {
                if (states[i] is { Holding: true } state && Equals(Longhands[i].Inline(element.style), state.Target))
                {
                    Longhands[i].Clear(element.style);
                }
            }
            s_states.Remove(element);
        }

        private static bool AncestorRuns(VisualElement element, Longhand longhand)
        {
            for (var up = element.hierarchy.parent; up != null; up = up.hierarchy.parent)
            {
                if (longhand.Runs(up))
                {
                    return true;
                }
            }
            return false;
        }

        // The value CSS's after-change style gives the element: the end of the transition its nearest ancestor runs,
        // or what the nearest one declaring the property computes, and the initial value where neither is found.
        private static object? Target(VisualElement element, Longhand longhand)
        {
            var root = element;
            for (var up = element.hierarchy.parent; up != null; up = up.hierarchy.parent)
            {
                root = up;
                var written = s_states.TryGetValue(up, out var states)
                    && states[Array.IndexOf(Longhands, longhand)] is { Holding: true } state
                    && Equals(longhand.Inline(up.style), state.Target);
                if (written)
                {
                    continue;
                }
                if (StyleTransitionInterpolation.Running(up, new StylePropertyName(longhand.Name)) is { } running)
                {
                    return running.End;
                }
                if (longhand.Inline(up.style) != null || RulesDeclare(up, longhand))
                {
                    return longhand.Computed(up);
                }
            }
            return longhand.Computed(root);
        }

        // Whether the rule winning the property on the element declares a value of its own for it.
        private static bool RulesDeclare(VisualElement element, Longhand longhand)
        {
            if (InlineRuleDeclares(element, longhand) is { } inline)
            {
                return inline;
            }
            var declares = false;
            // In cascade order, so the last one wins.
            foreach (var (sheet, property, name) in BorderPreflight.AuthorProperties(element, includeDefault: true))
            {
                if (longhand.Declaration(name))
                {
                    declares = !BorderPreflight.IsInheritKeyword(sheet, property);
                }
            }
            return declares;
        }

        // The same of the rule a UXML style attribute fills, which outranks the sheets' and which IStyle does not read;
        // null where it has no say or cannot be read.
        private static bool? InlineRuleDeclares(VisualElement element, Longhand longhand)
        {
            if (s_accessor?.GetValue(element) is not { } accessor || s_inlineRule?.GetValue(accessor) is not { } inline
                || s_inlineRuleSheet?.GetValue(inline) is not { } sheet
                || s_inlineRuleRule?.GetValue(inline) is not { } rule
                || s_ruleProperties?.GetValue(rule) is not Array properties)
            {
                return null;
            }
            bool? declares = null;
            foreach (var property in properties)
            {
                if (s_propertyName?.GetValue(property) is string name && longhand.Declaration(name))
                {
                    declares = !BorderPreflight.IsInheritKeyword(sheet, property);
                }
            }
            return declares;
        }
    }
}
