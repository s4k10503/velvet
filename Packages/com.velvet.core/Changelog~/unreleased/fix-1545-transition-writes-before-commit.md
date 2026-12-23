### Fixed

- A render that suspends and is not committed — a transition under a Suspense boundary that keeps its
  children shown, or a suspend with no boundary above — no longer changes the elements it had patched in
  place, where those patches are all it had to write, so a later render diffs against what they show. A
  render that also added, removed or moved a child, changed a child component's element or reached a `V.Motion`
  still writes them, as does a time-sliced render that suspends after its first slice.
