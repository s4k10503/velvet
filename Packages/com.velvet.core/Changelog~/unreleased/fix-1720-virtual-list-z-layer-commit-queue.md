### Fixed

- A component rendered after a `V.VirtualList` in the same render pass now reads the list's previous rows,
  as React's render phase reads the DOM before the commit. Before, the list took rows out and put rows in
  while the pass was still rendering. The re-render a
  transition asks for after one of its time slices threw still writes at once.
