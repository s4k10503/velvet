### Fixed

- A transition that suspends on a primary a Suspense boundary already shows no longer leaves the
  rows it patched in place showing the new values. The pass such a boundary declines is given up
  whole, so its patch writes are held with the pass and dropped where the suspend abandons it,
  instead of applying where the declined pass ends; the retry that commits applies its own writes.
