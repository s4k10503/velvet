#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.Experimental;

namespace Velvet
{
    // Virtualization controller that places only visible-range items into the DOM inside a ScrollView.
    // Watches scroll position and GeometryChangedEvent, and updates the DOM directly when the visible range changes.
    internal sealed class FiberVirtualListController : IDisposable
    {
        private readonly ScrollView _scrollView;
        private readonly VisualElement _spacer;
        private readonly VisualElement _visibleContainer;
        private readonly List<HostInstance> _slotRows = new();
        private readonly Dictionary<VisualElement, int> _oldSlotOf = new();
        private readonly List<VisualElement?> _rangeOccupants = new();
        private readonly HashSet<VisualElement> _rowsInRange = new();
        private readonly HashSet<VisualElement> _rowsStaying = new();
        private readonly IReconcilerBridge _reconciler;
        // The ref holding the handle, which the ref a render names replaces only where its write is made.
        private Ref<VirtualListHandle>? _attachedRef;
        // The fiber that rendered V.VirtualList, which the rows parent under; null where no component was rendering
        // it. DetachedHost is null only for a controller a unit test builds directly, whose rows render under no
        // context.
        private readonly ComponentFiber? _hostFiber;
        // The DetachedRow of each row, keyed by the element the buffers hold for it.
        private readonly Dictionary<VisualElement, DetachedRow> _rows = new();
        // The Portal the list was created in, which its elements stay in for their life.
        private readonly HostInstance _enclosingPortal;

        private VirtualListNode _node;
        private VNode[] _renderedNodes;
        // Kept beside the node rather than written onto it: a node the renderer returns for several items
        // holds one key between all of them.
        private string?[] _renderedKeys;
        private VisualElement[] _renderedElements;
        // _firstRenderedIndex cannot stand in for this: ForceRefresh drops it to -1 while the buffers
        // above still hold the rows it named.
        private int _bufferFirstItemIndex = -1;
        private int _firstRenderedIndex = -1;
        private int _lastRenderedIndex = -1;
        // The viewport's extent along the scroll axis, as every offset and size below is: its width in a
        // horizontal list.
        private float _viewportHeight;
        // The axis the spacer, the container and the rows were last laid along.
        private bool _horizontal;
        private bool _isDisposed;
        private readonly VirtualListHandle _handle;
        // A ScrollToItem target the scroller's range fell short of, applied again at the content's next layout.
        private float? _pendingScrollTarget;
        private ValueAnimation<float>? _smoothScroll;
        private bool _writingScroll;
        // Set while Revisit renders the range.
        private bool _keepRenderedNodes;
        private Action? _heldRange;
        private int _scrollRequestVersion;
        private float _axisValue;
        private (float low, float high) _axisRange;
        // Where each item starts, and at [Items.Count] where the list ends, for a list whose items each take
        // the height ItemHeightAt gives; unread for a list of one height, whose offsets are a product.
        private double[] _offsets = { 0 };

        // The prior pass's rows, split by what the next pass may find them under: a keyed row by its key,
        // with the item index it was rendered for; a further row under a key an earlier row already holds by
        // that key and that index; an unkeyed one by its item index. What a pass leaves in them, whether it
        // finishes or throws, is what DisposeUntakenRows releases.
        private readonly Dictionary<string, (VNode node, VisualElement element, int itemIndex)> _oldNodesByKey = new();
        private readonly Dictionary<(string key, int itemIndex), (VNode node, VisualElement element)> _oldRepeatedKeyRows = new();
        private readonly Dictionary<int, (VNode node, VisualElement element)> _oldNodesByItemIndex = new();
        private readonly HashSet<string> _reusedKeys = new();

        public FiberVirtualListController(
            ScrollView scrollView,
            VirtualListNode node,
            IReconcilerBridge reconciler,
            ComponentFiber? hostFiber = null,
            DetachedHost? detachedHost = null,
            HostInstance enclosingPortal = default)
        {
            _scrollView = scrollView ?? throw new ArgumentNullException(nameof(scrollView));
            _node = node ?? throw new ArgumentNullException(nameof(node));
            _reconciler = reconciler ?? throw new ArgumentNullException(nameof(reconciler));
            _hostFiber = hostFiber;
            DetachedHost = detachedHost;
            _enclosingPortal = enclosingPortal;

            if (node.Name != null)
            {
                scrollView.name = node.Name;
            }

            // Route class application through the same canonical entry point ElementNode uses, so the
            // ScrollView honours variant-token skipping, arbitrary values (w-[120px], bg-[addr:…]) and the
            // font-[…] skip. Variant manipulators and the inline font layer are applied by FiberNodeFactory
            // after the controller is created.
            FiberElementFactory.ApplyClassNames(scrollView, node.ClassNames);

            MeasureItems();
            _spacer = new VisualElement { style = { flexShrink = 0 } };
            _visibleContainer = new VisualElement { style = { position = Position.Absolute } };
            if (detachedHost != null) detachedHost.RowContainer = _visibleContainer.AsInstance();
            NameNode(node);
            _horizontal = node.Horizontal;
            _scrollView.mode = _horizontal ? ScrollViewMode.Horizontal : ScrollViewMode.Vertical;
            SizeSpacer();
            RememberAxisState();

            _renderedNodes = Array.Empty<VNode>();
            _renderedKeys = Array.Empty<string?>();
            _renderedElements = Array.Empty<VisualElement>();

            ElementLists.Add(_scrollView.contentContainer, _spacer);
            ElementLists.Add(_scrollView.contentContainer, _visibleContainer);

            _scrollView.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            _scrollView.verticalScroller.valueChanged += OnVerticalScrollValueChanged;
            _scrollView.horizontalScroller.valueChanged += OnHorizontalScrollValueChanged;
            _scrollView.contentContainer.RegisterCallback<GeometryChangedEvent>(OnContentGeometryChanged);

            _handle = new VirtualListHandle(this, scrollView);
            AttachRefAtCommit();
        }

