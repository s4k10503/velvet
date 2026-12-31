#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies how a <see cref="HostInstance"/> is told from another: by the object the host put in it, whatever that
    /// object says of its own equality. Comparing one with null is refused at compile time.
    /// </summary>
    [TestFixture]
    internal sealed class HostInstanceTests
    {
        private sealed class EqualToAny
        {
            public override bool Equals(object? other) => true;

            public override int GetHashCode() => 1;
        }

        private sealed class HashedByItsContent
        {
            internal int Content;

            public override int GetHashCode() => Content;
        }

        [Test]
        public void Given_AnInstanceInATable_When_OneAroundAnotherObjectThatSaysItIsEqualIsLookedUp_Then_ItIsNotFound()
        {
            // Arrange
            var table = new HashSet<HostInstance> { new(new EqualToAny()) };

            // Act
            var found = table.Contains(new HostInstance(new EqualToAny()));

            // Assert
            Assert.That(found, Is.False);
        }

        [Test]
        public void Given_AnInstanceInATable_When_ItsObjectChangesWhatItHashesTo_Then_ItIsStillFound()
        {
            // Arrange
            var content = new HashedByItsContent();
            var table = new HashSet<HostInstance> { new(content) };

            // Act
            content.Content = 1;

            // Assert
            Assert.That(table.Contains(new HostInstance(content)), Is.True);
        }

        [Test]
        public void Given_TwoInstancesAroundObjectsThatSayTheyAreEqual_When_TheyAreCompared_Then_TheyDiffer()
        {
            // Arrange
            var one = new HostInstance(new EqualToAny());
            var other = new HostInstance(new EqualToAny());

            // Act
            var same = one == other;

            // Assert
            Assert.That(same, Is.False);
        }

        [Test]
        public void Given_AnInstanceComparedWithNull_When_TheOperatorsItBindsToAreRead_Then_EachRefusesToCompile()
        {
            // Arrange
            var literal = typeof(HostInstance.NullLiteral);
            var operators = typeof(HostInstance).GetMethods(BindingFlags.Public | BindingFlags.Static);

            // Act
            var refusing = operators
                .Where(method => method.GetParameters().Any(parameter => parameter.ParameterType == literal)
                    && method.GetCustomAttribute<ObsoleteAttribute>() is { IsError: true })
                .Select(method => method.Name + (method.GetParameters()[0].ParameterType == literal ? " null first" : " null last"));

            // Assert
            Assert.That(refusing, Is.EquivalentTo(new[]
            {
                "op_Equality null first", "op_Equality null last", "op_Inequality null first", "op_Inequality null last",
            }));
        }

        // An identity test against a boxed instance, or its look-up in a table of elements, matches nothing.
        [Test]
        public void Given_TheRuntimeAssembly_When_ItsMethodsAreRead_Then_NoneBoxesAnInstance()
        {
            // Arrange
            using var runtime = ModuleDefinition.ReadModule(typeof(V).Assembly.Location);
            var methods = runtime.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody).ToList();

            // Act
            var boxing = methods
                .Where(method => method.Body.Instructions.Any(instruction => instruction.OpCode == OpCodes.Box
                    && instruction.Operand is TypeReference { FullName: "Velvet." + nameof(HostInstance) }))
                .Select(method => method.FullName);

            // Assert
            Assert.That(string.Join("\n", boxing), Is.Empty, "pass the element, or its Value");
        }
    }
}
