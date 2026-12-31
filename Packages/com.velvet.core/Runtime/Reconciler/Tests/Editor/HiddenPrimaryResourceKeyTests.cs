#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins how long a <c>Hooks.Use</c> resource lives where its key changes below a <c>V.Suspense</c> showing its
    /// fallback: until a render that no longer reads it is shown.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenPrimaryResourceKeyTests
    {
        private static readonly Dictionary<string, VelvetTaskCompletionSource<int>> s_reads = new();
        private static readonly List<string> s_started = new();
        private static StateUpdater<string> s_setKey;

        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_started.Clear();
            s_reads["a"] = new VelvetTaskCompletionSource<int>();
            s_reads["b"] = new VelvetTaskCompletionSource<int>();
            s_reads["settled"] = new VelvetTaskCompletionSource<int>();
            s_reads["settled"].TrySetResult(1);
        }

        [Component]
        private static VNode Reader(string key)
        {
            Hooks.Use(() =>
            {
                s_started.Add(key);
                return s_reads[key].Task;
            }, key);
            return V.Label(text: key);
        }

        [Component]
        private static VNode Host()
        {
            var (key, setKey) = Hooks.UseState("a");
            s_setKey = setKey;
            return V.Suspense(fallback: V.Div(), children: new VNode[] { V.Component(Reader, key, key: "reader") });
        }

        [Component(Compiler = false)]
        private static VNode Beside() => V.Label();

        private static readonly VNode s_sameEachTime = V.Div(children: new VNode[] { V.Component(Beside) });

        // A reader for each key but the empty one, beside a node the host hands back by instance.
        [Component(Compiler = false)]
        private static VNode HostOfAReaderForEachKey()
        {
            var (key, setKey) = Hooks.UseState("a");
            s_setKey = setKey;
            return V.Div(children: new[]
            {
                s_sameEachTime,
                V.Div(children: new VNode[]
                {
                    V.Suspense(fallback: V.Div(), children: new[] { key == "" ? null : V.Component(Reader, key, key: key) }),
                }),
            });
        }

        private static readonly VNode s_sameReaderEachTime = V.Div(children: new VNode[] { V.Component(Reader, "settled") });

        [Component(Compiler = false)]
        private static VNode HostOfAReaderBesideOneItHandsBack()
        {
            var (key, setKey) = Hooks.UseState("a");
            s_setKey = setKey;
            return V.Div(children: new[]
            {
                s_sameReaderEachTime,
                V.Div(children: new VNode[]
                {
                    V.Suspense(fallback: V.Div(), children: new[] { key == "" ? null : V.Component(Reader, key, key: key) }),
                }),
            });
        }

        private static void Show(MountedTree mounted, string key)
        {
            s_setKey.Invoke(key);
            mounted.DrainForTest();
        }

        private static void Resolve(MountedTree mounted, string key)
        {
            s_reads[key].TrySetResult(1);
            mounted.DrainForTest();
        }

        [Test]
        public void Given_AReaderNeverShown_When_ItsKeyChangesAndGoesBackBeforeAnyReadSettles_Then_EachKeyIsReadOnce()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(Host));
            mounted.DrainForTest();

            // Act
            Show(mounted, "b");
            Show(mounted, "a");

            // Assert
            Assert.That(string.Join(" ", s_started), Is.EqualTo("a b"));
        }

        [Test]
        public void Given_AShownReader_When_ItsKeyChangesToAPendingReadAndGoesBack_Then_EachKeyIsReadOnce()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(Host));
            Resolve(mounted, "a");

            // Act
            Show(mounted, "b");
            Show(mounted, "a");

            // Assert
            Assert.That(string.Join(" ", s_started), Is.EqualTo("a b"));
        }

        // GREEN_ON_BASE(characterization): the base lets the replaced read go in the hidden render already.
        // Leaving out the DisposeReplacedAsync call of FiberPassJournal.Close reddens it.
        [Test]
        public void Given_AReaderWhoseKeyChangedWhileHidden_When_TheNewReadIsShownAndTheKeyGoesBack_Then_TheFirstKeyIsReadAgain()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(Host));
            mounted.DrainForTest();
            Show(mounted, "b");
            Resolve(mounted, "b");

            // Act
            Show(mounted, "a");

            // Assert
            Assert.That(string.Join(" ", s_started), Is.EqualTo("a b a"));
        }

        [Test]
        public void Given_AReaderNeverShownBesideANodeRenderedAlike_When_AnotherTakesItsPlaceAndItComesBack_Then_ItReadsAgain()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostOfAReaderForEachKey));
            mounted.DrainForTest();
            Show(mounted, "b");

            // Act
            Show(mounted, "a");

            // Assert
            Assert.That(string.Join(" ", s_started), Is.EqualTo("a b a"));
        }

        [Test]
        public void Given_AReaderNeverShownBesideANodeRenderedAlike_When_ItIsTakenAwayAndComesBack_Then_ItReadsAgain()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostOfAReaderForEachKey));
            mounted.DrainForTest();
            Show(mounted, "");

            // Act
            Show(mounted, "a");

            // Assert
            Assert.That(string.Join(" ", s_started), Is.EqualTo("a a"));
        }

        [Test]
        public void Given_AReaderNeverShownBesideAnotherReaderHandedBack_When_ItIsTakenAwayAndComesBack_Then_ItReadsAgain()
        {
            // Arrange
            using var mounted = V.Mount(_root, V.Component(HostOfAReaderBesideOneItHandsBack));
            mounted.DrainForTest();
            s_started.Clear();
            Show(mounted, "");

            // Act
            Show(mounted, "a");

            // Assert
            Assert.That(string.Join(" ", s_started), Is.EqualTo("a"));
        }
    }
}
