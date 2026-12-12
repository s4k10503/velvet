### Fixed

- A transition whose first slice parks no longer shows that slice's element patches. Before, the recorded patch
  writes applied where the parked slice ended, so the first patched element changed while the transition was
  still pending; now a parked slice's patch writes and the stacking settles of the elements they patch wait for
  the slice that completes the pass.
- When a stacking settle at the commit exchanges two elements in a container, the exchange is now recorded
  and applied where the commit's own recording ends, in settle order, instead of sorting the live list as the
  settle runs. Before, the settle rebuilt the container's ranking on the spot, allocating a ranking table and
  a comparison closure for every exchange.
