using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet
{
    // Who writes an element's paint layers while a Motion play runs. The class pass (skew, shadow, gradient)
    // and the z-layer patch write them from the node's class array; a play holds them for its whole length
    // instead, so the pass records the array it was given and the play draws the layers from the pose it
    // started on to the one that array names. Each layer is one play's: a play that opens takes those it names, and
    // those of a play it stands in for, while one that runs on beside it keeps the rest. A release gives its layers
    // back by running the pass over the array it recorded, which keeps a layer attached only where that array still
    // names it.
    internal sealed class FiberPaintLeases
    {
        [Flags]
        internal enum Layer
        {
            None = 0,
            Skew = 1,
            Shadow = 2,
            Gradient = 4,
            Z = 8,
        }

        private readonly ReconcilerContext _ctx;
        private readonly FiberSkewApplier _skew;
        private readonly FiberGradientApplier _gradient;
        private readonly FiberBoxShadowApplier _shadow;
        private readonly Dictionary<VisualElement, Hold> _holds = new();

        // Whether the play being opened is followed by the class pass that names the pose it ends on. A play with
        // no such pass behind it has its poses to hand when it opens, and draws its start pose then.
        internal bool PassFollows { get; set; }

        public FiberPaintLeases(ReconcilerContext ctx, FiberSkewApplier skew, FiberGradientApplier gradient,
            FiberBoxShadowApplier shadow)
        {
            _ctx = ctx;
            _skew = skew;
            _gradient = gradient;
            _shadow = shadow;
        }

        internal static Layer Named(string[] classNames)
        {
            var named = Layer.None;
            if (StyleSkewClass.TryGetWinningSkewClasses(classNames, out _, out _)) named |= Layer.Skew;
            if (StyleShadowClass.HasShadowClass(classNames)) named |= Layer.Shadow;
            if (StyleGradientClass.HasGradientClass(classNames)) named |= Layer.Gradient;
            if (StyleZIndexClass.HasZIndexClass(classNames)) named |= Layer.Z;
            return named;
        }

        // classNames without the skew and shadow classes that give none, unless after names the same layer.
        internal static string[] WithoutBlank(string[] classNames, string[] after)
        {
            var blank = Layer.None;
            if (!StyleSkewClass.TryExtract(classNames, out _)) blank |= Layer.Skew;
            if (!StyleShadowClass.TryExtract(classNames, out _)) blank |= Layer.Shadow;
            blank &= Named(classNames) & ~Named(after);
            return blank == Layer.None ? classNames : Array.FindAll(classNames, cls => (Named(new[] { cls }) & blank) == Layer.None);
        }

        // Null when neither pose of the play names a paint layer, which leaves the class pass in charge.
        internal IMotionPaintLease? Open(VisualElement element, string[] fromClasses, string[] toClasses, bool isExit)
        {
            var layers = Named(fromClasses) | Named(toClasses);
            if (layers == Layer.None)
            {
                return null;
            }
            if (!_holds.TryGetValue(element, out var hold))
            {
                hold = new Hold(this, element);
                _holds[element] = hold;
            }
            return hold.Open(layers, fromClasses, toClasses, isExit);
        }

        internal bool Holds(VisualElement element, Layer layer)
            => _holds.Count != 0 && _holds.TryGetValue(element, out var hold) && (hold.Layers & layer) != 0;

        // The class array a pass was given for an element whose layers are held, which is the pose the play ends on.
        internal void Note(VisualElement element, string[] classNames)
        {
            if (_holds.Count != 0 && _holds.TryGetValue(element, out var hold))
            {
                hold.Note(classNames);
            }
        }

        // The angles the element's transform shears by now.
        private static SkewSpec ShownSkew(VisualElement element)
            => AuthoredTransform.TryGetSkew(element, out var x, out var y) ? new SkewSpec(x, y, null, null) : default;

        // The z a patch resolved while the play held the stack position, applied when the play lets go.
        internal void NoteZ(VisualElement element, bool stacked, int resolvedZ)
        {
            if (_holds.TryGetValue(element, out var hold))
            {
                hold.NoteZ(stacked, resolvedZ);
            }
        }

        private sealed class Hold
        {
            private readonly FiberPaintLeases _owner;
            private readonly VisualElement _element;
            private readonly List<Handle> _handles = new();
            private bool _hasZ;
            private bool _zStacked;
            private int _z;

            private SkewSpec _skewFrom;
            private SkewSpec _skewTo;
            private ShadowSpec[] _shadowFrom = Array.Empty<ShadowSpec>();
            private ShadowSpec[] _shadowTo = Array.Empty<ShadowSpec>();
            private GradientSpec? _gradientFrom;
            private GradientSpec? _gradientTo;
            // The rank the element's own gradient has, which a play draws over.
            private long _gradientRest;

            // What the layers show, which a play that takes the hold over starts from.
            private SkewSpec _skewShown;
            private ShadowSpec[] _shadowShown = Array.Empty<ShadowSpec>();
            private GradientSpec? _gradientShown;
            // The layers a play has drawn, whose shown value is what it drew.
            private Layer _drawn;

            public Layer Layers { get; private set; }

            public Hold(FiberPaintLeases owner, VisualElement element)
            {
                _owner = owner;
                _element = element;
            }

            public IMotionPaintLease Open(Layer layers, string[] fromClasses, string[] toClasses, bool isExit)
            {
                if (_drawn == Layer.None) _hasZ = false;
                foreach (var other in _handles)
                {
                    if (other.RunsOn) continue;
                    layers |= other.Layers & _drawn;
                    other.Layers = Layer.None;
                }
                foreach (var other in _handles)
                {
                    other.Layers &= ~layers;
                }
                TakeLive(layers & ~_drawn);
                if ((layers & Layer.Skew) != 0) _skewFrom = _skewShown;
                if ((layers & Layer.Shadow) != 0) _shadowFrom = _shadowShown;
                if ((layers & Layer.Gradient) != 0) _gradientFrom = _gradientShown;
                var handle = new Handle(this)
                {
                    Layers = layers, FromClasses = fromClasses, ToClasses = toClasses, IsExit = isExit,
                };
                _handles.Add(handle);
                Layers = Held();
                if (!_owner.PassFollows)
                {
                    handle.Started = true;
                    Write(handle, 0f);
                }
                return handle;
            }

            private Layer Held()
            {
                var held = Layer.None;
                foreach (var handle in _handles) held |= handle.Layers;
                return held;
            }

            public void Note(string[] classNames)
            {
                foreach (var handle in _handles)
                {
                    handle.Target = classNames;
                    handle.Resolved = false;
                }
            }

            public void NoteZ(bool stacked, int resolvedZ)
            {
                _hasZ = true;
                _zStacked = stacked;
                _z = resolvedZ;
            }

            // The layers as the element shows them, for a play that is the first to draw them.
            private void TakeLive(Layer layers)
            {
                if ((layers & Layer.Skew) != 0)
                {
                    _skewShown = ShownSkew(_element);
                    _skewTo = default;
                }
                if ((layers & Layer.Shadow) != 0)
                {
                    _shadowShown = _owner._ctx.Host.Paint.ShadowBindings.TryGetValue(_element, out var shadow)
                        ? shadow.Layers : Array.Empty<ShadowSpec>();
                    _shadowTo = Array.Empty<ShadowSpec>();
                }
                if ((layers & Layer.Gradient) != 0)
                {
                    _gradientShown = LiveGradient();
                    _gradientTo = null;
                    _gradientRest = BoundGradientKey();
                }
            }

            private GradientSpec? LiveGradient()
            {
                return _owner._ctx.Host.Paint.GradientBackgrounds.TryGetValue(_element, out var gradient) ? gradient.Spec : null;
            }

            private long BoundGradientKey()
                => _owner._ctx.Host.Paint.GradientBackgrounds.TryGetValue(_element, out var bound) ? bound.Key : StyleLayerPriority.Base;

            // The poses are fixed by the first draw rather than at open, since the pass that names the pose a play
            // ends on runs after the play starts.
            private void Resolve(Handle handle)
            {
                handle.Resolved = true;
                if (handle.Target is { } target)
                {
                    ResolveFromClasses(target, handle.Layers, ref _skewTo, ref _shadowTo, ref _gradientTo);
                    Attach(handle.Layers, target);
                    return;
                }
                // No pass named the end pose, so the layers as found show the pose of the side the play started
                // on without a patch: an exit's start, an enter's end. The other side is the class list that
                // names it, for each layer it names.
                if (handle.IsExit)
                {
                    ResolveFromClasses(handle.ToClasses, handle.Layers & (Named(handle.FromClasses) | Named(handle.ToClasses)),
                        ref _skewTo, ref _shadowTo, ref _gradientTo);
                    return;
                }
                if ((handle.Layers & Layer.Skew) != 0) _skewTo = _skewFrom;
                if ((handle.Layers & Layer.Shadow) != 0) _shadowTo = _shadowFrom;
                if ((handle.Layers & Layer.Gradient) != 0) _gradientTo = _gradientFrom;
                ResolveFromClasses(handle.FromClasses, handle.Layers & Named(handle.FromClasses),
                    ref _skewFrom, ref _shadowFrom, ref _gradientFrom);
            }

            // What classNames give each of layers, one they do not name at nothing.
            private void ResolveFromClasses(string[] classNames, Layer layers, ref SkewSpec skew, ref ShadowSpec[] shadow,
                ref GradientSpec? gradient)
            {
                if ((layers & Layer.Skew) != 0) skew = SkewOf(classNames) ?? default;
                if ((layers & Layer.Shadow) != 0) shadow = ShadowOf(classNames) ?? Array.Empty<ShadowSpec>();
                if ((layers & Layer.Gradient) != 0) gradient = GradientOf(classNames, _element);
            }

            private static SkewSpec? SkewOf(string[] classNames)
                => StyleSkewClass.TryExtract(classNames, out var spec) ? spec : null;

            private static ShadowSpec[]? ShadowOf(string[] classNames)
                => StyleShadowClass.HasShadowClass(classNames) && StyleShadowClass.TryExtract(classNames, out var spec)
                    ? spec : null;

            private static GradientSpec? GradientOf(string[] classNames, VisualElement element)
                => StyleGradientClass.HasGradientClass(classNames)
                    && StyleGradientClass.TryExtract(classNames, element, out var spec, out _)
                    ? spec : null;

            // A layer the end pose names and the element has not yet gets attached through the reconciler's own
            // create path, on the end pose's classes, and is then drawn from the start pose.
            private void Attach(Layer layers, string[] classNames)
            {
                var ctx = _owner._ctx;
                if ((layers & Layer.Skew) != 0 && !ctx.Host.Paint.SkewTransformed.ContainsKey(_element) && _skewTo.Active)
                {
                    _owner._skew.ApplySkewOnCreate(_element, classNames);
                }
                if ((layers & Layer.Gradient) != 0 && !ctx.Host.Paint.GradientBackgrounds.ContainsKey(_element) && _gradientTo != null)
                {
                    _owner._gradient.ApplyGradientOnCreate(_element, classNames);
                    _gradientRest = BoundGradientKey();
                }
                if ((layers & Layer.Shadow) != 0 && !ctx.Host.Paint.ShadowBindings.ContainsKey(_element) && _shadowTo.Length != 0)
                {
                    _owner._shadow.ApplyShadowOnCreate(_element, classNames);
                }
            }

            public void Draw(Handle handle, float progress)
            {
                if (handle.Released)
                {
                    return;
                }
                // The play's first draw is the one that starts it, ahead of the pass that names the pose it ends
                // on, so the layers stay as found until the next.
                if (!handle.Started)
                {
                    handle.Started = true;
                    return;
                }
                Write(handle, progress);
            }

            private void Write(Handle handle, float progress)
            {
                if (!handle.Resolved)
                {
                    Resolve(handle);
                }
                if ((handle.Layers & Layer.Skew) != 0)
                {
                    _skewShown = MotionPaintInterpolation.Skew(_skewFrom, _skewTo, progress);
                    // A play's skew channels write the angles after its paint, and those of one running on beside it may be all
                    // that move them.
                    if (_owner._ctx.Host.Paint.SkewTransformed.ContainsKey(_element) && !_owner._ctx.Host.Paint.SkewDriven.ContainsKey(_element))
                    {
                        AuthoredTransform.Engage(_element, _skewShown.XDeg, _skewShown.YDeg);
                    }
                }
                if ((handle.Layers & Layer.Gradient) != 0)
                {
                    DrawGradient(progress, handle.IsExit);
                }
                if ((handle.Layers & Layer.Shadow) != 0)
                {
                    DrawShadow(progress);
                }
                _drawn |= handle.Layers;
            }

            private void DrawGradient(float progress, bool isExit)
            {
                if (_gradientFrom is not { } from || _gradientTo is not { } to)
                {
                    var shown = progress < 0.5f ? _gradientFrom : _gradientTo;
                    SetGradient(shown, isExit);
                    _gradientShown = shown;
                    return;
                }
                var blended = MotionPaintInterpolation.Gradient(from, to, progress);
                SetGradient(blended, isExit);
                _gradientShown = blended;
            }

            private void SetGradient(GradientSpec? spec, bool isExit)
            {
                var ctx = _owner._ctx;
                var bound = ctx.Host.Paint.GradientBackgrounds.TryGetValue(_element, out var current);
                if (spec is not { } value)
                {
                    if (bound)
                    {
                        GradientBackground.Clear(_element);
                        GradientBackground.Detach(_element, current!);
                        ctx.Host.Paint.GradientBackgrounds.Remove(_element);
                    }
                }
                else
                {
                    var key = Math.Max(_gradientRest, StyleLayerPriority.PlayOf(isExit));
                    if (!bound)
                    {
                        ctx.Host.Paint.GradientBackgrounds[_element] = GradientBackground.Bind(_element, value, key);
                    }
                    else if (!current!.Spec.Equals(value) || current.Key != key)
                    {
                        current.Key = key;
                        GradientBackground.RebindOwned(_element, current, value);
                    }
                }
            }

            private void DrawShadow(float progress)
            {
                var ctx = _owner._ctx;
                if (!ctx.Host.Paint.ShadowBindings.TryGetValue(_element, out var binding))
                {
                    return;
                }
                var layers = MotionPaintInterpolation.Shadow(_shadowFrom, _shadowTo, progress);
                _shadowShown = layers;
                BoxShadowSilhouette.Sync(_element, binding, new BoxShadowSyncRequest
                {
                    Layers = layers,
                    ClassNames = binding.ClassNames ?? Array.Empty<string>(),
                });
            }

            public void Release(Handle handle)
            {
                if (handle.Released)
                {
                    return;
                }
                handle.Released = true;
                _handles.Remove(handle);
                var last = _handles.Count == 0;
                if (last) _owner._holds.Remove(_element);
                GiveBack(handle, handle.Layers, last);
            }

            // Gives up what a play running on draws of the layers classNames name, for one that swaps them with no hold.
            public void Yield(Handle handle, string[] classNames)
            {
                var yielded = handle.Layers & Named(classNames);
                if (!handle.Released && yielded != Layer.None) GiveBack(handle, yielded, last: false);
            }

            private void GiveBack(Handle handle, Layer layers, bool last)
            {
                handle.Layers &= ~layers;
                _drawn &= ~layers;
                Layers = Held();
                if (layers == Layer.None && !last)
                {
                    return;
                }
                GradientBinding? drawn = null;
                if ((last || (layers & Layer.Gradient) != 0) && _owner._ctx.Host.Paint.GradientBackgrounds.TryGetValue(_element, out drawn))
                {
                    GradientBackground.EndOwned(_element, drawn);
                }
                if (ChildListWrites.ParentOf(_element) == null)
                {
                    return;
                }
                if (handle.Target is { } target)
                {
                    if (last || (layers & Layer.Gradient) != 0) _owner._gradient.ApplyGradientOnPatch(_element, target);
                    if (last || (layers & Layer.Skew) != 0) _owner._skew.ApplySkewOnPatch(_element, target, classesChanged: true);
                    if (last || (layers & Layer.Shadow) != 0) _owner._shadow.ApplyShadowOnPatch(_element, target, clipActive: false);
                }
                else if ((layers & Layer.Gradient) != 0 && drawn != null && drawn.Key != _gradientRest)
                {
                    drawn.Key = _gradientRest;
                    GradientBackground.Rebind(_element, drawn, drawn.Spec);
                }
                if (_hasZ && (last || (layers & Layer.Z) != 0))
                {
                    _hasZ = false;
                    FiberZLayerCoordinator.Restack(_owner._ctx, _element, _zStacked ? _z : null);
                }
            }
        }

        private sealed class Handle : IMotionPaintLease
        {
            private readonly Hold _hold;

            public bool Released;
            public bool Started;
            public Layer Layers;
            public string[] FromClasses = Array.Empty<string>();
            public string[] ToClasses = Array.Empty<string>();
            public bool IsExit;
            // The class array a pass was given since the play opened (Note).
            public string[]? Target;
            public bool Resolved;

            public Handle(Hold hold) => _hold = hold;

            public bool RunsOn { get; private set; }

            public bool DrawsAny => (Layers & ~Layer.Z) != Layer.None;

            public bool Draws(string[] classNames) => (Layers & ~Layer.Z & Named(classNames)) != Layer.None;

            public void RunOn() => RunsOn = true;

            public void Apply(float progress) => _hold.Draw(this, progress);

            public void Yield(string[] classNames) => _hold.Yield(this, classNames);

            public void Release() => _hold.Release(this);
        }
    }
}
