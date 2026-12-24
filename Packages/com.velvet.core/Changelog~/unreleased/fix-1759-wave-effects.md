### Fixed

- A component that a transition both updates and renders again to take down its optimistic value shows the
  transition's state in that second render and runs the layout effects whose dependencies the transition
  changed. Before, the second render left the transition's state update out, and the effects waited for a
  later drain.
- An error thrown by the `DetachFromPanelEvent` or `AttachToPanelEvent` callback of a row that a reorder
  moves, in a batched update or a transition, reaches the nearest error boundary above the component that
  rendered the row, as React's does. Before, a boundary between that component and the one the update
  started from was passed over.
