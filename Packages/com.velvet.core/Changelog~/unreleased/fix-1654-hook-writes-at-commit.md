### Fixed

- What a render that suspends with no `V.Suspense` above it passes to a hook or component that outlives the render no
  longer takes effect without it: the callback and priority of `Hooks.UseFrame`, the steps, `iterations` and
  `repeatDelaySec` of `Hooks.UseAnimationSequence`, the items, strategy and id of `V.SortableContext`, and the children
  `V.DragOverlay` goes on showing through a drop.
- A `V.VirtualList` replaced by one with another key in such a render keeps its handle in `listRef`, which used to be
  left null while the list was still on screen. The ref now takes a new list's handle at the commit rather than while
  the render is still going.
