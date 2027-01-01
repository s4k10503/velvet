using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Fails when the walk writes a child list itself rather than through <see cref="HostCommitQueue"/>: a call, in
    /// <see cref="ChildReconciler"/>, <see cref="GeneralPathReconciler"/>, <see cref="ChildElementPlacement"/> or
    /// <see cref="NodePatchWalk"/> or in a type the compiler generated inside one of them, to a child-list writer of
    /// <c>VisualElement</c> or of its <c>Hierarchy</c> (<c>ChildListWriters</c>), or to
    /// <see cref="FiberElementCleaner"/>'s removal, which the queue is what calls. Read from the compiled assembly, so
    /// a call is found by what it calls and not by its spelling.
    /// </summary>
    [TestFixture]
    internal sealed class HostCommitRoutingTests
    {
        private static readonly string[] ChildListTypes =
        {
            "UnityEngine.UIElements.VisualElement",
            "UnityEngine.UIElements.VisualElement/Hierarchy",
        };

        private static readonly HashSet<string> ChildListWriters = new()
        {
            "Add", "Insert", "Remove", "RemoveAt", "RemoveFromHierarchy", "Clear", "Sort",
            "PlaceBehind", "PlaceInFront", "BringToFront", "SendToBack",
        };

        private static readonly string[] Walkers =
        {
            typeof(ChildReconciler).FullName!,
            typeof(GeneralPathReconciler).FullName!,
            typeof(ChildElementPlacement).FullName!,
            typeof(NodePatchWalk).FullName!,
        };

        private static bool WritesAChildList(MethodReference callee)
            => (ChildListTypes.Contains(callee.DeclaringType.FullName) && ChildListWriters.Contains(callee.Name))
                || (callee.DeclaringType.FullName == typeof(FiberElementCleaner).FullName
                    && callee.Name == nameof(FiberElementCleaner.RemoveElement));

        // The walker a type is, or is declared inside: a lambda's closure and a nested struct are types of their own.
        private static string? WalkerOf(TypeDefinition type)
        {
            for (var t = type; t != null; t = t.DeclaringType)
            {
                if (Walkers.Contains(t.FullName)) return t.FullName;
            }
            return null;
        }

        // GREEN_ON_BASE(characterization): on the base the walkers also write no child list themselves, so this case restates that routing while the model site table beside it grows.
        [Test]
        public void Given_TheWalkersOfAReconcile_When_TheirCallsAreRead_Then_NoneWritesAChildListItself()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);
            var types = runtime.GetTypes().Where(type => WalkerOf(type) != null).ToList();

            // Act
            var missing = Walkers.Where(walker => types.All(type => WalkerOf(type) != walker))
                .Select(walker => "missing: " + walker);
            var offenders = types
                .SelectMany(type => type.Methods)
                .Where(method => method.HasBody)
                .SelectMany(method => method.Body.Instructions
                    // Any operand, so a method group made a delegate is read as well as a call.
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Where(callee => callee != null && WritesAChildList(callee))
                    .Select(callee => $"{method.DeclaringType.FullName}.{method.Name} calls "
                        + $"{callee!.DeclaringType.Name}.{callee.Name}"))
                .Distinct()
                .OrderBy(line => line);

            // Assert — a walker that moved or was renamed would scan as clean, so its absence is reported in the
            // same text.
            Assert.That(string.Join("\n", missing.Concat(offenders)), Is.Empty,
                "write the child list through HostCommitQueue");
        }

        private static bool WritesAnElementsStyle(MethodReference callee)
            => callee.DeclaringType.FullName == "UnityEngine.UIElements.IStyle"
                && callee.Name.StartsWith("set_", StringComparison.Ordinal);

        [Test]
        public void Given_GeneralPathReconciler_When_ItsCallsAreRead_Then_ItWritesNoElementsStyle()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);
            var types = runtime.GetTypes()
                .Where(type => IsOrIsInside(type, typeof(GeneralPathReconciler).FullName!)).ToList();

            // Act
            var missing = types.Count == 0
                ? new[] { "missing: " + typeof(GeneralPathReconciler).FullName } : Enumerable.Empty<string>();
            var offenders = types
                .SelectMany(type => type.Methods)
                .Where(method => method.HasBody)
                .SelectMany(method => method.Body.Instructions
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Where(callee => callee != null && WritesAnElementsStyle(callee))
                    .Select(callee => $"{method.DeclaringType.FullName}.{method.Name} calls "
                        + $"IStyle.{callee!.Name}"))
                .Distinct()
                .OrderBy(line => line);

            // Assert — a reconciler that moved or was renamed would scan as clean, so its absence is reported in
            // the same text.
            Assert.That(string.Join("\n", missing.Concat(offenders)), Is.Empty,
                "write an element's style through the commit, not in the walk");
        }

        // Writers outside the walkers that the walk reaches: the VirtualList's visible-container rebuild and the
        // z-layer realign. Neither may call its writer directly; each goes through the commit queue.
        private static readonly (Type Type, string Method, Type Writer, string[] Writes)[] UnroutedWriters =
        {
            (typeof(FiberVirtualListController), "RebuildVisibleContainer", typeof(ChildListWrites),
                new[] { nameof(ChildListWrites.Remove), nameof(ChildListWrites.InsertAtSlot) }),
            // No name listed: any call to the layout-order writer counts.
            (typeof(FiberZLayerCoordinator), "Realign", typeof(ChildLayoutOrder), Array.Empty<string>()),
        };

        [Test]
        public void Given_TheVirtualListRebuildAndTheZLayerRealign_When_TheirCallsAreRead_Then_NeitherWritesItsListItself()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);
            var sites = UnroutedWriters.Select(site => (Site: site, Method: runtime.GetType(site.Type.FullName)
                .Methods.SingleOrDefault(method => method.Name == site.Method && method.HasBody))).ToList();

            // Act
            var missing = sites.Where(site => site.Method == null)
                .Select(site => "missing: " + site.Site.Type.Name + "." + site.Site.Method);
            var offenders = sites.Where(site => site.Method != null)
                .SelectMany(site => site.Method!.Body.Instructions
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Where(callee => callee != null && callee.DeclaringType.FullName == site.Site.Writer.FullName
                        && (site.Site.Writes.Length == 0 || site.Site.Writes.Contains(callee.Name)))
                    .Select(callee => $"{site.Site.Type.Name}.{site.Site.Method} calls {callee!.DeclaringType.Name}.{callee.Name}"))
                .Distinct()
                .OrderBy(line => line);

            // Assert — a writer that moved or was renamed would scan as clean, so its absence is reported in the
            // same text.
            Assert.That(string.Join("\n", missing.Concat(offenders)), Is.Empty,
                "write the child list and the layout order through HostCommitQueue");
        }

        private static bool IsOrIsInside(TypeDefinition type, string fullName)
        {
            for (var t = type; t != null; t = t.DeclaringType)
            {
                if (t.FullName == fullName) return true;
            }
            return false;
        }

        // GREEN_ON_BASE(characterization): on the base the cleaner also reaches a removed row's removal only through the queue, so this case restates that routing while the model site table beside it grows.
        [Test]
        public void Given_TheCleanerOfARemovedRow_When_ItsCallsAreRead_Then_ItWritesTheRowsRemovalOnlyThroughTheQueue()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);
            var calls = runtime.GetTypes()
                .Where(type => IsOrIsInside(type, typeof(FiberElementCleaner).FullName!))
                .SelectMany(type => type.Methods)
                .Where(method => method.HasBody)
                .SelectMany(method => method.Body.Instructions)
                .Select(instruction => instruction.Operand as MethodReference)
                .Where(callee => callee != null)
                .Select(callee => callee!.DeclaringType.Name + "." + callee.Name)
                .ToList();

            // Act
            var direct = calls
                .Where(call => call == nameof(ChildListWrites) + "." + nameof(ChildListWrites.RemoveAt)
                    || call == nameof(ChildListWrites) + "." + nameof(ChildListWrites.RemoveRow))
                .Select(call => "writes the list itself: " + call);
            var missing = calls.Contains(nameof(HostCommitQueue) + "." + nameof(HostCommitQueue.RemoveRow))
                ? Enumerable.Empty<string>() : new[] { "missing: HostCommitQueue.RemoveRow" };

            // Assert — a cleaner that moved or was renamed would scan as clean, so what the queue's call is missing
            // is reported in the same text.
            Assert.That(string.Join("\n", direct.Distinct().Concat(missing)), Is.Empty);
        }

        // The methods that read only a child list, or write one, and so answer from the row model and record a write
        // behind the ones recorded already. Realign (the engine's layout list) and HierarchySort (the order of the live
        // list) act on the live list, and neither is listed. The scan below reads each listed method's own calls only,
        // so listing the two relocators pins their bodies against a direct call to an applier; Exchange, which a
        // relocator reaches and which ends in HierarchySort, is not itself scanned.
        private static readonly (Type Type, string Method)[] ModelSites =
        {
            (typeof(ChildListWrites), "InsertCore"),
            (typeof(ChildListWrites), nameof(ChildListWrites.Remove)),
            (typeof(ChildListWrites), nameof(ChildListWrites.HierarchyRemove)),
            (typeof(ChildListWrites), nameof(ChildListWrites.RemoveAt)),
            (typeof(ChildListWrites), nameof(ChildListWrites.RemoveFromHierarchy)),
            (typeof(ChildListWrites), nameof(ChildListWrites.Clear)),
            (typeof(FiberClipPathApplier), "WrapClipPathInPlace"),
            (typeof(WrapperInfrastructure), nameof(WrapperInfrastructure.RemoveWrapperRestoreInner)),
            (typeof(FiberZLayerCoordinator), "RelocateFromOrdinarySlot"),
            (typeof(FiberZLayerCoordinator), "RelocateToOrdinarySlot"),
        };

        // ChildListWrites' calls for code that holds an element, each of which makes the call of the same name on an instance.
        private static bool IsForElements(MethodDefinition method)
            => method.IsStatic && method.DeclaringType.FullName == typeof(ChildListWrites).FullName;

        private static readonly HashSet<string> Appliers = new() { "Apply", "HierarchySort", "Rearrange" };

        // GREEN_ON_BASE(characterization): on the base none of the model sites, now including the clip-path wrapper sites and the two z-layer relocators, calls an applier name the set keeps in its own body.
        [Test]
        public void Given_TheSitesThatAnswerFromTheRowModel_When_TheirCallsAreRead_Then_NoneAppliesTheRecordedWrites()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);
            var sites = ModelSites.Select(site => (Site: site, Method: runtime.GetType(site.Type.FullName)
                .Methods.SingleOrDefault(method => method.Name == site.Method && method.HasBody && !IsForElements(method)))).ToList();

            // Act
            var missing = sites.Where(site => site.Method == null).Select(site => "missing: " + site.Site.Type.Name + "." + site.Site.Method);
            var offenders = sites.Where(site => site.Method != null)
                .SelectMany(site => site.Method!.Body.Instructions
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Where(callee => callee != null && callee.DeclaringType.Name is nameof(ChildListWrites) or nameof(LiveRows)
                        && Appliers.Contains(callee.Name))
                    .Select(callee => $"{site.Site.Type.Name}.{site.Site.Method} calls {callee!.Name}"))
                .Distinct()
                .OrderBy(line => line);

            // Assert — a site that moved or was renamed would scan as clean, so its absence is reported in the same text.
            Assert.That(string.Join("\n", missing.Concat(offenders)), Is.Empty);
        }

        // What FinishPass calls or announces that writes a child list or reconciles into one other than through the queue
        // sits behind EndRecordedPass, and BeforeWrites, which writes none, ahead of it.
        private const string FinishPassPhase =
            "BeforeWrites EndRecordedPass WritesApplied PlacePortalMounts PortalsPlaced ReleasePendingPoolReturns PlacementEnded "
            + "DisposalsDone DisposalsEnded RenderCommitted PassEnding PassEnded";

        // The host's writers behind those steps: the z-layer settle of what the pass patched, the retired z-layer reals,
        // the z-layer teardown and arrangement, and the two placement drains.
        private static readonly string[] HostWriters =
        {
            nameof(FiberZLayerCoordinator) + "." + nameof(FiberZLayerCoordinator.SettlePatched),
            nameof(FiberElementCleaner) + "." + nameof(FiberElementCleaner.ReleaseRetiredZLayerReals),
            nameof(FiberZLayerCoordinator) + "." + nameof(FiberZLayerCoordinator.DrainTeardowns),
            nameof(FiberZLayerCoordinator) + "." + nameof(FiberZLayerCoordinator.ResortLayers),
            nameof(RingOverlay) + "." + nameof(RingOverlay.DrainPendingPlacements),
            nameof(BackdropFilterLayer) + "." + nameof(BackdropFilterLayer.DrainPendingPlacements),
        };

        private static MethodDefinition MethodOf(ModuleDefinition runtime, Type type, string name)
            => runtime.GetType(type.FullName).Methods.Single(method => method.Name == name && method.HasBody);

        private static string NameOf(MethodReference callee) => callee.DeclaringType.Name + "." + callee.Name;

        // The step an At call passes: the closest integer constant ahead of it, the argument behind it holding none.
        private static string StepOf(Instruction call)
        {
            var at = call.Previous;
            while (at.OpCode.Code < Code.Ldc_I4_M1 || at.OpCode.Code > Code.Ldc_I4) at = at.Previous;
            var value = at.Operand != null ? Convert.ToInt32(at.Operand) : at.OpCode.Code - Code.Ldc_I4_0;
            return ((HostStep)value).ToString();
        }

        // Moving the EndRecordedPass call behind any of the others, or swapping two steps, reddens it.
        [Test]
        public void Given_FinishPass_When_ItsCallsAreRead_Then_TheRecordedWritesAreAppliedBeforeTheStepsAndWritersItNames()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);
            var named = new HashSet<string>
            {
                nameof(HostCommitQueue) + "." + nameof(HostCommitQueue.EndRecordedPass),
                nameof(ChildReconciler) + "." + nameof(ChildReconciler.PlacePortalMounts),
                nameof(FiberElementCleaner) + "." + nameof(FiberElementCleaner.ReleasePendingPoolReturns),
            };

            // Act
            var phase = MethodOf(runtime, typeof(Reconciler), "FinishPass").Body.Instructions
                .Where(instruction => instruction.Operand is MethodReference)
                .Select(instruction => (Call: instruction, Callee: (MethodReference)instruction.Operand))
                .Select(call => NameOf(call.Callee) == nameof(HostConfig) + "." + nameof(HostConfig.At) ? StepOf(call.Call)
                    : named.Contains(NameOf(call.Callee)) ? call.Callee.Name : null)
                .Where(name => name != null);

            // Assert
            Assert.That(string.Join(" ", phase), Is.EqualTo(FinishPassPhase));
        }

        // Dropping any one of the six calls from UIToolkitHost reddens it.
        [Test]
        public void Given_TheUIToolkitHost_When_TheCallsOfItsStepsAreRead_Then_EachWriterFinishPassLeavesToItIsAmongThem()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);
            var host = runtime.GetType(typeof(UIToolkitHost).FullName);

            // Act
            var called = new HashSet<string>();
            var toRead = new Queue<MethodDefinition>(new[] { MethodOf(runtime, typeof(UIToolkitHost), nameof(UIToolkitHost.At)) });
            while (toRead.Count > 0)
            {
                foreach (var instruction in toRead.Dequeue().Body.Instructions)
                {
                    if (instruction.Operand is not MethodReference callee || !called.Add(NameOf(callee))) continue;
                    var own = host.Methods.SingleOrDefault(method => method.HasBody && method.FullName == callee.FullName);
                    if (own != null) toRead.Enqueue(own);
                }
            }

            // Assert
            Assert.That(string.Join("\n", HostWriters.Where(name => !called.Contains(name))), Is.Empty);
        }

        private static bool ReachesAHostSection(MethodReference callee)
            => callee.ReturnType.FullName == typeof(UIToolkitHostContext).FullName
                || callee.DeclaringType.FullName == typeof(UIToolkitHostContext).FullName;

        // The one step announced ahead of EndRecordedPass. Moving a writer under it reddens this.
        [Test]
        public void Given_TheUIToolkitHost_When_TheCallsOfItsBeforeWritesBranchAreRead_Then_TheyOnlyHoldThePointerEventsWalk()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);
            var steps = (Instruction[])MethodOf(runtime, typeof(UIToolkitHost), nameof(UIToolkitHost.At)).Body.Instructions
                .Single(instruction => instruction.OpCode == OpCodes.Switch).Operand;

            // Act
            var called = new List<string>();
            for (var at = steps[(int)HostStep.BeforeWrites]; at.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return); at = at.Next)
            {
                if (at.Operand is MethodReference callee && !ReachesAHostSection(callee)) called.Add(callee.Name);
            }

            // Assert
            Assert.That(string.Join(" ", called), Is.EqualTo("get_PointerEventsWalkHeld set_PointerEventsWalkHeld"));
        }
    }
}
