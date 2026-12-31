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
            using var reconciler = new Reconciler();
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

        [TestCase("abcd", "m", 0, "abcdefgh", "mabcdefgh")]
        [TestCase("abcd", "m", 2, "abcdefgh", "abmcdefgh")]
        [TestCase("abcd", "m", 4, "abcdefgh", "abcdmefgh")]
        [TestCase("abcde", "m", 0, "ce", "mce")]
        [TestCase("abcde", "m", 1, "ce", "mce")]
        [TestCase("abcde", "m", 3, "ce", "cme")]
        [TestCase("abcd", "m", 1, "xaybzcwd", "xamybzcwd")]
        [TestCase("abcde", "m", 2, "edcba", "medcba")]
        [TestCase("mabcd", "m", -1, "abcdefgh", "abcdefgh")]
        [TestCase("mabcde", "m", -1, "ce", "ce")]
        [TestCase("mabcd", "m", 4, "abcdefgh", "abcdmefgh")]
        [TestCase("abcmde", "m", 0, "ce", "mce")]
        [TestCase("abcde", "e", -1, "abcdefgh", "abcdfgh")]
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
    }
}
