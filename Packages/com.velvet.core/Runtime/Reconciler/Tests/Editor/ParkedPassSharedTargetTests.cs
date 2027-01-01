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

        [Component(Compiler = false)]
        private static VNode Reader()
        {
            Hooks.Use<int>(_ => new VelvetTaskCompletionSource<int>().Task, 0);
            return V.Label();
        }

        private sealed class Root : IDisposable
        {
            private readonly VisualElement _host = new();
            private readonly Reconciler _reconciler = HostReconciler.Create();
            private readonly Dictionary<string, VisualElement> _elements = new();
            private VNode[] _committed = Array.Empty<VNode>();
            private VNode[] _next = Array.Empty<VNode>();
            private string _letters = "";

            internal Root(VisualElement panel) => panel.Add(_host);

            internal VisualElement FirstChild => _host[0];

            // The rows stand in the first child, which the first slice is through with, through a Portal onto target for
            // each part between slashes or as that child's own. "-" is no Portal.
            internal void Render(string letters, bool keyed, VisualElement? target)
            {
                _letters = keyed ? letters : "";
                VNode[] Rows(string part)
                    => part.Select(letter => (VNode)V.Label(name: letter.ToString(), key: keyed ? letter.ToString() : null)).ToArray();
                var children = letters == "-" ? Array.Empty<VNode>()
                    : target == null ? Rows(letters)
                    : letters.Split('/').Select(part => (VNode)V.Portal(target, children: Rows(part))).ToArray();
                _next = new VNode[]
                {
                    V.Div(key: "box", children: children),
                    V.Div(key: "1"), V.Div(key: "2"), V.Div(key: "3"),
                };
                Park();
            }

            internal void Finish()
            {
                while (_reconciler.HasPendingWork) _reconciler.ContinueReconcile(TinyBudgetMs);
                _committed = _next;
            }

            // The Portal stands in a Suspense, with a child that suspends for good where suspends is set.
            internal void RenderInSuspense(string letters, VisualElement target, bool suspends)
            {
                _letters = "";
                _next = new VNode[]
                {
                    V.Div(key: "box", children: new VNode[]
                    {
                        V.Suspense(fallback: V.Label(), children: new VNode?[]
                        {
                            V.Portal(target, children: letters.Select(letter => (VNode)V.Label(name: letter.ToString())).ToArray()),
                            suspends ? V.Component(Reader) : null,
                        }),
                    }),
                    V.Div(key: "1"), V.Div(key: "2"), V.Div(key: "3"),
                };
                Park();
            }

            private void Park()
            {
                _reconciler.Reconcile(_host, _committed, _next, TinyBudgetMs);
                if (!_reconciler.HasPendingWork) throw new InvalidOperationException("The render did not park.");
            }

            // Gives up a render that is parked, as one that follows it does.
            internal void Unmount()
            {
                _reconciler.Reconcile(_host, _committed, Array.Empty<VNode>());
                _committed = Array.Empty<VNode>();
                _letters = "";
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

        // "A=ab" starts a render of root A with those rows and parks it, giving up one parked before, "A%ab" one whose rows
        // have no keys, "A+ab" one with a Suspense around its Portal and "A?ab" one where that suspends, "A!" finishes it
        // and "A~" unmounts the root. "m@1" has other code put the child of that name at the index, or take it out for "m@-", and "a>" has it move that row into an element of its own. Gives the children after
        // all but the renders. The element is one of its own, or the one root A renders its rows in.
        internal static string Play(string script, bool ontoRootA, VisualElement panel)
        {
            panel.Clear();
            VisualElement? target = ontoRootA ? null : new VisualElement();
            if (target != null) panel.Add(target);
            using var a = new Root(panel);
            using var b = new Root(panel);
            var another = new VisualElement();
            var shown = new List<string>();
            foreach (var part in script.Split(' '))
            {
                var root = part[0] == 'A' ? a : b;
                if (part[1] is '=' or '%')
                {
                    root.Render(part.Substring(2).Replace("_", ""), part[1] == '=', ontoRootA && root == a ? null : target);
                    continue;
                }
                if (part[1] is '?' or '+')
                {
                    root.RenderInSuspense(part.Substring(2), target!, suspends: part[1] == '?');
                    continue;
                }
                var recreated = "";
                if (part[1] == '!')
                {
                    root.Finish();
                    target ??= a.FirstChild;
                    recreated = root.Recreated(target);
                }
                else if (part[1] == '~') root.Unmount();
                else if (part[1] == '>') another.Add(target.Children().First(row => row.name == part.Substring(0, 1)));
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
        [TestCase("B=pq B! B=pqr A=ab A! B!", false, "pq,pqab,pqabr")]
        [TestCase("B=pq B! B=qp A=ab A! B!", false, "pq,pqab,qabp")]
        [TestCase("B=pq B! B=xpq A=ab A! B!", false, "pq,pqab,xpqab")]
        [TestCase("B=pq B! B=q A=ab A! B!", false, "pq,pqab,qab")]
        [TestCase("B=pq B! B=pqr m@1 A=ab A! m@- B!", false, "pq,pmq,pmqab,pqab,pqabr")]
        [TestCase("A=ab A! B=pq B! A=abc B~ A!", false, "ab,abpq,ab,abc")]
        [TestCase("A=ab A! B=pq B! A=abc B=pqr A~ B!", false, "ab,abpq,pq,pqr")]
        [TestCase("A=ab A! B=p/q B! A=abc B=pr/qs A! B!", false, "ab,abpq,abpqc,abpqcrs")]
        [TestCase("A=ab A! B=p/q B! A=ba B=- B! A!", false, "ab,abpq,ab,ba")]
        [TestCase("A=ab/c A! B=p B! B=pq A=abd/c A! B!", false, "abc,abcp,abcpd,abcpdq")]
        [TestCase("A%ab A! B=pq B! A%cab B=pqr A! B!", false, "ab,abpq,capqb,capqbr")]
        [TestCase("A%abc A! B%pq B! B%q A%ab m@1 B! A!", false, "abc,abcpq,ambcpq,ambcq,ambq")]
        [TestCase("A=abc A! B=pq B! B=pqr A=acb b> A! B!", false, "abc,abcpq,acpq,acpqb,acpqbr")]
        [TestCase("A=ab A! B=pq B! A=abc B~ A!", true, "ab,abpq,ab,abc")]
        [TestCase("A=ab A! B=p/q B! A=ba B=- B! A!", true, "ab,abpq,ab,ba")]
        [TestCase("A%ab A! B=pq B! A%cab B=pqr A! B!", true, "ab,abpq,capqb,capqbr")]
        [TestCase("A=pq A! A=pqr m@0 B?x B! A! A=q A!", true, "pq,mpq,mpq,mpqr,mq")]
        [TestCase("A%pq A! A%pqr m@0 B?x B! A! A%q A!", true, "pq,mpq,mpq,mpqr,mq")]
        [TestCase("A=pq A! B+x B! A=pqr m@0 B?xy B! A! A=q A!", false, "pq,pqx,mpqx,mpqx,mpqxr,mqx")]
        [TestCase("A=pq A! B+x B! A=pqr m@0 B?xy B! A! A=q A!", true, "pq,pqx,mpqx,mpqx,mpqxr,mqx")]
        [TestCase("A=ab A! B=p B! A=abc a@9 B=pq B~ A!", false, "ab,abp,bpa,ba,bac")]
        [TestCase("A=ab A! B=p B! A=abc a@9 B=pq B~ A!", true, "ab,abp,bpa,ba,bac")]
        [TestCase("B=pq B! B=pqr A=ab A! B=pq B!", false, "pq,pqab,pqab")]
        [TestCase("B=pq B! B=pqr A=ab/c A! B!", false, "pq,pqabc,pqabcr")]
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
