#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// The trees, probes and steps the Activity fixtures share. A step is one update and everything it leads to,
    /// drained in the order React's scheduler takes it: the update's own render, the passive effects, then what waits
    /// behind them.
    /// </summary>
    internal abstract class ActivityEventLogFixture
    {
        protected static readonly ComponentContext<int> s_context = ComponentContext<int>.Create(0);

        private static readonly ComponentContext<string?> s_key = ComponentContext<string?>.Create(null);

        private static readonly Dictionary<string, VelvetTaskCompletionSource<string>> s_reads = new();

        private readonly EventLogRenderer _renderer;
        private readonly List<string> _steps = new();
        private EventLog _log = null!;
        private MountedEventLogTree? _mounted;

        protected ActivityEventLogFixture(EventLogRenderer renderer) => _renderer = renderer;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _steps.Clear();
            s_reads.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            FiberStrictMode.Enabled = false;
        }

        protected string Log => Steps(_steps.ToArray());

        protected string LogWithoutRenders => Steps(_steps
            .Select(step => string.Join(" ", step.Split(' ').Where(entry => !entry.StartsWith("render:"))))
            .ToArray());

        protected static string Steps(params string[] steps) => string.Join("\n", steps);

        protected static VNode Activity(bool hidden, params VNode?[] children) => KeyedActivity(null, hidden, children);

        protected static VNode KeyedActivity(string? key, bool hidden, params VNode?[] children)
            => V.Activity(hidden ? ActivityMode.Hidden : ActivityMode.Visible, children, key);

        protected VisualElement CreatePortalTarget() => _renderer.CreatePortalTarget();

        protected void Mount(bool hidden, Func<bool, int, VNode?> content)
        {
            _mounted = _renderer.Mount(
                _log.Provide(V.Component(HostRender, new HostProps(hidden, content), key: "host")), _log.ReportingErrors());
            EndStep();
        }

        protected void Play(params Action[] steps)
        {
            foreach (var step in steps)
            {
                step();
                EndStep();
            }
        }

        // Enough for a transition's render, the hidden render behind it, and a retry behind that.
        private void EndStep()
        {
            _mounted!.DrainForTest();
            for (var i = 0; i < 3; i++) _mounted.DrainTransitionsForTest();
            _steps.Add(_log.ToString());
            _log.Clear();
        }

        protected Action Hide => Set("Hidden", true);

        protected Action Show => Set("Hidden", false);

        protected Action Set<T>(string name, T value) => () => _log.Setter<T>(name).Invoke(value);

        protected Action Increment(string name) => () => _log.Setter<int>(name).Invoke(static last => last + 1);

        protected Action InTransition(Action update) => () => _log.Transition("T").Invoke(update);

        protected Action Note(Func<string> reading) => () => _log.Add(reading());

        protected static Action Both(params Action[] updates) => () => Array.ForEach(updates, update => update());

        protected static Action Settle(string key) => () =>
        {
            if (s_reads.TryGetValue(key, out var read)) read.TrySetResult(key);
        };

        private sealed record HostProps(bool Hidden, Func<bool, int, VNode?> Content);

        [Component(Compiler = false)]
        private static VNode HostRender(HostProps props)
        {
            var (hidden, _) = EventLog.UseState("Hidden", props.Hidden);
            var (v, _) = EventLog.UseState("V", 0);
            return V.Div(children: new VNode?[] { V.Component(StarterRender, key: "starter"), props.Content(hidden, v) });
        }

        [Component]
        private static VNode StarterRender()
        {
            EventLog.UseTransition("T");
            return V.Div();
        }

        protected sealed record ProbeProps(string Name, int V, VNode[] Children);

        protected static VNode Probe(string name, int v = 0, params VNode[] children)
            => V.Component(ProbeRender, new ProbeProps(name, v, children));

        // Rows of a component each, whose render a time slice can leave partway.
        protected static VNode Group() => V.Component(GroupRender);

        [Component(Compiler = false)]
        private static VNode GroupRender()
        {
            var (g, _) = EventLog.UseState("G", 0);
            EventLog.UseRender("G", g);
            return V.Fragment(new VNode[]
            {
                V.Div(key: "1", children: new[] { Probe("C", g) }), V.Div(key: "2", children: new[] { Probe("D", g) }),
                V.Div(key: "3", children: new[] { Probe("E", g) }),
            });
        }

        protected static VNode Starts() => V.Component(StartsRender);

        [Component(Compiler = false)]
        private static VNode StartsRender()
        {
            var (g, _) = EventLog.UseState("G", 0);
            var pending = EventLog.UseTransition("Own");
            EventLog.UseRender("G", g + (pending ? "!" : ""));
            return Probe("C", g);
        }

        protected Action InItsOwnTransition(Action update) => () => _log.Transition("Own").Invoke(update);

        protected static VNode Keyed(string key, string name)
            => V.Component(ProbeRender, new ProbeProps(name, 0, Array.Empty<VNode>()), key: key);

        [Component(Compiler = false)]
        protected static VNode ProbeRender(ProbeProps props)
        {
            var (own, _) = EventLog.UseState(props.Name, 0);
            var shown = own == 0 ? props.V.ToString() : props.V + "," + own;
            EventLog.UseRender(props.Name, shown);
            EventLog.UseEffects(props.Name, new object[] { shown });
            return V.Div(refCallback: EventLog.UseRefCallback<VisualElement>(props.Name), children: props.Children);
        }

        protected static VNode Loading(params VNode[] children)
            => V.Suspense(fallback: V.Component(FallbackRender), children: children);

        // The component that renders the Suspense gives the Reader in it another key.
        protected static VNode LoadingByKey(params VNode[] children) => V.Component(LoadingByKeyRender, children);

        [Component(Compiler = false)]
        private static VNode LoadingByKeyRender(VNode[] children)
        {
            var (key, _) = EventLog.UseState<string?>("Key", null);
            return V.Provider(s_key, key, new[] { Loading(children) });
        }

        [Component(Compiler = false)]
        private static VNode FallbackRender()
        {
            EventLog.UseLog().Add("render:F");
            EventLog.UseEffects("F", Array.Empty<object>());
            return V.Div(refCallback: EventLog.UseRefCallback<VisualElement>("F"));
        }

        protected static VNode Reader(string key = "0") => V.Component(ReaderRender, key);

        [Component(Compiler = false)]
        private static VNode ReaderRender(string first)
        {
            var log = EventLog.UseLog();
            var (own, _) = EventLog.UseState("R", first);
            var key = Hooks.UseContext(s_key) ?? own;
            EventLog.UseRender("R", key);
            Hooks.Use(() =>
            {
                if (key == "0") return VelvetTask.FromResult(key);
                log.Add("load:" + key);
                return (s_reads[key] = new VelvetTaskCompletionSource<string>()).Task;
            }, key);
            EventLog.UseEffects("R", new object[] { key });
            return V.Div(refCallback: EventLog.UseRefCallback<VisualElement>("R"));
        }

        protected static VNode Catches(params VNode[] children) => V.Component(CatcherRender, children);

        [Component(Compiler = false, IsErrorBoundary = true, DisplayName = "Catcher")]
        private static VNode CatcherRender(VNode[] children)
        {
            Hooks.UseFallback(_ => V.Component(FallbackRender));
            return V.Fragment(children);
        }

        protected static VNode Throws() => V.Component(ThrowsRender);

        [Component(Compiler = false)]
        private static VNode ThrowsRender()
        {
            var (when, _) = EventLog.UseState("X", 0);
            EventLog.UseRender("X", when);
            if (when == 1) throw new InvalidOperationException("boom");
            Hooks.UseLayoutEffect(() =>
            {
                if (when == 2) throw new InvalidOperationException("layboom");
                return (Action?)null;
            }, new object[] { when });
            return V.Div();
        }

        [Component(Compiler = false)]
        protected static VNode SetsStateInALayoutEffect()
        {
            var log = EventLog.UseLog();
            var (value, setValue) = Hooks.UseState(0);
            EventLog.UseRender("Lay", value);
            Hooks.UseLayoutEffect(() =>
            {
                log.Add("lay:Lay");
                setValue.Invoke(1);
                return (Action?)null;
            }, Array.Empty<object>());
            return V.Div();
        }

        [Component(Compiler = false)]
        protected static VNode HandleOwner(Ref<object> handle)
        {
            var log = EventLog.UseLog();
            Hooks.UseImperativeHandle(handle, () =>
            {
                log.Add("handle");
                return new object();
            }, Array.Empty<object>());
            return V.Div();
        }

        [Component(Compiler = false)]
        protected static VNode Defers(int value)
        {
            EventLog.UseRender("Df", value + "," + Hooks.UseDeferredValue(value));
            return V.Div();
        }

        [Component(Compiler = false)]
        protected static VNode DefersFromTheMount(int value)
        {
            EventLog.UseRender("Df", value + "," + Hooks.UseDeferredValue(value, -1));
            return V.Div();
        }

        [Component(Compiler = false)]
        protected static VNode ConsumerRender(int _)
        {
            var value = Hooks.UseContext(s_context);
            EventLog.UseRender("Rd", value);
            EventLog.UseEffects("Rd", new object[] { value });
            return V.Div();
        }

        protected sealed class Store
        {
            private Action? _changed;
            private Func<Action, Action>? _subscribe;

            internal int Value { get; private set; }

            internal void Set(int value)
            {
                Value = value;
                _changed?.Invoke();
            }

            internal Func<Action, Action> SubscribeLogging(EventLog log) => _subscribe ??= changed =>
            {
                log.Add("sub");
                _changed += changed;
                return () =>
                {
                    log.Add("unsub");
                    _changed -= changed;
                };
            };
        }

        [Component(Compiler = false)]
        protected static VNode StoreReader(Store store)
        {
            var value = Hooks.UseSyncExternalStore(store.SubscribeLogging(EventLog.UseLog()), () => store.Value);
            EventLog.UseRender("St", value);
            return V.Div();
        }
    }
}
