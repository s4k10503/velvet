### Fixed

- An update of a component a `V.Suspense` is hiding, from its own state, a store or a context, has the Suspense render its
  children again, as in React. It waited for the read the children had suspended on, so a component that no longer read it
  left the fallback up, for good where that read never settled. So does a transition a component holds as it is hidden, and
  a `Hooks.UseDeferredValue` that waits behind the value the children suspended on.
- A `V.Suspense` whose children suspend in an update commits its fallback before it renders the children behind the one that
  suspended, as in React, and then renders them all, so that their reads start as well. Children it had shown were rendered
  past the suspend ahead of the fallback, and ones it had not shown yet started each read only once the one before it had
  settled.
- Components in the children of a `V.Suspense` that has not shown them yet mount anew in each attempt, as in React, and an
  attempt that follows a settled read renders the children in order from the first. A component kept its state between
  attempts where no element stood between it and the `V.Suspense`, and the one whose read had settled rendered ahead of the
  ones before it.
- `Hooks.UseDeferredValue` with an `initialValue` returns `value` at once in a component that a deferred render mounts, as in
  React. It returned `initialValue` and asked for another render.
- A `Hooks.Use` under an element in the children of a `V.Suspense` starts its resource once while they wait to be shown. Each
  attempt started it again.
