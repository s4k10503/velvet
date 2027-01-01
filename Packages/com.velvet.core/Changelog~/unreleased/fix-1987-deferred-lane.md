### Added

- `FiberUpdatePriority.DeferredValue`, the lane of the render that shows the new value of a
  `Hooks.UseDeferredValue`, ranked behind `Transition`.

### Fixed

- The render that shows the new value of a `Hooks.UseDeferredValue` is one of its own behind the transitions, as in
  React. Before, it shared the Transition lane, so a transition waited for what a deferred value suspended on, and a
  deferred value for what a transition suspended on. A `V.Suspense` that hides its children now shows a transition
  of one of them while another's deferred value is still loading.
- An update that waits for a read renders again after each commit, as React has every suspended lane do. Before, one that
  a transition's commit had left behind could stay unshown until another update, and the read it waited for was given up.
- A transition and an update that stopped at the same `Hooks.Use` read no longer start it twice where another update takes
  the first one back.
