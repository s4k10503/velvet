using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies the array a mount's theme decides a parsed class list to: the parsed one itself where no theme key
    /// reaches it, else one array while the theme and the list stand, read without allocating, and held no longer than
    /// they are.
    /// </summary>
    internal sealed class ThemeClassListDecisionTests : PanelTestBase
    {
        private const string SheetPath = "Assets/VelvetThemeClassListDecision.uss";
        private const string Neutral = "--unread: 1px;";
        private const int Sheets = 10;

        private static StateUpdater<string> s_setClass;

        [Component]
        private static VNode RenderSwitchable()
        {
            var (className, setClass) = Hooks.UseState("border-2 p-4");
            s_setClass = setClass;
            return className == "gone" ? null : V.Div(name: "leaf", className: className);
        }

        public override void TearDown()
        {
            s_setClass = default;
            try
            {
                base.TearDown();
            }
            finally
            {
                AssetDatabase.DeleteAsset(SheetPath);
            }
        }

        protected override void LoadStyleSheets() => VelvetStyleUtilities.AttachTo(_window.rootVisualElement);

        private static StyleSheet Sheet(string declarations)
        {
            File.WriteAllText(SheetPath, ":root {\n    " + declarations + "\n}\n");
            AssetDatabase.ImportAsset(SheetPath, ImportAssetOptions.ForceSynchronousImport);
            return AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath);
        }

        private void Attach(string declarations) => _window.rootVisualElement.styleSheets.Add(Sheet(declarations));

        private VisualElement Mount(string className)
        {
            _mounted = V.Mount(_window.rootVisualElement, V.Div(name: "leaf", className: className));
            ForcePanelUpdate(_window.rootVisualElement.panel);
            return _window.rootVisualElement.Q<VisualElement>("leaf");
        }

        // Past the next poll of the sheets, and the frames that follow it.
        private void Settle()
        {
            var panel = _window.rootVisualElement.panel;
            ForcePanelUpdate(panel);
            System.Threading.Thread.Sleep(110);
            for (var i = 0; i < 3; i++)
            {
                EditorPanelTestHelpers.DriveSchedulerOnce(panel);
                ForcePanelUpdate(panel);
            }
        }

        [Test]
        public void Given_AnElementAKeyCouldReach_When_ItLeavesTheTree_Then_TheMountKeepsNoRecordOfItsClasses()
        {
            // Arrange
            _mounted = V.Mount(_window.rootVisualElement, V.Component(RenderSwitchable, key: "switchable"));
            var records = _mounted.Root.Reconciler.HostContext().Host.Styling.ThemedClasses;
            var before = records.Count;

            // Act
            s_setClass.Invoke("gone");
            _mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(before - records.Count, Is.EqualTo(1));
        }

        [Test]
        public void Given_AClassNoKeyCouldReach_When_ItsElementIsMounted_Then_TheMountKeepsNoRecordOfIt()
        {
            // Act
            var leaf = Mount("flex");

            // Assert
            Assert.That(_mounted.Root.Reconciler.HostContext().Host.Styling.ThemedClasses.ContainsKey(leaf), Is.False);
        }

        // The list Decide gives classNames under the mount's scope.
        private string[] Decided(string classNames)
            => StyleThemeTokens.Decide(_mounted.Root.Reconciler.HostContext(), ((ElementNode)V.Div(className: classNames)).ClassNames);

        [Test]
        public void Given_AThemeThatDecidesAClassListAnotherWay_When_TwoRendersAskForIt_Then_BothGetOneArray()
        {
            // Arrange
            Attach("--spacing: 3px;");
            Mount("flex");
            var first = Decided("p-13 pt-2");

            // Act
            var second = Decided("p-13 pt-2");

            // Assert — an array the default theme made would be one for both without the theme deciding.
            Assert.That(ReferenceEquals(first, V.Div(className: "p-13 pt-2").ClassNames) ? null : second, Is.SameAs(first));
        }

        [Test]
        public void Given_AListTheThemeDecided_When_ItIsDecidedAgain_Then_ItIsItself()
        {
            // Arrange
            Attach("--spacing: 3px;");
            Mount("flex");
            var decided = Decided("p-13 pt-2");

            // Act
            var again = StyleThemeTokens.Decide(_mounted.Root.Reconciler.HostContext(), decided);

            // Assert
            Assert.That(ReferenceEquals(decided, V.Div(className: "p-13 pt-2").ClassNames) ? null : again, Is.SameAs(decided));
        }

        [Test]
        public void Given_NoThemeKey_When_AClassListIsDecided_Then_ItIsTheParsedArray()
        {
            // Arrange
            Mount("flex");
            var parsed = V.Div(className: "p-13 pt-2").ClassNames;

            // Act
            var decided = StyleThemeTokens.Decide(_mounted.Root.Reconciler.HostContext(), parsed);

            // Assert
            Assert.That(decided, Is.SameAs(parsed));
        }

        // The blocks one more read of an element's classes allocates, as each render of the element makes it.
        private int BlocksPerRead(VisualElement element, string[] classNames)
        {
            using var scope = StyleThemeTokens.Use(_mounted.Root.Reconciler.HostContext());
            Action read = () => FiberNodePatcher.AsWritten(element, classNames);
            for (var i = 0; i < 64; i++)
            {
                read();
            }
            return GCAllocationProbe.MedianBlocksDuring(read);
        }

        [TestCase(Neutral)]
        [TestCase("--spacing: 3px;")]
        public void Given_AClassListReadBefore_When_ARenderReadsItAgain_Then_NothingIsAllocated(string declaration)
        {
            // Arrange
            Attach(declaration);
            var leaf = Mount("flex");
            var classNames = V.Div(className: "p-13 pt-2 text-center").ClassNames;

            // Act
            var blocks = BlocksPerRead(leaf, classNames);

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [Test]
        public void Given_AFieldsClassListReadBefore_When_ARenderReadsItAgain_Then_NothingIsAllocated()
        {
            // Arrange
            Attach("--spacing: 3px;");
            Mount("flex");
            var classNames = V.Div(className: "p-13 pt-2 bg-red-500").ClassNames;

            // Act
            var blocks = BlocksPerRead(new TextField(), classNames);

            // Assert
            Assert.That(blocks, Is.Zero);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private List<WeakReference> ScopesOfSheets()
        {
            var scopes = new List<WeakReference>();
            for (var i = 0; i < Sheets; i++)
            {
                Sheet("--spacing: " + (i + 3) + "px;");
                Settle();
                scopes.Add(new WeakReference(_mounted.Root.Reconciler.HostContext().Host.Styling.ThemeScope));
            }
            return scopes;
        }

        // GC.Collect leaves an object a stale stack slot still names, so the count is of the many.
        private static int Alive(List<WeakReference> references)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return references.Count(reference => reference.IsAlive);
        }

        [Test]
        public void Given_AThemeChangedManyTimes_When_ACollectRuns_Then_MostOfItsEarlierDecisionsAreCollected()
        {
            // Arrange
            Attach(Neutral);
            Mount("p-13 pt-2");
            Settle();
            var scopes = ScopesOfSheets();

            // Act
            var alive = Alive(scopes);

            // Assert
            Assert.That(alive, Is.LessThan(Sheets / 2));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private List<WeakReference> DecidedOnce()
        {
            var decided = new List<WeakReference>();
            for (var i = 0; i < 64; i++)
            {
                var parsed = StyleClassOrigin.Parsed(new[] { "p-13", "pt-2", "left-[" + i + "px]" });
                decided.Add(new WeakReference(StyleThemeTokens.Decide(_mounted.Root.Reconciler.HostContext(), parsed)));
            }
            return decided;
        }

        [Test]
        public void Given_ClassListsNoNodeHoldsAnyMore_When_ACollectRuns_Then_MostOfTheirDecisionsAreCollected()
        {
            // Arrange
            Attach("--spacing: 3px;");
            Mount("flex");
            var decided = DecidedOnce();

            // Act
            var alive = Alive(decided);

            // Assert
            Assert.That(alive, Is.LessThan(32));
        }
    }
}
