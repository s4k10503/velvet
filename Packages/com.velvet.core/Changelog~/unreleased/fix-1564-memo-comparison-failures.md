### Fixed

- An `areEqual` of `V.Memo` that throws on a parent render is now caught by the nearest error boundary above the
  component, as React catches it. The boundary between the component and its parent was passed over.
- A memoized component whose new props compared equal to its last ones, and which then rendered for an update of its
  own, was given the new props. It now renders with the props it last rendered with, as React does.
- `V.Memo` threw an `InvalidCastException` where the props before were of a type its `areEqual` does not take. It now
  renders the component with the new props without asking `areEqual`.
