### Fixed

- A `refCallback:` cleanup that throws as a render drops the callback, or as a `V.Suspense` hides the element, no
  longer aborts the render: the rest of it is applied, and the error boundary shows its fallback in a follow-up
  commit, as React's does.
