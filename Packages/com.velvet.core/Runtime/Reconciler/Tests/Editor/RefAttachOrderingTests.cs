using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.UIElements;
using Velvet.TestUtilities;

namespace Velvet.Tests
{
    /// <summary>
    /// Specifies when a callback ref attaches relative to the detach of the ref a replaced element
    /// carried. The general reconcile path creates the arriving element before it removes the
    /// departing one, so a ref that attaches at creation time would run its setup ahead of the
    /// departing element's cleanup — and the register-in-setup / unregister-in-cleanup idiom would
    /// then have the departing cleanup drop the arriving registration.
    /// <list type="bullet">
    /// <item>The departing element's cleanup runs before the arriving element's setup.</item>
    /// <item>Refs that change identity on elements patched in place run every cleanup before any setup
    /// too, though neither element departs, and a parked pass holds back the cleanup with the setup.</item>
    /// <item>A portal id registered by that idiom resolves to the arriving element afterwards.</item>
    /// <item>That order survives a pass split across slices, where the arrival is processed in one and
    /// the departure removed in a later one — including when an unrelated pass on the same context runs
    /// to completion in between, since the queue belongs to the context rather than to one pass.</item>
    /// <item>What a parked pass holds back is its own entries. An unrelated pass ending on that same
    /// context attaches the ref it created itself — early enough that the layout effect committed after
    /// it reads that ref — and so does a virtual list rendering a range from a scroll.</item>
    /// <item>What a setup reads of an earlier setup's writes is this pass's, not the previous pass's:
    /// the queued setups run as one sequence, so nothing separates a pair of them.</item>
    /// <item>A setup whose own element leaves while it runs leaves no ref entry behind for it, and the
    /// cleanup it returned still runs. Running at the pass boundary is what makes that reachable: a
    /// discrete event a setup dispatches from there commits synchronously, where one dispatched from
    /// inside the walk was held back.</item>
    /// <item>That same synchronous write decides two more of the queue's answers: a setup queued behind
    /// the writer whose element the write leaves without a ref does not run, and one whose element the
    /// write re-binds to another callback runs that callback before the same drain ends.</item>
    /// <item>An element a setup's writes create and then remove has its queued setup skipped.</item>
    /// <item>A ref dropped by one patch and carried again by a later one is attached again, rather than
    /// read as the ref still installed.</item>
    /// <item>A range update a patch drives hands its entries to the enclosing pass, whose removals are
    /// still ahead of it — the same departing-before-arriving order the cases above pin.</item>
    /// <item>The queue keeps no slot for a setup already run.</item>
    /// </list>
    /// The first three are driven by a leaf whose explicit key changes, which is what sends the pair down
    /// the create-then-remove branch of the general path rather than the in-place patch.
    /// </summary>
    [TestFixture]
    internal sealed class RefAttachOrderingTests : ReconcilerTestFixture
    {
        private const string ModalRootId = "ref-attach-ordering-modal-root";

        private static readonly List<string> s_log = new();

        [Component]
        private static VNode Screen(string which)
            => V.Div(key: which, name: which, refCallback: Tracked(which));

        [Component]
        private static VNode PortalHostScreen(string which)
            => V.Div(key: which, name: which, refCallback: RegisterModalRoot);

        private static Func<VisualElement, Action> Tracked(string which)
            => _ =>
            {
                s_log.Add("attach:" + which);
                return () => s_log.Add("detach:" + which);
            };

        private static Action RegisterModalRoot(VisualElement element)
        {
            FiberPortalRegistry.Register(ModalRootId, element);
            return () => FiberPortalRegistry.Unregister(ModalRootId);
        }

        // The tracked leaf first, then enough unchanged trailing keys that the keyed machine has somewhere
        // left to yield once it has processed the arrival.
        private static VNode[] TrackedListOf(string which)
        {
            var nodes = new VNode[6];
            nodes[0] = V.Div(key: which, name: which, refCallback: Tracked(which));
            for (var i = 1; i < nodes.Length; i++)
            {
                nodes[i] = V.Label(key: "filler" + i, text: "f" + i);
            }
            return nodes;
        }

        // TrackedListOf with the leaf's key held, so a new name patches the leaf in place and changes only
        // its ref's identity.
        private static VNode[] RetrackedListOf(string which)
        {
            var nodes = TrackedListOf(which);
            nodes[0] = V.Div(key: "leaf", name: "leaf", refCallback: Tracked(which));
            return nodes;
        }

        private static VisualElement s_selfRemoved;

        private static int s_selfRemovedCleanups;

