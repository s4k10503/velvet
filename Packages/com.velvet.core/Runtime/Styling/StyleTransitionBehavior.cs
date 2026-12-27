#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.UIElements;

namespace Velvet
{
    /// <summary>
    /// CSS's <c>transition-behavior</c>, which UI Toolkit lacks. A transition UI Toolkit starts for one of
    /// <see cref="LandedAtOnce"/> on an element under a <see cref="Hold"/> is cancelled, which lands the new value,
    /// where CSS's default <c>normal</c> changes such a property at once, unless <c>transition-discrete</c> outranks
    /// <c>transition-normal</c> on the element when it starts. TransitionDiscretePanelTests fails when a cancel stops
    /// landing the value. A font transition with a weight or width to interpolate is left running
    /// (<see cref="StyleFontTransition"/>) and one without is cancelled, under <c>transition-discrete</c> only where no
    /// family or style waits for half of the way. A transition of visibility or background-position under a hold goes to
    /// <see cref="StyleTransitionInterpolation"/>. An inherited longhand an ancestor transitions is followed by
    /// <see cref="StyleInheritedTransition"/>.
    /// </summary>
    /// <remarks>
    /// The cancel is made as the change that started the transition is reported (<see cref="PanelStyleChanges"/>), be it
    /// a style pass or an inline write, on any element of the panel under a hold: the frame that follows shows the new
    /// value, and UI Toolkit sends no transition event for it. Where an engine member that report needs does not resolve,
    /// the cancel is made in the next pass that restyles an element <see cref="Watch"/> marks or
    /// <see cref="FollowRules"/> hears of, and otherwise from the run event, at the panel's next animation update. A font run that goes on, and
    /// what an element inherits from an ancestor's, are followed from the style passes of those elements in any case.
    /// </remarks>
    internal static class StyleTransitionBehavior
    {
        internal const string Discrete = "transition-discrete";
        internal const string Normal = "transition-normal";

        internal const string WatchClass = "velvet-transition-watch";
        internal const string WatchProperty = "--velvet-transition-watch";
        private static readonly CustomStyleProperty<float> s_watchProperty = new(WatchProperty);

        /// <summary>
        /// The longhands UI Toolkit only switches partway through a transition, but for visibility and
        /// background-position, which CSS transitions under <c>normal</c>, and <c>-unity-font-definition</c> and
        /// <c>-unity-font-style</c>, which carry a weight CSS interpolates (<see cref="StyleFontTransition"/>).
        /// TransitionLandedAtOnceSetTests derives the set from the engine and fails when this one differs.
        /// </summary>
        internal static readonly string[] LandedAtOnce =
        {
            "align-content", "align-items", "align-self", "background-image", "background-repeat", "flex-direction",
            "flex-wrap", "justify-content", "overflow", "position", "text-overflow", "-unity-overflow-clip-box",
            "-unity-slice-type", "-unity-text-align", "-unity-text-overflow-position", "white-space", "-unity-font",
        };

        // Cancelled only where StyleFontTransition finds nothing to interpolate.
        private static readonly string[] s_fontFaces = { "-unity-font-definition", "-unity-font-style" };

        private sealed class Listener
        {
            public int Holds;
            // The root of the panel the held element is on, which holds the watch sheet and reports its changes while it is.
            public VisualElement? Host;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VisualElement, Listener> s_listeners =
            new();
        private static readonly EventCallback<TransitionRunEvent> s_onRun = OnRun;
        private static readonly EventCallback<TransitionRunEvent> s_onRunHere = OnRunHere;
        private static readonly EventCallback<TransitionEndEvent> s_onEnd = OnEnd;
        private static readonly EventCallback<CustomStyleResolvedEvent> s_onRestyled = OnRestyled;
        private static readonly EventCallback<CustomStyleResolvedEvent> s_onStyled =
            static evt => FollowRules((VisualElement)evt.currentTarget);
        private static readonly EventCallback<AttachToPanelEvent, Listener> s_onAttached =
            static (evt, listener) => Place(listener, evt.destinationPanel);
        private static readonly EventCallback<DetachFromPanelEvent, Listener> s_onDetached =
            static (_, listener) => Unplace(listener);
        private static readonly MethodInfo? s_cancel = EngineMember.CancelStyleAnimation.ResolveMethod();
        private static readonly MethodInfo? s_runs = EngineMember.HasRunningStyleAnimation.ResolveMethod();

