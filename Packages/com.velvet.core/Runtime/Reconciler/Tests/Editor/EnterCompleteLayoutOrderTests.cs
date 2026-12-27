using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins that an enter with nothing to animate reports its completion once the layout effects of the commit that
    /// shows it have run, whatever else that commit holds.
    /// </summary>
    [TestFixture]
    internal sealed class EnterCompleteLayoutOrderTests
    {
        private static readonly Dictionary<string, MotionVariant> s_fade = new()
        {
            ["hidden"] = "opacity-0", ["visible"] = "opacity-100",
        };

        private static Func<VNode> s_scene;
        private static string s_setByTheLayoutEffect;
        private static string s_readOnComplete;

        [SetUp]
        public void SetUp()
        {
            s_setByTheLayoutEffect = "nothing yet";
            s_readOnComplete = "never completed";
        }

        [Test]
        public void Given_AMotionWithNothingToAnimate_When_ItMounts_Then_ItsCompletionReadsWhatTheLayoutEffectSet()
        {
            // Arrange
            s_scene = static () => Entering();

            // Act
            using var mounted = V.Mount(new VisualElement(), V.Component(AppRender, key: "app"));

            // Assert
            Assert.That(s_readOnComplete, Is.EqualTo("set"));
        }

        // GREEN_ON_BASE(characterization): the base held the completion back only where a ref waited for the commit.
        [Test]
        public void Given_AMotionWithNothingToAnimateBesideARef_When_ItMounts_Then_ItsCompletionReadsWhatTheLayoutEffectSet()
        {
            // Arrange
            s_scene = static () => V.Div(refCallback: static _ => null, children: new VNode[] { Entering() });

            // Act
            using var mounted = V.Mount(new VisualElement(), V.Component(AppRender, key: "app"));

            // Assert
            Assert.That(s_readOnComplete, Is.EqualTo("set"));
        }

        [Test]
        public void Given_APresenceChildWithNothingToAnimate_When_ItEnters_Then_ItsCompletionReadsWhatTheLayoutEffectSet()
        {
            // Arrange
            s_scene = static () => V.AnimatePresence(children: new VNode[] { Entering() });

            // Act
            using var mounted = V.Mount(new VisualElement(), V.Component(AppRender, key: "app"));

            // Assert
            Assert.That(s_readOnComplete, Is.EqualTo("set"));
        }

        private static VNode Entering()
            => V.Motion(key: "box", variants: s_fade, initial: "hidden", animate: "visible",
                transition: StyleTransitionConfig.None, onEnterComplete: static () => s_readOnComplete = s_setByTheLayoutEffect);

        [Component(Compiler = false)]
        private static VNode AppRender()
        {
            Hooks.UseLayoutEffect(static () =>
            {
                s_setByTheLayoutEffect = "set";
                return (Action)null;
            }, Array.Empty<object>());
            return s_scene();
        }
    }
}
