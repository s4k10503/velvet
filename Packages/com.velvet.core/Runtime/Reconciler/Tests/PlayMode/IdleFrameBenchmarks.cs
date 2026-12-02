using System;
using System.Collections;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    /// <summary>
    /// Frames in which no state changes, on a live runtime panel holding a mounted tree of 1,000 styled elements.
    /// Each sample is one such frame: the time the panel recorded under the markers <see cref="PanelFrameRecorder"/>
    /// reads, and the GC.Alloc blocks every thread charged in it. Frames are paced at 25 a second. A poll comes due
    /// 16 ms after its last run, and a 40 ms frame leaves those 16 ms between a poll run late in one frame's scheduler
    /// pass and the same poll checked early in the next; at 60 a second, a run mixed frames that ran the polls with
    /// frames that ran almost none, in a share that changed from run to run. The paced wall clock is not recorded. A
    /// frame's pass over the scheduler stops before it has run every item when they take long enough
    /// (<see cref="PanelSchedulerCanaries"/>), so a <c>Frame.TickScheduledActions</c> sample that stops growing as the
    /// polls do is that stop, not their whole cost.
    /// <para>
    /// Two arms over the same elements and the same rows, on a panel carrying Velvet's utility stylesheet; a case
    /// throws when a row is not laid out by it. The polling arm adds the tokens that give an element a poll of its
    /// own on the panel's scheduler, so what its <c>Frame.TickScheduledActions</c> records above the other arm's is what
    /// those polls cost a frame in which no state changes.
    /// </para>
    /// <para>
    /// A third arm adds a <c>has-[.sel]:</c> rule to each row and marks one row for repaint every frame, which moves the
    /// panel's version and nothing a variant reads. What its <c>Frame.TickScheduledActions</c> records above the first
    /// arm's includes what RelationalTreeWatch's poll spends matching the has- rules and finding the rows' group and peer
    /// sources again on such a frame.
    /// </para>
    /// </summary>
    [TestFixture]
    internal sealed class IdleFrameBenchmarks
    {
        private const string PanelName = "VelvetIdleFrameBenchmarkPanel";
        private const int Rows = 200;
        private const int ElementsPerRow = 5;
        private const int SettleFrames = 5;
        private const int FramesPerSecond = 25;

        private static readonly int WarmupFrames = BenchmarkRun.Warmup(10);
        private static readonly int MeasuredFrames = BenchmarkRun.Measurements(60);

        private GameObject _gameObject = null!;
        private PanelSettings _panelSettings = null!;
        private VisualElement _root = null!;
        private MountedTree _mounted = null!;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _gameObject = new GameObject("IdleFrameBenchmarkRoot");
            var document = _gameObject.AddComponent<UIDocument>();
            _panelSettings = TestPanelSettings.Create();
            // As E2EBenchmarks names its panel, for the same reason.
            _panelSettings.name = PanelName;
            document.panelSettings = _panelSettings;
            yield return null;
            _root = document.rootVisualElement;
            BenchmarkPanelRoot.Prepare(_root);
            VelvetStyleUtilities.AttachTo(_root);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _mounted?.Dispose();
            if (_gameObject != null)
                UnityEngine.Object.Destroy(_gameObject);
            if (_panelSettings != null)
                UnityEngine.Object.Destroy(_panelSettings);
            yield return null;
        }

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers, so the base runs it green; its tree check holds behaviour the base already has.
        [UnityTest, Performance]
        public IEnumerator IdleFrames_1000StyledElements() => Run(polling: false);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers, so the base runs it green; its tree check holds behaviour the base already has.
        [UnityTest, Performance]
        public IEnumerator IdleFrames_1000StyledElementsWithPolls() => Run(polling: true);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing about its numbers, so the base runs it green; its tree check holds behaviour the base already has.
        [UnityTest, Performance]
        public IEnumerator RepaintedFrames_1000StyledElementsWithHasClassRules() => Run(polling: false, repainting: true);

        private IEnumerator Run(bool polling, bool repainting = false)
        {
            _mounted = V.Mount(_root, V.Div("flex flex-col", BuildRows(polling, repainting)));
            _mounted.FlushStateForTest();

            // The frames that lay the mount out and paint it first, which are not idle ones.
            for (var i = 0; i < SettleFrames; i++)
            {
                yield return null;
            }
            RequireStyledAndLaidOut();

            var phases = new SampleGroup[PanelFrameRecorder.Phases.Length];
            for (var i = 0; i < phases.Length; i++)
            {
                phases[i] = new SampleGroup("Frame." + PanelFrameRecorder.Phases[i], SampleUnit.Millisecond);
            }
            var allocation = new SampleGroup("Frame.GC", SampleUnit.Undefined);
            var frame = new PanelFrameRecorder(PanelName);

            using (new TargetFrameRateScope(FramesPerSecond))
            {
                frame.Start();
                // The frame Start ran in is only partly recorded.
                yield return null;
                for (var i = 0; i < WarmupFrames + MeasuredFrames; i++)
                {
                    if (repainting)
                    {
                        _root[0][0].MarkDirtyRepaint();
                    }
                    yield return null;
                    frame.Capture();
                    if (!frame.RanEveryPhase)
                    {
                        frame.Stop();
                        throw new InvalidOperationException($"an idle frame ran none of a phase of {PanelName}");
                    }
                    if (i < WarmupFrames)
                    {
                        continue;
                    }
                    for (var p = 0; p < phases.Length; p++)
                    {
                        Measure.Custom(phases[p], frame.Milliseconds(p));
                    }
                    Measure.Custom(allocation, frame.AllocationBlocks);
                }
                frame.Stop();
            }

            var mounted = _root.Query<VisualElement>().ToList().Count - 1;
            if (mounted != 1 + Rows * ElementsPerRow)
            {
                throw new InvalidOperationException($"expected {1 + Rows * ElementsPerRow} mounted elements, the panel's root holds {mounted}");
            }
        }

        // A row's flex-row comes from the utility stylesheet alone, so a row laid out as a column is a panel the sheet
        // never reached.
        private void RequireStyledAndLaidOut()
        {
            var column = _root[0];
            foreach (var row in new[] { column[0], column[Rows - 1] })
            {
                if (row.resolvedStyle.flexDirection != FlexDirection.Row || !BenchmarkPanelRoot.LaidOut(row[1]))
                {
                    throw new InvalidOperationException(
                        $"a row resolved {row.resolvedStyle.flexDirection} and laid its last label out at {row[1].layout}");
                }
            }
        }

        private const string RowClass =
            "flex flex-row group gap-4 divide-y divide-gray-200 pointer-events-auto [&>*]:mt-2 "
            + "hover:bg-red-500 focus:bg-red-400 active:bg-red-300 "
            + "sm:p-2 md:p-3 lg:p-4 dark:bg-red-500 "
            + "group-hover:opacity-50 peer-hover:opacity-75 "
            + "has-[:checked]:bg-red-500 has-[:focus]:text-red-500";
        private const string GridClass = "grid grid-cols-3 gap-4";
        private const string LeafClass = "hover:text-red-500";

        private static VNode[] BuildRows(bool polling, bool repainting)
        {
            var rowClass = repainting ? RowClass + " has-[.sel]:opacity-50" : RowClass;
            var gridClass = GridClass;
            var cellClass = LeafClass;
            var tailClass = LeafClass;
            if (polling)
            {
                rowClass += " @container divide-dashed";
                gridClass += " w-[calc(50%+1px)] @sm:p-2";
                cellClass += " border border-current";
                tailClass += " shadow-lg";
            }

            var rows = new VNode[Rows];
            for (var i = 0; i < Rows; i++)
            {
                rows[i] = V.Div(className: rowClass, key: "row-" + i, children: new VNode?[]
                {
                    V.Div(gridClass,
                        V.Label(className: cellClass, text: "cell-a"),
                        V.Label(className: cellClass, text: "cell-b")),
                    V.Label(className: tailClass, text: "tail"),
                });
            }
            return rows;
        }
    }
}