        // What the walks that reach the list capture around it, for the rows' renders.
        internal DetachedHost? DetachedHost { get; }

        private void NameNode(VirtualListNode? node)
        {
            if (DetachedHost != null) DetachedHost.Node = node;
        }

        public void Update(VirtualListNode newNode)
        {
            if (_isDisposed)
            {
                return;
            }

            KeepForDiscard();
            _node = newNode ?? throw new ArgumentNullException(nameof(newNode));
            NameNode(newNode);
            AttachRefAtCommit();
            MeasureItems();
            if (_horizontal != newNode.Horizontal) FlipAxis();
            SizeSpacer();
            ForceRefresh();
        }

        // Renders the range again for a list handed back by instance: a row already rendered is patched with the node it
        // was rendered from rather than one the renderer builds again, so only a row with work of its own renders.
        public void Revisit()
        {
            if (_isDisposed)
            {
                return;
            }

            KeepForDiscard();
            _keepRenderedNodes = true;
            try
            {
                ForceRefresh();
            }
            finally
            {
                _keepRenderedNodes = false;
            }
        }

        // Every field a walk writes, rather than the ones its range changes: the buffers are reused in place.
        private void KeepForDiscard() => ChildListWrites.KeepForDiscard(this, static list => list.Checkpoint());

        private Action Checkpoint()
        {
            var (node, horizontal, viewport) = (_node, _horizontal, _viewportHeight);
            var (first, last, bufferFirst) = (_firstRenderedIndex, _lastRenderedIndex, _bufferFirstItemIndex);
            var (axisValue, axisRange) = (_axisValue, _axisRange);
            var (nodes, keys, elements, offsets) = (_renderedNodes, _renderedKeys, _renderedElements, _offsets);
            // The walk writes into copies.
            _renderedNodes = (VNode[])nodes.Clone();
            _renderedKeys = (string?[])keys.Clone();
            _renderedElements = (VisualElement[])elements.Clone();
            _offsets = (double[])offsets.Clone();
            var rows = new List<(VisualElement Element, DetachedRow Row, Action Restore)>(_rows.Count);
            foreach (var (element, row) in _rows) rows.Add((element, row, row.Checkpoint()));
            return () =>
            {
                (_node, _horizontal, _viewportHeight) = (node, horizontal, viewport);
                if (!_isDisposed) NameNode(node);
                (_firstRenderedIndex, _lastRenderedIndex, _bufferFirstItemIndex) = (first, last, bufferFirst);
                (_axisValue, _axisRange) = (axisValue, axisRange);
                (_renderedNodes, _renderedKeys, _renderedElements, _offsets) = (nodes, keys, elements, offsets);
                _rows.Clear();
                foreach (var (element, row, restore) in rows)
                {
                    restore();
                    _rows[element] = row;
                }
            };
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            NameNode(null);
            CancelScrollRequest();

            _scrollView.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            _scrollView.verticalScroller.valueChanged -= OnVerticalScrollValueChanged;
            _scrollView.horizontalScroller.valueChanged -= OnHorizontalScrollValueChanged;
            _scrollView.contentContainer.UnregisterCallback<GeometryChangedEvent>(OnContentGeometryChanged);
            ReleaseRef(_attachedRef);

            ClearRenderedItems();
        }

        // Not WriteForController, which writes at once for an element the walk created: the ref is the caller's, and the
        // list this one replaces may still hold it.
        private void AttachRefAtCommit()
        {
            if (ChildListWrites.IsRecording) ChildListWrites.RecordWrite(AttachRef);
            else AttachRef();
        }

        // A ref the list no longer names lets go of the handle, as React detaches a replaced ref.
        private void AttachRef()
        {
            if (_isDisposed) return;
            ReleaseRef(_attachedRef);
            _attachedRef = _node.ListRef;
            _attachedRef?.Set(_handle);
        }

        // A list mounted in this one's place under a new key may have set the ref already.
        private void ReleaseRef(Ref<VirtualListHandle>? listRef)
        {
            if (listRef != null && ReferenceEquals(listRef.Current, _handle)) listRef.Set(null);
        }

        private void OnContentGeometryChanged(GeometryChangedEvent evt)
        {
            if (_pendingScrollTarget == null) return;
            var target = _pendingScrollTarget.Value;
            _pendingScrollTarget = null;
            WriteScrollValue(target, _scrollRequestVersion);
        }

        private Scroller AxisScroller => _horizontal ? _scrollView.horizontalScroller : _scrollView.verticalScroller;

        private void MeasureViewport()
        {
            var viewport = _scrollView.contentViewport.resolvedStyle;
            _viewportHeight = _horizontal ? viewport.width : viewport.height;
        }

        private void OnGeometryChanged(GeometryChangedEvent evt)
        {
            MeasureViewport();
            if (_viewportHeight > 0)
            {
                UpdateVisibleRange(AxisScroller.value, _viewportHeight);
            }
        }

