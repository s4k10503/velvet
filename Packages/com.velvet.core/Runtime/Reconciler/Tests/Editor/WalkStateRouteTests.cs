using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that every collection a render can write has a way back where the render is given up: a new table of the
    /// context is a walk log, or is named here with the reason it needs none.
    /// </summary>
    [TestFixture]
    internal sealed class WalkStateRouteTests
    {
        // Written where the commit applies its ops, or for an element the walk created, which the discard releases.
        private static readonly string[] s_writtenAtTheCommit =
        {
            "GestureManipulators", "VariantManipulators", "ConditionalVariantManipulators", "ContainerVariantManipulators",
            "RelationalVariantManipulators", "RelationalVariantSources", "HasVariantManipulators", "CheckedReaders",
            "TextOverlineBindings", "LeadingLengthProbes", "TextShownWatches", "_stackedVariantManipulators",
            "_stackedVariantsByTarget", "GapManipulators", "CompositeFlowManipulators", "DivideManipulators",
            "GridManipulators", "TextBalanceManipulators", "FlexMinSizeManipulators", "PointerEventsScopes",
            "PointerEventsAnchors", "DivideDashBindings", "ChildVariantManipulators", "LayoutIdRegistry",
            "LayoutIdBoxParents", "LayoutIdSnapshotOrder", "LayoutIdMembers", "LayoutIdLandings",
            "LayoutIdPendingSettles", "LayoutIdProjections", "LayoutIdFrames", "ShadowBindings", "RingBindings",
            "PendingRingPlacements", "BackdropBindings", "BorderStyleBindings", "GradientBackgrounds",
            "AnimationBindings", "FilterTransitionBindings", "SceneViewBindings", "ParticlesBindings",
            "AnchoredBindings", "FocusScopeBindings", "DeferredAutoFocus", "ChainedPlaceholders", "ChainedHostRoots",
            "AppendedPlaceholders", "AppendedHosts", "NavigatorScopes", "NavigatorPendingAttachHooks",
            "DndScopeBindings", "DraggableBindings", "DroppableBindings", "DragOverlayBindings", "NoDragElements",
            "PendingZLayerRemovals", "PendingZLayerDeadReals", "PendingPoolReturns",
            "RetiredWorldSpaceHosts", "ZLayerArrangeQueue", "LayerHosts", "WorldSpaceBindings",
            "SamePanelPortalBridges", "_portalRowFamilies", "_portalRows", "_portalRowsLeft", "_portalRowsRead",
            "PendingPassiveCompletions", "PendingPassiveDeletions", "PassiveCleanupsHeldWhileHidden",
            "_refsDetachedWhileHidden", "ErrorsDuringRootDisposal", "VirtualListControllers", "CleanedElements",
        };

        // Emptied, or put back, where a pass is discarded (FiberWorkLoop.DiscardRecordedPass, FiberPassJournal).
        private static readonly string[] s_endedByTheDiscard =
        {
            "PendingHostPlaceholders", "PendingPortalMounts", "TreeRestyleSeeds", "PendingSettles",
            "PendingZLayerResorts", "ParkedDiffParents", "ParkedRowChecks", "DeferredInlineLayoutEffectFibers",
            "_suspensePrimaries", "RetriesOwed", "WaveSuspends", "ParkedRenders", "PendingCaughtErrorReports",
            "BoundariesOwedCaptures", "PendingPassiveEffectFibers", "PendingPassiveEffectFiberSet",
            "PassiveEffectFibersHeldByParkedPass", "OutletScopes", "OpenOldInstances", "_boundaryReproduced",
            "_boundaryRetirable", "_boundaryReRendered", "_suspensePrimariesReproduced", "PendingDrainLayoutEffects",
            "WaveHasVariantRegions", "HeldRowLayoutEffects", "DeclaringResolveMisses",
        };

        // A name left behind costs a lookup that finds nothing, or the entry answers for what it names whichever render
        // wrote it.
        private static readonly string[] s_trueOfAnyRender =
        {
            "ZLayerCandidates", "_suspenseContainers", "_presenceBoundaries", "_presenceParents",
            "_presencePortalPlaceholders", "DeclaringSettingsCache", "_pinnedStoreSnapshots", "NavigatorAttachments",
        };

        private static readonly string[] s_checkpointedByTheList =
        {
            "_node", "_renderedNodes", "_renderedKeys", "_renderedElements", "_bufferFirstItemIndex",
            "_firstRenderedIndex", "_lastRenderedIndex", "_viewportHeight", "_horizontal", "_rows", "_offsets",
            "_axisValue", "_axisRange",
        };

        // Refilled by each reading, or written by a scroll or the commit.
        private static readonly string[] s_notTheWalksInTheList =
        {
            "_slotRows", "_oldSlotOf", "_rangeOccupants", "_rowsInRange", "_rowsStaying", "_reusedKeys", "_oldNodesByKey",
            "_oldRepeatedKeyRows", "_oldNodesByItemIndex", "_attachedRef",
            "_isDisposed", "_pendingScrollTarget", "_smoothScroll", "_writingScroll", "_keepRenderedNodes", "_heldRange",
            "_scrollRequestVersion",
        };

        // GREEN_ON_BASE(characterization): the base has no WaveSuspends, so naming it excuses nothing there.
        // A List field added to RuntimeContext under a name in none of the lists reddens it.
        [Test]
        public void Given_TheContextsCollections_When_EachIsAskedForItsWayBack_Then_NoneIsWithoutOne()
        {
            // Arrange
            using var reconciler = HostReconciler.Create();
            var context = reconciler.HostContext();
            var named = new HashSet<string>(s_writtenAtTheCommit.Concat(s_endedByTheDiscard).Concat(s_trueOfAnyRender));
            var host = FieldsOf(typeof(UIToolkitHostContext)).Select(section => section.GetValue(context.Host));
            var fields = host.SelectMany(section => FieldsOf(section.GetType()).Select(field => (Field: field, Value: field.GetValue(section))))
                .Concat(FieldsOf(typeof(RuntimeContext)).Select(field => (Field: field, Value: field.GetValue(context)))).ToList();
            var copied = fields.Where(held => IsA(held.Field.FieldType, typeof(WalkCopy<>)))
                .Select(held => CopiedBy(held.Value)).ToList();

            // Act
            var without = fields.Where(held => IsCollection(held.Field.FieldType) && !IsLogged(held.Field.FieldType)
                    && !copied.Any(live => ReferenceEquals(live, held.Value)))
                .Select(held => NameOf(held.Field)).Where(name => !named.Contains(name));

            // Assert
            Assert.That(string.Join(", ", without), Is.Empty,
                "a walk's writes to these outlive a render that is given up: make each a WalkTable or an "
                + "ElementSideTable, or name it above with why it needs neither");
        }

        // GREEN_ON_BASE(characterization): the presence state keeps the base's fields here.
        // Adding a mutable field to RuntimeContext.PresenceBoundaryState reddens it.
        [Test]
        public void Given_TheStateOfAPresence_When_ItsFieldsAreRead_Then_TheyAreTheOnesItsCheckpointPutsBack()
        {
            // Act
            var fields = FieldsOf(typeof(RuntimeContext.PresenceBoundaryState)).Select(NameOf);

            // Assert
            Assert.That(fields, Is.EquivalentTo(new[]
            {
                "Committed", "_node", "InitialBlocked", "Exiting", "ExitComplete", "PendingSettles", "ExitAnchors",
                "MotionElements", "ChildRoots", "ExitWaits", "Enclosing", "EnclosingKey", "Propagate",
                "ExitedForEnclosing", "Registration", "PropKeys", "LeavingMounts", "Expanding", "DeferredCompletions",
                "OwningPortalPlaceholder",
            }), "a field added here joins PresenceBoundaryState.Checkpoint, and then this list");
        }

        // GREEN_ON_BASE(characterization): the list controller keeps the base's fields here.
        // Adding a mutable field to FiberVirtualListController reddens it.
        [Test]
        public void Given_AVirtualListsController_When_ItsMutableFieldsAreRead_Then_TheyAreTheOnesItsCheckpointPutsBack()
        {
            // Act
            var fields = FieldsOf(typeof(FiberVirtualListController))
                .Where(field => !field.IsInitOnly || IsCollection(field.FieldType)).Select(NameOf);

            // Assert
            Assert.That(fields, Is.EquivalentTo(s_checkpointedByTheList.Concat(s_notTheWalksInTheList)),
                "a field the walk writes joins FiberVirtualListController.Checkpoint, and then this list");
        }

        private static IEnumerable<FieldInfo> FieldsOf(Type type)
            => type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        private static string NameOf(FieldInfo field)
            => field.Name[0] == '<' ? field.Name.Substring(1, field.Name.IndexOf('>') - 1) : field.Name;

        private static bool IsCollection(Type type)
            => !type.IsArray && type != typeof(string)
                && (typeof(IEnumerable).IsAssignableFrom(type) || IsA(type, typeof(ConditionalWeakTable<,>)));

        private static bool IsLogged(Type type)
            => typeof(IWalkLog).IsAssignableFrom(type) || typeof(IElementSideTable).IsAssignableFrom(type)
                || IsA(type, typeof(WalkTable<,>)) || FieldsOf(type).Any(field => typeof(IWalkLog).IsAssignableFrom(field.FieldType));

        private static bool IsA(Type? type, Type open)
            => type != null && (type.IsGenericType && type.GetGenericTypeDefinition() == open || IsA(type.BaseType, open));

        private static object CopiedBy(object copy)
            => copy.GetType().GetField("_live", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(copy);
    }
}
