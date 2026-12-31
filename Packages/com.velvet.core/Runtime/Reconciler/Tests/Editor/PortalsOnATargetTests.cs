#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies which Portals a target answers for as Portals leave it: the ones still on it, in the order they were
    /// mounted, and none of another target's.
    /// </summary>
    [TestFixture]
    internal sealed class PortalsOnATargetTests
    {
        private static VisualElement s_target = null!;
        private static VisualElement s_other = null!;
        private static StateUpdater<string> s_setPortals;

        [Component(Compiler = false)]
        private static VNode Host()
        {
            var (portals, setPortals) = Hooks.UseState("abxc");
            s_setPortals = setPortals;
            var children = new List<VNode>();
            foreach (var portal in portals)
            {
                children.Add(V.Portal(portal == 'x' ? s_other : s_target, key: portal.ToString(),
                    children: new VNode[] { V.Label(name: portal.ToString()) }));
            }
            return V.Div(children: children.ToArray());
        }

        [TestCase("bxc", "bc", TestName = "Given_ThreePortalsOnATarget_When_TheFirstIsRemoved_Then_TheTargetAnswersForTheOtherTwo")]
        [TestCase("axc", "ac", TestName = "Given_ThreePortalsOnATarget_When_TheOneBetweenIsRemoved_Then_TheTargetAnswersForTheOtherTwo")]
        [TestCase("abx", "ab", TestName = "Given_ThreePortalsOnATarget_When_TheLastIsRemoved_Then_TheTargetAnswersForTheOtherTwo")]
        [TestCase("x", "", TestName = "Given_ThreePortalsOnATarget_When_AllAreRemoved_Then_TheTargetAnswersForNone")]
        [TestCase("abxd", "abd", TestName = "Given_ThreePortalsOnATarget_When_OneMountsAsTheLastGoes_Then_TheTargetAnswersForItToo")]
        public void PortalsLeavingATarget(string left, string expected)
        {
            // Arrange
            s_target = new VisualElement();
            s_other = new VisualElement();
            using var mounted = V.Mount(new VisualElement(), V.Component(Host));
            mounted.DrainForTest();

            // Act
            s_setPortals.Invoke(left);
            mounted.DrainForTest();

            // Assert
            var on = "";
            for (var portal = mounted.Root.Reconciler!.Context.PortalState.FirstOn(s_target); portal != null; portal = portal.NextOnTarget)
            {
                on += portal.Rows[0].name;
            }
            Assert.That(on, Is.EqualTo(expected));
        }
    }
}
