#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins when the tier of the hidden Activities renders, over a host scheduler whose passes the case runs itself:
    /// behind every other tier, everything queued at once, each pass of the host as one line.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenTierQueueTests
    {
        private readonly ComponentFiber _a = new();
        private readonly ComponentFiber _b = new();
        private PassByPass _host = null!;
        private List<string> _log = null!;
        private bool _otherWork;
        private Action _whileRendering = null!;
        private HiddenTierQueue _queue = null!;

        [SetUp]
        public void SetUp()
        {
            _host = new PassByPass();
            _log = new List<string>();
            _otherWork = false;
            _whileRendering = static () => { };
            _queue = Queue(new HostInstance(new object()));
        }

        [Test]
        public void Given_AFiberQueuedTwice_When_ThePassRuns_Then_ItRendersOnceFromOneRegistration()
        {
            // Arrange
            _queue.Enqueue(_a);
            _queue.Enqueue(_a);

            // Act
            var registered = _host.RunPass();

            // Assert
            Assert.That(registered + ": " + Log, Is.EqualTo("1: a"));
        }

        [Test]
        public void Given_TwoFibersQueued_When_ThePassRuns_Then_OneRenderTakesBoth()
        {
            // Arrange
            _queue.Enqueue(_a);
            _queue.Enqueue(_b);

            // Act
            _host.RunPass();

            // Assert
            Assert.That(Log, Is.EqualTo("a+b"));
        }

        [Test]
        public void Given_WorkOnAnotherTier_When_PassesRun_Then_TheHiddenRenderWaitsForThePassAfterIt()
        {
            // Arrange
            _otherWork = true;
            _queue.Enqueue(_a);

            // Act
            _host.RunPass();
            _log.Add("other work done");
            _otherWork = false;
            _host.RunPass();

            // Assert
            Assert.That(Log, Is.EqualTo("other work done, a"));
        }

        [Test]
        public void Given_AFiberTakenOffTheQueue_When_ThePassRuns_Then_OnlyTheOtherRenders()
        {
            // Arrange
            _queue.Enqueue(_a);
            _queue.Enqueue(_b);
            _queue.Remove(_a);

            // Act
            _host.RunPass();

            // Assert
            Assert.That(Log, Is.EqualTo("b"));
        }

        [Test]
        public void Given_AHiddenRenderThatQueuesAnother_When_PassesRun_Then_TheOtherTakesAPassOfItsOwn()
        {
            // Arrange
            _whileRendering = () =>
            {
                _whileRendering = static () => { };
                _queue.Enqueue(_b);
            };
            _queue.Enqueue(_a);

            // Act
            _host.RunPass();
            _log.Add("next pass");
            _host.RunPass();

            // Assert
            Assert.That(Log, Is.EqualTo("a, next pass, b"));
        }

        [Test]
        public void Given_AHiddenRenderThatThrew_When_AnotherFiberIsQueued_Then_ItStillRenders()
        {
            // Arrange
            _whileRendering = () =>
            {
                _whileRendering = static () => { };
                throw new InvalidOperationException("boom");
            };
            _queue.Enqueue(_a);
            Assert.Catch<InvalidOperationException>(() => _host.RunPass());

            // Act
            _queue.Enqueue(_b);
            _host.RunPass();

            // Assert
            Assert.That(Log, Is.EqualTo("a, b"));
        }

        [Test]
        public void Given_NoAnchor_When_AFiberIsQueuedAndTheTierDrained_Then_ItRendersWithoutARegistration()
        {
            // Arrange
            _queue = Queue(anchor: default);
            _queue.Enqueue(_a);

            // Act
            _queue.Drain();

            // Assert
            Assert.That(_host.RunPass() + ": " + Log, Is.EqualTo("0: a"));
        }

        // As a passive effect the entry runs, or the throwing away of the pass, takes fibers off and queues them again.
        [Test]
        public void Given_AFiberThatHasWaitedItsTime_When_ThePassTakesItOffAndQueuesItAgain_Then_ItHasStillWaited()
        {
            // Arrange
            _queue.Enqueue(_a);
            typeof(HiddenTierQueue).GetField("_pendingSince", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(_queue, Stopwatch.GetTimestamp() - 6 * Stopwatch.Frequency);
            _whileRendering = () =>
            {
                _queue.Remove(_a);
                _queue.Enqueue(_a);
            };

            // Act
            _queue.Drain();

            // Assert
            Assert.That(_queue.HasExpired, Is.True);
        }

        private string Log => string.Join(", ", _log);

        private HiddenTierQueue Queue(HostInstance anchor) => new(_host, anchor, () => _otherWork, static () => false, due =>
        {
            _log.Add(string.Join("+", due.Select(fiber => ReferenceEquals(fiber, _a) ? "a" : "b")));
            _whileRendering();
        });

        private sealed class PassByPass : IHostScheduler
        {
            private List<Action> _next = new();

            internal int RunPass()
            {
                var due = _next;
                _next = new List<Action>();
                foreach (var callback in due) callback();
                return due.Count;
            }

            public void Schedule(HostInstance on, Action callback) => _next.Add(callback);

            public int CurrentPass => 0;

            public HostPass Enter(HostInstance on) => default;

            public void Exit(HostPass outer)
            {
            }

            public void Run<T>(HostInstance on, T state, Action<T> body) => body(state);

            public bool InPassOf(HostInstance on) => false;

            public bool RunsAlongside(HostInstance on, HostInstance beside) => true;
        }
    }
}
