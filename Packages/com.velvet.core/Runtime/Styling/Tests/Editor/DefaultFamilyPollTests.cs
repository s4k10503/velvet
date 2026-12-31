using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies when <see cref="DefaultFamilyRoots"/> polls a held element's panel: with one poll, while the element is
    /// on the panel, held, and a default family resolves, and that the poll rests while the panel is still.
    /// </summary>
    [TestFixture]
    internal sealed class DefaultFamilyPollTests
    {
        private static FontAsset s_sans;

        private HeadlessEditorPanelHost _host;
        private VisualElement _element;
        private IDisposable _hold;
        private double _seconds;

        [SetUp]
        public void SetUp()
        {
            VelvetFonts.Clear();
            s_sans = s_sans != null
                ? s_sans
                : FontAsset.CreateFontAsset(Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
            VelvetFonts.Register(new VelvetFontFamily("sans",
                new VelvetFontWeightEntry { weight = VelvetFontWeight.Normal, upright = s_sans }));
            VelvetFonts.DefaultFamily = "sans";
            _host = new HeadlessEditorPanelHost();
            _seconds = 1;
            EditorPanelTestHelpers.SetPanelTimeFunction(_host.Panel, () => _seconds);
            _element = new VisualElement();
            _host.Root.Add(_element);
        }

        [TearDown]
        public void TearDown()
        {
            _hold?.Dispose();
            _hold = null;
            VelvetFonts.Clear();
            _host.Dispose();
        }

        // Empty before anything has been polled on the panel.
        private PanelTicker.Poll[] PollsRunning()
        {
            var tickers = typeof(PanelTicker).GetField("s_tickers", BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);
            var args = new object[] { _host.Panel, null };
            if (!(bool)tickers.GetType().GetMethod("TryGetValue").Invoke(tickers, args))
            {
                return Array.Empty<PanelTicker.Poll>();
            }
            var polls = (IEnumerable<PanelTicker.Poll>)typeof(PanelTicker)
                .GetField("_polls", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(args[1]);
            return polls.Where(poll => !poll.Stopped).ToArray();
        }

        private void TickFiveTimes()
        {
            for (var i = 0; i < 5; i++)
            {
                _seconds += 0.02;
                EditorPanelTestHelpers.DriveSchedulerOnce(_host.Panel);
            }
        }

        private static long? RanAt(PanelTicker.Poll poll)
            => (long?)typeof(PanelTicker.Poll).GetField("_ranAt", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(poll);

        [Test]
        public void Given_AHeldElement_When_TheStillPanelTicksOn_Then_ThePollDoesNotRunAgain()
        {
            // Arrange
            _hold = DefaultFamilyRoots.Hold(_element);
            var poll = PollsRunning().Single();
            TickFiveTimes();
            var ranAt = RanAt(poll);

            // Act
            TickFiveTimes();

            // Assert
            Assert.That(RanAt(poll), Is.EqualTo(ranAt ?? -1));
        }

        [Test]
        public void Given_AHeldElement_When_ItIsDecidedAgain_Then_OnePollRuns()
        {
            // Arrange
            _hold = DefaultFamilyRoots.Hold(_element);

            // Act
            DefaultFamilyRoots.Overwritten(_element);

            // Assert
            Assert.That(PollsRunning().Length, Is.EqualTo(1));
        }

        [Test]
        public void Given_AnElementAttachingWithItsParent_When_TheParentsHandlerHoldsIt_Then_OnePollRuns()
        {
            // Arrange
            var parent = new VisualElement();
            parent.Add(_element);
            parent.RegisterCallback<AttachToPanelEvent>(_ => _hold = DefaultFamilyRoots.Hold(_element));

            // Act
            _host.Root.Add(parent);

            // Assert
            Assert.That(PollsRunning().Length, Is.EqualTo(1));
        }

        [Test]
        public void Given_AHeldElement_When_ItLeavesThePanel_Then_ItsPollHasStopped()
        {
            // Arrange
            _hold = DefaultFamilyRoots.Hold(_element);
            var poll = PollsRunning().Single();

            // Act
            _element.RemoveFromHierarchy();

            // Assert
            Assert.That(poll.Stopped, Is.True);
        }

        [Test]
        public void Given_AHeldElementWhoseDefaultFamilyWasTakenAway_When_ItIsSetAgain_Then_OnePollRuns()
        {
            // Arrange
            _hold = DefaultFamilyRoots.Hold(_element);
            VelvetFonts.DefaultFamily = null;

            // Act
            VelvetFonts.DefaultFamily = "sans";

            // Assert
            Assert.That(PollsRunning().Length, Is.EqualTo(1));
        }

        [Test]
        public void Given_AHeldElement_When_ItIsReleased_Then_ItKeepsNoneOfTheCallbacksTheHoldRegistered()
        {
            // Arrange
            var before = CallbackRegistryProbe.BubbleUpCallbackCount(_element);
            _hold = DefaultFamilyRoots.Hold(_element);
            var held = CallbackRegistryProbe.BubbleUpCallbackCount(_element);

            // Act
            _hold.Dispose();
            _hold = null;

            // Assert
            Assert.That(held > before ? CallbackRegistryProbe.BubbleUpCallbackCount(_element) : (int?)null,
                Is.EqualTo(before));
        }
    }
}
