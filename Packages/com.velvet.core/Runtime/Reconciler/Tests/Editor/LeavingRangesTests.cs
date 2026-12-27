using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies that the rows <see cref="LeavingRanges"/> takes from ahead of a start are the ones that removing its
    /// ranges one after another takes, wherever the ranges lie and in whichever order they go.
    /// </summary>
    [TestFixture]
    internal sealed class LeavingRangesTests
    {
        private const int Rounds = 2000;
        private const int Slots = 12;

        // Every start where taking the ranges one after another, each moving the starts of those that begin at its end or
        // behind it, leaves another place than the class gives.
        private static List<string> Wrong(List<(int Start, int Length)> ranges)
        {
            var leaving = new LeavingRanges();
            foreach (var (start, length) in ranges) leaving.Record(start + length, length);
            var starts = ranges.Select(range => range.Start).ToArray();
            var places = Enumerable.Range(0, Slots * 2).ToArray();
            for (var i = 0; i < ranges.Count; i++)
            {
                var (end, length) = (starts[i] + ranges[i].Length, ranges[i].Length);
                leaving.Remove(end, length);
                starts = starts.Select(start => start >= end ? start - length : start).ToArray();
                places = places.Select(place => place >= end ? place - length : place).ToArray();
            }
            leaving.Close();
            return Enumerable.Range(0, places.Length).Where(start => start - leaving.RowsAhead(start) != places[start])
                .Select(start => $"{start} to {start - leaving.RowsAhead(start)} for {places[start]} among {string.Join(" ", ranges)}")
                .ToList();
        }

        [Test]
        public void Given_RangesThatMayOverlap_When_TheyLeaveInAnyOrder_Then_EachStartMovesAsTheirRemovalsInTurnMoveIt()
        {
            // Arrange
            var random = new Random(20);
            var rounds = Enumerable.Range(0, Rounds).Select(_ => Enumerable.Range(0, random.Next(1, 6))
                .Select(_ => (random.Next(Slots), random.Next(1, 4))).ToList()).ToList();

            // Act
            var wrong = rounds.SelectMany(Wrong).Take(5);

            // Assert
            Assert.That(string.Join("\n", wrong), Is.Empty);
        }

        [Test]
        public void Given_RangesBehindOneAnother_When_TheyLeaveInAnyOrder_Then_EachStartMovesAsTheirRemovalsInTurnMoveIt()
        {
            // Arrange
            var random = new Random(20);
            var rounds = Enumerable.Range(0, Rounds).Select(_ =>
            {
                var next = 0;
                return Enumerable.Range(0, random.Next(1, 6)).Select(_ =>
                {
                    var range = (Start: next + random.Next(2), Length: random.Next(1, 4));
                    next = range.Start + range.Length;
                    return range;
                }).OrderBy(_ => random.Next()).ToList();
            }).ToList();

            // Act
            var wrong = rounds.SelectMany(Wrong).Take(5);

            // Assert
            Assert.That(string.Join("\n", wrong), Is.Empty);
        }
    }
}
