#nullable enable
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    [TestFixture]
    internal sealed class TestFrameClockTests
    {
        private static readonly HostInstance s_host = new(new object());

        private readonly List<string> _ticked = new();
        private bool _attached;
        private TestHostScheduler _scheduler = null!;
        private TestFrameClock _clock = null!;

        [SetUp]
        public void SetUp()
        {
            _ticked.Clear();
            _attached = true;
            _scheduler = new TestHostScheduler(_ => true);
            _clock = new TestFrameClock(_scheduler, s_host, _ => _attached);
        }

        private IFrameSubscription Subscribe(string name, int priority)
            => _clock.Subscribe(s_host, priority, _ => _ticked.Add(name), null);

        [Test]
        public void Given_SubscriptionsOfTwoPriorities_When_AFrameRuns_Then_TheLowerRunsFirstAndEqualsInTheirOrder()
        {
            // Arrange
            Subscribe("late", 1);
            Subscribe("first", 0);
            Subscribe("second", 0);

            // Act
            _clock.Tick(0.1f);

            // Assert
            Assert.That(_ticked, Is.EqualTo(new[] { "first", "second", "late" }));
        }

        [Test]
        public void Given_ASubscriptionTheOneAheadDisposes_When_AFrameRuns_Then_ItIsNotTicked()
        {
            // Arrange
            IFrameSubscription? behind = null;
            _clock.Subscribe(s_host, 0, _ => behind!.Dispose(), null);
            behind = Subscribe("behind", 1);

            // Act
            _clock.Tick(0.1f);

            // Assert
            Assert.That(_ticked, Is.Empty);
        }

        [Test]
        public void Given_AnInstanceOutOfTheTree_When_AFrameRuns_Then_ItsSubscriptionIsNotTicked()
        {
            // Arrange
            Subscribe("out of the tree", 0);
            _attached = false;

            // Act
            _clock.Tick(0.1f);

            // Assert
            Assert.That(_ticked, Is.Empty);
        }

        [Test]
        public void Given_ATick_When_ItAsksWhetherItRunsInAPass_Then_ItDoes()
        {
            // Arrange
            var inPass = false;
            _clock.Subscribe(s_host, 0, _ => inPass = _scheduler.InPassOf(s_host), null);

            // Act
            _clock.Tick(0.1f);

            // Assert
            Assert.That(inPass, Is.True);
        }
    }
}
