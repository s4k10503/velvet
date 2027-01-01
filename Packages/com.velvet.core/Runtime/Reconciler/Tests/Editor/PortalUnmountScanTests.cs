using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that an update removing many sibling Portals costs the same per Portal from one count of them to the
    /// next, read as counts over that update at three counts: how often the target the Portals share is read, how often
    /// the Portals' rows are looked up, and how often the Portals' records are. A cost per Portal that grows with the count
    /// shows as a difference between consecutive counts that grows too. And that it writes the slots of no component the
    /// Portals hold.
    /// </summary>
    [TestFixture]
    internal sealed class PortalUnmountScanTests
    {
        private const int Step = 12;

        private static int s_initial;
        private static StateUpdater<int> s_setCount;
        private static VisualElement s_target;
        private static int s_rowHashes;

        // Counts every read of the target's content container, whoever makes it; the row model's are the ones
        // ChildListWrites.ContentOf makes.
        private sealed class CountedTarget : VisualElement
        {
            public int Reads;

            public override VisualElement contentContainer
            {
                get
                {
                    Reads++;
                    return this;
                }
            }
        }

        // A Portal's row, counting each lookup of it that hashes it through its own GetHashCode; CountedRowLookups counts the
        // ones that hash the instance it is in.
        private sealed class CountedRow : VisualElement
        {
            public override int GetHashCode()
            {
                s_rowHashes++;
                return base.GetHashCode();
            }

            public override bool Equals(object obj) => ReferenceEquals(this, obj);
        }

        private sealed class CountedRowLookups : IEqualityComparer<HostInstance>
        {
            public bool Equals(HostInstance x, HostInstance y) => x == y;

            public int GetHashCode(HostInstance instance)
            {
                if (instance.Value is CountedRow) s_rowHashes++;
                return instance.GetHashCode();
            }
        }

        private sealed class CountedLookups<T> : IEqualityComparer<T>
        {
            public int Hashes;

            public bool Equals(T x, T y) => EqualityComparer<T>.Default.Equals(x, y);

            public int GetHashCode(T obj)
            {
                Hashes++;
                return EqualityComparer<T>.Default.GetHashCode(obj);
            }
        }

        [SetUp]
        public void SetUp() => FiberStrictMode.Enabled = false;

        [Component(Compiler = false)]
        private static VNode Child() => V.Label(text: "c");

        [Component(Compiler = false)]
        private static VNode SiblingPortals()
        {
            var (count, setCount) = Hooks.UseState(s_initial);
            s_setCount = setCount;
            var portals = new VNode[count];
            for (var i = 0; i < count; i++)
            {
                portals[i] = V.Portal(s_target, children: new VNode[] { V.Custom<CountedRow>() }, key: "p" + i);
            }
            return V.Div(children: portals);
        }

        // The ref on the element holding the Portals is what keeps a removal's walk going past the Portals it finds
        // (DeletionCommit.TakeDownLeaving), to their rows.
        [Component(Compiler = false)]
        private static VNode SiblingPortalsUnderARef()
        {
            var (count, setCount) = Hooks.UseState(s_initial);
            s_setCount = setCount;
            var portals = new VNode[count];
            for (var i = 0; i < count; i++)
            {
                portals[i] = V.Portal(s_target, children: new VNode[] { V.Custom<CountedRow>() }, key: "p" + i);
            }
            return V.Div(refCallback: _ => () => { }, children: portals);
        }

        // The component beside the Portals is what takes the container's reconcile off the flat diff.
        [Component(Compiler = false)]
        private static VNode SiblingPortalsBesideAComponent()
        {
            var (count, setCount) = Hooks.UseState(s_initial);
            s_setCount = setCount;
            var children = new VNode[count + 1];
            for (var i = 0; i < count; i++)
            {
                children[i] = V.Portal(s_target, children: new VNode[] { V.Label(text: "p") }, key: "p" + i);
            }
            children[count] = V.Component(Child, key: "beside");
            return V.Div(children: children);
        }

        // With no component beside the Portals the flat diff removes them one at a time.
        [Component(Compiler = false)]
        private static VNode SiblingPortalsHoldingAComponentAlone()
        {
            var (count, setCount) = Hooks.UseState(s_initial);
            s_setCount = setCount;
            var portals = new VNode[count];
            for (var i = 0; i < count; i++)
            {
                portals[i] = V.Portal(s_target, children: new VNode[] { V.Component(Child, key: "c") }, key: "p" + i);
            }
            return V.Div(children: portals);
        }

        // Each Portal in an element of its own, whose reconcile is what removes it.
        [Component(Compiler = false)]
        private static VNode PortalsInElementsOfTheirOwn()
        {
            var (count, setCount) = Hooks.UseState(s_initial);
            s_setCount = setCount;
            var elements = new VNode[s_initial];
            for (var i = 0; i < s_initial; i++)
            {
                elements[i] = V.Div(key: "d" + i, children: new VNode[]
                {
                    i < count
                        ? V.Portal(s_target, children: new VNode[] { V.Component(Child, key: "c"), V.Custom<CountedRow>() }, key: "p")
                        : null,
                });
            }
            return V.Div(children: elements);
        }

        // No Portal: the update takes out the row the component stands behind.
        [Component(Compiler = false)]
        private static VNode ComponentBehindARow()
        {
            var (count, setCount) = Hooks.UseState(s_initial);
            s_setCount = setCount;
            return V.Div(children: new VNode[]
            {
                count > 0 ? V.Label(text: "r", key: "r") : null,
                V.Component(Child, key: "c"),
            });
        }

        [Component(Compiler = false)]
        private static VNode Empty() => null;

        // The label is what the empty component stands in front of: a row of its own Portal.
        [Component(Compiler = false)]
        private static VNode SiblingPortalsHoldingAnEmptyComponent()
        {
            var (count, setCount) = Hooks.UseState(s_initial);
            s_setCount = setCount;
            var portals = new VNode[count + 1];
            for (var i = 0; i < count; i++)
            {
                portals[i] = V.Portal(s_target, children: new VNode[]
                {
                    V.Component(Empty, key: "e"),
                    V.Label(text: "p"),
                }, key: "p" + i);
            }
            portals[count] = V.Component(Child, key: "beside");
            return V.Div(children: portals);
        }

        // What the update removing every Portal of host, mounted with count of them, adds to read. arrange is handed the
        // mounted tree before the count is taken.
        private static int CountedWhileUnmounting(
            Func<VNode> host, int count, VisualElement target, Func<int> read, Action<MountedTree> arrange)
        {
            s_initial = count;
            s_target = target;
            // A pooled deletion's tables hash a lookup only once an entry has been put in them, so each count starts with no
            // instance that another one, or another fixture, left.
            EmptyPool<DeletionCommit>();
            EmptyPool<DeletionPlan>();
            using var mounted = V.Mount(new VisualElement(), V.Component(host));
            mounted.DrainForTest();
            arrange(mounted);
            var before = read();
            s_setCount.Invoke(0);
            mounted.DrainForTest();
            return read() - before;
        }

        private static void EmptyPool<T>()
        {
            var pool = typeof(T).GetField("s_pool", BindingFlags.Static | BindingFlags.NonPublic);
            ((Stack<T>)pool.GetValue(null)).Clear();
        }

        private static int TargetReadsWhileUnmounting(int count)
        {
            var target = new CountedTarget();
            return CountedWhileUnmounting(SiblingPortals, count, target, () => target.Reads, _ => { });
        }

        private static int RowLookupsWhileUnmounting(int count)
            => CountedWhileUnmounting(SiblingPortals, count, new VisualElement(), () => s_rowHashes, CountRowLookups);

        private static int RowLookupsUnderARefWhileUnmounting(int count)
            => CountedWhileUnmounting(SiblingPortalsUnderARef, count, new VisualElement(), () => s_rowHashes, CountRowLookups);

        private static int RowLookupsInElementsOfTheirOwnWhileUnmounting(int count)
            => CountedWhileUnmounting(PortalsInElementsOfTheirOwn, count, new VisualElement(), () => s_rowHashes, CountRowLookups);

        // Puts a counting table in place of each one the pass keeps by instance. One made within the pass is not counted.
        private static void CountRowLookups(MountedTree mounted)
        {
            var pass = mounted.Root.Reconciler.Context.Pass;
            foreach (var owner in new object[] { pass, pass.Turns })
            {
                foreach (var field in owner.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                {
                    if (!field.FieldType.IsGenericType || field.FieldType.GetGenericArguments()[0] != typeof(HostInstance)) continue;
                    var kind = field.FieldType.GetGenericTypeDefinition();
                    if (kind != typeof(HashSet<>) && kind != typeof(Dictionary<,>)) continue;
                    if (field.GetValue(owner) is not { } table) continue;
                    field.SetValue(owner, Activator.CreateInstance(field.FieldType, table, new CountedRowLookups()));
                }
            }
        }

        // The Portals' records are read through a table keyed by placeholder.
        private static int RecordLookupsWhileUnmounting(int count)
        {
            var lookups = new CountedLookups<HostInstance>();
            var swapped = false;
            var counted = CountedWhileUnmounting(SiblingPortalsBesideAComponent, count, new VisualElement(), () => lookups.Hashes,
                mounted => swapped = Swap(mounted.Root.Reconciler.Context.PortalState, "_map", lookups));
            return swapped ? counted : -1;
        }

        // Each write of a component's slots looks the component up in the journal's table of them.
        private static int SlotWritesWhileUnmounting(Func<VNode> host, int count)
        {
            var lookups = new CountedLookups<ComponentFiber>();
            var swapped = false;
            var counted = CountedWhileUnmounting(host, count, new VisualElement(), () => lookups.Hashes, mounted =>
            {
                swapped = Swap(JournalWrites(mounted), "Slots", lookups);
                // The journal then records the writes made while the pass applies too.
                mounted.Root.Reconciler.Context.Pass.Journal.NotePark();
            });
            return swapped ? counted : -1;
        }

        private static object JournalWrites(MountedTree mounted)
        {
            var journal = mounted.Root.Reconciler.Context.Pass.Journal;
            return journal.GetType().GetField("_writes", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(journal);
        }

        private static int TargetReadsWithEmptyComponentsWhileUnmounting(int count)
        {
            var target = new CountedTarget();
            return CountedWhileUnmounting(SiblingPortalsHoldingAnEmptyComponent, count, target, () => target.Reads, _ => { });
        }

        // Puts a table counting its lookups in place of the one owner's private field holds, entries and all; false where
        // there is no owner or it has no such field.
        private static bool Swap<T>(object owner, string name, CountedLookups<T> lookups)
        {
            FieldInfo field = null;
            for (var type = owner?.GetType(); type != null && field == null; type = type.BaseType)
            {
                field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            }
            if (field == null) return false;
            var table = (IDictionary)Activator.CreateInstance(field.FieldType, lookups);
            foreach (DictionaryEntry entry in (IDictionary)field.GetValue(owner)) table.Add(entry.Key, entry.Value);
            field.SetValue(owner, table);
            return true;
        }

        // How much the count grows faster from the second count to the third than from the first to the second: zero
        // for a count that is the same per Portal. A count that did not grow from the first to the second measured
        // nothing per Portal, and reads as a value zero never equals.
        private static int GrowthOfTheGrowth(Func<int, int> measure)
        {
            var first = measure(Step);
            var second = measure(2 * Step);
            var third = measure(3 * Step);
            return second > first ? third - second - (second - first) : int.MinValue;
        }

        // GREEN_ON_BASE(refactor): the base reads the target as often per Portal at each count too, through static calls on
        // elements where this reads it through HostRows.
        [Test]
        public void Given_SiblingPortalsOnOneTarget_When_AnUpdateRemovesThemAll_Then_TheTargetIsReadAsOftenPerPortalAtThreeCounts()
        {
            // Arrange
            Func<int, int> reads = TargetReadsWhileUnmounting;

            // Act
            var growth = GrowthOfTheGrowth(reads);

            // Assert
            Assert.That(growth, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(refactor): the base counted these lookups by element; counted by HostInstance as well, its rows are
        // looked up as often per Portal at each count too.
        [Test]
        public void Given_SiblingPortalsOnOneTarget_When_AnUpdateRemovesThemAll_Then_TheirRowsAreLookedUpAsOftenPerPortalAtThreeCounts()
        {
            // Arrange
            Func<int, int> lookups = RowLookupsWhileUnmounting;

            // Act
            var growth = GrowthOfTheGrowth(lookups);

            // Assert
            Assert.That(growth, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(refactor): the base counted these lookups by element; counted by HostInstance as well, its rows are
        // looked up as often per Portal at each count too.
        [Test]
        public void Given_SiblingPortalsUnderAnElementWithARef_When_AnUpdateRemovesThemAll_Then_TheirRowsAreLookedUpAsOftenPerPortalAtThreeCounts()
        {
            // Arrange
            Func<int, int> lookups = RowLookupsUnderARefWhileUnmounting;

            // Act
            var growth = GrowthOfTheGrowth(lookups);

            // Assert
            Assert.That(growth, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(refactor): the base keeps the Portals' records in the same table, which this leaves as it is.
        [Test]
        public void Given_SiblingPortalsBesideAComponent_When_AnUpdateRemovesThePortals_Then_TheirRecordsAreLookedUpAsOftenPerPortalAtThreeCounts()
        {
            // Arrange
            Func<int, int> lookups = RecordLookupsWhileUnmounting;

            // Act
            var growth = GrowthOfTheGrowth(lookups);

            // Assert
            Assert.That(growth, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(refactor): the base reads the target as often per Portal at each count too, through static calls on
        // elements where this reads it through HostRows.
        [Test]
        public void Given_SiblingPortalsHoldingAnEmptyComponentEachBesideAComponent_When_AnUpdateRemovesThePortals_Then_TheTargetIsReadAsOftenPerPortalAtThreeCounts()
        {
            // Arrange
            Func<int, int> reads = TargetReadsWithEmptyComponentsWhileUnmounting;

            // Act
            var growth = GrowthOfTheGrowth(reads);

            // Assert
            Assert.That(growth, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(refactor): the base counted these lookups by element; counted by HostInstance as well, its rows are
        // looked up as often per Portal at each count too.
        [Test]
        public void Given_PortalsInElementsOfTheirOwn_When_AnUpdateRemovesThemAll_Then_TheirRowsAreLookedUpAsOftenPerPortalAtThreeCounts()
        {
            // Arrange
            Func<int, int> lookups = RowLookupsInElementsOfTheirOwnWhileUnmounting;

            // Act
            var growth = GrowthOfTheGrowth(lookups);

            // Assert
            Assert.That(growth, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(refactor): the base holds each Portal's components in a container of the Portal's own too, which
        // no other Portal's removal moves. Red where they are held on the target they share.
        [Test]
        public void Given_SiblingPortalsHoldingAComponentEach_When_AnUpdateRemovesThemAll_Then_NoComponentsSlotsAreWritten()
        {
            // Arrange
            Func<VNode> host = SiblingPortalsHoldingAComponentAlone;

            // Act
            var writes = SlotWritesWhileUnmounting(host, 3 * Step);

            // Assert
            Assert.That(writes, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(refactor): the base holds each Portal's components in a container of the Portal's own too, which
        // no other Portal's removal moves. Red where they are held on the target they share.
        [Test]
        public void Given_PortalsInElementsOfTheirOwn_When_AnUpdateRemovesThemAll_Then_NoComponentsSlotsAreWritten()
        {
            // Arrange
            Func<VNode> host = PortalsInElementsOfTheirOwn;

            // Act
            var writes = SlotWritesWhileUnmounting(host, 3 * Step);

            // Assert
            Assert.That(writes, Is.EqualTo(0));
        }

        // GREEN_ON_BASE(refactor): the two cases above read zero, and this pins that the count they read moves when a
        // component's slots are written, as on the base. Red where FiberPassJournal.RecordSlots records nothing.
        [Test]
        public void Given_AComponentBehindARow_When_AnUpdateRemovesTheRow_Then_ItsSlotsAreWritten()
        {
            // Arrange
            Func<VNode> host = ComponentBehindARow;

            // Act
            var writes = SlotWritesWhileUnmounting(host, 1);

            // Assert
            Assert.That(writes, Is.GreaterThan(0));
        }
    }
}
