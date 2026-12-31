#nullable enable
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that the rows a <c>V.Suspense</c> keeps, hidden, where the render of its children is given up are placed by
    /// where they stood and not by what that render had put in their place.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenPrimaryRowStayPanelTests : PanelTestBase
    {
        private static readonly VelvetTaskCompletionSource<int> s_pending = new();
        private static StateUpdater<bool> s_setFlipped;

        [Component(Compiler = false)]
        private static VNode Reader(bool waits)
        {
            Hooks.Use(() => waits ? s_pending.Task : VelvetTask.FromResult(0), waits);
            return V.Label(text: "reader");
        }

        [Component(Compiler = false)]
        private static VNode LosesItsRow(bool lost) => lost ? null : V.Label(text: "row");

        // The render that suspends has LosesItsRow stand ahead of the row that stays, with no row of its own to be placed by.
        [Component(Compiler = false)]
        private static VNode ASuspenseBehindARowThatComes()
        {
            var (flipped, setFlipped) = Hooks.UseState(false);
            s_setFlipped = setFlipped;
            var still = V.Label(key: "still", name: "still");
            var loses = V.Component(LosesItsRow, flipped, key: "loses");
            var reader = V.Component(Reader, flipped, key: "reader");
            return V.Div(children: new VNode[]
            {
                flipped ? V.Label(key: "comes") : null,
                V.Suspense(key: "s", fallback: V.Label(text: "-"),
                    children: flipped ? new VNode[] { loses, still, reader } : new VNode[] { still, loses, reader }),
            });
        }

        // GREEN_ON_BASE(characterization): the base keeps the longest run of rows that stand in order, which this row is in.
        // Drop `_commit.ForgetUnitsFrom(_rows, _ctx.Pass.Around);` and the row is taken out and put back.
        [Test]
        public void Given_ChildrenThatChangeOrderAndSuspend_When_TheSuspenseHidesTheOnesItShowed_Then_TheirFirstRowStaysAttached()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Component(ASuspenseBehindARowThatComes));
            _mounted.FlushEffectsForTest();
            var detached = 0;
            _window.rootVisualElement.Q<Label>("still").RegisterCallback<DetachFromPanelEvent>(_ => detached++);

            // Act
            s_setFlipped.Invoke(true);
            _mounted.FlushStateForTest();

            // Assert
            Assert.That(detached, Is.Zero);
        }
    }
}
