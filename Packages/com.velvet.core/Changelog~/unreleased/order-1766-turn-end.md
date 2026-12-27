### Fixed

- A commit that finishes a transition rendered in several slices, that reverts an optimistic value, or that mounts a
  `V.Portal`, a `V.WorldSpace` or a `z-*` element now runs its insertion effects, layout cleanups and ref detaches in
  tree order with the cleanups of the components it removes, as React does. Before, those of the removed components ran
  first.
- The element of a component its parent removes is out of the tree by the time a sibling updated in the same commit runs
  its layout cleanup.
- A new element ahead of ones that stay renders ahead of them, as React renders a list's children. Before, where it held
  components, they rendered behind those of the elements that followed.
- The insertion effect of a new `V.VirtualList` row, or of a new child of a `V.Portal`, runs as that row or child is
  placed, ahead of the ones behind it. Before, it ran once all of them were in.
- A `startTransition` callback that queues no update, and an `async` action that ends before its flag has rendered,
  render `isPending` true and then false, as React does. Before, neither rendered anything.
