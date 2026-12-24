### Fixed

- A memoized component whose own update had suspended with no `V.Suspense` above it was skipped by a parent
  render of that update's lane, so the parent's update showed beside the component's old output. It now renders
  again with that render, which suspends with it, as React does.
