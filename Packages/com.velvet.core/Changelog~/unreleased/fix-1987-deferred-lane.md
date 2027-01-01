### Added

- `FiberUpdatePriority.DeferredValue`, the lane of the render that shows the new value of a
  `Hooks.UseDeferredValue`, ranked behind `Transition`.

### Fixed

- The render that shows the new value of a `Hooks.UseDeferredValue` is one of its own behind the transitions, as in
  React. Before, it shared the Transition lane, so a transition waited for what a deferred value suspended on, and a
  deferred value for what   a transition suspended on. A `V.Suspense` that hides its children now shows a transition
  of one of them while another's   deferred value is still loading.
