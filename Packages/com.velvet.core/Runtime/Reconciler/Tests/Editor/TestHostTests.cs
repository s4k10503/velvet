#nullable enable
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Velvet.TestUtilities;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    [TestFixture]
    internal sealed class TestHostTests
    {
        private EventLog _log = null!;
        private TestHost _host = null!;
        private HostInstance _root;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _host = new TestHost(_log);
            _root = _host.Container;
        }

        private HostInstance Append(HostInstance parent, VNode node)
        {
            var made = _host.Create(node, null);
            _host.InsertBefore(parent, made, default);
            return made;
        }

        [Test]
        public void Given_ANodeWithAttributesAndRows_When_TheContainerIsPrinted_Then_TheSnapshotShowsThemInAFixedOrder()
        {
            // Arrange
            var panel = Append(_root, V.Div(className: "p-2 flex", key: "k", name: "panel",
                data: new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" }));
            Append(panel, V.Button(text: "Say \"hi\"", enabled: false));
            Append(panel, V.Text("line"));

            // Act
            var snapshot = _host.Root.ToString();

            // Assert
            Assert.That(snapshot, Is.EqualTo(string.Join("\n",
                "<VisualElement key=\"k\" name=\"panel\" class=\"p-2 flex\" data-a=\"1\" data-b=\"2\">",
                "  <Button enabled=\"false\">",
                "    \"Say \\\"hi\\\"\"",
                "  </Button>",
                "  \"line\"",
                "</VisualElement>")));
        }

        [Test]
        public void Given_APortalBesideAnElement_When_TheContainerIsPrinted_Then_ItsPlaceIsLeftOut()
        {
            // Arrange
            Append(_root, V.Portal("modal", new VNode[] { V.Text("inside") }));
            Append(_root, V.Div(name: "after"));

            // Act
            var snapshot = _host.Root.ToString();

            // Assert
            Assert.That(snapshot, Is.EqualTo("<VisualElement name=\"after\"/>"));
        }

        [Test]
        public void Given_APortalBesideAnElement_When_TheRowsAreCounted_Then_ItsPlaceIsOne()
        {
            // Arrange
            Append(_root, V.Portal("modal", new VNode[] { V.Text("inside") }));
            Append(_root, V.Div(name: "after"));

            // Act
            var rows = _host.Root.Rows.Count;

            // Assert
            Assert.That(rows, Is.EqualTo(2));
        }

        [Test]
        public void Given_TwoRows_When_TheLastMovesAheadOfTheFirst_Then_TheMoveIsAnInsert()
        {
            // Arrange
            var first = Append(_root, V.Div(name: "a"));
            var last = Append(_root, V.Div(name: "b"));

            // Act
            _host.InsertBefore(_root, last, first);

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("host:create:a host:append:a host:create:b host:append:b host:insert:b"));
        }

        [Test]
        public void Given_TwoRows_When_TheLastMovesAheadOfTheFirst_Then_EachRowIsHeldOnce()
        {
            // Arrange
            var first = Append(_root, V.Div(name: "a"));
            var last = Append(_root, V.Div(name: "b"));

            // Act
            _host.InsertBefore(_root, last, first);

            // Assert
            Assert.That(_host.Root.ToString(), Is.EqualTo("<VisualElement name=\"b\"/>\n<VisualElement name=\"a\"/>"));
        }

        [Test]
        public void Given_ARowTheApplicationTookOut_When_AnotherGoesInAheadOfIt_Then_ThatOneIsAppended()
        {
            // Arrange
            var gone = _host.Create(V.Div(name: "gone"), null);
            _log.Clear();

            // Act
            Append(_root, V.Div(name: "a"));
            _host.InsertBefore(_root, _host.Create(V.Div(name: "b"), null), gone);

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("host:create:a host:append:a host:create:b host:append:b"));
        }

        [Test]
        public void Given_ARemovedRow_When_ItIsRemovedAgain_Then_OneRemovalIsRecorded()
        {
            // Arrange
            var row = Append(_root, V.Div(name: "a"));
            _log.Clear();

            // Act
            _host.RemoveChild(_root, row);
            _host.RemoveChild(_root, row);

            // Assert
            Assert.That(_log.ToString(), Is.EqualTo("host:remove:a"));
        }

        [TestCase("x", "one", ExpectedResult = "")]
        [TestCase("x", "two", ExpectedResult = "host:text:a=two")]
        [TestCase("y", "one", ExpectedResult = "host:update:a")]
        public string Given_ALabel_When_ItIsUpdated_Then_WhatChangedIsRecorded(string className, string text)
        {
            // Arrange
            var label = Append(_root, V.Label(className: "x", text: "one", name: "a"));
            _log.Clear();

            // Act
            _host.CommitUpdate(
                new HostUpdate(label, null, V.Label(className: className, text: text, name: "a")), HostUpdateStep.BeforeChildren);

            // Assert
            return _log.ToString();
        }

        [Test]
        public void Given_ARow_When_ItIsHidden_Then_TheSnapshotSaysSo()
        {
            // Arrange
            var row = Append(_root, V.Div(name: "a"));

            // Act
            _host.SetHidden(row, true);

            // Assert
            Assert.That(_host.Root.ToString(), Is.EqualTo("<VisualElement name=\"a\" hidden/>"));
        }

        [Test]
        public void Given_ARefCallbackOverTheHostsNodes_When_ItIsAttached_Then_ItIsHandedTheNode()
        {
            // Arrange
            var row = Append(_root, V.Div(name: "a"));
            TestNode? handed = null;
            Func<TestNode, Action?> callback = node =>
            {
                handed = node;
                return null;
            };

            // Act
            _host.AttachRef(row, callback);

            // Assert
            Assert.That(handed, Is.SameAs(row.Value));
        }

        [Test]
        public void Given_ATargetOneHostRegistered_When_AnotherIsAskedForItsId_Then_ItHasNone()
        {
            // Arrange
            _host.RegisterPortalTarget("modal");
            var portal = V.Portal("modal", new VNode[] { V.Text("inside") });
            var other = new TestHost(_log);

            // Act
            var found = other.FindPortalTarget(other.Create(portal, null), portal);

            // Assert
            Assert.That(found.IsNone, Is.True);
        }

        [Test]
        public void Given_ARegisteredTarget_When_APortalNamesItsId_Then_ItIsFound()
        {
            // Arrange
            var target = _host.RegisterPortalTarget("modal");
            var portal = V.Portal("modal", new VNode[] { V.Text("inside") });

            // Act
            var found = _host.FindPortalTarget(_host.Create(portal, null), portal);

            // Assert
            Assert.That(found.Value, Is.SameAs(target));
        }
    }
}
