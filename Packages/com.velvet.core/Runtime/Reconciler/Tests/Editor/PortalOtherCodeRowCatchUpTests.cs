using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the rows of Portals on a target that other code has put a row on: a row a Portal gains afterwards stands
    /// in its place, after two components have rendered again or after a Portal patch, and a time-sliced render parked
    /// across the write resumes onto its own rows.
    /// </summary>
    [TestFixture]
    internal sealed class PortalOtherCodeRowCatchUpTests
    {
        private static VisualElement s_target;
        private static ComponentFiber s_sliced;
        private static string s_version;
        private static StateUpdater<bool> s_setFirstGrown;
        private static StateUpdater<bool> s_setSecondGrown;
        private static StateUpdater<bool> s_setEmptyFilled;
        private static StateUpdater<bool> s_setHostGrown;

        [SetUp]
        public void SetUp()
        {
            s_target = new VisualElement();
            s_sliced = null;
            s_version = "v0";
            FiberStrictMode.Enabled = false;
        }

        private static VNode Row(string name) => V.Div(name: name, key: name);

        private static string Names() => string.Join(" ", s_target.Children().Select(row => row.name));

        [Component]
        private static VNode First()
        {
            var (grown, setGrown) = Hooks.UseState(false);
            s_setFirstGrown = setGrown;
            return V.Fragment(grown ? new[] { Row("a0"), Row("a1") } : new[] { Row("a0") });
        }

        [Component]
        private static VNode Second()
        {
            var (grown, setGrown) = Hooks.UseState(false);
            s_setSecondGrown = setGrown;
            return V.Fragment(grown ? new[] { Row("b0"), Row("b1") } : new[] { Row("b0") });
        }

        [Component]
        private static VNode Empty()
        {
            var (filled, setFilled) = Hooks.UseState(false);
            s_setEmptyFilled = setFilled;
            return V.Portal(s_target, new VNode[] { filled ? Row("c") : null }, key: "empty");
        }

        private static VNode TwoComponentsAndAnEmptyPortal() => V.Fragment(
            V.Portal(s_target, new VNode[] { V.Component(First, key: "first") }, key: "a"),
            V.Portal(s_target, new VNode[] { V.Component(Second, key: "second") }, key: "b"),
            V.Component(Empty, key: "c"),
            V.Portal(s_target, new VNode[] { Row("d") }, key: "d"));

        [Test]
        public void Given_ARangeThatCaughtUpAheadOfAnotherThatDid_When_AnEmptyPortalBehindBothFills_Then_ItsRowStandsInItsPlace()
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(), TwoComponentsAndAnEmptyPortal());
            mounted.DrainForTest();
            s_target.Insert(0, new VisualElement { name = "other-code" });
            s_setSecondGrown.Invoke(true);
            mounted.DrainForTest();
            s_setFirstGrown.Invoke(true);
            mounted.DrainForTest();

            // Act
            s_setEmptyFilled.Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(Names(), Is.EqualTo("other-code a0 b0 d b1 a1 c"));
        }

        [Component]
        private static VNode PatchedHost()
        {
            var (grown, setGrown) = Hooks.UseState(false);
            s_setHostGrown = setGrown;
            return V.Portal(s_target, grown ? new[] { Row("a0"), Row("a1") } : new[] { Row("a0") }, key: "a");
        }

        [Test]
        public void Given_APortalPatchedBehindOtherCodesRow_When_AnEmptyPortalBehindItFills_Then_ItsRowStandsInItsPlace()
        {
            // Arrange
            using var mounted = V.Mount(new VisualElement(), V.Fragment(
                V.Component(PatchedHost, key: "a"),
                V.Component(Empty, key: "c")));
            mounted.DrainForTest();
            s_target.Insert(0, new VisualElement { name = "other-code" });
            s_setHostGrown.Invoke(true);
            mounted.DrainForTest();

            // Act
            s_setEmptyFilled.Invoke(true);
            mounted.DrainForTest();

            // Assert
            Assert.That(Names(), Is.EqualTo("other-code a0 a1 c"));
        }

        [Component(Compiler = false)]
        private static VNode Sliced()
        {
            s_sliced = FiberAmbientStack.Current;
            return V.Fragment(Enumerable.Range(0, s_version == "v0" ? 3 : 6)
                .Select(i => (VNode)V.Label(name: "k" + i, key: "k" + i, text: s_version))
                .ToArray());
        }

        private static string Texts() => string.Join(" ", s_target.Children()
            .Select(row => row is Label label ? label.name + ":" + label.text : row.name));

        private static MountedTree ParkWithARowPutAhead()
        {
            var mounted = V.Mount(new VisualElement(),
                V.Portal(s_target, new VNode[] { V.Component(Sliced, key: "sliced") }, key: "a"));
            mounted.DrainForTest();
            s_version = "v1";
            s_sliced.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            s_sliced.FlushStateWithTinyBudgetForTest();
            s_target.Insert(0, new VisualElement { name = "other-code" });
            return mounted;
        }

        [Test]
        public void Given_ARenderParkedInAPortalAsARowIsPutAhead_When_ItResumes_Then_ItPatchesItsOwnRows()
        {
            // Arrange
            using var mounted = ParkWithARowPutAhead();
            var parked = s_sliced.HasPendingReconcileWorkForTest();

            // Act
            s_sliced.DrainTimeSlicedReconcileForTest();

            // Assert — null where the render never parked.
            Assert.That(parked ? Texts() : null, Is.EqualTo("other-code k0:v1 k1:v1 k2:v1 k3:v1 k4:v1 k5:v1"));
        }
    }
}
