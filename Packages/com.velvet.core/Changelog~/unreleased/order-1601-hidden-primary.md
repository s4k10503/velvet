### Fixed

- A `V.Suspense` whose shown children suspend in an update commits nothing of that update until it reveals them, as
  React does. Before, it committed the update's removals, new children and prop changes to the children as it hid them,
  and ran their insertion effects and cleanups there.
- An error boundary inside such children that catches an error keeps the rows it showed, hidden, while its fallback
  suspends or a later sibling does, and reports the catch from the render that reveals the children. Before, its rows were
  unmounted and the catch reported as the children were hidden, and a child kept no state where the next render no longer
  threw.
- The errors an error boundary's children throw as its fallback takes their place, from cleanups and from ref callbacks,
  are reported in the order the children are removed, whether or not the fallback suspended.
- A `Hooks.Use` key that changes while a `V.Suspense` shows its fallback, and then changes back, finds the read it had
  started. Before, that read was let go of and started again.
- A component an error boundary shows keeps its state where the boundary catches in a render that then suspends outside
  any `V.Suspense`, its fallback has a component of that type and key, and the next render no longer throws. Before, the
  component started again from its initial state.
