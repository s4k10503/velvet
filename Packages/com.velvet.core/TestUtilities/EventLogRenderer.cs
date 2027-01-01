using System;
using UnityEngine.UIElements;
using Velvet.TestUtilities.Rendering;

namespace Velvet.TestUtilities
{
    /// <summary>
    /// A renderer an <see cref="EventLog"/> fixture mounts its trees through, so that one case runs once per entry
    /// of <see cref="All"/>: the fixture declares <c>[TestFixtureSource(typeof(EventLogRenderer),
    /// nameof(EventLogRenderer.All))]</c> and takes the renderer it runs on in its constructor.
    /// </summary>
    public abstract class EventLogRenderer
    {
        /// <summary>What a case about a UI Toolkit element runs on.</summary>
        public static readonly EventLogRenderer UIToolkit = new UIToolkitRenderer();

        /// <summary>The renderers the parameterised <see cref="EventLog"/> fixtures run on.</summary>
        public static readonly EventLogRenderer[] All = { UIToolkit, new TestHostRenderer() };

        /// <summary>Mounts <paramref name="tree"/> into a container of its own.</summary>
        public abstract MountedEventLogTree Mount(VNode tree, MountOptions? options = null);

        /// <summary>A fresh container a <c>V.Portal</c> in a mounted tree can render into.</summary>
        public abstract object CreatePortalTarget();

        private sealed class UIToolkitRenderer : EventLogRenderer
        {
            public override MountedEventLogTree Mount(VNode tree, MountOptions? options = null)
                => new DrainedTree(options == null
                    ? V.Mount(new VisualElement(), tree)
                    : V.Mount(new VisualElement(), tree, options));

            public override object CreatePortalTarget() => new VisualElement();

            public override string ToString() => "UIToolkit";
        }

        // Its host operations go to a log of their own, so that a case reads the same string on both renderers.
        private sealed class TestHostRenderer : EventLogRenderer
        {
            public override MountedEventLogTree Mount(VNode tree, MountOptions? options = null)
                => new DrainedTree(TestRenderer.Create(tree, options).Tree);

            public override object CreatePortalTarget() => TestNode.Container();

            public override string ToString() => "TestHost";
        }

        private sealed class DrainedTree : MountedEventLogTree
        {
            private readonly MountedTree _tree;

            internal DrainedTree(MountedTree tree) => _tree = tree;

            internal override MountedTree Tree => _tree;

            // Bypasses: what MountedTreeTestExtensions.DrainForTest bypasses, which it calls.
            public override void DrainForTest() => _tree.DrainForTest();

            // Bypasses: what FiberBatchSchedulerTestExtensions.DrainDelayedForTest and MountedTreeTestExtensions.FlushEffectsForTest bypass, which it calls.
            public override void DrainTransitionsForTest()
            {
                _tree.GetSchedulerForTest().DrainDelayedForTest();
                _tree.FlushEffectsForTest();
            }

            public override void Dispose() => _tree.Dispose();
        }
    }

    /// <summary>A tree an <see cref="EventLogRenderer"/> mounted. Unmounts on Dispose.</summary>
    public abstract class MountedEventLogTree : IDisposable
    {
        /// <summary>For a case about what the core keeps for the tree.</summary>
        internal abstract MountedTree Tree { get; }

        /// <summary>
        /// Renders what is queued and runs the passive effects the commits left pending, as
        /// <see cref="MountedTreeTestExtensions.DrainForTest"/> does for a tree <c>V.Mount</c> returned.
        /// </summary>
        // Bypasses: what each renderer's drain bypasses; DrainedTree's is MountedTreeTestExtensions.DrainForTest's.
        public abstract void DrainForTest();

        /// <summary>
        /// As <see cref="DrainForTest"/>, and renders the Transition-lane work queued too, after the work queued on
        /// the other lanes.
        /// </summary>
        // Bypasses: what each renderer's drain bypasses; DrainedTree's is FiberBatchSchedulerTestExtensions.DrainDelayedForTest's and MountedTreeTestExtensions.FlushEffectsForTest's.
        public abstract void DrainTransitionsForTest();

        /// <summary>Unmounts the tree.</summary>
        public abstract void Dispose();
    }
}
