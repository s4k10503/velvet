using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that where a step of what a pass takes back throws, a later call takes back the steps ahead of it and
    /// runs none of them twice.
    /// </summary>
    [TestFixture]
    internal sealed class PassUndoTests
    {
        [Test]
        public void Given_AStepThatThrew_When_ThePassIsTakenBackAgain_Then_EachStepHasRunOnceNewestFirst()
        {
            // Arrange
            var ran = new List<string>();
            var pass = new ReconcilePass();
            var log = new UndoLog<string>(ran.Add);
            log.Record(pass, "logged first");
            pass.Undo.Add(new UndoStep(() =>
            {
                ran.Add("throws");
                throw new InvalidOperationException();
            }));
            log.Record(pass, "logged last");
            try
            {
                pass.TakeBackDownTo(0);
            }
            catch (InvalidOperationException)
            {
            }

            // Act
            pass.TakeBackDownTo(0);

            // Assert
            Assert.That(string.Join(", ", ran), Is.EqualTo("logged last, throws, logged first"));
        }
    }
}