        // The engine's id of each of LandedAtOnce and s_fontFaces, boxed as the reflected calls take it and as the int
        // RunningStyleAnimations.Of takes; none where an engine member does not resolve, which leaves UI Toolkit's
        // transitions as they run.
        private static readonly Dictionary<StylePropertyName, object?[]> s_cancelArguments = new();
        private static readonly List<(StylePropertyName Name, object?[] Arguments, int Id)> s_landedIds = new();

        private static readonly StyleLonghandSet s_timing =
            StyleLonghandSet.Of(StyleLonghand.TransitionDuration).Union(StyleLonghandSet.Of(StyleLonghand.TransitionDelay));

        // The transitions of LandedAtOnce left running because transition-discrete applied when they started, each by its
        // start time and end value (StyleTransitionInterpolation.Running) rather than until its end or cancel event, which
        // need not reach the hold
        // (Given_ATransitionDiscreteRunWhoseEndEventAHandlerStops_When_TheJustifyContentClassChangesUnderTransitionNormal_Then_TheStylePassThatRestylesItLandsTheNewValue,
        // Given_ATransitionDiscreteRunAMoveUnderTheHoldCancels_When_TheJustifyContentClassChangesUnderTransitionNormal_Then_TheStylePassThatRestylesItLandsTheNewValue).
        // A later change of transition-behavior leaves the one decided running, as CSS does.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VisualElement,
            List<(StylePropertyName Name, double Start, object? End)>> s_allowed = new();

        // For each panel's root, how many held roots are on that panel, and what hears its style changes for them.
        private sealed class PanelHolds
        {
            public int Count;
            public readonly PanelStyleChanges Changes;

            public PanelHolds(IPanel panel) => Changes = new PanelStyleChanges(panel);
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VisualElement, PanelHolds>
            s_panelHolds = new();

        // The elements whose changes a Batch under way has put off, and how many are nested.
        private static readonly List<VisualElement> s_batched = new();
        private static int s_batches;

        private static StyleSheet? s_watchSheet;

        static StyleTransitionBehavior()
        {
            var id = EngineMember.StylePropertyNameId.ResolveProperty();
            if (s_cancel == null || id == null)
            {
                return;
            }
            foreach (var longhands in new[] { LandedAtOnce, s_fontFaces })
            foreach (var longhand in longhands)
            {
                var name = new StylePropertyName(longhand);
                try
                {
                    var boxed = id.GetValue(name);
                    var arguments = new[] { boxed };
                    s_cancelArguments[name] = arguments;
                    s_landedIds.Add((name, arguments, Convert.ToInt32(boxed)));
                }
                catch (Exception exception) when (exception is TargetInvocationException or TargetException
                    or ArgumentException or MemberAccessException or NotSupportedException or InvalidCastException)
                {
                }
            }
        }

        internal static bool IsBehaviourClass(string core) => core == Discrete || core == Normal;

        /// <summary>
        /// Whether transition-discrete outranks transition-normal on the element: the one held at the higher layer
        /// key, a play's included, and transition-normal where the keys tie, as Tailwind emits it after
        /// transition-discrete.
        /// </summary>
        internal static bool AllowsDiscrete(VisualElement element)
        {
            var discrete = HighestKey(element, Discrete);
            if (discrete == null)
            {
                return false;
            }
            var normal = HighestKey(element, Normal);
            return normal == null || discrete > normal;
        }

