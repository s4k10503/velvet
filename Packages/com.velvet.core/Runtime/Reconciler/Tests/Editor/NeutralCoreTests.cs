#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Fails when a type of the neutral core names UI Toolkit: a type of its namespace, or an internal Velvet type that
    /// itself names one. A public one that is no element may be named, since its API holds members typed on elements
    /// beside neutral ones, and a use of such a member names the element. The core is what <c>Runtime/Core</c> and
    /// <c>Runtime/Store</c> declare, the files in <c>NeutralFiles</c>, and the types in <c>NeutralTypes</c> of files that
    /// declare others too. What a type names is read from the compiled assembly: its bases, fields, signatures,
    /// attributes, locals and instructions, and those of the types the compiler generated inside it.
    /// </summary>
    [TestFixture]
    internal sealed class NeutralCoreTests
    {
        private const string UIToolkit = "UnityEngine.UIElements";

        private static readonly string[] NeutralFolders = { "Core", "Store" };

        private static readonly string[] NeutralFiles =
        {
            "Component/ActivityMode", "Component/ClassNameParseCache", "Component/ComponentAttribute",
            "Component/ComponentContext", "Component/ComponentMethodRegistry", "Component/ComponentPropsComparer",
            "Component/ErrorBoundaryReset", "Component/ErrorInfo", "Component/MemoizationReportAttribute",
            "Component/MemoizeMethodAttribute", "Component/ObjectIs", "Component/PropsComparerRegistry",
            "Component/UILayer",
            "Hooks/CacheListeners", "Hooks/HookCommitWrite", "Hooks/HookCountSentinel", "Hooks/HookEffectExecutor",
            "Hooks/HookGuard", "Hooks/HookIndexTable", "Hooks/HookMutation", "Hooks/HookQueries", "Hooks/HookQuery",
            "Hooks/HookServiceContext", "Hooks/HookSlotRegistrar", "Hooks/IHookRefSetter",
            "Hooks/IHookServiceResolver", "Hooks/InfiniteQuery", "Hooks/InfiniteQueryBehavior",
            "Hooks/MemoScopeCache", "Hooks/MutableRef", "Hooks/MutationCache", "Hooks/MutationOptionsBase",
            "Hooks/PositionalHookNames", "Hooks/QueryCache", "Hooks/QueryClient", "Hooks/QueryFilters",
            "Hooks/QueryKey", "Hooks/QueryKeyParts", "Hooks/QueryStructuralSharing", "Hooks/StateUpdater",
            "Hooks/TransitionStarter", "Hooks/Unit",
            "Reconciler/ChildElementPlacement", "Reconciler/ChildReconciler", "Reconciler/ContainerRows",
            "Reconciler/DeletionPlan", "Reconciler/DetachedHost",
            "Reconciler/FiberAsyncResource", "Reconciler/FiberElementProps", "Reconciler/FiberEventBinding",
            "Reconciler/FiberKeying", "Reconciler/FiberLogger",
            "Reconciler/FiberMemoCache", "Reconciler/FiberRenderer", "Reconciler/FiberStrictMode",
            "Reconciler/FiberWorkLoop", "Reconciler/GeneralPathReconciler", "Reconciler/GeneralPathReconciler.Activity",
            "Reconciler/HiddenTierQueue", "Reconciler/IReconcilerBridge", "Reconciler/IReconcilerHost",
            "Reconciler/InstanceTable", "Reconciler/NodeCreateWalk", "Reconciler/PassSpan",
            "Reconciler/PlacementUnit", "Reconciler/PortalContainer",
            "Reconciler/PortalRowOrder", "Reconciler/PresenceChildren",
            "Reconciler/ReconcileKeying", "Reconciler/ReconcileState", "Reconciler/Reconciler",
            "Reconciler/RenderedChildrenCache", "Reconciler/RuntimeContext",
            "Reconciler/StagedRows", "Reconciler/TurnAnchor", "Reconciler/TurnPlacements", "Reconciler/UndoLog",
            "Reconciler/WalkLog", "Reconciler/WaveOrder", "Reconciler/WeakContextList",
        };

        private static readonly string[] NeutralTypes =
        {
            "SuspenseRetry", "SuspendedPrimary", "OwedRetry", "FiberLaneSet", "LaneState", "ContextDependency",
            "InlineTenancy", "VNode", "MotionNode", "TextNode", "FragmentNode", "ComponentNode", "MemoNode",
            "WorldSpaceNode", "SuspenseNode", "AnimatePresenceNode", "VirtualListNode", "ContextProviderNode",
            "HookBlockerSlot", "HookErrorBoundaryKeysSlot", "HookCallbackSlot", "HookMemoValueSlot",
            "HookDeferredValueSlot", "OptimisticEntry", "HookEffectSlot", "HookIdSlot", "HookImperativeHandleSlot",
            "HookMemoSlot", "HookMutationSlot", "HookContextMutationSlot", "HookRefSlot", "HookStateSlot",
            "HookUpdate", "StateAction", "ReducerSlot", "HookStoreSlot", "AsyncReads", "MountedInPass",
            "DetachedHostCapture", "DetachedRow", "TeardownStage", "InstanceSideTable",
            "QueuedErrorBoundaryReset", "BoundaryCaughtSignal", "CaughtErrorReport",
            "HiddenLanes", "FiberInputs", "FiberTrees", "FiberBoundaryState",
            "TransitionBefore", "FiberLanesBefore", "SubsumedRender", "PendingRefAttach", "LayoutStep",
            "FiberStrictMode", "PlacementAnchors", "PortalRecord", "PortalTable", "OffscreenEnd",
        };

        private ModuleDefinition _runtime = null!;
        private DefaultAssemblyResolver _resolver = null!;

        [SetUp]
        public void SetUp()
            => _runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location,
                new ReaderParameters { AssemblyResolver = _resolver = LoadedAssemblies() });

        [TearDown]
        public void TearDown()
        {
            _runtime.Dispose();
            _resolver.Dispose();
        }

        // Reading an attribute's enum argument resolves the enum, whatever assembly declares it.
        internal static DefaultAssemblyResolver LoadedAssemblies()
        {
            var resolver = new DefaultAssemblyResolver();
            var directories = typeof(V).Assembly.GetReferencedAssemblies().Select(System.Reflection.Assembly.Load)
                .Concat(AppDomain.CurrentDomain.GetAssemblies())
                .Where(loaded => !loaded.IsDynamic && !string.IsNullOrEmpty(loaded.Location))
                .Select(loaded => Path.GetDirectoryName(loaded.Location))
                .Distinct();
            foreach (var directory in directories)
            {
                resolver.AddSearchDirectory(directory);
            }
            return resolver;
        }

        // GREEN_ON_BASE(refactor): the base declares each of the listed types too.
        [Test]
        public void Given_TheSourcesOfTheCore_When_TheTypesTheyDeclareAreLookedUp_Then_EachIsReadFromTheAssembly()
        {
            // Arrange
            var read = CoreTypes().Select(SourceName).ToHashSet();

            // Act
            var unread = CoreSources().SelectMany(path => CoreLayeringTests.TypesDeclaredBy(path)
                .DefaultIfEmpty("no type")
                .Where(name => !read.Contains(name))
                .Select(name => $"{Path.GetFileName(path)}: {name}"));
            var undeclared = NeutralTypes.Where(name => !read.Contains(name));

            // Assert
            Assert.That(string.Join("\n", Unsourced().Concat(unread).Concat(undeclared)), Is.Empty);
        }

        [Test]
        public void Given_TheTypesOfTheCore_When_WhatTheyNameIsRead_Then_NoneNamesAUIToolkitType()
        {
            // Act
            var offenders = NamingUIToolkit(CoreTypes());

            // Assert
            Assert.That(string.Join("\n", Unsourced().Concat(offenders)), Is.Empty);
        }

        // MotionPlayback is let through because it still holds elements.
        [Test]
        public void Given_TheTypesOfTheCore_When_TheVelvetTypesTheyNameAreRead_Then_NoInternalOneNamesAUIToolkitType()
        {
            // Arrange
            var core = CoreTypes().ToHashSet();

            // Act
            var offenders = NamingAnInternalTypeOfTheHost(core)
                .Where(line => !line.EndsWith("." + nameof(MotionPlayback), StringComparison.Ordinal));

            // Assert
            Assert.That(string.Join("\n", Unsourced().Concat(offenders)), Is.Empty);
        }

        // A cast down to it would hold for a tree of this host alone.
        [Test]
        public void Given_TheTypesOfTheCore_When_WhatTheyNameIsRead_Then_NoneNamesTheContextWithTheHostsState()
        {
            // Act
            var offenders = CoreTypes()
                .Where(type => Named(type).Any(named => named.FullName == typeof(ReconcilerContext).FullName))
                .Select(type => type.FullName);

            // Assert
            Assert.That(string.Join("\n", Unsourced().Concat(offenders)), Is.Empty);
        }

        private static class NamesAPublicNode
        {
            internal static object? KeyOf(object node) => (node as BaseElementNode)?.Key;
        }

        private static class ReadsTheElementMemberOfOne
        {
            internal static bool HasRef(BaseElementNode node) => node.RefCallback != null;
        }

        private static class NamesAnInternalType
        {
            internal static bool Is(object value) => value is FiberNodePatcher;
        }

        private static class NamesAPublicElement
        {
            internal static bool Is(object value) => value is ParticlesElement;
        }

        private IEnumerable<string> OffendersAmong(params string[] plantedNames)
        {
            using var tests = ModuleDefinition.ReadModule(typeof(NeutralCoreTests).Assembly.Location,
                new ReaderParameters { AssemblyResolver = _resolver });
            var planted = plantedNames.Select(name => tests.GetType(typeof(NeutralCoreTests).FullName + "/" + name)).ToHashSet();
            return NamingUIToolkit(planted).Concat(NamingAnInternalTypeOfTheHost(planted))
                .Select(line => line.Split('/')[1]).ToList();
        }

        // GREEN_ON_BASE(construction): this fixture declares the rule and what it reads. Drop
        // `!MayBeNamed(named)` from NamingAnInternalTypeOfTheHost and this reddens.
        [Test]
        public void Given_ThreeTypesThatNameOneWithElementMembers_When_TheyAreRead_Then_TheOneThatNamesItsPublicTypeAlonePasses()
        {
            // Act
            var offenders = OffendersAmong(nameof(NamesAPublicNode), nameof(ReadsTheElementMemberOfOne), nameof(NamesAnInternalType));

            // Assert
            Assert.That(string.Join("\n", offenders), Is.EqualTo(
                "ReadsTheElementMemberOfOne names UnityEngine.UIElements.VisualElement\n"
                + "NamesAnInternalType names Velvet.FiberNodePatcher"));
        }

        // GREEN_ON_BASE(construction): this fixture declares the rule and what it reads. Drop
        // `!IsAnElement(type)` from MayBeNamed and this reddens.
        [Test]
        public void Given_ATypeThatNamesAPublicElementClass_When_ItIsRead_Then_ItIsAnOffender()
        {
            // Act
            var offenders = OffendersAmong(nameof(NamesAPublicElement));

            // Assert
            Assert.That(string.Join("\n", offenders), Is.EqualTo("NamesAPublicElement names Velvet.ParticlesElement"));
        }

        // What the compiler leaves no trace of in the assembly: a nameof, a constant, a using, a branch not compiled.
        [Test]
        public void Given_TheSourcesOfTheCore_When_TheirCodeIsRead_Then_NoneSpellsUIElements()
        {
            // Act
            var offenders = CoreSources()
                .Where(path => Regex.IsMatch(CoreLayeringTests.Redacted(path), @"\bUIElements\b"))
                .Select(Path.GetFileName);

            // Assert
            Assert.That(string.Join("\n", Unsourced().Concat(offenders)), Is.Empty);
        }

        private IEnumerable<TypeDefinition> CoreTypes()
        {
            var declared = CoreSources().SelectMany(CoreLayeringTests.TypesDeclaredBy).Concat(NeutralTypes).ToHashSet();
            return _runtime.Types.Where(type => declared.Contains(SourceName(type))).SelectMany(WithNested);
        }

        private static IEnumerable<string> CoreSources()
            => NeutralFolders.SelectMany(CoreLayeringTests.Sources).Concat(NeutralFiles.Select(PathOf).Where(File.Exists));

        private static string PathOf(string file) => Path.GetFullPath($"Packages/com.velvet.core/Runtime/{file}.cs");

        private static IEnumerable<string> Unsourced()
            => NeutralFolders.SelectMany(CoreLayeringTests.Unsourced)
                .Concat(NeutralFiles.Where(file => !File.Exists(PathOf(file))).Select(file => $"no Runtime/{file}.cs"));

        private static IEnumerable<string> NamingUIToolkit(IEnumerable<TypeDefinition> types)
            => types.SelectMany(type => Named(type)
                .Where(IsUIToolkit)
                .Select(named => $"{type.FullName} names {named.FullName}")).Distinct();

        private static IEnumerable<string> NamingAnInternalTypeOfTheHost(ICollection<TypeDefinition> types)
            => types.SelectMany(type => Named(type)
                .Select(OfVelvet)
                .Where(named => named != null && !types.Contains(named) && !MayBeNamed(named) && Named(named).Any(IsUIToolkit))
                .Select(named => $"{type.FullName} names {named!.FullName}")).Distinct();

        private static TypeDefinition? OfVelvet(TypeReference named)
            => named as TypeDefinition ?? (named.Scope.Name == typeof(V).Assembly.GetName().Name ? named.Resolve() : null);

        private static bool MayBeNamed(TypeDefinition type) => IsPublic(type) && !IsAnElement(type);

        private static bool IsAnElement(TypeDefinition type)
            => type.BaseType is { } parent && (IsUIToolkit(parent) || (OfVelvet(parent) is { } own && IsAnElement(own)));

        private static bool IsPublic(TypeDefinition type)
            => type.IsPublic || (type.IsNestedPublic && IsPublic(type.DeclaringType));

        private static string SourceName(TypeDefinition type) => type.Name.Split('`')[0];

        internal static IEnumerable<TypeDefinition> WithNested(TypeDefinition type)
            => type.NestedTypes.SelectMany(WithNested).Prepend(type);

        internal static bool IsUIToolkit(TypeReference type)
        {
            while (type.DeclaringType != null) type = type.DeclaringType;
            return type.Namespace == UIToolkit || type.Namespace.StartsWith(UIToolkit + ".", StringComparison.Ordinal);
        }

        internal static IEnumerable<TypeReference> Named(TypeDefinition type)
            => type.NestedTypes.Where(nested => nested.Name.StartsWith("<", StringComparison.Ordinal))
                .SelectMany(WithNested)
                .Prepend(type)
                .SelectMany(NamedByItself)
                .SelectMany(Parts);

        private static IEnumerable<TypeReference?> NamedByItself(TypeDefinition type)
            => type.Interfaces.Select(implemented => implemented.InterfaceType)
                .Append(type.BaseType)
                .Concat(type.GenericParameters.SelectMany(parameter => parameter.Constraints).Select(c => c.ConstraintType))
                .Concat(type.Fields.Select(field => field.FieldType))
                .Concat(type.Methods.SelectMany(NamedByMethod))
                .Concat(AttributedParts(type).SelectMany(part => part.CustomAttributes).SelectMany(NamedByAttribute));

        private static IEnumerable<ICustomAttributeProvider> AttributedParts(TypeDefinition type)
            => type.GenericParameters.Cast<ICustomAttributeProvider>()
                .Append(type)
                .Concat(type.Fields)
                .Concat(type.Properties)
                .Concat(type.Events)
                .Concat(type.Methods)
                .Concat(type.Methods.Select(method => method.MethodReturnType))
                .Concat(type.Methods.SelectMany(method => method.Parameters))
                .Concat(type.Methods.SelectMany(method => method.GenericParameters));

        private static IEnumerable<TypeReference?> NamedByAttribute(CustomAttribute attribute)
            => attribute.ConstructorArguments
                .Concat(attribute.Fields.Concat(attribute.Properties).Select(named => named.Argument))
                .SelectMany(NamedByArgument)
                .Append(attribute.AttributeType);

        private static IEnumerable<TypeReference?> NamedByArgument(CustomAttributeArgument argument)
            => argument.Value switch
            {
                TypeReference type => new[] { argument.Type, type },
                CustomAttributeArgument boxed => NamedByArgument(boxed),
                CustomAttributeArgument[] elements => elements.SelectMany(NamedByArgument).Append(argument.Type),
                _ => new[] { argument.Type },
            };

        private static IEnumerable<TypeReference?> NamedByMethod(MethodDefinition method)
        {
            var signature = NamedBySignature(method)
                .Concat(method.GenericParameters.SelectMany(parameter => parameter.Constraints).Select(c => c.ConstraintType));
            return !method.HasBody
                ? signature
                : signature
                    .Concat(method.Body.Variables.Select(variable => variable.VariableType))
                    .Concat(method.Body.ExceptionHandlers.Select(handler => handler.CatchType))
                    .Concat(method.Body.Instructions.SelectMany(NamedByInstruction));
        }

        private static IEnumerable<TypeReference?> NamedBySignature(MethodReference method)
            => method.Parameters.Select(parameter => parameter.ParameterType).Append(method.ReturnType);

        private static IEnumerable<TypeReference?> NamedByInstruction(Instruction instruction)
            => instruction.Operand switch
            {
                TypeReference type => new[] { type },
                FieldReference field => new[] { field.DeclaringType, field.FieldType },
                GenericInstanceMethod method => method.GenericArguments.Append(method.DeclaringType).Concat(NamedBySignature(method)),
                MethodReference method => NamedBySignature(method).Append(method.DeclaringType),
                _ => Array.Empty<TypeReference?>(),
            };

        // The types a reference is written with: an array's element, a generic's definition and arguments.
        private static IEnumerable<TypeReference> Parts(TypeReference? type)
            => type switch
            {
                null or GenericParameter => Array.Empty<TypeReference>(),
                GenericInstanceType generic => generic.GenericArguments.SelectMany(Parts).Append(generic.ElementType),
                TypeSpecification wrapped => Parts(wrapped.ElementType),
                _ => new[] { type },
            };
    }
}
