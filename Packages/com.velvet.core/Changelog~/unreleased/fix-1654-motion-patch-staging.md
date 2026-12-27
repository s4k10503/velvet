### Fixed

- A re-render of a `V.Motion` now writes its classes, props and variant play where the pass writes its other
  elements, rather than while the pass is still rendering, so a reader later in the same pass no longer sees it
  ahead of them.
- A child that returns to `AnimatePresence` with a different `animate` label after its exit has completed plays its
  enter from `initial` again and calls `onEnterComplete`.