        /// <summary>
        /// Listens on <paramref name="root"/> for the transitions UI Toolkit starts in its subtree, until every hold
        /// taken on it is disposed, and has the root of each panel the root is on hold the watch sheet and report its
        /// style changes meanwhile.
        /// </summary>
        internal static IDisposable Hold(VisualElement root)
        {
            var listener = s_listeners.GetValue(root, static _ => new Listener());
            if (listener.Holds++ == 0)
            {
                root.RegisterCallback(s_onRun);
                root.RegisterCallback(s_onEnd);
                root.RegisterCallback(s_onAttached, listener);
                root.RegisterCallback(s_onDetached, listener);
                Place(listener, root.panel);
            }
            return new Release(root, listener);
        }

        // No guard against a second Dispose: its holders are DefaultFamilyRoots' and give it back as they give back
        // theirs.
        private sealed class Release : IDisposable
        {
            private readonly VisualElement _root;
            private readonly Listener _listener;

            public Release(VisualElement root, Listener listener)
            {
                _root = root;
                _listener = listener;
            }

            public void Dispose()
            {
                if (--_listener.Holds == 0)
                {
                    _root.UnregisterCallback(s_onRun);
                    _root.UnregisterCallback(s_onEnd);
                    _root.UnregisterCallback(s_onAttached);
                    _root.UnregisterCallback(s_onDetached);
                    Unplace(_listener);
                }
            }
        }

        // Once on the panel's root rather than on each watched element, so that a descendant of several watched elements
        // has the sheet once among its ancestors'. Not on the held element itself: a layer's root is one, and the sheets
        // it carries are an application's.
        private static void Place(Listener listener, IPanel? panel)
        {
            if (listener.Host != null || panel?.visualTree is not { } host)
            {
                return;
            }
            if (!s_panelHolds.TryGetValue(host, out var holds))
            {
                s_panelHolds.Add(host, holds = new PanelHolds(panel));
            }
            if (holds.Count++ == 0 && WatchSheet() is { } sheet)
            {
                host.styleSheets.Add(sheet);
            }
            holds.Changes.Hear();
            listener.Host = host;
        }

        private static void Unplace(Listener listener)
        {
            if (listener.Host is not { } host)
            {
                return;
            }
            listener.Host = null;
            if (s_panelHolds.TryGetValue(host, out var holds) && --holds.Count == 0)
            {
                holds.Changes.Release();
                if (s_watchSheet != null)
                {
                    host.styleSheets.Remove(s_watchSheet);
                }
            }
        }

        /// <summary>
        /// Puts off the decision on the transitions a render's inline writes start until the outermost batch ends, when the
        /// class that sets transition-behavior is on the element
        /// (Given_AnElementTransitioningAll_When_ARenderChangesItsImageAheadOfAddingTransitionDiscrete_Then_ItsImageTransitions).
        /// A font's is left to the style pass after it, since the rule of the class it replaces still styles the element
        /// (Given_AFamilyOfTwoFaces_When_BoldBecomesNormal_Then_TheBoldFaceStillShowsShortOfTwoThirds), and the element is
        /// watched so that the pass reaches it.
        /// </summary>
        internal static BatchScope Batch()
        {
            s_batches++;
            return default;
        }

        internal readonly struct BatchScope : IDisposable
        {
            public void Dispose()
            {
                if (--s_batches > 0)
                {
                    return;
                }
                for (var i = 0; i < s_batched.Count; i++)
                {
                    Decide(s_batched[i], withFonts: false);
                }
                s_batched.Clear();
            }
        }

        /// <summary>
        /// A style pass or an inline write changed the style of an element that runs a transition, which it may have
        /// started.
        /// </summary>
        internal static void Styled(VisualElement element)
        {
            if (s_batches == 0)
            {
                Decide(element, withFonts: true);
            }
            else if (!s_batched.Contains(element))
            {
                s_batched.Add(element);
            }
        }

