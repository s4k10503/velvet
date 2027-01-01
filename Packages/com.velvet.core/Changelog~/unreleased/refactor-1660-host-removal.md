### Fixed

- A `V.Portal` in a row of a `V.VirtualList` lets go of its target when an update removes the list: the listeners it put
  on the target stayed until the tree was unmounted.
