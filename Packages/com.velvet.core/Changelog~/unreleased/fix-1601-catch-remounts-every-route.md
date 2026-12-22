### Fixed

- An error boundary's fallback now mounts afresh on more of the routes a catch takes than the boundary's own
  render: where the failed output never reached a component the boundary showed, where the fallback suspended
  in a transition and renders again once its read resolves, where an error a commit captured is taken while a
  parent re-renders the boundary, and where an error raised while the shown rows were being deleted makes the
  boundary render a second fallback.
- An AnimatePresence a boundary shows keeps its state when the boundary catches and its fallback then suspends
  in a transition.
- Where a fallback's own content throws and a boundary above that is outside the update takes that error, the
  boundary above no longer reports the error the inner boundary caught as well.
