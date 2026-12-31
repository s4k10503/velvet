#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies which Portals a target answers for as Portals leave it: the ones still on it, in the order they were
    /// mounted, and none of another target's. A row that a Portal nested in others brings to the target
    /// they all share is shown.
    /// </summary>
    [TestFixture]
    internal sealed class PortalsOnATargetTests
    {
        private static VisualElement s_target = null!;
        private static VisualElement s_other = null!;
        private static StateUpdater<string> s_setPortals;
        private static StateUpdater<int> s_setStep;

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

        [Component(Compiler = false)]
        private static VNode NestsPortalsInTheirTarget()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Div(name: "target", children: step switch
            {
                0 => new VNode[0],
                1 => new[] { Portal("outer") },
                2 => new[] { V.Label(key: "own", name: "own"), Portal("outer", Portal("inner", Portal("holder", Portal("empty")))) },
                _ => new[]
                {
                    V.Label(key: "own", name: "own"),
                    Portal("outer", Portal("inner", Portal("added", V.Label(name: "row")), Portal("holder", Portal("empty")))),
                },
            });
        }

        private static VNode Portal(string key, params VNode[] children) => V.Portal(s_target, key: key, children: children);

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
            for (var portal = mounted.Root.Reconciler!.Context.PortalState.FirstOn(s_target.AsInstance()); portal != null; portal = portal.NextOnTarget)
            {
                on += portal.Rows[0].Element().name;
            }
            Assert.That(on, Is.EqualTo(expected));
        }

        [Test]
        public void Given_PortalsNestedInTheirTarget_When_AnUpdateAddsOneAheadOfAnotherThatHoldsAPortal_Then_ItsRowIsShown()
        {
            // Arrange
            var root = new VisualElement();
            using var mounted = V.Mount(root, V.Component(NestsPortalsInTheirTarget));
            s_target = root.Q<VisualElement>("target");
            ShowStep(mounted, 1);
            ShowStep(mounted, 2);

            // Act
            ShowStep(mounted, 3);

            // Assert
            Assert.That(string.Join(" ", s_target.Query<Label>().ToList().ConvertAll(static row => row.name)), Is.EqualTo("own row"));
        }

        private static void ShowStep(MountedTree mounted, int step)
        {
            s_setStep.Invoke(step);
            mounted.FlushStateForTest();
            mounted.FlushEffectsForTest();
        }
    }
}
