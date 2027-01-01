### Fixed

- `StaggerDirection = -1` counts back from the variant children that are there as a family enters or changes its
  label. It counted the nodes the `V.Motion` declares: a component or a `V.Memoized` holding two Motions counted as
  one, the children a waiting `V.Suspense` hides were counted, and those in a `V.Portal` were not.
