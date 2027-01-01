using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that placing rows ahead of Portals written in the container they target makes a number of contentContainer
    /// calls proportional to the rows and the Portals, not to one times the other.
    /// </summary>
    [TestFixture]
    internal sealed class PortalPlaceholderReadScalingTests
    {
        private sealed class CountingBox : VisualElement
        {
            public int Reads;

            public override VisualElement contentContainer
            {
                get
                {
                    Reads++;
                    return this;
                }
            }
        }

        private static int s_count;
        private static bool s_turnsRound;
        private static StateUpdater<bool> s_setUpdated;

        private static VNode[] Portals()
            => Enumerable.Range(0, s_count)
                .Select(i => V.Portal("box", key: "p" + i, children: new VNode[] { i == 0 ? V.Label() : null }))
                .ToArray<VNode>();

        [Component(Compiler = false)]
        private static VNode PortalsIntoTheirOwnContainer()
        {
            var (updated, setUpdated) = Hooks.UseState(false);
            s_setUpdated = setUpdated;
            var children = new List<VNode>();
            if (updated && !s_turnsRound)
            {
                for (var i = 0; i < s_count; i++) children.Add(V.Label(key: "r" + i));
            }
            children.AddRange(updated && s_turnsRound ? Portals().Reverse() : Portals());
            return V.Custom<CountingBox>(name: "box", children: children.ToArray(), refCallback: static element =>
            {
                FiberPortalRegistry.Register("box", element);
                return static () => FiberPortalRegistry.Unregister("box");
            });
        }

        private static int BoxReadsOfTheUpdateWith(int count, bool turnsRound)
        {
            s_count = count;
            s_turnsRound = turnsRound;
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(PortalsIntoTheirOwnContainer));
            mounted.FlushStateForTest();
            var box = root.Q<CountingBox>("box");
            box.Reads = 0;
            s_setUpdated.Invoke(true);
            mounted.FlushStateForTest();
            return box.Reads;
        }

        // GREEN_ON_BASE(characterization): the base already reads the container this often. PortalRowOrder.Settle
        // going over a target once for each row placed reddens it, and so does a CountingBox that counts no read.
        [TestCase(false)]
        [TestCase(true)]
        public void Given_PortalsInTheContainerTheyTarget_When_AsManyRowsArePutAheadOfThemOrTheyTurnRound_Then_TwiceAsManyReadItLessThanTwoAndAHalfTimesAsMuch(
            bool turnsRound)
        {
            // Arrange
            var readsAtN = BoxReadsOfTheUpdateWith(100, turnsRound);

            // Act
            var readsAt2N = BoxReadsOfTheUpdateWith(200, turnsRound);

            // Assert — a pass that read nothing leaves no ratio.
            Assert.That(readsAtN > 0 ? (double)readsAt2N / readsAtN : double.PositiveInfinity, Is.LessThan(2.5));
        }
    }
}
