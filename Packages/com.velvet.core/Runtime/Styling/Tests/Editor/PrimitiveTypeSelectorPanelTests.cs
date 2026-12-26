using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that a stylesheet's type selector matches the elements the primitive factories create, as it matches
    /// one built by hand: alone, and as either side of a child or descendant selector.
    /// </summary>
    internal sealed class PrimitiveTypeSelectorPanelTests : PanelTestBase
    {
        private const string RuleSheet = "Packages/com.velvet.core/Runtime/Styling/Tests/Editor/PrimitiveTypeSelector.uss";

        protected override void LoadStyleSheets()
            => _window.rootVisualElement.styleSheets.Add(UnityEditor.AssetDatabase.LoadAssetAtPath<StyleSheet>(RuleSheet));

        private IResolvedStyle MountAndRead(string name)
        {
            _mounted = V.Mount(_window.rootVisualElement, V.Div(name: "div", children: new VNode[]
            {
                V.Label(name: "label", text: "label"),
                V.Button(name: "button", text: "button"),
                V.Div(className: "type-host", children: new VNode[] { V.Label(name: "child", text: "child") }),
                V.Button(className: "type-host", children: new VNode[]
                {
                    V.Div(children: new VNode[] { V.Label(name: "descendant", text: "descendant") }),
                }),
            }));
            var element = _window.rootVisualElement.Q<VisualElement>(name);
            ForcePanelUpdate(element.panel);
            return element.resolvedStyle;
        }

        [TestCase("div", 301f)]
        [TestCase("label", 302f)]
        [TestCase("button", 303f)]
        public void Given_ARuleNamingAPrimitivesType_When_TheFactorysElementIsStyled_Then_TheRuleMatchesIt(string name, float expected)
        {
            // Act
            var style = MountAndRead(name);

            // Assert
            Assert.That(style.maxWidth.value, Is.EqualTo(expected));
        }

        [TestCase("child", 201f)]
        [TestCase("descendant", 202f)]
        public void Given_ARuleNamingAnAncestorsType_When_ALabelUnderItIsStyled_Then_TheRuleMatchesTheLabel(string name, float expected)
        {
            // Act
            var style = MountAndRead(name);

            // Assert
            Assert.That(style.maxHeight.value, Is.EqualTo(expected));
        }
    }
}
