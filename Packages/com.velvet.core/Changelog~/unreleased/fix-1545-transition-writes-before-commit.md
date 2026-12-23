### Fixed

- A render that suspends and is not committed — a transition under a Suspense boundary that keeps its
  children shown, or a suspend with no boundary above — no longer changes the elements of the updated
  component's own output that it had already patched in place, so a later render of that component
  diffs against what they show. A `V.Motion`, an element written as the walk runs, a child component's
  elements, inserted or removed children and the slices a time-sliced render had finished still change.
