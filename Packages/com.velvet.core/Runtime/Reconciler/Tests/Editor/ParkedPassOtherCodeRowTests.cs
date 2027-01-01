using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins where a time-sliced render leaves the children of an element whose child list other code changes between two
    /// of its slices, whichever two they are. The orders are what React 19.2.3's commit makes of the changed list.
    /// </summary>
    [TestFixture]
    internal sealed class ParkedPassOtherCodeRowTests
    {
        private const double TinyBudgetMs = 1e-6;

        private static VNode[] Letters(string letters)
            => letters.Where(letter => letter != 'm').Select(letter => (VNode)V.Div(name: letter.ToString(), key: letter.ToString())).ToArray();

        // Puts the child named after row at the index, one of other code's where the element holds none by that name, or
        // takes it out where the index is below zero.
        private static void Change(VisualElement container, string row, int index)
        {
            var child = container.Children().FirstOrDefault(at => at.name == row) ?? new VisualElement { name = row };
            child.RemoveFromHierarchy();
            if (index >= 0) container.Insert(index, child);
        }

        // The letters alone, or in the first child of an element, which the walk is through with ahead of the others.
        private static VNode[] Tree(string letters, bool inAChild)
            => inAChild ? new VNode[] { V.Div(key: "box", children: Letters(letters)), V.Div(key: "1"), V.Div(key: "2"), V.Div(key: "3") } : Letters(letters);

        // Null once the render ends in fewer slices than that.
        private static string RowsAfterAChangeBehind(
            int slices, bool inAChild, string before, string row, int index, string after)
        {
            var root = new VisualElement();
            using var reconciler = HostReconciler.Create();
            reconciler.Reconcile(root, Array.Empty<VNode>(), Tree(before, inAChild));
            var container = inAChild ? root[0] : root;
            if (before.Contains('m')) Change(container, "m", before.IndexOf('m'));
            reconciler.Reconcile(root, Tree(before, inAChild), Tree(after, inAChild), TinyBudgetMs);
            for (var slice = 1; slice < slices && reconciler.HasPendingWork; slice++) reconciler.ContinueReconcile(TinyBudgetMs);
            if (!reconciler.HasPendingWork) return null;
            Change(container, row, index);
            while (reconciler.HasPendingWork) reconciler.ContinueReconcile(TinyBudgetMs);
            return string.Concat(container.Children().Select(child => child.name));
        }

        // GREEN_ON_BASE(characterization): the base moves the rows React moves, in a render that parks as in any other.
        // Dropping the call of ChildListWrites.MoveWhatAReorderLeft reddens the three that end in "aecdb".
        [TestCase("abcd", "m", 0, "abcdefgh", "mabcdefgh")]
        [TestCase("abcd", "m", 2, "abcdefgh", "abmcdefgh")]
        [TestCase("abcd", "m", 4, "abcdefgh", "abcdmefgh")]
        [TestCase("abcde", "m", 0, "ce", "mce")]
        [TestCase("abcde", "m", 1, "ce", "mce")]
        [TestCase("abcde", "m", 3, "ce", "cme")]
        [TestCase("abcd", "m", 1, "xaybzcwd", "xamybzcwd")]
        [TestCase("abcde", "m", 2, "edcba", "medcba")]
        [TestCase("abcde", "m", 3, "aecdb", "amecdb")]
        [TestCase("abcde", "m", 4, "aecdb", "amecdb")]
        [TestCase("abcde", "m", 5, "aecdb", "aemcdb")]
        [TestCase("mabcd", "m", -1, "abcdefgh", "abcdefgh")]
        [TestCase("mabcde", "m", -1, "ce", "ce")]
        [TestCase("mabcd", "m", 4, "abcdefgh", "abcdmefgh")]
        [TestCase("abcmde", "m", 0, "ce", "mce")]
        [TestCase("abcde", "e", -1, "abcdefgh", "abcdfgh")]
        [TestCase("abcde", "b", -1, "abcdefgh", "acdefgh")]
        [TestCase("abcde", "b", -1, "ce", "ce")]
        [TestCase("abcde", "b", -1, "edcba", "edcba")]
        public void Given_ARenderParkedBetweenSlices_When_OtherCodeChangesTheChildList_Then_TheRowsStandWhereReactPutsThem(
            string before, string row, int index, string after, string expected)
        {
            // Act
            var shown = new List<string>();
            foreach (var inAChild in new[] { false, true })
            {
                for (var slices = 1; RowsAfterAChangeBehind(slices, inAChild, before, row, index, after) is { } rows; slices++) shown.Add(rows);
            }

            // Assert
            Assert.That(shown.Distinct(), Is.EqualTo(new[] { expected }));
        }

        private static VNode[] Labels(string letters, Action onCleanup, string className = null)
            => letters.Select(letter => (VNode)V.Label(className: letter == 'a' ? className : null, name: letter.ToString(), key: letter.ToString(),
                refCallback: letter == 'a' ? _ => onCleanup : null)).ToArray();

        // Has other code take the label of the first key into an element of its own while the render that removes it is parked.
        private static VisualElement MoveIntoAPanelOfItsOwn(
            Reconciler reconciler, VisualElement root, string rows, Action onCleanup, string className = null)
        {
            var before = Labels(rows, onCleanup, className);
            reconciler.Reconcile(root, Array.Empty<VNode>(), before);
            var panel = new VisualElement();
            reconciler.Reconcile(root, before, Labels("bcdef", () => { }), TinyBudgetMs);
            panel.Add(root.Q("a"));
            while (reconciler.HasPendingWork) reconciler.ContinueReconcile(TinyBudgetMs);
            return panel;
        }

        [TestCase("")]
        [TestCase("clip-path-[circle(50%)]")]
        public void Given_ALabelOtherCodeTookIntoAnElementOfItsOwnWhileItsRemovalWasParked_When_ANewLabelIsRendered_Then_TheElementKeepsIt(
            string className)
        {
            // Arrange
            var root = new VisualElement();
            using var reconciler = HostReconciler.Create();
            var panel = MoveIntoAPanelOfItsOwn(reconciler, root, "abcdef", () => { }, className);

            // Act
            reconciler.Reconcile(root, Labels("bcdef", () => { }), Labels("bcdefgh", () => { }));

            // Assert
            Assert.That(string.Concat(panel.Children().Select(child => child.name)), Is.EqualTo("a"));
        }

        [TestCase("abcdef")]
        [TestCase("a")]
        public void Given_ALabelWhoseRemovalIsParked_When_OtherCodeTakesItIntoAnElementOfItsOwnAndTheRenderEnds_Then_ItsRefIsCleanedUp(
            string rows)
        {
            // Arrange
            var root = new VisualElement();
            using var reconciler = HostReconciler.Create();
            var cleaned = 0;

            // Act
            MoveIntoAPanelOfItsOwn(reconciler, root, rows, () => cleaned++);

            // Assert
            Assert.That(cleaned, Is.EqualTo(1));
        }
    }
}
