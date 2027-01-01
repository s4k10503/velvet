using System;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    /// <summary>
    /// Benchmarks the per-element style-manipulator configure pass: the state / conditional /
    /// relational / has- variant families (re-derived only when the class list changed CONTENT) and
    /// the child-variant / gap / divide / grid / pointer-events families (re-applied on every patch,
    /// because they re-derive against the current child set).
    /// A class-less tree never enters any of those blocks — every family early-outs on the first
    /// token scan — so the label-only reconciler benchmarks cannot detect a cost added there. The
    /// rows here carry live tokens of all nine families, which makes this fixture the measurement
    /// that gates changes to the configure pass. Between them the four cases drive all three
    /// branches: create, update and teardown.
    /// </summary>
    internal sealed class StyleManipulatorReconcileBenchmarks
    {
        private const int k_Rows = 100;
        private static readonly int k_WarmupCount = BenchmarkRun.Warmup(5);
        private static readonly int k_MeasurementCount = BenchmarkRun.Measurements(20);

        // grid-cols-* suppresses the gap manipulator (the grid owns the child margins), so the gap
        // family is exercised on the row containers and its suppression path on the grid containers.
        private const string k_GridClass = "grid grid-cols-3 gap-4";

        // The stripped counterparts keep the element type and child count of their decorated twins so
        // a reconcile between the two is a pure class change: same elements, no create or destroy.
        private const string k_StrippedRowClass = "flex flex-row";
        private const string k_StrippedGridClass = "flex flex-col";

        private Reconciler _reconciler = null!;
        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _reconciler = HostReconciler.Create();
            _root = new VisualElement();
        }

        [TearDown]
        public void TearDown()
        {
            _reconciler.Dispose();
        }

        // Element creation runs the create branch of every family.
        // GREEN_ON_BASE(characterization): a benchmark asserts nothing, so the base runs it green; this change swaps the row-class tokens it drives. This change takes its counts from BenchmarkRun.
        [Test, Performance]
        public void Mount_100StyledRows()
        {
            var rows = BuildRows("red");

            Measure.Method(() =>
                {
                    _reconciler.Reconcile(_root, Array.Empty<VNode>(), rows);
                    _reconciler.Reconcile(_root, rows, Array.Empty<VNode>());
                })
                .GC()
                .WarmupCount(k_WarmupCount)
                .MeasurementCount(k_MeasurementCount)
                .Run();

            // The first unmount is what fills the label and button pools, so a mount renting from them
            // starts at the second iteration; one more cycle keeps that path in a one-iteration run.
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), rows);
            _reconciler.Reconcile(_root, rows, Array.Empty<VNode>());
        }

        // Distinct VNode instances carrying the same tokens in freshly parsed arrays: the reference
        // skips in ChildReconciler and DiffClassList both miss, so every element is patched and the
        // class diff runs its full content comparison — which reports no change, leaving the four
        // variant families unvisited. What remains is the every-patch cost of child-variant / gap /
        // divide / grid / pointer-events.
        // GREEN_ON_BASE(characterization): a benchmark asserts nothing, so the base runs it green; this change swaps the row-class tokens it drives.
        [Test, Performance]
        public void Reconcile_UnchangedClassList_100StyledRows()
        {
            var mounted = BuildRows("red");
            // Parsed class-name arrays are cached by string CONTENT, so a second build from the same
            // strings would hand back the very same arrays and the class diff would exit at its
            // identity check. Draining the cache makes the second build's arrays fresh, which is what the
            // reconciler receives for a class string ClassNameParseCache does not hold.
            ClassNameCacheTestAccess.ClearForTest();
            var repeat = BuildRows("red");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), mounted);

            Measure.Method(() => _reconciler.Reconcile(_root, mounted, repeat))
                .GC()
                .WarmupCount(k_WarmupCount)
                .MeasurementCount(k_MeasurementCount)
                .Run();
        }

        // Only the variant PAYLOADS differ between the two trees, and no variant token ever enters
        // the USS class list, so the class diff itself does almost nothing while all four variant
        // families take their update branch on every row: the warm path a consolidation of the
        // configure shape has to leave untouched.
        // GREEN_ON_BASE(characterization): a benchmark asserts nothing, so the base runs it green; this change swaps the row-class tokens it drives.
        [Test, Performance]
        public void Reconcile_ChangedClassList_100StyledRows()
        {
            var oldRows = BuildRows("red");
            var newRows = BuildRows("blue");
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), oldRows);

            Measure.Method(() => _reconciler.Reconcile(_root, oldRows, newRows))
                .GC()
                .WarmupCount(k_WarmupCount)
                .MeasurementCount(k_MeasurementCount)
                .Run();
        }

        // Losing a utility class while staying mounted: every family finds its manipulator in the
        // table, no longer wanted, and has to detach it from the still-live element and drop the
        // table entry. A wholesale unmount cannot stand in for this — that path runs through
        // FiberElementCleaner and never reaches the configure step at all.
        // Measured as a round trip because a single strip only tears down on its first iteration;
        // re-decorating first puts every iteration back on the teardown branch.
        // GREEN_ON_BASE(characterization): a benchmark asserts nothing, so the base runs it green; this change swaps the row-class tokens it drives.
        [Test, Performance]
        public void Reconcile_StripAndRestoreClassList_100StyledRows()
        {
            var decorated = BuildRows("red");
            var stripped = BuildStrippedRows();
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), stripped);

            Measure.Method(() =>
                {
                    _reconciler.Reconcile(_root, stripped, decorated);
                    _reconciler.Reconcile(_root, decorated, stripped);
                })
                .GC()
                .WarmupCount(k_WarmupCount)
                .MeasurementCount(k_MeasurementCount)
                .Run();
        }

        private static VNode[] BuildRows(string tint)
        {
            var rowClass = RowClass(tint);
            var leafClass = LeafClass(tint);
            var rows = new VNode[k_Rows];
            for (var i = 0; i < k_Rows; i++)
            {
                rows[i] = V.Div(rowClass,
                    V.Div(k_GridClass,
                        V.Label(className: leafClass, text: "cell-a"),
                        V.Label(className: leafClass, text: "cell-b")),
                    V.Label(className: leafClass, text: "tail"));
            }
            return rows;
        }

        private static VNode[] BuildStrippedRows()
        {
            var rows = new VNode[k_Rows];
            for (var i = 0; i < k_Rows; i++)
            {
                rows[i] = V.Div(k_StrippedRowClass,
                    V.Div(k_StrippedGridClass,
                        V.Label(text: "cell-a"),
                        V.Label(text: "cell-b")),
                    V.Label(text: "tail"));
            }
            return rows;
        }

        // One token of every family whose manipulator hangs off the container: state variants,
        // responsive + dark conditionals, group-/peer- relationals, event-driven has-, the [&>*]:
        // child combinator, gap, divide and the pointer-events scope. `tint` varies only the variant payloads.
        private static string RowClass(string tint) =>
            "flex flex-row group gap-4 divide-y divide-gray-200 pointer-events-auto [&>*]:mt-2 "
            + $"hover:bg-{tint}-500 focus:bg-{tint}-400 active:bg-{tint}-300 "
            + $"sm:p-2 md:p-3 lg:p-4 dark:bg-{tint}-500 "
            + "group-hover:opacity-50 peer-hover:opacity-75 "
            + $"has-[:checked]:bg-{tint}-500 has-[:focus]:text-{tint}-500";

        // Leaves carry a single variant family, the shape most elements in a real tree have.
        private static string LeafClass(string tint) => $"hover:text-{tint}-500";
    }

    /// <summary>
    /// Benchmarks the wrapper-less PAINT sequence — skew, drop shadow, gradient, animate-* and
    /// border-dashed — which the manipulator fixture above cannot reach: its rows carry no paint token at
    /// all, so every one of those passes early-outs on its first scan there.
    /// <para>
    /// Two row shapes, because the paint passes read one of two class sources. A row whose paint tokens are
    /// literal reads the reconciled array straight through; a row whose paint tokens arrive through a variant
    /// reads a source composed from the reconciled array plus what the live class list adds, and pays for
    /// that composition on every patch. Measuring the pair is what says how much the second costs.
    /// </para>
    /// </summary>
    /// <remarks>
    /// <c>animate-none</c> rather than a live motion: the parse cost per class is identical (the extractor is
    /// its own gate, so it scans either way), while a live one would schedule a recurring tick per row and
    /// leave a hundred of them running underneath the measurement.
    /// </remarks>
    internal sealed class PaintPassReconcileBenchmarks
    {
        private const int k_Rows = 100;
        private static readonly int k_WarmupCount = BenchmarkRun.Warmup(5);
        private static readonly int k_MeasurementCount = BenchmarkRun.Measurements(20);

        // One live token of every paint family. Skew owns the face, so the shadow paints only its quad, the
        // gradient rides the sheared mesh and the dashed layer defers — the fully-contended shape, which is
        // the one whose ordering the passes actually have to resolve.
        private const string k_PaintTokens =
            "-skew-x-6 shadow-lg border-dashed bg-gradient-to-r from-blue-500 to-blue-900 animate-none";

        private const string k_PlainRowClass = "flex flex-row " + k_PaintTokens;

        // The same set behind a theme variant. Nothing else differs, so the delta against the plain row is
        // the composed source and what it costs to keep up to date.
        private const string k_VariantRowClass =
            "flex flex-row dark:-skew-x-6 dark:shadow-lg dark:border-dashed dark:bg-gradient-to-r "
            + "dark:from-blue-500 dark:to-blue-900 dark:animate-none";

        private Reconciler _reconciler = null!;
        private VisualElement _root = null!;
        private bool _darkBefore;

        [SetUp]
        public void SetUp()
        {
            _reconciler = HostReconciler.Create();
            _root = new VisualElement();
            _darkBefore = VelvetTheme.IsDark;
            VelvetTheme.IsDark = false;
        }

        [TearDown]
        public void TearDown()
        {
            _reconciler.Dispose();
            VelvetTheme.IsDark = _darkBefore;
        }

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing, so the base runs it green; this case is untouched and is selected only because the first fixture in this file changed its row-class constants.
        [Test, Performance]
        public void Reconcile_UnchangedClassList_100LiteralPaintRows() => Run(k_PlainRowClass, dark: false);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing, so the base runs it green; this case is untouched and is selected only because the first fixture in this file changed its row-class constants.
        [Test, Performance]
        public void Reconcile_UnchangedClassList_100VariantGatedPaintRows() => Run(k_VariantRowClass, dark: true);

        // Distinct VNode instances carrying the same tokens in freshly parsed arrays, so the class diff runs
        // its full content comparison and every row is really patched — the same shape the manipulator
        // fixture measures, pointed at the paint sequence.
        private void Run(string rowClass, bool dark)
        {
            var mounted = BuildRows(rowClass);
            ClassNameCacheTestAccess.ClearForTest();
            var repeat = BuildRows(rowClass);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), mounted);
            // After the mount, so the payloads land through the theme signal the way they do in a live panel
            // (the conditional manipulator evaluates at attach or on a change, and this root has no panel).
            VelvetTheme.IsDark = dark;

            Measure.Method(() => _reconciler.Reconcile(_root, mounted, repeat))
                .GC()
                .WarmupCount(k_WarmupCount)
                .MeasurementCount(k_MeasurementCount)
                .Run();
        }

        private static VNode[] BuildRows(string rowClass)
        {
            var rows = new VNode[k_Rows];
            for (var i = 0; i < k_Rows; i++)
            {
                rows[i] = V.Div(rowClass, V.Label(text: "cell"));
            }
            return rows;
        }
    }

    /// <summary>
    /// Benchmarks the class projection on the shape that builds one most often and carries the most
    /// classes: a long list of rows toggling the <c>Visible</c> prop, which writes <c>hidden</c> into the
    /// projection and so forces a recompute per row per toggle. The manipulator fixture above cannot stand
    /// in for it — its rows carry six utility classes and vary their variant payloads, not their props.
    /// <para>
    /// Two row shapes, because the recompute has two costs. With nothing suppressed the verdict
    /// reconciliation early-outs and the whole cost is the band walk; with a class suppressed it runs in
    /// full, hashing every entry into a per-class aliveness table and diffing that against the live class
    /// list. The second case is what a change to that pass has to be measured against.
    /// </para>
    /// </summary>
    internal sealed class VisibleToggleProjectionBenchmarks
    {
        private const int k_Rows = 200;
        private static readonly int k_WarmupCount = BenchmarkRun.Warmup(5);
        private static readonly int k_MeasurementCount = BenchmarkRun.Measurements(20);

        // Thirty utilities, the upper end of what a real row carries. None displaces another, and `hidden`
        // covers only part of what `flex` writes, so the verdict reconciliation stays on its early-out.
        private const string k_PlainRowClass =
            "flex flex-row items-center justify-between p-4 m-2 w-full h-12 rounded border "
            + "bg-white text-black text-sm font-bold underline uppercase relative overflow-hidden "
            + "opacity-100 shrink-0 grow gap-4 tracking-wide leading-tight top-0 left-0 "
            + "border-neutral-200 shadow-sm min-w-0 max-w-full";

        // The same row plus an important utility that takes background-color off `bg-white`, so the verdict
        // reconciliation cannot early-out and every recompute pays the full pass.
        private const string k_SuppressingRowClass = k_PlainRowClass + " !bg-red-500";

        private Reconciler _reconciler = null!;
        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _reconciler = HostReconciler.Create();
            _root = new VisualElement();
        }

        [TearDown]
        public void TearDown() => _reconciler.Dispose();

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing, so the base runs it green; this case is untouched and is selected only because the first fixture in this file changed its row-class constants.
        [Test, Performance]
        public void Reconcile_ToggleVisible_200Rows() => Run(k_PlainRowClass);

        // GREEN_ON_BASE(characterization): a benchmark asserts nothing, so the base runs it green; this case is untouched and is selected only because the first fixture in this file changed its row-class constants.
        [Test, Performance]
        public void Reconcile_ToggleVisible_200RowsWithASuppressedClass() => Run(k_SuppressingRowClass);

        private void Run(string rowClass)
        {
            var shown = BuildRows(rowClass, visible: true);
            var hidden = BuildRows(rowClass, visible: false);
            _reconciler.Reconcile(_root, Array.Empty<VNode>(), shown);

            Measure.Method(() =>
                {
                    _reconciler.Reconcile(_root, shown, hidden);
                    _reconciler.Reconcile(_root, hidden, shown);
                })
                .GC()
                .WarmupCount(k_WarmupCount)
                .MeasurementCount(k_MeasurementCount)
                .Run();
        }

        private static VNode[] BuildRows(string rowClass, bool visible)
        {
            var rows = new VNode[k_Rows];
            for (var i = 0; i < k_Rows; i++)
            {
                rows[i] = V.Div(className: rowClass, props: new FiberElementProps { Visible = visible });
            }
            return rows;
        }
    }
}
