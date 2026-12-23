### Fixed

- A boundary that captured several errors, whose Suspense then discards the render revealing its
  fallback, reports all of them once that render is made again.