        private void OnVerticalScrollValueChanged(float scrollValue)
        {
            if (!_horizontal) OnScrollValueChanged(scrollValue);
        }

        private void OnHorizontalScrollValueChanged(float scrollValue)
        {
            if (_horizontal) OnScrollValueChanged(scrollValue);
        }

        private void OnScrollValueChanged(float scrollValue)
        {
            var ownScroll = _writingScroll;
            _writingScroll = false;
            var rangeClamp = ObserveAxisValue(scrollValue);
            if (!ownScroll && !rangeClamp) CancelScrollRequest();
            if (_viewportHeight > 0)
            {
                UpdateVisibleRange(scrollValue, _viewportHeight);
            }
        }

        private void SizeSpacer()
        {
            var length = (float)OffsetOf(_node.Items.Count);
            var horizontal = _horizontal;
            _reconciler.WriteForController(_spacer.AsInstance(), () =>
            {
                _spacer.style.height = horizontal ? StyleKeyword.Null : length;
                _spacer.style.width = horizontal ? length : StyleKeyword.Null;
            });
        }

        // The rows keep the length the last rebuild wrote along the old axis, which nothing writes again.
        private void FlipAxis()
        {
            _reconciler.WriteForController(_scrollView.AsInstance(), CancelScrollRequest);
            for (var i = 0; i < _renderedElements.Length; i++)
            {
                var row = _renderedElements[i];
                if (row == null) continue;
                var horizontal = _horizontal;
                _reconciler.WriteForController(row.AsInstance(), () =>
                {
                    if (horizontal) row.style.width = StyleKeyword.Null;
                    else row.style.height = StyleKeyword.Null;
                });
            }
            _horizontal = !_horizontal;
            var mode = _horizontal ? ScrollViewMode.Horizontal : ScrollViewMode.Vertical;
            _reconciler.WriteForController(_scrollView.AsInstance(), () => _scrollView.mode = mode);
            RememberAxisState();
            MeasureViewport();
        }

        internal void UpdateVisibleRange(float scrollY, float viewportHeight)
        {
            var scheduler = _reconciler.SchedulerForController;
            if (FiberExecutionContext.IsSet)
            {
                FiberExecutionContext.Hold(FiberExecutionContext.Request.Range, this, scheduler, _heldRange ??= RenderHeldRange);
                return;
            }
            FiberExecutionContext.Enter(scheduler, (List: this, ScrollY: scrollY, Viewport: viewportHeight),
                static state =>
                {
                    state.List._reconciler.CompleteParkedPassForController();
                    state.List.UpdateVisibleRangeWork(state.ScrollY, state.Viewport);
                });
        }

        // Worked out again from where the scroller is when it is made, since one range is held for however many were
        // asked for while it waited.
        private void RenderHeldRange()
        {
            if (!_isDisposed && _viewportHeight > 0) UpdateVisibleRange(AxisScroller.value, _viewportHeight);
        }

        private void UpdateVisibleRangeWork(float scrollY, float viewportHeight)
        {
            if (_isDisposed || _node.Items.Count == 0)
            {
                // Not gated on the tracked range, which cannot say whether rows are held — the reason
                // _bufferFirstItemIndex exists.
                using (new ChildListWrites.RemovalOwnerScope(_hostFiber))
                {
                    ReleaseRenderedItems();
                    _reconciler.ClearRowsForController(_visibleContainer.AsInstance());
                }
                _firstRenderedIndex = -1;
                _lastRenderedIndex = -1;
                _reconciler.RefreshHasVariantsForController(_visibleContainer.AsInstance());
                return;
            }

            var itemCount = _node.Items.Count;
            var firstVisible = ItemAt(scrollY);
            // react-window's getStartStopIndices: an item starting at the viewport's bottom edge is not in view.
            var lastVisible = Math.Max(firstVisible, LastItemBefore(scrollY + viewportHeight));

            var newFirst = Math.Max(0, firstVisible - _node.Overscan);
            var newLast = Math.Min(itemCount - 1, lastVisible + _node.Overscan);

            if (newFirst == _firstRenderedIndex && newLast == _lastRenderedIndex)
            {
                return;
            }

            RenderRange(newFirst, newLast);
        }

        private void RenderRange(int newFirst, int newLast)
        {
            var outsidePass = _reconciler.BeginRangeForController(_hostFiber);
            // A row's refs and layout effects read the row, which is in the list only once RebuildVisibleContainer
            // places it. Committed after DisposeUntakenRows too, so a recycled item's ref cleanup runs before the
            // setup of whatever took its place.
            _reconciler.HoldRowLayoutEffects();
            try
            {
                if (outsidePass) PlaceRangeOfItsOwn(newFirst, newLast);
                else PlaceRows(newFirst, newLast, outsidePass: false);
            }
            finally
            {
                try
                {
                    _reconciler.CommitHeldRowLayoutEffects();
                }
                finally
                {
                    try
                    {
                        if (outsidePass) _reconciler.CommitRangeForController();
                    }
                    finally
                    {
                        _reconciler.CommitStrandedLayoutWorkForController();
                    }
                }
            }
        }

