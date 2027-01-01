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
    /// Fails when a type declared under <c>Runtime/Core</c> names UI Toolkit: a type of its namespace, or a Velvet type
    /// that itself names one. What a type names is read from the compiled assembly: its bases, fields, signatures,
    /// attributes, locals and instructions, and those of the types the compiler generated inside it.
    /// </summary>
    [TestFixture]
    internal sealed class NeutralCoreTests
    {
        private const string UIToolkit = "UnityEngine.UIElements";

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

        // GREEN_ON_BASE(refactor): only who can call the helpers this reads with changed.
        [Test]
        public void Given_TheSourcesOfTheCore_When_TheTypesTheyDeclareAreLookedUp_Then_EachIsReadFromTheAssembly()
        {
            // Arrange
            var read = CoreTypes().Select(SourceName).ToHashSet();

            // Act
            var unread = CoreLayeringTests.Sources("Core").SelectMany(path => CoreLayeringTests.TypesDeclaredBy(path)
                .DefaultIfEmpty("no type")
                .Where(name => !read.Contains(name))
                .Select(name => $"{Path.GetFileName(path)}: {name}"));

            // Assert
            Assert.That(string.Join("\n", CoreLayeringTests.Unsourced("Core").Concat(unread)), Is.Empty);
        }

        // GREEN_ON_BASE(refactor): only who can call the helpers this reads with changed.
        [Test]
        public void Given_TheTypesOfTheCore_When_WhatTheyNameIsRead_Then_NoneNamesAUIToolkitType()
        {
            // Act
            var offenders = CoreTypes().SelectMany(type => Named(type)
                .Where(IsUIToolkit)
                .Select(named => $"{type.FullName} names {named.FullName}"));

            // Assert
            Assert.That(string.Join("\n", CoreLayeringTests.Unsourced("Core").Concat(offenders.Distinct())), Is.Empty);
        }

        // VisualElement is let through because MotionPlayback still holds one.
        // GREEN_ON_BASE(refactor): only who can call the helpers this reads with changed.
        [Test]
        public void Given_TheTypesOfTheCore_When_TheVelvetTypesTheyNameAreRead_Then_NoneNamesAUIToolkitTypeButVisualElement()
        {
            // Arrange
            var core = CoreTypes().ToHashSet();

            // Act
            var offenders = core.SelectMany(type => Named(type)
                .OfType<TypeDefinition>()
                .Where(named => !core.Contains(named))
                .Where(named => Named(named).Any(second => IsUIToolkit(second) && second.FullName != UIToolkit + ".VisualElement"))
                .Select(named => $"{type.FullName} names {named.FullName}"));

            // Assert
            Assert.That(string.Join("\n", CoreLayeringTests.Unsourced("Core").Concat(offenders.Distinct())), Is.Empty);
        }

        // What the compiler leaves no trace of in the assembly: a nameof, a constant, a using, a branch not compiled.
        // GREEN_ON_BASE(refactor): only who can call the helpers this reads with changed.
        [Test]
        public void Given_TheSourcesOfTheCore_When_TheirCodeIsRead_Then_NoneSpellsUIElements()
        {
            // Act
            var offenders = CoreLayeringTests.Sources("Core")
                .Where(path => Regex.IsMatch(CoreLayeringTests.Redacted(path), @"\bUIElements\b"))
                .Select(Path.GetFileName);

            // Assert
            Assert.That(string.Join("\n", CoreLayeringTests.Unsourced("Core").Concat(offenders)), Is.Empty);
        }

        private IEnumerable<TypeDefinition> CoreTypes()
        {
            var declared = CoreLayeringTests.Sources("Core").SelectMany(CoreLayeringTests.TypesDeclaredBy).ToHashSet();
            return _runtime.Types.Where(type => declared.Contains(SourceName(type))).SelectMany(WithNested);
        }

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
