using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    /// <summary>
    /// The scheduler tick of a panel of 1,000 Divs, still or restyled each frame, in alternating blocks of frames with and without an item that
    /// reads the panel's change receiver by reflection, and 1,000 of each kind of read on their own.
    /// </summary>
    [TestFixture]
    internal sealed class ReceiverReadBenchmarks
    {
        private const string PanelName = "VelvetReceiverReadBenchmarkPanel";
        private const int Block = 10;

        private static readonly int Blocks = BenchmarkRun.Measurements(40);

        private static object s_read;

        private GameObject _gameObject;
        private PanelSettings _panelSettings;
        private MountedTree _mounted;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _mounted?.Dispose();
            if (_gameObject != null) UnityEngine.Object.Destroy(_gameObject);
            if (_panelSettings != null) UnityEngine.Object.Destroy(_panelSettings);
            yield return null;
        }

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers, so the base runs it green.
        [UnityTest, Performance]
        public IEnumerator IdleFrames_1000Divs_WithAndWithoutTheReflectedItem() => Run(restyles: false);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers, so the base runs it green.
        [UnityTest, Performance]
        public IEnumerator RestyleFrames_1000Divs_WithAndWithoutTheReflectedItem() => Run(restyles: true);

        private IEnumerator Run(bool restyles)
        {
            _gameObject = new GameObject("ReceiverReadBenchmarkRoot");
            var document = _gameObject.AddComponent<UIDocument>();
            _panelSettings = TestPanelSettings.Create();
            _panelSettings.name = PanelName;
            document.panelSettings = _panelSettings;
            yield return null;
            var root = document.rootVisualElement;
            BenchmarkPanelRoot.Prepare(root);
            VelvetStyleUtilities.AttachTo(root);
            _mounted = V.Mount(root, V.Div(children: Enumerable.Range(0, 1000).Select(_ => (VNode)V.Div()).ToArray()));
            _mounted.FlushStateForTest();
            for (var i = 0; i < 5; i++) yield return null;

            const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
            var panel = root.panel;
            var panelType = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.Panel");
            var field = panelType.GetField("m_PanelChangeReceiver", instance);
            var getter = (Func<IDebugPanelChangeReceiver>)Delegate.CreateDelegate(
                typeof(Func<IDebugPanelChangeReceiver>), panel, panelType.GetProperty("panelChangeReceiver", instance).GetMethod);
            var ran = 0;
            var item = panel.visualTree.schedule.Execute(() =>
            {
                ran++;
                s_read = field.GetValue(panel);
            }).Every(0);

            var tick = Array.IndexOf(PanelFrameRecorder.Phases, "TickScheduledActions");
            var with = new SampleGroup("Tick.WithTheItem", SampleUnit.Microsecond);
            var without = new SampleGroup("Tick.WithoutTheItem", SampleUnit.Microsecond);
            var frame = new PanelFrameRecorder(PanelName);
            // The pace RadiusWatchRestyleBenchmarks holds its frames to.
            using var pace = new TargetFrameRateScope(25);
            frame.Start();
            yield return null;
            for (var block = 0; block < Blocks * 2; block++)
            {
                var on = block % 2 == 0;
                if (on) item.Resume();
                else item.Pause();
                yield return null;
                var before = ran;
                for (var i = 0; i < Block; i++)
                {
                    if (restyles) root[0].ToggleInClassList("opacity-90");
                    yield return null;
                    frame.Capture();
                    Measure.Custom(on ? with : without, frame.Milliseconds(tick) * 1000);
                }
                if (ran - before != (on ? Block : 0))
                {
                    frame.Stop();
                    throw new InvalidOperationException($"the item ran {ran - before} times in a block where it is on: {on}");
                }
            }
            frame.Stop();

            Measure.Method(() => { for (var i = 0; i < 1000; i++) s_read = field.GetValue(panel); })
                .SampleGroup(new SampleGroup("Reflected.1000Reads", SampleUnit.Microsecond))
                .WarmupCount(BenchmarkRun.Warmup(10)).MeasurementCount(BenchmarkRun.Measurements(50)).Run();
            Measure.Method(() => { for (var i = 0; i < 1000; i++) s_read = getter(); })
                .SampleGroup(new SampleGroup("Bound.1000Reads", SampleUnit.Microsecond))
                .WarmupCount(BenchmarkRun.Warmup(10)).MeasurementCount(BenchmarkRun.Measurements(50)).Run();
        }
    }
}
