using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Velvet.Tests
{
    /// <summary>
    /// Fails when the runtime gains a scheduled item that repeats or is put off, or an animation of the engine's, that is
    /// not listed here. A watch that
    /// compares what an element shows belongs on <c>ElementPoll</c> or <c>PanelTicker</c>, which run it only while the
    /// panel changes; an item of its own runs on every frame of a panel at rest, once for each element that has it.
    /// </summary>
    [TestFixture]
    internal sealed class ScheduledPollInventoryTests
    {
        private const string DrivesFrames = "writes a new value each frame while it runs";
        private const string WaitsOnAClock = "waits for a time or for one style pass, and ends";
        private const string OnePerPanel = "one for the panel, however many elements it reads";

        // Each file's items and animations, by what keeps each off the ticker.
        private static readonly Dictionary<string, string[]> s_listed = new()
        {
            ["Component/ParticlesDriver.cs"] = new[] { DrivesFrames },
            ["Component/SceneViewDriver.cs"] = new[] { DrivesFrames },
            ["Hooks/UseFrameDispatcher.cs"] = new[] { DrivesFrames },
            ["Reconciler/AnchoredDriver.cs"] = new[] { "follows a camera and a transform, which no panel reports" },
            ["Reconciler/DndActiveDrag.cs"] = new[] { WaitsOnAClock },
            ["Reconciler/DndAutoScroller.cs"] = new[] { DrivesFrames },
            ["Reconciler/DndDropAnimator.cs"] = new[] { DrivesFrames },
            ["Reconciler/FiberFontScope.cs"] = new[] { "one for a mounted tree, however many of its elements inherit a font" },
            ["Reconciler/FiberVirtualListController.cs"] = new[] { DrivesFrames },
            ["Styling/BorderPreflight.cs"] = new[] { WaitsOnAClock, "runs only while a side gives its colour up to a rule" },
            ["Styling/DivideDashPainter.cs"] = new[] { DrivesFrames },
            ["Styling/FirstStylePass.cs"] = new[] { WaitsOnAClock, WaitsOnAClock },
            ["Styling/LayoutIdLook.cs"] = new[] { DrivesFrames },
            ["Styling/LeadingLengthProbe.cs"] = new[] { "runs only for a line height in viewport units" },
            ["Styling/MotionLayoutIdDriver.cs"] = new[] { DrivesFrames },
            ["Styling/MotionOpacity.cs"] = new[] { DrivesFrames },
            ["Styling/PanelStyleChanges.cs"] = new[] { OnePerPanel },
            ["Styling/PanelTicker.cs"] = new[] { "is the ticker", "is the ticker" },
            ["Styling/ProjectedCornerFace.cs"] = new[]
            {
                DrivesFrames, "runs only while a layoutId projection draws the element", WaitsOnAClock,
            },
            ["Styling/RelationalTreeWatch.cs"] = new[] { OnePerPanel },
            ["Styling/SelectionTextOverlay.cs"] = new[] { "runs only while its input holds the focus" },
            ["Styling/StyleAnimateDriver.cs"] = new[] { DrivesFrames },
            ["Styling/StyleAnimationScheduler.cs"] = new[]
            {
                WaitsOnAClock, DrivesFrames, WaitsOnAClock, DrivesFrames, DrivesFrames,
                WaitsOnAClock, WaitsOnAClock, WaitsOnAClock, WaitsOnAClock, WaitsOnAClock, WaitsOnAClock, WaitsOnAClock,
                WaitsOnAClock, "waits for the spring that runs beside a play, and ends with it",
            },
            ["Styling/StyleFilterTransitionDriver.cs"] = new[] { DrivesFrames },
            ["Styling/StyleTransitionHold.cs"] = new[] { "runs only while an exit holds an element's transitions" },
            ["Styling/VelvetStyleUtilities.cs"] = new[] { WaitsOnAClock },
        };

        private static readonly Regex Repeats = new(@"\.\s*(Every|ExecuteLater)\s*\(|\.\s*experimental\s*\.\s*animation\b",
            RegexOptions.Compiled);

        private static readonly Regex Comment = new(@"//.*", RegexOptions.Compiled);

        [Test]
        public void Given_TheRuntimeSources_When_ScannedForRepeatingItems_Then_EachIsListed()
        {
            // Arrange
            var runtime = Path.GetFullPath("Packages/com.velvet.core/Runtime");

            // Act
            var found = Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories)
                .Select(path => (Name: Path.GetRelativePath(runtime, path).Replace('\\', '/'), Path: path))
                .Where(file => !file.Name.Contains("/Tests/"))
                .Select(file => (file.Name, Repeats.Matches(Comment.Replace(File.ReadAllText(file.Path), "")).Count))
                .Where(file => file.Count > 0)
                .Select(file => $"{file.Name}: {file.Count}")
                .OrderBy(line => line, StringComparer.Ordinal);

            // Assert
            Assert.That(string.Join("\n", found), Is.EqualTo(string.Join("\n", s_listed
                .Select(file => $"{file.Key}: {file.Value.Length}").OrderBy(line => line, StringComparer.Ordinal))));
        }
    }
}
