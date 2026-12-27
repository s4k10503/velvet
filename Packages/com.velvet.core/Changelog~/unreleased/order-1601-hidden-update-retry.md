### Fixed

- An update of a component a `V.Suspense` is hiding, from its own state, a store or a context, has the Suspense render its
  children again, as in React. It waited for the read the children had suspended on, so a component that no longer read it
  left the fallback up, for good where that read never settled.
