#nullable enable
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    /// <summary>
    /// Fails when a type of the test renderer names a UI Toolkit type, as <see cref="NeutralCoreTests"/> reads what a type
    /// names. The types are those of the renderer's namespace.
    /// </summary>
    [TestFixture]
    internal sealed class TestRendererNeutralityTests
    {
        private static readonly string[] Parts =
        {
            typeof(TestNode).FullName!, typeof(TestHost).FullName!, typeof(TestRows).FullName!, typeof(TestHostScheduler).FullName!,
            typeof(TestFrameClock).FullName!, typeof(TestRenderer).FullName!,
        };

        private static List<string> UIToolkitNamesIn(string assembly, string @namespace)
        {
            using var resolver = NeutralCoreTests.LoadedAssemblies();
            using var module = ModuleDefinition.ReadModule(assembly, new ReaderParameters { AssemblyResolver = resolver });
            return module.Types.Where(type => type.Namespace == @namespace)
                .SelectMany(NeutralCoreTests.WithNested)
                .SelectMany(type => NeutralCoreTests.Named(type)
                    .Where(NeutralCoreTests.IsUIToolkit)
                    .Select(named => $"{type.FullName} names {named.FullName}"))
                .Distinct()
                .ToList();
        }

        [Test]
        public void Given_TheTypesOfTheTestRenderer_When_WhatTheyNameIsRead_Then_NoneNamesAUIToolkitType()
        {
            // Arrange
            var elsewhere = Parts.Where(part => !part.StartsWith("Velvet.TestUtilities.Rendering.")).Select(part => "not read: " + part);

            // Act
            var offenders = UIToolkitNamesIn(typeof(TestRenderer).Assembly.Location, "Velvet.TestUtilities.Rendering");

            // Assert
            Assert.That(string.Join("\n", elsewhere.Concat(offenders)), Is.Empty);
        }

        [Test]
        public void Given_ATypeThatNamesAnElementInItsBodyAlone_When_ItsNamespaceIsRead_Then_ItIsFound()
        {
            // Act
            var found = UIToolkitNamesIn(typeof(ElementNamingControl.InABody).Assembly.Location, "ElementNamingControl");

            // Assert
            Assert.That(found, Is.EqualTo(new[] { "ElementNamingControl.InABody names " + typeof(VisualElement).FullName }));
        }
    }
}

namespace ElementNamingControl
{
    internal static class InABody
    {
        internal static object Make() => new VisualElement();
    }
}