        /// <summary>
        /// <see cref="Styled"/> for an element whose change was not reported as it was made.
        /// </summary>
        internal static void Missed(VisualElement element) => Decide(element, withFonts: false);

        // Held is asked last, since a play that writes each frame gets here for as long as a transition of the element's
        // runs.
        private static void Decide(VisualElement element, bool withFonts)
        {
            var held = false;
            foreach (var (name, arguments, id) in s_landedIds)
            {
                if (!Runs(element, arguments, id))
                {
                    continue;
                }
                if (!held && !(held = Held(element)))
                {
                    return;
                }
                if (!StyleFontTransition.Handles(name))
                {
                    CancelUnlessAllowed(element, name);
                }
                else if (!withFonts)
                {
                    Watch(element);
                }
                else if (StyleFontTransition.WouldLand(element, name))
                {
                    // One that does not is left to Restyled or the run event, which rewrite it as it goes on.
                    CancelUnlessAllowed(element, name);
                }
            }
        }

        /// <summary>
        /// Watches an element a class whose bundled rule declares a transition duration or delay is written on: by
        /// StyleClassProjection and StyleAnimationClassUtils, and by the writers that copy one element's classes onto
        /// another (ClipPathLayoutBox's wrapper, SelectionTextOverlay's drawing, VelvetStyleUtilities' host roots).
        /// </summary>
        internal static void TrackClass(VisualElement element, string cls)
        {
            if (StyleUtilityProperties.TryGet(StyleArbitraryValueResolver.StripImportant(cls, out _), out var rule)
                && rule.Properties.Overlaps(s_timing))
            {
                Watch(element);
            }
        }

        /// <summary>
        /// Marks the element so that its style passes reach OnRestyled: WatchClass, whose rule the watch sheet holds
        /// (MarkerSheets), as FiberFontScope watches an inheritor. TrackClass, a
        /// <c>duration-[…]</c> write, a Tween's timing and the clip wrapper's copy of a duration call it, and so does a
        /// run event under a hold, for an element none of them reached.
        /// </summary>
        internal static void Watch(VisualElement element)
        {
            if (WatchSheet() == null)
            {
                return;
            }
            element.RegisterCallback(s_onRestyled, TrickleDown.TrickleDown);
            element.RegisterCallback(s_onRunHere, TrickleDown.TrickleDown);
            if (!element.ClassListContains(WatchClass))
            {
                element.AddToClassList(WatchClass);
            }
        }

        /// <summary>
        /// Handles a style pass of an element Velvet created, watched or not, which CornerRadiusFit hands on, or of one
        /// <see cref="FollowPasses"/> registered. Where a rule
        /// of an application's stylesheet that times transitions matches the element, RadiusWatchSheets gives it
        /// WatchProperty, and the pass is followed here. The element takes no WatchClass, which
        /// would have it matched again.
        /// </summary>
        internal static void FollowRules(VisualElement element)
        {
            if (element.ClassListContains(WatchClass) || !element.customStyle.TryGetValue(s_watchProperty, out _)
                || WatchSheet() == null)
            {
                return;
            }
            element.RegisterCallback(s_onRunHere, TrickleDown.TrickleDown);
            Restyled(element);
        }

        /// <summary>
        /// Has the style passes of an element the radius fit does not observe handed to <see cref="FollowRules"/>.
        /// </summary>
        internal static void FollowPasses(VisualElement element) => element.RegisterCallback(s_onStyled);

        /// <summary>
        /// <see cref="FollowPasses"/> for the input box of a field, whose own rules an application's stylesheet can time and
        /// which the control builds rather than Velvet.
        /// </summary>
        internal static void FollowInputBox(VisualElement element)
        {
            if (InputBoxOf(element) is { } box)
            {
                FollowPasses(box);
            }
        }

