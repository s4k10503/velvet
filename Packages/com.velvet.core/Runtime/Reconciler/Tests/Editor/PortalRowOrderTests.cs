#nullable enable
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the order rows stand in where Portals share an element, with each other or with the rows written in it.
    /// Each expectation is what React 19.2.3 gives for the same renders.
    /// </summary>
    internal sealed class PortalRowOrderTests
    {
        // Where the Portals of a case go: the element the trees are rendered in, or one that holds nothing else.
        internal enum Target { TheContainer, AnotherElement }

        private static StateUpdater<string> s_setTree;
        private static StateUpdater<int> s_setAbove;
        private static string s_treeSetInRender = "";
        private static VisualElement? s_target;

        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_target = null;
        }

        // "r1" is an element, "p1" a Portal, "f1" a Fragment, "c1" a component and "s1" a Suspense, each keyed by that name
        // and with its children in brackets. "x1" is a component that suspends for good,
        // and "z1" one whose render sets the tree to s_treeSetInRender.
        private static VNode[] Parse(string tree, ref int at)
        {
            var nodes = new List<VNode>();
            while (at < tree.Length && tree[at] != ']')
            {
                if (tree[at] == ' ')
                {
                    at++;
                    continue;
                }
                var start = at;
                while (at < tree.Length && tree[at] is not (' ' or '[' or ']')) at++;
                var key = tree.Substring(start, at - start);
                var children = System.Array.Empty<VNode>();
                if (at < tree.Length && tree[at] == '[')
                {
                    at++;
                    children = Parse(tree, ref at);
                    at++;
                }
                nodes.Add(key[0] switch
                {
                    'r' => V.Div(name: key, key: key, children: children),
                    'p' => V.Portal(s_target!, key: key, children: children),
                    'f' => V.Fragment(key: key, children: children),
                    's' => V.Suspense(fallback: V.Fragment(children: System.Array.Empty<VNode>()), children: children, key: key),
                    'x' => V.Component(Suspends, key: key),
                    'z' => V.Component(SetsTheTree, key: key),
                    _ => V.Component(RendersItsChildren, children, key: key),
                });
            }
            return nodes.ToArray();
        }

        [Component]
        private static VNode RendersItsChildren(VNode[] children) => V.Fragment(children: children);

        [Component]
        private static VNode Suspends()
        {
            Hooks.Use<int>(static _ => new VelvetTaskCompletionSource<int>().Task, 0);
            return V.Div();
        }

        [Component]
        private static VNode SetsTheTree()
        {
            s_setTree.Invoke(s_treeSetInRender);
            return V.Fragment(children: System.Array.Empty<VNode>());
        }

        [Component]
        private static VNode AboveTheContainer()
        {
            var (_, setAbove) = Hooks.UseState(0);
            s_setAbove = setAbove;
            return V.Component(TheContainer);
        }

        [Component]
        private static VNode TheContainer()
        {
            var (tree, setTree) = Hooks.UseState("");
            s_setTree = setTree;
            var at = 0;
            return V.Div(name: "container", children: Parse(tree, ref at));
        }

        private void Render(MountedTree mounted, string tree)
        {
            s_setTree.Invoke(tree);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
        }

        private void PortalsGoTo(Target target)
            => s_target = target == Target.TheContainer ? _root.Q<VisualElement>("container") : new VisualElement();

        private static string RowsShown()
            => string.Join(" ", s_target!.Children().Select(static row => row.name).Where(static name => !string.IsNullOrEmpty(name)));

        [TestCase(Target.TheContainer, "f0[r1 p2[r3] r4]", "r3 r1 r4")]
        [TestCase(Target.TheContainer, "c0[r1 p2[r3] r4]", "r3 r1 r4")]
        [TestCase(Target.TheContainer, "f0[r1] | f0[r1 p2[r3] r4]", "r1 r3 r4")]
        [TestCase(Target.TheContainer, "f0[r1 p2[r3] r4] r5 | r5 f0[r1 p2[r3 r6] r4]", "r3 r5 r6 r1 r4")]
        [TestCase(Target.TheContainer, "p1 | p2[r3] r4 p1", "r3 r4")]
        [TestCase(Target.TheContainer, "p1[r2] r3[r4] | r5[p6] p1[r2 r7]", "r2 r5 r7")]
        [TestCase(Target.TheContainer, "r0[p1[r2]]", "r2 r0")]
        [TestCase(Target.TheContainer, "r0 r4 p5[r6] | r4 r0 r1 p5[r6]", "r4 r6 r0 r1")]
        [TestCase(Target.TheContainer, "p0 p5 | r4 p5 p0[p1[p2]] | p0 r4 p5[r6]", "r4 r6")]
        [TestCase(Target.AnotherElement, "p1[r2] p3[r4] | p3[r4 r5] p1[r2 r6]", "r2 r4 r5 r6")]
        [TestCase(Target.AnotherElement, "p1[r2 p3[r4]] | p1[r2 r5 p3[r4 r6]]", "r2 r4 r5 r6")]
        [TestCase(Target.AnotherElement, "p0[p1[r2] r3]", "r2 r3")]
        [TestCase(Target.AnotherElement, "r0 | r0 p1[f2[r3 p4[r5] r6]]", "r5 r3 r6")]
        [TestCase(Target.TheContainer, "f0 c2 | c2 f0[r3 p4[r5]]", "r5 r3")]
        [TestCase(Target.TheContainer, "c0 f2 | f2 c0[r3 p4[r5]]", "r5 r3")]
        [TestCase(Target.TheContainer, "f0[f1 f2] | f0[f2 f1[r3 p4[r5]]]", "r5 r3")]
        [TestCase(Target.TheContainer,
            "r0 s1[p2[r3]] p4[r5] p6 | r0 s1[p2[r3 r7]] p4[r5] p6 | r0 s1[p2[r7 r3] x8] p4[r5] p6[r9] | r0 s1[p2[r7 r3] x8] p4[r8 r5] p6[r9]",
            "r0 r3 r8 r5 r7 r9")]
        [TestCase(Target.TheContainer,
            "r0 s1[s2[p3[r4]]] p5[r6] p7 | r0 s1[s2[p3[r4 r8]]] p5[r6] p7 | r0 s1[s2[p3[r8 r4]] x9] p5[r6] p7[r10] | r0 s1[s2[p3[r8 r4]] x9] p5[r11 r6] p7[r10]",
            "r0 r4 r11 r6 r8 r10")]
        public void Given_PortalsThatShareAnElement_When_EachTreeIsRendered_Then_TheRowsStandWhereReactPutsThem(
            Target target, string trees, string expected)
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(TheContainer));
            PortalsGoTo(target);

            // Act
            foreach (var tree in trees.Split('|')) Render(mounted, tree);

            // Assert
            Assert.That(RowsShown(), Is.EqualTo(expected));
        }

        // GREEN_ON_BASE(characterization): the base writes every row React moves, so a row that comes later finds them placed.
        // Dropping either half of HostCommitQueue.DepartFromReact reddens one.
        [TestCase("r1 r2 r3 | r3 p9[r5] r1 r2", "r3 r5 r1 r2")]
        [TestCase("p9 r1 r2 r3 | p9[r5] r3 r1 r2", "r3 r5 r1 r2")]
        public void Given_RowsWithNoPortalsAmongThem_When_ARenderTurnsThemRoundAndAPortalBringsOne_Then_TheyStandWhereReactPutsThem(
            string trees, string expected)
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(TheContainer));
            PortalsGoTo(Target.TheContainer);

            // Act
            foreach (var tree in trees.Split('|')) Render(mounted, tree);

            // Assert
            Assert.That(RowsShown(), Is.EqualTo(expected));
        }

        // GREEN_ON_BASE(characterization): the base holds the order already.
        [TestCase("r0 p9[r1 r2 r3] z8", "r0 p5[r6] p9[r3 r1 r2]", "r0 r3 r6 r1 r2")]
        [TestCase("r0 p9[r1 r2 r3] z8", "r0 p9[r3 r1 r2] p5[r6]", "r0 r3 r1 r2 r6")]
        public void Given_APortalMounted_When_TheSameFlushTurnsItsRowsRoundAndMountsAnotherPortal_Then_TheRowsStandWhereReactPutsThem(
            string tree, string again, string expected)
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(TheContainer));
            PortalsGoTo(Target.TheContainer);
            s_treeSetInRender = again;

            // Act
            s_setTree.Invoke(tree);
            mounted.DrainForTest();

            // Assert
            Assert.That(RowsShown(), Is.EqualTo(expected));
        }

        [TestCase("s0[p5[f1[r1 r4 p2[r3]] f6]]", "s0[p5[f6 f1[r1 r4 p2[r3]]] z8 x9]", "s0[p5[f1[r4 r1 p2[r3 r10]] f6]]")]
        [TestCase("s0[s7[p5[f1[r1 r4 p2[r3]] f6]]]", "s0[s7[p5[f6 f1[r1 r4 p2[r3]]]] z8 x9]", "s0[s7[p5[f1[r4 r1 p2[r3 r10]] f6]]]")]
        public void Given_ASuspenseGivenUpAfterMovingAPortalsFragment_When_TheSameFlushRendersItAgainInItsOldPlace_Then_TheRowsStandWhereReactPutsThem(
            string tree, string givenUp, string again)
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(AboveTheContainer));
            PortalsGoTo(Target.TheContainer);
            Render(mounted, tree);
            s_treeSetInRender = again;

            // Act
            s_setAbove.Invoke(1);
            s_setTree.Invoke(givenUp);
            mounted.DrainForTest();

            // Assert
            Assert.That(RowsShown(), Is.EqualTo("r3 r4 r1 r10"));
        }
    }
}
