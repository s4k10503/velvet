using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    // An element's teardown sweeps the tables recorded as holding it, so an entry no write recorded stays behind and
    // ghosts onto the pooled element's next use, and a record no removal withdrew holds the element for the life of
    // the context.
    [TestFixture]
    internal sealed class ElementSideTableSweepTests
    {
        private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private ReconcilerContext _context = null!;
        private VisualElement _element = null!;

        [SetUp]
        public void SetUp()
        {
            _context = new ReconcilerContext();
            _element = new VisualElement();
        }

        [TearDown]
        public void TearDown() => _context.MarkDisposed();

        private static bool IsSideTable(PropertyInfo property)
            => property.PropertyType.IsGenericType
               && property.PropertyType.GetGenericTypeDefinition() is var table
               && (table == typeof(ElementSideTable<>) || table == typeof(InstanceSideTable<>));

        private object KeyIn(IDictionary table)
            => table.GetType().GetGenericTypeDefinition() == typeof(InstanceSideTable<>) ? _element.AsInstance() : _element;

        private IEnumerable<(string Name, IDictionary Table)> SideTables()
            => _context.StatePropertiesForTest()
                .Where(state => IsSideTable(state.Property))
                .Select(state => (state.Property.Name, (IDictionary)state.Property.GetValue(state.Owner)!))
                .Append((nameof(FiberFontScope.Families), (IDictionary)_context.Host.Styling.FontScope.Families));

        private int RecordedElements()
        {
            var tables = typeof(ReconcilerContext).GetField("_pureElementSideTables", Instance)!.GetValue(_context)!;
            return ((IDictionary)tables.GetType().GetField("_held", Instance)!.GetValue(tables)!).Count;
        }

        // GREEN_ON_BASE(refactor): the base sweeps the same tables and holds none of them on a host section.
        // Reading the context alone in SideTables reddens it through the count, and an Enroll left out of
        // StylingState by name.
        [Test]
        public void Given_AnElementInEverySideTable_When_ItIsTornDown_Then_NoneStillHoldsIt()
        {
            // Arrange
            var tables = SideTables().ToList();
            foreach (var (_, table) in tables)
            {
                var value = table.GetType().GetGenericArguments()[0];
                table[KeyIn(table)] = value.IsValueType ? Activator.CreateInstance(value) : null;
            }

            // Act
            _context.ClearElementSideTables(_element);
            var holding = tables.Where(entry => entry.Table.Contains(KeyIn(entry.Table))).Select(entry => entry.Name).ToList();

            // Assert — the count rides along, since a derivation that found no table would find none holding.
            Assert.That(tables.Count >= 39 ? string.Join(",", holding) : "tables not found", Is.Empty);
        }

        [Test]
        public void Given_AnEntryWrittenByAdd_When_ItsElementIsTornDown_Then_TheTableDropsIt()
        {
            // Arrange
            _context.PinnedGhosts.Add(_element, new object());

            // Act
            _context.ClearElementSideTables(_element);

            // Assert
            Assert.That(_context.PinnedGhosts.ContainsKey(_element), Is.False);
        }

        [Test]
        public void Given_AnEntryWrittenByTryAdd_When_ItsElementIsTornDown_Then_TheTableDropsIt()
        {
            // Arrange
            _context.StackingParents.TryAdd(_element, true);

            // Act
            _context.ClearElementSideTables(_element);

            // Assert
            Assert.That(_context.StackingParents.ContainsKey(_element), Is.False);
        }

        [Test]
        public void Given_AnElementsOnlyEntry_When_ItIsRemoved_Then_TheElementIsNoLongerRecorded()
        {
            // Arrange
            _context.Host.Styling.TextRawText[_element] = "a";

            // Act
            _context.Host.Styling.TextRawText.Remove(_element);

            // Assert
            Assert.That(RecordedElements(), Is.Zero);
        }

        [Test]
        public void Given_AnElementInTwoTables_When_OneEntryIsRemoved_Then_TeardownStillDropsTheOther()
        {
            // Arrange
            _context.Host.Styling.TextRawText[_element] = "a";
            _context.Host.Styling.TextNodeElements[_element] = true;
            _context.Host.Styling.TextRawText.Remove(_element);

            // Act
            _context.ClearElementSideTables(_element);

            // Assert
            Assert.That(_context.Host.Styling.TextNodeElements.ContainsKey(_element), Is.False);
        }

        [Test]
        public void Given_AnElementsOnlyEntry_When_ItsTableIsCleared_Then_TheElementIsNoLongerRecorded()
        {
            // Arrange
            _context.Host.Paint.SkewDriven[_element] = (1f, 1f);

            // Act
            _context.Host.Paint.SkewDriven.Clear();

            // Assert
            Assert.That(RecordedElements(), Is.Zero);
        }

        [Test]
        public void Given_ATornDownElement_When_TheRecordIsRead_Then_TheElementIsNoLongerRecorded()
        {
            // Arrange
            _context.Host.Styling.TextRawText[_element] = "a";

            // Act
            _context.ClearElementSideTables(_element);

            // Assert
            Assert.That(RecordedElements(), Is.Zero);
        }

        [Test]
        public void Given_AContextHoldingEntries_When_AllSideTablesAreCleared_Then_NoElementIsRecorded()
        {
            // Arrange
            _context.Host.Styling.TextRawText[_element] = "a";

            // Act
            _context.ClearAllSideTables();

            // Assert
            Assert.That(RecordedElements(), Is.Zero);
        }

        [Test]
        public void Given_EveryRecordBitTaken_When_AnotherTableIsEnrolled_Then_ItIsRefused()
        {
            // Arrange
            var tables = new ElementSideTables();
            for (var i = 0; i < 64; i++) tables.Enroll(new ElementSideTable<bool>());

            // Act
            TestDelegate enroll = () => tables.Enroll(new ElementSideTable<bool>());

            // Assert
            Assert.That(enroll, Throws.InvalidOperationException);
        }
    }
}
