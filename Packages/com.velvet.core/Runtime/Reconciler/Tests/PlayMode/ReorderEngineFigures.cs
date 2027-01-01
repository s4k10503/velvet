using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests.Performance
{
    // Temporary: what one reorder of 1,000 rows costs and does on the engine, by the way the rows are moved.
    [TestFixture]
    internal sealed class ReorderEngineFigures
    {
        private const string PanelName = "VelvetReorderFiguresPanel";
        private const int Rows = 1000;
        private const int Rounds = 8;

        private GameObject _gameObject;
        private PanelSettings _panelSettings;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_gameObject != null) UnityEngine.Object.Destroy(_gameObject);
            if (_panelSettings != null) UnityEngine.Object.Destroy(_panelSettings);
            yield return null;
        }

        private static List<VisualElement> Swapped(List<VisualElement> order)
        {
            var next = order.ToList();
            (next[1], next[998]) = (next[998], next[1]);
            return next;
        }

        private static List<VisualElement> Reversed(List<VisualElement> order)
        {
            var next = order.ToList();
            next.Reverse();
            return next;
        }

        private static List<VisualElement> Nearby(List<VisualElement> order)
        {
            var next = order.ToList();
            (next[1], next[2]) = (next[2], next[1]);
            return next;
        }

        // The rows React's placeChild moves, in order.
        private static List<VisualElement> Moved(List<VisualElement> order, List<VisualElement> next)
        {
            var at = new Dictionary<VisualElement, int>();
            for (var i = 0; i < order.Count; i++) at[order[i]] = i;
            var last = -1;
            var moved = new List<VisualElement>();
            foreach (var row in next)
            {
                if (at[row] < last) moved.Add(row);
                else last = at[row];
            }
            return moved;
        }

        private static void Each(VisualElement list, List<VisualElement> order, List<VisualElement> next)
        {
            var moved = new HashSet<VisualElement>(Moved(order, next));
            for (var i = 0; i < next.Count; i++)
            {
                if (!moved.Contains(next[i])) continue;
                var from = list.hierarchy.IndexOf(next[i]);
                list.hierarchy.RemoveAt(from);
                list.hierarchy.Insert(i == 0 ? 0 : list.hierarchy.IndexOf(next[i - 1]) + 1, next[i]);
            }
        }

        private static void InFront(VisualElement list, List<VisualElement> order, List<VisualElement> next)
        {
            foreach (var (row, i) in next.Select((row, i) => (row, i)).ToList())
            {
                if (i == 0) { if (list.hierarchy[0] != row) row.SendToBack(); }
                else if (list.hierarchy.IndexOf(row) != list.hierarchy.IndexOf(next[i - 1]) + 1) row.PlaceInFront(next[i - 1]);
            }
        }

        private static void Sort(VisualElement list, List<VisualElement> order, List<VisualElement> next)
        {
            var rank = new Dictionary<VisualElement, int>(next.Count);
            for (var i = 0; i < next.Count; i++) rank[next[i]] = i;
            list.hierarchy.Sort((x, y) => rank[x].CompareTo(rank[y]));
        }

        private static void Two(VisualElement list, List<VisualElement> order, List<VisualElement> next)
        {
            var (low, high) = (order[1], order[998]);
            list.hierarchy.RemoveAt(998);
            list.hierarchy.RemoveAt(1);
            list.hierarchy.Insert(1, high);
            list.hierarchy.Insert(998, low);
        }

        private static void TwoInFront(VisualElement list, List<VisualElement> order, List<VisualElement> next)
        {
            order[998].PlaceBehind(order[2]);
            order[1].PlaceInFront(order[997]);
        }

        // Every moved row out from the end, then each in at its place.
        private static void Batch(VisualElement list, List<VisualElement> order, List<VisualElement> next)
        {
            var moved = new HashSet<VisualElement>(Moved(order, next));
            for (var i = order.Count - 1; i >= 0; i--)
            {
                if (moved.Contains(order[i])) list.hierarchy.RemoveAt(i);
            }
            for (var i = 0; i < next.Count; i++)
            {
                if (moved.Contains(next[i])) list.hierarchy.Insert(i, next[i]);
            }
        }

        private static readonly (string Name, Action<VisualElement, List<VisualElement>, List<VisualElement>> Move)[] s_ways =
            { ("each", Each), ("infront", InFront), ("sort", Sort), ("batch", Batch), ("two", Two), ("twofront", TwoInFront) };

        // moved of the rows put at random places, by a move each and by one sort.
        [UnityTest]
        public IEnumerator Sweep([Values(1, 2, 10, 100, 250, 500, 750, 900, 1000)] int moved, [Values] bool inAPanel)
        {
            VisualElement host = new();
            if (inAPanel)
            {
                _gameObject = new GameObject("ReorderFigures");
                var document = _gameObject.AddComponent<UIDocument>();
                _panelSettings = TestPanelSettings.Create();
                _panelSettings.name = PanelName;
                document.panelSettings = _panelSettings;
                yield return null;
                host = document.rootVisualElement;
                BenchmarkPanelRoot.Prepare(host);
            }
            var list = Rowed(host);
            for (var i = 0; i < 5; i++) yield return null;
            var frame = inAPanel ? new PanelFrameRecorder(PanelName) : null;
            frame?.Start();
            yield return null;
            var random = new System.Random(1);
            for (var round = -1; round < Rounds * 2; round++)
            {
                var order = list.hierarchy.Children().ToList();
                var picked = order.OrderBy(_ => random.Next()).Take(moved).ToList();
                var behind = picked.Select(_ => order[random.Next(order.Count)]).ToList();
                var sorts = round % 2 == 0;
                var next = order.ToList();
                for (var i = 0; i < moved; i++)
                {
                    if (picked[i] == behind[i]) continue;
                    next.Remove(picked[i]);
                    next.Insert(next.IndexOf(behind[i]), picked[i]);
                }
                var watch = Stopwatch.StartNew();
                if (sorts) Sort(list, order, next);
                else
                {
                    for (var i = 0; i < moved; i++)
                    {
                        if (picked[i] != behind[i]) picked[i].PlaceBehind(behind[i]);
                    }
                }
                watch.Stop();
                if (!list.hierarchy.Children().SequenceEqual(next)) throw new InvalidOperationException("sweep");
                yield return null;
                frame?.Capture();
                var line = $"FIG {moved} {(inAPanel ? "panel" : "none")} {(sorts ? "sort" : "moves")} {round} {watch.Elapsed.TotalMilliseconds:F3}";
                for (var p = 1; frame != null && p < PanelFrameRecorder.Phases.Length; p++) line += $" {frame.Milliseconds(p):F3}";
                TestContext.WriteLine(line);
                for (var i = 0; i < 3; i++) yield return null;
            }
            frame?.Stop();
        }

        private static VisualElement Rowed(VisualElement host)
        {
            var list = new VisualElement();
            host.Add(list);
            for (var i = 0; i < Rows; i++)
            {
                var row = new VisualElement { focusable = true };
                row.style.flexDirection = FlexDirection.Row;
                row.style.backgroundColor = Color.gray;
                row.Add(new Label("row " + i));
                row.Add(new Label("value " + i));
                list.Add(row);
            }
            return list;
        }

        [UnityTest]
        public IEnumerator Figures([Values("swap", "reverse", "nearby")] string shape, [Values] bool inAPanel)
        {
            Func<List<VisualElement>, List<VisualElement>> reorder
                = shape == "swap" ? Swapped : shape == "reverse" ? Reversed : Nearby;
            VisualElement host = new();
            if (inAPanel)
            {
                _gameObject = new GameObject("ReorderFigures");
                var document = _gameObject.AddComponent<UIDocument>();
                _panelSettings = TestPanelSettings.Create();
                _panelSettings.name = PanelName;
                document.panelSettings = _panelSettings;
                yield return null;
                host = document.rootVisualElement;
                BenchmarkPanelRoot.Prepare(host);
            }
            var list = Rowed(host);
            for (var i = 0; i < 5; i++) yield return null;
            var frame = inAPanel ? new PanelFrameRecorder(PanelName) : null;
            frame?.Start();
            yield return null;
            for (var round = -1; round < Rounds; round++)
            {
                foreach (var (name, move) in s_ways)
                {
                    if (name.StartsWith("two") && shape != "swap") continue;
                    var order = list.hierarchy.Children().ToList();
                    var next = reorder(order);
                    var watch = Stopwatch.StartNew();
                    move(list, order, next);
                    watch.Stop();
                    if (!list.hierarchy.Children().SequenceEqual(next)) throw new InvalidOperationException(name);
                    yield return null;
                    frame?.Capture();
                    var line = $"FIG {shape} {(inAPanel ? "panel" : "none")} {name} {round} {watch.Elapsed.TotalMilliseconds:F3}";
                    for (var p = 1; frame != null && p < PanelFrameRecorder.Phases.Length; p++)
                    {
                        line += $" {frame.Milliseconds(p):F3}";
                    }
                    TestContext.WriteLine(line);
                    for (var i = 0; i < 3; i++) yield return null;
                }
            }
            frame?.Stop();
            if (inAPanel) yield return Said(shape, reorder, list);
        }

        private static IEnumerator Said(string shape, Func<List<VisualElement>, List<VisualElement>> reorder, VisualElement list)
        {
            foreach (var (name, move) in s_ways)
            {
                if (name.StartsWith("two") && shape != "swap") continue;
                var order = list.hierarchy.Children().ToList();
                var next = reorder(order);
                var row = Moved(order, next)[0];
                var said = new List<string>();
                row.RegisterCallback<DetachFromPanelEvent>(_ => said.Add("detach"));
                row.RegisterCallback<BlurEvent>(_ => said.Add("blur"));
                row.RegisterCallback<TransitionCancelEvent>(_ => said.Add("cancel"));
                row.RegisterCallback<PointerCaptureOutEvent>(_ => said.Add("release"));
                row.style.transitionProperty = new List<StylePropertyName> { "opacity" };
                row.style.transitionDuration = new List<TimeValue> { new(60, TimeUnit.Second) };
                yield return null;
                row.style.opacity = name.Length % 2 == 0 ? 0.25f : 0.5f;
                row.Focus();
                row.CapturePointer(PointerId.mousePointerId);
                for (var i = 0; i < 3; i++) yield return null;
                var before = row.resolvedStyle.opacity;
                said.Clear();
                move(list, order, next);
                for (var i = 0; i < 3; i++) yield return null;
                TestContext.WriteLine($"SAID {shape} {name}: {string.Join(",", said)}"
                    + $" focus {row.panel.focusController.focusedElement == row} opacity {before:F3} {row.resolvedStyle.opacity:F3}"
                    + $" captured {row.HasPointerCapture(PointerId.mousePointerId)}");
                row.ReleasePointer(PointerId.mousePointerId);
                row.style.transitionProperty = StyleKeyword.Null;
                row.style.transitionDuration = StyleKeyword.Null;
                row.style.opacity = StyleKeyword.Null;
            }
        }
    }
}
