#nullable enable
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies how a <see cref="HostInstance"/> is told from another: by the object the host put in it, whatever that
    /// object says of its own equality.
    /// </summary>
    [TestFixture]
    internal sealed class HostInstanceTests
    {
        private sealed class EqualToAny
        {
            public override bool Equals(object? other) => true;

            public override int GetHashCode() => 1;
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

        // Two boxes of one instance are two objects, so an identity test or a table of objects that takes one never finds it.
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