        // The setup dispatches a discrete event whose handler stops rendering the very element the setup
        // was handed, in a render that runs once the commit running the setup has ended.
        private static Action SelfRemovingSetup(VisualElement element)
        {
            s_selfRemoved = element;
            element.parent?.Q<UnityEngine.UIElements.Button>("trigger")?.SimulateClick();
            return null;
        }

        // The same dispatch, returning the cleanup a setup that acquired a resource would return.
        private static Action SelfRemovingSetupWithCleanup(VisualElement element)
        {
            SelfRemovingSetup(element);
            return () => s_selfRemovedCleanups++;
        }

        [Component]
        private static VNode SelfRemovingHost(Func<VisualElement, Action> setup)
        {
            var (show, setShow) = Hooks.UseState(true);
            return V.Div(children: show
                ? new VNode[]
                {
                    V.Button(name: "trigger", onClick: () => setShow.Invoke(false)),
                    V.Div(name: "victim", refCallback: setup),
                }
                : new VNode[]
                {
                    V.Button(name: "trigger", onClick: () => setShow.Invoke(false)),
                });
        }

        private static VisualElement s_seenByLayoutEffect;

        private static int s_layoutEffectRuns;

        // Renders the measured element only after the click, so the layout effect that reads it commits
        // in the same flush the element was created in — where the ref has to be attached already.
        [Component]
        private static VNode MeasuringHost()
        {
            var (measured, setMeasured) = Hooks.UseState(false);
            var target = Hooks.UseRef<VisualElement>();
            Hooks.UseLayoutEffect(() =>
            {
                if (measured)
                {
                    s_layoutEffectRuns++;
                    s_seenByLayoutEffect = target.Current;
                }
                return (Action)null;
            }, new object[] { measured });
            return V.Div(children: new VNode[]
            {
                V.Button(name: "trigger", onClick: () => setMeasured.Invoke(true)),
                measured ? V.Div(name: "measured", refCallback: target.SetElement) : null,
            });
        }

        // Parks a pass on a Reconciler of the caller's choosing and reports whether it parked, for the
        // caller to fold into its own assertion.
        private static bool ParkAPassOn(Velvet.Reconciler reconciler)
        {
            var parkedRoot = new VisualElement();
            var departing = TrackedListOf("departing");
            reconciler.Reconcile(parkedRoot, Array.Empty<VNode>(), departing);
            reconciler.Reconcile(parkedRoot, departing, TrackedListOf("arriving"), frameBudgetMs: 0.001);
            return reconciler.HasPendingWork;
        }

        private void DrainPendingWork(int maxIterations = 500)
        {
            var iterations = 0;
            while (Reconciler!.HasPendingWork)
            {
                if (iterations++ >= maxIterations)
                {
                    Assert.Fail($"DrainPendingWork: {maxIterations} iterations exceeded without completion");
                }
                Reconciler.ContinueReconcile(frameBudgetMs: 0.001);
            }
        }

        public override void SetUp()
        {
            base.SetUp();
            s_log.Clear();
            s_selfRemoved = null;
            s_selfRemovedCleanups = 0;
            s_seenByLayoutEffect = null;
            s_layoutEffectRuns = 0;
            s_targetLog.Clear();
            s_reboundAttaches = 0;
            s_transientAttaches = 0;
            s_refA.Set(null);
            s_refB.Set(null);
            s_useRefA = true;
            s_togglingChildFiber = null;
            s_togglingParentFiber = null;
            s_parentRenders = 0;
        }

        public override void TearDown()
        {
            base.TearDown();
            FiberPortalRegistry.Unregister(ModalRootId);
        }

        private static readonly List<string> s_targetLog = new();

        private static int s_reboundAttaches;

        // One instance per callback, reused across renders: a fresh delegate would re-queue the setup where a
        // patch reaches it, which is a different question than the cases below ask.
        private static readonly Func<VisualElement, Action> s_clickTheDropTrigger = ClickTheDropTrigger;

        private static readonly Func<VisualElement, Action> s_logTargetAttach = LogTargetAttach;

        private static readonly Func<VisualElement, Action> s_clickTheRebindTrigger = ClickTheRebindTrigger;

        private static readonly Func<VisualElement, Action> s_countReboundAttach = CountReboundAttach;

        private static Action ClickTheDropTrigger(VisualElement element)
        {
            element.parent?.Q<UnityEngine.UIElements.Button>("drop-trigger")?.SimulateClick();
            return null;
        }

        private static Action LogTargetAttach(VisualElement element)
        {
            s_targetLog.Add("attach");
            return () => s_targetLog.Add("detach");
        }

