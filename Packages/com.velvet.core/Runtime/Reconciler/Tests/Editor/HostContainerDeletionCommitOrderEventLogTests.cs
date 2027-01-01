using System;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that a deletion's cleanups run behind the insertion effects of an updated earlier sibling, as
    /// react-reconciler 19.1's mutation phase visits the two in tree order, in two containers: one whose children are
    /// all elements, and one that is the target of a Portal inside the row it loses.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.All))]
    internal sealed class HostContainerDeletionCommitOrderEventLogTests
    {
        private static object s_container;

        private readonly EventLogRenderer _renderer;

        public HostContainerDeletionCommitOrderEventLogTests(EventLogRenderer renderer) => _renderer = renderer;

        [SetUp]
        public void SetUp() => s_container = null;

        [Component]
        private static VNode Deleted()
        {
            EventLog.UseInsertionAndLayoutEffects("D", Array.Empty<object>());
            return V.Div();
        }

        [Component]
        private static VNode Updated(int phase)
        {
            var log = EventLog.UseLog();
            Hooks.UseInsertionEffect(() =>
            {
                log.Add("ins:U");
                return () => log.Add("ins-x:U");
            }, new object[] { phase });
            return V.Div();
        }

        [Component]
        private static VNode ElementsBehindASibling()
        {
            var (phase, _) = EventLog.UseState("Phase", 0);
            var stays = V.Div();
            return V.Fragment(
                V.Component(Updated, phase, key: "u"),
                V.Div(children: phase == 0
                    ? new VNode[] { stays, V.Div(children: new VNode[] { V.Component(Deleted, key: "d") }) }
                    : new VNode[] { stays }));
        }

        private static readonly Func<object, Action> s_holdTheContainer = element =>
        {
            s_container = element;
            return () => { };
        };

        // Phase 1 shows the row, once the first commit has handed over the container its Portal targets.
        [Component]
        private static VNode PortalIntoItsRowsContainerBehindASibling()
        {
            var (phase, _) = EventLog.UseState("Phase", 0);
            return V.Fragment(
                V.Component(Updated, phase, key: "u"),
                V.Div(refCallback: s_holdTheContainer, children: new VNode[]
                {
                    phase == 1
                        ? V.Div(children: new VNode[]
                        {
                            RenderedNode.Portal(s_container, new VNode[] { V.Component(Deleted, key: "d") }, key: "p"),
                        })
                        : null,
                }));
        }

        // GREEN_ON_BASE(characterization): the base records the teardown of a row such a container loses.
        // Have FiberElementCleaner.RemoveElement skip its Undoable branch and `ins-x:D lay-x:D` comes first.
        // Both renderers pass it.
        [Test]
        public void Given_AContainerOfElementsBehindAnUpdatedSibling_When_ItLosesTheOneHoldingAComponent_Then_TheSiblingsInsertionEffectsRunFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(ElementsBehindASibling)));
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<int>("Phase").Invoke(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:U ins:U ins-x:D lay-x:D"));
        }

        // GREEN_ON_BASE(characterization): the base defers the deletion of a row holding a Portal into its own container.
        // Have GeneralPathReconciler.TakeDownTheDeletion settle that deletion at once and `ins-x:D lay-x:D` comes first.
        // Both renderers pass it.
        [Test]
        public void Given_ARowHoldingAPortalIntoItsOwnContainerBehindAnUpdatedSibling_When_TheContainerLosesTheRow_Then_TheSiblingsInsertionEffectsRunFirst()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = _renderer.Mount(log.Provide(V.Component(PortalIntoItsRowsContainerBehindASibling)));
            mounted.DrainForTest();
            log.Setter<int>("Phase").Invoke(1);
            mounted.DrainForTest();
            log.Clear();

            // Act
            log.Setter<int>("Phase").Invoke(2);
            mounted.DrainForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("ins-x:U ins:U ins-x:D lay-x:D"));
        }
    }
}
