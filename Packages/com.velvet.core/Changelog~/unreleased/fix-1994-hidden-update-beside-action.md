### Fixed

- A `V.Suspense` whose hidden children were given a transition in the event that starts an async action shows them once
  the action ends, as React does, also where another hidden component has a new `Hooks.UseDeferredValue` still to render.
  Before, the fallback stayed until a pending read below that Suspense settled.
