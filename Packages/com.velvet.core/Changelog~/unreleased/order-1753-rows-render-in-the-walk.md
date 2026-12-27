### Fixed

- A component row of a `V.VirtualList` that is updated together with the component holding the list now renders as
  part of that component's render, ahead of the components behind the list, as React renders a list's children. It
  used to render last, so its insertion effects and cleanups ran out of tree order with theirs.
- Rendering a `V.VirtualList` whose viewport has no extent now renders the rows it holds with the new `items` and
  `renderer` instead of leaving them as they were.
