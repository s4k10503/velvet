#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins how long a <c>Hooks.Use</c> resource lives that a component in a <c>V.Memoized</c> below a <c>V.Suspense</c>
    /// started and never showed: while the output still holds that memo.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenPrimaryMemoResourceTests
    {
        private static readonly List<string> s_started = new();
        private static readonly VNode s_memoEachTime
            = V.Div(children: new VNode[] { V.Memoized(static () => V.Component(Beside)) });
        private static readonly VNode s_listEachTime = V.Div(children: new VNode[]
        {
            V.VirtualList(new[] { "row" }, item => item, 20f, _ => V.Component(Beside)),
        });
        private static readonly VNode s_readerEachTime = V.Div(children: new VNode[]
        {
            V.Suspense(fallback: V.Div(), children: new VNode[] { V.Memoized(static () => V.Component(Reader, "a")) }),
        });

        private static StateUpdater<string> s_setKey;
        private static VelvetTaskCompletionSource<int> s_read = null!;
        private static VNode s_beside = null!;
        private static VNode s_handedBack = null!;

        private VisualElement _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = new VisualElement();
            s_started.Clear();
            s_read = new VelvetTaskCompletionSource<int>();
        }

        [Component(Compiler = false)]
        private static VNode Beside() => V.Label();

        [Component(Compiler = false)]
        private static VNode Reader(string key)
        {
            Hooks.Use(() =>
            {
                s_started.Add(key);
                return s_read.Task;
            }, key);
            return V.Label(text: key);
        }

        [Component(Compiler = false)]
        private static VNode HostOfAMemoizedReader()
        {
            var (key, setKey) = Hooks.UseState("a");
            s_setKey = setKey;
            return V.Div(children: new[]
            {
                s_beside,
                V.Div(children: new VNode[]
                {
                    V.Suspense(fallback: V.Div(), children: new[]
                    {
                        key == "" ? null : V.MemoizedWithKey(key, () => V.Component(Reader, key), key),
                    }),
                }),
            });
        }

        [Component(Compiler = false)]
        private static VNode HostHandingANodeBack()
        {
            (_, s_setKey) = Hooks.UseState("");
            return V.Div(children: new[] { s_handedBack });
        }

        private static VNode ListOfReaders(params string[] keys)
            => V.Div(children: new VNode[]
            {
                V.VirtualList(keys, key => key, 20f, key => V.Div(children: new VNode[]
                {
                    V.Suspense(fallback: V.Div(), children: new VNode[] { V.Component(Reader, key) }),
                })),
            });

        // The viewport height a geometry pass would leave, which a mount off every panel measures none of.
        private static void SeedViewport(MountedTree mounted)
            => typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(mounted.Root.Reconciler.HostContext().Host.Elements.VirtualListControllers.Values.Single(), 50f);

        private static void Show(MountedTree mounted, string key)
        {
            s_setKey.Invoke(key);
            mounted.DrainForTest();
        }

        [TestCase(false, TestName = "Given_AMemoizedReaderNeverShownBesideAMemoHandedBack_When_ItIsTakenAwayAndComesBack_Then_ItReadsAgain")]
        [TestCase(true, TestName = "Given_AMemoizedReaderNeverShownBesideAListHandedBack_When_ItIsTakenAwayAndComesBack_Then_ItReadsAgain")]
        public void AMemoizedReaderTakenAwayAndBroughtBack(bool besideAList)
        {
            // Arrange
            s_beside = besideAList ? s_listEachTime : s_memoEachTime;
            using var mounted = V.Mount(_root, V.Component(HostOfAMemoizedReader));
            mounted.DrainForTest();
            Show(mounted, "");

            // Act
            Show(mounted, "a");

            // Assert
            Assert.That(string.Join(" ", s_started), Is.EqualTo("a a"));
        }

        // GREEN_ON_BASE(characterization): the base keeps what any memo handed back may mount.
        // Returning false for a memo at or below the node skipped in CarriedReads.StandsUnder reddens it.
        [Test]
        public void Given_AMemoizedReaderNeverShownInANodeHandedBack_When_ItsReadSettlesBehindAnotherRender_Then_ItIsShown()
        {
            // Arrange
            s_handedBack = s_readerEachTime;
            using var mounted = V.Mount(_root, V.Component(HostHandingANodeBack));
            mounted.DrainForTest();
            Show(mounted, "x");

            // Act
            s_read.TrySetResult(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(_root.DisplayedLabelTexts(" "), Is.EqualTo("a"));
        }

        // GREEN_ON_BASE(characterization): the base keeps what any list handed back may mount.
        // CarriedReads.HoldsList answering false reddens it.
        [Test]
        public void Given_AReaderNeverShownInAListHandedBack_When_ItsReadSettlesBehindAnotherRender_Then_ItIsShown()
        {
            // Arrange
            s_handedBack = ListOfReaders();
            using var mounted = V.Mount(_root, V.Component(HostHandingANodeBack));
            SeedViewport(mounted);
            s_handedBack = ListOfReaders("a");
            Show(mounted, "w");
            Show(mounted, "x");

            // Act
            s_read.TrySetResult(1);
            mounted.DrainForTest();

            // Assert
            Assert.That(_root.DisplayedLabelTexts(" "), Is.EqualTo("a"));
        }
    }
}
