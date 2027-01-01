#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Velvet.TestUtilities.Rendering;

namespace Velvet.Tests
{
    [TestFixture]
    internal sealed class TestHostSchedulerTests
    {
        private static readonly HostInstance s_host = new(new object());

        private readonly List<string> _ran = new();
        private bool _attached;
        private TestHostScheduler _scheduler = null!;

        [SetUp]
        public void SetUp()
        {
            _ran.Clear();
            _attached = true;
            _scheduler = new TestHostScheduler(_ => _attached);
        }

        [Test]
        public void Given_ACallbackThatRegistersAnother_When_OnePassRuns_Then_TheOtherWaitsForTheNext()
        {
            // Arrange
            _scheduler.Schedule(s_host, () =>
            {
                _ran.Add("first");
                _scheduler.Schedule(s_host, () => _ran.Add("registered in the pass"));
            });

            // Act
            _scheduler.RunPass();

            // Assert
            Assert.That(_ran, Is.EqualTo(new[] { "first" }));
        }

        [Test]
        public void Given_ACallbackThatThrows_When_TheNextPassRuns_Then_TheOneBehindItRunsThen()
        {
            // Arrange
            _scheduler.Schedule(s_host, () => throw new InvalidOperationException("thrown"));
            _scheduler.Schedule(s_host, () => _ran.Add("behind"));
            try
            {
                _scheduler.RunPass();
            }
            catch (InvalidOperationException)
            {
                _ran.Add("left the pass");
            }

            // Act
            _scheduler.RunPass();

            // Assert
            Assert.That(_ran, Is.EqualTo(new[] { "left the pass", "behind" }));
        }

        [Test]
        public void Given_ACallbackOnAnInstanceOutOfTheTree_When_TheInstanceIsPutBack_Then_ThePassAfterThatRunsIt()
        {
            // Arrange
            _attached = false;
            _scheduler.Schedule(s_host, () => _ran.Add("attached: " + _attached));
            _scheduler.RunPass();
            _attached = true;

            // Act
            _scheduler.RunPass();

            // Assert
            Assert.That(_ran, Is.EqualTo(new[] { "attached: True" }));
        }

        [Test]
        public void Given_APassWithNoBracket_When_ACallbackAsksWhetherItIsInOne_Then_ItIsNot()
        {
            // Arrange
            var inPass = true;
            _scheduler.Schedule(s_host, () => inPass = _scheduler.InPassOf(s_host));

            // Act
            _scheduler.RunPass();

            // Assert
            Assert.That(inPass, Is.False);
        }

        [Test]
        public void Given_ASliceOfTwoAsks_When_ARenderAsksFourTimes_Then_ItYieldsAtEverySecond()
        {
            // Arrange
            _scheduler.AsksPerSlice = 2;

            // Act
            var yields = Enumerable.Range(0, 4).Select(_ => _scheduler.ShouldYield(0, 0)).ToList();

            // Assert
            Assert.That(yields, Is.EqualTo(new[] { false, true, false, true }));
        }

        [Test]
        public void Given_NoSliceLength_When_ARenderAsksPastItsBudget_Then_ItGoesOn()
        {
            // Arrange
            _scheduler.Now = 100;

            // Act
            var yields = _scheduler.ShouldYield(sliceStart: 0, budget: 5);

            // Assert
            Assert.That(yields, Is.False);
        }

        [Test]
        public void Given_TwoBracketsOneAfterAnother_When_EachReadsThePass_Then_TheNumbersDiffer()
        {
            // Arrange
            var passes = new List<int>();

            // Act
            _scheduler.Run(s_host, passes, read => read.Add(_scheduler.CurrentPass));
            _scheduler.Run(s_host, passes, read => read.Add(_scheduler.CurrentPass));

            // Assert
            Assert.That(passes, Is.Unique);
        }

        [Test]
        public void Given_WorkThatRegistersMoreEachTime_When_AnActRuns_Then_ItThrowsRatherThanRunForever()
        {
            // Arrange
            void Again() => _scheduler.Schedule(s_host, Again);

            // Act
            void Act() => _scheduler.Act(Again);

            // Assert
            Assert.Throws<InvalidOperationException>(Act);
        }

        [Test]
        public void Given_AnActInsideAnother_When_TheInnerOneReturns_Then_ItsWorkWaitsForTheOuterOne()
        {
            // Arrange
            void Inner() => _scheduler.Act(() => _scheduler.Schedule(s_host, () => _ran.Add("work")));

            // Act
            _scheduler.Act(() =>
            {
                Inner();
                _ran.Add("inner returned");
            });

            // Assert
            Assert.That(_ran, Is.EqualTo(new[] { "inner returned", "work" }));
        }

        [Test]
        public void Given_AnActInsideACallbackOfAnothersPass_When_TheOuterOneRuns_Then_TheCallbackEndsBeforeTheNextRuns()
        {
            // Arrange
            _scheduler.Schedule(s_host, () =>
            {
                _scheduler.Act(() => _ran.Add("inner act"));
                _ran.Add("first ended");
            });
            _scheduler.Schedule(s_host, () => _ran.Add("second"));

            // Act
            _scheduler.Act();

            // Assert
            Assert.That(_ran, Is.EqualTo(new[] { "inner act", "first ended", "second" }));
        }

        [Test]
        public void Given_ACallbackThatAsksForAPass_When_ThePassItIsInRuns_Then_ItIsRefused()
        {
            // Arrange
            Exception? refusal = null;
            _scheduler.Schedule(s_host, () =>
            {
                try
                {
                    _scheduler.RunPass();
                }
                catch (InvalidOperationException thrown)
                {
                    refusal = thrown;
                }
            });

            // Act
            _scheduler.RunPass();

            // Assert
            Assert.That(refusal, Is.Not.Null);
        }

        [Test]
        public void Given_WorkHandedToTheMainThread_When_AnActRuns_Then_WhatThatWorkRegistersRunsToo()
        {
            // Act
            _scheduler.Act(() => VelvetMainThread.Post(
                _ => _scheduler.Schedule(s_host, () => _ran.Add("registered by a handoff")), null));

            // Assert
            Assert.That(_ran, Is.EqualTo(new[] { "registered by a handoff" }));
        }
    }
}
