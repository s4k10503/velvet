using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins <c>StyleInheritedTransition.Longhands</c> to the inherited longhands the engine animates, other than those
    /// <c>StyleTransitionBehavior.LandedAtOnce</c> lands, read from the engine itself.
    /// </summary>
    internal sealed class InheritedTransitionLonghandSetTests : PanelTestBase
    {
        private const BindingFlags Internal = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
            | BindingFlags.Instance;

        private static string[] Sorted(System.Collections.Generic.IEnumerable<string> names)
            => names.OrderBy(name => name, StringComparer.Ordinal).ToArray();

        [Test]
        public void Given_TheInheritedPropertiesTheEngineAnimates_When_ThoseLandedAtOnceAreSetAside_Then_TheRestAreFollowed()
        {
            // Arrange
            var engine = typeof(VisualElement).Assembly;
            var util = engine.GetType("UnityEngine.UIElements.StyleSheets.StylePropertyUtil", throwOnError: true);
            var animatable = ((IEnumerable)util.GetField("s_AnimatableProperties", Internal)!.GetValue(null))
                .Cast<object>().ToHashSet();
            var names = (IDictionary)util.GetField("s_IdToName", Internal)!.GetValue(null);
            var ids = engine.GetType("UnityEngine.UIElements.StyleSheets.StylePropertyId", throwOnError: true);
            var inherited = engine.GetType("UnityEngine.UIElements.InheritedData", throwOnError: true)
                .GetFields(Internal).Where(field => !field.IsStatic)
                .Select(field => Enum.Parse(ids, field.Name, ignoreCase: true));

            // Act
            var expected = Sorted(inherited.Where(animatable.Contains)
                .Select(id => (string)names[id])
                .Where(name => !StyleTransitionBehavior.LandedAtOnce.Contains(name)));

            // Assert
            Assert.That(Sorted(StyleInheritedTransition.Longhands.Select(longhand => longhand.Name)),
                Is.EqualTo(expected));
        }
    }
}
