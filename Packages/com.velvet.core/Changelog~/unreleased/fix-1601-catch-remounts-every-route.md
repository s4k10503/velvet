### Fixed

- An error boundary's fallback now mounts afresh on more of the routes a catch takes than the boundary's own
  render: where the failed output never reached a component the boundary showed, where the fallback suspended
  in a transition and renders again once its read resolves, where an error a commit captured is taken while a
  parent re-renders the boundary, and where an error raised while the shown rows were being deleted makes the
  boundary render a second fallback.
- A fallback that suspended in a transition no longer leaks the components the boundary was showing: their
  effect cleanups and store subscriptions now run and go when they unmount, and an AnimatePresence among them
  keeps its state. This holds where the catch is taken in a later slice of a time-sliced transition as well.
- Where a fallback's own content throws and a boundary above that is outside the update takes the error, the
  rows of the inner boundary no longer stay on screen beside the outer fallback, and the outer boundary reports
  that error once rather than twice.
