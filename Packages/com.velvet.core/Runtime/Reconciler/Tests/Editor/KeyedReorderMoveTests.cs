#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies which rows a keyed reorder moves, what a moved row keeps, and that what follows the order of the rows
    /// follows a move.
    /// </summary>
    [TestFixture]
    internal sealed class KeyedReorderMoveTests : PanelTestBase
    {
        private static StateUpdater<string> s_setOrder;
        private static ComponentFiber? s_list;
        private static string s_first = "";
        private static Func<string, VNode> s_rowOf = null!;
        private static Func<VNode[], VNode> s_in = null!;

        protected override void LoadStyleSheets()
            => _window.rootVisualElement.styleSheets.Add(
                AssetDatabase.LoadAssetAtPath<StyleSheet>("Packages/com.velvet.core/Runtime/Styles/StyleUtilities.uss"));

        [Component]
        private static VNode Row(string name) => V.Label(name: name, text: name);

        [Component(Compiler = false)]
        private static VNode List()
        {
            s_list = FiberAmbientStack.Current;
            var (order, setOrder) = Hooks.UseState(s_first);
            s_setOrder = setOrder;
            return s_in(order.Select(static letter => s_rowOf(letter.ToString())).ToArray());
        }

        private void Mount(string order, Func<string, VNode> rowOf, Func<VNode[], VNode>? within = null)
        {
            (s_first, s_rowOf, s_in) = (order, rowOf, within ?? (static rows => V.Fragment(children: rows)));
            _mounted = V.Mount(_window.rootVisualElement, V.Component(List));
        }

        private static VNode LabelOf(string name) => V.Label(name: name, text: name, key: name);

        // The names of the rows taken out of their place from here on, and "sort" for each time all are put in order at once.
        private sealed class Moves<TChange> : IMoves
        {
            private readonly List<string> _into = new();
            private readonly object _removed = EngineMember.HierarchyRemovedFromParent.ResolveField()!.GetValue(null);
            private readonly object _sorted = EngineMember.HierarchyChildrenReordered.ResolveField()!.GetValue(null);

            public List<string> Hear(IPanel panel)
            {
                var add = EngineMember.PanelHierarchyChangedAdd.ResolveMethod()!;
                Action<VisualElement, TChange, IReadOnlyList<VisualElement>?> on = On;
                add.Invoke(panel, new object[] { Delegate.CreateDelegate(add.GetParameters()[0].ParameterType, this, on.Method) });
                return _into;
            }

            private void On(VisualElement element, TChange change, IReadOnlyList<VisualElement>? context)
            {
                if (_removed.Equals(change)) _into.Add(element.name);
                else if (_sorted.Equals(change)) _into.Add("sort");
            }
        }

        private interface IMoves
        {
            List<string> Hear(IPanel panel);
        }

        private List<string> MountAndHearMoves(Func<string, VNode> rowOf)
        {
            Mount("abcdef", rowOf);
            var change = EngineMember.HierarchyRemovedFromParent.ResolveField()!.FieldType;
            return ((IMoves)Activator.CreateInstance(typeof(Moves<>).MakeGenericType(change))).Hear(_window.rootVisualElement.panel);
        }

        [Test]
        public void Given_SixRows_When_TheSecondAndTheFifthSwap_Then_OnlyTheyMove([Values] bool ofComponents)
        {
            // Arrange
            var moved = MountAndHearMoves(ofComponents ? name => V.Component(Row, name, key: name) : LabelOf);

            // Act
            s_setOrder.Invoke("aecdbf");
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(moved, Is.EquivalentTo(new[] { "b", "e" }));
        }

        [Test]
        public void Given_SixRows_When_ATimeSlicedRenderSwapsTwo_Then_OnlyTheyMove()
        {
            // Arrange
            var moved = MountAndHearMoves(LabelOf);

            // Act
            s_setOrder.Invoke("aecdbf");
            s_list!.FlushStateWithTinyBudgetForTest();
            s_list!.DrainTimeSlicedReconcileForTest();

            // Assert
            Assert.That(moved, Is.EquivalentTo(new[] { "b", "e" }));
        }

        // GREEN_ON_BASE(characterization): the base moves the rows React moves, and here no fewer would do.
        // Dropping the `longest.Count <= staying.Count` return of ChildElementPlacement.MoveTheFewest reddens it.
        [Test]
        public void Given_SixRows_When_TwoNeighboursSwap_Then_TheOneReactMovesMoves()
        {
            // Arrange
            var moved = MountAndHearMoves(LabelOf);

            // Act
            s_setOrder.Invoke("acbdef");
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(moved, Is.EqualTo(new[] { "b" }));
        }

        // The first moves the row by itself, and the second sorts.
        [TestCase("aecdbf")]
        [TestCase("fedcba")]
        public void Given_ARowHalfWayThroughATransition_When_AReorderMovesIt_Then_TheTransitionGoesOn(string order)
        {
            // Arrange
            Mount("abcdef", LabelOf);
            var panel = _window.rootVisualElement.panel;
            var now = 1.0;
            EditorPanelTestHelpers.SetPanelTimeFunction(panel, () => now);
            var row = _window.rootVisualElement.Q("b");
            row.style.transitionProperty = new List<StylePropertyName> { "opacity" };
            row.style.transitionDuration = new List<TimeValue> { new(10f, TimeUnit.Second) };
            row.style.transitionTimingFunction = new List<EasingFunction> { new(EasingMode.Linear) };
            row.style.opacity = 1f;
            ForcePanelUpdate(panel);
            row.style.opacity = 0f;
            ForcePanelUpdate(panel);
            now = 6.0;
            EditorPanelTestHelpers.DriveAnimationsOnce(panel);

            // Act
            s_setOrder.Invoke(order);
            _mounted.FlushStateForTest();
            ForcePanelUpdate(panel);

            // Assert
            Assert.That(row.resolvedStyle.opacity, Is.EqualTo(0.5f).Within(0.01f));
        }

        [TestCase("aecdbf")]
        [TestCase("fedcba")]
        public void Given_ARowThatCapturedAPointer_When_AReorderMovesIt_Then_ItKeepsThePointer(string order)
        {
            // Arrange
            Mount("abcdef", LabelOf);
            var row = _window.rootVisualElement.Q("b");
            row.CapturePointer(PointerId.mousePointerId);

            // Act
            s_setOrder.Invoke(order);
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(row.HasPointerCapture(PointerId.mousePointerId), Is.True);
        }

        private static VNode RowIn(string kind, string name)
        {
            switch (kind)
            {
                case "ends": return V.Label(name: name, key: name, className: "h-[10px] first:opacity-10 last:opacity-20 odd:ml-[4px] even:ml-[9px]");
                case "peer": return V.Button(name: name, key: name, enabled: name != "c", className: (name == "c" ? "peer " : "") + "h-[10px] peer-disabled:opacity-50");
                case "overlap": return V.Label(name: name, key: name, className: "h-[20px] mt-[-15px]");
                case "layer": return V.Label(name: name, key: name, className: name is "b" or "d" ? "h-[10px] z-10" : "h-[10px]");
                case "clip": return V.Label(name: name, key: name, className: name is "b" or "d" ? "h-[10px] clip-path-[circle(50%)]" : "h-[10px]");
                case "ring": return V.Label(name: name, key: name, className: name is "b" or "d" ? "h-[10px] ring-2" : "h-[10px]");
                case "presence": return V.Motion(name: name, key: name, className: "h-[10px]", enterOnMount: false);
                default: return V.Label(name: name, key: name, className: "h-[10px]");
            }
        }

        private static VNode ContainerIn(string kind, VNode[] rows)
        {
            switch (kind)
            {
                case "gap": return V.Div(className: "flex-col gap-2", children: rows);
                case "divide": return V.Div(className: "flex-col divide-y-2", children: rows);
                case "grid": return V.Div(className: "grid grid-cols-2 gap-1 w-[200px]", children: rows);
                case "presence": return V.Div(children: new VNode[] { V.AnimatePresence(children: rows, initial: false) });
                default: return V.Div(className: "pt-[40px]", children: rows);
            }
        }

        private void Settle()
        {
            for (var i = 0; i < 3; i++)
            {
                ForcePanelUpdate(_window.rootVisualElement.panel);
                EditorPanelTestHelpers.DriveSchedulerOnce(_window.rootVisualElement.panel);
            }
            ForcePanelUpdate(_window.rootVisualElement.panel);
        }

        // Where each row is, what its place among the others gives it, and which row a pointer at its middle meets.
        private string Look(string order)
        {
            var root = _window.rootVisualElement;
            return string.Join("\n", order.Select(letter =>
            {
                var row = root.Q(letter.ToString());
                var (at, style) = (row.worldBound, row.resolvedStyle);
                return $"{letter} {at.x:0} {at.y:0} {at.width:0} {at.height:0} opacity {style.opacity:0.00}"
                    + $" margin {style.marginLeft:0} {style.marginTop:0} {style.marginRight:0} {style.marginBottom:0}"
                    + $" border {style.borderTopWidth:0} {style.borderBottomWidth:0} picks {root.panel.Pick(at.center)?.name}";
            }));
        }

        // GREEN_ON_BASE(characterization): on the base the rows around an exiting one are moved by taking them out.
        // Having ChildListWrites.Move place a row one further on reddens it.
        [Test]
        public void Given_ARowExitingInAPresence_When_TheRowsOnEitherSideSwap_Then_ItKeepsItsPlaceBetweenThem()
        {
            // Arrange
            Mount("abcdef", name => RowIn("presence", name), rows => ContainerIn("presence", rows));
            Settle();

            // Act
            s_setOrder.Invoke("aedbf");
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(string.Concat(_window.rootVisualElement.Q("a").parent.Children().Select(row => row.name)), Is.EqualTo("aecdbf"));
        }

        // GREEN_ON_BASE(characterization): on the base a moved row leaves the panel and comes back, and ends as a new one would.
        // Having ChildListWrites.Move place a row one further on reddens it.
        [Test]
        public void Given_Rows_When_AReorderMovesSome_Then_TheyLookAsIfTheyHadBeenMountedInThatOrder(
            [Values("ends", "gap", "divide", "grid", "peer", "overlap", "layer", "clip", "ring", "presence")] string kind,
            [Values("aecdbf", "fedcba", "dafbec", "gebahd")] string order)
        {
            // Arrange
            Mount(order, name => RowIn(kind, name), rows => ContainerIn(kind, rows));
            Settle();
            var expected = Look(order);
            _mounted.Dispose();
            Mount("abcdef", name => RowIn(kind, name), rows => ContainerIn(kind, rows));
            Settle();

            // Act
            s_setOrder.Invoke(order);
            _mounted.FlushStateForTest();
            Settle();

            // Assert
            Assert.That(Look(order), Is.EqualTo(expected));
        }
    }
}
