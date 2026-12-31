using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that the overlay of a clipping element (<see cref="FaceBorderOverlay"/>) is repainted in the panel update
    /// that follows a change to what it shows, with no scheduler pass between: the panel's poll may have run in the pass
    /// that made the change.
    /// </summary>
    internal sealed class OverlayColourFrameTests : PanelTestBase
    {
        private static string s_parent;
        private static string s_child;
        private static StateUpdater<bool> s_setChanged;
        private static string s_changedParent;
        private static string s_changedChild;

        private int _paints;

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        [Component]
        private static VNode Render()
        {
            var (changed, setChanged) = Hooks.UseState(false);
            s_setChanged = setChanged;
            return V.Div(className: "w-[100px] h-[100px] " + (changed ? s_changedParent : s_parent), children: new VNode[]
            {
                V.Div(name: "child", className: "w-[40px] h-[40px] overflow-hidden " + (changed ? s_changedChild : s_child)),
                V.Div(className: "w-[40px] h-[20px]"),
            });
        }

        // The child of a mounted parent, its overlay settled and its paints counted from here.
        private VisualElement Mount(string parent, string child, string changedParent = null, string changedChild = null)
        {
            (s_parent, s_child) = (parent, child);
            (s_changedParent, s_changedChild) = (changedParent ?? parent, changedChild ?? child);
            _mounted = V.Mount(_window.rootVisualElement, V.Component(Render, key: "root"));
            var element = _window.rootVisualElement.Q<VisualElement>("child");
            var probe = new PanelPollProbe(element.panel);
            for (var i = 0; i < 5; i++)
            {
                ForcePanelUpdate(element.panel);
                probe.Tick(passes: 1);
            }
            ForcePanelUpdate(element.panel);
            _window.rootVisualElement.Q<VisualElement>(className: FaceBorderOverlay.MarkerClass).generateVisualContent +=
                _ => _paints++;
            _paints = 0;
            return element;
        }

        [TestCase("", "border-2 border-dashed border-[#ff0000]", "", "border-2 border-dashed border-[#0000ff]")]
        [TestCase("", "border-2 border-dashed border-red-500", "", "border-2 border-dashed border-blue-500")]
        [TestCase("", "border-2 border-dashed", "", "border-2 border-dotted")]
        [TestCase("", "shadow-[0_0_0_8px] shadow-red-500", "", "shadow-[0_0_0_8px] shadow-blue-500")]
        [TestCase("shadow-red-500", "shadow-[0_0_0_8px] shadow-inherit", "shadow-blue-500", "shadow-[0_0_0_8px] shadow-inherit")]
        [TestCase("divide-y-2 divide-dashed divide-red-500", "", "divide-y-2 divide-dashed divide-blue-500", "")]
        public void Given_AnOverlaidElement_When_APatchChangesWhatTheOverlayShows_Then_TheNextUpdatePaintsIt(
            string parent, string child, string changedParent, string changedChild)
        {
            // Arrange
            var element = Mount(parent, child, changedParent, changedChild);

            // Act
            s_setChanged.Invoke(true);
            _mounted.FlushStateForTest();
            ForcePanelUpdate(element.panel);

            // Assert
            Assert.That(_paints, Is.GreaterThan(0));
        }

        [TestCase("", "border-2 border-dashed border-red-500")]
        [TestCase("", "border-2 border-red-500 shadow-[0_0_0_8px]")]
        [TestCase("divide-y-2 divide-dashed divide-red-500", "")]
        public void Given_AnOverlaidElement_When_ADriverWritesItsBorderColour_Then_TheNextUpdatePaintsTheOverlay(
            string parent, string child)
        {
            // Arrange
            var element = Mount(parent, child);

            // Act
            StyleArbitraryValueResolver.ApplyDriven(element, new ArbitraryStyle(ArbitraryProperty.BorderColor, Color.blue));
            ForcePanelUpdate(element.panel);

            // Assert
            Assert.That(_paints, Is.GreaterThan(0));
        }

        [Test]
        public void Given_AnOverlaidShadowInheritingItsColour_When_OnlyItsParentsColourChanges_Then_TheNextUpdatePaintsTheOverlay()
        {
            // Arrange
            var element = Mount("shadow-red-500", "shadow-[0_0_0_8px] shadow-inherit");

            // Act
            BoxShadowSilhouette.RecordDeclaredColours(element.parent, new[] { "shadow-blue-500" });
            ForcePanelUpdate(element.panel);

            // Assert
            Assert.That(_paints, Is.GreaterThan(0));
        }

        [Test]
        public void Given_AnOverlaidElementWithItsNativeFace_When_ItsClassesChangeOutsideAPatch_Then_TheNextUpdatePaintsTheOverlay()
        {
            // Arrange — a solid border stays the element's own beside a shadow, so no face is stashed to be told.
            var element = Mount("", "border-2 border-red-500 shadow-[0_0_0_8px]");

            // Act
            SilhouetteFaceStash.NotifyClassesChanged(element);
            ForcePanelUpdate(element.panel);

            // Assert
            Assert.That(_paints, Is.GreaterThan(0));
        }
    }
}
