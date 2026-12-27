using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies where the components of the Portals left on a target write once one update has removed others of its
    /// Portals: at their own rows, whichever of the Portals went and whether a component held a row or none.
    /// </summary>
    [TestFixture]
    internal sealed class PortalBatchRemovalSlotTests
    {
        // The rows each Portal's component mounts with.
        private static readonly int[] Sizes = { 2, 0, 1, 3, 0, 1 };

        private static readonly StateUpdater<int>[] s_grow = new StateUpdater<int>[Sizes.Length];
        private static StateUpdater<int> s_setRemoved;
        private static StateUpdater<bool> s_setReversed;
        private static VisualElement s_target;

        [SetUp]
        public void SetUp()
        {
            FiberStrictMode.Enabled = false;
            s_setRemoved = default;
            s_setReversed = default;
        }

        [Component(Compiler = false)]
        private static VNode Rows(int portal)
        {
            var (grown, grow) = Hooks.UseState(0);
            s_grow[portal] = grow;
            return V.Fragment(children: RowNames(portal, grown).Select(name => (VNode)V.Div(name: name, key: name)).ToArray());
        }

        // removed is a bit for each Portal.
        [Component(Compiler = false)]
        private static VNode Host()
        {
            var (removed, setRemoved) = Hooks.UseState(0);
            var (reversed, setReversed) = Hooks.UseState(false);
            s_setRemoved = setRemoved;
            s_setReversed = setReversed;
            var portals = Enumerable.Range(0, Sizes.Length);
            return V.Div(children: (reversed ? portals.Reverse() : portals)
                .Select(i => (removed & (1 << i)) != 0
                    ? null
                    : (VNode)V.Portal(s_target, children: new VNode[] { V.Component(Rows, i, key: "rows") }, key: "p" + i))
                .ToArray());
        }

        private static IEnumerable<string> RowNames(int portal, int grown)
            => Enumerable.Range(0, Sizes[portal] + grown).Select(row => portal + "." + row);

        // The target's rows once the Portals of removed are gone and the component of each Portal left has grown by one.
        // Portals reversed ahead of the removal stand in the tree the other way round from their rows on the target.
        private static string RowsLeftAfter(int removed, bool reversedFirst, bool oneAtATime)
        {
            s_target = new VisualElement();
            using var mounted = V.Mount(new VisualElement(), V.Component(Host, key: "host"));
            mounted.DrainForTest();
            if (reversedFirst)
            {
                s_setReversed.Invoke(true);
                mounted.DrainForTest();
            }
            for (var portal = 0; oneAtATime && portal < Sizes.Length; portal++)
            {
                s_setRemoved.Invoke(removed & ((1 << portal) - 1));
                mounted.DrainForTest();
            }
            s_setRemoved.Invoke(removed);
            mounted.DrainForTest();
            foreach (var portal in Left(removed))
            {
                s_grow[portal].Invoke(1);
                mounted.DrainForTest();
            }
            return string.Join(" ", s_target.Children().Select(row => row.name));
        }

        private static IEnumerable<int> Left(int removed)
            => Enumerable.Range(0, Sizes.Length).Where(portal => (removed & (1 << portal)) == 0);

        // Each set of Portals whose removal leaves other rows than the ones the components left hold.
        private static string WrongSets(bool reversedFirst, bool oneAtATime)
        {
            var wrong = Enumerable.Range(1, (1 << Sizes.Length) - 1)
                .Select(removed => (Removed: removed, Rows: RowsLeftAfter(removed, reversedFirst, oneAtATime),
                    Expected: string.Join(" ", Left(removed).SelectMany(portal => RowNames(portal, 1)))))
                .Where(read => read.Rows != read.Expected)
                .Select(read => $"without {System.Convert.ToString(read.Removed, 2)}: {read.Rows} for {read.Expected}");
            return string.Join("\n", wrong);
        }

        // GREEN_ON_BASE(characterization): the base moves the components left on the target once for each Portal removed,
        // and this pins that moving them once for the whole update leaves them at the same rows.
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void Given_PortalsSharingATarget_When_AnySetOfThemIsRemoved_Then_TheComponentsLeftGrowAtTheirOwnRows(
            bool reversedFirst, bool oneAtATime)
        {
            // Arrange
            const string none = "";

            // Act
            var wrong = WrongSets(reversedFirst, oneAtATime);

            // Assert
            Assert.That(wrong, Is.EqualTo(none));
        }
    }
}
