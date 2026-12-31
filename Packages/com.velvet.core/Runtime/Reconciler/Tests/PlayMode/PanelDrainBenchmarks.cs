using System;
using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    /// <summary>
    /// State updates committed by the drain the panel's scheduler runs, on a live runtime panel: a sample dispatches
    /// them outside any callback and yields one frame, with no test flush. <c>Dispatch.Time</c> is the setters' own
    /// time, <c>Frame.TickScheduledActions</c> what the panel recorded for the scheduler pass that drained them, and
    /// <c>Window.GC</c> the GC.Alloc blocks every thread charged over the two.
    /// <para>
    /// A case throws when the yielded frame did not render every updated component exactly once or left a label at
    /// its old text, so a number is not read off a window the drain ran outside.
    /// </para>
    /// </summary>
    [TestFixture]
    internal sealed class PanelDrainBenchmarks
    {
        private const string PanelName = "VelvetPanelDrainBenchmarkPanel";
        private const int SettleFrames = 5;

        private static readonly int WarmupCount = BenchmarkRun.Warmup(10);
        private static readonly int MeasurementCount = BenchmarkRun.Measurements(60);

        private static StateUpdater<int>[] s_setters = Array.Empty<StateUpdater<int>>();
        private static int s_renders;

        private GameObject _gameObject = null!;
        private PanelSettings _panelSettings = null!;
        private VisualElement _root = null!;
        private MountedTree _mounted = null!;
        private int _tick;

        private sealed record CounterProps(int Index);

        [Component]
        private static VNode Counter(CounterProps props)
        {
            var (tick, setTick) = Hooks.UseState(0);
            s_setters[props.Index] = setTick;
            s_renders++;
            return V.Label(text: tick.ToString());
        }

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _gameObject = new GameObject("PanelDrainBenchmarkRoot");
            var document = _gameObject.AddComponent<UIDocument>();
            _panelSettings = TestPanelSettings.Create();
            // As E2EBenchmarks names its panel, for the same reason.
            _panelSettings.name = PanelName;
            document.panelSettings = _panelSettings;
            yield return null;
            _root = document.rootVisualElement;
            BenchmarkPanelRoot.Prepare(_root);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _mounted?.Dispose();
            s_setters = Array.Empty<StateUpdater<int>>();
            if (_gameObject != null)
                UnityEngine.Object.Destroy(_gameObject);
            if (_panelSettings != null)
                UnityEngine.Object.Destroy(_panelSettings);
            yield return null;
        }

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers, so the base runs it green; its render check holds behaviour the base already has.
        [UnityTest, Performance]
        public IEnumerator PanelDrain_OneComponent() => Run(1);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers, so the base runs it green; its render check holds behaviour the base already has.
        [UnityTest, Performance]
        public IEnumerator PanelDrain_100Components() => Run(100);

        private IEnumerator Run(int count)
        {
            s_setters = new StateUpdater<int>[count];
            var children = new VNode[count];
            for (var i = 0; i < count; i++)
            {
                children[i] = V.Component(Counter, new CounterProps(i), key: "c" + i);
            }
            _mounted = V.Mount(_root, V.Div(children: children));

            for (var i = 0; i < SettleFrames; i++)
            {
                yield return null;
            }

            // Outside every window whatever the counts, so that no sample is the drain that first grows its buffers.
            for (var i = 0; i < 1 + WarmupCount; i++)
            {
                Dispatch();
                yield return null;
                RequireDrained();
            }

            var dispatch = new SampleGroup("Dispatch.Time", SampleUnit.Millisecond);
            var scheduler = new SampleGroup("Frame." + PanelFrameRecorder.Phases[0], SampleUnit.Millisecond);
            var allocation = new SampleGroup("Window.GC", SampleUnit.Undefined);
            var frame = new PanelFrameRecorder(PanelName);

            for (var i = 0; i < MeasurementCount; i++)
            {
                frame.Start();
                var started = Stopwatch.GetTimestamp();
                Dispatch();
                var dispatchMs = WindowCost.ElapsedMilliseconds(started, Stopwatch.GetTimestamp());
                yield return null;
                frame.Capture();
                frame.Stop();
                RequireDrained();

                Measure.Custom(dispatch, dispatchMs);
                Measure.Custom(scheduler, frame.Milliseconds(0));
                Measure.Custom(allocation, frame.AllocationBlocks);
            }
        }

        private void Dispatch()
        {
            s_renders = 0;
            _tick++;
            foreach (var setter in s_setters)
            {
                setter.Invoke(_tick);
            }
        }

        private void RequireDrained()
        {
            var labels = _root.Query<Label>().ToList();
            var expected = _tick.ToString();
            if (s_renders != s_setters.Length || labels.Count != s_setters.Length
                || labels.Exists(label => label.text != expected))
            {
                throw new InvalidOperationException(
                    $"the frame after {s_setters.Length} update(s) rendered {s_renders} component(s) and left {labels.FindAll(label => label.text == expected).Count} of {labels.Count} label(s) at {expected}");
            }
        }
    }
}