        private static Action ClickTheRebindTrigger(VisualElement element)
        {
            element.parent?.Q<UnityEngine.UIElements.Button>("rebind-trigger")?.SimulateClick();
            return null;
        }

        private static Action CountReboundAttach(VisualElement element)
        {
            s_reboundAttaches++;
            return null;
        }

        // The dropper's setup is queued ahead of the target's, and the write its click makes drops the target's ref.
        [Component]
        private static VNode RefDroppingHost()
        {
            var (dropped, setDropped) = Hooks.UseState(false);
            return V.Div(children: new VNode[]
            {
                V.Button(name: "drop-trigger", onClick: () => setDropped.Invoke(true)),
                V.Div(name: "dropper", refCallback: s_clickTheDropTrigger),
                V.Div(name: "target", refCallback: dropped ? null : s_logTargetAttach),
                V.Label(name: "drop-probe", text: dropped ? "dropped" : "held"),
            });
        }

        // The write the setup's click commits re-binds the very element that setup was handed, so the
        // replacement is queued while the drain is inside the entry it replaces.
        [Component]
        private static VNode RebindingHost()
        {
            var (binding, setBinding) = Hooks.UseState(0);
            return V.Div(children: new VNode[]
            {
                V.Button(name: "rebind-trigger", onClick: () => setBinding.Invoke(1)),
                V.Div(name: "rebinding",
                    refCallback: binding == 0 ? s_clickTheRebindTrigger : s_countReboundAttach),
                V.Label(name: "rebind-probe", text: binding.ToString()),
            });
        }

        private static int s_transientAttaches;

        private static readonly Func<VisualElement, Action> s_showThenHide = ShowThenHide;

        private static readonly Func<VisualElement, Action> s_countTransientAttach = CountTransientAttach;

        // Two discrete events, two passes: the first creates an element whose setup it queues, and the
        // second removes that element before the drain the setup was queued for reaches it.
        private static Action ShowThenHide(VisualElement element)
        {
            element.parent?.Q<UnityEngine.UIElements.Button>("show-trigger")?.SimulateClick();
            element.parent?.Q<UnityEngine.UIElements.Button>("hide-trigger")?.SimulateClick();
            return null;
        }

        private static Action CountTransientAttach(VisualElement element)
        {
            s_transientAttaches++;
            return null;
        }

        [Component]
        private static VNode TransientHost()
        {
            var (shown, setShown) = Hooks.UseState(0);
            return V.Div(children: new VNode[]
            {
                V.Button(name: "show-trigger", onClick: () => setShown.Invoke(1)),
                V.Button(name: "hide-trigger", onClick: () => setShown.Invoke(2)),
                V.Div(name: "clicker", refCallback: s_showThenHide),
                shown == 1 ? V.Div(name: "transient", refCallback: s_countTransientAttach) : null,
                V.Label(name: "transient-probe", text: shown.ToString()),
            });
        }

        private static readonly Ref<VisualElement> s_refA = new();

        private static readonly Ref<VisualElement> s_refB = new();

        private static bool s_useRefA;

        private static ComponentFiber s_togglingChildFiber;

        private static ComponentFiber s_togglingParentFiber;

        // Rows behind the toggled element give a Transition flush somewhere to park once it has patched it.
        // The ref is picked from a static the compiler's memo does not key on, so it stays out.
        [Component(Compiler = false)]
        private static VNode RefTogglingChild(int tick)
        {
            s_togglingChildFiber = FiberAmbientStack.Current;
            var nodes = new VNode[8];
            nodes[0] = V.Div(name: "toggled", refCallback: s_useRefA ? s_refA.SetElement : s_refB.SetElement);
            for (var i = 1; i < nodes.Length; i++)
            {
                nodes[i] = V.Label(key: "row" + i, text: tick + ":" + i);
            }
            return V.Fragment(children: nodes);
        }

        // A new tick at every render, so the parent's render renders the child again rather than bailing on
        // it; the compiler's memo would hand back the first render's node and its tick, as it would for the
        // child's ref.
        [Component(Compiler = false)]
        private static VNode RefTogglingParent()
        {
            s_togglingParentFiber = FiberAmbientStack.Current;
            return V.Div(children: new VNode[]
            {
                V.Component(RefTogglingChild, s_parentRenders++, key: "child"),
            });
        }

        private static int s_parentRenders;

        private static VNode ListOfThreeRows()
            => V.VirtualList(items: new[] { "a", "b", "c" }, keySelector: item => item, itemHeight: 50f,
                renderer: item => V.Label(text: item, key: item), overscan: 0, key: "list");

