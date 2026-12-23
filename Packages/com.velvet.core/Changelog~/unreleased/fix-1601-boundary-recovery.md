### Fixed

- A boundary that captured several errors, whose Suspense then discards the render revealing its
  fallback, reports all of them once that render is made again.
- An error the content of a fallback that has not committed throws goes to the boundary above, on the
  retry after a suspend as on the first render of a fallback for an error a commit captured, as React
  passes over the boundary whose capture is being rendered. What that boundary's takedown threw goes
  above with it.
