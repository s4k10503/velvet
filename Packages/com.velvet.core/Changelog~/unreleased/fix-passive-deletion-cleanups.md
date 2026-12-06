### Fixed

- A removed component's `UseEffect` cleanup ran as the removal reached the component, ahead of the commit's layout
  effects. It now runs after the commit with the other passive effects, as React's does: a parent's ahead of its
  children's, and ahead of an updated component's cleanup unless that component comes before, in the tree, the element
  the removed one was taken out of where the nearest component outside the removal rendered that element, or otherwise
  before that component. An error it throws goes to the boundary above the removal, with a component stack that ends at the
  removal's outermost component, and `MountOptions.OnUncaughtError` is called before the cleanups of the tree an
  uncaught error unmounts.
- A `UseEffect` cleanup still waiting to run could write into a pooled `Button`, `Label`, `Toggle`, `Slider`,
  `SliderInt` or `TextField` that its setup had captured and that another component had rented by then. An element
  removed in an update that leaves such a cleanup waiting, a cleanup held back while a Suspense shows its fallback or
  while a time-sliced pass is unfinished included, is now left to the garbage collector rather than pooled.
- A `Hooks.UseFrame` callback no longer runs for a component that has been removed.
