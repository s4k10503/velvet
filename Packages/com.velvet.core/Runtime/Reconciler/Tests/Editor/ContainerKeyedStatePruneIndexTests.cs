using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that the Suspense and AnimatePresence records kept against elements are pruned from an index of
    /// the elements they name, so tearing down an element no record names reads no table, and that no record is
    /// left behind by the index.
    /// <list type="bullet">
    /// <item>An element a record is written against is in the index, and a prune takes it out.</item>
    /// <item>A prune finds a record through the index by whichever element of the record the prune is for.</item>
    /// <item>A record put back after a failed render is found by a later prune.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    internal sealed class ContainerKeyedStatePruneIndexTests
    {
        private static readonly ReconcilerContext.SuspenseFallbackRecord s_record = new(null!, false);

        // Whether the field exists is part of the reading, so a context that keeps no such index answers wrongly
        // rather than reading as one whose index names nothing.
        private static (bool Indexed, bool Names) IndexNames(ReconcilerContext ctx, string field, VisualElement element)
        {
            var index = typeof(ReconcilerContext).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(ctx)
                as HashSet<HostInstance>;
            return (index != null, index != null && index.Contains(element.AsInstance()));
        }

        // GREEN_ON_BASE(refactor): only the read of the record changed, to the one the reconciler makes.
        // Having ReconcilerContext.PruneSuspenseContainerState return at once reddens it.
        [Test]
        public void Given_AFallbackShownInAContainer_When_TheContainerIsPruned_Then_TheFallbackIsNoLongerShown()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var boundary = new ComponentFiber();
            var container = new VisualElement();
            ctx.SetSuspenseFallbackShown(boundary, container.AsInstance(), default, 1, s_record);

            // Act
            ctx.PruneSuspenseContainerState(container.AsInstance());

            // Assert
            Assert.That(ctx.SuspenseRecordAt(boundary, container.AsInstance(), default, 1), Is.Null);
        }

        // GREEN_ON_BASE(refactor): only the read of the record changed, to the one the reconciler makes.
        // Having ReconcilerContext.PruneSuspenseContainerState return at once reddens it.
        [Test]
        public void Given_ARootlessFallbackShownInAContainer_When_TheContainerIsPruned_Then_TheFallbackIsNoLongerShown()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var container = new VisualElement();
            ctx.SetSuspenseFallbackShown(null, container.AsInstance(), default, 1, s_record);

            // Act
            ctx.PruneSuspenseContainerState(container.AsInstance());

            // Assert
            Assert.That(ctx.SuspenseRecordAt(null, container.AsInstance(), default, 1), Is.Null);
        }

        // GREEN_ON_BASE(refactor): only the read of the record changed, to the one the reconciler makes.
        // Having RemoveSuspenseContainer compare the container alone, and not the portal scope, reddens it.
        [Test]
        public void Given_AFallbackShownUnderAPortalScope_When_TheScopeIsPruned_Then_TheFallbackIsNoLongerShown()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var boundary = new ComponentFiber();
            var container = new VisualElement();
            var scope = new VisualElement();
            ctx.SetSuspenseFallbackShown(boundary, container.AsInstance(), scope.AsInstance(), 1, s_record);

            // Act
            ctx.PruneSuspenseContainerState(scope.AsInstance());

            // Assert
            Assert.That(ctx.SuspenseRecordAt(boundary, container.AsInstance(), scope.AsInstance(), 1), Is.Null);
        }

        // GREEN_ON_BASE(refactor): only the read of the record changed, to the one the reconciler makes.
        // Having ReconcilerContext.PruneSuspenseContainerState drop every record, whatever the element, reddens it.
        [Test]
        public void Given_AFallbackShownInAContainer_When_AnotherElementIsPruned_Then_TheFallbackIsStillShown()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var boundary = new ComponentFiber();
            var container = new VisualElement();
            ctx.SetSuspenseFallbackShown(boundary, container.AsInstance(), default, 1, s_record);

            // Act
            ctx.PruneSuspenseContainerState(new VisualElement().AsInstance());

            // Assert
            Assert.That(ctx.SuspenseRecordAt(boundary, container.AsInstance(), default, 1), Is.Not.Null);
        }

        [Test]
        public void Given_AFallbackShownInAContainer_When_TheContainerIsPruned_Then_TheIndexNoLongerNamesIt()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var container = new VisualElement();
            ctx.SetSuspenseFallbackShown(new ComponentFiber(), container.AsInstance(), default, 1, s_record);

            // Act
            ctx.PruneSuspenseContainerState(container.AsInstance());

            // Assert
            Assert.That(IndexNames(ctx, "_suspenseContainers", container), Is.EqualTo((true, false)));
        }

        // GREEN_ON_BASE(refactor): only the read of the record changed, to the one the reconciler makes.
        // Having ReconcilerContext.RestoreRecordsOf put the records back without the container's index reddens it.
        [Test]
        public void Given_RecordsPutBackAfterTheirContainerWasPruned_When_TheContainerIsPrunedAgain_Then_TheFallbackIsNoLongerShown()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var boundary = new ComponentFiber();
            var container = new VisualElement();
            ctx.SetSuspenseFallbackShown(boundary, container.AsInstance(), default, 1, s_record);
            var before = ctx.RecordsOf(boundary);
            ctx.PruneSuspenseContainerState(container.AsInstance());
            ctx.RestoreRecordsOf(boundary, before);

            // Act
            ctx.PruneSuspenseContainerState(container.AsInstance());

            // Assert
            Assert.That(ctx.SuspenseRecordAt(boundary, container.AsInstance(), default, 1), Is.Null);
        }

        [Test]
        public void Given_APresenceUnderAParentElement_When_TheParentIsPruned_Then_TheEntryIsRetired()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var parent = new VisualElement();
            ctx.RegisterPresenceState((new ComponentFiber(), parent.AsInstance(), 1L));

            // Act
            ctx.PrunePresenceParentElementState(parent.AsInstance());

            // Assert
            Assert.That(ctx.PresenceStates.Count, Is.EqualTo(0));
        }

        [Test]
        public void Given_APresenceRenderedByAFiber_When_TheFiberIsPruned_Then_TheEntryIsRetired()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var boundary = new ComponentFiber();
            ctx.RegisterPresenceState((boundary, new VisualElement().AsInstance(), 1L));

            // Act
            ctx.PrunePresenceBoundaryState(boundary);

            // Assert
            Assert.That(ctx.PresenceStates.Count, Is.EqualTo(0));
        }

        [Test]
        public void Given_APresenceExpandedByAPortalPlaceholder_When_ThePlaceholderIsPruned_Then_TheEntryIsRetired()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var placeholder = new VisualElement();
            var state = ctx.RegisterPresenceState((new ComponentFiber(), new VisualElement().AsInstance(), 1L));
            ctx.SetPresenceOwningPortal(state, placeholder.AsInstance());

            // Act
            ctx.PrunePresencePortalState(placeholder.AsInstance());

            // Assert
            Assert.That(ctx.PresenceStates.Count, Is.EqualTo(0));
        }

        [Test]
        public void Given_APresenceUnderAParentElement_When_AnotherElementIsPruned_Then_TheEntryStays()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            ctx.RegisterPresenceState((new ComponentFiber(), new VisualElement().AsInstance(), 1L));

            // Act
            ctx.PrunePresenceParentElementState(new VisualElement().AsInstance());

            // Assert
            Assert.That(ctx.PresenceStates.Count, Is.EqualTo(1));
        }

        [Test]
        public void Given_APresenceUnderAParentElement_When_TheParentIsPrunedAfterItsEntryWasRetiredAndRegisteredAgain_Then_TheNewEntryIsRetired()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var parent = new VisualElement();
            var boundary = new ComponentFiber();
            ctx.RegisterPresenceState((boundary, parent.AsInstance(), 1L));
            ctx.PrunePresenceBoundaryState(boundary);
            ctx.RegisterPresenceState((new ComponentFiber(), parent.AsInstance(), 2L));

            // Act
            ctx.PrunePresenceParentElementState(parent.AsInstance());

            // Assert
            Assert.That(ctx.PresenceStates.Count, Is.EqualTo(0));
        }

        [Test]
        public void Given_APresenceUnderAParentElement_When_TheParentIsPruned_Then_TheIndexNoLongerNamesIt()
        {
            // Arrange
            var ctx = new ReconcilerContext();
            var parent = new VisualElement();
            ctx.RegisterPresenceState((new ComponentFiber(), parent.AsInstance(), 1L));

            // Act
            ctx.PrunePresenceParentElementState(parent.AsInstance());

            // Assert
            Assert.That(IndexNames(ctx, "_presenceParents", parent), Is.EqualTo((true, false)));
        }
    }
}
