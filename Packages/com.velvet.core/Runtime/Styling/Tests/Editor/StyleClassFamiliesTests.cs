using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    // A pass whose gate reads a class array's family bit has to find that bit wherever its own reading acts on the
    // array: a bit missing for a token the reading acts on makes the pass read the array as naming none of its family.
    internal sealed class StyleClassFamiliesTests
    {
        // Forms the passes read beside the bundled utilities: arbitrary values, negatives, important markers and the
        // families realised in C#.
        private static readonly string[] s_written =
        {
            "skew-x-[8deg]", "-skew-x-6", "skew-[0.1turn]", "skew-y-[-3deg]", "!skew-x-3", "skew-x-[1]",
            "shadow-[0_0_4px_red]", "shadow-lg/50", "inset-shadow-sm", "inset-shadow-[0_1px_2px_red]", "inset-ring",
            "inset-ring-2", "!shadow-md", "shadow-md!", "shadow-red-500",
            "ring-[3px]", "ring-red-500/50", "outline-[2px]", "-outline-offset-2", "ring-offset-[3px]",
            "backdrop-blur-[4px]", "-backdrop-hue-rotate-30", "!backdrop-blur-sm", "backdrop-filter-[blur(2px)]",
            "z-[5]", "-z-10", "z-(--z)", "!z-20", "order-[3]", "-order-1", "order-(--o)",
            "gap-[4px]", "!gap-2", "gap-x-[1rem]", "space-x-[2px]", "-space-y-4", "space-x-reverse",
            "grid-cols-[repeat(3,1fr)]", "grid-cols-(--cols)",
            "divide-x-[2px]", "!divide-y", "divide-red-500", "divide-y-reverse",
            "animate-spin", "animate-pulse", "animate-ping", "animate-bounce", "animate-hue", "animate-gradient",
            "animate-shimmer", "animate-spin-[2500ms]", "animate-[spin_1s_linear]", "animate-none",
            "border-dashed", "border-dotted", "border-solid",
            "bg-linear-to-r", "bg-linear-45", "-bg-linear-45", "bg-radial-[at_top]", "bg-conic", "bg-conic-180",
            "bg-gradient-to-r", "bg-linear-[to_right,red,blue]",
            "pointer-events-none!", "!pointer-events-auto",
            "absolute", "relative", "!absolute",
            "[&>*]:mt-2", "[&>*]:shadow-lg",
        };

        private static readonly string[] s_variantPrefixes =
        {
            string.Empty, "hover:", "md:", "dark:hover:", "group-hover:", "[&>*]:", "has-[:checked]:", "first:", "!",
        };

        private static string[] Corpus()
        {
            var bases = StyleUtilityTableProbe.ClassNames().Concat(s_written).Distinct().ToArray();
            var tokens = new List<string>(bases.Length * (s_variantPrefixes.Length + 1));
            foreach (var cls in bases)
            {
                foreach (var prefix in s_variantPrefixes)
                {
                    tokens.Add(prefix + cls);
                }
                tokens.Add(cls + "!");
                tokens.Add("-" + cls);
            }
            return tokens.ToArray();
        }

        // Each family's own reading of a class array: the parse its pass acts on, or for a family whose gate is the
        // whole reading, that gate's token predicate.
        private static readonly (StyleClassFamily Family, Func<string[], bool> Acts)[] s_readings =
        {
            (StyleClassFamily.Gradient, c => StyleGradientClass.TryExtract(c, out _)),
            (StyleClassFamily.Animate, c => StyleAnimateClass.TryExtract(c, out _)),
            (StyleClassFamily.Skew, c => StyleSkewClass.TryGetWinningSkewClasses(c, out _, out _)),
            (StyleClassFamily.Shadow, c => StyleShadowClass.TryExtract(c, out _)),
            (StyleClassFamily.BorderStyle, c => StyleBorderStyleClass.TryGetWinningBorderStyleClass(c, out _)),
            (StyleClassFamily.Ring, c => StyleRingClass.TryExtract(c, out _)),
            (StyleClassFamily.Backdrop, c => StyleBackdropClass.TryExtract(c, out _)),
            (StyleClassFamily.ChildVariant, c => StyleChildVariantClass.TryExtract(c, out _)),
            (StyleClassFamily.Gap, c => StyleGapClass.Extract(c).IsActive),
            (StyleClassFamily.Grid, c => StyleGridClass.TryExtract(c, out _)),
            (StyleClassFamily.Divide, c => StyleDivideClass.TryExtract(c, out _)),
            (StyleClassFamily.PointerEvents, c => StylePointerEventsClass.Read(c) != PointerEventsMode.Inherit),
            (StyleClassFamily.Stacking, c => c.Any(FiberZLayerCoordinator.IsStackingToken)),
            (StyleClassFamily.ZIndex, c => StyleZIndexClass.TryExtract(c, out _)),
            (StyleClassFamily.Order, c => StyleOrderClass.TryExtract(c, out _, out _)),
        };

        // A gradient activator with no stop list of its own draws only beside a colour stop, so each token is read
        // beside one; a stop opens no activator, so it sets no gradient bit of its own.
        private static string[] ArrayOf(string token, StyleClassFamily family)
            => family == StyleClassFamily.Gradient ? new[] { token, "from-red-500" } : new[] { token };

        private static IEnumerable<TestCaseData> Families()
            => s_readings.Select(r => new TestCaseData(r.Family).SetName(
                "Given_TheCorpusTokens_When_The" + r.Family + "ReadingActsOnOne_Then_ItsFamilyBitIsSet"));

        // Arrays allocated one after another, as a list's rows compose theirs. The table has ten slots to each of
        // them, so most hold their slot alone unless the slot follows where they were allocated.
        [Test]
        public void Given_AHundredLiveClassArrays_When_EachHasBeenRead_Then_TheTableStillHoldsMostOfThem()
        {
            // Arrange
            var tokens = Enumerable.Range(0, 16).Select(i => "c" + i).ToArray();
            var arrays = new string[100][];
            for (var i = 0; i < arrays.Length; i++)
            {
                arrays[i] = (string[])tokens.Clone();
            }
            var table = (string[][])typeof(V).Assembly.GetType("Velvet.StyleClassFamilies")
                .GetField("s_arrays", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

            // Act
            foreach (var array in arrays)
            {
                StyleClassFamilies.Has(array, StyleClassFamily.Gap);
            }

            // Assert
            Assert.That(arrays.Count(table.Contains), Is.GreaterThanOrEqualTo(80));
        }

        [TestCaseSource(nameof(Families))]
        public void Given_TheCorpusTokens_When_AFamilysReadingActsOnOne_Then_ItsFamilyBitIsSet(StyleClassFamily family)
        {
            // Arrange
            var acts = s_readings.Single(r => r.Family == family).Acts;
            var read = Corpus().Select(t => ArrayOf(t, family)).Where(acts).ToArray();

            // Act
            var unflagged = read.Length == 0
                ? new[] { "no corpus token is read by " + family }
                : read.Where(c => !StyleClassFamilies.Has(c, family)).Select(c => c[0]).ToArray();

            // Assert
            Assert.That(unflagged, Is.Empty);
        }
    }
}
