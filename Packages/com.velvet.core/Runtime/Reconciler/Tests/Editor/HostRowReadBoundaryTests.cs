using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace Velvet.Tests
{
    /// <summary>
    /// Fails when a type of the row model or the walk that <c>RowModelTypes</c> or <c>TypesWithAHost</c> names, or a type
    /// nested in one, reads a child list, a parent or an owner off an element itself: a call to one of <c>Reads</c> on
    /// <c>VisualElement</c> or its <c>Hierarchy</c>. Fails too when one of them but <c>NamesLiveRows</c>
    /// reads through <see cref="LiveRows"/>, which is one host's, and when one of <c>TypesThatMapRows</c> reads what
    /// stands in an instance's slot from UI Toolkit's tables. Read from the compiled assembly, so a call is found by what
    /// it calls and not by its spelling. The control case reads the same scan over a type of this assembly.
    /// </summary>
    [TestFixture]
    internal sealed class HostRowReadBoundaryTests
    {
        // Each asks the HostRows it was made for or is handed.
        private static readonly string[] RowModelTypes =
        {
            typeof(ChildListWrites).FullName!,
            typeof(ContainerRows).FullName!,
            typeof(PlacementAnchors).FullName!,
            typeof(PortalRowOrder).FullName!,
            typeof(ReconcilePass).FullName!,
            typeof(StagedRows).FullName!,
            typeof(TurnPlacements).FullName!,
        };

        // The pass starts on the elements' rows.
        private static readonly string[] NamesLiveRows = { typeof(ReconcilePass).FullName! };

        // These have a context, so they ask its HostConfig.
        private static readonly string[] TypesWithAHost =
        {
            typeof(ChildReconciler).FullName!,
            typeof(FiberContextSpine).FullName!,
            typeof(FiberElementCleaner).FullName!,
            typeof(FiberWorkLoop).FullName!,
            typeof(HostCommitQueue).FullName!,
            typeof(PassSpan).FullName!,
            typeof(ReconcilerContext).FullName!,
            typeof(SharedRowContainers).FullName!,
        };

        // These take a row for the instance it stands for, or an instance for its row.
        private static readonly string[] TypesThatMapRows =
        {
            typeof(DeletionCommit).FullName!,
            typeof(FiberContextSpine).FullName!,
            typeof(GeneralPathReconciler).FullName!,
            typeof(LogicalElementTree).FullName!,
            typeof(OldSlotOccupants).FullName!,
            typeof(PreOrderTeardown).FullName!,
            typeof(ReconcilerContext).FullName!,
        };

        // What UI Toolkit's own code answers that from: its two tables and the calls that read them.
        private static readonly HashSet<string> OccupantReads = new()
        {
            "get_WrapperToInnerMap", "get_ZLayerPlaceholders", "ResolveWrapped", "PlaceholderOf",
        };

        private static readonly HashSet<string> Reads = new()
        {
            "get_childCount", "get_Item", "get_parent", "get_userData", "Children", "ElementAt", "IndexOf",
        };

        private static readonly HashSet<string> Elements = new()
        {
            typeof(VisualElement).FullName!,
            "UnityEngine.UIElements.VisualElement/Hierarchy",
        };

        private static List<string> ReadsIn(ModuleDefinition module, IReadOnlyCollection<string> types)
            => CallsIn(module, types, callee => Reads.Contains(callee.Name) && Elements.Contains(callee.DeclaringType.FullName));

        private static List<string> CallsIn(ModuleDefinition module, IReadOnlyCollection<string> types,
            Func<MethodReference, bool> isOne)
            => module.GetTypes()
                .Where(type => types.Contains(Outermost(type)))
                .SelectMany(type => type.Methods)
                .Where(method => method.HasBody)
                .SelectMany(method => method.Body.Instructions
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Where(callee => callee != null && isOne(callee))
                    .Select(callee => $"{method.DeclaringType.FullName}.{method.Name} calls {callee!.Name}"))
                .Distinct()
                .OrderBy(line => line)
                .ToList();

        private static string Outermost(TypeDefinition type)
        {
            while (type.DeclaringType != null) type = type.DeclaringType;
            return type.FullName;
        }

        // GREEN_ON_BASE(refactor): the base answers for the types named here as well.
        [Test]
        public void Given_TheTypesOfTheRowModelAndTheWalk_When_TheirCallsAreRead_Then_NoneReadsAChildListItself()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);
            var declared = runtime.Types.Select(type => type.FullName).ToHashSet();

            // Act
            var types = RowModelTypes.Concat(TypesWithAHost).ToList();
            var missing = types.Where(type => !declared.Contains(type)).Select(type => "missing: " + type);
            var offenders = ReadsIn(runtime, types);

            // Assert
            Assert.That(string.Join("\n", missing.Concat(offenders)), Is.Empty, "read it through the host or LiveRows");
        }

        [Test]
        public void Given_TheTypesOfTheRowModelAndTheWalk_When_TheirCallsAreRead_Then_NoneReadsThroughLiveRows()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);

            // Act
            var types = RowModelTypes.Except(NamesLiveRows).Concat(TypesWithAHost).ToList();
            var offenders = CallsIn(runtime, types, callee => callee.DeclaringType.FullName == typeof(LiveRows).FullName);

            // Assert
            Assert.That(string.Join("\n", offenders), Is.Empty, "ask the host the tree renders into");
        }

        // GREEN_ON_BASE(refactor): the base answers for the types named here as well.
        [Test]
        public void Given_TheTypesThatTakeARowForItsInstance_When_TheirCallsAreRead_Then_EachAsksTheHost()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);

            // Act
            var offenders = CallsIn(runtime, TypesThatMapRows, callee => OccupantReads.Contains(callee.Name));

            // Assert
            Assert.That(string.Join("\n", offenders), Is.Empty, "ask HostConfig.SlotOwnerOf, SlotHolderOf or WrappedIn");
        }

        // GREEN_ON_BASE(construction): both sides are this assembly's own text, so no behaviour of the base is pinned.
        // Take a name out of `Reads` or a type out of `Elements` and this is what reddens.
        [Test]
        public void Given_ATypeThatReadsAChildListEveryWay_When_TheScanReadsIt_Then_ItFindsEach()
        {
            // Arrange
            using var tests = ModuleDefinition.ReadModule(typeof(HostRowReadBoundaryTests).Assembly.Location);

            // Act
            var found = ReadsIn(tests, new[] { typeof(RowReadingControl).FullName! })
                .Select(line => line.Substring(line.LastIndexOf('.') + 1));

            // Assert
            Assert.That(found, Is.EqualTo(new[]
            {
                "At calls get_Item",
                "Count calls get_childCount",
                "Each calls Children",
                "Element calls ElementAt",
                "Index calls IndexOf",
                "Owner calls get_userData",
                "Parent calls get_parent",
            }));
        }
    }

    internal static class RowReadingControl
    {
        internal static VisualElement At(VisualElement parent) => parent.hierarchy[0];
        internal static int Count(VisualElement parent) => parent.hierarchy.childCount;
        internal static IEnumerable<VisualElement> Each(VisualElement parent) => parent.Children();
        internal static VisualElement Element(VisualElement parent) => parent.ElementAt(0);
        internal static int Index(VisualElement parent, VisualElement child) => parent.hierarchy.IndexOf(child);
        internal static object Owner(VisualElement element) => element.userData;
        internal static VisualElement Parent(VisualElement element) => element.hierarchy.parent;
    }
}
