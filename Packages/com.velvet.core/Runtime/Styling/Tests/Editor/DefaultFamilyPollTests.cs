using System;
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
        private PanelPollProbe _probe;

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
            _probe = new PanelPollProbe(_host.Panel);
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

        // GREEN_ON_BASE(refactor): the base starts and stops this poll the same way, from code of its own.
        [Test]
        public void Given_AHeldElement_When_TheStillPanelTicksOn_Then_ThePollDoesNotRunAgain()
        {
            // Arrange
            _hold = DefaultFamilyRoots.Hold(_element);
            _probe.Tick(passes: 5);
            var before = _probe.LastRun;

            // Act
            _probe.Tick(passes: 5);

            // Assert
            Assert.That(_probe.LastRun, Is.EqualTo(before > 0 ? before : -2));
        }

        // GREEN_ON_BASE(refactor): the base starts and stops this poll the same way, from code of its own.
        [Test]
        public void Given_AHeldElement_When_ItIsDecidedAgain_Then_OnePollRuns()
        {
            // Arrange
            _hold = DefaultFamilyRoots.Hold(_element);

            // Act
            DefaultFamilyRoots.Overwritten(_element);

            // Assert
            Assert.That(_probe.Running, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(refactor): the base starts and stops this poll the same way, from code of its own.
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
            Assert.That(_probe.Running, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(refactor): the base starts and stops this poll the same way, from code of its own.
        [Test]
        public void Given_AHeldElement_When_ItLeavesThePanel_Then_ItsPollHasStopped()
        {
            // Arrange
            _hold = DefaultFamilyRoots.Hold(_element);
            var before = _probe.Running;

            // Act
            _element.RemoveFromHierarchy();

            // Assert
            Assert.That(before == 1 ? _probe.Running : -1, Is.Zero);
        }

        // GREEN_ON_BASE(refactor): the base starts and stops this poll the same way, from code of its own.
        [Test]
        public void Given_AHeldElementWhoseDefaultFamilyWasTakenAway_When_ItIsSetAgain_Then_OnePollRuns()
        {
            // Arrange
            _hold = DefaultFamilyRoots.Hold(_element);
            VelvetFonts.DefaultFamily = null;

            // Act
            VelvetFonts.DefaultFamily = "sans";

            // Assert
            Assert.That(_probe.Running, Is.EqualTo(1));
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
