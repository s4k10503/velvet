### Fixed

- The passive effects of a transition rendered in several slices run in tree order, every cleanup ahead of every setup,
  as React runs them. Before, the row rendered last ran its cleanup and its effect first.
- The passive effects of a `V.VirtualList` row rendered in an early slice of a transition wait for the transition to
  commit. Before, the start of the next slice could run them.
