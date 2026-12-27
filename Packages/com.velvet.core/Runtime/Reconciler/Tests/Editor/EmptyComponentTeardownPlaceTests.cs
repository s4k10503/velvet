using System;
using System.Text;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies where in a removal a component holding no row is taken down when the row at its slot is a Portal's: with
    /// that Portal's rows where it is one of the Portal's children, and at the end of its own container, ahead of what
    /// follows the container in the tree, where it is not.
    /// </summary>
    [TestFixture]
    internal sealed class EmptyComponentTeardownPlaceTests
    {
        private static StateUpdater<int> s_setStep;
        private static VisualElement s_target;
        private static StringBuilder s_log;

        [SetUp]
        public void SetUp()
        {
            FiberStrictMode.Enabled = false;
            s_setStep = default;
            s_target = null;
            s_log = new StringBuilder();
        }

        [Component(Compiler = false)]
        private static VNode Empty(string name)
        {
            Hooks.UseLayoutEffect(() => () => s_log.Append(name + " "), Array.Empty<object>());
            return null;
        }

        [Component(Compiler = false)]
        private static VNode PortalOfAnEmptyComponentAndARow()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            return V.Div(children: new VNode[]
            {
                step == 0
                    ? V.Portal(s_target, children: new VNode[]
                    {
                        V.Component(Empty, "empty", key: "e"),
                        V.Label(refCallback: _ => () => s_log.Append("row ")),
                    }, key: "p")
                    : null,
            });
        }

        // The Portal mounts into the target in the update after it: a Label row first, a Button in its place from step 3 on.
        [Component(Compiler = false)]
        private static VNode TargetBesideItsPortal()
        {
            var (step, setStep) = Hooks.UseState(0);
            s_setStep = setStep;
            if (step == 4) return V.Div(key: "none");
            return V.Div(key: "all", children: new VNode[]
            {
                V.Div(key: "target", refCallback: element =>
                {
                    s_target = element;
                    return null;
                }, children: new VNode[]
                {
                    step < 2 ? V.Component(Empty, "first", key: "first") : null,
                    V.Component(Empty, "second", key: "second"),
                }),
                V.Component(Empty, "after", key: "after"),
                step is 1 or 2 ? V.Portal(s_target, children: new VNode[] { V.Label() }, key: "label") : null,
                step == 3 ? V.Portal(s_target, children: new VNode[] { V.Button() }, key: "button") : null,
            });
        }

        private static void Step(MountedTree mounted, int step)
        {
            s_setStep.Invoke(step);
            mounted.DrainForTest();
        }

        // GREEN_ON_BASE(characterization): the base asks every Portal whether the row is another's, and this pins that
        // reading the component's own Portal first gives the same place.
        [Test]
        public void Given_AnEmptyComponentAheadOfItsPortalsRow_When_ThePortalIsRemoved_Then_ItIsTakenDownBeforeTheRow()
        {
            // Arrange
            s_target = new VisualElement();
            using var mounted = V.Mount(new VisualElement(), V.Component(PortalOfAnEmptyComponentAndARow, key: "host"));
            mounted.DrainForTest();

            // Act
            Step(mounted, 1);

            // Assert
            Assert.That(s_log.ToString(), Is.EqualTo("empty row "));
        }

        // GREEN_ON_BASE(characterization): the base reads the Portals for each component, and this pins that the rows one
        // removal reads them for are not what the next answers from, the Portals on the target having changed between them.
        [Test]
        public void Given_ATargetWhosePortalChangedSinceAComponentLeftIt_When_TheTargetIsRemoved_Then_ItsEmptyComponentIsTakenDownBeforeWhatFollowsIt()
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(), V.Component(TargetBesideItsPortal, key: "host"));
            mounted.DrainForTest();
            for (var step = 1; step <= 3; step++) Step(mounted, step);

            // Act
            Step(mounted, 4);

            // Assert
            Assert.That(s_log.ToString(), Is.EqualTo("first second after "));
        }
    }
}