        // Read in the hierarchy, since a radio group's own children go into its box.
        private static VisualElement? InputBoxOf(VisualElement element)
        {
            if (!element.ClassListContains(BaseField<bool>.ussClassName))
            {
                return null;
            }
            for (var i = 0; i < element.hierarchy.childCount; i++)
            {
                if (element.hierarchy[i].ClassListContains(BaseField<bool>.inputUssClassName))
                {
                    return element.hierarchy[i];
                }
            }
            return null;
        }

        /// <summary>
        /// The element is torn down (FiberElementCleaner), its field's input box with it, so a pooled element carries
        /// no transition-discrete decision into its next use, and of its watch only what Forget keeps.
        /// </summary>
        internal static void Unwatch(VisualElement element)
        {
            Forget(element);
            if (InputBoxOf(element) is { } box)
            {
                Forget(box);
            }
        }

        // An element with no trickle-down callback holds none of Watch's, and is not asked to unregister them
        // (StyleTransitionUnwatchTests).
        private static void Forget(VisualElement element)
        {
            s_allowed.Remove(element);
            StyleInheritedTransition.Forget(element);
            StyleFontTransition.Forget(element);
            if (element.HasTrickleDownHandlers())
            {
                element.UnregisterCallback(s_onRestyled, TrickleDown.TrickleDown);
                element.UnregisterCallback(s_onRunHere, TrickleDown.TrickleDown);
            }
            element.RemoveFromClassList(WatchClass);
        }

        private static StyleSheet? WatchSheet()
            => s_cancelArguments.Count == 0 ? null : s_watchSheet ??= MarkerSheets.Build(WatchClass, WatchProperty);

        // Sent in every style pass restyling a watched element, so the element's one running-animation flag is read
        // first, through RunningStyleAnimations.Any, which the editor's suites measure adding no allocation to such a pass
        // (Given_AWatchedElementATransitionRunsOn_When_AClassNoRuleNamesToggles_Then_ItsStylePassesAllocateAsAnUnwatchedOnesDo).
        private static void OnRestyled(CustomStyleResolvedEvent evt)
        {
            if (evt.currentTarget is VisualElement element)
            {
                Restyled(element);
            }
        }

        private static void Restyled(VisualElement element)
        {
            // Ahead of the gate below: an element that inherits a transition of its ancestor's runs none of its own yet.
            if (StyleInheritedTransition.Concerns(element) && Held(element))
            {
                StyleInheritedTransition.Follow(element);
            }
            if (RunningStyleAnimations.Any(element) is not true || !Held(element))
            {
                return;
            }
            foreach (var (name, arguments, id) in s_landedIds)
            {
                // A font longhand kept running has had its start value rewritten, which a child inherits as well.
                if (Runs(element, arguments, id)
                    && (CancelUnlessAllowed(element, name) || StyleFontTransition.Handles(name)))
                {
                    InheritedStyleHash.Refresh(element);
                }
            }
            // Decided here rather than at the font write: the end faces and the transition lists have resolved.
            StyleFontTransition.Retarget(element);
        }

        private static bool Held(VisualElement element)
        {
            for (var up = element; up != null; up = up.hierarchy.parent)
            {
                if (s_listeners.TryGetValue(up, out var listener) && listener.Holds > 0)
                {
                    return true;
                }
            }
            return false;
        }

