using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// The row model over a host that is no UI Toolkit: what <see cref="ChildListWrites"/> records and applies reaches the
    /// child lists of the <see cref="HostRows"/> it was made for, and what it counts as a slot is what that host says.
    /// </summary>
    [TestFixture]
    internal sealed class HostRowsModelTests
    {
        private sealed class Node
        {
            internal readonly string Name;
            internal readonly List<Node> Children = new();
            internal Node? Parent;

            internal Node(string name) => Name = name;

            public override string ToString() => Name;
        }

        // A node whose name starts with a tilde holds no slot.
        private sealed class NodeRows : HostRows
        {
            internal int Classified { get; private set; }

            internal int Removals { get; private set; }

            private static Node Of(HostInstance instance) => (Node)instance.Value!;

            internal override int Count(HostInstance container) => Of(container).Children.Count;

            internal override HostInstance At(HostInstance container, int index) => new(Of(container).Children[index]);

            internal override HostInstance ParentOf(HostInstance instance) => new(Of(instance).Parent);

            internal override bool IsAttached(HostInstance instance) => true;

            internal override bool IsPortalPlace(HostInstance instance) => false;

            internal override ComponentFiber? OwnerOf(HostInstance instance) => null;

            internal override RowKind Classify(HostInstance instance)
            {
                Classified++;
                return Of(instance).Name.StartsWith("~", StringComparison.Ordinal) ? RowKind.Invisible : RowKind.Rendered;
            }

            internal override void Insert(HostInstance parent, int index, HostInstance child, bool own = false)
            {
                TakeOut(child);
                Of(parent).Children.Insert(Math.Min(index, Of(parent).Children.Count), Of(child));
                Of(child).Parent = Of(parent);
            }

            internal override void Remove(HostInstance parent, HostInstance child, bool own = false) => TakeOut(child);

            internal override void RemoveAt(HostInstance parent, int index, bool own = false)
            {
                Removals++;
                TakeOut(At(parent, index));
            }

            internal override void TakeOut(HostInstance child)
            {
                Of(child).Parent?.Children.Remove(Of(child));
                Of(child).Parent = null;
            }

            internal override void Exchange(HostInstance container, int atA, int atB)
            {
                var children = Of(container).Children;
                (children[atA], children[atB]) = (children[atB], children[atA]);
            }
        }

        private NodeRows _host = null!;
        private ReconcilePass _pass = null!;
        private Node _container = null!;

        [SetUp]
        public void SetUp()
        {
            _host = new NodeRows();
            _pass = new ReconcilePass { Lists = _host.Writes };
            _container = new Node("container");
        }

        [TearDown]
        public void TearDown()
        {
            if (_pass.Recording) ChildListWrites.EndRecording(_pass);
        }

        private List<Node> Fill(params string[] names)
        {
            var nodes = new List<Node>();
            foreach (var name in names)
            {
                nodes.Add(new Node(name));
                _host.Writes.Add(new(_container), new(nodes[^1]));
            }
            return nodes;
        }

        private string Listed() => string.Join(" ", _container.Children);

        // Replace `_host.Insert(` in WriteLive with a call on nothing and the insert never reaches the list.
        [Test]
        public void Given_ARecordedInsertAndARecordedRemoval_When_ThePassEnds_Then_TheHostsListHoldsBoth()
        {
            // Arrange
            var kept = Fill("a", "b", "c");
            ChildListWrites.BeginRecording(_pass);
            using (ChildListWrites.QueueWrite())
            {
                _host.Writes.Insert(new(_container), 1, new(new Node("x")));
                _host.Writes.Remove(new(_container), new(kept[1]));
            }

            // Act
            ChildListWrites.EndRecording(_pass);

            // Assert
            Assert.That(Listed(), Is.EqualTo("a x c"));
        }

        private void MoveTheLastToTheFront(Node last)
        {
            ChildListWrites.BeginRecording(_pass);
            using (ChildListWrites.QueueWrite())
            {
                var kind = _host.Writes.RemoveAtForMove(new(_container), 2);
                _host.Writes.Insert(new(_container), 0, new(last), kind);
            }
            ChildListWrites.EndRecording(_pass);
        }

        // Answer false from IsMove and the host is asked to take the row out first.
        [Test]
        public void Given_ThreeRows_When_TheLastIsRecordedOutAndInAgain_Then_TheHostIsAskedForNoRemoval()
        {
            // Arrange
            var rows = Fill("a", "b", "c");

            // Act
            MoveTheLastToTheFront(rows[2]);

            // Assert
            Assert.That(_host.Removals, Is.Zero);
        }

        // GREEN_ON_BASE(characterization): the base takes the row out and puts it in. Swap the two indices HostRows.Move
        // is given and the list is b c a.
        [Test]
        public void Given_ThreeRows_When_TheLastIsRecordedOutAndInAgain_Then_TheHostsListHasItFirst()
        {
            // Arrange
            var rows = Fill("a", "b", "c");

            // Act
            MoveTheLastToTheFront(rows[2]);

            // Assert
            Assert.That(Listed(), Is.EqualTo("c a b"));
        }

        // Drop the Exchange call from ApplySwap and the list keeps its order.
        [Test]
        public void Given_ARecordedSwapOfTheOuterTwoOfFour_When_ThePassEnds_Then_TheHostsListHasThemExchanged()
        {
            // Arrange
            var kept = Fill("a", "b", "c", "d");
            ChildListWrites.BeginRecording(_pass);
            using (ChildListWrites.QueueWrite()) _host.Writes.RecordSwap(new(_container), new(kept[0]), new(kept[3]));

            // Act
            ChildListWrites.EndRecording(_pass);

            // Assert
            Assert.That(Listed(), Is.EqualTo("d b c a"));
        }

        // Answer Rendered for `_host.Classify(element)` in ClassifyIn and the slot is 2.
        [Test]
        public void Given_ARowTheHostSaysHoldsNoSlot_When_TheOneBehindItIsAskedForItsSlot_Then_ThatRowIsNotCounted()
        {
            // Arrange
            Fill("a", "~b", "c");

            // Act
            var slot = _host.Writes.ToLogical(new(_container), 2);

            // Assert
            Assert.That(slot, Is.EqualTo(1));
        }

        // Call Refill in place of Agrees' answer in Synced and each read asks for every row again.
        [Test]
        public void Given_ThreeRowsPutIn_When_TheContainerIsReadManyTimes_Then_TheHostWasAskedForTheKindOfEachOnce()
        {
            // Arrange
            var rows = Fill("a", "~b", "c");

            // Act
            for (var i = 0; i < 10; i++)
            {
                _host.Writes.ToPhysical(new(_container), 1);
                _host.Writes.PhysicalIndexOf(new(_container), new(rows[2]));
                _host.Writes.RowAt(new(_container), i % 2);
            }

            // Assert
            Assert.That(_host.Classified, Is.EqualTo(3));
        }
    }
}