        // The list's host owns a range rendered outside a pass as a fiber owns its own pass, so the suspend of a row
        // goes where a pass owner's does, and the host's next render renders the range again.
        private void PlaceRangeOfItsOwn(int newFirst, int newLast)
        {
            try
            {
                KeepForDiscard();
                PlaceRows(newFirst, newLast, outsidePass: true);
            }
            catch (FiberSuspendSignal) when (_hostFiber != null)
            {
                FiberRenderer.SuspendPassOwner(_hostFiber, transitionPass: false);
            }
            finally
            {
                // The host's cached output would hand the list back as it is.
                if (_reconciler.EndRangeForController(_visibleContainer.AsInstance())) _hostFiber?.InvalidateMemoCache();
                _reconciler.RefreshHasVariantsForController(_visibleContainer.AsInstance());
            }
        }

        private void PlaceRows(int newFirst, int newLast, bool outsidePass)
        {
            var newCount = newLast - newFirst + 1;

            // React deletes the children a parent lets go ahead of the work of those it keeps.
            var turn = ChildListWrites.RecordTurnBegin(container: _visibleContainer.AsInstance());
            IndexOldRenderedItems();

            AllocateRenderBuffers(newCount, out var newNodes, out var newKeys, out var newElements);

            // The loop below can throw — from the application's keySelector and renderer, and from
            // creating or patching the row the renderer describes — and it must not escape half-done:
            // AllocateRenderBuffers may have aliased the live buffers, leaving the controller pointing at a
            // part-filled array while the container still shows the rows it no longer names. Containing
            // the item instead was rejected — V.List, the mapping site this construct follows, releases
            // what its pass took and rethrows.
            try
            {
                PatchOrReplaceVisibleItems(newFirst, newNodes, newKeys, newElements, outsidePass, turn);
            }
            // A range of its own that suspends is discarded with its wave.
            catch (Exception exception) when (!outsidePass || exception is not FiberSuspendSignal)
            {
                DiscardFailedPass(newElements, turn);
                throw;
            }

            DisposeUntakenRows(turn);

            RebuildVisibleContainer(newFirst, newCount, newElements);

            _renderedNodes = newNodes;
            _renderedKeys = newKeys;
            _renderedElements = newElements;
            _bufferFirstItemIndex = newFirst;
            _firstRenderedIndex = newFirst;
            _lastRenderedIndex = newLast;

            // A Dispose that reached the list during the loop — an error boundary above it catching a row's
            // render is one way — released the buffers as they stood then, and the rows this pass placed
            // need not have been among them.
            if (_isDisposed)
            {
                ClearRenderedItems();
            }
        }

        // Indexes the still-rendered items into the two old-row tables, for RenderRange's reuse/patch
        // lookup and recycle-cleanup pass.
        private void IndexOldRenderedItems()
        {
            // Index the still-rendered items BEFORE allocating the new buffers: when the window size is
            // unchanged the new buffers ALIAS _renderedNodes/_renderedElements (a zero-allocation reuse), so the
            // Array.Clear below would wipe the very entries this index reads. Building it first keeps the per-row
            // (node, element) references — the reuse/patch lookup and, critically, the recycle-cleanup pass that
            // disposes scrolled-out items. Skipping it (the aliased-and-cleared path) silently leaked every item's
            // fiber (effects, store subscriptions, nested inline children) on uniform same-size scrolling.
            _oldNodesByKey.Clear();
            _oldRepeatedKeyRows.Clear();
            _oldNodesByItemIndex.Clear();
            for (var i = 0; i < _renderedNodes.Length; i++)
            {
                if (_renderedNodes[i] != null)
                {
                    var key = _renderedKeys[i];
                    var itemIndex = _bufferFirstItemIndex + i;
                    if (key == null)
                    {
                        _oldNodesByItemIndex[itemIndex] = (_renderedNodes[i], _renderedElements[i]);
                    }
                    else if (!_oldNodesByKey.TryAdd(key, (_renderedNodes[i], _renderedElements[i], itemIndex)))
                    {
                        _oldRepeatedKeyRows[(key, itemIndex)] = (_renderedNodes[i], _renderedElements[i]);
                    }
                }
            }
        }

        // Aliases the existing _renderedNodes/_renderedKeys/_renderedElements buffers when the window size is
        // unchanged (zero-allocation reuse), else allocates fresh ones sized to newCount, and clears the node
        // and element buffers plus the per-render set the patch-or-replace pass detects a repeated key with.
        // The key buffer is left as it was: IndexOldRenderedItems reads a key only beside a node this pass
        // filled.
        private void AllocateRenderBuffers(
            int newCount, out VNode[] newNodes, out string?[] newKeys, out VisualElement[] newElements)
        {
            newNodes = _renderedNodes.Length == newCount ? _renderedNodes : new VNode[newCount];
            newKeys = _renderedKeys.Length == newCount ? _renderedKeys : new string?[newCount];
            newElements = _renderedElements.Length == newCount ? _renderedElements : new VisualElement[newCount];
            System.Array.Clear(newNodes, 0, newCount);
            System.Array.Clear(newElements, 0, newCount);

            _reusedKeys.Clear();
        }

        private void ForgetOldRow(OldRowTable table, string? key, int itemIndex)
        {
            switch (table)
            {
                case OldRowTable.ByKey:
                    _oldNodesByKey.Remove(key!);
                    break;
                case OldRowTable.RepeatedKey:
                    _oldRepeatedKeyRows.Remove((key!, itemIndex));
                    break;
                case OldRowTable.ByItemIndex:
                    _oldNodesByItemIndex.Remove(itemIndex);
                    break;
            }
        }

