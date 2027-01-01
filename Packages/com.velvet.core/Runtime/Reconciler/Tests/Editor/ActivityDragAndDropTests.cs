#nullable enable
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what a V.Activity does to a drag: a droppable it hides is no target, one it shows again is registered last, and
    /// a dragged item it hides ends the drag, as one that unmounts does.
    /// </summary>
    internal sealed class ActivityDragAndDropTests
    {
        private static readonly List<string?> s_ended = new();
        private static string s_offered = "";
        private static int s_cancelled;
        private static StateUpdater<bool> s_hideItem;
        private static StateUpdater<bool> s_hideSlot;

        private HeadlessEditorPanelHost _host = null!;
        private MountedTree? _mounted;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            s_ended.Clear();
            s_offered = "";
            s_cancelled = 0;
        }

        [TearDown]
        public void TearDown()
        {
            _mounted?.Dispose();
            _mounted = null;
            _host.Dispose();
        }

        // "slot", in an Activity of its own, and "other" share a rect the item reaches 150px to the right.
        [Component(Compiler = false)]
        private static VNode Scene((bool WithOther, VisualElement? Portal) options)
        {
            var (item, hideItem) = Hooks.UseState(false);
            var (slot, hideSlot) = Hooks.UseState(false);
            (s_hideItem, s_hideSlot) = (hideItem, hideSlot);
            const string Place = "absolute left-[150px] top-[0px] w-[100px] h-[100px]";
            return V.DndContext(
                onDragEnd: static drop => s_ended.Add(drop.Over?.Id),
                onDragCancel: static _ => s_cancelled++,
                collisionDetection: static (in DndCollisionQuery query) =>
                {
                    s_offered = string.Join(",", query.Droppables.Select(static offered => offered.Id));
                    return DndCollisions.RectIntersection(in query);
                },
                activation: new DragActivation(Distance: 4f),
                className: "w-[300px] h-[300px]",
                children: new VNode?[]
                {
                    V.Activity(item ? ActivityMode.Hidden : ActivityMode.Visible, new VNode[]
                    {
                        V.Draggable("item", name: "item", className: "absolute left-[0px] top-[0px] w-[50px] h-[50px]"),
                    }, key: "item"),
                    V.Activity(slot ? ActivityMode.Hidden : ActivityMode.Visible, new VNode?[]
                    {
                        options.Portal is { } target
                            ? V.Div(children: new VNode[]
                            {
                                V.Portal(target, new[] { Slot(Place) }),
                                V.Droppable("behind", key: "behind", className: Place),
                            })
                            : Slot(Place),
                    }, key: "slot"),
                    options.WithOther ? V.Droppable("other", key: "other", name: "other", className: Place) : null,
                });
        }

        private static VNode Slot(string place) => V.Droppable("slot", key: "slot", whileDragActiveClass: "live", name: "slot", className: place);

        private void Mount(bool withOther = false, VisualElement? portal = null)
        {
            _mounted = V.Mount(_host.Root, V.Component(Scene, (withOther, portal), key: "root"));
            EditorPanelTestHelpers.ForcePanelUpdate(_host.Panel);
        }

        private void Set(StateUpdater<bool> setter, bool value)
        {
            setter.Invoke(value);
            _mounted!.FlushStateForTest();
            _mounted!.FlushEffectsForTest();
            EditorPanelTestHelpers.ForcePanelUpdate(_host.Panel);
        }

        private void DragOverTheSlot()
        {
            var item = _host.Root.Q<VisualElement>("item")!;
            item.SendPointerDownEvent(new Vector2(10, 10));
            item.SendPointerMoveEvent(new Vector2(20, 10));
            item.SendPointerMoveEvent(new Vector2(190, 20));
        }

        private void Drop() => _host.Root.Q<VisualElement>("item")!.SendPointerUpEvent(new Vector2(190, 20));

        [Test]
        public void Given_ADroppableAnActivityHides_When_AnItemIsDragged_Then_ItIsNotMarkedAsATarget()
        {
            // Arrange
            Mount();
            Set(s_hideSlot, true);

            // Act
            DragOverTheSlot();

            // Assert
            Assert.That(_host.Root.Q<VisualElement>("slot")!.ClassListContains("live"), Is.False);
        }

        [Test]
        public void Given_AnItemOverADroppable_When_AnActivityHidesTheDroppableAndTheItemIsDropped_Then_ThereIsNoTarget()
        {
            // Arrange
            Mount();
            DragOverTheSlot();

            // Act
            Set(s_hideSlot, true);
            Drop();

            // Assert
            Assert.That(s_ended, Is.EqualTo(new string?[] { null }));
        }

        [Test]
        public void Given_ADraggedItem_When_AnActivityHidesIt_Then_TheDragIsCancelledAndDropsNowhere()
        {
            // Arrange
            Mount();
            DragOverTheSlot();

            // Act
            Set(s_hideItem, true);
            EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            Drop();

            // Assert
            Assert.That(s_cancelled + " cancelled, " + s_ended.Count + " ended", Is.EqualTo("1 cancelled, 0 ended"));
        }

        [Test]
        public void Given_TwoDroppables_When_AnActivityHidesAndShowsTheFirst_Then_ItIsOfferedLast()
        {
            // Arrange
            Mount(withOther: true);
            Set(s_hideSlot, true);
            Set(s_hideSlot, false);

            // Act
            DragOverTheSlot();

            // Assert
            Assert.That(s_offered, Is.EqualTo("other,slot"));
        }

        [Test]
        public void Given_ADroppableInAPortalAheadOfAnother_When_AnActivityHidesAndShowsBoth_Then_TheyKeepTheirOrder()
        {
            // Arrange
            var target = new VisualElement();
            _host.Root.Add(target);
            Mount(portal: target);
            Set(s_hideSlot, true);
            Set(s_hideSlot, false);

            // Act
            DragOverTheSlot();

            // Assert
            Assert.That(s_offered, Is.EqualTo("slot,behind"));
        }
    }
}
