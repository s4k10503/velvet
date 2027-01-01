#nullable enable
using System;
using NUnit.Framework;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Pins what a UseMutation handle in a V.Activity shows and hears of its calls. Each case is the log TanStack Query
    /// 5.109.0 gives in react-dom 19.2.3 for the same steps, one line per step with the mount first; <c>option</c> is the
    /// options' OnSuccess and <c>call</c> the call's own.
    /// </summary>
    [TestFixtureSource(typeof(EventLogRenderer), nameof(EventLogRenderer.WithTheTestRenderer))]
    internal sealed class ActivityMutationEventLogTests : ActivityEventLogFixture
    {
        private static QueryClient s_client = null!;
        private static VelvetTaskCompletionSource<string> s_gate = null!;
        private static MutationResult<int, string> s_handle = null!;
        private static Action s_onOption = null!;

        public ActivityMutationEventLogTests(EventLogRenderer renderer) : base(renderer)
        {
        }

        [SetUp]
        public void SetUpClient()
        {
            s_client = new QueryClient();
            s_onOption = Note(() => "option");
        }

        [TearDown]
        public void TearDownClient()
        {
            s_gate?.TrySetResult("");
            s_client.Clear();
            VelvetTaskFrameDriverTestExtensions.DrainEditorUpdateForTest();
        }

        [Component(Compiler = false)]
        private static VNode Caller()
        {
            s_handle = Hooks.UseMutation(new MutationOptions<int, string>(
                MutationFn: static (_, _) => (s_gate = new VelvetTaskCompletionSource<string>()).Task,
                OnSuccess: static (_, _, _) =>
                {
                    s_onOption();
                    return VelvetTask.CompletedTask;
                }), s_client);
            EventLog.UseRender("M", s_handle.Status + (s_handle.Data == null ? "" : ":" + s_handle.Data));
            return V.Div();
        }

        private void MountCaller(bool hidden) => Mount(hidden, (hides, _) => Activity(hides, V.Component(Caller)));

        private Action Mutate => () => s_handle.Mutate(1, new MutateOptions<int, string>
        {
            OnSuccess = (_, _, _, _) => Note(() => "call")(),
        });

        private static void SettleTheCall() => s_gate.TrySetResult("d");

        [Test]
        public void Given_ACallThatSettlesWhileHidden_When_ItsActivityShows_Then_TheHandleTakesTheResultAndItsOwnCallbackNeverRuns()
        {
            // Arrange
            MountCaller(false);

            // Act
            Play(Mutate, Hide, SettleTheCall, Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps("render:M=Idle", "render:M=Pending", "render:M=Pending", "option",
                "render:M=Pending render:M=Success:d")));
        }

        [Test]
        public void Given_ACallOnItsWay_When_ItsActivityHidesAndShowsBeforeItSettles_Then_ItsOwnCallbackRuns()
        {
            // Arrange
            MountCaller(false);

            // Act
            Play(Mutate, Hide, Show, SettleTheCall);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps("render:M=Idle", "render:M=Pending", "render:M=Pending",
                "render:M=Pending render:M=Pending", "option call render:M=Success:d")));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Given_ACallMadeWhileHidden_When_ItSettlesAndItsActivityShows_Then_OnlyTheShowRenders(bool mountedHidden)
        {
            // Arrange
            MountCaller(mountedHidden);

            // Act
            Play(mountedHidden ? static () => { } : Hide, Mutate, SettleTheCall, Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps("render:M=Idle", mountedHidden ? "" : "render:M=Idle", "", "option",
                "render:M=Success:d render:M=Success:d")));
        }

        [Test]
        public void Given_AHiddenHandle_When_ItIsResetAndItsCallSettles_Then_TheShowRendersItIdle()
        {
            // Arrange
            MountCaller(false);

            // Act
            Play(Mutate, Hide, static () => s_handle.Reset(), SettleTheCall, Show);

            // Assert
            Assert.That(Log, Is.EqualTo(Steps("render:M=Idle", "render:M=Pending", "render:M=Pending", "", "option",
                "render:M=Idle")));
        }
    }
}