        // Renders each visible-range item and either patches its reused element or creates a replacement,
        // filling newNodes/newKeys/newElements in place.
        private void PatchOrReplaceVisibleItems(
            int newFirst, VNode[] newNodes, string?[] newKeys, VisualElement[] newElements,
            bool outsidePass, TurnAnchor? turn)
        {
            // Render the items under the context that encloses the V.VirtualList: the scope parents new item
            // fibers under the host (so they share its context) and, outside a pass, puts the Providers that
            // enclose the list onto the cursor for the item bodies, then stamps the new fibers for
            // isolated-re-render reconstruction.
            var scopeToken = _reconciler.BeginDetachedItemScope(_hostFiber, DetachedHost, _enclosingPortal, outsidePass);
            // The capture the scope entered its frame under, which a row's node is noted against.
            var under = DetachedHost?.Resolve();
            try
            {
                for (var i = 0; i < newNodes.Length; i++)
                {
                    // Rows rendered for a list that is disposed, or that the pass has deleted, would be released
                    // unseen, their bodies run for nothing.
                    if (_isDisposed || ElementLists.IsTakenOut(_scrollView))
                    {
                        break;
                    }

                    var itemIndex = newFirst + i;
                    var item = _node.Items[itemIndex];
                    // The selector's key is compared as a whole string and never becomes a VNode.Key or a
                    // scope segment, so it is not held to the delimiter rule VNode.Key enforces.
                    var key = _node.KeySelector(item);

                    // A null key is no key, the answer V.List gives the same selector: the row renders and
                    // reconciles by position, which here is its item index, and never through the
                    // string-keyed collections below. VirtualListKeyCollectionContractTests holds those
                    // collections to what each does with one. A key an earlier rendered item of this pass
                    // already claimed is reported, and the item still renders.
                    var claimed = key != null && _reusedKeys.Add(key);
                    if (key != null && !claimed)
                    {
                        FiberLogger.LogWarning("FiberVirtualListController", $"Duplicate key detected: \"{key}\". Items sharing a key are told apart by their item index; give each item a unique key.");
                    }

                    // Not routed through ChildReconciler.PatchOrReplaceAtSlot despite the same CanPatch
                    // gate: this controller lives in a separate class reached only through
                    // IReconcilerBridge (CreateElementForController / PatchNodeForController /
                    // CleanupElementForController), which has no access to ChildReconciler's private
                    // _factory/_patcher/_cleaner fields the helper closes over. It also disposes the old
                    // element AFTER creating the replacement (create-before-dispose, see below) rather
                    // than before, so it could not reuse that helper's eager remove-then-create order
                    // even if the class boundary were bridged.
                    var found = FindOldRow(key, itemIndex);
                    var vnode = _keepRenderedNodes && found.table != OldRowTable.None
                        ? found.node
                        : _node.Renderer(item);
                    if (vnode == null)
                    {
                        if (claimed)
                        {
                            _reusedKeys.Remove(key!);
                        }
                        continue;
                    }
                    newNodes[i] = vnode;
                    newKeys[i] = key;
                    var hasExisting = found.table != OldRowTable.None;
                    var existing = (node: found.node, element: found.element);
                    DetachedRow? row = null;
                    if (hasExisting && ReconcileKeying.CanPatch(existing.node, vnode))
                    {
                        // Ahead of the patch, which renders the components inside the row under this node.
                        if (DetachedHost != null)
                        {
                            row = _rows.Remove(existing.element, out var kept) ? kept : new DetachedRow();
                            row.Note(DetachedHost, under, vnode);
                        }
                        // Store the patch's RETURN: a class-driven wrap/unwrap (shadow-*/clip-path-*)
                        // swaps the slot's top-level element, and re-mounting a stale reference would
                        // strip the wrapper (or re-mount an emptied one).
                        newElements[i] = _reconciler
                            .PatchNodeForController(existing.element.AsInstance(), existing.node, vnode).Element();
                    }
                    else
                    {
                        if (DetachedHost != null)
                        {
                            row = new DetachedRow();
                            row.Note(DetachedHost, under, vnode);
                        }
                        // A same-key type flip (CanPatch=false) is a replacement, not a patch — mirroring
                        // the general keyed diff path's create-before-dispose ordering.
                        var replacement = _reconciler.CreateElementForController(vnode).Element();
                        if (hasExisting)
                        {
                            ReleaseRow(existing.element, turn);
                        }
                        newElements[i] = replacement;
                    }
                    if (row != null) _rows[newElements[i]] = row;

                    // The prior row leaves its table only once the slot holds an element, the order
                    // GeneralPathReconciler.CommitLeaf keeps for an old leaf it marks taken: a throw from the create
                    // or the patch above leaves it there for DiscardFailedPass to release.
                    ForgetOldRow(found.table, key, itemIndex);

                    // Stamp this item's newly created fibers with its own vnode so an isolated re-render can
                    // rebuild a Provider the renderer placed above the item's consumer (reused items add none).
                    if (row != null) _reconciler.StampDetachedItemFibers(_hostFiber, row, vnode, scopeToken);
                }
            }
            finally
            {
                _reconciler.EndDetachedItemScope(_hostFiber, scopeToken);
            }
        }

        private enum OldRowTable : byte
        {
            None,
            ByKey,
            RepeatedKey,
            ByItemIndex,
        }

