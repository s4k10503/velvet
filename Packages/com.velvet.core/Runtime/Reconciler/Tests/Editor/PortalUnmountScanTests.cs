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
    /// the Portals' rows are looked up, how often the recorded ranges are, and how often the slots of the components the
    /// Portals hold are written. Removing empty components from the target itself reads it as often per component. A cost per Portal that grows with the count
    /// shows as a difference between consecutive counts that grows too.
    /// </summary>
    [TestFixture]
    internal sealed class PortalUnmountScanTests
    {
        private const int Step = 12;

        private static int s_initial;
        private static StateUpdater<int> s_setCount;
        private static VisualElement s_target;
        private static int s_rowHashes;
        private static Action s_joinPortals;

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

        // A Portal's row, counting each lookup of it that hashes it through its own GetHashCode.
        private sealed class CountedRow : VisualElement
        {
            public override int GetHashCode()
            {
                s_rowHashes++;
                return base.GetHashCode();
            }

            public override bool Equals(object obj) => ReferenceEquals(this, obj);
        }

        private sealed class CountedLookups<T> : IEqualityComparer<T> where T : class
        {
            public int Hashes;

            public bool Equals(T x, T y) => ReferenceEquals(x, y);

            public int GetHashCode(T obj)
            {
                Hashes++;
                return RuntimeHelpers.GetHashCode(obj);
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

        [Component(Compiler = false)]
        private static VNode SiblingPortalsHoldingAComponent()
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

        [Component(Compiler = false)]
        private static VNode Empty() => null;

        // The label is what the empty component stands in front of: a row of its own Portal.
        [Component(Compiler = false)]
        private static VNode SiblingPortalsHoldingAnEmptyComponent()
        {
            var (count, setCount) = Hooks.UseState(s_initial);
            s_setCount = setCount;
            var portals = new VNode[count];
            for (var i = 0; i < count; i++)
            {
                portals[i] = V.Portal(s_target, children: new VNode[]
                {
                    V.Component(Empty, key: "e"),
                    V.Label(text: "p"),
                }, key: "p" + i);
            }
            return V.Div(children: portals);
        }

        // Empty components of the target's own, in front of the rows of the Portals mounted into it, which stay when the
        // components go. The target is this host's element, so the Portals join it in the update after the mount.
        [Component(Compiler = false)]
        private static VNode EmptyComponentsOnThePortalsTarget()
        {
            var (count, setCount) = Hooks.UseState(s_initial);
            var (joined, setJoined) = Hooks.UseState(false);
            s_setCount = setCount;
            s_joinPortals = () => setJoined.Invoke(true);
            var empties = new VNode[count];
            for (var i = 0; i < count; i++) empties[i] = V.Component(Empty, key: "e" + i);
            var children = new VNode[s_initial + 1];
            children[0] = V.Custom<CountedTarget>(children: empties, key: "target", refCallback: element =>
            {
                s_target = element;
                return null;
            });
            for (var i = 0; i < s_initial; i++)
            {
                children[i + 1] = joined
                    ? V.Portal(s_target, children: new VNode[] { V.Label(text: "p") }, key: "p" + i)
                    : null;
            }
            return V.Div(children: children);
        }

        // What the update removing every Portal of host, mounted with count of them, adds to read. arrange is handed the
        // mounted tree before the count is taken.
        private static int CountedWhileUnmounting(
            Func<VNode> host, int count, VisualElement target, Func<int> read, Action<MountedTree> arrange)
        {
            s_initial = count;
            s_target = target;
            using var mounted = V.Mount(new VisualElement(), V.Component(host));
            mounted.DrainForTest();
            arrange(mounted);
            var before = read();
            s_setCount.Invoke(0);
            mounted.DrainForTest();
            return read() - before;
        }

        private static int TargetReadsWhileUnmounting(int count)
        {
            var target = new CountedTarget();
            return CountedWhileUnmounting(SiblingPortals, count, target, () => target.Reads, _ => { });
        }

        private static int RowLookupsWhileUnmounting(int count)
            => CountedWhileUnmounting(SiblingPortals, count, new VisualElement(), () => s_rowHashes, _ => { });

        private static int RowLookupsUnderARefWhileUnmounting(int count)
            => CountedWhileUnmounting(SiblingPortalsUnderARef, count, new VisualElement(), () => s_rowHashes, _ => { });

        private static int RowLookupsInElementsOfTheirOwnWhileUnmounting(int count)
            => CountedWhileUnmounting(PortalsInElementsOfTheirOwn, count, new VisualElement(), () => s_rowHashes, _ => { });

        // The recorded ranges are read through a table keyed by placeholder.
        private static int RangeLookupsWhileUnmounting(int count)
        {
            var lookups = new CountedLookups<VisualElement>();
            var swapped = false;
            var counted = CountedWhileUnmounting(SiblingPortalsBesideAComponent, count, new VisualElement(), () => lookups.Hashes,
                mounted => swapped = Swap(mounted.Root.Reconciler.Context.PortalState.Stored, "_map", lookups));
            return swapped ? counted : -1;
        }

        // Each write of a component's slots looks the component up in the journal's table of them.
        private static int SlotWritesWhileUnmounting(int count)
        {
            var lookups = new CountedLookups<ComponentFiber>();
            var swapped = false;
            var counted = CountedWhileUnmounting(SiblingPortalsHoldingAComponent, count, new VisualElement(), () => lookups.Hashes,
                mounted => swapped = Swap(mounted.Root.Reconciler.Context.Pass.Journal, "_slots", lookups));
            return swapped ? counted : -1;
        }

        private static int TargetReadsWithEmptyComponentsWhileUnmounting(int count)
        {
            var target = new CountedTarget();
            return CountedWhileUnmounting(SiblingPortalsHoldingAnEmptyComponent, count, target, () => target.Reads, _ => { });
        }

        private static int TargetReadsWhileItsEmptyComponentsUnmount(int count)
            => CountedWhileUnmounting(EmptyComponentsOnThePortalsTarget, count, null, () => ((CountedTarget)s_target).Reads, mounted =>
            {
                s_joinPortals();
                mounted.DrainForTest();
            });

        // Puts a table counting its lookups in place of the one owner's private field holds, entries and all; false where
        // the owner has no such field.
        private static bool Swap<T>(object owner, string name, CountedLookups<T> lookups) where T : class
        {
            var field = owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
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

        [Test]
        public void Given_SiblingPortalsBesideAComponent_When_AnUpdateRemovesThePortals_Then_TheRangesAreLookedUpAsOftenPerPortalAtThreeCounts()
        {
            // Arrange
            Func<int, int> lookups = RangeLookupsWhileUnmounting;

            // Act
            var growth = GrowthOfTheGrowth(lookups);

            // Assert
            Assert.That(growth, Is.EqualTo(0));
        }

        [Test]
        public void Given_SiblingPortalsHoldingAComponentEach_When_AnUpdateRemovesThemAll_Then_TheComponentsSlotsAreWrittenAsOftenPerPortalAtThreeCounts()
        {
            // Arrange
            Func<int, int> writes = SlotWritesWhileUnmounting;

            // Act
            var growth = GrowthOfTheGrowth(writes);

            // Assert
            Assert.That(growth, Is.EqualTo(0));
        }

        [Test]
        public void Given_SiblingPortalsHoldingAnEmptyComponentEach_When_AnUpdateRemovesThemAll_Then_TheTargetIsReadAsOftenPerPortalAtThreeCounts()
        {
            // Arrange
            Func<int, int> reads = TargetReadsWithEmptyComponentsWhileUnmounting;

            // Act
            var growth = GrowthOfTheGrowth(reads);

            // Assert
            Assert.That(growth, Is.EqualTo(0));
        }

        [Test]
        public void Given_EmptyComponentsOnTheTargetOfManyPortals_When_AnUpdateRemovesTheComponents_Then_TheTargetIsReadAsOftenPerComponentAtThreeCounts()
        {
            // Arrange
            Func<int, int> reads = TargetReadsWhileItsEmptyComponentsUnmount;

            // Act
            var growth = GrowthOfTheGrowth(reads);

            // Assert
            Assert.That(growth, Is.EqualTo(0));
        }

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
    }
}
