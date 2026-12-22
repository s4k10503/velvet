### Fixed

- An error boundary's fallback now mounts afresh where an error a commit captured below it is taken while a
  parent re-renders the boundary, as it already did where the boundary's own render took it.
- An AnimatePresence a boundary shows keeps its state when the boundary catches and its fallback then suspends
  in a transition.
- Where a fallback's own content throws and a boundary above that is outside the update takes that error, the
  boundary above no longer reports the error the inner boundary caught as well.