        private (VNode node, VisualElement element, OldRowTable table) FindOldRow(string? key, int itemIndex)
        {
            if (key != null)
            {
                return FindKeyedRow(key, itemIndex);
            }
            return _oldNodesByItemIndex.TryGetValue(itemIndex, out var unkeyedRow)
                ? (unkeyedRow.node, unkeyedRow.element, OldRowTable.ByItemIndex)
                : default;
        }

        // The row this key was rendered under for this item index first. Failing that, the row it was
        // rendered under for another index, so a moved item keeps its row — but only where the item at that
        // index no longer returns the key, whether or not it is still in the range: while it does, the row
        // is that item's, and two items sharing a key are told apart by their indices.
        private (VNode node, VisualElement element, OldRowTable table) FindKeyedRow(string key, int itemIndex)
        {
            var hasFirst = _oldNodesByKey.TryGetValue(key, out var first);
            if (hasFirst && first.itemIndex == itemIndex)
            {
                return (first.node, first.element, OldRowTable.ByKey);
            }
            if (_oldRepeatedKeyRows.TryGetValue((key, itemIndex), out var repeated))
            {
                return (repeated.node, repeated.element, OldRowTable.RepeatedKey);
            }
            if (hasFirst && !StillReturnsKey(first.itemIndex, key))
            {
                return (first.node, first.element, OldRowTable.ByKey);
            }
            return default;
        }

        private bool StillReturnsKey(int itemIndex, string key)
            => itemIndex < _node.Items.Count
               && string.Equals(_node.KeySelector(_node.Items[itemIndex]), key, StringComparison.Ordinal);

        private void ReleaseRow(VisualElement element, TurnAnchor? turn = null)
        {
            _rows.Remove(element);
            _reconciler.CleanupElementForController(element.AsInstance(), turn);
        }

        private void DisposeUntakenRows(TurnAnchor? turn)
        {
            foreach (var kvp in _oldNodesByKey)
            {
                ReleaseRow(kvp.Value.element, turn);
            }

            foreach (var kvp in _oldRepeatedKeyRows)
            {
                ReleaseRow(kvp.Value.element, turn);
            }

            foreach (var kvp in _oldNodesByItemIndex)
            {
                ReleaseRow(kvp.Value.element, turn);
            }
        }

        // Releases what a pass that threw was holding — the elements in its slots, and the prior rows
        // left in the tables — and leaves the range naming nothing, so the next range update renders it
        // from nothing. Putting the previous range back was rejected: a same-key type flip the pass
        // completed has already disposed the element that range showed, so what came back would not
        // always be that range.
        private void DiscardFailedPass(VisualElement[] newElements, TurnAnchor? turn)
        {
            for (var i = 0; i < newElements.Length; i++)
            {
                if (newElements[i] != null)
                {
                    ReleaseRow(newElements[i]);
                }
            }

            DisposeUntakenRows(turn);

            using (new ChildListWrites.RemovalOwnerScope(_hostFiber)) _reconciler.ClearRowsForController(_visibleContainer.AsInstance());
            _renderedNodes = Array.Empty<VNode>();
            _renderedKeys = Array.Empty<string?>();
            _renderedElements = Array.Empty<VisualElement>();
            _firstRenderedIndex = -1;
            _lastRenderedIndex = -1;
        }

