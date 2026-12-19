### Fixed

- A transition that suspends on a primary a Suspense boundary already shows no longer leaves the
  rows it patched in place showing the new values. The pass such a boundary declines, a pass that
  ends with a primary it does not retain suspended on the transition lane, and a pass a slice of
  its wave left parked are given up whole, so their patch writes are held with the pass and
  dropped where the suspend abandons it, instead of applying where the pass ends; the retry that
  commits applies its own writes.
- A retry after a sliced transition pass a revealed boundary declines no longer shows the
  fallback: giving that pass up puts back the tree it parked over as the fiber's previous
  tree, so the retry diffs against the committed tree whose primary the boundary still shows,
  and the transition stays pending while the retry suspends again. A pass that suspended with
  no boundary keeps its uncommitted output as its baseline, since its rows did reach the
  screen.
- That retry no longer takes back the resource the given-up pass read once it settles: the
  pass never committed that read, so the retry reads the resource again and suspends on the
  new read instead of settling on the given-up pass's value.
