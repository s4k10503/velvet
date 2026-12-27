using System;
using System.Text;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies where in a Portal's removal a component holding no row is taken down when it is one of the Portal's
    /// children: ahead of the Portal's row at its slot.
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
    }
}