        // Places newElements in _visibleContainer at the range's new offset as React places a list's children: a row the
        // range keeps stays in the list, never leaving the panel, unless a row staying ahead of it in the range stood
        // after it in the list (React's lastPlacedIndex); a row new to the range, or one that order moves, is put at its
        // slot. What holds no slot of its own (LogicalChildSlots.IsInvisible) is left standing — a row
        // FiberZLayerCoordinator relocated, whose placeholder holds its slot, an element retired for the end of the
        // range or of the pass it renders in to release, and a band or layer hosted beside a row. A row put at a slot
        // lands after what the row before it hosts after itself (ChildListWrites.ToPhysical), and a moved row's own
        // band and layer go back beside it from its attach callback. A backdrop layer, which stands before its row, is
        // left ahead of a row put at that row's slot and is placed again where the range or its pass ends
        // (BackdropFilterLayer.DrainPendingPlacements), and the coordinator arranges the relocated rows again at that
        // same end.
        private void RebuildVisibleContainer(int newFirst, int newCount, VisualElement[] newElements)
        {
            _reconciler.BeginRowPlacementForController(_visibleContainer.AsInstance());
            // MUTANT_SURVIVES(unreachable, line removed): _slotRows is read and written only in this method and the Clear after the removal loop empties it on every exit but an exception out of that loop, so it enters empty, and ChildListWrites.Rows appends rather than clears.
            _slotRows.Clear();
            ElementLists.Rows(_visibleContainer, 0, ElementLists.RenderedCount(_visibleContainer), _slotRows);
            _oldSlotOf.Clear();
            for (var i = 0; i < _slotRows.Count; i++)
            {
                if (_slotRows[i].ElementOrNull() is { } row) _oldSlotOf[row] = i;
            }
            _rangeOccupants.Clear();
            _rowsInRange.Clear();
            _rowsStaying.Clear();
            var lastStaying = -1;
            for (var i = 0; i < newCount; i++)
            {
                var occupant = newElements[i] != null
                    ? _reconciler.SlotOccupantForController(newElements[i].AsInstance()).Element()
                    : null;
                _rangeOccupants.Add(occupant);
                if (occupant == null) continue;
                _rowsInRange.Add(occupant);
                // MUTANT_SURVIVES(equivalent, boundary): the slots _oldSlotOf maps to are distinct and none is -1, so was never equals lastStaying.
                if (_oldSlotOf.TryGetValue(occupant, out var was) && was > lastStaying)
                {
                    _rowsStaying.Add(occupant);
                    lastStaying = was;
                }
            }
            // Only a row leaving the range is removed with the host as its owner (ChildListWrites.RemovalOwnerScope): a
            // moved row stays in the range. The rows are taken in the order they stand, first to last, as React
            // commits a list's deletions in tree order.
            for (var i = 0; i < _slotRows.Count; i++)
            {
                if (_slotRows[i].ElementOrNull() is not { } row) continue;
                if (_rowsStaying.Contains(row)) continue;
                if (_rowsInRange.Contains(row))
                {
                    _reconciler.RemoveRowForController(_visibleContainer.AsInstance(), row.AsInstance());
                    continue;
                }
                using var leaving = new ChildListWrites.RemovalOwnerScope(_hostFiber);
                _reconciler.RemoveRowForController(_visibleContainer.AsInstance(), row.AsInstance());
            }
            _slotRows.Clear();
            var offset = (float)OffsetOf(newFirst);
            var horizontal = _horizontal;
            _reconciler.WriteForController(_visibleContainer.AsInstance(), () =>
            {
                var container = _visibleContainer.style;
                container.flexDirection = horizontal ? FlexDirection.Row : StyleKeyword.Null;
                container.top = horizontal ? 0 : offset;
                container.left = horizontal ? offset : 0;
                container.bottom = horizontal ? 0 : StyleKeyword.Null;
                container.right = horizontal ? StyleKeyword.Null : 0;
            });

            // The rows staying are what the list holds now, in the range's order, so each slot before the one a row is
            // put at already holds the row the range gives it.
            var slot = 0;
            for (var i = 0; i < newCount; i++)
            {
                if (_rangeOccupants[i] is not { } occupant) continue;
                var length = (float)(OffsetOf(newFirst + i + 1) - OffsetOf(newFirst + i));
                var row = newElements[i];
                _reconciler.WriteForController(row.AsInstance(), () =>
                {
                    if (horizontal) row.style.width = length;
                    else row.style.height = length;
                });
                if (!_rowsStaying.Contains(occupant))
                {
                    _reconciler.InsertRowAtSlotForController(_visibleContainer.AsInstance(), slot, occupant.AsInstance());
                }
                slot++;
            }
            _reconciler.EndRowPlacementForController(_visibleContainer.AsInstance());
        }

        // The buffers go with the rows they held: IndexOldRenderedItems offers whatever they still name
        // for reuse, so a released row left there can be patched back in by the next pass.
        private void ClearRenderedItems()
        {
            ReleaseRenderedItems();
            ElementLists.Clear(_visibleContainer);
        }

        private void ReleaseRenderedItems()
        {
            for (var i = 0; i < _renderedElements.Length; i++)
            {
                if (_renderedElements[i] != null)
                {
                    ReleaseRow(_renderedElements[i]);
                }
            }
            _renderedNodes = Array.Empty<VNode>();
            _renderedKeys = Array.Empty<string?>();
            _renderedElements = Array.Empty<VisualElement>();
        }

        // Every item's height is asked again on each render, so a height that render changed is read there.
        private void MeasureItems()
        {
            if (_node.ItemHeightAt == null) return;
            var count = _node.Items.Count;
            if (_offsets.Length != count + 1) _offsets = new double[count + 1];
            for (var i = 0; i < count; i++) _offsets[i + 1] = _offsets[i] + _node.ItemHeightAt(i);
        }

        private double OffsetOf(int index)
            => _node.ItemHeightAt == null ? (double)index * _node.ItemHeight : _offsets[index];

        // The item whose span holds offset, an item ending there excluded; the last item past the list's end.
        private int ItemAt(double offset)
        {
            var last = _node.Items.Count - 1;
            if (_node.ItemHeightAt == null)
            {
                return Math.Clamp((int)Math.Floor(offset / _node.ItemHeight), 0, last);
            }
            // Item i ends at _offsets[i + 1]: an end equal to offset belongs to the item before the one holding it,
            // and otherwise the first end past offset is the holding item's.
            var end = Array.BinarySearch(_offsets, 1, last + 1, offset);
            // MUTANT_SURVIVES(equivalent, boundary): a search starting at index 1 never answers 0.
            return Math.Min(end >= 0 ? end : ~end - 1, last);
        }

        // The last item starting before offset, clamped to the items.
        private int LastItemBefore(double offset)
        {
            var last = _node.Items.Count - 1;
            if (_node.ItemHeightAt == null)
            {
                return Math.Clamp((int)Math.Ceiling(offset / _node.ItemHeight) - 1, 0, last);
            }
            // An end equal to offset is the end of the last item starting before it.
            var end = Array.BinarySearch(_offsets, 1, last + 1, offset);
            // MUTANT_SURVIVES(equivalent, boundary): a search beginning at absolute index 1 cannot return index 0.
            return Math.Min((end >= 0 ? end : ~end) - 1, last);
        }

