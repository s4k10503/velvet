### Fixed

- A transition whose first slice parks no longer shows that slice's element patches. Before, the recorded patch
  writes applied where the parked slice ended, so the first patched element changed while the transition was
  still pending; now a parked slice's patch writes and the stacking settles of the elements they patch wait for
  the slice that completes the pass.
