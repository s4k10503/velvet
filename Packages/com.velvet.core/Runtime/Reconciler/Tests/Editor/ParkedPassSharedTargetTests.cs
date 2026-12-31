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
    /// Pins the children of an element two roots have a Portal onto, where a time-sliced render of each is parked at once and
    /// other code changes the element meanwhile. The orders are what React 19.2.3 gives for the same commits.
    /// </summary>
    [TestFixture]
    internal sealed class ParkedPassSharedTargetTests : PanelTestBase
    {
        private const double TinyBudgetMs = 1e-6;

        private sealed class Root : IDisposable
        {
            private readonly VisualElement _host = new();
            private readonly Reconciler _reconciler = new();
            private readonly Dictionary<string, VisualElement> _elements = new();
            private VNode[] _committed = Array.Empty<VNode>();
            private VNode[] _next = Array.Empty<VNode>();
            private string _letters = "";

            internal Root(VisualElement panel) => panel.Add(_host);

            internal VisualElement FirstChild => _host[0];

            // The rows stand in the first child, which the first slice is through with, through a Portal onto target or as
            // that child's own.
            internal void Render(string letters, VisualElement? target)
            {
                _letters = letters;
                var rows = letters.Select(letter => (VNode)V.Label(name: letter.ToString(), key: letter.ToString())).ToArray();
                _next = new VNode[]
                {
                    V.Div(key: "box", children: target == null ? rows : new VNode[] { V.Portal(target, children: rows) }),
                    V.Div(key: "1"), V.Div(key: "2"), V.Div(key: "3"),
                };
                _reconciler.Reconcile(_host, _committed, _next, TinyBudgetMs);
                if (!_reconciler.HasPendingWork) throw new InvalidOperationException("The render did not park.");
            }

            internal void Finish()
            {
                while (_reconciler.HasPendingWork) _reconciler.ContinueReconcile(TinyBudgetMs);
                _committed = _next;
            }

            // The rows that stay rendered and are not the elements they were.
            internal string Recreated(VisualElement target)
            {
                var recreated = "";
                foreach (var row in target.Children().Where(row => _letters.Contains(row.name)))
                {
                    if (_elements.TryGetValue(row.name, out var before) && !ReferenceEquals(before, row)) recreated += row.name;
                    _elements[row.name] = row;
                }
                foreach (var gone in _elements.Keys.Where(name => !_letters.Contains(name)).ToArray()) _elements.Remove(gone);
                return recreated;
            }

            public void Dispose() => _reconciler.Dispose();
        }

        private static string Shown(VisualElement target) => string.Concat(target.Children().Select(child => child.name));

        // "A=ab" starts a render of root A with those rows and parks it, giving up one parked before, "A!" finishes it, and
        // "m@1" has other code put the child of that name at the index, or take it out for "m@-". Gives the children after
        // each of the last two kinds. The element is one of its own, or the one root A renders its rows in.
        internal static string Play(string script, bool ontoRootA, VisualElement panel)
        {
            panel.Clear();
            VisualElement? target = ontoRootA ? null : new VisualElement();
            if (target != null) panel.Add(target);
            using var a = new Root(panel);
            using var b = new Root(panel);
            var shown = new List<string>();
            foreach (var part in script.Split(' '))
            {
                var root = part[0] == 'A' ? a : b;
                if (part[1] == '=')
                {
                    root.Render(part.Substring(2).Replace("_", ""), ontoRootA && root == a ? null : target);
                    continue;
                }
                var recreated = "";
                if (part[1] == '!')
                {
                    root.Finish();
                    target ??= a.FirstChild;
                    recreated = root.Recreated(target);
                }
                else Change(target!, part.Substring(0, 1), part[2] == '-' ? -1 : part[2] - '0');
                shown.Add((target!.childCount == 0 ? "_" : Shown(target)) + (recreated == "" ? "" : " made again: " + recreated));
            }
            return string.Join(",", shown);
        }

        private static void Change(VisualElement target, string name, int index)
        {
            var child = target.Children().FirstOrDefault(at => at.name == name) ?? new VisualElement { name = name };
            child.RemoveFromHierarchy();
            if (index >= 0) target.Insert(Math.Min(index, target.childCount), child);
        }

        [TestCase("A=ab A! B=pq B! A=abc B=pqr m@1 A! B!", false, "ab,abpq,ambpq,ambpqc,ambpqcr")]
        [TestCase("A=ab A! B=pq B! A=abc B=pqr B=pqs A! B!", false, "ab,abpq,abpqc,abpqcs")]
        [TestCase("A=ab A! B=pq B! A=xab B=pqr A=ab A! B!", false, "ab,abpq,abpq,abpqr")]
        [TestCase("A=abc A! B=pqr B! A=ac B=pr m@0 B! A!", false, "abc,abcpqr,mabcpqr,mabcpr,macpr")]
        [TestCase("A=ab A! B=pq B! A=abc B=pqr m@1 n@3 A! B!", false, "ab,abpq,ambpq,ambnpq,ambnpqc,ambnpqcr")]
        [TestCase("A=ab A! B=pq B! B=pqr A=abc m@0 A=ba A! B!", false, "ab,abpq,mabpq,mbpqa,mbpqar")]
        [TestCase("A=ab A! B=pq B! A=abc B=pqr A! B! B=q B! B=_ B!", false, "ab,abpq,abpqc,abpqcr,abqc,abc")]
        [TestCase("A=ab A! B=pq B! A=a B=p A=ab A! B! A=a A!", false, "ab,abpq,abpq,abp,ap")]
        [TestCase("A=bc A! B=pt B! m@0 B=ps m@9 A=abc B=prt A! B!", false, "bc,bcpt,mbcpt,bcptm,abcptm,abcprtm")]
        [TestCase("A=abe A! B=rs B! m@1 A=ace m@5 B=r B=s A! B!", false, "abe,abers,ambers,abersm,acersm,acesm")]
        [TestCase("A=dc A! B=qsrt B! B=tqs m@2 n@6 m@1 B! m@5 B=qrs B!", false, "dc,dcqsrt,dcmqsrt,dcmqsrnt,dmcqsrnt,dmcntqs,dcntqms,dcnqmrs")]
        [TestCase("A=ab A! B=pq B! A=abc B=pqr m@1 A! B!", true, "ab,abpq,ambpq,ambpqc,ambpqcr")]
        [TestCase("A=ab A! B=pq B! A=abc B=pqr B=pqs A! B!", true, "ab,abpq,abpqc,abpqcs")]
        [TestCase("A=ab A! B=pq B! A=xab B=pqr A=ab A! B!", true, "ab,abpq,abpq,abpqr")]
        [TestCase("A=abc A! B=pqr B! A=ac B=pr m@0 B! A!", true, "abc,abcpqr,mabcpqr,mabcpr,macpr")]
        [TestCase("A=ab A! B=pq B! A=abc B=pqr m@1 n@3 A! B!", true, "ab,abpq,ambpq,ambnpq,ambnpqc,ambnpqcr")]
        [TestCase("A=ab A! B=pq B! B=pqr A=abc m@0 A=ba A! B!", true, "ab,abpq,mabpq,mbpqa,mbpqar")]
        [TestCase("A=ab A! B=pq B! A=abc B=pqr A! B! B=q B! B=_ B!", true, "ab,abpq,abpqc,abpqcr,abqc,abc")]
        [TestCase("A=ab A! B=pq B! A=a B=p A=ab A! B! A=a A!", true, "ab,abpq,abpq,abp,ap")]
        [TestCase("A=bc A! B=pt B! m@0 B=ps m@9 A=abc B=prt A! B!", true, "bc,bcpt,mbcpt,bcptm,abcptm,abcprtm")]
        [TestCase("A=abe A! B=rs B! m@1 A=ace m@5 B=r B=s A! B!", true, "abe,abers,ambers,abersm,acersm,acesm")]
        [TestCase("A=dc A! B=qsrt B! B=tqs m@2 n@6 m@1 B! m@5 B=qrs B!", true, "dc,dcqsrt,dcmqsrt,dcmqsrnt,dmcqsrnt,dmcntqs,dcntqms,dcnqmrs")]
        public void Given_TwoRootsParkedOnOneTarget_When_BothFinish_Then_TheTargetShowsWhatReactDoes(
            string script, bool ontoRootA, string expected)
        {
            // Act
            var shown = Play(script, ontoRootA, _window.rootVisualElement);

            // Assert
            Assert.That(shown, Is.EqualTo(expected));
        }
    }
}