        // react-window's getOffsetForIndex, against the viewport the last GeometryChangedEvent measured.
        internal void ScrollToItem(int index, VirtualListAlign align, VirtualListScrollBehavior behavior)
        {
            if (_isDisposed) return;
            var count = _node.Items.Count;
            if (index < 0 || index >= count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    $"Index {index} is not within the range of 0 - {count - 1}.");
            }

            var start = OffsetOf(index);
            var size = OffsetOf(index + 1) - start;
            var total = OffsetOf(count);
            var viewport = (double)_viewportHeight;
            var current = (double)AxisScroller.value;
            var maxOffset = Math.Max(0, Math.Min(total - viewport, start));
            var minOffset = Math.Max(0, start - viewport + size);
            // An item taller than the viewport is in view while the viewport lies within it.
            // MUTANT_SURVIVES(equivalent, boundary): where size equals the viewport, minOffset is start give or
            // take one double rounding of start - viewport + size, so both arms ask whether current is start,
            // and the target either one picks differs from current by less than the float the scroller stores.
            var inView = size > viewport
                ? current >= start && current <= minOffset
                : current >= minOffset && current <= start;
            var center = Math.Max(0, Math.Min(total - viewport, start + size / 2 - viewport / 2));
            var target = align switch
            {
                VirtualListAlign.Start => maxOffset,
                VirtualListAlign.End => minOffset,
                VirtualListAlign.Center => center,
                // Smart is Auto for an item in view, where Auto stays put.
                VirtualListAlign.Smart => inView ? current : center,
                // MUTANT_SURVIVES(equivalent, boundary): current == minOffset is in view in either arm of inView.
                VirtualListAlign.Auto => inView ? current : current < minOffset ? minOffset : maxOffset,
                _ => throw new ArgumentOutOfRangeException(nameof(align), align, "not a VirtualListAlign member"),
            };
            var value = (float)target;
            CancelScrollRequest();
            var requestVersion = _scrollRequestVersion;
            if (behavior == VirtualListScrollBehavior.Smooth)
            {
                _smoothScroll = _scrollView.experimental.animation
                    .Start(AxisScroller.value, value, SmoothScrollDurationMs, (_, step) => WriteScrollValue(step, requestVersion))
                    .Ease(Easing.InOutQuad)
                    .KeepAlive();
                _smoothScroll.OnCompleted(() => EndSmoothScroll(value, requestVersion));
                return;
            }
            ScrollTo(value, requestVersion);
        }

        private const int SmoothScrollDurationMs = 300;

        private void ScrollTo(float value, int requestVersion)
        {
            WriteScrollValue(value, requestVersion);
            // A valueChanged handler may have issued a newer request before the write returns.
            if (!_isDisposed && requestVersion == _scrollRequestVersion)
            {
                _pendingScrollTarget = AxisScroller.value < value ? value : null;
            }
        }

        private void WriteScrollValue(float value, int requestVersion)
        {
            if (_isDisposed || requestVersion != _scrollRequestVersion) return;
            var wasWriting = _writingScroll;
            _writingScroll = true;
            try
            {
                AxisScroller.value = value;
            }
            finally
            {
                _writingScroll = wasWriting;
                RememberAxisState();
            }
        }

        private void EndSmoothScroll(float target, int requestVersion)
        {
            // MUTANT_SURVIVES(equivalent, guard removed): cancellation advances the request version before completion; the following guard rejects that old callback.
            if (_smoothScroll == null) return;
            // MUTANT_SURVIVES(equivalent, guard removed): cancellation clears the stored animation; the preceding guard covers its callback under the Stop ordering pinned by
            // VirtualListSmoothScrollTests.Given_ASmoothScrollInFlight_When_AnExternalChangeInterruptsIt_Then_TheOldAnimationLeavesTheListThere(DuringTick).
            if (requestVersion != _scrollRequestVersion) return;
            _smoothScroll = null;
            ScrollTo(target, requestVersion);
        }

        private void CancelScrollRequest()
        {
            _scrollRequestVersion++;
            _pendingScrollTarget = null;
            var running = _smoothScroll;
            _smoothScroll = null;
            running?.Stop();
        }

        private void RememberAxisState()
        {
            _axisValue = AxisScroller.value;
            _axisRange = (AxisScroller.lowValue, AxisScroller.highValue);
        }

        private bool ObserveAxisValue(float value)
        {
            var range = (low: AxisScroller.lowValue, high: AxisScroller.highValue);
            var clamped = Math.Clamp(_axisValue, Math.Min(range.low, range.high), Math.Max(range.low, range.high));
            var rangeClamp = !range.Equals(_axisRange) && value.Equals(clamped);
            _axisRange = range;
            _axisValue = value;
            return rangeClamp;
        }

        private void ForceRefresh()
        {
            var (first, last) = (_firstRenderedIndex, _lastRenderedIndex);
            _firstRenderedIndex = -1;
            _lastRenderedIndex = -1;

            if (_viewportHeight > 0 || _node.Items.Count == 0)
            {
                UpdateVisibleRangeWork(AxisScroller.value, _viewportHeight);
            }
            else if (last >= 0)
            {
                // With no extent to work a range out from, the list keeps the rows it holds, which this pass still renders:
                // one left with work would render behind the components after the list.
                var newLast = Math.Min(last, _node.Items.Count - 1);
                RenderRange(Math.Max(0, newLast - (last - first)), newLast);
            }
        }
    }
}
