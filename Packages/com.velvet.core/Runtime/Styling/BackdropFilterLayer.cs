#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // Reconciler-side bookkeeping for one element carrying backdrop-* utilities, keyed in
    // PaintState.BackdropBindings by the element itself.
    internal sealed class BackdropBinding
    {
        public readonly BackdropFilterLayer Layer;
        public EventCallback<GeometryChangedEvent> OnGeometry = null!;
        public EventCallback<AttachToPanelEvent> OnAttach = null!;
        // Run once a transition to none has ended, by the applier that let the layer play it out.
        public Action? OnSettledToNone;

        public BackdropBinding(BackdropFilterLayer layer) => Layer = layer;
    }

    /// <summary>
    /// Paints an element's <c>backdrop-*</c> utilities: an immediate-mode sibling placed directly BEFORE the element
    /// and over its box, which, when the renderer reaches it, copies what the target holds beneath that box and
    /// paints it back filtered (<see cref="BackdropRenderer"/>).
    /// </summary>
    /// <remarks>
    /// The layer is a sibling rather than a child because a child paints after its parent's background and border,
    /// which the backdrop must not hold. Being a sibling also puts it inside every mask its element is inside, a
    /// clip-path wrapper's included.
    /// <para>
    /// A transform, an opacity, a visibility or a display on the element reaches its own subtree only, so the layer is
    /// given each of them itself, as <see cref="RingOverlay"/> gives its band.
    /// </para>
    /// </remarks>
    internal sealed class BackdropFilterLayer : ImmediateModeElement
    {
        // Marks the layer as a reconciler-invisible child of its host (SilhouetteBoundsSpacer.IsSpacer).
        internal const string MarkerClass = "velvet-backdrop-layer";

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VisualElement, BackdropBinding> s_byElement = new();

        private readonly VisualElement _element;
        private BackdropSpec _spec = BackdropSpec.None;
        private BackdropTransition? _transition;
        private ElementPoll _poll = null!;
        // While a play's swap changes the element's classes (StyleSwapBatch), and the last value they declare.
        private bool _swapping;
        private BackdropSpec? _swapped;
        // As StyleFilterTransitionBinding.Led.
        private (BackdropStep[] To, EaseFunction? Curve, WaitingTiming Back)? _led;

        private BackdropFilterLayer(VisualElement element)
        {
            _element = element;
            name = MarkerClass;
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            AddToClassList(MarkerClass);
        }

        // So does one whose change waits for the end of a swap.
        internal bool Transitioning => _transition != null || _swapping;

        // Attached at none and changed to spec, so an element gaining its first backdrop-* class on a panel
        // transitions from none as CSS does; one created off a panel takes spec at once.
        public static BackdropBinding Attach(VisualElement element, BackdropSpec spec)
        {
            var layer = new BackdropFilterLayer(element);
            var binding = new BackdropBinding(layer);
            binding.OnGeometry = _ => Place(element, binding);
            element.RegisterCallback(binding.OnGeometry);
            // A z-* relocation re-parents the element without moving its rect (RingOverlay.Attach).
            binding.OnAttach = _ => Place(element, binding);
            element.RegisterCallback(binding.OnAttach);
            // So an animated transform or opacity reaches the layer, and a transition advances.
            layer._poll = new ElementPoll(element, () => Tick(element, binding), everyMs: 0, onChange: true);
            layer._poll.Start();
            layer.ChangeTo(spec);
            s_byElement.AddOrUpdate(element, binding);
            Place(element, binding);
            return binding;
        }

        // Places every layer the context holds, at the reconcile boundary: an element created in the pass has its
        // parent only from there, and a sibling the reconciler inserts at an element's slot
        // (ChildListWrites.ToPhysical) lands between the layer and the element. The boundary runs before the panel
        // paints the pass.
        public static void DrainPendingPlacements(ReconcilerContext ctx)
        {
            foreach (var (element, binding) in ctx.Host.Paint.BackdropBindings)
            {
                Place(element, binding);
            }
        }

        // Places the layer again, after the element moved among its siblings.
        internal static void Replace(VisualElement element)
        {
            if (s_byElement.TryGetValue(element, out var binding)) Place(element, binding);
        }

        public static void Sync(VisualElement element, BackdropBinding binding, BackdropSpec spec)
        {
            binding.OnSettledToNone = null;
            binding.Layer.ChangeTo(spec);
            Place(element, binding);
        }

        public static void Detach(VisualElement element, BackdropBinding binding)
        {
            element.UnregisterCallback(binding.OnGeometry);
            element.UnregisterCallback(binding.OnAttach);
            binding.Layer._poll.Stop();
            s_byElement.Remove(element);
            // The layer lives in the element's parent, so it does not leave with the element's own subtree.
            ChildListWrites.RemoveFromHierarchy(binding.Layer);
        }

        // A change of the declared backdrop-filter: transitioned where an entry runs for it, by CSS's interpolation
        // (BackdropFilterSteps); landed at once otherwise. transition-property names it only through `all`, since a
        // name UI Toolkit has no property for reads back as none of them (StyleFilterTransitionDriver.TryFindTransition).
        internal void ChangeTo(BackdropSpec spec, WaitingTiming? waiting = null)
        {
            if (_swapping)
            {
                _swapped = spec;
                return;
            }
            var target = BackdropFilterSteps.Resolve(spec, _element);
            var shown = Shown();
            _spec = spec;
            if (waiting?.Back is { } back) _led = (target, waiting.Value.Curve, back);
            if (_transition != null && BackdropFilterSteps.Same(_transition.To, target))
            {
                return;
            }
            waiting ??= BackTo(target);
            var timing = default(WaitingTiming);
            if (_element.panel == null
                || !TryFindTiming(waiting, out timing)
                || BackdropFilterSteps.Same(shown, target)
                || !BackdropFilterSteps.TryPair(shown, target, out var from, out var to))
            {
                _transition = null;
                return;
            }
            _transition = Started(from, to, timing);
        }

        private bool TryFindTiming(WaitingTiming? waiting, out WaitingTiming timing)
        {
            if (waiting is { } given)
            {
                timing = given;
                return given.DurationSec + given.DelaySec > 0f;
            }
            var found = StyleFilterTransitionDriver.TryFindTransition(_element, "backdrop-filter",
                MotionNativeTransitionGuard.NamedByAllAlone, out var durationMs, out var delayMs, out var easing);
            timing = new WaitingTiming(durationMs / 1000f, delayMs / 1000f, easing,
                StyleEaseCurve.CurveFor(_element, easing, "backdrop-filter"));
            return found;
        }

        private BackdropTransition Started(BackdropStep[] from, BackdropStep[] to, in WaitingTiming timing)
        {
            var (duration, delay, easing, curve) = timing;
            var next = new BackdropTransition
            {
                From = from,
                To = to,
                ReversingStart = from,
                Clock = MotionClock.Of(_element),
                Easing = easing,
                Curve = curve,
            };
            next.StartSec = next.Clock.NowSec;
            // CSS's reversing shortening: a change back to where the running transition started runs for the part of
            // the duration the running one has covered.
            if (_transition != null && BackdropFilterSteps.TryPair(_transition.ReversingStart, to, out var start, out _)
                && BackdropFilterSteps.Same(start, to))
            {
                var factor = Mathf.Clamp01(Mathf.Abs((_transition.Eased * _transition.ReversingFactor)
                    + 1f - _transition.ReversingFactor));
                next.ReversingFactor = factor;
                next.ReversingStart = _transition.To;
                duration *= factor;
                delay = delay < 0f ? delay * factor : delay;
            }
            next.DurationSec = duration;
            next.DelaySec = delay;
            _poll.RunAgain();
            return next;
        }

        // What the layer paints now.
        internal BackdropStep[] Shown()
            => _transition != null ? _transition.Now : BackdropFilterSteps.Resolve(_spec, _element);

        // StyleFilterTransitionDriver.BeginSwap's and EndSwap's counterparts.
        internal bool BeginSwap(bool starts = false)
        {
            if (_swapping || (_transition == null && !starts))
            {
                return false;
            }
            (_swapping, _swapped) = (true, null);
            return true;
        }

        internal static void EndSwap(BackdropBinding binding, WaitingTiming? timing = null)
        {
            var layer = binding.Layer;
            layer._swapping = false;
            if (layer._swapped is { } spec)
            {
                layer._swapped = null;
                layer.ChangeTo(spec, timing);
                // The applier released the element ahead of this change, which nothing may time by now.
                layer.SettledToNone(binding);
            }
        }

        // StyleFilterTransitionDriver.EndFollowing's counterpart. The next tick ends it, and what waits for a transition to none
        // with it.
        internal void EndFollowing(EaseFunction curve, bool landed)
        {
            if (Nullable.Equals(_led?.Curve, curve)) _led = null;
            if (!Follows(curve)) return;
            if (landed || _element.panel == null)
            {
                End(_transition!);
                return;
            }
            PanelHostContent.TreeOf(_element)!.schedule.Execute(() =>
            {
                if (Follows(curve) && _transition!.Clock is not MotionClock.Stopped) End(_transition);
            });
        }

        private WaitingTiming? BackTo(BackdropStep[] target)
        {
            if (_led is not { } led) return null;
            return BackdropFilterSteps.Same(led.To, target) ? led.Back : null;
        }

        // StyleFilterTransitionDriver.StopFollowing's counterpart.
        internal void StopFollowing(EaseFunction curve)
        {
            if (!Follows(curve)) return;
            if (_transition!.Clock is MotionClock.Stopped) return;
            if (!TryFindTiming(null, out var timing))
            {
                End(_transition);
                return;
            }
            var (from, to) = (_transition.Now, _transition.To);
            _transition = null;
            _transition = Started(from, to, timing);
        }

        private void End(BackdropTransition transition)
        {
            (transition.DurationSec, transition.DelaySec) = (0f, -1f);
            _poll.RunAgain();
        }

        private bool Follows(EaseFunction curve) => _transition != null && Nullable.Equals(_transition.Curve, curve);

        // Runs what waited for a transition to none, and says whether it did: the layer is off the tree from there.
        private bool SettledToNone(BackdropBinding binding)
        {
            if (_transition != null || _spec.Ops.Length != 0 || binding.OnSettledToNone is not { } settled)
            {
                return false;
            }
            settled();
            return true;
        }

        // StyleFilterTransitionDriver.Hold's and Resume's counterparts.
        internal void Hold(bool started)
        {
            if (_transition is { Clock: not MotionClock.Stopped } running)
            {
                running.Clock = new MotionClock.Stopped(running.Clock, started ? running.StartSec : running.Clock.NowSec);
            }
        }

        // As StyleTransitionInterpolation.Held.EndReversals.
        internal void EndReversal()
        {
            if (_transition != null) _transition.ReversingStart = _transition.To;
        }

        // As StyleTransitionInterpolation.Held.Restart.
        internal void Restart()
        {
            if (_transition is not { Clock: MotionClock.Stopped } held) return;
            if (!TryFindTiming(null, out var timing)) return;
            var from = held.Now;
            _transition = null;
            _transition = Started(from, held.To, timing);
        }

        internal float Resume()
        {
            if (_transition is not { Clock: MotionClock.Stopped held } running)
            {
                return 0f;
            }
            var now = held.Running.NowSec;
            running.StartSec += now - held.NowSec;
            running.Clock = held.Running;
            return (float)(running.StartSec + running.DelaySec + running.DurationSec - now);
        }

        private static void Tick(VisualElement element, BackdropBinding binding)
        {
            var layer = binding.Layer;
            if (layer._transition != null)
            {
                layer.MarkDirtyRepaint();
                layer._poll.RunAgain();
                if (layer._transition.Progress >= 1f)
                {
                    layer._transition = null;
                    if (layer.SettledToNone(binding))
                    {
                        return;
                    }
                }
            }
            Place(element, binding);
        }

        // Directly BEFORE the element, re-derived on every call: paint order is child order, and the layer has to
        // paint after everything behind the element and before the element itself.
        private static void Place(VisualElement element, BackdropBinding binding)
        {
            // Read as the recorded writes leave them: an element whose removal is recorded has no host.
            var host = ChildListWrites.ParentOf(element);
            var layer = binding.Layer;
            if (host == null)
            {
                return;
            }
            if (ChildListWrites.ParentOf(layer) != host || ChildListWrites.PhysicalIndexOf(host, layer) != ChildListWrites.PhysicalIndexOf(host, element) - 1)
            {
                ChildListWrites.RemoveFromHierarchy(layer);
                ChildListWrites.Insert(host, ChildListWrites.PhysicalIndexOf(host, element), layer);
            }
            var x = element.layout.x;
            var y = element.layout.y;
            // An absolute child's left and top resolve against the host's padding box (RingOverlay.SyncGeometry).
            var hostLeft = host.resolvedStyle.borderLeftWidth;
            var hostTop = host.resolvedStyle.borderTopWidth;
            var style = layer.style;
            style.left = (float.IsNaN(x) ? 0f : x) - (float.IsNaN(hostLeft) ? 0f : hostLeft);
            style.top = (float.IsNaN(y) ? 0f : y) - (float.IsNaN(hostTop) ? 0f : hostTop);
            style.width = float.IsNaN(element.layout.width) ? 0f : element.layout.width;
            style.height = float.IsNaN(element.layout.height) ? 0f : element.layout.height;
            SyncElementState(element, layer);
        }

        private static void SyncElementState(VisualElement element, BackdropFilterLayer layer)
        {
            var rs = element.resolvedStyle;
            var style = layer.style;
            style.opacity = rs.opacity;
            style.visibility = rs.visibility;
            // A world-space panel draws no backdrop (styling-filters.md).
            style.display = BackdropRenderer.DrawnByCameras(element) ? DisplayStyle.None : rs.display;
            var origin = rs.transformOrigin;
            style.transformOrigin = new TransformOrigin(origin.x, origin.y, origin.z);
            style.translate = new Translate(rs.translate.x, rs.translate.y, rs.translate.z);
            style.scale = rs.scale;
            style.rotate = rs.rotate;
        }

        protected override void ImmediateRepaint()
        {
            // Should a sibling stand between the layer and the element, it would paint over the filtered backdrop.
            var host = parent;
            var next = host == null ? -1 : ChildListWrites.PhysicalIndexOf(host, this) + 1;
            if (host == null || next >= host.childCount || host[next] != _element)
            {
                return;
            }
            var steps = Shown();
            if (steps.Length > 0)
            {
                BackdropRenderer.Draw(this, _element, steps);
            }
        }
    }
}
