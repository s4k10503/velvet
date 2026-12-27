using System;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins a <c>V.Portal</c>'s mount as part of the wave that renders it, each case the sequence react-dom 19.1 produces
    /// for the same tree: a component rendered after it reads what an earlier one's patch had not yet changed, and a
    /// boundary mounted inside it that shows its fallback reports its catch ahead of what the fallback throws as it
    /// attaches, which goes to the boundary above the Portal.
    /// </summary>
    [TestFixture]
    internal sealed class PortalMountInAWaveTests
    {
        private static VisualElement s_target;
        private static Label s_label;
        private static bool s_thrown;

        private static readonly Func<VisualElement, Action> s_holdLabel = element =>
        {
            s_label = (Label)element;
            return static () => { };
        };

        private HeadlessEditorPanelHost _host;

        [SetUp]
        public void SetUp()
        {
            _host = new HeadlessEditorPanelHost();
            s_target = new VisualElement();
            s_label = null;
            s_thrown = false;
        }

        [TearDown]
        public void TearDown()
        {
            _host?.Dispose();
            _host = null;
        }

        [Component]
        private static VNode Patcher()
        {
            var (text, _) = EventLog.UseState("Text", "before");
            return V.Label(text: text, refCallback: s_holdLabel);
        }

        [Component]
        private static VNode PortalOfADiv()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(children: new VNode[]
            {
                shown ? V.Portal(s_target, new VNode[] { V.Div() }, key: "portal") : null,
            });
        }

        [Component(Compiler = false)]
        private static VNode Reader()
        {
            EventLog.UseState("Read", 0);
            EventLog.UseRender("Reader", s_label?.text);
            return V.Div();
        }

        [Component]
        private static VNode PatcherThenPortalThenReader()
            => V.Fragment(
                V.Component(Patcher, key: "patcher"),
                V.Component(PortalOfADiv, key: "portal"),
                V.Component(Reader, key: "reader"));

        // GREEN_ON_BASE(characterization): the base applies the wave's writes once its last component has rendered.
        // Have Reconciler.FinishTopLevelPass end the pass inside a wave where a Portal mount is queued, and the reader reads
        // `after`.
        [Test]
        public void Given_AComponentPatchingALabelAheadOfOneWhosePortalMounts_When_OneDrainRendersBothAndALaterComponentReadingTheLabel_Then_TheLaterComponentReadsTheTextFromBeforeThePatch()
        {
            // Arrange
            var log = new EventLog();
            using var mounted = V.Mount(new VisualElement(), log.Provide(V.Component(PatcherThenPortalThenReader)));
            log.Clear();

            // Act
            log.Setter<string>("Text").Invoke("after");
            log.Setter<bool>("Shown").Invoke(true);
            log.Setter<int>("Read").Invoke(1);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log + " target:" + s_target.childCount, Is.EqualTo("render:Reader=before target:1"));
        }

        internal sealed class FirstAttachThrower : VisualElement
        {
            public FirstAttachThrower() => RegisterCallback<AttachToPanelEvent>(_ =>
            {
                if (s_thrown) return;
                s_thrown = true;
                throw new InvalidOperationException("attach:" + name);
            });
        }

        [Component]
        private static VNode ThrowsInRender() => throw new InvalidOperationException("render:Child");

        [Component(IsErrorBoundary = true, DisplayName = "Inner")]
        private static VNode BoundaryInThePortal()
        {
            Hooks.UseFallback(_ => V.Custom<FirstAttachThrower>(name: "F"));
            return V.Component(ThrowsInRender, key: "child");
        }

        [Component]
        private static VNode PortalOfABoundary()
        {
            var (shown, _) = EventLog.UseState("Shown", false);
            return V.Div(children: new VNode[]
            {
                shown
                    ? V.Portal(s_target, new VNode[] { V.Component(BoundaryInThePortal, key: "inner") }, key: "portal")
                    : null,
            });
        }

        [Component(IsErrorBoundary = true, DisplayName = "Outer")]
        private static VNode BoundaryAboveThePortal()
        {
            Hooks.UseFallback(_ => V.Div());
            return V.Component(PortalOfABoundary, key: "host");
        }

        // GREEN_ON_BASE(characterization): the base files what placing a Portal's child throws for the wave to route.
        // Drop the wave.Fail call of ChildReconciler.PlaceStaged and `caught:Outer:attach:F` is missing.
        [Test]
        public void Given_ABoundaryMountingInAPortalWhoseFallbackThrowsAsItAttaches_When_ItCatchesItsChildsRenderError_Then_ItReportsThatAndTheBoundaryAboveThePortalTheAttachError()
        {
            // Arrange — on a panel, which is what runs an attach callback
            var mountPoint = new VisualElement();
            _host.Root.Add(mountPoint);
            _host.Root.Add(s_target);
            var log = new EventLog();
            using var mounted = V.Mount(mountPoint, log.Provide(V.Component(BoundaryAboveThePortal)), log.ReportingErrors());

            // Act
            log.Setter<bool>("Shown").Invoke(true);
            mounted.GetSchedulerForTest().DrainImmediateForTest();

            // Assert
            Assert.That(log.ToString(), Is.EqualTo("caught:Inner:render:Child caught:Outer:attach:F"));
        }
    }
}
