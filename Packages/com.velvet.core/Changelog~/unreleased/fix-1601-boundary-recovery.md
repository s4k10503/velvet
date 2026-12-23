### Fixed

- A boundary that captured several errors, whose Suspense then discards the render revealing its
  fallback, reports all of them once that render is made again.
- An error the fallback's content throws when a suspended fallback is retried goes to the boundary
  above, as React passes over the boundary whose capture is being rendered.
