using System.Collections.Generic;

namespace Velvet
{
    // Whether an Apply is the walk's last, which shows what the walk reveals, and whether the walk hid any element.
    internal enum OffscreenEnd
    {
        Later,
        Here,
        AfterHides,
    }

    // Applies what the Suspenses of a walk decided about their primaries once the walk has placed its rows: the
    // elements to hide or reveal and the components going offscreen or coming back. A hide follows React's Offscreen
    // mutation case: one pre-order walk of the hidden tree first (disappearLayoutEffects, PreOrderTeardown), in which a
    // component's layout cleanups run where the walk reaches the component and an element's ref detaches where the
    // walk reaches the element, and the display: none after it (hideOrUnhideAllChildren).
    internal sealed class SuspenseOffscreenCommit : PreOrderTeardown
    {
        // An instance per Apply on the stack, so a cleanup that commits another walk takes an instance of its own.
        private static readonly Stack<SuspenseOffscreenCommit> s_pool = new();

        private readonly Dictionary<HostInstance, int> _lastEntry = new();
        private readonly List<HostInstance> _hidden = new();
        private readonly HashSet<HostInstance> _hiddenSet = new();
        private readonly List<HostInstance> _revealed = new();
        private readonly List<ComponentFiber> _hiddenFibers = new();
        private readonly HashSet<ComponentFiber> _hiding = new();
        private readonly List<(ComponentFiber Fiber, bool Hidden)> _afterTheWalk = new();
        private HostInstance _root;

        internal static void Apply(ReconcilerContext ctx,
            List<(int Row, HostInstance Element, bool Hidden)>? displayChanges,
            List<(ComponentFiber Fiber, bool Hidden)>? offscreenChanges, OffscreenEnd ends)
        {
            if (displayChanges == null && offscreenChanges == null) return;
            var commit = s_pool.Count > 0 ? s_pool.Pop() : new SuspenseOffscreenCommit();
            commit.Ctx = ctx;
            try
            {
                commit.Run(displayChanges, offscreenChanges, ends);
            }
            finally
            {
                commit.Clear();
                s_pool.Push(commit);
            }
        }

        private void Run(List<(int Row, HostInstance Element, bool Hidden)>? displayChanges,
            List<(ComponentFiber Fiber, bool Hidden)>? offscreenChanges, OffscreenEnd ends)
        {
            // An element ends as its last entry leaves it (GeneralPathReconciler.LeaveTheRevealsToTheLast).
            if (displayChanges != null)
            {
                for (var i = 0; i < displayChanges.Count; i++) _lastEntry[displayChanges[i].Element] = i;
                for (var i = 0; i < displayChanges.Count; i++)
                {
                    var (_, element, hidden) = displayChanges[i];
                    if (!hidden || _lastEntry[element] != i) continue;
                    _hidden.Add(element);
                    _hiddenSet.Add(element);
                    SuspenseHiddenElements.HoldForHide(element.Element());
                }
            }
            // The walk takes a fiber's first hide out of the list's order, so what the list holds for that fiber
            // before the hide is applied ahead of the walk and what it holds after, behind it.
            if (offscreenChanges != null)
            {
                foreach (var (fiber, hidden) in offscreenChanges)
                {
                    if (_hiding.Contains(fiber))
                    {
                        _afterTheWalk.Add((fiber, hidden));
                    }
                    else if (!hidden)
                    {
                        FiberEffects.ShowLayoutEffects(fiber, Ctx);
                    }
                    else
                    {
                        _hiding.Add(fiber);
                        _hiddenFibers.Add(fiber);
                    }
                }
            }
            Disappear();
            foreach (var element in _hidden) SuspenseHiddenElements.HideHeld(element.Element());
            if (ends == OffscreenEnd.AfterHides && Ctx.MayHideAnActivity) Ctx.SettleExitsHiddenByActivities();
            // After the hides: a reveal attaches the refs below it short of an element a Suspense hides, and the walk
            // has just taken those of the elements hidden here off.
            if (displayChanges != null && ends != OffscreenEnd.Later) Show(displayChanges);
            foreach (var (fiber, hidden) in _afterTheWalk)
            {
                if (hidden)
                {
                    FiberEffects.HideLayoutEffects(fiber);
                    if (HiddenActivities.Hide(fiber)) FiberEffects.DisconnectPassiveEffects(fiber, Ctx);
                }
                else FiberEffects.ShowLayoutEffects(fiber, Ctx);
            }
        }

        private void Show(List<(int Row, HostInstance Element, bool Hidden)> displayChanges)
        {
            for (var i = 0; i < displayChanges.Count; i++)
            {
                var (_, element, hidden) = displayChanges[i];
                if (hidden || _lastEntry[element] != i) continue;
                SuspenseHiddenElements.Reveal(element.Element());
                Ctx.AttachRefsHiddenUnder(element);
                _revealed.Add(element);
            }
            ActivityMotions.Show(Ctx, _revealed);
            Ctx.HostConfig.At(HostStep.RevealsDone);
        }

        private void Disappear()
        {
            foreach (var fiber in _hiddenFibers) Place(fiber);
            foreach (var root in _hidden)
            {
                _root = root;
                // Not a root that a commit nested in a cleanup above hid or returned to the pool, which drops its hold:
                // that commit decided later.
                if (SuspenseHiddenElements.IsHeldForHide(root.Element())) Visit(root);
            }
            // A fiber taken down above returns at once.
            foreach (var fiber in _hiddenFibers) FiberEffects.HideLayoutEffects(fiber);
            foreach (var fiber in _hiddenFibers)
            {
                if (HiddenActivities.Hide(fiber)) FiberEffects.DisconnectPassiveEffects(fiber, Ctx);
            }
        }

        protected override void TakeDown(ComponentFiber fiber) => FiberEffects.HideLayoutEffects(fiber);

        protected override void TakeDown(HostInstance element)
        {
            ActivityMotions.Hold(Ctx, element.Element());
            DndActivityDriver.Hide(element.Element(), Ctx);
            Ctx.DetachRefWhileHidden(element);
        }

        protected override bool IsRoot(HostInstance element) => _hiddenSet.Contains(element);

        // Where a commit nested in a cleanup the walk ran took the root's hold, the rest of the root is left to it, as
        // Disappear leaves a root whose hold such a commit took before the walk got there: what the walk has still to
        // reach can be back in the pool, or rented again for an element that commit mounted.
        protected override bool WalksOn() => SuspenseHiddenElements.IsHeldForHide(_root.Element());

        protected override void Clear()
        {
            base.Clear();
            _lastEntry.Clear();
            _hidden.Clear();
            _hiddenSet.Clear();
            _revealed.Clear();
            _hiddenFibers.Clear();
            _hiding.Clear();
            _afterTheWalk.Clear();
            // MUTANT_SURVIVES(equivalent): Disappear writes the root ahead of every Visit that reads it.
            _root = default;
        }
    }
}
