### Fixed

- A transition that suspends on a primary a Suspense boundary already shows no longer leaves the
  rows it patched in place showing the new values. The pass such a boundary declines, a pass that
  ends with a primary it does not retain suspended on the transition lane, and a pass a slice of
  its wave left parked are given up whole, so their patch writes are held with the pass and
  dropped where the suspend abandons it, instead of applying where the pass ends; the retry that
  commits applies its own writes.
