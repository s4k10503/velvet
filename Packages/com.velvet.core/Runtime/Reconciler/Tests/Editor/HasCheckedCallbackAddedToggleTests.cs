using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies <c>has-[:checked]:</c> against a toggle the application adds from a callback that runs inside one of
    /// Velvet's own child-list writes, which <c>:has()</c> matches like any other.
    /// </summary>
    [TestFixture]
    internal sealed class HasCheckedCallbackAddedToggleTests : PanelTestBase
    {
        // Stands in for a V.Custom<T> whose element builds part of itself as it attaches to a panel.
        internal sealed class AddsToggleAsItAttaches : VisualElement
        {
            private bool _added;

            public AddsToggleAsItAttaches()
                => RegisterCallback<AttachToPanelEvent>(_ =>
                {
                    if (_added) return;
                    _added = true;
                    Add(new Toggle { name = "late" });
                });
        }

        [Test]
        public void Given_AToggleAddedByAChildsAttachCallback_When_ItIsSetWithoutNotifying_Then_TheHasCheckedPayloadApplies()
        {
            // Arrange
            var mountPoint = _window.rootVisualElement;
            _mounted = V.Mount(mountPoint, V.Div(name: "card", className: "has-[:checked]:bg-mark", children: new VNode[]
            {
                V.Custom<AddsToggleAsItAttaches>(),
            }));
            var panel = mountPoint.panel;
            EditorPanelTestHelpers.DriveSchedulerOnce(panel);

            // Act
            mountPoint.Q<Toggle>("late").SetValueWithoutNotify(true);
            EditorPanelTestHelpers.DriveSchedulerOnce(panel);

            // Assert
            Assert.That(mountPoint.Q<VisualElement>("card").ClassListContains("bg-mark"), Is.True);
        }
    }
}
