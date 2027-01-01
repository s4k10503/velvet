### Fixed

- A `V.Suspense` whose children suspend in a family that staggers no longer makes its fallback, and the Motions after
  it, wait the slots those children took. With a `StaggerDirection` of -1, those children are not counted back from
  either.
