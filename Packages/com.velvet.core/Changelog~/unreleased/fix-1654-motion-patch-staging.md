### Fixed

- A re-render of a `V.Motion` whose swap holds no class back for its play, and that is not returning to an
  `AnimatePresence` from its exit, now writes its classes, props and variant play where the pass writes its other
  elements, rather than while the pass is still rendering, so a reader later in the same pass no longer sees it
  ahead of them.
- A child that returns to `AnimatePresence` with a different `animate` label after its exit has completed plays its
  enter from `initial` again and calls `onEnterComplete`.