        // The first of Decide, Restyled, OnRunHere and OnRun to reach a transition decides it: a cancel unless transition-discrete
        // applies then. Where it applies, the transition's start and end are kept, and an ask about a transition with
        // both is answered as that one was until an ask about one without them.
        private static bool CancelUnlessAllowed(VisualElement element, StylePropertyName name)
        {
            var at = s_allowed.TryGetValue(element, out var allowed) ? allowed.FindIndex(entry => entry.Name == name) : -1;
            if (at >= 0)
            {
                if (StyleTransitionInterpolation.Running(element, name) is { } running && running.Start == allowed![at].Start
                    && Equals(running.End, allowed[at].End))
                {
                    return false;
                }
                allowed!.RemoveAt(at);
            }
            if (StyleFontTransition.Handles(name))
            {
                // transition-discrete is part of the plan, which decides the discrete facets while a weight runs on.
                if (StyleFontTransition.PlanOf(element, name) is not { Lands: true })
                {
                    StyleTransitionInterpolation.Take(element, name);
                    return false;
                }
            }
            else if (AllowsDiscrete(element))
            {
                // One whose start and end cannot be read is decided again at each ask, as it was before any was recorded.
                if (StyleTransitionInterpolation.Running(element, name) is { } running)
                {
                    s_allowed.GetValue(element, static _ => new List<(StylePropertyName, double, object?)>())
                        .Add((name, running.Start, running.End));
                }
                return false;
            }
            try
            {
                s_cancel!.Invoke(element, s_cancelArguments[name]);
                CancelledTransitionEvents.Forget(element, s_cancelArguments[name][0]);
            }
            catch (Exception exception) when (exception is TargetInvocationException or TargetException
                or ArgumentException or MemberAccessException or NotSupportedException)
            {
                // MUTANT_SURVIVES(unreachable, literal): reached only where the engine's cancel throws, which nothing the suites drive makes it do.
                return false;
            }
            return true;
        }

        // On the element as well as on the hold, which the event does not reach where a handler of the element's stops it.
        private static void OnRunHere(TransitionRunEvent evt)
        {
            if (evt.currentTarget is not VisualElement element || evt.target != element || !Held(element))
            {
                return;
            }
            foreach (var name in evt.stylePropertyNames)
            {
                if (s_cancelArguments.ContainsKey(name))
                {
                    CancelUnlessAllowed(element, name);
                }
            }
        }

        // A run that outlasts its ancestor's can end with no style pass after it.
        private static void OnEnd(TransitionEndEvent evt)
        {
            if (evt.target is VisualElement element)
            {
                StyleInheritedTransition.Ended(element);
            }
        }

        private static void OnRun(TransitionRunEvent evt)
        {
            if (evt.target is not VisualElement element)
            {
                return;
            }
            Watch(element);
            foreach (var name in evt.stylePropertyNames)
            {
                // Whether transition-discrete applies or not, as allow-discrete changes neither in CSS.
                if (StyleTransitionInterpolation.Interpolates(name))
                {
                    StyleTransitionInterpolation.Take(element, name);
                }
                else if (s_cancelArguments.ContainsKey(name))
                {
                    CancelUnlessAllowed(element, name);
                }
            }
            StyleInheritedTransition.Reach(element);
        }

        // Through RunningStyleAnimations.Of, and by invoking the method, which boxes what it returns, only where that
        // answers null (Given_ARunningAnimationTestThatThrows_When_AWatchedElementsJustifyContentClassChanges_Then_TheStylePassThatRestylesItLandsTheNewValue).
        private static bool Runs(VisualElement element, object?[] arguments, int id)
        {
            if (RunningStyleAnimations.Of(element, id) is { } runs)
            {
                return runs;
            }
            try
            {
                return s_runs != null && s_runs.Invoke(element, arguments) is true;
            }
            catch (Exception exception) when (exception is TargetInvocationException or TargetException
                or ArgumentException or MemberAccessException or NotSupportedException)
            {
                // MUTANT_SURVIVES(unreachable, literal): reached only where the engine's HasRunningAnimation throws, which nothing the suites drive makes it do.
                return false;
            }
        }

        // Without a model no payload above the base key was ever applied, so a class on the list is held there.
        private static long? HighestKey(VisualElement element, string cls)
        {
            if (StyleArbitraryValueResolver.TryGetProjection(element) is { } model)
            {
                return model.HighestKey(cls);
            }
            return element.ClassListContains(cls) ? StyleLayerPriority.Base : (long?)null;
        }
    }
}
