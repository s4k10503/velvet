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

        private IEnumerable<(string Name, IDictionary Table)> SideTables()
            => _context.StatePropertiesForTest()
                .Where(state => IsSideTable(state.Property))
                .Select(state => (state.Property.Name, (IDictionary)state.Property.GetValue(state.Owner)!))
                .Append((nameof(FiberFontScope.Families), (IDictionary)_context.Host.Styling.FontScope.Families))
                // RelationalSourceSet.DropDeparted takes the sources' entries out, so the sweep is not to.
                .Where(entry => !Released().Contains(entry.Item2)
                    && !ReferenceEquals(entry.Item2, _context.Host.Styling.RelationalVariantSources));

        private ElementSideTables Enrolled()
            => (ElementSideTables)typeof(RuntimeContext).GetField("_elementSideTables", Instance)!.GetValue(_context)!;

        private List<object> Released()
            => ((List<(IElementSideTable Table, TeardownStage Stage)>)typeof(ElementSideTables).GetField("_tables", Instance)!
                    .GetValue(Enrolled())!)
                .Where(static enrolled => enrolled.Stage != TeardownStage.Dropped)
                .Select(static enrolled => (object)enrolled.Table).ToList();

        private int RecordedElements()
            => ((IDictionary)typeof(ElementSideTables).GetField("_records", Instance)!.GetValue(Enrolled())!).Count;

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
                table[_element] = value.IsValueType ? Activator.CreateInstance(value) : null;
            }

            // Act
            _context.ClearElementSideTables(_element.AsInstance());
            var holding = tables.Where(entry => entry.Table.Contains(_element)).Select(entry => entry.Name).ToList();

            // Assert — the count rides along, since a derivation that found no table would find none holding.
            Assert.That(tables.Count >= 39 ? string.Join(",", holding) : "tables not found", Is.Empty);
        }

        [Test]
        public void Given_AnEntryWrittenByAdd_When_ItsElementIsTornDown_Then_TheTableDropsIt()
        {
            // Arrange
            _context.Host.ZLayers.PinnedGhosts.Add(_element, new object());

            // Act
            _context.ClearElementSideTables(_element.AsInstance());

            // Assert
            Assert.That(_context.Host.ZLayers.PinnedGhosts.ContainsKey(_element), Is.False);
        }

        [Test]
        public void Given_AnEntryWrittenByTryAdd_When_ItsElementIsTornDown_Then_TheTableDropsIt()
        {
            // Arrange
            _context.Host.ZLayers.StackingParents.TryAdd(_element, true);

            // Act
            _context.ClearElementSideTables(_element.AsInstance());

            // Assert
            Assert.That(_context.Host.ZLayers.StackingParents.ContainsKey(_element), Is.False);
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
            _context.ClearElementSideTables(_element.AsInstance());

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
            _context.ClearElementSideTables(_element.AsInstance());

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

        // GREEN_ON_BASE(characterization): the base's tables enumerate what they hold.
        // Ending the enumeration at Count, which leaves out the places given up, reddens it.
        [Test]
        public void Given_ATableWhoseFirstEntryWasRemoved_When_ItsKeysAreRead_Then_TheLastIsAmongThem()
        {
            // Arrange
            var last = new VisualElement();
            _context.Host.Styling.TextRawText[_element] = "a";
            _context.Host.Styling.TextRawText[new VisualElement()] = "b";
            _context.Host.Styling.TextRawText[last] = "c";

            _context.Host.Styling.TextRawText.Remove(_element);

            // Act
            var keys = new List<VisualElement>();
            foreach (var key in _context.Host.Styling.TextRawText.Keys) keys.Add(key);

            // Assert
            Assert.That(keys, Does.Contain(last));
        }

        // GREEN_ON_BASE(characterization): the base's tables and its record of them grow with what they hold.
        // Keeping the links at their first length reddens it.
        [Test]
        public void Given_ManyElementsInTwoTables_When_EachIsRead_Then_EachHasItsOwnEntries()
        {
            // Arrange
            var elements = Enumerable.Range(0, 100).Select(_ => new VisualElement()).ToList();
            for (var i = 0; i < elements.Count; i++)
            {
                _context.Host.Styling.TextRawText[elements[i]] = "raw" + i;
                _context.Host.Motion.MotionChildLabel[elements[i]] = "label" + i;
            }

            // Act
            var read = elements.Select(element => _context.Host.Styling.TextRawText[element] + _context.Host.Motion.MotionChildLabel[element]);

            // Assert
            Assert.That(read, Is.EqualTo(Enumerable.Range(0, 100).Select(i => "raw" + i + "label" + i)));
        }

        // GREEN_ON_BASE(characterization): the base puts an entry back by its element alone.
        // Keeping the torn-down element's record reddens it.
        [Test]
        public void Given_ATornDownElementsRecordTakenByAnother_When_ItsEntryIsPutBack_Then_EachHasItsOwn()
        {
            // Arrange
            var table = _context.Host.Styling.TextRawText;
            var next = new VisualElement();
            table[_element] = "first";
            _context.ClearElementSideTables(_element.AsInstance());
            table[next] = "next";

            // Act
            ((IWalkLogged<VisualElement, string>)table).Write(_element, true, "first");

            // Assert
            Assert.That(table[_element] + " " + table[next], Is.EqualTo("first next"));
        }

        // Keyed by a parent, a tree, a panel root or a Portal's target or row, weak, or taken down by a step that reads
        // more than its own entry.
        private static readonly string[] s_mapsOfTheirOwn =
        {
            nameof(LayoutIdState.LayoutIdBoxParents), nameof(LayoutIdState.LayoutIdPendingSettles),
            nameof(LayoutIdState.LayoutIdProjections), nameof(LayoutIdState.LayoutIdFrames),
            nameof(FocusState.FocusScopeBindings), nameof(FocusState.ChainedPlaceholders), nameof(FocusState.ChainedHostRoots),
            nameof(FocusState.AppendedPlaceholders), nameof(FocusState.NavigatorAttachments), "_stackedVariantsByTarget",
            nameof(PanelState.WorldSpaceBindings), nameof(PanelState.SamePanelPortalBridges), "_portalRowFamilies",
            nameof(ZLayerState.ZLayerCandidates), nameof(ElementsState.VirtualListControllers),
            nameof(MotionState.PresenceDescendantExitPlans),
        };

        // PointerEventsAnchors is outside it: a set of what the next walk visits, not something an element holds.
        // Making another of them a Dictionary<VisualElement, ...> again reddens it. Those of OccupantState are no side tables: an
        // entry of theirs goes where the element it names is retired.
        [Test]
        public void Given_TheHostSections_When_TheirFieldsAreRead_Then_NoneIsAMapOfItsOwnKeyedByElement()
        {
            // Act
            var keyed = typeof(UIToolkitHostContext).GetFields(Instance)
                .Where(static section => section.FieldType != typeof(OccupantState))
                .SelectMany(static section => section.FieldType.GetFields(Instance | BindingFlags.Public))
                .Where(static field => field.FieldType.GetGenericArguments() is var of && of.Length > 1 && of[0] == typeof(VisualElement))
                .Select(static field => field.Name).Where(static name => !s_mapsOfTheirOwn.Any(map => name == map || name == $"<{map}>k__BackingField"));

            // Assert
            Assert.That(string.Join(", ", keyed), Is.Empty);
        }

        // GREEN_ON_BASE(characterization): the base looks for an entry in the one table it is asked of.
        // Taking out whatever entry the element's record names first reddens it.
        [Test]
        public void Given_AnElementInAnotherTable_When_ItIsRemovedFromOneItIsNotIn_Then_NothingIsRemoved()
        {
            // Arrange
            _context.Host.Styling.TextRawText[_element] = "raw";
            _context.Host.Styling.TextRawText[new VisualElement()] = "other";
            _context.Host.Motion.MotionChildLabel[new VisualElement()] = "label";

            // Act
            var removed = _context.Host.Motion.MotionChildLabel.Remove(_element);

            // Assert
            Assert.That(removed, Is.False);
        }

        // GREEN_ON_BASE(characterization): the base's sweep knows nothing of a table whose entries are released.
        // Sweeping every table a record names reddens it.
        [Test]
        public void Given_AnElementInReleasedTablesToo_When_ThePureOnesAreSwept_Then_TheOthersKeepTheirEntries()
        {
            // Arrange
            _context.Host.Styling.GapManipulators[_element] = null!;
            _context.Host.Styling.TextRawText[_element] = "raw";
            _context.Host.Styling.DivideManipulators[_element] = null!;

            // Act
            _context.ClearElementSideTables(_element.AsInstance());

            // Assert
            Assert.That((_context.Host.Styling.GapManipulators.ContainsKey(_element) ? "gap " : "")
                + (_context.Host.Styling.DivideManipulators.ContainsKey(_element) ? "divide" : ""), Is.EqualTo("gap divide"));
        }

        // Releasing in the order the record names the tables reddens it.
        [Test]
        public void Given_EntriesWrittenInAnotherOrder_When_TheirStageIsReleased_Then_TheyGoInTheOrderOfTheTables()
        {
            // Arrange
            var released = new List<string>();
            var tables = new ElementSideTables();
            var byName = new[] { "a", "b", "c" }.ToDictionary(static name => name, static _ => new ElementSideTable<string>());
            foreach (var table in byName.Values) tables.Enroll(table, TeardownStage.Paint, (_, _, value) => released.Add(value));
            foreach (var name in new[] { "b", "c", "a" }) byName[name][_element] = name;

            // Act
            tables.Release(_context, _element, TeardownStage.Paint);

            // Assert
            Assert.That(released, Is.EqualTo(new[] { "a", "b", "c" }));
        }

        // Releasing whatever stage a table is of reddens it.
        [Test]
        public void Given_AnEntryOfALaterStage_When_AnEarlierOneIsReleased_Then_ItStaysHeld()
        {
            // Arrange
            var tables = new ElementSideTables();
            var earlier = new ElementSideTable<string>();
            var later = new ElementSideTable<string>();
            tables.Enroll(later, TeardownStage.Drivers, static (_, _, _) => { });
            tables.Enroll(earlier, TeardownStage.Paint, static (_, _, _) => { });
            earlier[_element] = "earlier";
            later[_element] = "later";

            // Act
            tables.Release(_context, _element, TeardownStage.Paint);

            // Assert
            Assert.That(later.ContainsKey(_element), Is.True);
        }

        // Reading the record once for the whole stage reddens it.
        [Test]
        public void Given_AReleaseThatDropsALaterEntry_When_TheStageIsReleased_Then_ThatOneIsNotReleased()
        {
            // Arrange
            var released = new List<string>();
            var tables = new ElementSideTables();
            var first = new ElementSideTable<string>();
            var second = new ElementSideTable<string>();
            tables.Enroll(first, TeardownStage.Paint, (_, element, value) =>
            {
                released.Add(value);
                second.Remove(element);
            });
            tables.Enroll(second, TeardownStage.Paint, (_, _, value) => released.Add(value));
            first[_element] = "first";
            second[_element] = "second";

            // Act
            tables.Release(_context, _element, TeardownStage.Paint);

            // Assert
            Assert.That(released, Is.EqualTo(new[] { "first" }));
        }
    }
}
