### Fixed

- A re-render of a `V.Motion` now writes its classes, props and variant play where the pass writes its other
  elements, rather than while the pass is still rendering, so a reader later in the same pass no longer sees it
  ahead of them. A Motion is still written at once where it has a `layoutId`, is raised or lowered by its z-index,
  is wrapped for its clip-path, holds an arbitrary-value class of its new pose back for its play, or returns to an
  `AnimatePresence` from its exit.
- A child that returns to `AnimatePresence` with a different `animate` label after its exit has completed plays its
  enter from `initial` again and calls `onEnterComplete`.