        // A headless run drives no layout, so the height a geometry change would have measured is written
        // here instead — without it the refresh a patch triggers renders no range at all.
        private static void GiveTheListAViewport(FiberVirtualListController controller, float height)
            => typeof(FiberVirtualListController)
                .GetField("_viewportHeight", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(controller, height);

        [Test]
        public void Given_AKeyedLeafReplacedInOnePass_When_TheReplacementCarriesARef_Then_TheDepartingCleanupRunsFirst()
        {
            // Arrange
            var departing = new VNode[] { V.Component(Screen, "departing", key: "screen") };
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), departing);
            s_log.Clear();

            // Act
            Reconciler.Reconcile(Root, departing,
                new VNode[] { V.Component(Screen, "arriving", key: "screen") });

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("detach:departing,attach:arriving"));
        }

        // GREEN_ON_BASE(characterization): the base runs a replaced ref's cleanup where the walk patches the
        // element, so every one of them is behind it by the time the drain runs a setup.
        [Test]
        public void Given_TwoElementsPatchedInPlace_When_BothRefsChangeIdentity_Then_BothCleanupsRunBeforeEitherSetup()
        {
            // Arrange
            var before = new VNode[]
            {
                V.Div(name: "first", refCallback: Tracked("first-before")),
                V.Div(name: "second", refCallback: Tracked("second-before")),
            };
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), before);
            s_log.Clear();

            // Act
            Reconciler.Reconcile(Root, before, new VNode[]
            {
                V.Div(name: "first", refCallback: Tracked("first-after")),
                V.Div(name: "second", refCallback: Tracked("second-after")),
            });

            // Assert
            Assert.That(string.Join(",", s_log),
                Is.EqualTo("detach:first-before,detach:second-before,attach:first-after,attach:second-after"));
        }

        [Test]
        public void Given_AKeyedLeafReplacedUnderAFrameBudget_When_TheSliceYieldsBeforeTheRemovals_Then_TheDepartingCleanupStillRunsFirst()
        {
            // Arrange — trailing keys past the replaced one, so the pass crosses several slice boundaries.
            // Measured, the first budgeted call expires while the keyed machine is still building its old-key
            // map; what splits the pair is a later slice, the one ending with the arrival created and the
            // removal pass not yet reached.
            var departing = TrackedListOf("departing");
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), departing);
            s_log.Clear();

            // Act
            Reconciler.Reconcile(Root, departing, TrackedListOf("arriving"), frameBudgetMs: 0.001);
            DrainPendingWork();

            // Assert
            Assert.That(string.Join(",", s_log), Is.EqualTo("detach:departing,attach:arriving"));
        }

        // GREEN_ON_BASE(characterization): the base took the element out while its setup ran and kept no entry for it.
        // The render the setup's click asks for takes it out once the commit has ended now, and keeps none either.
        [Test]
        public void Given_ASetupThatRemovesTheElementItWasHanded_When_TheRenderItAskedForEnds_Then_NoRefEntryIsLeftForIt()
        {
            // Arrange / Act
            using var mounted = V.Mount(Root,
                V.Component(SelfRemovingHost, (Func<VisualElement, Action>)SelfRemovingSetup, key: "host"));
            var refCallbacks = mounted.Root.Reconciler.Context.RefCallbacks;

            // Assert — null where the tree still holds the element, which says nothing about the removal path
            Assert.That(
                s_selfRemoved is { parent: null } ? refCallbacks.ContainsKey(s_selfRemoved.AsInstance()) : (bool?)null, Is.False);
        }

        // Resumes a slice at a time up to the boundary where the arrival's setup is queued and its
        // departure is still in the tree, which is the window a shared queue opens. The first budgeted
        // call alone does not reach it. Returns whether the window was reached, for the caller to fold
        // into its own assertion.
        private bool ParkAPassWithASetupQueued()
        {
            var departing = TrackedListOf("departing");
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), departing);
            s_log.Clear();
            Reconciler.Reconcile(Root, departing, TrackedListOf("arriving"), frameBudgetMs: 0.001);
            var slices = 0;
            while (Reconciler.HasPendingWork && QueuedRefSetupCount() == 0)
            {
                if (slices++ >= 500) Assert.Fail("no slice boundary left the arrival's setup queued");
                Reconciler.ContinueReconcile(frameBudgetMs: 0.001);
            }
            return Reconciler.HasPendingWork && QueuedRefSetupCount() == 1;
        }

        [Test]
        public void Given_APassParkedWithASetupQueued_When_AnUnrelatedPassEndsOnTheSameContext_Then_TheDepartingCleanupStillRunsFirst()
        {
            // Arrange
            var parkedWithASetupQueued = ParkAPassWithASetupQueued();

            // Act — a sibling fiber's Reconciler runs a pass of its own to completion on the shared context.
            using (var sibling = new Velvet.Reconciler(Reconciler.Context))
            {
                sibling.Reconcile(new VisualElement(), Array.Empty<VNode>(),
                    new VNode[] { V.Label(name: "unrelated") });
            }
            DrainPendingWork();

            // Assert — the window is read beside the order, because a pass holding no queued setup by then
            // reaches the same order with nothing about the sibling measured.
            Assert.That((parkedWithASetupQueued, string.Join(",", s_log)),
                Is.EqualTo((true, "detach:departing,attach:arriving")));
        }

        [Test]
        public void Given_APassParkedWithARefChangeQueued_When_AnUnrelatedPassRunsOnTheSameContext_Then_TheParkedRefChangeCommitsFirst()
        {
            // Arrange — sliced up to the boundary where the leaf's new setup is queued.
            var before = RetrackedListOf("before");
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), before);
            s_log.Clear();
            Reconciler.Reconcile(Root, before, RetrackedListOf("after"), frameBudgetMs: 0.001);
            var slices = 0;
            while (Reconciler.HasPendingWork && QueuedRefSetupCount() == 0)
            {
                if (slices++ >= 500) Assert.Fail("no slice boundary left the leaf's setup queued");
                Reconciler.ContinueReconcile(frameBudgetMs: 0.001);
            }
            var parkedWithASetupQueued = Reconciler.HasPendingWork && QueuedRefSetupCount() == 1;

            // Act
            using (var sibling = new Velvet.Reconciler(Reconciler.Context))
            {
                sibling.Reconcile(new VisualElement(), Array.Empty<VNode>(),
                    new VNode[] { V.Label(name: "unrelated") });
            }

            // Assert — the window is read beside the log, because a pass that finished before the sibling
            // ran reads a log of its own with nothing about the parked entry measured.
            Assert.That((parkedWithASetupQueued, string.Join(",", s_log)),
                Is.EqualTo((true, "detach:before,attach:after")));
        }

        [Test]
        public void Given_APassParkedWithASetupQueued_When_AnUnrelatedPassCarriesARefOfItsOwn_Then_ItIsAttachedByTheTimeThatPassEnds()
        {
            // Arrange
            var parkedWithASetupQueued = ParkAPassWithASetupQueued();
            var siblingRoot = new VisualElement();
            VisualElement attached = null;

            // Act
            using (var sibling = new Velvet.Reconciler(Reconciler.Context))
            {
                sibling.Reconcile(siblingRoot, Array.Empty<VNode>(), new VNode[]
                {
                    V.Label(name: "unrelated", refCallback: element => { attached = element; return null; }),
                });
            }

            // Assert — read beside the window, because a context holding no parked pass reaches the same
            // attach with nothing this case is about measured. Taken before the parked pass is drained,
            // which is the point the sibling's own effects would commit against.
            Assert.That((parkedWithASetupQueued, ReferenceEquals(attached, siblingRoot.ElementAt(0))),
                Is.EqualTo((true, true)));
        }

        // GREEN_ON_BASE(characterization): a layout effect reads the ref its own flush created.
        // The base attaches that ref as the walk reaches the element, so the reading holds there without
        // this branch's queue in the way. Moving the setup to the pass boundary has to keep it, and a
        // pass parked on a Reconciler this flush does not own is what nearly took it away.
        [Test]
        public void Given_APassParkedOnTheSameContext_When_AnUnrelatedFlushCommitsALayoutEffect_Then_ItReadsTheRefThatFlushCreated()
        {
            // Arrange — the mounted tree and the parked pass share one context and hold a Reconciler each,
            // which is what puts one pass's park in front of the other pass's boundary.
            using var mounted = V.Mount(Root, V.Component(MeasuringHost, key: "host"));
            using var parkedPass = new Velvet.Reconciler(mounted.Root.Reconciler.Context);
            var parked = ParkAPassOn(parkedPass);

            // Act
            Root.Q<UnityEngine.UIElements.Button>("trigger").SimulateClick();

            // Assert — the run count is read beside the reading, because an effect that never committed
            // holds null for a reason this case is not about.
            Assert.That((parked, s_layoutEffectRuns, s_seenByLayoutEffect != null),
                Is.EqualTo((true, 1, true)));
        }

        // GREEN_ON_BASE(characterization): an item's ref is attached once the range update returns.
        // The base attaches it as the item is created, with no queue for a parked pass to sit in front
        // of. What this adds to the range-update case in VirtualListTests is the parked pass beside it,
        // which is what the refusal this round replaced was keyed on.
        [Test]
        public void Given_APassParkedOnTheSameContext_When_AVirtualListRendersARangeFromAScroll_Then_TheItemRefIsAttached()
        {
            // Arrange — the park sits on a Reconciler of its own, so the range update below is driven from
            // a scroll with no pass of its own on the stack, which is the controller drain's own entrance.
            using var parkedPass = new Velvet.Reconciler(Reconciler!.Context);
            var parked = ParkAPassOn(parkedPass);
            VisualElement attached = null;
            var node = V.VirtualList(
                items: new[] { "a", "b", "c" },
                keySelector: item => item,
                itemHeight: 50f,
                renderer: item => V.Label(text: item, key: item,
                    refCallback: element => { attached = element; return null; }),
                overscan: 0);
            var scrollView = new ScrollView(ScrollViewMode.Vertical);
            using var controller = new FiberVirtualListController(scrollView, node, Reconciler);
            var visibleContainer = scrollView.contentContainer.ElementAt(1);

            // Act
            controller.UpdateVisibleRange(scrollY: 0f, viewportHeight: 50f);

            // Assert — read beside the park, because a context holding no parked pass reaches the same
            // attach with nothing this case is about measured.
            Assert.That(
                (parked, ReferenceEquals(attached, visibleContainer.ElementAt(visibleContainer.childCount - 1))),
                Is.EqualTo((true, true)));
        }

        // -1 where the context holds no such queue, so a tree that never had one disagrees with the
        // assertion instead of raising out of this helper and carrying no reading at all.
        private int QueuedRefSetupCount() => QueuedRefSetupCount(Reconciler!.HostContext());

        private static int QueuedRefSetupCount(ReconcilerContext context)
        {
            var field = typeof(RuntimeContext)
                .GetField("_pendingRefAttaches", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field == null) return -1;
            return ((ICollection)field.GetValue(context)).Count;
        }

        // GREEN_ON_BASE(characterization): the base ran the cleanup after the setup returned, its element already gone.
        // The element leaves in the render the click asks for now, once the commit has ended, and that render runs it.
        [Test]
        public void Given_ASetupWhoseClickRemovesItsElement_When_ItReturnedACleanup_Then_ThatCleanupRunsAsTheElementLeaves()
        {
            // Arrange / Act
            using var mounted = V.Mount(Root,
                V.Component(SelfRemovingHost, (Func<VisualElement, Action>)SelfRemovingSetupWithCleanup, key: "host"));

            // Assert — -1 where the tree still holds the element, which owes the cleanup to a later removal
            Assert.That(s_selfRemoved is { parent: null } ? s_selfRemovedCleanups : -1, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): the base runs a setup as the walk reaches its element, so the
        // second already read the first's write there. The move has to keep that, and it is what the guide
        // now states in place of a claim that this read moved to the previous pass.
        // Measured, walking the drain's queue from its tail reddens this case, beside the one virtual-list
        // case that reads an item's own ref.
        [Test]
        public void Given_TwoElementsCarryingRefsInOnePass_When_TheSecondSetupReadsTheFirstsRef_Then_ItSeesThisPassesElement()
        {
            // Arrange
            VisualElement seen = null;
            var first = new Ref<VisualElement>();
            var tree = new VNode[]
            {
                V.Div(name: "first", refCallback: first.SetElement),
                V.Div(name: "second", refCallback: _ => { seen = first.Current; return null; }),
            };

            // Act
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), tree);

            // Assert
            Assert.That(seen, Is.SameAs(Root!.ElementAt(0)));
        }

        [Test]
        public void Given_TheRegisterInRefIdiom_When_AKeyedLeafIsReplaced_Then_TheIdResolvesToTheArrivingElement()
        {
            // Arrange
            var departing = new VNode[] { V.Component(PortalHostScreen, "departing", key: "screen") };
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), departing);

            // Act
            Reconciler.Reconcile(Root, departing,
                new VNode[] { V.Component(PortalHostScreen, "arriving", key: "screen") });

            // Assert
            Assert.That(FiberPortalRegistry.Get(ModalRootId), Is.SameAs(Root!.ElementAt(0)));
        }

        // React renders a write a ref callback makes once the commit running it has ended (the flushSyncWorkOnAllRoots
        // flushSpawnedWork ends it with), so the setup queued behind it runs, and the render that write asks for
        // detaches it.
        [Test]
        public void Given_ASetupsWriteDropsTheRefOfAnElementQueuedBehindIt_When_TheCommitEnds_Then_ItsSetupRanAndTheReRenderDetachedIt()
        {
            // Arrange / Act
            using var mounted = V.Mount(Root, V.Component(RefDroppingHost, key: "host"));

            // Assert
            Assert.That(string.Join(",", s_targetLog), Is.EqualTo("attach,detach"));
        }

        [Test]
        public void Given_ASetupsWriteRebindsTheRefOfItsOwnElement_When_TheDrainContinues_Then_TheReplacementRunsInTheSameDrain()
        {
            // Arrange / Act
            using var mounted = V.Mount(Root, V.Component(RebindingHost, key: "host"));

            // Assert — the committed state is read beside the count, because a pass whose write never landed
            // re-bound nothing and would read zero for a reason this case is not about.
            Assert.That((Root!.Q<Label>("rebind-probe")?.text, s_reboundAttaches), Is.EqualTo(("1", 1)));
        }

        // GREEN_ON_BASE(characterization): the base's drain takes a replacement queued from inside the entry it replaces
        // in the same drain, as this one does.
        [Test]
        public void Given_ABareReconcileWhoseSetupRebindsTheRefOfItsOwnElement_When_TheDrainContinues_Then_TheReplacementRunsInTheSameDrain()
        {
            // Arrange — no fiber is on the stack, so the drain at the end of the pass attaches the setups, and the
            // replacement is queued while the drain is inside the entry it replaces. The setup reconciles through the
            // pass's body, as work inside an entry does; Reconcile would wait for the entry to end.
            var replacementAttaches = 0;
            Func<VisualElement, Action> replacement = _ =>
            {
                replacementAttaches++;
                return null;
            };
            var rebound = new VNode[] { V.Div(name: "host", refCallback: replacement) };
            VNode[] first = null;
            first = new VNode[]
            {
                V.Div(name: "host", refCallback: _ =>
                {
                    Reconciler.ReconcileCatching(Root.AsInstance(), first, rebound, 0, 0, int.MaxValue);
                    return null;
                }),
            };

            // Act
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), first);

            // Assert
            Assert.That(replacementAttaches, Is.EqualTo(1));
        }

        // GREEN_ON_BASE(characterization): the base detaches the installed ref at the first patch, so the second
        // patch finds none installed and its callback replaces the queued one.
        [Test]
        public void Given_AParkedPassQueuedARefChange_When_AParentRenderCarriesTheInstalledRefBack_Then_ThatRefStaysInstalled()
        {
            // Arrange — the child's own Transition render swaps the ref to B, sliced up to the boundary where it
            // is parked with that setup queued.
            s_useRefA = true;
            using var mounted = V.Mount(Root, V.Component(RefTogglingParent, key: "parent"));
            var toggled = Root!.Q<VisualElement>("toggled");
            s_useRefA = false;
            s_togglingChildFiber.ScheduleRerenderForTest(FiberUpdatePriority.Transition);
            s_togglingChildFiber.FlushStateWithTinyBudgetForTest();
            var context = mounted.Root.Reconciler.HostContext();
            var slices = 0;
            while (s_togglingChildFiber.HasPendingReconcileWorkForTest() && QueuedRefSetupCount(context) == 0)
            {
                if (slices++ >= 500) Assert.Fail("no slice boundary left the swap's setup queued");
                FiberWorkLoop.ContinueReconcile(s_togglingChildFiber);
            }
            var parkedWithTheSwapQueued = s_togglingChildFiber.HasPendingReconcileWorkForTest()
                && QueuedRefSetupCount(context) == 1;

            // Act — the parent's render finishes the parked pass inside its own walk and renders the child
            // again with A, the ref still installed.
            s_useRefA = true;
            s_togglingParentFiber.ScheduleRerenderForTest(FiberUpdatePriority.Normal);
            FiberWorkLoop.FlushState(s_togglingParentFiber);

            // Assert
            Assert.That(
                (parkedWithTheSwapQueued, ReferenceEquals(s_refA.Current, toggled), s_refB.Current == null),
                Is.EqualTo((true, true, true)));
        }

        // GREEN_ON_BASE(characterization): the base's drain skips the hole the removal leaves; this pins that
        // what runs ahead of the setups of a batch the drain picks up mid-loop skips it too.
        [Test]
        public void Given_ASetupsTwoWritesCreateThenRemoveAnElement_When_TheDrainReachesItsEntry_Then_NothingRunsForIt()
        {
            // Arrange / Act
            using var mounted = V.Mount(Root, V.Component(TransientHost, key: "host"));

            // Assert — the committed state is read beside the count, because a pass whose writes never
            // landed queued nothing and would read zero for a reason this case is not about.
            Assert.That((Root!.Q<Label>("transient-probe")?.text, s_transientAttaches), Is.EqualTo(("2", 0)));
        }

        // GREEN_ON_BASE(refactor): the base's InvokeRefCallback drops the entry before firing the cleanup it
        // held, so a ref dropped and carried again re-attaches there too. Splitting that method into
        // SyncRefCallback and DetachRefCallback has to keep it, and the stable-ref gate ahead of the split
        // is what would read the returning callback as the one already installed.
        [Test]
        public void Given_ARefDroppedByAPatch_When_TheSameCallbackReturnsOnALaterPatch_Then_ItIsAttachedAgain()
        {
            // Arrange — one delegate instance stands in the first and last trees, so the stable-ref gate is
            // what decides whether the return re-attaches or is read as already installed.
            VisualElement attached = null;
            Func<VisualElement, Action> setup = element => { attached = element; return () => attached = null; };
            var withRef = new VNode[] { V.Div(name: "host", refCallback: setup) };
            var withoutRef = new VNode[] { V.Div(name: "host") };
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), withRef);
            Reconciler.Reconcile(Root, withRef, withoutRef);
            var clearedByTheDrop = attached == null;

            // Act
            Reconciler.Reconcile(Root, withoutRef, new VNode[] { V.Div(name: "host", refCallback: setup) });

            // Assert — the cleared capture gates the re-attach, because a tree that never dropped the ref
            // holds the same element here with nothing about the drop measured.
            Assert.That((clearedByTheDrop, ReferenceEquals(attached, Root!.ElementAt(0))),
                Is.EqualTo((true, true)));
        }

        [Test]
        public void Given_APatchDrivesAVirtualListRangeInsideThePass_When_ItsItemsAreRendered_Then_TheDepartingCleanupStillRunsFirst()
        {
            // Arrange — the list follows the tracked leaf, so one pass creates the arrival, patches the list,
            // and reaches the removals only after both.
            var departing = new VNode[]
            {
                V.Div(key: "departing", name: "departing", refCallback: Tracked("departing")),
                ListOfThreeRows(),
            };
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), departing);
            var scrollView = (ScrollView)Root!.ElementAt(1);
            GiveTheListAViewport(Reconciler.HostContext().Host.Elements.VirtualListControllers[scrollView], 50f);
            s_log.Clear();

            // Act
            Reconciler.Reconcile(Root, departing, new VNode[]
            {
                V.Div(key: "arriving", name: "arriving", refCallback: Tracked("arriving")),
                ListOfThreeRows(),
            });

            // Assert — the rendered row count is read beside the order, because a range update that rendered
            // nothing reaches the same order with nothing about this entrance measured.
            Assert.That((scrollView.contentContainer.ElementAt(1).childCount, string.Join(",", s_log)),
                Is.EqualTo((1, "detach:departing,attach:arriving")));
        }

        [Test]
        public void Given_APassAttachedARef_When_TheDrainEnds_Then_TheQueueKeepsNoSlotForIt()
        {
            // Arrange
            var tree = new VNode[] { V.Div(name: "host", refCallback: Tracked("host")) };

            // Act
            Reconciler.Reconcile(Root, Array.Empty<VNode>(), tree);

            // Assert — the attach is read beside the count, because a pass that queued nothing reads the
            // same empty queue with nothing about the compaction measured.
            Assert.That((string.Join(",", s_log), QueuedRefSetupCount()), Is.EqualTo(("attach:host", 0)));
        }


        // GREEN_ON_BASE(characterization): the base detaches a replaced ref in the layout commit where no wave's writes
        // reached its element. Drop `ctx.DetachReplacedRef(steps[i].Ref.Element);` from FiberEffects.RunCleanupPass and
        // the old ref's cleanup never runs.
        [Test]
        public void Given_ARefReplacedOutsideAWalk_When_ItsOwnersLayoutCommitRuns_Then_TheOldOneDetachesBeforeTheNewOneAttaches()
        {
            // Arrange
            using var mounted = V.Mount(Root, V.Component(Screen, "old", key: "screen"));
            var context = mounted.Root.Reconciler.Context;
            s_log.Clear();
            context.FiberStack.Push(mounted.Root);
            context.SyncRefCallback(Root.Q<VisualElement>("old").AsInstance(), Tracked("new"));
            context.FiberStack.Pop();

            // Act
            FiberExecutionContextTestAccess.RunAsEntryForTest(() => FiberEffects.CommitSubtreeEffects(mounted.Root));

            // Assert
            Assert.That(s_log, Is.EqualTo(new[] { "detach:old", "attach:new" }));
        }
    }
}
