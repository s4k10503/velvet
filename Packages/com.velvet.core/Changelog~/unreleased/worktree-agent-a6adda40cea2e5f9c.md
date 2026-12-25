### Fixed

- A re-render now writes these where its pass applies its writes, rather than while it is still rendering, so a
  component rendered later in the same pass reads the previous values: the classes, props and events of an element
  that is raised or lowered by its z-index, is inside a `clip-path` wrapper or gains or loses one; the same of such a
  `V.Motion`, or of one with a `layoutId`, where its swap holds no class back for its play and it is not returning
  from an exit; a `V.VirtualList` ScrollView's classes and events; the `first:`, `last:` and `nth-` variants of the
  rows of a Portal's target and of a container a component re-renders into; a `V.WorldSpace` host's placement, size
  and focus order; and the focus order of a `V.Portal(layer:)`.
