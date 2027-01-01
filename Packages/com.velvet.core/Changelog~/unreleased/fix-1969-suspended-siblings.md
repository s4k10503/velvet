### Fixed

- A transition whose render suspends children a `V.Suspense` already shows renders the children behind the one that
  suspended too, as in React, so that their reads start together. Each read started only once the one before it had
  settled. So does a render that suspends with no `V.Suspense` above it.
- A scroll of a `V.VirtualList` brings the rows it asked for into view once the reads that suspended them settle, where
  the component that renders the list has a transition waiting for a read. The rows never appeared.
- Disposing a mounted tree while a time-sliced transition is part way through releases the store subscriptions, effects
  and resources of the components that transition was replacing with an error boundary's fallback.
